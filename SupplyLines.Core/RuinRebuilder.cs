// PZA's Supply Lines: organic ruin rebuilding (Materials-funded in-place repair without FCS). Author: PZA. Licence: GPLv3 or later.
namespace PZA.SupplyLines;

/// <summary>Adapter between <see cref="RuinRebuilder"/> and the game's building registry (pure interface for tests and fuzzing).</summary>
public interface IRuinHost
{
    /// <summary>Number of ruined/destroyed buildings remaining at <paramref name="nodeId"/>.</summary>
    int CountRuinedBuildings(string nodeId);

    /// <summary>Repairs one ruined building in place at <paramref name="nodeId"/> for <paramref name="holderFaction"/>. Returns true on success.</summary>
    bool RepairNextBuilding(string nodeId, string holderFaction);
}

/// <summary>
/// Rebuilds ruined settlements organically when a faction holds them and Supply Lines delivers <see cref="Good.Materials"/>:
/// consumes <see cref="MaterialsPerBuilding"/> per repaired shell (exact Claim C2 conservation), enforces a per-town cooldown,
/// and upgrades a <see cref="PlaceKind.Territory"/> ruin to <see cref="PlaceKind.Resource"/> once all ruined shells are restored.
/// </summary>
public sealed class RuinRebuilder
{
    public double MaterialsPerBuilding { get; set; } = 12.0;
    public double CooldownHours { get; set; } = 24.0;
    public int RebuiltMinResidents { get; set; } = 8;

    readonly Dictionary<string, double> _lastRepairHour = new(StringComparer.Ordinal);
    readonly Dictionary<string, RuinProgress> _progress = new(StringComparer.Ordinal);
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
        _lastSurveyHour = double.NegativeInfinity;
        TotalRepaired = 0;
        SettlementsUpgraded = 0;
    }

    /// <summary>Checks all faction-held ruins and repairs at most one building per town per <see cref="CooldownHours"/> when Materials are stocked.</summary>
    public int Step(SupplyWorld world, IRuinHost host)
    {
        int repairedThisStep = 0;
        double cost = MaterialsPerBuilding;
        if (!(cost > 0) || !double.IsFinite(cost)) return 0;

        if (world.Hours - _lastSurveyHour >= SurveyHours)                   // the daily survey: which held ruins still have ruined buildings
        {
            _lastSurveyHour = world.Hours;
            foreach (var n in world.Nodes)
            {
                if (n.Holder.Fauna || n.Kind == PlaceKind.Lair || string.IsNullOrEmpty(n.Holder.Faction)) continue;
                if (n.Kind is not (PlaceKind.Territory or PlaceKind.Resource)) continue;
                int left = host.CountRuinedBuildings(n.Id);
                if (left > 0 || _progress.ContainsKey(n.Id))
                    _progress[n.Id] = (_progress.TryGetValue(n.Id, out var p) ? p : new RuinProgress()) with { RuinedLeft = left };
            }
        }

        foreach (var n in world.Nodes)
        {
            if (n.Besieged || n.Holder.Fauna || n.Kind == PlaceKind.Lair || string.IsNullOrEmpty(n.Holder.Faction)) continue;
            if (n.Kind is not (PlaceKind.Territory or PlaceKind.Resource)) continue;
            if (n.Stock[(int)Good.Materials] < cost) continue;
            if (_lastRepairHour.TryGetValue(n.Id, out double last) && world.Hours - last < CooldownHours) continue;

            int ruined = host.CountRuinedBuildings(n.Id);
            if (ruined <= 0) continue;

            if (!host.RepairNextBuilding(n.Id, n.Holder.Faction)) continue;

            // Consume materials only after the host confirms the repair (C2 exact)
            world.TryConsume(n.Id, "materials", cost);
            _lastRepairHour[n.Id] = world.Hours;
            TotalRepaired++;
            repairedThisStep++;

            int remaining = host.CountRuinedBuildings(n.Id);
            var pr = _progress.TryGetValue(n.Id, out var p0) ? p0 : new RuinProgress();
            _progress[n.Id] = pr with { RuinedLeft = remaining, Repaired = pr.Repaired + 1, LastRepairHour = world.Hours,
                                        Rebuilt = pr.Rebuilt || (n.Kind == PlaceKind.Territory && remaining <= 0) };
            if (n.Kind == PlaceKind.Territory && remaining <= 0)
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
