// PZA's Supply Lines for Meitou: translatable UI and log strings. Author: PZA. Licence: GPLv3 or later.
namespace PZA.SupplyLines.Meitou;

/// <summary>All log and user-facing strings in one table so they stay translatable.</summary>
public static class Strings
{
    public static string Loaded(string version) =>
        $"v{version} - PZA's Supply Lines for Meitou, by PZA: goods, upkeep and shortages off screen";

    /// <summary>The ledger's row on Settings > Controls (Meitou adds the mod's name; 48 characters at most).</summary>
    public static string LedgerKeyLabel => "Supply Ledger";
    public static string LedgerKeyReady => "ledger key: Shift+U unless you changed it (Settings > Controls)";
    public static string LedgerKeyRefused(string why) => $"ledger key: off, Meitou refused it ({why}); F10 > Mods still opens the ledger";

    public static string WorldStarted(int places, int roads, int cultures, int items, bool fromSave) =>
        fromSave
            ? $"world ready from save: {places} places, {roads} roads, {cultures} cultures, {items} sorted items"
            : $"world ready (new): {places} places, {roads} roads, {cultures} cultures, {items} sorted items (day one vanilla)";

    /// <summary>A joined game whose server sends no ledger (a Meitou without networked mod data).</summary>
    public static string LedgerOnServer => "runs on the server; the ledger shows in single player for now";

    public static string AdminUsage => "supply help|status|ledger [place]|stock <place>|on|off|treasure [now|go|give]|squads|famine [place]|dump <name>|reset [--yes]|reload";

    public static string AdminHelp => """
        Supply Lines admin commands (help and status: anyone; the rest: single player, the server, or a player on the server's pza-admins.txt)
          supply status            version, on or off, places, caravans, sieges and shortages
          supply ledger [place]    the ledger's summary, or one place's shortages, prices and treasury
          supply stock <place>     a place's stores, good by good
          supply treasure [now|go]    the rich caravan and its stolen route; now: plan one, go: send it off
          supply squads            the live caravan squads: who walks, who guards, who fights
          supply famine [place]    the starving towns and their run-down homes (setting "Starving towns look run-down")
          supply famine <place> <fed 0-1> [days]    for the look only: count the town as this well fed, [days] on at once; off: as it is
          supply look              which homes are drawn run-down on this machine
          supply dump <name>       test runs only (MEITOU_DATA_DIR set): adds the state as a JSON line to supply-dump/<name>.jsonl there
          supply break [place]     test runs only: breaks one building of a loaded village and stocks materials to repair it
          supply on | off          run or stop Supply Lines in this world (saved with the world)
          supply reset [--yes]     start every place again from day one (without --yes: says what it would clear)
          supply reload            nothing to re-read: the settings are live and it reads no data files of its own
        README: "Admin commands".
        """;

    public static string SaveRefused(string reason) =>
        $"saved supply data could not be read ({reason}): reseeded to day one";

    public static string StartFailed(string reason) =>
        $"Supply Lines could not start and stays off in this world: {reason}";

    public static string TownSwitched(string placeName, string id, string fromHolder, string toHolder, string culture) =>
        $"world-state switch: {placeName} ({id}) {fromHolder} -> {toHolder} (culture: {culture}; stock kept)";

    public static string DailySummaryHeader(int day, int places, int caravans, double stepMs) =>
        $"day {day}: {places} places, {caravans} caravans (last step {stepMs:F3} ms); most short of food:";

    public static string DailySummaryEntry(string name, string id, double stock, double target, double shortagePct) =>
        $"{name} ({id}) {stock:F1}/{target:F1} ({shortagePct:F0}% short)";

    public static string DailySummaryNoneShort(int day, int places, int caravans, double stepMs) =>
        $"day {day}: {places} places, {caravans} caravans (last step {stepMs:F3} ms); no food shortages";

    public static string NewsLine(string key, string placeName, string goodKey, double amount, string? otherName = null) => key switch
    {
        "refugees_left" => $"{amount:F0} of {placeName}'s hungry townsfolk left for {otherName ?? "a fed town"}",
        "refugees_returned" => $"{amount:F0} of {placeName}'s townsfolk came home from {otherName ?? "a fed town"} now the town is fed",
        "famine" => $"{placeName} is running dangerously short of food",
        "caravan_raided" => $"A supply caravan carrying {goodKey} near {placeName} was raided ({amount:F0} lost)",
        "route_cut" => $"A supply caravan turned back from {placeName} because the road was cut",
        "contraband_seized" => $"Gate guards at {placeName} seized a smuggler's {goodKey} shipment ({amount:F0} confiscated)",
        "siege_began" => $"{placeName} is under siege and its supply lines are cut",
        "siege_lifted" => $"The siege of {placeName} has lifted; rebuilding has begun",
        "town_raided" => $"Raiders struck {placeName}'s stores ({amount:F0} goods looted or destroyed)",
        "loot_home" => $"Raiders brought {amount:F0} goods home to {placeName}, taken from {otherName ?? "a town"}",
        "loot_lost" => $"Raiders lost the {amount:F0} goods they took from {otherName ?? "a town"} near {placeName}",
        "lair_cleared" => $"A bandit lair near {placeName} was cleared, making the roads safer",
        "ruin_repaired" => $"Settlers at {placeName} repaired a ruined building using delivered materials",
        "settlement_rebuilt" => $"{placeName} has been rebuilt from ruins into a working settlement",
        "goods_stolen" => $"Goods went missing from {placeName}'s stores ({amount:0.##} {goodKey})",
        "townsfolk_downed" => $"{amount:F0} of {placeName}'s townsfolk were knocked out; their work is lost for a day",
        "townsfolk_killed" => $"{amount:F0} of {placeName}'s townsfolk were killed; the town is short of hands",
        "bank_default" => $"Bank loan default at {placeName} ({amount:N0} cats unpaid)",
        "bank_deposit" => $"Large bank deposit at {placeName} ({amount:N0} cats)",
        "bank_loan" => $"Bank loan issued at {placeName} ({amount:N0} cats)",
        _ => $"Supply update at {placeName}: {key}",
    };

    public static string RouteFound(string from, string to, double leavesIn) => leavesIn > 0
        ? $"Stolen route: a rich caravan leaves {from} for {to} in {Math.Ceiling(leavesIn):F0} hours, heavily guarded. It is marked on your World Map."
        : $"Stolen route: a rich caravan is on the road from {from} to {to}, heavily guarded. It is marked on your World Map.";

    /// <summary>0.17.0: a trader's tip. <paramref name="from"/>: where the caravan set out, null when from this town, "" when the player does not know that place either.</summary>
    public static string CaravanTip(string town, string good, string? from) =>
        $"Traders in {town} speak of a caravan{(string.IsNullOrEmpty(from) ? "" : $" from {from}")} taking {good} to a place you haven't found. It is marked on your World Map until it arrives.";

    /// <summary>0.17.1: the same tip in a local's own words (<paramref name="from"/> as in <see cref="CaravanTip"/>).</summary>
    public static string CaravanWord(long pick, string good, string? from) => (from, pick % 2) switch
    {
        (null, 0) => $"A caravan set out from here with {good}. Bound for some place I'd wager you've never seen.",
        (null, _) => $"One of our caravans is hauling {good} somewhere off the roads you know. Follow it and see.",
        ("", 0) => $"There's a caravan about with {good}, bound for some place I'd wager you've never seen.",
        ("", _) => $"Somebody's hauling {good} somewhere off the roads you know. Follow the caravan and see.",
        (_, 0) => $"A caravan out of {from} is carrying {good} to some place I'd wager you've never seen.",
        _ => $"They're hauling {good} from {from} to somewhere off the roads you know. Follow the caravan and see.",
    };

    public static string CaravanWordMarked => "The caravan you heard of is marked on your World Map until it arrives.";

    public static string RouteKnown => "This route is already marked on your World Map.";

    public static string RouteStale => "This stolen route is out of date: the caravan is gone.";

    public static string RichCaravanEnded(TreasureEnd end, string from, string to) => end switch
    {
        TreasureEnd.Arrived => $"The rich caravan from {from} has reached safety.",
        TreasureEnd.Lost => $"The rich caravan from {from} to {to} was robbed and will never arrive.",
        _ => $"{from} has called off its rich caravan to {to}.",
    };

    public static string Nobody => "nobody";

    /// <summary>0.18.0: a player town as Fiefdom counts it, for the ledger and the daily log.</summary>
    public static string CountedTown(TownCount c)
    {
        var goods = new List<string>();
        var work = new List<string>();
        int told = 0;
        foreach (var g in Goods.All)
        {
            if (c.Stock[(int)g] > 0) goods.Add($"{c.Stock[(int)g]:F0} {Goods.Key(g)}");
            if (c.Workers[(int)g] is > 0 and var n) { work.Add($"{n} {Goods.Key(g)}"); told += n; }
        }
        if (work.Count > 0 && c.AtWork > told) work.Add($"{c.AtWork - told} other");
        string at = $"{c.AtWork} at work{(work.Count > 0 ? $" ({string.Join(", ", work)})" : "")}";
        string stock = c.Boxes == 0 ? "no stock boxes marked"
            : $"{c.Boxes} stock box{(c.Boxes == 1 ? "" : "es")}: {(goods.Count > 0 ? string.Join(", ", goods) : "nothing Supply Lines tracks")}";
        return $"counted from Fiefdom: {c.Residents} resident{(c.Residents == 1 ? "" : "s")}, {c.Guards} guard{(c.Guards == 1 ? "" : "s")}, {at}; {stock}";
    }
}
