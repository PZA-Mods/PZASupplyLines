// PZA's Supply Lines for Meitou: the rich caravan and its stolen route in the running world (0.13.0). Author: PZA. Licence: GPLv3 or later.
using Meitou.Simulation;
using PZA.SupplyLines.Meitou.Game;

namespace PZA.SupplyLines.Meitou;

public sealed partial class SupplyLinesSystem
{
    const int CarriedTicks = 60;

    public TreasureStore TreasureStore { get; init; } = new();
    TreasureRuns Treasure => TreasureStore.Runs;
    EngineTreasure? _treasureHost;
    long _nextCarriedTick, _nextSteerTick;

    void StartTreasure(World world, bool loaded)
    {
        SupplySave.TryLoadTreasure(Treasure, loaded ? TreasureStore.Pending : null, log);
        TreasureStore.Pending = null;
        TreasureStore.Started = true;
        Treasure.Reapply(_world!);
        _nextCarriedTick = _nextSteerTick = 0;
        var near = _shelfHost;
        _treasureHost = _catalog == null || near == null ? null : new EngineTreasure(world, data, _catalog, near.PlayerNear);
        if (_treasureHost is { HasMap: false }) log("rich caravans off: the stolen route's item is missing (PZASupplyLines.mod is not loaded)");
        if (Treasure.State != TreasureState.None) log(Treasure.Summary());
    }

    /// <summary>Once a game hour, after the world step and the live squads.</summary>
    void HourTreasure(World world)
    {
        if (_world == null || _treasureHost is not { HasMap: true } host) return;
        var before = Treasure.State;
        Treasure.Step(_world, settings.RichCaravans);
        host.Stock(settings.RichCaravans && Treasure.OnSale);
        if (Treasure.State != before) log($"{Treasure.Summary()}; {host.LastStock.Holding} of {host.LastStock.Shops} thief shops hold the route");
        TellEnded(world);
    }

    /// <summary>Every second or so: has a player got hold of the route, and are the live caravan's bags packed.</summary>
    void WatchTreasure(World world)
    {
        if (_world == null || _treasureHost is not { HasMap: true } host || world.Tick < _nextCarriedTick) return;
        _nextCarriedTick = world.Tick + CarriedTicks;
        if (host.TakeCarried())
        {
            bool found = Treasure.Reveal(_world);
            string say = found ? Strings.RouteFound(NameOf(Treasure.From), NameOf(Treasure.To), Treasure.State == TreasureState.Loading ? Treasure.DepartHour - _world.Hours : 0)
                : Treasure.Known ? Strings.RouteKnown : Strings.RouteStale;
            world.Post(say);
            log(say);
            if (found) { host.Stock(false); PublishMapSnapshot(); }
        }
        if (Treasure is { State: TreasureState.OnRoad, Packed: false } && _caravanSquads?.ActiveSquads.TryGetValue(Treasure.CaravanId, out int platoon) == true
            && host.Pack(platoon, Treasure.Purse, Treasure.Good, Treasure.Cargo) is { } cats)
        {
            Treasure.Packed = true;
            log($"rich caravan {Treasure.Number}: the live squad carries {cats} of {Treasure.Purse:F0} cats, with {_caravanSquads.Guards.Count} guard squads");
        }
    }

    void TellEnded(World world)
    {
        foreach (var e in Treasure.TakeEnded())
        {
            string say = Strings.RichCaravanEnded(e.End, NameOf(e.From), NameOf(e.To));
            log(say);
            if (e.WasKnown) world.Post(say);
        }
    }

    /// <summary><c>supply treasure [now|go|give]</c>.</summary>
    string TreasureCommand(SupplyWorld w, string what)
    {
        if (_treasureHost is not { HasMap: true } host) return "off: the stolen route's item is missing";
        switch (what.Trim().ToLowerInvariant())
        {
            case "now":
                if (!Treasure.TryPlan(w)) return Treasure.State != TreasureState.None ? "one is under way already" : "no town can send one now";
                host.Stock(Treasure.OnSale);
                break;
            case "go":
                if (!Treasure.LeaveNow(w)) return "none is loading";
                Treasure.Step(w, settings.RichCaravans);
                host.Stock(false);
                break;
            case "give":
                return host.GiveCopy() ? "a stolen route is in your bag" : "no room";
        }
        return $"{Treasure.Summary()}; {host.LastStock.Holding} of {host.LastStock.Shops} thief shops hold the route";
    }
}
