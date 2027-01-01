// PZA's Supply Lines for Meitou: follows world-state town switches (design section 12). Author: PZA. Licence: GPLv3 or later.
// Stock stays with town:<InstanceId>; holder and culture update in place for the next step.
using Meitou.Simulation.Population;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>What a placed town is right now: its override version id (empty: base record) and its holder faction id.</summary>
public readonly record struct PlaceState(string Version, string? Holder);

/// <summary>
/// Notices when a placed town changes override version or holder faction, keeps its stock, updates its holder and culture,
/// triggers 7-day repair recovery on a taking, and logs every switch.
/// </summary>
public sealed class PlaceWatch
{
    public const double TakingRecoveryHours = 24.0 * 7.0;

    readonly Dictionary<string, PlaceState> _seen = new(StringComparer.Ordinal);

    /// <summary>Total switches observed (a rule that never fires is a failed test).</summary>
    public long Switches { get; private set; }

    /// <summary>Switches where the override changed but the holder faction stayed the same.</summary>
    public long SameHolder { get; private set; }

    /// <summary>Remembers the current town states without acting (at world start or after load).</summary>
    public void Prime(IEnumerable<(string NodeId, PlaceState Now)> states)
    {
        _seen.Clear();
        foreach (var (nodeId, now) in states)
            if (!string.IsNullOrEmpty(nodeId)) _seen[nodeId] = now;
    }

    /// <summary>Primes directly from live <see cref="PopulationData"/> with no intermediate list allocation.</summary>
    public void PrimeSites(PopulationData data)
    {
        _seen.Clear();
        foreach (var s in data.Sites)
        {
            if (string.IsNullOrWhiteSpace(s.InstanceId)) continue;
            _seen[$"town:{s.InstanceId}"] = new PlaceState(s.Replacement?.Id ?? "", PlaceReader.HolderOf(data, s));
        }
    }

    /// <summary>Checks one place against its last seen state; applies holder/culture update in place while keeping stock.</summary>
    public bool CheckOne(
        SupplyWorld world,
        string nodeId,
        PlaceState now,
        Profile newProfile,
        Culture newCulture,
        string placeName,
        Action<string>? log)
    {
        if (string.IsNullOrEmpty(nodeId)) return false;
        if (!_seen.TryGetValue(nodeId, out var was))
        {
            _seen[nodeId] = now;
            return false;
        }
        if (was == now) return false;

        _seen[nodeId] = now;
        Switches++;

        var node = world.Find(nodeId);
        if (node == null) return false;

        bool holderChanged = !string.Equals(was.Holder, now.Holder, StringComparison.Ordinal);
        if (!holderChanged) SameHolder++;

        string fromHolder = string.IsNullOrEmpty(was.Holder) ? Strings.Nobody : was.Holder;
        string toHolder = string.IsNullOrEmpty(now.Holder) ? Strings.Nobody : now.Holder;

        Apply(world, node, newProfile, newCulture ?? ItemCatalog.DefaultCulture, holderChanged, holderChanged);

        log?.Invoke(Strings.TownSwitched(placeName, nodeId, fromHolder, toHolder, node.Culture.Id));
        return true;
    }

    /// <summary>Puts a new holder in charge. The stock stays.</summary>
    /// <param name="justTaken">The place was taken now (repairs take double materials for a week), not long ago in a loaded save.</param>
    public static void Apply(SupplyWorld world, Node node, Profile holder, Culture culture, bool changed, bool justTaken)
    {
        node.Holder = holder;
        node.Culture = culture;
        if (justTaken) node.RecoveryHours = TakingRecoveryHours;
        if (changed && PlaceBuilder.HasWork(world.Nodes, holder)) node.Workless = false;   // 0.16.0: a taken ruin wakes up
    }

    /// <summary>Polls live <see cref="PopulationData"/> sites in place (allocates nothing when no town switched).</summary>
    public int PollSites(
        SupplyWorld world,
        PopulationData data,
        ItemCatalog catalog,
        IReadOnlySet<string> fauna,
        IReadOnlyList<string> siteNodeIds,
        Action<string>? log,
        FactionProfileResolver? profiles = null)
    {
        int count = 0;
        int n = Math.Min(data.Sites.Count, siteNodeIds.Count);
        for (int i = 0; i < n; i++)
        {
            string nodeId = siteNodeIds[i];
            if (nodeId.Length == 0) continue;
            var s = data.Sites[i];
            string version = s.Replacement?.Id ?? "";
            string? holder = PlaceReader.HolderOf(data, s);
            var now = new PlaceState(version, holder);
            if (_seen.TryGetValue(nodeId, out var was) && was == now) continue;

            bool isFauna = holder != null && fauna.Contains(holder);
            var profile = profiles?.Resolve(holder, isFauna) ?? SupplyLore.ProfileOf(holder, isFauna);
            var (culture, _) = PlaceReader.CultureOf(data, catalog, s.Town, holder);
            if (CheckOne(world, nodeId, now, profile, culture, s.Record.Name, log)) count++;
        }
        return count;
    }
}
