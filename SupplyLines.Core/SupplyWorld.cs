// PZA's Supply Lines: Layer 1, stock and upkeep (design sections 2, 4 and 9). Author: PZA. Licence: GPLv3 or later.
// Pure C#: no engine code, no clock, no randomness. The mod feeds it the game's places each load and steps it once a game hour.
namespace PZA.SupplyLines;

/// <summary>
/// Every place's stock, stepped by game hours. Rules, in order per place and step (dt = hours / 24 days):
///  1. spill: stock over its cap is lost (a cap shrinks when the holder, the people or the smithy change);
///  2. make (not fauna, not a lair, not besieged): each good's rate x factors, never over the cap; the smithy turns iron into arms
///     (no iron, no arms);
///  3. slaves are lost at 2% a day;
///  4. eat: the day's food need is taken from the lines the culture allows, each in proportion to its stock (all of it when short,
///     the rest counts as hunger);
///  5. upkeep: materials (doubled while repairing), arms wear.
/// The ledger keeps, per good: opening + made + in − used − out − lost = the stock of every place (claim C2).
/// </summary>
public sealed class SupplyWorld
{
    public SupplyConfig Cfg { get; }
    public IReadOnlyList<Node> Nodes => _nodes;
    public RoadGraph? Roads { get; set; }
    public IReadOnlyList<Caravan> Caravans => _caravans;
    public IReadOnlyList<SupplyEvent> Events => _events;
    public ulong RngSeed { get; set; } = 0x505A_4153_5550_4C59UL;
    public double Hours { get; private set; }
    public Func<string, string, bool>? IsHostile { get; set; }
    /// <summary>Whether a place (by id) lies in a land a faction's traders keep out of: the game's own <c>no-go zones</c>. A faction's own places are
    /// never asked about, and loot parties and refugees go where they must.</summary>
    public Func<string, string, bool>? IsNoGo { get; set; }
    /// <summary>0.13.0: told when a caravan leaves the roads, its cargo settled: true = it arrived (or got home), false = robbed or seized.</summary>
    public Action<SupplyWorld, Caravan, bool>? CaravanEnded { get; set; }

    readonly List<Node> _nodes;
    readonly Dictionary<string, Node> _byId = new(StringComparer.Ordinal);
    readonly List<Caravan> _caravans = [];
    readonly List<SupplyEvent> _events = [];
    long _nextCaravanId = 1;
    long _nextEventSeq = 1;
    int _dispatchCursor;
    const int MaxEvents = 300;
    const int MaxDispatchesPerStep = 8;
    const int MaxPathChecksPerStep = 48;
    // 0.19.2: what the place now sending can reach (its own dispatch turn only; a larger world than the base game's)
    HashSet<string>? _inReach;
    /// <summary>Counted for the offline tools: places looked at for a caravan, routes looked up, and those without a road.</summary>
    public long DispatchVisits, PathChecks, PathMisses;
    const double HungryFirst = 1000;                               // above any price ratio
    const double FamineShortageThreshold = 0.85;
    const double FamineCooldownHours = 72.0;

    public readonly double[] Opening = new double[Goods.Count], Made = new double[Goods.Count], In = new double[Goods.Count],
        Used = new double[Goods.Count], Out = new double[Goods.Count], Lost = new double[Goods.Count];

    /// <summary>Layer 4 money conservation ledger: MoneyOpening + MoneyIn - MoneyOut - MoneySink == TotalTreasury().</summary>
    public double MoneyOpening { get; private set; }
    public double MoneyIn { get; private set; }
    public double MoneyOut { get; private set; }
    public double MoneySink { get; private set; }

    /// <summary>Throws ArgumentException on two places with one id (the mod builds the places and catches it).</summary>
    public SupplyWorld(IEnumerable<Node> nodes, SupplyConfig? cfg = null)
    {
        Cfg = cfg ?? new SupplyConfig();
        _nodes = [.. nodes];
        foreach (var n in _nodes)
            if (!_byId.TryAdd(n.Id, n)) throw new ArgumentException($"two places with the id '{n.Id}'");
        Seed();
    }

    public Node? Find(string? id) => id != null && _byId.TryGetValue(id, out var n) ? n : null;

    // ---- needs, caps, targets ----

    public double FoodNeed(Node n) => Cfg.CivFood * Math.Max(0, n.Residents) + Cfg.SoldierFood * Math.Max(0, n.Soldiers);

    /// <summary>0.16.0: what the place eats a day as things stand: nothing asleep or non-eating (e.g. Skeleton-only); more under siege.</summary>
    public double EatsPerDay(Node n)
    {
        if (n.Asleep || !HasEatenLine(n)) return 0;
        double mult = n.Besieged && double.IsFinite(Cfg.SiegeFoodMult) ? Math.Clamp(Cfg.SiegeFoodMult, 0, 10) : 1;
        return FoodNeed(n) * mult;
    }

    /// <summary>0.16.0: days of food left at today's rate; -1 when nobody eats there or its people eat nothing we track.</summary>
    public double FoodDays(Node n)
    {
        double eats = EatsPerDay(n);
        return eats > 0 && double.IsFinite(eats) && HasEatenLine(n) ? AllowedFood(n) / eats : -1;
    }

    public double Cap(Node n, Good g)
    {
        double b = Cfg.BaseCap(n.Kind);
        double c = g switch
        {
            Good.Labour => n.Holder.Slaver && n.Kind != PlaceKind.Lair ? Cfg.LabourCap : 0,
            Good.Materials => b + Cfg.CapDays * Cfg.CivMaterials * Math.Max(0, n.Residents),
            Good.Arms => b + Cfg.CapDays * Cfg.SoldierArms * Math.Max(0, n.Soldiers),
            Good.Iron => b + Cfg.CapDays * Pos(n.Smithy),
            Good.Contraband => b,
            _ => b + (n.Culture.Eats(g) ? Cfg.CapDays * FoodNeed(n) : 0) + FeedStore(n, g),
        };
        return c >= 0 && double.IsFinite(c) ? c : 0;
    }

    /// <summary>Normal stock: half the cap. For food it is one allowed line's target, set against all the allowed lines together.</summary>
    public double Target(Node n, Good g) => 0.5 * Cap(n, g);
    public double FoodTarget(Node n) => 0.5 * FoodCap(n);
    /// <summary>0.10: storage for the food a place grows for its region, in the lines it makes.</summary>
    double FeedStore(Node n, Good g)
    {
        if (!(n.Feeds > 0) || !double.IsFinite(n.Feeds) || !(n.Make[(int)g] > 0) || !double.IsFinite(Cfg.FeedStoreDays)) return 0;
        int lines = 0;
        for (int l = 0; l < 5; l++) if (n.Make[l] > 0) lines++;
        return Math.Max(0, Cfg.FeedStoreDays) * n.Feeds / Math.Max(1, lines);
    }
    /// <summary>The subsistence floor: what a town always keeps of its own people's food (0 for a lair, fauna, nobody living there, or a
    /// floor of 0 days). Never above the food cap.</summary>
    public double FoodFloor(Node n)
    {
        if (n.Besieged) return 0;                                           // 0.16.0: the land outside the walls is the besiegers'
        if (n.Kind == PlaceKind.Lair || n.Holder.Unpeopled || !(Cfg.FoodFloorDays > 0) || !double.IsFinite(Cfg.FoodFloorDays)) return 0;
        double f = Cfg.FoodFloorDays * FoodNeed(n);
        if (!(f > 0) || !double.IsFinite(f) || !HasEatenLine(n)) return 0;
        return Math.Min(f, FoodCap(n));
    }

    static bool HasEatenLine(Node n) { for (int l = 0; l < 5; l++) if (n.Culture.Eats((Good)l)) return true; return false; }

    /// <summary>How often a town was fed from its floor (foraged back up), and how much: 0.9.1's rule, counted so it shows it fires.</summary>
    public long FloorTopUps;
    public double FloorFood;
    double FoodCap(Node n) { double c = Cfg.BaseCap(n.Kind) + Cfg.CapDays * FoodNeed(n); return c >= 0 && double.IsFinite(c) ? c : 0; }

    public double AllowedFood(Node n)
    {
        double s = 0;
        for (int l = 0; l < 5; l++) if (n.Culture.Eats((Good)l)) s += n.Stock[l];
        return s;
    }

    /// <summary>The price multiplier for good <paramref name="g"/> at <paramref name="n"/> (design section 4): 1 for labour, for a food line
    /// the culture doesn't eat, and for a good the place hardly holds (cap under 2).</summary>
    public double PriceMultiplier(Node n, Good g)
    {
        if (g == Good.Labour || n.Asleep) return 1;
        if (Goods.IsFood(g))
        {
            if (!n.Culture.Eats(g) || FoodCap(n) < 2) return 1;
            return Cfg.Ordinary.M(AllowedFood(n) / FoodTarget(n));
        }
        double cap = Cap(n, g);
        if (cap < 2) return 1;
        return (g == Good.Contraband ? Cfg.Contraband : Cfg.Ordinary).M(n.Stock[(int)g] / (0.5 * cap));
    }

    /// <summary>0.15.0: what the town's culture pays for the good against the normal price, held to the config's bounds; 1 with town prices off.
    /// Not part of <see cref="PriceMultiplier"/>: the game already puts it on the shop price.</summary>
    public double TownPrice(Node n, Good g) => Cfg.TownPrices ? Math.Clamp(n.Culture.Price(g), Cfg.TownPriceMin, Cfg.TownPriceMax) : 1;

    /// <summary>Trips sent only because the buyer's culture pays well or the seller's sells cheaply (0.15.0, counted so it shows it fires).</summary>
    public long PriceTrips { get; private set; }

    /// <summary>How short a place is of a good: 0 at or over normal stock, 1 when empty ("food" = the allowed lines together).</summary>
    public double Shortage(Node n, string key)
    {
        double s, t;
        if (n.Asleep) return 0;
        if (key == "food")
        {
            if (!HasEatenLine(n)) return 0;
            s = AllowedFood(n); t = FoodTarget(n);
        }
        else if (Goods.TryParse(key, out var g)) { s = n.Stock[(int)g]; t = Goods.IsFood(g) ? FoodTarget(n) : Target(n, g); }
        else return 0;
        return t < 1 ? 0 : Math.Clamp(1 - s / t, 0, 1);
    }

    // ---- start ----

    /// <summary>A new world, or the mod added to a running save: every place at normal stock, so every price is vanilla (claim C8). Food goes
    /// into one allowed line: the first the place makes, else the first it eats.</summary>
    public void Seed()
    {
        Array.Clear(Opening); Array.Clear(Made); Array.Clear(In); Array.Clear(Used); Array.Clear(Out); Array.Clear(Lost);
        MoneyOpening = 0; MoneyIn = 0; MoneyOut = 0; MoneySink = 0;
        _caravans.Clear();
        _events.Clear();
        _nextCaravanId = 1;
        _nextEventSeq = 1;
        LootSent = LootHome = LootLost = LootLeft = 0;
        Hours = 0;
        foreach (var n in _nodes) SeedNode(n);
    }

    void SeedNode(Node n)
    {
        Array.Clear(n.Stock);
        n.Hunger = 0;
        n.RecoveryHours = 0;
        n.LastFamineHour = double.NegativeInfinity;
        foreach (var g in Goods.All)
        {
            if (Goods.IsFood(g) || g == Good.Labour) continue;
            double cap = Cap(n, g);
            if (cap >= 2) n.Stock[(int)g] = 0.5 * cap;
        }
        Good? line = null;
        foreach (var l in Goods.Food) if (n.Culture.Eats(l) && n.Make[(int)l] > 0) { line = l; break; }
        if (line == null) foreach (var l in Goods.Food) if (n.Culture.Eats(l)) { line = l; break; }
        if (line is Good f && FoodCap(n) >= 2) n.Stock[(int)f] = FoodTarget(n);
        for (int g = 0; g < Goods.Count; g++) Opening[g] += n.Stock[g];
        n.Treasury = TargetTreasury(n);
        MoneyOpening += n.Treasury;
    }

    // ---- the step ----

    /// <summary>One step. A step of no length (0, negative, not a number, infinite) only spills: caps may have shrunk since the last one.</summary>
    public void Step(double hours)
    {
        if (!(hours > 0) || !double.IsFinite(hours))
        {
            foreach (var n in _nodes) Spill(n);
            return;
        }
        double dt = hours / 24;
        for (int i = 0; i < _nodes.Count; i++)
        {
            var n = _nodes[i];
            Spill(n);
            StepNode(n, hours, dt);
        }
        Hours += hours;
        if (Roads != null)
        {
            StepCaravans(hours);
            DispatchCaravans();
        }
    }

    // 1. spill
    void Spill(Node n)
    {
        double b = Cfg.BaseCap(n.Kind);
        double foodCapAdd = Cfg.CapDays * FoodNeed(n);
        for (int g = 0; g < 5; g++)
        {
            double cap = b + (n.Culture.Eats((Good)g) ? foodCapAdd : 0) + FeedStore(n, (Good)g);
            if (!(cap >= 0 && double.IsFinite(cap))) cap = 0;
            if (n.Counted == null && n.Stock[g] > cap) { Lost[g] += n.Stock[g] - cap; n.Stock[g] = cap; }
        }
        for (int g = 5; g < Goods.Count; g++)
        {
            double cap = Cap(n, (Good)g);
            if (n.Counted == null && n.Stock[g] > cap) { Lost[g] += n.Stock[g] - cap; n.Stock[g] = cap; }
        }
        if (n.Treasury > 0)
        {
            double tCap = TreasuryCap(n);
            if (n.Treasury > tCap) { MoneySink += n.Treasury - tCap; n.Treasury = tCap; }
        }
    }

    void StepNode(Node n, double hours, double dt)
    {
        if (n.Asleep)                                                       // 0.16.0: no work, no economy: the stock lies where it is
        {
            if (n.RecoveryHours > 0) n.RecoveryHours = Math.Max(0, n.RecoveryHours - hours);
            return;
        }

        // 0.18.0: a counted town's stock is what lies in its boxes: nothing made, eaten, worn or foraged here
        bool own = n.Counted == null;

        // 2. make
        var h = n.Holder;
        if (own && !h.Unpeopled && n.Kind != PlaceKind.Lair && !n.Besieged)
        {
            double labour = h.Slaver && n.Kind == PlaceKind.Resource ? 1 + Math.Min(Cfg.LabourMax, Cfg.LabourPerSlave * n.Stock[(int)Good.Labour]) : 1;
            for (int gi = 0; gi < 9; gi++)
            {
                if (gi == (int)Good.Arms) continue;
                double rate = n.Make[gi];
                if (!(rate > 0)) continue;
                var g = (Good)gi;
                if (gi <= (int)Good.Fruit) rate *= h.FoodMult * labour;
                else if (gi is (int)Good.Materials or (int)Good.Iron) rate *= labour;
                Put(n, g, rate * dt, Made);
            }
            double eta = h.ArmsMult;
            if (n.Smithy > 0 && eta > 0 && double.IsFinite(eta))
            {
                double room = Cap(n, Good.Arms) - n.Stock[(int)Good.Arms];
                double use = Math.Min(n.Stock[(int)Good.Iron], Math.Min(n.Smithy * dt, room / eta));
                if (use > 0)                                        // no iron, no arms (claim C5)
                {
                    double took = Take(n, Good.Iron, use, Used);
                    Put(n, Good.Arms, took * eta, Made);
                }
            }
        }

        // 3. slaves lost
        double slaves = n.Stock[(int)Good.Labour];
        if (own && slaves > 0) Take(n, Good.Labour, slaves * Math.Min(1, Cfg.SlaveLossPerDay * dt), Lost);

        // 4. eat
        double foodNeedDay = FoodNeed(n);
        double need = EatsPerDay(n) * dt;
        double foodShortage = 0;
        if (need > 0)
        {
            double foodBefore = AllowedFood(n);
            double eaten = own ? EatFoodFrom(n, foodBefore, need, partial: true) : n.Counted!.Boxes > 0 ? Math.Min(need, foodBefore) : need;
            n.Hunger += Math.Max(0, need - eaten);   // proportional takes can overshoot by an ulp
            double foodTarget = 0.5 * (Cfg.BaseCap(n.Kind) + Cfg.CapDays * foodNeedDay);
            double foodAfter = Math.Max(0, foodBefore - eaten);
            foodShortage = foodTarget < 1 || n.Counted is { Boxes: 0 } ? 0 : Math.Clamp(1.0 - foodAfter / foodTarget, 0, 1);
            if (n.Kind != PlaceKind.Lair && !n.Holder.Unpeopled && HasEatenLine(n) && foodShortage >= FamineShortageThreshold
                && Hours - n.LastFamineHour >= FamineCooldownHours
                && (n.Kind == PlaceKind.Base || n.IsPlayerBase || n.HasWork))   // 0.16.0: a hungry raider camp or beast tower is no famine
            {
                n.LastFamineHour = Hours;
                Emit("famine", n.Id, "", n.Holder.Faction, Good.Grain, foodNeedDay);
            }
        }

        // 4b. the subsistence floor (0.9.1): below it, the town forages back up to it, in the first line it makes and eats (else the first
        // it eats); booked as made, so the ledger still balances
        double floor = own ? FoodFloor(n) : 0;
        if (floor > 0)
        {
            double have = AllowedFood(n);
            if (have < floor)
            {
                Good? line = null;
                foreach (var l in Goods.Food) if (n.Culture.Eats(l) && n.Make[(int)l] > 0) { line = l; break; }
                foreach (var l in Goods.Food) if (line == null && n.Culture.Eats(l)) line = l;
                double put = line is Good g ? Put(n, g, floor - have, Made) : 0;   // FoodFloor is 0 when no line is eaten
                if (put > 0)
                {
                    FloorTopUps++;
                    FloorFood += put;
                    double fed = double.IsFinite(Cfg.ForageFed) ? Math.Clamp(Cfg.ForageFed, 0, 1) : 1;
                    n.Hunger += put * (1 - fed);   // 0.10: foraging is short rations; the town eats, but goes hungry
                }
            }
        }

        // 5. upkeep (siege multiplies garrison arms wear and wall/gate materials wear; post-siege/taking/raid recovery doubles materials)
        if (own && n.Residents > 0)
        {
            double matMult = n.Besieged ? Cfg.SiegeMaterialsMult : (n.RecoveryHours > 0 ? Cfg.RecoveryMaterials : 1);
            Take(n, Good.Materials, Cfg.CivMaterials * n.Residents * matMult * dt, Used);
            if (n.Culture.ContrabandIllegal && n.Stock[(int)Good.Contraband] > 0)
                Take(n, Good.Contraband, Cfg.ContrabandDrainPerDay * n.Residents * dt, Used);
        }
        if (own && n.Soldiers > 0)
        {
            double armsMult = n.Besieged ? Cfg.SiegeArmsMult : 1;
            Take(n, Good.Arms, Cfg.SoldierArms * n.Soldiers * armsMult * dt, Used);
        }
        if (n.RecoveryHours > 0) n.RecoveryHours = Math.Max(0, n.RecoveryHours - hours);

        // 6. Layer 4 local commerce tax (peaceful, fed towns stay liquid) and wages/civic sink (besieged/starving towns run dry)
        if (n.Kind != PlaceKind.Lair && !n.Holder.Unpeopled)
        {
            if (!n.Besieged && n.RecoveryHours <= 0 && (n.Residents > 0 || n.Soldiers > 0))
            {
                double foodHealth = 1.0 - foodShortage;
                double tax = (Cfg.LocalTaxPerResidentPerDay * Math.Max(0, n.Residents)
                            + Cfg.LocalTaxPerSoldierPerDay * Math.Max(0, n.Soldiers)) * foodHealth * dt;
                if (tax > 0 && double.IsFinite(tax))
                {
                    MoneyIn += tax;
                    double room = Math.Max(0, TreasuryCap(n) - n.Treasury);
                    double kept = Math.Min(room, tax);
                    n.Treasury += kept;
                    if (tax > kept) MoneySink += tax - kept;
                }
            }
            if (n.Treasury > 0)
            {
                double cost = (Cfg.WagePerSoldierPerDay * Math.Max(0, n.Soldiers)
                             + Cfg.CivicCostPerResidentPerDay * Math.Max(0, n.Residents)) * dt;
                if (cost > 0 && double.IsFinite(cost))
                {
                    double paid = Math.Min(n.Treasury, cost);
                    n.Treasury -= paid;
                    MoneySink += paid;
                }
            }
        }
    }

    /// <summary>Takes <paramref name="amount"/> food from the allowed lines, each in proportion to its stock. Short: takes it all when
    /// <paramref name="partial"/>, else nothing. Returns what was taken.</summary>
    double EatFood(Node n, double amount, bool partial) => EatFoodFrom(n, AllowedFood(n), amount, partial);

    double EatFoodFrom(Node n, double s, double amount, bool partial)
    {
        if (!(amount > 0)) return 0;
        if (s <= amount)
        {
            if (!partial && s < amount) return 0;
            double all = 0;
            for (int l = 0; l < 5; l++) if (n.Culture.Eats((Good)l)) all += Take(n, (Good)l, n.Stock[l], Used);
            return all;
        }
        double took = 0;
        double ratio = amount / s;
        for (int l = 0; l < 5; l++)
            if (n.Culture.Eats((Good)l)) took += Take(n, (Good)l, n.Stock[l] * ratio, Used);
        return took;
    }

    /// <summary>Adds up to <paramref name="amount"/> (never over the cap), counted in <paramref name="ledger"/>. Returns what went in.</summary>
    double Put(Node n, Good g, double amount, double[] ledger)
    {
        if (!(amount > 0) || !double.IsFinite(amount)) return 0;
        int i = (int)g;
        double before = n.Stock[i];
        double after = Math.Min(Cap(n, g), before + amount);
        if (!(after > before)) return 0;
        n.Stock[i] = after;
        ledger[i] += after - before;
        return after - before;
    }

    /// <summary>Takes up to <paramref name="amount"/> (never below 0), counted in <paramref name="ledger"/>. Returns what came out.</summary>
    double Take(Node n, Good g, double amount, double[] ledger)
    {
        if (!(amount > 0)) return 0;
        int i = (int)g;
        double before = n.Stock[i];
        double after = Math.Max(0, before - amount);
        if (!(after < before)) return 0;
        n.Stock[i] = after;
        ledger[i] += before - after;
        return before - after;
    }

    // ---- what other mods and the player do ----

    /// <summary>All or nothing (Dustlife raising men): false when the place has less than <paramref name="amount"/>. "food" takes from the
    /// allowed lines in proportion.</summary>
    public bool TryConsume(string? node, string? key, double amount)
    {
        var n = Find(node);
        if (n == null || n.Counted != null || !(amount > 0) || !double.IsFinite(amount)) return false;   // 0.18.0: counted goods are the player's
        if (key == "food") return AllowedFood(n) - FoodFloor(n) >= amount && EatFood(n, amount, partial: false) > 0;   // above the floor only
        if (!Goods.TryParse(key, out var g) || n.Stock[(int)g] < amount) return false;
        Take(n, g, amount, Used);
        return true;
    }

    /// <summary>Goods from outside (the player selling, slaves brought in): up to the cap. Returns what went in.</summary>
    public double AddStock(string? node, string? key, double amount) =>
        Find(node) is { Counted: null } n && Goods.TryParse(key, out var g) ? Put(n, g, amount, In) : 0;

    /// <summary>0.10.1 (TWR's town impacts): the player took <paramref name="amount"/> of a good from a town's shops or stores. Up to what is
    /// there, the floor included (a theft is not a faction paying for something); booked Out. Emits <c>goods_stolen</c>. Returns what went.</summary>
    public double ApplyTheft(string? nodeId, Good g, double amount)
    {
        if (Find(nodeId) is not { Counted: null } n || g == Good.Labour || !(amount > 0) || !double.IsFinite(amount)) return 0;
        double took = Take(n, g, amount, Out);
        if (took > 0) Emit("goods_stolen", n.Id, "", n.Holder.Faction, g, took);
        return took;
    }

    /// <summary>0.10.1 (TWR's town impacts): <paramref name="people"/> townsfolk downed or killed lose the town their share of its making for
    /// <paramref name="days"/> (a share = what the place makes a day over its people), taken from its stock of those goods, booked Lost.
    /// Emits <c>townsfolk_downed</c> / <c>townsfolk_killed</c>. Returns the goods lost.</summary>
    public double ApplyWorkLost(string? nodeId, int people, double days, bool killed)
    {
        if (Find(nodeId) is not { Counted: null } n || people <= 0 || !(days > 0) || !double.IsFinite(days)) return 0;
        int pop = Math.Max(1, n.Residents + n.Soldiers);
        double share = Math.Min(1.0, (double)people / pop) * Math.Min(days, 30);
        double lost = 0;
        foreach (var g in Goods.All)
        {
            if (g is Good.Labour or Good.Arms or Good.Contraband) continue;
            double rate = n.Make[(int)g];
            if (!(rate > 0) || !double.IsFinite(rate)) continue;
            lost += Take(n, g, rate * share, Lost);
        }
        Emit(killed ? "townsfolk_killed" : "townsfolk_downed", n.Id, "", n.Holder.Faction, Good.Grain, people);
        return lost;
    }

    /// <summary>Goods leaving to outside (the player buying, a raid's loot): up to what is there. Returns what came out.</summary>
    public double RemoveStock(string? node, string? key, double amount) =>
        Find(node) is { Counted: null } n && Goods.TryParse(key, out var g) ? Take(n, g, amount, Out) : 0;

    // ---- siege and raid shocks (Layer 6, design sections 2, 3, 6) ----

    /// <summary>Transitions a place's siege state. Starting a siege raises adjacent road risk and emits <c>siege_began</c>;
    /// lifting a siege triggers 7-day repair recovery (2x materials upkeep) and emits <c>siege_lifted</c>.</summary>
    public bool SetBesieged(string? nodeId, bool besieged)
    {
        var n = Find(nodeId);
        if (n == null || n.Besieged == besieged) return false;
        n.Besieged = besieged;
        bool news = n.Residents + n.Soldiers > 0 && !n.Asleep;                // 0.16.0: a siege of an empty ruin cuts nobody's supplies
        if (besieged)
        {
            if (Roads != null)
                foreach (var e in Roads.Neighbors(n.Id))
                    if (e.HostileBandsNear < 5) e.HostileBandsNear++;
            if (news) Emit("siege_began", n.Id, "", n.Holder.Faction, Good.Arms, n.Soldiers);
        }
        else
        {
            n.RecoveryHours = Math.Max(n.RecoveryHours, Cfg.SiegeRecoveryHours);
            if (news) Emit("siege_lifted", n.Id, "", n.Holder.Faction, Good.Materials, n.Residents);
        }
        return true;
    }

    /// <summary>Applies a town/farm raid shock: removes up to <paramref name="lossFraction"/> of goods (food, materials, iron, arms,
    /// contraband), sends half home to <paramref name="raiderNodeId"/> if present, on the road (<see cref="SendLootHome"/>), and destroys the rest in Lost (C2 exact),
    /// triggers repair recovery, and emits <c>town_raided</c>. Returns total units lost from the raided node.</summary>
    public double ApplyRaidShock(string? nodeId, string? raiderNodeId = null, double? lossFraction = null, string? raiderFaction = null)
    {
        var n = Find(nodeId);
        if (n == null || n.Counted != null) return 0;                       // 0.18.0: a real raid on a counted town shows in its boxes
        double frac = lossFraction ?? Cfg.RaidLossFrac;
        if (!(frac > 0) || !double.IsFinite(frac)) return 0;
        frac = Math.Clamp(frac, 0, Cfg.MaxRaidLossFrac);

        var raider = !string.IsNullOrEmpty(raiderNodeId) && !string.Equals(raiderNodeId, n.Id, StringComparison.Ordinal)
            ? Find(raiderNodeId) : null;

        double total = 0;
        var loot = new double[Goods.Count];
        double allowed = AllowedFood(n);
        double foodFrac = allowed > 0 ? Math.Min(frac, Math.Max(0, allowed - FoodFloor(n)) / allowed) : frac;   // raids leave the floor (0.9.1)
        foreach (var g in Goods.All)
        {
            if (g == Good.Labour) continue;
            int i = (int)g;
            double take = n.Stock[i] * (Goods.IsFood(g) && n.Culture.Eats(g) ? foodFrac : frac);
            if (!(take > 0) || !double.IsFinite(take)) continue;
            n.Stock[i] -= take;
            total += take;
            if (raider != null)
            {
                loot[i] = take * Math.Clamp(Cfg.RaidLootShare, 0, 1);
                Lost[i] += take - loot[i];
            }
            else
            {
                Lost[i] += take;
            }
        }

        if (total > 0)
        {
            n.RecoveryHours = Math.Max(n.RecoveryHours, Cfg.RaidRecoveryHours);
            Emit("town_raided", n.Id, raider?.Id ?? "", raiderFaction ?? n.Holder.Faction, Good.Grain, total);
            if (raider != null) SendLootHome(n, raider, string.IsNullOrEmpty(raiderFaction) ? raider.Holder.Faction : raiderFaction, loot);
        }
        return total;
    }

    /// <summary>0.14.0: raids whose loot set off, came home, was lost on the way, or was too little (or too many parties out) to carry.</summary>
    public long LootSent, LootHome, LootLost, LootLeft;

    /// <summary>The raiders' nearest place to <paramref name="target"/>, a lair only when they hold nothing else; null when they hold nothing.</summary>
    public Node? RaiderHome(string? faction, Node target)
    {
        if (string.IsNullOrEmpty(faction)) return null;
        Node? best = null;
        double bestScore = double.PositiveInfinity;
        foreach (var n in _nodes)
        {
            if (ReferenceEquals(n, target) || n.Holder.Unpeopled || n.IsPlayerBase || !string.Equals(n.Holder.Faction, faction, StringComparison.Ordinal)) continue;
            double d = Distance(n, target) + (n.Kind == PlaceKind.Lair ? 1e9 : n.Asleep ? 1e8 : 0);
            if (d < bestScore) { bestScore = d; best = n; }
        }
        return best;
    }

    static double Distance(Node a, Node b)
    {
        double dx = a.X - b.X, dz = a.Z - b.Z, d = Math.Sqrt(dx * dx + dz * dz);
        return double.IsFinite(d) ? d : 1e8;
    }

    /// <summary>The loot leaves with the raiders: by road where they can pass, else straight across country. It is theirs only once they are
    /// home. A world without roads moves nothing, so there it arrives at once (as before 0.14.0).</summary>
    void SendLootHome(Node from, Node home, string faction, double[] loot)
    {
        double sum = 0;
        int main = -1;
        for (int i = 0; i < loot.Length; i++)
        {
            sum += loot[i];
            if (loot[i] > 0 && (main < 0 || loot[i] > loot[main])) main = i;
        }
        if (main < 0) return;
        if (Roads == null) { for (int i = 0; i < loot.Length; i++) DeliverCargo(home, (Good)i, loot[i]); return; }
        int abroad = 0;
        foreach (var c in _caravans) if (c.Loot) abroad++;
        if (sum < Cfg.MinLoot || abroad >= Cfg.MaxLootParties)
        {
            for (int i = 0; i < loot.Length; i++) Lost[i] += loot[i];
            LootLeft++;
            return;
        }
        var path = Roads.FindPath(from.Id, home.Id, id => Find(id) is { } p && !Hostile(faction, p.Holder.Faction), Cfg, Cfg.MaxRouteCost)?.Path;
        double amount = loot[main];
        loot[main] = 0;
        _caravans.Add(new Caravan
        {
            Id = _nextCaravanId++, Faction = faction, From = from.Id, To = home.Id, Good = (Good)main, Amount = amount, Extra = loot, Loot = true,
            Escort = Cfg.LootEscort, Path = path is { Length: >= 2 } ? path : [from.Id, home.Id],
        });
        LootSent++;
    }

    /// <summary>Clears a lair's threat from nearby roads (design sections 3 and 11), immediately lowering road risk. Returns edges calmed.</summary>
    public int ClearLair(string? lairNodeId, double radius = 3500.0)
    {
        if (Roads == null || string.IsNullOrEmpty(lairNodeId)) return 0;
        var lair = Find(lairNodeId);
        double r2 = radius > 0 && double.IsFinite(radius) ? radius * radius : 0;
        int calmed = 0;
        foreach (var e in Roads.Edges)
        {
            if (e.LairsNear <= 0) continue;
            bool match = string.Equals(e.From, lairNodeId, StringComparison.Ordinal) || string.Equals(e.To, lairNodeId, StringComparison.Ordinal);
            if (!match && lair != null && r2 > 0)
            {
                var a = Find(e.From);
                var b = Find(e.To);
                if (a != null && b != null)
                {
                    double mx = 0.5 * (a.X + b.X) - lair.X;
                    double mz = 0.5 * (a.Z + b.Z) - lair.Z;
                    if (mx * mx + mz * mz <= r2) match = true;
                }
            }
            if (match) { e.LairsNear--; calmed++; }
        }
        if (calmed > 0) Emit("lair_cleared", lairNodeId, "", lair?.Holder.Faction ?? "", Good.Arms, calmed);
        return calmed;
    }

    // ---- money, treasuries, and player bases (Layer 4, design sections 5 and 10) ----

    /// <summary>Normal (day-1) treasury in cats for <paramref name="n"/>. Lairs and fauna hold 0.</summary>
    public double TargetTreasury(Node n)
    {
        if (n.Kind == PlaceKind.Lair || n.Holder.Unpeopled) return 0;
        double people = Math.Max(0, n.Residents) + Math.Max(0, n.Soldiers);
        double t = Math.Max(Cfg.MinTargetTreasury, people * Cfg.BaseTreasuryPerPerson);
        return double.IsFinite(t) && t > 0 ? t : 0;
    }

    /// <summary>Maximum treasury in cats before excess spills into <see cref="MoneySink"/>.</summary>
    public double TreasuryCap(Node n)
    {
        double c = TargetTreasury(n) * Cfg.TreasuryCapMult;
        return double.IsFinite(c) && c >= 0 ? c : 0;
    }

    /// <summary>Shop purse liquidity multiplier for <paramref name="n"/>: 1.0 at target treasury, bounded in [ShopPurseMin, ShopPurseMax].</summary>
    public double ShopPurseMultiplier(Node n)
    {
        double t = TargetTreasury(n);
        if (t < 1) return 1.0;
        double r = Math.Max(0, n.Treasury) / t;
        if (!double.IsFinite(r)) return 1.0;
        if (r < 1.0)
        {
            double d = 1.0 - r;
            return Math.Clamp(1.0 - (1.0 - Cfg.ShopPurseMin) * d * d, Cfg.ShopPurseMin, Cfg.ShopPurseMax);
        }
        double over = r - 1.0;
        return Math.Clamp(Cfg.ShopPurseMax - (Cfg.ShopPurseMax - 1.0) / (1.0 + over * over), Cfg.ShopPurseMin, Cfg.ShopPurseMax);
    }

    /// <summary>Settles payment between two different-bloc towns on caravan delivery (conserved between treasuries; cap overflow to MoneySink).</summary>
    void SettleCaravanPayment(Node? seller, Node? buyer, Good g, double amount)
    {
        if (seller == null || buyer == null || buyer.Counted != null || seller == buyer || !(amount > 0) || !double.IsFinite(amount)) return;
        if (string.Equals(seller.Holder.Bloc, buyer.Holder.Bloc, StringComparison.Ordinal)) return;
        double gross = amount * Cfg.CaravanUnitValue * PriceMultiplier(buyer, g) * TownPrice(buyer, g);
        if (!(gross > 0) || !double.IsFinite(gross)) return;
        double paid = Math.Min(buyer.Treasury, gross);
        if (!(paid > 0)) return;
        buyer.Treasury -= paid;

        double sellerRoom = Math.Max(0, TreasuryCap(seller) - seller.Treasury);
        double kept = Math.Min(sellerRoom, paid);
        seller.Treasury += kept;
        if (paid > kept) MoneySink += paid - kept;
    }

    /// <summary>Records money flow from a player trade: positive <paramref name="catsDelta"/> = player paid the town (buy);
    /// negative = town paid the player (sell). Strictly conserved in MoneyIn / MoneyOut / MoneySink.</summary>
    public double RecordPlayerTradeMoney(string? nodeId, double catsDelta)
    {
        var n = Find(nodeId);
        if (n == null || !double.IsFinite(catsDelta) || catsDelta == 0) return 0;
        if (catsDelta > 0)
        {
            MoneyIn += catsDelta;
            double room = Math.Max(0, TreasuryCap(n) - n.Treasury);
            double kept = Math.Min(room, catsDelta);
            n.Treasury += kept;
            if (catsDelta > kept) MoneySink += catsDelta - kept;
            return kept;
        }
        double pay = Math.Min(n.Treasury, -catsDelta);
        n.Treasury -= pay;
        MoneyOut += pay;
        return -pay;
    }

    /// <summary>Adds or updates a player-built outpost on the supply network and connects it to up to 3 nearby non-lair towns on <see cref="Roads"/>.</summary>
    public Node RegisterPlayerBase(
        string id,
        double x,
        double z,
        int residents = 10,
        int soldiers = 5,
        Culture? culture = null,
        double connectRadius = 15_000.0)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Player base id required.", nameof(id));
        if (_byId.TryGetValue(id, out var existing))
        {
            existing.X = x;
            existing.Z = z;
            existing.Residents = Math.Max(0, residents);
            existing.Soldiers = Math.Max(0, soldiers);
            existing.IsPlayerBase = true;
            return existing;
        }

        var profile = new Profile("Player", "Player");
        var cult = culture ?? new Culture("player", new HashSet<Good>());
        var node = new Node(id, PlaceKind.Base, profile, cult)
        {
            X = x,
            Z = z,
            Residents = Math.Max(0, residents),
            Soldiers = Math.Max(0, soldiers),
            IsPlayerBase = true,
        };
        _nodes.Add(node);
        _byId[id] = node;
        SeedNode(node);

        if (Roads != null)
        {
            var candidates = new List<(Node Target, double Dist)>();
            foreach (var other in _nodes)
            {
                if (other == node || other.Kind == PlaceKind.Lair || other.Holder.Unpeopled) continue;
                double dx = other.X - x, dz = other.Z - z;
                double d = Math.Sqrt(dx * dx + dz * dz);
                if (double.IsFinite(d)) candidates.Add((other, d));
            }
            candidates.Sort((a, b) => a.Dist.CompareTo(b.Dist));
            int linked = 0;
            foreach (var (target, dist) in candidates)
            {
                if (linked >= 3 || (linked >= 1 && dist > connectRadius)) break;
                Roads.Add(node.Id, target.Id, Math.Max(1.0, dist), 0.04, overland: true);
                linked++;
            }
        }

        Emit("player_base_joined", node.Id, "", "Player", Good.Materials, residents + soldiers);
        return node;
    }

    /// <summary>0.18.0: a player town counted by what is really in it (<see cref="TownCount"/>). Its stock becomes the boxes' and its people the
    /// counted ones; the difference is booked In or Out, so the ledger still balances. Null: back to Supply Lines' own estimate, from the last count on.
    /// False for a place that is not a player base.</summary>
    public bool SetCounted(string? nodeId, TownCount? count)
    {
        if (Find(nodeId) is not { IsPlayerBase: true } n) return false;
        n.Counted = count;
        if (count == null) return true;
        n.Residents = Math.Max(0, count.Residents);
        n.Soldiers = Math.Max(0, count.Guards);
        for (int g = 0; g < Goods.Count; g++)
        {
            double now = g < count.Stock.Length ? Pos(count.Stock[g]) : 0, was = n.Stock[g];
            if (now > was) In[g] += now - was; else Out[g] += was - now;
            n.Stock[g] = now;
        }
        return true;
    }

    public double TotalTreasury() { double s = 0; foreach (var n in _nodes) s += n.Treasury; return s; }

    /// <summary>Relative money conservation error (Layer 4 claim): MoneyOpening + MoneyIn - MoneyOut - MoneySink == TotalTreasury().</summary>
    public double MoneyLedgerError()
    {
        double flow = MoneyOpening + MoneyIn + MoneyOut + MoneySink;
        return Math.Abs(MoneyOpening + MoneyIn - MoneyOut - MoneySink - TotalTreasury()) / (1 + flow);
    }

    // ---- caravans (Layer 2, design section 3) ----

    bool Hostile(string a, string b) =>
        !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && !string.Equals(a, b, StringComparison.Ordinal) && (IsHostile?.Invoke(a, b) ?? false);

    public double DailyNeed(Node n, Good g) => g switch
    {
        _ when n.Asleep => 0,
        Good.Materials => Cfg.CivMaterials * Math.Max(0, n.Residents) * (n.RecoveryHours > 0 ? Cfg.RecoveryMaterials : 1),
        Good.Arms => Cfg.SoldierArms * Math.Max(0, n.Soldiers),
        Good.Iron => Pos(n.Smithy),
        _ when Goods.IsFood(g) => n.Culture.Eats(g) ? FoodNeed(n) : 0,
        _ => 0,
    };

    /// <summary>Total cargo of good <paramref name="g"/> currently carried by active caravans (part of claim C2's ledger).</summary>
    public double InTransit(Good g)
    {
        double s = 0;
        foreach (var c in _caravans) s += c.Carried(g);
        return s;
    }

    /// <summary>World X/Z position of a caravan interpolated along its current edge.</summary>
    public (double X, double Z) CaravanPosition(Caravan c)
    {
        var a = Find(c.CurrentFrom);
        var b = Find(c.CurrentTo);
        if (a == null && b == null) return (0, 0);
        if (a == null) return (b!.X, b.Z);
        if (b == null) return (a.X, a.Z);
        double t = Math.Clamp(c.Progress, 0, 1);
        return (a.X + (b.X - a.X) * t, a.Z + (b.Z - a.Z) * t);
    }

    /// <summary>Records an external or subsystem supply event (e.g. ruin rebuilt) on the world news feed.</summary>
    public void RecordEvent(string key, string node, string otherNode, string faction, Good g, double amount) =>
        Emit(key, node, otherNode, faction, g, amount);

    void Emit(string key, string node, string otherNode, string faction, Good g, double amount)
    {
        if (_events.Count >= MaxEvents) _events.RemoveAt(0);
        _events.Add(new SupplyEvent(_nextEventSeq++, Hours, key, node, otherNode, faction, Goods.Key(g), amount));
    }

    /// <summary>0.11.2 (EconomyApi v4): records an external economy event (e.g. bank deposit/loan/default) into the News ring buffer.</summary>
    public bool EmitExternal(string key, string node, string otherNode, string faction, string goodKey, double amount)
    {
        if (string.IsNullOrWhiteSpace(key) || !double.IsFinite(amount)) return false;
        if (_events.Count >= MaxEvents) _events.RemoveAt(0);
        _events.Add(new SupplyEvent(_nextEventSeq++, Hours, key.Trim(), node ?? "", otherNode ?? "", faction ?? "", goodKey ?? "", Math.Max(0, amount)));
        return true;
    }

    /// <summary>Delivers cargo into <paramref name="dest"/> up to its cap; any overflow is counted as <see cref="Lost"/> so C2 holds.</summary>
    void DeliverCargo(Node? dest, Good g, double amount)
    {
        if (!(amount > 0) || !double.IsFinite(amount)) return;
        int i = (int)g;
        if (dest == null || dest.Counted != null) { Lost[i] += amount; return; }   // 0.18.0: nothing is put in the player's boxes
        double room = Math.Max(0, Cap(dest, g) - dest.Stock[i]);
        double kept = Math.Min(room, amount);
        dest.Stock[i] += kept;
        dest.Arrived += kept;
        if (amount > kept) Lost[i] += amount - kept;
    }

    /// <summary>A caravan reached its place: its goods go in. Loot whose home fell to the raiders' enemies on the way is lost.</summary>
    void Arrive(int index)
    {
        var c = _caravans[index];
        var dest = Find(c.To);
        bool home = !c.Loot || (dest != null && !Hostile(c.Faction, dest.Holder.Faction));
        if (home) DeliverAll(dest, c); else DeliverAll(null, c);
        if (c.Loot) { if (home) LootHome++; else LootLost++; }
        Emit(!c.Loot ? "caravan_arrived" : home ? "loot_home" : "loot_lost", c.Loot ? c.To : c.From, c.Loot ? c.From : c.To, c.Faction, c.Good, c.Total);
        RemoveCaravan(index, home);
    }

    /// <summary>Everything a caravan carries into <paramref name="dest"/>, or lost for good (null).</summary>
    void DeliverAll(Node? dest, Caravan c)
    {
        DeliverCargo(dest, c.Good, c.Amount);
        if (c.Extra != null) for (int i = 0; i < c.Extra.Length; i++) DeliverCargo(dest, (Good)i, c.Extra[i]);
    }

    void EmitRobbed(Caravan c, string at, string other)
    {
        if (c.Loot) LootLost++;
        Emit(c.Loot ? "loot_lost" : "caravan_raided", at, c.Loot ? c.From : other, c.Faction, c.Good, c.Total);
    }

    public Caravan? FindCaravan(long id)
    {
        foreach (var c in _caravans) if (c.Id == id) return c;
        return null;
    }

    /// <summary>Settles an external (real-squad) caravan's arrival: delivers cargo into destination stock and removes it (C2 preserved).</summary>
    public bool ArriveExternal(long caravanId)
    {
        for (int i = 0; i < _caravans.Count; i++)
        {
            if (_caravans[i].Id != caravanId) continue;
            Arrive(i);
            return true;
        }
        return false;
    }

    /// <summary>Settles an external (real-squad) caravan wiped out in the world: cargo is lost for good (C2 preserved).</summary>
    public bool LoseExternal(long caravanId)
    {
        for (int i = 0; i < _caravans.Count; i++)
        {
            if (_caravans[i].Id != caravanId) continue;
            var c = _caravans[i];
            DeliverAll(null, c);
            EmitRobbed(c, c.CurrentFrom, c.CurrentTo);
            RemoveCaravan(i, false);
            return true;
        }
        return false;
    }

    void StepCaravans(double hours)
    {
        if (Roads == null || _caravans.Count == 0) return;
        int day = (int)Math.Floor(Hours / 24.0);
        double distBudget = Cfg.CaravanSpeed * hours;

        for (int idx = _caravans.Count - 1; idx >= 0; idx--)
        {
            var c = _caravans[idx];
            if (c.External) continue;
            if (c.Path.Length < 2 || c.Hop < 0 || c.Hop >= c.Path.Length - 1)
            {
                if (c.Loot) { Arrive(idx); continue; }
                DeliverCargo(Find(c.To), c.Good, c.Amount);
                RemoveCaravan(idx, true);
                continue;
            }

            double remaining = distBudget;
            bool finished = false;
            int guard = 0;
            while (remaining > 0 && !finished && guard++ < 64)
            {
                string u = c.Path[c.Hop], v = c.Path[c.Hop + 1];
                var edge = Roads.FindEdge(u, v);
                double edgeCost = edge != null ? edge.Cost : c.Loot && Find(u) is { } pu && Find(v) is { } pv ? Math.Max(1.0, Distance(pu, pv)) : 1.0;

                // Raid roll once per edge (deterministic hash on seed, caravan, edge, day)
                if (!c.RaidedThisEdge)
                {
                    c.RaidedThisEdge = true;
                    double risk = edge != null ? Roads.Risk(edge, Cfg) : c.Loot ? Cfg.LootOverlandRisk : 0;
                    double p = risk / (1.0 + Math.Max(0, c.Escort) / Math.Max(1e-6, Cfg.EscortScale));
                    if (p > 0 && HashUnit(RngSeed, (ulong)c.Id, (ulong)(edge?.Index ?? c.Hop), (ulong)day) < p)
                    {
                        var raiderNode = FindNearestRaiderNode(u, v, c.Faction);
                        DeliverAll(raiderNode, c);
                        EmitRobbed(c, u, v);
                        RemoveCaravan(idx, false);
                        finished = true;
                        break;
                    }
                }

                double needDist = (1.0 - c.Progress) * edgeCost;
                if (remaining < needDist)
                {
                    c.Progress += remaining / edgeCost;
                    remaining = 0;
                }
                else
                {
                    remaining -= needDist;
                    c.Hop++;
                    c.Progress = 0;
                    c.RaidedThisEdge = false;

                    if (c.Hop >= c.Path.Length - 1)
                    {
                        if (c.Loot) { Arrive(idx); finished = true; break; }
                        var dest = Find(c.To);
                        if (c.Smuggler && !c.Returning && dest != null && dest.Culture.ContrabandIllegal)
                        {
                            // Gate bust check: ONLY in towns where contraband is illegal (never in swamper/lawless towns, claim C6)
                            double bustP = Math.Clamp(Cfg.SmuggleBaseBust + Cfg.SmuggleBustPerSoldier * Math.Max(0, dest.Soldiers), 0, Cfg.SmuggleMaxBust);
                            if (bustP > 0 && HashUnit(RngSeed ^ 0xB057_0001UL, (ulong)c.Id, (ulong)c.Path.Length, (ulong)day) < bustP)
                            {
                                Lost[(int)c.Good] += c.Amount;
                                Emit("contraband_seized", dest.Id, c.From, c.Faction, c.Good, c.Amount);
                                RemoveCaravan(idx, false);
                                finished = true;
                                break;
                            }
                        }
                        DeliverCargo(dest, c.Good, c.Amount);
                        if (!c.Smuggler && !c.Returning) SettleCaravanPayment(Find(c.From), dest, c.Good, c.Amount);
                        Emit("caravan_arrived", c.From, c.To, c.Faction, c.Good, c.Amount);
                        RemoveCaravan(idx, true);
                        finished = true;
                        break;
                    }

                    // Turned back check at each hop: if destination became hostile or besieged, head back
                    if (!c.Returning && !c.Loot && Find(c.To) is { } d && (d.Besieged || Hostile(c.Faction, d.Holder.Faction) || NoGo(c.Faction, d)))
                    {
                        c.Returning = true;
                        var rev = new string[c.Hop + 1];
                        for (int k = 0; k <= c.Hop; k++) rev[k] = c.Path[c.Hop - k];
                        c.Path = rev;
                        c.To = rev[^1];
                        c.Hop = 0;
                        c.Progress = 0;
                        c.RaidedThisEdge = false;
                        Emit("route_cut", c.CurrentFrom, d.Id, c.Faction, c.Good, c.Amount);
                    }
                }
            }
        }
    }

    void RemoveCaravan(int index, bool arrived)
    {
        var c = _caravans[index];
        _caravans.RemoveAt(index);
        CaravanEnded?.Invoke(this, c, arrived);
    }

    /// <summary>0.13.0: sends the rich caravan off (<see cref="TreasureRuns"/>): its goods leave <paramref name="from"/>'s stores into transit.
    /// Its id, or -1 (nothing changed) for an amount or a path that can't be.</summary>
    internal long DispatchTreasure(Node from, Node to, Good good, double amount, double escort, string[] path)
    {
        int g = (int)good;
        if (!(amount > 0) || !(from.Stock[g] >= amount) || path.Length < 2) return -1;
        from.Stock[g] -= amount;
        var c = new Caravan
        {
            Id = _nextCaravanId++, Faction = from.Holder.Faction, From = from.Id, To = to.Id, Good = good, Amount = amount, Escort = escort, Path = path,
        };
        _caravans.Add(c);
        return c.Id;
    }

    Node? FindNearestRaiderNode(string uId, string vId, string caravanFaction)
    {
        Node? best = null;
        double bestDist = double.PositiveInfinity;
        var u = Find(uId);
        double mx = u != null ? u.X : 0, mz = u != null ? u.Z : 0;
        if (Find(vId) is { } v && u != null) { mx = 0.5 * (u.X + v.X); mz = 0.5 * (u.Z + v.Z); }
        foreach (var n in _nodes)
        {
            if (n.Asleep || n.Counted != null || n.Kind == PlaceKind.Lair || n.Holder.Unpeopled || string.IsNullOrEmpty(n.Holder.Faction)) continue;   // 0.16.0: loot feeds a camp, not a lab
            if (!Hostile(caravanFaction, n.Holder.Faction)) continue;
            double dx = n.X - mx, dz = n.Z - mz;
            double d2 = dx * dx + dz * dz;
            if (d2 < bestDist) { bestDist = d2; best = n; }
        }
        return best;
    }

    const double RepairUrgency = 1e-6;

    bool CanDispatch() => _caravans.Count < Cfg.MaxCaravans;

    void DispatchCaravans()
    {
        if (Roads == null || !CanDispatch() || _nodes.Count == 0) return;

        int activeSmugglers = 0;
        foreach (var c in _caravans) if (c.Smuggler) activeSmugglers++;

        double maxDist2 = Cfg.MaxRouteCost * Cfg.MaxRouteCost;
        int dispatched = 0, pathChecks = 0;
        int nCount = _nodes.Count;
        int start = _dispatchCursor % nCount;

        // Rotating bounded scan keeps 300-place steps well under 0.2 ms while serving every town fairly
        for (int step = 0; step < nCount && dispatched < MaxDispatchesPerStep && pathChecks < MaxPathChecksPerStep; step++)
        {
            if (!CanDispatch()) break;
            var u = _nodes[(start + step) % nCount];
            _dispatchCursor = (start + step + 1) % nCount;
            _inReach = null;
            DispatchVisits++;
            if (u.Asleep || u.Counted != null || u.Besieged || u.Holder.Unpeopled || u.Kind == PlaceKind.Lair || string.IsNullOrEmpty(u.Holder.Faction)) continue;
            if (Roads.Neighbors(u.Id).Count == 0) continue;

            // Try each legal tradeable good (never Labour or Contraband in legal caravans, claim C6)
            foreach (var g in Goods.All)
            {
                if (!CanDispatch() || dispatched >= MaxDispatchesPerStep || pathChecks >= MaxPathChecksPerStep) break;
                if (g is Good.Labour or Good.Contraband) continue;

                double capU = Cap(u, g);
                if (capU < 2) continue;
                double stockU = u.Stock[(int)g];
                double minKeep = Cfg.SurplusReserveDays * DailyNeed(u, g);
                double surplusBloc = stockU - Math.Max(Cfg.BlocSurplusCapFrac * capU, minKeep);
                double surplusTrade = stockU - Math.Max(Cfg.TradeSurplusCapFrac * capU, minKeep);
                // 0.15.2: a place that grows food for others (Node.Feeds) sends it to them once its own reserve is safe, not only when its store
                // is nearly full (Admag took about 60 days to fill first, and the Great Fortress went hungry from day 30). Never to another
                // such place, so two of them cannot pass the same food back and forth.
                double surplusFeed = Goods.IsFood(g) && u.Feeds > 0 ? Math.Max(surplusBloc, stockU - minKeep) : surplusBloc;
                if (surplusFeed < 1.0 && surplusTrade < 1.0) continue;

                // 1. Bloc supply first (same bloc, most urgent reachable receiver whose culture allows g)
                Node? bestDest = null;
                string[]? bestPath = null;
                double bestScore = 0;
                bool isBlocDispatch = false, priceLed = false;

                if (surplusFeed >= 1.0 && !string.IsNullOrEmpty(u.Holder.Bloc))
                {
                    foreach (var v in _nodes)
                    {
                        if (pathChecks >= MaxPathChecksPerStep) break;
                        if (ReferenceEquals(u, v) || v.Besieged || v.Kind == PlaceKind.Lair || v.Holder.Unpeopled) continue;
                        if (!string.Equals(v.Holder.Bloc, u.Holder.Bloc, StringComparison.Ordinal)) continue;
                        if (surplusBloc < 1.0 && v.Feeds > 0) continue;
                        // 0.16.0: a sleeping place gets only what its next repair takes, and only when no town needs the load
                        bool repair = v.Asleep && g == Good.Materials && v.Stock[(int)g] < v.RepairMaterials;
                        if (v.Asleep && !repair) continue;
                        if (Goods.IsFood(g) && !v.Culture.Eats(g)) continue; // claim C6
                        double dx = u.X - v.X, dz = u.Z - v.Z;
                        if (dx * dx + dz * dz > maxDist2 || v.Counted != null) continue;

                        double capV = Cap(v, g);
                        if (capV < 2) continue;
                        double stockV = Goods.IsFood(g) ? AllowedFood(v) : v.Stock[(int)g];
                        double refCap = Goods.IsFood(g) ? FoodCap(v) : capV;
                        double needDays = DailyNeed(v, g) * Cfg.NeedReserveDays;
                        if (!repair && stockV >= Cfg.BlocNeedCapFrac * refCap && stockV >= needDays) continue;

                        double room = capV - v.Stock[(int)g];
                        if (room < 1.0) continue;

                        double urgency = repair ? RepairUrgency : 1.0 - stockV / Math.Max(1.0, refCap);
                        if (urgency <= bestScore) continue;

                        var route = Route(u, v, ref pathChecks);
                        if (route is { } r) { bestDest = v; bestPath = r.Path; bestScore = urgency; isBlocDispatch = true; }
                    }
                }

                // 2. Peaceful trade (non-hostile, price gap >= 1.25x, destination culture allows g). 0.15.0: the gap counts what each culture
                // pays too. Food goes to the towns short of it first, in the old order; only then to one that just pays well.
                if (bestDest == null && surplusTrade >= 1.0 && pathChecks < MaxPathChecksPerStep)
                {
                    double priceU = PriceMultiplier(u, g), townU = TownPrice(u, g);
                    foreach (var v in _nodes)
                    {
                        if (pathChecks >= MaxPathChecksPerStep) break;
                        if (ReferenceEquals(u, v) || v.Asleep || v.Besieged || v.Kind == PlaceKind.Lair || v.Holder.Unpeopled) continue;
                        if (string.IsNullOrEmpty(v.Holder.Faction) || Hostile(u.Holder.Faction, v.Holder.Faction)) continue;
                        if (Goods.IsFood(g) && !v.Culture.Eats(g)) continue; // claim C6
                        double dx = u.X - v.X, dz = u.Z - v.Z;
                        if (dx * dx + dz * dz > maxDist2 || v.Counted != null) continue;

                        double capV = Cap(v, g);
                        double room = capV - v.Stock[(int)g];
                        if (capV < 2 || room < 1.0) continue;

                        double need = PriceMultiplier(v, g) / Math.Max(0.01, priceU);
                        double ratio = need * TownPrice(v, g) / Math.Max(0.01, townU);
                        bool isShort = need >= Cfg.TradePriceGap;
                        if (!isShort && ratio < Cfg.TradePriceGap) continue;
                        if (isShort && Goods.IsFood(g)) ratio = HungryFirst + need;
                        if (ratio <= bestScore) continue;

                        var route = Route(u, v, ref pathChecks);
                        if (route is { } r) { bestDest = v; bestPath = r.Path; bestScore = ratio; priceLed = !isShort; }
                    }
                }

                if (bestDest != null && bestPath != null && bestPath.Length >= 2)
                {
                    double avail = !isBlocDispatch ? surplusTrade : bestDest.Feeds > 0 ? surplusBloc : surplusFeed;
                    double room = Math.Max(0, Cap(bestDest, g) - bestDest.Stock[(int)g]);
                    double q = Math.Min(Math.Min(avail, room), Cfg.PackSize);
                    if (q >= 1.0 && u.Stock[(int)g] >= q)
                    {
                        // Cargo leaves u's stock at departure directly into transit (net ledger change = 0)
                        u.Stock[(int)g] -= q;
                        _caravans.Add(new Caravan
                        {
                            Id = _nextCaravanId++,
                            Faction = u.Holder.Faction,
                            From = u.Id,
                            To = bestDest.Id,
                            Good = g,
                            Amount = q,
                            Escort = Cfg.DefaultEscort,
                            Smuggler = false,
                            Path = bestPath,
                            Hop = 0,
                            Progress = 0,
                        });
                        dispatched++;
                        if (priceLed) PriceTrips++;
                    }
                }
            }

            // 3. Smugglers (Layer 5): contraband from legal producers (e.g. swamp villages) to illegal high-markup markets
            if (CanDispatch() && dispatched < MaxDispatchesPerStep && pathChecks < MaxPathChecksPerStep
                && activeSmugglers < Cfg.MaxSmugglers && !u.Culture.ContrabandIllegal)
            {
                double capC = Cap(u, Good.Contraband);
                double surplusC = u.Stock[(int)Good.Contraband] - Cfg.SmuggleSurplusCapFrac * capC;
                if (capC >= 2 && surplusC >= 1.0)
                {
                    Node? bestTarget = null;
                    string[]? bestRoute = null;
                    double bestProfit = 0;
                    foreach (var v in _nodes)
                    {
                        if (pathChecks >= MaxPathChecksPerStep) break;
                        if (ReferenceEquals(u, v) || v.Asleep || v.Besieged || v.Kind == PlaceKind.Lair || v.Holder.Unpeopled) continue;
                        if (!v.Culture.ContrabandIllegal || v.Culture.ContrabandMarkup <= 1.0) continue;
                        double dx = u.X - v.X, dz = u.Z - v.Z;
                        if (dx * dx + dz * dz > maxDist2 || v.Counted != null) continue;
                        double capV = Cap(v, Good.Contraband);
                        double room = capV - v.Stock[(int)Good.Contraband];
                        if (capV < 2 || room < 1.0 || v.Stock[(int)Good.Contraband] >= Cfg.SmuggleNeedCapFrac * capV) continue;

                        double profit = v.Culture.ContrabandMarkup * PriceMultiplier(v, Good.Contraband);
                        if (profit <= bestProfit) continue;
                        var route = Route(u, v, ref pathChecks);
                        if (route is { } r) { bestTarget = v; bestRoute = r.Path; bestProfit = profit; }
                    }
                    if (bestTarget != null && bestRoute != null && bestRoute.Length >= 2)
                    {
                        double room = Math.Max(0, Cap(bestTarget, Good.Contraband) - bestTarget.Stock[(int)Good.Contraband]);
                        double q = Math.Min(Math.Min(surplusC, room), Cfg.PackSize);
                        if (q >= 1.0 && u.Stock[(int)Good.Contraband] >= q)
                        {
                            u.Stock[(int)Good.Contraband] -= q;
                            _caravans.Add(new Caravan
                            {
                                Id = _nextCaravanId++,
                                Faction = u.Holder.Faction,
                                From = u.Id,
                                To = bestTarget.Id,
                                Good = Good.Contraband,
                                Amount = q,
                                Escort = Cfg.DefaultEscort,
                                Smuggler = true,
                                Path = bestRoute,
                                Hop = 0,
                                Progress = 0,
                            });
                            activeSmugglers++;
                            dispatched++;
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// The way from <paramref name="u"/> to <paramref name="v"/>, counted against the step's route checks. 0.19.2: in a world with more places
    /// than <see cref="SupplyConfig.WideSearchPlaces"/>, one search outward from the sender finds everywhere it can reach, and places it can't
    /// cost no check. Nine of ten checks went to those, so an overhaul's larger world came round to each farm too seldom to send its food. Never
    /// used in the base game's world, so its trade stays as it was balanced.
    /// </summary>
    (string[] Path, double Cost)? Route(Node u, Node v, ref int pathChecks)
    {
        if (_nodes.Count > Cfg.WideSearchPlaces)
        {
            if (_inReach == null) { pathChecks++; PathChecks++; _inReach = Roads!.Reachable(u.Id, id => CanPass(id, u.Holder.Faction), Cfg, Cfg.MaxRouteCost); }
            if (!_inReach.Contains(v.Id)) return null;
        }
        pathChecks++;
        PathChecks++;
        var route = Roads!.FindPath(u.Id, v.Id, id => CanPass(id, u.Holder.Faction), Cfg, Cfg.MaxRouteCost);
        if (route == null) PathMisses++;
        return route;
    }

    public bool CanPass(string nodeId, string faction)
    {
        var n = Find(nodeId);
        if (n == null || n.Besieged) return false;
        return !Hostile(faction, n.Holder.Faction) && !NoGo(faction, n);
    }

    bool NoGo(string faction, Node n) => !string.Equals(faction, n.Holder.Faction, StringComparison.Ordinal) && (IsNoGo?.Invoke(faction, n.Id) ?? false);

    internal static double HashUnit(ulong seed, ulong a, ulong b, ulong c)
    {
        ulong h = seed ^ (a * 0x9E3779B97F4A7C15UL) ^ (b * 0xBF58476D1CE4E5B9UL) ^ (c * 0x94D049BB133111EBUL);
        h ^= h >> 30; h *= 0xBF58476D1CE4E5B9UL;
        h ^= h >> 27; h *= 0x94D049BB133111EBUL;
        h ^= h >> 31;
        return (h >> 11) * (1.0 / (1UL << 53));
    }

    // ---- checks ----

    public double Total(Good g) { double s = 0; foreach (var n in _nodes) s += n.Stock[(int)g]; return s; }

    /// <summary>How far the ledger is off for good <paramref name="g"/>, relative to everything that passed through (claim C2).</summary>
    public double LedgerError(Good g)
    {
        int i = (int)g;
        double flow = Opening[i] + Made[i] + In[i] + Used[i] + Out[i] + Lost[i];
        return Math.Abs(Opening[i] + Made[i] + In[i] - Used[i] - Out[i] - Lost[i] - (Total(g) + InTransit(g))) / (1 + flow);
    }

    public const double LedgerTolerance = 1e-9;

    /// <summary>The state as one number (determinism and save checks, claim C10).</summary>
    public ulong StateHash()
    {
        ulong x = 1469598103934665603UL;
        void Mix(double d) { x ^= (ulong)BitConverter.DoubleToInt64Bits(d); x *= 1099511628211UL; }
        void MixLong(long v) { x ^= (ulong)v; x *= 1099511628211UL; }
        void MixStr(string s) { foreach (char c in s) { x ^= c; x *= 1099511628211UL; } }
        foreach (var n in _nodes)
        {
            MixStr(n.Id);
            foreach (double d in n.Stock) Mix(d);
            Mix(n.Hunger); Mix(n.RecoveryHours); Mix(n.Treasury);
            if (n.Counted != null) { MixLong(n.Residents); MixLong(n.Soldiers); }
        }
        foreach (var a in new[] { Opening, Made, In, Used, Out, Lost }) foreach (double d in a) Mix(d);
        Mix(MoneyOpening); Mix(MoneyIn); Mix(MoneyOut); Mix(MoneySink);
        if (_caravans.Count > 0 || Roads != null)
        {
            Mix(Hours);
            MixLong(_nextCaravanId);
            foreach (var c in _caravans)
            {
                MixLong(c.Id); MixStr(c.Faction); MixStr(c.From); MixStr(c.To);
                MixLong((long)c.Good); Mix(c.Amount); Mix(c.Escort);
                MixLong(c.Hop); Mix(c.Progress); MixLong(c.Returning ? 1 : 0); MixLong(c.RaidedThisEdge ? 1 : 0);
                if (c.Loot) { MixLong(2); if (c.Extra != null) foreach (double extra in c.Extra) Mix(extra); }
            }
        }
        return x;
    }

    static double Pos(double v) => v > 0 && double.IsFinite(v) ? v : 0;

    // ---- save ----

    const int Magic = 0x4C535A50, Version1 = 1, Version2 = 2, Version3 = 3, Version = 4, MaxNodes = 100_000, MaxSavedCaravans = 10_000, MaxPathLen = 256;

    public void Write(Stream s)
    {
        using var w = new BinaryWriter(s, System.Text.Encoding.UTF8, leaveOpen: true);
        // version 4 adds the loot; without any on the road the section stays version 3, which an older Supply Lines still reads
        bool loot = false;
        foreach (var c in _caravans) loot |= c.Loot;
        w.Write(Magic); w.Write(loot ? Version : Version3); w.Write(_nodes.Count);
        foreach (var n in _nodes)
        {
            w.Write(n.Id);
            foreach (double d in n.Stock) w.Write(d);
            w.Write(n.Hunger); w.Write(n.RecoveryHours); w.Write(n.Treasury);
        }
        foreach (var a in new[] { Opening, Made, In, Used, Out, Lost }) foreach (double d in a) w.Write(d);
        w.Write(Hours);
        w.Write(_nextCaravanId);
        w.Write(_caravans.Count);
        foreach (var c in _caravans)
        {
            w.Write(c.Id);
            w.Write(c.Faction);
            w.Write(c.From);
            w.Write(c.To);
            w.Write((int)c.Good);
            w.Write(c.Amount);
            w.Write(c.Escort);
            w.Write(c.Smuggler);
            w.Write(c.Hop);
            w.Write(c.Progress);
            w.Write(c.Returning);
            w.Write(c.RaidedThisEdge);
            w.Write(c.Path.Length);
            foreach (var p in c.Path) w.Write(p);
            if (!loot) continue;
            w.Write(c.Loot);
            if (!c.Loot) continue;
            w.Write(c.Packed);
            for (int g = 0; g < Goods.Count; g++) w.Write(c.Extra?[g] ?? 0);
        }
        w.Write(MoneyOpening); w.Write(MoneyIn); w.Write(MoneyOut); w.Write(MoneySink);
    }

    /// <summary>Reads a saved section. Throws only InvalidDataException, and then nothing has changed. Places the save doesn't know are
    /// seeded (their stock joins the opening); saved places the world no longer has are dropped (their stock counts as lost).</summary>
    public void Read(Stream s)
    {
        var saved = new Dictionary<string, (double[] Stock, double Hunger, double Rec, double Treasury)>(StringComparer.Ordinal);
        var ledgers = new double[6][];
        var savedCaravans = new List<Caravan>();
        double savedHours = 0;
        long savedNextId = 1;
        double mOpen = 0, mIn = 0, mOut = 0, mSink = 0;
        bool hasMoney = false;
        try
        {
            using var r = new BinaryReader(s, System.Text.Encoding.UTF8, leaveOpen: true);
            if (r.ReadInt32() != Magic) throw new InvalidDataException("not a Supply Lines section");
            int v = r.ReadInt32();
            if (v is not (Version1 or Version2 or Version3 or Version)) throw new InvalidDataException($"section version {v}");
            hasMoney = v >= Version3;
            int count = r.ReadInt32();
            if (count < 0 || count > MaxNodes) throw new InvalidDataException($"{count} places");
            for (int k = 0; k < count; k++)
            {
                string id = r.ReadString();
                var st = new double[Goods.Count];
                for (int g = 0; g < Goods.Count; g++) st[g] = Amount(r.ReadDouble());
                double hunger = Amount(r.ReadDouble()), rec = Amount(r.ReadDouble());
                double treas = hasMoney ? Amount(r.ReadDouble()) : 0;
                if (!saved.TryAdd(id, (st, hunger, rec, treas))) throw new InvalidDataException($"place '{id}' twice");
            }
            for (int a = 0; a < 6; a++)
            {
                ledgers[a] = new double[Goods.Count];
                for (int g = 0; g < Goods.Count; g++) ledgers[a][g] = Amount(r.ReadDouble());
            }
            if (v >= Version2)
            {
                savedHours = Amount(r.ReadDouble());
                savedNextId = r.ReadInt64();
                if (savedNextId < 1) throw new InvalidDataException($"next caravan id {savedNextId}");
                int cCount = r.ReadInt32();
                if (cCount < 0 || cCount > MaxSavedCaravans) throw new InvalidDataException($"{cCount} caravans");
                for (int i = 0; i < cCount; i++)
                {
                    long cid = r.ReadInt64();
                    string fac = r.ReadString(), from = r.ReadString(), to = r.ReadString();
                    int gi = r.ReadInt32();
                    if (gi < 0 || gi >= Goods.Count) throw new InvalidDataException($"caravan good {gi}");
                    double amt = Amount(r.ReadDouble()), esc = Amount(r.ReadDouble());
                    bool smug = r.ReadBoolean();
                    int hop = r.ReadInt32();
                    double prog = Amount(r.ReadDouble());
                    bool ret = r.ReadBoolean(), raided = r.ReadBoolean();
                    int plen = r.ReadInt32();
                    if (plen < 2 || plen > MaxPathLen || hop < 0 || hop >= plen - 1 || prog > 1.0)
                        throw new InvalidDataException($"caravan path {plen} hop {hop}");
                    var path = new string[plen];
                    for (int k = 0; k < plen; k++) path[k] = r.ReadString();
                    bool loot = v >= Version && r.ReadBoolean(), packed = loot && r.ReadBoolean();
                    double[]? extra = null;
                    if (loot)
                    {
                        extra = new double[Goods.Count];
                        for (int g = 0; g < Goods.Count; g++) extra[g] = Amount(r.ReadDouble());
                    }
                    savedCaravans.Add(new Caravan
                    {
                        Id = cid, Faction = fac, From = from, To = to, Good = (Good)gi, Amount = amt, Escort = esc,
                        Smuggler = smug, Path = path, Hop = hop, Progress = prog, Returning = ret, RaidedThisEdge = raided,
                        Loot = loot, Extra = extra, Packed = packed,
                    });
                }
            }
            if (hasMoney)
            {
                mOpen = Amount(r.ReadDouble());
                mIn = Amount(r.ReadDouble());
                mOut = Amount(r.ReadDouble());
                mSink = Amount(r.ReadDouble());
            }
            if (s.CanSeek && s.Position != s.Length) throw new InvalidDataException("bytes after the section");
        }
        catch (InvalidDataException) { throw; }
        catch (Exception e) when (e is not OutOfMemoryException) { throw new InvalidDataException("damaged section: " + e.Message, e); }

        // the saved ledger must balance against the saved stock + saved caravans in transit
        for (int g = 0; g < Goods.Count; g++)
        {
            double total = 0;
            foreach (var p in saved.Values) total += p.Stock[g];
            foreach (var c in savedCaravans) total += c.Carried((Good)g);
            double flow = 0; foreach (var a in ledgers) flow += a[g];
            double off = ledgers[0][g] + ledgers[1][g] + ledgers[2][g] - ledgers[3][g] - ledgers[4][g] - ledgers[5][g] - total;
            if (!(Math.Abs(off) / (1 + flow) <= 1e-6)) throw new InvalidDataException($"the ledger doesn't balance for {Goods.Key((Good)g)}");
        }
        if (hasMoney)
        {
            double totalT = 0;
            foreach (var p in saved.Values) totalT += p.Treasury;
            double mFlow = mOpen + mIn + mOut + mSink;
            double mOff = mOpen + mIn - mOut - mSink - totalT;
            if (!(Math.Abs(mOff) / (1 + mFlow) <= 1e-6)) throw new InvalidDataException("the money ledger doesn't balance");
        }

        // all checked: apply
        Array.Copy(ledgers[0], Opening, Goods.Count); Array.Copy(ledgers[1], Made, Goods.Count); Array.Copy(ledgers[2], In, Goods.Count);
        Array.Copy(ledgers[3], Used, Goods.Count); Array.Copy(ledgers[4], Out, Goods.Count); Array.Copy(ledgers[5], Lost, Goods.Count);
        MoneyOpening = hasMoney ? mOpen : 0;
        MoneyIn = hasMoney ? mIn : 0;
        MoneyOut = hasMoney ? mOut : 0;
        MoneySink = hasMoney ? mSink : 0;
        Hours = savedHours;
        _nextCaravanId = savedNextId;
        _caravans.Clear();
        foreach (var c in savedCaravans)
        {
            if (_byId.ContainsKey(c.From) && _byId.ContainsKey(c.To)) _caravans.Add(c);
            else DeliverAll(null, c);
        }
        foreach (var (id, p) in saved)
        {
            if (!_byId.ContainsKey(id))
            {
                for (int g = 0; g < Goods.Count; g++) Lost[g] += p.Stock[g];
                if (hasMoney) MoneySink += p.Treasury;
            }
        }
        foreach (var n in _nodes)
        {
            if (saved.TryGetValue(n.Id, out var p))
            {
                Array.Copy(p.Stock, n.Stock, Goods.Count);
                n.Hunger = p.Hunger;
                n.RecoveryHours = p.Rec;
                if (hasMoney) n.Treasury = p.Treasury;
                else { n.Treasury = TargetTreasury(n); MoneyOpening += n.Treasury; }
            }
            else SeedNode(n);
        }
    }

    static double Amount(double d) => d >= 0 && double.IsFinite(d) ? d : throw new InvalidDataException($"amount {d}");
}
