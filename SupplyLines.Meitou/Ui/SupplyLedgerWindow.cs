// PZA's Supply Lines for Meitou: in-game Supply Ledger window on PZA's Meitou UI (Shift+U). Author: PZA. Licence: GPLv3 or later.
// Follows PZA UI rules: help tab inside, F7 hides with HUD, Escape closes, drag title to move, screen-scaled fractions, pure EconomyApi reads.
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using PZA.MeitouUi;

namespace PZA.SupplyLines.Meitou.Ui;

public static class SupplyLedgerWindow
{
    const string Id = "pza.supplylines.ledger";
    static PzaWindow? s_window;
    static long s_lastRefreshTick = -1000;
    static string s_header = "Supply Lines: waiting for world...";
    static List<string> s_shortages = [];
    static List<string> s_caravans = [];
    static List<string> s_treasuries = [];
    static List<string> s_news = [];
    static List<string> s_ruins = [];
    static List<string> s_prices = [];
    public const int NewsShown = 50;

    static readonly string HelpText =
        "PZA's Supply Lines Ledger\n\n" +
        "- Shortages: Towns running low on food, iron, arms, or contraband, with live shop price multipliers (0.60x-2.20x ordinary; 0.80x-1.50x contraband).\n" +
        "- Town Prices: what each people pays more or less for than usual, from Kenshi's own data and any mod that changes trade prices. Caravans follow it too, and hungry towns still get their food first. Shortage prices come on top.\n" +
        "- Caravans: Active supply, trade, and smuggler caravans moving on real roads (handed to real squads near you).\n" +
        "- Treasuries: Richest hubs vs. strapped towns (scales shop restock purses and daily NPC shopper wages), plus your auto-detected player outposts.\n" +
        "- How towns are doing (on the Treasuries tab): thriving, steady, struggling or failing, from food, shortages, treasury and goods arriving over the last days. It moves over days, not hours, and changes nothing by itself.\n" +
        "- Raid loot (with Dustlife): whoever raids or conquers a town takes about a fifth of its stores. Half of that is destroyed, half walks to their nearest place, marked red on the World Map. It is theirs only if they get there. Near you they are a real squad with the loot in their bags.\n" +
        "- News: the last 50 things that happened, newest first: famines, raided caravans, cut roads, smuggler busts, sieges, raids, repaired buildings, rebuilt settlements, and (with The Wasteland Remembers) goods taken from towns and townsfolk knocked out or killed.\n" +
        "- Rebuilding: faction-held ruins with buildings still ruined. Each repair costs 12 building materials delivered by caravan, at most one a day per place; when the last building of a ruin is repaired it becomes a working settlement. Counts are since the game was started or loaded.\n" +
        "- Hungry towns: a town on Shortages that has eaten under 90% of its need over about the last day shows 'eating N% of its need'. Its own people go Hungry (Really Hungry on short rations, never starved), and its food shops restock less food: the fresh food is cut to that share, never below a quarter, and not while you stand near the trader. Both pass once the town is fed.\n\n" +
        "- Refugees: a town under a third fed for three days sends a quarter of its people (2 to 12) to the nearest well-fed town of its faction; the News tab says who went where. They eat there, and come home once their town has been fed for two days and has food for them.\n" +
        "- Rich caravans: every two or three weeks a rich town sends out its cats and goods with hired guards. The Shinobi Thieves' shops hold the stolen route for three days first (guild members can buy it; anyone can try to steal it). Carry it and the caravan is marked on your World Map in bright yellow. The cats are in its people's bags.\n" +
        "- World Map (M): shows the trade road network (gold = active caravan route, red/orange = dangerous road, violet = smuggler route) and live caravan markers with cargo tooltips. Toggleable in Settings -> Mods.\n\n" +
        "Console: `supply help` lists the status and admin commands.\n\n" +
        "Controls: Shift+U toggles this window (change it on Settings -> Controls); Escape closes it; F7 hides it with the HUD; drag the title bar to move; Settings -> Mods toggles individual features.";

    public static void Setup()
    {
        if (s_window != null) return;
        s_window = new PzaWindow(Id, BuildLayout, modal: false)
        {
            Bind = Bind,
            Event = OnEvent,
        };
        PzaUi.Add(s_window);
    }

    public static void Toggle() => s_window?.Toggle();
    public static void Open() => s_window?.Open();
    public static void Close() => s_window?.Close();

    static string BuildLayout() => PzaLayout.Doc(
        PzaLayout.Window("Root", "PZA'S SUPPLY LINES — LEDGER", 0.22, 0.14, 0.56, 0.68,
            PzaLayout.Text("lbHeader", 0.03, 0.02, 0.94, 0.06, wrap: true),
            PzaLayout.Tabs("tbMain", 0.03, 0.09, 0.94, 0.80,
                ("Shortages & Prices", [PzaLayout.List("lsShortages", 0.01, 0.02, 0.98, 0.96)]),
                ("Town Prices", [PzaLayout.List("lsPrices", 0.01, 0.02, 0.98, 0.96)]),
                ("Caravans", [PzaLayout.List("lsCaravans", 0.01, 0.02, 0.98, 0.96)]),
                ("Treasuries & Bases", [PzaLayout.List("lsTreasuries", 0.01, 0.02, 0.98, 0.96)]),
                ("News", [PzaLayout.List("lsNews", 0.01, 0.02, 0.98, 0.96)]),
                ("Rebuilding", [PzaLayout.List("lsRuins", 0.01, 0.02, 0.98, 0.96)]),
                PzaLayout.HelpList("Help", "lsHelp")),
            PzaLayout.Button("btnRefresh", 0.03, 0.91, 0.18, 0.06),
            PzaLayout.Button("btnClose", 0.79, 0.91, 0.18, 0.06, isDefault: true)));

    static bool s_saidServer;
    static LedgerView? s_lastShown;

    static void RefreshSnapshot(bool force = false)
    {
        s_lastRefreshTick = Environment.TickCount64;
        var player = PzaUi.Player;
        if (LedgerRemote.Joined(player))
        {
            // A joined client only ever shows what the server sent (or the waiting line); it never builds or publishes a local world view.
            if (LedgerRemote.From(player) is { } sent) { Show(sent); return; }
            if (!s_saidServer) { s_saidServer = true; PzaUi.Log?.Invoke($"multiplayer: {Strings.LedgerOnServer}"); }
            Show(Empty($"Supply Lines: {Strings.LedgerOnServer}", Strings.LedgerOnServer));
            return;
        }
        s_saidServer = false;
        if (!EconomyApi.Active) { Show(Empty("Supply Lines: inactive (start or load a game)", "No active world.")); return; }
        Show((force ? LedgerPublisher.RefreshNow() : LedgerPublisher.Current()) ?? Empty("Supply Lines: inactive (start or load a game)", "No active world."));
    }

    static LedgerView Empty(string header, string line) => new(header, [line], [line], [line], [line], [line], [line]);

    static void Show(LedgerView v)
    {
        if (ReferenceEquals(v, s_lastShown)) return;
        s_lastShown = v;
        s_header = v.Header;
        s_shortages = [.. v.Shortages];
        s_caravans = [.. v.Caravans];
        s_treasuries = [.. v.Treasuries];
        s_news = [.. v.News];
        s_ruins = [.. v.Ruins];
        s_prices = [.. v.Prices];
    }

    /// <summary>The ledger from the running world (single player, or the server's copy for its players).</summary>
    public static LedgerView Build()
    {
        var nodes = EconomyApi.Nodes();
        var caravans = EconomyApi.Caravans();
        int besieged = 0, playerBases = 0;
        var shortRows = new List<(double Score, string Line)>();
        var treasRows = new List<(double Mult, string Line)>();
        var baseLines = new List<string>();
        var bands = new Dictionary<string, List<(double Score, string Name)>>(StringComparer.Ordinal);

        foreach (var row in nodes)
        {
            string id = row.TryGetValue("Node", out var iv) ? iv?.ToString() ?? "" : "";
            string name = row.TryGetValue("Name", out var nv) ? nv?.ToString() ?? id : id;
            bool isBesieged = row.TryGetValue("Besieged", out var bv) && bv is true;
            bool isPlayer = row.TryGetValue("IsPlayerBase", out var pv) && pv is true;
            if (isBesieged) besieged++;
            if (isPlayer) playerBases++;

            double foodShort = EconomyApi.Shortage(id, "food");
            double foodMult = EconomyApi.PriceMultiplier(id, "food");
            double ironMult = EconomyApi.PriceMultiplier(id, "iron");
            double contraMult = EconomyApi.PriceMultiplier(id, "contraband");
            string tag = isBesieged ? " [SIEGE]" : isPlayer ? " [OUTPOST]" : "";

            if (foodShort > 0.02 || foodMult > 1.05 || contraMult > 1.05)
            {
                double fed = EconomyApi.Fed(id);
                string eats = fed < 0.95 ? $", eating {fed * 100:F0}% of its need" : "";
                shortRows.Add((foodShort, $"{name}{tag}: food {foodShort * 100:F0}% short ({foodMult:F2}x){eats} | iron {ironMult:F2}x | contra {contraMult:F2}x"));
            }

            double treas = row.TryGetValue("Treasury", out var tv) && tv is double td ? td : 0;
            double purseMult = row.TryGetValue("ShopPurseMult", out var pmv) && pmv is double pmd ? pmd : 1.0;
            if (treas > 0 || isPlayer)
            {
                string line = $"{name}{tag}: {treas:N0} cats (purse {purseMult:F2}x)";
                if (isPlayer)
                {
                    baseLines.Add("[YOUR BASE] " + line);
                    if (EconomyApi.CountedLine(id) is { } counted) baseLines.Add("    " + counted);
                }
                else treasRows.Add((purseMult, line));
            }
            if (EconomyApi.Prosperity(id) is { Length: > 0 } band)
                (bands.TryGetValue(band, out var towns) ? towns : bands[band] = []).Add((EconomyApi.ProsperityScore(id), name + tag));
        }

        shortRows.Sort((a, b) => b.Score.CompareTo(a.Score));
        List<string> shortages = shortRows.Count == 0
            ? ["All towns are well-supplied (near 1.00x vanilla prices)."]
            : shortRows.Take(25).Select(x => x.Line).ToList();

        var carLines = new List<string>(caravans.Count);
        foreach (var c in caravans)
        {
            string from = c.TryGetValue("From", out var fv) ? fv?.ToString() ?? "?" : "?";
            string to = c.TryGetValue("To", out var tv) ? tv?.ToString() ?? "?" : "?";
            string good = c.TryGetValue("Good", out var gv) ? gv?.ToString() ?? "?" : "?";
            double amt = c.TryGetValue("Amount", out var av) && av is double ad ? ad : 0;
            double prog = c.TryGetValue("Progress", out var prv) && prv is double prd ? prd : 0;
            bool smug = c.TryGetValue("Smuggler", out var sv) && sv is true;
            if (c.TryGetValue("Loot", out var lv) && lv is true)
            {
                double all = c.TryGetValue("Total", out var ttv) && ttv is double ttd ? ttd : amt;
                carLines.Add($"[RAID LOOT] {from} -> {to}: {all:F0} goods, mostly {good} ({prog * 100:F0}%)");
                continue;
            }
            string kind = smug ? "[SMUGGLER] " : "";
            carLines.Add($"{kind}{from} -> {to}: {amt:F0} {good} ({prog * 100:F0}%)");
        }
        List<string> onRoads = carLines.Count == 0 ? ["No caravans currently on the roads."] : carLines;

        treasRows.Sort((a, b) => b.Mult.CompareTo(a.Mult));
        var tOut = new List<string>();
        if (EconomyApi.BankSummary is { Length: > 0 } bank) tOut.Add(bank);
        if (baseLines.Count > 0) tOut.AddRange(baseLines);
        if (bands.Count > 0)
        {
            tOut.Add("--- How towns are doing ---");
            foreach (string band in new[] { "failing", "struggling", "steady", "thriving" })
                if (bands.TryGetValue(band, out var towns))
                {
                    // the worst first; the best first among the thriving
                    var order = band == "thriving" ? towns.OrderByDescending(t => t.Score) : towns.OrderBy(t => t.Score);
                    string names = string.Join(", ", order.ThenBy(t => t.Name, StringComparer.Ordinal).Take(8).Select(t => t.Name));
                    tOut.Add($"{char.ToUpperInvariant(band[0])}{band[1..]} ({towns.Count}): {names}{(towns.Count > 8 ? ", ..." : "")}");
                }
        }
        tOut.Add("--- Richest Hubs ---");
        tOut.AddRange(treasRows.Take(10).Select(x => x.Line));
        if (treasRows.Count > 10)
        {
            tOut.Add("--- Most Strapped Towns ---");
            tOut.AddRange(treasRows.TakeLast(10).Reverse().Select(x => x.Line));
        }

        var nameOf = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in nodes)
            if (row.TryGetValue("Node", out var ni) && ni?.ToString() is { Length: > 0 } nid)
                nameOf[nid] = row.TryGetValue("Name", out var nn) ? nn?.ToString() ?? nid : nid;
        string header = $"Places: {nodes.Count} | Caravans: {caravans.Count} | Besieged: {besieged} | Your Outposts: {playerBases}";
        if (LedgerPublisher.SwitchedOff) header += " | switched off by an admin (supply off)";
        return new(header, shortages, onRoads, tOut, NewsLines(EconomyApi.News(), nameOf), RuinLines(EconomyApi.Ruins()), PriceLines(EconomyApi.PriceGroups()));
    }

    /// <summary>The newest <see cref="NewsShown"/> events, newest first, as "Day N: text".</summary>
    public static List<string> NewsLines(IReadOnlyList<IReadOnlyDictionary<string, object>> news, IReadOnlyDictionary<string, string> nameOf)
    {
        var lines = new List<string>();
        for (int i = news.Count - 1; i >= 0 && lines.Count < NewsShown; i--)
        {
            var e = news[i];
            string key = e.TryGetValue("Key", out var k) ? k?.ToString() ?? "" : "";
            string node = e.TryGetValue("Node", out var nd) ? nd?.ToString() ?? "" : "";
            string good = e.TryGetValue("Good", out var g) ? g?.ToString() ?? "" : "";
            double amount = e.TryGetValue("Amount", out var a) && a is double ad && double.IsFinite(ad) ? ad : 0;
            double hours = e.TryGetValue("Hours", out var h) && h is double hd && double.IsFinite(hd) ? hd : 0;
            string otherId = e.TryGetValue("OtherNode", out var on) ? on?.ToString() ?? "" : "";
            string name = nameOf.TryGetValue(node, out var nm) ? nm : node;
            string? other = otherId.Length == 0 ? null : nameOf.TryGetValue(otherId, out var onm) ? onm : otherId;
            lines.Add($"Day {(int)(hours / 24) + 1}: {Strings.NewsLine(key, name, good, amount, other)}");
        }
        return lines.Count == 0 ? ["Nothing has happened yet."] : lines;
    }

    /// <summary>For each culture with prices of its own: its towns, then its dearest and its cheapest items.</summary>
    public static List<string> PriceLines(IReadOnlyList<(List<string> Towns, IReadOnlyList<(string Item, double Factor)> Prices)> groups)
    {
        const int Towns = 4, Items = 8;
        static string Join(List<(string Item, double Factor)> items) =>
            string.Join(", ", items.Take(Items).Select(p => $"{p.Item} {p.Factor.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}x"))
            + (items.Count > Items ? $" and {items.Count - Items} more" : "");
        var lines = new List<string>();
        foreach (var (towns, prices) in groups.OrderBy(g => g.Towns[0], StringComparer.Ordinal))
        {
            var dear = prices.Where(p => p.Factor > 1).OrderByDescending(p => p.Factor).ThenBy(p => p.Item, StringComparer.Ordinal).ToList();
            var cheap = prices.Where(p => p.Factor < 1).OrderBy(p => p.Factor).ThenBy(p => p.Item, StringComparer.Ordinal).ToList();
            lines.Add($"--- {string.Join(", ", towns.Take(Towns))}{(towns.Count > Towns ? $" and {towns.Count - Towns} more" : "")} ---");
            if (dear.Count > 0) lines.Add("Pays more: " + Join(dear));
            if (cheap.Count > 0) lines.Add("Cheap: " + Join(cheap));
        }
        return lines.Count == 0 ? ["No town has prices of its own."] : lines;
    }

    /// <summary>Ruins still being rebuilt first (fewest left first), then the ones whose ruined buildings are all repaired.</summary>
    public static List<string> RuinLines(IReadOnlyList<IReadOnlyDictionary<string, object>> ruins)
    {
        static int I(IReadOnlyDictionary<string, object> r, string k) => r.TryGetValue(k, out var v) && v is int i ? i : 0;
        static double D(IReadOnlyDictionary<string, object> r, string k) => r.TryGetValue(k, out var v) && v is double d && double.IsFinite(d) ? d : 0;
        static string S(IReadOnlyDictionary<string, object> r, string k) => r.TryGetValue(k, out var v) ? v?.ToString() ?? "" : "";
        static bool B(IReadOnlyDictionary<string, object> r, string k) => r.TryGetValue(k, out var v) && v is true;
        var going = ruins.Where(r => I(r, "RuinedLeft") > 0).OrderBy(r => I(r, "RuinedLeft")).ThenByDescending(r => I(r, "Repaired")).ToList();
        var done = ruins.Where(r => I(r, "RuinedLeft") <= 0 && (I(r, "Repaired") > 0 || B(r, "Rebuilt"))).ToList();
        var lines = new List<string>();
        foreach (var r in going)
        {
            double mat = D(r, "Materials"), per = D(r, "MaterialsPerBuilding"), next = D(r, "NextRepairHours");
            string when = mat + 1e-9 < per ? $"waiting for building materials ({mat:F0} of {per:F0})"
                        : next > 0 ? $"next repair in {Math.Ceiling(next):F0} h" : "repairing now";
            lines.Add($"{S(r, "Name")}: {I(r, "RuinedLeft")} ruined building(s) left, {I(r, "Repaired")} repaired; {when}");
        }
        if (done.Count > 0)
        {
            lines.Add("--- Repaired ---");
            foreach (var r in done)
                lines.Add(B(r, "Rebuilt")
                    ? $"{S(r, "Name")}: rebuilt into a working settlement ({I(r, "Repaired")} building(s) repaired)"
                    : $"{S(r, "Name")}: every ruined building repaired ({I(r, "Repaired")})");
        }
        return lines.Count == 0 ? ["No buildings are being repaired. When a quake, shells or a siege break one in a village or outpost, its people repair it with delivered building materials."] : lines;
    }

    internal static void Bind(UiBindings b)
    {
        long now = Environment.TickCount64;
        if (now - s_lastRefreshTick >= 1000) RefreshSnapshot();
        b.Text["lbHeader"] = s_header;
        b.Text["btnRefresh"] = "Refresh";
        b.Text["btnClose"] = "Close";
        PzaWindow.Lines(b, "lsShortages", s_shortages);
        PzaWindow.Lines(b, "lsCaravans", s_caravans);
        PzaWindow.Lines(b, "lsTreasuries", s_treasuries);
        PzaWindow.Lines(b, "lsNews", s_news);
        PzaWindow.Lines(b, "lsRuins", s_ruins);
        PzaWindow.Lines(b, "lsPrices", s_prices);
        s_window?.Paragraphs(b, "lsHelp", HelpText);
        PzaWindow.Enable(b, "btnRefresh", "btnClose");
    }

    internal static void OnEvent(MyGuiEvent e)
    {
        if (e.Action == "btnClose") Close();
        else if (e.Action == "btnRefresh") RefreshSnapshot(force: true);
    }
}
