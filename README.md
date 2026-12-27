# PZA's Supply Lines (for Meitou)

[![ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/V1V52D7I3O)

> **Version 0.15.3 (2026-12-27, on the Workshop as a beta; not proven in play): the links to other mods say the same words.**
> - **Sieges make the roads dangerous.** With Dustlife, the roads next to a besieged town now stay dangerous until the siege ends. Before, Supply Lines listened for `siege_began`, a key Dustlife never sends (it is `siege_begin`), and the danger it added by itself was gone within the hour.
> - The Wasteland Remembers gets a faction's name, as its guide asks, not its record id (empty when the game has no such faction).
> - `EconomyApi` v7: `News` rows also have `Place`, `OtherPlace` and `FactionName`. The old fields are unchanged.
> - `supply dump <name>` for headless test runs.
>
> **Version 0.15.2 (2026-12-27, on the Workshop as a beta; not proven in play): isolated towns no longer run short of food for no reason** (reported by a player on the Workshop).
> - **Suppliers a caravan can reach.** A town restocks only 40% of its food itself when a farm or market town of its faction supplies it. That supplier was picked by straight-line distance, so on Kenshi's own map 30 of 64 such towns waited for food no caravan could bring. Now a road route must exist; a town without one restocks all of its food itself.
> - **Shopkeepers from the faction count.** Mongrel, Squin, Bad Teeth, Flotsam Village and Grayflayer Village were read as having no food shop, because their shopkeepers come from their faction's residents, not the town's own list.
> - **Suppliers send sooner.** A town that grows food for others sends it once six days of its own food are safe, not only when its store is nearly full; and it now grows all the food of a place that has no shop (the Great Fortress), not three quarters of it.
> - Offline on the real map, 60 days, three seeds: 12 places spent part of their time under 90% fed before (Mongrel 85%, Squin 44%); now only Cat-Lon's Exile (no food shop, no road) and, 3% of the time, the Secret Drug Farm. Blockading every supplier for 40 days still leaves 29 towns hungry.
> - The log says at the start how many places are fed by suppliers and how many feed themselves. Also in: each world keeps its own refugee, treasure and prosperity data.
>
> **Version 0.15.1 (2026-12-27 on the Workshop as a beta; installed 2026-12-26; not seen in game): on Meitou 0.53.0 and newer the trade routes are the game's own map lines, so they show in both map styles; older versions as before.**
>
> **Version 0.15.0 (branch `town-prices`, 2026-12-26, installed 2026-12-26 from ada7d2e, released with 0.15.1, not proven in play): caravans follow town prices.**
> - Each people in Kenshi pays more or less for some goods (its trade prices), and mods change them (Trade Routes Intensified, Rammies Trade prices expanded). Ordinary caravans used to look at shortages only. They now weigh both, and the buying town pays its own price. A good's town price is the geometric mean over all its items, held between 0.5x and 2x.
> - Food goes to the towns short of it first, in the same order as before; only what is left goes to a town that just pays well. A low price never stops a trip a shortage calls for.
> - Ledger: a new "Town Prices" tab lists, for each people, what it pays more for and what is cheap there, also for goods Supply Lines doesn't move (medical supplies, robot parts, luxuries). The ledger's multiplayer format is version 2: server and players need the same version.
> - `EconomyApi` v6: `TownPrice(node, good)`. `supply status` counts the trips sent for a better price. Setting "Caravans follow town prices" (on). Nothing new in the save.
> - Offline on the real map, 60 days, two seeds, off -> on: people fed 97.2-97.3% -> 97.3%; 225-249 of about 2,100 caravans sent for a better price in plain Kenshi, 490-516 of about 2,350 with Trade Routes Intensified; most of the new trips carry the Swamp's cheap rice. Not tried with Rammies' own files yet.
>
> **Version 0.14.2 (2026-12-26, not proven in play): when a ruined town cannot be given its buildings back, the log says why.** **0.14.1 (branch `meitou-0.50`, 2026-12-26, not installed, not released): trade route lines on the World Map work on Meitou 0.50.0 again.** Meitou 0.50.0 renamed the map method the lines hang on (`WorldMap.BuildNativeMarkers` is now `BuildNativeFrame`), so on 0.50.0 version 0.14.0 draws its caravans but not the route lines. Older Meitou versions keep the old name and work as before. Checked offline only, not yet seen in game.
>
> **Version 0.14.0 (2026-12-25, on the Workshop as a beta; not yet proven in play): how towns are doing, raid loot that travels, a shared limit on live squads.** Ideas 1 and 2 are LogisticsCore#42 and #45's, done on our own numbers.
> - **Prosperity.** Each settlement (a main town, a player base, or a place with a farm, mine or shop; not ruins, labs, robot garrisons or beast towers) is thriving, steady, struggling or failing, from food in store and eaten, shortages of materials, iron and arms, its treasury, and goods arriving over about five days (`Prosperity` in the core). Smoothed over two days, with a margin around each threshold. A read only: nothing in the economy depends on it. Shown on the ledger's Treasuries tab; `EconomyApi` v5: `Prosperity(node)`, `ProsperityScore(node)`. Own save section `supply_prosperity`.
> - **Raid loot travels home.** With Dustlife, everything a raid took used to be gone. Now half of it walks to the raiding faction's nearest place, by road or straight across country, and is theirs only if it gets there. It can be robbed on the way. Near you it is a real squad with the loot in its bags (up to 12 items of each good). Supply Lines carries it; Dustlife's bands carry no goods. The goods leave the town when the raid has won (before, when the party set off), and a load no longer applies old raids again. It counts for raid parties (Dustlife sends them only with its "Hub theatre" setting on, off by default) and for every place its war conquers: the winners take about a fifth of its stores. Red on the World Map; setting "Raid loot travels home" (off: the loot is gone, as before).
> - **Shared limit.** With War Orchestration (a version with the shared limit) installed, wherever it is in the mod list, each live caravan, loot party and guard squad takes one of the 4 real squads all mods share near the player, as `pza.supplylines:<id>`. No free place: the caravan stays off screen. The rich caravan waits for two places (itself and one guard squad) and brings its second guard squad only if there is a third. Without War Orchestration nothing changes.
> - **No-go zones** (reported by a player: Western Hive caravans in Holy Nation towns). Caravans and smugglers now keep out of the lands their own faction's traders avoid in Kenshi's data (FACTION `no-go zones`), as destination and on the way; one already on its way turns back at the next town. A faction's own places, loot parties and refugees are left alone. Offline on the real map, 60 days: about 430 of 3,300 trips went into such lands, now none; people fed 96.8% -> 96.5%; about 15% fewer legal caravans. Setting "Caravans keep out of no-go zones" (on). Not yet seen in game.
> - **Moonscript link removed** (MeitouMoonscript is retired): no more `economy.read` for Lua packs. Supply Lines now declares no other mod at all, so the mod order can never stop it from loading.
> - **Seen in a headless Meitou 0.44.0 run (2026-12-25, build f2b75ca):** a loot party became a real squad of the raiders' own faction with the goods in its bags, waited while the shared limit was full, gave its place back when it was gone, and its loot counted as lost. War Orchestration's own limit code ran in a stand-in mod below Supply Lines in the list. The raid was started by the test, not by a Dustlife war.
> - Saves: the world section is version 4 only while loot is on the road (an older Supply Lines can't read it then), else version 3 as before. Older saves load.
>
> **Version 0.13.5 (branch `faction-caravans`, 2026-12-24, installed 2026-12-24, not released): caravans belong to the town that sent them** (asked for by Doc Valentine). Near the player every caravan and smuggler of ours was Traders Guild whatever town it left, because the vanilla caravan squad's own faction wins over the one it is spawned for. They now use a copy of that squad without a faction, so a Holy Nation caravan's people are Holy Nation: robbing it angers them and not the Traders Guild, and factions at war with them may attack it. It also no longer needs Longen alive. Setting "Caravans belong to their town" (on). The game's own caravans stay Traders Guild; the rich caravan's hired guards stay Mercenary Guild. Seen in a headless Meitou 0.44.0 run: caravans spawned for nine factions had only that faction's people (12 to 15 each); the vanilla squad asked for the Holy Nation gave 11 Traders Guild.
>
> **Version 0.13.4 (branch `fiefdom-link`, 2026-12-24, not installed, not released): link to Fiefdom.** What a Fiefdom caravan trader sells in a town is priced by that town's stores, goes into them, and is paid from its treasury, as when you sell there yourself. Setting "Link to Fiefdom" (also needs "Dynamic shop prices"). It needs a Fiefdom with `FiefdomApi.RegisterCaravanSaleHandler`, which no Fiefdom release has yet; without it nothing changes. `supply status` counts what came through. Seen in a headless game (Meitou 0.44.0) with Fiefdom's own selling code called by a test mod; a trader's full trip has not been played.
>
> **Version 0.13.3 (branch `official-hooks`, 2026-12-23, not installed, not released): the ledger's key is Meitou's own key action.** Shift+U still opens it and can now be changed on Settings > Controls; the patch on `InputBindings.Resolve` is gone. The window title no longer names a key.
>
> **Version 0.13.2 (2026-12-23): attacked caravans fight back together** (reported by Lambda!). 0.13.1's walking orders beat every goal of a character's own mind, so only the person attacked stopped and the rest walked on. While anyone in a live caravan fights, nobody holds a walking order; hired guards protect the one attacked. They walk on once it is over. A guard squad off on a chase does not hold the caravan up. New: `supply squads` lists the live squads, and `supply status` counts smugglers.
>
> **Version 0.13.1 (2026-12-23): live caravans walk to their town.** Near the player an ordinary caravan or smuggler squad used to follow the game's own caravan routine and could stall in a town. It now gets the same walking orders as the rich caravan. When it arrives, its goods count at once, even while you watch; the squad then goes back to the game's routine and is taken off once out of sight.
>
> **Version 0.13.0 (2026-12-22, first released as part of 0.13.1): rich caravans and stolen routes** (Lambda!'s idea).
> - Every two to three weeks one rich town loads a caravan for three days, then sends it down a long road with 4,000 to 20,000 of its own cats and some cargo. While it loads, the Shinobi Thieves' shops hold a **Stolen Caravan Route**. They only trade with members of their guild; anyone else can steal it. Carrying it marks the caravan on the World Map (bright yellow, "Rich caravan") and uses the paper up.
> - Near you it is a real caravan with two hired mercenary squads that walk with it and defend it. The cats and goods are in their bags. Robbed, the money is lost to both towns; safe, it goes to the other town.
> - Once loaded, the rich caravan and its guards walk by character orders (`World.GiveOrder`): the engine's `SendPlatoon` only moves squads off screen.
> - `PZASupplyLines.mod` now holds one record, the route (MAP_ITEM), written by `mod/build.ps1`. Own save section `supply_treasure`; an older Supply Lines ignores it.
> - Modders: `<SupplyLines:Guard>` in a `SquadTemplate` name makes it that faction's guard squad for the rich caravan. Setting "Rich caravans & stolen routes".
>
> **Version 0.12.1 (branch `mp-pass`, 2026-12-22): works cleanly beside Trade Routes Intensified (Workshop 1658170081).** An item is contraband only when one culture both bans it and pays extra for it. Before, a ban in one place and a markup in another was enough, so with that mod AI Cores were sorted as contraband. Its other price changes stack with the shortage prices.
>
> **Version 0.12.0 (branch `mp-pass`, 2026-12-21): Cats & Banking link, `<SupplyLines>` FCS caravan hooks, and F10 caravan teleport.**
> - `EconomyApi.Enabled` now covers both the mod setting and the admin `supply off` switch; `Strings.NewsLine` formats `bank_default` (plus `bank_deposit` / `bank_loan`), and the Ledger's Treasuries tab reads `CatsAndBanking.BankingApi` v1 when installed.
> - Modders can tag any FCS `SquadTemplate` name with `<SupplyLines>` (or `<SupplyLines:Smuggler>`) and set its faction to customize physical caravan / smuggler spawns for that faction with zero code (`CaravanTemplates`).
> - Added F10 debug commands to teleport selected characters to the nearest live caravan (or nearest caravan overall).
>
> **Version 0.11.3 (branch `mp-pass`, 2026-12-20): live caravan map markers track real walking squads.** Handed-off caravans and smugglers now update their World Map marker to the actual walking platoon's live position every ~2 seconds instead of freezing at their handover spot, and tooltips explicitly show `(live squad)` vs `(off-screen)` for both caravans and smugglers.
>
> **Version 0.11.2 (branch `mp-pass`, 2026-12-20): `EconomyApi` v4.** Added `FindNodeByName(name)`, `AddTreasury(node, catsDelta)` (strictly conserved & clamped), and `RecordEvent(key, node, ...)` for optional cross-mod banking/economy integration.
>
> **Version 0.11.1 (branch `mp-pass`, 2026-12-20): multiplayer World Map sync & Clans mode support.** `SupplyLines.Net` now sends the compact `TradeMapSnapshot` (`map` snapshot extra) so joined players see the World Map trade route lines and live caravan markers too. All five game adapters (`EnginePurseScaler`, `EngineCaravanSquads`, `EnginePlayerBases`, `EngineFoodShelves`, `EngineHungryTownsfolk`) now check `world.Players.Of(faction)` (`PlayerFactions.IsHuman`) across all human clans and dedicated-server seats rather than only Seat 0's `world.Player.Faction`.
>
> **Version 0.11.0 (branch `mp-pass`, 2026-12-20): World Map trade routes & caravan markers.** The in-game World Map (`M`) draws the live `RoadGraph` network underneath town icons and labels (warm parchment = road, gold = active caravan route, red/orange = dangerous road, violet = smuggler route) and places live caravan & smuggler markers with hover tooltips (`Route`, `Cargo`, `Type`) via Meitou's public `UiRegistration.AddMapMarkers` API. Toggleable in Settings → Mods (`Trade routes on World Map`, `Caravans on World Map`). Checked on Meitou `0.23.0`–`0.39.0`.
>
> **Version 0.10.6 (branch `mp-pass`, 2026-12-13, not installed): the `supply` admin console commands**, see "Admin commands". **0.10.5 (branch `mp-pass`, 2026-12-13, not installed): multiplayer.** The server sends the Supply Ledger to its players, so Shift+U works in a joined game (Meitou 0.27.1-nightly.20261213.5 or later; not yet tried on a server). Older releases say the ledger runs on the server. `SupplyLines.Net.dll` (built against a 0.27.1 nightly) is the multiplayer part; it is not loaded on 0.27.0. Single player is unchanged. **0.10.4 (2026-12-12, installed 2026-12-12 from release package d81e168, guard CLEAN; not released): refugees.** A town fed under a third (`TownFed`) for three days sends a
> quarter of its people (2 to 12, never leaving fewer than 2) to the cheapest-by-road town of its faction fed at 90% or more that has room
> (guests at most half its own people); the counts move (`Refugees` in the core), so each eats where it is. They come home once home has been
> fed for two days and holds three days of their food; one group away per town, a week's pause after they return. News lines name both
> towns (ledger, TWR, Composer). The groups away are kept in their own save section (`supply_refugees`), so the world's section is unchanged
> and an older Supply Lines ignores it. Setting "Refugees" (off sends everyone home); the daily log names each group. Off screen only: no
> walking drifter squads yet.
>
> **Version 0.10.3 (2026-12-12, installed 2026-12-12 from release package d6deca1, guard CLEAN; not released): half-empty food shops.** In a town that has eaten under 90% of its need over
> about the last day (`TownFed`), each shop restock's fresh food is cut to the town's fed share, never below a quarter (`FoodShelves`, watching
> each shop's next-restock tick as the purse scaler does). A shop seen for the first time after a new game or load is only noted, so shelves are
> never cut twice; the cut waits while one of the player's characters is within 60 m of the trader (the trade window keeps its own copy of the
> goods). Setting "Half-empty food shops"; the daily log line counts cuts. The ledger's Help covers hungry towns.
>
> **Version 0.10.2 (2026-12-08, installed 2026-12-12 from release package 2da6da6, guard CLEAN; not released): hungry townsfolk.** Each town's fed share over about the last day
> (`TownFed`); a town that has eaten under 90% holds its own people (town-own squads; not the player's, slaves or prisoners) at a lower
> hunger level through Meitou's `CharacterCold.FedTo` (engine API, binds on 0.23.0-0.27.1): from full down to 0.9 ("really hungry", with
> its stat loss; never starved) at the floor's short rations. They drift down and recover once the town is fed; only levels Supply Lines set
> are cleared. Setting "Hungry townsfolk". The ledger's shortages show "eating N% of its need". TWR town impacts start from
> `TownImpactsLatest` after a load (TWR's author).
>
> **Version 0.10.1 (2026-12-08, installed, released on the Workshop + GitHub): the ledger shows news and rebuilding; TWR's town impacts.** The Supply
> Ledger (Shift+U) gains a News tab (the last 50 events, newest first) and a Rebuilding tab (each faction-held ruin's ruined buildings left,
> repairs, materials against the 12 a repair costs, the next repair). With The Wasteland Remembers (WastelandApi 7): goods the player takes
> from a town's shops or stores leave its stores, and townsfolk knocked out or killed cost the town a day / three days of their share of its
> making (setting "Thefts and townsfolk from TWR"). `EconomyApi` v3: `Ruins()`. Plan: `docs/standalone-payoffs-plan-2026-12-08.md`.
>
> **Version 0.10.0 (2026-12-08, BETA on the Steam Workshop, unlisted: https://steamcommunity.com/sharedfiles/filedetails/?id=3853017634; INSTALLED 2026-12-08 from 6f9e9ca, release build 859865c + PathMap; branch `supply-regions`): farms feed their region.** A town with a farm of
> its faction within a caravan's reach restocks 40% of its need itself and the farm grows the rest; a faction with no farm feeds its towns
> from its market towns; foraging below the floor is short rations (30% fed), so towns go hungry but never empty. Raiding a faction's farms
> and caravans now starves its towns (`docs/supply-regions-2026-12-06.md`). Not yet seen in game. `EconomyApi` v2 (2026-12-08):
> `GoodOf(itemId)` says how an item record counts ("food.grain", "arms"...; null if not counted), for TWR's thefts.
>
> **0.9.1 (2026-12-05, INSTALLED 2026-12-05, not released): nobody starves.** People counted as the game spawns them (0.9.0 counted
> about 4x too many), farms grow 2x and food shops restock 1x their town's own need, and every town keeps a 2-day subsistence floor that
> raids and Dustlife's raising can't take (`docs/no-starvation-2026-12-05.md`).
>
> **0.9.0 (Layers 1–6 + Ruin Rebuilding + Purse Scaling + Auto Player Outposts + Shift+U Supply Ledger + Settings + Moonscript `economy.read`).** Layer 1
> stock/upkeep + Layer 2 roads, caravans, real-squad handover (`pza.supply:<id>`) & `EconomyApi` v1 + Layer 3 live `ITradePriceFilter` &
> `ITradeObserver` + Layer 4 town treasuries, wages, conserved trade money, live `Squad.Money` shop/shopper purse scaling & player bases +
> Layer 5 smuggling + Layer 6 siege & raid shocks + organic `Materials`-funded ruin rebuilding via Meitou `BuildingRegistry` + optional
> Dustlife / Composer / TWR / Moonscript links (`SupplyLines.Meitou`, id `pza.supplylines`, `gameVersion >=0.23.0`, `apiVersion 2`). Private.

By **PZA**. Goods, logistics, and supply and demand for Kenshi on Meitou: what each place makes, eats and holds, the caravans that carry the
gap on real roads, and prices that show shortage and glut. It is one of PZA's systems that talk through small APIs: Dustlife (war), PZA's
Composer (pacing), and The Wasteland Remembers (news). Each works without the others.

Design notes: the comments at the top of `SupplyLines.Core/SupplyWorld.cs` and `Goods.cs` give the rules and their order.

## What is here
- `SupplyLines.Core`: goods (five food lines, materials, iron, arms, contraband, labour), places, the hourly step (spill, make, smithy,
  slaves lost, eating by diet, upkeep), the ledger, the price curves, the save section.
- `SupplyLines.Meitou`: Meitou code mod (`pza.supplylines`, `gameVersion >=0.20.1`, `apiVersion 2`) connecting the core to the game:
  `ItemCatalog` (data-driven item sort & culture diets), `PlaceReader`/`PlaceBuilder` (places keyed `town:<InstanceId>`), `PlaceWatch`
  (world-state switches keep stock, culture follows new holder), `SupplySave` (`IModSaveData`), `DailyReadout`, `SupplyLinesSystem`.
- `SupplyLines.Tests`: the claims of design section 9 that Layer 1 owns (C1, C2, C3, C5, C6, C7, C8, C10) plus Layer 1 game-side tests
  against all four Kenshi base files and the 300-place step budget.
- `tests/fuzz`: seven targets (`supply.step`, `supply.price`, `supply.seed`, `supply.save`, `supply.sort`, `supply.places`,
  `supply.savehook`) on PZA's Meitou UI fuzz kit, and 15 planted bugs in `mutants.txt`.
- `tools/RefCheck` and `tools/ItemSortReport`: offline engine-reference verifier and full item-sort printer.

## Admin commands

Type `supply` in the game's console (Meitou 0.25.0 or later).

| Command | Who may run it | What it does |
|---|---|---|
| `supply help` | anyone | lists the commands |
| `supply status` | anyone | version, on or off, places, caravans, sieges, shortages |
| `supply on`, `supply off` | admin | run or stop Supply Lines in this world, saved with the world |
| `supply reset [--yes]` | admin | start every place again from day one; without `--yes` it only says what would go |
| `supply reload` | admin | says there is nothing to re-read (settings are live) |
| `supply ledger [place]` | admin | the ledger's summary, or one place's shortages, prices and treasury |
| `supply stock <place>` | admin | a place's stores, good by good |
| `supply treasure [now\|go\|give]` | admin | the rich caravan's state; `now` plans one, `go` sends it off, `give` puts its route in your bag |
| `supply squads` | admin | the live caravan squads: each member's order, task and whether they fight |
| `supply dump <name>` | admin | for headless test runs with their own data folder only: adds one JSON line (places, routes, caravans, events) to `<MEITOU_DATA_DIR>/supply-dump/<name>.jsonl` |

**Who is an admin.** Single player, or the server's own console. In a multiplayer game (Meitou 0.27.1 nightlies), a player whose identity
is a line of `multiplayer/pza-admins.txt` in the server's data folder (`%LOCALAPPDATA%\Meitou` on Windows); the server's `players` list
shows identities (the whole `key_` value; the server log's join line cuts it short). The answer comes back in your faction's messages. Every admin command and refusal is logged on the server.

## Build and check
```
dotnet test SupplyLines.Tests
..\PZAMeitouUi\fuzz\run_fuzz.ps1 -Repo .
python -I ..\PZAMeitouUi\fuzz\mutate.py .
```

## Next
Layer 1's game side: the places read from the game (kind, holder, culture, people, what they make), the food-line sort checked against
the game's items, the save through Meitou's mod data; then Layer 2 (caravans) and Layer 3 (prices in the shops).

## Licence
GNU GPLv3 or later (`LICENSE`). Author: PZA.
