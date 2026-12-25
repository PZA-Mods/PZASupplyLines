// PZA's Supply Lines for Meitou: optional link to Fiefdom (Fiefdom.FiefdomApi.RegisterCaravanSaleHandler): what a Fiefdom caravan trader
// sells in a town is priced by that town's stores, goes into them, and is paid from its treasury, as when the player sells there.
// Author: PZA. Licence: GPLv3 or later. Pure runtime reflection: no compile-time dependency, neutral when Fiefdom is absent or older.
using System.Reflection;
using Meitou.Simulation;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>Registers one sale handler with Fiefdom and counts what came through it.</summary>
public sealed class FiefdomLink
{
    public const string HandlerId = "pza.supplylines";

    bool _probed;

    public bool Bound { get; private set; }
    /// <summary>Stacks, units and cats sold through the link since this world started (not saved).</summary>
    public long Stacks { get; private set; }
    public long Units { get; private set; }
    public long Cats { get; private set; }

    /// <summary>Finds Fiefdom's API and registers <paramref name="handler"/> (world, townKey, destinationId, itemRecord, units, price) => price.
    /// Registering again under the same id replaces the last world's handler.</summary>
    public bool Bind(Func<World, string, string, string, int, long, long> handler, Type? api = null)
    {
        if (_probed) return Bound;
        _probed = true;
        try
        {
            api ??= AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, "Fiefdom", StringComparison.Ordinal))
                ?.GetType("Fiefdom.FiefdomApi");
            var register = api?.GetMethod("RegisterCaravanSaleHandler", BindingFlags.Public | BindingFlags.Static,
                [typeof(string), typeof(Func<World, string, string, string, int, long, long>)]);
            if (register == null) return false;
            register.Invoke(null, [HandlerId, handler]);
            Bound = true;
        }
        catch (Exception) { Bound = false; }
        return Bound;
    }

    /// <summary>One stack sold in <paramref name="nodeId"/>: the town's price for it, then its stores and treasury. A place or an item Supply
    /// Lines doesn't know keeps Fiefdom's price.</summary>
    public long Sell(SupplyWorld supply, ItemCatalog catalog, string? nodeId, string? itemRecord, int units, long price)
    {
        if (units <= 0 || price <= 0 || supply.Find(nodeId) == null) return price;
        long paid = SupplyTrade.ApplyPrice(supply, catalog, nodeId, itemRecord, price);
        SupplyTrade.ApplyTrade(supply, catalog, nodeId, itemRecord, units, playerSells: true, buyback: false);
        supply.RecordPlayerTradeMoney(nodeId, -paid);
        Stacks++;
        Units += units;
        Cats += paid;
        return paid;
    }

    public string Summary() => $"Fiefdom traders sold {Units} goods in {Stacks} stacks for {Cats} cats";
}
