// PZA's Supply Lines: repair of broken town buildings with delivered Materials. Author: PZA. Licence: GPLv3 or later.
namespace PZA.SupplyLines;

/// <summary>Adapter between <see cref="RuinRebuilder"/> and the game's town buildings (pure interface for tests and fuzzing).</summary>
public interface IRuinHost
{
    /// <summary>Number of broken buildings at <paramref name="nodeId"/> that may be repaired, loaded or not. The game's own ruins don't count.</summary>
    int CountRuinedBuildings(string nodeId);

    /// <summary>Repairs one ruined building in place at <paramref name="nodeId"/> for <paramref name="holderFaction"/>. Returns true on success;
    /// false, changing nothing, while the place isn't loaded.</summary>
    bool RepairNextBuilding(string nodeId, string holderFaction);
}

/// <summary>
/// Repairs a held place's broken buildings with delivered <see cref="Good.Materials"/>: consumes <see cref="MaterialsPerBuilding"/> per building
/// (exact Claim C2 conservation), at most one per place per <see cref="CooldownHours"/>, and the first no sooner than that long after the damage
/// was seen. Main towns are Dustlife's to repair for now (docs of 2026-12-28). With <see cref="SettleRebuilt"/> a
/// <see cref="PlaceKind.Territory"/> place whose last ruin is repaired becomes a working <see cref="PlaceKind.Resource"/>.
/// </summary>
public sealed class RuinRebuilder
{
    public double MaterialsPerBuilding { get; set; } = 12.0;
    public double CooldownHours { get; set; } = 24.0;
    public int RebuiltMinResidents { get; set; } = RebuiltPeople;
    public const int RebuiltPeople = 8;
    /// <summary>Whether a fully repaired <see cref="PlaceKind.Territory"/> place becomes a settlement. Off: repairing the one house a quake broke
    /// at an old ruin must not make a village of it. For the later rule on the game's own ruins (captured and secured).</summary>
    public bool SettleRebuilt { get; set; }

    readonly Dictionary<string, double> _lastRepairHour = new(StringComparer.Ordinal);
    readonly Dictionary<string, RuinProgress> _progress = new(StringComparer.Ordinal);
    /// <summary>When each place's present damage was first seen. Not saved: a load starts the wait again.</summary>
    readonly Dictionary<string, double> _brokenSince = new(StringComparer.Ordinal);
    double _lastSurveyHour = double.NegativeInfinity;

    /// <summary>0.10.1 (the ledger's Rebuilding tab): every faction-held ruin seen with ruined buildings since the world started: buildings
    /// still ruined (surveyed once a game day and after each repair), repaired since then, the last repair's hour, and whether it became a
    /// working settlement. Not saved: a loaded game builds it again within a day.</summary>
    public IReadOnlyDictionary<string, RuinProgress> Progress => _progress;
    public double SurveyHours { get; set; } = 24.0;

    public long TotalRepaired { get; private set; }
    public long SettlementsUpgraded { get; private set; }

    public void Reset()
    {
        _lastRepairHour.Clear();
        _progress.Clear();
        _brokenSince.Clear();
        _lastSurveyHour = double.NegativeInfinity;
        TotalRepaired = 0;
        SettlementsUpgraded = 0;
    }

    /// <summary>Hours until the next repair at a place may happen, its materials aside (0: now).</summary>
    public double HoursToNext(string nodeId, double now)
    {
        double from = Math.Max(_lastRepairHour.GetValueOrDefault(nodeId, double.NegativeInfinity),
            _brokenSince.GetValueOrDefault(nodeId, double.NegativeInfinity));
        return double.IsFinite(from) ? Math.Max(0, from + CooldownHours - now) : 0;
    }

    /// <summary>Test runs: the place's damage counts as seen a full wait ago.</summary>
    public void SkipWait(string nodeId, double now)
    {
        _lastRepairHour.Remove(nodeId);
        _brokenSince[nodeId] = now - CooldownHours;
    }

    int Count(SupplyWorld world, IRuinHost host, Node n)
    {
        int left = host.CountRuinedBuildings(n.Id);
        if (left > 0) _brokenSince.TryAdd(n.Id, world.Hours);
        else _brokenSince.Remove(n.Id);
        return left;
    }

    /// <summary>Checks all faction-held places and repairs at most one building per town per <see cref="CooldownHours"/> when Materials are stocked.</summary>
    public int Step(SupplyWorld world, IRuinHost host)
    {
        int repairedThisStep = 0;
        double cost = MaterialsPerBuilding;
        if (!(cost > 0) || !double.IsFinite(cost)) return 0;

        if (world.Hours - _lastSurveyHour >= SurveyHours)                   // the daily survey: which held places have broken buildings
        {
            _lastSurveyHour = world.Hours;
            foreach (var n in world.Nodes)
            {
                if (n.Holder.Unpeopled || n.Kind == PlaceKind.Lair || string.IsNullOrEmpty(n.Holder.Faction)) continue;
                if (n.Counted != null || n.Kind is not (PlaceKind.Territory or PlaceKind.Resource)) continue;   // 0.18.0: never from the player's boxes
                int left = Count(world, host, n);
                n.RepairMaterials = left > 0 ? cost : 0;
                if (left > 0 || _progress.ContainsKey(n.Id))
                    _progress[n.Id] = (_progress.TryGetValue(n.Id, out var p) ? p : new RuinProgress()) with { RuinedLeft = left };
            }
        }

        foreach (var n in world.Nodes)
        {
            if (n.Besieged || n.Holder.Unpeopled || n.Kind == PlaceKind.Lair || string.IsNullOrEmpty(n.Holder.Faction)) continue;
            if (n.Counted != null || n.Kind is not (PlaceKind.Territory or PlaceKind.Resource)) continue;   // 0.18.0: never from the player's boxes
            if (n.Stock[(int)Good.Materials] < cost) continue;
            if (Count(world, host, n) <= 0) continue;
            if (HoursToNext(n.Id, world.Hours) > 0) continue;

            if (!host.RepairNextBuilding(n.Id, n.Holder.Faction)) continue;

            // Consume materials only after the host confirms the repair (C2 exact)
            world.TryConsume(n.Id, "materials", cost);
            _lastRepairHour[n.Id] = world.Hours;
            TotalRepaired++;
            repairedThisStep++;

            int remaining = Count(world, host, n);
            n.RepairMaterials = remaining > 0 ? cost : 0;
            var pr = _progress.TryGetValue(n.Id, out var p0) ? p0 : new RuinProgress();
            _progress[n.Id] = pr with { RuinedLeft = remaining, Repaired = pr.Repaired + 1, LastRepairHour = world.Hours,
                                        Rebuilt = pr.Rebuilt || (SettleRebuilt && n.Kind == PlaceKind.Territory && remaining <= 0) };
            if (SettleRebuilt && n.Kind == PlaceKind.Territory && remaining <= 0)
            {
                n.Kind = PlaceKind.Resource;
                if (n.Residents < RebuiltMinResidents) n.Residents = RebuiltMinResidents;
                if (n.Make[(int)Good.Materials] < 0.5) n.Make[(int)Good.Materials] = 0.5;
                SettlementsUpgraded++;
                world.RecordEvent("settlement_rebuilt", n.Id, "", n.Holder.Faction, Good.Materials, cost);
            }
            else
            {
                world.RecordEvent("ruin_repaired", n.Id, "", n.Holder.Faction, Good.Materials, cost);
            }
        }
        return repairedThisStep;
    }
}

/// <summary>One ruin's rebuilding, for the ledger (0.10.1).</summary>
public readonly record struct RuinProgress(int RuinedLeft = 0, int Repaired = 0, double LastRepairHour = double.NegativeInfinity, bool Rebuilt = false);
