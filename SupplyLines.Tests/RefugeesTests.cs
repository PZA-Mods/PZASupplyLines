// PZA's Supply Lines 0.10.4: refugees leave hungry towns for fed ones of their faction and come home. Author: PZA. Licence: GPLv3 or later.
using Xunit;

namespace PZA.SupplyLines.Tests;

public class RefugeesTests
{
    static readonly Profile Holy = new("The Holy Nation", "HN");
    static readonly Profile Shek = new("Shek Kingdom", "SK");
    static readonly Culture Plain = new("plain", new HashSet<Good>());

    static (SupplyWorld W, Node Home, Node Near, Node Far, Node Other) World()
    {
        var home = new Node("town:home", PlaceKind.Base, Holy, Plain) { Residents = 40, X = 0, Z = 0 };
        var near = new Node("town:near", PlaceKind.Base, Holy, Plain) { Residents = 40, X = 5000, Z = 0 };
        var far = new Node("town:far", PlaceKind.Base, Holy, Plain) { Residents = 40, X = 20000, Z = 0 };
        var other = new Node("town:shek", PlaceKind.Base, Shek, Plain) { Residents = 40, X = 1000, Z = 0 };
        foreach (var n in new[] { home, near, far, other }) n.Make[(int)Good.Grain] = 20;
        var w = new SupplyWorld([home, near, far, other]);
        w.Seed();
        return (w, home, near, far, other);
    }

    static int Total(SupplyWorld w) { int s = 0; foreach (var n in w.Nodes) s += n.Residents; return s; }

    [Fact]
    public void Group_size_is_a_quarter_clamped_and_leaves_people_at_home()
    {
        var r = new Refugees();
        Assert.Equal(0, r.GroupSize(0));
        Assert.Equal(0, r.GroupSize(3));       // 2 would leave 1 < MinStay
        Assert.Equal(2, r.GroupSize(4));
        Assert.Equal(10, r.GroupSize(40));
        Assert.Equal(12, r.GroupSize(400));
        for (int n = 0; n < 500; n++)
        {
            int g = r.GroupSize(n);
            Assert.True(g == 0 || (g >= r.MinGroup && g <= r.MaxGroup && n - g >= r.MinStay), $"{n} -> {g}");
        }
    }

    [Fact]
    public void A_hungry_town_sends_people_to_the_nearest_fed_town_of_its_faction_after_three_days_and_they_come_home()
    {
        var (w, home, near, far, other) = World();
        var fed = new Dictionary<string, double> { [home.Id] = 0.2, [near.Id] = 1, [far.Id] = 1, [other.Id] = 1 };
        var r = new Refugees();
        int total = Total(w);
        for (int h = 0; h < 71; h++) { w.Step(1); r.Step(w, id => fed[id], 1); }
        Assert.Empty(r.Flights);                                          // not yet three days
        w.Step(1); r.Step(w, id => fed[id], 1);
        var f = Assert.Single(r.Flights);
        Assert.Equal(near.Id, f.To);                                      // the nearest of its own faction, not the Shek town next door
        Assert.Equal(10, f.People);
        Assert.Equal(30, home.Residents);
        Assert.Equal(50, near.Residents);
        Assert.Equal(total, Total(w));                                    // R1
        Assert.Contains(w.Events, e => e.Key == "refugees_left" && e.Node == home.Id && e.OtherNode == near.Id);

        for (int h = 0; h < 200; h++) { w.Step(1); r.Step(w, id => fed[id], 1); }
        Assert.Single(r.Flights);                                         // still hungry at home: nobody goes back, nobody else leaves
        Assert.Equal(30, home.Residents);

        fed[home.Id] = 1;
        for (int h = 0; h < 47; h++) { w.Step(1); r.Step(w, id => fed[id], 1); }
        Assert.Single(r.Flights);                                         // fed under two days
        w.Step(1); r.Step(w, id => fed[id], 1);
        Assert.Empty(r.Flights);
        Assert.Equal(40, home.Residents);
        Assert.Equal(40, near.Residents);
        Assert.Equal(total, Total(w));
        Assert.Contains(w.Events, e => e.Key == "refugees_returned" && e.Node == home.Id);
    }

    [Fact]
    public void No_fed_town_of_the_faction_means_nobody_leaves_and_a_short_dip_resets()
    {
        var (w, home, near, far, other) = World();
        var fed = new Dictionary<string, double> { [home.Id] = 0.2, [near.Id] = 0.5, [far.Id] = 0.2, [other.Id] = 1 };
        var r = new Refugees();
        for (int h = 0; h < 200; h++) { w.Step(1); r.Step(w, id => fed[id], 1); }
        Assert.Empty(r.Flights);
        Assert.True(r.NoHost > 0);

        fed[near.Id] = 1;
        fed[far.Id] = 0.5;                                                // only home is hungry now
        fed[home.Id] = 0.2;
        var r2 = new Refugees();
        for (int h = 0; h < 60; h++) { w.Step(1); r2.Step(w, id => fed[id], 1); }
        fed[home.Id] = 0.5;                                               // one fed hour resets the count
        w.Step(1); r2.Step(w, id => fed[id], 1);
        fed[home.Id] = 0.2;
        for (int h = 0; h < 60; h++) { w.Step(1); r2.Step(w, id => fed[id], 1); }
        Assert.Empty(r2.Flights);
    }

    [Fact]
    public void Save_and_reapply_after_a_load_moves_the_same_people_again()
    {
        var (w, home, near, far, other) = World();
        var fed = new Dictionary<string, double> { [home.Id] = 0.1, [near.Id] = 1, [far.Id] = 1, [other.Id] = 1 };
        var r = new Refugees();
        for (int h = 0; h < 80; h++) { w.Step(1); r.Step(w, id => fed[id], 1); }
        Assert.Single(r.Flights);
        var ms = new MemoryStream();
        r.Write(ms);

        var (w2, home2, near2, _, _) = World();                           // a load: residents rebuilt from the game
        var r2 = new Refugees();
        ms.Position = 0;
        r2.Read(ms);
        Assert.Equal(10, r2.Reapply(w2));
        Assert.Equal(30, home2.Residents);
        Assert.Equal(50, near2.Residents);

        Assert.Throws<InvalidDataException>(() => new Refugees().Read(new MemoryStream([1, 2, 3])));
        var cut = ms.ToArray()[..^3];
        var r3 = new Refugees();
        Assert.Throws<InvalidDataException>(() => r3.Read(new MemoryStream(cut)));
        Assert.Empty(r3.Flights);
    }

    [Fact]
    public void Sending_all_home_restores_every_count()
    {
        var (w, home, near, far, other) = World();
        var fed = new Dictionary<string, double> { [home.Id] = 0.1, [near.Id] = 1, [far.Id] = 1, [other.Id] = 0.1 };
        var r = new Refugees();
        int total = Total(w);
        for (int h = 0; h < 80; h++) { w.Step(1); r.Step(w, id => fed[id], 1); }
        Assert.NotEmpty(r.Flights);
        r.SendAllHome(w);
        Assert.Empty(r.Flights);
        foreach (var n in w.Nodes) Assert.Equal(40, n.Residents);
        Assert.Equal(total, Total(w));
    }

    [Fact]
    public void Brute_force_residents_are_conserved_and_never_negative()
    {
        var rng = new Random(12345);
        for (int run = 0; run < 200; run++)
        {
            var nodes = new List<Node>();
            for (int i = 0; i < 8; i++)
            {
                var n = new Node($"town:{i}", PlaceKind.Base, i % 2 == 0 ? Holy : Shek, Plain)
                    { Residents = rng.Next(0, 60), X = rng.Next(-20000, 20000), Z = rng.Next(-20000, 20000) };
                n.Make[(int)Good.Grain] = rng.Next(0, 10);
                nodes.Add(n);
            }
            var w = new SupplyWorld(nodes);
            w.Seed();
            var fed = nodes.ToDictionary(n => n.Id, _ => rng.NextDouble());
            var r = new Refugees();
            int total = Total(w);
            for (int h = 0; h < 24 * 40; h++)
            {
                if (h % 24 == 0) foreach (var n in nodes) fed[n.Id] = rng.NextDouble();
                w.Step(1);
                r.Step(w, id => fed[id], 1);
                Assert.Equal(total, Total(w));
                foreach (var n in nodes) Assert.True(n.Residents >= 0);
                foreach (var f in r.Flights) Assert.NotEqual(f.From, f.To);
            }
            r.SendAllHome(w);
            Assert.Equal(total, Total(w));
        }
    }

    [Fact]
    public void The_refugees_section_loads_and_a_missing_or_damaged_one_means_nobody_away()
    {
        var (w, home, near, far, other) = World();
        var fed = new Dictionary<string, double> { [home.Id] = 0.1, [near.Id] = 1, [far.Id] = 1, [other.Id] = 1 };
        var r = new Refugees();
        for (int h = 0; h < 80; h++) { w.Step(1); r.Step(w, id => fed[id], 1); }
        var ms = new MemoryStream();
        r.Write(ms);
        var said = new List<string>();

        var r2 = new Refugees();
        Assert.True(PZA.SupplyLines.Meitou.Game.SupplySave.TryLoadRefugees(r2, ms.ToArray(), said.Add));
        Assert.Single(r2.Flights);

        var r3 = new Refugees();                                          // a save from before 0.10.4
        Assert.False(PZA.SupplyLines.Meitou.Game.SupplySave.TryLoadRefugees(r3, null, said.Add));
        Assert.Empty(r3.Flights);
        Assert.Empty(said);

        var r4 = new Refugees();
        Assert.False(PZA.SupplyLines.Meitou.Game.SupplySave.TryLoadRefugees(r4, ms.ToArray()[..^2], said.Add));
        Assert.Empty(r4.Flights);
        Assert.Single(said);

        var store = new PZA.SupplyLines.Meitou.Game.RefugeeStore { Pending = ms.ToArray() };   // saved again before the world started
        var sys = new PZA.SupplyLines.Meitou.Game.RefugeeSaveSystem(store);
        var again = new MemoryStream();
        sys.Write(again);
        Assert.Equal(ms.ToArray(), again.ToArray());
    }
}
