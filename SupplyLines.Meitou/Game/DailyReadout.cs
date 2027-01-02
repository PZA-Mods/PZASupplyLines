// PZA's Supply Lines for Meitou: daily one-line food shortage readout. Author: PZA. Licence: GPLv3 or later.
namespace PZA.SupplyLines.Meitou.Game;

/// <summary>Formats one plain log line per game day with stock and shortage for the five places most short of food.</summary>
public static class DailyReadout
{
    public const int TopCount = 5;

    public static string Format(SupplyWorld world, IReadOnlyDictionary<string, string> names, int day, double lastStepMs)
    {
        var shortPlaces = new List<(Node Node, double Shortage)>();
        foreach (var n in world.Nodes)
        {
            if (n.Asleep || n.Kind == PlaceKind.Lair || n.Holder.Unpeopled || world.EatsPerDay(n) <= 0) continue;
            if (!n.IsPlayerBase && !n.HasWork && !PlaceBuilder.HasWork(world.Nodes, n.Holder)) continue;
            double sh = world.Shortage(n, "food");
            if (sh > 0.001) shortPlaces.Add((n, sh));
        }

        if (shortPlaces.Count == 0)
            return Strings.DailySummaryNoneShort(day, world.Nodes.Count, world.Caravans.Count, lastStepMs);

        shortPlaces.Sort(static (a, b) =>
        {
            int cmp = b.Shortage.CompareTo(a.Shortage);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Node.Id, b.Node.Id);
        });

        int take = Math.Min(TopCount, shortPlaces.Count);
        var parts = new string[take];
        for (int i = 0; i < take; i++)
        {
            var (n, sh) = shortPlaces[i];
            string name = names.TryGetValue(n.Id, out var label) && label.Length > 0 ? label : n.Id;
            parts[i] = Strings.DailySummaryEntry(name, n.Id, world.AllowedFood(n), world.FoodTarget(n), sh * 100.0);
        }

        return $"{Strings.DailySummaryHeader(day, world.Nodes.Count, world.Caravans.Count, lastStepMs)} {string.Join("; ", parts)}";
    }
}
