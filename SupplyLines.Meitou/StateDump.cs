// PZA's Supply Lines for Meitou: `supply dump <name>` writes the economy's state as one JSON line, for headless test runs. Author: PZA.
// Licence: GPLv3 or later.
using System.Text;
using System.Text.Json;

namespace PZA.SupplyLines.Meitou;

/// <summary>One JSON object per call, appended to <c>&lt;MEITOU_DATA_DIR&gt;/supply-dump/&lt;name&gt;.jsonl</c>. Only a run with its own data
/// folder (that variable set) can write one, and the name is a bare file name, so an admin never picks a path on someone's machine.</summary>
public static class StateDump
{
    public const int Format = 1;
    const int MaxName = 40;

    public static string? PathFor(string? dataDir, string name) =>
        string.IsNullOrWhiteSpace(dataDir) || name.Length is 0 or > MaxName || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            ? null
            : Path.Combine(dataDir, "supply-dump", name + ".jsonl");

    public static string Append(SupplyWorld w, Func<string, string> nameOf, Func<string, double> fed, double gameHours, long tick, string? dataDir, string name)
    {
        if (string.IsNullOrWhiteSpace(dataDir)) return "refused: only in a run with its own data folder (MEITOU_DATA_DIR)";
        if (PathFor(dataDir, name) is not { } path) return $"which file? supply dump <name>: letters, digits, - and _, at most {MaxName}";
        byte[] line = Line(w, nameOf, fed, gameHours, tick);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read)) { file.Write(line); file.WriteByte((byte)'\n'); }
        return $"dumped {w.Nodes.Count} places, {w.Roads?.Edges.Count ?? 0} routes, {w.Caravans.Count} caravans, {w.Events.Count} events to supply-dump/{name}.jsonl";
    }

    /// <summary>The state as one line of UTF-8 JSON, without the line end. Reads only.</summary>
    public static byte[] Line(SupplyWorld w, Func<string, string> nameOf, Func<string, double> fed, double gameHours, long tick)
    {
        using var buffer = new MemoryStream();
        using (var j = new Utf8JsonWriter(buffer))
        {
            void Num(string key, double v) => j.WriteNumber(key, double.IsFinite(v) ? Math.Round(v, 4) : 0);
            j.WriteStartObject();
            j.WriteNumber("format", Format);
            j.WriteNumber("tick", tick);
            Num("hours", gameHours);
            Num("supply_hours", w.Hours);
            j.WriteStartArray("places");
            foreach (var n in w.Nodes)
            {
                j.WriteStartObject();
                j.WriteString("id", n.Id);
                j.WriteString("name", nameOf(n.Id));
                j.WriteString("kind", n.Kind.ToString().ToLowerInvariant());
                j.WriteString("holder", n.Holder.Faction ?? "");
                Num("x", n.X); Num("z", n.Z);
                j.WriteNumber("residents", n.Residents);
                j.WriteNumber("soldiers", n.Soldiers);
                j.WriteBoolean("besieged", n.Besieged);
                j.WriteBoolean("asleep", n.Asleep);
                Num("treasury", n.Treasury);
                Num("fed", fed(n.Id));
                Num("food", w.AllowedFood(n));
                Num("food_need_day", w.FoodNeed(n));
                Num("food_days", w.FoodDays(n));
                Num("food_shortage", w.Shortage(n, "food"));
                j.WriteStartObject("goods");
                foreach (var g in Goods.All)
                {
                    double cap = w.Cap(n, g);
                    if (cap <= 0 && n.Stock[(int)g] <= 0) continue;
                    j.WriteStartObject(Goods.Key(g));
                    Num("stock", n.Stock[(int)g]); Num("cap", cap);
                    Num("price", w.PriceMultiplier(n, g)); Num("shortage", w.Shortage(n, Goods.Key(g)));
                    j.WriteEndObject();
                }
                j.WriteEndObject();
                j.WriteEndObject();
            }
            j.WriteEndArray();
            j.WriteStartArray("routes");
            if (w.Roads is { } roads)
                foreach (var e in roads.Edges)
                {
                    double risk = roads.Risk(e, w.Cfg);
                    bool cut = w.Find(e.From) is not { Besieged: false } || w.Find(e.To) is not { Besieged: false };
                    j.WriteStartObject();
                    j.WriteString("from", e.From); j.WriteString("to", e.To);
                    j.WriteString("state", cut ? "cut" : risk >= TradeMapSnapshot.HighRiskThreshold ? "dangerous" : "open");
                    Num("risk", risk);
                    j.WriteBoolean("overland", e.Overland);
                    j.WriteEndObject();
                }
            j.WriteEndArray();
            j.WriteStartArray("caravans");
            foreach (var c in w.Caravans)
            {
                var (x, z) = w.CaravanPosition(c);
                j.WriteStartObject();
                j.WriteNumber("id", c.Id);
                j.WriteString("owner", c.Faction);
                Num("x", x); Num("z", z);
                j.WriteString("from", c.From); j.WriteString("to", c.To);
                j.WriteStartObject("cargo");
                foreach (var g in Goods.All) if (c.Carried(g) > 0) Num(Goods.Key(g), c.Carried(g));
                j.WriteEndObject();
                Num("escort", c.Escort);
                j.WriteBoolean("returning", c.Returning);
                j.WriteBoolean("smuggler", c.Smuggler);
                j.WriteBoolean("loot", c.Loot);
                j.WriteBoolean("rich", c.Treasure);
                j.WriteEndObject();
            }
            j.WriteEndArray();
            j.WriteStartArray("events");                                  // the last 300, by seq: the reader keeps those it has not seen
            foreach (var e in w.Events)
            {
                j.WriteStartObject();
                j.WriteNumber("seq", e.Seq);
                Num("hours", e.Hours);
                j.WriteString("key", e.Key);
                j.WriteString("node", e.Node); j.WriteString("other", e.OtherNode);
                j.WriteString("faction", e.Faction);
                j.WriteString("good", e.GoodKey);
                Num("amount", e.Amount);
                j.WriteEndObject();
            }
            j.WriteEndArray();
            j.WriteEndObject();
        }
        return buffer.ToArray();
    }
}
