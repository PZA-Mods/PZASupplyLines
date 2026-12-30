// PZA's Supply Lines: how well each town has eaten lately, and the hunger level its townsfolk are held at (0.10.2). Author: PZA.
// Licence: GPLv3 or later.
namespace PZA.SupplyLines;

/// <summary>
/// Each place's fed share over about the last day: an exponential average (time constant <see cref="WindowHours"/>) of each step's
/// 1 - (hunger added) / (food needed), from the world's own Hunger counter. 1 = ate all it needed. Saved with the famine homes since 0.19.0; a place not
/// in the save starts at 1 and settles within a day.
/// </summary>
public sealed class TownFed
{
    public const double WindowHours = 24;
    /// <summary>The townsfolk's level, in the game's hunger units (full 3, "really hungry" under 1.25, starved under 0.1): fed at or above
    /// <see cref="FullFed"/> leaves the game's own rule; down to <see cref="LowFed"/> (the floor's short rations) it falls to
    /// <see cref="LowLevel"/>: really hungry, with its stat loss, never knocked out by starvation.</summary>
    public const double FullFed = 0.9, LowFed = 0.3;
    public const float MaxLevel = 3f, LowLevel = 0.9f;

    readonly Dictionary<string, (double Hunger, double Fed)> _byNode = new(StringComparer.Ordinal);

    public void Reset() => _byNode.Clear();

    /// <summary>After the world stepped <paramref name="hours"/>: fold that stretch into each eating place's average.</summary>
    public void Update(SupplyWorld w, double hours)
    {
        if (!(hours > 0) || !double.IsFinite(hours)) return;
        double k = 1 - Math.Exp(-hours / WindowHours);
        foreach (var n in w.Nodes)
        {
            double need = w.EatsPerDay(n) * hours / 24;
            if (!(need > 0) || !double.IsFinite(n.Hunger)) continue;
            if (!_byNode.TryGetValue(n.Id, out var p)) { _byNode[n.Id] = (n.Hunger, 1); continue; }
            if (double.IsNaN(p.Hunger)) { _byNode[n.Id] = (n.Hunger, p.Fed); continue; }
            double fed = Math.Clamp(1 - (n.Hunger - p.Hunger) / need, 0, 1);
            _byNode[n.Id] = (n.Hunger, p.Fed + k * (fed - p.Fed));
        }
    }

    /// <summary>The place's fed share (1 when unknown).</summary>
    public double Fed(string? nodeId) => nodeId != null && _byNode.TryGetValue(nodeId, out var p) ? p.Fed : 1;

    /// <summary>The places fed less than <paramref name="share"/>, by id.</summary>
    public IEnumerable<(string Id, double Fed)> Below(double share) =>
        _byNode.Where(p => p.Value.Fed < share).OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => (p.Key, p.Value.Fed));

    /// <summary>After a load: the saved shares, the rest fed. The next step only takes each place's hunger counter as its start.</summary>
    public void Restore(IReadOnlyDictionary<string, double> shares)
    {
        _byNode.Clear();
        foreach (var (id, fed) in shares) _byNode[id] = (double.NaN, fed);
    }

    /// <summary>The hunger level for a town fed <paramref name="fed"/>: null (the game's own rule) when fed enough, else linear from
    /// <see cref="MaxLevel"/> at <see cref="FullFed"/> down to <see cref="LowLevel"/> at <see cref="LowFed"/> and below.</summary>
    public static float? Level(double fed)
    {
        if (!double.IsFinite(fed) || fed >= FullFed) return null;
        double t = Math.Clamp((fed - LowFed) / (FullFed - LowFed), 0, 1);
        float level = (float)(LowLevel + t * (MaxLevel - LowLevel));
        return level >= MaxLevel - 0.05f ? null : level;
    }
}
