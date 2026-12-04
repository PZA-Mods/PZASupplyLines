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

    public long TotalRepaired { get; private set; }
    public long SettlementsUpgraded { get; private set; }

    public void Reset()
    {
        _lastRepairHour.Clear();
        TotalRepaired = 0;
        SettlementsUpgraded = 0;
    }

    /// <summary>Checks all faction-held ruins and repairs at most one building per town per <see cref="CooldownHours"/> when Materials are stocked.</summary>
    public int Step(SupplyWorld world, IRuinHost host)
    {
        int repairedThisStep = 0;
        double cost = MaterialsPerBuilding;
        if (!(cost > 0) || !double.IsFinite(cost)) return 0;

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
