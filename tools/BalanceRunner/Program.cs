// PZA's Supply Lines: 90-day multi-seed economy balance runner (synthetic or real 4-file Kenshi map). Author: PZA. Licence: GPLv3 or later.
using System.Diagnostics;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Population;
using PZA.SupplyLines;
using PZA.SupplyLines.Meitou.Game;
using PZA.SupplyLines.Testing;

bool realMap = args.Contains("--real-map");
var posArgs = args.Where(a => !a.StartsWith("--")).ToArray();
int seeds = posArgs.Length > 0 && int.TryParse(posArgs[0], out int sArg) ? Math.Clamp(sArg, 1, 200) : (realMap ? 5 : 20);
int days = posArgs.Length > 1 && int.TryParse(posArgs[1], out int dArg) ? Math.Clamp(dArg, 1, 180) : 90;
int placeCount = posArgs.Length > 2 && int.TryParse(posArgs[2], out int pArg) ? Math.Clamp(pArg, 10, 300) : 60;

IReadOnlyList<PlaceSpec>? realSpecs = null;
IReadOnlyDictionary<string, string>? realNames = null;
PopulationData? realPop = null;
if (realMap)
{
    var install = FindKenshi() ?? throw new InvalidOperationException("Kenshi install not found (set PZA_KENSHI).");
    var db = GameDatabase.Load(LoadOrder.BaseGame(install));
    var levels = WorldBoot.LoadLevels(install, db);
    var layouts = WorldBoot.LevelLayouts(db, levels);
    var townBuildings = TownBuildings.Build(db, levels, layouts, (_, _) => 0f);
    var towns = levels.Towns().ToList();
    realPop = PopulationData.Create(db, towns, buildings: townBuildings, roads: levels.Roads(), townZones: levels.TownZones(), level: levels.Level);
    var catalog = ItemCatalog.FromDatabase(db);
    (realSpecs, realNames) = PlaceReader.Read(realPop, catalog);
    Console.WriteLine($"Loaded real Kenshi map: {realSpecs.Count} places, {catalog.Cultures.Count} cultures, {catalog.Items.Count} sorted items");
}

long totalArrivals = 0, totalRaids = 0, totalFamines = 0;
long totalSmugArrivals = 0, totalBusts = 0, totalSieges = 0, totalSiegeLifts = 0, totalTownRaids = 0;
int maxActiveCaravans = 0, week12Arrivals = 0;
double maxLedgerErr = 0, maxMoneyErr = 0, sumStepMs = 0, minPrice = double.MaxValue, maxPrice = 0;
double minContraPrice = double.MaxValue, maxContraPrice = 0;
double minPurse = double.MaxValue, maxPurse = 0;
double startTreasurySum = 0, endTreasurySum = 0;
int zeroTreasuryTowns = 0, totalInhabitedTowns = 0;
int totalSteps = 0;
var famineByNode = new Dictionary<string, int>(StringComparer.Ordinal);

for (ulong seed = 1; seed <= (ulong)seeds; seed++)
{
    SupplyWorld w;
    if (realMap)
    {
        var nodes = PlaceBuilder.BuildNodes(realSpecs!);
        w = new SupplyWorld(nodes) { RngSeed = seed * 0x9E3779B97F4A7C15UL + 1 };
        w.Roads = RoadBuilder.Build(realPop!, w);
        w.IsHostile = (a, b) => a != b && ((a == "The Holy Nation" && b is "Shek Kingdom" or "United Cities")
                                        || (b == "The Holy Nation" && a is "Shek Kingdom" or "United Cities"));
    }
    else
    {
        w = RandomWorld.Make(seed, placeCount);
        w.RngSeed = seed * 0x9E3779B97F4A7C15UL + 1;
        for (int i = 0; i < placeCount; i++)
        {
            var n = w.Nodes[i];
            if (n.Kind == PlaceKind.Lair || n.Holder.Fauna) continue;
            if (i % 7 == 0)
            {
                n.Culture = n.Culture with { ContrabandIllegal = false, ContrabandMarkup = 1.0 };
                n.Make[(int)Good.Contraband] = Math.Max(n.Make[(int)Good.Contraband], 2.5);
            }
            else if (i % 5 is 1 or 2)
            {
                n.Culture = n.Culture with { ContrabandIllegal = true, ContrabandMarkup = 12.0 };
            }
        }
        w.Seed();
        var roads = new RoadGraph();
        for (int i = 0; i < placeCount; i++)
        {
            w.Nodes[i].X = (i % 10) * 6000;
            w.Nodes[i].Z = (i / 10) * 6000;
            roads.Add(w.Nodes[i].Id, w.Nodes[(i + 1) % placeCount].Id, 6000, 0.03);
            if (i + 10 < placeCount) roads.Add(w.Nodes[i].Id, w.Nodes[i + 10].Id, 6000, 0.03);
        }
        w.Roads = roads;
        w.IsHostile = (a, b) => a != b && ((a == "Holy Nation" && b == "Shek Kingdom") || (b == "Holy Nation" && a == "Shek Kingdom"));
    }

    startTreasurySum += w.TotalTreasury();
    long lastSeq = 0;
    string? besiegedId = null;
    int siegeUntilHour = -1;
    int nCount = w.Nodes.Count;
    long t0 = Stopwatch.GetTimestamp();
    for (int h = 0; h < days * 24; h++)
    {
        if (besiegedId != null && h >= siegeUntilHour)
        {
            w.SetBesieged(besiegedId, false);
            besiegedId = null;
        }
        if (h > 0 && h % 240 == 0 && besiegedId == null)
        {
            int targetIdx = (int)((seed * 31 + (ulong)h) % (ulong)nCount);
            var target = w.Nodes[targetIdx];
            if (target.Kind != PlaceKind.Lair && !target.Holder.Fauna && target.Residents > 0 && w.SetBesieged(target.Id, true))
            {
                besiegedId = target.Id;
                siegeUntilHour = h + 96;
            }
        }
        if (h > 0 && h % 168 == 0)
        {
            int targetIdx = (int)((seed * 17 + (ulong)h) % (ulong)nCount);
            int raiderIdx = (targetIdx + 3) % nCount;
            w.ApplyRaidShock(w.Nodes[targetIdx].Id, w.Nodes[raiderIdx].Id, w.Cfg.RaidLossFrac);
        }

        w.Step(1.0);
        if (w.Caravans.Count > maxActiveCaravans) maxActiveCaravans = w.Caravans.Count;
        foreach (var e in w.Events)
        {
            if (e.Seq <= lastSeq) continue;
            lastSeq = e.Seq;
            if (e.Key == "caravan_arrived")
            {
                totalArrivals++;
                if (h >= 24 * 77) week12Arrivals++;
                if (e.GoodKey == "contraband") totalSmugArrivals++;
            }
            else if (e.Key == "caravan_raided") totalRaids++;
            else if (e.Key == "famine")
            {
                totalFamines++;
                famineByNode[e.Node] = famineByNode.GetValueOrDefault(e.Node) + 1;
            }
            else if (e.Key == "contraband_seized") totalBusts++;
            else if (e.Key == "siege_began") totalSieges++;
            else if (e.Key == "siege_lifted") totalSiegeLifts++;
            else if (e.Key == "town_raided") totalTownRaids++;
        }
    }
    sumStepMs += Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
    totalSteps += days * 24;
    endTreasurySum += w.TotalTreasury();

    foreach (var g in Goods.All)
    {
        double err = w.LedgerError(g);
        if (err > maxLedgerErr) maxLedgerErr = err;
    }
    double mErr = w.MoneyLedgerError();
    if (mErr > maxMoneyErr) maxMoneyErr = mErr;

    foreach (var n in w.Nodes)
    {
        foreach (var g in Goods.Food)
        {
            if (!n.Culture.Eats(g)) continue;
            double m = w.PriceMultiplier(n, g);
            if (m < minPrice) minPrice = m;
            if (m > maxPrice) maxPrice = m;
        }
        if (n.Culture.ContrabandIllegal && w.Cap(n, Good.Contraband) >= 2)
        {
            double cm = w.PriceMultiplier(n, Good.Contraband);
            if (cm < minContraPrice) minContraPrice = cm;
            if (cm > maxContraPrice) maxContraPrice = cm;
        }
        if (n.Kind != PlaceKind.Lair && !n.Holder.Fauna && (n.Residents + n.Soldiers) > 0)
        {
            totalInhabitedTowns++;
            if (n.Treasury <= 1.0) zeroTreasuryTowns++;
            double pm = w.ShopPurseMultiplier(n);
            if (pm < minPurse) minPurse = pm;
            if (pm > maxPurse) maxPurse = pm;
        }
    }
}

string label = realMap ? $"REAL KENSHI MAP ({realSpecs!.Count} places)" : $"synthetic ({placeCount} places)";
Console.WriteLine($"BalanceRunner: {seeds} seeds x {days} days x {label}");
Console.WriteLine($"  avg step:          {sumStepMs / Math.Max(1, totalSteps):F4} ms");
Console.WriteLine($"  max caravans:      {maxActiveCaravans}");
Console.WriteLine($"  arrivals:          {totalArrivals} (week 12+: {week12Arrivals}; contraband: {totalSmugArrivals})");
Console.WriteLine($"  smuggler busts:    {totalBusts}");
Console.WriteLine($"  caravan raids:     {totalRaids}");
Console.WriteLine($"  sieges / lifts:    {totalSieges} / {totalSiegeLifts}");
Console.WriteLine($"  town raids:        {totalTownRaids}");
Console.WriteLine($"  famines:           {totalFamines}");
Console.WriteLine($"  food price M:      [{minPrice:F3}, {maxPrice:F3}]");
Console.WriteLine($"  contra price M:    [{minContraPrice:F3}, {maxContraPrice:F3}]");
Console.WriteLine($"  treasury drift:    {startTreasurySum / seeds:F0} -> {endTreasurySum / seeds:F0} cats ({100.0 * endTreasurySum / Math.Max(1, startTreasurySum):F1}% left; {zeroTreasuryTowns}/{totalInhabitedTowns} broke)");
Console.WriteLine($"  shop purse mult:   [{minPurse:F3}, {maxPurse:F3}]");
Console.WriteLine($"  max goods err:     {maxLedgerErr:E3}");
Console.WriteLine($"  max money err:     {maxMoneyErr:E3}");
if (famineByNode.Count > 0)
{
    var top = famineByNode.OrderByDescending(kv => kv.Value).Take(5)
        .Select(kv => $"{(realNames != null && realNames.TryGetValue(kv.Key, out var nm) ? nm : kv.Key)} ({kv.Value})");
    Console.WriteLine($"  top famine towns:  {string.Join(", ", top)}");
}
return maxLedgerErr <= SupplyWorld.LedgerTolerance && maxMoneyErr <= SupplyWorld.LedgerTolerance ? 0 : 1;

static GameInstall? FindKenshi()
{
    var env = Environment.GetEnvironmentVariable("PZA_KENSHI");
    if (!string.IsNullOrWhiteSpace(env) && GameInstall.IsValid(env)) return GameInstall.Open(env);
    const string steamDefault = @"C:\Program Files (x86)\Steam\steamapps\common\Kenshi";
    if (GameInstall.IsValid(steamDefault)) return GameInstall.Open(steamDefault);
    return GameInstall.Locate();
}
