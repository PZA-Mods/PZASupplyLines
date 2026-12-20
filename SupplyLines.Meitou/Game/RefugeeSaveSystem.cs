// PZA's Supply Lines for Meitou: the refugees' own save section (0.10.4). Author: PZA. Licence: GPLv3 or later.
// Its own system so the world's section keeps its format: an older Supply Lines ignores this entry, and a save from before 0.10.4 has none.
using Meitou.Modding;
using Meitou.Simulation;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>What <see cref="SupplyLinesSystem"/> and <see cref="RefugeeSaveSystem"/> share.</summary>
public sealed class RefugeeStore
{
    public Refugees Refugees { get; } = new();
    /// <summary>The saved section, read before the world starts; applied (then cleared) by the world's start.</summary>
    public byte[]? Pending { get; set; }
    /// <summary>True once the world has started and <see cref="Refugees"/> holds the live state.</summary>
    public bool Started { get; set; }
}

/// <summary>Does nothing each tick; only saves and reads <see cref="RefugeeStore"/>.</summary>
public sealed class RefugeeSaveSystem(RefugeeStore store) : ITickSystem, IModSaveData
{
    public const string Name = "supply_refugees";

    public void Write(Stream stream)
    {
        if (store.Started) store.Refugees.Write(stream);
        else if (store.Pending is { } p) stream.Write(p);                 // not started yet: keep what was loaded
    }

    public void Read(Stream stream)
    {
        store.Pending = SupplySave.Capture(stream);                        // null (over the cap) reads as nobody away
        store.Started = false;
    }
}
