// PZA's Supply Lines: offline item-sort report tool. Author: PZA. Licence: GPLv3 or later.
// Prints the full data-driven item sort and culture diets across all four Kenshi base files so a reviewer can check every item by eye.
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Simulation.Items;
using PZA.SupplyLines;
using PZA.SupplyLines.Meitou.Game;

string kenshiDir = args.Length > 0 ? args[0] : @"C:\Program Files (x86)\Steam\steamapps\common\Kenshi";
var install = GameInstall.Open(kenshiDir);
var db = GameDatabase.Load(LoadOrder.BaseGame(install));
var catalog = ItemCatalog.FromDatabase(db);

Console.WriteLine($"Files: {string.Join(", ", db.Files)}");
Console.WriteLine($"Sorted items: {catalog.Items.Count} (edible foods: {catalog.EdibleFoodIds.Count}, cultures: {catalog.Cultures.Count})");
Console.WriteLine();

foreach (var g in Goods.All)
{
    if (g == Good.Labour) continue;
    var matching = catalog.Items
        .Where(kv => kv.Value == g)
        .Select(kv => db.Find(kv.Key))
        .Where(r => r != null)
        .Select(r => r!)
        .OrderBy(r => r.Type)
        .ThenBy(r => r.BaseName, StringComparer.Ordinal)
        .ToList();

    Console.WriteLine($"=== {Goods.Key(g)} ({matching.Count}) ===");
    if (g == Good.Arms)
    {
        foreach (var grp in matching.GroupBy(r => r.Type).OrderBy(x => x.Key))
            Console.WriteLine($"  {grp.Key}: {grp.Count()}");
        foreach (var r in matching.Where(r => r.Type == FcsRecordType.Item))
            Console.WriteLine($"    [Item fn={r.GetInt("item function")}] {r.StringId} | {r.BaseName}");
    }
    else
    {
        foreach (var r in matching)
        {
            var (effFn, ch) = ItemInfo.FunctionOf(r);
            string tag = effFn == 3 ? "edible" : r.GetInt("item function") == 15 ? "raw-meat" : "ingredient/other";
            Console.WriteLine($"  [{tag}] {r.StringId} | {r.BaseName}");
        }
    }
    Console.WriteLine();
}

Console.WriteLine("=== CULTURES (derived NoEat diets from ITEMS_CULTURE) ===");
foreach (var r in db.OfType(FcsRecordType.ItemsCulture).OrderBy(x => x.BaseName, StringComparer.Ordinal))
{
    var c = catalog.Cultures[r.StringId];
    string bans = c.NoEat.Count == 0 ? "(none)" : string.Join(", ", c.NoEat.OrderBy(x => x).Select(Goods.Key));
    Console.WriteLine($"  {r.BaseName,-26} ({r.StringId}): NoEat = [{bans}]");
}

// Verify zero unsorted edible foods
var unsortedFood = db.OfType(FcsRecordType.Item)
    .Where(r => ItemInfo.From(r).IsFood && catalog.Classify(r.StringId) is not { } g || (catalog.Classify(r.StringId) is { } g2 && !Goods.IsFood(g2) && ItemInfo.From(r).IsFood))
    .ToList();
Console.WriteLine($"\nUnsorted edible food items: {unsortedFood.Count}");
return unsortedFood.Count == 0 ? 0 : 1;
