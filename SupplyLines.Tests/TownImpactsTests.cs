// PZA's Supply Lines 0.10.1: TWR's town impacts (thefts, townsfolk downed / killed), ruin progress, and the ledger's News and Rebuilding
// tabs. Author: PZA. Licence: GPLv3 or later.
using PZA.SupplyLines.Meitou.Game;
using PZA.SupplyLines.Meitou.Ui;
using Xunit;

namespace PZA.SupplyLines.Tests;

/// <summary>A stand-in for TWR's WastelandApi v7: rows as dictionaries, newer than the seq passed, oldest first.</summary>
public static class FakeTwr7
{
    public static int Version = 7;
    public static readonly List<Dictionary<string, object>> Rows = [];
    public static long TownImpactsLatest => Rows.Count == 0 ? 0 : Rows.Max(r => (long)r["Seq"]);
    public static IReadOnlyList<IReadOnlyDictionary<string, object>> TownImpacts(long sinceSeq) =>
        Rows.Where(r => (long)r["Seq"] > sinceSeq).ToList();
}

public static class FakeTwr6
{
    public static int Version = 6;
    public static IReadOnlyList<IReadOnlyDictionary<string, object>> TownImpacts(long sinceSeq) => [];
}

[Collection("FakeTwr")]
public class TownImpactsTests
{
    static readonly Profile Holy = new("The Holy Nation", "HN");
    static readonly Culture Plain = new("plain", new HashSet<Good>());

    static (SupplyWorld W, Node N) Town()
    {
        var n = new Node("town:7", PlaceKind.Base, Holy, Plain) { Residents = 100, Soldiers = 0 };
        n.Make[(int)Good.Grain] = 10;
        n.Make[(int)Good.Materials] = 2;
        var w = new SupplyWorld([n], new SupplyConfig { FoodFloorDays = 2 });
        w.Seed();
        return (w, n);
    }

    [Fact]
    public void A_theft_takes_the_good_even_below_the_floor_and_says_so()
    {
        var (w, n) = Town();
        double before = n.Stock[(int)Good.Grain];
        Assert.True(before > 0);
        double took = w.ApplyTheft(n.Id, Good.Grain, before + 100);   // more than is there: takes all of it, floor included
        Assert.Equal(before, took, 9);
        Assert.Equal(0, n.Stock[(int)Good.Grain], 9);
        Assert.Contains(w.Events, e => e.Key == "goods_stolen" && e.Node == n.Id);
        Assert.Equal(0, w.ApplyTheft(n.Id, Good.Labour, 5));          // labour is never stolen this way
        Assert.Equal(0, w.ApplyTheft("town:none", Good.Grain, 5));
        foreach (var g in Goods.All) Assert.True(w.LedgerError(g) <= SupplyWorld.LedgerTolerance);
    }

    [Fact]
    public void Downed_and_killed_townsfolk_cost_the_town_their_share_of_its_making()
    {
        var (w, n) = Town();
        double grain0 = n.Stock[(int)Good.Grain];
        Assert.True(grain0 > 5 && n.Stock[(int)Good.Materials] > 1);
        // 10 of 100 people downed for a day: 10% of a day's making: 1 grain, 0.2 materials
        double lost = w.ApplyWorkLost(n.Id, 10, 1, killed: false);
        Assert.Equal(1.2, lost, 9);
        Assert.Equal(grain0 - 1, n.Stock[(int)Good.Grain], 9);
        Assert.Contains(w.Events, e => e.Key == "townsfolk_downed");
        // killed for 3 days
        Assert.Equal(3 * 1.2, w.ApplyWorkLost(n.Id, 10, 3, killed: true), 9);
        Assert.Contains(w.Events, e => e.Key == "townsfolk_killed");
        Assert.Equal(0, w.ApplyWorkLost(n.Id, 0, 1, false));
        foreach (var g in Goods.All) Assert.True(w.LedgerError(g) <= SupplyWorld.LedgerTolerance);
    }

    [Fact]
    public void The_link_reads_TWR_rows_once_each_and_applies_them()
    {
        FakeTwr7.Rows.Clear();
        FakeTwr7.Rows.Add(new() { ["Seq"] = 1L, ["Kind"] = "goods_taken", ["Node"] = "town:7", ["Item"] = "bread", ["Units"] = 20 });
        FakeTwr7.Rows.Add(new() { ["Seq"] = 2L, ["Kind"] = "goods_taken", ["Node"] = "town:7", ["Item"] = "katana", ["Units"] = 2 });
        FakeTwr7.Rows.Add(new() { ["Seq"] = 3L, ["Kind"] = "townsfolk_killed", ["Node"] = "town:7", ["Item"] = "", ["Units"] = 5 });
        FakeTwr7.Rows.Add(new() { ["Seq"] = 4L, ["Kind"] = "goods_taken", ["Node"] = "town:7", ["Item"] = "rock", ["Units"] = 1 });
        var link = new TownImpactsLink(() => typeof(FakeTwr7));
        var (w, n) = Town();
        double grain0 = n.Stock[(int)Good.Grain];
        w.AddStock(n.Id, "arms", 10);
        double arms0 = n.Stock[(int)Good.Arms];
        Good? Classify(string id) => id switch { "bread" => Good.Grain, "katana" => Good.Arms, _ => null };

        var rows = link.Read();
        Assert.True(link.Bound);
        Assert.Equal(4, rows.Count);
        foreach (var r in rows) link.Apply(w, Classify, r);
        Assert.Equal(grain0 - 20 * TownImpactsLink.FoodPerItem - 5 * 0.1 * 3, n.Stock[(int)Good.Grain], 9);   // 20 meals stolen, 5 of 100 dead 3 days
        Assert.Equal(arms0 - 2, n.Stock[(int)Good.Arms], 9);
        foreach (var g in Goods.All) Assert.True(w.LedgerError(g) <= SupplyWorld.LedgerTolerance);
        Assert.Equal(2, link.Thefts);
        Assert.Equal(5, link.Killed);
        Assert.Equal(1, link.Unknown);                                    // an item Supply Lines doesn't count
        Assert.Empty(link.Read());                                        // nothing new: each row once
        FakeTwr7.Rows.Add(new() { ["Seq"] = 5L, ["Kind"] = "townsfolk_downed", ["Node"] = "town:7", ["Item"] = "", ["Units"] = 1 });
        Assert.Single(link.Read());
        link.Reset();                                                     // a loaded world: TWR's old rows are gone, start from its latest
        Assert.Empty(link.Read());
        Assert.Equal(5, link.LastSeq);
        FakeTwr7.Rows.Add(new() { ["Seq"] = 6L, ["Kind"] = "townsfolk_downed", ["Node"] = "town:7", ["Item"] = "", ["Units"] = 1 });
        Assert.Single(link.Read());
    }

    [Fact]
    public void An_older_TWR_is_left_alone()
    {
        var link = new TownImpactsLink(() => typeof(FakeTwr6));
        Assert.Empty(link.Read());
        Assert.False(link.Bound);
        var none = new TownImpactsLink(() => null);
        Assert.Empty(none.Read());
    }

    sealed class Host : IRuinHost
    {
        public readonly Dictionary<string, int> Ruins = new(StringComparer.Ordinal);
        public int CountRuinedBuildings(string nodeId) => Ruins.GetValueOrDefault(nodeId);
        public bool RepairNextBuilding(string nodeId, string holderFaction)
        {
            if (Ruins.GetValueOrDefault(nodeId) <= 0) return false;
            Ruins[nodeId]--;
            return true;
        }
    }

    [Fact]
    public void Ruin_progress_counts_what_is_left_and_what_was_repaired()
    {
        var ruin = new Node("town:r", PlaceKind.Territory, Holy, Plain) { Soldiers = 4 };
        var waiting = new Node("town:w", PlaceKind.Territory, Holy, Plain) { Soldiers = 2 };
        var w = new SupplyWorld([ruin, waiting]);
        var host = new Host();
        host.Ruins[ruin.Id] = 2;
        host.Ruins[waiting.Id] = 3;
        w.AddStock(ruin.Id, "materials", 30);
        var rb = new RuinRebuilder { MaterialsPerBuilding = 12, CooldownHours = 24 };

        rb.Step(w, host);
        Assert.Equal(new RuinProgress(1, 1, w.Hours, false), rb.Progress[ruin.Id]);
        Assert.Equal(3, rb.Progress[waiting.Id].RuinedLeft);              // surveyed though it has no materials
        Assert.Equal(0, rb.Progress[waiting.Id].Repaired);

        w.Step(24);
        w.AddStock(ruin.Id, "materials", 12);
        rb.Step(w, host);
        Assert.True(rb.Progress[ruin.Id].Rebuilt);
        Assert.Equal(0, rb.Progress[ruin.Id].RuinedLeft);
        Assert.Equal(2, rb.Progress[ruin.Id].Repaired);

        var lines = SupplyLedgerWindow.RuinLines(
        [
            new Dictionary<string, object> { ["Name"] = "Waiting Ruin", ["RuinedLeft"] = 3, ["Repaired"] = 0, ["Materials"] = 5.0, ["MaterialsPerBuilding"] = 12.0, ["NextRepairHours"] = 0.0, ["Rebuilt"] = false },
            new Dictionary<string, object> { ["Name"] = "Busy Ruin", ["RuinedLeft"] = 1, ["Repaired"] = 4, ["Materials"] = 20.0, ["MaterialsPerBuilding"] = 12.0, ["NextRepairHours"] = 5.5, ["Rebuilt"] = false },
            new Dictionary<string, object> { ["Name"] = "Old Camp", ["RuinedLeft"] = 0, ["Repaired"] = 6, ["Materials"] = 0.0, ["MaterialsPerBuilding"] = 12.0, ["NextRepairHours"] = 0.0, ["Rebuilt"] = true },
        ]);
        Assert.Equal("Busy Ruin: 1 ruined building(s) left, 4 repaired; next repair in 6 h", lines[0]);
        Assert.Equal("Waiting Ruin: 3 ruined building(s) left, 0 repaired; waiting for building materials (5 of 12)", lines[1]);
        Assert.Equal("--- Repaired ---", lines[2]);
        Assert.Equal("Old Camp: rebuilt into a working settlement (6 building(s) repaired)", lines[3]);
        rb.Reset();
        Assert.Empty(rb.Progress);
    }

    [Fact]
    public void News_shows_the_newest_first_with_the_day_and_place()
    {
        var news = Enumerable.Range(0, 60).Select(i => (IReadOnlyDictionary<string, object>)new Dictionary<string, object>
        {
            ["Key"] = i == 59 ? "goods_stolen" : "famine", ["Node"] = "town:7", ["Good"] = "food.grain", ["Amount"] = 1.0, ["Hours"] = 24.0 * i,
        }).ToList();
        var lines = SupplyLedgerWindow.NewsLines(news, new Dictionary<string, string> { ["town:7"] = "Stack" });
        Assert.Equal(SupplyLedgerWindow.NewsShown, lines.Count);
        Assert.StartsWith("Day 60: Goods went missing from Stack's stores", lines[0]);
        Assert.StartsWith("Day 59: Stack is running dangerously short of food", lines[1]);
        Assert.Equal(["Nothing has happened yet."], SupplyLedgerWindow.NewsLines([], new Dictionary<string, string>()));
    }
}
