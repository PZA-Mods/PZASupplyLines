// PZA's Supply Lines tests: caravans belong to the town that sent them (0.13.5). Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using PZA.SupplyLines.Meitou;
using PZA.SupplyLines.Meitou.Game;
using Xunit;

namespace PZA.SupplyLines.Tests;

public class CaravanRecordTests
{
    sealed class Host : ICaravanHost
    {
        public readonly List<(string Faction, string Template)> Spawned = [];
        public int Spawn(string factionId, string templateId, string homeNodeId, Vector2 at, Vector2 goal, string tag) { Spawned.Add((factionId, templateId)); return Spawned.Count; }
        public void Send(int platoonId, Vector2 goal) { }
        public (bool Dead, int Size, Vector2 Pos)? Look(int platoonId) => (false, 6, Vector2.Zero);
        public IEnumerable<(int PlatoonId, string Tag)> Tagged() => [];
    }

    [Fact]
    public void A_caravan_near_the_player_is_asked_for_its_towns_faction_with_the_set_squad()
    {
        var hn = SupplyLore.ProfileOf(SupplyLore.HolyNation, false);
        var farm = new Node("town:farm", PlaceKind.Resource, hn, ItemCatalog.DefaultCulture) { Residents = 5 };
        farm.Make[(int)Good.Grain] = 20;
        var w = new SupplyWorld([farm, new Node("town:city", PlaceKind.Base, hn, ItemCatalog.DefaultCulture) { Residents = 80, X = 12000 }]);
        var roads = new RoadGraph();
        roads.Add("town:farm", "town:city", 12000, baseHazard: 0);
        w.Roads = roads;
        for (int h = 0; h < 24 * 6 && w.Caravans.Count == 0; h++) w.Step(1);

        var host = new Host();
        var squads = new CaravanSquads();
        squads.Cfg.DefaultTemplate = CaravanRecord.Own;
        var (x, z) = w.CaravanPosition(w.Caravans[0]);
        squads.Sync(w, host, [new Vector2((float)x + 4000, (float)z)]);
        Assert.Equal((SupplyLore.HolyNation, CaravanRecord.Own), Assert.Single(host.Spawned));
    }
}
