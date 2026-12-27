// PZA's Supply Lines: the fuzz harness. Author: PZA. Licence: GPLv3 or later. Never shipped; it never starts the game.
//   supply.step      random worlds stepped by random hours (also 0, negative, NaN, huge) with sieges, takings, trades, raised men and nasty
//                    amounts between steps: stock finite, at least 0, never over its cap; hunger never negative; the ledger balances; no banned
//                    line eaten; arms only from iron
//   supply.price     the curves on random and nasty ratios: inside [Min, Max], 1 at r = 1, never rising with r
//   supply.seed      a new world prices every place and good at exactly 1 (day one is vanilla)
//   supply.save      good sections round-trip to the same state; damaged ones throw only InvalidDataException and change nothing
//   supply.sort      random item/machine/culture graphs (including cycles and nasty floats): every edible food sorted, arms/contraband/iron/materials
//                    classified, culture NoEat obeys claim C6 (all edible foods in line forbidden)
//   supply.places    random PlaceSpecs + PlaceWatch switches: town:<id> keys, no unowned lairs, people clamped, day-one r=1, switches keep stock and log
//   supply.savehook  SupplySave Capture/TryLoad on valid, mutated, truncated, and overflow saves: never throws, logs 1 line and reseeds on refusal
using PZA.MeitouUi.Fuzz;
using PZA.SupplyLines;
using PZA.SupplyLines.Meitou.Game;
using PZA.SupplyLines.Testing;

static class Program
{
    static int Main(string[] a) => PzaFuzz.Run("PZA's Supply Lines", a,
    [
        new("supply.step", 300, Step, fz =>
        {
            foreach (var rule in new[] { "made", "eaten", "hungry", "spilled", "smithed", "consumed", "refused", "floored", "raided_to_floor", "raise_refused_at_floor", "forage_hungry", "stolen", "work_lost" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired in {fz.Case} cases (a rule that never fires is a failed test)");
        }),
        new("supply.price", 20000, Price),
        new("supply.seed", 500, Seed),
        new("supply.save", 2000, Save),
        new("supply.sort", 1000, Sort, fz =>
        {
            foreach (var rule in new[] { "edible", "arms", "contraband", "materials", "iron", "banned_line" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired in {fz.Case} cases");
        }),
        new("supply.places", 1000, Places, fz =>
        {
            foreach (var rule in new[] { "built", "skipped_lair", "switched", "same_holder", "region_fed", "region_town" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired in {fz.Case} cases");
        }),
        new("supply.savehook", 1500, SaveHook, fz =>
        {
            foreach (var rule in new[] { "loaded", "refused", "overflow" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired in {fz.Case} cases");
        }),
        new("supply.caravan", 600, CaravanFuzz, fz =>
        {
            foreach (var rule in new[] { "dispatched", "arrived", "raided" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired in {fz.Case} cases");
        }),
        new("supply.trade", 2000, TradeFuzz, fz =>
        {
            foreach (var rule in new[] { "priced", "other_untouched", "bought", "sold", "buyback_ignored" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired in {fz.Case} cases");
        }),
        new("supply.treasure", 400, TreasureFuzz, fz =>
        {
            foreach (var rule in new[] { "planned", "departed", "arrived", "lost", "called_off", "revealed", "reloaded", "refused" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired in {fz.Case} cases");
        }),
        new("supply.squads", 800, SquadsFuzz, fz =>
        {
            foreach (var rule in new[] { "handed_over", "lost_squad", "arrived_squad", "given_back" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired in {fz.Case} cases");
        }),
        new("supply.smuggle", 600, SmuggleFuzz, fz =>
        {
            foreach (var rule in new[] { "smuggler", "seized", "delivered", "lawless_safe" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired in {fz.Case} cases");
        }),
        new("supply.shock", 600, ShockFuzz, fz =>
        {
            foreach (var rule in new[] { "siege_began", "siege_lifted", "town_raided", "lair_cleared", "loot_sent", "loot_home", "loot_lost", "loot_reloaded" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired in {fz.Case} cases");
        }),
        new("supply.money", 600, MoneyFuzz, fz =>
        {
            foreach (var rule in new[] { "buy_in", "sell_out", "base_joined", "spilled_money" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired in {fz.Case} cases");
        }),
        new("supply.rebuild", 600, RebuildFuzz, fz =>
        {
            foreach (var rule in new[] { "repaired", "upgraded", "blocked_siege", "blocked_short" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired in {fz.Case} cases");
        }),
        new("supply.purse", 600, PurseFuzz, fz =>
        {
            foreach (var rule in new[] { "shop_scaled", "wage_scaled", "player_safe", "midday_kept" })
                fz.Expect(fz.Counted(rule) > 0, $"rule '{rule}' never fired in {fz.Case} cases");
        }),
    ]);

    static readonly double[] OddHours = [0, -1, double.NaN, double.PositiveInfinity, 1e-300, 1e6];

    static void Step(PzaFuzz fz)
    {
        var w = RandomWorld.Make(fz.NextU64(), fz.Int(1, 40));
        var r = new Rand(fz.NextU64());
        var bans = w.Nodes.ToDictionary(n => n.Id, n => n.Culture);
        for (int k = fz.Int(24, 24 * 40); k > 0; k--)
        {
            RandomWorld.Shake(r, w);
            if (fz.Chance(0.02))                                       // nasty calls from other mods
            {
                var n = fz.Pick(w.Nodes);
                string key = fz.Chance(0.2) ? fz.Word() : fz.Chance(0.3) ? "food" : Goods.Key(fz.Pick(Goods.All));
                double amount = fz.Double();
                double floorN = w.FoodFloor(n), foodN = w.AllowedFood(n);
                fz.Count(w.TryConsume(fz.Chance(0.1) ? fz.Word() : n.Id, key, amount) ? "consumed" : "refused");
                // 0.9.1: raising men never digs into the floor
                if (!fz.Expect(w.AllowedFood(n) >= Math.Min(foodN, floorN) - 1e-9, $"{n.Id}: a consume took food {foodN} -> {w.AllowedFood(n)} under the floor {floorN}")) return;
                w.AddStock(n.Id, key, fz.Double());
                w.RemoveStock(n.Id, key, fz.Double());
            }
            if (fz.Chance(0.05))                                       // Dustlife raising men: asking for just more than sits above the floor
            {
                var n = fz.Pick(w.Nodes);
                double floorN = w.FoodFloor(n), foodN = w.AllowedFood(n);
                if (floorN > 0 && foodN > floorN)
                {
                    bool took = w.TryConsume(n.Id, "food", foodN - floorN + fz.Range(1e-6, floorN));
                    if (!fz.Expect(!took && w.AllowedFood(n) >= floorN - 1e-9, $"{n.Id}: raising took food {foodN} -> {w.AllowedFood(n)} under the floor {floorN}")) return;
                    fz.Count("raise_refused_at_floor");
                }
            }
            if (fz.Chance(0.04))                                       // 0.10.1: TWR's town impacts (a theft, townsfolk downed / killed)
            {
                var n = fz.Pick(w.Nodes);
                var g = fz.Pick(Goods.All.ToArray());
                double amt = fz.Chance(0.1) ? fz.Double() : fz.Range(0, 50);
                double had = n.Stock[(int)g];
                double took = w.ApplyTheft(fz.Chance(0.05) ? fz.Word() : n.Id, g, amt);
                if (!fz.Expect(took >= 0 && took <= had + 1e-9 && double.IsFinite(took), $"{n.Id}: theft of {amt} {Goods.Key(g)} took {took} of {had}")) return;
                if (took > 0) fz.Count("stolen");
                double lostWork = w.ApplyWorkLost(n.Id, fz.Chance(0.1) ? fz.Int(-5, 100_000) : fz.Int(0, 20), fz.Chance(0.1) ? fz.Double() : fz.Range(0, 5), fz.Chance(0.5));
                if (!fz.Expect(lostWork >= 0 && double.IsFinite(lostWork), $"{n.Id}: work lost {lostWork}")) return;
                if (lostWork > 0) fz.Count("work_lost");
            }
            if (fz.Chance(0.03))                                       // a raid: it leaves the floor (0.9.1)
            {
                var n = fz.Pick(w.Nodes);
                double floorN = w.FoodFloor(n), foodN = w.AllowedFood(n);
                w.ApplyRaidShock(n.Id, null, fz.Chance(0.1) ? fz.Double() : fz.Range(0, 1));
                if (!fz.Expect(w.AllowedFood(n) >= Math.Min(foodN, floorN) - 1e-9, $"{n.Id}: a raid took food {foodN} -> {w.AllowedFood(n)} under the floor {floorN}")) return;
                if (floorN > 0 && foodN > floorN && w.AllowedFood(n) <= floorN + 1e-9) fz.Count("raided_to_floor");
            }
            var before = w.Nodes.Select(n => (n.Stock.ToArray(), n.Culture, w.Total(Good.Iron))).ToList();
            double made = w.Made.Sum(), used = w.Used.Sum(), lost = w.Lost.Sum(), hunger = w.Nodes.Sum(n => n.Hunger);
            double arms0 = w.Made[(int)Good.Arms], iron0 = w.Used[(int)Good.Iron];
            long tops = w.FloorTopUps;
            double forage0 = w.FloorFood;
            double hours = fz.Chance(0.02) ? fz.Pick(OddHours) : fz.Pick(new[] { 1.0, 1, 1, 0.25, 6, 24 });
            w.Step(hours);
            if (w.FloorTopUps > tops) fz.Count("floored");
            if (hours > 0 && double.IsFinite(hours))                   // 0.9.1: after a step, every inhabited place holds at least its floor
                foreach (var n in w.Nodes)
                    if (w.FoodFloor(n) is var fl && fl > 0 && !fz.Expect(w.AllowedFood(n) >= fl - 1e-9, $"{n.Id}: food {w.AllowedFood(n)} under the floor {fl} after a step")) return;
            if (w.Made.Sum() > made) fz.Count("made");
            if (w.Used.Sum() > used) fz.Count("eaten");
            if (w.Lost.Sum() > lost) fz.Count("spilled");
            if (w.Nodes.Sum(n => n.Hunger) > hunger) fz.Count("hungry");
            double foraged = w.FloorFood - forage0;                    // 0.10: foraged food is short rations: the rest shows as hunger
            if (foraged > 1e-9)
            {
                double fed = Math.Clamp(w.Cfg.ForageFed, 0, 1);
                if (!fz.Expect(w.Nodes.Sum(n => n.Hunger) - hunger >= (1 - fed) * foraged - 1e-6, $"foraged {foraged} but hunger rose only {w.Nodes.Sum(n => n.Hunger) - hunger}")) return;
                fz.Count("forage_hungry");
            }
            double arms = w.Made[(int)Good.Arms] - arms0, iron = w.Used[(int)Good.Iron] - iron0;
            if (arms > 0) fz.Count("smithed");
            if (!fz.Expect(arms <= 2 * iron + 1e-9, $"{arms} arms from {iron} iron")) return;

            for (int i = 0; i < w.Nodes.Count; i++)
            {
                var n = w.Nodes[i];
                if (!fz.Expect(n.Hunger >= 0 && double.IsFinite(n.Hunger), $"{n.Id} hunger {n.Hunger}")) return;
                foreach (var g in Goods.All)
                {
                    double s = n.Stock[(int)g];
                    if (!fz.Expect(double.IsFinite(s) && s >= 0 && s <= w.Cap(n, g) + 1e-9, $"{n.Id} {Goods.Key(g)} = {s} (cap {w.Cap(n, g)})")) return;
                }
                var (st, culture, _) = before[i];
                foreach (var l in Goods.Food)                          // a banned line never goes down by eating (only by spill, a sale or a taking)
                    if (!culture.Eats(l) && ReferenceEquals(culture, n.Culture) && n.Stock[(int)l] < st[(int)l] && n.Stock[(int)l] < w.Cap(n, l) - 1e-9)
                        if (!fz.Expect(false, $"{n.Id} ate banned {Goods.Key(l)}")) return;
            }
            foreach (var g in Goods.All)
                if (!fz.Expect(w.LedgerError(g) <= SupplyWorld.LedgerTolerance, $"ledger {Goods.Key(g)} off by {w.LedgerError(g)}")) return;
        }
    }

    static void Price(PzaFuzz fz)
    {
        var cfg = new SupplyConfig();
        var c = fz.Chance(0.5) ? cfg.Ordinary : cfg.Contraband;
        double a = fz.Chance(0.3) ? fz.Pick(PzaFuzz.NastyDoubles) : fz.Range(0, 5), b = fz.Chance(0.3) ? fz.Double() : fz.Range(0, 5);
        double ma = c.M(a), mb = c.M(b);
        fz.Expect(ma >= c.Min && ma <= c.Max, $"M({a}) = {ma} outside [{c.Min}, {c.Max}]");
        fz.Expect(c.M(1) == 1, $"M(1) = {c.M(1)}");
        if (a >= 0 && b >= 0 && a < b) fz.Expect(mb <= ma, $"M rose: M({a}) = {ma}, M({b}) = {mb}");
    }

    static void Seed(PzaFuzz fz)
    {
        var w = RandomWorld.Make(fz.NextU64(), fz.Int(1, 40));
        foreach (var n in w.Nodes)
            foreach (var g in Goods.All)
                if (!fz.Expect(w.PriceMultiplier(n, g) == 1.0, $"day one: {n.Id} {Goods.Key(g)} at {w.PriceMultiplier(n, g)}")) return;
    }

    static void Save(PzaFuzz fz)
    {
        ulong seed = fz.NextU64();
        int count = fz.Int(1, 20);
        var w = RandomWorld.Make(seed, count);
        var r = new Rand(seed);
        for (int h = fz.Int(0, 200); h > 0; h--) { RandomWorld.Shake(r, w); w.Step(1); }
        using var ms = new MemoryStream();
        w.Write(ms);
        byte[] valid = ms.ToArray();
        byte[] bytes = fz.Below(3) switch { 0 => valid, 1 => fz.Mutate(valid), _ => valid[..fz.Int(0, valid.Length)] };
        var target = RandomWorld.Make(seed, count);
        for (int i = 0; i < count; i++) { target.Nodes[i].Holder = w.Nodes[i].Holder; target.Nodes[i].Culture = w.Nodes[i].Culture; }
        ulong before = target.StateHash();
        try
        {
            target.Read(new MemoryStream(bytes));
            if (ReferenceEquals(bytes, valid)) fz.Expect(target.StateHash() == w.StateHash(), "a good section didn't round-trip");
            foreach (var g in Goods.All) fz.Expect(target.LedgerError(g) <= 1e-6, $"a read section's ledger is off for {Goods.Key(g)}");
        }
        catch (InvalidDataException)
        {
            fz.Expect(target.StateHash() == before, "a refused section changed the world");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            fz.Expect(false, $"Read threw {e.GetType().Name}: {e.Message}");
        }
    }

    static void Sort(PzaFuzz fz)
    {
        int nItems = fz.Int(6, 30);
        var items = new List<ItemSpec>(nItems);
        var ids = Enumerable.Range(0, nItems).Select(i => $"it:{i}").ToArray();
        for (int i = 0; i < nItems; i++)
        {
            int rt = fz.Pick(new[] { ItemCatalog.RecordTypeItem, ItemCatalog.RecordTypeItem, ItemCatalog.RecordTypeItem, ItemCatalog.RecordTypeWeapon, ItemCatalog.RecordTypeArmour, ItemCatalog.RecordTypeCrossbow });
            int rawFn = rt == ItemCatalog.RecordTypeItem ? fz.Pick(new[] { 0, 0, 3, 3, 8, 15, 16 }) : 0;
            float ch = rawFn is 3 or 15 ? fz.Pick(new[] { 1f, 20f, 50f }) : 1f;
            int effFn = rt == ItemCatalog.RecordTypeItem ? (rawFn == 3 && ch <= 1f ? 0 : rawFn) : (rt == ItemCatalog.RecordTypeWeapon ? 5 : rt == ItemCatalog.RecordTypeArmour ? 6 : 0);
            int nIng = rt == ItemCatalog.RecordTypeItem ? fz.Int(0, 3) : 0;
            var ings = new string[nIng];
            for (int k = 0; k < nIng; k++) ings[k] = fz.Chance(0.1) ? ids[i] : fz.Pick(ids); // includes self-loops and cycles
            items.Add(new ItemSpec(ids[i], $"Item {i}", rt, rawFn, effFn, ch, ings));
        }

        int nMachines = fz.Int(2, 12);
        var machines = new List<MachineSpec>(nMachines);
        for (int i = 0; i < nMachines; i++)
        {
            int fn = fz.Pick(new[] { 1, 4, 27 });
            int res = fn == 1 ? fz.Pick(new[] { 1, 2, 5, 6 }) : 0;
            bool farm = fn == 1 && res == 6;
            string outId = fz.Pick(ids);
            var ins = fn == 4 ? new[] { fz.Pick(ids) } : Array.Empty<string>();
            machines.Add(new MachineSpec(fn, res, farm, outId, ins));
        }

        int nCultures = fz.Int(1, 6);
        var cultures = new List<CultureSpec>(nCultures);
        for (int c = 0; c < nCultures; c++)
        {
            var ill = new HashSet<string>(StringComparer.Ordinal);
            var forb = new HashSet<string>(StringComparer.Ordinal);
            var pr = new Dictionary<string, float>(StringComparer.Ordinal);
            foreach (var id in ids)
            {
                if (fz.Chance(0.15)) ill.Add(id);
                if (fz.Chance(0.45)) forb.Add(id);
                if (fz.Chance(0.2)) pr[id] = fz.Chance(0.1) ? float.NaN : (float)fz.Range(0.5, 12.0);
            }
            cultures.Add(new CultureSpec($"c:{c}", $"Culture {c}", ill, forb, pr));
        }

        var cat = ItemCatalog.Build(items, machines, cultures);

        foreach (var it in items)
        {
            var g = cat.Classify(it.Id);
            if (it.RecordType == ItemCatalog.RecordTypeItem && it.EffectiveFunction == ItemCatalog.ItemFunctionFood)
            {
                fz.Count("edible");
                if (!fz.Expect(g.HasValue && Goods.IsFood(g.Value), $"edible item {it.Id} unsorted (got {g})")) return;
            }
            if (it.RecordType is ItemCatalog.RecordTypeWeapon or ItemCatalog.RecordTypeArmour or ItemCatalog.RecordTypeCrossbow
                || (it.RecordType == ItemCatalog.RecordTypeItem && it.RawFunction == ItemCatalog.ItemFunctionAmmo))
            {
                fz.Count("arms");
                if (!fz.Expect(g == Good.Arms, $"arms item {it.Id} classified as {g}")) return;
            }
            if (g == Good.Contraband) fz.Count("contraband");
            if (g == Good.Materials) fz.Count("materials");
            if (g == Good.Iron) fz.Count("iron");
        }

        // Claim C6: culture bans a food line iff the line has >= 1 edible food item and ALL of them are in Forbidden
        foreach (var c in cultures)
        {
            var built = cat.Cultures[c.Id];
            foreach (var line in Goods.Food)
            {
                var lineFoods = items
                    .Where(it => it.RecordType == ItemCatalog.RecordTypeItem && it.EffectiveFunction == ItemCatalog.ItemFunctionFood && cat.Classify(it.Id) == line)
                    .Select(it => it.Id)
                    .ToList();
                bool expectedBan = lineFoods.Count > 0 && lineFoods.All(c.Forbidden.Contains);
                if (expectedBan) fz.Count("banned_line");
                if (!fz.Expect(built.NoEat.Contains(line) == expectedBan, $"culture {c.Id} line {line}: NoEat={built.NoEat.Contains(line)} expected={expectedBan}")) return;
            }
        }
    }

    static void Places(PzaFuzz fz)
    {
        int n = fz.Int(2, 25);
        var specs = new List<PlaceSpec>(n);
        string?[] factions = [null, SupplyLore.HolyNation, SupplyLore.UnitedCities, SupplyLore.Shek, SupplyLore.SlaveTraders, "fauna:beak"];
        for (int i = 0; i < n; i++)
        {
            string id = fz.Chance(0.08) ? "" : fz.Chance(0.1) ? "dup" : $"p{i}";
            int tt = fz.Int(0, 10);
            string? holder = fz.Pick(factions);
            bool isFauna = holder == "fauna:beak";
            var culture = fz.Pick(RandomWorld.Cultures);
            int res = fz.Chance(0.15) ? fz.Int(-50, 50_000) : fz.Int(0, 200);
            int sol = fz.Chance(0.15) ? fz.Int(-50, 50_000) : fz.Int(0, 100);
            var farmFood = Goods.Food.Where(_ => fz.Chance(0.25)).ToHashSet();
            var shopFood = Goods.Food.Where(_ => fz.Chance(0.35)).ToHashSet();
            double x = fz.Chance(0.05) ? fz.Pick(PzaFuzz.NastyDoubles) : fz.Range(0, 300_000), z = fz.Range(0, 300_000);
            specs.Add(new PlaceSpec(id, $"Place {i}", tt, holder, isFauna, culture, res, sol, farmFood, shopFood, fz.Chance(0.2), fz.Chance(0.2), fz.Chance(0.4), fz.Chance(0.15), x, z));
            if (id.Length > 0 && holder == null && tt is 0 or 8 or 10) fz.Count("skipped_lair");
        }

        var nodes = PlaceBuilder.BuildNodes(specs);
        var w = new SupplyWorld(nodes);
        // 0.10 regions: a faction's farms never grow more for others than its other towns' share times the surplus, and a town with a farm of
        // its faction in reach whose line it eats restocks no more than its local share itself
        var cfg0 = w.Cfg;
        double reach2 = cfg0.MaxRouteCost * cfg0.MaxRouteCost;
        foreach (var g in w.Nodes.Where(n => !n.Holder.Fauna && n.Kind != PlaceKind.Lair && !string.IsNullOrEmpty(n.Holder.Faction)).GroupBy(n => n.Holder.Faction))
        {
            var e = g.Where(n => w.FoodNeed(n) > 0).ToList();
            double feeds = e.Sum(n => n.Feeds), others = e.Where(n => n.Feeds <= 0).Sum(n => w.FoodNeed(n) * (Goods.Food.Any(l => n.Make[(int)l] > 0) ? 1 - cfg0.RegionLocalShare : 1));   // 0.15.2: all of it for a place that makes nothing
            if (feeds > 0) fz.Count("region_fed");
            if (!fz.Expect(feeds <= cfg0.RegionSurplus * others + 1e-6, $"faction {g.Key} feeds {feeds} for others short of {others}")) return;
            foreach (var t in e)
            {
                double make = Goods.Food.Sum(l => t.Make[(int)l]);
                if (!fz.Expect(t.Feeds <= 0 || make >= t.Feeds - 1e-9, $"{t.Id} feeds {t.Feeds} but makes {make}")) return;
                var farm = e.FirstOrDefault(f => !ReferenceEquals(f, t) && f.Feeds > 0 && Goods.Food.Any(l => f.Make[(int)l] > 0 && t.Culture.Eats(l))
                    && (f.X - t.X) * (f.X - t.X) + (f.Z - t.Z) * (f.Z - t.Z) <= reach2);
                bool source = t.Feeds > 0;
                if (farm != null && !source && make < w.FoodNeed(t) * 1.0001)
                {
                    fz.Count("region_town");
                    if (!fz.Expect(make <= cfg0.RegionLocalShare * w.FoodNeed(t) + 1e-9, $"{t.Id} restocks {make} of its need {w.FoodNeed(t)} with a farm in reach")) return;
                }
            }
        }
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in w.Nodes)
        {
            fz.Count("built");
            if (!fz.Expect(node.Id.StartsWith("town:", StringComparison.Ordinal), $"bad key {node.Id}")) return;
            if (!fz.Expect(ids.Add(node.Id), $"duplicate key {node.Id}")) return;
            if (!fz.Expect(!(node.Kind == PlaceKind.Lair && string.IsNullOrEmpty(node.Holder.Faction)), $"unowned lair {node.Id}")) return;
            if (!fz.Expect(node.Residents >= 0 && node.Residents <= PlaceBuilder.MaxPeoplePerPlace, $"residents {node.Residents}")) return;
            if (!fz.Expect(node.Soldiers >= 0 && node.Soldiers <= PlaceBuilder.MaxPeoplePerPlace, $"soldiers {node.Soldiers}")) return;
            foreach (var g in Goods.All)
            {
                if (!fz.Expect(double.IsFinite(node.Make[(int)g]) && node.Make[(int)g] >= 0, $"bad make {node.Make[(int)g]}")) return;
                if (!fz.Expect(w.PriceMultiplier(node, g) == 1.0, $"day one price {w.PriceMultiplier(node, g)}")) return;
            }
        }

        // Exercise PlaceWatch world-state switches
        if (w.Nodes.Count > 0)
        {
            var watch = new PlaceWatch();
            watch.Prime(w.Nodes.Select(nd => (nd.Id, new PlaceState("", string.IsNullOrEmpty(nd.Holder.Faction) ? null : nd.Holder.Faction))));
            var target = fz.Pick(w.Nodes);
            var stockBefore = target.Stock.ToArray();
            bool sameHolder = fz.Chance(0.35);
            string? nextHolder = sameHolder
                ? (string.IsNullOrEmpty(target.Holder.Faction) ? null : target.Holder.Faction)
                : fz.Pick(new[] { SupplyLore.HolyNation, SupplyLore.Shek, SupplyLore.UnitedCities });
            var nextCulture = fz.Pick(RandomWorld.Cultures);
            var logs = new List<string>();
            bool changed = watch.CheckOne(w, target.Id, new PlaceState("v2", nextHolder), SupplyLore.ProfileOf(nextHolder, false), nextCulture, target.Id, logs.Add);
            if (!fz.Expect(changed, "expected switch to fire")) return;
            fz.Count(sameHolder ? "same_holder" : "switched");
            if (!fz.Expect(logs.Count == 1, $"expected 1 log line on switch, got {logs.Count}")) return;
            for (int g = 0; g < Goods.Count; g++)
                if (!fz.Expect(target.Stock[g] == stockBefore[g], $"switch changed stock[{g}]")) return;
            if (!fz.Expect(ReferenceEquals(target.Culture, nextCulture), "culture did not update on switch")) return;
        }
    }

    static void SaveHook(PzaFuzz fz)
    {
        ulong seed = fz.NextU64();
        int count = fz.Int(1, 15);
        var w = RandomWorld.Make(seed, count);
        for (int h = fz.Int(1, 72); h > 0; h--) w.Step(1);
        using var ms = new MemoryStream();
        SupplySave.Write(w, ms);
        byte[] valid = ms.ToArray();

        int mode = fz.Below(4); // 0 valid, 1 mutated, 2 truncated, 3 overflow
        byte[]? bytes = mode switch
        {
            0 => SupplySave.Capture(new MemoryStream(valid)),
            1 => fz.Mutate(valid),
            2 => valid[..fz.Int(0, valid.Length)],
            _ => null,
        };
        bool overflow = mode == 3;

        var target = RandomWorld.Make(seed, count);
        for (int h = 0; h < 24; h++) target.Step(1);
        var logs = new List<string>();
        bool loaded = SupplySave.TryLoad(target, bytes, overflow, logs.Add);

        if (mode == 0)
        {
            fz.Count("loaded");
            if (!fz.Expect(loaded && logs.Count == 0 && target.StateHash() == w.StateHash(), "valid savehook failed")) return;
        }
        else if (overflow)
        {
            fz.Count("overflow");
            if (!fz.Expect(!loaded && logs.Count == 1, "overflow must refuse and log 1 line")) return;
            foreach (var n in target.Nodes)
                foreach (var g in Goods.All)
                    if (!fz.Expect(target.PriceMultiplier(n, g) == 1.0, "overflow did not reseed")) return;
        }
        else if (!loaded)
        {
            fz.Count("refused");
            if (!fz.Expect(logs.Count == 1, $"refused save logged {logs.Count} lines")) return;
            foreach (var n in target.Nodes)
                foreach (var g in Goods.All)
                    if (!fz.Expect(target.PriceMultiplier(n, g) == 1.0, "refused save did not reseed")) return;
        }
        foreach (var g in Goods.All)
            if (!fz.Expect(target.LedgerError(g) <= 1e-6, $"ledger off after savehook for {Goods.Key(g)}")) return;
    }

    static void CaravanFuzz(PzaFuzz fz)
    {
        ulong seed = fz.NextU64();
        int count = fz.Int(3, 12);
        var w = RandomWorld.Make(seed, count);
        w.RngSeed = seed ^ 0xCAFEUL;
        w.Cfg.MaxCaravans = fz.Int(2, 12);
        var roads = new RoadGraph();
        for (int i = 0; i < count; i++)
        {
            w.Nodes[i].X = i * 4000;
            w.Nodes[i].Z = (i % 3) * 3000;
            roads.Add(w.Nodes[i].Id, w.Nodes[(i + 1) % count].Id, fz.Range(3000, 12000), fz.Range(0.05, 0.35));
        }
        w.Roads = roads;
        w.IsHostile = (a, b) => a != b && a == "Holy Nation" && b == "Shek Kingdom";

        long lastSeq = 0;
        for (int h = fz.Int(24, 24 * 12); h > 0; h--)
        {
            w.Step(1);
            if (!fz.Expect(w.Caravans.Count <= w.Cfg.MaxCaravans, $"caravans {w.Caravans.Count} over cap {w.Cfg.MaxCaravans}")) return;
            foreach (var c in w.Caravans)
            {
                fz.Count("dispatched");
                if (!fz.Expect(c.Amount > 0 && double.IsFinite(c.Amount), $"bad cargo {c.Amount}")) return;
                if (!fz.Expect(c.Good is not (Good.Contraband or Good.Labour), $"illegal good {c.Good}")) return;
                if (Goods.IsFood(c.Good) && !c.Returning && w.Find(c.To) is { } dst)
                    if (!fz.Expect(dst.Culture.Eats(c.Good), $"caravan carried banned {c.Good} to {dst.Id}")) return;
            }
            foreach (var e in w.Events)
            {
                if (e.Seq <= lastSeq) continue;
                lastSeq = e.Seq;
                if (e.Key == "caravan_arrived") fz.Count("arrived");
                else if (e.Key == "caravan_raided") fz.Count("raided");
            }
            foreach (var g in Goods.All)
                if (!fz.Expect(w.LedgerError(g) <= SupplyWorld.LedgerTolerance, $"ledger off for {Goods.Key(g)}")) return;
        }
    }

    static readonly ItemCatalog TradeCatalog = ItemCatalog.Build(
        [
            new("bread", "Bread", ItemCatalog.RecordTypeItem, ItemCatalog.ItemFunctionFood, ItemCatalog.ItemFunctionFood, 60, ["wheat"]),
            new("wheat", "Wheatstraw", ItemCatalog.RecordTypeItem, 0, 0, 1, []),
            new("hashish", "Hashish", ItemCatalog.RecordTypeItem, ItemCatalog.ItemFunctionDrug, ItemCatalog.ItemFunctionDrug, 1, []),
            new("katana", "Katana", ItemCatalog.RecordTypeWeapon, 5, 5, 1, []),
            new("medkit", "Medkit", ItemCatalog.RecordTypeItem, 1, 1, 100, []),
        ],
        [new(1, 6, true, "wheat", [])],
        [new("empire", "empire", new HashSet<string> { "hashish" }, new HashSet<string>(), new Dictionary<string, float> { ["hashish"] = 12f })]);

    static readonly string[] TradeItems = ["bread", "hashish", "katana", "medkit", "unknown"];

    static void TradeFuzz(PzaFuzz fz)
    {
        var w = RandomWorld.Make(fz.NextU64(), fz.Int(1, 6));
        for (int h = fz.Int(0, 48); h > 0; h--) w.Step(1);
        var n = fz.Pick(w.Nodes);
        string item = fz.Pick(TradeItems);
        long vanilla = fz.Chance(0.15) ? fz.Pick(new[] { -10L, 0L, 1L, 2L, 100_000_000L }) : fz.Int(1, 5000);
        long adjusted = SupplyTrade.ApplyPrice(w, TradeCatalog, n.Id, item, vanilla);

        if (!fz.Expect(adjusted >= 0, $"negative price {adjusted} for vanilla {vanilla}")) return;
        if (vanilla > 0)
        {
            if (!fz.Expect(adjusted >= 1, $"positive vanilla {vanilla} dropped to {adjusted}")) return;
            var g = TradeCatalog.Classify(item);
            if (g == null)
            {
                fz.Count("other_untouched");
                if (!fz.Expect(adjusted == vanilla, $"Other item {item} changed from {vanilla} to {adjusted}")) return;
            }
            else
            {
                fz.Count("priced");
                var curve = g == Good.Contraband ? w.Cfg.Contraband : w.Cfg.Ordinary;
                long lo = Math.Max(1L, (long)Math.Floor(vanilla * curve.Min));
                long hi = Math.Max(1L, (long)Math.Ceiling(vanilla * curve.Max));
                if (!fz.Expect(adjusted >= lo && adjusted <= hi, $"price {adjusted} outside [{lo}, {hi}] for {item}")) return;
            }
        }

        // Trade feedback
        bool sell = fz.Chance(0.5);
        bool buyback = fz.Chance(0.25);
        int units = fz.Chance(0.1) ? fz.Int(-5, 0) : fz.Int(1, 40);
        ulong before = w.StateHash();
        double moved = SupplyTrade.ApplyTrade(w, TradeCatalog, n.Id, item, units, sell, buyback);
        if (buyback)
        {
            fz.Count("buyback_ignored");
            if (!fz.Expect(moved == 0 && w.StateHash() == before, "buyback mutated state")) return;
        }
        else if (moved > 0)
        {
            fz.Count(sell ? "sold" : "bought");
        }
        foreach (var gg in Goods.All)
            if (!fz.Expect(w.LedgerError(gg) <= SupplyWorld.LedgerTolerance, $"ledger off after trade for {Goods.Key(gg)}")) return;
    }

    sealed class FuzzCaravanHost : ICaravanHost
    {
        public bool CanGiveBack => true;
        int _next = 1;
        public readonly Dictionary<int, (string Tag, System.Numerics.Vector2 Pos, bool Dead, int Size)> Live = [];
        public int Spawn(string factionId, string templateId, string homeNodeId, System.Numerics.Vector2 at, System.Numerics.Vector2 goal, string tag)
        {
            int id = _next++;
            LastSpawnAt = at;
            Live[id] = (tag, at, false, 5);
            return id;
        }
        public System.Numerics.Vector2 LastSpawnAt;
        public void Send(int platoonId, System.Numerics.Vector2 goal) { }
        public (bool Dead, int Size, System.Numerics.Vector2 Pos)? Look(int platoonId) =>
            Live.TryGetValue(platoonId, out var s) ? (s.Dead, s.Size, s.Pos) : null;
        public IEnumerable<(int PlatoonId, string Tag)> Tagged() => Live.Select(kv => (kv.Key, kv.Value.Tag));
        public bool GiveBack(int platoonId) => Live.Remove(platoonId);
        public bool InSight;
        public bool Loaded(int platoonId) => InSight;
    }

    static void SquadsFuzz(PzaFuzz fz)
    {
        var hn = SupplyLore.ProfileOf(SupplyLore.HolyNation, false);
        var farm = new Node("town:farm", PlaceKind.Resource, hn, ItemCatalog.DefaultCulture) { Residents = 5, X = 0, Z = 0 };
        farm.Make[(int)Good.Grain] = 25.0;
        var city = new Node("town:city", PlaceKind.Base, hn, ItemCatalog.DefaultCulture) { Residents = 90, X = 12000, Z = 0 };
        var w = new SupplyWorld([farm, city]);
        var roads = new RoadGraph();
        roads.Add("town:farm", "town:city", 12000, baseHazard: 0);
        w.Roads = roads;

        var host = new FuzzCaravanHost();
        var squads = new CaravanSquads();
        for (int h = 0; h < 24 * 8; h++)
        {
            host.InSight = fz.Chance(0.4);
            w.Step(1);
            if (w.Caravans.Count == 0) continue;
            var c0 = w.Caravans[0];
            var (cx, cz) = w.CaravanPosition(c0);
            float offset = fz.Pick(new[] { 500f, 4000f, 11000f });
            var player = new System.Numerics.Vector2((float)cx + offset, (float)cz);
            long prevHanded = squads.HandedOver;
            squads.Sync(w, host, [player]);
            if (squads.HandedOver > prevHanded)
            {
                float actualDist = System.Numerics.Vector2.Distance(host.LastSpawnAt, player);
                if (!fz.Expect(actualDist >= squads.Cfg.MinRadius - 1e-3f && actualDist <= squads.Cfg.HandOverRadius + 1e-3f, $"handed over at invalid dist {actualDist}")) return;
                fz.Count("handed_over");
            }

            foreach (var (cid, pid) in squads.ActiveSquads.ToList())
            {
                if (!host.Live.TryGetValue(pid, out var st)) continue;
                int outcome = fz.Below(4);
                if (outcome == 0) host.Live[pid] = st with { Dead = true, Size = 0 };
                else if (outcome == 1) host.Live[pid] = st with { Pos = new System.Numerics.Vector2(12000, 0) };
                else if (outcome == 2) host.Live[pid] = st with { Pos = new System.Numerics.Vector2(50000, 50000) };
            }
            long lost0 = squads.LostWithSquad, arr0 = squads.ArrivedWithSquad, back0 = squads.GivenBack;
            squads.Sync(w, host, [new System.Numerics.Vector2(0, 0)]);
            if (squads.LostWithSquad > lost0) fz.Count("lost_squad");
            if (squads.ArrivedWithSquad > arr0) fz.Count("arrived_squad");
            if (squads.GivenBack > back0) fz.Count("given_back");

            foreach (var g in Goods.All)
                if (!fz.Expect(w.LedgerError(g) <= SupplyWorld.LedgerTolerance, $"ledger off after squad sync for {Goods.Key(g)}")) return;
        }
    }

    static void SmuggleFuzz(PzaFuzz fz)
    {
        var legal = new Culture("swamper", new HashSet<Good>(), contrabandIllegal: false, contrabandMarkup: 1.0);
        var lawless = new Culture("lawless", new HashSet<Good>(), contrabandIllegal: false, contrabandMarkup: 1.0);
        var illegal = new Culture("empire", new HashSet<Good>(), contrabandIllegal: true, contrabandMarkup: fz.Range(3.5, 12.0));

        var src = new Node("town:swamp", PlaceKind.Resource, new Profile("Swampers", "Swampers"), legal) { Residents = 15, X = 0, Z = 0 };
        src.Make[(int)Good.Contraband] = fz.Range(3.0, 8.0);
        var dst = new Node("town:uc", PlaceKind.Base, new Profile("UC", "UC"), illegal) { Residents = fz.Int(40, 150), Soldiers = fz.Int(20, 100), X = 6000, Z = 0 };
        var safe = new Node("town:lawless", PlaceKind.Base, new Profile("Lawless", "Lawless"), lawless) { Residents = 40, Soldiers = 60, X = 3000, Z = 0 };

        var w = new SupplyWorld([src, safe, dst]) { RngSeed = fz.NextU64() };
        var roads = new RoadGraph();
        roads.Add("town:swamp", "town:lawless", 3000, baseHazard: 0);
        roads.Add("town:lawless", "town:uc", 3000, baseHazard: 0);
        w.Roads = roads;

        // Occasionally flip destination to lawless mid-flight to verify Claim C6 (never seized when destination is lawless!)
        long lastSeq = 0;
        for (int h = 0; h < 24 * 14; h++)
        {
            if (h == 24 * 7 && fz.Chance(0.4)) dst.Culture = lawless;
            else if (h == 24 * 10) dst.Culture = illegal;

            w.Step(1);
            foreach (var c in w.Caravans)
            {
                if (c.Smuggler) fz.Count("smuggler");
                else if (!fz.Expect(c.Good != Good.Contraband, "legal caravan carried contraband")) return;
            }
            foreach (var e in w.Events)
            {
                if (e.Seq <= lastSeq) continue;
                lastSeq = e.Seq;
                if (e.Key == "contraband_seized")
                {
                    fz.Count("seized");
                    if (!fz.Expect(w.Find(e.Node) is { Culture.ContrabandIllegal: true }, $"seized contraband in legal/lawless town {e.Node}")) return;
                }
                else if (e.Key == "caravan_arrived" && e.GoodKey == "contraband")
                {
                    fz.Count("delivered");
                    if (w.Find(e.OtherNode) is { Culture.ContrabandIllegal: false }) fz.Count("lawless_safe");
                }
            }
            foreach (var g in Goods.All)
                if (!fz.Expect(w.LedgerError(g) <= SupplyWorld.LedgerTolerance, $"smuggle ledger off for {Goods.Key(g)}")) return;
        }
    }

    static void ShockFuzz(PzaFuzz fz)
    {
        var uc = new Profile("UC", "UC");
        var raider = new Profile("Raiders", "Raiders");
        var plain = new Culture("plain", new HashSet<Good>());

        var town = new Node("town:t", PlaceKind.Base, uc, plain) { Residents = fz.Int(10, 60), Soldiers = fz.Int(10, 60), X = 0, Z = 0 };
        town.Make[(int)Good.Grain] = 4.0;
        var camp = new Node("town:c", PlaceKind.Base, raider, plain) { Residents = fz.Int(5, 25), Soldiers = fz.Int(5, 25), X = 2500, Z = 0 };
        var lair = new Node("town:l", PlaceKind.Lair, raider, plain) { X = 1200, Z = 0 };

        var w = new SupplyWorld([town, camp, lair]) { RngSeed = (ulong)(fz.Case + 1) * 0x5EED_0606UL };
        var roads = new RoadGraph();
        roads.Add(town.Id, camp.Id, 2500, 0.05).LairsNear = fz.Int(1, 3);
        w.Roads = roads;

        int steps = fz.Int(4, 12);
        for (int s = 0; s < steps; s++)
        {
            int op = fz.Int(0, 4);
            if (op == 0)
            {
                if (w.SetBesieged(town.Id, true)) fz.Count("siege_began");
            }
            else if (op == 1)
            {
                if (w.SetBesieged(town.Id, false))
                {
                    fz.Count("siege_lifted");
                    if (!fz.Expect(town.RecoveryHours >= w.Cfg.SiegeRecoveryHours - 1e-9, "lifting siege must trigger 7-day recovery")) return;
                }
            }
            else if (op == 2)
            {
                double frac = fz.Bool() ? fz.Double(-0.2, 0.8) : (fz.Bool() ? double.NaN : 0.25);
                string? to = fz.Bool() ? camp.Id : null;
                double lost = w.ApplyRaidShock(town.Id, to, frac, raider.Faction);
                if (lost > 0) fz.Count("town_raided");
                if (w.Caravans.Any(c => c.Loot))
                {
                    using var ms = new MemoryStream();                          // 0.14.0: a save with loot on the road changes nothing
                    w.Write(ms);
                    var hash = w.StateHash();
                    ms.Position = 0;
                    w.Read(ms);
                    if (!fz.Expect(w.StateHash().Equals(hash), "loot changed over a save")) return;
                    fz.Count("loot_reloaded");
                }
            }
            else if (op == 3)
            {
                if (w.ClearLair(lair.Id) > 0) fz.Count("lair_cleared");
            }

            w.Step(fz.Double(1, 24));

            foreach (var n in w.Nodes)
                foreach (var g in Goods.All)
                {
                    double v = n.Stock[(int)g];
                    if (!fz.Expect(double.IsFinite(v) && v >= 0 && v <= w.Cap(n, g) + 1e-9, $"bad stock {v} at {n.Id}/{g}")) return;
                }
            foreach (var g in Goods.All)
                if (!fz.Expect(w.LedgerError(g) <= SupplyWorld.LedgerTolerance, $"shock ledger off for {Goods.Key(g)}")) return;
        }
        for (int n = 0; n < w.LootSent; n++) fz.Count("loot_sent");
        for (int n = 0; n < w.LootHome; n++) fz.Count("loot_home");
        for (int n = 0; n < w.LootLost; n++) fz.Count("loot_lost");
    }

    /// <summary>0.13.0: the rich caravan over a random line of towns: both ledgers balance at every step, a hidden one is on no map, a load
    /// changes nothing, a damaged section is refused whole.</summary>
    static void TreasureFuzz(PzaFuzz fz)
    {
        var hold = new Profile("UC", "UC");
        var plain = new Culture("plain", new HashSet<Good>());
        int count = fz.Int(2, 7);
        double gap = fz.Range(8000, 60000), hazard = fz.Chance(0.5) ? fz.Range(0, 0.95) : 0;
        ulong seed = fz.NextU64();
        var people = Enumerable.Range(0, count).Select(_ => (fz.Int(5, 150), fz.Int(0, 60))).ToArray();
        SupplyWorld Make()
        {
            var w = new SupplyWorld(people.Select((p, i) => new Node($"town:{i}", PlaceKind.Base, hold, plain) { Residents = p.Item1, Soldiers = p.Item2, X = i * gap }))
                { RngSeed = seed };
            var roads = new RoadGraph();
            for (int i = 1; i < count; i++) roads.Add($"town:{i - 1}", $"town:{i}", gap, hazard);
            w.Roads = roads;
            foreach (var n in w.Nodes) w.AddStock(n.Id, "iron", 1000);
            return w;
        }
        var world = Make();
        var t = new TreasureRuns { FirstHours = fz.Range(0, 30), LoadHours = fz.Range(0, 60), RestHours = fz.Range(1, 100) };
        for (int h = fz.Int(50, 400); h > 0; h--)
        {
            if (fz.Chance(0.02)) { var n = fz.Pick(world.Nodes); world.SetBesieged(n.Id, !n.Besieged); }
            if (fz.Chance(0.05) && t.Reveal(world)) fz.Count("revealed");
            if (fz.Chance(0.01) && t.State == TreasureState.OnRoad) world.LoseExternal(t.CaravanId);
            world.Step(1);
            t.Step(world, mayStart: !fz.Chance(0.1));
            foreach (var g in Goods.All)
                if (!fz.Expect(world.LedgerError(g) <= SupplyWorld.LedgerTolerance, $"{Goods.Key(g)}: ledger off by {world.LedgerError(g)}")) return;
            if (!fz.Expect(world.MoneyLedgerError() <= 1e-6, $"money ledger off by {world.MoneyLedgerError()}")) return;
            if (!fz.Expect(world.Nodes.All(n => n.Treasury >= 0 && n.Stock.All(x => x >= 0)), "a store went below nothing")) return;
            bool road = t.State == TreasureState.OnRoad;
            if (!fz.Expect(road == world.FindCaravan(t.CaravanId) is not null, $"state {t.State}, caravan {t.CaravanId}")) return;
            if (!fz.Expect(!road || (t.Purse >= t.MinPurse - 1 && t.Purse <= t.MaxPurse), $"purse {t.Purse}")) return;
            var pins = TradeMapSnapshot.Capture(world, null, null, t.LoadingPin(world, null)).Caravans.Count(p => p.Treasure);
            if (!fz.Expect(pins == (t.State != TreasureState.None && t.Known ? 1 : 0), $"{pins} rich pins, state {t.State}, known {t.Known}")) return;
            if (fz.Chance(0.02))
            {
                using var ws = new MemoryStream(); world.Write(ws); ws.Position = 0;
                using var ts = new MemoryStream(); t.Write(ts);
                byte[] bytes = ts.ToArray();
                bytes[fz.Int(0, bytes.Length - 1)] ^= (byte)fz.Int(1, 255);
                var before = t.Summary();
                var probe = new TreasureRuns();
                try { probe.Read(new MemoryStream(bytes)); probe.Reapply(Make()); }
                catch (InvalidDataException) { fz.Count("refused"); if (!fz.Expect(probe.State == TreasureState.None && probe.NextHour < 0, "a refused section changed the run")) return; }
                var again = Make(); again.Read(ws);
                foreach (var n in world.Nodes) again.SetBesieged(n.Id, n.Besieged);
                var t2 = new TreasureRuns { FirstHours = t.FirstHours, LoadHours = t.LoadHours, RestHours = t.RestHours };
                ts.Position = 0; t2.Read(ts); t2.Reapply(again);
                if (!fz.Expect(t2.Summary() == before, $"after a load '{t2.Summary()}', was '{before}'")) return;
                world = again; t = t2;
                fz.Count("reloaded");
            }
            foreach (var e in t.TakeEnded()) fz.Count(e.End switch { TreasureEnd.Arrived => "arrived", TreasureEnd.Lost => "lost", _ => "called_off" });
        }
        if (t.Planned > 0) fz.Count("planned");
        if (t.Departed > 0) fz.Count("departed");
    }

    static void MoneyFuzz(PzaFuzz fz)
    {
        var uc = new Profile("UC", "UC");
        var shek = new Profile("Shek", "Shek");
        var plain = new Culture("plain", new HashSet<Good>());

        var a = new Node("town:a", PlaceKind.Base, uc, plain) { Residents = fz.Int(5, 50), Soldiers = fz.Int(5, 40), X = 0, Z = 0 };
        var b = new Node("town:b", PlaceKind.Base, shek, plain) { Residents = fz.Int(5, 50), Soldiers = fz.Int(5, 40), X = 4000, Z = 0 };
        var w = new SupplyWorld([a, b]) { RngSeed = (ulong)(fz.Case + 1) * 0x5EED_0404UL };
        var roads = new RoadGraph();
        roads.Add(a.Id, b.Id, 4000, 0.02);
        w.Roads = roads;

        if (!fz.Expect(Math.Abs(w.ShopPurseMultiplier(a) - 1.0) <= 1e-9, "day 1 shop purse must be 1.0")) return;

        int steps = fz.Int(4, 12);
        for (int s = 0; s < steps; s++)
        {
            int op = fz.Int(0, 4);
            if (op == 0)
            {
                double cats = fz.Bool() ? fz.Double(100, 500_000) : double.NaN;
                double beforeSink = w.MoneySink;
                double moved = w.RecordPlayerTradeMoney(a.Id, cats);
                if (moved > 0) fz.Count("buy_in");
                if (w.MoneySink > beforeSink) fz.Count("spilled_money");
            }
            else if (op == 1)
            {
                double moved = w.RecordPlayerTradeMoney(b.Id, -fz.Double(100, 100_000));
                if (moved < 0) fz.Count("sell_out");
            }
            else if (op == 2)
            {
                w.RegisterPlayerBase($"player:b{s}", fz.Double(-5000, 5000), fz.Double(-5000, 5000), fz.Int(1, 20), fz.Int(1, 10));
                fz.Count("base_joined");
            }

            w.Step(fz.Double(1, 24));

            foreach (var n in w.Nodes)
            {
                double cap = w.TreasuryCap(n);
                if (!fz.Expect(double.IsFinite(n.Treasury) && n.Treasury >= 0 && n.Treasury <= cap + 1e-6, $"bad treasury {n.Treasury} cap {cap}")) return;
                double pm = w.ShopPurseMultiplier(n);
                if (!fz.Expect(double.IsFinite(pm) && pm >= w.Cfg.ShopPurseMin - 1e-9 && pm <= w.Cfg.ShopPurseMax + 1e-9, $"bad purse mult {pm}")) return;
            }
            if (!fz.Expect(w.MoneyLedgerError() <= SupplyWorld.LedgerTolerance, $"money ledger off: {w.MoneyLedgerError()}")) return;
        }
    }

    sealed class FuzzRuinHost : IRuinHost
    {
        public readonly Dictionary<string, int> Ruins = new(StringComparer.Ordinal);
        public int CountRuinedBuildings(string nodeId) => Ruins.GetValueOrDefault(nodeId);
        public bool RepairNextBuilding(string nodeId, string holderFaction)
        {
            if (Ruins.GetValueOrDefault(nodeId) <= 0) return false;
            Ruins[nodeId]--;
            return true;
        }
    }

    static void RebuildFuzz(PzaFuzz fz)
    {
        var shek = new Profile("Shek", "Shek");
        var plain = new Culture("plain", new HashSet<Good>());
        var ruin = new Node("town:ruin", PlaceKind.Territory, shek, plain) { Residents = 0, Soldiers = 2 };
        var w = new SupplyWorld([ruin]);
        var host = new FuzzRuinHost();
        host.Ruins[ruin.Id] = fz.Int(1, 4);
        var rb = new RuinRebuilder { MaterialsPerBuilding = 10.0, CooldownHours = 24.0 };

        int steps = fz.Int(4, 12);
        for (int s = 0; s < steps; s++)
        {
            if (fz.Bool()) w.SetBesieged(ruin.Id, fz.Bool());
            if (fz.Bool()) w.AddStock(ruin.Id, "materials", fz.Double(0, 20));

            bool wasBesieged = ruin.Besieged;
            double matsBefore = ruin.Stock[(int)Good.Materials];
            int beforeRuins = host.Ruins[ruin.Id];
            var kindBefore = ruin.Kind;

            int done = rb.Step(w, host);
            if (wasBesieged)
            {
                if (!fz.Expect(done == 0, "besieged ruin must never repair")) return;
                if (beforeRuins > 0 && matsBefore >= rb.MaterialsPerBuilding) fz.Count("blocked_siege");
            }
            else if (done > 0)
            {
                fz.Count("repaired");
                if (!fz.Expect(matsBefore >= rb.MaterialsPerBuilding - 1e-9, "repaired without enough materials")) return;
                if (kindBefore == PlaceKind.Territory && ruin.Kind == PlaceKind.Resource) fz.Count("upgraded");
            }
            else if (beforeRuins > 0 && matsBefore < rb.MaterialsPerBuilding)
            {
                fz.Count("blocked_short");
            }

            w.Step(fz.Double(12, 36));
            foreach (var g in Goods.All)
                if (!fz.Expect(w.LedgerError(g) <= SupplyWorld.LedgerTolerance, $"rebuild ledger off for {g}")) return;
        }
    }

    sealed class FuzzPurseHost : IPurseHost
    {
        public readonly List<SquadPurseView> List = [];
        public IEnumerable<SquadPurseView> Squads() => List;
        public void SetMoney(int squadId, long cats)
        {
            for (int i = 0; i < List.Count; i++)
                if (List[i].SquadId == squadId) List[i] = List[i] with { Money = cats };
        }
    }

    static void PurseFuzz(PzaFuzz fz)
    {
        var uc = new Profile("UC", "UC");
        var plain = new Culture("plain", new HashSet<Good>());
        var town = new Node("town:t", PlaceKind.Base, uc, plain) { Residents = 30, Soldiers = 20 };
        var w = new SupplyWorld([town]);
        w.RecordPlayerTradeMoney(town.Id, fz.Bool() ? fz.Double(20_000, 150_000) : -fz.Double(5_000, 20_000));

        var host = new FuzzPurseHost();
        long playerStart = fz.Int(500, 50_000);
        host.List.Add(new SquadPurseView(1, town.Id, true, false, playerStart, 0));
        host.List.Add(new SquadPurseView(2, town.Id, false, true, fz.Int(1000, 25_000), 100));
        host.List.Add(new SquadPurseView(3, town.Id, false, false, fz.Int(200, 5_000), 0));

        var scaler = new PurseScaler();
        long prevShops = 0, prevWages = 0;

        for (int s = 0; s < 6; s++)
        {
            long shopBefore = host.List[1].Money;
            long restockBefore = host.List[1].NextRestockTick;
            bool changedRestock = s > 0 && fz.Bool();
            if (changedRestock) host.List[1] = host.List[1] with { Money = fz.Int(1000, 25_000), NextRestockTick = restockBefore + 100 };
            else if (s > 0) host.List[1] = host.List[1] with { Money = Math.Max(100, shopBefore - 123) };
            long shopMid = host.List[1].Money;

            scaler.Step(w, host);

            if (!fz.Expect(host.List[0].Money == playerStart, "player squad money was modified")) return;
            fz.Count("player_safe");

            if (s > 0 && !changedRestock)
            {
                if (!fz.Expect(host.List[1].Money == shopMid, "mid-day shop purse was clobbered without restock")) return;
                fz.Count("midday_kept");
            }
            if (scaler.ShopsScaled > prevShops) { fz.Count("shop_scaled"); prevShops = scaler.ShopsScaled; }
            if (scaler.WagesScaled > prevWages) { fz.Count("wage_scaled"); prevWages = scaler.WagesScaled; }

            if (!fz.Expect(host.List[1].Money >= scaler.MinShopPurse && host.List[1].Money <= scaler.MaxPurse, "shop purse out of bounds")) return;
            if (!fz.Expect(host.List[2].Money >= scaler.MinWagePurse && host.List[2].Money <= scaler.MaxPurse, "wage purse out of bounds")) return;

            w.Step(fz.Bool() ? 24.0 : 4.0);
        }
    }
}
