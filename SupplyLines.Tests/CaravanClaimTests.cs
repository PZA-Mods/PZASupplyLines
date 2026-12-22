// PZA's Supply Lines: Layer 2 claims (C2 with caravans/raids, C4 cut road, C6 legal caravans, C9 no stall/cap, C10 mid-caravan save, EconomyApi v1).
// Author: PZA. Licence: GPLv3 or later.
using PZA.SupplyLines.Meitou;
using PZA.SupplyLines.Testing;

namespace PZA.SupplyLines.Tests;

[Collection("EconomyApi")]
public class CaravanClaimTests
{
    static RoadGraph RingGraph(SupplyWorld w, double edgeCost = 10_000, double hazard = 0.05)
    {
        var g = new RoadGraph();
        for (int i = 0; i < w.Nodes.Count; i++)
        {
            var a = w.Nodes[i].Id;
            var b = w.Nodes[(i + 1) % w.Nodes.Count].Id;
            g.Add(a, b, edgeCost, hazard);
            if (w.Nodes.Count > 3 && i + 2 < w.Nodes.Count)
                g.Add(a, w.Nodes[i + 2].Id, edgeCost * 1.4, hazard);
        }
        return g;
    }

    /// <summary>C2: ledger identity with caravans, arrivals, overflows, turned-backs, and raids across 50 seeds x 30 days.</summary>
    [Fact]
    public void C2_ledger_holds_with_caravans_and_raids()
    {
        for (ulong seed = 1; seed <= 50; seed++)
        {
            var w = RandomWorld.Make(seed, 6);
            w.RngSeed = seed * 97 + 3;
            w.Roads = RingGraph(w, edgeCost: 8_000, hazard: 0.20);
            w.IsHostile = (a, b) => a != b && ((a == "Holy Nation" && b == "Shek Kingdom") || (b == "Holy Nation" && a == "Shek Kingdom"));
            for (int i = 0; i < w.Nodes.Count; i++) { w.Nodes[i].X = i * 5000; w.Nodes[i].Z = (i % 2) * 3000; }

            var r = new Rand(seed + 500);
            for (int h = 0; h < 24 * 30; h++)
            {
                if (h % 12 == 0) RandomWorld.Shake(r, w);
                w.Step(1);
                foreach (var g in Goods.All)
                    Assert.True(w.LedgerError(g) <= SupplyWorld.LedgerTolerance, $"seed {seed} hour {h} {Goods.Key(g)} off by {w.LedgerError(g)}");
            }
        }
    }

    /// <summary>C4: cutting every road into a base with no farm sends it to M > 1.8 while a connected sibling stays near 1.</summary>
    [Fact]
    public void C4_cut_road_starves_isolated_base_while_connected_sibling_stays_fed()
    {
        var hn = new Profile("Holy Nation", "Holy Nation", FoodMult: 1.3);
        var holy = new Culture("holy", new HashSet<Good> { Good.Rice, Good.Cactus });

        var farm = new Node("town:farm", PlaceKind.Resource, hn, holy) { Residents = 10, X = 0, Z = 0 };
        farm.Make[(int)Good.Grain] = 18.0;

        var connected = new Node("town:conn", PlaceKind.Base, hn, holy) { Residents = 60, Soldiers = 20, X = 5000, Z = 0 };
        var cutOff = new Node("town:cut", PlaceKind.Base, hn, holy) { Residents = 60, Soldiers = 20, X = -5000, Z = 0 };
        var blocker = new Node("town:enemy", PlaceKind.Base, new Profile("Shek Kingdom", "Shek Kingdom"), holy) { Residents = 20, X = -2500, Z = 0 };

        var w = new SupplyWorld([farm, connected, cutOff, blocker]);
        w.IsHostile = (a, b) => a != b;
        var roads = new RoadGraph();
        roads.Add("town:farm", "town:conn", 5000, baseHazard: 0);
        roads.Add("town:farm", "town:enemy", 2500, baseHazard: 0);
        roads.Add("town:enemy", "town:cut", 2500, baseHazard: 0);
        w.Roads = roads;

        for (int h = 0; h < 24 * 40; h++) w.Step(1);

        double mCut = w.PriceMultiplier(cutOff, Good.Grain);
        double mConn = w.PriceMultiplier(connected, Good.Grain);
        Assert.True(mCut > 1.8, $"Cut-off base should reach M > 1.8, got {mCut:F3}");
        Assert.True(mConn < 1.35, $"Connected sibling should stay near 1, got {mConn:F3}");
        foreach (var g in Goods.All) Assert.True(w.LedgerError(g) <= SupplyWorld.LedgerTolerance);
    }

    /// <summary>C6: no legal caravan ever carries a food line its destination forbids, or contraband.</summary>
    [Fact]
    public void C6_legal_caravans_respect_destination_culture_and_never_carry_contraband()
    {
        var uc = new Profile("United Cities", "United Cities");
        var open = new Culture("open", new HashSet<Good>());

        for (int mask = 1; mask < 31; mask++) // all non-trivial food ban sets
        {
            var bans = Goods.Food.Where(l => (mask & (1 << (int)l)) != 0).ToHashSet();
            var src = new Node("town:src", PlaceKind.Resource, uc, open) { Residents = 5 };
            foreach (var l in Goods.Food) src.Make[(int)l] = 10.0;
            src.Make[(int)Good.Contraband] = 5.0;
            var dst = new Node("town:dst", PlaceKind.Base, uc, new Culture($"c{mask}", bans)) { Residents = 80 };

            var w = new SupplyWorld([src, dst]);
            var roads = new RoadGraph();
            roads.Add("town:src", "town:dst", 8000, baseHazard: 0);
            w.Roads = roads;

            for (int h = 0; h < 24 * 10; h++)
            {
                w.Step(1);
                foreach (var c in w.Caravans)
                {
                    Assert.NotEqual(Good.Contraband, c.Good);
                    Assert.NotEqual(Good.Labour, c.Good);
                    if (Goods.IsFood(c.Good))
                        Assert.True(w.Find(c.To)!.Culture.Eats(c.Good), $"Caravan carried banned {c.Good} to {c.To}");
                }
            }
        }
    }

    /// <summary>C9: caravans still deliver in week 12 and active caravans never exceed MaxCaravans.</summary>
    [Fact]
    public void C9_no_stall_and_caravan_cap_respected_over_90_days()
    {
        var hn = new Profile("Holy Nation", "Holy Nation", FoodMult: 1.3);
        var holy = new Culture("holy", new HashSet<Good> { Good.Rice, Good.Cactus });
        var nodes = new List<Node>();
        for (int i = 0; i < 12; i++)
        {
            var n = new Node($"town:{i}", i % 3 == 0 ? PlaceKind.Resource : PlaceKind.Base, hn, holy)
            {
                Residents = i % 3 == 0 ? 10 : 70,
                Soldiers = i % 3 == 0 ? 0 : 20,
                X = i * 4000,
                Z = (i % 3) * 4000,
            };
            if (i % 3 == 0) { n.Make[(int)Good.Grain] = 15.0; n.Make[(int)Good.Iron] = 3.0; }
            else { n.Smithy = 1.0; }
            nodes.Add(n);
        }

        var w = new SupplyWorld(nodes);
        w.Roads = RingGraph(w, edgeCost: 6000, hazard: 0.02);

        int week12Arrivals = 0;
        long lastSeq = 0;
        for (int h = 0; h < 24 * 90; h++)
        {
            w.Step(1);
            Assert.True(w.Caravans.Count <= w.Cfg.MaxCaravans);
            if (h >= 24 * 77) // week 12
            {
                foreach (var e in w.Events)
                    if (e.Seq > lastSeq && e.Key == "caravan_arrived") week12Arrivals++;
            }
            if (w.Events.Count > 0) lastSeq = w.Events[^1].Seq;
        }
        Assert.True(week12Arrivals > 0, "Expected caravans still arriving in week 12");
        foreach (var g in Goods.All) Assert.True(w.LedgerError(g) <= SupplyWorld.LedgerTolerance);
    }

    /// <summary>C10: saving and loading mid-caravan on days 3, 11, and 22 produces the exact same state hash.</summary>
    [Fact]
    public void C10_mid_caravan_save_and_load_is_deterministic()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            SupplyWorld MakeWorld()
            {
                var w = RandomWorld.Make(seed, 8);
                w.RngSeed = seed * 131 + 17;
                w.Roads = RingGraph(w, edgeCost: 9000, hazard: 0.12);
                return w;
            }

            var a = MakeWorld();
            var b = MakeWorld();
            for (int h = 0; h < 24 * 30; h++)
            {
                a.Step(1);
                b.Step(1);
                if (h == 24 * 3 || h == 24 * 11 || h == 24 * 22)
                {
                    using var ms = new MemoryStream();
                    b.Write(ms);
                    ms.Position = 0;
                    var fresh = MakeWorld();
                    fresh.Read(ms);
                    b = fresh;
                }
                Assert.Equal(a.StateHash(), b.StateHash());
            }
        }
    }

    /// <summary>EconomyApi v1 contract: neutral when detached, live reads and TryConsume when attached.</summary>
    [Fact]
    public void EconomyApi_v1_returns_neutral_when_off_and_live_data_when_attached()
    {
        long gen0 = EconomyApi.NewWorld();
        Assert.False(EconomyApi.Active);
        Assert.Equal(1.0, EconomyApi.PriceMultiplier("town:0", "food"));
        Assert.Equal(0.0, EconomyApi.Stock("town:0", "food"));
        Assert.Empty(EconomyApi.Nodes());
        Assert.Empty(EconomyApi.Caravans());
        Assert.Empty(EconomyApi.News());
        Assert.False(EconomyApi.TryConsume("town:0", "food", 5));
        Assert.True(EconomyApi.IsSupplySquad("pza.supply:42"));
        Assert.False(EconomyApi.IsSupplySquad("dustlife:42"));

        var w = RandomWorld.Make(5, 4);
        w.Roads = RingGraph(w, edgeCost: 5000, hazard: 0.1);
        var names = w.Nodes.ToDictionary(n => n.Id, n => "Town " + n.Id);
        EconomyApi.Attach(w, names);
        try
        {
            Assert.True(EconomyApi.Active);
            Assert.Equal(gen0, EconomyApi.Generation);
            Assert.Equal(4, EconomyApi.Nodes().Count);
            Assert.Equal(1.0, EconomyApi.PriceMultiplier("town:0", "food"));
            Assert.True(EconomyApi.RoadRisk("town:0", "town:1") > 0);
            Assert.True(EconomyApi.TryConsume("town:0", "food", 1.0, "test"));
            Assert.True(EconomyApi.Shortage("town:0", "food") > 0);
        }
        finally
        {
            EconomyApi.Attach(null, null);
        }
    }

    /// <summary>EconomyApi v4: FindNodeByName, AddTreasury (conserved & clamped), and RecordEvent.</summary>
    [Fact]
    public void EconomyApi_v4_find_treasury_and_record_event()
    {
        var open = new Culture("open", new HashSet<Good>());
        var tg = new Profile("Traders Guild", "Traders Guild");
        var te = new Node("town:traders_edge", PlaceKind.Base, tg, open) { Residents = 40, Soldiers = 20 };
        var w = new SupplyWorld([te]);
        var names = new Dictionary<string, string> { ["town:traders_edge"] = "Trader's Edge" };

        try
        {
            bool enabled = true;
            EconomyApi.Attach(w, names, isEnabled: () => enabled);
            Assert.True(EconomyApi.Version >= 4);
            Assert.True(EconomyApi.Enabled);
            enabled = false;
            Assert.False(EconomyApi.Enabled);
            enabled = true;
            Assert.True(EconomyApi.Enabled);
            Assert.Equal("town:traders_edge", EconomyApi.FindNodeByName("trader's edge"));
            Assert.Null(EconomyApi.FindNodeByName("Nonexistent"));

            double before = EconomyApi.Treasury("town:traders_edge");
            double added = EconomyApi.AddTreasury("town:traders_edge", 5000);
            Assert.Equal(5000, added);
            Assert.Equal(before + 5000, EconomyApi.Treasury("town:traders_edge"));

            double withdrew = EconomyApi.AddTreasury("town:traders_edge", -2000);
            Assert.Equal(-2000, withdrew);
            Assert.Equal(before + 3000, EconomyApi.Treasury("town:traders_edge"));

            Assert.Equal(0, EconomyApi.AddTreasury("town:traders_edge", double.NaN));

            Assert.True(EconomyApi.RecordEvent("bank_deposit", "town:traders_edge", "", "Traders Guild", "cats", 5000));
            Assert.Contains(w.Events, e => e.Key == "bank_deposit" && e.Node == "town:traders_edge" && e.Amount == 5000);
            Assert.Equal("Bank loan default at Trader's Edge (700 cats unpaid)", Strings.NewsLine("bank_default", "Trader's Edge", "cats", 700));
        }
        finally
        {
            EconomyApi.Attach(null, null);
        }
    }

    /// <summary>EconomyApi v2: GoodOf maps an item record to its good's key; null for an item Supply Lines doesn't count, and when off.</summary>
    [Fact]
    public void EconomyApi_v2_GoodOf_maps_items_to_goods()
    {
        EconomyApi.NewWorld();
        Assert.True(EconomyApi.Version >= 2);
        Assert.Null(EconomyApi.GoodOf("katana"));                         // off: no answer
        var cat = PZA.SupplyLines.Meitou.Game.ItemCatalog.Build(
            [
                new("bread", "Bread", PZA.SupplyLines.Meitou.Game.ItemCatalog.RecordTypeItem, PZA.SupplyLines.Meitou.Game.ItemCatalog.ItemFunctionFood, PZA.SupplyLines.Meitou.Game.ItemCatalog.ItemFunctionFood, 60, ["wheat"]),
                new("wheat", "Wheatstraw", PZA.SupplyLines.Meitou.Game.ItemCatalog.RecordTypeItem, 0, 0, 1, []),
                new("katana", "Katana", PZA.SupplyLines.Meitou.Game.ItemCatalog.RecordTypeWeapon, 5, 5, 1, []),
            ],
            [new(1, 6, true, "wheat", [])],
            []);
        var w = RandomWorld.Make(5, 4);
        EconomyApi.Attach(w, null, cat);
        try
        {
            foreach (var id in new[] { "bread", "katana" })
            {
                var g = cat.Classify(id);
                Assert.NotNull(g);
                Assert.Equal(Goods.Key(g!.Value), EconomyApi.GoodOf(id));
            }
            Assert.Equal("arms", EconomyApi.GoodOf("katana"));
            Assert.Null(EconomyApi.GoodOf("no-such-item"));
            Assert.Null(EconomyApi.GoodOf(null));
        }
        finally
        {
            EconomyApi.Attach(null, null);
        }
        Assert.Null(EconomyApi.GoodOf("katana"));                         // detached again
    }
}
