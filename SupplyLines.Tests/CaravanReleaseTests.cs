using System.Numerics;
using PZA.SupplyLines.Meitou.Game;

namespace PZA.SupplyLines.Tests;

public sealed class CaravanReleaseTests
{
    sealed class Host(bool canGiveBack) : ICaravanHost
    {
        public bool CanGiveBack => canGiveBack;
        public bool Visible = true;
        public readonly List<int> Released = [];
        public readonly List<int> Returned = [];
        public long CaravanId;
        public int Spawn(string factionId, string templateId, string homeNodeId, Vector2 at, Vector2 goal, string tag)
            => throw new InvalidOperationException();
        public void Send(int platoonId, Vector2 goal) { }
        public bool Loaded(int platoonId) => Visible;
        public void Release(int platoonId) => Released.Add(platoonId);
        public bool GiveBack(int platoonId)
        {
            Assert.True(CanGiveBack && !Visible);
            Returned.Add(platoonId);
            return true;
        }
        public (bool Dead, int Size, Vector2 Pos)? Look(int platoonId) =>
            (platoonId == 2, 3, new Vector2(50_000, 0));
        public IEnumerable<(int PlatoonId, string Tag)> Tagged() =>
            [(1, CaravanSquads.TagOf(CaravanId)), (2, CaravanSquads.GuardPrefix + "1")];
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Relink_releases_a_finished_caravan_and_dead_guard_even_without_despawn(bool canGiveBack)
    {
        var host = new Host(canGiveBack) { CaravanId = 1 };
        var squads = new CaravanSquads();
        var w = new SupplyWorld([]) { Roads = new RoadGraph() };
        squads.Sync(w, host, []);
        Assert.Equal([1, 2], host.Released);
        Assert.Empty(host.Returned);
        Assert.Empty(squads.Guards);
        Assert.Equal(canGiveBack, squads.Done.Contains(1));
        host.Visible = false;
        squads.Sync(w, host, []);
        if (canGiveBack) Assert.Equal([1], host.Returned);
        else Assert.Empty(host.Returned);
        Assert.Empty(squads.Done);
    }

    [Fact]
    public void Missing_caravan_is_released_then_returned_after_unload()
    {
        var profile = SupplyLore.ProfileOf(SupplyLore.HolyNation, false);
        var farm = new Node("farm", PlaceKind.Resource, profile, ItemCatalog.DefaultCulture) { Residents = 5 };
        farm.Make[(int)Good.Grain] = 20;
        var city = new Node("city", PlaceKind.Base, profile, ItemCatalog.DefaultCulture) { Residents = 80, X = 12000 };
        var w = new SupplyWorld([farm, city]) { Roads = new RoadGraph() };
        w.Roads.Add("farm", "city", 12000, baseHazard: 0);
        for (int h = 0; h < 144 && w.Caravans.Count == 0; h++) w.Step(1);
        var host = new Host(true) { CaravanId = w.Caravans[0].Id };
        var squads = new CaravanSquads();
        squads.Sync(w, host, []);
        Assert.True(w.LoseExternal(host.CaravanId));
        squads.Sync(w, host, []);
        Assert.Contains(1, host.Released);
        Assert.Contains(1, squads.Done);
        Assert.Empty(host.Returned);
        host.Visible = false;
        squads.Sync(w, host, []);
        Assert.Equal([1], host.Returned);
        Assert.Empty(squads.Done);
    }
}
