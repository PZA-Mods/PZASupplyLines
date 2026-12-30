// PZA's Supply Lines for Meitou: in-game Settings -> Mods page. Author: PZA. Licence: GPLv3 or later.
using Meitou.Modding;

namespace PZA.SupplyLines.Meitou;

/// <summary>
/// Mod settings shown in Meitou's Settings -> Mods page. Read when a world starts or during hourly ticks.
/// </summary>
public sealed class SupplySettings
{
    [Setting("Supply Lines active", Hint = "Runs off-screen town stock, production, upkeep, and road caravans.")]
    public bool Enabled { get; set; } = true;

    [Setting("Dynamic shop prices", Hint = "Scales shop prices from local scarcity and glut (0.60x to 2.20x; contraband 0.80x to 1.50x) and feeds player trades back into town stock.")]
    public bool DynamicPrices { get; set; } = true;

    [Setting("Real caravan squads near you", Hint = "Hands off-screen caravans entering your ring to real pack-animal squads on the road.")]
    public bool RealSquads { get; set; } = true;

    [Setting("Caravans belong to their town", Hint = "A caravan's people are of the faction that holds the town it left, so robbing a Holy Nation caravan angers the Holy Nation. Off: they are all Traders Guild, as before 0.13.5. Counts for caravans that come into sight from now on.")]
    public bool TownCaravans { get; set; } = true;

    [Setting("Caravans keep out of no-go zones", Hint = "Caravans and smugglers stay out of the lands their own faction's traders avoid in Kenshi's data: no Western Hive in Okran's Pride. Off: they go anywhere they are not at war, as before 0.14.0.")]
    public bool NoGoZones { get; set; } = true;

    [Setting("Caravans follow town prices", Hint = "Caravans also weigh what each people pays for a good, from Kenshi's own trade prices or any mod that changes them, and buyers pay it. Food still goes to towns short of it first. Off: only shortages count, as before 0.15.0.")]
    public bool TownPrices { get; set; } = true;

    [Setting("Smuggling & gate busts", Hint = "Swamp towns dispatch contraband smugglers to illegal high-markup cities, with garrison gate busts.")]
    public bool Smuggling { get; set; } = true;

    [Setting("Rich caravans & stolen routes", Hint = "Every two or three weeks a rich town sends out its cats and goods under heavy guard. The Shinobi Thieves sell its route to members of their guild (or steal it from their shop); carry it and the caravan shows on your World Map until it arrives. Off: no new ones set out.")]
    public bool RichCaravans { get; set; } = true;

    [Setting("Organic ruin rebuilding", Hint = "Villages, farms, mines and outposts repair buildings broken by quakes, shells or sieges: 12 building materials each, one a day at most, while you are near enough for the place to be loaded. The game's own old ruins stay as they are. Needs Meitou 0.39 or newer.")]
    public bool RuinRebuilding { get; set; } = true;

    [Setting("Scale shop & shopper purses", Hint = "Scales shopkeeper purses on restock and daily NPC shopper wages from town treasury health.")]
    public bool PurseScaling { get; set; } = true;

    [Setting("Link to Dustlife", Hint = "Reads sieges and war raids from Dustlife so war disrupts production, road risk, and warehouses.")]
    public bool DustlifeLink { get; set; } = true;

    [Setting("Follow captures in Dustlife", Hint = "A town taken in Dustlife's war trades with its new owner's towns once it has been held for a day. With Dustlife's off-screen town takeovers off, the people you see there stay the old ones.")]
    public bool DustlifeCaptures { get; set; } = true;

    [Setting("Raid loot travels home", Hint = "With Dustlife: raiders and conquerors take part of a place's stores, and half of that walks to their nearest place and is theirs only if they get there. Near you they are a real squad with the loot in their bags. Off: whatever a raid takes is gone, and conquests take nothing.")]
    public bool RaidLoot { get; set; } = true;

    [Setting("Link to Fiefdom", Hint = "With Fiefdom installed: what your towns' caravan traders sell in a town is priced by how short that town is, goes into its stores, and is paid from its treasury. Needs Dynamic shop prices.")]
    public bool FiefdomLink { get; set; } = true;

    [Setting("Count Fiefdom towns for real", Hint = "With Fiefdom installed: your Fiefdom towns count in Supply Lines by the goods in their stock boxes and by their real residents and guards, looked at once an hour. Supply Lines never touches those goods, and its caravans neither take from nor bring to such a town. Off: their goods and people are estimated, as before 0.18.0.")]
    public bool FiefdomTowns { get; set; } = true;

    [Setting("Story beats for PZA's Composer", Hint = "Proposes famines, raids, smuggler busts, sieges, and rebuilt settlements to PZA's Composer (works with or without TWR).")]
    public bool ComposerBeats { get; set; } = true;

    [Setting("News for The Wasteland Remembers", Hint = "Forwards supply shortages, raids, busts, sieges, and rebuilt settlements to TWR's bar talk and news board.")]
    public bool WastelandNews { get; set; } = true;

    [Setting("Hungry townsfolk", Hint = "A town that has eaten poorly lately holds its own people at a hungry level: they show Hungry, and Really Hungry with its stat loss when the town is on short rations. They never starve to death and recover once the town is fed.")]
    public bool HungryTownsfolk { get; set; } = true;

    [Setting("Half-empty food shops", Hint = "A town that has eaten under 90% of its need lately restocks less food in its shops: the fresh food is cut to the town's fed share, never below a quarter. The cut waits while you stand near the trader.")]
    public bool FoodShelves { get; set; } = true;

    [Setting("Starving towns look run-down", Hint = "A town fed under half its need for three days starts to look run-down: dirty, cracked homes, a few more each day, up to half as many as the town has houses when there is nothing left to eat. They look as before again once it has been fed for two days. Only a look: nobody moves out, nothing breaks, and shops, bars and your own houses stay as they are. In multiplayer the server's setting counts.")]
    public bool StarvingLook { get; set; } = false;

    [Setting("Refugees", Hint = "A town under a third fed for three days sends a quarter of its people (2 to 12) to the nearest well-fed town of its faction. They eat there and come home once their town has been fed for two days. Turning this off sends everyone home.")]
    public bool Refugees { get; set; } = true;

    [Setting("Thefts and townsfolk from TWR", Hint = "With The Wasteland Remembers installed: goods you take from a town's shops or stores leave its stores, and townsfolk you knock out or kill cost the town their work.")]
    public bool TwrImpacts { get; set; } = true;

    [Setting("Trade routes on World Map", Hint = "Draws the trade road network on the World Map (M), highlighting active caravan routes, dangerous roads, and smuggler paths.")]
    public bool MapRoutes { get; set; } = true;

    [Setting("Caravans on World Map", Hint = "Shows live caravan and smuggler markers with cargo tooltips on the World Map (M).")]
    public bool MapCaravans { get; set; } = true;

    [Setting("World Map shows known places only", Hint = "Trade routes and caravans show only between places you have discovered. A stolen route or a trader's tip still shows its caravan. Off: the map shows them all, as before 0.17.0.")]
    public bool KnownPlacesOnly { get; set; } = true;

    [Setting("Caravan tips from traders", Hint = "When you buy or sell in a town, its traders may tell you of a caravan on its way to a place you haven't found. It shows on your World Map until it arrives, so you can follow it there. At most one tip a day from each town. With a version of The Wasteland Remembers that supports it, people you ask for news can tell you too. Needs 'World Map shows known places only'.")]
    public bool CaravanTips { get; set; } = true;

    [Setting("Daily summary in log", Hint = "Writes one daily line to the log with active caravans, step time, and top food shortages.")]
    public bool DailyLog { get; set; } = true;
}
