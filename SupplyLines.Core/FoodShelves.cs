// PZA's Supply Lines: a hungry town's food shops restock less food (0.10.3, plan step 4). Author: PZA. Licence: GPLv3 or later.
//
// The game refills a trader's shop on its own clock. Supply Lines watches each shop's next-restock tick (as PurseScaler does): when it moves on,
// the shop has just been refilled, and in a town that has eaten under 90% of its need lately (TownFed) the fresh food on its shelves is cut to
// the town's fed share, never under a quarter. A shop seen for the first time (a new game, a load) is only noted: its shelves may already be
// cut, and a second cut would compound. The cut waits while one of the player's characters stands near the trader (the trade window keeps its
// own copy of the goods), and is dropped if the next restock comes first.
namespace PZA.SupplyLines;

/// <summary>One shop's restock clock (no engine types; pure and fuzzable).</summary>
public readonly record struct ShopShelfView(int SquadId, string NodeId, long NextRestockTick);

/// <summary>One stack of food on a shop's shelves: a key the host knows it by, and its units.</summary>
public readonly record struct FoodStack(int Key, int Units);

/// <summary>Adapter between <see cref="FoodShelves"/> and Meitou's live shops.</summary>
public interface IShelfHost
{
    IEnumerable<ShopShelfView> Shops();
    /// <summary>Whether one of the player's characters is near the shop's trader (its window may be open).</summary>
    bool PlayerNear(int squadId);
    /// <summary>The shop's food stacks (not unique items), in a fixed order.</summary>
    IReadOnlyList<FoodStack> FoodStacks(int squadId);
    /// <summary>Takes <paramref name="units"/> units off stack <paramref name="key"/> of the shop.</summary>
    void Take(int squadId, int key, int units);
}

public sealed class FoodShelves
{
    /// <summary>A town fed at least this well keeps full shelves (TownFed.FullFed).</summary>
    public const double FullFed = TownFed.FullFed;
    /// <summary>The least share of its food a restock keeps.</summary>
    public const double MinKeep = 0.25;

    readonly Dictionary<int, long> _seen = [];
    readonly Dictionary<int, long> _due = [];        // squad -> the restock tick whose fill waits to be cut

    public long ShopsCut { get; private set; }
    public long UnitsTaken { get; private set; }
    public long CutsWaited { get; private set; }
    public int Waiting => _due.Count;

    public void Reset()
    {
        _seen.Clear();
        _due.Clear();
        ShopsCut = UnitsTaken = CutsWaited = 0;
    }

    /// <summary>The share of a fresh fill's food a shop keeps in a town fed <paramref name="fed"/> (1 when fed well).</summary>
    public static double KeepShare(double fed)
    {
        if (!double.IsFinite(fed) || fed >= FullFed) return 1;
        return Math.Clamp(fed, MinKeep, 1);
    }

    /// <summary>Units to take from a fill of <paramref name="units"/> food units so that <see cref="KeepShare"/> of them stay (rounded up).</summary>
    public static int ToTake(int units, double fed)
    {
        if (units <= 0) return 0;
        int keep = (int)Math.Ceiling(units * KeepShare(fed) - 1e-9);
        return Math.Clamp(units - keep, 0, units);
    }

    /// <summary>Splits <paramref name="take"/> units over the stacks in proportion to their size (largest remainders first, then stack
    /// order), never more than a stack holds.</summary>
    public static int[] Split(IReadOnlyList<FoodStack> stacks, int take)
    {
        var parts = new int[stacks.Count];
        long total = 0;
        foreach (var s in stacks) total += Math.Max(0, s.Units);
        if (take <= 0 || total <= 0) return parts;
        take = (int)Math.Min(take, total);

        var rest = new (long Rem, int Index)[stacks.Count];
        int given = 0;
        for (int i = 0; i < stacks.Count; i++)
        {
            long u = Math.Max(0, stacks[i].Units);
            long num = u * take;
            parts[i] = (int)(num / total);
            rest[i] = (num % total, i);
            given += parts[i];
        }
        Array.Sort(rest, (a, b) => a.Rem != b.Rem ? b.Rem.CompareTo(a.Rem) : a.Index.CompareTo(b.Index));
        for (int k = 0; given < take && k < rest.Length; k++)
        {
            int i = rest[k].Index;
            if (parts[i] < Math.Max(0, stacks[i].Units)) { parts[i]++; given++; }
        }
        return parts;
    }

    /// <summary>Once an hour: notes restocks, cuts the waiting ones whose trader has no player near.</summary>
    public void Step(Func<string, double> fedOf, IShelfHost host)
    {
        foreach (var shop in host.Shops())
        {
            if (string.IsNullOrEmpty(shop.NodeId)) continue;
            if (!_seen.TryGetValue(shop.SquadId, out long prev))
            {
                _seen[shop.SquadId] = shop.NextRestockTick;   // first look: maybe cut already, never twice
                continue;
            }
            if (prev != shop.NextRestockTick)
            {
                _seen[shop.SquadId] = shop.NextRestockTick;
                if (KeepShare(fedOf(shop.NodeId)) < 1) _due[shop.SquadId] = shop.NextRestockTick;
                else _due.Remove(shop.SquadId);
            }
            if (!_due.ContainsKey(shop.SquadId)) continue;

            if (host.PlayerNear(shop.SquadId)) { CutsWaited++; continue; }
            _due.Remove(shop.SquadId);

            var stacks = host.FoodStacks(shop.SquadId);
            int units = 0;
            foreach (var s in stacks) units += Math.Max(0, s.Units);
            int take = ToTake(units, fedOf(shop.NodeId));
            if (take <= 0) continue;
            var parts = Split(stacks, take);
            for (int i = 0; i < parts.Length; i++)
                if (parts[i] > 0) host.Take(shop.SquadId, stacks[i].Key, parts[i]);
            ShopsCut++;
            UnitsTaken += take;
        }
    }

    public string Summary() =>
        $"food shelves: {ShopsCut} restock(s) cut, {UnitsTaken} food unit(s) held back, {CutsWaited} wait(s) for the player to leave, {Waiting} waiting";
}
