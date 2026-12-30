// PZA's Supply Lines for Meitou: a player's Fiefdom towns counted by what is really in them (0.18.0): the goods in their stock boxes, their
// residents, their guards, and who is at work on what. Only reads. Author: PZA. Licence: GPLv3 or later.
// Pure runtime reflection on Fiefdom.FiefdomApi (GetTowns, GetTownStock, GetTownResidents): no compile-time dependency; without Fiefdom, or with
// one that lacks a call, every town keeps Supply Lines' own estimate.
using System.Collections;
using System.Reflection;
using Meitou.Simulation;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>What <see cref="FiefdomTowns"/> asks the game about a building.</summary>
public interface ITownSites
{
    /// <summary>What lies in a storage box: item record and units. Null when there is no such box.</summary>
    IEnumerable<(string Record, int Units)>? Box(string site);
    /// <summary>The item record a workplace makes now; null when it makes nothing, or that can't be told.</summary>
    string? Makes(string site);
}

/// <summary>The live world's buildings.</summary>
public sealed class EngineTownSites(World world) : ITownSites
{
    public IEnumerable<(string Record, int Units)>? Box(string site) =>
        world.Machines.Find(site)?.Storage?.Items.Select(i => (i.Record, i.Quantity));

    public string? Makes(string site) => world.Machines.Find(site) is not { } m ? null
        : m.Craft is { Queue.Count: > 0 } craft ? craft.Queue[0].Option.Item : m.Output?.Recipe.Item;
}

public sealed class FiefdomTowns
{
    MethodInfo? _towns, _stock, _residents;
    bool _probed;

    public bool Bound { get; private set; }
    /// <summary>Why the last read failed; the link is off until the next world then.</summary>
    public string? Failed { get; private set; }

    public bool Bind(Type? api = null)
    {
        if (_probed) return Bound;
        _probed = true;
        try
        {
            api ??= AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, "Fiefdom", StringComparison.Ordinal))
                ?.GetType("Fiefdom.FiefdomApi");
            MethodInfo? Call(string name, params Type[] args) => api?.GetMethod(name, BindingFlags.Public | BindingFlags.Static, args);
            _towns = Call("GetTowns", typeof(World));
            _stock = Call("GetTownStock", typeof(World), typeof(string));
            _residents = Call("GetTownResidents", typeof(World), typeof(string));
            Bound = _towns != null && _stock != null && _residents != null;
        }
        catch (Exception) { Bound = false; }
        return Bound;
    }

    /// <summary>Every Fiefdom town on a player outpost, by the outpost's number. Null when nothing can be read. Fiefdom lists its city
    /// properties too, under negative numbers: they stand inside a town Supply Lines already has, so they are left out.</summary>
    public IReadOnlyDictionary<int, TownCount>? Read(World world, ItemCatalog catalog, ITownSites sites)
    {
        if (!Bound) return null;
        try
        {
            var result = new Dictionary<int, TownCount>();
            foreach (object? town in (IEnumerable)_towns!.Invoke(null, [world])!)
            {
                if (town == null || Get<int>(town, "Number") is not (> 0 and var number) || Get<string>(town, "Key") is not { Length: > 0 } key) continue;
                result.TryAdd(number, Count(world, key, catalog, sites));
            }
            return result;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Failed = (e is TargetInvocationException { InnerException: { } inner } ? inner : e).Message;
            Bound = false;
            return null;
        }
    }

    TownCount Count(World world, string key, ItemCatalog catalog, ITownSites sites)
    {
        var stock = new double[Goods.Count];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int boxes = 0;
        foreach (object? id in (IEnumerable)_stock!.Invoke(null, [world, key])!)
        {
            if (id is not string site || !seen.Add(site) || sites.Box(site) is not { } box) continue;
            boxes++;
            foreach (var (record, units) in box)
                if (units > 0 && catalog.Classify(record) is { } g) stock[(int)g] += units;
        }

        int people = 0, guards = 0, atWork = 0;
        var workers = new int[Goods.Count];
        foreach (object? r in (IEnumerable)_residents!.Invoke(null, [world, key])!)
        {
            if (r == null) continue;
            if (Get<bool>(r, "IsGuard")) { guards++; continue; }
            people++;
            if (!Get<bool>(r, "AtWork") || Get<string>(r, "PostSite") is not { Length: > 0 } post) continue;
            atWork++;
            if (catalog.Classify(sites.Makes(post)) is { } g) workers[(int)g]++;
        }
        return new TownCount { Stock = stock, Boxes = boxes, Residents = people, Guards = guards, AtWork = atWork, Workers = workers };
    }

    /// <summary>A property of one of Fiefdom's records; the type's default when this version doesn't have it.</summary>
    static T? Get<T>(object o, string name) => o.GetType().GetProperty(name)?.GetValue(o) is T v ? v : default;
}
