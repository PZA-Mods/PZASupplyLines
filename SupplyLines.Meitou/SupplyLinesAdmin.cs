// PZA's Supply Lines for Meitou: the `supply` console command (status, on|off, reset, reload, ledger, stock, treasure). Author: PZA.
// Licence: GPLv3 or later.
using Meitou.Simulation;

namespace PZA.SupplyLines.Meitou;

public sealed partial class SupplyLinesSystem
{
    public static readonly string[] AdminSubcommands = ["on", "off", "reset", "reload", "ledger", "stock", "treasure", "squads", "dump", "break", "look", "famine"];

    static readonly WeakReference<SupplyLinesSystem?> s_local = new(null);
    static long s_localTick = long.MinValue / 2;

    /// <summary>The status line: this machine's own world, else the server's ledger header, else nothing to show.</summary>
    public static string LocalStatus(string version, long tick, IReadOnlyList<object> extras)
    {
        if (s_local.TryGetTarget(out var system) && system != null && Math.Abs(tick - s_localTick) < 600)
            return $"Supply Lines {version}: {system.Status()}";
        return extras.OfType<LedgerView>().FirstOrDefault() is { } view
            ? $"Supply Lines {version} (server): {view.Header}"
            : $"Supply Lines {version}: runs on the server";
    }

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        s_local.SetTarget(this);
        s_localTick = world.Tick;
        LedgerPublisher.SwitchedOff = admin?.Off == true;
        for (int i = 0; i < commands.Count; i++)
            if (commands[i] is PzaAdminCommand c) PzaAdmin.Handle(world, c, log, words => words[0].Equals("dump", StringComparison.OrdinalIgnoreCase) ? Dump(world, words) : Admin(words));
    }

    internal string Status()
    {
        string on = admin?.Off == true ? "off (supply off, saved with the world)" : !settings.Enabled ? "off (the Supply Lines setting)" : "on";
        return _world is not { } w
            ? $"{on}; no world yet"
            : $"{on}; {w.Nodes.Count} places, {w.Caravans.Count} caravans ({w.Caravans.Count(c => c.Smuggler)} smugglers), {w.PriceTrips} trips sent for a better price, {w.Nodes.Count(n => n.Besieged)} besieged, " +
              $"{w.Nodes.Count(n => w.Shortage(n, "food") > 0.02)} short of food" + (_caravanSquads is { } live ? "; " + live.Summary() : "")
              + "; towns: " + Towns.Summary() + (Budget is { } b ? "; " + b.Summary() : "")
              + (_fiefdom.Bound ? "; " + _fiefdom.Summary() : "");
    }

    internal string Admin(string[] words)
    {
        string sub = words[0].ToLowerInvariant();
        string rest = string.Join(' ', words.Skip(1));
        switch (sub)
        {
            case "on":
            case "off":
                if (admin == null) return "no switch in this world";
                admin.Off = sub == "off";
                if (admin.Off && _hungryOn) { _hungry?.ReleaseAll(); _hungryOn = false; }
                return admin.Off ? "goods, prices and hunger stop in this world (saved with the world)" : "Supply Lines runs again";
            case "reload":
                return "nothing to re-read: the settings are live and Supply Lines reads no data files of its own";
            case "reset":
                return Reset(words.Contains("--yes"));
        }
        if (_world is not { } w) return "no world yet";
        return sub switch
        {
            "ledger" => Ledger(w, rest),
            "stock" => rest.Length == 0 ? "which place? supply stock <place>" : Stock(w, rest),
            "treasure" => TreasureCommand(w, rest),
            "squads" => Squads(),
            "break" => BreakBuilding(w, rest),
            "look" => Game.HouseLook.State() + "; " + Game.HouseLook.Laid(),
            "famine" => FamineCommand(w, rest),
            _ => "no such subcommand",
        };
    }

    /// <summary>For headless test runs: the state as one JSON line (<see cref="StateDump"/>).</summary>
    string Dump(World world, string[] words) =>
        _world is not { } w ? "no world yet"
            : StateDump.Append(w, NameOf, id => _townFed.Fed(id), world.GameHours, world.Tick, Environment.GetEnvironmentVariable("MEITOU_DATA_DIR"), words.Length == 2 ? words[1] : "");

    /// <summary>For headless test runs: breaks one building of a loaded village as a quake would, puts Materials for one repair in its store and
    /// counts the day's wait as over. Without a place: the first village that is loaded.</summary>
    string BreakBuilding(SupplyWorld w, string place)
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MEITOU_DATA_DIR"))) return "for test runs with their own data folder only";
        if (_townRuins is not { } ruins || _ruinHost is not { } host) return "this Meitou has no calls to break or repair a town building";
        if (place.Contains("-INGAME", StringComparison.Ordinal)) return ruins.Break(place) ? $"broke {place}" : $"the engine refuses to break {place}";
        string? only = place.Length == 0 ? null : w.Find(place)?.Id ?? Find(w, place);   // an id tells places of one name apart
        if (place.Length > 0 && only == null) return $"no place named '{place}'";
        string why = "no such town site";
        for (int site = 0; site < _siteNodeIds.Length; site++)
        {
            string id = _siteNodeIds[site];
            if (id.Length == 0 || (only != null && id != only) || w.Find(id) is not { } n) continue;
            why = n.Kind is not (PlaceKind.Territory or PlaceKind.Resource) ? "a main town or a lair"
                : n.Besieged ? "besieged" : n.Holder.Unpeopled || n.Holder.Faction.Length == 0 ? "held by nobody" : !ruins.Loaded(site) ? "not loaded" : "";
            if (why.Length > 0) continue;
            if (ruins.Break(site) is not { } key)
            {
                why = $"loaded, but the engine refuses all its {ruins.Buildings(site)} buildings ({ruins.GameRuins(site)} ruins of the game's own)";
                continue;
            }
            w.AddStock(id, "materials", _rebuilder.MaterialsPerBuilding);
            _rebuilder.SkipWait(id, w.Hours);
            return $"broke {key} at {NameOf(id)} ({id}, {n.Kind}); broken by mods {host.CountRuinedBuildings(id)}, the game's own ruins {ruins.GameRuins(site)}, " +
                   $"materials {n.Stock[(int)Good.Materials]:F2}, repairs setting {(settings.RuinRebuilding ? "on" : "off")}";
        }
        return only != null ? $"{NameOf(only)}: nothing broken: {why}" : "no loaded village with a whole building";
    }

    string Reset(bool yes)
    {
        if (_world is not { } w) return "nothing to clear: no world yet";
        if (!yes)
            return $"would clear every place's stores and treasury ({w.Nodes.Count} places), {w.Caravans.Count} caravans, the refugees and the news, " +
                   "and start again from day one. Say `supply reset --yes`";
        int home = _refugees.SendAllHome(w);
        _refugees.Reset();
        _hungry?.ReleaseAll();
        _hungryOn = false;
        EconomyApi.Attach(null, null);
        _world = null;
        _pendingSave = null;
        RefugeeStore.Pending = null;
        Treasure.Reset();
        TreasureStore.Pending = null;
        Tips.Reset();
        TipsStore.Pending = null;
        Towns.Reset();
        ProsperityStore.Pending = null;
        Famine.Reset();
        _townFed.Reset();
        FamineStore.Pending = null;
        Budget?.ReleaseAll();
        _caravanSquads = null;
        _caravanHost = null;
        _failed = false;
        _lastHour = double.NaN;
        return $"cleared; Supply Lines starts again at once ({home} refugees sent home; caravans already on the roads stay ordinary squads)";
    }

    string? Find(SupplyWorld w, string place)
    {
        var named = w.Nodes.Select(n => (n.Id, Name: NameOf(n.Id))).ToList();
        return named.FirstOrDefault(n => n.Name.Equals(place, StringComparison.OrdinalIgnoreCase)).Id
               ?? named.FirstOrDefault(n => n.Name.Contains(place, StringComparison.OrdinalIgnoreCase)).Id;
    }

    string Squads()
    {
        if (_caravanSquads is not { } live || _caravanHost is not Game.EngineCaravanSquads host) return "none";
        var ids = live.ActiveSquads.Values.Concat(live.Guards.Keys).ToList();
        return ids.Count == 0 ? "no live caravan squads" : string.Join("\n", ids.Select(host.Describe));
    }

    string Ledger(SupplyWorld w, string place)
    {
        if (place.Length == 0)
        {
            var view = Ui.SupplyLedgerWindow.Build();
            return $"{view.Header}. Shortest: {string.Join("; ", view.Shortages.Take(5)).TrimEnd('.')}. News: {string.Join("; ", view.News.Take(3))}";
        }
        if (Find(w, place) is not { } id || w.Find(id) is not { } n) return $"no place named '{place}'";
        int owner = data.FactionIndex(n.Holder.Faction);
        string holder = owner >= 0 && owner < data.Factions.Count ? data.Factions[owner].Name : n.Holder.Faction;
        return $"{NameOf(id)} ({holder}){(n.Besieged ? " [SIEGE]" : "")}: food {EconomyApi.Shortage(id, "food") * 100:F0}% short " +
               $"({EconomyApi.PriceMultiplier(id, "food"):F2}x), iron {EconomyApi.PriceMultiplier(id, "iron"):F2}x, " +
               $"contraband {EconomyApi.PriceMultiplier(id, "contraband"):F2}x, {n.Treasury:N0} cats (shop purses {w.ShopPurseMultiplier(n):F2}x)";
    }

    string Stock(SupplyWorld w, string place)
    {
        if (Find(w, place) is not { } id || w.Find(id) is not { } n) return $"no place named '{place}'";
        var goods = Goods.All.Select(g => (g, have: n.Stock[(int)g], cap: w.Cap(n, g))).Where(r => r.have >= 0.05 || r.cap > 0)
            .Select(r => $"{Goods.Key(r.g)} {r.have:F0}/{r.cap:F0}");
        return $"{NameOf(id)}: {string.Join(", ", goods)}";
    }
}
