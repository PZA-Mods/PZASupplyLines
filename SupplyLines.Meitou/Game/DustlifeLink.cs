// PZA's Supply Lines for Meitou: optional reflection link to Dustlife (design sections 6 and 7). Author: PZA. Licence: GPLv3 or later.
// Reads DustlifeApi.Places (siege state) and DustlifeApi.News (hostile bands raising road risk). Zero hard dependency; never throws.
using System.Reflection;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>
/// Reads <c>Dustlife.DustlifeApi</c> by reflection when Dustlife is loaded: syncs <see cref="Node.Besieged"/> from
/// <c>DustlifeApi.Places()</c> and raises <see cref="RoadEdge.HostileBandsNear"/> on edges near recent war marches/raids.
/// </summary>
public sealed class DustlifeLink(Func<Type?>? find = null)
{
    readonly Func<Type?> _find = find ?? FindDustlife;
    PropertyInfo? _active, _generation;
    MethodInfo? _places, _news;
    bool _bound;
    long _lastGen = -1;
    long _lastSeq;

    public bool Bound => _bound;
    public int Syncs, BesiegedCount, WarEventsRead, RaidsApplied, Failed;

    static Type? FindDustlife() => AppDomain.CurrentDomain.GetAssemblies()
        .FirstOrDefault(a => a.GetName().Name == "Dustlife")?.GetType("Dustlife.DustlifeApi");

    bool Bind()
    {
        if (_bound) return true;
        Type? t;
        try { t = _find(); }
        catch (Exception) { return false; }
        if (t == null) return false;
        if (t.GetField("Version", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is not int v || v < 2) return false;
        _active = t.GetProperty("Active", BindingFlags.Public | BindingFlags.Static);
        _generation = t.GetProperty("Generation", BindingFlags.Public | BindingFlags.Static);
        _places = t.GetMethod("Places", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes);
        _news = t.GetMethod("News", BindingFlags.Public | BindingFlags.Static, [typeof(long)]);
        _bound = _places != null;
        return _bound;
    }

    /// <summary>Syncs siege state and war-driven road risk from Dustlife (once per game hour). Decays road risk slightly each step.</summary>
    public void Sync(SupplyWorld world)
    {
        if (!Bind()) return;
        try
        {
            if (_active?.GetValue(null) is bool on && !on) return;
            if (_generation?.GetValue(null) is long gen && gen != _lastGen)
            {
                _lastGen = gen;
                _lastSeq = 0;
            }

            // 1. Sync besieged flags from DustlifeApi.Places() via SetBesieged (triggers siege_began / 7-day siege_lifted recovery)
            if (_places?.Invoke(null, null) is IReadOnlyList<IReadOnlyDictionary<string, object>> places)
            {
                int besieged = 0;
                foreach (var row in places)
                {
                    if (!row.TryGetValue("Node", out var nv) || nv is not string nodeId) continue;
                    var node = world.Find(nodeId);
                    if (node == null) continue;
                    bool b = row.TryGetValue("Besieged", out var bv) && bv is true;
                    world.SetBesieged(nodeId, b);
                    if (b) besieged++;
                }
                BesiegedCount = besieged;
            }

            // 2. Decay hostile band counts on roads, then add fresh marches/raids from DustlifeApi.News(sinceSeq)
            if (world.Roads is { } roads)
            {
                foreach (var e in roads.Edges)
                    if (e.HostileBandsNear > 0) e.HostileBandsNear--;
            }

            if (_news?.Invoke(null, [_lastSeq]) is IReadOnlyList<IReadOnlyDictionary<string, object>> news)
            {
                foreach (var ev in news)
                {
                    if (ev.TryGetValue("Seq", out var sv) && sv is long seq && seq > _lastSeq) _lastSeq = seq;
                    string key = ev.TryGetValue("Key", out var kv) ? kv?.ToString() ?? "" : "";
                    if (key is not ("march" or "raid" or "siege" or "siege_began")) continue;
                    if (!ev.TryGetValue("Node", out var nv) || nv is not string nodeId || nodeId.Length == 0) continue;
                    if (world.Roads is { } r)
                    {
                        foreach (var e in r.Neighbors(nodeId))
                            if (e.HostileBandsNear < 5) e.HostileBandsNear++;
                    }
                    if (key == "raid")
                    {
                        string? faction = ev.TryGetValue("Faction", out var fv) ? fv?.ToString() : null;
                        if (world.ApplyRaidShock(nodeId, null, world.Cfg.RaidLossFrac, faction) > 0)
                            RaidsApplied++;
                    }
                    WarEventsRead++;
                }
            }

            Syncs++;
        }
        catch (Exception)
        {
            Failed++;
        }
    }

    public string Summary() =>
        $"Dustlife: {(_bound ? "linked" : "not found")}, {Syncs} syncs, {BesiegedCount} besieged, {WarEventsRead} war alerts, {Failed} failed";
}
