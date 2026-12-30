// PZA's Supply Lines for Meitou: traders' word of caravans bound for undiscovered places (0.17.0), also said by locals asked for news (0.17.1). Author: PZA. Licence: GPLv3 or later.
using Meitou.Simulation;
using Meitou.Simulation.Player;
using PZA.SupplyLines.Meitou.Game;

namespace PZA.SupplyLines.Meitou;

public sealed partial class SupplyLinesSystem
{
    public TipsStore TipsStore { get; init; } = new();
    CaravanTips Tips => TipsStore.Tips;
    readonly Dictionary<string, int> _siteOf = new(StringComparer.Ordinal);
    readonly List<string> _tipsToTell = [];

    void StartTips(bool loaded)
    {
        SupplySave.TryLoadTips(Tips, loaded ? TipsStore.Pending : null, log);
        TipsStore.Pending = null;
        TipsStore.Started = true;
        _tipsToTell.Clear();
        _siteOf.Clear();
        for (int i = 0; i < _siteNodeIds.Length; i++)
            if (_siteNodeIds[i].Length > 0) _siteOf.TryAdd(_siteNodeIds[i], i);
    }

    /// <summary>A place's index in the game's towns, or -1 (a player's base: always known).</summary>
    int SiteOf(string node) => _siteOf.TryGetValue(node, out int i) ? i : -1;

    /// <summary>A player traded in a town: its traders may know of a caravan. Told on the next tick, as a deal can close between two.</summary>
    void AskTraders(World world, string? town, int faction)
    {
        if (town == null || Tip(world, town, faction) is not var (c, good, from)) return;
        _tipsToTell.Add(Strings.CaravanTip(NameOf(town), good, from));
    }

    /// <summary>EconomyApi.CaravanWord: a local is asked for news (The Wasteland Remembers) and says this. The map note follows on the next tick.</summary>
    string? CaravanWord(World world, string town)
    {
        if (Tip(world, town, world.Player.Faction) is not var (c, good, from)) return null;
        _tipsToTell.Add(Strings.CaravanWordMarked);
        return Strings.CaravanWord(c.Id, good, from);
    }

    /// <summary>The caravan people in a town speak of, now marked, with its goods and where it set out: null from this very town, "" from a
    /// place the player does not know either.</summary>
    (Caravan C, string Good, string? From)? Tip(World world, string town, int faction)
    {
        if (_world == null || !settings.CaravanTips || !settings.KnownPlacesOnly || PlayerFactions.TownsOf(world, faction) is not { } towns) return null;
        bool Knows(string id) => TownSight.Knows(towns, SiteOf(id));
        if (Tips.Ask(_world, town, Knows) is not { } c) return null;
        log($"tip in {NameOf(town)}: caravan {c.Id}, {NameOf(c.From)} -> {NameOf(c.To)} (not discovered yet), is on the World Map until it arrives");
        return (c, TradeMapSnapshot.FriendlyGood(Goods.Key(c.Good)), c.From == town ? null : Knows(c.From) ? NameOf(c.From) : "");
    }

    void TellTips(World world)
    {
        if (_tipsToTell.Count == 0) return;
        foreach (string say in _tipsToTell) world.Post(say);
        _tipsToTell.Clear();
        PublishMapSnapshot();
    }
}

/// <summary>What a player's side has found, from the game's own record of it.</summary>
public static class TownSight
{
    /// <summary>A place that is not one of the game's towns (-1) is a player's base.</summary>
    public static bool Knows(IReadOnlyList<TownKnowledge> towns, int site) =>
        site < 0 || (site < towns.Count && (towns[site] & (TownKnowledge.Discovered | TownKnowledge.Explored)) != 0);
}
