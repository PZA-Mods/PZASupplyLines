// PZA's Supply Lines: goods, places and the rules' numbers. Author: PZA. Licence: GPLv3 or later.
// Goods, places and the rules' numbers (design sections 1 and 2). No engine code here.
namespace PZA.SupplyLines;

/// <summary>The goods. The first five are the food lines: a town eats only the lines its culture allows.</summary>
public enum Good { Grain, Rice, Cactus, Meat, Fruit, Materials, Iron, Arms, Contraband, Labour }

public static class Goods
{
    public const int Count = 10;
    public static readonly Good[] All = Enum.GetValues<Good>();
    public static readonly Good[] Food = [Good.Grain, Good.Rice, Good.Cactus, Good.Meat, Good.Fruit];
    public static bool IsFood(Good g) => g <= Good.Fruit;

    /// <summary>The API's name for a good: "food.grain" .. "food.fruit", "materials", "iron", "arms", "contraband", "labour".</summary>
    public static string Key(Good g) => IsFood(g) ? "food." + g.ToString().ToLowerInvariant() : g.ToString().ToLowerInvariant();

    public static bool TryParse(string? key, out Good g)
    {
        foreach (var x in All)
            if (string.Equals(Key(x), key, StringComparison.OrdinalIgnoreCase)) { g = x; return true; }
        g = default;
        return false;
    }
}

public enum PlaceKind { Base, Resource, Territory, Lair }

/// <summary>What a holder brings to a place: its bloc (the UC's takes in the Slave Traders and the Traders Guild), its food and arms factors,
/// whether it works slaves, whether it is fauna (fauna make nothing), and whether it is an inert NotReal placeholder (inert places make,
/// eat and trade nothing, like fauna).</summary>
public sealed record Profile(string Faction, string Bloc, double FoodMult = 1, double ArmsMult = 1, bool Slaver = false, bool Fauna = false, bool Inert = false)
{
    /// <summary>Not a living people: fauna or an inert NotReal placeholder faction.</summary>
    public bool Unpeopled => Fauna || Inert;
}

/// <summary>A trade culture, as far as eating goes: the food lines it won't eat (a line is out when the culture forbids more than half of its foods).</summary>
public sealed record Culture
{
    int _noEatMask;
    public string Id { get; init; }
    public IReadOnlySet<Good> NoEat
    {
        get;
        init
        {
            field = value;
            int m = 0;
            foreach (var g in Goods.Food) if (value.Contains(g)) m |= 1 << (int)g;
            _noEatMask = m;
        }
    }

    public Culture(string id, IReadOnlySet<Good> noEat, bool contrabandIllegal = false, double contrabandMarkup = 1.0)
    {
        Id = id;
        NoEat = noEat;
        ContrabandIllegal = contrabandIllegal;
        ContrabandMarkup = contrabandMarkup > 0 && double.IsFinite(contrabandMarkup) ? contrabandMarkup : 1.0;
    }

    /// <summary>True when contraband (hashish, hemp, bloodrum) is illegal here (subject to gate busts; false in swamper/lawless towns, claim C6).</summary>
    public bool ContrabandIllegal { get; init; }
    /// <summary>Highest culture price factor for contraband here (e.g. 12.0 in UC, 1.0 in Swamp).</summary>
    public double ContrabandMarkup { get; init; } = 1.0;

    readonly double[] _price = [.. Enumerable.Repeat(1.0, Goods.Count)];
    /// <summary>0.15.0: what this culture pays for a good against the normal price (1 = normal), from its trade prices. A bad number counts as 1.</summary>
    public IReadOnlyDictionary<Good, double> Prices
    {
        init { foreach (var (g, f) in value) if ((int)g is >= 0 and < Goods.Count) _price[(int)g] = f > 0 && double.IsFinite(f) ? f : 1; }
    }
    public double Price(Good g) => _price[(int)g];
    /// <summary>0.15.0: every item this culture prices for itself (name, factor), tracked by Supply Lines or not. Shown in the ledger only.</summary>
    public IReadOnlyList<(string Item, double Factor)> PriceList { get; init; } = [];

    public bool Eats(Good line) => Goods.IsFood(line) && (_noEatMask & (1 << (int)line)) == 0;
}

/// <summary>One place on the road graph. Kind, holder, culture, people and what it makes come from the game each load; the stock is ours
/// and is saved.</summary>
public sealed class Node(string id, PlaceKind kind, Profile holder, Culture culture)
{
    public string Id { get; } = id;
    public PlaceKind Kind { get; set; } = kind;
    public Profile Holder { get; set; } = holder;
    public Culture Culture { get; set; } = culture;
    public int Residents { get; set; }
    public int Soldiers { get; set; }
    public bool Besieged { get; set; }
    public double X { get; set; }
    public double Z { get; set; }
    /// <summary>Hours left of the repairs after a siege or a taking (materials upkeep doubled).</summary>
    public double RecoveryHours { get; set; }

    /// <summary>Base output per day by good (food lines, materials, iron, contraband). Arms and labour are never made from nothing.</summary>
    public readonly double[] Make = new double[Goods.Count];
    /// <summary>Iron per day the place's smiths can turn into arms (0: no smithy).</summary>
    public double Smithy { get; set; }

    public readonly double[] Stock = new double[Goods.Count];
    /// <summary>Food that was needed and not there, in total.</summary>
    public double Hunger { get; set; }
    /// <summary>0.10 (regions): food a day this place grows or buys in for the other towns of its faction within a caravan's reach. Set when
    /// the places are built (never saved); gives the place storage for that food (<see cref="SupplyConfig.FeedStoreDays"/>).</summary>
    public double Feeds { get; set; }
    /// <summary>Layer 4: town treasury in cats (conserved across trades; sinks into wages and civic upkeep).</summary>
    public double Treasury { get; set; }
    /// <summary>Layer 4: true when this place is a player-built outpost joined to the road network.</summary>
    public bool IsPlayerBase { get; set; }
    /// <summary>0.18.0: what was really counted in this player town this hour; null: its stock and people are Supply Lines' own estimate.
    /// Set through <see cref="SupplyWorld.SetCounted"/>, never saved.</summary>
    public TownCount? Counted { get; internal set; }
    /// <summary>0.16.0: people live here but nothing is grown, sold or made (a lab, a robot garrison, a beast tower). Set when the places are
    /// built and when a place changes hands (never saved).</summary>
    public bool Workless { get; set; }
    /// <summary>0.16.0: the place grows, sells, digs or makes something.</summary>
    public bool HasWork => Smithy > 0 || Array.Exists(Make, m => m > 0);
    /// <summary>0.16.0: a place without work is asleep: it keeps its stock but eats nothing, has no famine, no upkeep and no trade. Rebuilt
    /// ruins (they make something) and player bases are awake.</summary>
    public bool Asleep => Workless && !IsPlayerBase && !Array.Exists(Make, m => m > 0);
    /// <summary>0.16.0: materials the next repair of its ruins takes (0: nothing to repair); the one thing caravans still bring a sleeping place.</summary>
    public double RepairMaterials { get; set; }
    /// <summary>0.14.0: goods carried in from other places since the world was built, in total (what <see cref="Prosperity"/> reads; not saved).</summary>
    public double Arrived;
    /// <summary>Last game hour a famine event was emitted here (avoids per-step dictionary lookups).</summary>
    internal double LastFamineHour = double.NegativeInfinity;
}

/// <summary>The rules' numbers. Each is from Dustlife's economy (Read) or an Assumption the balance runner fits (design section 2).</summary>
public sealed class SupplyConfig
{
    public double CivFood = 0.05, SoldierFood = 0.1;              // per day: civilians Assumption, soldiers Dustlife's FoodPerMan
    public double CivMaterials = 0.02, SoldierArms = 0.01;        // Assumption
    public double RecoveryMaterials = 2;                          // materials upkeep while repairing
    public double CapDays = 20;                                   // Dustlife's StockCapDays
    /// <summary>0.9.1: a town always keeps this many days of its own people's food (the subsistence floor, user 2026-12-05: nobody
    /// starves). Below it after eating, the town forages back up to it (booked as made); raids and Dustlife's raising take only above it.
    /// 0 turns the floor off.</summary>
    public double FoodFloorDays = 2;
    /// <summary>0.9.1 (the 12-04 food-balance fix): a farming place grows this many times its own need; a place with a food shop and no farm
    /// restocks this many times its need in the lines its shop sells and its people eat.</summary>
    public double FarmNeedMult = 2.0, ShopNeedMult = 1.0;
    /// <summary>0.10 (regions, user 2026-12-06 "build this out"): farms feed their region. A town with a farm of its faction within a
    /// caravan's reach (<see cref="MaxRouteCost"/>) restocks only <see cref="RegionLocalShare"/> of its need itself; the nearest such farm
    /// grows the rest times <see cref="RegionSurplus"/>, and caravans carry it. A faction with no farm feeds its towns from its market
    /// towns (bases with a food shop: the capital supplies the kingdom). Off: 0.9.1's every place for itself.</summary>
    public bool Regions = true;
    /// <summary>0.16.0: 0.15 (was 0.4): towns live more off their caravans, so trade goes on once the stores have filled.</summary>
    public double RegionLocalShare = 0.15, RegionSurplus = 1.25, FarmOwnMult = 1.25;
    /// <summary>0.16.0: building materials are made to match what the working places wear out (before: a flat amount, about a quarter of the
    /// use, so every store ran dry within two months). A place with a quarry of its bloc within a caravan's reach makes this share itself
    /// (salvage, timber), and the quarry cuts the rest times <see cref="MaterialsSurplus"/>; with no quarry in reach a place makes it all.
    /// A quarry makes <see cref="MaterialsOwnMult"/> times its own use besides. The flat rates stay the least a place makes.</summary>
    public double MaterialsLocalShare = 0.15, MaterialsSurplus = 1.25, MaterialsOwnMult = 1.25;
    /// <summary>Days of the food a place grows for its region it can store.</summary>
    public double FeedStoreDays = 10;
    /// <summary>0.10: foraged food (the subsistence floor) is short rations: a town below its floor still eats and never empties, but only
    /// this share of it feeds; the rest counts as hunger (the desert forages poorly). 1 = full meals (0.9.1). 0.3 from the 12-06 A/B.</summary>
    public double ForageFed = 0.3;
    public double CapBase = 50, CapResource = 25, CapTerritory = 15, CapLair = 0;
    public double LabourPerSlave = 0.02, LabourMax = 0.5, SlaveLossPerDay = 0.02, LabourCap = 60;
    public PriceCurve Ordinary = new(0.60, 2.20);
    public PriceCurve Contraband = new(0.80, 1.50);

    // Layer 2: roads and caravans (design section 3; Assumptions for the balance runner)
    public int MaxCaravans = 60;
    /// <summary>0.19.2: in a world with more places than this, a sender looks up everything in reach at once (the base game has 256 places).</summary>
    public int WideSearchPlaces = 300;
    public double PackSize = 20.0;
    public double CaravanSpeed = 4909.0;                          // walk speed 45 x 109.1 real s / game hour
    public double BlocSurplusCapFrac = 0.65;
    public double BlocNeedCapFrac = 0.45;
    public double TradeSurplusCapFrac = 0.55;
    public double SurplusReserveDays = 6.0;
    public double NeedReserveDays = 5.0;
    public double TradePriceGap = 1.25;
    /// <summary>0.15.0: ordinary caravans also follow what a town's culture pays, held to these bounds. Hungry towns still come first for food.</summary>
    public bool TownPrices = true;
    public double TownPriceMin = 0.5, TownPriceMax = 2.0;
    public double MaxRouteCost = 120_000.0;
    public double DefaultEscort = 1.0;
    public double EscortScale = 1.0;
    public double LairRiskWeight = 0.15;
    public double HostileRiskWeight = 0.25;
    public double MaxEdgeRisk = 0.95;
    public double RiskCostFactor = 2.0;

    // Layer 5: smuggling (design sections 3, 4, 9, 10)
    public int MaxSmugglers = 12;                                 // cap on simultaneous smuggler caravans so legal goods aren't crowded out
    public double SmuggleSurplusCapFrac = 0.50;
    public double SmuggleNeedCapFrac = 0.70;
    public double SmuggleBaseBust = 0.15;
    public double SmuggleBustPerSoldier = 0.004;
    public double SmuggleMaxBust = 0.65;
    public double ContrabandDrainPerDay = 0.015;

    // Layer 6: siege and raid shocks (design sections 2, 3, 6)
    public double SiegeRecoveryHours = 24.0 * 7.0;                // 7 days of 2x materials upkeep after a siege lifts
    public double RaidRecoveryHours = 24.0 * 2.0;                 // 2 days of 2x materials upkeep after a town raid
    /// <summary>0.16.0: a besieged town eats this much more (the people of its farms and roads shelter inside) and cannot forage: its food can
    /// really run out.</summary>
    public double SiegeFoodMult = 1.5;
    public double SiegeArmsMult = 2.0;                            // garrison arms wear multiplier while besieged
    public double SiegeMaterialsMult = 1.5;                       // wall/gate materials wear multiplier while besieged
    public double RaidLossFrac = 0.20;                            // default fraction of stock raided/destroyed in a town raid
    public double MaxRaidLossFrac = 0.50;                         // hard cap on single-raid stock loss fraction

    // 0.14.0: raid loot on its way home
    public double RaidLootShare = 0.5;                            // of what a raid takes; the rest is destroyed
    public double LootEscort = 3.0;                               // raiders guard their loot better than traders their packs
    public double LootOverlandRisk = 0.04;                        // where no road leads home
    public double MinLoot = 1.0;                                  // less than this is not worth carrying
    public int MaxLootParties = 8;

    // Layer 4: money, treasuries, and player bases (design sections 5 and 10)
    public double BaseTreasuryPerPerson = 500.0;                  // target cats per resident/soldier
    public double MinTargetTreasury = 1000.0;                     // floor target treasury for small inhabited places
    public double TreasuryCapMult = 4.0;                          // max treasury = TreasuryCapMult * target
    public double SalesTaxRate = 0.05;                            // 5% tax on trade settlements
    public double WagePerSoldierPerDay = 25.0;                    // daily garrison wage sink
    public double CivicCostPerResidentPerDay = 5.0;               // daily civic maintenance sink
    public double LocalTaxPerResidentPerDay = 6.5;                // peaceful local commerce tax per resident (scales with food health)
    public double LocalTaxPerSoldierPerDay = 20.0;                // garrison/trade-hub tax offset in peaceful non-besieged towns
    public double CaravanUnitValue = 100.0;                       // nominal cats per good unit in inter-bloc settlements
    public double ShopPurseMin = 0.40;                            // starved-town shop purse multiplier floor
    public double ShopPurseMax = 1.80;                            // rich-hub shop purse multiplier ceiling

    public double BaseCap(PlaceKind k) => k switch
    {
        PlaceKind.Base => CapBase, PlaceKind.Resource => CapResource, PlaceKind.Territory => CapTerritory, _ => CapLair,
    };
}
