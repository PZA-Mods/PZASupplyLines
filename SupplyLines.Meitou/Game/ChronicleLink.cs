// PZA's Supply Lines for Meitou: optional reflection link to PZA's Chronicle (pza.chronicle). Author: PZA. Licence: GPLv3 or later.
// Pushes daily per-node economic snapshots to ChronicleApi v2 without touching SupplyWorld state or determinism.
using System.Reflection;

namespace PZA.SupplyLines.Meitou.Game;

internal sealed class ChronicleLink
{
    private Type? _api;
    private PropertyInfo? _active;
    private MethodInfo? _recordSnap;
    private bool _probed;

    public bool Bound => _recordSnap != null;

    public void PushDailySnapshots(SupplyWorld world, IReadOnlyDictionary<string, string> names, int day)
    {
        if (day < 1 || !EnsureBound()) return;
        try
        {
            if (_active?.GetValue(null) is not true) return;
            foreach (var n in world.Nodes)
            {
                string place = names.TryGetValue(n.Id, out var pn) ? pn : n.Id;
                double foodPrice = world.PriceMultiplier(n, Good.Grain);
                double armsPrice = world.PriceMultiplier(n, Good.Arms);
                _recordSnap!.Invoke(null, [
                    day, n.Id, place, n.Treasury, n.Hunger, foodPrice, armsPrice, n.Besieged
                ]);
            }
        }
        catch
        {
            // Never throw into SupplyLines' tick loop.
        }
    }

    private bool EnsureBound()
    {
        if (_probed && _api != null) return true;
        _probed = true;
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            var t = asm.GetType("PZA.Chronicle.Meitou.ChronicleApi", throwOnError: false);
            if (t == null) continue;
            _api = t;
            _active = t.GetProperty("Active", BindingFlags.Public | BindingFlags.Static);
            _recordSnap = t.GetMethod("RecordEconomySnapshot", BindingFlags.Public | BindingFlags.Static);
            return _recordSnap != null;
        }
        return false;
    }
}
