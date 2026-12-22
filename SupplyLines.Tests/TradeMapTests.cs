// PZA's Supply Lines 0.11.0: World Map trade routes & caravan snapshot tests. Author: PZA. Licence: GPLv3 or later.
using Xunit;

namespace PZA.SupplyLines.Tests;

public class TradeMapTests
{
    [Fact]
    public void Capture_maps_edges_and_live_dispatched_caravans()
    {
        var open = new Culture("open", new HashSet<Good>());
        var uc = new Profile("United Cities", "United Cities");
        var swamp = new Profile("Swampers", "Swampers");

        var farm = new Node("town:farm", PlaceKind.Resource, uc, open) { X = 0, Z = 0, Residents = 10 };
        farm.Make[(int)Good.Grain] = 40.0;
        farm.Stock[(int)Good.Grain] = 300.0;

        var town = new Node("town:heft", PlaceKind.Base, uc, open) { X = 5000, Z = 0, Residents = 120, Soldiers = 40 };
        town.Stock[(int)Good.Grain] = 0.0;

        var shark = new Node("town:shark", PlaceKind.Base, swamp, open) { X = 9000, Z = 2000, Residents = 25 };

        var w = new SupplyWorld([farm, town, shark]);
        var roads = new RoadGraph();
        roads.Add("town:farm", "town:heft", 5000, baseHazard: 0.05);
        roads.Add("town:heft", "town:shark", 4500, baseHazard: 0.40);
        w.Roads = roads;

        for (int i = 0; i < 48 && w.Caravans.Count == 0; i++) w.Step(1.0);

        var names = new Dictionary<string, string>
        {
            ["town:farm"] = "UC Farm",
            ["town:heft"] = "Heft",
            ["town:shark"] = "Shark",
        };
        var snap = TradeMapSnapshot.Capture(w, names);

        Assert.Equal(2, snap.Edges.Length);
        Assert.True(snap.Edges[0].SameFaction);
        Assert.False(snap.Edges[1].SameFaction);
        Assert.Equal(TradeRouteKind.Dangerous, TradeMapSnapshot.Classify(snap.Edges[1]));

        Assert.NotEmpty(snap.Caravans);
        Assert.True(snap.Edges[0].ActiveCaravans >= 1);
        Assert.Equal(TradeRouteKind.Active, TradeMapSnapshot.Classify(snap.Edges[0]));

        var c = snap.Caravans[0];
        Assert.InRange(c.X, 0f, 5000f);
        Assert.Equal("UC Farm", c.FromName);
        Assert.Equal("Heft", c.ToName);
        string tip = TradeMapSnapshot.CaravanTooltip(c);
        Assert.Contains("Route\tUC Farm -> Heft", tip);
        Assert.Contains("Cargo\t", tip);
    }

    [Fact]
    public void Classify_distinguishes_all_five_route_kinds_and_formats_tooltips()
    {
        var road = new TradeRouteEdge(0, 0, 10, 10, Risk: 0.05f, ActiveCaravans: 0, HasSmuggler: false, SameFaction: true);
        var danger = road with { Risk = 0.30f };
        var active = road with { ActiveCaravans = 1 };
        var activeDanger = danger with { ActiveCaravans = 2 };
        var smuggler = activeDanger with { HasSmuggler = true };

        Assert.Equal(TradeRouteKind.Road, TradeMapSnapshot.Classify(road));
        Assert.Equal(TradeRouteKind.Dangerous, TradeMapSnapshot.Classify(danger));
        Assert.Equal(TradeRouteKind.Active, TradeMapSnapshot.Classify(active));
        Assert.Equal(TradeRouteKind.ActiveDangerous, TradeMapSnapshot.Classify(activeDanger));
        Assert.Equal(TradeRouteKind.Smuggler, TradeMapSnapshot.Classify(smuggler));

        var pin = new TradeCaravanPin(7, 100, 200, "Shark", "Heft", "contraband", 12, Smuggler: true, External: false);
        Assert.Equal("Type\tSmuggler (off-screen)\nRoute\tShark -> Heft\nCargo\t12 contraband", TradeMapSnapshot.CaravanTooltip(pin));

        var liveSmuggler = pin with { External = true };
        Assert.Equal("Type\tSmuggler (live squad)\nRoute\tShark -> Heft\nCargo\t12 contraband", TradeMapSnapshot.CaravanTooltip(liveSmuggler));

        var live = new TradeCaravanPin(8, 100, 200, "Farm", "Heft", "food.grain", 24, Smuggler: false, External: true);
        Assert.Equal("Type\tCaravan (live squad)\nRoute\tFarm -> Heft\nCargo\t24 grain", TradeMapSnapshot.CaravanTooltip(live));

        var off = live with { External = false };
        Assert.Equal("Type\tTrade caravan (off-screen)\nRoute\tFarm -> Heft\nCargo\t24 grain", TradeMapSnapshot.CaravanTooltip(off));
    }

    [Fact]
    public void Capture_uses_live_squad_position_for_external_caravans()
    {
        var open = new Culture("open", new HashSet<Good>());
        var uc = new Profile("United Cities", "United Cities");
        var a = new Node("town:a", PlaceKind.Resource, uc, open) { X = 0, Z = 0, Residents = 10 };
        a.Make[(int)Good.Grain] = 40; a.Stock[(int)Good.Grain] = 300;
        var b = new Node("town:b", PlaceKind.Base, uc, open) { X = 5000, Z = 0, Residents = 120, Soldiers = 40 };
        b.Stock[(int)Good.Grain] = 0;

        var w = new SupplyWorld([a, b]);
        var roads = new RoadGraph();
        roads.Add("town:a", "town:b", 5000, baseHazard: 0.05);
        w.Roads = roads;
        for (int i = 0; i < 48 && w.Caravans.Count == 0; i++) w.Step(1.0);
        Assert.NotEmpty(w.Caravans);

        var c = w.Caravans[0];
        c.External = true;
        var snap = TradeMapSnapshot.Capture(w, null, id => id == c.Id ? (1234.5, -678.25) : null);
        Assert.Equal(1234.5f, snap.Caravans[0].X, 2);
        Assert.Equal(-678.25f, snap.Caravans[0].Z, 2);
    }

    [Fact]
    public void Wire_codec_round_trips_edges_caravans_and_rejects_bad_headers()
    {
        var snap = new TradeMapSnapshot(
            42.5,
            [
                new TradeRouteEdge(10f, -20f, 300f, 400f, 0.12f, 2, HasSmuggler: false, SameFaction: true),
                new TradeRouteEdge(-500f, 600f, 700f, -800f, 0.45f, 1, HasSmuggler: true, SameFaction: false),
            ],
            [
                new TradeCaravanPin(99, 155f, 190f, "Heft", "Sho-Battai", "food.grain", 32, Smuggler: false, External: true),
                new TradeCaravanPin(100, 100f, -100f, "Shark", "Heng", "contraband", 14, Smuggler: true, External: false),
            ]);

        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            snap.Write(w);

        ms.Position = 0;
        TradeMapSnapshot back;
        using (var r = new BinaryReader(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            back = TradeMapSnapshot.Read(r);

        Assert.Equal(42.5, back.Hours);
        Assert.Equal(2, back.Edges.Length);
        Assert.Equal(snap.Edges[0], back.Edges[0]);
        Assert.Equal(snap.Edges[1], back.Edges[1]);
        Assert.Equal(2, back.Caravans.Length);
        Assert.Equal(snap.Caravans[0], back.Caravans[0]);
        Assert.Equal(snap.Caravans[1], back.Caravans[1]);

        using var bad = new MemoryStream([99, 0, 0, 0, 0, 0, 0, 0, 0]);
        using var br = new BinaryReader(bad);
        Assert.Throws<InvalidDataException>(() => TradeMapSnapshot.Read(br));
    }

    [Fact]
    public void CaravanTemplates_parses_fcs_tags_and_picks_deterministically()
    {
        Assert.Equal(Meitou.Game.CaravanTemplateKind.None, Meitou.Game.CaravanTemplates.ParseTag("Ordinary Caravan"));
        Assert.Equal(Meitou.Game.CaravanTemplateKind.Caravan, Meitou.Game.CaravanTemplates.ParseTag("<SupplyLines> Swamper Caravan"));
        Assert.Equal(Meitou.Game.CaravanTemplateKind.Smuggler, Meitou.Game.CaravanTemplates.ParseTag("Hashish Runner <supplylines:smuggler>"));

        var t = Meitou.Game.CaravanTemplates.Build(
        [
            ("swamp_caravan_b", "<SupplyLines> Swamper Caravan B", "swampers"),
            ("swamp_caravan_a", "<SupplyLines> Swamper Caravan A", "swampers"),
            ("swamp_smuggler", "<SupplyLines:Smuggler> Hashish Runner", "swampers"),
            ("hn_caravan", "<SupplyLines> Holy Caravan", "holy"),
            ("ignored", "Plain Patrol", "holy"),
        ]);

        Assert.Equal(3, t.CaravanCount);
        Assert.Equal(1, t.SmugglerCount);

        Assert.Equal("swamp_caravan_a", t.Pick("swampers", smuggler: false, caravanId: 0, fallback: "default"));
        Assert.Equal("swamp_caravan_b", t.Pick("swampers", smuggler: false, caravanId: 1, fallback: "default"));
        Assert.Equal("swamp_smuggler", t.Pick("swampers", smuggler: true, caravanId: 0, fallback: "default"));
        Assert.Equal("hn_caravan", t.Pick("holy", smuggler: true, caravanId: 0, fallback: "default"));
        Assert.Equal("default", t.Pick("uc", smuggler: false, caravanId: 0, fallback: "default"));
    }
}
