// PZA's Supply Lines 0.10.3: a hungry town's food shops restock less food. Author: PZA. Licence: GPLv3 or later.
using Xunit;

namespace PZA.SupplyLines.Tests;

public class FoodShelvesTests
{
    sealed class FakeShops : IShelfHost
    {
        public readonly Dictionary<int, (string Node, long Restock, List<int> Stacks)> Shops = [];
        public readonly HashSet<int> Near = [];
        public IEnumerable<ShopShelfView> Shops_() => Shops.Select(kv => new ShopShelfView(kv.Key, kv.Value.Node, kv.Value.Restock));
        IEnumerable<ShopShelfView> IShelfHost.Shops() => Shops_().ToList();
        public bool PlayerNear(int squadId) => Near.Contains(squadId);
        public IReadOnlyList<FoodStack> FoodStacks(int squadId) =>
            Shops[squadId].Stacks.Select((u, i) => new FoodStack(i, u)).ToList();
        public void Take(int squadId, int key, int units)
        {
            var s = Shops[squadId].Stacks;
            Assert.InRange(units, 1, s[key]);
            s[key] -= units;
        }
        public void Restock(int squadId, params int[] stacks)
        {
            var (node, r, _) = Shops[squadId];
            Shops[squadId] = (node, r + 1000, stacks.ToList());
        }
        public int Units(int squadId) => Shops[squadId].Stacks.Sum();
    }

    [Fact]
    public void Keep_share_follows_the_fed_share_with_a_floor()
    {
        Assert.Equal(1, FoodShelves.KeepShare(1.0));
        Assert.Equal(1, FoodShelves.KeepShare(0.9));
        Assert.Equal(0.6, FoodShelves.KeepShare(0.6), 9);
        Assert.Equal(0.25, FoodShelves.KeepShare(0.1), 9);
        Assert.Equal(1, FoodShelves.KeepShare(double.NaN));
        Assert.Equal(0, FoodShelves.ToTake(10, 0.95));
        Assert.Equal(4, FoodShelves.ToTake(10, 0.6));
        Assert.Equal(7, FoodShelves.ToTake(10, 0.0));        // keeps ceil(2.5) = 3
        Assert.Equal(0, FoodShelves.ToTake(1, 0.5));         // one unit always stays
        Assert.Equal(0, FoodShelves.ToTake(0, 0.1));
    }

    [Fact]
    public void Split_is_proportional_exact_and_never_overdraws()
    {
        var stacks = new[] { new FoodStack(0, 10), new FoodStack(1, 5), new FoodStack(2, 1) };
        var parts = FoodShelves.Split(stacks, 8);
        Assert.Equal(8, parts.Sum());
        for (int i = 0; i < parts.Length; i++) Assert.InRange(parts[i], 0, stacks[i].Units);
        Assert.Equal(new[] { 5, 3, 0 }, parts);
        Assert.Equal(16, FoodShelves.Split(stacks, 99).Sum());
        Assert.Equal(0, FoodShelves.Split(stacks, 0).Sum());
    }

    [Fact]
    public void A_restock_in_a_hungry_town_is_cut_once_and_first_sight_never_cuts()
    {
        var host = new FakeShops();
        host.Shops[1] = ("hungry", 100, [10, 10]);
        host.Shops[2] = ("fed", 100, [10, 10]);
        var fed = new Dictionary<string, double> { ["hungry"] = 0.5, ["fed"] = 1.0 };
        var shelves = new FoodShelves();

        shelves.Step(n => fed[n], host);                                     // first look: note only
        Assert.Equal(20, host.Units(1));

        host.Restock(1, 10, 10); host.Restock(2, 10, 10);
        shelves.Step(n => fed[n], host);
        Assert.Equal(10, host.Units(1));                                    // half fed: half the food stays
        Assert.Equal(20, host.Units(2));
        Assert.Equal(1, shelves.ShopsCut);

        shelves.Step(n => fed[n], host);                                     // same restock: not cut again
        Assert.Equal(10, host.Units(1));
    }

    [Fact]
    public void The_cut_waits_while_the_player_is_near_and_a_new_restock_replaces_it()
    {
        var host = new FakeShops();
        host.Shops[1] = ("hungry", 100, [12]);
        var fed = 0.5;
        var shelves = new FoodShelves();
        shelves.Step(_ => fed, host);

        host.Restock(1, 12);
        host.Near.Add(1);
        shelves.Step(_ => fed, host);
        Assert.Equal(12, host.Units(1));
        Assert.Equal(1, shelves.Waiting);

        host.Near.Clear();
        shelves.Step(_ => fed, host);
        Assert.Equal(6, host.Units(1));
        Assert.Equal(0, shelves.Waiting);

        host.Restock(1, 12);
        fed = 1.0;                                                           // fed again before the cut: the shelves stay full
        shelves.Step(_ => fed, host);
        Assert.Equal(12, host.Units(1));
    }
}
