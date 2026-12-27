// PZA's Supply Lines: caravans keep out of their faction's no-go zones (0.14.0). Author: PZA. Licence: GPLv3 or later.
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Gameplay;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Population;
using PZA.SupplyLines.Meitou.Game;

namespace PZA.SupplyLines.Tests;

public class NoGoZonesTests
{
    /// <summary>A hive village with contraband and rice to spare, and an empty holy town.</summary>
    static SupplyWorld World(string townHolder = "Holy")
    {
        var free = new Culture("free", new HashSet<Good>());
        var strict = new Culture("strict", new HashSet<Good>(), contrabandIllegal: true, contrabandMarkup: 6.0);
        var hive = new Node("town:hive", PlaceKind.Resource, new Profile("Hive", "Hive"), free) { Residents = 20 };
        hive.Make[(int)Good.Contraband] = 6;
        hive.Make[(int)Good.Rice] = 12;
        var town = new Node("town:holy", PlaceKind.Base, new Profile(townHolder, townHolder), strict) { Residents = 120, Soldiers = 20, X = 4000 };
        var w = new SupplyWorld([hive, town]) { RngSeed = 11, Roads = new RoadGraph() };
        w.Roads.Add(hive.Id, town.Id, 4000, 0);
        return w;
    }

    static (int Vans, int Smugglers) Trips(SupplyWorld w, int hours = 480)
    {
        var seen = new Dictionary<long, bool>();
        for (int h = 0; h < hours; h++)
        {
            w.Step(1.0);
            foreach (var c in w.Caravans) if (c.From == "town:hive") seen[c.Id] = c.Smuggler;
        }
        return (seen.Values.Count(s => !s), seen.Values.Count(s => s));
    }

    [Fact]
    public void Nobody_is_sent_into_a_no_go_zone()
    {
        var before = Trips(World());
        Assert.True(before.Vans > 0 && before.Smugglers > 0, $"{before}");             // the same world does trade without the rule

        var w = World();
        w.IsNoGo = (faction, place) => faction == "Hive" && place == "town:holy";
        Assert.Equal((0, 0), Trips(w));

        var other = World();
        other.IsNoGo = (faction, place) => faction == "Holy" && place == "town:holy";  // someone else's zone
        Assert.Equal(before, Trips(other));
    }

    [Fact]
    public void A_factions_own_town_is_never_off_limits()
    {
        var w = World("Hive");
        w.IsNoGo = (_, _) => true;
        Assert.True(Trips(w).Vans > 0);
    }

    [Fact]
    public void A_caravan_already_on_its_way_turns_back()
    {
        var w = World();
        var middle = new Node("town:mid", PlaceKind.Base, new Profile("Mid", "Mid"), new Culture("free", new HashSet<Good>())) { X = 2000 };
        var hive = w.Find("town:hive")!;
        var holy = w.Find("town:holy")!;
        w = new SupplyWorld([hive, middle, holy]) { RngSeed = 11, Roads = new RoadGraph() };
        w.Roads.Add(hive.Id, middle.Id, 40_000, 0);
        w.Roads.Add(middle.Id, holy.Id, 40_000, 0);
        Caravan? c = null;
        for (int h = 0; h < 480 && c == null; h++) { w.Step(1.0); c = w.Caravans.FirstOrDefault(x => x.From == hive.Id && x.To == holy.Id && x.Hop == 0); }
        Assert.NotNull(c);
        w.IsNoGo = (faction, place) => faction == "Hive" && place == "town:holy";       // an old save, or the setting switched on
        for (int h = 0; h < 480 && w.Caravans.Contains(c); h++) { w.Step(1.0); Assert.False(!c.Returning && c.Hop >= 1, "walked on past the middle town"); }
        Assert.True(c.Returning);
        foreach (var g in Goods.All) Assert.True(w.LedgerError(g) <= SupplyWorld.LedgerTolerance, $"ledger off for {g}");
    }

    /// <summary>Kenshi's own data: Blister Hill is in the Western Hive's no-go zones, and not in the Holy Nation's.</summary>
    [Fact]
    public void Western_hive_keeps_out_of_blister_hill()
    {
        const string steamDefault = @"C:\Program Files (x86)\Steam\steamapps\common\Kenshi";
        var install = GameInstall.IsValid(steamDefault) ? GameInstall.Open(steamDefault) : GameInstall.Locate();
        Assert.NotNull(install);
        var db = GameDatabase.Load(LoadOrder.BaseGame(install));
        var levels = WorldBoot.LoadLevels(install, db);
        var data = PopulationData.Create(db, levels.Towns().ToList(), biomes: BiomeMap.Create(db, WeatherAreas.Load(install)));
        var (specs, names) = PlaceReader.Read(data, ItemCatalog.FromDatabase(db));
        var w = new SupplyWorld(PlaceBuilder.BuildNodes(specs));
        string hill = names.First(n => n.Value == "Blister Hill").Key;
        var zones = new NoGoZones(data, w);
        Assert.True(zones.Contains("18000-gamedata.base", hill));                       // Western Hive
        Assert.False(zones.Contains("1083-gamedata.base", hill));                       // the Holy Nation
        Assert.False(zones.Contains("nobody", hill));
        Assert.False(zones.Contains("18000-gamedata.base", "town:nowhere"));
    }

    /// <summary>0.15.2, Kenshi's own data: towns whose shopkeepers come from their faction's residents have a food shop.</summary>
    [Fact]
    public void Towns_with_their_factions_shopkeepers_have_food_shops()
    {
        const string steamDefault = @"C:\Program Files (x86)\Steam\steamapps\common\Kenshi";
        var install = GameInstall.IsValid(steamDefault) ? GameInstall.Open(steamDefault) : GameInstall.Locate();
        Assert.NotNull(install);
        var db = GameDatabase.Load(LoadOrder.BaseGame(install));
        var levels = WorldLevelData.LoadBaseGame(install);
        var data = PopulationData.Create(db, levels.Towns().ToList(), biomes: BiomeMap.Create(db, WeatherAreas.Load(install)));
        var (specs, _) = PlaceReader.Read(data, ItemCatalog.FromDatabase(db));
        foreach (var name in new[] { "Mongrel", "Squin", "Bad Teeth", "Flats Lagoon" })
            Assert.True(specs.Where(s => s.Name == name).Any(s => s.ShopFoodLines.Count > 0), $"{name}: no food shop read");
    }
}
