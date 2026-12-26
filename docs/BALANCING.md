# BALANCING.md — seeing and locking the effect of balance changes

Balance is data: `content/formulas.yaml`, `content/balance.yaml`, `content/elements.yaml`, plus monster, item and job stats.
Two tools show what a change does before anyone plays.

## 1. The `stats` report

```bash
dotnet run --project src/Game.Tools -- stats --job job.warden --level 10 --vs monster.gel_slime
dotnet run --project src/Game.Tools -- stats --job job.spellbinder --level 50 --build int=60,dex=30,vit=20 --format csv
dotnet run --project src/Game.Tools -- stats --monsters
```

| Option | Meaning |
|--------|---------|
| `--job`, `--level` | Job id and base level (job level = base level capped at the job's maximum). |
| `--build str=..,agi=..` or `none` | **Final** primary stat values. Unlisted stats stay at the starting value. The build must be payable: the real stat point costs and the points earned by the level are checked (`ProgressionRules.RaiseStat`), otherwise the command fails with the reason. Without `--build`, the points are spent evenly across all six stats. |
| `--vs <monster>` | Damage table for one monster (default: every monster). |
| `--weapon`, `--refine` | Override the weapon (default: the best weapon the job can use at that level, chosen from data) and its refine. |
| `--format text\|json\|csv` | Output format. |
| `--monsters` | Every monster against every job's auto-attack at the **expected player level**: `max(monster.level, job.requirements.min_base_level)`, read from data. |
| `--duel <monster>` | One-on-one auto-attack fight between the character and a monster (T-309): expected swings, seconds and HP left from the exact hit/crit chances, plus a seeded simulation (`--fights`, default 1000, `--seed`, default 1) through the real `CombatResolver`. Add `--unarmed` (no weapon) and `--build none` (spend nothing). Monster skills run as the server's AI casts them (T-501). T-404 added `--gear item[:refine],...` (worn armour with refine), `--skills skill.x=level,...` (learned skills: passives go on the sheet, attack skills and heals are cast by a rotation, see section 5), `--spend str=2,vit=1` (spend the points by weight instead of `--build`) and `--job-level`. |
| `--leveling <level>` | Minutes from a new character to that base level, farming the best winnable monster at each level (T-404, section 5). |

Damage columns (one row per attack: `auto`, then each damaging skill of the job at its maximum level):
`hit_pct`, `crit_pct`, `min`/`max`/`avg` damage of a **landed** hit, `hits_to_kill` = landed hits of average damage to remove
the monster's max HP, `swings_to_kill` = hits_to_kill / hit chance (expected attacks including misses).

The numbers are **exact, not sampled**: hit and crit chances come from the combat resolver, and the two possible damages
(normal and critical) from resolving once with the crit roll forced below and once above the chance. Magic never misses or crits.

Critical damage is the normal damage × `combat.crit_multiplier` from `balance.yaml` (a formula; ×1.5 in the sample),
floored. `max` is the critical damage, and `avg` weights normal and critical damage by `crit_pct`.

## 2. Golden snapshots

`tests/Game.Tests/Golden/*.json` are committed snapshots, compared by `BalanceGoldenTests`:

| File | Content |
|------|---------|
| `derived_stats.json` | Final primary and derived stats for each sample job at levels 1, 10, 50, 99 with a defined stat build. |
| `damage.json` | For each of those characters, min/max/avg, hit and crit chance and hits to kill against every monster, for the auto-attack and each skill. |
| `monster_ttk.json` | The `stats --monsters` table. |

**The stat builds** are defined in `BalanceGoldenTests` (`Builds`): per job, a weight per stat. Points are the ones the progression
rules award (`starting_stat_points` + the per-level award for each level above 1) and are spent with the real
`stat_point_cost` by `BalanceSimulator.SpendByWeight`: repeatedly raise the stat with the highest `weight / (raises + 1)` that is
still affordable. A job without a build gets equal weights. The weapon is the best usable one at refine 0.

### Changing a formula or a number on purpose

1. Edit the YAML (`formulas.yaml`, `balance.yaml`, a monster, ...).
2. `dotnet run --project src/Game.Tools -- validate`
3. `dotnet test`. The golden tests fail with one line per changed value, naming it and showing old and new:

   ```
   damage.json: 312 value(s) differ from the committed snapshot (key: old -> new).
     ~ job.wanderer/L01/monster.gel_slime/auto/avg: 14 -> 15
   ```
4. If the changes are what you meant, regenerate the snapshots. Never do this automatically or to "make the test pass":

   ```bash
   UPDATE_GOLDEN=1 dotnet test --filter "FullyQualifiedName~BalanceGoldenTests"
   ```
   On PowerShell: `$env:UPDATE_GOLDEN = "1"; dotnet test --filter "FullyQualifiedName~BalanceGoldenTests"; Remove-Item Env:UPDATE_GOLDEN`.
5. Review `git diff tests/Game.Tests/Golden`. Every changed line must be explained by your edit. Commit the YAML and the snapshots together.

The hand-computed matchups in `tests/Game.Tests/Combat/GoldenDamageTests.cs` still need their arithmetic redone by hand: the
snapshots lock the whole table, those explain individual numbers.


## 5. Early balance with weapons, skills and stat points (T-404)

T-309 balanced the meadow for an unarmed character. T-404 re-measured it with what has been added since: the Bone Dirk every character starts with,
refining and armour, Second Wind and Twin Strike, spent stat points. Every number below comes from the `stats` command and is pinned by
`tests/Game.Tests/Golden/EarlyBalanceTests.cs` and `WeaponBalanceTests.cs`.

**The model.** `stats --duel` is a seeded simulation (seed 1, 1,000 fights in the tests) through the real `CombatResolver` and `EffectRunner`. The player
casts by a fixed rotation: when its swing is due, the attack skill with the highest estimated damage (the mean of 200 real casts) that is off cooldown and
affordable; a heal skill only below half HP; else an auto-attack. A skill takes the place of a swing, its cast time (times `cast_time_mod`) is
spent standing, and the next swing comes one attack interval after it. SP is the full pool at the start of a fight and does not regenerate in it (regeneration is
paused in combat anyway). No kiting, no potions. Job level: a Wanderer follows its base level; a Warden who changed job at base level 10 has job level 4
(3 skill points: Twin Strike 3). Points are spent by a rule: `--spend str=2,vit=1` (two str raises per vit raise) is the simple rule; all-str is shown too.

**Time to level 10** (`stats --leveling 10`). At each level the Wanderer (Bone Dirk, str/vit rule, all skill points in Second Wind) farms the monster with the
best EXP per second among those it beats at least half the time and whose level is at most 2 above its own. A kill costs: 8 s walking and looting + the won fight +
the time natural regeneration needs to give back the HP it cost (5 s out-of-combat delay + HP lost / `hp_regen`; draughts are not counted); a lost fight costs
30 s and gives nothing, so seconds per kill = (8 + p x (fight + rest) + (1 - p) x 30) / p. Minutes per level = EXP to the next level / (EXP per kill x kills per minute).

| Level | Monster | EXP per kill | Seconds per kill | Kills per minute | EXP to next level | Minutes |
|---|---|---|---|---|---|---|
| 1 | Gel Slime | 14 | 8.2 | 7.29 | 65 | 0.64 |
| 2 | Gel Slime | 14 | 8.2 | 7.31 | 194 | 1.90 |
| 3 | Gel Slime | 14 | 8.2 | 7.32 | 400 | 3.91 |
| 4 | Mossling | 55 | 30.2 | 1.99 | 687 | 6.29 |
| 5 | Sting Wasp | 200 | 103.2 | 0.58 | 1,062 | 9.13 |
| 6 | Sting Wasp | 200 | 82.0 | 0.73 | 1,527 | 10.43 |
| 7 | Sting Wasp | 200 | 77.0 | 0.78 | 2,087 | 13.40 |
| 8 | Rock Beetle | 450 | 90.8 | 0.66 | 2,745 | 9.23 |
| 9 | Rock Beetle | 450 | 79.9 | 0.75 | 3,502 | 10.37 |
| | | | | | **12,269** | **65.3** (target 45-90) |

Before, with the old EXP (slime 4, mossling 12, wasp 30, beetle 70, boar 140) the same policy needed 412 minutes: the slime stayed the best EXP per second to
level 7, because regeneration makes a bigger monster cost far more than 3x the time. The boar (900 EXP) is never the best choice: it is the optional,
rewarding boss-like fight.

**Targets, before and after** (win rate = seeded simulation, 1,000 fights; "before" = the content at the start of T-404, measured the same way):

| Matchup | Target | Before | After |
|---|---|---|---|
| New character vs Gel Slime, 0 points, Bone Dirk | <= 12 swings, >= 30% HP | 1.25 swings, 93.9% HP | unchanged (the dirk one-shots the slime; unarmed it was 11.25 swings, 42.7%) |
| Same, 10 points (str 6 / str 4 vit 3) | <= 5 swings, >= 60% HP | 1.25 swings, 93.9% / 96.0% HP | unchanged |
| Level 3 vs Mossling (str 9 / str 6 vit 4) | >= 20% HP | 77.1% / 81.0% HP | unchanged |
| Level 5 / 6 vs Sting Wasp (str 11 / 12), Bone Dirk | 40-70% | 98.4% / 99.4% | 46.4% / 67.9% |
| Level 7 Wanderer, Bone Dirk +0, Second Wind 3, str/vit rule vs Rock Beetle | 50-75% | 0% (320 HP, atk 30) | 62.3% (all-str: 43%; without Second Wind: about 1%) |
| Level 10 Warden, Iron Blade +2, Padded Vest +2, Leather Cap, Twin Strike 3, str/vit rule vs Thornback Boar | 45-70% | 0% (620 HP, atk 48) | 56.2% (all-str: 52.4%; no armour or refine: below 30%) |
| Thistle Hollow's monsters | 50-80% each | only a Gel Slime | **not met**, see below |
| Time to level 10 | 45-90 min | 412 min | 65.3 min |

**Thistle Hollow** spawns only `monster.gel_slime` (4 of them, `thistle_hollow.grid.json`, generated from the authoring scene). The slime has to stay the trivial
first fight (T-309), so its win rate is 100% for any character, and no monster data can change that. The target needs map content that does not exist yet: 2-3
monsters (levels 8-12) added in the authoring scene, then tuned with the commands above (`--job job.warden --level 10 ... --duel <monster>`). This is the one
target this task could not meet; it is listed as a follow-up.

**Every data change and why**

| File | Change | Why |
|---|---|---|
| `monsters/sting_wasp.yaml` | `max_hp` 66 -> 90, `atk` 10 -> 13 | With the Bone Dirk it lost 98% of fights at level 5-6; now 46% / 68% with its Venom Sting. |
| `monsters/rock_beetle.yaml` | `max_hp` 320 -> 160, `atk` 30 -> 17, `def` 12 -> 9 | Unwinnable on purpose until weapons existed (ADR-002 row 117). Now 62% for a level 7 Wanderer with Second Wind. |
| `monsters/thornback_boar.yaml` | `max_hp` 620 -> 240, `atk` 48 -> 26, `def` 16 -> 10 | Same: 56% for a level 10 Warden in the best meadow gear. |
| `monsters/*.yaml` | `base_exp` slime 4 -> 14, mossling 12 -> 55, wasp 30 -> 200, beetle 70 -> 450, boar 140 -> 900; `job_exp` 3/8/20/45/90 -> 9/35/130/290/580 | Time to level 10 from 412 to 65 minutes, and the ladder slime, mossling, wasp, beetle that a player follows. Job EXP keeps its old ratio to base EXP (about 0.65). |
| `drops/thornback_boar.yaml` | Iron Blade and Oak Staff 1% -> 10% | A boar dies a few times an hour; at 1% the weapon the boar target assumes never came. |
| `drops/rock_beetle.yaml` | Padded Vest 1.5% -> 8% | 14 beetle kills take a character from level 8 to 10: a 69% chance of a vest on the way. |
| `drops/mossling.yaml` | Leather Cap 2% -> 5% | Same reason. |

No change to `formulas.yaml`, `balance.yaml`, jobs, skills or refine.

**Decisions.** *Row 219* (a weapon the new job cannot use stays worn after a job change): decided, **take it off**. The server unequips every worn item the new
job cannot use (a `job_ids` list without it, or a weapon type outside the job's) right after the job change, as if the player had taken it off (`ItemUnequipped`
and the inventory update; it stays in the bag). A character never stands in a job with a weapon it cannot use, and no skill checks are needed for it.
Code: `InventoryRules.JobCannotUse`, `InventorySystem.UnequipForNewJob`; test `A_job_change_takes_off_worn_gear_the_new_job_cannot_use`.
*Row 235* (do the reset items drop): decided, **no**. Every character starts with one of each, a reset is free and keeps the item below level 10, and the items
cannot be bought yet (no currency). A drop would make builds free to change at the levels where stat choices should matter; if respeccing turns out too stingy,
a shop (T-601 NPCs) is the place for them.

**Known limits.** The duel does not model kiting or potions, so a Spellbinder (ranged, magic) is not measured by it: a level 7 Spellbinder with the Bone Dirk and Ember Bolt 3
wins 0% against the beetle in melee, because the model never keeps it at range. The leveling estimate counts Second Wind only inside fights.
(T-1083: the duel now opens at the character's longest attack range and the monster walks in, section 17; this case was not re-measured.)


## 6. Thistle Hollow's monsters (T-407)

Row 249: the Hollow only had Gel Slimes, so T-404's 50-80% target for it could not be met. It now has three monsters of its own, tuned through the same
seeded duel (2,000 fights, seed 1, points by the str/vit rule, skills used by the duel rotation) and pinned by `tests/Game.Tests/Golden/HollowBalanceTests.cs`.
The gear is what the meadow and the Hollow drop: Padded Vest +2, Leather Cap, and for a Warden the Iron Blade +2 (job level 4 at base level 10, 6 at base level 12:
Twin Strike 3 and 5). A Wanderer is level 8 with the Bone Dirk and Second Wind 3.

| Monster | Level, role | Stats (HP / atk / def / agi) | Skill | Drops | Character | Win rate | HP left on a win |
|---|---|---|---|---|---|---|---|
| Thistle Burr | 8, the tank: slow, armoured, a 21 s fight | 315 / 16 / 12 / 2 | none | Thistle Down 60% (1-2), Padded Vest 6%, tier 2 supplies | Wanderer L8 (110 HP) | **63.3%** (all-str: 61.7%) | 27.9% |
| Dewhare | 10, the fast one: hits often and dies in 3.5 s | 160 / 26 / 4 / 30 | none | Thistle Down 30%, Leather Cap 5%, Temper Shard 8%, tier 3 supplies | Warden L10 (130 HP) | **66.5%** (all-str: 55.2%) | 33.2% |
| Duskwing Moth | 12, status caster | 250 / 27 / 6 / 16 | Dusting Scales (30% per swing, 6 s cooldown): wind damage x1.1 and a 25% chance of Stun for 1.5 s | Thistle Down 40%, Swift Elixir 5%, Antidote 10%, tier 3 supplies | Warden L12 (150 HP) | **60.3%** (all-str: 58.9%) | 26.3% |

Nothing new but data: the skill is built from the existing `damage` and `apply_status` effects and `status.stun`; the monsters use existing rigs
(`sprout`, `quadruped`, `insect`); `item.thistle_down` is the one new material (a sell-price item for the shop, no use yet).

**EXP per minute** uses the T-404 cost of a kill (8 s walking and looting + p x (the won fight + the regeneration of the HP it cost) + (1 - p) x 30 s, all over p)
and compares each Hollow monster with the best meadow monster the same character beats at least half the time (here always the Rock Beetle; the Thornback Boar's
long, risky fight earns less per minute):

| Monster | EXP per kill | Seconds per kill | EXP per minute | Best meadow monster for that character | Ratio |
|---|---|---|---|---|---|
| Thistle Burr | 1,000 | 176.4 | 340 | Rock Beetle, 298 | 1.14x |
| Dewhare | 1,100 | 151.5 | 436 | Rock Beetle, 338 | 1.29x |
| Duskwing Moth | 1,700 | 174.7 | 584 | Rock Beetle, 479 | 1.22x |

So the move to the Hollow at level 8 pays about 14% more per minute, and more at levels 10 and 12. The Burr's EXP is only 14% ahead because its long fights cost a lot of regeneration;
a character who drinks draughts would find it better than this estimate says.

**The Gel Slimes are gone from the Hollow.** A level 1 monster gives 14 EXP there (a level 8+ character needs thousands per level), dies in one hit and only crowds the three
monsters the map is for. The meadow keeps its slimes for the first fights, and `quest.first_hunt` is done there.

**Spawns** (authoring scene `thistle_hollow.authoring.tscn`, exported by `client/export-maps.ps1`): Thistle Burr 4 in x 6-12, y 1-6, 15 s respawn; Dewhare 3 in x 12-17, y 2-8, 15 s;
Duskwing Moth 3 in x 9-16, y 7-11, 20 s. The two aggressive ones are at least 10 cells from the warp arrival at (2, 7).

T-404's time to level 10 is unchanged (65.3 minutes): the best monster at levels 1-9 is still from the meadow.


## 7. The Sinag Skywalk's monsters (T-1033, the game's branch)

The first hunting ground above level 12 (`map.skywalk`, ADR-005): eight monsters for levels 12 to 22, tuned through the same seeded duel as section 6 (2,000 fights,
seed 1, skills by the duel rotation) and pinned by `tests/Game.Tests/Golden/SkywalkBalanceTests.cs`. Two on-level characters stand for the map's players, in what the
first two maps drop and the store sells (Aircon Jacket +3, Company Cap), job level = base level - 6 as in section 6, one skill point a job level spent down the list:

- **Customer Service** (`job.warden`, the tank): Steel Ruler +3, Noise-Cancel Headset, points `str=2,vit=1`, Follow-Up, then Night Shift, then Thick Skin;
- **Sales and Marketing** (`job.sales_marketing`, a damage job): Ring-Light Daggers +3, Megaphone, points `str=2,agi=1,vit=1`, Cold Call, then Quota Driven, then Big Promise.

For example: `dotnet run --project src/Game.Tools -- stats --job job.warden --level 17 --job-level 11 --spend str=2,vit=1 --weapon item.iron_blade --refine 3
--gear item.padded_vest:3,item.leather_cap,item.noise_headset --skills skill.twin_strike=5,skill.tough_body=5 --duel monster.runaway_trolley --fights 2000`.

**What a character's numbers do between 12 and 22.** Its HP doubles (150 to 312 for the tank) while its damage per hit stays about the same (the formulas give
ATK a point every few levels, and a monster's DEF takes it back). So a monster's HP times its damage can only double over these ten levels: the ladder is gentle on
purpose, and what grows is the EXP per kill and what a monster *does*. Time to kill is the tool's `expected_seconds` (auto-attacks only, exact); the win rates are
the simulation's, with skills.

| Monster | Lv | HP / ATK / DEF | EXP (job) | Customer Service: seconds to kill, win rate, HP left on a win | Sales and Marketing | Role |
|---|---|---|---|---|---|---|
| Stray Umbrella | 12 | 150 / 28 / 3 (AGI 34: half the hits miss) | 1,750 (1,140) | 6.3 s, **68.1%**, 44% | 7.4 s, **60.7%**, 56% | Fast, low HP, passive |
| Rush-Hour Pigeon | 13 | 100 / 13 / 3 | 600 (390) | 3.3 s, 100%, 83% | 4.4 s, 100%, 88% | Weak alone; met three at a time |
| Wet Floor Sign | 15 | 380 / 30 / 10 | 2,500 (1,625) | 10.5 s, **84.7%**, 24% | 11.3 s, **55.1%**, 21% | Sturdy, passive; slows |
| Exhaust Cloud | 16 | 300 / 37 / 4 | 2,300 (1,495) | 7.2 s, **82.1%**, 33% | 7.2 s, **63.1%**, 32% | Ranged, burns; fire |
| Runaway Trolley | 17 | 380 / 31 / 9 | 2,900 (1,885) | 11.8 s, **70.4%**, 25% | 11.3 s, **50.1%**, 20% | Charge: x1.7 and a knockback |
| Cable Tangle | 19 | 380 / 30 / 8 | 3,300 (2,145) | 11.0 s, **79.7%**, 30% | 11.9 s, **44.3%**, 19% | Roots and bleeds |
| Broken Turnstile | 20 | 420 / 34 / 30 | 4,400 (2,860) | 15.0 s, **72.5%**, 16% | 14.6 s, **44.7%**, 16% | Armoured, immovable |
| Stuck Escalator | 22 | 900 / 38 / 16 | 6,000 (3,900) | 24.4 s, **0%** | 24.7 s, **0%** | The elite: a shield and a slam |

Targets: the tank wins 60 to 85% of on-level fights and a won fight costs it more than 40% of its HP; the damage job wins 40 to 65% and always fewer than the tank.
All six solo monsters are inside them. No potion is drunk and nobody steps back in a duel, so a player does better than this.

**EXP per minute** by the T-404 cost of a kill (section 5), the tank at the monster's level, against the level it stands at:

| Monster | Lv | EXP per minute (tank / damage job) | EXP to the next level | Minutes for that level |
|---|---|---|---|---|
| Lamp Moth (the Hollow's best, for comparison) | 12 | 718 / 661 | 6,397 | 8.9 |
| Stray Umbrella | 12 | 777 / 831 | 6,397 | 8.2 |
| Wet Floor Sign | 15 | 1,041 / 712 | 10,268 | 9.9 |
| Exhaust Cloud | 16 | 1,131 / 794 | 11,783 | 10.4 |
| Runaway Trolley | 17 | 1,229 / 794 | 13,412 | 10.9 |
| Cable Tangle | 19 | 1,436 / 857 | 17,022 | 11.9 |
| Broken Turnstile | 20 | 1,513 / 1,081 | 19,005 | 12.6 |

Moving up from the basement pays from the first monster (8% more per minute at level 12), every step pays the tank more than the one before, and a level takes
a little longer each time (8 to 13 minutes), never a wall. A pigeon alone gives 828 a minute at level 13, which is not how it is met.

**What the duel cannot show, and what was done instead.**
- *The pigeon's pack.* A duel is one monster. Three pigeons together hit for about what one Runaway Trolley does to the same character (the test holds the
  ratio between 0.9 and 1.5), and six share one 11 x 6 stretch of the west lane with an aggro range of 5: that is the fight. It is not simulated.
- *The elite.* No on-level character wins it alone (0 of 2,000 for the tank, the damage job and a Company Nurse with its heals, who would need 72 s of hitting).
  Two characters at once are outside the tool. Its stand-in: two attackers halve the fight, so the tank is put against a copy with half the HP while still
  taking every hit: 78.2% (the damage job 46.5%, the nurse 0%). The taunt that holds it on the tank (`taunt_resist` 0.2), the slam landing on both, heals, potions,
  an interrupt and the strip of its shield are not in that number; the server tests run the interrupt and the strip with the real content.
- *Slows, roots and knockbacks* do nothing in a duel (nobody moves in one), and a ranged monster is fought as if it stood beside the character. (T-1083,
  section 17: the monster now walks in from the character's longest attack range, so a slow or a root on it counts while it comes; the melee characters of
  this section open in melee and their numbers did not move.)
  `SkywalkMapTests` runs each on the real combat pipeline: the slow slows by 30% and Clear Blocker ends it, the burn ticks every second until Gamot Bless, the root
  holds through a move order, NTE ends the trolley's wind-up and an unanswered charge throws its target three cells, Whip Lash does not move the turnstile, Req
  Gathering strips the escalator's shield.

**Cast times.** A monster's cast is the skill's `cast_time_ms` times its own `cast_time_mod` (`formulas.yaml`: shorter with DEX), so the numbers in the skills are
higher than what a player sees: Wet Floor 1,000 (893 ms on the sign), Smog Puff 1,000 (840), Trolley Charge 1,200 (1,040), Cable Snag 1,100 (909), Arm Spin 1,000
(853), Step Slam 2,000 (1,600). A test holds every one of them at 800 ms or more.

**Drops.** One material per monster (26 to 220 pesos, rising with the level, in no shop and with no use yet), the shared `drop.tier3_supplies` (pandesal, coffee,
energy drink, the Upgrade Chip at 8%), and a little more of the Upgrade Chip from the sign (4%), the trolley (5%), the turnstile (8%) and the escalator (25%, one
or two). No equipment: a tier above the level-10 job gear is its own task.

**Spawns** (`tools/mapgen/skywalk.py`, exported by `client/export-maps.ps1`): 41 monsters on 633 cells of deck (the plaza: 26 on 1,312), respawning in 12 to 20
seconds, the one escalator in 120. Every monster that attacks on sight spawns beyond its aggro range of both arrival cells.

No change to `formulas.yaml`, `balance.yaml`, jobs, player skills or any earlier monster; sections 5 and 6 and their tests are as they were.

## 8. The boss roster (T-1018, the game's branch)

Nine bosses for levels 15 to 30 and the December horde (ADR-005 "The boss roster"), measured with the same seeded duel as section 7 (2,000 fights, seed 1) and the
same on-level characters in the same gear, plus a Company Nurse (Giant Thermometer +3, First-Aid Kit, points `int=2,vit=1`); pinned by
`tests/Game.Tests/Golden/BossBalanceTests.cs`. The gear is what section 7 uses because the game has no equipment tier above it yet, so a level-30 character here
is under-dressed: when a tier comes, these numbers move.

**The stand-in for a party, and what it leaves out.** A duel is one character against one monster. As section 7 measures the elite against a copy with half its
HP for two attackers, a boss is measured against a copy with **a quarter of its HP** for a party of four (a fifth for the dragon, the full party of five): the
tank takes every hit and nobody heals it. That is harsher than a party in one way (no nurse, no potion, no accountant's shield) and kinder in several: the duel
runs **no phases** (no enrage stack, no summoned monster, no phase skill; a skill a phase unlocks is never cast), and whatever needs a second player or a map is
outside it (a chain, a pull, a zone, an aura, a blink, a failed taunt, the hit back on a second melee attacker). So the table says that the plain exchange of
blows is winnable for four and mostly lost by three. It does not say how hard the mechanics make a fight; those are tested one at a time on the server
(`BossRosterTests`), and nobody has played them.

| Boss | Lv | HP / ATK / DEF | EXP (job) | Alone: win rate of each of the three jobs; seconds the tank's blows would take | Party | The tank against its share: win rate, HP left | The damage job | One member fewer |
|---|---|---|---|---|---|---|---|---|
| Ghosting Trainee, AWOL | 15 | 1,300 / 18 / 8 | 10,000 (6,500) | **0%**; 44.9 s | 4 | **55.7%**, 22% | 51.1% | 20.0% |
| Marites, Pantry Queen | 17 | 1,600 / 25 / 9 | 11,600 (7,540) | **0%**; 45.6 s | 4 | **68.7%**, 20% | 30.6% | 23.0% |
| Un-Muted Micromanager | 19 | 2,000 / 30 / 12 | 13,000 (8,450) | **0%**; 57.5 s | 4 | **74.5%**, 26% | 47.1% | 23.8% |
| Karen, Destroyer of CSAT | 20 | 2,200 / 22 / 12 | 17,600 (11,440) | **0%**; 63.8 s | 4 | **66.0%**, 16% | 24.7% | 8.6% |
| Mamser Per My Last Email | 22 | 2,400 / 28 / 10 (MATK 38) | 21,000 (13,650) | **0%**; 59.8 s | 4 | **74.0%**, 24% | 38.7% | 10.6% |
| 4:59 PM Urgent Revision | 24 | 2,700 / 26 / 14 | 24,000 (15,600) | **0%**; 81.0 s | 4 | **63.7%**, 20% | 19.7% | 7.9% |
| The Sudden Scope Creep | 25 | 3,000 / 31 / 16 | 26,000 (16,900) | **0%**; 80.7 s | 4 | **68.9%**, 14% | 14.3% | 5.9% |
| Dagsa Gridlock Leviathan | 27 | 3,600 / 30 / 24 | 30,000 (19,500) | **0%**; 101.4 s | 4 | **91.5%**, 20% | 33.1% | 12.4% |
| Tax-Season Dragon | 30 | 4,000 / 28 / 20 (MATK 30) | 36,000 (23,400) | **0%**; 117.1 s | 5 | **67.5%**, 17% | 12.5% | 14.1% |

Targets: nobody wins alone; against its share the tank wins 55 to 92% and keeps less than 30% of its HP; a party one member smaller wins under 25%. Karen's ATK
is low because Escalated answers every close hit (10 HP at the level she casts it): most of what the tank loses to her, it loses to its own blows. The trainee's
is low because its Sudden Reply always crits. The bosses that attack on sight see three cells; a taunt fails on them 30 to 85 times in 100.

**Fight length.** A character's damage hardly grows from 15 to 30 (section 7) and a boss's HP triples, so fights get longer with the level: by the stand-in, four
tanks' blows take 11 seconds at level 15 and 25 at level 27. A real party has a healer and a support job in it and takes longer. These are short fights for
bosses: the numbers are conservative on purpose until a tier of gear gives them a measure. T-1020 gave them a place (two party dungeons, ARCHITECTURE §5.3.1)
and moved no number: no monster's stats, EXP or drops changed, nothing scales with the size of a party, and the trash on the way is the skywalk's and the plaza's
monsters as they are. What changed is how often a boss can be killed: its respawn of five to ten minutes on the open skywalk is now once per instance, and with
the daily lockout once a day per character for the boss that clears a dungeon; the bosses on the way are once per instance, and an uncleared instance can be left
and a new one started, so they can still be farmed at the cost of the walk. Whether that wants a lockout of its own is for the balance pass that sets their loot.

**Cast times.** Unlike the skywalk's monsters (section 7), every monster of the roster lists `cast_time_mod: 1`, so a skill's `cast_time_ms` is what a player
sees: Seen-Zone 0.8 s, Namamasko Po 0.8, Sudden Reply 0.9, Chismis, 1-Star Review, Bumper Jam and Red Tape 1.0, Escalate, Quick Sync and Feature Creep 1.2, Need
by EOD 1.4, Spill the Tea, Store Credit, Rush Hour and Late Penalty 1.5, Per My Last 1.8, CC Everyone 2.5. Nothing to react to is under 0.8 s. A phase's skills
have no cast at all.

**EXP and drops.** A boss gives 6.5 to 9 EXP per point of its HP, inside what the skywalk's ladder gives (6.6 to 10.5), and one kill is less than the level the
boss stands at needs (10,000 of 10,268 at level 15; 36,000 of 45,622 at level 30) before the party shares it; it comes back in 5 to 10 minutes, so a boss is an
event, not a way to level. Each drops its trophy every time (260 to 760 pesos, in no shop), Upgrade Chips 4 times in 10 (one or two), Warm Pandesal 6 times in
10, and rolls the shared `drop.tier3_supplies`. The monsters a boss summons (Loose Rumor, Change Request, Manager on Duty) give no EXP and drop nothing.

**The horde.** A Christmas Inaanak (level 15, 110 HP, ATK 13, 500 EXP, a Thank-You Drawing one time in two) is no fight alone: both characters win every duel
with over 85% of their HP. Fifteen attack on sight from one area, and fifteen at once deal about 147 HP a second to a tank of 192: the pack is the boss, and
area skills, chains and zones are what it is for. Each comes back after 3 minutes while December lasts. A duel is one monster, so the pack is not measured.

No change to `formulas.yaml`, `balance.yaml`, jobs, player skills or any earlier monster; sections 5 to 7 and their tests are as they were (two assertions of
section 7's test now leave the bosses out of the skywalk's ladder).

**Bodies (T-1043).** The four things have a `hit_radius` (ARCHITECTURE §4 "Hit radius"): the Urgent Revision, the Scope Creep and the Leviathan 1 (a body of
3 x 3 cells), the Dragon 2 (5 x 5). No number of theirs changed, but every range of theirs now counts from the body's edge, so measured from the monster's own
cell each reaches farther by its radius: the Dragon's `attack_range` of 2 hits four cells from its cell and Late Penalty's three cells five; the Leviathan's
reach of 2 is three, and Rush Hour and Gridlock take everyone within seven cells of its cell (six from its body) and leave them at the body's edge, two cells
from its cell, not one. The other way the same: a melee player stands one cell from the body (two or three from the monster's cell), a skill's range is counted to
the body, an area hits a body whose edge it touches, and the formula variable `distance` (the QA shots' +4% a cell) is the distance to the body, so a shot at the
Dragon from the same spot counts two cells less than before. Time to kill and damage per hit are unchanged (`BossBalanceTests` and the golden files did not move:
the duel stands the two beside each other either way); `BossRosterTests` holds the new reaches for the Leviathan and the Dragon, `HitRadiusTests` the rule.

## 9. Refining through a skill (T-1022, the game's branch)

`content/refine.yaml` got one number, `skill_bonus_cap: 10`, and no other changed: the steps are +1 and +2 at 100%, then 90/75/60/45/30%, with the materials and failure
outcomes they had (`The_games_refine_table_is_unchanged_for_the_npc_and_ten_points_better_through_the_top_level_skill` holds them as golden values). The cap is the most
percentage points the stat `refine_bonus` adds to a step when the refine was opened through a skill; Asset Appraisal (`skill.asset_appraisal`, Accounts Payable) grants
2 per level, so level 5 is exactly the cap, and the validator refuses content that grants more than the cap (the rest would never count).

| Step | NPC | Skill level 1 (+2) | Skill level 5 (+10) | Failure |
|------|-----|--------------------|---------------------|---------|
| +1, +2 | 100% | 100% | 100% | keep |
| +3 | 90% | 92% | 100% | keep |
| +4 | 75% | 77% | 85% | keep |
| +5 | 60% | 62% | 70% | down |
| +6 | 45% | 47% | 55% | down |
| +7 | 30% | 32% | 40% | break |

What that is worth, computed from the table: taking one item from +4 to +6 costs 18.0 Upgrade Chips on average at the desk and 12.5 through the level-5 skill (about
30% fewer, since a failure at +5 or +6 drops a level that must be bought again), and the last step breaks 6 times in 10 instead of 7. That is a real edge for one job
on the hard steps, and it is all the skill does: a failure is never softened and no step is added. Whether 10 is the right cap is for the pass that sets +8 to +10.
`derived_stats.json` grew by one row per job and level
(`refine_bonus`, 0 for every job: the stat is a skill's, and the snapshot's builds learn no skills). The brief's "+1 to +10" is not built: +8 to +10 need chances,
materials and a look at what +10 gear does to the roster (sections 5 to 8), which is a balance task.

## 10. Overtime (T-1023, the game's branch)

Numbers in `content/risk_modes/overtime.yaml` and `content/statuses/burnout.yaml`; nothing in `formulas.yaml` or `balance.yaml` changed, and with the mode off
every number and golden value is what it was.

| Number | Value | Why |
|--------|-------|-----|
| `drop_rate` | +50% | The brief's. One more roll of the monster's tables at half of every chance, for the character on overtime only; under `events.max_bonus_percent` (100) together with the live events' and Hazard Pay's (30): Overtime with Hazard Pay is +80%, with a +100% event it adds nothing |
| Burnout, a stack | every 60 s on overtime | A hunting loop of ten minutes reaches the top; a short detour does not matter |
| Burnout, most stacks | 10 | |
| Burnout, per stack | -3% ATK, -3% MATK, -2% DEF | See below |
| Pouch | 20 different items | More than any one map drops: the pouch fills by time, not by variety |
| Toggle cooldown | 30 s | Longer than a fight with anything but a boss, so the switch cannot be flipped around one |

**What overtime is worth.** Kills per minute fall roughly with damage, so drops per minute on overtime are about `1.5 x (1 - 0.03 x stacks)` of the plain rate:

| Stacks | Damage | DEF | Drops per minute against plain |
|--------|--------|-----|--------------------------------|
| 0 | 100% | 100% | 1.50 |
| 3 | 91% | 94% | 1.37 |
| 5 | 85% | 90% | 1.28 |
| 8 | 76% | 84% | 1.14 |
| 10 | 70% | 80% | 1.05 |

So the first minutes pay half more, ten minutes in the mode barely pays for itself while the character takes more damage with everything in the pouch at stake,
and the average over a ten-minute shift is about +28%. That is the intended loop: go out, fill the pouch, walk back, switch off, rest (the stacks go at once in a
safe zone), bank. The numbers are computed from the table, not simulated: `BalanceSimulator` duels have no drops, and a monster's kill time against damage is not
exactly linear (overkill on weak monsters hides the first stacks; a boss fight shows all of it). The death itself already costs `death.exp_penalty_percent`; the
pouch is on top. No drop table changed.

## 11. Vending stalls (T-1024, the game's branch)

Numbers in `content/balance.yaml` `vending`; nothing in `formulas.yaml` changed, and no golden value moved (a stall changes no stat and no drop).

| Number | Value | Why |
|--------|-------|-----|
| `min_base_level` | 10 | Where the second jobs start; the stall's skill is on one of them (Accounts Payable, after one level of Tax Exempt). A fresh throwaway character cannot open a stall |
| `max_listings` | 12 | Two screens of the stall window on the smallest phone; a bigger sale is a second stall later |
| `max_unit_price` | 1,000,000 | No sample item is worth a thousandth of it (the dearest shop row is a few thousand pesos; a slime's drop sells for single digits), so it limits nothing honest; it bounds what one sale can move between two accounts |
| `max_stall_value` | 5,000,000 | All listings of one stall together: five of the dearest units. With the rate limit on openings (4 a minute) it bounds what one account can put up for sale per minute |
| `open_fee` | 100 | A "permit". About eight Warm Pandesal sold to the shop (12 each): nothing to a level-10 character, but opening and closing all day to dodge the offline limit costs something. A sink, paid whatever sells |
| `tax_percent` | 5 | Of every sale, rounded down, out of the seller's price. The game's first standing currency sink that scales with the economy: quests and shops make pesos, stalls only move them and destroy a twentieth |
| `range` | 3 | Stalls stand side by side on a row; a buyer two cells back still reads the one in front of it |
| `offline_limit_seconds` | 28,800 | Eight hours: one shift. A stall stands that long with its owner away, then closes |

**The arithmetic.** A sale of `price × quantity` takes that total from the buyer; `floor(total × tax_percent / 100)` is destroyed; the seller's held proceeds
grow by the rest. So the tax on a 19-peso sale is 0, on 20 it is 1, on 1,000 it is 50. Small sales escaping the tax is accepted: splitting a sale into
1-unit purchases to dodge it costs the buyer a rate-limited request per unit and saves at most `100 / tax_percent - 1` pesos a unit (19 at 5%). A fork that minds
sets a minimum price instead of changing the rounding.

**Against the shops.** A shop buys a draught for 12 and sells it for more; a stall lets a player sell it for anything from 1 up. Stalls therefore sit between
the shop's two prices for anything a shop sells, and are the only price for what shops do not sell (cards, refined gear with a crafter's name). `shop_buy_mod`
and `shop_sell_mod` (Tax Exempt) do not touch a stall's prices: those are players' own. The arbitrage guard of §shops is unaffected: a stall creates no currency.

**What was not simulated.** There is no economy simulation in the template (`BalanceSimulator` duels have no drops and no currency). The numbers above are
bounds chosen against the sample prices, not tuned against play; a fork with real players tunes `tax_percent` against the currency its quests and shops create.

## 12. Gear for the four empty slots (T-1041, the game's branch)

Until T-1041 no item fitted `head_mid`, `head_low`, `garment` or `footgear`. There is now one for each, and they are deliberately the weakest gear in the game: a
character can wear all four on top of everything it wore before, so together they must not be a tier.

| Item | Slot | Modifier | Buy / sell | Weight | Source |
|------|------|----------|-----------|--------|--------|
| `item.blue_light_glasses` | `head_mid` | `hit` +2 | 150 / 45 | 5 | `shop.meadow_goods` |
| `item.commute_mask` | `head_low` | `mdef` +2 | 140 / 42 | 2 | `drop.duskwing_moth`, 6% |
| `item.office_blanket` | `garment` | `def` +2 | 220 / 66 | 25 | `shop.meadow_goods` |
| `item.desk_tsinelas` | `footgear` | `flee` +2 | 130 / 39 | 8 | `drop.dewhare`, 6% |

**Against the curve.** The Company Cap gives `def` +1 and `mdef` +1 for 120; the Aircon Jacket `def` 4 (+2 a refine level) with a card slot for 250. The blanket is half an
unrefined jacket with no card slot and no refining; the mask is the cap's magic half doubled and nothing else. `hit` and `flee` are `base_level + dex (agi) + 10`, so +2 is
two points of a primary stat's worth of accuracy or dodge and nothing of what that stat gives besides; the Clipboard alone takes 3 `flee` away. None has a level or job
requirement, a card slot or `refinable`, so no later system (cards, refining, Asset Appraisal) multiplies them.

**All four on one character** add `hit` +2, `flee` +2, `def` +2 and `mdef` +2 and 40 weight, for 640 pesos if all were bought (two are drops only). The golden row is
`GoldenCharacterTests.Wanderer_level_3_with_the_face_shoulder_and_foot_pieces_too`; the items' own rows are in `EmptySlotGearTests`. `content/formulas.yaml` is unchanged.

**The drops** are 6%, between the cap's 5% on the Desk Plant and the jacket's 8% on the Jammed Printer (§5), on two monsters of the parking basement (§6): the Basement Rat (level 10), which already drops the cap, and the Lamp Moth (level 12).
The skywalk's monsters drop no equipment (§7, `SkywalkBalanceTests`: no new equipment tier on that map), and that rule stands. Every shop buys them back at 30%, as other gear.

**What was not simulated.** No duel was re-run: the weapon and skywalk goldens equip none of the four, so their rows did not move. +2 `flee` against a level 16 monster's
`hit` and +2 `def` against its `atk` are below what one level changes; a fork that adds stronger pieces for these slots should add them to the duel rows.

## 13. Channels of hub maps (T-1025, the game's branch)

Numbers in the two hubs' YAML (`channels`) and in `content/balance.yaml` `channels`; nothing in `formulas.yaml` changed and no golden value moved (a channel
changes no stat, no drop and no EXP: each channel is the map as it was).

| Number | Value | Why |
|--------|-------|-----|
| `channels.players` (the plaza, the office floor) | 60 | `aoi.max_visible` is 50: a phone is sent at most 50 entities, monsters and NPCs among them. At 60 a full channel fills the view and little is cut; at 200 most of the crowd would be there and unseen |
| `channels.max` (both) | 6 | 360 characters a hub before the soft cap, of a world's 1,000 slots; each channel is a tick thread, so the two hubs cost at most ten more |
| `switch_cooldown_seconds` | 30 | Long enough that nobody hops through every channel to scout the stalls or to follow somebody who left; short enough that a wrong pick is not a punishment |
| `empty_close_seconds` | 300 | A party that walks into a dungeon and wipes at the first pull is back within five minutes and finds its channel |
| `remember_seconds` | 1800 | A dropped connection, a phone call, a restart of the app: the next login is back where it was. After half an hour it arrives like anyone else |

**What channels do to the economy.** The plaza's stall zone has six cells, so each channel has six stalls: more channels, more stalls, and a buyer who wants
to see them all pays the 30 s switch between them. That is the one balance lever here: a longer cooldown makes each channel more of a market of its own, a
shorter one makes the plaza one market with a walk in it. Monsters are per channel too: the plaza's field (26 monsters) exists once per channel, so the EXP an
hour of a crowded plaza is spread over as many fields as there are channels instead of being fought over. That favours the hub's low-level field slightly at
peak times; it was not simulated (the field is for levels 1 to 5, and `players` counts everyone on the map, most of them standing in the safe zone).

**Not measured.** Any of it with real players: the numbers are first values, chosen from the crowd cap and the thread cost, to be set again from the load test
(T-803) and from how full the hubs get.

## 14. Guild war (T-1026, the game's branch)

Numbers in `content/wars/hostile_takeover.yaml`, `content/maps/boardroom_floor.yaml` and `content/balance.yaml` `war`. Nothing in `formulas.yaml` changed
and no golden value moved: outside a match no player has a team, and the scale applies only on a map with `hostility: teams`.

| Number | Value | Why |
|--------|-------|-----|
| `war.pvp_damage_percent` | 40 | The one PvP scale. Measured below: at 100 an equal's auto-attacks take a fighter down in 5 to 17 swings; at 40 in 12 to 43. With 20 a side, focus fire is the normal case: five attackers on one target need about five seconds at 40 and two at 100 |
| `war.rematch_reward_percent` | 0 | Two guilds that met already today are paired again only when nobody else signed up, and then the match pays nothing: a win cannot be traded in a loop |
| `team_size` | 20 | Both teams are 40 characters: inside the crowd cap (`aoi.max_visible` 50) and the 40 characters a phone animates at full rate (ARCHITECTURE §9). 30 a side does not load |
| `min_fighters`, `low_turnout_reward_percent` | 5, 0 | A side with fewer than five fighters: no reward for anybody. Two friends in two guilds cannot farm an empty floor |
| `signup_seconds`, `match_seconds` | 600, 900 | Ten minutes to gather, fifteen to fight: 25 minutes of the schedule's hour |
| `score_to_win`, `capture_score_per_second` | 1200, 1 | Three points. Holding two of three against one for ten minutes wins (1,200 to 600); all three, in under seven. An even fight goes to time |
| `respawn_seconds`, `respawn_protection_seconds` | 8, 4 | A death takes a fighter out for 8 s plus the walk (the middle point is 12 to 15 cells from a base: 3 to 4 s at `move_speed`'s 3.5 to 6 cells a second): about 12 s of a point undefended. Four seconds of immunity cover the walk out of the base and most of the way, so a fighter arrives at a point with little or none left |
| `rewards.winner` | 400 pesos, 3 Healing Draughts | About four dungeon clears (80 to 100 each), once a day at most in practice |
| `rewards.loser` (and a tie, both) | 120 pesos | Showing up is worth more than a dungeon clear; losing on purpose is worth less than a third of winning |

**Measured** (`WarBalanceTests`: 4,000 seeded swings through the resolver, a character against its own copy, the job's best weapon, points spread evenly;
auto-attacks only):

| Fighter | Max HP | At 100%: a swing, swings, seconds | At 40%: a swing, swings, seconds |
|---------|--------|-----------------------------------|----------------------------------|
| Employee (`job.wanderer`), level 1 | 48 | 10.4, 4.6, 4.3 s | 4.0, 12.0, 11.1 s |
| `job.warden`, level 20 | 242 | 33.5, 7.2, 6.6 s | 12.8, 19.0, 17.3 s |
| `job.spellbinder`, level 20 | 216 | 19.1, 11.3, 10.3 s | 7.2, 30.1, 27.5 s |
| `job.warden`, level 40 | 513 | 36.3, 14.1, 12.0 s | 14.5, 35.3, 30.0 s |
| `job.company_nurse`, level 40 | 414 | 24.2, 17.1, 14.5 s | 9.7, 42.7, 36.2 s |
| `job.sales_marketing`, level 40 | 414 | 32.5, 12.7, 9.6 s | 12.7, 32.6, 24.5 s |

**What was not simulated, and is a risk.** Skills: every multiplier, stun, sleep, silence, knockback, shield and immunity was tuned against monsters, and all
of them reach the other team (ADR-007 point 6). A stun that holds a boss for two seconds holds a player for two seconds; a status that makes its bearer
immune makes a point uncapturable against it for its duration. Heals are not scaled, so a healer outlasts 2.5 times more damage than against a monster of the
same attack. Level gaps: nothing brackets a match by level, so a guild of level 40s meets a guild of level 10s. The `stats` tool's `--duel` fights monsters
only. None of it was played by people. The scale is a first value: lower it if fights end before a healer can act, raise it if nobody dies on a point.

**Not measured.** 20 against 20 with real players, on a phone or anywhere: the scripted run is 2 against 2 (ARCHITECTURE §9 "Guild war").

## 15. Sinag Tower Rooftop and Server Room (T-1065, the game's branch)

The hunting map for levels 22 to 35 (`map.tower_rooftop`, ADR-005), above the office floor: nine monsters and two rare elites, tuned through the seeded duel of
sections 7 and 8 (2,000 fights, seed 1) and pinned by `tests/Game.Tests/Golden/RooftopBalanceTests.cs`. **Five on-level characters**, one per archetype, each in its
job's real kit (job level = base level - 6, skill points down the job's list five at a time, the job's own weapon +3), dressed in what the earlier maps drop and
the shops sell (Aircon Jacket +3, Company Cap, the job's level-10 off-hand or accessory) **and the four pieces of the empty slots (T-1041)**, since no gear tier
above that exists yet: the tank (Customer Service, `str=2,vit=1`), melee (Sales and Marketing, `str=2,agi=1,vit=1`), ranged (Procurement with the
Purchase-Order Cannon, `dex=2,str=1,vit=1`), caster (Software Developer with the Loud Keyboard, Hotfix then Infinite Loop then Hotspot, `int=2,dex=1,vit=2`) and
healer (Company Nurse, `int=2,vit=1`). With the four empty-slot pieces an L22 tank beats the skywalk's Broken Turnstile 98% of the time: the step up is real.

**The stand-ins.** A duel runs no aura, trigger, zone, pull or blink. Three mechanics are numbers, so they are put in: a character within two cells of the Water
Tank Overflow is Soaked the whole fight (`damage_taken` +15; a bow shoots from four cells and is left dry), whoever the Ticket Queue hits fights with five stacks
of Micromanaged (aspd -30%), and the Server Rack's Hot Aisle takes, before the fight starts, what its stacking burn would take over the fight's length (1, 2,
3, 4, then 5 HP a second; the bow again stays out of it). Everything else (the crow's blink, the puddle, the chain's second and third target, the charge's
throw, the lasso's pull, the stun the next hit breaks) is run by `RooftopMapTests` on the server, not counted here.

| Monster | Lv | HP / ATK / DEF | EXP | Tank: win, HP left, seconds of blows | Melee: win, HP left | Mechanic, and the answer |
|---|---|---|---|---|---|---|
| Rooftop Crow | 22 | 330 / 36 / 6 (AGI 30) | 4,700 | 83.7%, 32%, 11.2 s | 55.5%, 29% | Packs of 2-3 on the helipad, attack on sight; Swoop blinks behind the target: back to a wall, area skills |
| Drip Tray | 24 | 620 / 43 / 14 | 6,000 | 83.9%, 20%, 15.4 s | 51.2%, 16% | Passive; Drip leaves a puddle (zone) with Sticky Floor and a sting a second: step out, Clear Blocker |
| Loose Satellite Dish | 25 | 400 / 52 / 8 | 6,200 | 83.5%, 23%, 10.3 s | 44.1%, 20% | Ranged (4), attacks on sight; Signal Beam chains to two more within 3 cells: spread out |
| Runaway Compressor | 27 | 600 / 39 / 14 | 7,350 | 74.4%, 24%, 16.2 s | 45.1%, 15% | Cold Surge: wind-up, blink through, a 2-cell ram, Cold Draft (slow): interrupt, Clear Blocker |
| Water Tank Overflow | 28 | 870 / 30 / 22 | 8,550 | 84.9%, 16%, 22.5 s | 47.5%, 12% | Passive, tanky; Overflow aura: Soaked (+15% damage taken) within 2 cells: fight from range, pull it apart, strip the buff |
| Feral LAN Cable | 29 | 560 / 48 / 10 | 8,050 | 82.2%, 25%, 12.9 s | 50.4%, 14% | Cable Lasso pulls from 5 cells, roots and bleeds: Clear Blocker, Gamot Bless, an interrupt |
| Overheating Server Rack | 31 | 760 / 36 / 28 | 10,100 | 84.6%, 17%, 20.7 s | 44.4%, 8% | `immovable`; Hot Aisle aura, a burn stacking a second up to five: range, step out and back, Gamot Bless |
| Sentient Ticket Queue | 32 | 600 / 44 / 14 | 9,900 | 83.8%, 23%, 19.9 s | 48.8%, 17% | New Ticket (a trigger): each hit adds a Micromanaged stack: Clear Blocker, strip the buff |
| Blue Screen Bot | 34 | 600 / 62 / 16 | 11,150 | 84.1%, 20%, 15.3 s | 42.1%, 10% | Fatal Error: 1.3 s wind-up, then a stun the next HP-taking hit breaks: interrupt, step out |
| UPS Battery Bank (elite) | 33 | 2,400 / 44 / 22 | 24,000 | alone 0% | alone 0% | `immovable`; a shield of 10% HP topped up every 2.5 s unless hit without pause; a blast on its last HP |
| The Legacy Mainframe (elite) | 35 | 3,000 / 40 / 24 | 36,000 | alone 0% | alone 0% | Lock-In pulls the one holding its threat and adds Technical Debt (+8% damage taken, 5 stacks); Batch Job; cheats death once |

Targets as on the skywalk: the tank wins 60 to 85% of on-level fights and a won fight costs it more than 40% of its HP; the melee job wins 40 to 65% and always
fewer than the tank; the tank's blows take 10 to 25 seconds. All nine are inside them.

**The archetypes at 22, 28 and 35** (win rates against the monsters of each level window; the healer is 0 everywhere). Re-measured by T-1083 with the
duel's range model (section 17); the T-1065 numbers, measured in melee from the first second, are in brackets where they moved:

| Level | Monster | Tank | Melee | Ranged | Caster |
|---|---|---|---|---|---|
| 22 | Rooftop Crow | 83.7% | 55.5% | 85.7% (67.2%) | 100% |
| 28 | Loose Satellite Dish | 95.9% | 69.4% | 98.6% (67.5%) | 100% (98.4%) |
| 28 | Runaway Compressor | 88.0% | 55.9% | 96.6% (29.3%) | 0% |
| 28 | Water Tank Overflow | 84.9% | 47.5% | 76.8% (0.3%) | 0% |
| 35 | Blue Screen Bot | 93.7% | 61.9% | 98.5% (39.6%) | 0.3% (0%) |
| 35 | Sentient Ticket Queue | 95.4% | 83.8% | 98.8% (72.4%) | 100% (45.4%) |

What is asserted: the tank (60%+) and melee (40%+) win against everything of their level; the blows of the tank, melee and ranged take 25 s at most; the ranged
job and the caster each have a fight of 40% or better at every level (the soft and the evasive for the bow; the ones its fire suits for the caster); the
healer wins none alone. *Until T-1083 the duel stood every character next to its monster from the first second*, and the bow lost to the plated monsters
(DEF 22 and 28 bounce its shots). With the range model (section 17) the bow shoots two to six times before the monster arrives and wins 77% or more of every
fight here. The caster gets one or two casts in, which is not enough where its fire does little (water, shadow): it dies with SP left, so neither range nor
regeneration is what it lacks there. The healer (heals below half HP, a thermometer for a weapon) is a party job, as it was on the skywalk (sections 7 and 8).
Nobody kites in the duel; a real player can.

**Elites.** No on-level character of any archetype wins either alone (0 of 2,000). The stand-in for a party (sections 7, 8): the tank against a copy with its share
of the HP, taking every hit. The UPS Battery Bank is a fight for three (the tank wins 85.5% against a third, 3.6% against a half), the Legacy Mainframe one for
four (74.1% against a quarter, 12.3% against a third). The bank's recharging shield, its failsafe blast and the mainframe's debt and backup do run in the duel;
its pull, the debt staying on a tank that does not hand it over, and the slam on everyone within two cells need a second player. Each is one spawn, back after 10
and 15 minutes.

**EXP per minute** by the T-404 cost of a kill (section 5), the tank at the monster's level: 1,934 (crow) rising at every step to 3,399 (bot). From the skywalk the
step pays at once: at level 22 the skywalk's best for the same tank is 1,825 a minute. A level takes 12.1 minutes at 22 and 17.6 at 34, a little longer each
time (the skywalk's last took 12.6). At **level 25** the dish gives 133,000 EXP an hour (13.9 minutes a level); at **level 32** the queue gives 187,000
(16.8 minutes). The elites give 10 and 12 EXP per HP, shared by their party; one kill is less than the level they stand at needs.

**Cast times.** Every skill to react to is at least 800 ms as the monster casts it (`cast_time_mod` from its DEX): Swoop 800, Drip 924, Signal Beam 865, Cold
Surge 1,138, Cable Lasso 880, Fatal Error 1,292, Legacy Lock-In 850, Batch Job 1,701. The buffs on themselves (Overflow, Overheat, New Ticket, Trickle Charge,
Arm Failsafe, Restore Point) are not answered during the cast.

**Drops.** Five materials in no shop (180 to 480 pesos, rising the farther in they drop: Rooftop Feather, Compressor Coil, Copper Patch Cord, Thermal Paste,
Burnt Capacitor), each monster's own table first, the Upgrade Chip as a small extra on six of them and more on the elites, and the shared `drop.tier4_supplies`:
tier 3's four entries a step up (pandesal 15% for one or two, coffee 8%, energy drink 3%, the Upgrade Chip 10%). No equipment: a gear tier for 22 to 35 is its
own task, and when it comes these numbers move.

No change to `formulas.yaml`, `balance.yaml`, jobs, player skills, any earlier monster or status; sections 5 to 14 and their tests are as they were.

## 16. The gear tiers for levels 22 to 50 (T-1071, the game's branch)

Until T-1071 the strongest gear was the level-10 job gear and the store's armour (sections 5, 12, 15), so a character past the rooftop had nothing to grow
into, and the 35-50 station (#1069) would have been unfair: at level 42 a tank in that gear wins 63%, 26% and 2% of the three fights below. Two tiers fix that,
with no new mechanism (no crafting: refining, T-1022, only raises a refine level):

- **Tier 22-35** and **tier 35-50**, each with one weapon for every weapon type the jobs fight with (dagger, sword_1h, sword_2h, mace, staff, spear, bow,
  knuckle; each weapon names the jobs whose level-10 weapon has its type, so every job but the Trainee has one) and a piece for every worn slot (head_top,
  head_mid, head_low, body, garment, footgear, shield, accessory). `min_base_level` 22 or 35, card slots and refining as the level-10 gear (weapons and body
  pieces 1 card slot and refinable, the shield refinable). Armour fits any job.
- **Where it comes from.** Kuya Rodel at the Procurement desk of the office floor (`npc.procurement_lead`), from base level 22: his **Procurement Catalogue**
  (`shop.procurement_catalog`) sells the plain pieces for pesos; his **requisitions** (`quest.req_*`, repeatable, existing `collect` and `talk` objectives,
  one item reward) hand out the better ones for materials; three **rare** pieces drop from the rooftop's elites (2-3%). The station's five materials (Punched
  Ticket, Door Seal Rubber, Rail Grease, Pantograph Shoe, Signal Lens: 520 to 950 pesos) are items now, dropped by nothing until #1069, so the 35-50
  requisitions can name them; the 22-35 requisitions take only the skywalk's and the rooftop's materials, so that tier can be finished today, and they give
  the skywalk's eight materials (T-1033, "no use yet") their first use.
- **Placeholder looks** reuse the look of the level-10 piece of the same slot and weapon type (no new model; D-1072 draws them). Accessories are not drawn.

| Lv | Name | Slot | Jobs | Modifiers | Buy / sell | Source |
|----|------|------|------|-----------|-----------|--------|
| 22 | Twin Box Cutters | weapon (dagger, ATK 44) | sales_marketing | aspd 8%; agi 1 | 3600 / 1080 | catalogue |
| 22 | Rack Rail Blade | weapon (sword_1h, ATK 50) | warden | str 2 | 3600 / 1080 | catalogue |
| 22 | Printing Calculator | weapon (sword_2h, ATK 44) | project_accountant | def 2; int 3 | 3800 / 1140 | catalogue |
| 22 | Embosser Mace | weapon (mace, ATK 48) | accounts_payable, warden | str 2 | 3800 / 1140 | catalogue |
| 22 | Ergonomic Keyboard | weapon (staff, ATK 18) | spellbinder, business_analyst, human_resources, company_nurse | matk 16 + refine * 3; heal_power 6 + refine; int 3 | 3600 / 1080 | catalogue |
| 22 | Antenna Pike | weapon (spear, ATK 42) | network_engineer, project_manager | matk 8 + refine * 2; agi 1; dex 1 | 3600 / 1080 | catalogue |
| 22 | Label-Gun Crossbow | weapon (bow, ATK 42) | procurement, quality_assurance | dex 2 | 3800 / 1140 | catalogue |
| 22 | Binder Clip Knuckles | weapon (knuckle, ATK 25) | billing_collection | matk 12 + refine * 3; int 3 | 3600 / 1080 | catalogue |
| 22 | Facilities Hard Hat | head_top | any | def 2; mdef 1 | 1200 / 360 | catalogue |
| 22 | Server Room Fleece | body | any | def 6 + refine * 2 | 1800 / 540 | catalogue |
| 22 | Safety Shoes | footgear | any | def 1; flee 3 | 1200 / 360 | catalogue |
| 22 | Rack Panel Shield | shield | any | def 3 + refine; mdef 3 | 2000 / 600 | catalogue |
| 22 | Cold Aisle Parka | body | any | def 7 + refine * 2; mdef 2 | - / 900 | requisition (10 compressor_coil, 5 thermal_paste, 10 mop_head, 10 sooty_filter) |
| 22 | Anti-Static Drape | garment | any | def 3; flee 2 | - / 600 | requisition (8 copper_patch_cord, 10 tangled_earphones, 10 umbrella_rib) |
| 22 | Safety Goggles | head_mid | any | hit 4 | - / 450 | requisition (6 rooftop_feather, 15 pigeon_feather, 5 escalator_step) |
| 22 | Server Room Keycard | accessory | any | max_hp 80; max_sp 15 | - / 600 | requisition (3 burnt_capacitor, 10 turnstile_arm, 10 trolley_caster) |
| 22 | Acid-Proof Respirator | head_low | any | mdef 3; def 1 | - / 500 | `drop.ups_battery` 3% |
| 22 | Core Memory Pin | accessory | any | str 1; agi 1; vit 1; int 1; dex 1; luk 1 | - / 800 | `drop.legacy_mainframe` 2% |
| 35 | Ticket Punch Daggers | weapon (dagger, ATK 72) | sales_marketing | aspd 8%; agi 2 | 9000 / 2700 | catalogue |
| 35 | Track Gauge Blade | weapon (sword_1h, ATK 84; 104 until T-1069) | warden | str 2 | 9000 / 2700 | catalogue |
| 35 | Boom Gate Greatsword | weapon (sword_2h, ATK 78) | project_accountant | def 3; int 3 | 9500 / 2850 | catalogue |
| 35 | Station Bell Mace | weapon (mace, ATK 80; 90 until T-1069) | accounts_payable, warden | str 2 | 9500 / 2850 | catalogue |
| 35 | Signal Lamp Staff | weapon (staff, ATK 28) | spellbinder, business_analyst, human_resources, company_nurse | matk 26 + refine * 3; heal_power 8 + refine; int 4 | 9000 / 2700 | catalogue |
| 35 | Overhead Wire Lance | weapon (spear, ATK 72) | network_engineer, project_manager | matk 12 + refine * 2; agi 2; dex 2 | 9000 / 2700 | catalogue |
| 35 | Fare Scanner Bow | weapon (bow, ATK 78; 90 until T-1069) | procurement, quality_assurance | dex 3 | 9500 / 2850 | catalogue |
| 35 | Strap Handle Knuckles | weapon (knuckle, ATK 40) | billing_collection | matk 18 + refine * 3; int 4 | 9000 / 2700 | catalogue |
| 35 | Conductor Cap | head_top | any | def 3; mdef 2 | 3000 / 900 | catalogue |
| 35 | Hi-Vis Rail Vest | body | any | def 8 + refine * 2 | 4500 / 1350 | catalogue |
| 35 | Platform Boots | footgear | any | def 1; flee 4 | 3000 / 900 | catalogue |
| 35 | Barrier Gate Shield | shield | any | def 4 + refine; mdef 4 | 5000 / 1500 | catalogue |
| 35 | Night Line Overcoat | body | any | def 9 + refine * 2; mdef 3 | - / 2400 | requisition (10 door_seal_rubber, 6 pantograph_shoe, 5 burnt_capacitor) |
| 35 | Commuter Poncho | garment | any | def 3; mdef 2; flee 3 | - / 1600 | requisition (12 punched_ticket, 8 rail_grease) |
| 35 | Signal Lens Visor | head_mid | any | hit 6 | - / 1500 | requisition (6 signal_lens, 10 punched_ticket) |
| 35 | Stored-Value Card | accessory | any | max_hp 150; max_sp 25 | - / 1800 | requisition (20 punched_ticket, 4 signal_lens, 5 thermal_paste) |
| 35 | Cooling Fan Mask | head_low | any | mdef 4; def 2 | - / 1200 | `drop.legacy_mainframe` 3% |

**The stat curve per tier** (weapon ATK of the level-10 weapon of the type, then the tiers; the casters' weapons are rated by MATK):

| Type | Level 10 | Tier 22-35 | Tier 35-50 |
|------|---------|-----------|-----------|
| sword_1h (the tank) | 38 | 50 | 84 (104 until T-1069) |
| mace | 36 | 48 | 80 (90 until T-1069) |
| dagger | 30 | 44 | 72 |
| bow | 30 | 42 | 78 (90 until T-1069) |
| spear | 30 | 42 | 72 |
| sword_2h | 30 | 44 | 78 |
| knuckle: ATK (MATK) | 18 (8 + 3/refine) | 25 (12 + 3/refine) | 40 (18 + 3/refine) |
| staff: ATK (MATK) | 15 (10 + 3/refine) | 18 (16 + 3/refine) | 28 (26 + 3/refine) |
| body DEF | 4 + 2/refine (Aircon Jacket) | 6 / 7 + 2/refine, MDEF 2 | 8 / 9 + 2/refine, MDEF 3 |
| head_top DEF / MDEF | 1 / 1 | 2 / 1 | 3 / 2 |
| shield DEF / MDEF | 2 + refine / 3 | 3 + refine / 3 | 4 + refine / 4 |

The first tier is a modest step (about a third more weapon ATK, a few points of DEF a slot): the rooftop was tuned (section 15) with the level-10 gear and
stays a fair map for it. The second tier doubles the weapons over the level-10 ones and keeps the armour step small, because what the 35-50 monsters bring
(below) is HP and DEF far more than ATK: the fights get long, not deadly.

**Measured** (`tests/Game.Tests/Golden/GearTierBalanceTests.cs`, the seeded duel of sections 7 and 15, 2,000 fights, seed 1, the five archetypes of section 15
with their real kits). The tier's gear: its weapon of the job's type +3, its requisition body +3, hat, garment, head_mid, shoes and accessory, the Rush-Hour
Mask for head_low (the tier's masks are rare), the tier's shield for the tank and the job's level-10 accessory for the others. **Level 28** fights the
rooftop's monsters of 25 to 28 with the Water Tank's Soaked put in as in section 15. **Level 42** has no map yet, so it fights **stand-ins**: the rooftop's own
monsters moved up 14 levels along the rooftop ladder's own curve, read from the content (HP and ATK times the ladder's growth per level, a least-squares fit of
their logarithm against the level over its nine monsters, about 4.4% and 2.1% a level; DEF and MDEF plus the ladder's average step per level; skills,
element, speed and mechanic kept). The dish, the compressor and the tank arrive at 39, 41 and 42 (the tank at 1,585 HP, ATK 40, DEF 35).

| Level, gear | Monster | Tank: win, HP left, blows | Melee | Ranged | Caster | Healer |
|---|---|---|---|---|---|---|
| 28, tier 22-35 | Loose Satellite Dish (25) | 100%, 59%, 8.2 s | 99.3% | 100% | 100% | 0% |
| 28, tier 22-35 | Runaway Compressor (27) | 99.95%, 53%, 14.1 s | 99.3% | 100% | 0% | 0% |
| 28, tier 22-35 | Water Tank Overflow (28) | 99.95%, 52%, 19.5 s | 100% | 100% | 0% | 0% |
| 28, level-10 kit (section 15) | the same three | 95.9%, 88.0%, 84.9% | 69.4%, 55.9%, 47.5% | 98.6%, 96.6%, 76.8% | 100%, 0%, 0% | 0% |
| 42, tier 35-50 | stand-in dish (39) | 100%, 64%, 10.7 s | 99.95% | 100% | 100% | 0% |
| 42, tier 35-50 | stand-in compressor (41) | 100%, 59%, 17.8 s | 99.95% | 100% | 0% | 0% |
| 42, tier 35-50 | stand-in tank (42) | 100%, 59%, 23.8 s | 100% | 100% | 0% | 0% |
| 42, tier 22-35 | the same three | 99.4%, 96.5%, 99.1% (HP left 37%, 27%, 22%) | 89.1%, 87.7%, 95.9% | 99.5%, 95.6%, 83.8% | 100%, 0%, 0% | 0% |
| 42, level-10 kit | the same three | 63.5%, 25.8%, 1.7% | 25.2%, 6.4%, 3.4% | 19.1%, 0.7%, 0% | 6.5%, 0%, 0% | 0% |

(T-1083 re-measured this table with the duel's range model, section 17. Only the ranged and caster cells of the level-10 kit and the 22-35 tier at 42 moved;
before: ranged 67.5%, 29.3%, 0.3% and caster 98.4% at 28 in the level-10 kit; ranged 92.5%, 49.6%, 10.3% at 42 in the 22-35 tier; ranged 0.9%, 0%, 0% and
caster 1.2% at 42 in the level-10 kit. The tier rows were 100% / 0% already.)

What is asserted: in the tier's gear the tank (60%+) and the melee job (40%+) win every fight of their window, the blows of the tank, melee and ranged take
25 s at most (the bow against the stand-in tank: 24.05 s), the ranged job and the caster each have a fight of 40% or better, the healer wins none alone (the
archetype bands of section 15); a won fight still costs the tank a third of its HP (it keeps 52% to 64%); each tier is at least as good as the gear below it
for every archetype; at 42 the level-10 kit misses the tank band twice. **What this says**: the gear makes the duel comfortable for the tank, melee and
ranged jobs (above the 85% the section 7 ladder aims an on-level tank at, which section 15's archetype table already passed with the level-10 kit against the
softer monsters). The caster still runs dry against the plated monsters and the healer is still a party job, as in sections 7, 8 and 15: opening at range
(section 17) buys the caster one or two casts, and natural regeneration is paused through a fight of steady blows, as on the server. When #1069 adds the station's real monsters, they are tuned against the 35-50 tier (the stand-ins are only the rooftop's
curve continued), and these numbers are the starting point.

**No arbitrage** (`GearTierTests.Nothing_bought_or_turned_in_sells_for_more_than_it_cost`): a catalogue piece sells back for 30% of its price as all gear; a
requisition pays one piece and no pesos or EXP, and the piece sells for less than half of what its materials sell for (the Cold Aisle Parka sells for 900, its
materials for 5,170); a requisition or rare piece sells for less than the catalogue's piece of its slot costs; rare pieces have no buy price.

**The golden snapshots** (section 2) changed where the snapshot's characters take the best weapon the data offers (`BalanceSimulator.PickWeapon`): the
level 50 and 99 rows of `derived_stats.json` and `damage.json` now hold the 35-50 weapon of each job, and the rows of `monster_ttk.json` for the 17 monsters
whose expected player level is 22 or more hold the 22-35 or 35-50 weapon. No other row moved. Sections 5 to 15 and their tests are as they were (the
rooftop's drop test now lets its two elites drop the three rare pieces). No change to `formulas.yaml`, `balance.yaml`, jobs, skills or monsters.

**The retune (T-1069, the owner's call).** Measured against the station's real monsters, the 35-50 tier as T-1071 made it won almost every on-level fight
(the tank 99 to 100%), so the station's monsters were tuned to the tier with less of a margin: **in the tier's gear the tank wins about 80 to 90% of on-level
fights** and a won fight costs it 60% or more of its HP (section 18). To get there without monsters that hit like bosses, three weapons of the tier were
trimmed, nothing else: the Track Gauge Blade 104 -> 84 ATK (the tank's sword), the Station Bell Mace 90 -> 80 and the Fare Scanner Bow 90 -> 78; each is still
above the 22-35 tier's weapon of its type. `formulas.yaml` is unchanged. `GearTierBalanceTests` now measures level 42 against the station's own monsters of 39
to 42 (the Closing Train Door, the Overstuffed Backpack, the Platform Rat) instead of the stand-ins, which stay as the curve the station was started from:

| 42, tier 35-50 | Monster | Tank: win, HP left | Melee | Ranged | Caster | Healer |
|---|---|---|---|---|---|---|
| | Closing Train Door (39) | 98.3%, 24% | 91.6% | 98.4% | 0% | 0% |
| | Overstuffed Backpack (41) | 90.4%, 15% | 67.4% | 88.4% | 0% | 0% |
| | Platform Rat (42) | 86.9%, 34% | 67.9% | 100% | 100% | 0% |
| level-10 kit | the same three | 0%, 0%, 2.5% | 0%, 0%, 0.1% | 0%, 0%, 1.3% | 0%, 0%, 0.05% | 0% |
| tier 22-35 | the same three | 7.1%, 0.1%, 34.1% | 13.5%, 0.7%, 9.3% | 0.3%, 0%, 67.9% | 0%, 0%, 9.3% | 0% |

The level-10 kit and the 22-35 tier lose the station, so the tier is still what makes it fair. The golden snapshots' level-50 and level-99 rows hold the
trimmed weapons (`damage.json`; `derived_stats.json` did not move) and `monster_ttk.json` has rows for the station's eleven monsters.

## 17. The duel model: range and regeneration (T-1083, the game's branch)

Until T-1083 the seeded duel (`Duel.Run`, sections 5, 7, 15, 16) stood both fighters side by side from the first second, so a bow or a caster was measured as
a melee character with a weaker swing (#1065, #1071, D-1067 F3). The duel now has one number of geometry and runs natural regeneration as the server does.
Code: `src/Game.Content/Simulation/Duel.cs`, `DuelWorld.cs`; the regeneration step is the server's own, moved to `Game.Shared.Stats.Regeneration` so the
combat tick and the duel share one copy. Tests: `tests/Game.Tests/Golden/DuelModelTests.cs`.

**Range.** The duel keeps the cells between the two bodies, edge to edge (the server's reach, so a monster's `hit_radius` is in it).

- The fight **opens at the player's longest attack range**: the weapon's `attack_range` (unarmed: `combat.player_attack_range`) or the range of an attack
  skill in its rotation that a full SP pool pays for (`target.range` plus `skill_range`). A melee character with no ranged skill opens at 1, as before.
- The monster **walks in** one cell every 1 / `move_speed` seconds (its sheet's value when the step starts, so a slow counts; a `prevents_move` status holds
  it) until it stands within its `attack_range`. Its attack cadence starts when it arrives (as the AI: nothing banked from the walk); its skills need their
  own range, as on the server.
- **The player does not walk away** (no kiting). While the monster comes it casts what reaches and auto-attacks once its weapon does; with nothing in reach
  it waits. It walks in itself only when the monster does not come (a monster that stopped at a longer range than the player's, or one that is held).
- A player skill with a `teleport` of mode `behind_target` (Cold Call) closes the gap to melee. Knockback and pull still move nobody; the formula variable
  `distance` and a status's range read the gap.
- At one moment, in order: status ticks, the player's cast that ends, a step, the player's swing, a monster cast that ends, the monster's action. Tick
  rounding, the AI's think and repath delays and an aggressive monster that engages first are not modelled: the player always pulls.
- The expected-value columns (`ExpectedSwings`, `ExpectedSeconds`, `ExpectedHpLeftFraction`) stay the melee auto-attack model; only the simulation has range.

**Regeneration.** Both fighters regenerate HP (`hp_regen`) and the player SP (`sp_regen`, `formulas.yaml`, unchanged), paused for
`regen.out_of_combat_delay_ms` (5 s) after every resolved hit dealt or taken, a miss too; a status tick pauses only its bearer. That is the server's rule
(`CombatSystem.Land`), and in a fight of steady blows the pause never ends: **in the duel, as in the game, a fight is paid from the SP it starts with.**
`DuelOptions.RegenDelayMs` overrides the delay for a test of the regeneration itself. What a delay of 0 would change (regeneration through the fight, not a
rule of the game): the caster against the rooftop's compressor and water tank at 28 still wins 0% (it gets back 16 and 28 SP over the fight at 1.13 SP a
second) and the healer still 0% everywhere. SP is not what those two archetypes lack.

**What the model shows** (the full tables are in sections 15 and 16):

- **Ranged** gains most: the Procurement bow opens at 7 (Canvass & Bid), shoots two to six times before contact (six against the Water Tank, which walks four
  cells at 1.5 a second) and now wins 77 to 99% of the rooftop's fights, the plated ones included (the Water Tank 0.3% -> 76.8%).
- **Caster**: the Spellbinder opens at 7 (Hotfix) but Hotfix 5 takes up to 1.3 s to cast, so it lands one or two casts before contact. It wins what its fire
  suits (the dish, the queue: now 100%) and still loses to water and shadow (compressor, water tank, the bot: 0 to 0.3%), dying with SP left.
- **Healer**: unchanged, 0% alone everywhere. The Company Nurse opens in melee (the thermometer; its rotation's skills are heals); its blows alone would take
  22 to 133 s and it dies first, with SP left. A party job, as in sections 7, 8 and 15.
- **Tank and melee**: unchanged in every pinned number (sections 5 to 16). Sales and Marketing opens at 5 with Cold Call, which closes the gap at once.

**Golden changes**, every one from the range model (no content, formula or balance change; SP regeneration moved nothing):

| Test | Number | Before | After | Why |
|---|---|---|---|---|
| `RooftopBalanceTests` archetypes | ranged at 22, crow | 0.6715 | 0.857 | two shots before the crow (speed 4) walks six cells |
| | ranged at 28, dish | 0.675 | 0.986 | opens at 7: two shots while the dish walks to its range of 4 |
| | ranged at 28, compressor | 0.2925 | 0.966 | three to four shots while it walks six cells at 3 a second |
| | ranged at 28, water tank | 0.0025 | 0.768 | six shots while it walks six cells at 1.5 a second |
| | ranged at 35, bot | 0.3955 | 0.9845 | three to four shots before contact |
| | ranged at 35, queue | 0.7235 | 0.9875 | the same |
| | caster at 28, dish | 0.9835 | 1 | one Hotfix before the dish is in its range |
| | caster at 35, bot | 0 | 0.003 | one cast before contact; fire still does little to it |
| | caster at 35, queue | 0.454 | 1 | one cast before contact decides a close race |
| `GearTierBalanceTests` | ranged at 42, tier 22-35, stand-in tank | 0.103 | 0.838 | six shots while the tank walks in |

Not modelled and left for later: kiting (stepping back while the monster comes; a flag on `DuelOptions` is where it would go), knockback and pull, a slow that
starts in the middle of a step, and the monster engaging first.

## 18. Sinag Central Station and Train Depot (T-1069, the game's branch)

The hunting map for levels 35 to 50 (`map.central_station`, "Sinag Central Station" in the game: the full name is longer than a map name's 24), entered by a
door at the skywalk's far (east) end: nine monsters and two rare elites, all things and pests (ADR-005), every skill out of existing primitives. Tuned through the
seeded duel (2,000 fights, seed 1) and pinned by `tests/Game.Tests/Golden/StationBalanceTests.cs`. **Five on-level characters**, one per archetype as in section
15, each in the **35-50 tier's gear** (section 16: the tier's weapon of the job's type +3, the Night Line Overcoat +3, the Conductor Cap, Commuter Poncho, Signal
Lens Visor, Platform Boots, Rush-Hour Mask and Stored-Value Card, the Barrier Gate Shield for the tank and the job's level-10 accessory for the others); the
caster is the Spellbinder (Ember Bolt, Infinite Loop, Mana Font), the tank the Warden.

**The stand-in.** One mechanic is a number: once a hit has thrown the Signal Light to red, every player within three cells holds Red Signal (`damage_dealt` -20),
so a duel's player within that range fights with it (the bow, from four, does not). The blinks, knockbacks, pulls, chains, the pinch the next hit breaks, the
live rails, the SP the pass drains, the Lost Property threat and a second player are run by `StationMapTests` on the server.

| Monster | Lv | HP / ATK / DEF | EXP | Tank: win, HP left, seconds of blows | Melee: win, HP left | Mechanic, and the answer |
|---|---|---|---|---|---|---|
| Demagnetized Pass | 36 | 650 / 66 / 12 (AGI 44) | 13,600 | 89.2%, 36%, 16.1 s | 72.9%, 29% | Tap Through blinks behind the target; Low Balance drains a third of max SP and half its regeneration |
| Ticket Vending Machine | 37 | 1,250 / 96 / 22 | 18,400 | 81.4%, 15%, 19.0 s | 54.4%, 18% | `immovable`, ranged (4); Coin Spray chains to two more within 3 cells: spread out, close in |
| Closing Train Door | 39 | 1,400 / 81 / 26 | 20,200 | 84.0%, 17%, 23.1 s | 58.3%, 15% | Door Slam knocks a line back 2 cells; Pinch, a short stun the next hit breaks: a party member's hit frees you |
| Overstuffed Backpack | 41 | 1,360 / 91 / 36 | 23,100 | 85.6%, 13%, 23.8 s | 42.2%, 12% | Passive tank; Shove knocks back; Lost Property pulls all within 4 and marks them (+150 threat) |
| Platform Rat | 42 | 700 / 92 / 14 (AGI 34) | 18,050 | 86.9%, 34%, 13.1 s | 67.9%, 23% | Packs of 3-4, attack on sight; Gnaw bleeds (3 stacks): Gamot Bless, area skills |
| Rogue Maintenance Cart | 44 | 1,400 / 86 / 24 | 25,050 | 84.3%, 17%, 23.0 s | 65.4%, 17% | Runaway charges through behind its target and knocks it on; Winch pulls from 5 cells |
| Third-Rail Spark | 46 | 1,150 / 86 / 14 (MDEF 30) | 24,550 | 87.2%, 23%, 18.2 s | 63.8%, 20% | Wind; Arc Jump chains (magic); Scorch burns (3 stacks): Gamot Bless, fight it with physical blows |
| Signal Light | 47 | 1,200 / 108 / 32 | 27,850 | 89.3%, 16%, 24.4 s | 49.1%, 13% | Passive; Proceed: monsters within 3 get Green Signal (+20% aspd, +25% move); hit it and it turns to Stop: Red Signal on players within 3 (damage -20%) until it is Proceed again |
| Track Switch | 49 | 1,600 / 102 / 22 | 29,000 | 89.5%, 19%, 23.7 s | 60.2%, 15% | Points Change pulls its target in and blinks to its far side (the two trade places); Live Rails: a zone that burns and stings a second |
| Derailed Coach Car (elite) | 48 | 5,400 / 88 / 30 | 72,000 | alone 0% | alone 0% | `immovable`, a 3 x 3 body (about 5 cells long in the look); Buffer Recharge: a shield of 10% HP every 2.5 s that a hit breaks; Rerail cheats death once (back with 20% HP); Coupling Slam around it |
| The Last Trip (elite) | 50 | 6,400 / 74 / 28 | 100,000 | alone 0% | alone 0% | Attacks on sight; Last Call charges through and knocks back 3; Fare Evader stacks +8% damage taken on whoever it fights (5 stacks); a taunt holds it one time in two |

**The targets (the owner's retune):** in the tier's gear the tank wins **80 to 90%** of on-level fights and keeps less than 40% of its HP; the melee job wins 40
to 80% and always fewer than the tank; the tank's blows take 10 to 25 seconds (the rats, a pack of three or four, are the short ones). All nine are inside them.
Every skill a player should react to winds up for 800 ms or more. Job EXP is about 0.65 of base EXP, rounded to 5.

**The archetypes at 36, 43 and 50** (win rates in the tier's gear; the healer is 0 everywhere, a party job as on every map):

| Level | Monster | Tank | Melee | Ranged | Caster |
|---|---|---|---|---|---|
| 36 | Demagnetized Pass (36) | 89.2% | 72.9% | 100% | 100% |
| 43 | Overstuffed Backpack (41) | 97.2% | 78.1% | 90.0% | 0% |
| 43 | Platform Rat (42) | 91.1% | 75.2% | 100% | 100% |
| 50 | Signal Light (47) | 98.7% | 85.5% | 99.9% | 42.7% |
| 50 | Track Switch (49) | 95.8% | 74.5% | 96.9% | 0% |

The caster's fire does little to the plated monsters (as on the rooftop) and has the pass, the rats and, at 50, the Signal Light; the bow has every window.

**The elites** need a party: no on-level character of any archetype wins one alone. The party stand-in (the tank against a copy with its share of the HP, taking
every hit): the Derailed Coach Car is a fight for three (83.7% against a third of its HP, 0% against a half), The Last Trip for four (85.4% against a quarter,
15.0% against a third). Respawn 10 and 15 minutes.

**EXP.** By the T-404 arithmetic (seconds per kill = (8 + p (fight + rest) + (1 - p) 30) / p), the tank in the tier's gear earns 3,756 EXP a minute from the
Demagnetized Pass at 36 (the rooftop's last step, the Blue Screen Bot at 34, paid an L34 tank 3,399) rising every step to 5,927 from the Track Switch at 49; a level takes
18.1 minutes at 36 and 22.4 at 49, each step a little longer than the one before. **EXP an hour:** at 40, 261,700 (Closing Train Doors; 19.6 minutes a level),
at 47, 344,600 (Third-Rail Sparks; 21.1 minutes a level). **A finding, not changed here:** a level-36 tank in the tier's gear earns more on the rooftop
(6,766 EXP a minute from Blue Screen Bots, 8,519 from Ticket Queues) than on the station, since nothing lowers EXP for a monster below the character's level
and the tier's gear makes those fights short. A level-gap EXP rule is a balance change (`formulas.yaml`, restricted); suggested as a task.

**Drops.** Every monster has its own table, first entry one of the five station materials (T-1071's items, which drop now: Punched Ticket on the concourse,
Door Seal Rubber on the platforms, Rail Grease from the rats, carts and switches, Pantograph Shoe from the sparks and the coach, Signal Lens from the lights
and The Last Trip; each worth more the further in), plus `drop.tier5_supplies`: tier 4's consumables and Temper Shard each a little more often (Healing Draught
18%, Focus Tonic 10%, Swift Elixir 4%, Temper Shard 12%). No equipment drops here; the Cooling Fan Mask stays the Legacy Mainframe's (its model is the server
room's and its text names the mainframe).
