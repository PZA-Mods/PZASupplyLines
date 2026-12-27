// The admin command: who may, and what the console sends. Author: PZA. Licence: GPLv3 or later.
using Meitou.Simulation;
using PZA.SupplyLines.Meitou;
using Xunit;

namespace PZA.SupplyLines.Tests;

public class AdminTests
{
    [Fact]
    public void OnlyListedIdentitiesAreAdmins()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(path, ["# admins", "key_abc   # the host", "", "steam_7"]);
            Assert.True(PzaAdmin.Listed(path, "key_abc"));
            Assert.True(PzaAdmin.Listed(path, "steam_7"));
            Assert.False(PzaAdmin.Listed(path, "key_ab"));
            Assert.False(PzaAdmin.Listed(path, "# admins"));
            Assert.False(PzaAdmin.Listed(path, ""));
            Assert.False(PzaAdmin.Listed(path, null));
        }
        finally { File.Delete(path); }
        Assert.False(PzaAdmin.Listed(path, "key_abc"));          // no file: no remote admins
    }

    [Fact]
    public void HelpAndStatusStayHereTheRestGoesToTheWorld()
    {
        var sent = new List<SimCommand>();
        ConsoleCall Call(params string[] words) => new(words, 7, sent.Add, []);
        string Run(params string[] words) => PzaAdmin.Console(Call(words), SupplyLinesSystem.AdminSubcommands, "HELP", () => "STATUS");
        Assert.Equal("HELP", Run());
        Assert.Equal("HELP", Run("Help"));
        Assert.Equal("STATUS", Run("status"));
        Assert.Contains("no subcommand", Run("cheat"));
        Assert.Empty(sent);
        Run("stock", "The", "Hub");
        var command = Assert.IsType<PzaAdminCommand>(Assert.Single(sent));
        Assert.Equal("stock The Hub", command.Args);
        Assert.Equal(7, command.Tick);
        Assert.Contains("too long", Run("stock", new string('x', 300)));
        Assert.Single(sent);
    }

    [Fact]
    public void DumpAddsOneJsonLinePerCallInTheRunsOwnFolder()
    {
        var free = new Culture("free", new HashSet<Good>());
        var a = new Node("town:a", PlaceKind.Base, new Profile("F", "F"), free) { Residents = 100 };
        var b = new Node("town:b", PlaceKind.Base, new Profile("F", "F"), free) { Residents = 40, X = 5000, Treasury = double.NaN };
        var w = new SupplyWorld([a, b]) { RngSeed = 3, Roads = new RoadGraph() };
        w.Roads.Add("town:a", "town:b", 40_000, 0);
        foreach (var g in Goods.Food) w.RemoveStock("town:b", Goods.Key(g), 10_000);
        w.AddStock("town:a", Goods.Key(Good.Grain), 100);
        for (int h = 0; h < 48 && w.Caravans.Count == 0; h++) w.Step(1.0);
        Assert.NotEmpty(w.Caravans);
        b.Besieged = true; b.Treasury = double.NaN;
        string dir = Path.Combine(Path.GetTempPath(), "supply-dump-test-" + Guid.NewGuid().ToString("N"));
        string Dump(string? folder, string name) => StateDump.Append(w, id => id, _ => 1.0, 12.5, 99, folder, name);
        try
        {
            Assert.StartsWith("refused", Dump(null, "run"));
            foreach (var bad in new[] { "", "..", "../x", "a/b", "a\\b", "C:x", new string('x', 41) }) Assert.StartsWith("which file", Dump(dir, bad));
            Assert.False(Directory.Exists(dir));
            Assert.StartsWith("dumped 2 places, 1 routes", Dump(dir, "run-1"));
            Dump(dir, "run-1");
            var lines = File.ReadAllLines(Path.Combine(dir, "supply-dump", "run-1.jsonl"));
            Assert.Equal(2, lines.Length);
            using var doc = System.Text.Json.JsonDocument.Parse(lines[1]);
            var r = doc.RootElement;
            Assert.Equal((1, 99L, 12.5), (r.GetProperty("format").GetInt32(), r.GetProperty("tick").GetInt64(), r.GetProperty("hours").GetDouble()));
            Assert.Equal("cut", r.GetProperty("routes")[0].GetProperty("state").GetString());
            Assert.Equal(0, r.GetProperty("places")[1].GetProperty("treasury").GetDouble());
            Assert.True(r.GetProperty("places")[0].GetProperty("goods").GetProperty(Goods.Key(Good.Grain)).GetProperty("cap").GetDouble() > 0);
            Assert.Equal(w.Caravans[0].Id, r.GetProperty("caravans")[0].GetProperty("id").GetInt64());
            Assert.NotEmpty(r.GetProperty("caravans")[0].GetProperty("cargo").EnumerateObject());
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void TheSwitchIsSaved()
    {
        var stream = new MemoryStream();
        new PzaSwitch { Off = true }.Write(stream);
        stream.Position = 0;
        var back = new PzaSwitch();
        back.Read(stream);
        Assert.True(back.Off);
        back.Read(new MemoryStream());
        Assert.False(back.Off);
    }
}
