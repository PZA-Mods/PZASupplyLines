// PZA's Supply Lines for Meitou: public reflection API v1 (design section 7). Author: PZA. Licence: GPLv3 or later.
// Plain types only (strings, numbers, bools, lists of string-keyed dictionaries); nothing throws; neutral answers when off.
namespace PZA.SupplyLines.Meitou;

/// <summary>
/// Public API for other Meitou mods (Dustlife, Composer, TWR), read by reflection
/// (<c>Type.GetType("PZA.SupplyLines.Meitou.EconomyApi, SupplyLines.Meitou")</c>).
/// <see cref="Version"/> only grows; <see cref="Generation"/> bumps on every new game or load.
/// </summary>
public static class EconomyApi
{
    /// <summary>2 (0.10.0): <see cref="GoodOf"/>. 3 (0.10.1): <see cref="Ruins"/>, (0.10.2) <see cref="Fed"/>. 4 (0.11.2): <see cref="FindNodeByName"/>, <see cref="AddTreasury"/>, <see cref="RecordEvent"/>.
    /// 5 (0.14.0): <see cref="Prosperity"/>, <see cref="ProsperityScore"/>, both in <see cref="Nodes"/>; Loot and Total in <see cref="Caravans"/>; news keys loot_home, loot_lost.
    /// 6 (0.15.0): <see cref="TownPrice"/>.
    /// 7 (0.15.3): Place, OtherPlace and FactionName in <see cref="News"/>.
    /// 8 (0.16.0): <see cref="FoodDays"/>; Active in <see cref="Nodes"/> (false: no work there, asleep).
    /// 9 (0.17.1): <see cref="CaravanWord"/>.
    /// 10 (0.18.0): Residents, Guards and CountedFrom in <see cref="Nodes"/> ("fiefdom": a player town whose goods and people are really counted, "": Supply Lines' own).</summary>
    public const int Version = 10;
    public const string CaravanTagPrefix = "pza.supply:";

    static SupplyWorld? s_world;
    static IReadOnlyDictionary<string, string>? s_names;
    static Game.ItemCatalog? s_catalog;
    static RuinRebuilder? s_rebuilder;
    static TownFed? s_fed;
    static Prosperity? s_towns;
    static Func<bool>? s_enabled;
    static Func<string, string?>? s_factionName;
    static Func<string, string?>? s_caravanWord;
    static volatile string? s_bankSummary;
    static volatile TradeMapSnapshot? s_map;
    internal static readonly object Gate = new();
    static long s_generation;
    static long s_revision;

    /// <summary>0.11.0: immutable snapshot of road edges and active caravans for lock-free World Map rendering.</summary>
    public static TradeMapSnapshot? MapSnapshot => s_map;

    /// <summary>0.12.0: true when Supply Lines is attached and actively running (covers both the mod setting and the admin <c>supply off</c> switch).</summary>
    public static bool Enabled => Active && (s_enabled == null || s_enabled());

    /// <summary>0.12.0: optional one-line bank summary read from <c>CatsAndBanking.BankingApi</c> v1 when installed; null otherwise.</summary>
    internal static string? BankSummary => s_bankSummary;

    /// <summary>0.18.0: the ledger's line for a player town that is counted for real; null for any other place.</summary>
    internal static string? CountedLine(string node) => s_world?.Find(node)?.Counted is { } c ? Strings.CountedTown(c) : null;

    internal static void PublishMap(TradeMapSnapshot? snapshot) => s_map = snapshot;
    internal static void PublishBank(string? summary) => s_bankSummary = summary;

    internal static long NewWorld()
    {
        lock (Gate)
        {
            Attach(null, null);
            return ++s_generation;
        }
    }

    internal static void Attach(SupplyWorld? world, IReadOnlyDictionary<string, string>? names, Game.ItemCatalog? catalog = null,
        RuinRebuilder? rebuilder = null, TownFed? fed = null, Func<bool>? isEnabled = null, Prosperity? towns = null,
        Func<string, string?>? factionName = null, Func<string, string?>? caravanWord = null)
    {
        lock (Gate)
        {
            s_world = world;
            s_names = names;
            s_catalog = world == null ? null : catalog;
            s_rebuilder = world == null ? null : rebuilder;
            s_fed = world == null ? null : fed;
            s_towns = world == null ? null : towns;
            s_enabled = world == null ? null : isEnabled;
            s_factionName = world == null ? null : factionName;
            s_caravanWord = world == null ? null : caravanWord;
            if (world == null) { s_map = null; s_bankSummary = null; }
            s_revision++;
        }
    }

    /// <summary>v9 (0.17.1): what somebody in the town tells the player's squad of a caravan on its way to a place the squad has not found; ""
    /// when there is no such word. Not a read: the caravan is on the World Map from then on, and the town has no more word for a day (shared
    /// with the tips of its traders). So call it only at the moment the line is said, from the game thread. "" with the tips switched off.</summary>
    public static string CaravanWord(string? node)
    {
        try { return node != null && Enabled && s_caravanWord is { } word ? word(node) ?? "" : ""; }
        catch (Exception) { return ""; }
    }

    /// <summary>v8 (0.16.0): days of food left at what the place eats now (a siege raises that and stops foraging, so it can reach 0). -1 when
    /// not known: no such place, nobody eating there, asleep, or Supply Lines off. Never read -1 as hunger.</summary>
    public static double FoodDays(string? node)
    {
        try { return s_world is { } w && Active && w.Find(node) is { } n ? w.FoodDays(n) : -1; }
        catch (Exception) { return -1; }
    }

    /// <summary>v3 (0.10.2): the place's fed share over about the last day (1 = ate all it needed; 1 when unknown or off).</summary>
    public static double Fed(string? node)
    {
        try { return s_fed?.Fed(node) ?? 1; }
        catch (Exception) { return 1; }
    }

    /// <summary>v5: how well a town is doing: "thriving", "steady", "struggling" or "failing"; "" for a place without people (or when off).
    /// A read only: nothing in Supply Lines' economy depends on it. It changes over days, and not back and forth on a threshold.</summary>
    public static string Prosperity(string? node)
    {
        try { return s_towns?.Of(node) is { } p ? PZA.SupplyLines.Prosperity.Name(p.Band) : ""; }
        catch (Exception) { return ""; }
    }

    /// <summary>v5: the number behind <see cref="Prosperity"/>, 0 to 1; -1 when there is none.</summary>
    public static double ProsperityScore(string? node)
    {
        try { return s_towns?.Of(node)?.Score ?? -1; }
        catch (Exception) { return -1; }
    }

    /// <summary>
    /// v3 (0.10.1): held places whose broken buildings are being repaired: Node, Name, Holder, RuinedLeft (buildings still ruined), Repaired (since the world
    /// started), Materials (on hand), MaterialsPerBuilding, NextRepairHours (0 = as soon as it has the materials), Rebuilt (became a working
    /// settlement). Empty when off.
    /// </summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, object>> Ruins()
    {
        if (s_world is not { } w || s_rebuilder is not { } rb) return [];
        try
        {
            var list = new List<IReadOnlyDictionary<string, object>>();
            foreach (var (id, p) in rb.Progress)
            {
                if (w.Find(id) is not { } n) continue;
                double next = rb.HoursToNext(id, w.Hours);
                list.Add(new Dictionary<string, object>
                {
                    ["Node"] = id,
                    ["Name"] = s_names != null && s_names.TryGetValue(id, out var nm) ? nm : id,
                    ["Holder"] = n.Holder.Faction,
                    ["RuinedLeft"] = p.RuinedLeft,
                    ["Repaired"] = p.Repaired,
                    ["Materials"] = n.Stock[(int)Good.Materials],
                    ["MaterialsPerBuilding"] = rb.MaterialsPerBuilding,
                    ["NextRepairHours"] = next,
                    ["Rebuilt"] = p.Rebuilt,
                });
            }
            return list;
        }
        catch (Exception) { return []; }
    }

    /// <summary>
    /// v2: how an item record counts in Supply Lines: its good's key ("food.grain", "arms", "materials", "iron", "contraband"...), or null
    /// for an item Supply Lines doesn't count (or when it is off). For other mods that report what was taken (TWR's thefts), so they never
    /// keep their own item table.
    /// </summary>
    public static string? GoodOf(string? itemId)
    {
        try { return s_catalog?.Classify(itemId) is { } g ? Goods.Key(g) : null; }
        catch (Exception) { return null; }
    }

    public static long Generation => s_generation;
    /// <summary>In-memory counter bumped on every attach, detach or new world (covers resets at the same hour; never saved or hashed).</summary>
    internal static long Revision => s_revision;
    /// <summary>Stamp part of what <see cref="LedgerPublisher"/> rebuilds on (together with <see cref="Revision"/> and its 1 s interval).</summary>
    internal static (long, double) Stamp => (s_generation, s_world?.Hours ?? 0);
    public static bool Active => s_world != null;
    public static bool IsSupplySquad(string? tag) => tag != null && tag.StartsWith(CaravanTagPrefix, StringComparison.Ordinal);

    public static double Stock(string? node, string? good)
    {
        if (s_world is not { } w || w.Find(node) is not { } n || string.IsNullOrEmpty(good)) return 0;
        try
        {
            if (string.Equals(good, "food", StringComparison.OrdinalIgnoreCase)) return w.AllowedFood(n);
            return Goods.TryParse(good, out var g) ? n.Stock[(int)g] : 0;
        }
        catch (Exception) { return 0; }
    }

    public static double Cap(string? node, string? good)
    {
        if (s_world is not { } w || w.Find(node) is not { } n || string.IsNullOrEmpty(good)) return 0;
        try
        {
            if (string.Equals(good, "food", StringComparison.OrdinalIgnoreCase)) return 2.0 * w.FoodTarget(n);
            return Goods.TryParse(good, out var g) ? w.Cap(n, g) : 0;
        }
        catch (Exception) { return 0; }
    }

    public static double Shortage(string? node, string? good)
    {
        if (s_world is not { } w || w.Find(node) is not { } n || string.IsNullOrEmpty(good)) return 0;
        try { return w.Shortage(n, good.ToLowerInvariant()); }
        catch (Exception) { return 0; }
    }

    /// <summary>0.15.0: what the town's own culture pays for a good against the normal price (1 = normal), as caravans weigh it. The game
    /// already puts each item's own factor on the shop price; <see cref="PriceMultiplier"/> is the shortage part.</summary>
    public static double TownPrice(string? node, string? good) =>
        s_world is { } w && w.Find(node) is { } n && Goods.TryParse(good, out var g) ? w.TownPrice(n, g) : 1;

    /// <summary>0.15.0: for the ledger: each culture with prices of its own, its living towns, and those prices.</summary>
    internal static List<(List<string> Towns, IReadOnlyList<(string Item, double Factor)> Prices)> PriceGroups()
    {
        if (s_world is not { } w) return [];
        var names = s_names;
        return [.. w.Nodes.Where(n => n.Culture.PriceList.Count > 0 && !n.Holder.Unpeopled && PZA.SupplyLines.Prosperity.Counts(n))
            .GroupBy(n => n.Culture.Id, StringComparer.Ordinal)
            .Select(g => (g.OrderByDescending(n => n.Residents).ThenBy(n => n.Id, StringComparer.Ordinal)
                .Select(n => names != null && names.TryGetValue(n.Id, out var l) ? l : n.Id).Distinct().ToList(), g.First().Culture.PriceList))];
    }

    public static double PriceMultiplier(string? node, string? good)
    {
        if (s_world is not { } w || w.Find(node) is not { } n || string.IsNullOrEmpty(good)) return 1;
        try
        {
            if (string.Equals(good, "food", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var l in Goods.Food) if (n.Culture.Eats(l)) return w.PriceMultiplier(n, l);
                return 1;
            }
            return Goods.TryParse(good, out var g) ? w.PriceMultiplier(n, g) : 1;
        }
        catch (Exception) { return 1; }
    }

    public static double RoadRisk(string? fromNode, string? toNode)
    {
        if (s_world is not { Roads: { } roads } w || string.IsNullOrEmpty(fromNode) || string.IsNullOrEmpty(toNode)) return 0;
        try { return roads.Risk(fromNode, toNode, w.Cfg); }
        catch (Exception) { return 0; }
    }

    public static double Treasury(string? node)
    {
        if (s_world is not { } w || w.Find(node) is not { } n) return 0;
        try { return n.Treasury; }
        catch (Exception) { return 0; }
    }

    /// <summary>v4: finds a settlement's node id (e.g. <c>"town:..."</c>) by its display name (case-insensitive), or null when unknown/off.</summary>
    public static string? FindNodeByName(string? name)
    {
        if (s_world == null || s_names == null || string.IsNullOrWhiteSpace(name)) return null;
        try
        {
            string needle = name.Trim();
            foreach (var (id, n) in s_names)
                if (string.Equals(n, needle, StringComparison.OrdinalIgnoreCase)) return id;
            return null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// v4: adds (positive) or withdraws (negative) cats from a settlement's treasury, strictly conserved and clamped to [0, cap].
    /// Intended for external banking/economy mods (e.g. deposits, withdrawals, loans). Returns the actual signed cats delta applied.
    /// </summary>
    public static double AddTreasury(string? node, double catsDelta)
    {
        if (s_world is not { } w || string.IsNullOrEmpty(node) || !double.IsFinite(catsDelta) || catsDelta == 0) return 0;
        try { return w.RecordPlayerTradeMoney(node, catsDelta); }
        catch (Exception) { return 0; }
    }

    /// <summary>
    /// v4: appends an external economy event (e.g. <c>"bank_deposit"</c>, <c>"bank_loan"</c>, <c>"bank_default"</c>) into the News feed.
    /// </summary>
    public static bool RecordEvent(string? key, string? node, string? otherNode = null, string? faction = null, string? goodKey = null, double amount = 0)
    {
        if (s_world is not { } w || string.IsNullOrWhiteSpace(key)) return false;
        try { return w.EmitExternal(key, node ?? "", otherNode ?? "", faction ?? "", goodKey ?? "", amount); }
        catch (Exception) { return false; }
    }

    public static double ShopPurseMultiplier(string? node)
    {
        if (s_world is not { } w || w.Find(node) is not { } n) return 1;
        try { return w.ShopPurseMultiplier(n); }
        catch (Exception) { return 1; }
    }

    public static IReadOnlyList<IReadOnlyDictionary<string, object>> Nodes()
    {
        if (s_world is not { } w) return [];
        try
        {
            var names = s_names;
            var list = new List<IReadOnlyDictionary<string, object>>(w.Nodes.Count);
            foreach (var n in w.Nodes)
            {
                string name = names != null && names.TryGetValue(n.Id, out var label) ? label : n.Id;
                var row = new Dictionary<string, object>
                {
                    ["Node"] = n.Id,
                    ["Name"] = name,
                    ["Kind"] = n.Kind.ToString().ToLowerInvariant(),
                    ["Holder"] = n.Holder.Faction,
                    ["Besieged"] = n.Besieged,
                    ["Active"] = !n.Asleep,
                    ["Treasury"] = n.Treasury,
                    ["ShopPurseMult"] = w.ShopPurseMultiplier(n),
                    ["IsPlayerBase"] = n.IsPlayerBase,
                    ["CountedFrom"] = n.Counted != null ? "fiefdom" : "",
                    ["Residents"] = n.Residents,
                    ["Guards"] = n.Soldiers,
                    ["X"] = n.X,
                    ["Z"] = n.Z,
                    ["food"] = w.AllowedFood(n),
                    ["food.cap"] = 2.0 * w.FoodTarget(n),
                    ["Fed"] = s_fed?.Fed(n.Id) ?? 1.0,
                    ["Prosperity"] = Prosperity(n.Id),
                    ["ProsperityScore"] = ProsperityScore(n.Id),
                };
                foreach (var g in Goods.All)
                {
                    string k = Goods.Key(g);
                    row[k] = n.Stock[(int)g];
                    row[k + ".cap"] = w.Cap(n, g);
                }
                list.Add(row);
            }
            return list;
        }
        catch (Exception) { return []; }
    }

    public static IReadOnlyList<IReadOnlyDictionary<string, object>> Caravans()
    {
        if (s_world is not { } w) return [];
        try
        {
            var list = new List<IReadOnlyDictionary<string, object>>(w.Caravans.Count);
            foreach (var c in w.Caravans)
            {
                if (c.Hidden) continue;                                        // the rich caravan, until the player has its route
                var (x, z) = w.CaravanPosition(c);
                list.Add(new Dictionary<string, object>
                {
                    ["Id"] = c.Id,
                    ["Faction"] = c.Faction,
                    ["From"] = c.From,
                    ["To"] = c.To,
                    ["Good"] = Goods.Key(c.Good),
                    ["Amount"] = c.Amount,
                    ["Progress"] = c.Progress,
                    ["Escort"] = c.Escort,
                    ["Smuggler"] = c.Smuggler,
                    ["Loot"] = c.Loot,
                    ["Total"] = c.Total,
                    ["X"] = x,
                    ["Z"] = z,
                });
            }
            return list;
        }
        catch (Exception) { return []; }
    }

    public static IReadOnlyList<IReadOnlyDictionary<string, object>> News(long sinceSeq = 0)
    {
        if (s_world is not { } w) return [];
        try
        {
            string PlaceName(string id) => id.Length > 0 && s_names is { } names && names.TryGetValue(id, out var label) ? label : id;
            var list = new List<IReadOnlyDictionary<string, object>>();
            foreach (var e in w.Events)
            {
                if (e.Seq <= sinceSeq) continue;
                list.Add(new Dictionary<string, object>
                {
                    ["Seq"] = e.Seq,
                    ["Generation"] = s_generation,
                    ["Hours"] = e.Hours,
                    ["Key"] = e.Key,
                    ["Node"] = e.Node,
                    ["Place"] = PlaceName(e.Node),
                    ["OtherNode"] = e.OtherNode,
                    ["OtherPlace"] = PlaceName(e.OtherNode),
                    ["Faction"] = e.Faction,
                    ["FactionName"] = e.Faction.Length == 0 ? "" : s_factionName?.Invoke(e.Faction) ?? "",
                    ["Good"] = e.GoodKey,
                    ["Amount"] = e.Amount,
                });
            }
            return list;
        }
        catch (Exception) { return []; }
    }

    public static bool TryConsume(string? node, string? good, double amount, string reason = "")
    {
        _ = reason;
        if (s_world is not { } w) return false;
        try { return w.TryConsume(node, good, amount); }
        catch (Exception) { return false; }
    }
}
