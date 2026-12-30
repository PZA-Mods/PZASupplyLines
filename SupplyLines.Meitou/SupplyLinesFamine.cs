// PZA's Supply Lines for Meitou: starving towns look run-down (0.19.0, setting off by default). The rule is SupplyLines.Core/FamineHomes.cs, the
// drawing Game/HouseLook.cs. Author: PZA. Licence: GPLv3 or later.
using System.Globalization;
using Meitou.Simulation;
using PZA.SupplyLines.Meitou.Game;

namespace PZA.SupplyLines.Meitou;

/// <summary>The run-down homes of the world that runs here; in a joined game the server's come with the snapshot.</summary>
public static class FaminePublisher
{
    public static FamineView Current { get; internal set; } = FamineView.None;
}

public sealed partial class SupplyLinesSystem
{
    /// <summary>The run-down homes and the towns' fed shares, shared with <see cref="FamineSaveSystem"/>.</summary>
    public FamineStore FamineStore { get; init; } = new();
    FamineHomes Famine => FamineStore.Homes;
    TownFed _townFed => FamineStore.Fed;
    EngineHomes? _homes;
    long _famineShown = -2;
    /// <summary>`supply famine`: fed shares an admin set for the look alone; not saved.</summary>
    readonly Dictionary<string, double> _famineSet = new(StringComparer.Ordinal);

    bool FamineOn => settings.Enabled && admin?.Off != true && !_failed && settings.StarvingLook;

    void StartFamine(World world, bool loaded)
    {
        SupplySave.TryLoadFamine(FamineStore, loaded ? FamineStore.Pending : null, log);
        FamineStore.Pending = null;
        FamineStore.Started = true;
        _famineSet.Clear();
        _homes = new EngineHomes(world, data, _siteNodeIds);
        if (Famine.Count > 0) log($"famine: {Famine.Summary()}");
    }

    double FedForLook(string id) => _famineSet.TryGetValue(id, out double set) ? set : _townFed.Fed(id);

    void FamineHour(int hours)
    {
        if (_world == null || _homes == null) return;
        if (!settings.StarvingLook) { Famine.Reset(); return; }
        long worn = Famine.Worn, cleared = Famine.Cleared;
        _homes.Refresh();
        Famine.Step(_world, FedForLook, _homes, hours);
        if (settings.DailyLog && (Famine.Worn != worn || Famine.Cleared != cleared)) log($"famine: {Famine.Summary()}");
    }

    /// <summary>Every slow tick: what is drawn follows the list, and nothing is drawn run-down while the rule is off.</summary>
    void ShowFamine()
    {
        long version = FamineOn && _world != null ? Famine.Version : -1;
        if (version == _famineShown) return;
        _famineShown = version;
        FaminePublisher.Current = version < 0 || Famine.Count == 0 ? FamineView.None : new FamineView(Famine.All());
    }

    /// <summary>`supply famine [place [fed share 0 to 1 [days] | off]]`.</summary>
    string FamineCommand(SupplyWorld w, string rest)
    {
        string on = settings.StarvingLook ? "" : "the setting \"Starving towns look run-down\" is off; ";
        if (rest.Length == 0)
        {
            var hungry = w.Nodes.Where(n => FamineHomes.Applies(w, n) && FedForLook(n.Id) < FamineHomes.Hungry).OrderBy(n => FedForLook(n.Id)).Take(12);
            return on + Famine.Summary() + "; hungry: " + string.Join(", ", hungry.Select(n => $"{NameOf(n.Id)} {FedForLook(n.Id):P0} fed")) + "; drawing: " + HouseLook.State();
        }

        var words = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        int days = 0;
        double? share = null;
        bool off = words[^1].Equals("off", StringComparison.OrdinalIgnoreCase);
        if (off) words.RemoveAt(words.Count - 1);
        else
        {
            var numbers = new List<double>();
            while (words.Count > 1 && numbers.Count < 2 && double.TryParse(words[^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            {
                numbers.Insert(0, v);
                words.RemoveAt(words.Count - 1);
            }
            if (numbers.Count > 0) share = numbers[0];
            if (numbers.Count > 1) days = (int)Math.Clamp(numbers[1], 0, 60);
        }
        string place = string.Join(' ', words);
        if ((w.Find(place)?.Id ?? Find(w, place)) is not { } id || w.Find(id) is not { } n || _homes is not { } homes) return $"no place named '{place}'";
        if (share is { } s && !(s >= 0 && s <= 1)) return "the fed share goes from 0 (nothing to eat) to 1";
        if (!FamineHomes.Applies(w, n)) return $"{NameOf(id)} never looks starved: not a lived-in town that feeds itself";
        if (off) _famineSet.Remove(id);
        else if (share is { } set) _famineSet[id] = set;
        homes.Refresh();
        if (days > 0 && settings.StarvingLook) Famine.StepTown(id, FedForLook(id), homes, days * 24);
        return $"{on}{NameOf(id)}: {FedForLook(id):P0} fed{(_famineSet.ContainsKey(id) ? " (set by an admin, for the look only)" : "")}, " +
               $"{Famine.Of(id).Count} of {homes.Homes(id).Count} homes run-down (a town of {homes.Houses(id)} houses): {string.Join(" ", Famine.Of(id))}";
    }
}
