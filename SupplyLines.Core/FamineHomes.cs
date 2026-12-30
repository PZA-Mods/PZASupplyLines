// PZA's Supply Lines: which homes of a starving town look run-down (0.19.0). Author: PZA. Licence: GPLv3 or later.
// A look only: no building is ever harmed, nobody moves out, nothing in the economy reads it. Design: PZA's town ruin and repair notes, section 6.
namespace PZA.SupplyLines;

/// <summary>The homes of a place that may look run-down, by building key, outermost first; the same order on every machine and after every load.
/// Shops, bars, walls, machines, ruins and what a player owns are not among them.</summary>
public interface IHomeHost
{
    IReadOnlyList<string> Homes(string nodeId);
    /// <summary>All its standing houses, those shops and bars too: the share is of these, so a town of shops with a few homes shows its hunger as well.</summary>
    int Houses(string nodeId);
}

/// <summary>
/// A town fed under <see cref="Hungry"/> for <see cref="StartHours"/> in a row starts to look run-down, home by home up to a share set by how bad it
/// is; fed at <see cref="FedAgain"/> or more for <see cref="RecoverHours"/> in a row it clears up again, last home first. Between the two it stays as
/// it is, so a town on the edge doesn't flicker. Its own save section, with the towns' fed shares: without them a load would start every town as fed
/// and the clock again.
/// </summary>
public sealed class FamineHomes
{
    public const double Hungry = 0.5, FedAgain = TownFed.FullFed, PerDay = 0.07;
    public const int StartHours = 72, RecoverHours = 48, MinHouses = 4;

    /// <summary>The largest share of the houses at this fed share.</summary>
    public static double Share(double fed) => fed >= Hungry ? 0 : fed >= 0.33 ? 0.20 : fed >= 0.15 ? 0.35 : 0.50;

    /// <summary>The most homes run-down in a town of <paramref name="houses"/>: small villages are left alone, else at least one.</summary>
    public static int Most(int houses, double fed) => houses < MinHouses || !(fed < Hungry) ? 0 : Math.Max(1, (int)(Share(fed) * houses + 1e-9));

    sealed class Town
    {
        public int Bad, Good;                   // hours in a row
        public double Due;                      // homes due now; the first comes at once, the next at PerDay
        public readonly List<string> Homes = [];
    }

    readonly Dictionary<string, Town> _towns = new(StringComparer.Ordinal);

    /// <summary>Goes up whenever the list of homes changes.</summary>
    public long Version { get; private set; }
    /// <summary>Homes that came to look run-down, and that cleared up, since the world started.</summary>
    public long Worn, Cleared;

    public int Count => _towns.Values.Sum(t => t.Homes.Count);
    public int Places => _towns.Values.Count(t => t.Homes.Count > 0);
    public IReadOnlyList<string> Of(string nodeId) => _towns.TryGetValue(nodeId, out var t) ? t.Homes : [];

    /// <summary>Every run-down home, sorted.</summary>
    public string[] All() => [.. _towns.Values.SelectMany(t => t.Homes).Order(StringComparer.Ordinal)];

    public void Reset()
    {
        if (Count > 0) Version++;
        _towns.Clear();
    }

    /// <summary>Lived-in towns that eat from their own store. A player's base is their own business.</summary>
    public static bool Applies(SupplyWorld w, Node n) => Prosperity.Counts(n) && !n.IsPlayerBase && !n.Asleep && w.EatsPerDay(n) > 0;

    /// <summary>After the world stepped <paramref name="hours"/>.</summary>
    public void Step(SupplyWorld w, Func<string, double> fed, IHomeHost host, int hours)
    {
        foreach (var n in w.Nodes)
            if (Applies(w, n)) StepTown(n.Id, fed(n.Id), host, hours);
            else Drop(n.Id);
        if (_towns.Keys.Where(id => w.Find(id) is null).ToList() is { Count: > 0 } gone) gone.ForEach(Drop);
    }

    void Drop(string id)
    {
        if (_towns.Remove(id, out var t) && t.Homes.Count > 0) Version++;
    }

    /// <summary>One town, <paramref name="hours"/> on at this fed share.</summary>
    public void StepTown(string id, double fed, IHomeHost host, int hours)
    {
        if (!double.IsFinite(fed)) fed = 1;
        if (!_towns.TryGetValue(id, out var t))
        {
            if (!(fed < Hungry)) return;
            _towns[id] = t = new();
        }

        IReadOnlyList<string>? may = null;
        int houses = -1;
        if (t.Homes.Count > 0)
        {
            may = host.Homes(id);
            // one that was ruined, bought or turned into a shop is no longer ours to draw
            if (t.Homes.RemoveAll(new HashSet<string>(t.Homes.Except(may, StringComparer.Ordinal), StringComparer.Ordinal).Contains) > 0) Version++;
        }
        for (int h = 0; h < hours; h++)
        {
            t.Bad = fed < Hungry ? Math.Min(t.Bad + 1, StartHours) : 0;
            t.Good = fed >= FedAgain ? Math.Min(t.Good + 1, RecoverHours) : 0;
            bool spread = t.Bad >= StartHours, clear = t.Good >= RecoverHours && t.Homes.Count > 0;
            if (!spread && !clear) { t.Due = 1; continue; }

            may ??= host.Homes(id);
            if (houses < 0) houses = host.Houses(id);
            if (t.Due >= 1 - 1e-9)
            {
                if (clear)
                {
                    t.Homes.RemoveAt(t.Homes.Count - 1);
                    Cleared++;
                }
                else if (t.Homes.Count < Most(houses, fed) && may.FirstOrDefault(k => !t.Homes.Contains(k)) is { } next)
                {
                    t.Homes.Add(next);
                    Worn++;
                }
                else continue;                                             // as many as this hunger makes: the next is due when it gets worse
                t.Due -= 1;
                Version++;
            }
            t.Due += Math.Max(1, PerDay * houses) / 24;
        }
        if (t.Homes.Count == 0 && t.Bad == 0) _towns.Remove(id);
    }

    public string Summary() => $"{Count} homes look run-down in {Places} starving towns ({Worn} since the world started, {Cleared} cleared up)";

    public ulong StateHash()
    {
        ulong h = 14695981039346656037UL;
        void Add(ulong v) => h = (h ^ v) * 1099511628211UL;
        foreach (var (id, t) in _towns.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            foreach (char c in id) Add(c);
            Add((ulong)t.Bad); Add((ulong)t.Good); Add((ulong)BitConverter.DoubleToInt64Bits(t.Due));
            foreach (string k in t.Homes) { foreach (char c in k) Add(c); Add(0xFFFF); }
        }
        return h;
    }

    const int Magic = 0x48465A50, SaveVersion = 1, MaxTowns = 100_000, MaxHomes = 10_000; // "PZFH"

    public void Write(Stream stream, TownFed fed)
    {
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(Magic); w.Write(SaveVersion);
        var hungry = fed.Below(1).ToList();
        w.Write(hungry.Count);
        foreach (var (id, share) in hungry) { w.Write(id); w.Write(share); }
        w.Write(_towns.Count);
        foreach (var (id, t) in _towns.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            w.Write(id); w.Write(t.Bad); w.Write(t.Good); w.Write(t.Due); w.Write(t.Homes.Count);
            foreach (string k in t.Homes) w.Write(k);
        }
    }

    /// <summary>Reads a saved section. Throws only InvalidDataException, and then nothing has changed.</summary>
    public void Read(Stream stream, TownFed fed)
    {
        var shares = new Dictionary<string, double>(StringComparer.Ordinal);
        var towns = new Dictionary<string, Town>(StringComparer.Ordinal);
        try
        {
            using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            if (r.ReadInt32() != Magic || r.ReadInt32() != SaveVersion) throw new InvalidDataException("not a famine section");
            for (int i = 0, n = Number(r.ReadInt32(), MaxTowns); i < n; i++)
            {
                string id = r.ReadString();
                double share = r.ReadDouble();
                if (!(share >= 0 && share <= 1) || !shares.TryAdd(id, share)) throw new InvalidDataException("a fed share out of range or twice");
            }
            for (int i = 0, n = Number(r.ReadInt32(), MaxTowns); i < n; i++)
            {
                string id = r.ReadString();
                var t = new Town { Bad = Number(r.ReadInt32(), StartHours), Good = Number(r.ReadInt32(), RecoverHours), Due = r.ReadDouble() };
                if (!(t.Due >= 0 && t.Due <= MaxHomes)) throw new InvalidDataException("homes due out of range");
                var once = new HashSet<string>(StringComparer.Ordinal);
                for (int k = 0, homes = Number(r.ReadInt32(), MaxHomes); k < homes; k++)
                {
                    string key = r.ReadString();
                    if (!once.Add(key)) throw new InvalidDataException("a home twice");
                    t.Homes.Add(key);
                }
                if (!towns.TryAdd(id, t)) throw new InvalidDataException("a town twice");
            }
        }
        catch (Exception e) when (e is IOException or ArgumentException or FormatException or System.Text.DecoderFallbackException) { throw new InvalidDataException(e.Message, e); }

        fed.Restore(shares);
        _towns.Clear();
        foreach (var (id, t) in towns) _towns[id] = t;
        Version++;

        static int Number(int n, int most) => n >= 0 && n <= most ? n : throw new InvalidDataException($"a count of {n}");
    }
}

/// <summary>The run-down homes as they are drawn: in a joined game the server sends them.</summary>
public sealed record FamineView(string[] Keys)
{
    public static readonly FamineView None = new([]);
    public const byte WireVersion = 1;
    public const int MaxKeys = 4096, MaxChars = 200;

    public void Write(BinaryWriter w)
    {
        w.Write(WireVersion);
        int n = Math.Min(Keys.Length, MaxKeys);
        w.Write(n);
        for (int i = 0; i < n; i++) w.Write(Keys[i]);
    }

    public static FamineView Read(BinaryReader r)
    {
        if (r.ReadByte() != WireVersion) throw new InvalidDataException("another version's run-down homes");
        int n = r.ReadInt32();
        if (n < 0 || n > MaxKeys) throw new InvalidDataException($"{n} run-down homes");
        var keys = new string[n];
        for (int i = 0; i < n; i++)
            if ((keys[i] = r.ReadString()).Length > MaxChars) throw new InvalidDataException("a building key too long");
        return new(keys);
    }
}
