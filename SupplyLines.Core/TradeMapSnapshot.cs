// PZA's Supply Lines: immutable world-map snapshot of trade routes and live caravans (0.11.0). Author: PZA. Licence: GPLv3 or later.
// Pure and game-free: captured on the simulation thread, read lock-free by the UI thread for the World Map overlay.
using System.Globalization;

namespace PZA.SupplyLines;

/// <summary>Visual classification of a road edge on the World Map trade routes overlay.</summary>
public enum TradeRouteKind
{
    Road = 0,
    Dangerous = 1,
    Active = 2,
    ActiveDangerous = 3,
    Smuggler = 4,
}

/// <summary>One undirected road segment between two settlements in world (X, Z) coordinates.</summary>
public readonly record struct TradeRouteEdge(
    float X1,
    float Z1,
    float X2,
    float Z2,
    float Risk,
    int ActiveCaravans,
    bool HasSmuggler,
    bool SameFaction);

/// <summary>One active caravan's live world (X, Z) position and tooltip metadata.</summary>
public readonly record struct TradeCaravanPin(
    long Id,
    float X,
    float Z,
    string FromName,
    string ToName,
    string GoodKey,
    double Amount,
    bool Smuggler,
    bool External);

/// <summary>
/// Immutable snapshot of all road edges and active caravans for lock-free World Map rendering.
/// </summary>
public sealed class TradeMapSnapshot(double hours, TradeRouteEdge[] edges, TradeCaravanPin[] caravans)
{
    public const float HighRiskThreshold = 0.25f;

    public double Hours { get; } = hours;
    public TradeRouteEdge[] Edges { get; } = edges;
    public TradeCaravanPin[] Caravans { get; } = caravans;

    /// <summary>Captures a fresh immutable snapshot from the simulation world.</summary>
    public static TradeMapSnapshot Capture(SupplyWorld world, IReadOnlyDictionary<string, string>? names = null)
    {
        var activeByEdge = new Dictionary<(string A, string B), (int Count, bool Smuggler)>(StringPairComparer.Instance);
        var caravans = new List<TradeCaravanPin>(world.Caravans.Count);

        foreach (var c in world.Caravans)
        {
            if (c.Path is { Length: >= 2 })
            {
                int startHop = Math.Clamp(c.Hop, 0, c.Path.Length - 2);
                for (int i = startHop; i < c.Path.Length - 1; i++)
                {
                    var key = CanonicalEdge(c.Path[i], c.Path[i + 1]);
                    activeByEdge.TryGetValue(key, out var cur);
                    activeByEdge[key] = (cur.Count + 1, cur.Smuggler || c.Smuggler);
                }
            }

            var (cx, cz) = world.CaravanPosition(c);
            if (!double.IsFinite(cx) || !double.IsFinite(cz)) continue;

            string fromName = NameOf(c.From, names);
            string toName = NameOf(c.To, names);
            caravans.Add(new TradeCaravanPin(
                c.Id,
                (float)cx,
                (float)cz,
                fromName,
                toName,
                Goods.Key(c.Good),
                c.Amount,
                c.Smuggler,
                c.External));
        }

        var roadEdges = world.Roads?.Edges;
        var edges = new List<TradeRouteEdge>(roadEdges?.Count ?? 0);
        if (roadEdges != null)
        for (int i = 0; i < roadEdges.Count; i++)
        {
            var e = roadEdges[i];
            var a = world.Find(e.From);
            var b = world.Find(e.To);
            if (a == null || b == null) continue;
            if (!double.IsFinite(a.X) || !double.IsFinite(a.Z) || !double.IsFinite(b.X) || !double.IsFinite(b.Z)) continue;

            var key = CanonicalEdge(e.From, e.To);
            activeByEdge.TryGetValue(key, out var act);
            float risk = (float)Math.Clamp(world.Roads!.Risk(e, world.Cfg), 0, 1);
            bool sameFaction = !string.IsNullOrEmpty(a.Holder.Faction)
                && string.Equals(a.Holder.Faction, b.Holder.Faction, StringComparison.Ordinal);

            edges.Add(new TradeRouteEdge(
                (float)a.X,
                (float)a.Z,
                (float)b.X,
                (float)b.Z,
                risk,
                act.Count,
                act.Smuggler,
                sameFaction));
        }

        return new TradeMapSnapshot(world.Hours, [.. edges], [.. caravans]);
    }

    /// <summary>Classifies an edge for styling and layering (lower enum values draw underneath higher ones).</summary>
    public static TradeRouteKind Classify(in TradeRouteEdge edge)
    {
        if (edge.HasSmuggler) return TradeRouteKind.Smuggler;
        bool risky = edge.Risk >= HighRiskThreshold;
        if (edge.ActiveCaravans > 0) return risky ? TradeRouteKind.ActiveDangerous : TradeRouteKind.Active;
        return risky ? TradeRouteKind.Dangerous : TradeRouteKind.Road;
    }

    /// <summary>Formats a Meitou map marker tooltip (tab-separated label/value rows).</summary>
    public static string CaravanTooltip(in TradeCaravanPin pin)
    {
        string kind = pin.Smuggler ? "Smuggler" : pin.External ? "Caravan (live squad)" : "Trade caravan";
        string cargo = string.Create(CultureInfo.InvariantCulture, $"{Math.Max(0, pin.Amount):F0} {FriendlyGood(pin.GoodKey)}");
        return $"Type\t{kind}\nRoute\t{pin.FromName} -> {pin.ToName}\nCargo\t{cargo}";
    }

    /// <summary>Human-friendly good name from a Goods.Key() string (e.g. "food.grain" -> "grain").</summary>
    public static string FriendlyGood(string? goodKey)
    {
        if (string.IsNullOrWhiteSpace(goodKey)) return "goods";
        int dot = goodKey.IndexOf('.');
        return dot >= 0 && dot + 1 < goodKey.Length ? goodKey[(dot + 1)..] : goodKey;
    }

    static string NameOf(string id, IReadOnlyDictionary<string, string>? names) =>
        names != null && names.TryGetValue(id, out var n) && !string.IsNullOrWhiteSpace(n) ? n : id;

    static (string A, string B) CanonicalEdge(string u, string v) =>
        string.CompareOrdinal(u, v) <= 0 ? (u, v) : (v, u);

    sealed class StringPairComparer : IEqualityComparer<(string A, string B)>
    {
        public static readonly StringPairComparer Instance = new();
        public bool Equals((string A, string B) x, (string A, string B) y) =>
            string.Equals(x.A, y.A, StringComparison.Ordinal) && string.Equals(x.B, y.B, StringComparison.Ordinal);
        public int GetHashCode((string A, string B) obj) =>
            HashCode.Combine(StringComparer.Ordinal.GetHashCode(obj.A), StringComparer.Ordinal.GetHashCode(obj.B));
    }
}
