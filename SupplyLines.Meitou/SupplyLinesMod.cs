// PZA's Supply Lines for Meitou: mod entry. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Population;
using PZA.MeitouUi;
using PZA.SupplyLines.Meitou.Game;
using PZA.SupplyLines.Meitou.Ui;

namespace PZA.SupplyLines.Meitou;

/// <summary>The mod's entry, named by "entry" in meitou.json.</summary>
public sealed class SupplyLinesMod : IMod, IModDataPhase
{
    /// <summary>0.13.5: the caravan squad that takes its town's faction.</summary>
    public void EditData(ModDataContext context) => CaravanRecord.Add(context);

    public const string Id = "pza.supplylines";
    public const string SystemName = "supply";

    public void Initialize(ModContext context)
    {
        string version = typeof(SupplyLinesMod).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
        int plus = version.IndexOf('+');
        if (plus >= 0) version = version[..plus];
        context.Log(Strings.Loaded(version));
        var settings = new SupplySettings();
        context.AddSettings(settings);
        // each world has its own stores: the next world is built while the old one still runs, and a failed load goes back to the old one
        var stores = new ConditionalWeakTable<SystemBuildContext, WorldStores>();
        var admin = new PzaSwitch();
        context.AddSystem("supply-admin", _ => { admin.Off = false; return admin; }, SystemAnchor.AfterPart(StandardParts.Trade));
        context.AddSystem(SystemName, b =>
            {
                var own = stores.GetOrCreateValue(b);
                return new SupplyLinesSystem(b.Data, b.Find<PopulationSystem>(), settings, context.Log, admin) { RefugeeStore = own.Refugees, TreasureStore = own.Treasure, TipsStore = own.Tips, ProsperityStore = own.Prosperity, FamineStore = own.Famine };
            },
            SystemAnchor.AfterPart(StandardParts.Trade));
        context.AddSystem(RefugeeSaveSystem.Name, b => new RefugeeSaveSystem(stores.GetOrCreateValue(b).Refugees), SystemAnchor.AfterPart(StandardParts.Trade));
        context.AddSystem(TreasureSaveSystem.Name, b => new TreasureSaveSystem(stores.GetOrCreateValue(b).Treasure), SystemAnchor.AfterPart(StandardParts.Trade));
        context.AddSystem(TipsSaveSystem.Name, b => new TipsSaveSystem(stores.GetOrCreateValue(b).Tips), SystemAnchor.AfterPart(StandardParts.Trade));
        context.AddSystem(ProsperitySaveSystem.Name, b => new ProsperitySaveSystem(stores.GetOrCreateValue(b).Prosperity), SystemAnchor.AfterPart(StandardParts.Trade));
        context.AddSystem(FamineSaveSystem.Name, b => new FamineSaveSystem(stores.GetOrCreateValue(b).Famine), SystemAnchor.AfterPart(StandardParts.Trade));
        context.AddDebugCommand("Supply Lines: readout (/supply)", _ => SupplyReadout.Readout(8));
        context.AddDebugCommand("Supply Lines: open / close ledger", _ => { SupplyLedgerWindow.Toggle(); return "ledger"; });
        context.AddDebugCommand("Supply Lines: teleport selected to nearest live caravan", ctx => TeleportToCaravan(ctx, preferLive: true));
        context.AddDebugCommand("Supply Lines: teleport selected to nearest caravan (any)", ctx => TeleportToCaravan(ctx, preferLive: false));

        PzaUi.Log = context.Log;
        PzaUi.Install(context);
        SupplyLedgerWindow.Setup();
        SupplyKeys.Install(context);
        context.AddUi(new TradeMapMarkers(settings, admin));
        HouseLook.Install(context, FamineLook);
        TradeMapLines.Install(context.Harmony, typeof(global::Meitou.Game.Ui.UiWorldMapView).Assembly, settings, admin, context.Log);

        if (!PzaAdmin.AddConsole(context, Strings.AdminUsage, "Supply Lines: status and admin commands",
                call => PzaAdmin.Console(call, SupplyLinesSystem.AdminSubcommands, Strings.AdminHelp,
                    () => SupplyLinesSystem.LocalStatus(version, call.Tick, call.Extras))))
            context.Log("console: this Meitou has no mod console commands (0.25.0 adds them)");

        // Multiplayer: the server sends the ledger to its players, on a Meitou with networked mod data (0.27.1 nightlies)
        if (NetApi(context))
        {
            try { RegisterNet(context); }
            catch (Exception e) when (e is not OutOfMemoryException) { context.Log($"multiplayer: players can't reach Supply Lines on a server ({e.Message})"); }
        }
        else context.Log("multiplayer: this Meitou has no networked mod API; the ledger and admin commands are single player only");
    }

    static string TeleportToCaravan(DebugCommandContext ctx, bool preferLive)
    {
        if (ctx.Selected.Count == 0) return "select at least one character first";
        var snap = EconomyApi.MapSnapshot;
        if (snap == null || snap.Caravans.Length == 0) return "no active caravans on the roads yet";

        var from = new Vector2(ctx.Target.X, ctx.Target.Z);
        TradeCaravanPin? bestLive = null;
        float bestLiveD2 = float.MaxValue;
        TradeCaravanPin? bestAny = null;
        float bestAnyD2 = float.MaxValue;

        for (int i = 0; i < snap.Caravans.Length; i++)
        {
            var c = snap.Caravans[i];
            if (!float.IsFinite(c.X) || !float.IsFinite(c.Z)) continue;
            float dx = c.X - from.X, dz = c.Z - from.Y;
            float d2 = dx * dx + dz * dz;
            if (d2 < bestAnyD2) { bestAnyD2 = d2; bestAny = c; }
            if (c.External && d2 < bestLiveD2) { bestLiveD2 = d2; bestLive = c; }
        }

        var chosen = preferLive ? (bestLive ?? bestAny) : bestAny;
        if (chosen is not { } pin) return "no valid caravan position";

        ctx.Enqueue(new DebugTeleport(ctx.Selected, new Vector3(pin.X, 0f, pin.Z)) { Tick = ctx.Tick });
        string kind = pin.Smuggler ? "smuggler" : "caravan";
        string mode = pin.External ? "live squad" : "off-screen";
        return $"teleported {ctx.Selected.Count} to {kind} ({mode}: {pin.FromName} -> {pin.ToName}) at {pin.X:0}, {pin.Z:0}";
    }

    /// <summary>The homes to draw run-down here: the server's in a joined game, else this world's.</summary>
    static FamineView FamineLook()
    {
        var player = PzaUi.Player;
        return LedgerRemote.Joined(player) ? LedgerRemote.FamineFrom(player) ?? FamineView.None : FaminePublisher.Current;
    }

    static bool NetApi(ModContext context) => context.GetType().GetMethod("RegisterSnapshotExtra") is not null;

    /// <summary>
    /// SupplyLines.Net.dll (in this mod's folder, built against a Meitou with the API) does the registering. It references this
    /// assembly, so it is loaded by name into this mod's load context.
    /// </summary>
    static void RegisterNet(ModContext context)
    {
        var self = typeof(SupplyLinesMod).Assembly;
        var net = AssemblyLoadContext.GetLoadContext(self)!.LoadFromAssemblyName(new AssemblyName("SupplyLines.Net"));
        net.GetType("PZA.SupplyLines.Meitou.Net.Hook", throwOnError: true)!.GetMethod("Register")!.Invoke(null, [context]);
    }
}
