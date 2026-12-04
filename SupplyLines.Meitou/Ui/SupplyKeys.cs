// PZA's Supply Lines for Meitou: Shift+U hotkey for the Supply Ledger window. Author: PZA. Licence: GPLv3 or later.
// Never uses Ctrl, Alt, or Direct Control keys; stands down whenever a text box has keyboard focus (PzaUi.Typing).
using HarmonyLib;
using Meitou.Game.Host.Input;
using PZA.MeitouUi;

namespace PZA.SupplyLines.Meitou.Ui;

public static class SupplyKeys
{
    public static Action? Pressed;
    static bool s_wasDown;

    public static void Install(Harmony harmony, Action<string>? log = null)
    {
        try
        {
            var resolve = AccessTools.Method(typeof(InputBindings), "Resolve", [typeof(TickInput)]);
            if (resolve == null) { log?.Invoke("Supply Ledger hotkey Shift+U unavailable (F10 > Mods still opens it)"); return; }
            harmony.Patch(resolve, postfix: new HarmonyMethod(AccessTools.Method(typeof(SupplyKeys), nameof(ResolvePostfix))));
        }
        catch (Exception e)
        {
            log?.Invoke($"Supply Ledger hotkey Shift+U patch skipped ({e.GetType().Name}); F10 > Mods still opens it");
        }
    }

    static void ResolvePostfix(TickInput input)
    {
        bool shift = input.IsDown(Key.LeftShift) || input.IsDown(Key.RightShift);
        bool ctrl = input.IsDown(Key.LeftControl) || input.IsDown(Key.RightControl);
        bool alt = input.IsDown(Key.LeftAlt) || input.IsDown(Key.RightAlt);
        bool down = shift && !ctrl && !alt && input.IsDown(Key.U);
        bool fresh = down && !s_wasDown;
        s_wasDown = down;

        if (!fresh || PzaUi.Typing || !PzaUi.InGame) return;
        Pressed?.Invoke();
    }
}
