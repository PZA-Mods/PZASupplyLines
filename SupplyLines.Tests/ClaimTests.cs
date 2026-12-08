// PZA's Supply Lines: the claims of design section 9 that Layer 1 owns, each checked by brute force. Author: PZA. Licence: GPLv3 or later.
using PZA.SupplyLines.Testing;

namespace PZA.SupplyLines.Tests;

public class ClaimTests
{
    static readonly PriceCurve[] Curves = [new SupplyConfig().Ordinary, new SupplyConfig().Contraband];

    /// <summary>C1 bounds and C2 the ledger: 200 seeds x 90 days, hourly, with sieges, takings, trades and raised men between steps.</summary>
    [Fact]
    public void C1_C2_stock_stays_in_bounds_and_the_ledger_balances()
    {
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var w = RandomWorld.Make(seed, 30);
            var r = new Rand(seed + 1000);
            for (int h = 0; h < 24 * 90; h++)
            {
                RandomWorld.Shake(r, w);
                w.Step(1);
                foreach (var n in w.Nodes)
                    foreach (var g in Goods.All)
                    {
                        Assert.True(n.Hunger >= 0 && n.RecoveryHours >= 0, $"seed {seed} hour {h} {n.Id}: hunger {n.Hunger}, repairs {n.RecoveryHours}");
                        double s = n.Stock[(int)g];
                        Assert.True(double.IsFinite(s) && s >= 0, $"seed {seed} hour {h} {n.Id} {Goods.Key(g)} = {s}");
                        Assert.True(s <= w.Cap(n, g) + 1e-9, $"seed {seed} hour {h} {n.Id} {Goods.Key(g)} {s} over cap {w.Cap(n, g)}");
                    }
                if (h % 24 == 23)
                    foreach (var g in Goods.All)
                        Assert.True(w.LedgerError(g) <= SupplyWorld.LedgerTolerance, $"seed {seed} day {h / 24} ledger {Goods.Key(g)} off by {w.LedgerError(g)}");
            }
        }
    }

    /// <summary>C1 under 0x and 10x production.</summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(10.0)]
    public void C1_holds_under_extreme_production(double factor)
    {
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var w = RandomWorld.Make(seed, 30);
            foreach (var n in w.Nodes) { for (int g = 0; g < Goods.Count; g++) n.Make[g] *= factor; n.Smithy *= factor; }
            for (int h = 0; h < 24 * 90; h++) w.Step(1);
            foreach (var n in w.Nodes)
                foreach (var g in Goods.All)
                    Assert.InRange(n.Stock[(int)g], 0, w.Cap(n, g) + 1e-9);
            foreach (var g in Goods.All) Assert.True(w.LedgerError(g) <= SupplyWorld.LedgerTolerance);
        }
    }

    /// <summary>C3: with nothing made, every place that eats runs out within its stock / its need days (civilians alone, no Dustlife).</summary>
    [Fact]
    public void C3_with_production_off_every_place_runs_out_of_food_in_time()
    {
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var w = RandomWorld.Make(seed, 60, new SupplyConfig { FoodFloorDays = 0 });   // 0.9.1's floor off: the raw stock model
            double days = 0;
            foreach (var n in w.Nodes)
            {
                Array.Clear(n.Make);
                if (w.FoodNeed(n) > 0) days = Math.Max(days, w.AllowedFood(n) / w.FoodNeed(n));
            }
            for (int h = 0; h < 24 * (Math.Ceiling(days) + 1); h++) w.Step(1);
            foreach (var n in w.Nodes)
                if (w.FoodNeed(n) > 0) Assert.True(w.AllowedFood(n) == 0, $"seed {seed} {n.Id} still has {w.AllowedFood(n)} after {days:F0} days");
        }
    }

    /// <summary>C12 (0.9.1, the subsistence floor): nobody starves. With nothing made at all, and the player buying, Dustlife raising men,
    /// sieges, takings and raids between steps, every inhabited place ends every step with at least its floor of food (FoodFloorDays x its
    /// own need), and the ledger still balances (the floor is booked as made).</summary>
    [Fact]
    public void C12_no_inhabited_place_ever_runs_out_of_food()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var w = RandomWorld.Make(seed, 40);
            foreach (var n in w.Nodes) Array.Clear(n.Make);                                   // the worst case: nothing grows anywhere
            w.Seed();
            var r = new Rand(seed * 7919);
            for (int h = 0; h < 24 * 90; h++)
            {
                RandomWorld.Shake(r, w);
                if (r.Chance(0.05)) w.ApplyRaidShock(r.Pick(w.Nodes).Id, null, 0.5);
                w.Step(1);
                foreach (var n in w.Nodes)
                {
                    double floor = w.FoodFloor(n);
                    if (floor > 0) Assert.True(w.AllowedFood(n) >= floor - 1e-9, $"seed {seed} hour {h} {n.Id}: food {w.AllowedFood(n)} under the floor {floor}");
                }
                if (h % 24 == 23) foreach (var g in Goods.All) Assert.True(w.LedgerError(g) <= SupplyWorld.LedgerTolerance, $"seed {seed} day {h / 24} ledger {Goods.Key(g)} off by {w.LedgerError(g)}");
            }
            Assert.True(w.FloorTopUps > 0, $"seed {seed}: the floor never fired (a rule that never fires is a failed test)");
            // 0.10: foraging is short rations: what the floor handed out shows partly as hunger
            Assert.True(w.Nodes.Sum(n => n.Hunger) >= (1 - w.Cfg.ForageFed) * w.FloorFood - 1e-6, $"seed {seed}: hunger {w.Nodes.Sum(n => n.Hunger)} under half the foraged {w.FloorFood}");
        }
    }

    /// <summary>C12: raids and Dustlife's raising take food only from above the floor; whatever they leave, the floor is there.</summary>
    [Fact]
    public void C12_raids_and_raising_never_dig_into_the_floor()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var w = RandomWorld.Make(seed, 40);
            w.Seed();
            var r = new Rand(seed * 104729);
            int refused = 0;
            foreach (var n in w.Nodes)
            {
                double floor = w.FoodFloor(n);
                if (!(floor > 0)) continue;
                for (int k = 0; k < 6; k++) w.ApplyRaidShock(n.Id, null, 0.9);
                Assert.True(w.AllowedFood(n) >= floor - 1e-9, $"seed {seed} {n.Id}: raids left {w.AllowedFood(n)} under the floor {floor}");
                double above = w.AllowedFood(n) - floor;
                if (!w.TryConsume(n.Id, "food", above + 1 + r.Int(0, 50))) refused++;
                Assert.True(w.AllowedFood(n) >= floor - 1e-9, $"seed {seed} {n.Id}: raising men dug into the floor");
            }
            Assert.True(refused > 0, $"seed {seed}: raising never met the floor");
        }
    }

    /// <summary>C5: no iron, no arms. Each step's arms made are at most the factor times the iron used, and with no iron coming in, arms
    /// stop once the iron is gone.</summary>
    [Fact]
    public void C5_no_iron_no_arms()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var w = RandomWorld.Make(seed, 30);
            for (int h = 0; h < 24 * 60; h++)
            {
                if (h == 24 * 10) foreach (var n in w.Nodes) n.Make[(int)Good.Iron] = 0;   // the mines are stripped on day 10
                double arms = w.Made[(int)Good.Arms], iron = w.Used[(int)Good.Iron], ironLeft = w.Total(Good.Iron);
                w.Step(1);
                double madeArms = w.Made[(int)Good.Arms] - arms, usedIron = w.Used[(int)Good.Iron] - iron;
                Assert.True(madeArms <= 2 * usedIron + 1e-9, $"seed {seed} hour {h}: {madeArms} arms from {usedIron} iron");
                if (h > 24 * 10 && ironLeft == 0) Assert.Equal(0, madeArms);
            }
        }
    }

    /// <summary>C6 (diet): for every set of banned lines (all 32) and every stock pattern, eating never touches a banned line.</summary>
    [Fact]
    public void C6_no_place_eats_a_line_its_culture_bans()
    {
        for (int mask = 0; mask < 32; mask++)
        {
            var bans = Goods.Food.Where(l => (mask & (1 << (int)l)) != 0).ToHashSet();
            for (int pattern = 0; pattern < 243; pattern++)                       // 0, 5 or 40 of each line: 3^5 patterns
            {
                var n = new Node("town:0", PlaceKind.Base, RandomWorld.Profiles[0], new Culture("c", bans)) { Residents = 100, Soldiers = 50 };
                var w = new SupplyWorld([n]);
                int p = pattern;
                foreach (var l in Goods.Food) { n.Stock[(int)l] = new[] { 0.0, 5, 40 }[p % 3]; p /= 3; }
                var before = n.Stock[..5];
                for (int h = 0; h < 48; h++) w.Step(1);
                foreach (var l in bans) Assert.Equal(before[(int)l], n.Stock[(int)l]);
            }
        }
    }

    /// <summary>The eating rule, exhaustively on small stocks: it takes min(need, allowed stock), from each allowed line in proportion.</summary>
    [Fact]
    public void Eating_takes_the_need_in_proportion()
    {
        var culture = new Culture("c", new HashSet<Good> { Good.Rice });
        for (int pattern = 0; pattern < 3125; pattern++)
            foreach (double residents in new[] { 0.0, 20, 100, 400 })
            {
                var n = new Node("town:0", PlaceKind.Base, RandomWorld.Profiles[4], culture) { Residents = (int)residents };
                var w = new SupplyWorld([n], new SupplyConfig { FoodFloorDays = 0 });   // the eating rule itself, without 0.9.1's top-up
                int p = pattern;
                foreach (var l in Goods.Food) { n.Stock[(int)l] = p % 5; p /= 5; }
                double s0 = w.AllowedFood(n), need = w.FoodNeed(n) * (6.0 / 24);
                var before = n.Stock[..5];
                w.Step(6);
                double taken = s0 - w.AllowedFood(n);
                Assert.True(Math.Abs(taken - Math.Min(need, s0)) <= 1e-12, $"pattern {pattern}: took {taken}, need {need}, had {s0}");
                if (s0 > need && need > 0)
                    foreach (var l in Goods.Food.Where(culture.Eats))
                        Assert.True(Math.Abs((before[(int)l] - n.Stock[(int)l]) - need * before[(int)l] / s0) <= 1e-12);
            }
    }

    /// <summary>C7: bounds, M(1) = 1 exactly, never rising with stock, on a grid of 10,000 ratios and the nasty values, for both curves.</summary>
    [Fact]
    public void C7_the_price_curve_is_bounded_exact_at_normal_and_never_rises()
    {
        foreach (var c in Curves)
        {
            Assert.Equal(1.0, c.M(1));
            Assert.Equal(c.Max, c.M(0));
            Assert.Equal(c.Min, c.M(double.PositiveInfinity));
            Assert.Equal(c.Max, c.M(double.NaN));
            double last = double.PositiveInfinity;
            for (int i = 0; i <= 10_000; i++)
            {
                double m = c.M(i / 1000.0);
                Assert.InRange(m, c.Min, c.Max);
                Assert.True(m <= last, $"M rose at r = {i / 1000.0}");
                last = m;
            }
            foreach (double r in new[] { double.Epsilon, 1 - 1e-16, 1 + 1e-16, 1e300, double.MaxValue, -1, double.NegativeInfinity })
                Assert.InRange(c.M(r), c.Min, c.Max);
        }
    }

    /// <summary>C8: day one is vanilla. A seeded world gives exactly 1 for every place and good, on 500 random worlds.</summary>
    [Fact]
    public void C8_a_new_world_prices_everything_at_vanilla()
    {
        for (ulong seed = 1; seed <= 500; seed++)
        {
            var w = RandomWorld.Make(seed, 30);
            foreach (var n in w.Nodes)
                foreach (var g in Goods.All)
                    Assert.True(w.PriceMultiplier(n, g) == 1.0, $"seed {seed} {n.Id} {Goods.Key(g)}: {w.PriceMultiplier(n, g)}");
        }
    }

    /// <summary>C10: the same seed gives the same state, and saving and loading on days 3, 11 and 22 changes nothing.</summary>
    [Fact]
    public void C10_deterministic_and_save_safe()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var a = RandomWorld.Make(seed, 30);
            var b = RandomWorld.Make(seed, 30);
            Rand ra = new(seed + 7), rb = new(seed + 7);
            for (int h = 0; h < 24 * 30; h++)
            {
                RandomWorld.Shake(ra, a); a.Step(1);
                RandomWorld.Shake(rb, b); b.Step(1);
                if (h == 24 * 3 || h == 24 * 11 || h == 24 * 22)
                {
                    using var ms = new MemoryStream();
                    b.Write(ms);
                    var fresh = RandomWorld.Make(seed, 30);                // the game rebuilds the places at load ...
                    for (int i = 0; i < b.Nodes.Count; i++) CopyGameState(b.Nodes[i], fresh.Nodes[i]);
                    ms.Position = 0;
                    fresh.Read(ms);                                         // ... and the save gives back the stock
                    b = fresh;
                }
                Assert.Equal(a.StateHash(), b.StateHash());
            }
        }
    }

    static void CopyGameState(Node from, Node to)
    {
        to.Kind = from.Kind; to.Holder = from.Holder; to.Culture = from.Culture; to.Residents = from.Residents; to.Soldiers = from.Soldiers;
        to.Besieged = from.Besieged; to.Smithy = from.Smithy;
        Array.Copy(from.Make, to.Make, Goods.Count);
    }

    [Fact]
    public void A_damaged_section_is_refused_and_changes_nothing()
    {
        var w = RandomWorld.Make(3, 10);
        for (int h = 0; h < 100; h++) w.Step(1);
        using var ms = new MemoryStream();
        w.Write(ms);
        byte[] good = ms.ToArray();
        var target = RandomWorld.Make(4, 10);
        ulong before = target.StateHash();
        foreach (int cut in new[] { 0, 3, 11, good.Length / 2, good.Length - 1 })
        {
            Assert.Throws<InvalidDataException>(() => target.Read(new MemoryStream(good[..cut])));
            Assert.Equal(before, target.StateHash());
        }
    }
}
