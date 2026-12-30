// PZA's Supply Lines: road graph, edge risk, and cached shortest paths (design section 3). Author: PZA. Licence: GPLv3 or later.
namespace PZA.SupplyLines;

/// <summary>An undirected road edge between two places (<see cref="From"/> and <see cref="To"/> are node ids).</summary>
public sealed class RoadEdge(int index, string from, string to, double cost, double baseHazard = 0.02, bool overland = false)
{
    public int Index { get; } = index;
    public string From { get; } = from;
    public string To { get; } = to;
    public double Cost { get; } = cost > 0 && double.IsFinite(cost) ? cost : 1.0;
    public double BaseHazard { get; } = Math.Clamp(double.IsFinite(baseHazard) ? baseHazard : 0, 0, 0.95);
    public bool Overland { get; } = overland;

    /// <summary>Dynamic risk inputs updated from nearby lairs and hostile bands (e.g. from Dustlife).</summary>
    public int LairsNear { get; set; }
    public int HostileBandsNear { get; set; }

    /// <summary>Optional external toll (e.g. from TWR) that raises route cost.</summary>
    public double Toll { get; set; }

    public string Other(string nodeId) => string.Equals(From, nodeId, StringComparison.Ordinal) ? To : From;
}

/// <summary>
/// Undirected road network with dynamic edge risk and Dijkstra routing that avoids besieged or hostile nodes.
/// </summary>
public sealed class RoadGraph
{
    readonly List<RoadEdge> _edges = [];
    readonly Dictionary<string, List<RoadEdge>> _adj = new(StringComparer.Ordinal);
    readonly Dictionary<(string, string), RoadEdge> _byPair = new();

    public IReadOnlyList<RoadEdge> Edges => _edges;

    public RoadEdge Add(string from, string to, double cost, double baseHazard = 0.02, bool overland = false)
    {
        if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to) || string.Equals(from, to, StringComparison.Ordinal))
            throw new ArgumentException("Road edge requires two distinct non-empty node ids.");
        var key = Key(from, to);
        if (_byPair.TryGetValue(key, out var existing)) return existing;

        var edge = new RoadEdge(_edges.Count, key.Item1, key.Item2, cost, baseHazard, overland);
        _edges.Add(edge);
        _byPair[key] = edge;
        if (!_adj.TryGetValue(edge.From, out var a)) _adj[edge.From] = a = [];
        if (!_adj.TryGetValue(edge.To, out var b)) _adj[edge.To] = b = [];
        a.Add(edge);
        b.Add(edge);
        return edge;
    }

    public RoadEdge? FindEdge(string a, string b) =>
        string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b) ? null
        : _byPair.TryGetValue(Key(a, b), out var e) ? e : null;

    public IReadOnlyList<RoadEdge> Neighbors(string nodeId) =>
        _adj.TryGetValue(nodeId, out var list) ? list : [];

    public double Risk(RoadEdge e, SupplyConfig cfg)
    {
        double r = e.BaseHazard + cfg.LairRiskWeight * Math.Max(0, e.LairsNear) + cfg.HostileRiskWeight * Math.Max(0, e.HostileBandsNear);
        return Math.Clamp(double.IsFinite(r) ? r : 0, 0, cfg.MaxEdgeRisk);
    }

    public double Risk(string a, string b, SupplyConfig cfg) =>
        FindEdge(a, b) is { } e ? Risk(e, cfg) : 0;

    /// <summary>
    /// Shortest open path from <paramref name="from"/> to <paramref name="to"/> under <paramref name="maxCost"/>,
    /// avoiding besieged or hostile nodes (determined by <paramref name="canPass"/>). Returns null when unreachable.
    /// </summary>
    public (string[] Path, double Cost)? FindPath(
        string from,
        string to,
        Func<string, bool> canPass,
        SupplyConfig cfg,
        double maxCost)
    {
        if (string.Equals(from, to, StringComparison.Ordinal)) return ([from], 0);
        if (!_adj.ContainsKey(from) || !_adj.ContainsKey(to)) return null;
        if (!canPass(to)) return null;

        var dist = new Dictionary<string, double>(StringComparer.Ordinal) { [from] = 0 };
        var prev = new Dictionary<string, string>(StringComparer.Ordinal);
        var pq = new PriorityQueue<string, double>();
        pq.Enqueue(from, 0);

        while (pq.TryDequeue(out var u, out var d))
        {
            if (d > dist.GetValueOrDefault(u, double.PositiveInfinity)) continue;
            if (string.Equals(u, to, StringComparison.Ordinal))
            {
                var stack = new List<string>();
                for (string? cur = to; cur != null; prev.TryGetValue(cur, out cur)) stack.Add(cur);
                stack.Reverse();
                return (stack.ToArray(), d);
            }

            foreach (var e in Neighbors(u))
            {
                string v = e.Other(u);
                if (!string.Equals(v, to, StringComparison.Ordinal) && !canPass(v)) continue;
                double risk = Risk(e, cfg);
                double w = e.Cost * (1.0 + cfg.RiskCostFactor * risk) + Math.Max(0, e.Toll);
                double nd = d + w;
                if (nd <= maxCost && nd < dist.GetValueOrDefault(v, double.PositiveInfinity))
                {
                    dist[v] = nd;
                    prev[v] = u;
                    pq.Enqueue(v, nd);
                }
            }
        }
        return null;
    }

    /// <summary>0.19.2: every place <see cref="FindPath"/> finds a way to from <paramref name="from"/> (never itself), in one search.</summary>
    public HashSet<string> Reachable(string from, Func<string, bool> canPass, SupplyConfig cfg, double maxCost)
    {
        var dist = new Dictionary<string, double>(StringComparer.Ordinal) { [from] = 0 };
        var pq = new PriorityQueue<string, double>();
        pq.Enqueue(from, 0);
        while (pq.TryDequeue(out var u, out var d))
        {
            if (d > dist[u]) continue;
            foreach (var e in Neighbors(u))
            {
                string v = e.Other(u);
                double nd = d + e.Cost * (1.0 + cfg.RiskCostFactor * Risk(e, cfg)) + Math.Max(0, e.Toll);
                if (!(nd <= maxCost && nd < dist.GetValueOrDefault(v, double.PositiveInfinity)) || !canPass(v)) continue;
                dist[v] = nd;
                pq.Enqueue(v, nd);
            }
        }
        var found = dist.Keys.ToHashSet(StringComparer.Ordinal);
        found.Remove(from);
        return found;
    }

    static (string, string) Key(string a, string b) =>
        StringComparer.Ordinal.Compare(a, b) <= 0 ? (a, b) : (b, a);
}
