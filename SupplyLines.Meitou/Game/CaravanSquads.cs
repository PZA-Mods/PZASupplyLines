// PZA's Supply Lines for Meitou: real-squad caravan handover inside the player ring (design section 3). Author: PZA. Licence: GPLv3 or later.
// Pure state machine over ICaravanHost (fakeable in tests and fuzz). Tagged pza.supply:<caravanId>.
using System.Globalization;
using System.Numerics;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>Engine hooks for real-squad caravan handover (a fake in tests and fuzz).</summary>
public interface ICaravanHost
{
    int Spawn(string factionId, string templateId, string homeNodeId, Vector2 at, Vector2 goal, string tag);
    void Send(int platoonId, Vector2 goal);
    (bool Dead, int Size, Vector2 Pos)? Look(int platoonId);
    IEnumerable<(int PlatoonId, string Tag)> Tagged();
    bool CanGiveBack => false;
    bool GiveBack(int platoonId) => false;
    bool Loaded(int platoonId) => true;
    /// <summary>0.13.0: orders a loaded squad on (its leader walks to the goal, the rest guard them); <see cref="Send"/> only moves squads off screen.</summary>
    void March(int platoonId, Vector2 goal) { }
    /// <summary>0.13.0: a loaded squad guards another's leader.</summary>
    void Escort(int platoonId, int leadPlatoon) { }
    /// <summary>0.13.2: whether anyone standing in this squad is in combat.</summary>
    bool Fighting(int platoonId) => false;
    /// <summary>0.13.2: guards of another faction do not help by themselves: they protect whoever of the caravan is fighting.</summary>
    void Defend(int guardPlatoon, int caravanPlatoon) { }
    /// <summary>0.13.2: takes our orders off a squad so its own minds decide; it stays held.</summary>
    void StandDown(int platoonId) { }
    /// <summary>0.13.1: takes our orders and hold off a squad: the game's own caravan routine has it from here.</summary>
    void Release(int platoonId) { }
}

/// <summary>Ring radii and caps for handing off-screen caravans to real squads (matches Dustlife's 2,500–7,000 ring).</summary>
public sealed class CaravanSquadConfig
{
    public float MinRadius = 2500f;
    public float HandOverRadius = 7000f;
    public float GiveBackRadius = 9000f;
    public float GoalRadius = 600f;
    public int MaxSquads = 4;
    public int FarSyncs = 4;
    /// <summary>The squad without a tagged one of the faction's own; the system sets it (0.13.5, <c>CaravanRecord</c>). Default vanilla Traders Guild Caravan template (<c>1161-gamedata.base</c>, economy.md).</summary>
    public string DefaultTemplate = "1161-gamedata.base";
    /// <summary>0.13.0: the rich caravan's hired guards, vanilla "Mercenary wanderers" (a captain, 3 to 5 mercenaries, 1 to 3 heavies).</summary>
    public string GuardTemplate = "43388-rebirth.mod";
    public int GuardSquads = 2;
    /// <summary>Guards further from the caravan than this walk back to it.</summary>
    public float GuardLeash = 400f;
}

/// <summary>
/// Hands off-screen caravans within [MinRadius, HandOverRadius] of the player to real game squads tagged <c>pza.supply:&lt;id&gt;</c>.
/// If a handed-over squad is wiped out, its cargo leaves the ledger as <c>Lost</c> for good (claim C2).
/// On load, <see cref="Relink"/> rebinds surviving tagged squads; missing squads stay off screen (risk table 12).
/// </summary>
public sealed class CaravanSquads(CaravanSquadConfig? cfg = null, CaravanTemplates? templates = null)
{
    public const string TagPrefix = EconomyApi.CaravanTagPrefix;
    public const string GuardPrefix = "pza.supplyguard:";
    /// <summary>0.13.0: the rich caravan goes first, over the cap, with its guards.</summary>
    public TreasureRuns? Treasure { get; init; }
    readonly Dictionary<int, long> _guards = [];
    public IReadOnlyDictionary<int, long> Guards => _guards;
    /// <summary>0.13.2: steers left before a caravan that was in a fight is ordered on again.</summary>
    readonly Dictionary<long, int> _fight = [];
    const int CalmSteers = 5;
    /// <summary>0.13.1: squads whose goods are delivered while the player was near; taken off once out of sight.</summary>
    readonly HashSet<int> _done = [];
    public IReadOnlyCollection<int> Done => _done;
    readonly Dictionary<int, Vector2> _guardGoal = [];          // the last order given, so a guard isn't told the same thing every second
    /// <summary>0.14.0: War Orchestration's limit, shared by every mod (null: only <see cref="CaravanSquadConfig.MaxSquads"/>).</summary>
    public ISquadBudget? Budget { get; init; }
    public const string ClaimPrefix = "pza.supplylines:";
    /// <summary>What each live squad of ours is claimed as, by platoon.</summary>
    readonly Dictionary<int, string> _claimed = [];
    public IReadOnlyDictionary<int, string> Claimed => _claimed;
    static string KeyOf(long caravanId) => ClaimPrefix + caravanId.ToString(CultureInfo.InvariantCulture);
    static string GuardKey(long caravanId, int n) => FormattableString.Invariant($"{ClaimPrefix}{caravanId}:guard{n}");
    public CaravanSquadConfig Cfg { get; } = cfg ?? new CaravanSquadConfig();
    readonly CaravanTemplates _templates = templates ?? CaravanTemplates.Empty;

    readonly Dictionary<long, int> _platoonOf = [];
    readonly Dictionary<long, int> _farCount = [];
    readonly List<long> _goneFight = [];
    readonly List<int> _allBuf = [];
    readonly List<(int Guard, long Caravan)> _guardSnap = [];
    bool _relinked;

    public long HandedOver, LostWithSquad, ArrivedWithSquad, GivenBack, Relinked;
    public IReadOnlyDictionary<long, int> ActiveSquads => _platoonOf;

    /// <summary>0.11.3: live world (X, Z) position of a handed-off caravan's walking platoon, or null if not live.</summary>
    public (double X, double Z)? LivePosition(long caravanId, ICaravanHost host) =>
        _platoonOf.TryGetValue(caravanId, out int pid) && host.Look(pid) is { Dead: false, Size: > 0 } st
            ? (st.Pos.X, st.Pos.Y)
            : null;

    public static string TagOf(long caravanId) => TagPrefix + caravanId.ToString(CultureInfo.InvariantCulture);

    public static long CaravanOf(string? tag) =>
        tag != null && tag.StartsWith(TagPrefix, StringComparison.Ordinal)
        && long.TryParse(tag.AsSpan(TagPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out long id)
            ? id : -1;

    public static long GuardedBy(string? tag) =>
        tag != null && tag.StartsWith(GuardPrefix, StringComparison.Ordinal)
        && long.TryParse(tag.AsSpan(GuardPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out long id) ? id : -1;

    public void Sync(SupplyWorld world, ICaravanHost host, IReadOnlyList<Vector2> players)
    {
        if (!_relinked) Relink(world, host);
        Follow(world, host, players);
        foreach (int id in _done.ToList())
            if (host.Look(id) is not { Dead: false, Size: > 0 } || (!host.Loaded(id) && host.GiveBack(id))) _done.Remove(id);
        Reclaim();
        HandOver(world, host, players);
        Steer(world, host);
    }

    /// <summary>Gives back the places of squads that are gone, and claims for live ones that have none (found after a load, when the limit was full).
    /// A squad that is already in the world stays, whether or not there is a place for it.</summary>
    void Reclaim()
    {
        if (Budget is not { } b) return;
        ReleaseGone();
        foreach (var (cid, p) in _platoonOf) if (!_claimed.ContainsKey(p) && b.Claim(KeyOf(cid))) _claimed[p] = KeyOf(cid);
        foreach (int p in _done) if (!_claimed.ContainsKey(p) && b.Claim($"{ClaimPrefix}done{p}")) _claimed[p] = $"{ClaimPrefix}done{p}";
        foreach (var (p, cid) in _guards)
        {
            if (_claimed.ContainsKey(p)) continue;
            int n = 0;
            while (_claimed.ContainsValue(GuardKey(cid, n))) n++;
            if (b.Claim(GuardKey(cid, n))) _claimed[p] = GuardKey(cid, n);
        }
    }

    void ReleaseGone()
    {
        if (Budget is not { } b || _claimed.Count == 0) return;
        foreach (int p in _claimed.Keys.Where(p => !_platoonOf.ContainsValue(p) && !_guards.ContainsKey(p) && !_done.Contains(p)).ToList())
        {
            b.Release(_claimed[p]);
            _claimed.Remove(p);
        }
    }

    // The simulated caravan is gone. Release orders now, then give the platoon back once it unloads.
    void Retire(ICaravanHost host, int id)
    {
        host.Release(id);
        if (host.CanGiveBack) _done.Add(id);
    }

    void Relink(SupplyWorld world, ICaravanHost host)
    {
        _relinked = true;
        _platoonOf.Clear();
        _guards.Clear();
        _done.Clear();
        _claimed.Clear();
        _guardGoal.Clear();                                       // a sync repeats every order once
        foreach (var (platoonId, tag) in host.Tagged())
        {
            if (GuardedBy(tag) is >= 0 and var guarded) { _guards[platoonId] = guarded; continue; }
            long cid = CaravanOf(tag);
            if (cid < 0) continue;
            if (world.FindCaravan(cid) is not { } c)
            {
                Retire(host, platoonId);      // delivered before the save
                continue;
            }
            c.External = true;
            _platoonOf[cid] = platoonId;
            if (world.Find(c.To) is { } dest)
                host.Send(platoonId, new Vector2((float)dest.X, (float)dest.Z));
            Relinked++;
        }
    }

    void Follow(SupplyWorld world, ICaravanHost host, IReadOnlyList<Vector2> players)
    {
        foreach (var (cid, platoonId) in _platoonOf.ToList())
        {
            var c = world.FindCaravan(cid);
            if (c == null) { Retire(host, platoonId); _platoonOf.Remove(cid); _farCount.Remove(cid); continue; }

            var state = host.Look(platoonId);
            if (state == null || state.Value.Dead || state.Value.Size <= 0)
            {
                world.LoseExternal(cid);
                _platoonOf.Remove(cid);
                _farCount.Remove(cid);
                LostWithSquad++;
                continue;
            }

            var pos = state.Value.Pos;
            var dest = world.Find(c.To);
            if (dest != null)
            {
                var goal = new Vector2((float)dest.X, (float)dest.Z);
                // the rich caravan's cats (and a raid's loot) are in its bags, so it counts as safe only out of the player's sight
                if (Vector2.Distance(pos, goal) <= Cfg.GoalRadius && (!(c.Treasure || c.Loot) || !host.Loaded(platoonId) || !host.CanGiveBack))
                {
                    if (!host.CanGiveBack || host.Loaded(platoonId) || !host.GiveBack(platoonId)) Retire(host, platoonId);
                    world.ArriveExternal(cid);
                    _platoonOf.Remove(cid);
                    _farCount.Remove(cid);
                    ArrivedWithSquad++;
                    continue;
                }
            }

            if (host.CanGiveBack && players.Count > 0 && NearestDist(pos, players) > Cfg.GiveBackRadius && !host.Loaded(platoonId))
            {
                int far = _farCount.GetValueOrDefault(cid) + 1;
                _farCount[cid] = far;
                if (far >= Cfg.FarSyncs && host.GiveBack(platoonId))
                {
                    c.External = false;
                    _platoonOf.Remove(cid);
                    _farCount.Remove(cid);
                    GivenBack++;
                }
            }
            else
            {
                _farCount[cid] = 0;
            }
        }
    }

    void HandOver(SupplyWorld world, ICaravanHost host, IReadOnlyList<Vector2> players)
    {
        if (players.Count == 0) return;
        // with a shared limit the rich caravan waits off screen until there is a place for it and one guard squad: never unguarded
        if (Treasure is { State: TreasureState.OnRoad } run && world.FindCaravan(run.CaravanId) is { External: false } rich && InRing(world, players, rich, out _)
            && (Cfg.GuardSquads <= 0 || Budget?.Claim(GuardKey(rich.Id, 0)) != false) && TryHandOver(world, host, players, rich))
        {
            run.Packed = false;                                       // a new squad: its bags are empty
            var (gx, gz) = world.CaravanPosition(rich);
            var at = new Vector2((float)gx, (float)gz);
            var to = world.Find(rich.To) is { } d ? new Vector2((float)d.X, (float)d.Z) : at;
            for (int i = 0; i < Cfg.GuardSquads; i++)
            {
                if (Budget?.Claim(GuardKey(rich.Id, i)) == false) break;
                int id = host.Spawn(rich.Faction, _templates.PickGuard(rich.Faction, rich.Id + i, Cfg.GuardTemplate), rich.From, at, to,
                    GuardPrefix + rich.Id.ToString(CultureInfo.InvariantCulture));
                if (id < 0) { Budget?.Release(GuardKey(rich.Id, i)); continue; }
                _guards[id] = rich.Id;
                if (Budget != null) _claimed[id] = GuardKey(rich.Id, i);
            }
            return;
        }
        if (Treasure is { State: TreasureState.OnRoad } off && Budget != null && !_guards.ContainsValue(off.CaravanId)) Budget.Release(GuardKey(off.CaravanId, 0));
        if (_platoonOf.Count + _done.Count >= Cfg.MaxSquads) return;

        foreach (var c in world.Caravans)
        {
            if (_platoonOf.Count + _done.Count >= Cfg.MaxSquads) break;
            if (c.External || c.Treasure || _platoonOf.ContainsKey(c.Id)) continue;
            if (TryHandOver(world, host, players, c)) break; // at most one spawn per sync
        }
    }

    bool InRing(SupplyWorld world, IReadOnlyList<Vector2> players, Caravan c, out Vector2 pos)
    {
        var (cx, cz) = world.CaravanPosition(c);
        pos = new Vector2((float)cx, (float)cz);
        float dist = NearestDist(pos, players);
        return dist >= Cfg.MinRadius && dist <= Cfg.HandOverRadius;
    }

    bool TryHandOver(SupplyWorld world, ICaravanHost host, IReadOnlyList<Vector2> players, Caravan c)
    {
        if (world.Find(c.To) is not { } dest) return false;
        if (!InRing(world, players, c, out var pos)) return false;
        if (Budget?.Claim(KeyOf(c.Id)) == false) return false;

        var goal = new Vector2((float)dest.X, (float)dest.Z);
        string templateId = _templates.Pick(c.Faction, c.Smuggler, c.Id, Cfg.DefaultTemplate);
        int platoonId = host.Spawn(c.Faction, templateId, c.From, pos, goal, TagOf(c.Id));
        if (platoonId < 0) { Budget?.Release(KeyOf(c.Id)); return false; }
        c.External = true;
        c.Packed = false;                                             // a new squad: its bags are empty
        _platoonOf[c.Id] = platoonId;
        if (Budget != null) _claimed[platoonId] = KeyOf(c.Id);
        HandedOver++;
        return true;
    }

    /// <summary>Also called every second or two between syncs: an hour is far too long to walk without an order. Every live caravan is walked
    /// to its town (0.13.1; the rich one since 0.13.0): on its own a loaded squad follows the game's routine and may never get there. Guards keep to their caravan while it is a live squad; without it they are taken off once out of sight, or walk on.</summary>
    public void Steer(SupplyWorld world, ICaravanHost host)
    {
        // An order beats every goal of a character's own mind, helping a squad mate included: while anyone in the caravan or its guards fights,
        // nobody holds one of ours (0.13.2; before, only the attacked one stopped and the rest walked on).
        if (_fight.Count > 0)
        {
            _goneFight.Clear();
            foreach (long k in _fight.Keys)
                if (!_platoonOf.ContainsKey(k)) _goneFight.Add(k);
            for (int i = 0; i < _goneFight.Count; i++) _fight.Remove(_goneFight[i]);
        }
        foreach (var (id, platoon) in _platoonOf)
        {
            _allBuf.Clear();
            foreach (var (g, cid) in _guards)
                if (cid == id) _allBuf.Add(g);
            _allBuf.Add(platoon);
            // a guard squad off on a chase does not hold the caravan up
            bool anyFighting = false;
            var vanLook = _allBuf.Count > 1 ? host.Look(platoon) : null;
            for (int i = 0; i < _allBuf.Count; i++)
            {
                int p = _allBuf[i];
                if (!host.Fighting(p)) continue;
                if (p == platoon || (host.Look(p) is { } a && vanLook is { } b && Vector2.Distance(a.Pos, b.Pos) <= Cfg.GuardLeash))
                {
                    anyFighting = true;
                    break;
                }
            }
            if (anyFighting) _fight[id] = CalmSteers;
            else if (_fight.TryGetValue(id, out int calm)) { if (calm <= 1) _fight.Remove(id); else _fight[id] = calm - 1; }
            if (!_fight.ContainsKey(id)) continue;
            host.StandDown(platoon);
            for (int i = 0; i < _allBuf.Count; i++)
                if (_allBuf[i] != platoon) host.Defend(_allBuf[i], platoon);
        }
        foreach (var (id, platoon) in _platoonOf)
        {
            if (_fight.ContainsKey(id)) continue;
            if (world.FindCaravan(id) is not { } van || world.Find(van.To) is not { } town || host.Look(platoon) is not { Dead: false, Size: > 0 } st) continue;
            var end = new Vector2((float)town.X, (float)town.Z);
            if (Vector2.Distance(st.Pos, end) > Cfg.GoalRadius / 2) host.March(platoon, end);
        }
        if (_guards.Count > 0)
        {
            _guardSnap.Clear();
            foreach (var kv in _guards) _guardSnap.Add((kv.Key, kv.Value));
            for (int i = 0; i < _guardSnap.Count; i++)
            {
                var (guard, cid) = _guardSnap[i];
                if (host.Look(guard) is not { Dead: false, Size: > 0 } g)
                {
                    host.Release(guard);
                    _guards.Remove(guard);
                    _guardGoal.Remove(guard);
                    continue;
                }
                if (_platoonOf.TryGetValue(cid, out int pid) && host.Look(pid) is { Dead: false, Size: > 0 } c)
                {
                    if (_fight.ContainsKey(cid)) continue;
                    host.Escort(guard, pid);
                    if (world.FindCaravan(cid) is not { } live || world.Find(live.To) is not { } dest) continue;
                    var goal = new Vector2((float)dest.X, (float)dest.Z);
                    if (Vector2.Distance(g.Pos, c.Pos) > Cfg.GuardLeash)
                    {
                        var way = goal - c.Pos;                                       // a little ahead, or they would trail behind for ever
                        goal = c.Pos + way * Math.Min(1, Cfg.GuardLeash / 2 / Math.Max(1, way.Length()));
                    }
                    if (_guardGoal.TryGetValue(guard, out var last) && Vector2.Distance(last, goal) < Cfg.GuardLeash / 2) continue;
                    _guardGoal[guard] = goal;
                    host.Send(guard, goal);
                    continue;
                }
                if (!host.CanGiveBack) { host.Release(guard); _guards.Remove(guard); _guardGoal.Remove(guard); }
                else if (!host.Loaded(guard) && host.GiveBack(guard)) { _guards.Remove(guard); _guardGoal.Remove(guard); }
            }
        }
        ReleaseGone();
    }

    static float NearestDist(Vector2 at, IReadOnlyList<Vector2> players)
    {
        float best = float.MaxValue;
        for (int i = 0; i < players.Count; i++)
        {
            float d = Vector2.Distance(at, players[i]);
            if (d < best) best = d;
        }
        return best;
    }

    public string Summary() =>
        $"caravan squads: {_platoonOf.Count} live ({HandedOver} handed over, {ArrivedWithSquad} arrived, {LostWithSquad} lost, {GivenBack} given back, {Relinked} relinked)";
}
