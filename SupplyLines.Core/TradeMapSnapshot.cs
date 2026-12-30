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
    bool SameFaction,
    int Site1 = -1,
    int Site2 = -1,
    bool Told = false);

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
    bool External,
    bool Treasure = false,
    float LeavesIn = 0,
    bool Loot = false,
    int FromSite = -1,
    int ToSite = -1,
    bool Told = false);

/// <summary>
/// Immutable snapshot of all road edges and active caravans for lock-free World Map rendering.
/// </summary>
public sealed class TradeMapSnapshot(double hours, TradeRouteEdge[] edges, TradeCaravanPin[] caravans)
{
    public const float HighRiskThreshold = 0.25f;

    public double Hours { get; } = hours;
    public TradeRouteEdge[] Edges { get; } = edges;
    public TradeCaravanPin[] Caravans { get; } = caravans;

    /// <summary>Captures a fresh immutable snapshot from the simulation world, using <paramref name="livePosition"/> for handed-off squads when available.</summary>
    public static TradeMapSnapshot Capture(
        SupplyWorld world,
        IReadOnlyDictionary<string, string>? names = null,
        Func<long, (double X, double Z)?>? livePosition = null,
        TradeCaravanPin? loading = null,
        Func<string, int>? siteOf = null,
        Func<long, bool>? told = null)
    {
        var activeByEdge = new Dictionary<(string A, string B), (int Count, bool Smuggler)>(StringPairComparer.Instance);
        var toldEdges = new HashSet<(string A, string B)>(StringPairComparer.Instance);
        var caravans = new List<TradeCaravanPin>(world.Caravans.Count);

        if (loading is { } wait) caravans.Add(wait);
        foreach (var c in world.Caravans)
        {
            if (c.Hidden) continue;                                            // 0.13.0: the rich caravan, until its route is known
            bool isTold = c.Treasure || told?.Invoke(c.Id) == true;            // 0.17.0: a stolen route or a trader's tip
            if (c.Path is { Length: >= 2 })
            {
                int startHop = Math.Clamp(c.Hop, 0, c.Path.Length - 2);
                for (int i = startHop; i < c.Path.Length - 1; i++)
                {
                    var key = CanonicalEdge(c.Path[i], c.Path[i + 1]);
                    activeByEdge.TryGetValue(key, out var cur);
                    activeByEdge[key] = (cur.Count + 1, cur.Smuggler || c.Smuggler);
                    if (isTold) toldEdges.Add(key);
                }
            }

            var (cx, cz) = c.External && livePosition?.Invoke(c.Id) is { } live
                ? live
                : world.CaravanPosition(c);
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
                c.Total,
                c.Smuggler,
                c.External,
                c.Treasure,
                Loot: c.Loot,
                FromSite: siteOf?.Invoke(c.From) ?? -1,
                ToSite: siteOf?.Invoke(c.To) ?? -1,
                Told: isTold));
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
                sameFaction,
                siteOf?.Invoke(e.From) ?? -1,
                siteOf?.Invoke(e.To) ?? -1,
                toldEdges.Contains(key)));
        }

        return new TradeMapSnapshot(world.Hours, [.. edges], [.. caravans]);
    }

    /// <summary>What a tooltip calls a place the player has not found.</summary>
    public const string Undiscovered = "a place you haven't found";

    /// <summary>
    /// 0.17.0: only what a player knows: roads and caravans between two places <paramref name="known"/> by site (-1: a player's base), and those the
    /// player was told of. A trader's tip does not name the place; a stolen route does.
    /// </summary>
    public TradeMapSnapshot KnownOnly(Func<int, bool> known)
    {
        var pins = new List<TradeCaravanPin>(Caravans.Length);
        foreach (var c in Caravans)
        {
            bool from = known(c.FromSite), to = known(c.ToSite);
            if (c.Treasure || (from && to)) pins.Add(c);
            else if (c.Told) pins.Add(c with { FromName = from ? c.FromName : Undiscovered, ToName = to ? c.ToName : Undiscovered });
        }
        return new TradeMapSnapshot(Hours, [.. Edges.Where(e => e.Told || (known(e.Site1) && known(e.Site2)))], [.. pins]);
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
        if (pin.Treasure)
        {
            string when = pin.LeavesIn > 0
                ? string.Create(CultureInfo.InvariantCulture, $"Loading, leaves in {Math.Ceiling(pin.LeavesIn):F0} hours")
                : pin.External ? "On the road (live squad)" : "On the road";
            return $"Type\tRich caravan (stolen route)\nRoute\t{pin.FromName} -> {pin.ToName}\nCargo\tcats and {FriendlyGood(pin.GoodKey)}\nGuards\theavy\nNow\t{when}";
        }
        if (pin.Loot)
            return string.Create(CultureInfo.InvariantCulture, $"Type\tRaid loot{(pin.External ? " (live squad)" : " (off-screen)")}\nTaken from\t{pin.FromName}\nGoing to\t{pin.ToName}\nCargo\t{Math.Max(0, pin.Amount):F0} goods, mostly {FriendlyGood(pin.GoodKey)}");
        string kind = (pin.Smuggler, pin.External) switch
        {
            (true, true) => "Smuggler (live squad)",
            (true, false) => "Smuggler (off-screen)",
            (false, true) => "Caravan (live squad)",
            (false, false) => "Trade caravan (off-screen)",
        };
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

    const byte WireVersion = 3;                                                // 2: the rich caravan (0.13.0); 3: the places' sites, told (0.17.0)
    const int MaxWireEdges = 4096;
    const int MaxWireCaravans = 512;
    const int MaxWireString = 256;

    /// <summary>Compact binary writer for multiplayer snapshot extras (<c>SupplyLines.Net</c>).</summary>
    public void Write(BinaryWriter w)
    {
        w.Write(WireVersion);
        w.Write(Hours);

        int ec = Math.Min(Edges.Length, MaxWireEdges);
        w.Write(ec);
        for (int i = 0; i < ec; i++)
        {
            ref readonly var e = ref Edges[i];
            w.Write(e.X1);
            w.Write(e.Z1);
            w.Write(e.X2);
            w.Write(e.Z2);
            w.Write(e.Risk);
            w.Write((byte)Math.Clamp(e.ActiveCaravans, 0, 255));
            byte flags = (byte)((e.HasSmuggler ? 1 : 0) | (e.SameFaction ? 2 : 0) | (e.Told ? 4 : 0));
            w.Write(flags);
            w.Write(e.Site1);
            w.Write(e.Site2);
        }

        int cc = Math.Min(Caravans.Length, MaxWireCaravans);
        w.Write(cc);
        for (int i = 0; i < cc; i++)
        {
            ref readonly var c = ref Caravans[i];
            w.Write(c.Id);
            w.Write(c.X);
            w.Write(c.Z);
            WriteShort(w, c.FromName);
            WriteShort(w, c.ToName);
            WriteShort(w, c.GoodKey);
            w.Write((float)Math.Clamp(double.IsFinite(c.Amount) ? c.Amount : 0, 0, 1e9));
            byte flags = (byte)((c.Smuggler ? 1 : 0) | (c.External ? 2 : 0) | (c.Treasure ? 4 : 0) | (c.Loot ? 8 : 0) | (c.Told ? 16 : 0));
            w.Write(flags);
            w.Write(c.FromSite);
            w.Write(c.ToSite);
            if (c.Treasure) w.Write(float.IsFinite(c.LeavesIn) ? c.LeavesIn : 0f);
        }
    }

    /// <summary>Reads a snapshot written by <see cref="Write"/> with strict bounds checks.</summary>
    public static TradeMapSnapshot Read(BinaryReader r)
    {
        byte version = r.ReadByte();
        if (version != WireVersion) throw new InvalidDataException($"unsupported TradeMapSnapshot version {version}");
        double hours = r.ReadDouble();
        if (!double.IsFinite(hours)) hours = 0;

        int ec = r.ReadInt32();
        if (ec < 0 || ec > MaxWireEdges) throw new InvalidDataException($"edge count out of range: {ec}");
        var edges = new TradeRouteEdge[ec];
        for (int i = 0; i < ec; i++)
        {
            float x1 = r.ReadSingle(), z1 = r.ReadSingle(), x2 = r.ReadSingle(), z2 = r.ReadSingle();
            float risk = r.ReadSingle();
            int active = r.ReadByte();
            byte flags = r.ReadByte();
            edges[i] = new TradeRouteEdge(x1, z1, x2, z2, risk, active, (flags & 1) != 0, (flags & 2) != 0, r.ReadInt32(), r.ReadInt32(), (flags & 4) != 0);
        }

        int cc = r.ReadInt32();
        if (cc < 0 || cc > MaxWireCaravans) throw new InvalidDataException($"caravan count out of range: {cc}");
        var caravans = new TradeCaravanPin[cc];
        for (int i = 0; i < cc; i++)
        {
            long id = r.ReadInt64();
            float x = r.ReadSingle(), z = r.ReadSingle();
            string from = ReadShort(r), to = ReadShort(r), good = ReadShort(r);
            float amount = r.ReadSingle();
            byte flags = r.ReadByte();
            int fromSite = r.ReadInt32(), toSite = r.ReadInt32();
            bool treasure = (flags & 4) != 0;
            caravans[i] = new TradeCaravanPin(id, x, z, from, to, good, amount, (flags & 1) != 0, (flags & 2) != 0, treasure, treasure ? r.ReadSingle() : 0, (flags & 8) != 0,
                fromSite, toSite, (flags & 16) != 0);
        }

        return new TradeMapSnapshot(hours, edges, caravans);
    }

    static void WriteShort(BinaryWriter w, string? s)
    {
        if (string.IsNullOrEmpty(s)) { w.Write(""); return; }
        w.Write(s.Length <= MaxWireString ? s : s[..MaxWireString]);
    }

    static string ReadShort(BinaryReader r)
    {
        string s = r.ReadString();
        return s.Length <= MaxWireString ? s : throw new InvalidDataException("TradeMapSnapshot string too long");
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
