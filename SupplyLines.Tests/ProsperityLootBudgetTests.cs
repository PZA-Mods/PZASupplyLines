// PZA's Supply Lines: 0.14.0's prosperity, travelling raid loot and shared squad limit. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using PZA.SupplyLines.Meitou.Game;
using PZA.SupplyLines.Testing;

namespace PZA.SupplyLines.Tests;

public class ProsperityLootBudgetTests
{
    static readonly Culture Plain = new("plain", new HashSet<Good>());
    static readonly Profile Uc = new("UC", "UC"), Raiders = new("Raiders", "Raiders"), Hn = new("HN", "HN");

    static SupplyWorld World(double risk = 0, bool road = true, string? hostile = null)
    {
        var farm = new Node("town:farm", PlaceKind.Base, Uc, Plain) { Residents = 40, Soldiers = 10, X = 0 };
        var camp = new Node("town:camp", PlaceKind.Base, Raiders, Plain) { Residents = 40, Soldiers = 20, X = 40_000 };
        var far = new Node("town:far", PlaceKind.Base, Raiders, Plain) { Residents = 40, X = 90_000 };
        var third = new Node("town:third", PlaceKind.Base, Hn, Plain) { Residents = 10, X = 20_000, Z = 5000 };
        var w = new SupplyWorld([farm, camp, far, third]) { RngSeed = 7, IsHostile = (a, b) => hostile != null && (a == hostile || b == hostile) };
        w.Cfg.MaxCaravans = 0;                                                // only the loot on the roads
        w.Cfg.LootOverlandRisk = risk;
        w.Roads = new RoadGraph();
        if (road) w.Roads.Add(farm.Id, camp.Id, 40_000, risk);
        return w;
    }

    static void Balanced(SupplyWorld w)
    {
        foreach (var g in Goods.All) Assert.True(w.LedgerError(g) <= SupplyWorld.LedgerTolerance, $"ledger off for {g}");
    }

    static Caravan Raid(SupplyWorld w)
    {
        var farm = w.Find("town:farm")!;
        Assert.Equal("town:camp", w.RaiderHome("Raiders", farm)!.Id);
        Assert.True(w.ApplyRaidShock(farm.Id, "town:camp", 0.3, "Raiders") > 0);
        return Assert.Single(w.Caravans);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Loot_is_the_raiders_only_when_it_gets_home(bool road)
    {
        var w = World(road: road);
        var camp = w.Find("town:camp")!;
        foreach (var g in Goods.All) if (camp.Stock[(int)g] > 1) w.RemoveStock(camp.Id, Goods.Key(g), 5);   // room for it
        double before = camp.Stock.Sum();
        double money = w.Nodes.Sum(n => n.Treasury);
        var c = Raid(w);
        Assert.True(c.Loot);
        Assert.Equal(before, camp.Stock.Sum(), 9);                               // nothing at once
        Assert.Equal(money, w.Nodes.Sum(n => n.Treasury), 9);
        Balanced(w);
        double seenArrived = camp.Arrived;
        for (int h = 0; h < 7; h++) w.Step(1);
        Assert.Single(w.Caravans);                                              // 40,000 at 4,909 an hour: 8.1 hours
        for (int h = 0; h < 3; h++) w.Step(1);
        Assert.Empty(w.Caravans);
        Assert.Equal((1, 1, 0), (w.LootSent, w.LootHome, w.LootLost));
        Assert.True(camp.Arrived > seenArrived);
        Assert.Contains(w.Events, e => e.Key == "loot_home" && e.Node == camp.Id && e.OtherNode == "town:farm");
        Balanced(w);
    }

    [Fact]
    public void Loot_robbed_on_the_way_is_lost_and_so_is_loot_the_player_takes()
    {
        int robbed = 0;
        for (ulong seed = 1; seed <= 200; seed++)                               // one road, robbed 95 times in 100
        {
            var r = World(risk: 0.95);
            r.RngSeed = seed;
            r.Cfg.LootEscort = 0;
            Raid(r);
            for (int h = 0; h < 12; h++) r.Step(1);
            Assert.Equal(1, r.LootHome + r.LootLost);
            Assert.Equal(r.LootLost == 1, r.Events.Any(e => e.Key == "loot_lost" && e.OtherNode == "town:farm"));
            robbed += (int)r.LootLost;
            Balanced(r);
        }
        Assert.InRange(robbed, 180, 198);

        var w = World();
        var c = Raid(w);
        c.External = true;
        double lost = w.Lost.Sum(), total = c.Total;
        Assert.True(w.LoseExternal(c.Id));
        Assert.Equal(lost + total, w.Lost.Sum(), 6);
        Assert.Equal(1, w.LootLost);
        Balanced(w);
    }

    [Fact]
    public void Loot_is_lost_when_its_home_fell_to_an_enemy_meanwhile()
    {
        var w = World(hostile: "HN");
        Raid(w);
        w.Find("town:camp")!.Holder = Hn;
        for (int h = 0; h < 12; h++) w.Step(1);
        Assert.Empty(w.Caravans);
        Assert.Equal((0, 1), (w.LootHome, w.LootLost));
        Balanced(w);
    }

    [Fact]
    public void A_save_mid_way_gives_the_same_world_and_a_save_without_loot_is_still_version_3()
    {
        var w = World(risk: 0.3);
        using (var plain = new MemoryStream()) { w.Write(plain); Assert.Equal(3, BitConverter.ToInt32(plain.ToArray(), 4)); }
        var c = Raid(w);
        for (int h = 0; h < 3; h++) w.Step(1);
        c.Packed = true;
        using var ms = new MemoryStream();
        w.Write(ms);
        Assert.Equal(4, BitConverter.ToInt32(ms.ToArray(), 4));
        var again = World(risk: 0.3);
        ms.Position = 0;
        again.Read(ms);
        var l = Assert.Single(again.Caravans);
        Assert.True(l.Loot && l.Packed);
        Assert.Equal(c.Extra, l.Extra);
        for (int h = 0; h < 10; h++) { w.Step(1); again.Step(1); Assert.Equal(w.StateHash(), again.StateHash()); }
        Balanced(again);
        byte[] cut = ms.ToArray()[..^3];                                       // a damaged one is refused whole
        ulong hash = (ulong)again.StateHash();
        Assert.Throws<InvalidDataException>(() => again.Read(new MemoryStream(cut)));
        Assert.Equal(hash, (ulong)again.StateHash());
    }

    // ------------------------------------------------------------ prosperity

    static (SupplyWorld W, TownFed Fed, Prosperity P) Town()
    {
        var town = new Node("town:a", PlaceKind.Base, Uc, Plain) { Residents = 60, Soldiers = 10 };
        foreach (var g in Goods.Food) town.Make[(int)g] = 5;
        var w = new SupplyWorld([town, new Node("town:lair", PlaceKind.Lair, Raiders, Plain) { Residents = 9 }]);
        w.Cfg.FoodFloorDays = 0;                                                // no foraging: the cut is felt
        return (w, new TownFed(), new Prosperity());
    }

    static void Run((SupplyWorld W, TownFed Fed, Prosperity P) t, int hours)
    {
        for (int h = 0; h < hours; h++) { t.W.Step(1); t.Fed.Update(t.W, 1); t.P.Update(t.W, t.Fed.Fed, 1); }
    }

    [Fact]
    public void Cutting_a_towns_food_brings_it_down_and_food_brings_it_back()
    {
        var t = Town();
        Run(t, 24 * 10);
        var a = t.W.Find("town:a")!;
        var fine = t.P.Of(a.Id)!.Value;
        Assert.True(fine.Band >= ProsperityBand.Steady, $"{fine}");
        Assert.Null(t.P.Of("town:lair"));
        foreach (var g in Goods.Food) { a.Make[(int)g] = 0; t.W.RemoveStock(a.Id, Goods.Key(g), 1e6); }
        Run(t, 24 * 8);
        var hungry = t.P.Of(a.Id)!.Value;
        Assert.True(hungry.Band <= ProsperityBand.Struggling, $"{hungry}");
        foreach (var g in Goods.Food) { a.Make[(int)g] = 20; t.W.AddStock(a.Id, Goods.Key(g), 1e3); }
        Run(t, 24 * 12);
        Assert.True(t.P.Of(a.Id)!.Value.Band >= ProsperityBand.Steady, $"{t.P.Of(a.Id)}");
        Assert.InRange(t.P.Changes, 2, 6);
    }

    [Fact]
    public void Prosperity_changes_nothing_in_the_world_and_a_load_keeps_it()
    {
        var with = RandomWorld.Make(5, 30);
        var without = RandomWorld.Make(5, 30);
        var fed = new TownFed();
        var p = new Prosperity();
        for (int h = 0; h < 24 * 20; h++)
        {
            with.Step(1); without.Step(1);
            fed.Update(with, 1); p.Update(with, fed.Fed, 1);
            foreach (var n in with.Nodes) if (p.Of(n.Id) is { } s) Assert.InRange(s.Score, 0, 1);
        }
        Assert.Equal(without.StateHash(), with.StateHash());
        using var ms = new MemoryStream();
        p.Write(ms);
        var q = new Prosperity();
        q.Read(new MemoryStream(ms.ToArray()));
        foreach (var n in with.Nodes) Assert.Equal(p.Of(n.Id), q.Of(n.Id));
        Assert.Throws<InvalidDataException>(() => q.Read(new MemoryStream(ms.ToArray()[..^2])));
        Assert.Equal(p.Summary(), q.Summary());
    }

    // ------------------------------------------------------------ the shared limit

    /// <summary>One of War Orchestration's systems as it is: the shared limit in a private field.</summary>
    sealed class FakeRoadSquads(War.Orchestration.RealSquadBudget budget) { readonly War.Orchestration.RealSquadBudget _budget = budget; public int Free => _budget.Claims.Count; }
    static WarOrchestrationLink? Link(War.Orchestration.RealSquadBudget war) => WarOrchestrationLink.Find([new object(), new FakeRoadSquads(war)]);

    sealed class Host : ICaravanHost
    {
        int _next = 1;
        public readonly Dictionary<int, (string Tag, Vector2 Pos, int Size)> Squads = [];
        public bool CanGiveBack => true;
        public bool Loaded(int id) => false;
        public int Spawn(string f, string t, string home, Vector2 at, Vector2 goal, string tag) { Squads[_next] = (tag, at, 5); return _next++; }
        public void Send(int id, Vector2 goal) { }
        public (bool Dead, int Size, Vector2 Pos)? Look(int id) => Squads.TryGetValue(id, out var s) ? (false, s.Size, s.Pos) : null;
        public IEnumerable<(int PlatoonId, string Tag)> Tagged() => Squads.Select(s => (s.Key, s.Value.Tag)).ToList();
        public bool GiveBack(int id) => Squads.Remove(id);
    }

    [Fact]
    public void A_live_squad_needs_a_free_place_and_gives_it_back_when_it_is_gone()
    {
        var w = World();
        var c = Raid(w);
        var war = new War.Orchestration.RealSquadBudget(1);
        war.Claims.Add("other.mod:1");
        var link = Link(war)!;
        var host = new Host();
        var squads = new CaravanSquads { Budget = link };
        Vector2[] player = [new((float)w.CaravanPosition(c).X + 4000, 0)];
        squads.Sync(w, host, player);
        Assert.False(c.External);                                              // full: it stays off screen
        Assert.Empty(host.Squads);

        war.Claims.Clear();
        squads.Sync(w, host, player);
        Assert.True(c.External);
        Assert.Equal([CaravanSquads.ClaimPrefix + c.Id], war.Claims);

        link.ReleaseAll();                                                      // a load: the squad is found and claims again
        Assert.Empty(war.Claims);
        var after = new CaravanSquads { Budget = link };
        after.Sync(w, host, player);
        Assert.Single(war.Claims);
        int pid = after.ActiveSquads[c.Id];
        host.Squads[pid] = host.Squads[pid] with { Size = 0 };                    // robbed
        after.Sync(w, host, player);
        Assert.Empty(war.Claims);
        Assert.Equal(1, w.LootLost);
    }

    [Theory]
    [InlineData(1, 0)]                                                          // never without a guard
    [InlineData(2, 2)]
    [InlineData(4, 3)]
    public void The_rich_caravan_takes_the_guards_there_is_room_for_but_never_goes_alone(int free, int squadsOut)
    {
        var w = World();
        var run = new TreasureRuns { LoadHours = 0 };
        foreach (var n in w.Nodes) n.Treasury = 50_000;
        w.Roads!.Add("town:camp", "town:far", 50_000, 0);
        w.Cfg.MaxCaravans = 60;
        if (!run.TryPlan(w)) Assert.Fail("no rich caravan");
        run.Step(w);
        var c = w.FindCaravan(run.CaravanId)!;
        var war = new War.Orchestration.RealSquadBudget(free);
        var host = new Host();
        new CaravanSquads(new CaravanSquadConfig { MaxSquads = 0 }) { Treasure = run, Budget = Link(war) }
            .Sync(w, host, [new((float)w.CaravanPosition(c).X + 4000, 0)]);
        Assert.Equal(squadsOut, host.Squads.Count);
        Assert.Equal(squadsOut, war.Claims.Count);
    }

    [Fact]
    public void Without_the_shared_limit_nothing_binds()
    {
        Assert.Null(WarOrchestrationLink.Find([]));
        Assert.Null(WarOrchestrationLink.Find([new object(), "x"]));
    }

    [Fact]
    public void A_new_world_gives_back_only_our_old_claims()
    {
        var war = new War.Orchestration.RealSquadBudget(4);
        war.Claims.UnionWith([CaravanSquads.ClaimPrefix + 7, "other.mod:1"]);
        Assert.NotNull(Link(war));
        Assert.Equal(["other.mod:1"], war.Claims);
    }

    [Theory]
    [InlineData(PlaceKind.Base, 0, true)]                                       // a main town that makes nothing
    [InlineData(PlaceKind.Territory, 1, true)]
    [InlineData(PlaceKind.Territory, 0, false)]                                 // a lab or a robot garrison
    [InlineData(PlaceKind.Resource, 0, false)]
    [InlineData(PlaceKind.Lair, 1, false)]
    public void Only_settlements_are_rated(PlaceKind kind, double makes, bool rated)
    {
        var n = World().Nodes.First(x => !x.Holder.Fauna);
        n = new Node("town:x", kind, n.Holder, n.Culture) { Residents = 40 };
        n.Make[(int)Good.Iron] = makes;
        Assert.Equal(rated, Prosperity.Counts(n));
    }

    [Fact]
    public void No_mod_is_declared_because_a_wrong_mod_order_would_refuse_Supply_Lines()
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "PZASupplyLines.slnx"))) dir = Path.GetDirectoryName(dir)!;
        Assert.DoesNotContain("dependencies", File.ReadAllText(Path.Combine(dir, "SupplyLines.Meitou", "meitou.json")));
    }

    public static class FakeDustlife
    {
        public const int Version = 2;
        public static bool Active => true;
        public static long Generation { get; set; } = 1;
        public static List<IReadOnlyDictionary<string, object>> Told = [];
        public static void Tell(string key, string faction, double hours, string other = "") => Told.Add(new Dictionary<string, object>
            { ["Seq"] = Told.Count + 1L, ["Key"] = key, ["Node"] = "town:farm", ["Faction"] = faction, ["Other"] = other, ["Hours"] = hours });
        public static IReadOnlyList<IReadOnlyDictionary<string, object>> Places() => [];
        public static IReadOnlyList<IReadOnlyDictionary<string, object>> News(long since) => [.. Told.Where(e => (long)e["Seq"] > since)];
    }

    [Theory]
    [InlineData("siege_begin,overrun", 5, true, 1, 1)]                          // it won: the loot leaves
    [InlineData("siege_begin,overrun", 5, false, 1, 0)]                         // the setting is off: gone, as before
    [InlineData("took_food", 5, true, 1, 1)]                                    // a place taken without a siege
    [InlineData("siege_begin,siege_end,overrun", 5, true, 0, 0)]                // it gave up; somebody else won later
    [InlineData("siege_begin,siege_broken", 5, true, 0, 0)]
    [InlineData("overrun", 5, true, 0, 0)]                                      // beaten on the road; another war's battle
    public void A_dustlife_raid_takes_its_goods_when_it_has_won(string then, double after, bool travels, int raids, int parties)
    {
        FakeDustlife.Told = [];
        var w = World();
        var link = new DustlifeLink(() => typeof(FakeDustlife));
        link.Sync(w, travels);
        FakeDustlife.Tell("raid", "Raiders", 100);
        link.Sync(w, travels);
        Assert.Equal((0, 0), (link.RaidsApplied, w.Caravans.Count));             // on their way: nothing yet
        foreach (string key in then.Split(',')) { FakeDustlife.Tell(key, key is "overrun" or "siege_end" ? "" : "Raiders", 100 + after); link.Sync(w, travels); }
        Assert.Equal((raids, parties), (link.RaidsApplied, w.Caravans.Count));
        if (parties > 0) Assert.Equal(("Raiders", "town:camp"), (w.Caravans[0].Faction, w.Caravans[0].To));
        Balanced(w);

        w = World();                                                            // a load: Dustlife tells all of it again
        link = new DustlifeLink(() => typeof(FakeDustlife));
        link.Sync(w, travels);
        Assert.Equal((0, 0), (link.RaidsApplied, w.Caravans.Count));
    }

    [Theory]
    [InlineData("siege_begin,overrun,hold_food", true, 1)]                      // once, not again when they move in
    [InlineData("took_revenge", true, 1)]
    [InlineData("march", true, 0)]
    [InlineData("siege_begin,siege_end,overrun", true, 0)]
    [InlineData("siege_begin,overrun", false, 0)]                               // the setting is off: the stores are untouched
    public void A_conquest_sends_loot_home_too(string told, bool travels, int parties)
    {
        FakeDustlife.Told = [];
        var w = World();
        var link = new DustlifeLink(() => typeof(FakeDustlife));
        link.Sync(w, travels);
        double before = w.Find("town:farm")!.Stock.Sum();
        double at = 100;
        foreach (string key in told.Split(',')) { FakeDustlife.Tell(key, key is "overrun" or "siege_end" ? "" : "Raiders", at += 300); link.Sync(w, travels); }
        Assert.Equal((0, parties, parties), (link.RaidsApplied, link.ConquestsApplied, w.Caravans.Count));
        Assert.Equal(parties > 0, w.Find("town:farm")!.Stock.Sum() < before);
        Balanced(w);
    }

    [Theory]
    [InlineData("HN", 1)]                                                       // another attacker was driven off: ours still wins
    [InlineData("Raiders", 0)]
    public void Only_the_attacker_who_was_driven_off_is_forgotten(string driven, int parties)
    {
        FakeDustlife.Told = [];
        var w = World();
        var link = new DustlifeLink(() => typeof(FakeDustlife));
        link.Sync(w);
        FakeDustlife.Tell("siege_begin", "Raiders", 100);
        FakeDustlife.Tell("siege_begin", "HN", 101);
        FakeDustlife.Tell("siege_broken", "UC", 110, driven);
        FakeDustlife.Tell("overrun", "", 120, "UC");
        link.Sync(w);
        Assert.Equal(parties, w.Caravans.Count);
    }

    [Fact]
    public void A_raid_under_way_at_the_save_still_takes_its_goods_after_the_load()
    {
        FakeDustlife.Told = [];
        FakeDustlife.Tell("raid", "Raiders", 100);
        var w = World();
        var link = new DustlifeLink(() => typeof(FakeDustlife));
        link.Sync(w);
        Assert.Equal(1, link.AttacksUnderWay);
        FakeDustlife.Tell("siege_begin", "Raiders", 110);
        FakeDustlife.Tell("overrun", "", 130);
        link.Sync(w);
        Assert.Equal((1, 0), (link.RaidsApplied, link.AttacksUnderWay));
        Assert.True(Assert.Single(w.Caravans).Loot);
    }
}
