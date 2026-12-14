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
