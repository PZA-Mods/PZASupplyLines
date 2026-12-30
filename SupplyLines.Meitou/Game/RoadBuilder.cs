// PZA's Supply Lines for Meitou: builds the road graph from PopulationData.Roads (design section 3). Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Meitou.Data.Gameplay;
using Meitou.Simulation.Population;
using Meitou.Simulation.Towns;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>Builds a <see cref="RoadGraph"/> over the placed ownable towns using <see cref="RoadNetwork.Route"/>.</summary>
public static class RoadBuilder
{
    const int Neighbours = 6;
    const double RoadHazard = 0.02;
    const double OverlandHazard = 0.06;

    /// <summary>
    /// Whether a caravan of the first place's faction can walk to the second (0.15.2): a road route within its longest trip, past no enemy town
    /// and no land its faction avoids. For <see cref="PlaceBuilder.BuildNodes"/>, which then leans only on suppliers that can deliver.
    /// <paramref name="graph"/>: the roads, where they were built before (they never change in a running world; the war's bands are not on them).
    /// </summary>
    public static Func<Node, Node, bool> Reach(PopulationData data, List<Node> nodes, bool noGoZones, RoadGraph? graph = null)
    {
        var probe = new SupplyWorld(nodes)      // only asked for routes; the real world seeds the same places again
        {
            IsHostile = (a, b) =>
            {
                int fa = data.FactionIndex(a), fb = data.FactionIndex(b);
                return fa >= 0 && fb >= 0 && data.Relations.IsHostile(fa, fb);
            },
        };
        if (noGoZones) probe.IsNoGo = new NoGoZones(data, probe).Contains;
        var roads = graph ?? Build(data, probe);
        return (from, to) => roads.FindPath(from.Id, to.Id, id => probe.CanPass(id, from.Holder.Faction), probe.Cfg, probe.Cfg.MaxRouteCost) != null;
    }

    public static RoadGraph Build(PopulationData data, SupplyWorld world)
    {
        var graph = new RoadGraph();
        var sites = data.Sites
            .Where(s => !string.IsNullOrWhiteSpace(s.InstanceId)
                && s.Record.Type is not (TownType.Nest or TownType.NestMarker or TownType.PointOfInterest or TownType.Null)
                && world.Find($"town:{s.InstanceId}") != null)
            .OrderBy(s => s.InstanceId, StringComparer.Ordinal)
            .ToArray();

        if (sites.Length < 2) return graph;

        var pos = sites.Select(s => new Vector2(s.Position.X, s.Position.Z)).ToArray();
        var ids = sites.Select(s => $"town:{s.InstanceId}").ToArray();
        var roads = data.Roads;

        var pairs = new SortedSet<(int A, int B)>();
        for (int i = 0; i < sites.Length; i++)
        {
            var nearest = Enumerable.Range(0, sites.Length)
                .Where(j => j != i)
                .OrderBy(j => Vector2.DistanceSquared(pos[i], pos[j]))
                .ThenBy(j => j)
                .Take(Neighbours);
            foreach (int j in nearest) pairs.Add(i < j ? (i, j) : (j, i));
        }

        var root = Enumerable.Range(0, sites.Length).ToArray();
        int Find(int x) { while (root[x] != x) x = root[x] = root[root[x]]; return x; }

        foreach (var (a, b) in pairs)
        {
            float straight = Vector2.Distance(pos[a], pos[b]);
            double cost = straight;
            bool overland = true;
            if (straight <= RoadNetwork.MinTrip)
            {
                overland = false;
            }
            else if (roads != null && roads.Route(pos[a], pos[b], 1.0f) is { Count: > 0 } pts)
            {
                cost = PathLength(pos[a], pts);
                overland = false;
            }
            if (!overland)
            {
                graph.Add(ids[a], ids[b], Math.Max(1.0, cost), RoadHazard, overland: false);
                root[Find(a)] = Find(b);
            }
        }

        // Join disconnected components with overland edges so the road graph stays connected (isolated places still work if empty)
        while (true)
        {
            var groups = Enumerable.Range(0, sites.Length).GroupBy(Find).Select(g => g.ToArray()).ToList();
            if (groups.Count <= 1) break;
            var island = groups.OrderBy(g => g.Length).ThenBy(g => g.Min()).First();
            var inside = island.ToHashSet();
            int bestI = -1, bestJ = -1;
            float bestD2 = float.PositiveInfinity;
            foreach (int x in island)
            {
                for (int y = 0; y < sites.Length; y++)
                {
                    if (inside.Contains(y)) continue;
                    float d2 = Vector2.DistanceSquared(pos[x], pos[y]);
                    if (d2 < bestD2) { bestD2 = d2; bestI = x; bestJ = y; }
                }
            }
            if (bestI < 0 || bestJ < 0) break;
            graph.Add(ids[bestI], ids[bestJ], Math.Max(1.0, MathF.Sqrt(bestD2)), OverlandHazard, overland: true);
            root[Find(bestI)] = Find(bestJ);
        }

        return graph;
    }

    static double PathLength(Vector2 start, List<Vector2> pts)
    {
        double len = 0;
        var prev = start;
        foreach (var p in pts) { len += Vector2.Distance(prev, p); prev = p; }
        return len;
    }
}
