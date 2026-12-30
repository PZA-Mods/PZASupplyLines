// PZA's Supply Lines for Meitou: the ledger in a joined game (multiplayer). Author: PZA. Licence: GPLv3 or later.
// Everything is read by name, so the mod compiles against and loads on a Meitou without multiplayer.
using System.Reflection;
using Meitou.Game.Host;

namespace PZA.SupplyLines.Meitou;

public static class LedgerRemote
{
    const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    static object? Read(object? from, string name)
    {
        if (from == null) return null;
        var t = from.GetType();
        return t.GetProperty(name, Members) is { } p ? p.GetValue(from) : t.GetField(name, Members)?.GetValue(from);
    }

    /// <summary>A joined game: the player's session exists and is not the game's own world. A failed read = not joined.</summary>
    public static bool Joined(object? player)
    {
        try { return Read(player, "Session") is { } s && s is not WorldSession; }
        catch (Exception) { return false; }
    }

    /// <summary>The server's ledger from the replica's newest snapshot, or null when it sends none.</summary>
    public static LedgerView? From(object? player) => Extra<LedgerView>(player);

    /// <summary>0.11.1: the server's World Map trade routes snapshot from the replica's newest snapshot, or null when it sends none.</summary>
    public static TradeMapSnapshot? MapFrom(object? player) => Extra<TradeMapSnapshot>(player);

    /// <summary>0.19.0: the homes the server has looking run-down, or null when it sends none.</summary>
    public static FamineView? FamineFrom(object? player) => Extra<FamineView>(player);

    /// <summary>0.17.0: what this player's side has found, from the snapshot on screen; null when it cannot be read.</summary>
    public static IReadOnlyList<global::Meitou.Simulation.Player.TownKnowledge>? TownsOf(object? player)
    {
        try { return Read(Read(Read(player, "Session"), "CurrentSnapshot"), "Towns") as IReadOnlyList<global::Meitou.Simulation.Player.TownKnowledge>; }
        catch (Exception) { return null; }
    }

    static T? Extra<T>(object? player) where T : class
    {
        try
        {
            return Read(Read(Read(player, "Session"), "CurrentSnapshot"), "Extras") is System.Collections.IEnumerable extras
                ? extras.OfType<T>().FirstOrDefault()
                : null;
        }
        catch (Exception) { return null; }
    }
}
