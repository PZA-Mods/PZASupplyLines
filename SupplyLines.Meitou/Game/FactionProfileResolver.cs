// PZA's Supply Lines for Meitou: faction profiles read from the loaded FactionData. Author: PZA. Licence: GPLv3 or later.
using Meitou.Data.Gameplay;
using Meitou.Simulation.Population;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>
/// Resolves a holder's <see cref="Profile"/> from the loaded <see cref="FactionData"/>: the hand-tuned core overrides first, then
/// <c>FundamentalType.Slaver</c> for slave labour, <c>LegalSystem</c> for bloc membership (a mod-added child such as UWE's Rebirth
/// supplies with the Holy Nation's bloc), and a <c>NotReal</c> placeholder faction is inert (no work, food, trade or caravans).
/// Factions the data lacks fall back to their own id and bloc, as before.
/// </summary>
public sealed class FactionProfileResolver
{
    readonly IReadOnlyList<FactionData> _factions;
    readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);
    readonly Dictionary<(string Faction, bool IsFauna), Profile> _cache = [];
    readonly Dictionary<string, string> _blocs = new(StringComparer.Ordinal);

    public FactionProfileResolver(IEnumerable<FactionData> factions)
    {
        _factions = [.. factions];
        for (int i = 0; i < _factions.Count; i++) _index[_factions[i].Id] = i;
    }

    /// <summary>The resolver over the population data's factions.</summary>
    public static FactionProfileResolver For(PopulationData data) => new(data.Factions);

    /// <summary>The profile for <paramref name="factionId"/>; null or empty is unowned, and <paramref name="isFauna"/> marks an all-nests faction.</summary>
    public Profile Resolve(string? factionId, bool isFauna)
    {
        if (string.IsNullOrEmpty(factionId)) return SupplyLore.Unowned;
        var key = (factionId, isFauna);
        if (_cache.TryGetValue(key, out var cached)) return cached;
        Profile profile;
        if (isFauna)
            profile = new Profile(factionId, "", FoodMult: 1, ArmsMult: 1, Slaver: false, Fauna: true);
        else if (SupplyLore.CoreOverride(factionId) is { } core)
            profile = core;
        else if (_index.TryGetValue(factionId, out int fi) && _factions[fi].NotReal)
            profile = new Profile(factionId, BlocOf(factionId), Inert: true);
        else
        {
            bool slaver = _index.TryGetValue(factionId, out int at) && _factions[at].FundamentalType == FundamentalType.Slaver;
            profile = new Profile(factionId, BlocOf(factionId), Slaver: slaver);
        }
        _cache[key] = profile;
        return profile;
    }

    /// <summary>
    /// The bloc a faction belongs to: a core override's bloc, else the resolved bloc of its <c>LegalSystem</c> parent when that names a
    /// different faction, else its own id. A cycle in the data resolves deterministically to the smallest id in the cycle.
    /// </summary>
    public string BlocOf(string? factionId)
    {
        if (string.IsNullOrEmpty(factionId)) return "";
        if (_blocs.TryGetValue(factionId, out var known)) return known;
        var chain = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string cur = factionId;
        string result;
        while (true)
        {
            if (SupplyLore.CoreOverride(cur) is { } core) { result = core.Bloc; break; }
            if (_blocs.TryGetValue(cur, out known)) { result = known; break; }
            if (!_index.ContainsKey(cur)) { result = cur; break; }
            if (!seen.Add(cur))
            {
                int at = chain.IndexOf(cur);
                result = chain.Skip(at).Min(StringComparer.Ordinal)!;
                break;
            }
            chain.Add(cur);
            string legal = _factions[_index[cur]].LegalSystem ?? "";
            if (legal.Length == 0 || legal == cur) { result = cur; break; }
            cur = legal;
        }
        foreach (string id in chain) _blocs[id] = result;
        return result;
    }
}
