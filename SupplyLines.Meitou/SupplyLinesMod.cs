// PZA's Supply Lines for Meitou: mod entry. Author: PZA. Licence: GPLv3 or later.
using System.Reflection;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Population;
using PZA.MeitouUi;
using PZA.SupplyLines.Meitou.Game;
using PZA.SupplyLines.Meitou.Ui;

namespace PZA.SupplyLines.Meitou;

/// <summary>The mod's entry, named by "entry" in meitou.json.</summary>
public sealed class SupplyLinesMod : IMod
{
    public const string Id = "pza.supplylines";
    public const string SystemName = "supply";
    public const string MoonscriptId = "pza.moonscript";

    public void Initialize(ModContext context)
    {
        string version = typeof(SupplyLinesMod).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
        int plus = version.IndexOf('+');
        if (plus >= 0) version = version[..plus];
        context.Log(Strings.Loaded(version));
        var settings = new SupplySettings();
        context.AddSettings(settings);
        context.AddSystem(SystemName, b => new SupplyLinesSystem(b.Data, b.Find<PopulationSystem>(), settings, context.Log), SystemAnchor.AfterPart(StandardParts.Trade));
        context.AddDebugCommand("Supply Lines: readout (/supply)", _ => MoonscriptLink.Readout(8));
        context.AddDebugCommand("Supply Lines: open / close ledger (Shift+U)", _ => { SupplyLedgerWindow.Toggle(); return "ledger"; });

        PzaUi.Log = context.Log;
        PzaUi.Install(context);
        SupplyLedgerWindow.Setup();
        SupplyKeys.Install(context.Harmony, context.Log);
        SupplyKeys.Pressed = SupplyLedgerWindow.Toggle;

        // Optional Moonscript economy.read capability (declared optional in meitou.json)
        object? moon = context.HasDependency(MoonscriptId) ? context.Dependency<object>(MoonscriptId) : null;
        if (moon != null) MoonscriptLink.TryRegister(moon, context.Log);
    }
}
