// PZA's Supply Lines: Layer 4 tests (town treasuries, wages, conserved trade money, save v3, player bases, Moonscript readout). Author: PZA. Licence: GPLv3 or later.
using PZA.SupplyLines;
using PZA.SupplyLines.Meitou;
using PZA.SupplyLines.Meitou.Game;
using Xunit;

namespace PZA.SupplyLines.Tests;

[Collection("EconomyApi")]
public class MoneyAndBaseTests
{
    static readonly Profile Uc = new("United Cities", "UC");
    static readonly Profile Shek = new("Shek Kingdom", "Shek");
    static readonly Culture Plain = new("plain", new HashSet<Good>());

    [Fact]
    public void DayOnePurseIsVanillaAndWagesDrainConservedTreasury()
    {
        var hub = new Node("town:heft", PlaceKind.Base, Uc, Plain) { Residents = 50, Soldiers = 40 };
        var world = new SupplyWorld([hub]);

        Assert.Equal(1.0, world.ShopPurseMultiplier(hub), 9);
        Assert.Equal(world.TargetTreasury(hub), hub.Treasury, 9);
        Assert.True(world.MoneyLedgerError() <= SupplyWorld.LedgerTolerance);

        double start = hub.Treasury;
        world.Step(24 * 5);
        Assert.True(hub.Treasury < start, "Wages and civic maintenance should drain treasury");
        Assert.True(world.ShopPurseMultiplier(hub) < 1.0, "Starved treasury should lower shop purse multiplier");
        Assert.True(world.ShopPurseMultiplier(hub) >= world.Cfg.ShopPurseMin);
        Assert.True(world.MoneyLedgerError() <= SupplyWorld.LedgerTolerance);
    }

    [Fact]
    public void CaravanAndPlayerTradesConserveMoneyAndRoundTripSaveV3()
    {
        var seller = new Node("town:farm", PlaceKind.Base, Uc, Plain) { Residents = 20, Soldiers = 5, X = 0, Z = 0 };
        seller.Make[(int)Good.Grain] = 15.0;
        var buyer = new Node("town:admag", PlaceKind.Base, Shek, Plain) { Residents = 40, Soldiers = 20, X = 2000, Z = 0 };
        var world = new SupplyWorld([seller, buyer]);
        var roads = new RoadGraph();
        roads.Add(seller.Id, buyer.Id, 2000, 0.0);
        world.Roads = roads;

        // Give seller big surplus and buyer shortage so peaceful inter-bloc trade runs
        seller.Stock[(int)Good.Grain] = world.Cap(seller, Good.Grain);
        world.Opening[(int)Good.Grain] += world.Cap(seller, Good.Grain) - world.FoodTarget(seller);
        double drain = buyer.Stock[(int)Good.Grain] * 0.85;
        buyer.Stock[(int)Good.Grain] -= drain;
        world.Used[(int)Good.Grain] += drain;

        // Player buys from buyer (+cats) and sells to seller (-cats)
        world.RecordPlayerTradeMoney(buyer.Id, 5000);
        world.RecordPlayerTradeMoney(seller.Id, -1500);
        Assert.True(world.ShopPurseMultiplier(buyer) >= 1.0);

        for (int h = 0; h < 72; h++) world.Step(1.0);
        Assert.True(world.MoneyLedgerError() <= SupplyWorld.LedgerTolerance);

        // Save v3 round-trip preserves exact state hash and money ledger
        ulong hashBefore = world.StateHash();
        using var ms = new MemoryStream();
        world.Write(ms);
        ms.Position = 0;

        var copy = new SupplyWorld([
            new Node("town:farm", PlaceKind.Base, Uc, Plain) { Residents = 20, Soldiers = 5, X = 0, Z = 0 },
            new Node("town:admag", PlaceKind.Base, Shek, Plain) { Residents = 40, Soldiers = 20, X = 2000, Z = 0 },
        ]);
        copy.Roads = roads;
        copy.Read(ms);
        Assert.Equal(hashBefore, copy.StateHash());
        Assert.True(copy.MoneyLedgerError() <= SupplyWorld.LedgerTolerance);
    }

    [Fact]
    public void PlayerBaseJoinsRoadGraphAndAppearsInSupplyReadout()
    {
        var hub = new Node("town:hub", PlaceKind.Base, Uc, Plain) { Residents = 30, Soldiers = 15, X = 0, Z = 0 };
        hub.Make[(int)Good.Grain] = 10.0;
        var world = new SupplyWorld([hub]);
        world.Roads = new RoadGraph();

        var outpost = world.RegisterPlayerBase("player:outpost_1", 3000, 0, residents: 12, soldiers: 6);
        Assert.True(outpost.IsPlayerBase);
        Assert.Equal("Player", outpost.Holder.Faction);
        Assert.NotNull(world.Roads.FindEdge(hub.Id, outpost.Id));
        Assert.Contains(world.Events, e => e.Key == "player_base_joined" && e.Node == outpost.Id);
        Assert.True(world.MoneyLedgerError() <= SupplyWorld.LedgerTolerance);
        foreach (var g in Goods.All)
            Assert.True(world.LedgerError(g) <= SupplyWorld.LedgerTolerance);

        // Moonscript /supply readout works cleanly against attached EconomyApi
        EconomyApi.Attach(world, new Dictionary<string, string> { [hub.Id] = "The Hub", [outpost.Id] = "My Outpost" });
        try
        {
            string line = MoonscriptLink.Readout(5);
            Assert.Contains("2 places", line);
            Assert.Equal(outpost.Treasury, EconomyApi.Treasury(outpost.Id), 6);
            Assert.Equal(1.0, EconomyApi.ShopPurseMultiplier(outpost.Id), 6);
        }
        finally
        {
            EconomyApi.Attach(null, null);
        }
    }
}
