// PZA's Supply Lines for Meitou: reads The Wasteland Remembers' town impacts (WastelandApi v7, TownImpacts) by reflection. Author: PZA.
// Licence: GPLv3 or later. Zero hard dependency; never throws.
//
// TWR publishes what the player does to a town as neutral rows, oldest first, newer than the seq passed: Seq, Hours, Kind (goods_taken,
// townsfolk_downed, townsfolk_killed), Node (town:<InstanceId>), Town, Faction, Item (record id, empty for townsfolk), Units, Value (base
// cats), Seen. Not saved by TWR: a loaded game starts empty. Supply Lines keeps the last seq it read.
using System.Collections;
using System.Reflection;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>One row of TWR's town impacts, as Supply Lines uses it.</summary>
public sealed record TownImpact(long Seq, string Kind, string Node, string Item, int Units);

public sealed class TownImpactsLink(Func<Type?>? find = null)
{
    /// <summary>A stolen item's worth in Supply Lines' units: a food item is a day's meal (0.05, a person eats 0.05 a day); anything
    /// else counts 1 a piece. Assumption, like the rest of the unit table.</summary>
    public const double FoodPerItem = 0.05, OtherPerItem = 1.0;
    /// <summary>Days of a townsperson's work lost: downed (back on their feet in about a day), killed (until the town replaces them).</summary>
    public const double DownedDays = 1, KilledDays = 3;
    public const int MaxPerPoll = 200;

    readonly Func<Type?> _find = find ?? FindTwr;
    MethodInfo? _impacts;
    Func<long>? _latest;
    bool _bound, _tried, _skipBacklog;
    long _lastSeq;

    public bool Bound => _bound;
    public long LastSeq => _lastSeq;
    public int Thefts, Downed, Killed, Unknown, Failed;
    public double GoodsTaken, WorkLost;

    static Type? FindTwr() => AppDomain.CurrentDomain.GetAssemblies()
        .FirstOrDefault(a => a.GetName().Name == "LivingWastelandMeitou")?.GetType("LivingWasteland.MeitouMod.WastelandApi");

    /// <summary>A new or loaded world. TWR's seq keeps rising across loads but its list starts empty, so the first read after this starts
    /// from TownImpactsLatest (TWR's author, 2026-12-08), never from a seq Supply Lines kept.</summary>
    public void Reset() { _lastSeq = 0; _tried = false; _bound = false; _impacts = null; _latest = null; _skipBacklog = true; }

    bool Bind()
    {
        if (_bound) return true;
        if (_tried) return false;
        _tried = true;
        Type? t;
        try { t = _find(); }
        catch (Exception) { return false; }
        if (t == null) return false;
        if (t.GetField("Version", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is not int v || v < 7) return false;
        _impacts = t.GetMethod("TownImpacts", BindingFlags.Public | BindingFlags.Static, [typeof(long)]);
        _latest = Latest(t);
        _bound = _impacts != null;
        return _bound;
    }

    /// <summary>TownImpactsLatest as TWR gives it: a static property, field or method returning the newest seq handed out (0 before any).</summary>
    static Func<long>? Latest(Type t)
    {
        const BindingFlags F = BindingFlags.Public | BindingFlags.Static;
        if (t.GetProperty("TownImpactsLatest", F) is { } p) return () => Long(p.GetValue(null));
        if (t.GetField("TownImpactsLatest", F) is { } f) return () => Long(f.GetValue(null));
        if (t.GetMethod("TownImpactsLatest", F, Type.EmptyTypes) is { } m) return () => Long(m.Invoke(null, null));
        return null;
    }

    /// <summary>Retries binding (TWR may load after Supply Lines' world starts).</summary>
    public void Retry() { if (!_bound) _tried = false; }

    /// <summary>Rows newer than the last one read, oldest first (at most <see cref="MaxPerPoll"/>).</summary>
    public List<TownImpact> Read()
    {
        var list = new List<TownImpact>();
        if (!Bind()) return list;
        if (_skipBacklog)
        {
            _skipBacklog = false;
            try { if (_latest != null) _lastSeq = Math.Max(_lastSeq, _latest()); }
            catch (Exception) { Failed++; }
            return list;
        }
        object? result;
        try { result = _impacts!.Invoke(null, [_lastSeq]); }
        catch (Exception) { Failed++; return list; }
        if (result is not IEnumerable rows) return list;
        foreach (var row in rows)
        {
            if (list.Count >= MaxPerPoll) break;
            if (row == null) continue;
            long seq = Long(Get(row, "Seq"));
            if (seq <= _lastSeq) continue;
            list.Add(new TownImpact(seq, Get(row, "Kind")?.ToString() ?? "", Get(row, "Node")?.ToString() ?? "",
                Get(row, "Item")?.ToString() ?? "", (int)Math.Clamp(Long(Get(row, "Units")), 0, 100_000)));
        }
        if (list.Count > 0) _lastSeq = list.Max(r => r.Seq);
        return list;
    }

    /// <summary>Applies one row to the world: a theft takes the item's good, townsfolk downed or killed lose the town their work.</summary>
    public double Apply(SupplyWorld w, Func<string, Good?> classify, TownImpact r)
    {
        if (w.Find(r.Node) == null || r.Units <= 0) return 0;
        switch (r.Kind)
        {
            case "goods_taken":
                if (classify(r.Item) is not { } g || g == Good.Labour) { Unknown++; return 0; }
                double amount = r.Units * (Goods.IsFood(g) ? FoodPerItem : OtherPerItem);
                double took = w.ApplyTheft(r.Node, g, amount);
                Thefts++; GoodsTaken += took;
                return took;
            case "townsfolk_downed":
                Downed += r.Units;
                double d = w.ApplyWorkLost(r.Node, r.Units, DownedDays, killed: false);
                WorkLost += d;
                return d;
            case "townsfolk_killed":
                Killed += r.Units;
                double k = w.ApplyWorkLost(r.Node, r.Units, KilledDays, killed: true);
                WorkLost += k;
                return k;
            default:
                Unknown++;
                return 0;
        }
    }

    static object? Get(object row, string key)
    {
        try
        {
            if (row is IDictionary<string, object> d) return d.TryGetValue(key, out var v) ? v : null;
            if (row is IReadOnlyDictionary<string, object> r) return r.TryGetValue(key, out var v2) ? v2 : null;
            var t = row.GetType();
            return t.GetProperty(key)?.GetValue(row) ?? t.GetField(key)?.GetValue(row);
        }
        catch (Exception) { return null; }
    }

    static long Long(object? v) => v switch
    {
        long l => l, int i => i, double d when double.IsFinite(d) => (long)d, float f when float.IsFinite(f) => (long)f,
        string s when long.TryParse(s, out var p) => p,
        _ => 0,
    };

    public string Summary() =>
        $"TWR town impacts: {(_bound ? "linked" : "not found (needs TWR with WastelandApi 7)")}, {Thefts} thefts ({GoodsTaken:F1} goods), " +
        $"{Downed} downed, {Killed} killed ({WorkLost:F1} goods of work lost), {Unknown} not counted, {Failed} failed";
}
