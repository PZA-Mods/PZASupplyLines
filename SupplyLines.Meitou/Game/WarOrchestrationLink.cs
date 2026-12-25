// PZA's Supply Lines for Meitou: War Orchestration's shared limit of real squads near the player (0.14.0). Author: PZA. Licence: GPLv3 or later.
// Zero compile-time dependency: its limit is found by shape on one of its systems in the running world. Without it there is no limit but our own.
// It is not declared in meitou.json: the game refuses a mod whose optional dependency is lower in the mod list, and a lost Supply Lines (and its
// part of the save) is far worse than a missing limit. The running world's systems are there whatever the order.
using System.Reflection;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>A limit on live squads shared with other mods: claim before one spawns, release when it is gone.</summary>
public interface ISquadBudget
{
    /// <summary>True when <paramref name="key"/> holds a place now (already or newly).</summary>
    bool Claim(string key);
    void Release(string key);
}

/// <summary>War Orchestration keeps claims across loads, so ours are given back when a world starts (<see cref="Find"/>).</summary>
public sealed class WarOrchestrationLink : ISquadBudget
{
    const string LimitType = "War.Orchestration.RealSquadBudget";
    readonly Func<string, bool> _claim;
    readonly Action<string> _release;
    readonly HashSet<string> _held = new(StringComparer.Ordinal);
    public IReadOnlyCollection<string> Held => _held;
    public long Refused, Failed;

    WarOrchestrationLink(Func<string, bool> claim, Action<string> release) => (_claim, _release) = (claim, release);

    /// <summary>Every system the world runs: World.SystemsOf where this Meitou has it (not 0.27), else the list behind it; none if neither is there.</summary>
    public static IEnumerable<object> SystemsOf(object world)
    {
        try
        {
            var t = world.GetType();
            var listed = t.GetMethods().FirstOrDefault(m => m is { Name: "SystemsOf", IsGenericMethodDefinition: true } && m.GetParameters().Length == 0);
            object? all = listed != null ? listed.MakeGenericMethod(typeof(object)).Invoke(world, null)
                : t.GetField("_systems", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(world);
            return all is System.Collections.IEnumerable e ? e.Cast<object>().ToList() : [];
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return []; }
    }

    /// <summary>The limit one of the world's systems holds; null when War Orchestration is not there or has none.</summary>
    public static WarOrchestrationLink? Find(IEnumerable<object> systems)
    {
        foreach (var system in systems)
            foreach (var field in system.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (field.FieldType.FullName != LimitType) continue;
                try { if (TryBind(field.GetValue(system)) is { } link) return link; }
                catch (Exception e) when (e is not OutOfMemoryException) { }
            }
        return null;
    }

    static WarOrchestrationLink? TryBind(object? limit)
    {
        if (limit == null) return null;
        try
        {
            var t = limit.GetType();
            var claim = t.GetMethod("Claim", BindingFlags.Public | BindingFlags.Instance, [typeof(string)]);
            var release = t.GetMethod("Release", BindingFlags.Public | BindingFlags.Instance, [typeof(string)]);
            if (claim?.ReturnType != typeof(bool) || release?.ReturnType != typeof(void)) return null;
            // The last world's claims: its Supply Lines system is gone, so nobody else gives them back. This world's squads claim again as they are found
            t.GetMethod("ReleaseAll", BindingFlags.Public | BindingFlags.Instance, [typeof(string)])?.Invoke(limit, [CaravanSquads.ClaimPrefix]);
            return new(claim.CreateDelegate<Func<string, bool>>(limit), release.CreateDelegate<Action<string>>(limit));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    public bool Claim(string key)
    {
        try
        {
            if (!_claim(key)) { _held.Remove(key); Refused++; return false; }
            _held.Add(key);
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Failed++; return true; }        // broken: as if it were not there
    }

    public void Release(string key)
    {
        _held.Remove(key);
        try { _release(key); }
        catch (Exception e) when (e is not OutOfMemoryException) { Failed++; }
    }

    public void ReleaseAll()
    {
        foreach (string key in _held.ToList()) Release(key);
    }

    public string Summary() => $"War Orchestration: {_held.Count} of the shared real squads are ours, {Refused} waits for a free one";
}
