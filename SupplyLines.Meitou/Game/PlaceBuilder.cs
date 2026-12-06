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
    double Z = 0);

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

    /// <summary>Builds a <see cref="Node"/> list from plain specs; skips invalid/duplicate ids and unowned lairs.</summary>
    public static List<Node> BuildNodes(IEnumerable<PlaceSpec> specs, SupplyConfig? cfg = null)
    {
        cfg ??= new SupplyConfig();
        var nodes = new List<Node>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in specs)
        {
            if (string.IsNullOrWhiteSpace(s.InstanceId)) continue;
            string id = $"town:{s.InstanceId}";
            if (!seen.Add(id)) continue;

            bool hasOwner = !string.IsNullOrEmpty(s.HolderFaction);
            if (KindOf(s.TownType, hasOwner, s.HolderIsFauna) is not var (kind, weight)) continue;

            var profile = SupplyLore.ProfileOf(s.HolderFaction, s.HolderIsFauna);
            var culture = s.Culture ?? ItemCatalog.DefaultCulture;
            var node = new Node(id, kind, profile, culture)
            {
                Residents = Math.Clamp(s.Residents, 0, MaxPeoplePerPlace),
                Soldiers = Math.Clamp(s.Soldiers, 0, MaxPeoplePerPlace),
                X = double.IsFinite(s.X) ? s.X : 0,
                Z = double.IsFinite(s.Z) ? s.Z : 0,
            };

            if (hasOwner && !profile.Fauna && kind != PlaceKind.Lair)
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

                // Iron and Materials (design section 2: 2.0 at mine/quarry, 0.2 / 0.5 at a base)
                if (s.HasIronMine) node.Make[(int)Good.Iron] = 2.0;
                else if (kind == PlaceKind.Base) node.Make[(int)Good.Iron] = 0.2;

                if (s.HasStoneQuarry) node.Make[(int)Good.Materials] = 2.0;
                else if (kind == PlaceKind.Base) node.Make[(int)Good.Materials] = 0.5;

                // Arms: smithy turns up to 1.0 iron/day into arms (Shek x2 via Profile.ArmsMult)
                if (s.HasSmithy && kind == PlaceKind.Base) node.Smithy = 1.0;

                // Contraband: 1.5/day at hemp/hashish producers or legal contraband villages
                if (s.MakesContraband) node.Make[(int)Good.Contraband] = 1.5;
            }

            nodes.Add(node);
        }
        return nodes;
    }
}

/// <summary>Reads live <see cref="PopulationData"/> into <see cref="PlaceSpec"/>s and tracks town metadata.</summary>
public static class PlaceReader
{
    const int CraftingBenchFunction = 10;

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
    public static (List<PlaceSpec> Specs, Dictionary<string, string> Names) Read(PopulationData data, ItemCatalog catalog)
    {
        var fauna = FaunaFactions(data);
        var specs = new List<PlaceSpec>(data.Sites.Count);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);

        // Cache MachineData and VendorList lookups so 300 towns read in a few milliseconds
        var machineCache = new Dictionary<string, MachineData?>(StringComparer.Ordinal);
        var vendorCache = new Dictionary<string, VendorList?>(StringComparer.Ordinal);
        var squadCache = new Dictionary<string, SquadTemplate?>(StringComparer.Ordinal);

        MachineData? GetMachine(string buildingId)
        {
            if (machineCache.TryGetValue(buildingId, out var m)) return m;
            m = data.Db.Find(buildingId) is { Type: FcsRecordType.Building } rec ? MachineData.From(data.Db, rec) : null;
            machineCache[buildingId] = m;
            return m;
        }

        VendorList? GetVendor(string vendorId)
        {
            if (vendorCache.TryGetValue(vendorId, out var v)) return v;
            v = data.Db.Find(vendorId) is { Type: FcsRecordType.VendorList } rec ? VendorList.From(data.Db, rec) : null;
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
            var (culture, contrabandIllegal) = CultureOf(data, catalog, site.Town, holder);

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
            var (residents, soldiers) = People(data, site);
            void ReadSquadLinks(IReadOnlyList<RecordLink> links, bool forceCivilian)
            {
                foreach (var link in links)
                {
                    var sq = GetSquad(link.Id);
                    if (sq == null) continue;

                    if (sq.BuildingDesignation is 2 or 5) hasSmithy = true;
                    foreach (var vLink in sq.Vendors)
                    {
                        var vl = GetVendor(vLink.Id);
                        if (vl == null) continue;
                        foreach (var entry in vl.Entries)
                        {
                            var g = catalog.Classify(entry.Id);
                            if (g is { } fg && Goods.IsFood(fg)) shopFood.Add(fg);
                            else if (g == Good.Arms) hasSmithy = true;
                            else if (g == Good.Contraband && !contrabandIllegal) makesContraband = true;
                        }
                    }
                }
            }

            ReadSquadLinks(site.Town.Residents, forceCivilian: false);
            ReadSquadLinks(site.Town.BarSquads, forceCivilian: true);
            ReadSquadLinks(site.Town.DefaultResident, forceCivilian: false);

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
                site.Position.Z));
        }

        return (specs, names);
    }

    /// <summary>
    /// The people a town spawns, by the engine's own rules (Meitou.Data ResidentHomes.Entries, PopulationSystem.BarEntries / BarCount,
    /// SquadFactory.ExpectedSize): v0 squads of each resident entry (the faction's then the town's, the first of a template wins), the expected
    /// number of bar squads, each squad its expected size. Residents and bar patrons are civilians; resident military squads are soldiers.
    /// </summary>
    public static (int Residents, int Soldiers) People(PopulationData pop, TownSite site)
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
            if (!(squads > 0) || pop.Db.Find(id) is not { } rec || !SquadFactory.IsTemplate(rec)) return;
            var sq = SquadTemplate.From(rec);
            double people = squads * SquadFactory.ExpectedSize(sq, 1f);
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
