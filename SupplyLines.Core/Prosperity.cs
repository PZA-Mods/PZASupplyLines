// PZA's Supply Lines: how well each town is doing (0.14.0; LogisticsCore#42's idea on our numbers). Author: PZA. Licence: GPLv3 or later.
namespace PZA.SupplyLines;

public enum ProsperityBand { Failing = 0, Struggling = 1, Steady = 2, Thriving = 3 }

/// <summary>
/// One read per lived-in town, from what the world already tracks: food in store and how well it ate, how short it is of materials, iron and
/// arms, its treasury, and goods arriving. Nothing in the economy reads it back. 0 to 1, smoothed over about two days; a new world starts every
/// town at <see cref="Neutral"/> ("steady"). The band changes only once the score is <see cref="Margin"/> past a threshold, so a town on the
/// edge doesn't flicker. Its own save section, so a load doesn't move a band.
/// </summary>
public sealed class Prosperity
{
    public const double Neutral = 0.85, SmoothHours = 48, ArrivalHours = 24 * 5, Margin = 0.03;
    public const double ThrivingAt = 0.90, SteadyAt = 0.65, StrugglingAt = 0.40;
    static readonly Good[] Wares = [Good.Materials, Good.Iron, Good.Arms];

    sealed class State { public double Score, Rate, Seen; public ProsperityBand Band; public bool Fresh = true; }
    readonly Dictionary<string, State> _byNode = new(StringComparer.Ordinal);
    /// <summary>Band changes since the world started.</summary>
    public long Changes;

    public void Reset() { _byNode.Clear(); Changes = 0; }

    /// <summary>Settlements only: a main town, a player base, or a place that makes something (a farm, a mine, a shop that restocks). Ruins, labs,
    /// robot garrisons and beast towers have people in the game's data but no trade of their own: they all sat at "failing" for good, 39 of the
    /// 42 failing places on the real map on day 40.</summary>
    public static bool Counts(Node n) => n.Kind != PlaceKind.Lair && !n.Holder.Unpeopled && (n.Residents > 0 || n.Counted is { Guards: > 0 })
        && (n.Kind == PlaceKind.Base || n.IsPlayerBase || Array.Exists(n.Make, m => m > 0));

    /// <summary>After the world stepped <paramref name="hours"/>.</summary>
    public void Update(SupplyWorld w, Func<string, double> fed, double hours)
    {
        if (!(hours > 0) || !double.IsFinite(hours)) return;
        double k = 1 - Math.Exp(-hours / SmoothHours), ka = 1 - Math.Exp(-hours / ArrivalHours);
        foreach (var n in w.Nodes)
        {
            if (!Counts(n)) { _byNode.Remove(n.Id); continue; }
            if (!_byNode.TryGetValue(n.Id, out var s)) _byNode[n.Id] = s = new State { Score = Neutral, Band = ProsperityBand.Steady };
            if (s.Fresh) { s.Fresh = false; s.Seen = n.Arrived; }                     // the counter starts at 0 with every world
            double perDay = Math.Max(0, n.Arrived - s.Seen) * 24 / hours;
            s.Seen = n.Arrived;
            s.Rate += ka * (perDay - s.Rate);
            s.Score = Math.Clamp(s.Score + k * (Now(w, n, fed(n.Id), s.Rate) - s.Score), 0, 1);
            var to = Next(s.Band, s.Score);
            if (to != s.Band) { s.Band = to; Changes++; }
        }
    }

    /// <summary>The unsmoothed score. A hungry town can't be saved by a full treasury: the score never passes 0.30 + 0.70 x food.</summary>
    public static double Now(SupplyWorld w, Node n, double fed, double arrivalsPerDay)
    {
        double target = w.FoodTarget(n), floor = Math.Min(w.FoodFloor(n), 0.9 * target);
        double store = target < 1 ? 1 : Math.Clamp((w.AllowedFood(n) - floor) / (target - floor), 0, 1);
        double ate = double.IsFinite(fed) ? Math.Clamp((fed - TownFed.LowFed) / (TownFed.FullFed - TownFed.LowFed), 0, 1) : 1;
        double food = 0.5 * store + 0.5 * Math.Min(store + 0.25, ate);
        double shorts = 0;
        int kinds = 0;
        foreach (var g in Wares)
        {
            if (w.Target(n, g) < 1) continue;
            shorts += w.Shortage(n, Goods.Key(g));
            kinds++;
        }
        double wares = kinds == 0 ? 1 : 1 - shorts / kinds;
        double tt = w.TargetTreasury(n), cats = tt < 1 ? 1 : Math.Max(0, n.Treasury) / tt;
        double busy = arrivalsPerDay > 0 && double.IsFinite(arrivalsPerDay) ? 1 - Math.Exp(-arrivalsPerDay / (0.25 * w.FoodNeed(n) + 1)) : 0;
        double extra = Math.Clamp(Math.Max(busy, cats - 1), 0, 1);
        double score = 0.40 * food + 0.25 * wares + 0.20 * Math.Min(1, cats) + 0.15 * extra;
        score = Math.Min(score, 0.30 + 0.70 * food);
        return double.IsFinite(score) ? Math.Clamp(score, 0, 1) : Neutral;
    }

    static double Floor(ProsperityBand b) => b switch
    {
        ProsperityBand.Thriving => ThrivingAt, ProsperityBand.Steady => SteadyAt, ProsperityBand.Struggling => StrugglingAt, _ => 0,
    };

    static ProsperityBand Next(ProsperityBand at, double score)
    {
        while (at < ProsperityBand.Thriving && score >= Floor(at + 1) + Margin) at++;
        while (at > ProsperityBand.Failing && score < Floor(at) - Margin) at--;
        return at;
    }

    /// <summary>The town's score and band; null for a place without one (or not stepped yet).</summary>
    public (double Score, ProsperityBand Band)? Of(string? node) => node != null && _byNode.TryGetValue(node, out var s) ? (s.Score, s.Band) : null;

    public static string Name(ProsperityBand b) => b.ToString().ToLowerInvariant();

    /// <summary>"3 thriving, 40 steady, 5 struggling, 1 failing".</summary>
    public string Summary()
    {
        var n = new int[4];
        foreach (var s in _byNode.Values) n[(int)s.Band]++;
        return $"{n[3]} thriving, {n[2]} steady, {n[1]} struggling, {n[0]} failing";
    }

    const int Magic = 0x50505A50, Version = 1, MaxTowns = 100_000; // "PZPP"

    public void Write(Stream stream)
    {
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(Magic); w.Write(Version); w.Write(_byNode.Count);
        foreach (var (id, s) in _byNode.OrderBy(p => p.Key, StringComparer.Ordinal)) { w.Write(id); w.Write(s.Score); w.Write(s.Rate); w.Write((byte)s.Band); }
    }

    /// <summary>Reads a saved section. Throws only InvalidDataException, and then nothing has changed.</summary>
    public void Read(Stream stream)
    {
        var read = new Dictionary<string, State>(StringComparer.Ordinal);
        try
        {
            using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            if (r.ReadInt32() != Magic || r.ReadInt32() != Version) throw new InvalidDataException("not a prosperity section");
            int count = r.ReadInt32();
            if (count < 0 || count > MaxTowns) throw new InvalidDataException($"{count} towns");
            for (int i = 0; i < count; i++)
            {
                string id = r.ReadString();
                double score = r.ReadDouble(), rate = r.ReadDouble();
                byte band = r.ReadByte();
                if (!(score >= 0 && score <= 1) || !(rate >= 0) || !double.IsFinite(rate) || band > (byte)ProsperityBand.Thriving
                    || !read.TryAdd(id, new State { Score = score, Rate = rate, Band = (ProsperityBand)band })) throw new InvalidDataException("prosperity values");
            }
        }
        catch (InvalidDataException) { throw; }
        catch (Exception e) when (e is not OutOfMemoryException) { throw new InvalidDataException("damaged prosperity section", e); }
        _byNode.Clear();
        foreach (var (id, s) in read) _byNode[id] = s;
        Changes = 0;
    }

    /// <summary>Deterministic 64-bit FNV-1a hash of the towns' prosperity state.</summary>
    public ulong StateHash()
    {
        ulong h = 14695981039346656037UL;
        static ulong Mix(ulong x, ulong v) { x ^= v; return x * 1099511628211UL; }
        h = Mix(h, (ulong)_byNode.Count);
        foreach (var (id, s) in _byNode.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            foreach (char c in id) h = Mix(h, c);
            h = Mix(h, (ulong)BitConverter.DoubleToInt64Bits(s.Score));
            h = Mix(h, (ulong)BitConverter.DoubleToInt64Bits(s.Rate));
            h = Mix(h, (ulong)s.Band);
        }
        return h;
    }
}
