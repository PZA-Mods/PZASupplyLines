// PZA's Supply Lines: off-screen caravan records and news events (design sections 3 and 7). Author: PZA. Licence: GPLv3 or later.
namespace PZA.SupplyLines;

/// <summary>An off-screen caravan moving on the road graph. Its cargo is held in transit and counted in the ledger (claim C2).</summary>
public sealed class Caravan
{
    public long Id { get; init; }
    public required string Faction { get; init; }
    public required string From { get; init; }
    public required string To { get; set; }
    public Good Good { get; init; }
    public double Amount { get; set; }
    public double Escort { get; init; }
    public bool Smuggler { get; init; }
    public required string[] Path { get; set; }
    public int Hop { get; set; }
    public double Progress { get; set; }
    public bool Returning { get; set; }
    public bool RaidedThisEdge { get; set; }
    /// <summary>True while handed to a live in-game squad (tagged <c>pza.supply:&lt;id&gt;</c>); off-screen stepping skips it.</summary>
    public bool External { get; set; }
    /// <summary>0.13.0: the rich caravan (<see cref="TreasureRuns"/>); set again after a load, not saved here.</summary>
    public bool Treasure { get; set; }
    /// <summary>0.13.0: left out of the World Map and the ledger's list until the player has its route.</summary>
    public bool Hidden { get; set; }

    /// <summary>0.14.0: a raid's loot on its way to the raiders' home. <see cref="Good"/> and <see cref="Amount"/> are its largest part.</summary>
    public bool Loot { get; init; }
    /// <summary>The loot's other goods, by good (null: none).</summary>
    public double[]? Extra { get; init; }
    /// <summary>The live squad's bags hold the loot (reset when the squad is made anew).</summary>
    public bool Packed { get; set; }

    public double Carried(Good g) => (g == Good ? Amount : 0) + (Extra?[(int)g] ?? 0);
    public double Total { get { double s = Amount; if (Extra != null) foreach (double x in Extra) s += x; return s; } }

    public string CurrentFrom => Hop >= 0 && Hop < Path.Length ? Path[Hop] : From;
    public string CurrentTo => Hop >= 0 && Hop + 1 < Path.Length ? Path[Hop + 1] : To;
}

/// <summary>One economy news event (capped ring buffer in <see cref="SupplyWorld"/>, read by <c>EconomyApi.News</c>).</summary>
public sealed record SupplyEvent(
    long Seq,
    double Hours,
    string Key,
    string Node,
    string OtherNode,
    string Faction,
    string GoodKey,
    double Amount);
