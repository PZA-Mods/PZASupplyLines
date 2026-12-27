// The ledger as it crosses the wire in multiplayer. Author: PZA. Licence: GPLv3 or later.
using PZA.SupplyLines.Meitou;
using Xunit;

namespace PZA.SupplyLines.Tests;

public class LedgerViewTests
{
    static LedgerView Trip(LedgerView v)
    {
        var s = new MemoryStream();
        using (var w = new BinaryWriter(s, System.Text.Encoding.UTF8, leaveOpen: true)) v.Write(w);
        s.Position = 0;
        using var r = new BinaryReader(s);
        var back = LedgerView.Read(r);
        Assert.Equal(s.Length, s.Position);
        return back;
    }

    [Fact]
    public void RoundTripsEveryList()
    {
        var v = new LedgerView("Places: 3", ["a: food 10% short"], [], ["x", "y"], ["Day 1: news"], ["Ruin — 2 left"], ["Pays more: Bread 1.5x"]);
        var back = Trip(v);
        Assert.Equal(v.Header, back.Header);
        Assert.Equal(v.Shortages, back.Shortages);
        Assert.Empty(back.Caravans);
        Assert.Equal(v.Treasuries, back.Treasuries);
        Assert.Equal(v.News, back.News);
        Assert.Equal(v.Ruins, back.Ruins);
        Assert.Equal(v.Prices, back.Prices);
    }

    [Fact]
    public void LongListsAndLinesAreCut()
    {
        var many = Enumerable.Range(0, 100).Select(i => $"caravan {i}").ToList();
        var back = Trip(new LedgerView("h", [new string('a', 299) + "\U0001F600"], many, [], [], [], []));
        Assert.Equal(LedgerView.MaxLines, back.Caravans.Count);
        Assert.Equal("... and 41 more", back.Caravans[^1]);
        Assert.Equal(299, back.Shortages[0].Length);       // never half a surrogate pair
    }

    [Fact]
    public void AnotherVersionIsRefused()
    {
        using var r = new BinaryReader(new MemoryStream([99]));
        Assert.Throws<InvalidDataException>(() => LedgerView.Read(r));
    }
}
