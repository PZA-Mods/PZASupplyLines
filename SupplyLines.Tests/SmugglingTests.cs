// PZA's Supply Lines: Layer 5 smuggling tests (claim C6 smuggler part, claim C2 ledger with busts, real Kenshi cultures).
// Author: PZA. Licence: GPLv3 or later.
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using PZA.SupplyLines.Meitou.Game;

namespace PZA.SupplyLines.Tests;

public class SmugglingTests
{
    static GameInstall? FindKenshi()
    {
        var env = Environment.GetEnvironmentVariable("PZA_KENSHI");
        if (!string.IsNullOrWhiteSpace(env) && GameInstall.IsValid(env)) return GameInstall.Open(env);
        const string steamDefault = @"C:\Program Files (x86)\Steam\steamapps\common\Kenshi";
        if (GameInstall.IsValid(steamDefault)) return GameInstall.Open(steamDefault);
        return GameInstall.Locate();
    }

    /// <summary>Verifies real Kenshi culture contraband legality and markups (swamper/lawless legal; empire/slavers/holy/shek illegal).</summary>
    [Fact]
    public void Real_kenshi_cultures_set_contraband_legality_and_markups()
    {
        var install = FindKenshi();
        Assert.NotNull(install);

        var db = GameDatabase.Load(LoadOrder.BaseGame(install));
        var catalog = ItemCatalog.FromDatabase(db);
        Culture ByName(string name) => catalog.Cultures[db.OfType(FcsRecordType.ItemsCulture).First(r => r.BaseName == name).StringId];

        Assert.False(ByName("swamper").ContrabandIllegal);
        Assert.False(ByName("empire lawless").ContrabandIllegal);
        Assert.False(ByName("ashland").ContrabandIllegal);
        Assert.False(ByName("skeletons").ContrabandIllegal);

        Assert.True(ByName("empire").ContrabandIllegal);
        Assert.Equal(12.0, ByName("empire").ContrabandMarkup, 2);
        Assert.True(ByName("slavers").ContrabandIllegal);
        Assert.Equal(6.0, ByName("slavers").ContrabandMarkup, 2);
        Assert.True(ByName("holy").ContrabandIllegal);
        Assert.Equal(4.0, ByName("holy").ContrabandMarkup, 2);
        Assert.True(ByName("shek").ContrabandIllegal);
        Assert.Equal(3.5, ByName("shek").ContrabandMarkup, 2);
    }

    /// <summary>C6 smuggler part + C2 ledger: smugglers run swamp -> UC, busts occur in UC, zero seizures in swamper/lawless towns.</summary>
    [Fact]
    public void C6_smugglers_run_to_illegal_markets_with_busts_and_never_seize_in_lawless_towns()
    {
        var swampCulture = new Culture("swamper", new HashSet<Good> { Good.Grain, Good.Cactus, Good.Fruit }, contrabandIllegal: false, contrabandMarkup: 1.0);
        var lawlessCulture = new Culture("empire lawless", new HashSet<Good> { Good.Rice, Good.Fruit }, contrabandIllegal: false, contrabandMarkup: 1.0);
        var ucCulture = new Culture("empire", new HashSet<Good> { Good.Rice, Good.Fruit }, contrabandIllegal: true, contrabandMarkup: 12.0);

        var swamp = new Node("town:shark", PlaceKind.Resource, new Profile("Swampers", "Swampers"), swampCulture) { Residents = 20, X = 0, Z = 0 };
        swamp.Make[(int)Good.Contraband] = 4.0;
        swamp.Make[(int)Good.Rice] = 6.0;

        var lawless = new Node("town:hub", PlaceKind.Base, new Profile("Outlaws", "Outlaws"), lawlessCulture) { Residents = 30, Soldiers = 50, X = 4000, Z = 0 };
        var uc = new Node("town:heng", PlaceKind.Base, SupplyLore.ProfileOf(SupplyLore.UnitedCities, false), ucCulture) { Residents = 120, Soldiers = 60, X = 8000, Z = 0 };

        var w = new SupplyWorld([swamp, lawless, uc]) { RngSeed = 12345UL };
        var roads = new RoadGraph();
        roads.Add("town:shark", "town:hub", 4000, baseHazard: 0);
        roads.Add("town:hub", "town:heng", 4000, baseHazard: 0);
        w.Roads = roads;

        // Drain UC contraband to create immediate smuggler demand
        uc.Stock[(int)Good.Contraband] = 0;
        w.Lost[(int)Good.Contraband] += w.Target(uc, Good.Contraband);

        int smugglerDispatched = 0, busts = 0, arrivals = 0;
        long lastSeq = 0;
        double minUcPrice = double.MaxValue, maxUcPrice = 0;

        for (int h = 0; h < 24 * 60; h++)
        {
            w.Step(1);
            foreach (var c in w.Caravans)
            {
                if (c.Smuggler)
                {
                    smugglerDispatched++;
                    Assert.Equal(Good.Contraband, c.Good);
                }
                else
                {
                    Assert.NotEqual(Good.Contraband, c.Good);
                }
            }
            foreach (var e in w.Events)
            {
                if (e.Seq <= lastSeq) continue;
                lastSeq = e.Seq;
                if (e.Key == "contraband_seized")
                {
                    busts++;
                    // Claim C6: NEVER seized in swamper or lawless towns!
                    Assert.True(w.Find(e.Node)!.Culture.ContrabandIllegal, $"Contraband seized in legal/lawless town {e.Node}");
                }
                else if (e.Key == "caravan_arrived" && e.GoodKey == "contraband")
                {
                    arrivals++;
                }
            }

            double m = w.PriceMultiplier(uc, Good.Contraband);
            minUcPrice = Math.Min(minUcPrice, m);
            maxUcPrice = Math.Max(maxUcPrice, m);
            foreach (var g in Goods.All)
                Assert.True(w.LedgerError(g) <= SupplyWorld.LedgerTolerance);
        }

        Assert.True(smugglerDispatched > 0, "Expected smugglers to dispatch from swamp to UC");
        Assert.True(busts > 0, "Expected at least one gate bust in garrisoned UC city over 60 days");
        Assert.True(arrivals > 0, "Expected at least one smuggler delivery to slip through");
        Assert.InRange(minUcPrice, w.Cfg.Contraband.Min, w.Cfg.Contraband.Max);
        Assert.InRange(maxUcPrice, w.Cfg.Contraband.Min, w.Cfg.Contraband.Max);
        Assert.True(maxUcPrice > minUcPrice, "Expected contraband price swings between busts and deliveries");
    }
}
