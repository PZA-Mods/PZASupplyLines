# Supply Lines on its own: what a player should see (plan, 2026-12-08)

The user asked (2026-12-08) what Supply Lines does for someone with no other Ecosystem mod. On its own it moves shop prices and purses,
puts caravans on the roads, runs smugglers and rebuilds ruins. But hunger is only a number, and the ledger shows neither the news nor
rebuilding. This plan makes both visible in the game itself. Everything stays lore-first: Kenshi already has hungry people, refugees and
half-empty shops.

## What the ledger shows today (checked in `Ui/SupplyLedgerWindow.cs`)

Tabs: Shortages & Prices, Caravans, Treasuries & Bases, Help. **No news, no rebuilding.**
- A repaired building (`ruin_repaired`) and a ruin rebuilt into a settlement (`settlement_rebuilt`) are recorded as events, but only
  TWR ever shows them (`WastelandLink`).
- The Workshop page says the ledger shows "the news". That is wrong today: step 1 makes it true, or the page loses those words.

## Steps, in order

**Done in 0.10.1 (2026-12-08):** steps 1 and 2, and TWR's town impacts (WastelandApi 7, `TownImpacts`): thefts leave the town's
stores (a food item is a day's meal, 0.05; anything else 1 a piece), townsfolk downed or killed cost the town 1 or 3 days of their share
of its making. Not yet seen in game; TWR's build with TownImpacts is not released yet.

1. **Ledger: News tab.** The last 50 events in plain words (the `Strings.NewsLine` texts TWR already gets): famines, raided caravans,
   cut roads, busts, sieges, raids, cleared lairs, repaired buildings, rebuilt settlements. Newest first, with the day. Small: the events
   and the texts exist.
2. **Ledger: Rebuilding tab.** Every faction-held ruin with ruined buildings left: holder, "3 of 7 buildings repaired", building materials
   on hand against the 12 a repair costs, when the next repair can happen (the cooldown), and a line when it becomes a working settlement.
   Needs `EconomyApi.Nodes()` to carry ruined-left and repaired counts (the rebuilder knows them; the host counts ruined buildings).
3. **Hungry townsfolk.** While you are near a town under about half fed, its townsfolk get the game's own hunger: they show Hungry or
   Starving and lose a little strength, as anyone in Kenshi does. Once the town is fed they eat again and it passes. Only characters
   loaded near you; nothing is saved on them. **First, check** that Meitou lets a mod set a character's hunger (the character state hooks
   from MeitouClient #1370 may cover it). If it doesn't, this step becomes a lighter one: hungry shopkeepers and barmen say so in a line.
4. **Half-empty food shops.** In a town short of food, the food shops restock less food, in proportion to the shortage (prices already
   rise). **First, check** Meitou's shop restock hook: Supply Lines already scales shopkeeper purses on restock, so the same moment may
   let it trim the food.
5. **Refugees.** A town that stays under a third fed for a few days sends a few of its people down the road to the nearest fed town of
   its faction, as a small squad of drifters (the caravan-squad code already spawns and tags squads near you). The town's people count
   drops, the other town's rises, and they walk back when home is fed again. Off screen it is only the counts moving.

## How we know it works

- Steps 1 and 2: open Shift+U in a game and read the tabs. A headless run can't press keys, so the user looks in game.
- Step 3: a town cut off on purpose (a test setting that zeroes one town's food) shows Hungry townsfolk within a day of being near it.
- Step 4: buy out a food shop, wait for the restock, compare to a fed town's restock.
- Step 5: the daily log line names each refugee squad and where it goes; its people count moves both ways.
- Each step logs when it fires (a rule that never logs is a failed test), and gets a setting to turn it off.

## Not in this plan

War-driven sieges without Dustlife (that is Dustlife's job), and any record changes in a .mod (Supply Lines holds no records).
