# Supply Lines 0.10.0: farms feed their region (2026-12-06, branch `supply-regions`)

The 12-06 A/B against Logistics Core #57 (`raid-ab-logisticscore-57-2026-12-06.md`) showed 0.9.1 was too safe to matter. Every place fed
itself, and the floor gave full meals, so raids and caravans changed nothing. 0.10.0 keeps "no town ever empties" and makes the supply
chain the thing that can be hurt. Every rule comes from the game's own data, not from a hand-made list.

## Rules

1. **Farms feed their region.** A town with a farm of its own faction within a caravan's reach (`MaxRouteCost`), whose people eat a line
   that farm grows, restocks only 40% of its need itself (`RegionLocalShare`, in its own shop's lines; nothing without a shop). The nearest
   such farm grows the rest x1.25 (`RegionSurplus`) as `Node.Feeds`, with 10 days of storage for it (`FeedStoreDays`). Caravans carry it.
   A farm that feeds others keeps 1.25x its own need (`FarmOwnMult`); one that feeds nobody keeps 0.9.1's rule.
2. **The capital supplies the kingdom.** A faction with no farm feeds its towns from its bases with a food shop (the Shek: Admag and
   Stack feed Squin and the rest). 9 factions work this way.
3. **Foraging is short rations.** The 2-day floor stays, so no town empties. Food foraged below it feeds 30% (`ForageFed`); the rest
   counts as hunger, so a cut-off town is hungry, not fine.
4. **Garrisons and dataless towns** (the Police Barracks, the Hiver-Claimed Armouries, Squin) are fed by rule 1 or 2 when a source is in
   reach, by caravan.

On the real map: 65 towns are fed by 22 sources.

## A/B, #57's protocol (seeds 0 to 2; see the 12-06 A/B note for the protocol)

| Economy | Collapses, no player | Raided majors that collapse | Worst town of the raided major under half fed | Raided major's worst week (median / worst) | Side collapses | Empty places |
| --- | --- | --- | --- | --- | --- | --- |
| Logistics Core #57 | 0 | 18 / 24 (all recover) | not measured | not measured | 1 | not modelled |
| Supply Lines 0.9.1 | 0 | 0 / 24 | 0 / 24 (everyone at 100%) | 100% / 100% | 0 | 0 |
| **Supply Lines 0.10.0** | **0** | **0 / 24** | **12 / 24** (median 55%) | **87% / 58%** | 1 (the Shek, recovers) | **0** |
| 0.10.0, floor off | 1 | 3 / 24 (all recover) | 15 / 24 | 84% / 40% | 7 | up to 42 |

## What it means

- **The player's raids now hurt the right places.** Raiding a faction's main farm and its caravans for 30 days starves the towns that
  farm feeds: Squin (30%), the Western Hive (32 to 35%), Sho-Battai (30 to 49%), Port North and Port South (49 to 50%), First Village (38%).
  The faction dips but stands. (The runner tracks each faction's recovery, not each town's; a town's recovery after the raids is not
  measured yet.)
- **Big, spread-out factions shrug it off, as in the lore.** The Holy Nation (6 farms), the Swampers (5 farm villages) and the Tech Hunters
  stay fed: one squad can't starve them by hitting one farm. #57 collapses whole majors in 18 of 24 runs; ours keeps that at town scale.
- **Nothing empties and nothing collapses on its own.** With no player, every major stays at 78% fed or better. The Shek are the weakest
  (78 to 88%) and fall once to the Holy Nation's war bands, then recover.

## Checks

- Tests: 47 pass, 4 new region tests and a short-rations claim. The 300-place timing test is flaky under a parallel run (it fails on 0.9.1
  too, 0.22 ms against 0.2 ms) and passes on its own.
- Fuzz gate PASS on 4be1047 (fuzz + every planted bug caught): rules `region_fed`, `region_town`, `forage_hungry`; new planted bugs `SL-forage-full`, `SL-region-surplus`, `SL-region-local`.
- Not yet seen in game. Installed 2026-12-07 from 4609e25 (user "Yes, install it"; backup of 0.9.1 in the workspace backups). Knobs if the player should hit harder: lower `RegionLocalShare` or `FeedStoreDays`.

Runner: `dotnet run --project tools/RaidAB -c Release -- [--floor N] [--forage F] [--local L] [--surplus S] [--regions off] [--regions-detail 1]`.
