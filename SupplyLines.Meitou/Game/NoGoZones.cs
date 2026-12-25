// PZA's Supply Lines for Meitou: the lands each faction's traders keep out of (0.14.0). Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Meitou.Simulation.Population;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>
/// The FACTION <c>no-go zones</c>, checked by the biome group at the town's centre, as the game's own travelling traders do
/// (<see cref="PopulationData.TraderTown"/>). A place's land never changes, so it is looked up once.
/// </summary>
public sealed class NoGoZones(PopulationData data, SupplyWorld world)
{
    readonly Dictionary<string, string?> _land = new(StringComparer.Ordinal);
    readonly Dictionary<string, HashSet<string>> _zones = new(StringComparer.Ordinal);

    public bool Contains(string faction, string place)
    {
        if (!_zones.TryGetValue(faction, out var zones))
        {
            int fi = data.FactionIndex(faction);
            _zones[faction] = zones = fi < 0 ? [] : [.. data.Factions[fi].NoGoZones.Select(z => z.Id)];
        }
        if (zones.Count == 0) return false;
        if (!_land.TryGetValue(place, out var land))
        {
            if (world.Find(place) is not { } n) return false;
            _land[place] = land = data.BiomeGroupAt(new Vector2((float)n.X, (float)n.Z));
        }
        return land != null && zones.Contains(land);
    }
}
