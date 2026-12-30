// PZA's Supply Lines: auto-syncs player-built outposts into the road network (Layer 4). Author: PZA. Licence: GPLv3 or later.
namespace PZA.SupplyLines;

/// <summary>Plain snapshot of one Meitou <c>PlayerTown</c> (no engine types; pure and fuzzable).</summary>
public readonly record struct PlayerTownView(int Number, string Name, double X, double Z, bool IsTwin, int Residents, int Soldiers,
    TownCount? Counted = null);

/// <summary>Adapter between <see cref="PlayerBaseSync"/> and Meitou's <c>world.Buildings.Towns</c>.</summary>
public interface IPlayerBaseHost
{
    IEnumerable<PlayerTownView> PlayerTowns();
}

/// <summary>
/// Polls player-built outposts once per game hour: skips placed-town twins (<see cref="PlayerTownView.IsTwin"/>),
/// calls <see cref="SupplyWorld.RegisterPlayerBase"/> so newly built outposts automatically join the road graph,
/// and keeps each outpost's display name and population up to date.
/// </summary>
public sealed class PlayerBaseSync
{
    readonly HashSet<string> _known = new(StringComparer.Ordinal);

    public int JoinedTotal { get; private set; }

    public void Reset()
    {
        _known.Clear();
        JoinedTotal = 0;
    }

    public int Sync(SupplyWorld world, IPlayerBaseHost host, IDictionary<string, string>? names = null, Action<string>? log = null)
    {
        int joinedNow = 0;
        var counted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in host.PlayerTowns())
        {
            if (t.IsTwin || t.Number <= 0) continue;
            if (!double.IsFinite(t.X) || !double.IsFinite(t.Z)) continue;

            string id = $"player:{t.Number}";
            string label = string.IsNullOrWhiteSpace(t.Name) ? $"Outpost #{t.Number}" : t.Name;
            bool isNew = world.Find(id) == null;

            world.RegisterPlayerBase(id, t.X, t.Z, Math.Max(1, t.Residents), Math.Max(0, t.Soldiers));
            if (t.Counted != null) counted.Add(id);
            world.SetCounted(id, t.Counted);                                // 0.18.0: the real stock and people, when somebody counted them
            if (names != null) names[id] = label;

            if (_known.Add(id) && isNew)
            {
                JoinedTotal++;
                joinedNow++;
                log?.Invoke($"player outpost joined the supply network: {label} ({id})");
            }
        }
        foreach (string id in _known)                                       // a town that is gone keeps no old count
            if (!counted.Contains(id) && world.Find(id) is { Counted: not null }) world.SetCounted(id, null);
        return joinedNow;
    }
}
