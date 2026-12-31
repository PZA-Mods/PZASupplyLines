// PZA's Supply Lines for Meitou: engine adapter for real-squad caravan handover. Author: PZA. Licence: GPLv3 or later.
// Resolves SpawnPlatoon and DespawnPlatoon by parameter shape (matching Dustlife's EngineSquads) so one build runs on Meitou 0.21.0+.
using System.Numerics;
using System.Reflection;
using Meitou.Data.Gameplay.Ai;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace PZA.SupplyLines.Meitou.Game;

/// <summary>Engine <see cref="ICaravanHost"/> on <see cref="PopulationSystem"/> (serial phases only).</summary>
public sealed class EngineCaravanSquads(World world, PopulationData data, PopulationSystem population, IReadOnlyDictionary<string, int> siteByNode)
    : ICaravanHost
{
    public const float SpawnRing = 600f;

    static readonly MethodInfo? Despawn = typeof(PopulationSystem)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance)
        .FirstOrDefault(m =>
        {
            if (m.Name != "DespawnPlatoon" || m.ReturnType != typeof(bool)) return false;
            var ps = m.GetParameters();
            return ps.Length >= 2
                && ps[0].ParameterType == typeof(World)
                && ps[1].ParameterType == typeof(int)
                && ps.Skip(2).All(p => p.HasDefaultValue);
        });
    static readonly ParameterInfo[]? DespawnParams = Despawn?.GetParameters();

    static readonly MethodInfo? SpawnPlatoonMethod = typeof(PopulationSystem)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance)
        .FirstOrDefault(m =>
        {
            if (m.Name != "SpawnPlatoon" || m.ReturnType != typeof(int)) return false;
            var ps = m.GetParameters();
            return ps.Length >= 8
                && ps[0].ParameterType == typeof(World) && ps[1].ParameterType == typeof(int)
                && ps[2].ParameterType == typeof(string) && ps[3].ParameterType == typeof(int)
                && ps[4].ParameterType == typeof(Vector2) && ps[5].ParameterType == typeof(float)
                && ps[6].ParameterType == typeof(float) && ps[7].ParameterType == typeof(long)
                && ps.Skip(8).All(p => p.HasDefaultValue);
        });

    public bool CanGiveBack => Despawn?.ReturnType == typeof(bool);

    public bool GiveBack(int platoonId)
    {
        if (!CanGiveBack || DespawnParams is null) return false;
        object?[] args = DespawnParams.Length == 2 ? [world, platoonId] : new object?[DespawnParams.Length];
        if (DespawnParams.Length > 2)
        {
            args[0] = world;
            args[1] = platoonId;
            for (int i = 2; i < DespawnParams.Length; i++) args[i] = DespawnParams[i].DefaultValue;
        }
        try
        {
            bool ok = Despawn!.Invoke(population, args) is true;
            if (ok) _defended.Remove(platoonId);
            return ok;
        }
        catch (Exception) { return false; }
    }

    readonly List<int> _fightBuf = [];

    /// <summary>Fills <paramref name="into"/> with the living, free members of a loaded squad, its leader first.</summary>
    void FillStanding(int platoonId, List<int> into)
    {
        into.Clear();
        if (world.Platoons.Find(platoonId) is not { SquadId: >= 0 } p || world.Squads.Find(p.SquadId) is not { } squad) return;
        void Add(CharacterId id)
        {
            if (world.Characters.TryResolveNext(id, out int s) && !into.Contains(s) && world.Characters.Cold(s) is { IsPlayer: false, IsImprisoned: false } c
                && c.CarriedBy.IsNone && c.Medical is not { Dead: true }) into.Add(s);
        }
        Add(squad.Leader);
        foreach (var m in squad.Members) Add(m);
    }

    /// <summary>The living, free members of a loaded squad, its leader first.</summary>
    List<int> Standing(int platoonId)
    {
        var slots = new List<int>();
        FillStanding(platoonId, slots);
        return slots;
    }

    /// <summary>Who walks in front: the leader, or while they are down the next one who stands.</summary>
    int LeadOf(List<int> slots)
    {
        foreach (int s in slots)
            if (world.Characters.Cold(s)!.Medical is not { Incapacitated: true } && !SquadRegistry.IsAnimal(world.Characters.Cold(s)!)) return s;
        return -1;
    }

    public void March(int platoonId, Vector2 goal)
    {
        var slots = Standing(platoonId);
        int lead = LeadOf(slots);
        if (lead < 0) return;
        var cold = world.Characters.Cold(lead)!;
        bool walking = cold.OrderQueue.Front?.Row == TaskType.MoveCusOrdered;
        if (cold.InCombat) { if (walking) cold.OrderQueue.Clear(); }                       // attacked: fight, walk on afterwards
        else if (!walking)
            world.GiveOrder(world.Characters.IdOf(lead), TaskType.MoveCusOrdered, point: new Vector3(goal.X, world.Characters.Next[lead].Position.Y, goal.Y));
        Guard(slots, lead);
    }

    public void Escort(int platoonId, int leadPlatoon)
    {
        int lead = LeadOf(Standing(leadPlatoon));
        if (lead >= 0) Guard(Standing(platoonId), lead);
    }

    public bool Fighting(int platoonId)
    {
        FillStanding(platoonId, _fightBuf);
        for (int i = 0; i < _fightBuf.Count; i++)
            if (world.Characters.Cold(_fightBuf[i]) is { InCombat: true, Medical: not { Incapacitated: true } }) return true;
        return false;
    }

    /// <summary>One line per squad member: id, order, own task, in combat, place.</summary>
    public string Describe(int platoonId)
    {
        var slots = Standing(platoonId);
        int lead = LeadOf(slots);
        return $"squad {platoonId}: " + string.Join(" | ", slots.Select(s =>
        {
            var c = world.Characters.Cold(s)!;
            var p = world.Characters.Next[s].Position;
            var id = world.Characters.IdOf(s);
            return FormattableString.Invariant($"{id.Slot}.{id.Generation}{(s == lead ? " LEAD" : "")}{(SquadRegistry.IsAnimal(c) ? " animal" : "")}{(c.Medical is { Incapacitated: true } ? " down" : "")}{(c.InCombat ? " FIGHTS" : "")} order {c.OrderQueue.Front?.Row.ToString() ?? "none"} does {c.Running?.Row.ToString() ?? "-"} at {p.X:F0},{p.Z:F0}");
        }));
    }

    readonly Dictionary<int, CharacterId> _defended = [];

    public void Defend(int guardPlatoon, int caravanPlatoon)
    {
        bool Fights(int s) => world.Characters.Cold(s) is { InCombat: true, Medical: not { Incapacitated: true } };
        var van = Standing(caravanPlatoon);
        // the first one seen fighting is the one attacked: stay with it while it fights, then take the next
        int whom = _defended.TryGetValue(guardPlatoon, out var last) ? van.Where(s => world.Characters.IdOf(s) == last && Fights(s)).DefaultIfEmpty(-1).First() : -1;
        if (whom < 0) whom = van.Where(Fights).DefaultIfEmpty(-1).First();
        if (whom < 0) return;
        _defended[guardPlatoon] = world.Characters.IdOf(whom);
        Guard(Standing(guardPlatoon), whom);
    }

    public void StandDown(int platoonId)
    {
        foreach (int s in Standing(platoonId))
        {
            var q = world.Characters.Cold(s)!.OrderQueue;
            if (q.Front?.Row is TaskType.MoveCusOrdered or TaskType.Bodyguard or TaskType.StayCloseToTarget) q.Clear();
        }
    }

    public void Release(int platoonId)
    {
        _defended.Remove(platoonId);
        StandDown(platoonId);
        PopulationSystem.HoldPlatoon(world, platoonId, false);
    }

    void Guard(List<int> slots, int lead)
    {
        var who = world.Characters.IdOf(lead);
        foreach (int s in slots)
        {
            if (s == lead || world.Characters.Cold(s)!.Medical is { Incapacitated: true }) continue;
            var c = world.Characters.Cold(s)!;
            var row = SquadRegistry.IsAnimal(c) ? TaskType.StayCloseToTarget : TaskType.Bodyguard;
            if (c.InCombat || (c.OrderQueue.Front is { } f && f.Row == row && f.Target == who)) continue;
            world.GiveOrder(world.Characters.IdOf(s), row, who);
        }
    }

    public bool Loaded(int platoonId) => world.Platoons.Find(platoonId) is not { State: PlatoonState.Unloaded };

    public int Spawn(string factionId, string templateId, string homeNodeId, Vector2 at, Vector2 goal, string tag)
    {
        if (SpawnPlatoonMethod == null) return -1;
        int fi = data.FactionIndex(factionId);
        if (fi < 0) return -1;
        int site = siteByNode.TryGetValue(homeNodeId, out int s) ? s : siteByNode.Values.DefaultIfEmpty(-1).First();
        if (site < 0) return -1;

        var ps = SpawnPlatoonMethod.GetParameters();
        var args = new object?[ps.Length];
        args[0] = world; args[1] = fi; args[2] = templateId; args[3] = site;
        args[4] = at; args[5] = 0f; args[6] = SpawnRing; args[7] = 0L;
        for (int i = 8; i < ps.Length; i++) args[i] = ps[i].DefaultValue;

        int id;
        try { id = SpawnPlatoonMethod.Invoke(population, args) is int r ? r : -1; }
        catch (Exception) { return -1; }
        if (id < 0 || world.Platoons.Find(id) is not { } platoon) return -1;

        platoon.ModTag = tag;
        PopulationSystem.HoldPlatoon(world, id, true);
        PopulationSystem.SendPlatoon(world, id, goal);
        return id;
    }

    public void Send(int platoonId, Vector2 goal) => PopulationSystem.SendPlatoon(world, platoonId, goal);

    public (bool Dead, int Size, Vector2 Pos)? Look(int platoonId) =>
        world.Platoons.Find(platoonId) is { } p ? (p.Dead, p.Size, p.Position) : null;

    public IEnumerable<(int PlatoonId, string Tag)> Tagged() =>
        world.Platoons.All
            .Where(p => p.ModTag.StartsWith(CaravanSquads.TagPrefix, StringComparison.Ordinal)
                || p.ModTag.StartsWith(CaravanSquads.GuardPrefix, StringComparison.Ordinal))
            .Select(p => (p.Id, p.ModTag));

    public static void FillPlayerPositions(World world, PopulationData data, List<Vector2> into)
    {
        into.Clear();
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { } c || (!c.IsPlayer && !PlayerFactions.IsHuman(world, c.Faction))) continue;
            if (PlayerFactions.IsAutonomous(world, c.SquadId)) continue;
            var p = table.Next[s].Position;
            into.Add(new Vector2(p.X, p.Z));
        }
    }

    /// <summary>0.12.0: scans loaded FCS SquadTemplate records tagged with <c>&lt;SupplyLines&gt;</c> or <c>&lt;SupplyLines:Smuggler&gt;</c>.</summary>
    public static CaravanTemplates ScanTemplates(PopulationData data)
    {
        var entries = new List<(string Id, string Name, string Faction)>();
        foreach (var rec in data.Db.OfType(FcsRecordType.SquadTemplate))
        {
            if (CaravanTemplates.ParseTag(rec.Name) == CaravanTemplateKind.None) continue;
            int fi = data.SpawnFactionOf(SquadTemplate.From(rec));
            if (fi < 0 || fi >= data.Factions.Count) continue;
            string factionId = data.Factions[fi].Id;
            if (!string.IsNullOrEmpty(factionId))
                entries.Add((rec.StringId, rec.Name, factionId));
        }
        return entries.Count == 0 ? CaravanTemplates.Empty : CaravanTemplates.Build(entries);
    }
}
