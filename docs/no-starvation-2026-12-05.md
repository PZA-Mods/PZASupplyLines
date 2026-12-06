# Supply Lines 0.9.1: nobody starves (2026-12-05)

Author: PZA. The user's decision (2026-12-05): food shortage should make food dear and wars smaller, never empty a town. 0.9.1 does three
things, all on top of 0.9.0 with nothing else changed (where resources sit, caravans, prices, smuggling, sieges and the API stay as they were).

## What changed

1. **People are counted as the game spawns them** (a bug fix). 0.9.0 averaged each squad link's two numbers, which counts about 4x too many
   people: 36,802 instead of 9,549 on the real map. `PlaceReader.People` now uses the engine's own rules (`ResidentHomes.Entries`,
   `PopulationSystem.BarEntries` / `BarCount`, `SquadFactory.ExpectedSize`). The treasury, wages and the Composer's beats read the same numbers.
2. **Towns make food.** A farming place grows 2x its own need a day (at least the old flat rate), split over the lines its farms grow. A place
   with a food shop and no farm restocks 1x its need in the shop's lines its people eat, as the game's own shops restock food. Both come from the
   game's data (`SupplyConfig.FarmNeedMult`, `ShopNeedMult`).
3. **The subsistence floor.** Every inhabited place keeps 2 days of its own people's food (`SupplyConfig.FoodFloorDays`, `SupplyWorld.FoodFloor`).
   After eating, a place below its floor forages back up to it, booked as made, so the ledger still balances. Raids and Dustlife's raising of
   men take food only from above the floor. The player can still buy below it; the next hour brings the town back up.

Shortage now means expensive food (up to the 2.2x price cap), fewer men raised and fewer raids sent, and "running short" news. It never means
an empty town.

## The real map, 90 days

`tools/FoodCurves` on the four base files: 261 places, 784 roads, 190 places that eat, stepped hourly for 90 days. "War" adds Dustlife's
raising costs. The world makes 97.7% of the food it eats in every run.

| | no floor | **floor** | no floor, war | **floor, war** |
|---|---|---|---|---|
| places empty at any day checked (worst) | 24 | **0** | 23 | **0** |
| places 85%+ short (worst day) | 24 | 14 | 25 | 16 |
| places mostly fed (under 10% short, days 30-90) | 158 | 159 | 156 | 153 |
| places empty all the time (days 30-90) | 15 | **0** | 16 | **0** |
| people-weighted shortage (days 30-90) | 16.2% | 13.5% | 17.0% | 14.6% |
| drift over days 60-90 | +0.1 | 0.0 | -0.5 | -0.5 |
| famine events in 60 days | 478 | 283 | 495 | 298 |
| food foraged at the floor (share of all eaten) | 0 | 12.1% | 0 | 12.2% |

Shortage by holder, floor with war (people-weighted, days 30-90): Holy Nation 0%, United Cities 2%, Slave Traders 0%, Shek Kingdom 38%,
Tech Hunters 3%, Cannibals 1%, Western Hive 0%, Swampers 0%, Southern Hive 53%, Second Empire 52%, Mongrel 7%. The Shek, the Southern Hive and
the Second Empire stay hungry, which shows in their prices and their wars, and none of their towns empties.

Both settings are stable: nothing drifts by more than half a point over the last month.

Each run writes its per-place, per-day CSV to `tests/out/foodcurves-091-*.csv` (git-ignored) with the command below.

```
dotnet run --project tools/FoodCurves -c Release -p:ApiCompatValidateAssemblies=false -- 90 [--war-draw] [--floor <days, 0 = off>]
```

## Checks

- **C12, nobody starves:** 20 random worlds of 40 places with nothing grown anywhere, the player buying, Dustlife raising men, sieges,
  takings and raids between steps, 90 days hourly. Every inhabited place ends every step with at least its floor, and the ledger balances.
  The floor fires in every world.
- **C12, raids and raising leave the floor:** six 90% raids in a row and a raise asking for more than is above the floor, at every place of
  20 worlds. The raids stop at the floor and the raise is refused.
- **C3** still holds with the floor off (`FoodFloorDays = 0`): with nothing made, every place runs out within its stock / its need.
- **Fuzz:** `supply.step` checks the floor after every step and around every raid and raise (rules `floored`, `raided_to_floor`).
  Three planted bugs: the floor never tops up (`SL-floor-off`), a raid digs into it (`SL-floor-raid`), raising digs into it (`SL-floor-raise`).
