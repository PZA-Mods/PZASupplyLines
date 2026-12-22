// PZA's Supply Lines for Meitou: FCS squad template string hooks (<SupplyLines> and <SupplyLines:Smuggler>) (0.12.0).
// Author: PZA. Licence: GPLv3 or later. Pure & game-free: compiles in offline tests and fuzz harnesses.
namespace PZA.SupplyLines.Meitou.Game;

public enum CaravanTemplateKind { None = 0, Caravan = 1, Smuggler = 2 }

/// <summary>Per-faction custom caravan and smuggler squad templates discovered from FCS record names.</summary>
public sealed class CaravanTemplates
{
    public const string CaravanTag = "<SupplyLines>";
    public const string SmugglerTag = "<SupplyLines:Smuggler>";

    readonly Dictionary<string, List<string>> _caravans;
    readonly Dictionary<string, List<string>> _smugglers;

    public int CaravanCount { get; }
    public int SmugglerCount { get; }

    CaravanTemplates(Dictionary<string, List<string>> caravans, Dictionary<string, List<string>> smugglers, int caravanCount, int smugglerCount)
    {
        _caravans = caravans;
        _smugglers = smugglers;
        CaravanCount = caravanCount;
        SmugglerCount = smugglerCount;
    }

    public static CaravanTemplates Empty { get; } = new([], [], 0, 0);

    public static CaravanTemplateKind ParseTag(string? templateName)
    {
        if (string.IsNullOrWhiteSpace(templateName)) return CaravanTemplateKind.None;
        if (templateName.Contains(SmugglerTag, StringComparison.OrdinalIgnoreCase)) return CaravanTemplateKind.Smuggler;
        if (templateName.Contains(CaravanTag, StringComparison.OrdinalIgnoreCase)) return CaravanTemplateKind.Caravan;
        return CaravanTemplateKind.None;
    }

    /// <summary>Builds a lookup table from plain (TemplateId, Name, FactionId) tuples (pure &amp; unit-testable).</summary>
    public static CaravanTemplates Build(IEnumerable<(string TemplateId, string Name, string FactionId)> entries)
    {
        var caravans = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var smugglers = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        int cCount = 0, sCount = 0;

        foreach (var (id, name, faction) in entries)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(faction)) continue;
            var kind = ParseTag(name);
            if (kind == CaravanTemplateKind.None) continue;

            var map = kind == CaravanTemplateKind.Smuggler ? smugglers : caravans;
            if (!map.TryGetValue(faction, out var list)) map[faction] = list = [];
            if (!list.Contains(id, StringComparer.Ordinal))
            {
                list.Add(id);
                if (kind == CaravanTemplateKind.Smuggler) sCount++; else cCount++;
            }
        }

        // Deterministic order across load orders / hash tables.
        foreach (var list in caravans.Values) list.Sort(StringComparer.Ordinal);
        foreach (var list in smugglers.Values) list.Sort(StringComparer.Ordinal);
        return new CaravanTemplates(caravans, smugglers, cCount, sCount);
    }

    /// <summary>Picks a custom template for <paramref name="factionId"/> (smugglers fall back to faction caravan templates, then <paramref name="fallback"/>).</summary>
    public string Pick(string factionId, bool smuggler, long caravanId, string fallback)
    {
        if (!string.IsNullOrEmpty(factionId))
        {
            if (smuggler && _smugglers.TryGetValue(factionId, out var sm) && sm.Count > 0)
                return sm[(int)(Math.Abs(caravanId) % sm.Count)];
            if (_caravans.TryGetValue(factionId, out var cv) && cv.Count > 0)
                return cv[(int)(Math.Abs(caravanId) % cv.Count)];
        }
        return fallback;
    }
}
