// PZA's Supply Lines for Meitou: faction blocs and economic profiles (design section 2). Author: PZA. Licence: GPLv3 or later.
// Kept as our own table so Supply Lines never depends on Dustlife.
namespace PZA.SupplyLines.Meitou.Game;

/// <summary>Faction blocs, food/arms multipliers, and slaver flags from design section 2.</summary>
public static class SupplyLore
{
    public const string HolyNation = "1083-gamedata.base";
    public const string UnitedCities = "defaultEmpireFactionSID";
    public const string Shek = "11624-Dialogue (10).mod";
    public const string SlaveTraders = "1084-gamedata.base";
    public const string TradersGuild = "1088-gamedata.base";

    public static readonly Profile Unowned = new("", "", FoodMult: 1, ArmsMult: 1, Slaver: false, Fauna: false);
    static readonly Profile HolyNationProfile = new(HolyNation, HolyNation, FoodMult: 1.3);
    static readonly Profile UnitedCitiesProfile = new(UnitedCities, UnitedCities, Slaver: true);
    static readonly Profile SlaveTradersProfile = new(SlaveTraders, UnitedCities, FoodMult: 1.2, Slaver: true);
    static readonly Profile TradersGuildProfile = new(TradersGuild, UnitedCities);
    static readonly Profile ShekProfile = new(Shek, Shek, ArmsMult: 2.0);

    /// <summary>The hand-tuned core profiles and blocs; these override the loaded FactionData facts.</summary>
    internal static Profile? CoreOverride(string factionId) => factionId switch
    {
        HolyNation => HolyNationProfile,
        UnitedCities => UnitedCitiesProfile,
        SlaveTraders => SlaveTradersProfile,
        TradersGuild => TradersGuildProfile,
        Shek => ShekProfile,
        _ => null,
    };

    /// <summary>Kept for pure fixtures and callers without loaded FactionData; production reads FactionProfileResolver.</summary>
    public static Profile ProfileOf(string? factionId, bool isFauna)
    {
        if (string.IsNullOrEmpty(factionId)) return Unowned;
        if (isFauna) return new Profile(factionId, "", FoodMult: 1, ArmsMult: 1, Slaver: false, Fauna: true);
        return CoreOverride(factionId) ?? new Profile(factionId, factionId);
    }
}
