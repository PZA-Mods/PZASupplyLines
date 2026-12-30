// PZA's Supply Lines for Meitou: the caravan tips' own save section (0.17.0). Author: PZA. Licence: GPLv3 or later.
// Its own system, as the rich caravan's: an older Supply Lines ignores it, an older save has none.
using Meitou.Modding;
using Meitou.Simulation;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>What <see cref="SupplyLinesSystem"/> and <see cref="TipsSaveSystem"/> share.</summary>
public sealed class TipsStore
{
    public CaravanTips Tips { get; } = new();
    /// <summary>The saved section, read before the world starts; applied (then cleared) by the world's start.</summary>
    public byte[]? Pending { get; set; }
    public bool Started { get; set; }
}

/// <summary>Does nothing each tick; only saves and reads <see cref="TipsStore"/>.</summary>
public sealed class TipsSaveSystem(TipsStore store) : ITickSystem, IModSaveData
{
    public const string Name = "supply_tips";

    public void Write(Stream stream)
    {
        if (store.Started) store.Tips.Write(stream);
        else if (store.Pending is { } p) stream.Write(p);
    }

    public void Read(Stream stream)
    {
        store.Pending = SupplySave.Capture(stream);
        store.Started = false;
    }
}
