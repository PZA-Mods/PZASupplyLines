# PZA's Supply Lines (for Meitou)

> **Version 0.10.6 (2026-12-13):** hungry townsfolk (0.10.2), half-empty food shops (0.10.3), refugees from hungry towns (0.10.4),
> multiplayer: the server sends the Supply Ledger to its players (0.10.5), a `supply` admin console command (0.10.6).
>
> **0.10.1 (2026-12-08, BETA on the Steam Workshop, unlisted: https://steamcommunity.com/sharedfiles/filedetails/?id=3853017634):
> the ledger shows news and rebuilding; TWR's town impacts.** The Supply Ledger (Shift+U) gains a News tab (the last 50 events, newest
> first) and a Rebuilding tab (each faction-held ruin's ruined buildings left, repairs, materials against the 12 a repair costs, the next
> repair). With The Wasteland Remembers (WastelandApi 7): goods the player takes from a town's shops or stores leave its stores, and
> townsfolk knocked out or killed cost the town a day / three days of their share of its making (setting "Thefts and townsfolk from TWR").
> `EconomyApi` v3: `Ruins()`. Plan: `docs/standalone-payoffs-plan-2026-12-08.md`.
>
> **0.10.0 (2026-12-08): farms feed their region.** A town with a farm of
> its faction within a caravan's reach restocks 40% of its need itself and the farm grows the rest; a faction with no farm feeds its towns
> from its market towns; foraging below the floor is short rations (30% fed), so towns go hungry but never empty. Raiding a faction's farms
> and caravans now starves its towns (`docs/supply-regions-2026-12-06.md`). `EconomyApi` v2 (2026-12-08):
> `GoodOf(itemId)` says how an item record counts ("food.grain", "arms"...; null if not counted), for TWR's thefts.
>
> **0.9.1 (2026-12-05): nobody starves.** People counted as the game spawns them (0.9.0 counted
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
Composer (pacing), MeitouMoonscript (Lua), and The Wasteland Remembers (news). Each works without the others.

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
