// PZA's Supply Lines: tests for DustlifeLink, ComposerLink, WastelandLink, and CaravanSquads handover. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using PZA.SupplyLines.Meitou;
using PZA.SupplyLines.Meitou.Game;

namespace PZA.SupplyLines.Tests;

[Collection("EconomyApi")]
public class InteropAndSquadTests
{
    static class FakeDustlifeApi
    {
        public const int Version = 2;
        public static bool Active { get; set; } = true;
        public static long Generation { get; set; } = 1;
        public static List<IReadOnlyDictionary<string, object>> PlaceRows = [];
        public static List<IReadOnlyDictionary<string, object>> NewsRows = [];

        public static IReadOnlyList<IReadOnlyDictionary<string, object>> Places() => PlaceRows;
        public static IReadOnlyList<IReadOnlyDictionary<string, object>> News(long sinceSeq) =>
            NewsRows.Where(r => (long)r["Seq"] > sinceSeq).ToList();
    }

    static class FakeComposerApi
    {
        public const int Version = 1;
        public static bool Active { get; set; } = true;
        public static List<string> Received = [];

        public static IReadOnlyDictionary<string, object> Propose(
            string source, string id, string kind, string arc,
            double intensity, bool urgent, double openAt, double closeAt,
            double durationHours, double closeness, int ties, string reason, double now)
        {
            Received.Add($"{source}:{kind}:{arc}");
            return new Dictionary<string, object> { ["Answer"] = "go" };
        }
    }

    static class FakeWastelandApi
    {
        public const int Version = 4;
        public static List<(string Node, string Kind, string Source)> Received = [];
        public static List<string> Factions = [];

        public static bool ReportAtNode(string node, string kind, string faction, string text, int weight, string source)
        {
            Received.Add((node, kind, source));
            Factions.Add(faction);
            return true;
        }
    }

    sealed class FakeCaravanHost : ICaravanHost
    {
        public bool CanGiveBack { get; set; } = true;
        public int NextId = 100;
        public readonly Dictionary<int, (string Tag, Vector2 Pos, bool Dead, int Size, bool Loaded)> Squads = [];

        public int Spawn(string factionId, string templateId, string homeNodeId, Vector2 at, Vector2 goal, string tag)
        {
            int id = NextId++;
            Squads[id] = (tag, at, false, 6, false);
            return id;
        }

        public void Send(int platoonId, Vector2 goal) { }

        public (bool Dead, int Size, Vector2 Pos)? Look(int platoonId) =>
            Squads.TryGetValue(platoonId, out var s) ? (s.Dead, s.Size, s.Pos) : null;

        public IEnumerable<(int PlatoonId, string Tag)> Tagged() =>
            Squads.Select(kv => (kv.Key, kv.Value.Tag));

        public bool GiveBack(int platoonId) => Squads.Remove(platoonId);
        public bool Loaded(int platoonId) => Squads.TryGetValue(platoonId, out var s) && s.Loaded;
    }

    [Fact]
    public void DustlifeLink_syncs_sieges_and_war_road_risk()
    {
        var hn = SupplyLore.ProfileOf(SupplyLore.HolyNation, false);
        var a = new Node("town:a", PlaceKind.Base, hn, ItemCatalog.DefaultCulture) { Residents = 20 };
        var b = new Node("town:b", PlaceKind.Base, hn, ItemCatalog.DefaultCulture) { Residents = 20 };
        var w = new SupplyWorld([a, b]);
        var roads = new RoadGraph();
        var edge = roads.Add("town:a", "town:b", 6000, baseHazard: 0.02);
        w.Roads = roads;

        FakeDustlifeApi.Active = true;
        FakeDustlifeApi.Generation = 1;
        FakeDustlifeApi.PlaceRows = [new Dictionary<string, object> { ["Node"] = "town:a", ["Besieged"] = true }];
        FakeDustlifeApi.NewsRows = [new Dictionary<string, object> { ["Seq"] = 1L, ["Key"] = "raid", ["Node"] = "town:a" }];

        var link = new DustlifeLink(() => typeof(FakeDustlifeApi));
        link.Sync(w);

        Assert.True(link.Bound);
        Assert.True(a.Besieged);
        Assert.False(b.Besieged);
        Assert.Equal(2, edge.HostileBandsNear);                            // the siege itself, and the raid
        Assert.Equal(1, link.WarEventsRead);
    }

    /// <summary>0.15.3: the rows are Dustlife 0.12.1's own (DustlifeApi.Row, Warfare's keys "march" and "siege_begin"). A siege keeps the roads by
    /// the town dangerous until it ends; before, our key was "siege_began", which Dustlife never sends, and the danger was gone in the same hour.</summary>
    [Fact]
    public void A_real_Dustlife_siege_makes_the_roads_dangerous_until_it_ends()
    {
        static Dictionary<string, object> Row(long seq, string key) => new()
        {
            ["Seq"] = seq, ["Generation"] = 7L, ["Hours"] = 24.0 * seq, ["Key"] = key, ["Text"] = "The Shek laid siege to Stack (The Holy Nation).", ["Importance"] = 2,
            ["Faction"] = SupplyLore.Shek, ["Other"] = SupplyLore.HolyNation, ["Town"] = "a", ["Node"] = "town:a", ["Place"] = "Stack", ["X"] = 0.0, ["Z"] = 0.0,
        };
        static Dictionary<string, object> Place(bool besieged) => new() { ["Town"] = "a", ["Node"] = "town:a", ["Name"] = "Stack", ["Besieged"] = besieged };
        var hn = SupplyLore.ProfileOf(SupplyLore.HolyNation, false);
        Node N(string id) => new(id, PlaceKind.Base, hn, ItemCatalog.DefaultCulture) { Residents = 20 };
        var w = new SupplyWorld([N("town:a"), N("town:b"), N("town:c")]) { Roads = new RoadGraph() };
        var near = w.Roads.Add("town:a", "town:b", 6000, baseHazard: 0.02);
        var far = w.Roads.Add("town:b", "town:c", 6000, baseHazard: 0.02);
        FakeDustlifeApi.Active = true;
        FakeDustlifeApi.Generation = 7;
        FakeDustlifeApi.PlaceRows = [Place(true)];
        FakeDustlifeApi.NewsRows = [Row(1, "siege_begin")];
        var link = new DustlifeLink(() => typeof(FakeDustlifeApi));
        link.Sync(w);
        Assert.Equal((2, 1), (near.HostileBandsNear, link.WarEventsRead));
        for (int h = 0; h < 48; h++) link.Sync(w);
        Assert.True(w.Roads.Risk(near, w.Cfg) >= TradeMapSnapshot.HighRiskThreshold, "the siege is still on");
        Assert.Equal(0, far.HostileBandsNear);

        FakeDustlifeApi.PlaceRows = [Place(false)];
        FakeDustlifeApi.NewsRows = [Row(1, "siege_begin"), Row(2, "siege_end")];
        for (int h = 0; h < 3; h++) link.Sync(w);
        Assert.Equal(0, near.HostileBandsNear);
    }

    [Fact]
    public void News_names_places_and_factions_and_TWR_gets_the_faction_name()
    {
        string? Name(string id) => id == SupplyLore.HolyNation ? "The Holy Nation" : null;
        var names = new Dictionary<string, string> { ["town:a"] = "Stack" };
        SupplyEvent[] events = [new(1, 10, "famine", "town:a", "", SupplyLore.HolyNation, "food.grain", 5), new(2, 10, "famine", "town:a", "", "fauna:beak", "food.grain", 5)];
        FakeWastelandApi.Received.Clear();
        FakeWastelandApi.Factions.Clear();
        new WastelandLink(() => typeof(FakeWastelandApi)).Forward(events, names, Name);
        Assert.Equal(["The Holy Nation", ""], FakeWastelandApi.Factions);

        var a = new Node("town:a", PlaceKind.Base, SupplyLore.ProfileOf(SupplyLore.HolyNation, false), ItemCatalog.DefaultCulture) { Residents = 20 };
        var w = new SupplyWorld([a]);
        w.SetBesieged("town:a", true);
        EconomyApi.Attach(w, names, factionName: Name);
        try
        {
            var row = Assert.Single(EconomyApi.News());
            Assert.Equal(("siege_began", "Stack", "", SupplyLore.HolyNation, "The Holy Nation"),
                ((string)row["Key"], (string)row["Place"], (string)row["OtherPlace"], (string)row["Faction"], (string)row["FactionName"]));
        }
        finally { EconomyApi.Attach(null, null); }
    }

    [Fact]
    public void ComposerLink_and_WastelandLink_forward_events_and_enforce_step_cap()
    {
        var hn = SupplyLore.ProfileOf(SupplyLore.HolyNation, false);
        var a = new Node("town:a", PlaceKind.Base, hn, ItemCatalog.DefaultCulture) { X = 1000, Z = 1000 };
        var w = new SupplyWorld([a]);

        var events = Enumerable.Range(1, 10)
            .Select(i => new SupplyEvent(i, 24.0, "caravan_raided", "town:a", "town:b", SupplyLore.HolyNation, "food.grain", 15))
            .ToList();

        FakeComposerApi.Received.Clear();
        var comp = new ComposerLink(() => typeof(FakeComposerApi));
        comp.Forward(w, events, [new Vector2(1200, 1000)], 24.0);
        Assert.True(comp.Bound);
        Assert.Equal(ComposerLink.MaxPerStep, comp.Proposed);
        Assert.Equal(ComposerLink.MaxPerStep, comp.Go);
        Assert.Equal(4, comp.Capped);

        FakeWastelandApi.Received.Clear();
        var twr = new WastelandLink(() => typeof(FakeWastelandApi));
        int sent = twr.Forward(events, new Dictionary<string, string> { ["town:a"] = "Stack" });
        Assert.True(twr.Bound);
        Assert.Equal(WastelandLink.MaxPerStep, sent);
        Assert.Equal(4, twr.Capped);
        Assert.All(FakeWastelandApi.Received, r => Assert.Equal("town:a", r.Node));
    }

    [Fact]
    public void CaravanSquads_hands_over_in_ring_preserves_ledger_on_loss_and_arrival_and_relinks()
    {
        var hn = SupplyLore.ProfileOf(SupplyLore.HolyNation, false);
        var farm = new Node("town:farm", PlaceKind.Resource, hn, ItemCatalog.DefaultCulture) { Residents = 5, X = 0, Z = 0 };
        farm.Make[(int)Good.Grain] = 20.0;
        var city = new Node("town:city", PlaceKind.Base, hn, ItemCatalog.DefaultCulture) { Residents = 80, X = 12000, Z = 0 };
        var w = new SupplyWorld([farm, city]);
        var roads = new RoadGraph();
        roads.Add("town:farm", "town:city", 12000, baseHazard: 0);
        w.Roads = roads;

        // Step until a caravan is dispatched
        for (int h = 0; h < 24 * 6 && w.Caravans.Count == 0; h++) w.Step(1);
        Assert.NotEmpty(w.Caravans);

        var host = new FakeCaravanHost();
        var squads = new CaravanSquads();
        var (cx, cz) = w.CaravanPosition(w.Caravans[0]);

        // Too close (< 2500) -> not handed over
        squads.Sync(w, host, [new Vector2((float)cx + 500f, (float)cz)]);
        Assert.Equal(0, squads.HandedOver);

        // Inside ring (4000 units away) -> handed over!
        squads.Sync(w, host, [new Vector2((float)cx + 4000f, (float)cz)]);
        Assert.Equal(1, squads.HandedOver);
        Assert.True(w.Caravans[0].External);
        int pid = squads.ActiveSquads[w.Caravans[0].Id];

        // Kill the real squad -> cargo is Lost for good, ledger still balances (claim C2)!
        var cur = host.Squads[pid];
        host.Squads[pid] = cur with { Dead = true, Size = 0 };
        squads.Sync(w, host, [new Vector2((float)cx + 4000f, (float)cz)]);
        Assert.Equal(1, squads.LostWithSquad);
        Assert.Empty(w.Caravans);
        foreach (var g in Goods.All)
            Assert.True(w.LedgerError(g) <= SupplyWorld.LedgerTolerance);
    }
}
