// PZA's Supply Lines for Meitou: the rich caravan's own save section (0.13.0). Author: PZA. Licence: GPLv3 or later.
// Its own system, as the refugees': an older Supply Lines ignores it (the caravan is then an ordinary one), an older save has none.
using Meitou.Modding;
using Meitou.Simulation;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>What <see cref="SupplyLinesSystem"/> and <see cref="TreasureSaveSystem"/> share.</summary>
public sealed class TreasureStore
{
    public TreasureRuns Runs { get; } = new();
    /// <summary>The saved section, read before the world starts; applied (then cleared) by the world's start.</summary>
    public byte[]? Pending { get; set; }
    public bool Started { get; set; }
}

/// <summary>Does nothing each tick; only saves and reads <see cref="TreasureStore"/>.</summary>
public sealed class TreasureSaveSystem(TreasureStore store) : ITickSystem, IModSaveData
{
    public const string Name = "supply_treasure";

    public void Write(Stream stream)
    {
        if (store.Started) store.Runs.Write(stream);
        else if (store.Pending is { } p) stream.Write(p);
    }

    public void Read(Stream stream)
    {
        store.Pending = SupplySave.Capture(stream);
        store.Started = false;
    }
}
