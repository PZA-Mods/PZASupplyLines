// PZA's Supply Lines for Meitou: which homes of a town may look run-down (0.19.0). Reads only. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary><see cref="IHomeHost"/> on the game's town buildings.</summary>
public sealed class EngineHomes(World world, PopulationData data, IReadOnlyList<string> siteNodeIds) : IHomeHost
{
    /// <summary>A SQUAD_TEMPLATE's <c>building designation</c>: its people keep a shop or a bar.</summary>
    const int ShopHome = 1, BarHome = 3;

    HashSet<string>? _trade, _built;

    /// <summary>Before each step: squads and player-built things are looked at again when first asked for.</summary>
    public void Refresh() => _trade = _built = null;

    int Site(string nodeId)
    {
        for (int i = 0; i < siteNodeIds.Count; i++)
            if (siteNodeIds[i] == nodeId) return i;
        return -1;
    }

    public IReadOnlyList<string> Homes(string nodeId) => Site(nodeId) is >= 0 and var i ? Homes(i) : [];

    public int Houses(string nodeId) => Site(nodeId) is >= 0 and var i ? data.Sites[i].Buildings.Count(IsHouse) : 0;

    IReadOnlyList<string> Homes(int site)
    {
        var centre = new Vector2(data.Sites[site].Position.X, data.Sites[site].Position.Z);
        return Order(data.Sites[site].Buildings.Where(b => IsHome(site, b))
            .Select(b => (b.Key, Vector2.Distance(centre, new Vector2(b.Position.X, b.Position.Z)))));
    }

    /// <summary>Outermost first; equally far ones by a fixed hash of the key, so every machine and load agrees.</summary>
    public static IReadOnlyList<string> Order(IEnumerable<(string Key, float Far)> homes) =>
        [.. homes.OrderByDescending(h => (int)h.Far).ThenBy(h => Hash(h.Key)).ThenBy(h => h.Key, StringComparer.Ordinal).Select(h => h.Key)];

    static uint Hash(string key)
    {
        uint h = 2166136261;
        foreach (char c in key) h = (h ^ c) * 16777619;
        return h;
    }

    /// <summary>A standing house with beds, a shop's or a bar's too. Walls, gates, turrets, machines and outhouses have no beds of their own.</summary>
    bool IsHouse(TownBuilding b) => b is { CanHouse: true, IsWall: false, IsGate: false, Resolved: not null, Beds: > 0 } && !world.Fixtures.IsDestroyed(b);

    /// <summary>A house nobody trades in and no player owns or built on.</summary>
    bool IsHome(int site, TownBuilding b)
    {
        if (!IsHouse(b) || b.IsShop || b.IsBar || b.Fixtures.Any(f => f.Function == TownBuildings.ShopFunction)) return false;
        if (IsTrade(world.Fixtures.ResidentsTemplate(b))) return false;
        _trade ??= [.. world.Squads.All.Where(s => s.HomeBuilding is not null && (s.Shop is not null || IsTrade(s.TemplateId))).Select(s => s.HomeBuilding!.Key)];
        _built ??= [.. world.Buildings.All.Select(s => s.Container).OfType<string>()];
        return !_trade.Contains(b.Key) && !_built.Contains(b.Key)
            && !PlayerFactions.IsHuman(world, world.Fixtures.PropertyOwner(b.Key) ?? world.Fixtures.OwnerNow(data, b, -1));
    }

    bool IsTrade(string? template) => template is { Length: > 0 } && data.Db.Find(template)?.GetInt("building designation") is ShopHome or BarHome;
}
