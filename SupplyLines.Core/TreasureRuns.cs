// PZA's Supply Lines: the rich caravan whose route the thieves sell (0.13.0, suggested by Lambda!). Author: PZA. Licence: GPLv3 or later.
//
// One at a time. A rich town loads for LoadHours while its stolen route is on sale; then the caravan leaves with the town's cats and goods
// and hired guards. Nobody sees it on the World Map until the player gets hold of the route (Known). What it carries is real: it leaves the
// town's treasury and stores at departure, reaches the destination's if it arrives, and is gone for both if it is robbed.
// Pure: no engine types, no clock, no randomness (choices are hashed from the world's seed and the run's number).
namespace PZA.SupplyLines;

public enum TreasureState { None = 0, Loading = 1, OnRoad = 2 }

public enum TreasureEnd { Arrived, Lost, CalledOff }

/// <summary>What the last <see cref="TreasureRuns.Step"/> ended, for a message to a player who knew the route.</summary>
public readonly record struct TreasureOutcome(TreasureEnd End, string From, string To, bool WasKnown);

public sealed class TreasureRuns
{
    public double FirstHours { get; set; } = 72;
    public double LoadHours { get; set; } = 72;
    public double RestHours { get; set; } = 14 * 24;
    public double RestSpreadHours { get; set; } = 7 * 24;
    public double RetryHours { get; set; } = 24;
    /// <summary>The road must take about 8 hours or more, so there is time to catch it.</summary>
    public double MinRouteCost { get; set; } = 40_000;
    public double Cargo { get; set; } = 40;
    public double MinCargo { get; set; } = 5;
    public double KeepShare { get; set; } = 0.35;
    /// <summary>The cats it carries: this share of the town's treasury, within the two limits.</summary>
    public double PurseShare { get; set; } = 0.35;
    public double MinPurse { get; set; } = 4_000;
    public double MaxPurse { get; set; } = 20_000;
    /// <summary>Against off-screen raiders: hired guards make a raid ten times less likely than on an unguarded road.</summary>
    public double Escort { get; set; } = 9;
    const int RichestTowns = 6, MaxPathChecks = 24;
    static readonly Good[] CargoGoods = [Good.Arms, Good.Iron, Good.Materials];

    public TreasureState State { get; private set; }
    /// <summary>The run's number, from 1; it keys its choices.</summary>
    public long Number { get; private set; }
    public string From { get; private set; } = "";
    public string To { get; private set; } = "";
    public Good Good { get; private set; }
    public double DepartHour { get; private set; }
    public double Purse { get; private set; }
    public long CaravanId { get; private set; } = -1;
    /// <summary>The player has the stolen route: it shows on the World Map.</summary>
    public bool Known { get; private set; }
    /// <summary>The live squad's bags hold the loot (reset when the squad is made anew).</summary>
    public bool Packed { get; set; }
    public double NextHour { get; private set; } = -1;
    public long Planned, Departed, Arrived, Lost, CalledOff, Revealed;

    readonly List<TreasureOutcome> _ended = [];

    /// <summary>Whether the thieves have a route to sell.</summary>
    public bool OnSale => State != TreasureState.None && !Known;

    /// <summary>The player got hold of the route. False when there is none, or it is known already.</summary>
    public bool Reveal(SupplyWorld world)
    {
        if (!OnSale) return false;
        Known = true;
        Revealed++;
        Mark(world);
        return true;
    }

    /// <summary>Takes the runs that ended since the last call.</summary>
    public IReadOnlyList<TreasureOutcome> TakeEnded()
    {
        if (_ended.Count == 0) return [];
        TreasureOutcome[] all = [.. _ended];
        _ended.Clear();
        return all;
    }

    /// <summary>Once after each world step (and after real squads were settled). <paramref name="mayStart"/> false: no new run starts, one under
    /// way finishes.</summary>
    public void Step(SupplyWorld world, bool mayStart = true)
    {
        world.CaravanEnded = OnCaravanEnded;
        double now = world.Hours;
        if (NextHour < 0) NextHour = now + FirstHours;
        switch (State)
        {
            case TreasureState.OnRoad:
                if (world.FindCaravan(CaravanId) is null) End(world, TreasureEnd.Lost, now);      // gone without a word (a damaged save)
                break;
            case TreasureState.Loading when now >= DepartHour:
                if (!Depart(world)) End(world, TreasureEnd.CalledOff, now);
                break;
            case TreasureState.None when mayStart && now >= NextHour:
                if (!TryPlan(world)) NextHour = now + RetryHours;
                break;
        }
    }

    /// <summary>The admin command: cuts the loading short; the next <see cref="Step"/> sends the caravan off.</summary>
    public bool LeaveNow(SupplyWorld world)
    {
        if (State != TreasureState.Loading) return false;
        DepartHour = world.Hours;
        return true;
    }

    /// <summary>Plans a run now if none is under way (the admin command, and <see cref="Step"/>).</summary>
    public bool TryPlan(SupplyWorld world)
    {
        if (State != TreasureState.None || world.Roads is null) return false;
        long number = Number + 1;
        var towns = world.Nodes.Where(n => CanSend(world, n)).OrderByDescending(n => n.Treasury).ThenBy(n => n.Id, StringComparer.Ordinal)
            .Take(RichestTowns).ToList();
        if (towns.Count == 0) return false;
        int first = Roll(world, number, 0, towns.Count), checks = 0;
        for (int i = 0; i < towns.Count; i++)
        {
            var from = towns[(first + i) % towns.Count];
            var goals = world.Nodes.Where(v => CanReceive(world, from, v)).OrderBy(v => v.Id, StringComparer.Ordinal).ToList();
            if (goals.Count == 0) continue;
            int start = Roll(world, number, 1 + i, goals.Count);
            for (int k = 0; k < goals.Count && checks < MaxPathChecks; k++)
            {
                var to = goals[(start + k) % goals.Count];
                checks++;
                if (Route(world, from, to) is not { } r || r.Cost < MinRouteCost) continue;
                Number = number;
                State = TreasureState.Loading;
                From = from.Id;
                To = to.Id;
                Good = CargoOf(world, from)!.Value;
                DepartHour = world.Hours + LoadHours;
                Purse = 0;
                CaravanId = -1;
                Known = Packed = false;
                Planned++;
                return true;
            }
        }
        return false;
    }

    bool CanSend(SupplyWorld world, Node n) =>
        !n.Besieged && !n.IsPlayerBase && !n.Holder.Unpeopled && n.Kind == PlaceKind.Base && n.Holder.Faction.Length > 0
        && PurseShare * n.Treasury >= MinPurse && world.Roads!.Neighbors(n.Id).Count > 0 && CargoOf(world, n) is not null;

    static bool CanReceive(SupplyWorld world, Node from, Node v) =>
        !ReferenceEquals(v, from) && !v.Besieged && !v.IsPlayerBase && !v.Holder.Unpeopled && v.Kind == PlaceKind.Base
        && v.Holder.Faction.Length > 0 && world.CanPass(v.Id, from.Holder.Faction);

    double Spare(SupplyWorld world, Node n, Good g) => Math.Min(Cargo, n.Stock[(int)g] - KeepShare * world.Cap(n, g));

    /// <summary>The good the town can best spare (arms, iron or building materials), or null.</summary>
    Good? CargoOf(SupplyWorld world, Node n)
    {
        Good? best = null;
        double most = MinCargo;
        foreach (var g in CargoGoods)
            if (Spare(world, n, g) is var s && s >= most && (best is null || s > most)) { best = g; most = s; }
        return best;
    }

    static (string[] Path, double Cost)? Route(SupplyWorld world, Node from, Node to) =>
        world.Roads!.FindPath(from.Id, to.Id, id => world.CanPass(id, from.Holder.Faction), world.Cfg, world.Cfg.MaxRouteCost);

    bool Depart(SupplyWorld world)
    {
        if (world.Roads is null || world.Find(From) is not { } from || world.Find(To) is not { } to) return false;
        if (!CanSend(world, from) || !CanReceive(world, from, to) || Route(world, from, to) is not { } r || r.Path.Length < 2) return false;
        if (Spare(world, from, Good) < MinCargo) Good = CargoOf(world, from)!.Value;
        double purse = Math.Floor(Math.Clamp(PurseShare * from.Treasury, MinPurse, MaxPurse));
        CaravanId = world.DispatchTreasure(from, to, Good, Spare(world, from, Good), Escort, r.Path);
        if (CaravanId < 0) return false;
        Purse = -world.RecordPlayerTradeMoney(from.Id, -purse);                                   // out of the treasury, onto the road
        State = TreasureState.OnRoad;
        Departed++;
        Mark(world);
        return true;
    }

    void OnCaravanEnded(SupplyWorld world, Caravan c, bool arrived)
    {
        if (State != TreasureState.OnRoad || c.Id != CaravanId) return;
        if (arrived && Purse > 0) world.RecordPlayerTradeMoney(c.To, Purse);                       // c.To is home when it turned back
        End(world, arrived ? TreasureEnd.Arrived : TreasureEnd.Lost, world.Hours);
    }

    void End(SupplyWorld world, TreasureEnd how, double now)
    {
        _ended.Add(new TreasureOutcome(how, From, To, Known));
        if (how == TreasureEnd.Arrived) Arrived++; else if (how == TreasureEnd.Lost) Lost++; else CalledOff++;
        State = TreasureState.None;
        CaravanId = -1;
        Purse = 0;
        Known = Packed = false;
        NextHour = now + RestHours + RestSpreadHours * Unit(world, Number, 99);
    }

    /// <summary>Marks the caravan so the map and the ledger can leave it out until the route is known.</summary>
    void Mark(SupplyWorld world)
    {
        if (State != TreasureState.OnRoad || world.FindCaravan(CaravanId) is not { } c) return;
        c.Treasure = true;
        c.Hidden = !Known;
    }

    /// <summary>After a load: finds its caravan again. A run whose places or caravan the world no longer has ends.</summary>
    public void Reapply(SupplyWorld world)
    {
        world.CaravanEnded = OnCaravanEnded;
        if (State == TreasureState.None) return;
        bool ok = State == TreasureState.Loading ? world.Find(From) is not null && world.Find(To) is not null : world.FindCaravan(CaravanId) is not null;
        if (ok) Mark(world); else End(world, State == TreasureState.Loading ? TreasureEnd.CalledOff : TreasureEnd.Lost, world.Hours);
    }

    /// <summary>The pin of a known run still loading; on the road its caravan has its own.</summary>
    public TradeCaravanPin? LoadingPin(SupplyWorld world, IReadOnlyDictionary<string, string>? names)
    {
        if (State != TreasureState.Loading || !Known || world.Find(From) is not { } n || !double.IsFinite(n.X) || !double.IsFinite(n.Z)) return null;
        return new TradeCaravanPin(-Number, (float)n.X, (float)n.Z, Name(From, names), Name(To, names), Goods.Key(Good), 0, false, false,
            Treasure: true, LeavesIn: (float)Math.Max(0, DepartHour - world.Hours));
    }

    static string Name(string id, IReadOnlyDictionary<string, string>? names) =>
        names != null && names.TryGetValue(id, out var n) && !string.IsNullOrWhiteSpace(n) ? n : id;

    static double Unit(SupplyWorld world, long number, int salt) => SupplyWorld.HashUnit(world.RngSeed ^ 0x7EA5_0001UL, (ulong)number, (ulong)salt, 0);
    static int Roll(SupplyWorld world, long number, int salt, int count) => Math.Min(count - 1, (int)(Unit(world, number, salt) * count));

    public string Summary() => State switch
    {
        TreasureState.Loading => $"rich caravan {Number}: loading at {From} for {To}, leaves at hour {DepartHour:F0}, route {(Known ? "known" : "for sale")}",
        TreasureState.OnRoad => $"rich caravan {Number}: on the road {From} -> {To} with {Purse:F0} cats, route {(Known ? "known" : "for sale")}",
        _ => $"rich caravan: none; the next from hour {NextHour:F0}",
    } + $" ({Planned} planned, {Departed} left, {Arrived} arrived, {Lost} lost, {CalledOff} called off, {Revealed} routes found)";

    public void Reset()
    {
        State = TreasureState.None;
        Number = 0; From = To = ""; Good = default; DepartHour = Purse = 0; CaravanId = -1; Known = Packed = false; NextHour = -1;
        Planned = Departed = Arrived = Lost = CalledOff = Revealed = 0;
        _ended.Clear();
    }

    const int Magic = 0x52545A50; // "PZTR"
    const int Version = 1;

    public void Write(Stream s)
    {
        using var w = new BinaryWriter(s, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(Magic); w.Write(Version);
        w.Write((byte)State); w.Write(Number); w.Write(From); w.Write(To); w.Write((int)Good);
        w.Write(DepartHour); w.Write(Purse); w.Write(CaravanId); w.Write(Known); w.Write(Packed); w.Write(NextHour);
        foreach (long n in new[] { Planned, Departed, Arrived, Lost, CalledOff, Revealed }) w.Write(n);
    }

    /// <summary>Reads a saved block. Throws only InvalidDataException, and then nothing has changed.</summary>
    public void Read(Stream s)
    {
        try
        {
            using var r = new BinaryReader(s, System.Text.Encoding.UTF8, leaveOpen: true);
            if (r.ReadInt32() != Magic) throw new InvalidDataException("not a rich caravan block");
            int v = r.ReadInt32();
            if (v != Version) throw new InvalidDataException($"rich caravan version {v}");
            int state = r.ReadByte();
            long number = r.ReadInt64();
            string from = r.ReadString(), to = r.ReadString();
            int good = r.ReadInt32();
            double depart = r.ReadDouble(), purse = r.ReadDouble();
            long caravan = r.ReadInt64();
            bool known = r.ReadBoolean(), packed = r.ReadBoolean();
            double next = r.ReadDouble();
            var counts = new long[6];
            for (int i = 0; i < counts.Length; i++) if ((counts[i] = r.ReadInt64()) < 0) throw new InvalidDataException("rich caravan count");
            if (state > (int)TreasureState.OnRoad || number < 0 || !Goods.All.Contains((Good)good) || !double.IsFinite(depart) || !double.IsFinite(next)
                || !(purse >= 0 && purse <= 1e7))
                throw new InvalidDataException("rich caravan values");
            State = (TreasureState)state;
            Number = number; From = from; To = to; Good = (Good)good; DepartHour = depart; Purse = purse; CaravanId = caravan;
            Known = known; Packed = packed; NextHour = next;
            (Planned, Departed, Arrived, Lost, CalledOff, Revealed) = (counts[0], counts[1], counts[2], counts[3], counts[4], counts[5]);
            _ended.Clear();
        }
        catch (EndOfStreamException e) { throw new InvalidDataException("rich caravan block cut short", e); }
        catch (IOException e) { throw new InvalidDataException("rich caravan block unreadable", e); }
        catch (FormatException e) { throw new InvalidDataException("rich caravan block unreadable", e); }
    }

    /// <summary>Deterministic 64-bit FNV-1a hash of the rich caravan run state.</summary>
    public ulong StateHash()
    {
        ulong h = 14695981039346656037UL;
        static ulong Mix(ulong x, ulong v) { x ^= v; return x * 1099511628211UL; }
        h = Mix(h, (ulong)State);
        h = Mix(h, (ulong)Number);
        foreach (char c in From) h = Mix(h, c);
        foreach (char c in To) h = Mix(h, c);
        h = Mix(h, (ulong)Good);
        h = Mix(h, (ulong)BitConverter.DoubleToInt64Bits(DepartHour));
        h = Mix(h, (ulong)BitConverter.DoubleToInt64Bits(Purse));
        h = Mix(h, (ulong)CaravanId);
        h = Mix(h, Known ? 1UL : 0UL);
        h = Mix(h, Packed ? 1UL : 0UL);
        h = Mix(h, (ulong)BitConverter.DoubleToInt64Bits(NextHour));
        return h;
    }
}
