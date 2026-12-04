// PZA's Supply Lines: seeded random worlds for the claim checks and the fuzz harness. Author: PZA. Licence: GPLv3 or later.
// Never shipped. Its own small generator, so the tests and the fuzz harness build the same worlds from the same seed.
namespace PZA.SupplyLines.Testing;

public sealed class Rand(ulong seed)
{
    ulong _s = seed * 0x9E3779B97F4A7C15UL + 1;
    public ulong Next() { ulong z = _s += 0x9E3779B97F4A7C15UL; z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL; z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL; return z ^ (z >> 31); }
    public double Unit() => (Next() >> 11) * (1.0 / (1UL << 53));
    public int Int(int lo, int hi) => lo + (int)(Next() % (ulong)(hi - lo + 1));
    public bool Chance(double p) => Unit() < p;
    public double Range(double lo, double hi) => lo + (hi - lo) * Unit();
    public T Pick<T>(IReadOnlyList<T> xs) => xs[(int)(Next() % (ulong)xs.Count)];
}

public static class RandomWorld
{
    /// <summary>The game's food-line bans as the design reads them (section 1); the Layer 1 offline check replaces these with the game's.</summary>
    public static readonly Culture[] Cultures =
    [
        new("holy", new HashSet<Good> { Good.Rice, Good.Cactus }),
        new("shek", new HashSet<Good> { Good.Rice, Good.Fruit }),
        new("swamper", new HashSet<Good> { Good.Cactus, Good.Fruit }),
        new("empire", new HashSet<Good> { Good.Rice, Good.Fruit }),
        new("lawless", new HashSet<Good>()),
    ];

    public static readonly Profile[] Profiles =
    [
        new("Holy Nation", "Holy Nation", FoodMult: 1.3),
        new("United Cities", "United Cities", Slaver: true),
        new("Slave Traders", "United Cities", FoodMult: 1.2, Slaver: true),
        new("Shek Kingdom", "Shek Kingdom", ArmsMult: 2),
        new("Swampers", "Swampers"),
        new("Beak Things", "", Fauna: true),
    ];

    /// <summary>A random culture: one of the game's five, or any subset of bans (all 32 come up).</summary>
    public static Culture AnyCulture(Rand r) => r.Chance(0.7) ? r.Pick(Cultures)
        : new Culture("random", Goods.Food.Where(_ => r.Chance(0.4)).ToHashSet());

    public static Node AnyNode(Rand r, int i)
    {
        var kind = r.Pick(Enum.GetValues<PlaceKind>());
        var n = new Node($"town:{i}", kind, r.Pick(Profiles), AnyCulture(r))
        {
            Residents = r.Int(5, 120),
            Soldiers = r.Chance(0.6) ? r.Int(0, 80) : 0,
            Smithy = kind == PlaceKind.Base && r.Chance(0.7) ? r.Range(0.2, 1.5) : 0,
        };
        foreach (var g in Goods.Food) if (r.Chance(0.3)) n.Make[(int)g] = r.Range(0, 4);
        if (r.Chance(0.3)) n.Make[(int)Good.Materials] = r.Range(0, 2.5);
        if (r.Chance(0.3)) n.Make[(int)Good.Iron] = r.Range(0, 2.5);
        if (r.Chance(0.15)) n.Make[(int)Good.Contraband] = r.Range(0, 2);
        return n;
    }

    public static SupplyWorld Make(ulong seed, int nodes, SupplyConfig? cfg = null)
    {
        var r = new Rand(seed);
        return new SupplyWorld(Enumerable.Range(0, nodes).Select(i => AnyNode(r, i)).ToList(), cfg);
    }

    /// <summary>What happens to the places between steps: sieges, takings (holder, culture), people coming and going, smithies, slaves
    /// brought in, the player buying and selling, Dustlife raising men.</summary>
    public static void Shake(Rand r, SupplyWorld w)
    {
        foreach (var n in w.Nodes)
        {
            if (r.Chance(0.002)) n.Besieged = !n.Besieged;
            if (r.Chance(0.001)) { n.Holder = r.Pick(Profiles); n.Culture = AnyCulture(r); n.RecoveryHours = 24 * 7; }
            if (r.Chance(0.003)) n.Soldiers = Math.Max(0, n.Soldiers + r.Int(-20, 20));
            if (r.Chance(0.001)) n.Residents = Math.Max(0, n.Residents + r.Int(-10, 10));
            if (r.Chance(0.0005)) n.Smithy = r.Chance(0.5) ? 0 : r.Range(0.2, 1.5);
            if (r.Chance(0.003)) w.AddStock(n.Id, Goods.Key(Good.Labour), r.Int(1, 20));
            if (r.Chance(0.004)) w.AddStock(n.Id, Goods.Key(r.Pick(Goods.All)), r.Range(0, 30));
            if (r.Chance(0.004)) w.RemoveStock(n.Id, Goods.Key(r.Pick(Goods.All)), r.Range(0, 30));
            if (r.Chance(0.003)) w.TryConsume(n.Id, r.Chance(0.5) ? "food" : "arms", r.Range(0, 10));
        }
    }
}
