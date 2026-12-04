// PZA's Supply Lines: PlayerBaseSync tests (auto-joining player outposts, skipping placed-town twins, C2 ledger conservation). Author: PZA. Licence: GPLv3 or later.
using PZA.SupplyLines;
using Xunit;

namespace PZA.SupplyLines.Tests;

public class PlayerBaseSyncTests
{
    static readonly Profile Uc = new("United Cities", "UC");
    static readonly Culture Plain = new("plain", new HashSet<Good>());

    sealed class FakeBaseHost(List<PlayerTownView> towns) : IPlayerBaseHost
    {
        public IEnumerable<PlayerTownView> PlayerTowns() => towns;
    }

    [Fact]
    public void AutoDetectsPlayerOutpostsSkipsTwinsAndPreservesLedgers()
    {
        var hub = new Node("town:hub", PlaceKind.Base, Uc, Plain) { Residents = 30, Soldiers = 15, X = 0, Z = 0 };
        var world = new SupplyWorld([hub]);
        world.Roads = new RoadGraph();
        var names = new Dictionary<string, string>(StringComparer.Ordinal) { [hub.Id] = "The Hub" };

        var towns = new List<PlayerTownView>
        {
            new(1, "The Hub Twin", 0, 0, IsTwin: true, Residents: 5, Soldiers: 2),
            new(2, "Wind Nation", 4000, 0, IsTwin: false, Residents: 12, Soldiers: 6),
        };
        var host = new FakeBaseHost(towns);
        var sync = new PlayerBaseSync();
        var logs = new List<string>();

        int joined = sync.Sync(world, host, names, logs.Add);
        Assert.Equal(1, joined);
        Assert.Equal(1, sync.JoinedTotal);
        Assert.Null(world.Find("player:1")); // twin skipped
        var outpost = world.Find("player:2");
        Assert.NotNull(outpost);
        Assert.True(outpost!.IsPlayerBase);
        Assert.Equal("Wind Nation", names["player:2"]);
        Assert.NotNull(world.Roads.FindEdge(hub.Id, outpost.Id));
        Assert.Single(logs);

        // Second sync with updated population does not re-log or duplicate
        towns[1] = towns[1] with { Residents = 20, Name = "Wind City" };
        Assert.Equal(0, sync.Sync(world, host, names, logs.Add));
        Assert.Equal(20, outpost.Residents);
        Assert.Equal("Wind City", names["player:2"]);
        Assert.Single(logs);

        Assert.True(world.MoneyLedgerError() <= SupplyWorld.LedgerTolerance);
        foreach (var g in Goods.All)
            Assert.True(world.LedgerError(g) <= SupplyWorld.LedgerTolerance);
    }
}
