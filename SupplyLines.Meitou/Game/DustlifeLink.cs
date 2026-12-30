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
    /// <summary>0.14.0: who is raiding or besieging a place. Dustlife says "raid" when a party sets off, "siege_begin" when attackers of either
    /// kind are there, and "overrun" when they beat the defenders ("took..." when a place falls without that).</summary>
    readonly Dictionary<string, (string Faction, double Since, bool There, bool Raid)> _attacks = new(StringComparer.Ordinal);
    const double RaidHours = 24 * 10, SiegeHours = 24 * 60;
    public int AttacksUnderWay => _attacks.Count;
    public int ConquestsApplied;

    /// <summary>0.16.0: puts a new holder (a faction id, "" for nobody) in charge of a place; the flag says it was taken just now. Null: holders
    /// are not followed.</summary>
    public Action<Node, string, bool>? TakeOver { get; set; }
    /// <summary>A change of holder counts once it has stood a game day: a place can change hands three times in as many days.</summary>
    public const double HolderHours = 24;
    readonly HashSet<string> _seenHolders = new(StringComparer.Ordinal);
    readonly Dictionary<string, (string Holder, double Since)> _differs = new(StringComparer.Ordinal);
    public int HoldersFollowed;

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
    /// <param name="lootTravels">0.14.0: a raid's loot walks to the raiders' nearest place (Dustlife's own bands carry none); false: it is gone.</param>
    public void Sync(SupplyWorld world, bool lootTravels = true)
    {
        if (!Bind()) return;
        try
        {
            if (_active?.GetValue(null) is bool on && !on) return;
            bool old = false;                                              // Dustlife keeps its news in the save: what it tells first after a load has been paid for
            if (_generation?.GetValue(null) is long gen && gen != _lastGen)
            {
                old = true;
                _attacks.Clear();
                _seenHolders.Clear();
                _differs.Clear();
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
                    if (TakeOver != null && row.TryGetValue("Holder", out var hv) && hv is string holder) FollowHolder(node, holder, world.Hours);
                }
                BesiegedCount = besieged;
            }

            // 2. Decay hostile band counts on roads, then add fresh marches/raids from DustlifeApi.News(sinceSeq)
            if (world.Roads is { } roads)
            {
                foreach (var e in roads.Edges)
                    if (e.HostileBandsNear > 0) e.HostileBandsNear--;
                // 0.15.3: besiegers stay, so the roads by a besieged town stay dangerous until the siege ends (the decay took it away at once)
                foreach (var n in world.Nodes)
                    if (n.Besieged)
                        foreach (var e in roads.Neighbors(n.Id))
                            if (e.HostileBandsNear < 1) e.HostileBandsNear = 1;
            }

            if (_news?.Invoke(null, [_lastSeq]) is IReadOnlyList<IReadOnlyDictionary<string, object>> news)
            {
                foreach (var ev in news)
                {
                    if (ev.TryGetValue("Seq", out var sv) && sv is long seq && seq > _lastSeq) _lastSeq = seq;
                    string key = ev.TryGetValue("Key", out var kv) ? kv?.ToString() ?? "" : "";
                    FollowAttack(world, key, ev, old, lootTravels);
                    if (key is not ("march" or "raid" or "siege_begin")) continue;     // Dustlife's own keys; "siege_began" is ours
                    if (!ev.TryGetValue("Node", out var nv) || nv is not string nodeId || nodeId.Length == 0) continue;
                    if (world.Roads is { } r)
                    {
                        foreach (var e in r.Neighbors(nodeId))
                            if (e.HostileBandsNear < 5) e.HostileBandsNear++;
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

    /// <summary>0.16.0: the war's holder, where it differs from ours. The first look after a start or a load takes what the war had settled
    /// before at once; later changes wait <see cref="HolderHours"/>.</summary>
    void FollowHolder(Node node, string holder, double now)
    {
        bool first = _seenHolders.Add(node.Id);
        if (node.IsPlayerBase || string.Equals(holder, node.Holder.Faction ?? "", StringComparison.Ordinal)) { _differs.Remove(node.Id); return; }
        if (first && holder.Length > 0) { HoldersFollowed++; TakeOver!(node, holder, false); return; }
        if (!_differs.TryGetValue(node.Id, out var d) || d.Holder != holder)
        {
            _differs[node.Id] = (holder, first ? double.PositiveInfinity : now);   // "" at the first look: Dustlife may just not know the holder
            return;
        }
        if (!(now - d.Since >= HolderHours)) return;
        _differs.Remove(node.Id);
        HoldersFollowed++;
        TakeOver!(node, holder, true);
    }

    /// <summary>Raiders and conquerors take goods when they have won, not when they set off; beaten back or never seen again, they take nothing.
    /// A conquest takes goods only while loot travels: without that it costs the town's stores nothing, as before 0.14.0.</summary>
    void FollowAttack(SupplyWorld world, string key, IReadOnlyDictionary<string, object> ev, bool old, bool lootTravels)
    {
        string S(string k) => ev.TryGetValue(k, out var v) ? v?.ToString() ?? "" : "";
        string node = S("Node"), faction = S("Faction");
        if (node.Length == 0) return;
        double now = ev.TryGetValue("Hours", out var hv) && hv is double h && double.IsFinite(h) ? h : 0;
        bool known = _attacks.TryGetValue(node, out var a);
        if (known && now - a.Since > (a.There ? SiegeHours : RaidHours)) { _attacks.Remove(node); known = false; }
        switch (key)
        {
            case "raid":
                if (faction.Length > 0 && !(known && a.There)) _attacks[node] = (faction, now, false, true);
                return;
            case "siege_begin":
                if (faction.Length > 0 && !(known && a.There)) _attacks[node] = (faction, now, true, known && a.Raid && a.Faction == faction);
                return;
            case "siege_end":                                              // one faction gave up or was driven off; Other names it
            case "siege_broken":
                if (known && S("Other") is var gone && (gone.Length == 0 || gone == a.Faction)) _attacks.Remove(node);
                return;
            case "raid_left":                                              // a raid that didn't beat the defenders
                if (known && a.Raid && a.Faction == faction) _attacks.Remove(node);
                return;
        }
        bool sacked = key == "raid_sacked";                                // 0.15.4: a minor faction's raid that won (Dustlife 0.12.0+); it names the raiders itself
        bool took = key == "took" || key.StartsWith("took_", StringComparison.Ordinal);
        if (key != "overrun" && !took && !sacked) return;
        _attacks.Remove(node);
        string winner = took || sacked ? faction : known && a.There ? a.Faction : "";
        if (old || winner.Length == 0) return;
        bool raid = sacked || (known && a.Raid && a.Faction == winner);
        if (!raid && !lootTravels) return;
        string? home = lootTravels && world.Find(node) is { } hit ? world.RaiderHome(winner, hit)?.Id : null;
        if (world.ApplyRaidShock(node, home, world.Cfg.RaidLossFrac, winner) <= 0) return;
        if (raid) RaidsApplied++; else ConquestsApplied++;
    }

    public string Summary() =>
        $"Dustlife: {(_bound ? "linked" : "not found")}, {Syncs} syncs, {BesiegedCount} besieged, {HoldersFollowed} captures followed, {WarEventsRead} war alerts, goods taken by {RaidsApplied} raids and {ConquestsApplied} conquests, {Failed} failed";
}
