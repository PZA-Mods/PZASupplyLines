// PZA's Supply Lines for Meitou: places read from the game (design section 2). Author: PZA. Licence: GPLv3 or later.
// Never names a town: kind, holder, culture, people and production all come from the town's buildings and records.
using Meitou.Data;
using Meitou.Data.World;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Construction;
using Meitou.Data.Gameplay.Economy;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;
using Meitou.Simulation.Trading;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>Plain description of one placed town for pure, fuzzable node construction.</summary>
public sealed record PlaceSpec(
    string InstanceId,
    string Name,
    int TownType,
    string? HolderFaction,
    bool HolderIsFauna,
    Culture Culture,
    int Residents,
    int Soldiers,
    IReadOnlySet<Good> FarmFoodLines,
    IReadOnlySet<Good> ShopFoodLines,
    bool HasIronMine,
    bool HasStoneQuarry,
    bool HasSmithy,
    bool MakesContraband,
    double X = 0,
    double Z = 0,
    bool Taken = false,   // 0.16.0: the game has put another version of the town in its place (a new holder)
    Profile? HolderProfile = null);   // from FactionProfileResolver; null: legacy SupplyLore.ProfileOf fallback for pure fixtures

/// <summary>
/// Converts <see cref="PlaceSpec"/>s into core <see cref="Node"/>s by design section 2's rules (pure, no engine dependency).
/// </summary>
public static class PlaceBuilder
{
    public const int MaxPeoplePerPlace = 10_000;

    /// <summary>The game's TownType number to (PlaceKind, Weight). An unowned lair is left out (null); a non-fauna-held nest is Territory.</summary>
    public static (PlaceKind Kind, int Weight)? KindOf(int townType, bool hasOwner, bool ownerIsFauna)
    {
        var (kind, weight) = townType switch
        {
            (int)TownType.Town => (PlaceKind.Base, 3),
            (int)TownType.Military => (PlaceKind.Base, 2),
            (int)TownType.Village or (int)TownType.SlaveCamp => (PlaceKind.Resource, 2),
            (int)TownType.Outpost or (int)TownType.Prison => (PlaceKind.Resource, 1),
            (int)TownType.Ruins => (PlaceKind.Territory, 1),
            (int)TownType.PointOfInterest => (PlaceKind.Territory, 0),
            _ => (PlaceKind.Lair, 0),
        };
        if (kind == PlaceKind.Lair && hasOwner && !ownerIsFauna) (kind, weight) = (PlaceKind.Territory, 1);
        if (kind == PlaceKind.Lair && !hasOwner) return null;
        return (kind, weight);
    }

    /// <summary>Builds a <see cref="Node"/> list from plain specs; skips invalid/duplicate ids and unowned lairs. <paramref name="reach"/>
    /// (0.15.2, <see cref="RoadBuilder.Reach"/>) makes from the finished places the test whether a caravan can walk from one to another; without
    /// it every place within a caravan's straight-line reach counts.</summary>
    public static List<Node> BuildNodes(IEnumerable<PlaceSpec> specs, SupplyConfig? cfg = null, Func<List<Node>, Func<Node, Node, bool>>? reach = null)
    {
        cfg ??= new SupplyConfig();
        var nodes = new List<Node>();
        var food = new List<(Node Node, List<Good> Farm, List<Good> Shop, double Need)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var quiet = new List<(Node Node, bool Taken)>();
        foreach (var s in specs)
        {
            if (string.IsNullOrWhiteSpace(s.InstanceId)) continue;
            string id = $"town:{s.InstanceId}";
            if (!seen.Add(id)) continue;

            bool hasOwner = !string.IsNullOrEmpty(s.HolderFaction);
            if (KindOf(s.TownType, hasOwner, s.HolderIsFauna) is not var (kind, weight)) continue;

            var profile = s.HolderProfile ?? SupplyLore.ProfileOf(s.HolderFaction, s.HolderIsFauna);
            var culture = s.Culture ?? ItemCatalog.DefaultCulture;
            var node = new Node(id, kind, profile, culture)
            {
                Residents = Math.Clamp(s.Residents, 0, MaxPeoplePerPlace),
                Soldiers = Math.Clamp(s.Soldiers, 0, MaxPeoplePerPlace),
                X = double.IsFinite(s.X) ? s.X : 0,
                Z = double.IsFinite(s.Z) ? s.Z : 0,
            };

            if (hasOwner && !profile.Unpeopled && kind != PlaceKind.Lair)
            {
                // Food (0.9.1, the 12-04 food-balance fix): a farming place grows FarmNeedMult x its own need a day (at least design section
                // 2's flat rate), split over the lines its farms grow; a place with a food shop and no farm restocks ShopNeedMult x its need
                // in the shop's lines its people eat (the game's shops restock food). Both from the game's data, no hand-made list.
                double flat = kind switch
                {
                    PlaceKind.Base => 3.0,
                    PlaceKind.Resource => 2.5 * Math.Max(1, weight),
                    PlaceKind.Territory => 0.25 * Math.Max(1, weight),
                    _ => 0,
                };
                double need = cfg.CivFood * node.Residents + cfg.SoldierFood * node.Soldiers;
                var lines = s.FarmFoodLines.Where(Goods.IsFood).ToList();
                var shopLines = s.ShopFoodLines.Where(g => Goods.IsFood(g) && culture.Eats(g)).ToList();
                if (lines.Count > 0)
                {
                    double total = Math.Max(flat, cfg.FarmNeedMult * need);
                    if (total > 0 && double.IsFinite(total)) foreach (var l in lines) node.Make[(int)l] = total / lines.Count;
                }
                else if (shopLines.Count > 0 && need > 0)
                {
                    double total = cfg.ShopNeedMult * need;
                    if (total > 0 && double.IsFinite(total)) foreach (var l in shopLines) node.Make[(int)l] = total / shopLines.Count;
                }
                if (double.IsFinite(need)) food.Add((node, lines, shopLines, need));

                // Iron and Materials (design section 2: 2.0 at mine/quarry, 0.2 / 0.5 at a base)
                if (s.HasIronMine) node.Make[(int)Good.Iron] = 2.0;
                else if (kind == PlaceKind.Base) node.Make[(int)Good.Iron] = 0.2;

                if (s.HasStoneQuarry) node.Make[(int)Good.Materials] = QuarryRate;
                else if (kind == PlaceKind.Base) node.Make[(int)Good.Materials] = 0.5;

                // Arms: smithy turns up to 1.0 iron/day into arms (Shek x2 via Profile.ArmsMult)
                if (s.HasSmithy && kind == PlaceKind.Base) node.Smithy = 1.0;

                // Contraband: 1.5/day at hemp/hashish producers or legal contraband villages
                if (s.MakesContraband) node.Make[(int)Good.Contraband] = 1.5;
            }

            nodes.Add(node);
            if (!node.HasWork && (s.TownType == (int)TownType.Ruins || profile.Unpeopled)) quiet.Add((node, s.Taken));
        }
        // 0.16.0: labs, libraries, robot garrisons and beast towers sleep (Node.Workless). Not raider camps: they live on what they carry home.
        foreach (var (node, taken) in quiet) node.Workless = !(taken && HasWork(nodes, node.Holder));
        var canReach = reach?.Invoke(nodes);
        if (cfg.Regions) Regionalize(food, cfg, canReach);
        MatchMaterials(nodes, cfg, canReach);
        return nodes;
    }

    /// <summary>0.16.0: materials made to match use (<see cref="SupplyConfig.MaterialsLocalShare"/>).</summary>
    static void MatchMaterials(List<Node> nodes, SupplyConfig cfg, Func<Node, Node, bool>? canReach)
    {
        static double Num(double v, double max) => double.IsFinite(v) ? Math.Clamp(v, 0, max) : 1;
        double local = Num(cfg.MaterialsLocalShare, 1), surplus = Num(cfg.MaterialsSurplus, 10), own = Num(cfg.MaterialsOwnMult, 10);
        double reach2 = cfg.MaxRouteCost * cfg.MaxRouteCost;
        const int M = (int)Good.Materials;
        var quarries = nodes.Where(n => n.Make[M] >= QuarryRate).ToList();
        var cut = quarries.ToDictionary(q => q, q => own * Use(q));
        foreach (var n in nodes)
        {
            double use = Use(n);
            if (!(use > 0) || !double.IsFinite(use) || !n.HasWork || cut.ContainsKey(n)) continue;
            var from = quarries.Where(q => q.Holder.Bloc == n.Holder.Bloc && Sq(q.X - n.X) + Sq(q.Z - n.Z) <= reach2)
                .OrderBy(q => Sq(q.X - n.X) + Sq(q.Z - n.Z)).FirstOrDefault(q => canReach == null || canReach(q, n));
            if (from != null) cut[from] += (1 - local) * use * surplus;
            n.Make[M] = Math.Max(n.Make[M], from == null ? use : local * use);
        }
        foreach (var (q, total) in cut) if (double.IsFinite(total)) q.Make[M] = Math.Max(q.Make[M], total);

        double Use(Node n) => cfg.CivMaterials * n.Residents;
    }

    const double QuarryRate = 2.0;

    /// <summary>0.16.0: the holder runs a working place somewhere, so a ruin it takes joins its economy.</summary>
    public static bool HasWork(IEnumerable<Node> nodes, Profile holder) =>
        !holder.Unpeopled && !string.IsNullOrEmpty(holder.Faction) && nodes.Any(n => n.Holder.Faction == holder.Faction && n.HasWork);

    /// <summary>Points of the region pass, counted so a run can show it fired.</summary>
    public static int LastFedTowns, LastSources, LastMarketFactions, LastCutOff;

    /// <summary>
    /// 0.10 (regions): farms feed the towns of their faction within a caravan's reach. Sources are a faction's farming places, or, for a
    /// faction with none its people eat from, its bases with a food shop (the capital supplies the kingdom). Each other eating place of the faction whose people
    /// eat a line its nearest source in reach makes restocks only <see cref="SupplyConfig.RegionLocalShare"/> of its need itself (in its own
    /// shop lines; nothing without a shop), and that source grows the rest (all of it for a place without a shop) times
    /// <see cref="SupplyConfig.RegionSurplus"/> (<see cref="Node.Feeds"/>).
    /// A source that feeds others keeps <see cref="SupplyConfig.FarmOwnMult"/> times its own need; a source feeding nobody and a place with
    /// no source in reach keep 0.9.1's rule.
    /// </summary>
    static void Regionalize(List<(Node Node, List<Good> Farm, List<Good> Shop, double Need)> food, SupplyConfig cfg, Func<Node, Node, bool>? canReach)
    {
        LastCutOff = 0; LastFedTowns = 0; LastSources = 0; LastMarketFactions = 0;
        double reach2 = cfg.MaxRouteCost * cfg.MaxRouteCost;
        if (!(reach2 > 0) || !double.IsFinite(reach2)) return;
        double local = double.IsFinite(cfg.RegionLocalShare) ? Math.Clamp(cfg.RegionLocalShare, 0, 1) : 1;
        double surplus = double.IsFinite(cfg.RegionSurplus) ? Math.Clamp(cfg.RegionSurplus, 0, 10) : 1;
        double own = double.IsFinite(cfg.FarmOwnMult) ? Math.Clamp(cfg.FarmOwnMult, 0, 10) : 1;
        foreach (var group in food.Where(f => f.Need > 0).GroupBy(f => f.Node.Holder.Faction, StringComparer.Ordinal))
        {
            var all = group.ToList();
            var sources = all.Where(f => f.Farm.Count > 0).ToList();
            // 0.20.0: a farm whose crop none of the holder's other people eat (the Shek taking a wheat farm) feeds nobody, so it does not stand in
            // for the market towns that did
            if (!sources.Any(x => all.Any(t => !ReferenceEquals(t.Node, x.Node) && x.Farm.Any(t.Node.Culture.Eats)))) sources.Clear();
            bool market = sources.Count == 0;
            if (market) sources = all.Where(f => f.Node.Kind == PlaceKind.Base && f.Shop.Count > 0).ToList();
            if (sources.Count == 0) continue;
            if (market) LastMarketFactions++;
            var feeds = new Dictionary<Node, double>();
            foreach (var t in all)
            {
                if (sources.Any(x => ReferenceEquals(x.Node, t.Node))) continue;
                var near = sources
                    .Where(x => (market ? x.Shop : x.Farm).Any(t.Node.Culture.Eats))
                    .Select(x => (Src: x, D2: Sq(x.Node.X - t.Node.X) + Sq(x.Node.Z - t.Node.Z)))
                    .Where(x => x.D2 <= reach2).OrderBy(x => x.D2).Select(x => x.Src.Node).ToList();
                var best = canReach == null ? near.FirstOrDefault() : near.FirstOrDefault(x => canReach(x, t.Node));
                if (best == null)
                {
                    if (near.Count > 0) LastCutOff++;   // 0.15.2: near a source, but no road a caravan can take: it restocks all of its need itself
                    continue;
                }
                for (int l = 0; l < 5; l++) t.Node.Make[l] = 0;
                if (t.Shop.Count > 0 && local > 0) foreach (var l in t.Shop) t.Node.Make[(int)l] = local * t.Need / t.Shop.Count;
                // 0.15.2: a place with no shop restocks nothing itself, so its source grows all of its need (it grew only 1 - local of it)
                feeds[best] = feeds.GetValueOrDefault(best) + (t.Shop.Count > 0 ? 1 - local : 1) * t.Need * surplus;
                LastFedTowns++;
            }
            foreach (var x in sources)
            {
                double extra = feeds.GetValueOrDefault(x.Node);
                if (!(extra > 0)) continue;                                       // feeds nobody: 0.9.1's rule stands
                var lines = market ? x.Shop : x.Farm;
                double ownMake = market ? cfg.ShopNeedMult * x.Need : own * x.Need;
                double total = ownMake + extra;
                LastSources++;
                if (!(total > 0) || !double.IsFinite(total)) continue;
                for (int l = 0; l < 5; l++) x.Node.Make[l] = 0;
                foreach (var l in lines) x.Node.Make[(int)l] = total / lines.Count;
                x.Node.Feeds = extra;
            }
        }
    }

    static double Sq(double v) => v * v;
}

/// <summary>Reads live <see cref="PopulationData"/> into <see cref="PlaceSpec"/>s and tracks town metadata.</summary>
public static class PlaceReader
{
    const int CraftingBenchFunction = 10;

    /// <summary>The game's records already looked up. They never change in a running world, so a world keeps one for its next readings.</summary>
    public sealed class ReadCache
    {
        internal readonly Dictionary<string, MachineData?> Machines = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, Good[]> Vendors = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, SquadTemplate?> Squads = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, (SquadTemplate Squad, double Size)?> Sizes = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, bool?> SquadNonEating = new(StringComparer.Ordinal);
    }

    static readonly HashSet<Good> NoFoodLines = [.. Goods.Food];

    /// <summary>True when every resident character race found for <paramref name="site"/> has hunger rate &lt;= 0 (or is a robot), e.g. Skeleton-only towns/HQs.</summary>
    static bool AllResidentsNonEating(PopulationData data, TownSite site, ReadCache cache)
    {
        var town = site.Town;
        int fi = town.Faction is { } fid ? data.FactionIndex(fid) : -1;
        var faction = fi >= 0 ? data.Factions[fi] : null;
        bool sawAny = false;

        foreach (var e in ResidentHomes.Entries(town, faction))
        {
            if (e.V0 <= 0) continue;
            var res = IsSquadNonEating(data, e.Id, cache);
            if (res == null) continue;
            sawAny = true;
            if (!res.Value) return false;
        }
        if (!sawAny)
        {
            foreach (var link in town.Residents)
            {
                var res = IsSquadNonEating(data, link.Id, cache);
                if (res == null) continue;
                sawAny = true;
                if (!res.Value) return false;
            }
        }
        return sawAny;
    }

    static bool? IsSquadNonEating(PopulationData data, string squadId, ReadCache cache)
    {
        if (cache.SquadNonEating.TryGetValue(squadId, out var cached)) return cached;
        bool? result = null;
        if (data.Db.Find(squadId) is { } sqRec)
        {
            bool sawRace = false, allNonEating = true;
            foreach (var listName in new[] { "leader", "squad" })
            {
                foreach (var chLink in sqRec.GetReferences(listName))
                {
                    if (data.Db.Find(chLink.TargetStringId) is not { } chRec) continue;
                    foreach (var rLink in chRec.GetReferences("race"))
                    {
                        if (data.Db.Find(rLink.TargetStringId) is not { } raceRec) continue;
                        sawRace = true;
                        bool nonEating = raceRec.GetBool("is robot", false)
                            || raceRec.GetFloat("hunger rate", 1f) <= 0.001f;
                        if (!nonEating) { allNonEating = false; break; }
                    }
                    if (!allNonEating) break;
                }
                if (!allNonEating) break;
            }
            if (sawRace) result = allNonEating;
        }
        cache.SquadNonEating[squadId] = result;
        return result;
    }

    /// <summary>Who holds a town: its current version's faction; for a nest, its first resident squad's spawn faction.</summary>
    public static string? HolderOf(PopulationData data, TownSite s)
    {
        if (s.Town.Faction is { } f) return f;
        if (s.Record.Type is not (TownType.Nest or TownType.NestMarker)) return null;
        foreach (var link in s.Town.Residents)
        {
            if (data.Db.Find(link.Id) is not { } record) continue;
            int fi = data.SpawnFactionOf(SquadTemplate.From(record));
            if (fi >= 0 && fi < data.Factions.Count) return data.Factions[fi].Id;
        }
        return null;
    }

    /// <summary>Factions whose placed towns are all nests are fauna factions.</summary>
    public static HashSet<string> FaunaFactions(PopulationData data)
    {
        var allNests = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var s in data.Sites)
        {
            if (HolderOf(data, s) is not { } f || f == FactionData.PlayerId) continue;
            bool nest = s.Record.Type is TownType.Nest or TownType.NestMarker;
            allNests[f] = allNests.TryGetValue(f, out var cur) ? cur && nest : nest;
        }
        return allNests.Where(kv => kv.Value).Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Resolves a town's trade culture: the town's own trade culture list, else its holder faction's.</summary>
    public static (Culture Culture, bool ContrabandIllegal) CultureOf(PopulationData data, ItemCatalog catalog, TownData town, string? holderFactionId)
    {
        IReadOnlyList<RecordLink> links = town.TradeCulture;
        if (links.Count == 0 && !string.IsNullOrEmpty(holderFactionId))
        {
            int fi = data.FactionIndex(holderFactionId);
            if (fi >= 0 && fi < data.Factions.Count) links = data.Factions[fi].TradeCulture;
        }
        if (links.Count == 0) return (ItemCatalog.DefaultCulture, false);

        var tc = TradeCulture.From(data.Db, links);
        if (tc == null) return (ItemCatalog.DefaultCulture, false);

        string id = links.Count == 1 ? links[0].Id : string.Join("+", links.Select(l => l.Id));
        var culture = catalog.CultureFrom(id, tc.Forbidden, tc.Illegal, tc.Prices);
        return (culture, culture.ContrabandIllegal);
    }

    /// <summary>Reads every placed town in <paramref name="data"/> into <see cref="PlaceSpec"/>s and returns a name lookup by node id.</summary>
    public static (List<PlaceSpec> Specs, Dictionary<string, string> Names) Read(PopulationData data, ItemCatalog catalog, ReadCache? cache = null,
        FactionProfileResolver? profiles = null)
    {
        cache ??= new ReadCache();
        var fauna = FaunaFactions(data);
        profiles ??= FactionProfileResolver.For(data);
        var specs = new List<PlaceSpec>(data.Sites.Count);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);

        // Cache MachineData and VendorList lookups so 300 towns read in a few milliseconds
        var (machineCache, vendorCache, squadCache) = (cache.Machines, cache.Vendors, cache.Squads);

        MachineData? GetMachine(string buildingId)
        {
            if (machineCache.TryGetValue(buildingId, out var m)) return m;
            m = data.Db.Find(buildingId) is { Type: FcsRecordType.Building } rec ? MachineData.From(data.Db, rec) : null;
            machineCache[buildingId] = m;
            return m;
        }

        Good[] GetVendor(string vendorId)                                    // the goods the shop list names, each once
        {
            if (vendorCache.TryGetValue(vendorId, out var v)) return v;
            v = data.Db.Find(vendorId) is { Type: FcsRecordType.VendorList } rec
                ? [.. VendorList.From(data.Db, rec).Entries.Select(e => catalog.Classify(e.Id)).OfType<Good>().Distinct()] : [];
            vendorCache[vendorId] = v;
            return v;
        }

        SquadTemplate? GetSquad(string squadId)
        {
            if (squadCache.TryGetValue(squadId, out var sq)) return sq;
            sq = data.Db.Find(squadId) is { Type: FcsRecordType.SquadTemplate or FcsRecordType.UniqueSquadTemplate } rec
                ? SquadTemplate.From(rec)
                : null;
            squadCache[squadId] = sq;
            return sq;
        }

        foreach (var site in data.Sites)
        {
            if (string.IsNullOrWhiteSpace(site.InstanceId)) continue;
            string? holder = HolderOf(data, site);
            bool isFauna = holder != null && fauna.Contains(holder);
            var profile = profiles.Resolve(holder, isFauna);
            var (culture, contrabandIllegal) = CultureOf(data, catalog, site.Town, holder);
            if (!isFauna && AllResidentsNonEating(data, site, cache))
                culture = culture with { Id = culture.Id + "+noneat", NoEat = NoFoodLines };

            var farmFood = new HashSet<Good>();
            var shopFood = new HashSet<Good>();
            bool hasIronMine = false, hasStoneQuarry = false, hasSmithy = false, makesContraband = false;

            // 1. Inspect placed non-destroyed buildings
            foreach (var b in site.Buildings)
            {
                if (b.Destroyed) continue;
                var m = GetMachine(b.BuildingId);
                if (m != null)
                {
                    if (m.Farm != null && m.Output is { } farmOut)
                    {
                        var g = catalog.Classify(farmOut.Item);
                        if (g is { } fg && Goods.IsFood(fg)) farmFood.Add(fg);
                        else if (g == Good.Contraband) makesContraband = true;
                    }
                    else if (m.Function is MachineData.MineFunction or MachineData.NaturalMineFunction)
                    {
                        if (m.Resource == 1) hasIronMine = true;
                        else if (m.Resource == 2) hasStoneQuarry = true;
                    }
                    else if (m.Function == MachineData.RefineryFunction && m.Output is { } refOut)
                    {
                        var g = catalog.Classify(refOut.Item);
                        if (g == Good.Contraband) makesContraband = true;
                    }
                    else if (m.Function == CraftingBenchFunction)
                    {
                        if (m.Inputs.Any(i => catalog.Classify(i.Item) == Good.Iron)) hasSmithy = true;
                    }
                }
            }

            // 2. People, counted as the game spawns them (0.9.1: the old average of a link's two numbers counted about 4x too many), and the
            //    resident / bar / default squads' shop lists
            var (residents, soldiers) = People(data, site, cache);
            void ReadSquadLinks(IReadOnlyList<RecordLink> links, bool forceCivilian)
            {
                foreach (var link in links)
                {
                    var sq = GetSquad(link.Id);
                    if (sq == null) continue;

                    if (sq.BuildingDesignation is 2 or 5) hasSmithy = true;
                    foreach (var vLink in sq.Vendors)
                    {
                        foreach (var g in GetVendor(vLink.Id))
                        {
                            if (Goods.IsFood(g)) shopFood.Add(g);
                            else if (g == Good.Arms) hasSmithy = true;
                            else if (g == Good.Contraband && !contrabandIllegal) makesContraband = true;
                        }
                    }
                }
            }

            ReadSquadLinks(site.Town.Residents, forceCivilian: false);
            ReadSquadLinks(site.Town.BarSquads, forceCivilian: true);
            ReadSquadLinks(site.Town.DefaultResident, forceCivilian: false);
            foreach (var g in TownShopFood(data, site, GetSquad, GetVendor)) shopFood.Add(g);

            string nodeId = $"town:{site.InstanceId}";
            names[nodeId] = site.Record.Name;
            specs.Add(new PlaceSpec(
                site.InstanceId,
                site.Record.Name,
                (int)site.Record.Type,
                holder,
                isFauna,
                culture,
                residents,
                soldiers,
                farmFood,
                shopFood,
                hasIronMine,
                hasStoneQuarry,
                hasSmithy,
                makesContraband,
                site.Position.X,
                site.Position.Z,
                site.Replacement != null,
                profile));
        }

        return (specs, names);
    }

    /// <summary>
    /// The food lines the town's traders stock, by the game's own rules (0.15.2): its residents are its faction's then its own
    /// (<see cref="ResidentHomes.Entries"/>), its bar squads likewise, and a trader with no vendor list of its own sells its faction's
    /// (<see cref="ShopFiller.VendorLinks"/>). Before, only the town record's own lists were read, so a town whose shopkeepers come from its
    /// faction (Mongrel, Squin) counted as having no food shop.
    /// </summary>
    static HashSet<Good> TownShopFood(PopulationData pop, TownSite site, Func<string, SquadTemplate?> squad, Func<string, Good[]> vendor)
    {
        var food = new HashSet<Good>();
        int fi = site.Town.Faction is { } fid ? pop.FactionIndex(fid) : -1;
        if (fi < 0) return food;
        var faction = pop.Factions[fi];
        var record = pop.Db.Find(faction.Id);
        foreach (var e in ResidentHomes.Entries(site.Town, faction).Concat(PopulationSystem.BarEntries(site.Town, faction)))
        {
            if (squad(e.Id) is not { IsTrader: true } sq) continue;
            foreach (var link in ShopFiller.VendorLinks(sq, record))
                foreach (var g in vendor(link.Id))
                    if (Goods.IsFood(g)) food.Add(g);
        }
        return food;
    }

    /// <summary>
    /// The people a town spawns, by the engine's own rules (Meitou.Data ResidentHomes.Entries, PopulationSystem.BarEntries / BarCount,
    /// SquadFactory.ExpectedSize): v0 squads of each resident entry (the faction's then the town's, the first of a template wins), the expected
    /// number of bar squads, each squad its expected size. Residents and bar patrons are civilians; resident military squads are soldiers.
    /// </summary>
    public static (int Residents, int Soldiers) People(PopulationData pop, TownSite site, ReadCache? cache = null)
    {
        var town = site.Town;
        int fi = town.Faction is { } fid ? pop.FactionIndex(fid) : -1;
        var faction = fi >= 0 ? pop.Factions[fi] : null;
        double res = 0, sol = 0;
        foreach (var e in ResidentHomes.Entries(town, faction)) Add(e.Id, e.V0, false);
        foreach (var e in PopulationSystem.BarEntries(town, faction)) Add(e.Id, ExpectedBar(e.V0, e.V1), true);
        return ((int)Math.Clamp(Math.Round(res), 0, MaxPeople), (int)Math.Clamp(Math.Round(sol), 0, MaxPeople));

        void Add(string id, double squads, bool bar)
        {
            if (!(squads > 0)) return;
            if (cache == null || !cache.Sizes.TryGetValue(id, out var known))
            {
                known = pop.Db.Find(id) is { } rec && SquadFactory.IsTemplate(rec) && SquadTemplate.From(rec) is var t ? (t, SquadFactory.ExpectedSize(t, 1f)) : null;
                if (cache != null) cache.Sizes[id] = known;
            }
            if (known is not var (sq, size)) return;
            double people = squads * size;
            if (!(people > 0) || !double.IsFinite(people)) return;
            // BuildingDesignation: 2 = Barracks, 5 = Police/Armoury, 8 = HQ, 10 = Prison/Cage
            bool military = !bar && !sq.IsTrader && (sq.RoamingMilitary || sq.BuildingDesignation is 2 or 5 or 8 or 10);
            if (military) sol += people;
            else res += people;
        }
    }

    const int MaxPeople = PlaceBuilder.MaxPeoplePerPlace;

    /// <summary>The expected number of bar squads for a (v0, v1) entry, as PopulationSystem.BarCount rolls it: floor(v1 x 0.5 x 0.01 x v0)
    /// when v0 > 2, then one more per roll of 0..100 at most v1, stopping at the first miss, v0 at most.</summary>
    public static double ExpectedBar(int v0, int v1)
    {
        if (v0 <= 0) return 0;
        int n0 = v0 > 2 ? (int)(v1 * 0.5 * 0.009999999776482582 * v0) : 0;
        double p = Math.Clamp((v1 + 1) / 101.0, 0, 1), e = n0, pk = 1;
        for (int k = n0; k < v0; k++) { pk *= p; e += pk; }
        return Math.Min(v0, e);
    }

}
