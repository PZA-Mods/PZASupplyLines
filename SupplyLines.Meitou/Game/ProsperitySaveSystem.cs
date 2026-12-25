// PZA's Supply Lines for Meitou: the towns' prosperity, its own save section (0.14.0). Author: PZA. Licence: GPLv3 or later.
// Its own system, as the refugees': an older Supply Lines ignores it, and an older save starts every town at "steady".
using Meitou.Modding;
using Meitou.Simulation;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>What <see cref="SupplyLinesSystem"/> and <see cref="ProsperitySaveSystem"/> share.</summary>
public sealed class ProsperityStore
{
    public Prosperity Towns { get; } = new();
    /// <summary>The saved section, read before the world starts; applied (then cleared) by the world's start.</summary>
    public byte[]? Pending { get; set; }
    public bool Started { get; set; }
}

/// <summary>Does nothing each tick; only saves and reads <see cref="ProsperityStore"/>.</summary>
public sealed class ProsperitySaveSystem(ProsperityStore store) : ITickSystem, IModSaveData
{
    public const string Name = "supply_prosperity";

    public void Write(Stream stream)
    {
        if (store.Started) store.Towns.Write(stream);
        else if (store.Pending is { } p) stream.Write(p);
    }

    public void Read(Stream stream)
    {
        store.Pending = SupplySave.Capture(stream);
        store.Started = false;
    }
}
