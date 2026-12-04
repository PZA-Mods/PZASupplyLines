// PZA's Supply Lines: organic ruin rebuilding tests (Materials-funded repair, Territory -> Resource upgrade, C2 conservation). Author: PZA. Licence: GPLv3 or later.
using PZA.SupplyLines;
using PZA.SupplyLines.Meitou.Game;
using Xunit;

namespace PZA.SupplyLines.Tests;

public class RuinRebuilderTests
{
    static readonly Profile Shek = new("Shek Kingdom", "Shek");
    static readonly Profile Nobody = new("", "");
    static readonly Culture Plain = new("plain", new HashSet<Good>());

    sealed class FakeRuinHost : IRuinHost
    {
        public readonly Dictionary<string, int> Ruins = new(StringComparer.Ordinal);
        public int RepairCalls;

        public int CountRuinedBuildings(string nodeId) => Ruins.GetValueOrDefault(nodeId);

        public bool RepairNextBuilding(string nodeId, string holderFaction)
        {
            if (Ruins.GetValueOrDefault(nodeId) <= 0) return false;
            Ruins[nodeId]--;
            RepairCalls++;
            return true;
        }
    }

    [Fact]
    public void HeldRuinConsumesMaterialsRepairsDailyAndUpgradesToResource()
    {
        var ruin = new Node("town:shek_ruins", PlaceKind.Territory, Shek, Plain) { Residents = 0, Soldiers = 4 };
        var world = new SupplyWorld([ruin]);
        var host = new FakeRuinHost();
        host.Ruins[ruin.Id] = 2;

        // Deliver enough materials for 2 repairs
        world.AddStock(ruin.Id, "materials", 20.0);
        var rebuilder = new RuinRebuilder { MaterialsPerBuilding = 10.0, CooldownHours = 24.0 };

        // Day 1: repairs first building, respects 24h cooldown
        Assert.Equal(1, rebuilder.Step(world, host));
        Assert.Equal(1, host.Ruins[ruin.Id]);
        Assert.Equal(PlaceKind.Territory, ruin.Kind);
        Assert.Contains(world.Events, e => e.Key == "ruin_repaired" && e.Node == ruin.Id);

        // Cooldown blocks immediate second repair even if materials remain
        Assert.Equal(0, rebuilder.Step(world, host));

        // Advance 24h + top up materials -> repairs last building and upgrades Territory -> Resource
        world.Step(24.0);
        world.AddStock(ruin.Id, "materials", 12.0);
        Assert.Equal(1, rebuilder.Step(world, host));
        Assert.Equal(0, host.Ruins[ruin.Id]);
        Assert.Equal(PlaceKind.Resource, ruin.Kind);
        Assert.True(ruin.Residents >= rebuilder.RebuiltMinResidents);
        Assert.Contains(world.Events, e => e.Key == "settlement_rebuilt" && e.Node == ruin.Id);

        // Composer & TWR map settlement_rebuilt cleanly
        var rebuiltEv = world.Events.First(e => e.Key == "settlement_rebuilt");
        Assert.NotNull(ComposerLink.Map(rebuiltEv));
        Assert.NotNull(WastelandLink.Map(rebuiltEv));

        foreach (var g in Goods.All)
            Assert.True(world.LedgerError(g) <= SupplyWorld.LedgerTolerance, $"Ledger off for {g}");
    }

    [Fact]
    public void BesiegedOrUnownedRuinNeverRepairs()
    {
        var besieged = new Node("town:tiny", PlaceKind.Territory, Shek, Plain) { Besieged = true };
        var unowned = new Node("town:outpost", PlaceKind.Territory, Nobody, Plain);
        var world = new SupplyWorld([besieged, unowned]);
        world.AddStock(besieged.Id, "materials", 30.0);
        world.AddStock(unowned.Id, "materials", 30.0);

        var host = new FakeRuinHost();
        host.Ruins[besieged.Id] = 2;
        host.Ruins[unowned.Id] = 2;

        var rebuilder = new RuinRebuilder { MaterialsPerBuilding = 10.0 };
        Assert.Equal(0, rebuilder.Step(world, host));
        Assert.Equal(0, host.RepairCalls);
    }
}
