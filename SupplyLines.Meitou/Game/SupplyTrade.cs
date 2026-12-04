// PZA's Supply Lines for Meitou: Layer 3 price filter and trade feedback rules (design section 4). Author: PZA. Licence: GPLv3 or later.
namespace PZA.SupplyLines.Meitou.Game;

/// <summary>
/// Pure, fuzzable Layer 3 pricing and trade-feedback rules:
///   - <see cref="ApplyPrice"/>: <c>max(1, round(vanilla * M))</c>; Other items, Labour, unknown towns, and non-positive prices untouched.
///   - <see cref="ApplyTrade"/>: player buys remove stock, player sells add stock up to cap; buy-backs and Other items ignored.
/// </summary>
public static class SupplyTrade
{
    public const int MaxTradeUnits = 10_000;

    /// <summary>Adjusts a vanilla trade price by the town's shortage/glut multiplier (claim C7). Pure read, never throws, never negative.</summary>
    public static long ApplyPrice(SupplyWorld? world, ItemCatalog? catalog, string? nodeId, string? itemRecordId, long vanillaPrice)
    {
        if (vanillaPrice <= 0 || world == null || catalog == null) return Math.Max(0L, vanillaPrice);
        var good = catalog.Classify(itemRecordId);
        if (good is not { } g || g == Good.Labour) return vanillaPrice;
        var node = world.Find(nodeId);
        if (node == null) return vanillaPrice;

        double mult = world.PriceMultiplier(node, g);
        if (!double.IsFinite(mult) || mult <= 0) return vanillaPrice;

        double scaled = vanillaPrice * mult;
        if (!double.IsFinite(scaled) || scaled >= long.MaxValue) return long.MaxValue;
        long rounded = (long)Math.Round(scaled, MidpointRounding.AwayFromZero);
        return Math.Max(1L, rounded);
    }

    /// <summary>Feeds a completed trade back into the town's stock (design section 4). Returns the stock quantity moved.</summary>
    public static double ApplyTrade(
        SupplyWorld? world,
        ItemCatalog? catalog,
        string? nodeId,
        string? itemRecordId,
        int units,
        bool playerSells,
        bool buyback)
    {
        if (buyback || units <= 0 || world == null || catalog == null) return 0;
        var good = catalog.Classify(itemRecordId);
        if (good is not { } g || g == Good.Labour) return 0;
        if (world.Find(nodeId) == null) return 0;

        int clamped = Math.Min(units, MaxTradeUnits);
        string key = Goods.Key(g);
        return playerSells
            ? world.AddStock(nodeId, key, clamped)
            : world.RemoveStock(nodeId, key, clamped);
    }
}
