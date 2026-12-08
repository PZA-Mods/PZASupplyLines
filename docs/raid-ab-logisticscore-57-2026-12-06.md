# A/B: Supply Lines 0.9.1 against Logistics Core #57, scored by #57's own raid protocol (2026-12-06)

Logistics Core #57 (the group's economy PR) judges its balance with one protocol: seeds 0 to 2, per seed a 150-day run with no player and
8 runs of 110 days where the player presses one major from day 11 for 30 days (`--pressure person`). A faction has collapsed when it ate under
half its food over 7 days. This note runs that protocol on both economies.

## How

- **Logistics Core**: PR head e13e100, its own runner, unchanged:
  `economy --trade --stores --raids --days 150 --seed S` and
  `economy --trade --stores --raids --player NAME --pressure person --from 11 --for 30 --days 110 --seed S`.
- **Supply Lines**: `tools/RaidAB` (this repo), the same protocol ported onto our world as the mod builds it:
  - war bands every 5 to 9 days (HN against UC and the Shek both ways, the Cannibals against every major), winning 40%;
  - minor raiders at 3% a day, winning 40%; wild raids at 1% a day, winning 30%;
  - #57's leave-alone rule (a faction fed under 60% over the last week is left alone by bands and minors);
  - the player raids the node making most of the faction's food every 2 days and ambushes its biggest caravan on the days between, 90%.
  - A won raid is our own `ApplyRaidShock` at a quarter of the stores, and the node's food making stops 3 days (5 on a second loss within 7
    days), standing in for #57's workers out and its wreck and rebuild.
  - Fed is 1 minus the hunger added over the food needed, per faction per day.

## Results

| Economy | Collapses with no player (3 runs) | Raided majors that collapse (24 runs) | Back to half fed by day 110 | Side collapses (a major nobody raided) | Side collapses still under half fed |
| --- | --- | --- | --- | --- | --- |
| Logistics Core #57 | 0 | 18 | 18 of 18 | 1 (the Shek, once) | 0 |
| Supply Lines 0.9.1 as shipped (2-day floor) | 0 | 0 | none to recover | 0 | 0 |
| Supply Lines 0.9.1, floor off | 3 (the Shek in every seed, days 55 to 72) | 3 (the Shek only) | 3 of 3 | 10 (the Shek every time) | 1 |

Our run reproduces #57's published numbers exactly (0 alone in 150 days, 18 of 24, all 18 recover), so the two sides are read the same way.

## What it says

- **Logistics Core gives the player a lever.** Raiding one major for 30 days collapses it in 18 of 24 runs, and every one recovers. That is
  its design rule. The cost: with no player its factions sit at 51% to 88% fed for the whole run, and the Western Hive hovers at 51% to 63%,
  right on the collapse line (#57 keeps the war off a faction that is down).
- **Supply Lines doesn't starve, by choice.** Since 0.9.1 every inhabited place farms or shops for its own need and keeps a 2-day
  subsistence floor, so nobody goes hungry, raids or not. That was the user's decision ("do we really need to starve people?"). It also means
  the player cannot starve a faction by raiding its food: the pressure shows as stock shortage and prices, not hunger.
- **With the floor off, ours is robust except for the Shek.** Raids barely bite anywhere else (farms make twice their place's need), but the
  Shek are short of food at the start and fall alone in every seed under the Holy Nation's bands. They always recover.

## Limits

- The port is approximate: Supply Lines has no facilities or workers, so a stopped food line stands in for them; its own road hazards stand
  in for #57's lost shipments.
- #57's collapse rule also asks for no squad raised in 9 days; Supply Lines raises none, so only the eating half applies.
- The two count people differently (#57: about 600 to 750 fed people per major; ours: the game's own spawn rules per place).
