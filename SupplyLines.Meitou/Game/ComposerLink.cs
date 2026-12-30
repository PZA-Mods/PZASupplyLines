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
    /// <summary>A famine is over once the town is no shorter of food than this (it is told at 0.85).</summary>
    public const double FamineOverShortage = 0.6;

    readonly Func<Type?> _find = find ?? FindComposer;
    MethodInfo? _propose, _proposeAt, _ended;
    PropertyInfo? _active, _cap;
    bool _bound;

    public bool Bound => _bound;
    public bool Probe() => Bind();
    public int Proposed, Go, Wait, No, Ended, Capped, Failed;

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
        if (v >= 2)                                                        // 0.15.4: with the place, so mods that read Composer's Shown know where it is
            _proposeAt = t.GetMethod("ProposeAt", BindingFlags.Public | BindingFlags.Static, [.. propSig[..12], typeof(string), typeof(double)]);
        _active = t.GetProperty("Active", BindingFlags.Public | BindingFlags.Static);
        _cap = t.GetProperty("Cap", BindingFlags.Public | BindingFlags.Static);
        _ended = t.GetMethod("Ended", BindingFlags.Public | BindingFlags.Static, [typeof(string), typeof(string), typeof(double)]);
        _bound = _propose != null || _proposeAt != null;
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

    /// <summary>One story: what it is, its window in game hours, when to ask again, and until when it is on once it went.</summary>
    sealed record Story(string Id, string Kind, string Key, string Node, double Intensity, double Duration, double Earliest, double Latest)
    {
        public double AskAt, Until;
    }

    readonly List<Story> _waiting = [], _shown = [];
    /// <summary>Stories Composer has not answered go or no to yet.</summary>
    public int Waiting => _waiting.Count;

    /// <summary>A new game or a load: the stories of the last world are not this one's.</summary>
    public void Reset() { _waiting.Clear(); _shown.Clear(); }

    /// <summary>What ends a story: (the event that ends it, the event that began it).</summary>
    static string? Ends(string key) => key switch { "siege_lifted" => "siege_began", "refugees_returned" => "refugees_left", _ => null };

    /// <summary>Whether the story is over without an event that says so: its place is gone, or a famine town has food again.</summary>
    static bool Over(SupplyWorld world, Story s) => world.Find(s.Node) is not { } n || (s.Key == "famine" && world.Shortage(n, "food") < FamineOverShortage);

    /// <summary>
    /// Once a game hour, with the events since the last call (often none). Proposes what is new, asks again for what Composer told to wait, once
    /// its time has come, and tells Composer when a story it has is over. <paramref name="gameHours"/> is the game's clock, which is what
    /// Composer goes by; Supply Lines' own <see cref="SupplyWorld.Hours"/> starts at 0 with the mod.
    /// </summary>
    /// <param name="dustlifeSieges">Dustlife is linked: every siege we know of is its, and it proposes them itself.</param>
    public void Forward(SupplyWorld world, IReadOnlyList<SupplyEvent> events, IReadOnlyList<Vector2> players, double gameHours, bool dustlifeSieges = false)
    {
        if ((events.Count == 0 && _waiting.Count == 0 && _shown.Count == 0) || !double.IsFinite(gameHours) || !Bind()) return;
        double cap = 100;
        try
        {
            if (_active?.GetValue(null) is false) { Reset(); return; }     // nobody paces: the stories are in our own news
            if (_cap?.GetValue(null) is double c && c > 0) cap = c;
        }
        catch (Exception) { return; }

        foreach (var e in events)
        {
            double at = gameHours - Math.Max(0, world.Hours - e.Hours);
            if (Ends(e.Key) is { } began)
            {
                End(s => s.Key == began && s.Node == e.Node, gameHours);
                continue;
            }
            if (dustlifeSieges && e.Key == "siege_began") continue;
            if (Map(e) is not var (kind, intensity, dur, win) || world.Find(e.Node) == null) continue;
            // the hour, not our event number: that starts at 1 again with every load, while Composer remembers the beats it has
            string id = $"supply:{e.Key}:{e.Node}:{(long)Math.Floor(at)}";
            if (_waiting.Exists(s => s.Id == id) || _shown.Exists(s => s.Id == id)) continue;
            _waiting.Add(new Story(id, kind, e.Key, e.Node, intensity, dur, at, at + win) { AskAt = double.NegativeInfinity });
        }

        _shown.RemoveAll(s => gameHours >= s.Until);
        End(s => Over(world, s) || gameHours > s.Latest && _waiting.Contains(s), gameHours);

        int sent = 0;
        foreach (var s in _waiting.ToArray())
        {
            if (gameHours < s.AskAt || world.Find(s.Node) is not { } node) continue;
            if (sent >= MaxPerStep) { Capped++; continue; }                 // asked next hour
            sent++;
            s.AskAt = gameHours;
            var (closeness, ties) = Proximity(node, players);
            try
            {
                object[] beat = [Source, s.Id, s.Kind, $"supply:{s.Node}", Math.Min(s.Intensity, cap), false, s.Earliest, s.Latest, s.Duration, closeness, ties, s.Key];
                var res = (_proposeAt != null ? _proposeAt.Invoke(null, [.. beat, s.Node, gameHours]) : _propose!.Invoke(null, [.. beat, gameHours])) as IReadOnlyDictionary<string, object>;
                Proposed++;
                string ans = res != null && res.TryGetValue("Answer", out var av) ? av?.ToString() ?? "" : "";
                if (ans == "wait")
                {
                    Wait++;
                    s.AskAt = res!.TryGetValue("RetryAt", out var rv) && rv is double r && r > gameHours ? r : gameHours + 1;
                    continue;
                }
                _waiting.Remove(s);
                if (ans == "go")
                {
                    Go++;
                    s.Until = gameHours + s.Duration;
                    _shown.Add(s);
                }
                else if (ans == "no") No++;
            }
            catch (Exception)
            {
                Failed++;
                _waiting.Remove(s);
            }
        }
    }

    /// <summary>Drops these stories, and tells Composer about each one it was asked about.</summary>
    void End(Predicate<Story> over, double gameHours)
    {
        foreach (var s in _waiting.Concat(_shown).Where(s => over(s)).ToArray())
        {
            _waiting.Remove(s);
            _shown.Remove(s);
            if (double.IsNegativeInfinity(s.AskAt)) continue;              // never asked
            Ended++;
            try { _ended?.Invoke(null, [Source, s.Id, gameHours]); }
            catch (Exception) { Failed++; }
        }
    }

    public string Summary() =>
        $"PZA's Composer: {(_bound ? "linked" : "not found")}, {Proposed} proposed ({Go} go, {Wait} wait, {No} no), {_waiting.Count} waiting now, {Ended} ended early, {Capped} put off an hour, {Failed} failed";
}
