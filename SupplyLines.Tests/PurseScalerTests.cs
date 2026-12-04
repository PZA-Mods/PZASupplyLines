// PZA's Supply Lines: PurseScaler tests (shop restock scaling, mid-day preservation, daily NPC wages, player invariance). Author: PZA. Licence: GPLv3 or later.
using PZA.SupplyLines;
using Xunit;

namespace PZA.SupplyLines.Tests;

public class PurseScalerTests
{
    static readonly Profile Uc = new("United Cities", "UC");
    static readonly Culture Plain = new("plain", new HashSet<Good>());

    sealed class FakePurseHost : IPurseHost
    {
        public readonly List<SquadPurseView> Items = [];
        public readonly Dictionary<int, long> Updated = [];

        public IEnumerable<SquadPurseView> Squads() => Items;

        public void SetMoney(int squadId, long cats)
        {
            Updated[squadId] = cats;
            for (int i = 0; i < Items.Count; i++)
                if (Items[i].SquadId == squadId)
                    Items[i] = Items[i] with { Money = cats };
        }
    }

    [Fact]
    public void ShopPurseScalesOnlyOnRestockAndNeverClobbersMidDayTrades()
    {
        var hub = new Node("town:heft", PlaceKind.Base, Uc, Plain) { Residents = 40, Soldiers = 20 };
        var world = new SupplyWorld([hub]);
        // Make hub prosperous -> ShopPurseMultiplier > 1.0
        world.RecordPlayerTradeMoney(hub.Id, 120_000);
        double mult = world.ShopPurseMultiplier(hub);
        Assert.True(mult > 1.2);

        var host = new FakePurseHost();
        host.Items.Add(new SquadPurseView(10, hub.Id, IsPlayer: false, IsShop: true, Money: 10_000, NextRestockTick: 1000));
        var scaler = new PurseScaler();

        // Initial fill scales purse up
        Assert.Equal(1, scaler.Step(world, host));
        long scaled = host.Updated[10];
        Assert.Equal((long)Math.Round(10_000 * mult, MidpointRounding.AwayFromZero), scaled);

        // Player sells gear to shop mid-day -> shop purse drops to 4,200; same NextRestockTick must NOT clobber it
        host.Items[0] = host.Items[0] with { Money = 4_200 };
        host.Updated.Clear();
        Assert.Equal(0, scaler.Step(world, host));
        Assert.Equal(4_200, host.Items[0].Money);

        // Next restock tick advances -> scales fresh restock purse
        host.Items[0] = host.Items[0] with { Money = 10_000, NextRestockTick = 2000 };
        Assert.Equal(1, scaler.Step(world, host));
        Assert.Equal(scaled, host.Items[0].Money);
    }

    [Fact]
    public void DailyWagesScaleProsperousShoppersAndNeverTouchPlayerSquads()
    {
        var hub = new Node("town:heft", PlaceKind.Base, Uc, Plain) { Residents = 40, Soldiers = 20 };
        var world = new SupplyWorld([hub]);
        world.RecordPlayerTradeMoney(hub.Id, 150_000);

        var host = new FakePurseHost();
        host.Items.Add(new SquadPurseView(1, hub.Id, IsPlayer: true, IsShop: false, Money: 5000, NextRestockTick: 0));
        host.Items.Add(new SquadPurseView(2, hub.Id, IsPlayer: false, IsShop: false, Money: 1000, NextRestockTick: 0));

        var scaler = new PurseScaler();
        Assert.Equal(1, scaler.Step(world, host));
        Assert.Equal(5000, host.Items[0].Money); // player untouched
        Assert.True(host.Items[1].Money > 1000, "Prosperous town NPC shopper should get higher daily purse");

        // Same day: does not re-scale NPC squad
        long afterDay0 = host.Items[1].Money;
        Assert.Equal(0, scaler.Step(world, host));
        Assert.Equal(afterDay0, host.Items[1].Money);

        // Next day: SquadWages resets NPC to 1000 -> scaler boosts it again
        world.Step(24.0);
        host.Items[1] = host.Items[1] with { Money = 1000 };
        Assert.Equal(1, scaler.Step(world, host));
        Assert.True(host.Items[1].Money > 1000);
    }
}
