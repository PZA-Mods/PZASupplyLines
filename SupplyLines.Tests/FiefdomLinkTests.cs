// PZA's Supply Lines: the link to Fiefdom's caravan sales (0.13.4). Author: PZA. Licence: GPLv3 or later.
using Meitou.Simulation;
using PZA.SupplyLines.Meitou.Game;

namespace PZA.SupplyLines.Tests;

public class FiefdomLinkTests
{
    static class OldApi { }

    static class NewApi
    {
        public static string? Id;
        public static Func<World, string, string, string, int, long, long>? Handler;
        public static void RegisterCaravanSaleHandler(string id, Func<World, string, string, string, int, long, long> handler) => (Id, Handler) = (id, handler);
    }

    static ItemCatalog Catalog() => ItemCatalog.Build(
        [new("bread", "Bread", ItemCatalog.RecordTypeItem, ItemCatalog.ItemFunctionFood, ItemCatalog.ItemFunctionFood, 60, []),
         new("medkit", "First Aid Kit", ItemCatalog.RecordTypeItem, 1, 1, 100, [])],
        [], []);

    static (SupplyWorld World, Node Town) Town()
    {
        var node = new Node("town:hub", PlaceKind.Base, SupplyLore.ProfileOf(SupplyLore.UnitedCities, false), ItemCatalog.DefaultCulture) { Residents = 40, Soldiers = 10 };
        return (new SupplyWorld([node]), node);
    }

    [Fact]
    public void Binds_only_to_a_fiefdom_with_the_handler()
    {
        Assert.False(new FiefdomLink().Bind((_, _, _, _, _, p) => p));                    // no Fiefdom
        Assert.False(new FiefdomLink().Bind((_, _, _, _, _, p) => p, typeof(OldApi)));    // one from before the handler
        Assert.True(new FiefdomLink().Bind((_, _, _, _, _, p) => p + 1, typeof(NewApi)));
        Assert.Equal(FiefdomLink.HandlerId, NewApi.Id);
        Assert.Equal(8, NewApi.Handler!(null!, "t", "hub", "bread", 1, 7));
    }

    [Fact]
    public void A_short_town_pays_more_is_fed_by_the_sale_and_pays_from_its_treasury()
    {
        var (world, town) = Town();
        var cat = Catalog();
        Array.Clear(town.Stock);
        town.Treasury = 5000;
        var link = new FiefdomLink();

        Assert.Equal(660, link.Sell(world, cat, "town:hub", "bread", 10, 300));           // 2.20x when empty
        Assert.Equal(10, town.Stock.Sum(), 6);
        Assert.Equal(5000 - 660, town.Treasury, 6);
        Assert.Equal((1, 10, 660), (link.Stacks, link.Units, link.Cats));
        Assert.True(link.Sell(world, cat, "town:hub", "bread", 10, 300) <= 660);          // never dearer once fed
    }

    [Fact]
    public void Unknown_places_and_uncounted_goods_keep_fiefdoms_price()
    {
        var (world, town) = Town();
        var link = new FiefdomLink();
        double before = town.Stock.Sum(), cats = town.Treasury;
        Assert.Equal(300, link.Sell(world, Catalog(), "town:nowhere", "bread", 10, 300));
        Assert.Equal(300, link.Sell(world, Catalog(), null, "bread", 10, 300));
        Assert.Equal(0, link.Sell(world, Catalog(), "town:hub", "bread", 10, 0));
        Assert.Equal((0, cats), (link.Stacks, town.Treasury));
        Assert.Equal(200, link.Sell(world, Catalog(), "town:hub", "medkit", 1, 200));     // paid for, but no store holds it
        Assert.Equal(before, town.Stock.Sum(), 6);
    }

}
