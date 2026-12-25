// The ledger's key as Meitou would lay it: the same checks ModContext.AddKeyAction runs. Author: PZA. Licence: GPLv3 or later.
using System.Reflection;
using Meitou.Game.Host.Input;
using PZA.SupplyLines.Meitou;
using PZA.SupplyLines.Meitou.Ui;
using Xunit;

namespace PZA.SupplyLines.Tests;

public class LedgerKeyTests
{
    [Fact]
    public void MeitouAcceptsTheAction()
    {
        // ModKeyAction.Refusal(name, label, defaults, added): the text AddKeyAction throws with, null when it takes the action
        var refusal = typeof(ModKeyAction).GetMethod("Refusal", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.NotNull(refusal);
        string? Ask(string name, Binding key) => (string?)refusal!.Invoke(null, [name, Strings.LedgerKeyLabel, new[] { key }, new List<ModKeyAction>()]);
        Assert.Null(Ask(SupplyKeys.ActionName, SupplyKeys.Default));
        Assert.NotNull(Ask("not a name!", SupplyKeys.Default));   // the check does refuse what it should
    }

    [Fact]
    public void TheDefaultIsShiftU() => Assert.Equal("Shift+U", SupplyKeys.Default.ToString());
}
