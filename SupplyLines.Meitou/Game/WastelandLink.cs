// PZA's Supply Lines for Meitou: optional reflection link to The Wasteland Remembers (design section 7). Author: PZA. Licence: GPLv3 or later.
// Forwards famine, raided-caravan, and cut-route news to WastelandApi.ReportAtNode (capped at 6 per step). Zero hard dependency.
using System.Reflection;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>Forwards Supply Lines events to <c>LivingWasteland.MeitouMod.WastelandApi</c> by reflection (optional).</summary>
public sealed class WastelandLink(Func<Type?>? find = null)
{
    public const string Source = "supplylines";
    public const int MaxPerStep = 6;

    readonly Func<Type?> _find = find ?? FindTwr;
    MethodInfo? _atNode, _byName;
    bool _bound;

    public bool Bound => _bound;
    public bool Probe() => Bind();
    public int Sent, Refused, Capped, Failed;

    static Type? FindTwr() => AppDomain.CurrentDomain.GetAssemblies()
        .FirstOrDefault(a => a.GetName().Name == "LivingWastelandMeitou")?.GetType("LivingWasteland.MeitouMod.WastelandApi");

    bool Bind()
    {
        if (_bound) return true;
        Type? t;
        try { t = _find(); }
        catch (Exception) { return false; }
        if (t == null) return false;
        if (t.GetField("Version", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is not int v || v < 2) return false;
        Type[] sig = [typeof(string), typeof(string), typeof(string), typeof(string), typeof(int), typeof(string)];
        _atNode = v >= 4 ? Typed(t.GetMethod("ReportAtNode", BindingFlags.Public | BindingFlags.Static, sig)) : null;
        _byName = Typed(t.GetMethod("Report", BindingFlags.Public | BindingFlags.Static, sig));
        _bound = _atNode != null || _byName != null;
        return _bound;
    }

    static MethodInfo? Typed(MethodInfo? m) => m?.ReturnType == typeof(bool) ? m : null;

    public static (string Kind, int Weight)? Map(SupplyEvent e) => e.Key switch
    {
        "famine" => ("supply-famine", 70),
        "caravan_raided" => ("supply-caravan-raided", 55),
        "route_cut" => ("supply-route-cut", 50),
        "contraband_seized" => ("supply-smuggler-bust", 60),
        "siege_began" => ("supply-siege-began", 75),
        "siege_lifted" => ("supply-siege-lifted", 50),
        "town_raided" => ("supply-town-raided", 65),
        "ruin_repaired" => ("supply-ruin-repaired", 45),
        "settlement_rebuilt" => ("supply-settlement-rebuilt", 70),
        "refugees_left" => ("supply-refugees", 55),
        _ => null,
    };

    /// <param name="factionName">A faction record id to the name the game shows, or null: TWR takes a faction's name or empty (0.15.3; ids before).</param>
    public int Forward(IReadOnlyList<SupplyEvent> events, IReadOnlyDictionary<string, string> names, Func<string, string?>? factionName = null)
    {
        int sent = 0, tried = 0;
        foreach (var e in events)
        {
            if (Map(e) is not var (kind, weight)) continue;
            if (string.IsNullOrEmpty(e.Node)) continue;
            if (!Bind()) return sent;
            if (tried >= MaxPerStep) { Capped++; continue; }
            tried++;

            string name = names.TryGetValue(e.Node, out var label) && label.Length > 0 ? label : e.Node;
            string? other = string.IsNullOrEmpty(e.OtherNode) ? null
                : names.TryGetValue(e.OtherNode, out var ol) && ol.Length > 0 ? ol : e.OtherNode;
            string faction = string.IsNullOrEmpty(e.Faction) ? "" : factionName?.Invoke(e.Faction) ?? "";
            string text = Strings.NewsLine(e.Key, name, e.GoodKey, e.Amount, other);
            try
            {
                bool ok = _atNode != null
                    ? (bool)_atNode.Invoke(null, [e.Node, kind, faction, text, weight, Source])!
                    : (bool)_byName!.Invoke(null, [kind, name, faction, text, weight, Source])!;
                if (ok) { Sent++; sent++; }
                else Refused++;
            }
            catch (Exception)
            {
                Failed++;
            }
        }
        return sent;
    }

    public string Summary() =>
        $"The Wasteland Remembers: {(_bound ? "linked" : "not found")}, {Sent} sent, {Refused} refused, {Capped} capped, {Failed} failed";
}
