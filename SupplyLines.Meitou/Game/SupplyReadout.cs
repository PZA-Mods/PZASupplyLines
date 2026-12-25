// PZA's Supply Lines for Meitou: a one-line text readout (F10 menu). Author: PZA. Licence: GPLv3 or later.
namespace PZA.SupplyLines.Meitou.Game;

public static class SupplyReadout
{
    /// <summary>Formats a concise player-facing <c>/supply</c> readout from the live <see cref="EconomyApi"/>.</summary>
    public static string Readout(int top = 5)
    {
        if (!EconomyApi.Active) return "Supply Lines: inactive (no world running)";
        var nodes = EconomyApi.Nodes();
        var caravans = EconomyApi.Caravans();
        int n = Math.Clamp(top, 1, 20);
        var shorts = new List<(string Name, string Id, double Shortage, double Mult)>();
        foreach (var row in nodes)
        {
            string id = row.TryGetValue("Node", out var iv) ? iv?.ToString() ?? "" : "";
            string name = row.TryGetValue("Name", out var nv) ? nv?.ToString() ?? id : id;
            double s = EconomyApi.Shortage(id, "food");
            if (s > 0.01) shorts.Add((name, id, s, EconomyApi.PriceMultiplier(id, "food")));
        }
        shorts.Sort((a, b) => b.Shortage.CompareTo(a.Shortage));
        if (shorts.Count == 0)
            return $"Supply Lines: {nodes.Count} places, {caravans.Count} caravans active; no food shortages";
        var parts = shorts.Take(n).Select(x => $"{x.Name} ({x.Shortage * 100:F0}% short, {x.Mult:F2}x)");
        return $"Supply Lines: {nodes.Count} places, {caravans.Count} caravans; shortest: {string.Join("; ", parts)}";
    }
}
