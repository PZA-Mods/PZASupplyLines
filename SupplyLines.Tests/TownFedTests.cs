// PZA's Supply Lines 0.10.2: a town's fed share over the last day and its townsfolk's hunger level. Author: PZA. Licence: GPLv3 or later.
using Xunit;

namespace PZA.SupplyLines.Tests;

public class TownFedTests
{
    static readonly Profile Holy = new("The Holy Nation", "HN");
    static readonly Culture Plain = new("plain", new HashSet<Good>());

    [Fact]
    public void The_level_follows_the_fed_share_and_never_reaches_starvation()
    {
        Assert.Null(TownFed.Level(1.0));
        Assert.Null(TownFed.Level(0.9));                                  // fed enough: the game's own rule
        Assert.Equal(TownFed.LowLevel, TownFed.Level(0.3)!.Value, 5);     // short rations: really hungry (under 1.25), above starved (0.1)
        Assert.Equal(TownFed.LowLevel, TownFed.Level(0.0)!.Value, 5);
        Assert.True(TownFed.Level(0.3) < 1.25f && TownFed.Level(0.3) > 0.1f);
        Assert.Equal(1.95f, TownFed.Level(0.6)!.Value, 3);                 // halfway: hungry, no stat loss yet
        Assert.Null(TownFed.Level(double.NaN));
        float? last = 0;                                                  // the level never falls as the town eats more
        for (double f = 0; f < 0.9; f += 0.01) { var l = TownFed.Level(f); Assert.True(l is null || l >= last); last = l ?? 3; }
    }

    [Fact]
    public void A_starving_town_settles_at_its_fed_share_within_a_couple_of_days_and_recovers()
    {
        var n = new Node("town:1", PlaceKind.Base, Holy, Plain) { Residents = 100 };   // nothing grown, floor off: it runs out
        var w = new SupplyWorld([n], new SupplyConfig { FoodFloorDays = 0 });
        w.Seed();
        var fed = new TownFed();
        Assert.Equal(1, fed.Fed(n.Id));
        for (int h = 0; h < 24 * 30; h++) { w.Step(1); fed.Update(w, 1); }
        Assert.True(fed.Fed(n.Id) < 0.05, $"fed {fed.Fed(n.Id)} after a month with no food");
        Assert.Equal(TownFed.LowLevel, TownFed.Level(fed.Fed(n.Id)));

        n.Make[(int)Good.Grain] = 20;                                     // food again
        for (int h = 0; h < 24 * 4; h++) { w.Step(1); fed.Update(w, 1); }
        Assert.True(fed.Fed(n.Id) > 0.9, $"fed {fed.Fed(n.Id)} four days after the food came back");
        Assert.Null(TownFed.Level(fed.Fed(n.Id)));
        fed.Reset();
        Assert.Equal(1, fed.Fed(n.Id));
    }
}
