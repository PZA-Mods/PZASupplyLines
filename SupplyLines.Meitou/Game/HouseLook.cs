// PZA's Supply Lines for Meitou: draws standing town houses run-down (worn walls and roof). Drawing only: the world, the save, doors, people and
// paths are not touched. Author: PZA. Licence: GPLv3 or later.
using System.Collections.Concurrent;
using System.Reflection;
using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.World;
using Meitou.Game.Rendering.Objects;
using Meitou.Modding;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>
/// The engine lays a building out part by part and gives each part its MATERIAL_SPEC (<see cref="WorldObjectLayout"/>). For a run-down house the
/// parts get a worn copy of the same material instead, so every house type works and nothing but the picture changes. A house already on screen is
/// given to the renderer again as it stands there now (the level's, or a repaired or bought one), which swaps its parts in place; one laid out
/// later comes out worn by itself. Members newer than the engine this mod is built against are looked up by name.
/// </summary>
public static class HouseLook
{
    /// <summary>The run-down houses, by building key (read by the renderer's workers).</summary>
    static readonly ConcurrentDictionary<string, byte> s_worn = new(StringComparer.Ordinal);
    /// <summary>Material string id -> (field, texture path).</summary>
    static readonly Dictionary<string, List<(string Field, string Path)>> s_textures = new(StringComparer.Ordinal);
    static readonly ConcurrentDictionary<string, GameRecord?> s_copies = new(StringComparer.Ordinal);
    /// <summary>What each run-down house's last layout did: parts given a worn material, parts without one (by material).</summary>
    static readonly ConcurrentDictionary<string, string> s_laid = new(StringComparer.Ordinal);
    /// <summary>Houses to give to the renderer again, a few a frame.</summary>
    static readonly Queue<string> s_again = new();
    const int AFrame = 2, EveryFrames = 20;
    /// <summary>The mod's name in the game (its .mod file). Record paths name a mod by it; a Workshop copy's folder is only the item number.</summary>
    const string ModName = "PZASupplyLines";

    static Action<string> s_log = _ => { };
    static Func<FamineView> s_wanted = () => FamineView.None;
    static FamineView s_shown = FamineView.None;
    static MethodInfo? s_fields, s_local;
    static FieldInfo? s_objects, s_runtime, s_lock;
    static object? s_levels;
    static Dictionary<string, BuildingPlacement> s_placed = new(StringComparer.Ordinal);
    static string s_state = "not installed";
    static int s_frame;

    /// <param name="wanted">The homes to draw run-down on this machine, asked for a few times a second.</param>
    public static void Install(ModContext context, Func<FamineView> wanted)
    {
        (s_log, s_wanted) = (context.Log, wanted);
        try
        {
            string list = Path.Combine(context.Folder, "shabby", "shabby.tsv");
            if (!File.Exists(list)) throw new FileNotFoundException("no worn textures in the mod's folder");
            const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            s_fields = typeof(GameRecord).GetMethod("ToFcsRecord", Type.EmptyTypes);
            s_local = typeof(GameRecord).GetMethod("Local", [typeof(FcsRecord), typeof(string)]);
            s_objects = typeof(WorldObjectRenderer).GetField("_objects", All);
            s_runtime = s_objects?.FieldType.GetField("_runtime", All);
            s_lock = s_objects?.FieldType.GetField("_runtimeLock", All);
            if (s_fields is null || s_local is null || s_runtime?.FieldType != typeof(Dictionary<string, BuildingPlacement>) || s_lock is null)
                throw new MissingMemberException("a drawing call this Meitou does not have");
            foreach (string line in File.ReadLines(list))
                if (line.Split('\t') is [var id, var field, var file])
                {
                    if (!s_textures.TryGetValue(id, out var textures)) s_textures[id] = textures = [];
                    textures.Add((field, $@".\mods\{ModName}\shabby\{file}"));
                }
            var layout = typeof(WorldObjectLayout).GetMethods().Single(m => m.Name == nameof(WorldObjectLayout.Building) && m.GetParameters().Length == 8);
            var frame = AccessTools.Method(typeof(WorldObjectRenderer), "Update", [typeof(System.Numerics.Vector3)])
                ?? throw new MissingMemberException("no renderer update this mod knows");
            context.Harmony.Patch(layout, postfix: new HarmonyMethod(typeof(HouseLook), nameof(LaidOut)));
            context.Harmony.Patch(frame, prefix: new HarmonyMethod(typeof(HouseLook), nameof(Frame)));
            s_state = "ready";
        }
        catch (Exception e) when (e is not OutOfMemoryException) { s_state = $"off: {e.Message}"; }
        s_log($"house look: {s_state}, {s_textures.Count} worn materials");
    }

    public static string State() => $"{s_state}, {s_worn.Count} homes run-down here";
    public static string Laid() => string.Join("; ", s_worn.Keys.Order(StringComparer.Ordinal).Select(k => $"{k}: {s_laid.GetValueOrDefault(k, "not laid out")}"));

    /// <summary>The layout just made: a run-down house's own parts get the worn copy of their material.</summary>
    static void LaidOut(BuildingState? state, List<PlacedMesh> __result)
    {
        if (s_worn.IsEmpty || state is not { Destroyed: false, Identity: { } key } || !s_worn.ContainsKey(key)) return;
        int worn = 0;
        var other = new SortedDictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < __result.Count; i++)
        {
            if (__result[i].Material is not { } spec) continue;
            if (s_copies.GetOrAdd(spec.StringId, _ => Worn(spec)) is { } copy)
            {
                __result[i] = __result[i] with { Material = copy };
                worn++;
            }
            else other[$"{spec.Name} ({spec.StringId})"] = other.GetValueOrDefault($"{spec.Name} ({spec.StringId})") + 1;
        }
        s_laid[key] = $"{worn} of {__result.Count} parts worn" + (other.Count == 0 ? "" : ", as they were: " + string.Join(", ", other.Select(o => $"{o.Value}x {o.Key}")));
    }

    /// <summary>A copy of the material with the worn textures; null when there are none for it.</summary>
    static GameRecord? Worn(GameRecord spec)
    {
        if (!s_textures.TryGetValue(spec.StringId, out var textures)) return null;
        var fields = (FcsRecord)s_fields!.Invoke(spec, null)!;
        var copy = new FcsRecord { RecordType = fields.RecordType, Name = fields.Name + " (worn)", StringId = "pza-worn:" + fields.StringId };
        foreach (var (k, v) in fields.Bools) copy.Bools[k] = v;
        foreach (var (k, v) in fields.Floats) copy.Floats[k] = v;
        foreach (var (k, v) in fields.Ints) copy.Ints[k] = v;
        foreach (var (k, v) in fields.Strings) copy.Strings[k] = v;
        foreach (var (k, v) in fields.Filenames) copy.Filenames[k] = v;
        foreach (var (field, path) in textures) copy.Filenames[field] = path;
        copy.Floats["specular mult"] = fields.Floats.GetValueOrDefault("specular mult", 1) * 0.4f;     // dust and soot do not shine
        return (GameRecord)s_local!.Invoke(null, [copy, "PZASupplyLines.mod"])!;
    }

    /// <summary>Once a frame, where the engine itself changes the drawing: a few times a second the wanted homes are compared with the drawn ones,
    /// and what changed is drawn again, a few a frame.</summary>
    static void Frame(WorldObjectRenderer __instance)
    {
        if (s_again.Count == 0 && ++s_frame % EveryFrames != 0) return;
        try
        {
            if (s_wanted() is { } wanted && !ReferenceEquals(wanted, s_shown))
            {
                s_shown = wanted;
                var now = wanted.Keys.ToHashSet(StringComparer.Ordinal);
                foreach (string key in s_worn.Keys)
                    if (!now.Contains(key) && s_worn.TryRemove(key, out _)) { s_laid.TryRemove(key, out _); s_again.Enqueue(key); }
                foreach (string key in now)
                    if (s_worn.TryAdd(key, 0)) s_again.Enqueue(key);
                if (s_again.Count > 0) s_log($"house look: {s_worn.Count} homes run-down, {s_again.Count} to draw again");
            }
            for (int i = 0; i < AFrame && s_again.TryDequeue(out var key); i++) Again(__instance, key);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            s_again.Clear();
            s_log($"house look: failed: {(e as TargetInvocationException)?.InnerException ?? e}");
        }
    }

    /// <summary>Gives the house to the renderer again as it stands now. A ruin, or a house this level data lacks, is left alone.</summary>
    static void Again(WorldObjectRenderer renderer, string key)
    {
        object objects = s_objects!.GetValue(renderer)!;
        BuildingPlacement? placement;
        lock (s_lock!.GetValue(objects)!) ((Dictionary<string, BuildingPlacement>)s_runtime!.GetValue(objects)!).TryGetValue(key, out placement);
        if (placement is null)
        {
            var levels = (WorldLevelData)AccessTools.Property(objects.GetType(), "Levels").GetValue(objects)!;
            if (!ReferenceEquals(levels, s_levels))
            {
                var placed = new Dictionary<string, BuildingPlacement>(StringComparer.Ordinal);
                foreach (var b in levels.Buildings()) placed.TryAdd(b.Key, b);
                (s_levels, s_placed) = (levels, placed);
            }
            if (!s_placed.TryGetValue(key, out placement)) return;
        }
        if (placement.DestroyedOverride != true && placement.BuildingId.Length > 0) renderer.AddRuntime(placement with { DestroyedOverride = false });
    }
}
