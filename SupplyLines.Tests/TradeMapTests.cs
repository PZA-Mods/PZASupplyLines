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
        Assert.Equal("Type\tSmuggler\nRoute\tShark -> Heft\nCargo\t12 contraband", TradeMapSnapshot.CaravanTooltip(pin));

        var live = new TradeCaravanPin(8, 100, 200, "Farm", "Heft", "food.grain", 24, Smuggler: false, External: true);
        Assert.Equal("Type\tCaravan (live squad)\nRoute\tFarm -> Heft\nCargo\t24 grain", TradeMapSnapshot.CaravanTooltip(live));
    }
}
