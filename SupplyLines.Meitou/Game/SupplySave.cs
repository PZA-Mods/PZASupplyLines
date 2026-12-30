// PZA's Supply Lines for Meitou: save/load wrapper with cap and clean reseed on corrupt data. Author: PZA. Licence: GPLv3 or later.
namespace PZA.SupplyLines.Meitou.Game;

/// <summary>
/// Reads and writes <see cref="SupplyWorld"/> through <c>IModSaveData</c>. A section the core refuses logs one line and reseeds;
/// it never crashes the game.
/// </summary>
public static class SupplySave
{
    /// <summary>Upper bound on a single saved Supply Lines section (32 MiB) so a damaged stream cannot exhaust memory.</summary>
    public const int MaxBytes = 32 * 1024 * 1024;

    /// <summary>Reads bytes from <paramref name="stream"/> up to <see cref="MaxBytes"/>; returns null if the stream exceeds the cap.</summary>
    public static byte[]? Capture(Stream stream)
    {
        using var ms = new MemoryStream();
        var buf = new byte[8192];
        int total = 0;
        int read;
        while ((read = stream.Read(buf, 0, buf.Length)) > 0)
        {
            total += read;
            if (total > MaxBytes) return null;
            ms.Write(buf, 0, read);
        }
        return ms.ToArray();
    }

    public static void Write(SupplyWorld world, Stream stream) => world.Write(stream);

    /// <summary>0.10.4: applies the refugees section (its own save entry, <see cref="RefugeeSaveSystem"/>). A refused section logs one line
    /// and starts with nobody away; the world is untouched.</summary>
    public static bool TryLoadRefugees(Refugees refugees, byte[]? bytes, Action<string>? log)
    {
        refugees.Reset();
        if (bytes == null || bytes.Length == 0) return false;
        try
        {
            using var ms = new MemoryStream(bytes, writable: false);
            refugees.Read(ms);
            return true;
        }
        catch (InvalidDataException e)
        {
            refugees.Reset();
            log?.Invoke(Strings.SaveRefused("refugees: " + e.Message));
            return false;
        }
    }

    /// <summary>0.13.0: applies the rich caravan's section (<see cref="TreasureSaveSystem"/>); a refused one logs one line and starts with none.</summary>
    public static bool TryLoadTreasure(TreasureRuns runs, byte[]? bytes, Action<string>? log)
    {
        runs.Reset();
        if (bytes == null || bytes.Length == 0) return false;
        try
        {
            using var ms = new MemoryStream(bytes, writable: false);
            runs.Read(ms);
            return true;
        }
        catch (InvalidDataException e)
        {
            runs.Reset();
            log?.Invoke($"saved rich caravan could not be read ({e.Message}): starting with none");
            return false;
        }
    }

    /// <summary>0.19.0: the starving towns (<see cref="FamineSaveSystem"/>); a missing or refused section starts every town as fed.</summary>
    public static bool TryLoadFamine(FamineStore store, byte[]? bytes, Action<string>? log)
    {
        store.Homes.Reset();
        store.Fed.Reset();
        if (bytes == null || bytes.Length == 0) return false;
        try
        {
            using var ms = new MemoryStream(bytes, writable: false);
            store.Homes.Read(ms, store.Fed);
            return true;
        }
        catch (InvalidDataException e)
        {
            log?.Invoke($"saved starving towns could not be read ({e.Message}): every town starts as fed");
            return false;
        }
    }

    /// <summary>0.17.0: a missing or damaged section only means no tips.</summary>
    public static bool TryLoadTips(CaravanTips tips, byte[]? bytes, Action<string>? log)
    {
        tips.Reset();
        if (bytes == null || bytes.Length == 0) return false;
        try
        {
            using var ms = new MemoryStream(bytes, writable: false);
            tips.Read(ms);
            return true;
        }
        catch (InvalidDataException e)
        {
            tips.Reset();
            log?.Invoke($"saved caravan tips could not be read ({e.Message}): starting with none");
            return false;
        }
    }

    /// <summary>0.14.0: applies the towns' prosperity (<see cref="ProsperitySaveSystem"/>); a refused one logs one line and starts at "steady".</summary>
    public static bool TryLoadProsperity(Prosperity towns, byte[]? bytes, Action<string>? log)
    {
        towns.Reset();
        if (bytes == null || bytes.Length == 0) return false;
        try
        {
            using var ms = new MemoryStream(bytes, writable: false);
            towns.Read(ms);
            return true;
        }
        catch (InvalidDataException e)
        {
            towns.Reset();
            log?.Invoke($"saved prosperity could not be read ({e.Message}): every town starts at steady");
            return false;
        }
    }

    /// <summary>
    /// Applies <paramref name="pendingBytes"/> to <paramref name="world"/>. Returns true on a clean load; on any refusal
    /// (<see cref="InvalidDataException"/> or oversized capture), logs one line, reseeds to day one, and returns false.
    /// </summary>
    public static bool TryLoad(SupplyWorld world, byte[]? pendingBytes, bool captureOverflow, Action<string>? log)
    {
        if (captureOverflow)
        {
            log?.Invoke(Strings.SaveRefused($"section exceeds {MaxBytes} bytes"));
            world.Seed();
            return false;
        }
        if (pendingBytes == null) return false;
        try
        {
            using var ms = new MemoryStream(pendingBytes, writable: false);
            world.Read(ms);
            return true;
        }
        catch (InvalidDataException e)
        {
            log?.Invoke(Strings.SaveRefused(e.Message));
            world.Seed();
            return false;
        }
    }
}
