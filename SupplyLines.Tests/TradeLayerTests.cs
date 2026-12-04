// PZA's Supply Lines: Layer 3 price filter and trade feedback tests (design section 4, claim C7/C8). Author: PZA. Licence: GPLv3 or later.
using PZA.SupplyLines.Meitou.Game;

namespace PZA.SupplyLines.Tests;

public class TradeLayerTests
{
    static ItemCatalog SampleCatalog()
    {
        var items = new List<ItemSpec>
        {
            new("bread", "Bread", ItemCatalog.RecordTypeItem, ItemCatalog.ItemFunctionFood, ItemCatalog.ItemFunctionFood, 60, ["flour"]),
            new("flour", "Strawflour", ItemCatalog.RecordTypeItem, 0, 0, 1, ["wheat"]),
            new("wheat", "Wheatstraw", ItemCatalog.RecordTypeItem, 0, 0, 1, []),
            new("hashish", "Hashish", ItemCatalog.RecordTypeItem, ItemCatalog.ItemFunctionDrug, ItemCatalog.ItemFunctionDrug, 1, []),
            new("medkit", "First Aid Kit", ItemCatalog.RecordTypeItem, 1, 1, 100, []),
            new("katana", "Katana", ItemCatalog.RecordTypeWeapon, 5, 5, 1, []),
        };
        var machines = new List<MachineSpec>
        {
            new(1, 6, true, "wheat", []),
            new(4, 0, false, "flour", ["wheat"]),
        };
        var cultures = new List<CultureSpec>
        {
            new("empire", "empire",
                new HashSet<string> { "hashish" },
                new HashSet<string>(),
                new Dictionary<string, float> { ["hashish"] = 12.0f }),
        };
        return ItemCatalog.Build(items, machines, cultures);
    }

    [Fact]
    public void Layer3_price_filter_matches_curves_leaves_other_untouched_and_floors_at_1()
    {
        var cat = SampleCatalog();
        var node = new Node("town:hub", PlaceKind.Base, SupplyLore.ProfileOf(SupplyLore.UnitedCities, false), ItemCatalog.DefaultCulture)
        {
            Residents = 40,
            Soldiers = 10,
        };
        var world = new SupplyWorld([node]);

        // Day one (r = 1): every price equals vanilla (claim C8)
        Assert.Equal(300, SupplyTrade.ApplyPrice(world, cat, node.Id, "bread", 300));
        Assert.Equal(800, SupplyTrade.ApplyPrice(world, cat, node.Id, "hashish", 800));
        Assert.Equal(500, SupplyTrade.ApplyPrice(world, cat, node.Id, "katana", 500));
        Assert.Equal(200, SupplyTrade.ApplyPrice(world, cat, node.Id, "medkit", 200));

        // Empty stock -> Mmax (2.2x ordinary, 1.5x contraband); Other untouched
        Array.Clear(node.Stock);
        Assert.Equal(660, SupplyTrade.ApplyPrice(world, cat, node.Id, "bread", 300));
        Assert.Equal(1200, SupplyTrade.ApplyPrice(world, cat, node.Id, "hashish", 800));
        Assert.Equal(1100, SupplyTrade.ApplyPrice(world, cat, node.Id, "katana", 500));
        Assert.Equal(200, SupplyTrade.ApplyPrice(world, cat, node.Id, "medkit", 200));

        // Full cap (r = 2) -> M(2) = 0.80 ordinary, 0.90 contraband; floor at 1 for tiny price
        foreach (var g in Goods.All) node.Stock[(int)g] = world.Cap(node, g);
        Assert.Equal(1, SupplyTrade.ApplyPrice(world, cat, node.Id, "bread", 1));
        Assert.True(SupplyTrade.ApplyPrice(world, cat, node.Id, "bread", 300) < 300);
        Assert.True(SupplyTrade.ApplyPrice(world, cat, node.Id, "hashish", 800) < 800);
        Assert.Equal(200, SupplyTrade.ApplyPrice(world, cat, node.Id, "medkit", 200));
    }

    [Fact]
    public void Layer3_trade_feedback_moves_stock_shifts_price_ignores_buybacks_and_keeps_ledger()
    {
        var cat = SampleCatalog();
        var node = new Node("town:squin", PlaceKind.Base, SupplyLore.ProfileOf(SupplyLore.Shek, false), ItemCatalog.DefaultCulture)
        {
            Residents = 20,
        };
        var world = new SupplyWorld([node]);

        long dayOnePrice = SupplyTrade.ApplyPrice(world, cat, node.Id, "bread", 300);
        Assert.Equal(300, dayOnePrice);

        // Player buys food -> stock drops -> price rises
        double bought = SupplyTrade.ApplyTrade(world, cat, node.Id, "bread", 30, playerSells: false, buyback: false);
        Assert.True(bought > 0);
        long afterBuy = SupplyTrade.ApplyPrice(world, cat, node.Id, "bread", 300);
        Assert.True(afterBuy > dayOnePrice, $"Buying food should raise price ({afterBuy} vs {dayOnePrice})");

        // Buy-back is ignored completely
        double stockBefore = world.AllowedFood(node);
        Assert.Equal(0, SupplyTrade.ApplyTrade(world, cat, node.Id, "bread", 30, playerSells: true, buyback: true));
        Assert.Equal(stockBefore, world.AllowedFood(node));

        // Player sells food back -> stock rises -> price drops
        double sold = SupplyTrade.ApplyTrade(world, cat, node.Id, "bread", 60, playerSells: true, buyback: false);
        Assert.True(sold > 0);
        long afterSell = SupplyTrade.ApplyPrice(world, cat, node.Id, "bread", 300);
        Assert.True(afterSell < afterBuy, $"Selling food should lower price ({afterSell} vs {afterBuy})");

        // Other item trade is ignored
        Assert.Equal(0, SupplyTrade.ApplyTrade(world, cat, node.Id, "medkit", 10, playerSells: true, buyback: false));

        foreach (var g in Goods.All)
            Assert.True(world.LedgerError(g) <= SupplyWorld.LedgerTolerance);
    }
}
