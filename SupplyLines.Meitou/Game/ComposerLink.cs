// PZA's Supply Lines for Meitou: optional reflection link to PZA's Composer (design section 7). Author: PZA. Licence: GPLv3 or later.
// Proposes famine, caravan ambush, and cut-route beats to ComposerApi.Propose. Zero hard dependency; never throws.
using System.Numerics;
using System.Reflection;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>
/// Proposes major Supply Lines events as story beats to <c>PZA.Composer.Meitou.ComposerApi</c> by reflection.
/// If Composer is absent, inactive, or refuses a beat, the event still happens in Supply Lines' own news.
/// </summary>
public sealed class ComposerLink(Func<Type?>? find = null)
{
    public const string Source = "pza.supplylines";
    public const int MaxPerStep = 6;
    public const double FarUnits = 20000.0;
    public const double NearTieUnits = 5000.0;

    readonly Func<Type?> _find = find ?? FindComposer;
    MethodInfo? _propose;
    PropertyInfo? _active;
    bool _bound;

    public bool Bound => _bound;
    public bool Probe() => Bind();
    public int Proposed, Go, Wait, No, Capped, Failed;

    static Type? FindComposer() => AppDomain.CurrentDomain.GetAssemblies()
        .FirstOrDefault(a => a.GetName().Name == "PZAComposer.Meitou")?.GetType("PZA.Composer.Meitou.ComposerApi");

    bool Bind()
    {
        if (_bound) return true;
        Type? t;
        try { t = _find(); }
        catch (Exception) { return false; }
        if (t == null) return false;
        if (t.GetField("Version", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is not int v || v < 1) return false;
        Type[] propSig =
        [
            typeof(string), typeof(string), typeof(string), typeof(string),
            typeof(double), typeof(bool), typeof(double), typeof(double),
            typeof(double), typeof(double), typeof(int), typeof(string), typeof(double),
        ];
        _propose = t.GetMethod("Propose", BindingFlags.Public | BindingFlags.Static, propSig);
        _active = t.GetProperty("Active", BindingFlags.Public | BindingFlags.Static);
        _bound = _propose != null;
        return _bound;
    }

    public static (string Kind, double Intensity, double DurationHours, double WindowHours)? Map(SupplyEvent e) => e.Key switch
    {
        "famine" => ("supply.famine", 70.0, 24.0, 36.0),
        "caravan_raided" => ("supply.caravan_raided", 55.0, 6.0, 12.0),
        "route_cut" => ("supply.route_cut", 50.0, 12.0, 24.0),
        "contraband_seized" => ("supply.smuggler_bust", 60.0, 8.0, 18.0),
        "siege_began" => ("supply.siege_began", 75.0, 24.0, 36.0),
        "town_raided" => ("supply.town_raided", 65.0, 10.0, 18.0),
        "settlement_rebuilt" => ("supply.settlement_rebuilt", 60.0, 18.0, 36.0),
        "refugees_left" => ("supply.refugees", 50.0, 24.0, 48.0),
        _ => null,
    };

    static (double Closeness, int Ties) Proximity(Node node, IReadOnlyList<Vector2> players)
    {
        if (players.Count == 0) return (0.0, 0);
        double best = double.MaxValue;
        var pos = new Vector2((float)node.X, (float)node.Z);
        foreach (var p in players)
        {
            double d = Vector2.Distance(pos, p);
            if (d < best) best = d;
        }
        double closeness = Math.Clamp(1.0 - best / FarUnits, 0.0, 1.0);
        int ties = best <= NearTieUnits ? 1 : 0;
        return (closeness, ties);
    }

    public void Forward(SupplyWorld world, IReadOnlyList<SupplyEvent> events, IReadOnlyList<Vector2> players)
    {
        if (events.Count == 0 || !Bind()) return;
        try
        {
            if (_active?.GetValue(null) is bool on && !on) return;
        }
        catch (Exception) { return; }

        int sent = 0;
        foreach (var e in events)
        {
            if (Map(e) is not var (kind, intensity, dur, win)) continue;
            var node = world.Find(e.Node);
            if (node == null) continue;
            if (sent >= MaxPerStep) { Capped++; continue; }

            var (closeness, ties) = Proximity(node, players);
            string id = $"supply:{e.Seq}";
            string arc = $"supply:{node.Id}";
            try
            {
                var res = _propose!.Invoke(null, [
                    Source, id, kind, arc, intensity, false,
                    e.Hours, e.Hours + win, dur, closeness, ties, e.Key, world.Hours,
                ]) as IReadOnlyDictionary<string, object>;
                Proposed++;
                sent++;
                string ans = res != null && res.TryGetValue("Answer", out var av) ? av?.ToString() ?? "" : "";
                if (ans == "go") Go++;
                else if (ans == "wait") Wait++;
                else if (ans == "no") No++;
            }
            catch (Exception)
            {
                Failed++;
            }
        }
    }

    public string Summary() =>
        $"PZA's Composer: {(_bound ? "linked" : "not found")}, {Proposed} proposed ({Go} go, {Wait} wait, {No} no), {Capped} capped, {Failed} failed";
}
