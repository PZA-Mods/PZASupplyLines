// PZA's Supply Lines for Meitou: the saved stores of one world. Author: PZA. Licence: GPLv3 or later.
namespace PZA.SupplyLines.Meitou.Game;

/// <summary>What one world's systems share with its save systems; never shared between two worlds.</summary>
public sealed class WorldStores
{
    public RefugeeStore Refugees { get; } = new();
    public TreasureStore Treasure { get; } = new();
    public TipsStore Tips { get; } = new();
    public ProsperityStore Prosperity { get; } = new();
    public FamineStore Famine { get; } = new();
}
