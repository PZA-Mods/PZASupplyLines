// PZA's Supply Lines for Meitou: the starving towns and their run-down homes, their own save section (0.19.0). Author: PZA. Licence: GPLv3 or later.
// An older Supply Lines ignores it, and an older save starts every town as fed. Without the mod every home looks as always: nothing else is saved.
using Meitou.Modding;
using Meitou.Simulation;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>What <see cref="SupplyLinesSystem"/> and <see cref="FamineSaveSystem"/> share.</summary>
public sealed class FamineStore
{
    public FamineHomes Homes { get; } = new();
    public TownFed Fed { get; } = new();
    /// <summary>The saved section, read before the world starts; applied (then cleared) by the world's start.</summary>
    public byte[]? Pending { get; set; }
    public bool Started { get; set; }
}

/// <summary>Does nothing each tick; only saves and reads <see cref="FamineStore"/>.</summary>
public sealed class FamineSaveSystem(FamineStore store) : ITickSystem, IModSaveData
{
    public const string Name = "supply_famine";

    public void Write(Stream stream)
    {
        if (store.Started) store.Homes.Write(stream, store.Fed);
        else if (store.Pending is { } p) stream.Write(p);
    }

    public void Read(Stream stream)
    {
        store.Pending = SupplySave.Capture(stream);
        store.Started = false;
    }
}
