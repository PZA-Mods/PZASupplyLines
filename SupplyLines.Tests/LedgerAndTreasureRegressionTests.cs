using System.Reflection;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using Meitou.Simulation.Population;
using PZA.MeitouUi;
using PZA.SupplyLines.Meitou;
using PZA.SupplyLines.Meitou.Game;
using PZA.SupplyLines.Meitou.Ui;

namespace PZA.SupplyLines.Tests;

[CollectionDefinition("Ledger window", DisableParallelization = true)]
public sealed class LedgerWindowCollection;

[Collection("Ledger window")]
public sealed class LedgerAndTreasureRegressionTests : IDisposable
{
    static readonly PropertyInfo Player = typeof(PzaUi).GetProperty("Player")!;
    readonly object? previous = Player.GetValue(null);

    public void Dispose()
    {
        Player.SetValue(null, previous);
        EconomyApi.Attach(null, null);
        LedgerPublisher.Current();
    }

    static Node Attach(double treasury)
    {
        var hub = new Node("hub", PlaceKind.Base, SupplyLore.ProfileOf(SupplyLore.HolyNation, false),
            ItemCatalog.DefaultCulture) { Residents = 80 };
        EconomyApi.Attach(new SupplyWorld([hub]) { Roads = new RoadGraph() },
            new Dictionary<string, string> { [hub.Id] = "Hub" });
        hub.Treasury = treasury;
        return hub;
    }

    static UiBindings ClickRefresh()
    {
        SupplyLedgerWindow.OnEvent(new MyGuiEvent("pza.supplylines.ledger", "btnRefresh", "btnRefresh"));
        var b = new UiBindings();
        SupplyLedgerWindow.Bind(b);
        return b;
    }

    [Fact]
    public void Refresh_survives_the_next_bind_and_is_shared_with_the_server()
    {
        Player.SetValue(null, null);
        var hub = Attach(10);
        var old = LedgerPublisher.Current();
        hub.Treasury = 123;
        var b = ClickRefresh();
        Assert.Contains(b.Lists["lsTreasuries"], row => row.Caption.StartsWith("Hub: 123 cats", StringComparison.Ordinal));
        var fresh = LedgerPublisher.Current();
        Assert.NotSame(old, fresh);
        Assert.Contains(fresh!.Treasuries, line => line.StartsWith("Hub: 123 cats", StringComparison.Ordinal));
        SupplyLedgerWindow.Bind(b);
        Assert.Contains(b.Lists["lsTreasuries"], row => row.Caption.StartsWith("Hub: 123 cats", StringComparison.Ordinal));
    }

    sealed record Snapshot(object[] Extras);
    sealed record Session(Snapshot? CurrentSnapshot);
    sealed record Client(Session Session);

    [Fact]
    public void Joined_client_only_shows_the_remote_view()
    {
        Attach(10);
        var local = LedgerPublisher.Current();
        var remote = new LedgerView("Server", [], [], ["Sent"], [], [], []);
        Player.SetValue(null, new Client(new Session(new Snapshot([remote]))));
        Assert.Equal("Server", ClickRefresh().Text["lbHeader"]);
        Player.SetValue(null, new Client(new Session(null)));
        Assert.Contains(Strings.LedgerOnServer, ClickRefresh().Text["lbHeader"]);
        Assert.Same(local, LedgerPublisher.Current());
    }

    [Fact]
    public void Same_hour_edits_expire_and_reset_invalidates_even_without_an_intermediate_read()
    {
        var hub = Attach(10);
        long now = Environment.TickCount64;
        var before = LedgerPublisher.Read(now);
        hub.Treasury = 45;
        Assert.Same(before, LedgerPublisher.Read(now + 999));
        var later = LedgerPublisher.Read(now + 1000);
        Assert.Contains(later!.Treasuries, line => line.StartsWith("Hub: 45 cats", StringComparison.Ordinal));
        EconomyApi.Attach(null, null);
        Attach(99);
        Assert.Contains(LedgerPublisher.Read(now + 1001)!.Treasuries, line => line.StartsWith("Hub: 99 cats", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Concurrent_refreshes_and_reads_publish_complete_snapshots()
    {
        Attach(321);
        var expected = SupplyLedgerWindow.Build();
        await Task.WhenAll(Enumerable.Range(0, 4).Select(worker => Task.Run(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                var view = worker == 0 && i % 10 == 0 ? LedgerPublisher.RefreshNow() : LedgerPublisher.Current();
                Assert.Equal(expected.Header, view!.Header);
                Assert.Equal(expected.Treasuries, view.Treasuries);
            }
        })));
    }

    [Fact]
    public void Route_copies_are_removed_from_squadless_players_and_human_factions_only()
    {
        var db = new GameDatabase();
        db.Change(new FcsRecord { StringId = EngineTreasure.MapRecord, RecordType = FcsRecordType.MapItem, Name = "Route" }, "PZASupplyLines.mod");
        using var world = new World(new WorldSettings { Threads = 1 }, new OpenGroundWalkability((_, _) => 0f));
        world.Player.Faction = 0;
        var data = new PopulationData { Db = db, Sites = [], Factions = [] };
        var host = new EngineTreasure(world, data, ItemCatalog.FromDatabase(db), _ => false);
        Inventory Spawn(int faction, bool player)
        {
            var inv = new Inventory(10, 10);
            var cold = new CharacterCold { Faction = faction, IsPlayer = player, SquadId = -1, Inventory = inv };
            world.Characters.Spawn(new CharacterHot(), cold, 0);
            return inv;
        }
        var player = Spawn(10, true);
        var clan = Spawn(0, false);
        var npc = Spawn(10, false);
        Assert.True(host.GiveCopy());
        Assert.Single(player.Items);
        Assert.True(clan.Add(data.Items.Create(EngineTreasure.MapRecord)!));
        Assert.True(npc.Add(data.Items.Create(EngineTreasure.MapRecord)!));
        Assert.True(host.TakeCarried());
        Assert.Empty(player.Items);
        Assert.Empty(clan.Items);
        Assert.Single(npc.Items);
        Assert.False(host.TakeCarried());
    }
}
