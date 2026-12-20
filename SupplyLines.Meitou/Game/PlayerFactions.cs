// PZA's Supply Lines for Meitou: human / clan faction lookup across single-player, co-op, and Clans servers (0.11.1).
// Author: PZA. Licence: GPLv3 or later.
// Uses Meitou's world.Players.Of(faction) when present (Meitou 0.28.0+), falling back to world.Player.Faction on older builds so
// gameVersion >=0.23.0 stays intact and refcheck passes across every Meitou release.
using System.Linq.Expressions;
using System.Reflection;
using Meitou.Simulation;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>Identifies any human player or clan faction in <see cref="World"/> (Seat 0 plus all Clans seats in multiplayer).</summary>
public static class PlayerFactions
{
    static readonly Func<World, int, bool>? s_rosterHasFaction = BuildRosterCheck();

    /// <summary>True when <paramref name="faction"/> belongs to any human player or clan in <paramref name="world"/>.</summary>
    public static bool IsHuman(World world, int faction)
    {
        if (faction < 0) return false;
        if (faction == world.Player.Faction) return true;
        return s_rosterHasFaction != null && s_rosterHasFaction(world, faction);
    }

    static Func<World, int, bool>? BuildRosterCheck()
    {
        try
        {
            var playersProp = typeof(World).GetProperty("Players", BindingFlags.Instance | BindingFlags.Public);
            if (playersProp == null) return null;
            var ofMethod = playersProp.PropertyType.GetMethod("Of", BindingFlags.Instance | BindingFlags.Public, null, [typeof(int)], null);
            if (ofMethod == null) return null;

            var wParam = Expression.Parameter(typeof(World), "w");
            var fParam = Expression.Parameter(typeof(int), "f");
            var roster = Expression.Property(wParam, playersProp);
            var call = Expression.Call(roster, ofMethod, fParam);
            var notNull = Expression.NotEqual(call, Expression.Constant(null, ofMethod.ReturnType));
            var safe = Expression.AndAlso(Expression.NotEqual(roster, Expression.Constant(null, playersProp.PropertyType)), notNull);
            return Expression.Lambda<Func<World, int, bool>>(safe, wParam, fParam).Compile();
        }
        catch (Exception)
        {
            return null;
        }
    }
}
