// PZA's Supply Lines for Meitou: data-driven item classification and culture diets (design sections 1 and 9). Author: PZA. Licence: GPLv3 or later.
// Zero hand-made item name lists: every item is sorted from its record type, item function, recipe/farm/mine graph, and culture records.
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Construction;
using Meitou.Data.Gameplay.Economy;
using Meitou.Simulation.Items;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>Minimal item facts for pure, fuzzable classification (no engine types required).</summary>
public sealed record ItemSpec(
    string Id,
    string Name,
    int RecordType,
    int RawFunction,
    int EffectiveFunction,
    float Charges,
    IReadOnlyList<string> Ingredients);

/// <summary>Minimal production building facts for pure, fuzzable classification.</summary>
public sealed record MachineSpec(
    int Function,
    int Resource,
    bool IsFarm,
    string? OutputItem,
    IReadOnlyList<string> InputItems);

/// <summary>Minimal trade culture facts for pure, fuzzable classification.</summary>
public sealed record CultureSpec(
    string Id,
    string Name,
    IReadOnlySet<string> Illegal,
    IReadOnlySet<string> Forbidden,
    IReadOnlyDictionary<string, float> Prices);

/// <summary>
/// Sorts every game item into one of Supply Lines' goods (five food lines, materials, iron, arms, contraband) or Other (null),
/// and derives each trade culture's forbidden food lines (<see cref="Culture"/>).
/// </summary>
public sealed class ItemCatalog
{
    public const int RecordTypeWeapon = (int)FcsRecordType.Weapon;
    public const int RecordTypeArmour = (int)FcsRecordType.Armour;
    public const int RecordTypeItem = (int)FcsRecordType.Item;
    public const int RecordTypeCrossbow = (int)FcsRecordType.Crossbow;

    public const int ItemFunctionFood = 3;
    public const int ItemFunctionDrug = 8;
    public const int ItemFunctionRawMeat = 15;
    public const int ItemFunctionAmmo = 16;

    const int MaxRecipeDepth = 16;

    /// <summary>Deterministic precedence when a dish combines multiple food lines (e.g. Gohan = Rice+Fruit -> Rice, Dustwich = Bread+Cactus -> Cactus).</summary>
    static readonly Good[] MultiLineOrder = [Good.Rice, Good.Cactus, Good.Meat, Good.Grain, Good.Fruit];

    readonly Dictionary<string, Good> _byItem;
    readonly HashSet<string> _edibleFoodIds;
    readonly Dictionary<Good, List<string>> _edibleByLine;
    readonly Dictionary<string, Culture> _culturesById;
    readonly IReadOnlyDictionary<string, string> _itemNames;
    readonly Dictionary<Good, int> _itemsPerGood = [];

    ItemCatalog(
        Dictionary<string, Good> byItem,
        HashSet<string> edibleFoodIds,
        Dictionary<Good, List<string>> edibleByLine,
        Dictionary<string, Culture> culturesById,
        IReadOnlyDictionary<string, string> itemNames)
    {
        _byItem = byItem;
        _edibleFoodIds = edibleFoodIds;
        _edibleByLine = edibleByLine;
        _culturesById = culturesById;
        _itemNames = itemNames;
        foreach (var g in byItem.Values) _itemsPerGood[g] = _itemsPerGood.GetValueOrDefault(g) + 1;
    }

    public static readonly Culture DefaultCulture = new("default", new HashSet<Good>());

    public IReadOnlyDictionary<string, Good> Items => _byItem;
    public IReadOnlySet<string> EdibleFoodIds => _edibleFoodIds;
    public IReadOnlyDictionary<string, Culture> Cultures => _culturesById;

    /// <summary>The good an item belongs to, or null for Other (untouched).</summary>
    public Good? Classify(string? itemId) =>
        itemId != null && _byItem.TryGetValue(itemId, out var g) ? g : null;

    /// <summary>Builds a <see cref="Culture"/> from a folded <see cref="TradeCulture"/>'s forbidden, illegal, and price tables (claim C6).</summary>
    public Culture CultureFrom(
        string id,
        IReadOnlySet<string>? forbidden,
        IReadOnlySet<string>? illegal = null,
        IReadOnlyDictionary<string, float>? prices = null)
    {
        var noEat = new HashSet<Good>();
        if (forbidden != null && forbidden.Count > 0)
        {
            foreach (var line in Goods.Food)
            {
                if (!_edibleByLine.TryGetValue(line, out var foods) || foods.Count == 0) continue;
                // 0.19.2: more than half of the line's foods, not all of them. An overhaul adds dozens of foods, and one it forgot to ban gave
                // a people the whole line back (UWE: 46 of 46 cultures ate everything). The base game's cultures read the same either way.
                if (2 * foods.Count(forbidden.Contains) > foods.Count) noEat.Add(line);
            }
        }

        bool contrabandIllegal = illegal != null && illegal.Any(itemId => Classify(itemId) == Good.Contraband);
        double markup = 1.0;
        if (prices != null)
        {
            foreach (var (itemId, factor) in prices)
                if (Classify(itemId) == Good.Contraband && float.IsFinite(factor) && factor > markup)
                    markup = factor;
        }

        return new Culture(id, noEat, contrabandIllegal, markup) { Prices = GoodPrices(prices), PriceList = PricedItems(prices) };
    }

    /// <summary>0.15.0: a culture's price for each good, as the geometric mean over every item of that good (an item it doesn't price counts
    /// as 1), so one dear sword doesn't make all arms dear.</summary>
    Dictionary<Good, double> GoodPrices(IReadOnlyDictionary<string, float>? prices)
    {
        var logs = new Dictionary<Good, double>();
        foreach (var (itemId, factor) in prices ?? new Dictionary<string, float>())
            if (factor > 0 && float.IsFinite(factor) && Classify(itemId) is { } g) logs[g] = logs.GetValueOrDefault(g) + Math.Log(factor);
        return logs.ToDictionary(p => p.Key, p => Math.Exp(p.Value / _itemsPerGood[p.Key]));
    }

    List<(string, double)> PricedItems(IReadOnlyDictionary<string, float>? prices) =>
        [.. (prices ?? new Dictionary<string, float>())
            .Where(p => p.Value > 0 && float.IsFinite(p.Value) && Math.Abs(p.Value - 1) > 0.001f && _itemNames.ContainsKey(p.Key))
            .Select(p => (_itemNames[p.Key], (double)p.Value)).Distinct()];

    /// <summary>Builds the catalog from a live Meitou <see cref="GameDatabase"/>.</summary>
    public static ItemCatalog FromDatabase(GameDatabase db)
    {
        var items = new List<ItemSpec>();
        foreach (var r in db.Records.Values)
        {
            if (r.Type is not (FcsRecordType.Item or FcsRecordType.Weapon or FcsRecordType.Armour or FcsRecordType.Crossbow))
                continue;
            var (effFn, ch) = ItemInfo.FunctionOf(r);
            int rawFn = r.Type == FcsRecordType.Item ? r.GetInt("item function") : effFn;
            var ing = r.Type == FcsRecordType.Item
                ? r.GetReferences("ingredients").Select(x => x.TargetStringId).ToArray()
                : Array.Empty<string>();
            items.Add(new ItemSpec(r.StringId, r.BaseName, (int)r.Type, rawFn, effFn, ch, ing));
        }

        var machines = new List<MachineSpec>();
        foreach (var r in db.OfType(FcsRecordType.Building))
        {
            var m = MachineData.From(db, r);
            if (m == null) continue;
            if (m.Farm == null && m.Function is not (MachineData.MineFunction or MachineData.NaturalMineFunction or MachineData.RefineryFunction) && m.Output == null)
                continue;
            machines.Add(new MachineSpec(
                m.Function,
                m.Resource,
                m.Farm != null,
                m.Output?.Item,
                m.Inputs.Select(i => i.Item).ToArray()));
        }

        var cultures = new List<CultureSpec>();
        foreach (var r in db.OfType(FcsRecordType.ItemsCulture))
        {
            var tc = TradeCulture.From(db, [new RecordLink(r.StringId, 0, 0, 0)]);
            if (tc == null) continue;
            cultures.Add(new CultureSpec(r.StringId, r.BaseName, tc.Illegal, tc.Forbidden, tc.Prices));
        }

        return Build(items, machines, cultures);
    }

    /// <summary>Pure, deterministic item and culture classification from plain descriptors (no engine types).</summary>
    public static ItemCatalog Build(
        IReadOnlyList<ItemSpec> items,
        IReadOnlyList<MachineSpec> machines,
        IReadOnlyList<CultureSpec> cultures)
    {
        var byId = new Dictionary<string, ItemSpec>(StringComparer.Ordinal);
        foreach (var it in items)
            if (!string.IsNullOrEmpty(it.Id)) byId.TryAdd(it.Id, it);

        var result = new Dictionary<string, Good>(StringComparer.Ordinal);

        // 1. Arms: weapons, armour, crossbows, and crossbow bolts (item function 16)
        foreach (var it in byId.Values)
        {
            if (it.RecordType is RecordTypeWeapon or RecordTypeArmour or RecordTypeCrossbow
                || (it.RecordType == RecordTypeItem && it.RawFunction == ItemFunctionAmmo))
            {
                result[it.Id] = Good.Arms;
            }
        }

        // 2. Contraband: illegal in a culture that ITSELF pays a trade-price markup (> 100%) for it: banned and wanted in one place is what makes
        // smuggling pay. This separates contraband drugs/crops (hashish, bloodrum, hemp) from illegal tech/books (AI Core, Holy Nation books).
        // Until 0.12.1 the markup could come from any culture: with Trade Routes Intensified (1658170081) the skeletons, the Shek and the Hive
        // pay more for AI Cores, the Holy Nation bans them, and AI Cores became contraband.
        foreach (var c in cultures)
            foreach (var id in c.Illegal)
                if (c.Prices.TryGetValue(id, out float factor) && float.IsFinite(factor) && factor > 1.001f
                    && byId.TryGetValue(id, out var it) && it.RecordType == RecordTypeItem)
                    result.TryAdd(id, Good.Contraband);

        // 3. Water / neutral inputs (produced by wells or rain collectors: Function == Mine && Resource == 5, or Function == 26)
        var waterIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in machines)
            if (!string.IsNullOrEmpty(m.OutputItem)
                && ((m.Function is MachineData.MineFunction or MachineData.NaturalMineFunction && m.Resource == MachineData.WaterResource)
                    || m.Function == MachineData.RainCollectorFunction))
            {
                waterIds.Add(m.OutputItem);
            }

        // 4. Materials (mining resource 2 = stone) and Iron (mining resource 1 = iron)
        foreach (var m in machines)
        {
            if (string.IsNullOrEmpty(m.OutputItem) || !byId.ContainsKey(m.OutputItem) || result.ContainsKey(m.OutputItem)) continue;
            if (m.Function is MachineData.MineFunction or MachineData.NaturalMineFunction)
            {
                if (m.Resource == 2) result[m.OutputItem] = Good.Materials;
                else if (m.Resource == 1) result[m.OutputItem] = Good.Iron;
            }
        }

        // Fixed point over refineries: an item is Iron or Materials when every recipe for it is made only of those (iron wins a mix, as in steel
        // from iron plates and coal). 0.19.2: every recipe, not any one: an overhaul that also makes fuel from coal had fuel sorted as Materials.
        var recipes = machines
            .Where(m => m.Function == MachineData.RefineryFunction && !string.IsNullOrEmpty(m.OutputItem) && byId.ContainsKey(m.OutputItem))
            .Select(m => (Out: m.OutputItem!, In: m.InputItems.Where(i => !waterIds.Contains(i)).ToList()))
            .GroupBy(m => m.Out, StringComparer.Ordinal).Select(g => (Out: g.Key, Recipes: g.Select(x => x.In).ToList())).ToList();
        bool changed = true;
        for (int pass = 0; changed && pass < MaxRecipeDepth; pass++)
        {
            changed = false;
            foreach (var (made, ways) in recipes)
            {
                if (result.ContainsKey(made)) continue;
                if (ways.Any(w => w.Count == 0 || w.Any(i => !result.TryGetValue(i, out var ig) || ig is not (Good.Materials or Good.Iron)))) continue;
                result[made] = ways.Any(w => w.Any(i => result[i] == Good.Iron)) ? Good.Iron : Good.Materials;
                changed = true;
            }
        }

        // 5. Edible foods and raw meat
        var edibleFoods = new HashSet<string>(StringComparer.Ordinal);
        var rawMeats = new HashSet<string>(StringComparer.Ordinal);
        foreach (var it in byId.Values)
        {
            if (it.RecordType != RecordTypeItem) continue;
            if (it.EffectiveFunction == ItemFunctionFood) edibleFoods.Add(it.Id);
            else if (it.RawFunction == ItemFunctionRawMeat && it.Charges > 1f)
            {
                rawMeats.Add(it.Id);
                if (!result.ContainsKey(it.Id)) result[it.Id] = Good.Meat;
            }
        }

        // 6. Food crops from farm buildings (IsFarm == true, not Contraband, used directly or transitively by at least one edible food)
        var farmOutputs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in machines)
            if (m.IsFarm && !string.IsNullOrEmpty(m.OutputItem) && byId.ContainsKey(m.OutputItem) && !result.ContainsKey(m.OutputItem))
                farmOutputs.Add(m.OutputItem);

        // Find which farm outputs actually feed into at least one edible food item (excludes Cotton, Hemp, etc.)
        var usedInFood = new HashSet<string>(StringComparer.Ordinal);
        var refinedIntermediates = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in machines)
            if (m.Function == MachineData.RefineryFunction && !string.IsNullOrEmpty(m.OutputItem))
                refinedIntermediates.Add(m.OutputItem);
        // 0.19.2: milled means through something refined that is not a food itself (flour), not through a cooked dish (chopped carrots)
        var milled = refinedIntermediates.Where(i => !edibleFoods.Contains(i) && !rawMeats.Contains(i)).ToHashSet(StringComparer.Ordinal);

        var cropToFoods = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var cropHasIntermediate = new HashSet<string>(StringComparer.Ordinal);

        foreach (var foodId in edibleFoods)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal);
            CollectCrops(foodId, byId, farmOutputs, milled, visited, 0, viaIntermediate: false, (crop, via) =>
            {
                usedInFood.Add(crop);
                if (via) cropHasIntermediate.Add(crop);
                if (!cropToFoods.TryGetValue(crop, out var set)) cropToFoods[crop] = set = new(StringComparer.Ordinal);
                set.Add(foodId);
            });
        }

        // 0.19.2: and through a refinery whose flour a food uses, when the flour's own recipe names other crops (barley in multi-grain mix)
        foreach (var m in machines)
            if (m.Function == MachineData.RefineryFunction && m.OutputItem is { } flour && milled.Contains(flour)
                && edibleFoods.Any(f => UsesIngredient(f, flour, byId, new HashSet<string>(StringComparer.Ordinal), 0)))
                foreach (var crop in m.InputItems) if (usedInFood.Contains(crop)) cropHasIntermediate.Add(crop);

        // Map each food crop to one of {Grain, Rice, Cactus, Fruit} using only the game's recipe & culture structure.
        var cropLines = AssignCropLines(usedInFood, cropHasIntermediate, cropToFoods, cultures);
        foreach (var (cropId, line) in cropLines)
            if (!result.ContainsKey(cropId)) result[cropId] = line;

        // Assign intermediate milled/refined food ingredients (e.g. Strawflour from Wheatstraw)
        foreach (var mid in refinedIntermediates)
        {
            if (result.ContainsKey(mid) || !byId.TryGetValue(mid, out var spec) || spec.RecordType != RecordTypeItem) continue;
            if (spec.RawFunction != 0) continue;
            var lines = new HashSet<Good>();
            var vis = new HashSet<string>(StringComparer.Ordinal);
            CollectFoodLines(mid, byId, result, vis, 0, lines);
            if (lines.Count == 1)
            {
                // Only classify as food ingredient if an edible food actually uses it
                bool feedsEdible = edibleFoods.Any(f => UsesIngredient(f, mid, byId, new HashSet<string>(StringComparer.Ordinal), 0));
                if (feedsEdible) result[mid] = lines.First();
            }
        }

        // 7. Sort every edible food item into exactly one of the 5 food lines (never unsorted, never two lines)
        var edibleByLine = Goods.Food.ToDictionary(g => g, _ => new List<string>());
        foreach (var foodId in edibleFoods.OrderBy(x => x, StringComparer.Ordinal))
        {
            var lines = new HashSet<Good>();
            var vis = new HashSet<string>(StringComparer.Ordinal);
            CollectFoodLines(foodId, byId, result, vis, 0, lines);

            Good chosen;
            if (lines.Count == 0) chosen = Good.Meat;       // non-farmed edible food (fish, hunted) -> Meat
            else if (lines.Count == 1) chosen = lines.First();
            else
            {
                chosen = Good.Meat;
                foreach (var pref in MultiLineOrder)
                    if (lines.Contains(pref)) { chosen = pref; break; }
            }

            result[foodId] = chosen;
            edibleByLine[chosen].Add(foodId);
        }

        // 8. Build culture diet and contraband-legality objects for every culture record
        var temp = new ItemCatalog(result, edibleFoods, edibleByLine, new Dictionary<string, Culture>(StringComparer.Ordinal),
            byId.ToDictionary(p => p.Key, p => p.Value.Name, StringComparer.Ordinal));
        foreach (var c in cultures)
            temp._culturesById[c.Id] = temp.CultureFrom(c.Id, c.Forbidden, c.Illegal, c.Prices);

        return temp;
    }

    static void CollectCrops(
        string itemId,
        Dictionary<string, ItemSpec> byId,
        HashSet<string> farmOutputs,
        HashSet<string> refinedIntermediates,
        HashSet<string> visited,
        int depth,
        bool viaIntermediate,
        Action<string, bool> onCrop)
    {
        if (depth > MaxRecipeDepth || !visited.Add(itemId)) return;
        if (!byId.TryGetValue(itemId, out var spec)) return;
        foreach (var ing in spec.Ingredients)
        {
            if (farmOutputs.Contains(ing)) onCrop(ing, viaIntermediate);
            else CollectCrops(ing, byId, farmOutputs, refinedIntermediates, visited, depth + 1, viaIntermediate || refinedIntermediates.Contains(ing), onCrop);
        }
    }

    static bool UsesIngredient(string rootId, string targetId, Dictionary<string, ItemSpec> byId, HashSet<string> visited, int depth)
    {
        if (depth > MaxRecipeDepth || !visited.Add(rootId)) return false;
        if (!byId.TryGetValue(rootId, out var spec)) return false;
        foreach (var ing in spec.Ingredients)
            if (ing == targetId || UsesIngredient(ing, targetId, byId, visited, depth + 1)) return true;
        return false;
    }

    static void CollectFoodLines(
        string itemId,
        Dictionary<string, ItemSpec> byId,
        Dictionary<string, Good> classified,
        HashSet<string> visited,
        int depth,
        HashSet<Good> lines)
    {
        if (depth > MaxRecipeDepth || !visited.Add(itemId)) return;
        if (!byId.TryGetValue(itemId, out var spec)) return;
        foreach (var ing in spec.Ingredients)
        {
            if (classified.TryGetValue(ing, out var g) && Goods.IsFood(g)) lines.Add(g);
            else CollectFoodLines(ing, byId, classified, visited, depth + 1, lines);
        }
    }

    /// <summary>The base game's four food crops: wheatstraw, greenfruit, cactus and riceweed. Fruit first, so it wins a tie.</summary>
    static readonly (string Id, Good Line)[] BaseCrops =
        [("1913-gamedata.base", Good.Grain), ("42309-changes_otto.mod", Good.Fruit), ("42304-changes_otto.mod", Good.Cactus), ("42307-changes_otto.mod", Good.Rice)];

    /// <summary>
    /// Maps discovered food crops to {Grain, Rice, Cactus, Fruit} using only structural signals:
    ///   - Grain: a crop milled through a refinery intermediate (e.g. Wheatstraw -> Strawflour -> Bread).
    ///   - Rice: among remaining crops, the one allowed by a culture that forbids all other food crops (e.g. swamper).
    ///   - Cactus: among remaining crops, the one forbidden by a culture that also forbids Rice while allowing Grain (e.g. holy).
    ///   - Fruit: the remaining food crop (e.g. Greenfruit).
    /// </summary>
    static Dictionary<string, Good> AssignCropLines(
        HashSet<string> crops,
        HashSet<string> cropHasIntermediate,
        Dictionary<string, HashSet<string>> cropToFoods,
        IReadOnlyList<CultureSpec> cultures)
    {
        var map = new Dictionary<string, Good>(StringComparer.Ordinal);
        var remaining = crops.OrderBy(x => x, StringComparer.Ordinal).ToList();
        if (remaining.Count == 0) return map;

        // 0.19.2: with all four of the base game's crops there, they keep their own lines, and each crop a mod adds joins them: milled ones are
        // Grain, the others go with the base crop that most of the same peoples refuse (Fruit when nobody refuses it). The rules below, made for
        // four crops, put UWE's wheat with cactus and its greenfruit with rice.
        if (BaseCrops.All(b => crops.Contains(b.Id)))
        {
            foreach (var (id, line) in BaseCrops) map[id] = line;
            foreach (var crop in remaining.Where(x => !map.ContainsKey(x)).ToList())
                map[crop] = cropHasIntermediate.Contains(crop) ? Good.Grain : Nearest(crop);
            return map;
        }

        Good Nearest(string crop)
        {
            var no = cultures.Where(c => c.Forbidden.Contains(crop)).ToList();
            Good best = Good.Fruit;
            double most = 0;
            foreach (var (id, line) in BaseCrops)
            {
                if (line == Good.Grain) continue;
                int both = no.Count(c => c.Forbidden.Contains(id)), either = no.Count + cultures.Count(c => c.Forbidden.Contains(id)) - both;
                double like = either == 0 ? 0 : both / (double)either;
                if (like > most) { most = like; best = line; }
            }
            return best;
        }

        bool CultureForbidsCrop(CultureSpec c, string crop)
        {
            if (c.Forbidden.Contains(crop)) return true;
            if (!cropToFoods.TryGetValue(crop, out var foods) || foods.Count == 0) return false;
            return foods.All(f => c.Forbidden.Contains(f));
        }

        // 1. Grain: milled through a refinery intermediate
        string? grain = remaining.FirstOrDefault(cropHasIntermediate.Contains);
        if (grain != null) { map[grain] = Good.Grain; remaining.Remove(grain); }

        // 2. Rice: allowed by a culture that forbids every other crop (swamper forbids Grain, Cactus, Fruit and allows Rice)
        string? rice = null;
        foreach (var c in cultures)
        {
            var allowed = remaining.Where(x => !CultureForbidsCrop(c, x)).ToList();
            if (allowed.Count == 1 && (grain == null || CultureForbidsCrop(c, grain)))
            {
                rice = allowed[0];
                break;
            }
        }
        if (rice != null) { map[rice] = Good.Rice; remaining.Remove(rice); }

        // 3. Among remaining crops, Fruit (greenfruit) is forbidden by more cultures (empire, slavers, shek, swamper)
        //    than Cactus (only holy and swamper). Pick Cactus as the least-forbidden of the remaining crops that is
        //    still forbidden by at least one culture alongside Rice (holy), and Fruit as the most-forbidden.
        if (remaining.Count >= 2)
        {
            var byForbidCount = remaining
                .OrderByDescending(x => cultures.Count(c => CultureForbidsCrop(c, x)))
                .ThenBy(x => x, StringComparer.Ordinal)
                .ToList();
            string fruit = byForbidCount[0];
            string cactus = byForbidCount[^1];
            map[fruit] = Good.Fruit;
            map[cactus] = Good.Cactus;
            remaining.Remove(fruit);
            remaining.Remove(cactus);
        }

        // 4. Fill any remaining unassigned slots deterministically (Fruit first, then any unused line)
        Good[] fallback = [Good.Fruit, Good.Grain, Good.Rice, Good.Cactus];
        foreach (var crop in remaining)
        {
            Good line = Good.Fruit;
            foreach (var f in fallback)
                if (!map.ContainsValue(f)) { line = f; break; }
            map[crop] = line;
        }

        return map;
    }
}
