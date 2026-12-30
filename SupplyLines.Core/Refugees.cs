// PZA's Supply Lines: refugees from hungry towns (0.10.4, standalone-payoffs plan step 5). Author: PZA. Licence: GPLv3 or later.
namespace PZA.SupplyLines;

/// <summary>One group of townsfolk living away from home: <see cref="People"/> moved from <see cref="From"/> to <see cref="To"/>.</summary>
public sealed class RefugeeFlight
{
    public string From { get; init; } = "";
    public string To { get; init; } = "";
    public int People { get; init; }
    public double LeftHour { get; init; }
    /// <summary>Hours home has been fed at or above <see cref="Refugees.HomeFed"/> since they left (reset when it drops back).</summary>
    public double HomeFedHours { get; set; }
}

/// <summary>
/// A town fed under <see cref="LowFed"/> for <see cref="HoursUnder"/> hours sends a share of its residents down the road to the cheapest
/// reachable town of its faction fed at or above <see cref="HomeFed"/>. The counts move: home's <see cref="Node.Residents"/> drops, the
/// host's rises, so each eats where it is. They go home once home has been fed for <see cref="ReturnHours"/> and holds
/// <see cref="ReturnStockDays"/> days of their food. One group away per town at a time; <see cref="CooldownHours"/> before the next.
/// Residents are rebuilt from the game at every load, so the groups away are saved and <see cref="Reapply"/> moves them again.
/// Invariant (R1): the residents summed over all places never change, by leaving, returning or reapplying.
/// </summary>
public sealed class Refugees
{
    public const double LowFed = 1.0 / 3.0, HomeFed = 0.9;
    public double HoursUnder { get; set; } = 72;
    public double ReturnHours { get; set; } = 48;
    public double ReturnStockDays { get; set; } = 3;
    public double CooldownHours { get; set; } = 168;
    public double Share { get; set; } = 0.25;
    public int MinGroup { get; set; } = 2;
    public int MaxGroup { get; set; } = 12;
    /// <summary>A town never sends away people that would leave fewer than this at home.</summary>
    public int MinStay { get; set; } = 2;
    /// <summary>A host takes in at most this share of its own (pre-refugee) residents.</summary>
    public double HostShare { get; set; } = 0.5;
    /// <summary>Straight-line reach (map units) when the world has no road graph.</summary>
    public double MaxDistance { get; set; } = 30000;
    public const int MaxFlights = 256;

    readonly List<RefugeeFlight> _flights = [];
    readonly Dictionary<string, double> _underHours = new(StringComparer.Ordinal);
    readonly Dictionary<string, double> _lastReturn = new(StringComparer.Ordinal);

    public IReadOnlyList<RefugeeFlight> Flights => _flights;
    public long Left, Returned, PeopleLeft, PeopleReturned, NoHost;

    public void Reset()
    {
        _flights.Clear(); _underHours.Clear(); _lastReturn.Clear();
        Left = Returned = PeopleLeft = PeopleReturned = NoHost = 0;
    }

    /// <summary>People from <paramref name="nodeId"/> living away; people living at <paramref name="nodeId"/> as guests.</summary>
    public int Away(string nodeId) { int s = 0; foreach (var f in _flights) if (f.From == nodeId) s += f.People; return s; }
    public int Hosted(string nodeId) { int s = 0; foreach (var f in _flights) if (f.To == nodeId) s += f.People; return s; }

    /// <summary>One step of <paramref name="hours"/> after the world stepped. Returns the number of groups that left or came home.</summary>
    public int Step(SupplyWorld w, Func<string, double> fedOf, double hours)
    {
        if (!(hours > 0) || !double.IsFinite(hours)) return 0;
        int moved = ReturnHome(w, fedOf, hours);
        foreach (var n in w.Nodes)
        {
            if (n.IsPlayerBase || n.Residents <= 0) { _underHours.Remove(n.Id); continue; }
            double fed = fedOf(n.Id);
            if (!(fed < LowFed)) { _underHours.Remove(n.Id); continue; }
            double under = _underHours.GetValueOrDefault(n.Id) + hours;
            _underHours[n.Id] = under;
            if (under < HoursUnder || _flights.Count >= MaxFlights) continue;
            if (Away(n.Id) > 0 || Hosted(n.Id) > 0) continue;                       // one move per town; a host doesn't send its guests on
            if (_lastReturn.TryGetValue(n.Id, out double last) && w.Hours - last < CooldownHours) continue;
            int group = GroupSize(n.Residents);
            if (group <= 0) continue;
            if (Host(w, n, group, fedOf) is not { } host) { NoHost++; _underHours[n.Id] = 0; continue; }
            n.Residents -= group;
            host.Residents += group;
            _flights.Add(new RefugeeFlight { From = n.Id, To = host.Id, People = group, LeftHour = w.Hours });
            _underHours.Remove(n.Id);
            Left++; PeopleLeft += group; moved++;
            w.RecordEvent("refugees_left", n.Id, host.Id, n.Holder.Faction, Good.Grain, group);
        }
        return moved;
    }

    /// <summary>How many of <paramref name="residents"/> leave: <see cref="Share"/> rounded up, clamped to [MinGroup, MaxGroup], never
    /// leaving fewer than <see cref="MinStay"/>; 0 when that is under <see cref="MinGroup"/>.</summary>
    public int GroupSize(int residents)
    {
        if (residents <= 0) return 0;
        int g = Math.Clamp((int)Math.Ceiling(residents * Share - 1e-9), MinGroup, MaxGroup);
        g = Math.Min(g, residents - MinStay);
        return g >= MinGroup ? g : 0;
    }

    Node? Host(SupplyWorld w, Node from, int group, Func<string, double> fedOf)
    {
        Node? best = null;
        double bestCost = double.PositiveInfinity;
        foreach (var h in w.Nodes)
        {
            if (ReferenceEquals(h, from) || h.IsPlayerBase || h.Asleep || h.Besieged || h.Residents <= 0) continue;
            if (!string.Equals(h.Holder.Faction, from.Holder.Faction, StringComparison.Ordinal)) continue;
            if (!(fedOf(h.Id) >= HomeFed) || Away(h.Id) > 0) continue;
            int own = h.Residents - Hosted(h.Id);
            if (Hosted(h.Id) + group > HostShare * Math.Max(0, own)) continue;
            double cost;
            if (w.Roads != null)
            {
                var path = w.Roads.FindPath(from.Id, h.Id, id => w.Find(id) is not { Besieged: true }, w.Cfg, w.Cfg.MaxRouteCost);
                if (path is not { } p) continue;
                cost = p.Cost;
            }
            else
            {
                cost = Math.Sqrt((h.X - from.X) * (h.X - from.X) + (h.Z - from.Z) * (h.Z - from.Z));
                if (!(cost <= MaxDistance)) continue;
            }
            if (cost < bestCost || (cost == bestCost && best != null && string.CompareOrdinal(h.Id, best.Id) < 0)) { best = h; bestCost = cost; }
        }
        return best;
    }

    int ReturnHome(SupplyWorld w, Func<string, double> fedOf, double hours)
    {
        int moved = 0;
        for (int i = _flights.Count - 1; i >= 0; i--)
        {
            var f = _flights[i];
            var home = w.Find(f.From);
            var host = w.Find(f.To);
            if (home == null || host == null) { _flights.RemoveAt(i); continue; }   // a place gone: they settle where they are
            if (fedOf(home.Id) >= HomeFed) f.HomeFedHours += hours; else f.HomeFedHours = 0;
            if (f.HomeFedHours < ReturnHours) continue;
            double need = (w.Cfg.CivFood * f.People) * ReturnStockDays;
            if (FoodStock(home) < need) continue;
            int back = Math.Min(f.People, Math.Max(0, host.Residents));
            host.Residents -= back;
            home.Residents += back;
            _flights.RemoveAt(i);
            _lastReturn[home.Id] = w.Hours;
            Returned++; PeopleReturned += back; moved++;
            w.RecordEvent("refugees_returned", home.Id, host.Id, home.Holder.Faction, Good.Grain, back);
        }
        return moved;
    }

    static double FoodStock(Node n)
    {
        double s = 0;
        for (int g = 0; g < Goods.Count; g++) if (n.Culture.Eats((Good)g)) s += Math.Max(0, n.Stock[g]);
        return s;
    }

    /// <summary>After a load (residents rebuilt from the game): moves every saved group again. Groups whose places are gone, or whose
    /// home no longer has the people, are dropped. Returns the people moved.</summary>
    public int Reapply(SupplyWorld w)
    {
        int moved = 0;
        for (int i = _flights.Count - 1; i >= 0; i--)
        {
            var f = _flights[i];
            var home = w.Find(f.From);
            var host = w.Find(f.To);
            if (home == null || host == null || ReferenceEquals(home, host) || f.People <= 0 || home.Residents < f.People)
            {
                _flights.RemoveAt(i);
                continue;
            }
            home.Residents -= f.People;
            host.Residents += f.People;
            moved += f.People;
        }
        return moved;
    }

    /// <summary>0.20.0: towns were counted again (a town changed hands): gives each place in <paramref name="residents"/> its new number and puts
    /// the groups away on top, as <see cref="Reapply"/> does after a load. A group whose home no longer has the people is dropped: they stay
    /// away for good. A player base hosting guests keeps its own count.</summary>
    public void Rebase(SupplyWorld w, IReadOnlyDictionary<string, int> residents)
    {
        foreach (var (id, count) in residents) if (w.Find(id) is { } n) n.Residents = Math.Max(0, count);
        for (int i = _flights.Count - 1; i >= 0; i--)
        {
            var f = _flights[i];
            var home = w.Find(f.From);
            var host = w.Find(f.To);
            if (home == null || host == null) { _flights.RemoveAt(i); continue; }
            bool counted = residents.ContainsKey(f.From), guest = residents.ContainsKey(f.To);
            if (counted && home.Residents < f.People)
            {
                if (!guest) host.Residents = Math.Max(0, host.Residents - f.People);
                _flights.RemoveAt(i);
                continue;
            }
            if (counted) home.Residents -= f.People;
            if (guest) host.Residents += f.People;
        }
    }

    /// <summary>Everyone goes home now (the setting turned off). Returns the people moved.</summary>
    public int SendAllHome(SupplyWorld w)
    {
        int moved = 0;
        foreach (var f in _flights)
        {
            if (w.Find(f.From) is not { } home || w.Find(f.To) is not { } host) continue;
            int back = Math.Min(f.People, Math.Max(0, host.Residents));
            host.Residents -= back;
            home.Residents += back;
            moved += back;
        }
        _flights.Clear();
        _underHours.Clear();
        return moved;
    }

    public string Summary() =>
        $"refugees: {_flights.Count} group(s) away ({SumAway()} people), {Left} left, {Returned} came home, {NoHost} found no town to take them";

    int SumAway() { int s = 0; foreach (var f in _flights) s += f.People; return s; }

    const int Magic = 0x46525A50; // "PZRF"
    const int Version = 1;

    public void Write(Stream s)
    {
        using var w = new BinaryWriter(s, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(Magic); w.Write(Version); w.Write(_flights.Count);
        foreach (var f in _flights) { w.Write(f.From); w.Write(f.To); w.Write(f.People); w.Write(f.LeftHour); w.Write(f.HomeFedHours); }
        w.Write(_lastReturn.Count);
        foreach (var (id, h) in _lastReturn) { w.Write(id); w.Write(h); }
    }

    /// <summary>Reads a saved block. Throws only InvalidDataException, and then nothing has changed.</summary>
    public void Read(Stream s)
    {
        var flights = new List<RefugeeFlight>();
        var last = new Dictionary<string, double>(StringComparer.Ordinal);
        try
        {
            using var r = new BinaryReader(s, System.Text.Encoding.UTF8, leaveOpen: true);
            if (r.ReadInt32() != Magic) throw new InvalidDataException("not a refugees block");
            int v = r.ReadInt32();
            if (v != Version) throw new InvalidDataException($"refugees version {v}");
            int count = r.ReadInt32();
            if (count < 0 || count > MaxFlights) throw new InvalidDataException($"{count} refugee groups");
            for (int i = 0; i < count; i++)
            {
                string from = r.ReadString(), to = r.ReadString();
                int people = r.ReadInt32();
                double leftHour = r.ReadDouble(), fedHours = r.ReadDouble();
                if (people <= 0 || people > 10000 || !double.IsFinite(leftHour) || !double.IsFinite(fedHours) || fedHours < 0)
                    throw new InvalidDataException($"refugee group {i}");
                flights.Add(new RefugeeFlight { From = from, To = to, People = people, LeftHour = leftHour, HomeFedHours = fedHours });
            }
            int lc = r.ReadInt32();
            if (lc < 0 || lc > 100000) throw new InvalidDataException($"{lc} refugee cooldowns");
            for (int i = 0; i < lc; i++)
            {
                string id = r.ReadString();
                double h = r.ReadDouble();
                if (!double.IsFinite(h)) throw new InvalidDataException("refugee cooldown");
                last[id] = h;
            }
        }
        catch (EndOfStreamException e) { throw new InvalidDataException("refugees block cut short", e); }
        catch (IOException e) { throw new InvalidDataException("refugees block unreadable", e); }
        Reset();
        _flights.AddRange(flights);
        foreach (var (k, h) in last) _lastReturn[k] = h;
    }

    /// <summary>Deterministic 64-bit FNV-1a hash of the refugee flights and cooldowns.</summary>
    public ulong StateHash()
    {
        ulong h = 14695981039346656037UL;
        static ulong Mix(ulong x, ulong v) { x ^= v; return x * 1099511628211UL; }
        h = Mix(h, (ulong)_flights.Count);
        foreach (var f in _flights)
        {
            foreach (char c in f.From) h = Mix(h, c);
            foreach (char c in f.To) h = Mix(h, c);
            h = Mix(h, (ulong)f.People);
            h = Mix(h, (ulong)BitConverter.DoubleToInt64Bits(f.LeftHour));
            h = Mix(h, (ulong)BitConverter.DoubleToInt64Bits(f.HomeFedHours));
        }
        h = Mix(h, (ulong)_lastReturn.Count);
        foreach (var (k, v) in _lastReturn.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            foreach (char c in k) h = Mix(h, c);
            h = Mix(h, (ulong)BitConverter.DoubleToInt64Bits(v));
        }
        return h;
    }
}
