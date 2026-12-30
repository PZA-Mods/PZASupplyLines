// PZA's Supply Lines for Meitou: World Map trade routes & live caravan overlay (0.11.0). Author: PZA. Licence: GPLv3 or later.
// Two layers:
//  1. TradeMapMarkers (public IUiExtension / UiRegistration.AddMapMarkers): live caravan & smuggler markers with hover tooltips in both
//     Meitou UI and Classic UI.
//  2. RouteLines (Meitou 0.53.0+, UiRegistration.AddMapLines): the RoadGraph trade routes in both styles, no patch.
//  3. TradeMapLines (before 0.53.0, native Meitou UI map tab, OverviewMapTab): draws the RoadGraph trade routes underneath town icons and labels via
//     MeitouUiRenderer.Line, clipped to the map viewport. Bound by name so older Meitou builds without OverviewMapTab stay unaffected.
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation.Player;
using PZA.MeitouUi;

namespace PZA.SupplyLines.Meitou.Ui;

static class TradeMapSource
{
    /// <summary>Returns the server's synced map snapshot in a joined multiplayer game, or the local world's snapshot otherwise.</summary>
    public static TradeMapSnapshot? Current()
    {
        var player = PzaUi.Player;
        return LedgerRemote.Joined(player) ? LedgerRemote.MapFrom(player) : EconomyApi.MapSnapshot;
    }

    static TradeMapSnapshot? s_all, s_known;
    static TownKnowledge[] s_towns = [];
    static IReadOnlyList<TownKnowledge>? s_lastTownsRef;

    static bool TownsEqual(TownKnowledge[] a, IReadOnlyList<TownKnowledge> b)
    {
        if (a.Length != b.Count) return false;
        for (int i = 0; i < a.Length; i++)
            if (!EqualityComparer<TownKnowledge>.Default.Equals(a[i], b[i])) return false;
        return true;
    }

    /// <summary>0.17.0: what the player may see: with "known places only", what lies between towns the player's side has found, and what it was told
    /// of. Asked every frame: made again only for a new snapshot or a new discovery. UI thread only.</summary>
    public static TradeMapSnapshot? Shown(SupplySettings settings, IReadOnlyList<TownKnowledge>? towns)
    {
        var all = Current();
        if (all is null || towns is null || !settings.KnownPlacesOnly)
        {
            // Drop retained references while the filtered view is not used, so the next enable rebuilds from current inputs.
            s_all = null;
            s_known = null;
            s_towns = [];
            s_lastTownsRef = null;
            return all;
        }
        if (!ReferenceEquals(all, s_all) || s_known is null || (!ReferenceEquals(towns, s_lastTownsRef) && !TownsEqual(s_towns, towns)))
        {
            s_towns = [.. towns];
            var found = s_towns;
            (s_all, s_known) = (all, all.KnownOnly(site => TownSight.Knows(found, site)));
        }
        s_lastTownsRef = towns;
        return s_known;
    }
}

/// <summary>Public Meitou UI extension putting live caravan and smuggler markers on the World Map (works in both Meitou UI and Classic UI).</summary>
sealed class TradeMapMarkers(SupplySettings settings, PzaSwitch? admin) : IUiExtension
{
    static readonly Vector4 CaravanColour = new(1.00f, 0.82f, 0.28f, 0.82f);
    static readonly Vector4 LiveSquadColour = new(0.40f, 0.95f, 0.85f, 0.98f);
    static readonly Vector4 SmugglerColour = new(0.76f, 0.38f, 0.88f, 0.80f);
    static readonly Vector4 LiveSmugglerColour = new(1.00f, 0.48f, 0.92f, 0.98f);
    static readonly Vector4 LootColour = new(0.90f, 0.22f, 0.16f, 0.95f);
    static readonly Vector4 TreasureColour = new(1.00f, 0.93f, 0.20f, 1.00f);

    public string Id => "pza.supplylines.map";

    public void Register(UiRegistration r)
    {
        r.AddMapMarkers(BuildMarkers);
        if (RouteLines.Available) RouteLines.Add(r, context => settings is { Enabled: true, MapRoutes: true } && admin?.Off != true ? TradeMapSource.Shown(settings, context.Snapshot.Towns) : null);
    }

    TradeMapSnapshot? _lastSnap;
    IReadOnlyList<UiMapMarker> _cachedMarkers = Array.Empty<UiMapMarker>();

    void ClearCache()
    {
        _lastSnap = null;
        _cachedMarkers = Array.Empty<UiMapMarker>();
    }

    IEnumerable<UiMapMarker> BuildMarkers(UiMapContext context)
    {
        if (!settings.Enabled || !settings.MapCaravans || admin?.Off == true) { ClearCache(); return []; }
        var snap = TradeMapSource.Shown(settings, context.Snapshot.Towns);
        if (snap == null || snap.Caravans.Length == 0) { ClearCache(); return []; }
        if (ReferenceEquals(snap, _lastSnap)) return _cachedMarkers;

        var list = new List<UiMapMarker>(snap.Caravans.Length);
        for (int i = 0; i < snap.Caravans.Length; i++)
        {
            var c = snap.Caravans[i];
            if (!float.IsFinite(c.X) || !float.IsFinite(c.Z)) continue;
            var colour = c.Treasure ? TreasureColour : c.Loot ? LootColour : (c.Smuggler, c.External) switch
            {
                (true, true) => LiveSmugglerColour,
                (true, false) => SmugglerColour,
                (false, true) => LiveSquadColour,
                (false, false) => CaravanColour,
            };
            string label = c.Treasure ? "Rich caravan" : c.Loot ? "Raid loot" : c.Smuggler ? "Smuggler" : "Caravan";
            list.Add(new UiMapMarker(
                new Vector2(c.X, c.Z),
                "Movement",
                colour,
                Label: label,
                Tooltip: TradeMapSnapshot.CaravanTooltip(c),
                FromLevel: 0,
                Scale: c.Treasure ? 1.0f : 0.65f));
        }
        _lastSnap = snap;
        _cachedMarkers = list;
        return _cachedMarkers;
    }
}

/// <summary>
/// The trade routes through Meitou 0.53.0's own map lines, bound by name: the mod is built against, and still runs on, games without them.
/// </summary>
static class RouteLines
{
    static readonly MethodInfo? s_add = typeof(UiRegistration).GetMethod("AddMapLines");
    static readonly Type? s_source = s_add?.GetParameters() is [{ ParameterType: var t }] ? t : null;
    static readonly Type? s_line = LineOf(s_source);
    static readonly ConstructorInfo? s_new = s_line?.GetConstructor([typeof(Vector2[]), typeof(Vector4), typeof(float), typeof(int)]);

    /// <summary>Whether this Meitou draws map lines for mods, in the shape known here; else <see cref="TradeMapLines"/> does it.</summary>
    public static bool Available => s_new is not null;

    static Type? LineOf(Type? source)
    {
        if (source is null || !source.IsGenericType || source.GetGenericTypeDefinition() != typeof(Func<,>)) return null;
        var args = source.GetGenericArguments();
        return args[0] == typeof(UiMapContext) && args[1].IsGenericType && args[1].GetGenericTypeDefinition() == typeof(IEnumerable<>)
            ? args[1].GetGenericArguments()[0] : null;
    }

    /// <summary>Registers the routes; <paramref name="current"/> gives the snapshot to draw, null for none.</summary>
    public static void Add(UiRegistration r, Func<UiMapContext, TradeMapSnapshot?> current) =>
        s_add!.Invoke(r, [typeof(RouteLines).GetMethod(nameof(Source), BindingFlags.Static | BindingFlags.NonPublic)!.MakeGenericMethod(s_line!).Invoke(null, [current])]);

    static Func<UiMapContext, IEnumerable<T>> Source<T>(Func<UiMapContext, TradeMapSnapshot?> current)
    {
        ParameterExpression p = Expression.Parameter(typeof(Vector2[])), c = Expression.Parameter(typeof(Vector4)), w = Expression.Parameter(typeof(float));
        var make = Expression.Lambda<Func<Vector2[], Vector4, float, T>>(Expression.New(s_new!, p, c, w, Expression.Constant(0)), p, c, w).Compile();
        TradeMapSnapshot? of = null;
        T[] lines = [];
        return context =>
        {
            var snap = current(context);
            if (snap is null) return [];
            if (!ReferenceEquals(snap, of)) (of, lines) = (snap, Build(snap, make));     // asked every frame: made once per snapshot
            return lines;
        };
    }

    /// <summary>One line per road, the passive roads first so that live traffic lies on top. Meitou drops a source with a value not finite.</summary>
    static T[] Build<T>(TradeMapSnapshot snap, Func<Vector2[], Vector4, float, T> make) =>
        [.. snap.Edges.Where(e => float.IsFinite(e.X1) && float.IsFinite(e.Z1) && float.IsFinite(e.X2) && float.IsFinite(e.Z2))
            .Select(e => (Edge: e, Kind: (int)TradeMapSnapshot.Classify(e))).OrderBy(e => e.Kind)
            .Select(e => make([new(e.Edge.X1, e.Edge.Z1), new(e.Edge.X2, e.Edge.Z2)], TradeMapLines.KindColours[e.Kind], TradeMapLines.KindThickness[e.Kind]))];
}

/// <summary>
/// Before Meitou 0.53.0 (<see cref="RouteLines"/> after): draws trade route lines on Meitou's native World Map tab (<c>OverviewMapTab</c>) underneath markers and town labels.
/// Reflection-bound so the mod keeps loading cleanly on Meitou versions without <c>OverviewMapTab</c>.
/// </summary>
static class TradeMapLines
{
    static SupplySettings? s_settings;
    static PzaSwitch? s_admin;
    static Action<string>? s_log;
    static UiWorldMapView? s_view;
    static bool s_failed;
    static bool s_needClip;

    static Func<object, object?>? s_getRenderer;
    static Action<object, Vector2, Vector2, float, Vector4>? s_drawLine;
    static Action<object, UiRect>? s_pushClip;
    static Action<object>? s_popClip;

    internal static readonly Vector4[] KindColours =
    [
        new(0.95f, 0.86f, 0.62f, 0.38f), // Road (warm parchment)
        new(0.95f, 0.30f, 0.22f, 0.62f), // Dangerous
        new(1.00f, 0.84f, 0.22f, 0.90f), // Active caravan route
        new(1.00f, 0.45f, 0.16f, 0.92f), // Active + dangerous
        new(0.88f, 0.46f, 0.98f, 0.85f), // Smuggler route
    ];

    internal static readonly float[] KindThickness =
    [
        1.35f, // Road
        1.70f, // Dangerous
        2.40f, // Active
        2.60f, // ActiveDangerous
        2.00f, // Smuggler
    ];

    public static void Install(Harmony harmony, Assembly game, SupplySettings settings, PzaSwitch? admin, Action<string> log)
    {
        s_settings = settings;
        s_admin = admin;
        s_log = log;
        s_failed = false;

        if (RouteLines.Available)
        {
            log("map routes: drawn by Meitou's own map lines (both map styles)");
            return;
        }

        try
        {
            var worldMap = game.GetType("Meitou.Game.Ui.WorldMap");
            var tab = game.GetType("Meitou.Game.Ui.Hud.OverviewMapTab");
            if (worldMap is null || tab is null)
            {
                log("map routes: no native map tab in this Meitou (caravan markers still active)");
                return;
            }

            // Meitou up to 0.49.1: BuildNativeMarkers(viewport, out imageBounds). 0.50.0 replaced it with
            // BuildNativeFrame(viewport, out imageBounds, icons, labels), called once a frame at the same place in the tab.
            var build = AccessTools.Method(worldMap, "BuildNativeMarkers") ?? AccessTools.Method(worldMap, "BuildNativeFrame");
            var args = build?.GetParameters();
            if (args is null || args.Length < 2 || args[0].Name != "viewport" || args[1].Name != "imageBounds")
            {
                log("map routes: WorldMap.BuildNativeMarkers / BuildNativeFrame not found or changed; route lines off");
                return;
            }

            // Prefer DrawMarkers prefix (draws under town icons & labels while PushClip(viewport) is active).
            var drawMarkers = AccessTools.Method(tab, "DrawMarkers");
            if (drawMarkers is not null && drawMarkers.GetParameters().Length >= 5)
            {
                s_needClip = false;
                harmony.Patch(build, postfix: new HarmonyMethod(typeof(TradeMapLines), nameof(AfterBuild)));
                harmony.Patch(drawMarkers, prefix: new HarmonyMethod(typeof(TradeMapLines), nameof(BeforeDrawMarkers)));
                log("map routes: native World Map tab patched (under markers)");
                return;
            }

            var draw = AccessTools.Method(tab, "Draw");
            if (draw is not null && draw.GetParameters().Length == 4)
            {
                s_needClip = true;
                harmony.Patch(build, postfix: new HarmonyMethod(typeof(TradeMapLines), nameof(AfterBuild)));
                harmony.Patch(draw, postfix: new HarmonyMethod(typeof(TradeMapLines), nameof(AfterDraw)));
                log("map routes: native World Map tab patched (overlay)");
                return;
            }

            log("map routes: OverviewMapTab draw method changed; route lines off");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log($"map routes: patch skipped ({e.GetType().Name}: {e.Message})");
        }
    }

    static void AfterBuild(UiRect viewport, ref UiRect imageBounds)
    {
        if (viewport.Width <= 0 || viewport.Height <= 0 || imageBounds.Width <= 0 || imageBounds.Height <= 0)
        {
            s_view = null;
            return;
        }
        s_view = new UiWorldMapView(imageBounds, viewport, 0, 1f);
    }

    static void BeforeDrawMarkers(object canvas, float s) => DrawRoutes(canvas, s);
    static void AfterDraw(object canvas, float s) => DrawRoutes(canvas, s);

    static void DrawRoutes(object canvas, float s)
    {
        if (s_failed || s_settings is not { Enabled: true, MapRoutes: true } || s_admin?.Off == true) return;
        if (s_view is not { } view) return;
        var snap = TradeMapSource.Shown(s_settings, LedgerRemote.TownsOf(PzaUi.Player));
        if (snap == null || snap.Edges.Length == 0) return;

        try
        {
            if (s_drawLine == null && !BindRenderer(canvas)) return;
            var renderer = s_getRenderer!(canvas);
            if (renderer == null) return;

            float scale = Math.Clamp(float.IsFinite(s) && s > 0 ? s : 1f, 0.5f, 4f);
            var vp = view.Viewport;
            float minX = vp.X - 4f, maxX = vp.X + vp.Width + 4f;
            float minY = vp.Y - 4f, maxY = vp.Y + vp.Height + 4f;

            if (s_needClip) s_pushClip?.Invoke(renderer, vp);
            try
            {
                var edges = snap.Edges;
                var drawLine = s_drawLine!;
                // Draw passive roads first, active and smuggler routes on top so live traffic always pops.
                for (int pass = 0; pass <= (int)TradeRouteKind.Smuggler; pass++)
                {
                    var targetKind = (TradeRouteKind)pass;
                    var colour = KindColours[pass];
                    float thickness = KindThickness[pass] * scale;

                    for (int i = 0; i < edges.Length; i++)
                    {
                        ref readonly var e = ref edges[i];
                        if (TradeMapSnapshot.Classify(e) != targetKind) continue;

                        var p1 = view.WorldToScreen(new Vector2(e.X1, e.Z1));
                        var p2 = view.WorldToScreen(new Vector2(e.X2, e.Z2));

                        if ((p1.X < minX && p2.X < minX) || (p1.X > maxX && p2.X > maxX)
                            || (p1.Y < minY && p2.Y < minY) || (p1.Y > maxY && p2.Y > maxY))
                            continue;

                        drawLine(renderer, p1, p2, thickness, colour);
                    }
                }
            }
            finally
            {
                if (s_needClip) s_popClip?.Invoke(renderer);
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            s_failed = true;
            s_log?.Invoke("map routes off: " + (e.InnerException ?? e).Message);
        }
    }

    static bool BindRenderer(object canvas)
    {
        var canvasType = canvas.GetType();
        var rendererProp = canvasType.GetProperty("Renderer", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (rendererProp == null) throw new MissingMemberException(canvasType.Name, "Renderer");

        var renderer = rendererProp.GetValue(canvas);
        if (renderer == null) return false;

        var rType = renderer.GetType();
        var lineMethod = rType.GetMethod("Line", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null, [typeof(Vector2), typeof(Vector2), typeof(float), typeof(Vector4)], null);
        if (lineMethod == null) throw new MissingMemberException(rType.Name, "Line(Vector2, Vector2, float, Vector4)");

        // Compile fast zero-boxing delegates once.
        var cParam = Expression.Parameter(typeof(object), "c");
        s_getRenderer = Expression.Lambda<Func<object, object?>>(
            Expression.Convert(Expression.Property(Expression.Convert(cParam, canvasType), rendererProp), typeof(object)),
            cParam).Compile();

        var rParam = Expression.Parameter(typeof(object), "r");
        var aParam = Expression.Parameter(typeof(Vector2), "a");
        var bParam = Expression.Parameter(typeof(Vector2), "b");
        var tParam = Expression.Parameter(typeof(float), "t");
        var colParam = Expression.Parameter(typeof(Vector4), "col");
        s_drawLine = Expression.Lambda<Action<object, Vector2, Vector2, float, Vector4>>(
            Expression.Call(Expression.Convert(rParam, rType), lineMethod, aParam, bParam, tParam, colParam),
            rParam, aParam, bParam, tParam, colParam).Compile();

        if (s_needClip)
        {
            var push = rType.GetMethod("PushClip", [typeof(UiRect)]);
            var pop = rType.GetMethod("PopClip", Type.EmptyTypes);
            if (push != null && pop != null)
            {
                var rectParam = Expression.Parameter(typeof(UiRect), "rect");
                s_pushClip = Expression.Lambda<Action<object, UiRect>>(
                    Expression.Call(Expression.Convert(rParam, rType), push, rectParam), rParam, rectParam).Compile();
                s_popClip = Expression.Lambda<Action<object>>(
                    Expression.Call(Expression.Convert(rParam, rType), pop), rParam).Compile();
            }
        }
        return true;
    }
}
