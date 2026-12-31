// Regression tests for Skeleton-only (non-eating) towns and isolated hostile strongholds in Supply Lines.
// Author: PZA. Licence: GPLv3 or later.
using PZA.SupplyLines;
using PZA.SupplyLines.Meitou.Game;
using Xunit;

namespace PZA.SupplyLines.Tests;

public sealed class NonEatingAndLairFamineTests
{
    static readonly Culture NonEatingCulture = new("skeleton+noneat", new HashSet<Good>(Goods.Food));
    static readonly Culture EatingCulture = new("default", new HashSet<Good>());

    [Fact]
    public void NonEatingTown_NeverConsumesFoodOrEmitsFamine_ButStillMakesArmsAndIron()
    {
        var skel = new Profile("skin_bandits", "skin_bandits");
        var bdc = new Node("town:skinhouse", PlaceKind.Base, skel, NonEatingCulture)
        {
            Residents = 15,
            Soldiers = 15,
            Smithy = 1.0,
        };
        bdc.Make[(int)Good.Iron] = 2.0;
        var w = new SupplyWorld([bdc]);
        w.Seed();
        foreach (var g in Goods.Food) bdc.Stock[(int)g] = 0;

        Assert.Equal(0, w.EatsPerDay(bdc));
        Assert.Equal(0, w.Shortage(bdc, "food"));
        Assert.Equal(-1, w.FoodDays(bdc));

        w.Step(72); // 3 days with 0 food
        Assert.DoesNotContain(w.Events, e => e.Key == "famine");
        Assert.True(bdc.Stock[(int)Good.Arms] > 0 || bdc.Stock[(int)Good.Iron] > 0);
        Assert.DoesNotContain("Skinhouse HQ", DailyReadout.Format(w, new Dictionary<string, string> { ["town:skinhouse"] = "Skinhouse HQ" }, 3, 1.0));
    }

    [Fact]
    public void IsolatedHostileStronghold_SuppressedUntilCapturedByWorkingFaction()
    {
        var fogmen = new Profile("fogmen", "fogmen");
        var uc = new Profile("uc", "uc");

        var tower = new Node("town:tower_of_fog", PlaceKind.Base, fogmen, EatingCulture)
        {
            Residents = 12,
            Soldiers = 12,
        };
        var heft = new Node("town:heft", PlaceKind.Base, uc, EatingCulture)
        {
            Residents = 30,
            Soldiers = 20,
        };
        heft.Make[(int)Good.Grain] = 10.0;

        var w = new SupplyWorld([tower, heft]);
        w.Seed();
        foreach (var g in Goods.Food) tower.Stock[(int)g] = 0;

        // While held by Fogmen (zero working places across faction): excluded from DailyReadout
        w.Step(24);
        string namesLine = DailyReadout.Format(w, new Dictionary<string, string>
        {
            ["town:tower_of_fog"] = "Tower of Fog",
            ["town:heft"] = "Heft",
        }, 2, 1.0);
        Assert.DoesNotContain("Tower of Fog", namesLine);

        // Captured by UC (a real working faction): wakes up into DailyReadout famine reporting!
        tower.Holder = heft.Holder;
        foreach (var g in Goods.Food) tower.Stock[(int)g] = 0;
        w.Step(24);
        string afterCapture = DailyReadout.Format(w, new Dictionary<string, string>
        {
            ["town:tower_of_fog"] = "Tower of Fog",
            ["town:heft"] = "Heft",
        }, 3, 1.0);
        Assert.Contains("Tower of Fog", afterCapture);
    }
}
