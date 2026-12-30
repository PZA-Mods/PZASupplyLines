// PZA's Supply Lines: a player's Fiefdom town counted by what is really in it (0.18.0). Author: PZA. Licence: GPLv3 or later.
using Meitou.Simulation;
using PZA.SupplyLines.Meitou;
using PZA.SupplyLines.Meitou.Game;

namespace PZA.SupplyLines.Tests;

[Collection("EconomyApi")]
public class FiefdomTownsTests
{
    sealed record Town(string Key, int Number);
    sealed record Person(bool IsGuard, string PostSite = "", bool AtWork = false);
    sealed record OldPerson(bool IsGuard);

    static class Api
    {
        public static List<object> Towns = [], People = [];
        public static List<string> Boxes = [];
        public static bool Throws;
        public static IReadOnlyList<object> GetTowns(World world) => Throws ? throw new InvalidOperationException("broken") : Towns;
        public static IReadOnlyList<string> GetTownStock(World world, string townKey) => Boxes;
        public static IReadOnlyList<object> GetTownResidents(World world, string townKey) => People;
    }

    static class NoStockApi
    {
        public static IReadOnlyList<object> GetTowns(World world) => [];
        public static IReadOnlyList<object> GetTownResidents(World world, string townKey) => [];
    }

    sealed class Sites : ITownSites
    {
        public Dictionary<string, (string, int)[]> Boxes = [];
        public Dictionary<string, string> Work = [];
        public IEnumerable<(string Record, int Units)>? Box(string site) => Boxes.GetValueOrDefault(site);
        public string? Makes(string site) => Work.GetValueOrDefault(site);
    }

    static ItemCatalog Catalog() => ItemCatalog.Build(
        [new("bread", "Bread", ItemCatalog.RecordTypeItem, ItemCatalog.ItemFunctionFood, ItemCatalog.ItemFunctionFood, 60, []),
         new("sword", "Sword", ItemCatalog.RecordTypeWeapon, 0, 0, 100, []),
         new("medkit", "First Aid Kit", ItemCatalog.RecordTypeItem, 1, 1, 100, [])],
        [], []);

    static int Food => (int)Catalog().Classify("bread")!.Value;

    static FiefdomTowns Link(List<object> towns, List<object> people, List<string> boxes)
    {
        (Api.Towns, Api.People, Api.Boxes, Api.Throws) = (towns, people, boxes, false);
        var link = new FiefdomTowns();
        Assert.True(link.Bind(typeof(Api)));
        return link;
    }

    static (SupplyWorld World, Node Hub, Node Base) World(TownCount? count, int hubFood = 0)
    {
        var hub = new Node("town:hub", PlaceKind.Base, SupplyLore.ProfileOf(SupplyLore.UnitedCities, false), ItemCatalog.DefaultCulture) { Residents = 40, Soldiers = 10 };
        var w = new SupplyWorld([hub]) { Roads = new RoadGraph() };
        w.RegisterPlayerBase("player:1", 1000, 0, 10, 5);
        if (hubFood > 0) w.AddStock("town:hub", Goods.Key((Good)Food), hubFood);
        w.SetCounted("player:1", count);
        return (w, hub, w.Find("player:1")!);
    }

    static TownCount Count(double food, int boxes = 1)
    {
        var s = new double[Goods.Count];
        s[Food] = food;
        return new TownCount { Stock = s, Boxes = boxes, Residents = 12, Guards = 4 };
    }

    static void Balanced(SupplyWorld w)
    {
        foreach (var g in Goods.All) Assert.True(w.LedgerError(g) <= SupplyWorld.LedgerTolerance, $"{g}: {w.LedgerError(g)}");
        Assert.True(w.MoneyLedgerError() <= SupplyWorld.LedgerTolerance);
    }

    [Fact]
    public void Without_fiefdom_or_without_one_of_its_calls_nothing_is_counted()
    {
        Assert.False(new FiefdomTowns().Bind());
        var old = new FiefdomTowns();
        Assert.False(old.Bind(typeof(NoStockApi)));
        Assert.Null(old.Read(null!, Catalog(), new Sites()));
    }

    [Fact]
    public void Boxes_people_and_workers_are_counted_and_city_properties_are_left_out()
    {
        var link = Link([new Town("a", 3), new Town("b", -7)],
            [new Person(true, "gate", true), new Person(false, "oven", true), new Person(false, "bar", true), new Person(false, "oven", false), new Person(false)],
            ["box1", "box2", "box1", "gone"]);
        var sites = new Sites
        {
            Boxes = { ["box1"] = [("bread", 30), ("medkit", 5)], ["box2"] = [("bread", 12), ("sword", 2)] },
            Work = { ["oven"] = "bread" },
        };
        var counts = link.Read(null!, Catalog(), sites)!;
        var c = Assert.Single(counts).Value;
        Assert.Equal(3, Assert.Single(counts).Key);
        Assert.Equal((2, 4, 1, 2), (c.Boxes, c.Residents, c.Guards, c.AtWork));
        Assert.Equal(42, c.Stock[Food]);                                                  // a box listed twice counts once
        Assert.Equal(2, c.Stock[(int)Good.Arms]);
        Assert.Equal(44, c.Stock.Sum());                                                  // the medkit is no good we track
        Assert.Equal(1, c.Workers[Food]);
        string line = Strings.CountedTown(c);
        Assert.Contains("4 residents, 1 guard, 2 at work (1 ", line);
        Assert.Contains("1 other); 2 stock boxes: 42 ", line);
    }

    [Fact]
    public void Town_wide_workers_without_a_post_site_still_count_as_at_work()
    {
        // Fiefdom 1.1.x consolidated Farmers (and Porters) rotate across plots and report AtWork = true with PostSite = "".
        var link = Link([new Town("a", 5)],
            [new Person(false, "", true), new Person(false, "", true), new Person(false, "oven", true), new Person(false, "", false)],
            []);
        var sites = new Sites { Work = { ["oven"] = "bread" } };
        var c = link.Read(null!, Catalog(), sites)![5];
        Assert.Equal((4, 0, 3, 1), (c.Residents, c.Guards, c.AtWork, c.Workers[Food]));
        string line = Strings.CountedTown(c);
        Assert.Contains("3 at work (1 ", line);
        Assert.Contains("2 other)", line);
    }

    [Fact]
    public void Human_faction_city_property_shops_do_not_fall_back_to_host_npc_town()
    {
        string[] nodes = ["town:hub", "town:squin"];

        // Fiefdom City Property merchant: human faction, Squad.Town == -1, standing inside NPC town 0
        Assert.Null(SupplyLinesSystem.ResolveTradeNodeId(shopTown: -1, shopIsHuman: true, fallbackSite: 0, nodes));
        Assert.Null(SupplyLinesSystem.ResolveTradeNodeId(shopTown: 0, shopIsHuman: true, fallbackSite: 0, nodes));

        // Normal NPC shop with Squad.Town >= 0 resolves to its town
        Assert.Equal("town:squin", SupplyLinesSystem.ResolveTradeNodeId(shopTown: 1, shopIsHuman: false, fallbackSite: 0, nodes));

        // Wandering NPC trader (Town == -1) still falls back to customer's town
        Assert.Equal("town:hub", SupplyLinesSystem.ResolveTradeNodeId(shopTown: -1, shopIsHuman: false, fallbackSite: 0, nodes));
    }

    [Fact]
    public void Autonomous_or_independent_squads_are_excluded_from_active_player_positions()
    {
        Assert.False(PlayerFactions.IsAutonomousFlags(autonomous: false, independent: false));
        Assert.True(PlayerFactions.IsAutonomousFlags(autonomous: true, independent: false));
        Assert.True(PlayerFactions.IsAutonomousFlags(autonomous: false, independent: true));
        Assert.True(PlayerFactions.IsAutonomousFlags(autonomous: true, independent: true));
    }

    [Fact]
    public void A_fiefdom_whose_people_carry_no_work_still_counts_them()
    {
        var c = Link([new Town("a", 1)], [new OldPerson(true), new OldPerson(false)], []).Read(null!, Catalog(), new Sites())![1];
        Assert.Equal((1, 1, 0, 0), (c.Residents, c.Guards, c.AtWork, c.Boxes));
        Assert.Contains("no stock boxes marked", Strings.CountedTown(c));
    }

    [Fact]
    public void A_failing_call_turns_the_count_off_and_says_why()
    {
        var link = Link([], [], []);
        Api.Throws = true;
        Assert.Null(link.Read(null!, Catalog(), new Sites()));
        Assert.Equal("broken", link.Failed);
        Assert.False(link.Bound);
    }

    [Fact]
    public void The_boxes_goods_are_never_made_eaten_worn_spilled_or_traded_away()
    {
        var (w, _, b) = World(Count(100_000), hubFood: 0);                                // far over any store Supply Lines would give it
        b.Make[Food] = 50;
        Array.Clear(w.Find("town:hub")!.Stock);                                           // hungry, and near: it would be sent food
        Assert.Equal((12, 4), (b.Residents, b.Soldiers));
        w.Roads!.Add("town:hub", "player:1", 1000, 0, overland: true);
        double[] before = [.. b.Stock];
        for (int i = 0; i < 24 * 10; i++) w.Step(1);
        Assert.Equal(before, b.Stock);
        Assert.Equal(0, b.Hunger);
        Assert.DoesNotContain(w.Caravans, c => c.From == b.Id || c.To == b.Id);
    }

    [Fact]
    public void Nothing_from_outside_moves_the_players_goods()
    {
        var (w, _, b) = World(Count(50));
        string food = Goods.Key((Good)Food);
        Assert.Equal(0, w.AddStock(b.Id, food, 5));
        Assert.Equal(0, w.RemoveStock(b.Id, food, 5));
        Assert.False(w.TryConsume(b.Id, "food", 5));
        Assert.Equal(0, w.ApplyTheft(b.Id, (Good)Food, 5));
        Assert.Equal(0, w.ApplyWorkLost(b.Id, 3, 1, killed: true));
        Assert.Equal(0, w.ApplyRaidShock(b.Id));
        Assert.Equal(50, b.Stock[Food]);
        Balanced(w);
    }

    [Fact]
    public void No_caravan_brings_goods_to_a_counted_town_and_an_uncounted_one_still_gets_them()
    {
        bool Served(bool counted)
        {
            var (w, hub, b) = World(counted ? Count(0) : null);
            hub.Make[Food] = 200;
            hub.Stock[Food] = w.Cap(hub, (Good)Food);
            if (!counted) Array.Clear(b.Stock);
            for (int i = 0; i < 48; i++)
            {
                w.Step(1);
                if (w.Caravans.Any(c => c.To == b.Id)) return true;
            }
            return false;
        }
        Assert.True(Served(false));
        Assert.False(Served(true));
    }

    [Fact]
    public void Empty_boxes_are_hunger_but_no_boxes_at_all_are_not()
    {
        var (w, _, b) = World(Count(0));
        w.Step(24);
        Assert.True(b.Hunger > 0);
        Assert.Contains(w.Events, e => e.Key == "famine" && e.Node == b.Id);

        var (w2, _, b2) = World(Count(0, boxes: 0));
        w2.Step(24);
        Assert.Equal(0, b2.Hunger);
        Assert.DoesNotContain(w2.Events, e => e.Key == "famine" && e.Node == b2.Id);
    }

    [Fact]
    public void Counting_every_hour_keeps_the_books_and_turning_it_off_goes_on_from_there()
    {
        var (w, _, b) = World(Count(80));
        for (int i = 0; i < 60; i++) { w.Step(1); w.SetCounted(b.Id, Count(80 - i)); }
        Assert.Equal(21, b.Stock[Food]);
        Balanced(w);
        w.SetCounted(b.Id, null);
        Assert.Equal(21, b.Stock[Food]);
        w.Step(1);
        Assert.True(b.Stock[Food] < 21);                                                  // it eats again
        Balanced(w);
        Assert.False(w.SetCounted("town:hub", Count(5)));                                 // never an NPC town
    }

    sealed class Host : IPlayerBaseHost
    {
        public List<PlayerTownView> Towns = [];
        public IEnumerable<PlayerTownView> PlayerTowns() => Towns;
    }

    [Fact]
    public void The_hourly_sync_counts_a_town_and_forgets_the_count_when_it_is_gone()
    {
        var w = new SupplyWorld([]);
        var host = new Host { Towns = { new(1, "Home", 0, 0, false, 0, 0, Count(30) with { Residents = 0, Guards = 0 }), new(2, "Camp", 9, 9, false, 4, 2) } };
        var sync = new PlayerBaseSync();
        sync.Sync(w, host);
        Assert.Equal((0, 0, 30.0), (w.Find("player:1")!.Residents, w.Find("player:1")!.Soldiers, w.Find("player:1")!.Stock[Food]));   // empty is empty, not four people
        Assert.Null(w.Find("player:2")!.Counted);
        Assert.Equal((4, 2), (w.Find("player:2")!.Residents, w.Find("player:2")!.Soldiers));
        host.Towns.RemoveAt(0);
        sync.Sync(w, host);
        Assert.Null(w.Find("player:1")!.Counted);
        Balanced(w);
    }

    [Fact]
    public void A_save_with_a_counted_town_loads()
    {
        var (w, _, b) = World(Count(70));
        w.Step(5);
        var s = new MemoryStream();
        w.Write(s);
        s.Position = 0;
        var (w2, _, b2) = World(null);
        w2.Read(s);
        Assert.Equal(70, b2.Stock[Food]);
        Balanced(w2);
    }

    [Fact]
    public void Full_boxes_do_better_than_empty_ones_and_a_town_of_guards_counts()
    {
        double Score(double food)
        {
            var (w, _, b) = World(Count(food));
            var p = new Prosperity();
            for (int i = 0; i < 24 * 8; i++) { w.Step(1); p.Update(w, _ => 1, 1); }
            return p.Of(b.Id)!.Value.Score;
        }
        Assert.True(Score(500) > Score(0) + 0.1);
        var (_, _, g) = World(Count(10) with { Residents = 0 });
        Assert.True(Prosperity.Counts(g));
    }

    [Fact]
    public void The_ledger_and_the_api_say_where_the_numbers_come_from()
    {
        var (w, _, b) = World(Count(33));
        try
        {
            EconomyApi.Attach(w, new Dictionary<string, string> { [b.Id] = "Home" });
            Assert.Contains(PZA.SupplyLines.Meitou.Ui.SupplyLedgerWindow.Build().Treasuries, l => l.Contains("counted from Fiefdom: 12 residents, 4 guards"));
            var rows = EconomyApi.Nodes();
            Assert.Equal(("fiefdom", 12, 4), (rows.Single(r => (string)r["Node"] == b.Id)["CountedFrom"], rows.Single(r => (string)r["Node"] == b.Id)["Residents"], rows.Single(r => (string)r["Node"] == b.Id)["Guards"]));
            Assert.Equal("", rows.Single(r => (string)r["Node"] == "town:hub")["CountedFrom"]);
            w.SetCounted(b.Id, null);
            Assert.DoesNotContain(PZA.SupplyLines.Meitou.Ui.SupplyLedgerWindow.Build().Treasuries, l => l.Contains("Fiefdom"));
        }
        finally { EconomyApi.Attach(null, null); }
    }

    sealed class Broken : IRuinHost
    {
        public Dictionary<string, int> Left = [];
        public List<string> Repaired = [];
        public int CountRuinedBuildings(string nodeId) => Left.GetValueOrDefault(nodeId);
        public bool RepairNextBuilding(string nodeId, string holderFaction)
        {
            if (Left.GetValueOrDefault(nodeId) <= 0) return false;
            Left[nodeId]--;
            Repaired.Add(nodeId);
            return true;
        }
    }

    [Theory]
    [InlineData(PlaceKind.Base)]
    [InlineData(PlaceKind.Resource)]                                                      // not a kind a player base has: the guard, should one get it
    public void A_village_repair_spends_the_villages_materials_and_never_the_boxes(PlaceKind baseKind)
    {
        const int m = (int)Good.Materials;
        var village = new Node("town:village", PlaceKind.Resource, SupplyLore.ProfileOf(SupplyLore.UnitedCities, false), ItemCatalog.DefaultCulture) { Residents = 20 };
        var w = new SupplyWorld([village]) { Roads = new RoadGraph() };
        w.RegisterPlayerBase("player:1", 100, 0, 10, 5);
        var home = w.Find("player:1")!;
        home.Kind = baseKind;
        var count = Count(50);
        count.Stock[m] = 100;
        w.SetCounted(home.Id, count);
        var repairs = new RuinRebuilder();
        w.AddStock(village.Id, "materials", 2 * repairs.MaterialsPerBuilding);
        var host = new Broken { Left = { [village.Id] = 1, [home.Id] = 1 } };
        bool repaired = false;
        for (int i = 0; i < 72; i++)
        {
            w.Step(1);
            double before = village.Stock[m], used = w.Used[m];
            int done = repairs.Step(w, host);
            Assert.InRange(done, 0, 1);
            if (done == 1)
            {
                repaired = true;
                Assert.Equal(repairs.MaterialsPerBuilding, before - village.Stock[m], 9);  // paid once, by the village
                Assert.Equal(repairs.MaterialsPerBuilding, w.Used[m] - used, 9);
            }
            else Assert.Equal(before, village.Stock[m]);
            w.SetCounted(home.Id, count);
            Assert.Equal(100, home.Stock[m]);
            Balanced(w);
        }
        Assert.True(repaired);
        Assert.Equal([village.Id], host.Repaired);
        Assert.False(repairs.Progress.ContainsKey(home.Id));
        Assert.Null(village.Counted);
    }
}
