# Two ways to seed food, side by side (2026-12-04)

Author: PZA. This compares how Supply Lines seeds food with a hand-designed seeding in the shape of the "Kenshi node network" map's
Draft 18 (a few deposits per major, a designed imbalance, the rest moved by trade). Both run through the same Supply Lines core, so the
only thing that changes is where the food grows.

## How it was run
- **Map:** the real Kenshi map: 261 places and 784 roads, read from the four base files.
- **Length:** 90 game days, stepped hourly, three runs with different random seeds. The runs agree within about one point, so one number
  is shown.
- **War:** war bands draw food and arms from towns as they are raised.
- **Measured:** days 30 to 90, after the first month has settled. Shortages are weighted by how much each place eats.
- **Same for both:** people are counted the way the game spawns them, and the world makes the same total amount of food (97.7% of what it
  eats).

```
dotnet run --project tools/FoodCurves -c Release -p:ApiCompatValidateAssemblies=false -- 90 --war-draw --seed <n> --fix <setup> [...]
```

## The two setups
- **A, Supply Lines' seeding:** food grows where people live. A place with farms grows twice what it eats, and a town with a food shop
  restocks what it eats. Caravans move the surplus.
- **B, the Draft 18 shape:** food comes only from 34 deposits, in the page's counts:
  - **Grain:** Holy Nation 7, United Cities 2, Slave Traders 2, Shek 1, Swampers 4 (riceweed);
  - **Produce:** Western Hive 10, United Cities 1;
  - **Meat:** Cannibals 7.

  Every deposit makes the same amount. The page gives counts per faction, not a list of places, so the places are our pick: a faction's
  villages and camps first, then its bases, most people first. A real seeding table would place and size them differently.
- **A+ and B+:** the same two with more food (A: farms 2.6x and shops 1.2x, 115% of need; B: 120% of need).

## Results

| | **A** | **B** | A+ | B+ |
|---|---|---|---|---|
| food made / eaten | 97.7% | 97.7% | 114.8% | 120.0% |
| shortage | 17.4% | 28.9% | 15.6% | 26.2% |
| change over days 60-90 | -0.2 | +0.2 | 0.0 | +0.8 |
| places mostly fed (under 10% short, of 190) | 154 | 107 | 161 | 117 |
| places 50% or more short | 26 | 60 | 25 | 54 |
| places empty the whole time | 17 | 39 | 14 | 33 |
| day-to-day swing in shortage | 2.3% | 4.7% | 0.9% | 4.2% |
| places crossing 50% short / times | 8 / 16 | 31 / 103 | 5 / 7 | 25 / 80 |
| famines in 60 days | 486 | 1,103 | 478 | 992 |
| food caravans arriving a day (food moved) | 23.5 (114) | 30.1 (354) | 27.8 (107) | 28.2 (395) |
| other caravans a day | 28.7 | 21.9 | 22.8 | 18.9 |
| caravan raids a day | 1.9 | 1.8 | 1.8 | 1.5 |
| caravans on the road (limit 60) | 28.6 | 28.7 | 27.3 | 26.5 |

Shortage by holder, A / B: Holy Nation 0 / 2%, United Cities 2 / 14%, Slave Traders 0 / 4%, Shek Kingdom 44 / 1%, Tech Hunters 3 / 32%,
Cannibals 1 / 0%, Western Hive 0 / 0%, Swampers 0 / 1%, Southern Hive 61 / 97%, Second Empire 64 / 66%, Reavers 0 / 100%.

## What the numbers show
- **Both are stable.** Neither drifts by more than a point over the last month: nothing drains away and nothing piles up.
- **Where food grows decides who goes hungry.** With the same total, A has fewer places short (17 always empty against 39) and fewer
  famines.
- **B moves much more food by road:** 354 a day against 114, so trade and caravans matter much more, and each raid costs more.
- **B's shortages are about distance, not amount.** With 20% more food than needed, B is still 26% short with 33 places always empty:
  places far from every deposit are never chosen as a caravan's destination. Caravans aren't running out (about 27 of 60 on the road), so
  B would need routing rules that reach far places.
- **B swings more:** twice the day-to-day swing and many more places crossing 50% short. That is more drama, and more places starving
  outright.
- **The Shek go opposite ways.** In A they are 44% short, because nothing their culture eats grows near them. In B their grain deposit
  feeds them (1%).

## Limits
- **Food only:** materials, iron, arms and contraband are the same in A and B.
- **B is an approximation:** a guess at the Draft 18 shape from its counts, not a real seeding table.
- **Scale:** one map, 90 days, three seeds.
- **Maths check:** for every place nothing else touched (no caravan, raid or war draw), the run matches the closed form
  stock(t) = target + (made − eaten) × t to within 3e-14.
