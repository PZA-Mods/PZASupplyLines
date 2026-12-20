// PZA's Supply Lines for Meitou: the ledger sent from the server to its players. Author: PZA. Licence: GPLv3 or later.
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Network;

namespace PZA.SupplyLines.Meitou.Net;

public static class Hook
{
    public static void Register(ModContext context)
    {
        context.RegisterSnapshotExtra<LedgerView>("ledger", new LedgerCodec());
        context.AddSystem("supply-ledger", _ => new LedgerSource(), SystemAnchor.AfterPart(StandardParts.Trade));
        Admin.Register(context);
        context.Log("multiplayer: the server sends the Supply Ledger to its players; admins on pza-admins.txt can run the supply commands");
    }

    sealed class LedgerSource : ISnapshotSource
    {
        public object? Publish(World world) => LedgerPublisher.Current();
    }

    sealed class LedgerCodec : ISnapshotExtraCodec<LedgerView>
    {
        public void Write(BinaryWriter writer, LedgerView extra) => extra.Write(writer);
        public LedgerView Read(BinaryReader reader) => LedgerView.Read(reader);
    }
}
