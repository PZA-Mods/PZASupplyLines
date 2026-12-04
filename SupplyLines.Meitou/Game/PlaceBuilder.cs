// PZA's Supply Lines for Meitou: places read from the game (design section 2). Author: PZA. Licence: GPLv3 or later.
// Never names a town: kind, holder, culture, people and production all come from the town's buildings and records.
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Construction;
using Meitou.Data.Gameplay.Economy;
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
    public static List<Node> BuildNodes(IEnumerable<PlaceSpec> specs)
    {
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
                // Food: total daily rate from design section 2, split across the food lines the place's farms grow
                // (Layer 2 drops the Layer 1 shop-list fallback so towns without farms rely on caravans).
                double totalFood = kind switch
                {
                    PlaceKind.Base => 3.0,
                    PlaceKind.Resource => 2.5 * Math.Max(1, weight),
                    PlaceKind.Territory => 0.25 * Math.Max(1, weight),
                    _ => 0,
                };
                var lines = s.FarmFoodLines.Where(Goods.IsFood).ToList();
                if (totalFood > 0 && lines.Count > 0)
                {
                    double perLine = totalFood / lines.Count;
                    foreach (var l in lines) node.Make[(int)l] = perLine;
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

            // 2. Inspect resident / bar / default squads for people counts and shop vendor lists
            int residents = 0, soldiers = 0;
            void ReadSquadLinks(IReadOnlyList<RecordLink> links, bool forceCivilian)
            {
                foreach (var link in links)
                {
                    var sq = GetSquad(link.Id);
                    if (sq == null) continue;
                    int squads = Math.Max(1, AvgCount(link.V0, link.V1));
                    int perSquad = EstimateSquadSize(sq);
                    int people = squads * perSquad;
                    bool military = !forceCivilian && IsMilitarySquad(sq);
                    if (military) soldiers += people;
                    else residents += people;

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
            if (residents == 0 && soldiers == 0) ReadSquadLinks(site.Town.DefaultResident, forceCivilian: false);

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

    static int AvgCount(int v0, int v1)
    {
        int lo = Math.Max(0, v0);
        int hi = v1 > lo ? v1 : lo;
        return (lo + hi) / 2;
    }

    static int EstimateSquadSize(SquadTemplate sq)
    {
        int n = sq.Leader != null ? 1 : 0;
        foreach (var m in sq.Squad) n += Math.Max(1, AvgCount(m.V0, m.V1));
        foreach (var m in sq.Squad2) n += Math.Max(1, AvgCount(m.V0, m.V1));
        if (sq.NumRandomChars > 0 || sq.NumRandomCharsMax > 0)
            n += AvgCount(sq.NumRandomChars, sq.NumRandomCharsMax);
        return Math.Max(1, n);
    }

    static bool IsMilitarySquad(SquadTemplate sq)
    {
        if (sq.IsTrader) return false;
        if (sq.RoamingMilitary) return true;
        // BuildingDesignation: 2 = Barracks, 5 = Police/Armoury, 8 = HQ, 10 = Prison/Cage
        return sq.BuildingDesignation is 2 or 5 or 8 or 10;
    }
}
