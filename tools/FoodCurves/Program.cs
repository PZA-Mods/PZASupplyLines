// PZA's Supply Lines: food shortage curves on the real Kenshi map (the user's 12-03 question: a settling ramp or a real drain?).
// Author: PZA. Licence: GPLv3 or later. Never shipped; reads Kenshi's base files, starts nothing.
//
//   dotnet run --project tools/FoodCurves -c Release -- [days=90] [--war-draw] [--fix <name>] [--csv <file>]
//
// One world as the mod builds it (PlaceReader -> PlaceBuilder -> RoadBuilder, seeded at r = 1), stepped hourly. Prints the world's food
// budget (made vs eaten per day, exact sums), the shortage curve of the worst towns, how many places are empty by each day, and the
// closed form each place should follow with no imports: s(t) = clamp(1 - (T + (M - N) t) / T, 0, 1), checked against the run.
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Population;
using Meitou.Simulation.Factions;
using Meitou.Data.Gameplay;
using PZA.SupplyLines;
using PZA.SupplyLines.Meitou.Game;

int days = args.Length > 0 && int.TryParse(args[0], out int d) ? Math.Clamp(d, 1, 365) : 90;
bool warDraw = args.Contains("--war-draw");
string fix = Arg("--fix") ?? "none";
string? csv = Arg("--csv");
ulong seed = Arg("--seed") is { } sd ? ulong.Parse(sd) : 1;

var install = FindKenshi() ?? throw new InvalidOperationException("Kenshi install not found (set PZA_KENSHI).");
var db = GameDatabase.Load(LoadOrder.BaseGame(install));
var levels = WorldBoot.LoadLevels(install, db);
var layouts = WorldBoot.LevelLayouts(db, levels);
var townBuildings = TownBuildings.Build(db, levels, layouts, (_, _) => 0f);
var towns = levels.Towns().ToList();
var pop = PopulationData.Create(db, towns, buildings: townBuildings, roads: levels.Roads(), townZones: levels.TownZones(), level: levels.Level);
var catalog = ItemCatalog.FromDatabase(db);
var (specs, names) = PlaceReader.Read(pop, catalog);

if (Arg("--spec") is { } want)
{
    foreach (var sp in specs.Where(x => x.Name.Contains(want, StringComparison.OrdinalIgnoreCase)))
        Console.WriteLine($"  spec {sp.Name} [{sp.HolderFaction}] type {sp.TownType}: farms {string.Join(",", sp.FarmFoodLines)}; shop food {string.Join(",", sp.ShopFoodLines)}; iron mine {sp.HasIronMine}; quarry {sp.HasStoneQuarry}; smithy {sp.HasSmithy}; contraband {sp.MakesContraband}; people {sp.Residents}+{sp.Soldiers}");
    return 0;
}

var nodes = PlaceBuilder.BuildNodes(specs);
var cfg = new SupplyConfig();
var w = new SupplyWorld(nodes, cfg) { RngSeed = seed * 0x9E3779B97F4A7C15UL + 1 };
w.Roads = RoadBuilder.Build(pop, w);
w.IsHostile = (a, b) => a != b && ((a == "The Holy Nation" && b is "Shek Kingdom" or "United Cities")
                                || (b == "The Holy Nation" && a is "Shek Kingdom" or "United Cities"));
ApplyFix(w, fix, pop, specs, names, Arg("--farm") is { } fa ? double.Parse(fa) : 1.6, Arg("--shop") is { } sa ? double.Parse(sa) : 0.8,
    Arg("--budget") is { } bu ? double.Parse(bu) : 0.977);
string FactionName(string id) => pop.Db.Find(id)?.Name is { Length: > 0 } fn ? fn : id;
w.Seed();

string Name(Node n) => names.TryGetValue(n.Id, out var nm) ? nm : n.Id;
var eaters = w.Nodes.Where(n => w.FoodNeed(n) > 0 && n.Kind != PlaceKind.Lair && !n.Holder.Fauna).ToList();
double made = 0, need = 0;
foreach (var n in eaters) { need += w.FoodNeed(n); made += Goods.Food.Where(n.Culture.Eats).Sum(g => n.Make[(int)g]); }
double madeAll = w.Nodes.Sum(n => Goods.Food.Sum(g => n.Make[(int)g]) * n.Holder.FoodMult);
int noFarm = eaters.Count(n => Goods.Food.All(g => !n.Culture.Eats(g) || n.Make[(int)g] <= 0));
Console.WriteLine($"FoodCurves: {w.Nodes.Count} places, {w.Roads?.Edges.Count ?? 0} roads, {days} days, fix '{fix}', war draw {(warDraw ? "on" : "off")}");
Console.WriteLine($"  eaters: {eaters.Count}; with no food line they can eat made at home: {noFarm}");
Console.WriteLine($"  food per day, whole world: made {madeAll:F1} (x holder factors, all lines), eaten {need:F1}: {100 * madeAll / Math.Max(1e-9, need):F1}% of the need");

// the closed form, per place, with no imports and no caps: stock(t) = T + (M - N) t, shortage = 1 - stock / T
double Predicted(Node n, double t)
{
    double T = w.FoodTarget(n), N = w.FoodNeed(n);
    double M = Goods.Food.Where(n.Culture.Eats).Sum(g => n.Make[(int)g] * n.Holder.FoodMult);
    double cap = 2 * T;
    double s = Math.Min(cap, T + (M - N) * t);
    return T < 1 ? 0 : Math.Clamp(1 - Math.Max(0, s) / T, 0, 1);
}

var curve = new Dictionary<string, double[]>();
foreach (var n in eaters) curve[n.Id] = new double[days + 1];
foreach (var n in eaters) curve[n.Id][0] = w.Shortage(n, "food");
var imported = new Dictionary<string, double>();
var exported = new HashSet<string>(StringComparer.Ordinal);
var touched = new HashSet<string>(StringComparer.Ordinal);
long lastSeq = 0;
var rng = new Random(7 + (int)seed);
double warFood = 0, warArms = 0;
int maxCaravans = 0, foodArrivals = 0, otherArrivals = 0, raids = 0, famines = 0;
double foodUnits = 0, caravanHours = 0;
for (int h = 1; h <= days * 24; h++)
{
    if (warDraw && h % 4 == 0)
    {
        // Dustlife's only draw on Supply Lines: a raised band's arms and its first day's rations (Economy.PayRaise), at a holder's base.
        // 68 bands in the user's war; pessimistic: 6 raises a day, 12 men each, 0.1 food a man (FoodPerMan) and 1 arms a man.
        var bases = w.Nodes.Where(n => n.Kind == PlaceKind.Base && !n.Holder.Fauna).ToList();
        var b = bases[rng.Next(bases.Count)];
        if (w.TryConsume(b.Id, "food", 1.2)) { warFood += 1.2; touched.Add(b.Id); }
        if (w.TryConsume(b.Id, "arms", 12)) warArms += 12;
    }

    var before = eaters.Select(n => Goods.Food.Sum(g => n.Stock[(int)g])).ToArray();
    w.Step(1.0);
    for (int i = 0; i < eaters.Count; i++)
    {
        var n = eaters[i];
        double now = Goods.Food.Sum(g => n.Stock[(int)g]), mk = Goods.Food.Sum(g => n.Make[(int)g] * n.Holder.FoodMult) / 24;
        double alone = Math.Max(0, before[i] + mk - w.FoodNeed(n) / 24);          // make, then eat: nothing else touched it
        bool capped = before[i] + mk >= 2 * w.FoodTarget(n) - 1e-6;                // at the cap: the spill makes the form's min() exact anyway
        if (!capped && Math.Abs(now - alone) > 1e-6) touched.Add(n.Id);
        if (n.Id == Environment.GetEnvironmentVariable("FC_NODE") && Math.Abs(now - alone) > 1e-9)
            Console.WriteLine($"    probe h{h}: before {before[i]:F4} now {now:F4} alone {alone:F4} besieged {n.Besieged} cap {2 * w.FoodTarget(n):F2} make {mk:F4}");          // raid loot, a caravan in or out, the war's draw
    }
    maxCaravans = Math.Max(maxCaravans, w.Caravans.Count);
    foreach (var c in w.Caravans) if (Goods.IsFood(c.Good)) exported.Add(c.From);
    foreach (var e in w.Events)
    {
        if (e.Seq <= lastSeq) continue;
        lastSeq = e.Seq;
        if (e.Key == "caravan_arrived" && e.GoodKey.StartsWith("food", StringComparison.Ordinal))
        {
            imported[e.Node] = imported.GetValueOrDefault(e.Node) + e.Amount;
            if (h > 24 * 30) { foodArrivals++; foodUnits += e.Amount; }
        }
        else if (e.Key == "caravan_arrived" && h > 24 * 30) otherArrivals++;
        else if (e.Key == "caravan_raided" && h > 24 * 30) raids++;
        else if (e.Key == "famine" && h > 24 * 30) famines++;
    }

    if (h % 24 == 0)
        foreach (var n in eaters) curve[n.Id][h / 24] = w.Shortage(n, "food");
    if (h > 24 * 30) caravanHours += w.Caravans.Count(c => !c.Smuggler);
}

int[] marks = [0, 1, 2, 3, 5, 7, 10, 14, 21, 30, 45, 60, 90, 120, 180, 365];
marks = marks.Where(m => m <= days).ToArray();
Console.WriteLine($"  caravans at most {maxCaravans}; war draw paid {warFood:F0} food, {warArms:F0} arms");
Console.WriteLine();
Console.WriteLine("  places short of food (of " + eaters.Count + "):");
Console.WriteLine("    day   " + string.Join("", marks.Select(m => $"{m,6}")));
foreach (var (label, lo) in new[] { (">=10%", 0.10), (">=50%", 0.50), (">=85% (famine)", 0.85), ("100% (empty)", 0.999999) })
    Console.WriteLine($"    {label,-15}" + string.Join("", marks.Select(m => $"{eaters.Count(n => curve[n.Id][m] >= lo),6}")));

// A/B summary over days 30..days (after the first month's settling): level, spread, drift, churn, trade
{
    int from = Math.Min(30, days), span = days - from + 1;
    double Mean(Node n) { double m = 0; for (int t = from; t <= days; t++) m += curve[n.Id][t]; return m / span; }
    double Sd(Node n) { double m = Mean(n), v = 0; for (int t = from; t <= days; t++) v += (curve[n.Id][t] - m) * (curve[n.Id][t] - m); return Math.Sqrt(v / span); }
    int Flips(Node n) { int f = 0; for (int t = from + 1; t <= days; t++) if ((curve[n.Id][t] >= 0.5) != (curve[n.Id][t - 1] >= 0.5)) f++; return f; }
    double popW = eaters.Sum(n => w.FoodNeed(n));
    double level = eaters.Sum(n => Mean(n) * w.FoodNeed(n)) / popW;
    double atStart = eaters.Sum(n => curve[n.Id][from] * w.FoodNeed(n)) / popW, atEnd = eaters.Sum(n => curve[n.Id][days] * w.FoodNeed(n)) / popW;
    double mid = eaters.Sum(n => curve[n.Id][(from + days) / 2] * w.FoodNeed(n)) / popW;
    var sorted = eaters.Select(Mean).OrderBy(x => x).ToArray();
    double p90 = sorted[(int)(0.9 * (sorted.Length - 1))];
    Console.WriteLine();
    Console.WriteLine($"  AB days {from}-{days}: people-weighted shortage {100 * level:F1}% (day {from} {100 * atStart:F1}%, day {(from + days) / 2} {100 * mid:F1}%, day {days} {100 * atEnd:F1}%; drift last half {100 * (atEnd - mid):+0.0;-0.0}%)");
    Console.WriteLine($"  AB spread: places mostly fed (<10%) {eaters.Count(n => Mean(n) < 0.1)}, short 10-50% {eaters.Count(n => Mean(n) is >= 0.1 and < 0.5)}, short 50%+ {eaters.Count(n => Mean(n) >= 0.5)}, empty all the time {eaters.Count(n => Mean(n) > 0.999)}; 90th percentile {100 * p90:F0}%");
    Console.WriteLine($"  AB churn: mean day-to-day wobble (sd) {100 * eaters.Average(Sd):F1}%, places crossing 50% {eaters.Count(n => Flips(n) > 0)}, crossings {eaters.Sum(Flips)}; famine events {famines}");
    Console.WriteLine($"  AB trade per day: food caravans arrived {foodArrivals / (double)span:F1} ({foodUnits / span:F1} food), other {otherArrivals / (double)span:F1}, raids {raids / (double)span:F2}, caravans on the road {caravanHours / (24.0 * span):F1} (cap {w.Cfg.MaxCaravans})");
    var byFaction = eaters.GroupBy(n => FactionName(n.Holder.Faction)).Where(g => g.Sum(w.FoodNeed) >= 5)
        .OrderByDescending(g => g.Sum(w.FoodNeed)).Take(12)
        .Select(g => $"{g.Key} {100 * g.Sum(n => Mean(n) * w.FoodNeed(n)) / g.Sum(w.FoodNeed):F0}%");
    Console.WriteLine($"  AB by holder (people-weighted, days {from}-{days}): {string.Join("; ", byFaction)}");
}

var worst = eaters.OrderByDescending(n => w.FoodNeed(n)).Where(n => curve[n.Id][days] > 0.1).Take(8)
    .Concat(eaters.Where(n => Name(n) is "Catun" or "First Village" or "Cannibal Village").Take(3)).DistinctBy(n => n.Id).ToList();
Console.WriteLine();
Console.WriteLine("  worst towns: food shortage % by day (closed form with no imports in brackets at the last day)");
Console.WriteLine($"    {"place",-24}{"need/d",8}{"make/d",8}{"target",9}{"in",8}" + string.Join("", marks.Select(m => $"{m,5}")));
double worstErr = 0;
foreach (var n in worst)
{
    double M = Goods.Food.Where(n.Culture.Eats).Sum(g => n.Make[(int)g] * n.Holder.FoodMult);
    var row = curve[n.Id];
    Console.WriteLine($"    {Name(n),-24}{w.FoodNeed(n),8:F1}{M,8:F1}{w.FoodTarget(n),9:F0}{imported.GetValueOrDefault(n.Id),8:F0}"
        + string.Join("", marks.Select(m => $"{100 * row[m],5:F0}")) + $"  [{100 * Predicted(n, days),3:F0}]");
}

// brute-force check of the closed form: every place that got no food by caravan must follow it to rounding, every day
int checkedPlaces = 0;
string worstAt = "";
foreach (var n in eaters)
{
    if (imported.ContainsKey(n.Id) || exported.Contains(n.Id) || touched.Contains(n.Id) || n.Besieged) continue;
    checkedPlaces++;
    for (int t = 0; t <= days; t++)
    {
        double e = Math.Abs(curve[n.Id][t] - Predicted(n, t));
        if (e > worstErr) { worstErr = e; worstAt = $"{Name(n)} ({n.Id}, {n.Kind}, need {w.FoodNeed(n):F2}, make {string.Join("/", Goods.Food.Select(g => n.Make[(int)g]))}, eats {string.Join("/", Goods.Food.Select(g => n.Culture.Eats(g) ? 1 : 0))}) day {t}: run {curve[n.Id][t]:F3}, form {Predicted(n, t):F3}"; }
    }
}
Console.WriteLine();
Console.WriteLine($"  closed form vs run, {checkedPlaces} places with no food caravan in or out, every day: max error {worstErr:E2} at {worstAt}");

if (csv != null)
{
    using var f = new StreamWriter(csv);
    f.WriteLine("place,id,need,make,day,shortage");
    foreach (var n in eaters)
    {
        double M = Goods.Food.Where(n.Culture.Eats).Sum(g => n.Make[(int)g] * n.Holder.FoodMult);
        for (int t = 0; t <= days; t++) f.WriteLine($"\"{Name(n)}\",{n.Id},{w.FoodNeed(n):F3},{M:F3},{t},{curve[n.Id][t]:F5}");
    }
}

return 0;

string? Arg(string name)
{
    int i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

static void ApplyFix(SupplyWorld w, string fix, PopulationData pop, IReadOnlyList<PlaceSpec> specs, IReadOnlyDictionary<string, string> names, double farm, double shop, double budget)
{
    if (fix == "none") return;
    if (fix is not ("people" or "people+market" or "people+handmade" or "people+mazal")) throw new ArgumentException($"unknown fix '{fix}'");
    int changed = 0;
    double before = 0, after = 0;
    foreach (var site in pop.Sites)
    {
        if (w.Find($"town:{site.InstanceId}") is not { } n) continue;
        var (res, sol) = People(pop, site);
        before += n.Residents + n.Soldiers;
        after += res + sol;
        if (res != n.Residents || sol != n.Soldiers) changed++;
        n.Residents = res;
        n.Soldiers = sol;
    }

    Console.WriteLine($"  fix people: {changed} places recounted by the game's own rules; people {before:F0} -> {after:F0}");
    if (fix == "people+handmade") { Handmade(w, pop, budget); return; }
    if (fix == "people+mazal") { MazalPlaces(w, names, budget); return; }
    if (fix != "people+market") return;

    // market: a farming place grows farm x its own need a day (at least the old flat rate), split over its farm lines; a place with a food
    // shop and no farm restocks shop x its own need in its shop's lines it eats (the game's shops restock food; claim: local, not imported)
    int farms = 0, shops = 0;
    foreach (var sp in specs)
    {
        if (w.Find($"town:{sp.InstanceId}") is not { } n || n.Holder.Fauna || n.Kind == PlaceKind.Lair) continue;
        double need = w.FoodNeed(n);
        var farmLines = sp.FarmFoodLines.Where(Goods.IsFood).ToList();
        var shopLines = sp.ShopFoodLines.Where(g => Goods.IsFood(g) && n.Culture.Eats(g)).ToList();
        if (farmLines.Count > 0)
        {
            double old = farmLines.Sum(g => n.Make[(int)g]);
            double total = Math.Max(old, farm * need);
            foreach (var g in farmLines) n.Make[(int)g] = total / farmLines.Count;
            farms++;
        }
        else if (shopLines.Count > 0 && need > 0)
        {
            foreach (var g in shopLines) n.Make[(int)g] = shop * need / shopLines.Count;
            shops++;
        }
    }

    Console.WriteLine($"  fix market: {farms} farming places grow {farm:F2} x their need, {shops} shop places restock {shop:F2} x their need");
}

// Seeding B, hand-designed in the shape of the shared map's Draft 18 (2026-12-04): food comes only from a few deposits per major, in its
// counts, so the imbalance is designed and the rest is trade. Grain 16 (Holy Nation 7, United Cities 2, Slave Traders 2, Shek 1, Swampers 4:
// riceweed, so the rice line), Produce 11 (Western Hive 10, United Cities 1: greenfruit and cactus), Meat 7 (Cannibals 7). Within a faction
// the deposits go to its resource places first (villages, farms, camps), then its bases, most people first. Every deposit makes the same,
// and all of them together make budget x the world's need (the same total as seeding A, so only where it grows differs). Nothing else
// makes food.
static void Handmade(SupplyWorld w, PopulationData pop, double budget)
{
    (string Faction, Good[] Lines, int Count)[] plan =
    [
        ("The Holy Nation", [Good.Grain], 7), ("United Cities", [Good.Grain], 2), ("Slave Traders", [Good.Grain], 2),
        ("Shek Kingdom", [Good.Grain], 1), ("Swampers", [Good.Rice], 4),
        ("Western Hive", [Good.Fruit, Good.Cactus], 10), ("United Cities", [Good.Fruit, Good.Cactus], 1),
        ("Cannibals", [Good.Meat], 7),
    ];
    foreach (var n in w.Nodes) foreach (var g in Goods.Food) n.Make[(int)g] = 0;
    double need = w.Nodes.Where(n => !n.Holder.Fauna && n.Kind != PlaceKind.Lair).Sum(w.FoodNeed);
    int deposits = plan.Sum(p => p.Count);
    double each = budget * need / deposits;
    var used = new HashSet<string>(StringComparer.Ordinal);
    var log = new List<string>();
    foreach (var (faction, lines, count) in plan)
    {
        var picks = w.Nodes.Where(n => !n.Holder.Fauna && n.Kind is PlaceKind.Resource or PlaceKind.Base && !used.Contains(n.Id)
                && string.Equals(pop.Db.Find(n.Holder.Faction)?.Name, faction, StringComparison.Ordinal))
            .OrderBy(n => n.Kind == PlaceKind.Resource ? 0 : 1).ThenByDescending(n => n.Residents + n.Soldiers).ThenBy(n => n.Id, StringComparer.Ordinal)
            .Take(count).ToList();
        foreach (var n in picks)
        {
            used.Add(n.Id);
            foreach (var g in lines) n.Make[(int)g] = each / lines.Length / n.Holder.FoodMult;
        }

        log.Add($"{faction} {string.Join("+", lines)} {picks.Count}/{count}");
    }

    Console.WriteLine($"  fix handmade: {used.Count} deposits of {deposits} placed, {each:F1} food a day each ({budget:F3} x the world's need {need:F1}): {string.Join("; ", log)}");
}

// Seeding B2: the food deposits exactly where the shared map places them (its Deposits rings, read off the page on 2026-12-04 with one
// good selected at a time; the page gives no yields, so every deposit makes the same, budget x the world's need in all). By place name,
// with how many places of that name carry a ring: every one of our places of that name must be found, or the run stops.
static void MazalPlaces(SupplyWorld w, IReadOnlyDictionary<string, string> names, double budget)
{
    (string Name, Good[] Lines, int Count)[] plan =
    [
        ("Holy Farm", [Good.Grain], 6), ("Bad Teeth", [Good.Grain], 1),                                  // Holy Nation
        ("Farming Village", [Good.Grain], 1), ("Clownsteady", [Good.Grain], 1),                         // United Cities
        ("Slave Farm", [Good.Grain], 1), ("Slave Farm South", [Good.Grain], 1),                         // Slave Traders
        ("Squin", [Good.Grain], 1),                                                                     // Shek Kingdom
        ("Swamp Village", [Good.Rice], 2), ("Mud Town", [Good.Rice], 1), ("Shark", [Good.Rice], 1),     // Swampers: riceweed
        ("Hive Village", [Good.Fruit, Good.Cactus], 8), ("Distant Hive Village", [Good.Fruit, Good.Cactus], 2),   // Western Hive
        ("Catun", [Good.Fruit, Good.Cactus], 1),                                                        // United Cities
        ("Cannibal Capital", [Good.Meat], 1), ("Cannibal Village", [Good.Meat], 5), ("First Village", [Good.Meat], 1),   // Cannibals
    ];
    foreach (var n in w.Nodes) foreach (var g in Goods.Food) n.Make[(int)g] = 0;
    double need = w.Nodes.Where(n => !n.Holder.Fauna && n.Kind != PlaceKind.Lair).Sum(w.FoodNeed);
    int deposits = plan.Sum(p => p.Count);
    double each = budget * need / deposits;
    var log = new List<string>();
    int placed = 0;
    foreach (var (name, lines, count) in plan)
    {
        var found = w.Nodes.Where(n => names.TryGetValue(n.Id, out var nm) && nm == name && !n.Holder.Fauna && n.Kind != PlaceKind.Lair).ToList();
        if (found.Count != count) log.Add($"{name}: ring count {count}, our places {found.Count}");
        foreach (var n in found.Take(count))
        {
            foreach (var g in lines) n.Make[(int)g] = each / lines.Length / n.Holder.FoodMult;
            placed++;
        }
    }

    Console.WriteLine($"  fix mazal: {placed} of {deposits} deposits placed, {each:F1} food a day each ({budget:F3} x the world's need {need:F1})"
        + (log.Count > 0 ? "; MISMATCH: " + string.Join("; ", log) : "; every name matched its ring count"));
}

// The people a town spawns, by the engine's rules (Meitou.Data ResidentHomes.Entries, PopulationSystem.BarEntries / BarCount,
// SquadFactory.ExpectedSize): v0 squads of each resident entry (faction's then town's, first of a template wins), the expected number of
// bar squads (floor(v1 x 0.5 x 0.01 x v0) when v0 > 2, then one more per roll of 0..100 at most v1, stopping at the first miss, v0 at most),
// each squad its expected size (a member entry is v0 when v1 is 0 or 100, else (v0 + v1) / 2).
static (int Residents, int Soldiers) People(PopulationData pop, TownSite site)
{
    var town = site.Town;
    int fi = town.Faction is { } fid ? pop.FactionIndex(fid) : -1;
    var faction = fi >= 0 ? pop.Factions[fi] : null;
    double res = 0, sol = 0;
    foreach (var e in ResidentHomes.Entries(town, faction)) Add(e.Id, e.V0, false);
    foreach (var e in PopulationSystem.BarEntries(town, faction)) Add(e.Id, ExpectedBar(e.V0, e.V1), true);
    return ((int)Math.Round(res), (int)Math.Round(sol));

    void Add(string id, double squads, bool bar)
    {
        if (pop.Db.Find(id) is not { } rec || !SquadFactory.IsTemplate(rec)) return;
        var sq = SquadTemplate.From(rec);
        double people = squads * SquadFactory.ExpectedSize(sq, 1f);
        bool military = !bar && !sq.IsTrader && (sq.RoamingMilitary || sq.BuildingDesignation is 2 or 5 or 8 or 10);
        if (military) sol += people;
        else res += people;
    }
}

static double ExpectedBar(int v0, int v1)
{
    int n0 = v0 > 2 ? (int)(v1 * 0.5 * 0.009999999776482582 * v0) : 0;
    double p = Math.Clamp((v1 + 1) / 101.0, 0, 1), e = n0, pk = 1;
    for (int k = n0; k < v0; k++) { pk *= p; e += pk; }
    return Math.Min(v0, e);
}

static GameInstall? FindKenshi()
{
    var env = Environment.GetEnvironmentVariable("PZA_KENSHI");
    if (!string.IsNullOrWhiteSpace(env) && GameInstall.IsValid(env)) return GameInstall.Open(env);
    const string steamDefault = @"C:\Program Files (x86)\Steam\steamapps\common\Kenshi";
    if (GameInstall.IsValid(steamDefault)) return GameInstall.Open(steamDefault);
    return GameInstall.Locate();
}
