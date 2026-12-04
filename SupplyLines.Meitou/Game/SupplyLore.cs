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

    public static Profile ProfileOf(string? factionId, bool isFauna)
    {
        if (string.IsNullOrEmpty(factionId)) return Unowned;
        if (isFauna) return new Profile(factionId, "", FoodMult: 1, ArmsMult: 1, Slaver: false, Fauna: true);
        return factionId switch
        {
            HolyNation => new Profile(factionId, HolyNation, FoodMult: 1.3),
            UnitedCities => new Profile(factionId, UnitedCities, Slaver: true),
            SlaveTraders => new Profile(factionId, UnitedCities, FoodMult: 1.2, Slaver: true),
            TradersGuild => new Profile(factionId, UnitedCities),
            Shek => new Profile(factionId, Shek, ArmsMult: 2.0),
            _ => new Profile(factionId, factionId),
        };
    }
}
