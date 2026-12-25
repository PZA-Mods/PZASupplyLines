// PZA's Supply Lines: Layer 6 tests (siege lifecycle, raid shocks, lair clearing, DustlifeLink integration). Author: PZA. Licence: GPLv3 or later.
using PZA.SupplyLines;
using PZA.SupplyLines.Meitou.Game;
using Xunit;

namespace PZA.SupplyLines.Tests;

public class SiegeRaidTests
{
    static readonly Profile Uc = new("United Cities", "UC");
    static readonly Profile Raiders = new("Dust Bandits", "Dust Bandits");
    static readonly Culture Plain = new("plain", new HashSet<Good>());

    [Fact]
    public void SiegeStopsProductionDoublesArmsWearAndLiftsIntoSevenDayRecovery()
    {
        var town = new Node("town:bast", PlaceKind.Base, Uc, Plain) { Residents = 40, Soldiers = 50, X = 0, Z = 0 };
        town.Make[(int)Good.Grain] = 5.0;
        var neighbor = new Node("town:sho", PlaceKind.Base, Uc, Plain) { Residents = 20, Soldiers = 20, X = 5000, Z = 0 };
        var world = new SupplyWorld([town, neighbor]);
        var roads = new RoadGraph();
        roads.Add(town.Id, neighbor.Id, 5000, 0.05);
        world.Roads = roads;

        double armsBeforePeace = town.Stock[(int)Good.Arms];
        world.Step(24);
        double peaceArmsUsed = armsBeforePeace - town.Stock[(int)Good.Arms];

        Assert.True(world.SetBesieged(town.Id, true));
        Assert.False(world.SetBesieged(town.Id, true)); // idempotent
        Assert.Equal(1, world.Roads.Edges[0].HostileBandsNear);
        Assert.Contains(world.Events, e => e.Key == "siege_began" && e.Node == town.Id);

        double grainBeforeSiege = town.Stock[(int)Good.Grain];
        double armsBeforeSiege = town.Stock[(int)Good.Arms];
        world.Step(24);
        double siegeArmsUsed = armsBeforeSiege - town.Stock[(int)Good.Arms];

        // Production halted during siege and garrison arms wear is 2x
        Assert.True(town.Stock[(int)Good.Grain] < grainBeforeSiege);
        Assert.InRange(siegeArmsUsed, peaceArmsUsed * 1.95, peaceArmsUsed * 2.05);

        // Lifting siege triggers 7-day repair recovery
        Assert.True(world.SetBesieged(town.Id, false));
        Assert.Equal(world.Cfg.SiegeRecoveryHours, town.RecoveryHours, 6);
        Assert.Contains(world.Events, e => e.Key == "siege_lifted" && e.Node == town.Id);

        foreach (var g in Goods.All)
            Assert.True(world.LedgerError(g) <= SupplyWorld.LedgerTolerance, $"Ledger off for {g}");
    }

    [Fact]
    public void RaidShockPreservesLedgerTransfersLootAndSpikesPrices()
    {
        var farm = new Node("town:farm", PlaceKind.Base, Uc, Plain) { Residents = 40, Soldiers = 10 };
        var camp = new Node("town:camp", PlaceKind.Base, Raiders, Plain) { Residents = 10, Soldiers = 20 };
        var world = new SupplyWorld([farm, camp]);

        double priceBefore = world.PriceMultiplier(farm, Good.Grain);
        double campGrainBefore = camp.Stock[(int)Good.Grain];

        double lost = world.ApplyRaidShock(farm.Id, camp.Id, 0.30, Raiders.Faction);
        Assert.True(lost > 0);
        Assert.True(farm.RecoveryHours >= world.Cfg.RaidRecoveryHours);
        Assert.True(camp.Stock[(int)Good.Grain] > campGrainBefore, "Raider camp should receive looted grain (no roads: at once)");
        Assert.True(world.PriceMultiplier(farm, Good.Grain) > priceBefore, "Raid should spike food price at raided town");
        Assert.Contains(world.Events, e => e.Key == "town_raided" && e.Node == farm.Id && e.OtherNode == camp.Id);

        // NaN / negative / unknown node are safe no-ops
        Assert.Equal(0, world.ApplyRaidShock(farm.Id, null, double.NaN));
        Assert.Equal(0, world.ApplyRaidShock(farm.Id, null, -0.5));
        Assert.Equal(0, world.ApplyRaidShock("town:missing", null, 0.2));

        foreach (var g in Goods.All)
            Assert.True(world.LedgerError(g) <= SupplyWorld.LedgerTolerance, $"Ledger off for {g}");
    }

    static class MockDustlifeShock
    {
        public const int Version = 2;
        public static bool Active => true;
        public static long Generation => 1;
        public static bool BesiegedFlag = true;
        public static bool EmitRaid = true;

        public static IReadOnlyList<IReadOnlyDictionary<string, object>> Places() =>
            [new Dictionary<string, object> { ["Node"] = "town:frontier", ["Besieged"] = BesiegedFlag }];

        public static IReadOnlyList<IReadOnlyDictionary<string, object>> News(long sinceSeq) =>
            !EmitRaid ? [] : [.. new[] { ("raid", "Dust Bandits"), ("siege_begin", "Dust Bandits"), ("overrun", "") }
                .Select((e, i) => new Dictionary<string, object> { ["Seq"] = i + 1L, ["Key"] = e.Item1, ["Node"] = "town:frontier", ["Faction"] = e.Item2 })
                .Where(d => (long)d["Seq"] > sinceSeq)];
    }

    [Fact]
    public void DustlifeSyncDrivesSiegeRecoveryRaidShockAndClearLairLowersRisk()
    {
        var frontier = new Node("town:frontier", PlaceKind.Base, Uc, Plain) { Residents = 30, Soldiers = 20, X = 0, Z = 0 };
        var hub = new Node("town:hub", PlaceKind.Base, Uc, Plain) { Residents = 30, Soldiers = 20, X = 2000, Z = 0 };
        var lair = new Node("town:lair", PlaceKind.Lair, Raiders, Plain) { X = 1000, Z = 0 };
        var world = new SupplyWorld([frontier, hub, lair]);
        var roads = new RoadGraph();
        roads.Add(frontier.Id, hub.Id, 2000, 0.05).LairsNear = 2;
        world.Roads = roads;

        MockDustlifeShock.BesiegedFlag = true;
        MockDustlifeShock.EmitRaid = false;
        var link = new DustlifeLink(() => typeof(MockDustlifeShock));
        link.Sync(world);
        MockDustlifeShock.EmitRaid = true;

        double stockBefore = frontier.Stock[(int)Good.Grain];
        link.Sync(world);
        Assert.True(frontier.Besieged);
        Assert.Equal(1, link.RaidsApplied);
        Assert.True(frontier.Stock[(int)Good.Grain] < stockBefore, "Dustlife raid event must shock frontier stock");

        // Lift siege on next sync -> triggers 7-day recovery
        MockDustlifeShock.BesiegedFlag = false;
        link.Sync(world);
        Assert.False(frontier.Besieged);
        Assert.Equal(world.Cfg.SiegeRecoveryHours, frontier.RecoveryHours, 6);

        // Clearing nearby lair lowers road risk immediately
        double riskBefore = world.Roads.Risk(world.Roads.Edges[0], world.Cfg);
        Assert.Equal(1, world.ClearLair(lair.Id));
        Assert.True(world.Roads.Risk(world.Roads.Edges[0], world.Cfg) < riskBefore);
        Assert.Contains(world.Events, e => e.Key == "lair_cleared" && e.Node == lair.Id);

        // Composer & TWR map all Layer 6 events
        var siegeEv = world.Events.First(e => e.Key == "siege_began");
        var raidEv = world.Events.First(e => e.Key == "town_raided");
        Assert.NotNull(ComposerLink.Map(siegeEv));
        Assert.NotNull(ComposerLink.Map(raidEv));
        Assert.NotNull(WastelandLink.Map(siegeEv));
        Assert.NotNull(WastelandLink.Map(raidEv));

        foreach (var g in Goods.All)
            Assert.True(world.LedgerError(g) <= SupplyWorld.LedgerTolerance, $"Ledger off for {g}");
    }
}
