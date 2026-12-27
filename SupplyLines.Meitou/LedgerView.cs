// PZA's Supply Lines for Meitou: what the ledger shows, built on the machine that runs the world. Author: PZA. Licence: GPLv3 or later.
// In single player the window builds it from EconomyApi. In multiplayer the server builds it once a game step and SupplyLines.Net
// sends it to every player as a snapshot extra (Meitou resends it only when its bytes change).
using System.Text;

namespace PZA.SupplyLines.Meitou;

/// <summary>The ledger's header and its six lists, as lines. Immutable.</summary>
public sealed record LedgerView(string Header, IReadOnlyList<string> Shortages, IReadOnlyList<string> Caravans,
    IReadOnlyList<string> Treasuries, IReadOnlyList<string> News, IReadOnlyList<string> Ruins, IReadOnlyList<string> Prices)
{
    public const byte WireVersion = 2;
    /// <summary>The most lines of one list, and characters of one line, that cross the wire.</summary>
    public const int MaxLines = 60, MaxChars = 300;

    public void Write(BinaryWriter w)
    {
        w.Write(WireVersion);
        w.Write(Cut(Header));
        Lines(w, Shortages);
        Lines(w, Caravans);
        Lines(w, Treasuries);
        Lines(w, News);
        Lines(w, Ruins);
        Lines(w, Prices);
    }

    public static LedgerView Read(BinaryReader r)
    {
        byte version = r.ReadByte();
        if (version != WireVersion) throw new InvalidDataException($"ledger version {version}, this build reads {WireVersion}");
        return new(r.ReadString(), Lines(r), Lines(r), Lines(r), Lines(r), Lines(r), Lines(r));
    }

    static string Cut(string s) => s.Length <= MaxChars ? s : s[..(char.IsHighSurrogate(s[MaxChars - 1]) ? MaxChars - 1 : MaxChars)];

    static void Lines(BinaryWriter w, IReadOnlyList<string> lines)
    {
        bool over = lines.Count > MaxLines;
        int shown = over ? MaxLines - 1 : lines.Count;
        w.Write((byte)(over ? MaxLines : shown));
        for (int i = 0; i < shown; i++) w.Write(Cut(lines[i]));
        if (over) w.Write($"... and {lines.Count - shown} more");
    }

    static List<string> Lines(BinaryReader r)
    {
        int n = r.ReadByte();
        if (n > MaxLines) throw new InvalidDataException($"ledger list of {n} lines");
        var lines = new List<string>(n);
        for (int i = 0; i < n; i++) lines.Add(r.ReadString());
        return lines;
    }
}

/// <summary>The view the server publishes: rebuilt when the world has stepped, else the same instance.</summary>
public static class LedgerPublisher
{
    static LedgerView? s_view;
    static (long, double, bool) s_stamp;
    /// <summary>Set by the world's system: an admin has switched Supply Lines off (the ledger's header says so).</summary>
    public static bool SwitchedOff { get; set; }

    public static LedgerView? Current()
    {
        try
        {
            if (!EconomyApi.Active) return s_view = null;
            var (generation, hours) = EconomyApi.Stamp;
            var stamp = (generation, hours, SwitchedOff);
            if (s_view == null || stamp != s_stamp)
            {
                s_stamp = stamp;
                s_view = Ui.SupplyLedgerWindow.Build();
            }
            return s_view;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return s_view;      // a source that throws is stopped for the rest of the game
        }
    }
}
