// PZA's Supply Lines for Meitou: the caravan squad that takes its town's faction (0.13.5). Author: PZA. Licence: GPLv3 or later.
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Modding;

namespace PZA.SupplyLines.Meitou;

/// <summary>
/// A squad template's own faction wins over the faction a mod spawns it for, and the vanilla caravan's is the Traders Guild: every caravan of
/// ours walked as theirs. This copy has none, so its people belong to the faction that sent it. Made from the loaded record, so other mods'
/// changes to the vanilla caravan carry over.
/// </summary>
public static class CaravanRecord
{
    public const string Vanilla = "1161-gamedata.base";
    public const string Own = "2-PZASupplyLines.mod";
    public const string Name = "Supply Lines caravan";

    /// <summary>The lists left out: the owner, and the world state (Longen alive) that belongs to the Traders Guild's own caravans.</summary>
    static readonly string[] Dropped = ["faction", "world state"];

    public static void Fill(GameRecord from, FcsRecord to)
    {
        foreach (var (k, v) in from.Bools) to.Bools[k] = v;
        foreach (var (k, v) in from.Floats) to.Floats[k] = v;
        foreach (var (k, v) in from.Ints) to.Ints[k] = v;
        foreach (var (k, v) in from.Strings) to.Strings[k] = v;
        foreach (var (k, v) in from.Filenames) to.Filenames[k] = v;
        foreach (string list in from.ReferenceLists)
            if (!Dropped.Contains(list))
                to.References[list] = [.. from.GetReferences(list).Select(r => new FcsReference(r.TargetStringId, r.Values.Value0, r.Values.Value1, r.Values.Value2))];
    }

    /// <summary>Data phase. A throw here would leave the whole mod out, so a missing record only means the old caravan.</summary>
    public static void Add(ModDataContext context)
    {
        if (context.Data.Find(Own) is not null || context.Data.Find(Vanilla) is not { Type: FcsRecordType.SquadTemplate } vanilla) return;
        Fill(vanilla, context.Add(Own, FcsRecordType.SquadTemplate, Name));
    }
}
