// PZA's Supply Lines: mod-side Squad.Money scaling for shop restocks and daily NPC wages (Layer 4 / Step 3). Author: PZA. Licence: GPLv3 or later.
namespace PZA.SupplyLines;

/// <summary>Plain snapshot of one squad's purse and shop restock state (no engine types; pure and fuzzable).</summary>
public readonly record struct SquadPurseView(int SquadId, string NodeId, bool IsPlayer, bool IsShop, long Money, long NextRestockTick);

/// <summary>Adapter between <see cref="PurseScaler"/> and Meitou's live squad list.</summary>
public interface IPurseHost
{
    IEnumerable<SquadPurseView> Squads();
    void SetMoney(int squadId, long cats);
}

/// <summary>
/// Scales in-game <c>Squad.Money</c> using <see cref="SupplyWorld.ShopPurseMultiplier(Node)"/> right after Meitou's Trade stage:
///  - Shopkeeper squads: scaled ONLY when <c>NextRestockTick</c> advances (initial fill or restock), never clobbering mid-day player trades.
///  - Waged NPC squads: scaled ONLY once per new game day (right after <c>SquadWages.Pay</c> resets daily wages), giving prosperous towns'
///    shoppers enough cats to buy from player shop counters while starving/besieged towns run poor.
///  - Player squads are never touched; day-1 multiplier = 1.0 leaves vanilla purses exact (claim C8).
/// </summary>
public sealed class PurseScaler
{
    public long MinShopPurse { get; set; } = 100;
    public long MinWagePurse { get; set; } = 50;
    public long MaxPurse { get; set; } = 250_000;
    public double ShopperWealthBonus { get; set; } = 1.25;

    readonly Dictionary<int, long> _seenShopRestock = [];
    readonly List<(int SquadId, long Cats, bool IsShop)> _pending = [];
    int _lastWageDay = int.MinValue;

    public long ShopsScaled { get; private set; }
    public long WagesScaled { get; private set; }

    public void Reset()
    {
        _seenShopRestock.Clear();
        _lastWageDay = int.MinValue;
        ShopsScaled = 0;
        WagesScaled = 0;
    }

    public int Step(SupplyWorld world, IPurseHost host)
    {
        int day = (int)Math.Floor(world.Hours / 24.0);
        bool newWageDay = day != _lastWageDay;
        _lastWageDay = day;

        _pending.Clear();
        foreach (var sq in host.Squads())
        {
            if (sq.IsPlayer || sq.Money <= 0 || string.IsNullOrEmpty(sq.NodeId)) continue;
            var node = world.Find(sq.NodeId);
            if (node == null) continue;
            double mult = world.ShopPurseMultiplier(node);
            if (!double.IsFinite(mult) || mult <= 0) continue;

            if (sq.IsShop)
            {
                if (_seenShopRestock.TryGetValue(sq.SquadId, out long prev) && prev == sq.NextRestockTick)
                    continue;
                _seenShopRestock[sq.SquadId] = sq.NextRestockTick;

                long target = Scale(sq.Money, mult, MinShopPurse, MaxPurse);
                if (target != sq.Money) _pending.Add((sq.SquadId, target, true));
            }
            else if (newWageDay)
            {
                double eff = mult > 1.0 ? 1.0 + (mult - 1.0) * ShopperWealthBonus : mult;
                long target = Scale(sq.Money, eff, MinWagePurse, MaxPurse);
                if (target != sq.Money) _pending.Add((sq.SquadId, target, false));
            }
        }

        for (int i = 0; i < _pending.Count; i++)
        {
            var (id, cats, isShop) = _pending[i];
            host.SetMoney(id, cats);
            if (isShop) ShopsScaled++;
            else WagesScaled++;
        }
        return _pending.Count;
    }

    static long Scale(long money, double mult, long min, long max)
    {
        double v = money * mult;
        if (!double.IsFinite(v)) return money;
        long rounded = (long)Math.Round(v, MidpointRounding.AwayFromZero);
        return Math.Clamp(rounded, min, max);
    }
}
