# Supply Lines 0.9.0: is the food shortage a ramp or a drain? (2026-12-04)

Author: PZA. Asked after the user's 12-03 game (Meitou 0.26.2): Catun, First Village and the Cannibal villages 14% short on day 479, 23-24% on
day 480. Runner: `tools/FoodCurves` (real Kenshi map: the four base files through PlaceReader, PlaceBuilder and RoadBuilder, seeded at r = 1,
stepped hourly for 90 days; `--war-draw` adds Dustlife's raise costs; `--fix` tries the changes below). No released behaviour changed.

```
dotnet run --project tools/FoodCurves -c Release -p:ApiCompatValidateAssemblies=false -- 90 [--war-draw] [--fix people|people+market] [--farm 2.0] [--shop 1.0] [--csv tests/out/x.csv]
```

## Verdict: a real drain, not a settling ramp

- The log's numbers are exact: each of those towns loses need / target = 1 / 10 of its target a day (Catun 3892.5 target, need 386.75 a
  day, 3360.7 -> 2974.0 = 386.7). Target = 0.5 x (base cap + 20 days x need), so a place that makes nothing it eats empties 10 days after
  seeding, whatever its size.
- **The world makes 6.7% of the food it eats** (126.5 a day against 1900.1). 224 of 249 inhabited places make no food they can eat.
- Dustlife is not the cause: in the game it paid 0 raises from Supply Lines (39,168 calls were stock reads); a pessimistic draw (6 raises a
  day) takes 161 food in 90 days against about 171,000 eaten.

Shortage curve, places short of food (of 249), 0.9.0 as released:

| day | 1 | 3 | 5 | 7 | 10 | 14 | 21 | 30 | 60 | 90 |
|---|---|---|---|---|---|---|---|---|---|---|
| >=10% short | 0 | 115 | 143 | 161 | 165 | 168 | 168 | 233 | 233 | 233 |
| >=85% (famine) | 0 | 0 | 0 | 0 | 35 | 100 | 120 | 152 | 164 | 168 |
| empty | 0 | 0 | 0 | 0 | 0 | 70 | 111 | 135 | 155 | 160 |

First Village, Cannibal Capital, the Cannibal villages and Heng: 10, 20, 30, 49, 69, 98% on days 1, 2, 3, 5, 7, 10, empty from day 14 for good.

**Maths check:** a place with nothing in or out follows s(t) = clamp(1 - (T + (M - N) t) / T, 0, 1) (T target, M made, N eaten a day, the
stock capped at 2T). Checked against the run every day for every place no caravan, raid or war draw touched: max error 3.2e-14 (164 places),
1.2e-13 with the fixes (64 places).

## Cause 1 (a bug): people are counted about 4x too many

`PlaceReader.ReadSquadLinks` reads a link's (v0, v1) as (v0 + v1) / 2. The game does not:

- a squad member entry with v1 = 100 (a sentinel) is exactly v0 people (`SquadFactory.ExpectedSize`); averaged, (1, 100) counts 50;
- a resident entry is v0 squads; the faction's residents come first (`ResidentHomes.Entries`), which Supply Lines skips;
- a bar squad entry's v1 is a percent chance (`PopulationSystem.BarCount`); averaged, (3, 100) counts 51 squads.

Recounted by the game's own rules: **36,802 people -> 9,549**; the need falls from 1900 to 545 a day (First Village 106 -> 15 a day).
Alone this still leaves the world at 23% of its need: towns still empty, by day 14-21 instead of 10-14.

## Cause 2 (balance): almost nothing grows food

A Base makes a flat 3 a day and a Resource 2.5 x weight, and only where a farm building stands (26 places); shop lists stopped counting at
Layer 2 ("towns without farms rely on caravans"). Caravans cannot fix a world-wide deficit: they only move food.

## Where production comes from: the shared seeding design leads (2026-12-04)

The resource seeding for the shared economy is designed from scratch by its author (Mazal), for a deliberate amount of imbalance, with
lore flavour (which foods are common where). Town building layouts are to be changed to match the seeding later, not the other way
round. So the "market" fix below, which grows food where farm buildings stand today, is only a stand-in for the test. The production side of
the fix is: **each place makes what the seeding table gives it** (read from the table, keyed `town:<InstanceId>`), and FoodCurves runs that
table through this core to tune the imbalance. A second tool lists the towns whose placed buildings disagree with the table, so the layout
edits can be planned. The people recount (cause 1) still stands: it is the consumption side, and comes from the game's spawn rules.

## Proposed fix (tried here, not built into the mod)

1. **people**: count people by the game's rules above (a bug fix; also the treasury, wages and the Composer's beats use these numbers).
2. **market**: a farming place grows `farm` x its own need (at least the old flat rate); a place with a food shop and no farm restocks
   `shop` x its own need in its shop's lines (the game's own shops restock food). Not a hand-made list: farms and shop lists come from the
   game data as now.

With Dustlife's pessimistic draw on (places short of food, of 190):

| fix | made / eaten | >=10% d7 | d30 | d90 | famine d30 | d90 | empty d90 |
|---|---|---|---|---|---|---|---|
| none (0.9.0) | 6.7% | 161 / 249 | 233 | 233 | 152 | 168 | 160 |
| people | 23.2% | 159 | 172 | 171 | 140 | 149 | 136 |
| people + market 1.6 / 0.8 | 82.0% | 90 | 119 | 137 | 27 | 66 | 39 |
| **people + market 2.0 / 1.0** | **97.7%** | **56** | **43** | **36** | **23** | **24** | **22** |
| people + market 2.5 / 1.0 | 100.8% | 56 | 37 | 32 | 22 | 23 | 21 |

With 2.0 / 1.0 the curves settle: most towns stay at 0-10%; the farming Cannibal villages stay full; Last Stand and Admag (making exactly
their need) drift to about 20% from the war draw. About 22 places still empty for good: garrisons and posts with no farm and no shop
(three Police Barracks, two Hiver-Claimed Armouries, Cat-Lon's Exile) that no caravan reaches (caravans run at the cap of 60). A third step
would feed garrisons from their holder's bloc (a ration caravan or a share of the bloc's surplus); not tried yet.

CSVs (per place, per day): `tests/out/foodcurves-none.csv`, `foodcurves-market.csv`, `foodcurves-market-2.0-1.0.csv`,
`foodcurves-market-2.5-1.0.csv` (git-ignored).
