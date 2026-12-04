// PZA's Supply Lines for Meitou: optional reflection link to MeitouMoonscript (design section 7). Author: PZA. Licence: GPLv3 or later.
// Registers the read-only "economy.read" Lua pack capability via IPackExtensionHost without a hard dependency on MeitouMoonscript.
using System.Reflection;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>
/// Registers the read-only <c>economy.read</c> capability with MeitouMoonscript (<c>PZA.Moonscript.IPackExtensionHost</c>)
/// by reflection when Moonscript is loaded. Never throws; silently stays off when Moonscript is absent.
/// </summary>
public static class MoonscriptLink
{
    public const string Owner = "pza.supplylines";
    public const string Capability = "economy.read";
    public const string Table = "economy";

    /// <summary>Formats a concise player-facing <c>/supply</c> readout from the live <see cref="EconomyApi"/>.</summary>
    public static string Readout(int top = 5)
    {
        if (!EconomyApi.Active) return "Supply Lines: inactive (no world running)";
        var nodes = EconomyApi.Nodes();
        var caravans = EconomyApi.Caravans();
        int n = Math.Clamp(top, 1, 20);
        var shorts = new List<(string Name, string Id, double Shortage, double Mult)>();
        foreach (var row in nodes)
        {
            string id = row.TryGetValue("Node", out var iv) ? iv?.ToString() ?? "" : "";
            string name = row.TryGetValue("Name", out var nv) ? nv?.ToString() ?? id : id;
            double s = EconomyApi.Shortage(id, "food");
            if (s > 0.01) shorts.Add((name, id, s, EconomyApi.PriceMultiplier(id, "food")));
        }
        shorts.Sort((a, b) => b.Shortage.CompareTo(a.Shortage));
        if (shorts.Count == 0)
            return $"Supply Lines: {nodes.Count} places, {caravans.Count} caravans active; no food shortages";
        var parts = shorts.Take(n).Select(x => $"{x.Name} ({x.Shortage * 100:F0}% short, {x.Mult:F2}x)");
        return $"Supply Lines: {nodes.Count} places, {caravans.Count} caravans; shortest: {string.Join("; ", parts)}";
    }

    /// <summary>
    /// Attempts to register <c>economy.read</c> on a Moonscript <c>IPackExtensionHost</c> instance via reflection.
    /// Returns true when registered, false if Moonscript is absent or incompatible.
    /// </summary>
    public static bool TryRegister(object? host, Action<string>? log = null)
    {
        if (host == null) return false;
        try
        {
            var hostType = host.GetType();
            var reg = hostType.GetMethod("RegisterPackCapability", BindingFlags.Public | BindingFlags.Instance);
            if (reg == null) return false;
            var ps = reg.GetParameters();
            if (ps.Length != 3) return false;

            // Resolve HostFunction and ScriptValue from the host's assembly so we never need a compile-time reference.
            var asm = hostType.Assembly;
            var hfType = asm.GetType("PZA.Moonscript.HostFunction");
            var svType = asm.GetType("PZA.Moonscript.Core.ScriptValue");
            if (hfType == null || svType == null) return false;

            var ofBool = svType.GetMethod("Of", BindingFlags.Public | BindingFlags.Static, [typeof(bool)]);
            var ofDouble = svType.GetMethod("Of", BindingFlags.Public | BindingFlags.Static, [typeof(double)]);
            var ofString = svType.GetMethod("Of", BindingFlags.Public | BindingFlags.Static, [typeof(string)]);
            var asString = svType.GetMethod("AsString", BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes)
                        ?? svType.GetProperty("StringValue", BindingFlags.Public | BindingFlags.Instance)?.GetMethod;
            var asNumber = svType.GetMethod("AsNumber", BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes)
                        ?? svType.GetProperty("NumberValue", BindingFlags.Public | BindingFlags.Instance)?.GetMethod;
            if (ofBool == null || ofDouble == null || ofString == null) return false;

            var listType = typeof(List<>).MakeGenericType(hfType);
            var list = Activator.CreateInstance(listType)!;
            var addMethod = listType.GetMethod("Add")!;

            string Str(object? sv) => sv == null ? "" : (asString?.Invoke(sv, null)?.ToString() ?? sv.ToString() ?? "");
            double Num(object? sv, double fallback)
            {
                if (sv == null || asNumber == null) return fallback;
                var v = asNumber.Invoke(sv, null);
                return v is double d && double.IsFinite(d) ? d : fallback;
            }

            void AddFn(string name, Func<IReadOnlyList<object>, object> body)
            {
                // Build a Func<IReadOnlyList<ScriptValue>, ScriptValue> delegate via DynamicInvoke-free wrapper
                var adapterType = typeof(FuncAdapter<>).MakeGenericType(svType);
                var adapter = Activator.CreateInstance(adapterType, body)!;
                var invokeMethod = adapterType.GetMethod("Invoke")!;
                var funcType = typeof(Func<,>).MakeGenericType(typeof(IReadOnlyList<>).MakeGenericType(svType), svType);
                var del = Delegate.CreateDelegate(funcType, adapter, invokeMethod);
                var hf = Activator.CreateInstance(hfType, Table, name, del)!;
                addMethod.Invoke(list, [hf]);
            }

            AddFn("active", _ => ofBool.Invoke(null, [EconomyApi.Active])!);
            AddFn("stock", a => ofDouble.Invoke(null, [a.Count >= 2 ? EconomyApi.Stock(Str(a[0]), Str(a[1])) : 0.0])!);
            AddFn("cap", a => ofDouble.Invoke(null, [a.Count >= 2 ? EconomyApi.Cap(Str(a[0]), Str(a[1])) : 0.0])!);
            AddFn("shortage", a => ofDouble.Invoke(null, [a.Count >= 2 ? EconomyApi.Shortage(Str(a[0]), Str(a[1])) : 0.0])!);
            AddFn("price", a => ofDouble.Invoke(null, [a.Count >= 2 ? EconomyApi.PriceMultiplier(Str(a[0]), Str(a[1])) : 1.0])!);
            AddFn("road_risk", a => ofDouble.Invoke(null, [a.Count >= 2 ? EconomyApi.RoadRisk(Str(a[0]), Str(a[1])) : 0.0])!);
            AddFn("caravans", _ => ofDouble.Invoke(null, [(double)EconomyApi.Caravans().Count])!);
            AddFn("summary", a => ofString.Invoke(null, [Readout(a.Count >= 1 ? (int)Num(a[0], 5) : 5)])!);

            bool ok = reg.Invoke(host, [Owner, Capability, list]) is true;
            if (ok) log?.Invoke($"linked to MeitouMoonscript: registered pack capability '{Capability}'");
            return ok;
        }
        catch (Exception)
        {
            return false;
        }
    }

    sealed class FuncAdapter<TSv>(Func<IReadOnlyList<object>, object> inner)
    {
        public TSv Invoke(IReadOnlyList<TSv> args)
        {
            var boxed = new object[args.Count];
            for (int i = 0; i < args.Count; i++) boxed[i] = args[i]!;
            return (TSv)inner(boxed);
        }
    }
}
