// PZA's Supply Lines: a player town counted by what is really in it (0.18.0, from Fiefdom). Author: PZA. Licence: GPLv3 or later.
namespace PZA.SupplyLines;

/// <summary>
/// What another mod counted in a player's town this hour. While a place has one (<see cref="Node.Counted"/>) its stock is a copy of what lies in
/// the town's stock boxes: Supply Lines reads it for prices, shortages and prosperity, and never makes, eats, moves or loses any of it.
/// </summary>
public sealed record TownCount
{
    /// <summary>Units in the stock boxes, by good. Anything else in them is left out.</summary>
    public double[] Stock { get; init; } = new double[Goods.Count];
    /// <summary>Stock boxes counted. With none, nobody knows what the town has: no hunger and no famine is read into it.</summary>
    public int Boxes { get; init; }
    /// <summary>People who live there and are not guards.</summary>
    public int Residents { get; init; }
    public int Guards { get; init; }
    /// <summary>Residents (not guards) at their post this hour.</summary>
    public int AtWork { get; init; }
    /// <summary>Those of <see cref="AtWork"/> whose post makes a good Supply Lines tracks, by that good. For show: what they make is in the boxes.</summary>
    public int[] Workers { get; init; } = new int[Goods.Count];
}
