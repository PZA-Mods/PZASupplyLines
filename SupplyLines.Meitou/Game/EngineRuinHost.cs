// PZA's Supply Lines for Meitou: live Meitou adapter for organic ruin rebuilding via BuildingRegistry. Author: PZA. Licence: GPLv3 or later.
using System.Reflection;
using Meitou.Simulation;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Population;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>
/// Implements <see cref="IRuinHost"/> against Meitou's live <see cref="BuildingRegistry"/>: finds destroyed/ruined
/// <see cref="BuildSite"/>s belonging to a town and repairs them in place (restoring town shells without FCS).
/// </summary>
public sealed class EngineRuinHost(World world, PopulationData data, Action<string>? log = null) : IRuinHost
{
    readonly Dictionary<string, string> _nodeToTownRecord = BuildNodeTownMap(data);
    MethodInfo? _restoreShell;
    bool _restoreChecked;
    bool _restoreFaultLogged;

    static Dictionary<string, string> BuildNodeTownMap(PopulationData data)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var s in data.Sites)
        {
            if (string.IsNullOrWhiteSpace(s.InstanceId)) continue;
            string townId = (s.Replacement ?? s.Town).Id;
            if (!string.IsNullOrEmpty(townId)) map[$"town:{s.InstanceId}"] = townId;
        }
        return map;
    }

    bool BelongsTo(BuildSite site, string townRecordId) =>
        site.LevelTown != null && string.Equals(site.LevelTown.Id, townRecordId, StringComparison.Ordinal);

    public int CountRuinedBuildings(string nodeId)
    {
        if (!_nodeToTownRecord.TryGetValue(nodeId, out var townId)) return 0;
        int count = 0;
        foreach (var s in world.Buildings.All)
            if ((s.Destroyed || s.Ruined) && BelongsTo(s, townId)) count++;
        return count;
    }

    public bool RepairNextBuilding(string nodeId, string holderFaction)
    {
        if (!_nodeToTownRecord.TryGetValue(nodeId, out var townId)) return false;
        foreach (var s in world.Buildings.All)
        {
            if (!(s.Destroyed || s.Ruined) || !BelongsTo(s, townId)) continue;
            s.Destroyed = false;
            s.Ruined = false;
            s.Complete = true;
            s.Progress = s.Target;
            foreach (var mat in s.Materials) mat.Delivered = mat.Required;
            try
            {
                if (s.LevelPlacement != null && world.Fixtures != null)
                {
                    if (!_restoreChecked)
                    {
                        _restoreChecked = true;
                        _restoreShell = world.Fixtures.GetType().GetMethod(
                            "RestoreTownShell",
                            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                            [typeof(World), typeof(BuildSite)]);
                    }
                    _restoreShell?.Invoke(world.Fixtures, [world, s]);
                }
            }
            catch (Exception ex)
            {
                if (!_restoreFaultLogged)
                {
                    _restoreFaultLogged = true;
                    log?.Invoke("SupplyLines EngineRuinHost.RestoreTownShell failed: " + ex.GetType().Name + ": " + ex.Message);
                }
            }
            return true;
        }
        return false;
    }
}
