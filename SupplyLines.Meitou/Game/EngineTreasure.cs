// PZA's Supply Lines for Meitou: the stolen route's item in the live world, and the rich caravan's loot (0.13.0). Author: PZA.
// Licence: GPLv3 or later.
//
// The item is a MAP_ITEM record in PZASupplyLines.mod. No vendor list has it: Supply Lines puts one in each Shinobi Thieves shop while a
// route is for sale, and takes it back when it isn't. As with FoodShelves, a shelf is left alone while one of the player's characters
// stands near the trader (the trade window keeps its own copy of the goods).
using System.Numerics;
using Meitou.Data.Fcs;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using Meitou.Simulation.Population;
using Meitou.Simulation.Trading;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>Serial phases only.</summary>
public sealed class EngineTreasure(World world, PopulationData data, ItemCatalog catalog, Func<int, bool> playerNear)
{
    public const string MapRecord = "1-PZASupplyLines.mod";
    public const string ThievesFaction = "14491-rebirth.mod";
    const int MaxGoodsUnits = 12;

    readonly int _thieves = data.FactionIndex(ThievesFaction);

    /// <summary>False when the mod's data file isn't loaded: there is nothing to sell, so no run is planned.</summary>
    public bool HasMap { get; } = data.Db.Find(MapRecord) is { Type: FcsRecordType.MapItem };
    /// <summary>The thieves' shops seen by the last <see cref="Stock"/>, and how many of them hold the route.</summary>
    public (int Shops, int Holding) LastStock { get; private set; }

    /// <summary>Puts the route on the thieves' shelves, or takes it off them.</summary>
    public void Stock(bool onSale)
    {
        int shops = 0, holding = 0;
        if (HasMap && _thieves >= 0)
            foreach (var sq in world.Squads.All)
            {
                if (sq.Faction != _thieves || sq.Shop is not { Building: not null } shop) continue;
                shops++;
                bool has = Held(shop) is not null;
                if (has != onSale && !playerNear(sq.Id)) has = onSale ? Put(shop) : !TakeOff(shop);
                if (has) holding++;
            }
        LastStock = (shops, holding);
    }

    (Inventory Box, ItemInstance Item)? Held(Shop shop)
    {
        foreach (var id in shop.Containers)
            if (world.Fixtures.Find(id) is { Contents: { } box })
                foreach (var item in box.Items)
                    if (item.Record == MapRecord) return (box, item);
        return null;
    }

    bool Put(Shop shop)
    {
        foreach (var id in shop.Containers)
            if (world.Fixtures.Find(id) is { Contents: { } box } && data.Items.Create(MapRecord) is { } map && box.Add(map)) return true;
        return false;
    }

    bool TakeOff(Shop shop)
    {
        while (Held(shop) is { } h)
            if (!h.Box.Remove(h.Item)) return false;
        return true;
    }

    /// <summary>Uses up every copy the players' characters carry, bags included, bought or stolen; true when there was one.</summary>
    public bool TakeCarried()
    {
        if (!HasMap) return false;
        bool any = false;
        var table = world.Characters;
        foreach (var sq in world.Squads.All)
        {
            if (!PlayerFactions.IsHuman(world, sq.Faction)) continue;
            if (!sq.Leader.IsNone && table.TryResolveNext(sq.Leader, out int ls) && table.Next[ls].Alive
                && table.Cold(ls) is { Inventory: { } linv })
            {
                any |= TakeFrom(linv);
                foreach (var bag in linv.CarriedBags()) any |= TakeFrom(bag);
            }
            foreach (var id in sq.Members)
            {
                if (id == sq.Leader || !table.TryResolveNext(id, out int s) || !table.Next[s].Alive
                    || table.Cold(s) is not { Inventory: { } inv }) continue;
                any |= TakeFrom(inv);
                foreach (var bag in inv.CarriedBags()) any |= TakeFrom(bag);
            }
        }
        return any;
    }

    static bool TakeFrom(Inventory inv)
    {
        bool any = false;
        for (int i = inv.Items.Count - 1; i >= 0; i--)
            if (i < inv.Items.Count && inv.Items[i] is { Record: MapRecord } map && inv.Remove(map)) any = true;
        return any;
    }

    /// <summary>Puts the cats and some of the goods in the live squad's bags, the leader's first. Null while the squad has no characters yet;
    /// else the cats that found room.</summary>
    public int? Pack(int platoonId, double purse, Good good, double units)
    {
        if (world.Platoons.Find(platoonId) is not { SquadId: >= 0 } p || world.Squads.Find(p.SquadId) is not { } squad) return null;
        var bags = new List<Inventory>();
        void Open(int slot) { if (world.Characters.Cold(slot)?.Inventory is { } inv && !bags.Contains(inv)) bags.Add(inv); }
        if (world.Characters.TryResolveNext(squad.Leader, out int lead)) Open(lead);
        foreach (var m in squad.Members)
            if (world.Characters.TryResolveNext(m, out int slot)) Open(slot);
        if (bags.Count == 0) return null;

        int left = (int)Math.Clamp(purse, 0, 1_000_000), cats = 0;
        foreach (var (record, value) in Money())
            for (int count = left / value; count > 0;)
            {
                int n = Math.Min(count, StackOf(record));
                if (data.Items.Create(record, n) is not { } stack || !bags.Exists(b => b.Add(stack))) break;
                count -= n;
                left -= n * value;
                cats += n * value;
            }
        if (GoodsItem(good) is { } goods)
            for (int i = (int)Math.Clamp(units, 0, MaxGoodsUnits); i > 0; i--)
                if (data.Items.Create(goods) is not { } item || !bags.Exists(b => b.Add(item))) break;
        return cats;
    }

    /// <summary>The game's money items (ITEM records of item function 14), dearest first.</summary>
    List<(string Record, int Value)> Money() =>
        [.. data.Db.OfType(FcsRecordType.Item).Where(r => r.GetInt("item function", 0) == 14).Select(r => (r.StringId, Value: r.GetInt("value", 0)))
            .Where(m => m.Value > 0).OrderByDescending(m => m.Value).ThenBy(m => m.StringId, StringComparer.Ordinal)];

    int StackOf(string record) => Math.Max(1, data.Db.Find(record)?.GetInt("stackable", 1) ?? 1);

    /// <summary>The dearest plain item of a good (weapons and armour need a maker, so arms fall back to iron).</summary>
    string? GoodsItem(Good good)
    {
        string? best = null;
        int most = 0;
        foreach (var (id, g) in catalog.Items)
        {
            if (g != good || data.Db.Find(id) is not { Type: FcsRecordType.Item } r) continue;
            int v = r.GetInt("value", 0);
            if (v > most || (v == most && best != null && string.CompareOrdinal(id, best) < 0)) { best = id; most = v; }
        }
        return best ?? (good == Good.Arms ? GoodsItem(Good.Iron) : null);
    }

    /// <summary>For the headless check: puts a copy in the first player character's bag.</summary>
    public bool GiveCopy()
    {
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
            if (table.Next[s].Alive && table.Cold(s) is { IsPlayer: true, Inventory: { } inv } && data.Items.Create(MapRecord) is { } map) return inv.Add(map);
        return false;
    }
}
