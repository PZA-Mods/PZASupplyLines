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
    /// <summary>Default vanilla Traders Guild Caravan template (<c>1161-gamedata.base</c>, economy.md).</summary>
    public string DefaultTemplate = "1161-gamedata.base";
}

/// <summary>
/// Hands off-screen caravans within [MinRadius, HandOverRadius] of the player to real game squads tagged <c>pza.supply:&lt;id&gt;</c>.
/// If a handed-over squad is wiped out, its cargo leaves the ledger as <c>Lost</c> for good (claim C2).
/// On load, <see cref="Relink"/> rebinds surviving tagged squads; missing squads stay off screen (risk table 12).
/// </summary>
public sealed class CaravanSquads(CaravanSquadConfig? cfg = null, CaravanTemplates? templates = null)
{
    public const string TagPrefix = EconomyApi.CaravanTagPrefix;
    public CaravanSquadConfig Cfg { get; } = cfg ?? new CaravanSquadConfig();
    readonly CaravanTemplates _templates = templates ?? CaravanTemplates.Empty;

    readonly Dictionary<long, int> _platoonOf = [];
    readonly Dictionary<long, int> _farCount = [];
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

    public void Sync(SupplyWorld world, ICaravanHost host, IReadOnlyList<Vector2> players)
    {
        if (!_relinked) Relink(world, host);
        Follow(world, host, players);
        HandOver(world, host, players);
    }

    void Relink(SupplyWorld world, ICaravanHost host)
    {
        _relinked = true;
        _platoonOf.Clear();
        foreach (var (platoonId, tag) in host.Tagged())
        {
            long cid = CaravanOf(tag);
            if (cid < 0 || world.FindCaravan(cid) is not { } c) continue;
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
            if (c == null) { _platoonOf.Remove(cid); _farCount.Remove(cid); continue; }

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
                if (Vector2.Distance(pos, goal) <= Cfg.GoalRadius && (!host.Loaded(platoonId) || !host.CanGiveBack))
                {
                    if (host.CanGiveBack) host.GiveBack(platoonId);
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
        if (players.Count == 0 || _platoonOf.Count >= Cfg.MaxSquads) return;

        foreach (var c in world.Caravans)
        {
            if (_platoonOf.Count >= Cfg.MaxSquads) break;
            if (c.External || _platoonOf.ContainsKey(c.Id)) continue;
            var dest = world.Find(c.To);
            if (dest == null) continue;

            var (cx, cz) = world.CaravanPosition(c);
            var pos = new Vector2((float)cx, (float)cz);
            float dist = NearestDist(pos, players);
            if (dist < Cfg.MinRadius || dist > Cfg.HandOverRadius) continue;

            var goal = new Vector2((float)dest.X, (float)dest.Z);
            string templateId = _templates.Pick(c.Faction, c.Smuggler, c.Id, Cfg.DefaultTemplate);
            int platoonId = host.Spawn(c.Faction, templateId, c.From, pos, goal, TagOf(c.Id));
            if (platoonId >= 0)
            {
                c.External = true;
                _platoonOf[c.Id] = platoonId;
                HandedOver++;
                break; // at most one spawn per sync
            }
        }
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
