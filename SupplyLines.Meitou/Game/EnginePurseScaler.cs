// PZA's Supply Lines for Meitou: live Meitou adapter for PurseScaler (scales Squad.Money after StandardParts.Trade). Author: PZA. Licence: GPLv3 or later.
using Meitou.Simulation;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>Implements <see cref="IPurseHost"/> over live Meitou squads without touching player squads.</summary>
public sealed class EnginePurseScaler(World world, string[] siteNodeIds) : IPurseHost
{
    public IEnumerable<SquadPurseView> Squads()
    {
        int playerFaction = world.Player.Faction;
        foreach (var sq in world.Squads.All)
        {
            if (sq.Town < 0 || sq.Town >= siteNodeIds.Length) continue;
            string nodeId = siteNodeIds[sq.Town];
            if (nodeId.Length == 0) continue;
            bool isPlayer = sq.Faction == playerFaction;
            bool isShop = sq.Shop != null;
            long restock = sq.Shop?.NextRestockTick ?? 0;
            yield return new SquadPurseView(sq.Id, nodeId, isPlayer, isShop, sq.Money, restock);
        }
    }

    public void SetMoney(int squadId, long cats)
    {
        if (world.Squads.Find(squadId) is { } sq && sq.Faction != world.Player.Faction)
            sq.Money = Math.Max(0L, cats);
    }
}
