// PZA's Supply Lines for Meitou: live Meitou adapter for PlayerBaseSync (reads world.Buildings.Towns). Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using System.Reflection;
using Meitou.Simulation;
using Meitou.Simulation.Construction;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>Implements <see cref="IPlayerBaseHost"/> against Meitou's live <c>world.Buildings.Towns</c>.</summary>
/// <param name="counts">0.18.0: the towns somebody counted for real, by number (Fiefdom); null or a missing town: people are guessed as before.</param>
public sealed class EnginePlayerBases(World world, Func<IReadOnlyDictionary<int, TownCount>?>? counts = null) : IPlayerBaseHost
{
    static readonly PropertyInfo? s_twin = typeof(PlayerTown).GetProperty("Twin", BindingFlags.Public | BindingFlags.Instance);

    public IEnumerable<PlayerTownView> PlayerTowns()
    {
        var towns = world.Buildings.Towns;
        if (towns.Count == 0) yield break;
        var counted = counts?.Invoke();

        for (int i = 0; i < towns.Count; i++)
        {
            var t = towns[i];
            bool isTwin = s_twin?.GetValue(t) is true;
            if (isTwin || t.Number <= 0) continue;

            if (counted != null && counted.TryGetValue(t.Number, out var real))
            {
                yield return new PlayerTownView(t.Number, t.Name, t.Position.X, t.Position.Z, isTwin, real.Residents, real.Guards, real);
                continue;
            }

            int nearby = 0;
            float r2 = t.Radius * t.Radius;
            var center = new Vector2(t.Position.X, t.Position.Z);
            foreach (var sq in world.Squads.All)
            {
                if (!PlayerFactions.IsHuman(world, sq.Faction)) continue;
                foreach (var cid in sq.Members)
                {
                    if (!world.Characters.TryResolveNext(cid, out int slot)) continue;
                    var pos = world.Characters.Next[slot].Position;
                    float dx = pos.X - center.X, dz = pos.Z - center.Y;
                    if (dx * dx + dz * dz <= r2) nearby++;
                }
            }

            int residents = Math.Max(4, nearby);
            int soldiers = Math.Max(2, nearby / 2);
            yield return new PlayerTownView(t.Number, t.Name, t.Position.X, t.Position.Z, isTwin, residents, soldiers);
        }
    }
}
