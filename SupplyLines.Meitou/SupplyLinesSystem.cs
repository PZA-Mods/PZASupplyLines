// PZA's Supply Lines for Meitou: hourly world tick system, save hook, and daily readout. Author: PZA. Licence: GPLv3 or later.
using System.Diagnostics;
using System.Numerics;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Population;
using Meitou.Simulation.Trading;
using PZA.SupplyLines.Meitou.Game;
using PZA.SupplyLines.Meitou.Ui;

namespace PZA.SupplyLines.Meitou;

/// <summary>
/// Supply Lines' per-world tick system (one per new game or load). Builds places and roads from <see cref="PopulationData"/>,
/// steps <see cref="SupplyWorld"/> once per game hour with zero per-frame allocations, follows world-state town switches,
/// syncs optional links (Dustlife, Composer, The Wasteland Remembers), hands near-player caravans to real squads,
/// adjusts shop prices through <see cref="ITradePriceFilter"/>, saves through <see cref="IModSaveData"/>, and logs one
/// food-shortage summary line per game day.
/// </summary>
public sealed partial class SupplyLinesSystem(PopulationData data, PopulationSystem? population, SupplySettings settings, Action<string> log, PzaSwitch? admin = null)
    : ITickSystem, ITradePriceFilter, ITradeObserver, IModSaveData, IStateHashed
{
    public SupplyLinesSystem(PopulationData data, PopulationSystem? population, Action<string> log)
        : this(data, population, new SupplySettings(), log) { }
    const int MaxStepsPerTick = 24 * 7;

    readonly long _generation = EconomyApi.NewWorld();
    SupplyWorld? _world;
    ItemCatalog? _catalog;
    HashSet<string>? _fauna;
    FactionProfileResolver? _profiles;
    Dictionary<string, string> _names = new(StringComparer.Ordinal);
    string[] _siteNodeIds = [];
    readonly PlaceWatch _watch = new();
    readonly DustlifeLink _dustlife = new();
    readonly ComposerLink _composer = new();
    readonly WastelandLink _twr = new();
    readonly TownImpactsLink _impacts = new();
    EngineHungryTownsfolk? _hungry;
    bool _hungryOn;
    readonly ChronicleLink _chronicle = new();
    readonly BankingLink _banking = new();
    readonly FiefdomLink _fiefdom = new();
    FiefdomTowns _fiefdomTowns = new();
    readonly List<Vector2> _playerPos = [];
    CaravanSquads? _caravanSquads;
    EngineCaravanSquads? _caravanHost;
    readonly RuinRebuilder _rebuilder = new();
    EngineRuinHost? _ruinHost;
    EngineTownRuins? _townRuins;
    readonly PurseScaler _purseScaler = new();
    EnginePurseScaler? _purseHost;
    readonly FoodShelves _shelves = new();
    /// <summary>0.10.4: the refugees and their save section, shared with <see cref="RefugeeSaveSystem"/>.</summary>
    public RefugeeStore RefugeeStore { get; init; } = new();
    Refugees _refugees => RefugeeStore.Refugees;
    /// <summary>0.14.0: how well each town is doing, and its save section, shared with <see cref="ProsperitySaveSystem"/>.</summary>
    public ProsperityStore ProsperityStore { get; init; } = new();
    Prosperity Towns => ProsperityStore.Towns;
    /// <summary>0.14.0: War Orchestration's shared limit of real squads; null without it.</summary>
    public WarOrchestrationLink? Budget { get; private set; }
    EngineFoodShelves? _shelfHost;
    readonly PlayerBaseSync _playerBaseSync = new();
    EnginePlayerBases? _playerBaseHost;
    long _lastNewsSeq;
    bool _dustlifeSaid, _composerSaid, _twrSaid, _impactsSaid, _bankingSaid;

    byte[]? _pendingSave;
    bool _captureOverflow;
    double _lastHour = double.NaN;
    long _lastLiveMapTick;
    int _summaryDay = -1;
    double _lastStepMs;
    bool _replan;                                                              // a town changed hands since the last food plan
    PlaceReader.ReadCache? _readCache;
    RoadGraph? _planRoads;                                                     // the plain roads the food plan asks for routes
    bool _failed;

    public long Generation => _generation;
    public SupplyWorld? Supply => _world;
    public ItemCatalog? Catalog => _catalog;

    public void SlowWorld(World world)
    {
        if (_world != null) ShowFamine();                                      // before Start the old world's list stays up, or homes flash after a load
        if (!settings.Enabled || admin?.Off == true || _failed) return;
        if (_world == null)
        {
            Start(world);
            ShowFamine();
            if (_world == null) return;
        }

        WatchTreasure(world);
        TellTips(world);
        PackLoot(world);
        if (settings.RealSquads && _caravanHost != null && _caravanSquads is { } live
            && (live.ActiveSquads.Count > 0 || live.Guards.Count > 0) && world.Tick >= _nextSteerTick)
        {
            _nextSteerTick = world.Tick + CarriedTicks;
            live.Steer(_world, _caravanHost);
        }
        double hours = world.GameHours;
        if (!double.IsFinite(hours) || hours < _lastHour + 1.0)
        {
            if (_caravanSquads is { ActiveSquads.Count: > 0 } && _caravanHost != null && world.Tick >= _lastLiveMapTick + 60)
            {
                _lastLiveMapTick = world.Tick;
                PublishMapSnapshot();
            }
            return;
        }

        int steps = Math.Clamp((int)Math.Floor(hours - _lastHour), 1, MaxStepsPerTick);
        if (_catalog != null && _fauna != null)
            if (_watch.PollSites(_world, data, _catalog, _fauna, _siteNodeIds, log, _profiles) > 0) _replan = true;

        if (settings.DustlifeLink)
        {
            _dustlife.TakeOver = settings.DustlifeCaptures ? (node, holder, justTaken) => TakeOver(data, node, holder, justTaken) : null;
            _dustlife.Sync(_world, settings.RaidLoot);
            if (_dustlife.Bound && !_dustlifeSaid) { _dustlifeSaid = true; log("linked to Dustlife: sieges and war road risk active"); }
        }

        if (_replan) ReplanFood();

        _world.Cfg.MaxSmugglers = settings.Smuggling ? 12 : 0;
        _world.Cfg.TownPrices = settings.TownPrices;

        long t0 = Stopwatch.GetTimestamp();
        for (int i = 0; i < steps; i++) _world.Step(1.0);
        _lastStepMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds / steps;
        _townFed.Update(_world, steps);
        Towns.Update(_world, _townFed.Fed, steps);
        MoveRefugees(steps);
        HungryTownsfolk();
        FamineHour(steps);
        _lastHour = Math.Floor(hours);

        EngineCaravanSquads.FillPlayerPositions(world, data, _playerPos);
        if (settings.RealSquads && _caravanSquads != null && _caravanHost != null)
        {
            _caravanSquads.Cfg.DefaultTemplate = CaravanTemplate();
            _caravanSquads.Sync(_world, _caravanHost, _playerPos);
        }
        HourTreasure(world);
        Tips.Prune(_world);

        if (settings.RuinRebuilding && _ruinHost != null)
            _rebuilder.Step(_world, _ruinHost);

        if (settings.PurseScaling && _purseHost != null)
            _purseScaler.Step(_world, _purseHost);

        if (settings.FoodShelves && _shelfHost != null)
        {
            _shelves.Step(id => _townFed.Fed(id), _shelfHost);              // 0.10.3: a hungry town's food shops restock less food
            _shelfHost.ClearStacks();
        }

        if (_playerBaseHost != null)
            _playerBaseSync.Sync(_world, _playerBaseHost, _names, log);

        if (settings.TwrImpacts && _catalog != null) ReadImpacts();
        ForwardNews(hours);
        if (_banking.Bound) EconomyApi.PublishBank(_banking.ReadSummary(world));
        _lastLiveMapTick = world.Tick;
        PublishMapSnapshot();

        int day = (int)(hours / 24.0);
        if (day != _summaryDay)
        {
            bool first = _summaryDay < 0;
            _summaryDay = day;
            _impacts.Retry();                                              // TWR may load after the world starts: try binding once a day
            if (!first && settings.DailyLog && settings.ComposerBeats && _composer.Bound) log(_composer.Summary());
            if (!first && settings.DailyLog && _impacts.Bound) log(_impacts.Summary());
            if (!first && settings.DailyLog && settings.FoodShelves && _shelfHost != null) log(_shelves.Summary());
            if (!first && settings.DailyLog && settings.Refugees) log(RefugeeReport());
            if (!first && settings.DailyLog)
                foreach (var n in _world.Nodes)
                    if (n.Counted is { } c) log($"{NameOf(n.Id)}: {Strings.CountedTown(c)}");
            if (!first && settings.DailyLog && _fiefdom.Stacks > 0) log(_fiefdom.Summary() + " since the world started");
            if (!first && settings.DailyLog)
            {
                log($"towns: {Towns.Summary()}; raid loot since the world started: {_world.LootSent} parties set out, {_world.LootHome} came home, {_world.LootLost} lost it on the way, {_world.LootLeft} too little to carry");
                if (Budget != null) log(Budget.Summary());
            }
            if (!first && settings.DailyLog) log(DailyReadout.Format(_world, _names, day, _lastStepMs));
            _chronicle.PushDailySnapshots(_world, _names, Math.Max(1, day + 1));
        }
    }

    /// <summary>0.16.0: a place changed hands in Dustlife's war: its new holder feeds it, supplies it and trades from it.</summary>
    void TakeOver(PopulationData data, Node node, string holder, bool justTaken)
    {
        if (_world == null || _catalog == null || _fauna == null) return;
        bool isFauna = holder.Length > 0 && _fauna.Contains(holder);
        var profile = _profiles?.Resolve(holder.Length == 0 ? null : holder, isFauna) ?? SupplyLore.ProfileOf(holder.Length == 0 ? null : holder, isFauna);
        var culture = node.Culture;
        int i = Array.IndexOf(_siteNodeIds, node.Id);
        if (holder.Length > 0 && i >= 0 && i < data.Sites.Count)
            culture = PlaceReader.CultureOf(data, _catalog, data.Sites[i].Town, holder).Culture;
        string from = string.IsNullOrEmpty(node.Holder.Faction) ? Strings.Nobody : FactionName(node.Holder.Faction) ?? node.Holder.Faction;
        PlaceWatch.Apply(_world, node, profile, culture, changed: true, justTaken);
        _replan = true;
        log($"{NameOf(node.Id)}: {from} -> {(holder.Length == 0 ? Strings.Nobody : FactionName(holder))}, following Dustlife's war");
    }

    /// <summary>0.20.0: towns changed hands this hour: who grows food for whom is planned again, once for all of them.</summary>
    void ReplanFood()
    {
        _replan = false;
        if (_world == null || _catalog == null) return;
        long t0 = Stopwatch.GetTimestamp();
        _fauna = PlaceReader.FaunaFactions(data);
        var r = FoodReplan.Run(data, _catalog, _fauna, _world, _refugees, Reach, _readCache, _profiles);
        log($"towns changed hands: food planned again, {r.Changed} place(s) make something else; {r.FedTowns} places fed by {r.Sources} suppliers, {r.CutOff} near one but with no road"
            + (r.OnlyAfterReload > 0 ? $"; {r.OnlyAfterReload} place(s) join at the next load" : "") + $" ({Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0.0} ms)");
    }

    Func<Node, Node, bool> Reach(List<Node> nodes) =>
        RoadBuilder.Reach(data, nodes, settings.NoGoZones, _planRoads ??= RoadBuilder.Build(data, new SupplyWorld(nodes)));

    /// <summary>0.10.4: hungry towns send people to fed towns of their faction, and they come home (core <see cref="Refugees"/>).</summary>
    void MoveRefugees(int hours)
    {
        if (_world == null) return;
        if (settings.Refugees) _refugees.Step(_world, id => _townFed.Fed(id), hours);
        else if (_refugees.Flights.Count > 0) log($"refugees off: {_refugees.SendAllHome(_world)} people sent home");
    }

    /// <summary>0.18.0: the player's Fiefdom towns as they really are, once an hour; null (estimates, as before) without Fiefdom or with the setting off.</summary>
    IReadOnlyDictionary<int, TownCount>? CountFiefdom(World world, EngineTownSites sites)
    {
        if (!settings.FiefdomTowns || _catalog == null || !_fiefdomTowns.Bound) return null;
        var counts = _fiefdomTowns.Read(world, _catalog, sites);
        if (_fiefdomTowns.Failed is { } why) log($"Fiefdom's towns could not be read, they are estimated until the next load: {why}");
        return counts;
    }

    string RefugeeReport()
    {
        var parts = new List<string> { _refugees.Summary() };
        foreach (var f in _refugees.Flights)
            parts.Add($"{f.People} from {NameOf(f.From)} living in {NameOf(f.To)} since day {(int)(f.LeftHour / 24) + 1}");
        return string.Join("; ", parts);
    }

    string NameOf(string id) => _names.TryGetValue(id, out var n) && n.Length > 0 ? n : id;

    void PublishMapSnapshot()
    {
        if (_world == null) { EconomyApi.PublishMap(null); return; }
        var squads = _caravanSquads;
        var host = _caravanHost;
        EconomyApi.PublishMap(TradeMapSnapshot.Capture(
            _world,
            _names,
            squads != null && host != null ? id => squads.LivePosition(id, host) : null,
            Treasure.LoadingPin(_world, _names),
            SiteOf,
            Tips.Has));
    }

    /// <summary>0.10.2: a town that has eaten poorly lately holds its own people at a hungry level (EngineHungryTownsfolk).</summary>
    void HungryTownsfolk()
    {
        if (_hungry == null) return;
        if (settings.HungryTownsfolk)
        {
            _hungry.Apply(id => TownFed.Level(_townFed.Fed(id)));
            _hungryOn = true;
        }
        else if (_hungryOn)
        {
            _hungry.ReleaseAll();
            _hungryOn = false;
        }
    }

    /// <summary>0.10.1: what the player did to towns, from TWR (thefts, townsfolk downed or killed), applied to their stores.</summary>
    void ReadImpacts()
    {
        if (_world == null || _catalog == null) return;
        var cat = _catalog;
        foreach (var r in _impacts.Read()) _impacts.Apply(_world, id => cat.Classify(id), r);
        if (_impacts.Bound && !_impactsSaid) { _impactsSaid = true; log("linked to The Wasteland Remembers: town thefts and townsfolk read"); }
    }

    /// <summary>A faction's name as the game shows it, from its record id; null when the game has no such faction (fauna, an old save).</summary>
    string? FactionName(string id)
    {
        int i = data.FactionIndex(id);
        return i >= 0 && i < data.Factions.Count ? data.Factions[i].Name : null;
    }

    void ForwardNews(double gameHours)
    {
        if (_world == null) return;
        List<SupplyEvent>? fresh = null;
        foreach (var e in _world.Events)
        {
            if (e.Seq <= _lastNewsSeq) continue;
            _lastNewsSeq = e.Seq;
            (fresh ??= []).Add(e);
        }
        if (settings.ComposerBeats)                                         // every hour: a story told to wait is asked about again
        {
            _composer.Forward(_world, fresh ?? [], _playerPos, gameHours, dustlifeSieges: _dustlife.Bound);
            if (_composer.Bound && !_composerSaid) { _composerSaid = true; log("linked to PZA's Composer: supply stories proposed"); }
        }
        if (settings.WastelandNews && fresh != null)
        {
            _twr.Forward(fresh, _names, FactionName);
            if (_twr.Bound && !_twrSaid) { _twrSaid = true; log("linked to The Wasteland Remembers: supply news forwarded"); }
        }
    }

    void Start(World world)
    {
        EconomyApi.Attach(null, null);
        Budget = WarOrchestrationLink.Find(WarOrchestrationLink.SystemsOf(world));
        if (Budget != null) log("linked to War Orchestration: live caravans share its limit of real squads near you");
        try
        {
            _replan = false;
            _planRoads = null;
            _readCache = new PlaceReader.ReadCache();
            _catalog = ItemCatalog.FromDatabase(data.Db);
            _fauna = PlaceReader.FaunaFactions(data);
            _profiles = FactionProfileResolver.For(data);
            var (specs, names) = PlaceReader.Read(data, _catalog, _readCache, _profiles);
            _names = names;
            _siteNodeIds = new string[data.Sites.Count];
            for (int i = 0; i < data.Sites.Count; i++)
            {
                string inst = data.Sites[i].InstanceId;
                _siteNodeIds[i] = string.IsNullOrWhiteSpace(inst) ? "" : $"town:{inst}";
            }

            _world = new SupplyWorld(PlaceBuilder.BuildNodes(specs, null, Reach))
            {
                RngSeed = world.Seed == 0 ? 0x505A_4153_5550_4C59UL : world.Seed ^ 0x505A_4153_0000_0002UL,
                IsHostile = (a, b) =>
                {
                    int fa = data.FactionIndex(a), fb = data.FactionIndex(b);
                    return fa >= 0 && fb >= 0 && data.Relations.IsHostile(fa, fb);
                },
            };
            var noGo = new NoGoZones(data, _world);
            _world.IsNoGo = (faction, place) => settings.NoGoZones && noGo.Contains(faction, place);
            log(settings.NoGoZones ? "caravans keep out of the lands their own faction's traders avoid" : "caravans go anywhere they are not at war (no-go zones off)");
            _world.Roads = RoadBuilder.Build(data, _world);
            log($"food regions: {PlaceBuilder.LastFedTowns} places fed by {PlaceBuilder.LastSources} suppliers; {PlaceBuilder.LastCutOff} near one but with no road from it feed themselves");
            log($"{_world.Nodes.Count(n => n.Asleep)} places without work are asleep: they keep their stores, eat nothing and trade nothing");
            log(settings.TownPrices
                ? $"caravans follow town prices: {_world.Nodes.Count(n => n.Culture.PriceList.Count > 0)} of {_world.Nodes.Count} places have their own"
                : "caravans follow shortages only (town prices off)");

            bool loaded = SupplySave.TryLoad(_world, _pendingSave, _captureOverflow, log);
            SupplySave.TryLoadRefugees(_refugees, loaded ? RefugeeStore.Pending : null, log);  // a reseeded world starts with nobody away
            RefugeeStore.Pending = null;
            RefugeeStore.Started = true;
            if (_refugees.Flights.Count > 0) log($"refugees: {_refugees.Reapply(_world)} people back with their hosts after the load");
            SupplySave.TryLoadProsperity(Towns, loaded ? ProsperityStore.Pending : null, log);
            ProsperityStore.Pending = null;
            ProsperityStore.Started = true;
            _pendingSave = null;
            _captureOverflow = false;

            _watch.PrimeSites(data);
            _townRuins = EngineTownRuins.Bind(world, data);
            _ruinHost = _townRuins == null ? null : new EngineRuinHost(_townRuins, _siteNodeIds, log);
            log(_ruinHost == null ? "repairs: this Meitou has no calls to stand a town building up again (0.39 or newer has)"
                : $"repairs: {_world.Nodes.Sum(n => _ruinHost.CountRuinedBuildings(n.Id))} broken building(s) in {_world.Nodes.Count(n => _ruinHost.CountRuinedBuildings(n.Id) > 0)} place(s)");
            _rebuilder.Reset();
            _impacts.Reset();
            StartFamine(world, loaded);
            _hungry?.ReleaseAll();
            _hungry = new EngineHungryTownsfolk(world, _siteNodeIds);
            _hungryOn = false;
            _purseHost = new EnginePurseScaler(world, _siteNodeIds);
            _purseScaler.Reset();
            _shelves.Reset();
            var shelfCat = _catalog;
            _shelfHost = shelfCat == null ? null : new EngineFoodShelves(world, _siteNodeIds, id => shelfCat.Classify(id), _playerPos);
            StartTreasure(world, loaded);
            StartTips(loaded);
            _fiefdomTowns = new FiefdomTowns();
            if (_fiefdomTowns.Bind())
                log(settings.FiefdomTowns
                    ? "linked to Fiefdom: your towns are counted by their stock boxes and their people" : "Fiefdom towns are estimated (the setting is off)");
            var sites = new EngineTownSites(world);
            _playerBaseHost = new EnginePlayerBases(world, () => CountFiefdom(world, sites));
            _playerBaseSync.Reset();
            _playerBaseSync.Sync(_world, _playerBaseHost, _names, log);
            _composer.Reset();
            if (settings.ComposerBeats && _composer.Probe() && !_composerSaid)
            {
                _composerSaid = true;
                log("linked to PZA's Composer: supply beats proposed (independent of TWR)");
            }
            if (settings.WastelandNews && _twr.Probe() && !_twrSaid)
            {
                _twrSaid = true;
                log("linked to The Wasteland Remembers: supply news forwarded");
            }
            if (_banking.Probe())
            {
                if (!_bankingSaid) { _bankingSaid = true; log("linked to Cats and Banking: reading bank account summary for the Ledger"); }
                EconomyApi.PublishBank(_banking.ReadSummary(world));
            }
            EconomyApi.Attach(_world, _names, _catalog, _rebuilder, _townFed, () => settings.Enabled && admin?.Off != true && !_failed, Towns, FactionName,
                node => CaravanWord(world, node));
            if (!_fiefdom.Bound && _fiefdom.Bind((w, _, place, item, units, price) => ReferenceEquals(w, world) ? FiefdomSale(place, item, units, price) : price))
                log("linked to Fiefdom: what its caravan traders sell is priced by the town's stores and goes into them");
            _lastLiveMapTick = world.Tick;
            PublishMapSnapshot();
            if (population != null)
            {
                var siteByNode = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int i = 0; i < _siteNodeIds.Length; i++)
                    if (_siteNodeIds[i].Length > 0) siteByNode.TryAdd(_siteNodeIds[i], i);
                var templates = EngineCaravanSquads.ScanTemplates(data);
                if (templates.CaravanCount > 0 || templates.SmugglerCount > 0 || templates.GuardCount > 0)
                    log($"custom caravan templates: {templates.CaravanCount} caravan, {templates.SmugglerCount} smuggler, {templates.GuardCount} guard ({CaravanTemplates.CaravanTag} FCS tag)");
                _caravanSquads = new CaravanSquads(templates: templates) { Treasure = Treasure, Budget = Budget };
                _caravanHost = new EngineCaravanSquads(world, data, population, siteByNode);
                _caravanSquads.Cfg.DefaultTemplate = CaravanTemplate();
                log(_caravanSquads.Cfg.DefaultTemplate == CaravanRecord.Own
                    ? "caravans on the road belong to the faction of the town they left" : "caravans on the road are Traders Guild (vanilla squad)");
            }
            _lastNewsSeq = _world.Events.Count > 0 ? _world.Events[^1].Seq : 0;
            double now = double.IsFinite(world.GameHours) ? world.GameHours : 0;
            _lastHour = Math.Floor(now);
            _summaryDay = (int)(now / 24.0);

            log(Strings.WorldStarted(_world.Nodes.Count, _world.Roads.Edges.Count, _catalog.Cultures.Count, _catalog.Items.Count, loaded));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log(Strings.StartFailed(e.Message));
            _world = null;
            _failed = true;
            EconomyApi.Attach(null, null);
        }
    }

    public void Hash(ref StateHasher hasher)
    {
        if (_world == null) return;
        hasher.Add(_world.StateHash());
        hasher.Add(BitConverter.DoubleToInt64Bits(_lastHour));
        hasher.Add(_refugees.StateHash());
        hasher.Add(Towns.StateHash());
        hasher.Add(Famine.StateHash());
        hasher.Add(TreasureStore.Runs.StateHash());
    }

    /// <summary>Layer 3 price filter: one lookup, pure read, zero allocations, never throws or returns negative.</summary>
    public long Price(World world, in TradeDeal deal, long price)
    {
        if (!settings.Enabled || admin?.Off == true || !settings.DynamicPrices || _world == null || _catalog == null || price <= 0) return price;
        string? nodeId = ResolveTradeNode(world, deal.ShopSquad, deal.Customer);
        return nodeId == null ? price : SupplyTrade.ApplyPrice(_world, _catalog, nodeId, deal.Record, price);
    }

    /// <summary>Layer 3 trade observer (Meitou >= 0.23.0): feeds player window buys/sells back into town stock; ignores buy-backs and NPC shopping.</summary>
    public void Traded(World world, in TradeSale sale)
    {
        if (!settings.Enabled || admin?.Off == true || !settings.DynamicPrices || _world == null || _catalog == null || sale.Buyback || sale.Units <= 0) return;
        if (sale.Kind is not (TradeSaleKind.WindowBuy or TradeSaleKind.WindowSell)) return;
        bool playerSells = sale.Kind == TradeSaleKind.WindowSell;
        var shopParty = playerSells ? sale.Buyer : sale.Seller;
        var customerParty = playerSells ? sale.Seller : sale.Buyer;
        if (PlayerFactions.IsHuman(world, shopParty.Faction)) return;
        string? nodeId = ResolveTradeNode(world, shopParty.Squad, customerParty.Character);
        if (nodeId == null) return;
        SupplyTrade.ApplyTrade(_world, _catalog, nodeId, sale.Record, sale.Units, playerSells, sale.Buyback);
        if (sale.Price > 0)
            _world.RecordPlayerTradeMoney(nodeId, playerSells ? -sale.Price : sale.Price);
        AskTraders(world, nodeId, customerParty.Faction);
    }

    /// <summary>0.13.5: the caravan squad that takes its town's faction, or the vanilla one (the setting is off, or the record is not there).</summary>
    string CaravanTemplate() => settings.TownCaravans && data.Db.Find(CaravanRecord.Own) is not null ? CaravanRecord.Own : CaravanRecord.Vanilla;

    /// <summary>0.13.4: one stack a Fiefdom caravan trader sells in a town (Fiefdom's sale handler). <paramref name="place"/> is the town's instance
    /// id, or its record id when it has none.</summary>
    long FiefdomSale(string place, string itemRecord, int units, long price)
    {
        if (!settings.Enabled || admin?.Off == true || !settings.FiefdomLink || !settings.DynamicPrices || _world == null || _catalog == null) return price;
        return _fiefdom.Sell(_world, _catalog, $"town:{place}", itemRecord, units, price);
    }

    string? ResolveTradeNode(World world, int shopSquad, CharacterId customer)
    {
        var sq = shopSquad >= 0 ? world.Squads.Find(shopSquad) : null;
        bool shopIsHuman = sq != null && PlayerFactions.IsHuman(world, sq.Faction);
        int fallbackSite = !shopIsHuman && (sq == null || sq.Town < 0) && world.Characters.TryResolveNext(customer, out int slot)
            ? data.TownAt(world.Characters.Next[slot].Position) : -1;
        return ResolveTradeNodeId(sq?.Town, shopIsHuman, fallbackSite, _siteNodeIds);
    }

    /// <summary>
    /// Resolves a trade's Supply Lines town node: human-faction shop squads (e.g. Fiefdom City Property merchants with Town == -1)
    /// return null instead of falling back to the host NPC city at the customer's position.
    /// </summary>
    internal static string? ResolveTradeNodeId(int? shopTown, bool shopIsHuman, int fallbackSite, string[] siteNodeIds)
    {
        if (shopIsHuman) return null;
        if (shopTown is >= 0 and var town && town < siteNodeIds.Length && siteNodeIds[town].Length > 0)
            return siteNodeIds[town];
        if (fallbackSite >= 0 && fallbackSite < siteNodeIds.Length && siteNodeIds[fallbackSite].Length > 0)
            return siteNodeIds[fallbackSite];
        return null;
    }

    public void Write(Stream stream)
    {
        if (_world == null) return;
        SupplySave.Write(_world, stream);
    }

    public void Read(Stream stream)
    {
        _pendingSave = SupplySave.Capture(stream);
        _captureOverflow = _pendingSave == null;
    }
}
