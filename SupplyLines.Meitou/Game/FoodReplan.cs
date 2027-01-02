// PZA's Supply Lines for Meitou: who grows food for whom, worked out again when a town changes hands. Author: PZA. Licence: GPLv3 or later.
using Meitou.Simulation.Population;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>What one replan did, for the log and the tests.</summary>
public readonly record struct ReplanResult(int Changed, int FedTowns, int Sources, int CutOff, int OnlyAfterReload);

/// <summary>
/// 0.20.0: before, the food plan (<see cref="PlaceBuilder.BuildNodes"/>) was made only when a world started, so a taken farm went on growing
/// for its old owner's towns until the next load. Now it is made again in the hour a place changes hands, by the same code a load runs, so
/// play and a save loaded at that moment agree. Stores, money and hunger stay as they are.
/// </summary>
public static class FoodReplan
{
    /// <summary>Plans again from the game's towns as they are now, with the holders Supply Lines follows (Dustlife's war) in place of the game's.</summary>
    public static ReplanResult Run(PopulationData data, ItemCatalog catalog, IReadOnlySet<string> fauna, SupplyWorld world, Refugees? refugees,
        Func<List<Node>, Func<Node, Node, bool>>? reach, PlaceReader.ReadCache? cache = null, FactionProfileResolver? profiles = null)
    {
        profiles ??= FactionProfileResolver.For(data);
        var specs = WithHolders(PlaceReader.Read(data, catalog, cache, profiles).Specs, world, fauna.Contains, profiles);
        return Apply(world, PlaceBuilder.BuildNodes(specs, world.Cfg, reach), refugees);
    }

    /// <summary>The specs, with <paramref name="world"/>'s holder and culture where it follows another holder than the game's.</summary>
    public static List<PlaceSpec> WithHolders(IEnumerable<PlaceSpec> specs, SupplyWorld world, Func<string, bool> isFauna,
        FactionProfileResolver? profiles = null)
    {
        var list = new List<PlaceSpec>();
        foreach (var s in specs)
        {
            string ours = world.Find($"town:{s.InstanceId}") is { } n ? n.Holder.Faction ?? "" : s.HolderFaction ?? "";
            if (string.Equals(ours, s.HolderFaction ?? "", StringComparison.Ordinal)) { list.Add(s); continue; }
            string? holder = ours.Length == 0 ? null : ours;
            bool fauna = holder != null && isFauna(holder);
            list.Add(s with
            {
                HolderFaction = holder,
                HolderIsFauna = fauna,
                HolderProfile = profiles?.Resolve(holder, fauna) ?? SupplyLore.ProfileOf(holder, fauna),
                Culture = world.Find($"town:{s.InstanceId}")!.Culture,
                Taken = true,
            });
        }
        return list;
    }

    /// <summary>Puts the plan of <paramref name="fresh"/> on the live places. A place the plan no longer has makes nothing until it is held again;
    /// player bases are not in the plan and stay as they are.</summary>
    public static ReplanResult Apply(SupplyWorld world, IReadOnlyList<Node> fresh, Refugees? refugees = null)
    {
        int changed = 0, absent = 0;
        var people = new Dictionary<string, int>(StringComparer.Ordinal);
        var planned = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in fresh)
        {
            if (world.Find(f.Id) is not { } n) { absent++; continue; }
            if (n.IsPlayerBase) continue;
            planned.Add(f.Id);
            bool rebuilt = n.Kind == PlaceKind.Resource && f.Kind == PlaceKind.Territory;      // a ruin its holder settled again stays a settlement
            if (rebuilt)
            {
                f.Make[(int)Good.Materials] = Math.Max(f.Make[(int)Good.Materials], 0.5);
                f.Residents = Math.Max(f.Residents, RuinRebuilder.RebuiltPeople);
            }
            if (!f.Make.AsSpan().SequenceEqual(n.Make) || f.Feeds != n.Feeds || f.Smithy != n.Smithy) changed++;
            f.Make.CopyTo(n.Make, 0);
            n.Feeds = f.Feeds;
            n.Smithy = f.Smithy;
            n.Workless = f.Workless;
            if (!rebuilt) n.Kind = f.Kind;
            n.Holder = f.Holder;
            n.Culture = f.Culture;
            n.Soldiers = f.Soldiers;
            people[f.Id] = f.Residents;
        }
        foreach (var n in world.Nodes)                                       // an animal den nobody holds: a load leaves it out
        {
            if (n.IsPlayerBase || planned.Contains(n.Id)) continue;
            if (n.HasWork) changed++;
            Array.Clear(n.Make);
            n.Feeds = 0;
            n.Smithy = 0;
            n.Workless = true;
        }
        if (refugees != null) refugees.Rebase(world, people);
        else foreach (var (id, count) in people) world.Find(id)!.Residents = count;
        return new ReplanResult(changed, PlaceBuilder.LastFedTowns, PlaceBuilder.LastSources, PlaceBuilder.LastCutOff, absent);
    }
}
