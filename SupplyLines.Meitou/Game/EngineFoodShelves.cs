// PZA's Supply Lines for Meitou: live Meitou adapter for FoodShelves (0.10.3). Author: PZA. Licence: GPLv3 or later.
//
// A building shop's goods live in its stock containers (Shop.Containers, fixture ids; Fixture.Contents). The trade window keeps a copy built
// when the trade opens, so a cut waits while a player character stands within NearUnits of the trader. Player squads are never touched.
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Items;

namespace PZA.SupplyLines.Meitou.Game;

public sealed class EngineFoodShelves(World world, string[] siteNodeIds, Func<string, Good?> classify, IReadOnlyList<Vector2> playerPos)
    : IShelfHost
{
    /// <summary>60 m: the world's units are decimetres (0.15.4; it was 60 units, 6 m).</summary>
    public const float NearUnits = 600f;

    readonly Dictionary<int, List<ItemInstance>> _stacks = [];

    public IEnumerable<ShopShelfView> Shops()
    {
        foreach (var sq in world.Squads.All)
        {
            if (PlayerFactions.IsHuman(world, sq.Faction) || sq.Shop is not { Building: not null } shop) continue;
            if (sq.Town < 0 || sq.Town >= siteNodeIds.Length || siteNodeIds[sq.Town].Length == 0) continue;
            yield return new ShopShelfView(sq.Id, siteNodeIds[sq.Town], shop.NextRestockTick);
        }
    }

    bool NearSlot(int slot, float near2)
    {
        var table = world.Characters;
        if (!table.Next[slot].Alive) return false;
        var p = table.Next[slot].Position;
        var at = new Vector2(p.X, p.Z);
        for (int i = 0; i < playerPos.Count; i++)
            if (Vector2.DistanceSquared(at, playerPos[i]) < near2) return true;
        return false;
    }

    public bool PlayerNear(int squadId)
    {
        if (playerPos.Count == 0 || world.Squads.Find(squadId) is not { } sq) return false;
        var table = world.Characters;
        float near2 = NearUnits * NearUnits;
        if (!sq.Leader.IsNone && table.TryResolveNext(sq.Leader, out int ls) && NearSlot(ls, near2)) return true;
        foreach (var id in sq.Members)
            if (id != sq.Leader && table.TryResolveNext(id, out int s) && NearSlot(s, near2)) return true;
        return false;
    }

    /// <summary>Releases cached item instance lists after a shelf step so stale items are not retained between restocks.</summary>
    public void ClearStacks() => _stacks.Clear();

    public IReadOnlyList<FoodStack> FoodStacks(int squadId)
    {
        var list = new List<ItemInstance>();
        _stacks[squadId] = list;
        var result = new List<FoodStack>();
        if (world.Squads.Find(squadId) is not { Shop: { Building: not null } shop }) return result;
        foreach (var id in shop.Containers)
        {
            if (world.Fixtures.Find(id) is not { Contents: { } box }) continue;
            foreach (var item in box.Items)
            {
                if (item.Unique || item.Quantity <= 0 || classify(item.Record) is not { } g || !Goods.IsFood(g)) continue;
                result.Add(new FoodStack(list.Count, item.Quantity));
                list.Add(item);
            }
        }
        return result;
    }

    public void Take(int squadId, int key, int units)
    {
        if (units <= 0 || !_stacks.TryGetValue(squadId, out var list) || key < 0 || key >= list.Count) return;
        if (world.Squads.Find(squadId) is not { Shop: { Building: not null } shop }) return;
        var item = list[key];
        if (units < item.Quantity) { item.Quantity -= units; return; }
        foreach (var id in shop.Containers)
            if (world.Fixtures.Find(id) is { Contents: { } box } && box.Remove(item)) return;
    }
}
