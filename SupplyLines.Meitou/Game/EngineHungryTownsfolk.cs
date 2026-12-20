// PZA's Supply Lines for Meitou: a hungry town's own people go hungry (0.10.2). Author: PZA. Licence: GPLv3 or later.
//
// The game keeps every NPC fed for free up to its squad's level (BodySystem.HungerFloor: below it the stomach gets a little food each update);
// a code mod's CharacterCold.FedTo comes before that rule (engine API, Meitou >= 0.23.0, not saved, serial phases). Supply Lines sets it for
// the town-own squads of a place that has eaten poorly lately: they drift down to that level and stay there, never starving to death. Only
// values Supply Lines set itself are ever cleared, so another mod's captives keep theirs.
using Meitou.Simulation;

namespace PZA.SupplyLines.Meitou.Game;

public sealed class EngineHungryTownsfolk(World world, string[] siteNodeIds)
{
    readonly Dictionary<CharacterId, float> _ours = [];

    public int Held => _ours.Count;
    public long Set, Cleared;

    /// <summary>Once an hour: each town-own resident (not the player's, not a slave or prisoner) gets its town's level; a town fed again
    /// gets its people back to the game's own rule.</summary>
    public void Apply(Func<string, float?> levelOf)
    {
        var table = world.Characters;
        int player = world.Player.Faction;
        var seen = new HashSet<CharacterId>();
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (table.Cold(slot) is not { } cold) continue;
            var id = table.IdOf(slot);
            if (cold.IsPlayer || cold.Faction == player || cold.SlaveState != 0 || cold.IsImprisoned) continue;
            if (cold.SquadId < 0 || world.Squads.Find(cold.SquadId) is not { } sq || !sq.TownOwn) continue;
            if (sq.Town < 0 || sq.Town >= siteNodeIds.Length || siteNodeIds[sq.Town].Length == 0) continue;
            seen.Add(id);
            Hold(cold, id, levelOf(siteNodeIds[sq.Town]));
        }
        foreach (var id in _ours.Keys.Where(k => !seen.Contains(k)).ToList()) _ours.Remove(id);   // gone (died, left, unloaded)
    }

    void Hold(CharacterCold cold, CharacterId id, float? level)
    {
        bool mine = _ours.TryGetValue(id, out float was);
        if (level is { } l)
        {
            if (cold.FedTo is { } other && (!mine || other != was)) return;   // another mod's level: leave it
            cold.FedTo = l;
            _ours[id] = l;
            if (!mine) Set++;
            return;
        }
        if (!mine) return;
        if (cold.FedTo == was) cold.FedTo = null;
        _ours.Remove(id);
        Cleared++;
    }

    /// <summary>Hands everyone back to the game's rule (the setting switched off, the world ends).</summary>
    public void ReleaseAll()
    {
        var table = world.Characters;
        foreach (var (id, was) in _ours)
            if (table.TryResolveNext(id, out int slot) && table.Cold(slot) is { } cold && cold.FedTo == was) cold.FedTo = null;
        _ours.Clear();
    }
}
