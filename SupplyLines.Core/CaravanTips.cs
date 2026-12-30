// PZA's Supply Lines: word of caravans bound for places the player has not found (0.17.0). Author: PZA. Licence: GPLv3 or later.
// Changes nothing in the economy: a tip only lets the World Map show one caravan it would otherwise leave out.
namespace PZA.SupplyLines;

/// <summary>Traders tell a customer of a caravan on its way to a place the customer does not know, at most once per town in <see cref="RestHours"/>.</summary>
public sealed class CaravanTips
{
    /// <summary>Hours before the same town has news again.</summary>
    public double RestHours { get; init; } = 24;
    /// <summary>How far from the town the caravan may be (world units).</summary>
    public double Range { get; init; } = 60_000;
    /// <summary>A caravan nearer than this to its goal is not worth a tip.</summary>
    public double MinToGo { get; init; } = 5_000;
    public const int MaxSaved = 4096;

    readonly HashSet<long> _ids = [];
    readonly Dictionary<string, double> _told = new(StringComparer.Ordinal);

    public int Count => _ids.Count;
    public bool Has(long caravan) => _ids.Contains(caravan);

    /// <summary>The caravan the traders of <paramref name="town"/> speak of, now marked; null when they have no news. One that set out from this
    /// town comes first, then the nearest.</summary>
    public Caravan? Ask(SupplyWorld world, string town, Func<string, bool> known)
    {
        double now = world.Hours;
        if (world.Find(town) is not { } here || (_told.TryGetValue(town, out double last) && now >= last && now < last + RestHours)) return null;
        Caravan? best = null;
        (bool Elsewhere, double D2, long Id) bestKey = default;
        foreach (var c in world.Caravans)
        {
            if (c.Hidden || c.Treasure || c.Loot || c.Smuggler || c.Returning || _ids.Contains(c.Id) || c.To == town) continue;
            if (world.Find(c.To) is not { } to || known(c.To)) continue;
            var (x, z) = world.CaravanPosition(c);
            double d2 = Square(x - here.X, z - here.Z);
            if (!(d2 <= Range * Range) || !(Square(to.X - x, to.Z - z) >= MinToGo * MinToGo)) continue;
            var key = (c.From != town, d2, c.Id);
            if (best is null || key.CompareTo(bestKey) < 0) (best, bestKey) = (c, key);
        }
        if (best is null) return null;
        _ids.Add(best.Id);
        _told[town] = now;
        return best;
    }

    static double Square(double a, double b) => a * a + b * b;

    /// <summary>Forgets caravans that are gone and towns that may speak again.</summary>
    public void Prune(SupplyWorld world)
    {
        if (_ids.Count > 0)
        {
            var live = world.Caravans.Select(c => c.Id).ToHashSet();
            _ids.RemoveWhere(id => !live.Contains(id));
        }
        foreach (string t in _told.Where(k => world.Hours >= k.Value + RestHours || world.Hours < k.Value).Select(k => k.Key).ToList()) _told.Remove(t);
    }

    public void Reset() { _ids.Clear(); _told.Clear(); }

    const int Magic = 0x49545A50; // "PZTI"
    const int Version = 1;

    public void Write(Stream s)
    {
        using var w = new BinaryWriter(s, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(Magic); w.Write(Version);
        var ids = _ids.Order().Take(MaxSaved).ToList();
        w.Write(ids.Count);
        foreach (long id in ids) w.Write(id);
        var told = _told.OrderBy(k => k.Key, StringComparer.Ordinal).Take(MaxSaved).ToList();
        w.Write(told.Count);
        foreach (var (town, hour) in told) { w.Write(town); w.Write(hour); }
    }

    /// <summary>Reads a saved block. Throws only InvalidDataException, and then nothing has changed.</summary>
    public void Read(Stream s)
    {
        try
        {
            using var r = new BinaryReader(s, System.Text.Encoding.UTF8, leaveOpen: true);
            if (r.ReadInt32() != Magic) throw new InvalidDataException("not a caravan tips block");
            int v = r.ReadInt32();
            if (v != Version) throw new InvalidDataException($"caravan tips version {v}");
            int n = r.ReadInt32();
            if (n is < 0 or > MaxSaved) throw new InvalidDataException("caravan tips count");
            var ids = new List<long>();
            for (int i = 0; i < n; i++) ids.Add(r.ReadInt64());
            int m = r.ReadInt32();
            if (m is < 0 or > MaxSaved) throw new InvalidDataException("caravan tips towns");
            var told = new List<(string, double)>();
            for (int i = 0; i < m; i++)
            {
                string town = r.ReadString();
                double hour = r.ReadDouble();
                if (!double.IsFinite(hour)) throw new InvalidDataException("caravan tips hour");
                told.Add((town, hour));
            }
            Reset();
            _ids.UnionWith(ids);
            foreach (var (town, hour) in told) _told[town] = hour;
        }
        catch (EndOfStreamException e) { throw new InvalidDataException("caravan tips block cut short", e); }
        catch (IOException e) { throw new InvalidDataException("caravan tips block unreadable", e); }
        catch (FormatException e) { throw new InvalidDataException("caravan tips block unreadable", e); }
    }
}
