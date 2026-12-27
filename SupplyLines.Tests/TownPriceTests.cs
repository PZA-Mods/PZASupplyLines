// PZA's Supply Lines: caravans follow what a town's culture pays (0.15.0). Author: PZA. Licence: GPLv3 or later.
using PZA.SupplyLines.Meitou.Game;
using PZA.SupplyLines.Meitou.Ui;

namespace PZA.SupplyLines.Tests;

public class TownPriceTests
{
    static Culture Pays(Good g, double price) => new("c" + price, new HashSet<Good>()) { Prices = new Dictionary<Good, double> { [g] = price } };

    /// <summary>A seller with plenty, and buyers at normal stock (no shortage anywhere unless a test empties one).</summary>
    static SupplyWorld World(Good g, bool on, params (string Id, double Price, double Fill)[] buyers)
    {
        var seller = new Node("town:seller", PlaceKind.Base, new Profile("S", "S"), new Culture("s", new HashSet<Good>())) { Residents = 50, Soldiers = 20 };
        var nodes = new List<Node> { seller };
        foreach (var (id, price, _) in buyers)
            nodes.Add(new Node(id, PlaceKind.Base, new Profile(id, id), Pays(g, price)) { Residents = 50, Soldiers = 20, X = 3000 });
        var w = new SupplyWorld(nodes) { RngSeed = 3, Roads = new RoadGraph() };
        w.Cfg.TownPrices = on;
        foreach (var n in nodes) { if (n != seller) w.Roads.Add(seller.Id, n.Id, 3000, 0); n.Treasury = 5000; }
        void Set(Node n, double fill)
        {
            if (Goods.IsFood(g)) foreach (var l in Goods.Food) n.Stock[(int)l] = 0;
            n.Stock[(int)g] = fill * w.Cap(n, g);
        }
        Set(seller, 0.62);
        for (int i = 0; i < buyers.Length; i++) Set(nodes[i + 1], buyers[i].Fill);
        return w;
    }

    static string? FirstBuyer(SupplyWorld w, Good g)
    {
        w.Step(1);
        return w.Caravans.FirstOrDefault(c => c.Good == g && c.From == "town:seller")?.To;
    }

    [Fact]
    public void A_well_paying_town_draws_a_caravan_without_a_shortage()
    {
        var w = World(Good.Iron, true, ("town:rich", 1.8, 0.5));
        Assert.Equal("town:rich", FirstBuyer(w, Good.Iron));
        Assert.Equal(1, w.PriceTrips);
        Assert.Null(FirstBuyer(World(Good.Iron, false, ("town:rich", 1.8, 0.5)), Good.Iron));     // off: as before
        Assert.Null(FirstBuyer(World(Good.Iron, true, ("town:plain", 1.0, 0.5)), Good.Iron));     // a normal price draws nobody
    }

    [Fact]
    public void Food_goes_to_the_hungry_town_before_the_rich_one()
    {
        var w = World(Good.Grain, true, ("town:rich", 2.0, 0.5), ("town:hungry", 0.5, 0.05));
        Assert.Equal("town:hungry", FirstBuyer(w, Good.Grain));
        Assert.Equal(0, w.PriceTrips);
    }

    [Fact]
    public void A_low_price_never_stops_a_trip_a_shortage_calls_for()
    {
        foreach (var g in new[] { Good.Iron, Good.Grain })
            Assert.Equal("town:poor", FirstBuyer(World(g, true, ("town:poor", 0.5, 0.02)), g));
    }

    [Fact]
    public void Prices_are_bounded_and_bad_ones_count_as_normal()
    {
        var w = World(Good.Iron, true, ("a", 50, 0.5), ("b", 0.001, 0.5), ("c", double.NaN, 0.5), ("d", -3, 0.5));
        Assert.Equal([2.0, 0.5, 1.0, 1.0], new[] { "a", "b", "c", "d" }.Select(id => w.TownPrice(w.Find(id)!, Good.Iron)));
    }

    [Fact]
    public void A_goods_price_is_the_mean_over_all_its_items()
    {
        var items = new[] { "w1", "w2" }.Select(id => new ItemSpec(id, "Sword " + id, ItemCatalog.RecordTypeWeapon, 0, 0, 0, [])).ToList();
        items.Add(new("med", "Medical Supplies", ItemCatalog.RecordTypeItem, 0, 0, 0, []));
        var cat = ItemCatalog.Build(items, [], []);
        var c = cat.CultureFrom("c", null, null, new Dictionary<string, float> { ["w1"] = 4, ["med"] = 2.5f, ["gone"] = 9, ["w2"] = float.NaN });
        Assert.Equal(2, c.Price(Good.Arms), 6);                                     // 4x and an unpriced one
        Assert.Equal(["Medical Supplies", "Sword w1"], c.PriceList.Select(p => p.Item).Order());
        Assert.Equal(["--- Mongrel ---", "Pays more: Sword w1 4x, Medical Supplies 2.5x"], SupplyLedgerWindow.PriceLines([(["Mongrel"], c.PriceList)]));
    }
}
