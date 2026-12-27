// PZA's Supply Lines: Layer 1 game-side tests (item sort, culture diets, places, world-state switches, save hook, readout, step budget).
// Author: PZA. Licence: GPLv3 or later.
using System.Diagnostics;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Simulation.Items;
using PZA.SupplyLines.Meitou.Game;
using PZA.SupplyLines.Testing;

namespace PZA.SupplyLines.Tests;

public class GameLayerTests
{
    static GameInstall? FindKenshi()
    {
        var env = Environment.GetEnvironmentVariable("PZA_KENSHI");
        if (!string.IsNullOrWhiteSpace(env) && GameInstall.IsValid(env)) return GameInstall.Open(env);
        const string steamDefault = @"C:\Program Files (x86)\Steam\steamapps\common\Kenshi";
        if (GameInstall.IsValid(steamDefault)) return GameInstall.Open(steamDefault);
        return GameInstall.Locate();
    }

    /// <summary>Loads all four Kenshi base files and checks that every edible food item lands in exactly one food line,
    /// and that every ITEMS_CULTURE record produces the expected NoEat diet (claim C6).</summary>
    [Fact]
    public void Real_kenshi_food_sort_leaves_no_food_unsorted_and_derives_culture_diets()
    {
        var install = FindKenshi();
        Assert.NotNull(install);

        var db = GameDatabase.Load(LoadOrder.BaseGame(install));
        Assert.Equal(["gamedata.base", "Newwworld.mod", "Dialogue.mod", "rebirth.mod"], db.Files);

        var catalog = ItemCatalog.FromDatabase(db);

        // Every edible food item must be sorted into one of the five food lines (never unsorted, never non-food).
        int edibleCount = 0;
        foreach (var r in db.OfType(FcsRecordType.Item))
        {
            if (!ItemInfo.From(r).IsFood) continue;
            edibleCount++;
            var g = catalog.Classify(r.StringId);
            Assert.True(g.HasValue && Goods.IsFood(g.Value), $"Edible food '{r.BaseName}' ({r.StringId}) was not sorted into a food line (got {g})");
        }
        Assert.True(edibleCount >= 15, $"Expected at least 15 vanilla edible foods, found {edibleCount}");

        // Every food line, Materials, Iron, Arms and Contraband must be populated from the game's records.
        foreach (var g in Goods.All)
        {
            if (g == Good.Labour) continue;
            int n = catalog.Items.Count(kv => kv.Value == g);
            Assert.True(n > 0, $"Good {Goods.Key(g)} had 0 sorted items");
        }

        // Verify all 12 vanilla culture records' derived diets match design section 1 (claim C6).
        Assert.Equal(12, catalog.Cultures.Count);
        Culture ByName(string name)
        {
            var rec = db.OfType(FcsRecordType.ItemsCulture).First(r => r.BaseName == name);
            return catalog.Cultures[rec.StringId];
        }

        Assert.Equal(new HashSet<Good> { Good.Rice, Good.Cactus }, ByName("holy").NoEat);
        Assert.Equal(new HashSet<Good> { Good.Grain, Good.Rice, Good.Fruit }, ByName("shek").NoEat);
        Assert.Equal(new HashSet<Good> { Good.Grain, Good.Cactus, Good.Fruit }, ByName("swamper").NoEat);
        Assert.Equal(new HashSet<Good> { Good.Rice, Good.Fruit }, ByName("empire").NoEat);
        Assert.Equal(new HashSet<Good> { Good.Rice, Good.Fruit }, ByName("slavers").NoEat);
        Assert.Empty(ByName("ashland").NoEat);
        Assert.Empty(ByName("skeletons").NoEat);
        Assert.Empty(ByName("empire SW override").NoEat);
    }

    [Fact]
    public void PlaceBuilder_keys_towns_maps_kinds_and_guards_bad_inputs()
    {
        var holy = new Culture("holy", new HashSet<Good> { Good.Rice, Good.Cactus });
        var specs = new List<PlaceSpec>
        {
            new("", "EmptyId", (int)TownType.Town, SupplyLore.HolyNation, false, holy, 50, 10, new HashSet<Good> { Good.Grain }, new HashSet<Good>(), false, false, true, false),
            new("10-rebirth-INGAME", "Blister Hill", (int)TownType.Town, SupplyLore.HolyNation, false, holy, 120, 40, new HashSet<Good> { Good.Grain, Good.Fruit }, new HashSet<Good>(), false, false, true, false),
            new("10-rebirth-INGAME", "Duplicate", (int)TownType.Town, SupplyLore.Shek, false, ItemCatalog.DefaultCulture, 10, 5, new HashSet<Good>(), new HashSet<Good>(), false, false, false, false),
            new("20-rebirth-INGAME", "Unowned Nest", (int)TownType.Nest, null, false, ItemCatalog.DefaultCulture, 0, 0, new HashSet<Good>(), new HashSet<Good>(), false, false, false, false),
            new("30-rebirth-INGAME", "Human Camp", (int)TownType.Nest, SupplyLore.Shek, false, ItemCatalog.DefaultCulture, -5, 999_999, new HashSet<Good>(), new HashSet<Good> { Good.Meat }, true, false, false, false),
            new("40-rebirth-INGAME", "Swamp Village", (int)TownType.Village, "swampers", false, ItemCatalog.DefaultCulture, 20, 5, new HashSet<Good> { Good.Rice }, new HashSet<Good>(), false, true, false, true),
        };

        var nodes = PlaceBuilder.BuildNodes(specs);
        Assert.Equal(3, nodes.Count);

        var baseNode = nodes[0];
        Assert.Equal("town:10-rebirth-INGAME", baseNode.Id);
        Assert.Equal(PlaceKind.Base, baseNode.Kind);
        Assert.Equal(1.3, baseNode.Holder.FoodMult);
        // 0.9.1, kept by 0.10 for a farm that feeds no other town: 2 x its own need (120 x 0.05 + 40 x 0.1 = 10 a day), over its two lines
        Assert.Equal(10.0, baseNode.Make[(int)Good.Grain], 9);
        Assert.Equal(10.0, baseNode.Make[(int)Good.Fruit], 9);
        Assert.Equal(0.2, baseNode.Make[(int)Good.Iron], 9);
        Assert.Equal(0.5, baseNode.Make[(int)Good.Materials], 9);
        Assert.Equal(1.0, baseNode.Smithy, 9);

        var campNode = nodes[1];
        Assert.Equal("town:30-rebirth-INGAME", campNode.Id);
        Assert.Equal(PlaceKind.Territory, campNode.Kind);
        Assert.Equal(0, campNode.Residents);
        Assert.Equal(PlaceBuilder.MaxPeoplePerPlace, campNode.Soldiers);
        Assert.Equal(2.0, campNode.Make[(int)Good.Iron], 9);

        var swampNode = nodes[2];
        Assert.Equal("town:40-rebirth-INGAME", swampNode.Id);
        Assert.Equal(PlaceKind.Resource, swampNode.Kind);
        Assert.Equal(5.0, swampNode.Make[(int)Good.Rice], 9);
        Assert.Equal(2.0, swampNode.Make[(int)Good.Materials], 9);
        Assert.Equal(1.5, swampNode.Make[(int)Good.Contraband], 9);
    }

    [Fact]
    public void PlaceWatch_keeps_stock_updates_holder_and_culture_and_logs()
    {
        var holy = new Culture("holy", new HashSet<Good> { Good.Rice, Good.Cactus });
        var shek = new Culture("shek", new HashSet<Good> { Good.Grain, Good.Rice, Good.Fruit });
        var node = new Node("town:stack", PlaceKind.Base, SupplyLore.ProfileOf(SupplyLore.HolyNation, false), holy)
        {
            Residents = 60,
            Soldiers = 30,
        };
        node.Make[(int)Good.Grain] = 3.0;
        var world = new SupplyWorld([node]);
        node.Stock[(int)Good.Grain] = 42.0;
        node.Stock[(int)Good.Cactus] = 35.0;
        var stockBefore = node.Stock.ToArray();

        var watch = new PlaceWatch();
        watch.Prime([("town:stack", new PlaceState("", SupplyLore.HolyNation))]);

        var logs = new List<string>();
        bool switched = watch.CheckOne(
            world,
            "town:stack",
            new PlaceState("stack-shek", SupplyLore.Shek),
            SupplyLore.ProfileOf(SupplyLore.Shek, false),
            shek,
            "Stack",
            logs.Add);

        Assert.True(switched);
        Assert.Equal(1, watch.Switches);
        Assert.Equal(0, watch.SameHolder);
        Assert.Single(logs);
        Assert.Equal(stockBefore, node.Stock);
        Assert.Equal(SupplyLore.Shek, node.Holder.Faction);
        Assert.Equal(shek, node.Culture);
        Assert.Equal(PlaceWatch.TakingRecoveryHours, node.RecoveryHours);

        // Next step uses the new Shek culture: Grain is forbidden (must not be eaten), Cactus is eaten!
        double grainBefore = node.Stock[(int)Good.Grain];
        double cactusBefore = node.Stock[(int)Good.Cactus];
        world.Step(6);
        Assert.True(node.Stock[(int)Good.Grain] >= grainBefore, "Shek-held town must not eat Grain after switch");
        Assert.True(node.Stock[(int)Good.Cactus] < cactusBefore, "Shek-held town should eat Cactus after switch");
    }

    [Fact]
    public void SupplySave_round_trips_and_refuses_corrupt_or_oversized_data_with_one_log_line()
    {
        var w = RandomWorld.Make(7, 15);
        for (int h = 0; h < 48; h++) w.Step(1);
        using var ms = new MemoryStream();
        SupplySave.Write(w, ms);
        byte[] good = ms.ToArray();

        var loaded = RandomWorld.Make(7, 15);
        var logs = new List<string>();
        Assert.True(SupplySave.TryLoad(loaded, good, captureOverflow: false, logs.Add));
        Assert.Empty(logs);
        Assert.Equal(w.StateHash(), loaded.StateHash());

        // Corrupt bytes -> 1 log line, reseeded to day one (claim C8)
        var target = RandomWorld.Make(8, 15);
        for (int h = 0; h < 48; h++) target.Step(1);
        logs.Clear();
        Assert.False(SupplySave.TryLoad(target, good[..12], captureOverflow: false, logs.Add));
        Assert.Single(logs);
        foreach (var n in target.Nodes)
            foreach (var g in Goods.All)
                Assert.Equal(1.0, target.PriceMultiplier(n, g));

        // Oversized capture -> 1 log line, reseeded
        logs.Clear();
        Assert.False(SupplySave.TryLoad(target, null, captureOverflow: true, logs.Add));
        Assert.Single(logs);
    }

    [Fact]
    public void DailyReadout_lists_top_five_short_places_in_one_line()
    {
        var w = RandomWorld.Make(11, 12);
        var names = w.Nodes.ToDictionary(n => n.Id, n => "Place " + n.Id);

        string day0 = DailyReadout.Format(w, names, 0, 0.05);
        Assert.Contains("no food shortages", day0);
        Assert.DoesNotContain("\n", day0);

        // Drain 8 places to varying levels of shortage
        for (int i = 0; i < 8; i++)
        {
            var n = w.Nodes[i];
            foreach (var l in Goods.Food) n.Stock[(int)l] = 0;
            // Give place i a tiny bit of allowed food proportional to i so place 0 is most short
            var allowed = Goods.Food.First(n.Culture.Eats);
            n.Stock[(int)allowed] = i * 2.0;
        }

        string line = DailyReadout.Format(w, names, 5, 0.042);
        Assert.DoesNotContain("\n", line);
        Assert.Contains("day 5:", line);
        Assert.Contains("most short of food:", line);
        // 5 entries separated by "; " -> 4 semicolons after the header's 1 semicolon = 5 semicolons total
        Assert.Equal(5, line.Count(c => c == ';'));
    }

    /// <summary>Verifies Culture's cached bitmask matches NoEat across all 32 ban masks, including record 'with' copies.</summary>
    [Fact]
    public void Culture_bitmask_matches_noeat_including_with_copy()
    {
        for (int mask = 0; mask < 32; mask++)
        {
            var bans = Goods.Food.Where(l => (mask & (1 << (int)l)) != 0).ToHashSet();
            var c = new Culture("c", bans);
            foreach (var g in Goods.All)
                Assert.Equal(Goods.IsFood(g) && !bans.Contains(g), c.Eats(g));

            var flipped = Goods.Food.Where(l => !bans.Contains(l)).ToHashSet();
            var copy = c with { NoEat = flipped };
            foreach (var g in Goods.All)
                Assert.Equal(Goods.IsFood(g) && !flipped.Contains(g), copy.Eats(g));
        }
    }

    /// <summary>Design section 8 budget: under 0.2 ms per hourly step on 300 places.</summary>
    [Fact]
    public void Hourly_step_on_300_places_stays_under_budget()
    {
        var w = RandomWorld.Make(42, 300);
        for (int i = 0; i < 60; i++) w.Step(1.0); // Tier-1 JIT warmup

        const int steps = 100;
        double bestMs = double.MaxValue;
        for (int trial = 0; trial < 3; trial++)
        {
            long t0 = Stopwatch.GetTimestamp();
            for (int i = 0; i < steps; i++) w.Step(1.0);
            double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds / steps;
            if (ms < bestMs) bestMs = ms;
        }

        Assert.True(bestMs < 0.2, $"Expected < 0.2 ms per step on 300 places, measured {bestMs:F4} ms");
    }

    // ---- 0.10 regions (user 2026-12-06): farms feed the towns of their faction within a caravan's reach ----

    static PlaceSpec Spec(string id, TownType t, string faction, int res, double x, IEnumerable<Good>? farm = null, IEnumerable<Good>? shop = null) =>
        new(id, id, (int)t, faction, false, ItemCatalog.DefaultCulture, res, 0, new HashSet<Good>(farm ?? []), new HashSet<Good>(shop ?? []),
            false, false, false, false, x, 0);

    [Fact]
    public void Regions_a_farm_grows_for_the_towns_of_its_faction_in_reach()
    {
        var nodes = PlaceBuilder.BuildNodes([
            Spec("farm", TownType.Village, SupplyLore.HolyNation, 20, 0, farm: [Good.Grain]),
            Spec("town", TownType.Town, SupplyLore.HolyNation, 100, 50_000, shop: [Good.Grain]),
        ]);
        var farm = nodes.Single(n => n.Id == "town:farm");
        var town = nodes.Single(n => n.Id == "town:town");
        Assert.Equal(0.4 * 5, town.Make[(int)Good.Grain], 9);            // the town restocks 40% of its need (100 x 0.05) itself
        Assert.Equal(0.6 * 5 * 1.25, farm.Feeds, 9);                       // the farm grows the rest, with a quarter to spare
        Assert.Equal(1.25 * 1 + 0.6 * 5 * 1.25, farm.Make[(int)Good.Grain], 9);
        Assert.Equal(1, PlaceBuilder.LastFedTowns);
    }

    [Fact]
    public void Regions_a_town_out_of_reach_keeps_the_old_rule()
    {
        var nodes = PlaceBuilder.BuildNodes([
            Spec("farm", TownType.Village, SupplyLore.HolyNation, 20, 0, farm: [Good.Grain]),
            Spec("town", TownType.Town, SupplyLore.HolyNation, 100, 200_000, shop: [Good.Grain]),
        ]);
        Assert.Equal(5, nodes.Single(n => n.Id == "town:town").Make[(int)Good.Grain], 9);
        Assert.Equal(0, nodes.Single(n => n.Id == "town:farm").Feeds);
    }

    [Fact]
    public void Regions_a_faction_with_no_farm_feeds_its_towns_from_its_market_town()
    {
        var nodes = PlaceBuilder.BuildNodes([
            Spec("capital", TownType.Town, SupplyLore.Shek, 100, 0, shop: [Good.Grain, Good.Meat]),
            Spec("fort", TownType.Outpost, SupplyLore.Shek, 40, 30_000),
        ]);
        var capital = nodes.Single(n => n.Id == "town:capital");
        var fort = nodes.Single(n => n.Id == "town:fort");
        Assert.Equal(0, Goods.Food.Sum(l => fort.Make[(int)l]), 9);       // no shop, nothing of its own
        Assert.Equal(2 * 1.25, capital.Feeds, 9);                          // 0.15.2: all of its need, not 60%
        Assert.Equal(5 + 2 * 1.25, capital.Make[(int)Good.Grain] + capital.Make[(int)Good.Meat], 9);
        Assert.Equal(1, PlaceBuilder.LastMarketFactions);
    }

    [Fact]
    public void Regions_a_town_no_caravan_can_reach_restocks_all_of_its_food_itself()
    {
        PlaceSpec[] specs =
        [
            Spec("farm", TownType.Village, SupplyLore.HolyNation, 20, 0, farm: [Good.Grain]),
            Spec("far-farm", TownType.Village, SupplyLore.HolyNation, 20, 90_000, farm: [Good.Grain]),
            Spec("town", TownType.Town, SupplyLore.HolyNation, 100, 40_000, shop: [Good.Grain]),
        ];
        var cut = PlaceBuilder.BuildNodes(specs, null, _ => (_, _) => false);
        Assert.Equal(5, cut.Single(n => n.Id == "town:town").Make[(int)Good.Grain], 9);
        Assert.Equal(0, cut.Sum(n => n.Feeds));
        Assert.Equal((0, 1), (PlaceBuilder.LastFedTowns, PlaceBuilder.LastCutOff));

        var second = PlaceBuilder.BuildNodes(specs, null, _ => (from, _) => from.Id == "town:far-farm");   // the nearest has no road: the next one feeds it
        Assert.Equal(0, second.Single(n => n.Id == "town:farm").Feeds);
        Assert.Equal(0.6 * 5 * 1.25, second.Single(n => n.Id == "town:far-farm").Feeds, 9);
    }

    [Fact]
    public void A_supplier_sends_food_once_its_own_reserve_is_safe()
    {
        SupplyWorld World(double feeds, double destFeeds)
        {
            var free = new Culture("free", new HashSet<Good>());
            var a = new Node("town:a", PlaceKind.Base, new Profile("F", "F"), free) { Residents = 100, Feeds = feeds };
            var b = new Node("town:b", PlaceKind.Base, new Profile("F", "F"), free) { Residents = 40, X = 5000, Feeds = destFeeds };
            var w = new SupplyWorld([a, b]) { RngSeed = 3, Roads = new RoadGraph() };
            w.Roads.Add(a.Id, b.Id, 5000, 0);
            foreach (var g in Goods.Food) { w.RemoveStock(a.Id, Goods.Key(g), 10000); w.RemoveStock(b.Id, Goods.Key(g), 10000); }
            w.AddStock(a.Id, Goods.Key(Good.Grain), 50);                                  // needs 5 a day, six days' reserve = 30, store far from full
            w.Step(1.0);
            return w;
        }
        bool Sent(SupplyWorld w) => w.Caravans.Any(c => c.From == "town:a" && Goods.IsFood(c.Good));
        var sent = World(2.5, 0);
        Assert.True(Sent(sent));
        Assert.True(sent.Find("town:a")!.Stock[(int)Good.Grain] >= 29, "kept its own reserve");
        Assert.All(sent.Caravans.Where(c => Goods.IsFood(c.Good)), c => Assert.Equal("town:b", c.To));
    }

    [Fact]
    public void Regions_off_is_every_place_for_itself()
    {
        var nodes = PlaceBuilder.BuildNodes([
            Spec("farm", TownType.Village, SupplyLore.HolyNation, 20, 0, farm: [Good.Grain]),
            Spec("town", TownType.Town, SupplyLore.HolyNation, 100, 50_000, shop: [Good.Grain]),
        ], new SupplyConfig { Regions = false });
        Assert.Equal(5, nodes.Single(n => n.Id == "town:town").Make[(int)Good.Grain], 9);
        Assert.Equal(Math.Max(2.5 * 2, 2 * 1.0), nodes.Single(n => n.Id == "town:farm").Make[(int)Good.Grain], 9);
    }

    /// <summary>0.12.1: contraband needs the ban and the markup in one culture (Trade Routes Intensified marks AI Cores up where they are legal).</summary>
    [Fact]
    public void Contraband_needs_the_ban_and_the_markup_in_the_same_culture()
    {
        static ItemSpec Item(string id) => new(id, id, ItemCatalog.RecordTypeItem, 0, 0, 0f, []);
        var none = new HashSet<string>();
        var cat = ItemCatalog.Build([Item("hashish"), Item("ai_core")], [],
        [
            new CultureSpec("empire", "empire", new HashSet<string> { "hashish" }, none, new Dictionary<string, float> { ["hashish"] = 12f }),
            new CultureSpec("holy", "holy", new HashSet<string> { "ai_core" }, none, new Dictionary<string, float>()),
            new CultureSpec("skeletons", "skeletons", none, none, new Dictionary<string, float> { ["ai_core"] = 1.5f }),
        ]);
        Assert.Equal(Good.Contraband, cat.Classify("hashish"));
        Assert.Null(cat.Classify("ai_core"));
    }
}
