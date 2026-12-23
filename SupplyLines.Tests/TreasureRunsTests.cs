// PZA's Supply Lines: the rich caravan and its stolen route (0.13.0). Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using PZA.SupplyLines.Meitou.Game;

namespace PZA.SupplyLines.Tests;

public sealed class TreasureRunsTests
{
    static SupplyWorld World(double hazard = 0)
    {
        var hn = SupplyLore.ProfileOf(SupplyLore.HolyNation, false);
        Node Town(string id, double x) => new(id, PlaceKind.Base, hn, ItemCatalog.DefaultCulture) { Residents = 80, Soldiers = 20, X = x };
        var w = new SupplyWorld([Town("town:a", 0), Town("town:b", 60000), Town("town:near", 9000)]);
        var roads = new RoadGraph();
        roads.Add("town:a", "town:b", 60000, baseHazard: hazard);
        roads.Add("town:a", "town:near", 9000, baseHazard: hazard);
        w.Roads = roads;
        foreach (var n in w.Nodes) w.AddStock(n.Id, "iron", 1000);
        return w;
    }

    static void Balanced(SupplyWorld w)
    {
        foreach (var g in Goods.All) Assert.True(w.LedgerError(g) <= SupplyWorld.LedgerTolerance, $"{g}");
        Assert.True(w.MoneyLedgerError() <= 1e-6, "money");
    }

    static void Run(SupplyWorld w, TreasureRuns t, int hours, Func<bool>? until = null)
    {
        for (int h = 0; h < hours && until?.Invoke() != true; h++) { w.Step(1); t.Step(w); Balanced(w); }
    }

    static TradeMapSnapshot Map(SupplyWorld w, TreasureRuns t) => TradeMapSnapshot.Capture(w, null, null, t.LoadingPin(w, null));

    [Fact]
    public void A_run_loads_then_travels_a_long_road_and_delivers_its_cats()
    {
        var w = World();
        var t = new TreasureRuns();
        Run(w, t, 80, () => t.State == TreasureState.Loading);
        Assert.Equal(TreasureState.Loading, t.State);
        Assert.True(t.OnSale);
        Assert.NotEqual(9000, Math.Abs(w.Find(t.From)!.X - w.Find(t.To)!.X));                  // never the short road

        double money = w.TotalTreasury();
        Run(w, t, 80, () => t.State == TreasureState.OnRoad);
        Assert.InRange(t.Purse, t.MinPurse, t.MaxPurse);
        Assert.NotNull(w.FindCaravan(t.CaravanId));
        Assert.True(double.IsFinite(money));

        Run(w, t, 40, () => t.State == TreasureState.None);
        Assert.Equal(1, t.Arrived);
        Assert.Equal(TreasureEnd.Arrived, Assert.Single(t.TakeEnded()).End);
        Assert.Empty(t.TakeEnded());
        Assert.True(t.NextHour >= w.Hours + t.RestHours - 1);
    }

    [Fact]
    public void It_is_on_no_map_until_the_route_is_known()
    {
        var w = World();
        var t = new TreasureRuns();
        Assert.False(t.Reveal(w));                                                              // nothing to reveal
        Assert.True(t.TryPlan(w));
        Assert.False(t.TryPlan(w));                                                             // one at a time
        Assert.DoesNotContain(Map(w, t).Caravans, p => p.Treasure);
        Assert.True(t.Reveal(w));
        Assert.False(t.OnSale);
        Assert.False(t.Reveal(w));
        var pin = Assert.Single(Map(w, t).Caravans, p => p.Treasure);
        Assert.Equal(72, pin.LeavesIn, 0.01);
        Assert.Contains("leaves in 72 hours", TradeMapSnapshot.CaravanTooltip(pin));

        Run(w, t, 80, () => t.State == TreasureState.OnRoad);
        Assert.Equal(t.CaravanId, Assert.Single(Map(w, t).Caravans, p => p.Treasure).Id);
    }

    [Fact]
    public void A_hidden_caravan_shows_neither_its_pin_nor_an_active_road()
    {
        var w = World();
        var t = new TreasureRuns { LoadHours = 0 };
        Assert.True(t.TryPlan(w));
        t.Step(w);
        Assert.Equal(TreasureState.OnRoad, t.State);
        Assert.Empty(Map(w, t).Caravans);
        Assert.All(Map(w, t).Edges, e => Assert.Equal(0, e.ActiveCaravans));
        t.Reveal(w);
        Assert.Single(Map(w, t).Caravans);
    }

    [Fact]
    public void Robbed_it_is_gone_for_both_towns()
    {
        var w = World();
        var t = new TreasureRuns { LoadHours = 0 };
        t.TryPlan(w);
        t.Step(w);
        double held = w.TotalTreasury();
        Assert.True(w.LoseExternal(t.CaravanId));
        Assert.Equal(TreasureState.None, t.State);
        Assert.Equal(1, t.Lost);
        Assert.Equal(held, w.TotalTreasury(), 6);
        Balanced(w);
    }

    [Fact]
    public void A_besieged_town_calls_it_off_and_keeps_its_cats()
    {
        var w = World();
        var t = new TreasureRuns { LoadHours = 5 };
        t.TryPlan(w);
        w.SetBesieged(t.From, true);
        Run(w, t, 8, () => t.State == TreasureState.None);
        Assert.Equal(1, t.CalledOff);
        Assert.Equal(0, t.Departed);
    }

    [Fact]
    public void Switched_off_starts_no_new_run()
    {
        var w = World();
        var t = new TreasureRuns();
        for (int h = 0; h < 300; h++) { w.Step(1); t.Step(w, mayStart: false); }
        Assert.Equal(0, t.Planned);
    }

    [Fact]
    public void Save_and_load_keep_the_run_and_its_caravan()
    {
        var w = World();
        var t = new TreasureRuns { LoadHours = 0 };
        t.TryPlan(w); t.Step(w); t.Reveal(w);
        using var ws = new MemoryStream(); w.Write(ws);
        using var ts = new MemoryStream(); t.Write(ts);

        var w2 = World(); ws.Position = 0; w2.Read(ws);
        var t2 = new TreasureRuns(); ts.Position = 0; t2.Read(ts); t2.Reapply(w2);
        Assert.Equal(TreasureState.OnRoad, t2.State);
        Assert.True(t2.Known);
        Assert.True(w2.FindCaravan(t2.CaravanId)!.Treasure);
        Run(w2, t2, 40, () => t2.State == TreasureState.None);
        Assert.Equal(1, t2.Arrived);

        ts.Position = 0;                                                                        // a world that lost the caravan ends the run
        var t3 = new TreasureRuns(); t3.Read(ts); t3.Reapply(World());
        Assert.Equal(TreasureState.None, t3.State);
        Assert.Throws<InvalidDataException>(() => t3.Read(new MemoryStream(ts.ToArray()[..20])));
    }

    [Fact]
    public void The_map_snapshot_carries_a_known_run_over_the_wire()
    {
        var w = World();
        var t = new TreasureRuns();
        t.TryPlan(w); t.Reveal(w);
        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, true)) Map(w, t).Write(bw);
        ms.Position = 0;
        var back = TradeMapSnapshot.Read(new BinaryReader(ms));
        Assert.Equal(72, Assert.Single(back.Caravans).LeavesIn, 0.01);
        Assert.Equal(ms.Length, ms.Position);
    }

    sealed class Host : ICaravanHost
    {
        public int Next = 1;
        public readonly Dictionary<int, (string Tag, string Template, Vector2 Pos, int Size)> Squads = [];
        public readonly List<(int Id, Vector2 Goal)> Sent = [];
        public bool CanGiveBack => true;
        public int Spawn(string f, string template, string home, Vector2 at, Vector2 goal, string tag) { Squads[Next] = (tag, template, at, 6); return Next++; }
        public void Send(int id, Vector2 goal) => Sent.Add((id, goal));
        public (bool Dead, int Size, Vector2 Pos)? Look(int id) => Squads.TryGetValue(id, out var s) ? (s.Size == 0, s.Size, s.Pos) : null;
        public IEnumerable<(int PlatoonId, string Tag)> Tagged() => Squads.Select(k => (k.Key, k.Value.Tag));
        public bool GiveBack(int id) => Squads.Remove(id);
        public bool InSight;
        public readonly List<(int Id, Vector2 Goal)> Marched = [];
        public readonly List<int> Released = [], Stood = [], Escorted = [], Defended = [];
        public readonly HashSet<int> InFight = [];
        public bool Fighting(int id) => InFight.Contains(id);
        public void StandDown(int id) => Stood.Add(id);
        public void Defend(int guard, int van) => Defended.Add(guard);
        public bool Loaded(int id) => InSight;
        public void March(int id, Vector2 goal) => Marched.Add((id, goal));
        public void Release(int id) => Released.Add(id);
    }

    [Fact]
    public void Near_the_player_it_becomes_a_squad_with_two_guard_squads_that_leave_with_it()
    {
        var w = World();
        var t = new TreasureRuns { LoadHours = 0 };
        t.TryPlan(w); t.Step(w);
        var c = w.FindCaravan(t.CaravanId)!;
        var (x, z) = w.CaravanPosition(c);
        Vector2[] player = [new((float)x + 4000, (float)z)];
        var host = new Host();
        var squads = new CaravanSquads(new CaravanSquadConfig { MaxSquads = 0 }) { Treasure = t };   // first, over the cap
        t.Packed = true;
        squads.Sync(w, host, player);
        Assert.True(c.External);
        Assert.False(t.Packed);
        Assert.Equal(3, host.Squads.Count);
        Assert.Equal(2, host.Squads.Values.Count(s => s.Template == squads.Cfg.GuardTemplate));

        var strayed = squads.Guards.Keys.First();                                               // a guard who strayed is called back
        host.Squads[strayed] = host.Squads[strayed] with { Pos = new((float)x, (float)z + 5000) };
        host.Sent.Clear();
        squads.Sync(w, host, player);
        Assert.Contains(host.Sent, s => s.Id == strayed && Vector2.Distance(s.Goal, new((float)x, (float)z)) is > 100 and < 300);
        host.Sent.Clear();
        squads.Steer(w, host);                                                           // the same order isn't repeated
        Assert.Empty(host.Sent);

        var after = new CaravanSquads { Treasure = t };                                         // a load finds all three again
        after.Sync(w, host, player);
        Assert.Equal(2, after.Guards.Count);
        Assert.Single(after.ActiveSquads);

        int pid = after.ActiveSquads[c.Id];
        host.Squads[pid] = host.Squads[pid] with { Size = 0 };                                  // robbed: the guards go too
        after.Sync(w, host, player);
        Assert.Equal(1, t.Lost);
        Assert.Empty(after.Guards);
        Assert.Equal(-1, CaravanSquads.CaravanOf(CaravanSquads.GuardPrefix + "7"));
    }

    [Fact]
    public void An_ordinary_live_caravan_is_walked_to_its_town_and_delivers_in_front_of_the_player()
    {
        var w = World();
        var t = new TreasureRuns { LoadHours = 0 };
        t.TryPlan(w); t.Step(w);
        long id = t.CaravanId;
        var c = w.FindCaravan(id)!;
        c.Treasure = false;
        var (x, z) = w.CaravanPosition(c);
        var host = new Host { InSight = true };
        var squads = new CaravanSquads(new CaravanSquadConfig { MaxSquads = 1 });
        squads.Sync(w, host, [new((float)x + 4000, (float)z)]);
        int pid = squads.ActiveSquads[id];
        var town = w.Find(c.To)!;
        Assert.Equal((pid, new Vector2((float)town.X, 0)), Assert.Single(host.Marched));

        host.Squads[pid] = host.Squads[pid] with { Pos = new((float)town.X + 100, 0) };
        double before = town.Stock[(int)c.Good];
        squads.Sync(w, host, [new((float)town.X + 1000, 0)]);
        Assert.Null(w.FindCaravan(id));
        Assert.Equal(Math.Min(before + c.Amount, w.Cap(town, c.Good)), town.Stock[(int)c.Good], 6);
        Assert.Equal(1, squads.ArrivedWithSquad);
        Assert.Equal([pid], host.Released);
        Assert.Contains(pid, host.Squads.Keys);                                                 // nobody vanishes in front of the player

        var after = new CaravanSquads();                                                        // a load knows it is done
        after.Sync(w, host, [new((float)town.X + 1000, 0)]);
        Assert.Contains(pid, after.Done);
        host.InSight = false;
        after.Sync(w, host, [new(0, 0)]);
        Assert.Empty(after.Done);
        Assert.Empty(host.Squads);
        Balanced(w);
    }

    [Fact]
    public void An_attacked_caravan_drops_its_walking_orders_until_the_fight_is_over()
    {
        var w = World();
        var t = new TreasureRuns { LoadHours = 0 };
        t.TryPlan(w); t.Step(w);
        var (x, z) = w.CaravanPosition(w.FindCaravan(t.CaravanId)!);
        var host = new Host { InSight = true };
        var squads = new CaravanSquads { Treasure = t };
        squads.Sync(w, host, [new((float)x + 4000, (float)z)]);
        int van = squads.ActiveSquads[t.CaravanId];
        Assert.Equal(2, squads.Guards.Count);

        host.Marched.Clear();
        host.InFight.Add(van);
        squads.Steer(w, host);
        Assert.Empty(host.Marched);
        Assert.Equal([van], host.Stood);
        Assert.Equal(squads.Guards.Keys.Order(), host.Defended.Order());

        host.InFight.Clear();                                                                   // a short gap is not the end of a fight
        squads.Steer(w, host);
        Assert.Empty(host.Marched);
        for (int i = 0; i < 6; i++) squads.Steer(w, host);
        Assert.NotEmpty(host.Marched);

        host.Marched.Clear();
        host.InFight.Add(squads.Guards.Keys.First());                                           // an attack on a guard counts too
        squads.Steer(w, host);
        Assert.Empty(host.Marched);
    }

    [Fact]
    public void A_faction_can_bring_its_own_guard_squad()
    {
        var t = CaravanTemplates.Build([("g1", "Elite <SupplyLines:Guard>", "f"), ("c1", "Van <SupplyLines>", "f")]);
        Assert.Equal((1, 0, 1), (t.CaravanCount, t.SmugglerCount, t.GuardCount));
        Assert.Equal("g1", t.PickGuard("f", 5, "x"));
        Assert.Equal("x", t.PickGuard("other", 5, "x"));
        Assert.Equal("c1", t.Pick("f", false, 1, "x"));
    }
}
