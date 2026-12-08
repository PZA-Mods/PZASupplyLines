// PZA's Supply Lines: Logistics Core #57's raid protocol (its docs/balance-runner.md, "Raids and shocks") run on our world, so the two
// economies are scored by the same yardstick. Author: PZA. Licence: GPLv3 or later. Never shipped; reads Kenshi's base files, starts nothing.
//
//   dotnet run --project tools/RaidAB -c Release -- [--floor <days>] [--seeds 0,1,2] [--out <file>]
//
// Per seed: one 150-day run with no player, and 8 runs of 110 days where the player presses one major from day 11 for 30 days
// ("--pressure person"). Ported from #57, by its own numbers:
//   war bands   every 5-9 days, the Holy Nation against the United Cities and the Shek (both ways) and the Cannibals against every major,
//               at a node of the enemy within 5 road days; wins 40%
//   minors      3% a day per town of a major with a lair or a minor's place within 3 road days; wins 40%
//   wild        1% a day per working node of a major; wins 30%
//   leave-alone a faction fed under 60% over the last week is left alone by bands and minors
//   won raid    a quarter of each stored good (our ApplyRaidShock at 0.25, half to the raider's nearest node for a band), and the node's
//               food making stops 3 days (its "workers out"); a second loss within 7 days stops it 5 days (#57's wreck + 3-7 day rebuild)
//   shocks      a food deposit fails 3-7 days at 0.3% a day (our own road hazards stand in for its lost shipments)
//   player      every 2 days raids the node making the largest share of the faction's food, preferring one that lost within 7 days, wins 90%;
//               on the days between ambushes the biggest caravan bound for the faction (food counts double), wins 90%
//   collapse    a faction ate under half its food over 7 days (#57 also asks for no squad raised in 9; we raise none, so that half always holds)
// Fed = 1 - (hunger added) / (food needed), per faction per day, from the world's own Hunger counter.
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Population;
using PZA.SupplyLines;
using PZA.SupplyLines.Meitou.Game;

double floorDays = Arg("--floor") is { } fl ? double.Parse(fl, System.Globalization.CultureInfo.InvariantCulture) : 2;
ulong[] seeds = (Arg("--seeds") ?? "0,1,2").Split(',').Select(ulong.Parse).ToArray();
string? outFile = Arg("--out");
bool regions = Arg("--regions") is not "off";
double forage = Arg("--forage") is { } fo ? double.Parse(fo, System.Globalization.CultureInfo.InvariantCulture) : 0.3;
double D(string name, double def) => Arg(name) is { } v ? double.Parse(v, System.Globalization.CultureInfo.InvariantCulture) : def;
double localShare = D("--local", 0.4), regionSurplus = D("--surplus", 1.25), farmOwn = D("--own", 1.25);

var install = FindKenshi() ?? throw new InvalidOperationException("Kenshi install not found (set PZA_KENSHI).");
var db = GameDatabase.Load(LoadOrder.BaseGame(install));
var levels = WorldBoot.LoadLevels(install, db);
var layouts = WorldBoot.LevelLayouts(db, levels);
var townBuildings = TownBuildings.Build(db, levels, layouts, (_, _) => 0f);
var towns = levels.Towns().ToList();
var pop = PopulationData.Create(db, towns, buildings: townBuildings, roads: levels.Roads(), townZones: levels.TownZones(), level: levels.Level);
var catalog = ItemCatalog.FromDatabase(db);
var (specs, names) = PlaceReader.Read(pop, catalog);
string FactionName(string id) => pop.Db.Find(id)?.Name is { Length: > 0 } fn ? fn : id;

string[] majors = ["The Holy Nation", "Slave Traders", "Shek Kingdom", "Tech Hunters", "Western Hive", "Swampers", "Cannibals", "United Cities"];
var wars = new List<(string A, string B)> { ("The Holy Nation", "United Cities"), ("United Cities", "The Holy Nation"),
    ("The Holy Nation", "Shek Kingdom"), ("Shek Kingdom", "The Holy Nation") };
foreach (var m in majors) if (m != "Cannibals") wars.Add(("Cannibals", m));

var log = new System.Text.StringBuilder();
void Say(string s) { Console.WriteLine(s); log.AppendLine(s); }
Say($"RaidAB: #57's raid protocol on Supply Lines, floor {floorDays:0.##} days, regions {regions}, forage fed {forage:0.##}, seeds {string.Join(",", seeds)}");

if (Arg("--map") is { } mapFile)                                      // the real map for a picture: places, roads, who feeds whom
{
    var cfgM = new SupplyConfig();
    var wm = new SupplyWorld(PlaceBuilder.BuildNodes(specs, cfgM), cfgM);
    wm.Roads = RoadBuilder.Build(pop, wm);
    var nodesOut = wm.Nodes.Select(n => new Dictionary<string, object> { ["id"] = n.Id, ["name"] = names.GetValueOrDefault(n.Id, n.Id),
        ["x"] = n.X, ["z"] = n.Z, ["faction"] = FactionName(n.Holder.Faction), ["kind"] = n.Kind.ToString(), ["fauna"] = n.Holder.Fauna,
        ["feeds"] = n.Feeds, ["make"] = Goods.Food.Sum(g => n.Make[(int)g]), ["need"] = wm.FoodNeed(n) }).ToList();
    var edgesOut = wm.Roads.Edges.Select(e => new[] { e.From, e.To }).ToList();
    File.WriteAllText(mapFile, System.Text.Json.JsonSerializer.Serialize(new { nodes = nodesOut, edges = edgesOut }));
    Console.WriteLine($"map: {nodesOut.Count} places, {edgesOut.Count} roads -> {mapFile}");
    return 0;
}
var rows = new List<Result>();
foreach (var seed in seeds)
{
    rows.Add(Run(seed, null, 150));
    foreach (var m in majors) rows.Add(Run(seed, m, 110));
}

Say("");
Say("| Run | Seed | Collapsed (day) | Lowest fed (7 days) | Fed at the end | Raids won on it (bands / minors / wild / player) | Ambushes |");
Say("| --- | --- | --- | --- | --- | --- | --- |");
foreach (var r in rows)
    foreach (var f in majors)
    {
        var s = r.By[f];
        if (r.Player != null && f != r.Player && s.CollapseDay < 0) continue;      // a player run lists its target and any side collapse
        Say($"| {(r.Player == null ? "no player" : "player on " + r.Player)}{(r.Player != null && f != r.Player ? $" (side: {f})" : r.Player == null ? $" ({f})" : "")} | {r.Seed} | {(s.CollapseDay < 0 ? "no" : $"day {s.CollapseDay}")} | {100 * s.Lowest:F0}% (day {s.LowestDay}) | {100 * s.End:F0}% | {s.Bands} / {s.Minors} / {s.Wild} / {s.Player} | {s.Ambushes} |");
    }

var none = rows.Where(r => r.Player == null).ToList();
var press = rows.Where(r => r.Player != null).ToList();
int noPlayerCollapses = none.Sum(r => r.By.Values.Count(s => s.CollapseDay >= 0));
int targetCollapses = press.Count(r => r.By[r.Player!].CollapseDay >= 0);
int recovered = press.Count(r => r.By[r.Player!].CollapseDay >= 0 && r.By[r.Player!].End >= 0.5);
int side = press.Sum(r => r.By.Count(kv => kv.Key != r.Player && kv.Value.CollapseDay >= 0));
int sideStuck = press.Sum(r => r.By.Count(kv => kv.Key != r.Player && kv.Value.CollapseDay >= 0 && kv.Value.End < 0.5));
Say("");
Say($"SUMMARY floor {floorDays:0.##}: collapses with no player {noPlayerCollapses} (of {none.Count} runs); raided majors that collapse {targetCollapses} of {press.Count}; " +
    $"back to half fed by day 110 {recovered} of {targetCollapses}; side collapses {side}, still under half fed at the end {sideStuck}");
Say($"  worst-fed town of a pressed major (7 days): median {100 * Median(press.Select(r => r.By[r.Player!].TownLowest)):F0}%, under half fed in {press.Count(r => r.By[r.Player!].TownLowest < 0.5)} of {press.Count}");
foreach (var r in press) Say($"    {r.Player} seed {r.Seed}: faction low {100 * r.By[r.Player!].Lowest:F0}%, worst town {r.By[r.Player!].TownName} {100 * r.By[r.Player!].TownLowest:F0}%");
Say($"  empty places at the end: most {rows.Max(r => r.Empty)}, runs with any {rows.Count(r => r.Empty > 0)} of {rows.Count}");
Say($"  lowest 7-day fed of a pressed major, median {100 * Median(press.Select(r => r.By[r.Player!].Lowest)):F0}%, worst {100 * press.Min(r => r.By[r.Player!].Lowest):F0}%");
if (outFile != null) File.WriteAllText(outFile, log.ToString());
return 0;

Result Run(ulong seed, string? player, int days)
{
    var cfg = new SupplyConfig { FoodFloorDays = floorDays, Regions = regions, ForageFed = forage, RegionLocalShare = localShare,
        RegionSurplus = regionSurplus, FarmOwnMult = farmOwn };
    var nodes = PlaceBuilder.BuildNodes(specs, cfg);
    var w = new SupplyWorld(nodes, cfg) { RngSeed = seed * 0x9E3779B97F4A7C15UL + 1 };
    w.Roads = RoadBuilder.Build(pop, w);
    w.IsHostile = (a, b) => a != b && ((a == "The Holy Nation" && b is "Shek Kingdom" or "United Cities")
                                    || (b == "The Holy Nation" && a is "Shek Kingdom" or "United Cities"));
    w.Seed();
    if (seed == seeds[0] && player == null)
        Console.WriteLine($"  regions: {PlaceBuilder.LastFedTowns} towns fed by {PlaceBuilder.LastSources} sources, {PlaceBuilder.LastMarketFactions} factions fed from market towns");
    var rng = new Random(1000 + (int)seed * 31 + (player == null ? 0 : Array.IndexOf(majors, player) + 1));
    double roadDay = 24 * cfg.CaravanSpeed;

    string Fac(Node n) => FactionName(n.Holder.Faction);
    var eaters = w.Nodes.Where(n => w.FoodNeed(n) > 0 && n.Kind != PlaceKind.Lair && !n.Holder.Fauna).ToList();
    if (Arg("--regions-detail") != null && player == null && seed == seeds[0])
        foreach (var m in majors)
        {
            var e = eaters.Where(n => Fac(n) == m).ToList();
            double need = e.Sum(w.FoodNeed), fed = e.Where(n => n.Feeds > 0).Sum(n => n.Feeds);
            Console.WriteLine($"    {m}: {e.Count} eaters, need {need:F1}/d; sources {e.Count(n => n.Feeds > 0)} feeding {fed:F1}/d; " +
                $"farms {e.Count(n => n.Make.Take(5).Sum() > w.FoodNeed(n) * 1.1)}; biggest maker {e.Max(n => n.Make.Take(5).Sum()):F1}/d ({100 * e.Max(n => n.Make.Take(5).Sum()) / Math.Max(1e-9, e.Sum(n => n.Make.Take(5).Sum())):F0}% of the faction's)");
        }
    var of = majors.ToDictionary(m => m, m => eaters.Where(n => Fac(n) == m).ToList());
    var owned = majors.ToDictionary(m => m, m => w.Nodes.Where(n => Fac(n) == m && !n.Holder.Fauna).ToList());
    var stats = majors.ToDictionary(m => m, _ => new FactionStat());
    var townDays = new Dictionary<string, List<double>>(StringComparer.Ordinal);
    var fedDays = majors.ToDictionary(m => m, _ => new List<double>());
    var lastLoss = new Dictionary<string, int>(StringComparer.Ordinal);
    var off = new Dictionary<string, (int Until, double[] Make)>(StringComparer.Ordinal);   // food making stopped until a day
    var nextBand = wars.ToDictionary(x => x, _ => 5 + rng.Next(5));
    var majorSet = majors.ToHashSet();
    var minorNear = majors.ToDictionary(m => m, m => of[m].Where(n => Near(w, n.Id, roadDay * 3).Any(x => x.Kind == PlaceKind.Lair
        || (!majorSet.Contains(Fac(x)) && !x.Holder.Fauna && x.Holder.Faction != n.Holder.Faction))).Select(n => n.Id).ToHashSet());

    double Week(string f) { var l = fedDays[f]; return l.Count == 0 ? 1 : l.TakeLast(7).Average(); }
    double FoodMake(Node n) => Goods.Food.Where(n.Culture.Eats).Sum(g => n.Make[(int)g]);

    void StopFood(Node n, int day, int forDays)
    {
        if (!off.TryGetValue(n.Id, out var o)) { o = (0, Goods.Food.Select(g => n.Make[(int)g]).ToArray()); foreach (var g in Goods.Food) n.Make[(int)g] = 0; }
        off[n.Id] = (Math.Max(o.Until, day + forDays), o.Make);
    }

    void Hit(Node target, int day, string? raiderFaction)
    {
        Node? home = raiderFaction != null && owned.TryGetValue(raiderFaction, out var mine) && mine.Count > 0
            ? mine.OrderBy(x => (x.X - target.X) * (x.X - target.X) + (x.Z - target.Z) * (x.Z - target.Z)).First() : null;
        w.ApplyRaidShock(target.Id, home?.Id, 0.25, raiderFaction);
        bool repeat = lastLoss.TryGetValue(target.Id, out int last) && day - last <= 7;
        StopFood(target, day, repeat ? 5 : 3);
        lastLoss[target.Id] = day;
    }

    for (int day = 1; day <= days; day++)
    {
        foreach (var (id, o) in off.ToList())
            if (o.Until <= day && w.Find(id) is { } back) { foreach (var g in Goods.Food) back.Make[(int)g] = o.Make[Array.IndexOf(Goods.Food.ToArray(), g)]; off.Remove(id); }

        // war bands
        foreach (var war in wars)
        {
            if (--nextBand[war] > 0) continue;
            nextBand[war] = 5 + rng.Next(5);
            if (Week(war.B) < 0.6 || owned[war.A].Count == 0) continue;
            var reach = owned[war.A].SelectMany(n => Near(w, n.Id, roadDay * 5)).Where(x => Fac(x) == war.B && FoodNeed(x) > 0).DistinctBy(x => x.Id).ToList();
            if (reach.Count == 0) continue;
            var t = reach[rng.Next(reach.Count)];
            if (rng.NextDouble() < 0.40) { Hit(t, day, war.A); stats[war.B].Bands++; }
        }
        // minors and wild beasts
        foreach (var m in majors)
        {
            bool spared = Week(m) < 0.6;
            foreach (var n in of[m])
            {
                if (!spared && n.Kind != PlaceKind.Resource && minorNear[m].Contains(n.Id) && rng.NextDouble() < 0.03 && rng.NextDouble() < 0.40) { Hit(n, day, null); stats[m].Minors++; }
                if (FoodMake(n) > 0 && rng.NextDouble() < 0.01 && rng.NextDouble() < 0.30) { Hit(n, day, null); stats[m].Wild++; }
                if (FoodMake(n) > 0 && rng.NextDouble() < 0.003) StopFood(n, day, 3 + rng.Next(5));
            }
        }
        // the player
        if (player != null && day >= 11 && day < 41)
        {
            if ((day - 11) % 2 == 0)
            {
                var t = of[player].Where(n => FoodMake(n) > 0 || off.ContainsKey(n.Id))
                    .OrderByDescending(n => lastLoss.TryGetValue(n.Id, out int ll) && day - ll <= 7 ? 1 : 0)
                    .ThenByDescending(n => off.TryGetValue(n.Id, out var o) ? o.Make.Sum() : FoodMake(n)).FirstOrDefault();
                if (t != null && rng.NextDouble() < 0.90) { Hit(t, day, null); stats[player].Player++; }
            }
            else
            {
                var ids = of[player].Select(n => n.Id).ToHashSet();
                var c = w.Caravans.Where(x => ids.Contains(x.To) && !x.Smuggler).OrderByDescending(x => x.Amount * (Goods.IsFood(x.Good) ? 2 : 1)).FirstOrDefault();
                if (c != null && rng.NextDouble() < 0.90 && w.LoseExternal(c.Id)) stats[player].Ambushes++;
            }
        }

        var need = majors.ToDictionary(m => m, m => of[m].Sum(w.FoodNeed));
        var hunger = majors.ToDictionary(m => m, m => of[m].Sum(n => n.Hunger));
        var townHunger = player == null ? null : of[player].ToDictionary(n => n.Id, n => n.Hunger);
        for (int h = 0; h < 24; h++) w.Step(1.0);
        if (townHunger != null)
            foreach (var n in of[player!])
            {
                double nd = w.FoodNeed(n);
                if (nd < 1) continue;                                                   // a town of at least 10 or so people
                if (!townDays.TryGetValue(n.Id, out var td)) townDays[n.Id] = td = [];
                td.Add(Math.Clamp(1 - (n.Hunger - townHunger[n.Id]) / nd, 0, 1));
                if (day >= 7) { double wk7 = td.TakeLast(7).Average(); if (wk7 < stats[player!].TownLowest) { stats[player!].TownLowest = wk7; stats[player!].TownName = names.GetValueOrDefault(n.Id, n.Id); } }
            }
        foreach (var m in majors)
        {
            double fed = need[m] > 0 ? Math.Clamp(1 - (of[m].Sum(n => n.Hunger) - hunger[m]) / need[m], 0, 1) : 1;
            fedDays[m].Add(fed);
            var s = stats[m];
            double wk = Week(m);
            if (day >= 7 && wk < s.Lowest) { s.Lowest = wk; s.LowestDay = day; }
            if (day >= 7 && wk < 0.5 && s.CollapseDay < 0) s.CollapseDay = day;
            s.End = wk;
        }
    }
    double FoodNeed(Node n) => w.FoodNeed(n);
    int empty = eaters.Count(n => w.Shortage(n, "food") > 0.999);
    double shortW = eaters.Sum(n => w.Shortage(n, "food") * w.FoodNeed(n)) / Math.Max(1e-9, eaters.Sum(w.FoodNeed));
    Console.WriteLine($"  seed {seed} {(player ?? "no player"),-16} done: " + string.Join(", ", majors.Select(m => $"{m} {100 * stats[m].End:F0}%{(stats[m].CollapseDay >= 0 ? $" (fell day {stats[m].CollapseDay})" : "")}")));
    Console.WriteLine($"    empty places at the end {empty} of {eaters.Count}; people-weighted stock shortage {100 * shortW:F0}%; floor food {w.FloorFood:F0}, caravans now {w.Caravans.Count}");
    return new Result(seed, player, stats, empty);
}

static IEnumerable<Node> Near(SupplyWorld w, string from, double maxCost)
{
    if (w.Roads == null) yield break;
    var dist = new Dictionary<string, double>(StringComparer.Ordinal) { [from] = 0 };
    var pq = new PriorityQueue<string, double>();
    pq.Enqueue(from, 0);
    while (pq.TryDequeue(out var u, out var d))
    {
        if (d > dist[u]) continue;
        if (u != from && w.Find(u) is { } n) yield return n;
        foreach (var e in w.Roads.Neighbors(u))
        {
            string v = e.Other(u);
            double nd = d + e.Cost;
            if (nd <= maxCost && nd < dist.GetValueOrDefault(v, double.PositiveInfinity)) { dist[v] = nd; pq.Enqueue(v, nd); }
        }
    }
}

static double Median(IEnumerable<double> xs) { var a = xs.OrderBy(x => x).ToArray(); return a.Length == 0 ? 0 : a[a.Length / 2]; }

string? Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }

static GameInstall? FindKenshi()
{
    var env = Environment.GetEnvironmentVariable("PZA_KENSHI");
    if (!string.IsNullOrWhiteSpace(env) && GameInstall.IsValid(env)) return GameInstall.Open(env);
    const string steamDefault = @"C:\Program Files (x86)\Steam\steamapps\common\Kenshi";
    if (GameInstall.IsValid(steamDefault)) return GameInstall.Open(steamDefault);
    return GameInstall.Locate();
}

sealed class FactionStat { public int CollapseDay = -1, LowestDay, Bands, Minors, Wild, Player, Ambushes; public double Lowest = 1, End = 1, TownLowest = 1; public string TownName = ""; }
sealed record Result(ulong Seed, string? Player, Dictionary<string, FactionStat> By, int Empty);
