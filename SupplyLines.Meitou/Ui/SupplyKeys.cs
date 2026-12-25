// PZA's Supply Lines for Meitou: the Supply Ledger's key. Author: PZA. Licence: GPLv3 or later.
// Meitou's own key action (ModContext.AddKeyAction, 0.23.0+): a row on Settings > Controls, Shift+U until the player changes it, kept by the
// game. Meitou matches the chord, holds it back while a text box has the keyboard or the title is up, and calls Pressed on the host's thread.
using Meitou.Game.Host.Input;
using Meitou.Modding;
using PZA.MeitouUi;

namespace PZA.SupplyLines.Meitou.Ui;

public static class SupplyKeys
{
    /// <summary>The name the player's own key is saved under (meitou.user.json, modBindings): never change it.</summary>
    public const string ActionName = "ledger";
    public static readonly Binding Default = Binding.Of(Key.U).With(KeyModifiers.Shift);

    public static void Install(ModContext context)
    {
        try
        {
            context.AddKeyAction(ActionName, Strings.LedgerKeyLabel, _ => Press(), Default);
            context.Log(Strings.LedgerKeyReady);
        }
        catch (ArgumentException e)   // a refused name, label or default key: the mod goes on without a key
        {
            context.Log(Strings.LedgerKeyRefused(e.Message));
        }
    }

    static void Press()
    {
        if (PzaUi.Typing || !PzaUi.InGame) return;
        SupplyLedgerWindow.Toggle();
    }
}
