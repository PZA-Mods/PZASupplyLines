// PZA's Supply Lines for Meitou: repairs town buildings other mods broke, through the engine's fixture registry. Author: PZA. Licence: GPLv3 or later.
using System.Reflection;
using Meitou.Simulation;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>
/// The engine calls <see cref="EngineRuinHost"/> needs for one world: a town building's ruin state lives in <c>World.Fixtures</c>, not in the
/// registry of player-built sites. <c>IsRegistered</c> = the town is loaded; only then can a building change.
/// </summary>
public interface ITownRuins
{
    /// <summary>Whether a mod or a server admin made this building the ruin it is now (condition 0). Ruins of the game's own maps and of town
    /// overrides keep a condition above 0 and are none of ours. Known for unloaded towns too.</summary>
    bool BrokenByMod(int site, int building);
    /// <summary>Number of buildings of a town.</summary>
    int Buildings(int site);
    /// <summary>Stands a ruin up again. False when the engine refuses: the town isn't loaded, or a player owns the building.</summary>
    bool StandUp(int site, int building);
    /// <summary>The building's key, for the log.</summary>
    string KeyOf(int site, int building);
}

/// <summary>
/// <see cref="ITownRuins"/> on Meitou's <see cref="FixtureRegistry"/>. The ruin calls came with Meitou 0.39; this mod still loads on 0.23, so they
/// are looked up when the world starts. Serial phases only (the engine refuses otherwise).
/// </summary>
public sealed class EngineTownRuins : ITownRuins
{
    readonly World _world;
    readonly PopulationData _data;
    readonly Func<string, float> _condition;
    readonly Func<World, string, bool, bool> _setRuined;

    EngineTownRuins(World world, PopulationData data, Func<string, float> condition, Func<World, string, bool, bool> setRuined) =>
        (_world, _data, _condition, _setRuined) = (world, data, condition, setRuined);

    /// <summary>Null on a Meitou without the calls.</summary>
    public static EngineTownRuins? Bind(World world, PopulationData data)
    {
        const BindingFlags Public = BindingFlags.Public | BindingFlags.Instance;
        var t = typeof(FixtureRegistry);
        var condition = t.GetMethod("Condition", Public, [typeof(string)]);
        var setRuined = t.GetMethod("SetRuined", Public, [typeof(World), typeof(string), typeof(bool)]);
        if (condition?.ReturnType != typeof(float) || setRuined?.ReturnType != typeof(bool)) return null;
        return new(world, data, condition.CreateDelegate<Func<string, float>>(world.Fixtures),
            setRuined.CreateDelegate<Func<World, string, bool, bool>>(world.Fixtures));
    }

    public int Buildings(int site) => _data.Sites[site].Buildings.Count;
    public string KeyOf(int site, int building) => _data.Sites[site].Buildings[building].Key;

    public bool BrokenByMod(int site, int building)
    {
        var b = _data.Sites[site].Buildings[building];
        return _condition(b.Key) <= 0 && _world.Fixtures.IsDestroyed(b);
    }

    public bool StandUp(int site, int building) => _setRuined(_world, KeyOf(site, building), false);

    /// <summary>Whether the town is loaded; only then can a building change.</summary>
    public bool Loaded(int site) => _world.Fixtures.IsRegistered(site);

    /// <summary>Test runs: breaks one whole building of a loaded town, as a quake would. Its key, or null when the engine refuses them all.</summary>
    public string? Break(int site)
    {
        for (int b = 0; b < Buildings(site); b++)
            if (!_world.Fixtures.IsDestroyed(_data.Sites[site].Buildings[b]) && _setRuined(_world, KeyOf(site, b), true)) return KeyOf(site, b);
        return null;
    }

    /// <summary>Test runs: breaks this building; false when the engine refuses.</summary>
    public bool Break(string key) => _setRuined(_world, key, true);

    /// <summary>Test runs: the ruins of a town that aren't a mod's.</summary>
    public int GameRuins(int site) =>
        Enumerable.Range(0, Buildings(site)).Count(b => _world.Fixtures.IsDestroyed(_data.Sites[site].Buildings[b]) && !BrokenByMod(site, b));
}

/// <summary>
/// <see cref="IRuinHost"/> over <see cref="ITownRuins"/>: counts and repairs the buildings of a place that quakes, shells, sieges or an admin
/// broke. A place is its placement (<c>town:&lt;instance id&gt;</c>), never its town record, which several places can share.
/// </summary>
/// <param name="siteNodeIds">The place id of each town site, by site index ("" for none).</param>
public sealed class EngineRuinHost(ITownRuins ruins, IReadOnlyList<string> siteNodeIds, Action<string>? log = null) : IRuinHost
{
    readonly Dictionary<string, int> _site = SitesByNode(siteNodeIds);

    static Dictionary<string, int> SitesByNode(IReadOnlyList<string> ids)
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < ids.Count; i++)
            if (ids[i].Length > 0) map.TryAdd(ids[i], i);
        return map;
    }

    public int CountRuinedBuildings(string nodeId)
    {
        if (!_site.TryGetValue(nodeId, out int site)) return 0;
        int count = 0;
        for (int b = 0, n = ruins.Buildings(site); b < n; b++)
            if (ruins.BrokenByMod(site, b)) count++;
        return count;
    }

    public bool RepairNextBuilding(string nodeId, string holderFaction)
    {
        if (!_site.TryGetValue(nodeId, out int site)) return false;
        for (int b = 0, n = ruins.Buildings(site); b < n; b++)
        {
            if (!ruins.BrokenByMod(site, b)) continue;
            string key = ruins.KeyOf(site, b);
            if (!ruins.StandUp(site, b)) continue;                          // not loaded, or a player's: the materials stay in store
            log?.Invoke($"repair: building {key} at {nodeId} stands again, held by {holderFaction}");
            return true;
        }
        return false;
    }
}
