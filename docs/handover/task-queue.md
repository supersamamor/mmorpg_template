# Task queue: extend/job-based-mmorpg

Goal: turn the template, on this branch only (the branch is the game's fork; nothing here is merged into `main`), into a comedic Philippine corporate / BPO parody MMORPG
(13 office jobs, daily "DTR" loop, guard NPCs, calendar events, duo bonds). Request of 2026-12-06, pasted brief "Project Context & Goal".

Standing constraints for every task (CLAUDE.md): content is YAML validated at load, never Godot `.tres` resources and never in C#; the server is authoritative; ids are
namespaced and existing ids are kept (FORKING.md §3); new behaviour is a generic primitive plus data; every new term goes into VOCABULARY.md; each task adds its own row to
`docs/TASKS.md` (status `Review`, never `Done`) and its prompt to `tasks/prompts/T-<n>.md`; commit `T-<n>: <description>`, no Claude attribution. Restricted areas
(`Net/**`, `Persistence/**`, `Admin/**`, `content/formulas.yaml`) only where a task's assessment names a narrow scope. Original names only: no real brands
("Biogesic" becomes an invented name), no real agencies as villains ("BIR" becomes an invented bureau).

The go was given with the request ("when done, go with your recommendation and implement"): it covers every `assessed` task below, with the recommended answers.

| # | Type | Task | Status | Depends on | Commit / Design |
|---|---|---|---|---|---|
| 1001 | implement | Combat stats and damage options | done | - | 58cdc5f |
| 1002 | implement | Shields, immunity, damage redirect, cheat death | done | 1001 | 1eedf7e |
| 1003 | implement | Status rules: break on damage, interrupt, limited dispel, consume stacks, leech | done | 1001 | cc4cb28 |
| 1004 | implement | Threat and taunt | done | - | 07c865b |
| 1005 | implement | Forced movement: pull and relative blink | done | - | cf6b834 |
| 1006 | implement | Triggers (procs) and cooldown / cost / cast modifiers | done | 1001, 1003 | 2008db1 |
| 1007 | implement | Auras | done | 1006 | baabca1 |
| 1008 | implement | Ground zones, chain and random effects | done | 1003 | 293e131 |
| 1009 | implement | Skill currency cost, shop price and item-effect stats | done | 1001 | 1d7ccbd |
| 1010 | implement | Re-theme the base content and record the direction (ADR-005) | done | - | d5b163a |
| 1011 | implement | Jobs: Customer Service, Company Nurse, Project Accountant, Project Manager | done | 1001-1010 | 39f75da |
| 1012 | implement | Jobs: Sales and Marketing, QA, Accounts Payable, Procurement | done | 1011, 1030 | ff771f9 |
| 1013 | implement | Jobs: Software Developer, Billing and Collection, HR, Business Analyst, Network Engineer | done | 1012 | 0c04f88 |
| 1014 | implement | Server calendar and schedules | done | - | 453ceb7 |
| 1015 | implement | Scheduled bonuses and events (night differential, payday surge) | done | 1014 | 9058472 |
| 1016 | implement | Daily checklist ("DTR") with a points track, chests and catch-up vouchers | done | 1014 | 57279db |
| 1017 | implement | Guard NPC primitives and the four guards | done | 1010, 1014 | 976e09e |
| 1018 | implement | Boss roster (10 bosses as content) | done | 1013 | 5cc25df |
| 1019 | implement | Duo bond: profile card, bond, affinity, break bond, duo skills | done | 1014 | 30294da |
| 1020 | implement | Party dungeon instances (5 players) | done | 1018 | 3edfedd |
| 1021 | implement | Dungeon queue with the under-queued role bonus ("Hazard Pay") | done | 1020 | ddba854 |
| 1022 | implement | Player refine skill with the crafter's name on the item | done | 1012 | 93d8863 |
| 1023 | implement | Overtime risk mode | done | 1015 | 04b76c1 |
| 1024 | implement | Vending stalls | done | 1012 | 28ed8f3 |
| 1025 | implement | Channels for hub maps | done | - | f5dd7f5 |
| 1026 | implement | Guild war ("Hostile Takeover") | done | 1020 | 6e0e073 |
| 1027 | implement | Romance mode, ceremonies, 18+ gate, contact filter | dropped | 1019 | - |
| 1028 | implement | Compatibility renderer and Windows as a shipping platform | dropped | - | - |
| 1029 | implement | `.tres` resource classes (`JobProfileResource`, `SkillResource`, `DtrQuestSystem`, `SecurityGuardNpc`) | dropped | - | - |
| 1030 | implement | Modifiers apply to a monster's listed stats (DEF shred, slows) | done | - | cc6ae1f |
| 1031 | implement | Job choice in the skill panel for more than four jobs | done | 1013 | 5c0d0a7 |
| 1032 | implement | Office-floor hub map with a desk NPC per team; job quests move to them | done | 1014 | 1acc4fc |
| 1033 | implement | Skywalk hunting map with commute monsters for levels 12 to 22 | done | 1032 | 0d6ae69 |
| 1034 | implement | Re-dress the two existing maps as a plaza and a parking basement (look only) | done | - | 376dd67 |
| 1035 | design | Concept sheets for the first Meshy model batch | approved | - | .task-queue/designs/1035/index.html (round 2; round 1 kept as round1.html) |
| 1037 | implement | Art direction record: chibi hand-painted style replaces the flat toon look | done | 1035 | e705075 |
| 1038 | design | Chibi concept sheets for the other jobs | approved | 1035 | .task-queue/designs/1038/index.html + jobs-1.html + jobs-2.html (round 2; round 1 kept as round1.html) |
| 1036 | implement | Meshy AI pipeline for 3D models into a game theme pack | needs-answer | 1035, runs last after 1017-1024 | - |
| 1039 | implement | Sound effects for the game theme, with an AI sound generator pipeline | needs-answer | 1036 (same theme pack), runs at the end | - |
| 1040 | design | Equipment look sheets (weapons, head, body, accessories) in the chibi style | approved | 1038 | .task-queue/designs/1040/index.html + weapons.html + worn.html + accessories.html (round 1) |
| 1041 | implement | Four new equipment items for the empty slots (glasses, mask, blanket, slippers) | done | 1040 | 72b1916 |
| 1042 | design | Chibi concept sheets for the bosses and the remaining monsters | approved | 1035 | .task-queue/designs/1042/index.html + size.html + bosses.html + bosses-things.html + monsters.html (round 2; round 1 kept) |
| 1043 | implement | Big bosses in play: size ladder, boss-room camera, larger boss rooms, hit radius | done | 1042, 1020 | f0d3bce |
| 1044 | implement | Fix the package advisory that breaks a plain build (Microsoft.Bcl.Cryptography) | done | - | 71fdaf3 |
| 1045 | design | UI proposal: HUD and panels (skills, shop, bag) in the chibi corporate style | approved | 1035 | .task-queue/designs/1045/index.html |
| 1046 | implement | Build the approved HUD and panel design | done | 1045 approved | d7fdad4 |
| 1047 | design | 2D icon style sheet: items, equipment, skills, statuses, jobs, avatars | approved (round 1) | 1045 | .task-queue/designs/1047/index.html |
| 1048 | implement | Produce the full 2D icon set in the approved style | assessed | 1047 approved, 1046 | - |
| 1049 | implement | Background music: a track list by map and the tracks for the game theme | assessed | game theme pack (1046); source decided by the owner | - |
| 1050 | implement | Staff tools for vending stalls and channels (admin API and panel) | assessed | 1024, 1025 | - |
| 1051 | implement | ADR-008: what the game sells and what it never sells | assessed | - | - |
| 1052 | design | Premium shop, season pass and subscription screens | assessed | 1051, 1046 | - |
| 1053 | implement | Premium currency and purchase ledger (server) | assessed | 1051 | - |
| 1054 | implement | Store billing: Google Play and Apple purchases checked by the server | needs-answer | 1053; store accounts | - |
| 1055 | implement | Cosmetic shop: outfits and looks bought with premium currency | assessed | 1052 approved, 1053 | - |
| 1056 | implement | Season pass ("Performance Review") on the track system | assessed | 1052 approved, 1053 | - |
| 1057 | implement | Subscription ("HMO Plan"): convenience perks while active | assessed | 1052 approved, 1054 | - |
| 1058 | implement | Convenience purchases: storage pages, character slots, name and appearance change | assessed | 1053 | - |
| 1059 | implement | Rewarded ads: an optional, capped bonus | needs-answer | 1051; ad network account | - |
| 1060 | implement | Compliance for a paid game: store forms, privacy text, refunds, purchase data | assessed | 1051, 1053, 1054 | - |

## 1001. Combat stats and damage options
**Type:** implement
**Request:** Brief §2: "guaranteed crit", "armor-piercing", "execute below 20% HP", "distance-based crit damage", "bonus range", "+12% party damage" on debuffed enemies, "+20% damage taken", "true damage", "+25% healing on targets below 40% HP", "scaling with cart weight".
**Assessment:**
- Understanding: the damage effect has only `magic`, `multiplier`, `element`, `hits` (`src/Game.Shared/Definitions/Effects.cs`); the classes need more knobs, all generic.
- Approach: (a) new derived stats, modifiable like any other: `crit_damage`, `damage_dealt`, `damage_taken`, `heal_power`, `heal_taken`, `skill_range` (percent/flat semantics defined in VOCABULARY; defaults that change no existing number); (b) `damage` options: `ignore_def` (expression 0..1), `always_crit`, `true_damage` (skips DEF and element); (c) formula variables `hp_percent`, `t_hp_percent`, `distance` (caster to target, cells), `carried_weight`, so an "execute" is `multiplier: "1 + (t_hp_percent < 20) * 2"`-style data. `CombatResolver`/`AttackContext` take the new inputs; no edit to `content/formulas.yaml` (pierce scales `t_def` inside the context).
- Impact: `Game.Shared` (Definitions, Vocabulary, Combat, Effects, Formulas whitelist, Stats), `Game.Content` validation, schemas regenerated, `CombatSystem.Effects.cs`; client bundle unaffected unless stats are shown.
- Risks: golden tests must not move (defaults neutral). Out of scope: shields (1002).
- Tests: each option and variable in the runner; goldens unchanged; validation errors for bad ranges.
- Done when: the options, stats and variables exist, are documented in VOCABULARY, validated at load, covered by tests; build, tests and `validate` green; goldens unchanged.
- Size: L.
**Open questions:** none
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit 58cdc5f. Six bonus stats (crit_damage, damage_dealt, damage_taken, heal_power, heal_taken, skill_range), damage options ignore_def / always_crit / true_damage, formula variables hp_percent, t_hp_percent, distance, carried_weight; tests DamageOptionTests, CombatStatTests, BonusStatTests plus validation cases; golden derived_stats.json gained only the new stats rows (existing values unchanged). Orchestrator run: build 0 warnings, 3857 passed / 138 skipped / 0 failed, validate OK, export-client --check OK. One earlier orchestrator run had 6 file-based failures while another test host was running; they pass alone and in the clean rerun.

## 1002. Shields, immunity, damage redirect, cheat death
**Type:** implement
**Request:** Brief §2: "damage shield", "party damage-absorption shield", "3s total invulnerability shield on one ally", "redirect ally damage to self", "cheat-death failover to 15% HP on a 180s cooldown", "burns melee attackers".
**Assessment:**
- Understanding: nothing sits between a resolved hit and HP today. A generic intake stage is needed.
- Approach: status fields, all data: `absorb` (expression: a pool that soaks damage, ends when empty), `immune` (takes no damage), `redirect_to_applier` (fraction of the bearer's damage goes to the status's applier if alive and in range), `on_lethal` (effects run instead of dying, with `cooldown_ms`, e.g. heal to 15%), `on_struck` (effects run on a melee attacker). Applied in the one place damage lands (`CombatSystem`/`IEffectWorld`), for auto-attacks, skills and ticks alike. View `statuses` already carries what the client needs.
- Impact: `StatusDef`, `StatusSet`, effect world, combat events (`DamageAbsorbed`, `DamageRedirected` in VOCABULARY), EXP share must credit absorbed damage sensibly (decide and document).
- Risks: ordering (immune > redirect > absorb > lethal); redirect loops (a redirected hit is never redirected again). Kill credit.
- Tests: each field, ordering, loops, expiry, cooldown of `on_lethal`, death still ends statuses.
- Done when: the five fields work for players and monsters, are validated, documented and tested.
- Size: L. Code review recommended (core combat path).
**Open questions:** none
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit 1eedf7e. One intake stage (EffectRunner.TakeDamage) for attacks, skills and ticks; status fields absorb, immune, redirect + redirect_range, on_lethal + lethal_cooldown_ms, on_struck + struck_range; hit results immune / absorbed / redirected; events DamageAbsorbed, DamageRedirected, DeathPrevented; end reason depleted. Tests: DamageIntakeTests (31), StatusCooldownTests (6), validation cases. Orchestrator run: build clean, 3941 passed / 138 skipped / 0 failed, validate OK, bundle unchanged. Ran as a subagent (no code review). Follow-ups suggested: client display of the new hit results; autopilot retaliation ignores 0-damage hits; statuses and the lethal cooldown are not saved across relog (needs Persistence); a duel test with intake content.

## 1003. Status rules: break on damage, interrupt, limited dispel, consume stacks, leech
**Type:** implement
**Request:** Brief §2: "AoE sleep/mesmerize", "interrupt + 5s silence", "strip 1 buff", "detonates DoT stacks + execute bonus", "channeled HP/MP drain tether", "10s continuous healing beam", "self-cleanse".
**Assessment:**
- Approach: `StatusDef.breaks_on_damage` (sleep); effect `interrupt` (ends a running cast with result `interrupted`, raises `SkillInterrupted`); `remove_status` gains `max_count` and `debuff` (true/false) filters; formula variable `t_stacks` / `stacks` scoped by an effect's `stacks_of: status.x`, so "detonate" is a `damage` scaled by stacks followed by `remove_status`; `damage` gains `leech_hp` / `leech_sp` (fraction of damage dealt restored to the caster, or the applier for a tick). A tether or beam is then a status with `on_tick` (data). Silence, root, slow and blind are already data (`prevents_skills`, `prevents_move`, `modify_stat`).
- Impact: `Effects.cs`, `StatusDef`, `EffectRunner`, `EffectSupport`, vocabulary, schemas.
- Risks: channel that breaks when the caster moves is not included (a tether here lasts its duration); say so.
- Tests: each addition; sleep breaks on any damage but not on its own apply; interrupt on a non-caster does nothing.
- Done when: all five exist, validated, documented, tested.
- Size: M.
**Open questions:** none
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit cc4cb28. breaks_on_damage (end reason broken), effect interrupt (players and monsters; events InterruptRequested, SkillInterrupted), remove_status debuff + max_count (newest first), stacks_of with stacks / t_stacks, leech_hp / leech_sp on damage. Tests: StatusRuleTests (31) plus validation cases. Orchestrator run: build clean, 4006 passed / 138 skipped / 0 failed, validate OK, bundle unchanged. Ran as a subagent. Follow-ups suggested: channels that break on move; monster cooldown after an interrupted cast (a boss recasts at once unless silenced); interrupt in stats --duel; client feedback for interrupted / broken; heal_taken scaling leech.

## 1004. Threat and taunt
**Type:** implement
**Request:** Brief §2: "Pure Aggro Tank", "AoE taunt".
**Assessment:**
- Understanding: `MonsterAiSystem` picks targets by sight and by who attacked; there is no way to force or weight a target.
- Approach: read `src/Game.Server/World/Monsters/MonsterAiSystem.cs` first. Add a `taunt` effect (the monster targets the caster for `duration_ms`; bosses may resist through a monster field `taunt_resist`), and a derived stat `threat` (percent weight on the damage a monster counts toward target choice, if the AI keeps damage shares; if it does not, add the minimal per-monster threat table). On players a taunt does nothing in v1 (documented).
- Impact: monster AI, `Effects.cs`, vocabulary (`AggroGained` reason `taunted`), auto-battle unaffected.
- Tests: taunt switches target and expires; leash still wins; resist; threat weight.
- Done when: a taunt holds a monster on the tank in tests and the AI section of ARCHITECTURE §6.6 says how.
- Size: M.
**Open questions:** none
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit 07c865b. Effect taunt { duration_ms } (works in an area; latest taunt wins; monster returns to its prior target after), ai.taunt_resist (server only), bonus stat threat (surplus rule: damage x threat / 100 into an 8-slot per-monster table; behaviour unchanged at 0), aggro reasons taunted / threat / taunt_ended, event TauntRequested. Tests: ThreatTauntTests (23) plus validation cases; golden derived_stats.json gained only threat rows; reference bundle re-exported (stats list). Orchestrator run: build clean, 4053 passed / 138 skipped / 0 failed, validate OK, bundle check OK. Ran as a subagent (interrupted once by a usage limit, resumed). Follow-ups suggested: next target from the threat table when the target dies (today the monster walks home); client feedback for taunts; threat from healing; chain-taunt limits for bosses.

## 1005. Forced movement: pull and relative blink
**Type:** implement
**Request:** Brief §2: "teleport behind target", "backward blink", "pulls enemy + stuns".
**Assessment:**
- Approach: `pull` effect (the inverse of `knockback`: toward the caster, stops adjacent, same corner rules); `teleport` gains a `mode`: `behind_target` (nearest walkable cell on the far side of the target, else adjacent, else refuse nothing and stay) and `away` with `cells` (straight back from the facing/target). Both are warps like today's (`Teleported`, `KnockedBack` with a direction field or a new `Pulled`).
- Impact: `Effects.cs`, runner, `CombatSystem.Effects.cs`, vocabulary, `EffectSupport` (pull never on self; blink only in a skill).
- Tests: walls, corners, occupied/unwalkable cells, safe zones, bosses (`MonsterDef` field `immovable` if none exists).
- Done when: both run from YAML with tests and docs.
- Size: M.
**Open questions:** none
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit cf6b834. Effect pull (re-aims each cell, stops adjacent), teleport mode behind_target (fixed fallback order round the target) and away + cells, MonsterDef.immovable (server only), event Pulled; a hostile knockback or pull no longer moves a player standing in a safe zone (closes a status-tick gap in knockback). Tests: ForcedMoveTests (40) plus validation cases. Orchestrator run: build clean, 4139 passed / 138 skipped / 0 failed, validate OK, bundle unchanged. Ran as a subagent. Notes: warps apply at the end of the tick, so blink-then-hit resolves the hit from the old cell; autopilot never auto-casts a skill containing a teleport. Follow-ups suggested: client presentation of pulls and blinks; stale origin for forced moves from a status; monster leash after a long pull.

## 1006. Triggers (procs) and cooldown / cost / cast modifiers
**Type:** implement
**Request:** Brief §2 passives: "crit reduces cooldowns, kill restores MP", "DoT ticks stack Spell Power", "consecutive casts boost Magic Attack up to 4 stacks, 5th cast triggers 1.5s self-stun", "interrupting skills or hitting weaknesses stacks party Crit Damage", "chance for party skills to cost 0 MP", "reduces party skill cooldowns and cast times by 25%", "15% of their damage echoes as true damage onto the boss", "clearing waves or breaking boss phases restores 8% party HP/MP".
**Assessment:**
- Understanding: passives today are only `passive_modifiers`. These need "when X happens, run effects".
- Approach: `triggers` on a passive skill and on a status: `{ on, chance, cooldown_ms, target: self|other|party, effects }` with `on` from a closed vocabulary fed by the event bus (rule 7): `hit`, `crit`, `kill`, `skill_used`, `status_tick`, `damaged`, `interrupted_other`, `element_weakness_hit`, `boss_phase` (raised by 1018's phases; the term is reserved here). Formula variable `event_amount` (the damage of the triggering event) makes "echo 15%" data. New effect `reduce_cooldown` (all or one skill, ms or percent). New derived stats `cooldown_mod`, `sp_cost_mod` next to the existing `cast_time_mod`; "cost 0 MP by chance" is a trigger on `skill_used` that restores the cost (variable `event_sp_cost`). Hard caps: a trigger's effects never fire triggers (depth 1), per-entity per-tick cap from `balance.yaml`.
- Impact: `SkillDef`, `StatusDef`, a `TriggerSystem` in `Game.Server/World` subscribed to the bus, `PlayerSkills` cooldown and cost code, vocabulary, schemas.
- Risks: performance under AoE (cap, no allocations per event); recursion; determinism (the instance RNG).
- Tests: each `on`, chance, internal cooldown, depth cap, party target range, the modifier stats, a 4-stack-then-stun example built purely from data.
- Done when: every passive quoted above can be written in YAML (shown by test fixtures), with docs.
- Size: L. Code review recommended.
**Open questions:** none
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit 2008db1. triggers { on, chance, cooldown_ms, target, stacks_of, effects } on passive skills and statuses (TriggerSystem fed by the bus; effects run two ticks after the event; depth 1; caps in balance.yaml triggers), trigger events hit / crit / kill / skill_used / status_tick / damaged / interrupted_other / weakness_hit / boss_phase (reserved: nothing raises it yet), targets self / other / party, effect reduce_cooldown (players only), damage { amount } fixed damage, variables event_amount / event_sp_cost, stats cooldown_mod / sp_cost_mod bounded in balance.yaml skills. All nine quoted passives exist as YAML fixtures; caveats: Zero Variance needs auras (1007) to reach the party, UAT echoes onto the entity hit (no marked-target concept), Milestone Bonus waits for boss phases (1018) and has no wave-cleared event, Thick Skin stacks per hit not per distinct attacker. Tests: TriggerTests (~55) plus validation cases. Orchestrator run: build clean, 4322 passed / 138 skipped / 0 failed, validate OK, bundle check OK (re-exported: stat list). Ran as a subagent. Known flake found: tools/themegen/Rigs.cs static cache is not thread-safe (ThemePackTests / SoundPipelineTests fail occasionally under parallel runs; unrelated to this task). Follow-ups suggested: fix that race; client accepts cooldown 0; duel uses the new cost/cooldown rules.

## 1007. Auras
**Type:** implement
**Request:** Brief §2: "party weapon attack aura", "Compliance Aura (Passive: debuffed enemies take +12% party damage)".
**Assessment:**
- Approach: `aura` on a passive skill or a status: `{ radius, side: party|enemies, status_id }`; the bearer keeps the status on those in range (refreshed on a slow cadence from `balance.yaml`, e.g. every 5 ticks, removed on leaving). Party membership is read through the party seam, not called into (rule 7). "Debuffed enemies take more" is an enemy-side aura status with `damage_taken` (1001), or a conditional via `t_debuffed` variable: pick the simpler and document.
- Impact: new small tick system, `SkillDef`/`StatusDef`, vocabulary.
- Tests: enter/leave, death, map change, two bearers (no double stack), cost with 50 players.
- Done when: both quoted auras are YAML in test fixtures; cadence cost measured in a test.
- Size: M.
**Open questions:** none
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit baabca1. auras { side: party|enemies, radius, status_id, only_debuffed } on passive skills and statuses; AuraSystem works out coverage every balance.yaml auras.refresh_ticks and combat holds a timer-less status (end reason aura_ended; events AuraCovered / AuraUncovered); two bearers hold it once, higher level wins. Zero Variance now runs on a real party aura. Limits: the +12% damage-taken aura benefits every attacker, not only the party; fixed-amount damage ignores damage_taken; a change is felt up to refresh_ticks + 1 ticks later; an enemies aura scans the instance per refresh (as area does per cast). Tests: AuraTests (22) plus validation cases. Orchestrator run: build clean, 4369 passed / 138 skipped / 0 failed, validate OK, bundle unchanged. Ran as a subagent. Unverified: the client shows a held status with a ~24-day countdown (needs a marker in the status view, Net/**).

## 1008. Ground zones, chain and random effects
**Type:** implement
**Request:** Brief §2: "Firewall (blocks projectiles and burns melee attackers)", "invisible router trap that roots and slows", "Venn diagram trap that stuns moving/casting enemies", "drops HP/MP/buff supply crate", "delayed meteor/crash AoE nuke", "chain lightning jumping up to 6 targets", "random elemental/status debuff flasks".
**Assessment:**
- Approach: effect `zone` (ground skills only): a timed area on cells with `arm_delay_ms`, `duration_ms`, `radius`, `side`, `max_triggers`, and effect lists `on_enter`, `on_tick` (+ `tick_interval_ms`), `on_expire`; `hidden: true` is not sent to the other side (rule 11: a trap's position never reaches a hostile client). Delayed nuke = `arm_delay` + `on_expire`; crate = friendly `on_enter` with `max_triggers`. Effect `chain` (`jumps`, `range`, `falloff`, child effects, never the same target twice). Effect `random` (weighted children, one picked with the instance RNG). "Blocks projectiles" is not built (there are no projectiles in the sim: ranged hits are instant); Firewall is a burning barrier zone, documented.
- Impact: a zone entity kind or a per-instance zone list, AOI/view for visible zones (a new view record needs a narrow `Net/**` scope: one optional record kind; if that cannot stay narrow, zones are shown through the existing `AreaApplied` vfx only), runner, vocabulary.
- Risks: per-tick cost; cap of live zones per caster from `balance.yaml`.
- Tests: arm, enter, tick, expire, caps, hidden not in hostile views, chain order determinism, random weights.
- Done when: the seven quoted skills are expressible; tests and docs.
- Size: L.
**Open questions:** none
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit 293e131. Effect zone (radius, side enemies|allies, arm_delay_ms, duration_ms, tick_interval_ms, max_triggers, hidden, only_moving, only_casting; lists on_enter / on_tick / on_expire; GroundZoneSystem; caps in balance.yaml zones), effect chain (jumps, range, falloff), effect random (weighted choices). All eight quoted skills are YAML fixtures with server tests; Firewall blocks no projectiles (none exist). ZONES ARE SERVER-ONLY: no client is told of any zone, because showing them needs a Net/** change (a zone message from Gateway.cs for ZonePlaced / ZoneArmed / ZoneEnded filtered by MayBeShownTo, a Protocol message type, and the radius in the client bundle). Zone effects act two ticks after their cause. Tests: GroundZoneTests (26), ChainRandomTests (12), ~50 validation cases. Orchestrator run: build clean, 4489 passed / 138 skipped / 0 failed, validate OK, bundle unchanged. Ran as a subagent. Follow-ups suggested: the zone wire message and client rendering; stats / duel tools do not look inside chain or random; autopilot never casts a zone skill.

## 1009. Skill currency cost, shop price and item-effect stats
**Type:** implement
**Request:** Brief §2: "spend gold for high armor-piercing burst", "NPC shop discount, higher sell value", "+50% potion effectiveness, -50% item cooldown".
**Assessment:**
- Approach: `SkillDef.currency_cost` (expression; refused with `cannot_afford`, taken atomically with the cast through the inventory, rule 10); derived stats `shop_buy_mod`, `shop_sell_mod` read by the shop rules (`src/Game.Shared/Shop`), `item_power` (scales `heal`/`restore_sp` from consumables) and `item_cooldown_mod`. Prices shown by the client come from the server's `shop` message so the client computes nothing.
- Impact: skills, shop, inventory use path, vocabulary; bounds validated (a discount can never make buy < sell: checked at load against the stat caps in `balance.yaml`).
- Risks: buy-sell arbitrage: cap enforced and tested.
- Tests: cost taken/refused, arbitrage impossible, potion scaling, cooldown.
- Done when: the three quoted passives are YAML in fixtures; tests and docs.
- Size: M.
**Open questions:** none
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit 1d7ccbd. SkillDef.currency_cost (checked and taken where SP is; paid through SkillCostRequested / SkillCostResolved on the inventory tick, so such a skill resolves one tick later; refusal cannot_afford; inventory cause skill_cost; autopilot never casts it), stats shop_buy_mod / shop_sell_mod bounded in balance.yaml shop with a load-time arbitrage guard (the shop message carries the player own prices), item_power and item_cooldown_mod. One client string added (UiText). Tests: SkillCostShopItemTests plus validation cases. Orchestrator run: build clean, 4603 passed / 138 skipped / 0 failed, validate OK, bundle check OK (re-exported: stat list). Ran as a subagent. Not checked in a running client. Follow-ups suggested: the shop panel resets its tab when the shop message is re-sent; show a skill currency cost in the client; duel ignores currency_cost.

## 1010. Re-theme the base content and record the direction (ADR-005)
**Type:** implement
**Request:** Brief intro: "extend and reskin/re-architect this template into a comedic, viral Philippine Corporate & BPO Parody MMORPG (working titles: Overtime Online, 9 to Die, or Cubicle Quest)"; §1 world structure "city hub plazas (central business district, convenience stores, skywalks, pantries)".
**Assessment:**
- Approach: FORKING.md §3-4: keep every id, change display names, descriptions and dialogue to the office setting (starter job shown as "New Hire"; currency "pesos"; maps shown as a business-district plaza and its outskirts; monsters as office pests; NPCs renamed). Weapon types keep their engine ids and get office display names where the client shows them. Write `docs/decisions/ADR-005-corporate-parody.md`: the direction, the working title left open, the branch-as-fork rule, what was declined and why (1028, 1029), the name rules (no real brands or agencies). Re-export `content/client-content.reference.json`.
- Impact: `content/**` display text only, the reference bundle, e2e scripts untouched (ids stay). No new art: the default placeholder theme stays; real art is a later theme (THEMES.md).
- Tests: `validate`, `export-client --check`, the suite (ids unchanged so goldens hold).
- Done when: no fantasy display name is left in `content/`, ADR-005 exists, everything green.
- Size: M.
**Open questions:** working title. Recommended: leave open in ADR-005; no title string in content.
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit d5b163a. Every display string in content re-themed (setting Sinag Central; Trainee / Customer Service / Software Developer; Sinag Plaza, Basement Parking; pesos; monsters are things and pests, never people); ids, numbers and asset keys unchanged (86 files compared with display fields masked: 0 other differences); ADR-005 written (direction, fork rule, title open, naming rules, declined and deferred items, phase 10 plan); reference bundle re-exported; 13 test files and client AutoRun display-string lookups updated; one UiText line. Orchestrator run: build clean (solution and client), 4603 passed / 138 skipped / 0 failed, validate OK, bundle check OK. Ran as a subagent. Unverified: nothing run in a client (run-e2e -Run ui / dialogue / quests / items to confirm longer names fit). Seen once by the agent, not by the orchestrator: CombatBudgetTests.Regenerating_a_crowd_allocates_nothing_per_tick over budget under the parallel full run. Follow-ups suggested: client fallback word crowns in ShopPanel; game title in project.godot; AutoRun lookups by id.

## 1011. Jobs: Customer Service, Company Nurse, Project Accountant, Project Manager
**Type:** implement
**Request:** Brief §2 items 1, 13, 5, 12, each with its four skills, verbatim in the brief (attachment: the pasted brief in the session; the child gets the text).
**Assessment:**
- Approach: content only. `job.warden` becomes Customer Service by display name (FORKING §3: ids stay, its tests stay) with its tree replaced by the four CSR skills; three new jobs `job.company_nurse`, `job.project_accountant`, `job.project_manager`, all children of `job.wanderer` with the same change requirements pattern (a trainer quest each, or one shared "regularization" quest: pick the smaller). Skills, statuses and starter weapons as YAML using 1001-1009; weapons map to existing weapon types (clipboard `mace` + `shield`; thermometer staff `staff`; calculator `sword_2h`; blueprint tube `spear`). Asset keys: new `icon.*`/`vfx.*` keys added to `themes/default` as placeholders through the theme's own generator, never paths in content. "Biogesic Bless" gets an invented name. Numbers start conservative; balance golden files updated with `UPDATE_GOLDEN=1` and reviewed.
- Impact: `content/jobs|skills|statuses|items|quests|dialogue|npcs`, theme manifest, reference bundle, golden files.
- Risks: a skill the primitives cannot express is reported, not hardcoded.
- Tests: `validate`; a scenario test per job casting each skill; goldens.
- Done when: the four jobs are playable from a new character (job change works in `run-e2e -Run skills` or a server test), every skill does what the brief says, all green.
- Size: L.
**Open questions:** none
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit 39f75da. job.warden (Customer Service) keeps its four older skills and gains four; new job.company_nurse, job.project_accountant, job.project_manager; 16 skills, 14 statuses, 7 items, 3 regularization quests given by TL Carmela (a new map NPC needs the Godot export); 40 placeholder icons and 5 equip models generated the themegen way; body models, vfx and sfx reuse existing keys (placeholder debt). Six skill names shortened to the 14-character skill-bar limit (ids keep the brief words); the blessing is Gamot Bless. Differences from the brief: Audit Trail is damage_taken, not a DEF shred (percent modifiers do nothing to a monster listed stats: task 1030); Budget Cap, Critical Path, Scope Creep reach every ally in the area, not only the party; Thick Skin stacks per hit; IV Drip does not break on distance; Milestone Pay never fires until boss phases exist (1018); no burn, bleed, root or slow status exists in content yet for the cleanses. Client gap: SkillPanel.MaxJobButtons = 4 hides a fifth job choice (task 1031). Tests: OfficeJobsSupportTests (36 on real content); goldens grew by insertions only. Orchestrator run: build clean, 4639 passed / 138 skipped / 0 failed, validate --theme default OK, bundle check OK. Ran as a subagent (interrupted once by a usage limit, resumed). Not run in a client.

## 1012. Jobs: Sales and Marketing, QA, Accounts Payable, Procurement
**Type:** implement
**Request:** Brief §2 items 2, 6, 4, 7 (skills verbatim in the brief). Accounts Payable's "Asset Appraisal" refine skill is 1022 and its vending stall 1024; here it gets the other three.
**Assessment:** as 1011. New jobs `job.sales_marketing`, `job.quality_assurance`, `job.accounts_payable`, `job.procurement`; weapons on `dagger`, `bow`, `mace`, `bow`.
- Size: L.
**Open questions:** none
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit ff771f9. job.sales_marketing, job.quality_assurance, job.accounts_payable, job.procurement; 15 skills (Asset Appraisal left for 1022, the stall for 1024), 13 statuses (burn, bleed, slow, blind, shred tags now exist), 8 items, 4 quests under TL Carmela (Any other teams?); 40 icons and 4 equip models generated; bodies, vfx, sfx reused. Seven names shortened (Big Promise, Quota Driven, Zero Tolerance, Auto-Fail, Eagle Eye, Cabinet Ram, Petty Cash, Tax Exempt, Bulk Order, Rush Restock, Wholesale Pro). Differences from the brief: guaranteed crit can still miss (hit chance is clamped at 0.95 in formulas.yaml); Overpromise slow is a second status from the start, offset while the boost lasts (no on-expire list); Defect Spotter crit bonus reaches every player near the flagged enemy; Auto-Fail is triple damage below 20% HP, not a kill; distance bonus is in the QA shots, not the passive; Rush Restock crate serves any ally and is invisible (zones not on the wire); Canvass & Bid has one elemental debuff of four. Duel at level 15 vs the boar with skills: Customer Service 5.52 s, Sales 5.28, QA 6.03, Accounts Payable 5.11, Procurement 6.36; at level 30 vs a low monster Sales and AP are 34-37% faster (recheck with higher content). Tests: OfficeJobsPhysicalTests (49). Orchestrator run: build clean, 4708 passed / 138 skipped / 0 failed, validate --theme default OK, bundle check OK. Ran as a subagent. Not run in a client. Flake seen once by the agent: MonsterBudgetTests.Meadow_with_every_monster_dormant.

## 1013. Jobs: Software Developer, Billing and Collection, HR, Business Analyst, Network Engineer
**Type:** implement
**Request:** Brief §2 items 10, 3, 8, 9, 11 (skills verbatim in the brief).
**Assessment:** as 1011. `job.spellbinder` becomes Software Developer by display name; new `job.billing_collection`, `job.human_resources`, `job.business_analyst`, `job.network_engineer`; weapons on `staff`, `knuckle`, `staff`, `staff`, `spear` + `shield`. "Reveal stealth" (Audit Trail) is left out: the game has no stealth; "scan boss stats" shows only what the client may know (HP fraction, statuses), never server numbers (rule 11).
- Size: L.
**Open questions:** none
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit 0c04f88. job.spellbinder (Software Developer) keeps its four template skills and gains four; new job.billing_collection, job.human_resources, job.business_analyst, job.network_engineer; 20 brief skills plus a decoy monster skill, 15 statuses, 9 items, monster.rubber_duck (summon-only decoy), 4 quests under TL Carmela (Is that every team?); all 13 jobs now exist. Names shortened: Friday Deploy, 30d Past Due, Final Demand, Daily Interest, NTE, PIP, Seminar Day, Policy Aura, Req Gathering, UAT, Root Cause, Ping Spike, Whip Lash, Backup Route. Differences from the brief: zones (Friday Deploy, Firewall, Ping Spike, Gap Analysis) are invisible in the client; Firewall blocks nothing; Garnish is not a channel; NTE works on any casting monster; Policy Aura and Req Gathering benefit every attacker; UAT echoes onto whatever was hit; no scan; Backup Route also covers a party member on an adjacent cell (aura radius 1); the decoy pokes for 1 damage. Stack Overflow is also a real site name (kept as the generic error term; owner may rename). Tests: OfficeJobsMagicTests (45); SkillClientTests expected list extended. Orchestrator run: build clean, 4753 passed / 138 skipped / 0 failed (now ~10 min), validate --theme default OK, bundle check OK. Ran as a subagent. Not run in a client.

## 1014. Server calendar and schedules
**Type:** implement
**Request:** Brief §4: "Spawns 10:00 PM-6:00 AM server time", "Daily reset at 12:00 Noon PH Time", "12th-14th & 27th-29th of each month", "15th & 30th Sweldo Day", "December 13th Month Pay event".
**Assessment:**
- Understanding: the sim runs on a tick clock; wall time is used only by accounts/chat. Nothing in content can say "between 22:00 and 06:00" or "on the 12th".
- Approach: a `schedule.` definition namespace: `{ timezone (from balance.yaml `calendar.timezone`, default Asia/Manila), daily windows, days of month, month+day ranges }`, evaluated by a pure `Game.Shared` calendar over an injected wall `IClock` (rule 8), exposed to systems as "active schedules" on the bus (`ScheduleStarted`, `ScheduleEnded`) and as a dialogue condition `schedule_active`. Also `calendar.daily_reset` (local time) with a `DailyReset` event and a helper for "which game day is it". Short months: the 30th in February resolves to the last day (documented, tested).
- Impact: `Game.Shared` (Definitions, a Calendar folder, Vocabulary), `Game.Content` registry and validation, server host wiring, schemas, VOCABULARY, ARCHITECTURE.
- Tests: windows over midnight, month ends, DST-free zone, reset boundaries, a fake clock.
- Done when: schedules load, validate, raise events, and gate a dialogue choice in a test.
- Size: M.
**Open questions:** none
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit 453ceb7. schedule.* definitions (windows of time / weekdays / days_of_month / months / dates; a night window with date parts belongs to the day it began), balance.yaml calendar (Asia/Manila, 12:00 reset, week starts mon, check_interval_ms), IWallClock, GameCalendar (activity, next change, game day, game week; DST-correct), CalendarService samples wall time into WorldTime and each instance CalendarSystem raises ScheduleStarted / ScheduleEnded / DailyReset / WeeklyReset once per edge; TickContext.Calendar read-only view; dialogue conditions schedule_active / schedule_inactive; dev-only --calendar-now. Sample schedules: night_shift, danger_days, payday, december. Nothing sent to clients, nothing saved. Tests: tests/Game.Tests/Calendar (+129). Orchestrator run: build clean, 4901 passed / 138 skipped / 0 failed (11 min), validate --theme default OK, bundle unchanged. Ran as a subagent (interrupted once by a usage limit, resumed). Unverified: Linux tzdata (the Docker image needs the tzdata package); the real server process not started by hand.

## 1015. Scheduled bonuses and events (night differential, payday surge)
**Type:** implement
**Request:** Brief §4: "Graveyard Shift Buff (10 PM - 6 AM): +20% Night Differential EXP/Gold"; "Petsa de Peligro: Side-Hustle Surge ... Raket bounty quests, 1-Gold Tipid Meal street-food buffs, free map teleports, +50% Duo Affinity, and Sweldo IOU Tokens redeemable on the 15th & 30th".
**Assessment:**
- Approach: `event.` definitions: `{ schedule_id, bonuses: [exp|job_exp|currency|drop_rate|affinity percent], shops/quests/dialogue made available through the existing `schedule_active` condition }`. Bonuses apply where EXP, currency and drops are already computed on the server, through one `ActiveBonuses` read. The surge's bounty quests, the 1-peso meal shop, the IOU token item and its redeem shop on payday are content using that. "Free map teleports": no paid teleport exists, so nothing to make free: left out and said so. An `announcement` goes out when an event starts.
- Impact: progression/loot/quest reward paths (read-only hook), content, client shows active events from an existing or one new owner-only message (narrow `Net/**` scope: one server-to-client message `events`).
- Tests: bonus math at each site, start/end, stacking of two events (additive, capped by `balance.yaml`), goldens unchanged with no event active.
- Done when: both events run from content under a fake clock in tests.
- Size: L.
**Open questions:** none
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit 9058472. event. namespace (LiveEventDef), bonus kinds exp/job_exp/currency/drop_rate/affinity (affinity unread until T-1019), balance events.max_bonus_percent, bus events LiveEventStarted/Ended, one new Net message 'events' (display only, +67 lines in Net). event.night_differential (+20% EXP, job EXP, quest currency), event.side_hustle_surge (3 raket bounties, shop.street_food Tipid Meal at 1, item.sweldo_iou redeemed for item.sweldo_envelope on payday). 5038 passed / 138 skipped; one load-sensitive AdminPanel test passed alone. Deviations: currency bonus on quest rewards only (monsters drop no currency); IOU redeems to a sellable item (no give-currency dialogue action); free teleports left out. Follow-ups suggested: give_currency dialogue action, tap on event mark, schedule-gated quest offer marker, close schedule shop at end, pin calendar in e2e runs, status row layout at 360dp.

## 1016. Daily checklist ("DTR") with a points track, chests and catch-up vouchers
**Type:** implement
**Request:** Brief §4: "15-25 minute daily checklist awarding KPI Points (chests at 25, 50, 75, 100 KPI): Time-In at Bundy Clock, Morning Coffee Run, Clear the Inbox (30 mobs), Duo Check-In, 1 Dungeon Run, Audit/Upgrade 1 item. Daily reset at 12:00 Noon PH Time ... + 2 weekly PTO Vouchers for missed-day catch-up."
**Assessment:**
- Approach: not a second quest system: a generic **daily track** on top of quests. Quests gain `reset: daily` (re-offered after `DailyReset`); a `track.` definition lists member quests with points, milestones (points to rewards, reusing reward types) and `catch_up` (vouchers granted per week, each redeems one missed day's points). New objective type `refine` (`ItemRefined`); "Duo Check-In" and "1 Dungeon Run" entries are added by 1019 and 1020 when those exist. Display names ("KPI", "PTO") are data.
- Impact: `QuestSystem`, saved character state (narrow `Persistence/**` scope: the character state document gains the track's day, points, claimed milestones and vouchers; a migration only if state is not a document), one owner-only message `track` (narrow `Net/**`), client panel in the quest log within the HUD budget (§9; say how measured).
- Risks: reset while online and mid-quest; double claim (transactional with the reward, rule 10).
- Tests: reset boundaries, milestone claim once, voucher rules, save/load, offline over several days.
- Done when: the six-entry checklist (four entries now) runs from content with chests at 25/50/75/100.
- Size: L. Code review recommended (persistence).
**Open questions:** none
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit 57279db. track. namespace (track.dtr, 4 daily quests x 25 points, chests 25/50/75/100), QuestDef.reset daily, refine objective, messages track and track_claim, npc.timekeeper at office floor (21,29). Persistence: two optional keys in the quests document, no migration. 5131 passed / 138 skipped; MonsterBudgetTests dormant test failed under load and passed alone. Not verified: PostgreSQL round trip (no DB here), voucher button in the running client. Deviations: clock is an NPC at a clock prop; clear-inbox counts Coffee Spills; coffee run is two talks. Follow-ups: add duo and dungeon entries in T-1019/T-1020, any-monster kill objective, HUD mark for claimable chest.

## 1017. Guard NPC primitives and the four guards
**Type:** implement
**Request:** Brief §4 Security Guard NPCs: Turnstile Gatekeeper (lanyard check, 5-second logbook dialogue, cosmetic orange "VISITOR" vest for 10 minutes), Bag Inspector (15-minute "Cleared Inspection" +5% Defense), Roving Patrol Guard (one-shots monsters kited into safe plaza zones), Graveyard Watchman (22:00-06:00, cheap coffee and snacks).
**Assessment:**
- Understanding: the inspector is already pure data (dialogue `run_effects` + `apply_status`). The others need three small primitives, no `SecurityGuardNpc` class (rule 2).
- Approach: dialogue condition `has_equipped` (`item_id` or `slot`); a status field `shown_outfit` (an `outfit.*` drawn while the status lasts, looks only, through the wardrobe's shown rule) for the vest; a walk-through check as a `zone` kind `checkpoint` with a `dialogue_id` that opens when a player enters (the 5-second wait is a dialogue node with a timed continue, if dialogue has none: `min_ms` on a node); a map-level rule `safe_zone_monsters: slay|ignore` in `MapDef` credited to no one (no EXP, no drops) for the patrol guard, shown at the nearest guard NPC by an event the client plays; NPC `schedule_id` (1014) so the watchman exists only at night, with a shop.
- Impact: dialogue, zones (map authoring vocabulary `map_zone_kind`), wardrobe view, monster AI/zone check, `NpcDef`, content for the four guards and a lanyard accessory item, vocabulary.
- Tests: each primitive; the kite exploit gives nothing; NPC appears/disappears on schedule.
- Done when: the four guards work from content on the hub map.
- Size: L.
**Open questions:** none
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit 976e09e. Primitives: dialogue condition has_equipped, zone kind checkpoint (dialogue_id, npc_id), DialogueNodeDef.min_ms (wire field wait_ms, the only Net change, 5 lines), StatusDef.shown_outfit, MapDef.safe_zone_monsters slay + safe_zone_guard_npc_id, NpcDef.schedule_id, event MonsterSlain. Guards: npc.gatekeeper (office floor), npc.bag_inspector (basement), npc.patrol_guard and npc.night_watchman (plaza). 5195 passed / 138 skipped / 0 failed. Deviations: statuses end on map change so vest and inspection buff stay on their map; checkpoint does not stop the player; Company ID from the front desk. Unverified: slay seen in running client, phone. Follow-ups: statuses surviving map change, lacks_item condition, checkpoint conditions, wander vs slay warning, NPC barks.

## 1018. Boss roster (10 bosses as content)
**Type:** implement
**Request:** Brief §4 Iconic Bosses: The Un-Muted Micromanager, Karen (Destroyer of CSAT), Sir/Ma'am "As Per My Last Email", Friday 4:59 PM Urgent Revision, EDSA Gridlock Leviathan, The Ghosting Trainee (AWOL), Marites (Queen of the Pantry), BIR Tax-Season Dragon, The Sudden Scope Creep, Horde of 15 Inaanaks (December 13th Month Pay event).
**Assessment:**
- Approach: monsters with `boss: true`, monster skills from the primitives, and one engine addition: **phases** on `MonsterDef` (`at_hp_percent` to skills/statuses/summons, raising `BossPhaseChanged`, the `boss_phase` trigger of 1006). The tax dragon gets an invented bureau name. The December horde is an `event.` (1015). Placeholder models from the default theme by variants; drops and EXP conservative; placed on existing maps until dungeons (1020).
- Tests: phases fire once each, goldens for boss TTK, `validate`.
- Done when: ten bosses load, fight and change phase in tests.
- Size: L.
**Open questions:** none
**Decisions:** go with recommendations Owner, 2026-12-07: "bosses can be people" (Karen, Marites, the Micromanager as archetypes, never real persons; ordinary monsters stay things and pests; T-1018 amends ADR-005's rule). Owner, same day: keep the skill name "Stack Overflow".
**Review code:** no
**Result:** done, commit 5cc25df. Engine: MonsterDef.phases (at_hp_percent, skills; from_phase on ai.skills; BossPhaseChanged feeds the boss_phase trigger; leash with heal resets phases) and MonsterDef.schedule_id (schedule-bound spawns). Ten bosses + 3 summons, 26 skills, 12 statuses, 10 trophies, event.pamasko_rush; all on map.skywalk (grown to 64x31: loading bay and station annex) until T-1020 moves them into dungeons. ADR-005 point 4 amended: bosses may be people as archetypes. Names: Dagsa Avenue for EDSA, Bureau of Resibo for BIR; 7 names shortened to 24 chars. run-e2e.ps1 pins --calendar-now 2026-11-10T02:00:00Z by default (fix round 1). 5266 passed / 138 skipped / 0 failed. Unverified: no boss fight played in a client; balance by stand-in only (short fights); phone. Theme pack 63 KB left. Follow-ups: boss HP bar and phase cue, cramped HUD indicator vs event chat lines at night, phases in stats --duel, GatewayResumeTests flake, boss art.

## 1019. Duo bond: profile card, bond, affinity, break bond, duo skills
**Type:** implement
**Request:** Brief §3: profile cards (playstyle, shift hours, voice-chat preference, department tags, Looking for Duo), affinity progression unlocking "Carpool / Sabay Uwi" (teleport to partner's map channel), shared EXP buffs, Duo Revive; "NO shared bank/auto-unlocked gear; instant Break Bond button".
**Assessment:**
- Understanding: wanted as "a separate service/module (REST/WebSocket)". Pushback: a second service would need its own auth and a trusted path into the world; the template's pattern for social systems is a server-side service beside party and guild (`src/Game.Server/Party`, `Guild`), stored in the shared database. Recommended: that pattern.
- Approach: `Duo` service: a profile card per character (closed-vocabulary fields only, no free text, so nothing to moderate and no contact details), a discover list (same world, online, looking), a bond between two characters (ask/accept like a party invite, one bond each), affinity points earned by sharing kills and daily check-ins (content numbers, capped per day), levels from content unlocking: teleport to partner (same world; refused in combat, dungeons, or to maps the caster has not reached), a shared-EXP status while near each other, a revive skill usable on the partner. Break is immediate, one-sided, no penalty, with a re-bond cooldown. Nothing is shared: no storage, no items.
- Impact: new service, narrow `Persistence/**` (tables `duo_profiles`, `duo_bonds`, a migration), narrow `Net/**` (duo messages), client panel, STORE_COMPLIANCE.md data rows, account erasure removes both.
- Risks: harassment (asks respect chat blocks and rate limits, as party invites do); privacy (card shows nothing personal).
- Tests: ask/accept/break, block, limits, affinity caps, unlock gates, erase.
- Done when: two scripted clients bond, gain affinity, teleport and break.
- Size: L. Code review recommended.
**Open questions:** none
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit 30294da. Duo service beside party/guild: card of closed options, discover list, ask/accept, one bond each, affinity (2 per shared kill, 40 per daily check-in, cap 120 per day, live-event affinity bonus on top), levels 0/200/600/1400 unlocking Tandem (+5% kill EXP near each other, stat exp_gain), Sabay Uwi teleport (10 min), Duo Revive (15 min, effect revive); Break Bond immediate with a 1 h wait. Tables duo_profiles, duo_bonds (migration 20261207185954_Duo), erasure and export hooks, maps key in the quests document; 14 duo messages. track.dtr now 25/25/25/15/10 with quest.dtr_duo_check_in (the 100 chest needs a duo). Agent run 5409 passed / 144 skipped / 0 failed; orchestrator run had GatewayAccountTests.Deleting_the_account... fail under load, passed 3/3 alone. NOT verified: anything against PostgreSQL (6 DB tests skipped), hot reload, phones. Romance line in ADR-005 moved to removed. Follow-ups: DB suite run, persist cooldowns, instance refusal in T-1020, seed reached maps for old saves.

## 1020. Party dungeon instances (5 players)
**Type:** implement
**Request:** Brief §1: "instanced 5-player dungeons".
**Assessment:**
- Approach: `MapDef.instance: party` with `max_players`, entered through a warp that creates a private `MapInstance` for the party (the world already runs map instances), a lifetime, a completion rule (boss dead) raising `DungeonCleared`, lockout/reset from content, and what happens on disconnect (grace, as party "away"). One sample dungeon map reusing an existing grid layout with bosses from 1018; adds the "1 Dungeon Run" entry to 1016's track and the objective type `clear_dungeon`.
- Impact: `GameWorld`/`MapInstance` management, warps, party seam, autopilot (refuses inside), saving (logout inside returns to the entrance).
- Tests: private per party, cap, lifetime, wipe, reconnect, cleared event.
- Done when: a party of scripted clients enters, clears and leaves.
- Size: L. Code review recommended.
**Open questions:** none
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit 3edfedd. MapDef.instance party (max_players 5, lifetime 1800 s, empty grace 120 s, cleared grace 60 s, lockout daily, exit, respawn inside), DungeonCleared, refusals in_combat/party_too_large/locked_out/instance_full/instances_busy, world cap 64 instances (constant). Dungeons map.after_hours_floor (door office floor 30,1; 5 bosses, cleared by Mamser Per My Last Email) and map.dagsa_underpass (door skywalk 58,15; 4 bosses, cleared by the Tax-Season Dragon); skywalk back to 64x22, December horde stays in the annex. track.dtr six entries 25/25/25/10/5/10, objective clear_dungeon. Net: Gateway.cs only, no new message; Persistence: optional dungeons key in the quests document. 5472 passed / 144 skipped / 0 failed; e2e dialogue, skills, jobs rerun by orchestrator pass. Unverified: PostgreSQL, 5-player fight on screen, difficulty, phones, other scripted runs (party, wardrobe, minimap). Theme pack about 6 KB left. Follow-ups: HUD time left and cleared notice, boss HP bar, per-instance map chat, balance pass, instance cap as configuration.

## 1021. Dungeon queue with the under-queued role bonus ("Hazard Pay")
**Type:** implement
**Request:** Brief §2 note: "Urgent Hiring / Hazard Pay Queue Bonus (+30% Gold/Loot) dynamically applied to under-queued roles (especially Customer Service tanks and Company Nurse healers)"; §3 "10-minute daily 2-player ... trials (Coffee Break / Duo Check-In)".
**Assessment:**
- Approach: jobs gain `role` (`tank`, `healer`, `damage`, `support`: new vocabulary); a queue service forms a party of the dungeon's `composition` from content and marks the roles in shortest supply with a bonus (content percent) carried as an event-style bonus (1015) for that run. A 2-player duo trial is a dungeon definition with `max_players: 2` requiring a bond (1019), giving the track's "Duo Check-In" entry. Puzzle/rhythm minigames are not built: the trial is a short escort/fight map.
- Size: L.
**Open questions:** none
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit ddba854. JobDef.role (tank: Customer Service; healer: Company Nurse; 4 support; 8 damage, server-only), MapDef.queue composition (1 tank, 1 healer, 3 any, level 10+), in-memory QueueService (confirm 30 s, parties whole, blocks respected), Hazard Pay +30% currency and drop_rate fixed at joining, on MapDef.clear_reward (80/100/30) and quest pay in the run, extra carrier-owned drop roll; instance mode duo and map.coffee_break (door office floor 46,32) counting as the duo check-in; minimaps at 2 bits a pixel (theme pack 63 KB free). 8 queue messages in Net. 5590 passed / 144 skipped / 0 failed. Unverified: a real 5-player match with clients, draw calls with the panel open, devices. Follow-ups: queue options, HUD indicator while queued, waiting-time estimate, admin view.

## 1022. Player refine skill with the crafter's name on the item
**Type:** implement
**Request:** Brief §2 item 4: "Asset Appraisal (refine +1 to +10 and repair player gear, stamping crafter name)".
**Assessment:**
- Approach: a skill effect `open_service` (`refine`) so a job can refine without an NPC, at the job's own success bonus stat `refine_bonus` (bounded in `refine.yaml`), on the caster's own gear or through a trade-like consent for another player's (v1: own gear only; said so). The refined instance stores `crafter` (character id; the name is read at display time so erasure removes it): narrow `Persistence/**` scope on the item instance. No durability exists, so "repair" is left out.
- Size: M.
**Open questions:** none
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit 93d8863 (first agent stopped by an interrupt; a second agent finished from the partial tree). Effect open_service (refine), stat refine_bonus (+2 per level, cap 10 in refine.yaml skill_bonus_cap), skill.asset_appraisal on job.accounts_payable (shown as Appraisal), crafter id on item instances (column on character_items, guild_storage_items, guild_storage_holds, account_storage; migration 20261208144705_CrafterStamp), name resolved at display, blanked on erasure and character deletion; wire field crafter on own inventory and trade view. 5666 passed / 149 skipped / 0 failed; headless ui rerun by orchestrator passes. NOT verified: PostgreSQL (migration and SQL; DB tests skipped), the cast in a real client. Deviations: refine stays +7, no repair, own gear only. Follow-ups: refine another player's item, +8..+10 balance task, end the service on skill reset, raise run-e2e ui time limit (450 s of 480 s), -Run appraisal.

## 1023. Overtime risk mode
**Type:** implement
**Request:** Brief §4: "Overtime (OT) Risk-Reward Mode: Optional post-stamina farming toggle (+50% rare drop rate, stacking Burnout debuff; dying loses unbanked OT loot)."
**Assessment:**
- Understanding: there is no stamina in the game. Recommended: OT is a toggle any time outside safe zones; no stamina system is added for it.
- Approach: a generic **risk mode** from content: while on, a drop bonus (1015's bonus path), a status applied every N minutes (stacking debuff, data), and drops picked up go to a separate "unbanked" pouch that moves into the bag on entering a safe zone and is lost on death. Narrow persistence: the pouch is saved with the character.
- Size: L.
**Open questions:** stamina. Recommended: none (above).
**Decisions:** go with recommendations
**Review code:** no
**Result:** done, commit 04b76c1. Namespace risk_mode. (risk_mode.overtime: drop_rate +50 as the player's own extra roll, capped with events and run bonus), status.burnout (1 stack per 60 s, max 10, -3% ATK/MATK, -2% DEF), pouch of 20 items banked alive in a safe zone and destroyed on death (also when switched off just before), toggle cooldown 30 s, off refused in combat; messages risk_toggle and risk; optional Risk key in the quests document (no migration). 5735 passed / 151 skipped / 0 failed, run with -p:NuGetAudit=false because of advisory GHSA-jhxf-6qff-p2jg on transitive Microsoft.Bcl.Cryptography 10.0.2 (not from this task; plain restore of Game.Admin and Game.Tests fails with NU1903). Unverified: 2 DB tests, balance played, draw calls with the panel open. Follow-ups: fix the package advisory, autopilot walking to bank, admin view of a pouch.

## 1024. Vending stalls
**Type:** implement
**Request:** Brief §2 item 4: "AFK Plaza Vending Stall capability"; intro "player-driven economy".
**Assessment:**
- Approach: a stall opened by a skill in a stall zone: the character stays in the world as a stall (the session may end), listing bag entries at prices; buyers trade against it atomically (the trade swap path); proceeds are held for the owner. Limits and a listing fee from content. Needs `Persistence/**` and `Net/**` scopes and offline presence, which the saving model (claims) must allow.
- Risks: dupes, real-money trading, world population counting. Highest-risk task in the queue.
- Size: L. Code review recommended.
**Open questions:** none
**Decisions:** go with recommendations Owner: "go 1024, 1041, 1043" (2026-12-20): run in that order after T-1023 is committed.
**Review code:** no
**Result:** Committed 28ed8f3. A stall is a list over the seller's bag (items never leave the bag until sold), so no migration; proceeds saved in the quests document. skill.plaza_vending_stall on job.accounts_payable, zone kind stall on the plaza (6 cells), service vending, balance.yaml vending (fee 100, tax 5%, level 10, 12 listings, 8 h offline). Offline stall holds no player slot. Restricted: Net (5 files), Persistence (1 file, no migration). Checks by orchestrator: plain build 0 warnings, client build, 5846 passed + 1 load-sensitive (GatewayDialogueTests.Refining_needs_the_smith..., 3/3 alone), 154 skipped, validate and export check OK; agent ran e2e ui/quests/autopilot/warp/office/play/overtime/duo/vending headless, exit 0. run-e2e ui limit raised 480 to 720 s. Deviations: e2e uses a content copy with open_fee 10; block answers "blocked"; gate rates by environment variable only; whole bag held while open; stall model is a re-tinted loot bag. Not verified: PostgreSQL tests (3 skipped), phones, cannot_trade and storage-vs-stall refusals, a real block pair. Follow-ups raised: staff stall view/close and admin count, multimesh stalls, real stall model, minimum price or rounded-up tax (sales under 20 pesos pay no tax), market board.

## 1025. Channels for hub maps
**Type:** implement
**Request:** Brief §1: "Channeled city hub plazas".
**Assessment:** the crowd cap (`aoi.max_visible`) and separate worlds (ADR-004) already bound what a phone draws. Channels add a selector, cross-channel party/duo rules and `Net/**` work for a problem that appears only with real population.
**Open questions:** build now? Recommended: no; revisit with load numbers (T-803).
**Decisions:** Not run in the first go (recommendation). Owner: "go T-1025 and T-1026" (2026-12-22): build now. Orchestrator's scope: a map opts in with a channels block in content (players per channel, most channels); each channel is a full instance of the map on the T-1020 instance machinery; arrival picks the party leader's or duo partner's channel when it has room, else the fullest channel with room, opening a new one when all are full; list and switch messages, switch refused in combat, while a stall is open, and on a cooldown from balance.yaml; stalls and offline stalls belong to their channel; narrow Net changes allowed, listed line by line.
**Review code:** no
**Result:** Committed f5dd7f5. MapDef.channels {players, max} on the plaza and the office floor (60 / 6); balance.yaml channels (switch cooldown 30 s, empty close 300 s, remember 1800 s); a channel is a MapInstance on the T-1020 machinery; arrival: leader or partner channel, last channel, fullest with room, new, least full; messages channel_list, channel_switch, channels; ten refusal reasons; monsters, NPCs, stalls and map chat per channel; party, duo, guild, queue world-wide. Control is in the full map heading. Restricted: Net 3 files, 107 lines; no Persistence, no migration. Checks by orchestrator: plain build 0 warnings, client build, 6055 passed + 2 load-sensitive (GatewayAccountTests, PanelModerationTests; 73 of 73 alone, three times), 154 skipped, validate and export check OK; agent ran e2e channels, ui, warp, office, duo, dungeon, queue, vending, play headless. A test run hung 7 hours: SavingBudgetTests assumed one instance for 100 characters on the plaza; test content fixed, no assertion weakened. Deviations: a login returns to its remembered channel but does not follow the leader or partner; e2e shows four of ten refusals. Not verified: phones, six full channels, PostgreSQL. Risk: tools that put over 60 characters on the plaza now split across channels (load test). ui run uses 561 s of 720 s.

## 1026. Guild war ("Hostile Takeover")
**Type:** implement
**Request:** Brief §1: "20v20/30v30 Guild Wars (Hostile Takeover turf battles)".
**Assessment:** ARCHITECTURE §13 lists guild war and PvP balance as v2, and 40-60 fighters exceeds the §9 budget of 50 visible characters, unmeasured on devices. Needs its own design (ADR) after 1020.
**Open questions:** build now? Recommended: no; write the ADR after dungeons and the T-803 load test.
**Decisions:** Not run in the first go (recommendation). Owner: "go T-1025 and T-1026" (2026-12-22): build now. Orchestrator's scope: ADR-007 first, inside the task; a scheduled match of two guilds on a private war map; team size from content, validated so both teams fit aoi.max_visible (20 a side with today's 50; 30 a side is refused at load until the budget is measured on devices); generic primitives only (a map pvp rule, zone kind capture, a war definition with schedule, score and rewards); PvP damage scale from balance.yaml, formulas.yaml untouched; no item or EXP loss on death, respawn at the team base; sign-up by the guild leader in a window; narrow Net and Persistence changes allowed, listed line by line.
**Review code:** no
**Result:** Committed 6e0e073. ADR-007. war.hostile_takeover on map.boardroom_floor (36x22, two bases, three capture points), schedule.takeover_bid (Sat and Sun 20:00 to 21:00), status.gardening_leave; Entity.Team and Side (no PvP existed before); map hostility teams, instance war, zone kinds capture and team_base; balance.yaml war pvp_damage_percent 40; team size validated against aoi.max_visible (20 a side loads, 30 refused); five client and five server messages. Restricted: Net 3 files (attack request now passes player targets to combat, which refuses them outside a team map); no Persistence, no migration, no war record saved. Checks by orchestrator: plain build 0 warnings, client build, 6243 passed + 2 load-sensitive (PanelPageTests, PanelModerationTests; 70 of 70 alone twice), 154 skipped, validate and export check OK, screenshots viewed; agent ran e2e war, play, dungeon, queue, duo, vending, channels, ui headless. Deviations: entry by join only (no door); tie pays both the loser reward; kills do not score; dev option --war-dev-guilds; gardening_leave reuses Sick Leave art. Not verified: GuildService against a database, phones, 20 v 20 for real (40-fighter measurement synthetic, 95 draw calls of 100), tick time with 40 fighters. Theme pack 7.8 KB left. The agent force-stopped a testhost of another session by mistake (told the owner). Follow-ups raised: device measurement for 30 a side, PvP balance pass, saved war record, map chat per instance.

## 1027. Romance mode, ceremonies, 18+ gate, contact filter
**Type:** implement
**Request:** Brief §3: "toggle (Looking for Duo vs. Looking for Romance)", "Tiered wedding/team-building resort events", "18+ gating and contact-sharing chat filters".
**Assessment:** the game collects no age or personal data today (STORE_COMPLIANCE.md "Not collected"). A romance mode with an 18+ gate means collecting and verifying age, a higher store rating, dating-feature review rules and child-safety duties: a legal and product decision, not an engineering default. The duo bond (1019) gives the social loop without it.
**Open questions:** go ahead with romance and age gating? Recommended: no for now; decide with legal advice. A contact-sharing filter for chat can be a small separate task whenever wanted.
**Decisions:** dropped by the owner on 2026-12-07 ("remove romance mode for now"): no romance toggle, ceremonies or 18+ gate. The duo bond (1019) stays, with Looking for Duo only. A contact-sharing chat filter can be its own small task if wanted.
**Review code:** no
**Result:**

## 1028. Compatibility renderer and Windows as a shipping platform
**Type:** implement
**Request:** Brief §1: "Target Platforms: Low-spec Android mobile + Budget Windows PC ... Target Godot 4 Compatibility renderer".
**Assessment:** conflicts with locked decisions (CLAUDE.md: Android and iOS, Mobile renderer; desktop for development only; Compatibility is the fallback T-005 decides). Changing them needs the owner's explicit instruction and an ADR. The rig part of §1 (one humanoid rig, runtime mesh and attachment swapping for outfits and accessories) is already built (ARCHITECTURE §7.5, T-706, T-708).
**Open questions:** none
**Decisions:** dropped; say so in the report
**Review code:** no
**Result:**

## 1029. `.tres` resource classes
**Type:** implement
**Request:** Brief §5.2: "Generate the core C# base classes/resources (JobProfileResource, SkillResource, DtrQuestSystem, and SecurityGuardNpc)"; §2 "data-driven C# JobProfileResource (.tres) files and SkillResource definitions".
**Assessment:** conflicts with locked decisions and hard rules 1, 2 and 11: content is YAML loaded by the server; job and skill numbers in client resources would ship balance data in a hostile binary. The equivalents exist or are queued: `JobDef` and `SkillDef` (`src/Game.Shared/Definitions`), the daily track (1016), guard primitives (1017).
**Open questions:** none
**Decisions:** dropped; say so in the report
**Review code:** no
**Result:**

## 1030. Modifiers apply to a monster's listed stats (DEF shred, slows)
**Type:** implement
**Request:** Found by T-1011 (2026-12-07): a monster's listed `def`, `mdef`, `move_speed` and other derived stats are override modifiers, and an override ignores flat and percent modifiers, so a status that lowers DEF or slows does nothing to any real monster. Brief skills that need it: "AoE armor shred" (Audit Trail), "PIP (reduces enemy attack, attack speed, and move speed)", "roots and slows", "Bulk Order Barrage ... + slow", "AoE blind". Added by the orchestrator under the owner's standing instruction to continue without approval prompts.
**Assessment:**
- Understanding: `BalanceSimulator.Monster` (and the server's monster stat sheet) set a monster's listed numbers as `override`. Status `modify_stat` percent/flat modifiers are then ignored for those stats. Existing `status.poison` (-25% DEF) is already a silent no-op on monsters.
- Approach: make a monster's listed stats its base values (or apply status modifiers on top of the override) so that flat and percent modifiers from statuses count, with every existing number unchanged when no modifier is present (goldens must not move). Decide where: the stat sheet's override semantics for monsters versus a separate "base override" source; keep players' `override` op semantics as documented in VOCABULARY "Modifier ops". Then turn Audit Trail back into a DEF/MDEF shred as the brief says.
- Impact: `src/Game.Shared/Stats`, the monster sheet builder (`Game.Content/Simulation`, `Game.Server/World/Monsters`), docs §6.1; `status.poison` starts working on monsters, which changes fights with the poison-applying skills: balance goldens that include it may move and must be reviewed, not blindly regenerated.
- Tests: a slow, a DEF shred, an ATK cut and a hit cut on a monster with listed stats; players unchanged; goldens.
- Done when: the four kinds of debuff measurably work on monsters in server tests; Audit Trail shreds DEF/MDEF; all green.
- Size: M.
**Open questions:** none
**Decisions:** run before 1012
**Review code:** no
**Result:** done, commit cc6ae1f. A monster listed stats are now the stat base (StatBlock.SetListed; term Listed stat), so flat and percent modifiers count and override still wins; un-debuffed numbers are bit-identical; no golden value moved (nothing in content debuffed a monster before). status.audited is def / mdef percent -(10 + level * 8): equal to the old version at DEF 10, nothing at DEF 0, stronger on armoured targets. Tests: MonsterDebuffTests (14), ListedStatTests (12), the audit test rewritten. Orchestrator run: build clean, 4665 passed / 138 skipped / 0 failed, validate --theme default OK, bundle check OK. Ran as a subagent. Follow-ups suggested: a flat part for the shred if it should matter on DEF 0 monsters (balance call); balance tools cannot put a status on the monster.

## 1031. Job choice in the skill panel for more than four jobs
**Type:** implement
**Request:** Found by T-1011 (2026-12-07): `SkillPanel.MaxJobButtons = 4` hides the fifth job choice; the game will have 13 jobs open to a Trainee. Added by the orchestrator under the owner's standing instruction.
**Assessment:** client only (`client/Scene/SkillPanel*`): a scrolling or paged job list sized from the bundle, within the HUD budget (ARCHITECTURE §9; say how measured), checked with `run-e2e -Run ui` and `-Run skills`. Size: S-M.
**Open questions:** none
**Decisions:** run after 1013
**Review code:** no
**Result:** done, commit 5c0d0a7. The skill panel lists every following job in its scroll list (icon, name, Open to you now / Not available yet, description; open first, bundle order), tap row -> Change job -> Yes, change job (only the confirmation sends change_job), a Jobs open: n jump button; new e2e run -Run jobs (13 jobs open by level on a content copy). A closed row cannot say why: the skills message lists only open jobs and the bundle has no requirements (needs Net/** and bundle format: follow-up). Seen in a windowed client at 1280x720 (screenshots in .task-queue/shots/t1031-*.png); run-e2e ui / jobs / skills PASS; 0 bytes allocated on idle refresh, 0.1 ms redraw, 478 HUD nodes; nothing on a phone. Tests: JobListClientTests (19). Orchestrator run: builds clean, 4771 passed / 138 skipped / 1 failed (CharacterSavingTests.A_failed_save_is_tried_again... timing; passes alone, server-side, unrelated to this client change); the agent saw two other validation tests fail once under the parallel run, also passing alone. The full suite is now ~10 minutes and load-sensitive timing tests flake more often. Ran as a subagent.

## 1032. Office-floor hub map with a desk NPC per team; job quests move to them
**Type:** implement
**Request:** Owner, 2026-12-07: "do we have a task related to extension of changes in map which will compliments the concept of the game 'Corporate Jobs in real world'?" Brief §1: "city hub plazas (central business district, convenience stores, skywalks, pantries)". T-1011 to T-1013 each noted that all 13 job quests hang on one NPC (TL Carmela, a dialogue three levels deep) because no map was authored.
**Assessment:**
- Understanding: no queued task changes or adds a map. T-1010 only renamed the two template maps; T-1017 and T-1020 assumed existing layouts. Earlier agents avoided maps believing the Godot editor was needed, but `client/export-maps.ps1` exports headlessly and Godot is installed here (T-1031 ran the client), and map scenes are text `.tscn` (docs/MAP_AUTHORING.md).
- Approach: a new safe hub `map.office_floor` (an office floor of the tower: reception, cubicle rows per department, a pantry, a clinic corner, an IT desk, the HR office, meeting rooms as blocked/los cells), reached by a warp from Sinag Plaza, built from Godot primitive meshes and the theme palette (blockout, no binary art), authored as `themes/default/maps/office_floor.tscn` + `.authoring.tscn` with markers, exported headlessly. One desk NPC per job team (new `npc.*` with short dialogues); each regularization quest's giver and turn-in move from TL Carmela to its team's NPC; Carmela keeps Customer Service and points to the lift. A convenience-store corner with the existing shop NPC stays on the plaza. Existing maps' grids are not touched (tests and e2e runs walk their cells).
- Impact: `content/maps`, `content/npcs`, `content/dialogue`, `content/quests` (giver ids), theme manifest (scene, minimap, music/ambience keys reused), the three OfficeJobs test classes (quest play-through goes to the new NPCs), autopilot reaches the NPCs across the warp (it already travels by warps), reference bundle.
- Risks: the 3 MB theme pack budget (primitives are tiny); crowding (13 NPCs: spread over the floor, within the 50-visible budget); e2e scripts that take a job quest from Carmela.
- Tests: `validate`, `export-maps.ps1 -Check`, quest play-throughs via the new NPCs, a reachability test (every NPC reachable from the warp), `run-e2e` skills/quests runs.
- Done when: a new character can walk from the plaza to the office floor, find each team's desk, take and turn in its quest there; a screenshot of the floor in the client; all green.
- Size: L.
**Open questions:** none
**Decisions:** go given by the owner on 2026-12-07 ("go map taks"); order 1032, 1034, 1033, after 1014
**Review code:** no
**Result:** done, commit 1acc4fc. map.office_floor "Sinag Tower, 12F" (48x36, all safe, no spawns; lift warps to and from Sinag Plaza at plaza cell 1,10; respawn 24,31; reserved time-clock cell 21,29), 13 desk NPCs with dialogues (receptionist Ate Joy; leads for the eleven quest jobs; TL Paolo explains Software Developer); all eleven regularization quests given and turned in at their team desk; TL Carmela keeps Customer Service and points to the lift. Look is one merged vertex-coloured mesh (3 draw calls, 750 triangles; 47-49 draw calls in view vs 50 on the plaza) generated by new tools/mapgen (Python + a Godot script; unasked tooling, reproduces the scenes byte for byte). The floor shares the plaza music and ambience (the 8 MB sound budget has no room). e2e: new -Run office and a --e2e-warp-far switch (the nearest plaza warp is now the lift). Tests: OfficeFloorMapTests (15), the three OfficeJobs classes replayed through the desks, grid / hash / count tests updated. Orchestrator run: builds clean, 4916 passed / 138 skipped / 0 failed, validate --theme default OK, bundle check OK; screenshots viewed (.task-queue/shots/t1032-*.png): a plain blockout, NPCs wear template placeholder models. Ran as a subagent. Not verified: a phone, a crowd on the floor, the Godot editor opening the format=4 scene.

## 1033. Skywalk hunting map with commute monsters for levels 12 to 22
**Type:** implement
**Request:** as 1032; brief §1 "skywalks". T-1012 noted there is no content above level 12 to check balance on.
**Assessment:**
- Approach: `map.skywalk` (a long elevated walkway with stairs, vendor stalls and side platforms as blocked cells; narrow lanes make zones, pulls and chains matter), warps to the plaza and the parking basement; 6 to 8 new monsters as things and pests by ADR-005's rule (for example a runaway umbrella, a jeepney exhaust cloud, a loose manhole cover) with drops, a few applying slow / burn / bleed so the cleanses have a use, levels 12 to 22; EXP and drops in line with the existing curve (docs/BALANCING.md); placeholder models as theme variants of existing rigs. No boss (1018).
- Impact: maps, monsters, drops, items (materials), theme manifest variants, golden files (new monsters add rows), a balance test class for the map like `HollowBalanceTests`.
- Done when: the map loads, spawns, is reachable, and a level 12 to 22 character of each archetype has fair fights there per the duel tool and a balance test; screenshot.
- Size: L.
**Open questions:** none
**Decisions:** go given by the owner on 2026-12-07 ("go map taks"); order 1032, 1034, 1033, after 1014
**Review code:** no
**Result:** done, commit 0d6ae69. map.skywalk 64x22 (2 draw calls), warps from plaza (1,19) and basement (1,11); eight monsters L12-22 (umbrella, pigeon pack, wet floor sign slow, exhaust cloud burn, trolley charge, cable tangle root+bleed, immovable turnstile, elite stuck escalator with shield); 7 monster skills, status.safety_cover, 8 materials, 8 drop tables. Tests: SkywalkBalanceTests (10), SkywalkMapTests (23); ThemePackTests budget now ignores .import sidecars (146 KB left). 4953 passed / 138 skipped / 0 failed. Deviation: loose floor tile became Wet Floor Sign; size 64x22. Unverified: real two-player elite fight, crowd/phone measurement. Follow-ups suggested: monster art, own-named monster statuses, skywalk quest line, gear tier using the materials, duel tool party/potions, own music, crowd measurement.

## 1034. Re-dress the two existing maps as a plaza and a parking basement (look only)
**Type:** implement
**Request:** as 1032. The maps are named Sinag Plaza and Basement Parking but still look like a meadow and a hollow.
**Assessment:**
- Approach: change only meshes, materials, lights and decoration in `themes/default/maps/starter_meadow.tscn` and `thistle_hollow.tscn` (paving, planters, a fountain where the stone circle was, benches, a store front by the clerk, lamp posts; concrete, pillars, painted bays and ramps below), from primitives and the palette. Collision shapes, paint and markers stay byte-identical so the exported grid and its hash do not change (`export-maps.ps1 -Check` proves it; MAP_AUTHORING: "A change to meshes, materials or lights does not count"). Environment render role (sky, light) per map if the theme allows one per scene.
- Impact: two theme scenes; within ARCHITECTURE §9 budgets (draw calls and triangles for the map: measured the way T-222 / the map tasks did, stated in the report).
- Done when: both maps read as their names in client screenshots; grids unchanged; budgets met.
- Size: M.
**Open questions:** none
**Decisions:** go given by the owner on 2026-12-07 ("go map taks"); order 1032, 1034, 1033, after 1014
**Review code:** no
**Result:** done, commit 376dd67. Both scenes look replaced by ground + one merged vertex-coloured mesh from tools/mapgen/redress.py (which refuses solid-looking pieces on walkable cells): plaza paving in three tones, welcome court with stalls on the NPC cells, Sinag Tower lobby and canopy at the lift, reflecting pool, fountain at the quest cell, cafe deck, parking-building ramp with a P sign; basement concrete, bays, lane arrows, pillar, van, exit ramp. Collision, paint and markers untouched: export-maps.ps1 -Check passes without re-export, scene hashes unchanged. Draw calls in view equal or lower at every stop (2 per map); map triangles 192 -> 1750 and 76 -> 539. No per-map environment (one theme-wide scene: a darker basement needs engine work). New -Run tour e2e run. THEME PACK BUDGET: about 40 KB of the 3 MB is left on a local checkout (ThemePackTests counts untracked Godot .import files). Tests: RedressedMapsTests (4). Orchestrator run: builds clean, 4920 passed / 138 skipped / 0 failed, validate OK, bundle unchanged; screenshots viewed (.task-queue/shots/t1034-*.png). Ran as a subagent. Not verified: a phone, 1560x720, the Godot editor.

## 1035. Concept sheets for the first Meshy model batch
**Type:** design
**Request:** "is it possible for you to render the sample design first before starting with meshy AI?"
**Assessment:**
- Understanding: see and approve what each model should look like before any Meshy credit is spent.
- Approach: an HTML concept sheet in `.task-queue/designs/1035/`: one card per asset of the pilot batch with a drawn front and 3/4 sketch (SVG, in the game's flat low-poly style and fixed 3/4 camera), palette, size against the player on the grid, triangle and texture budget, rig and animation list, and the exact text prompt that would go to Meshy. These are drawn sketches, not AI renders and not the Meshy output.
- Pilot batch (recommended): Exhaust Cloud, Wet Floor Sign, Stray Umbrella, Broken Turnstile, the Bundy Clock prop, one job character (Company Nurse).
- Done when: the owner can say yes, no or change per asset, and the approved prompts are ready for T-1036.
- Size: S.
**Open questions:** none
**Decisions:**
**Design feedback:** Round 1 (2026-12-07): owner sent a reference picture (three chibi low-poly mage characters with hand-painted textures and painted anime faces; file <session temp folder>) and asked "for 1035, is it possible to make it this artstyle?" Round 2 redraws the batch in that style (style reference only, the characters are not copied). Round 2 (2026-12-07): asked "Is this the style you want for the game, replacing the current flat look?" the owner answered "Yes, this style". Style decided: chibi low-poly, hand-painted textures, painted faces, no outline. Per-model options (cloud A/B, umbrella A/B, clock dial) not yet answered; design not yet approved. APPROVED round 2 (owner: "approve 1035", 2026-12-07) with the recommendations: cloud A (on a bent exhaust pipe), umbrella A (open), clock plain dial 0.6 wide, sign and turnstile single designs, nurse as modular player parts.

## 1036. Meshy AI pipeline for 3D models into a game theme pack
**Type:** implement
**Request:** "i want to add task that will orchestrate with meshy AI for 3d resources designs creation. is that possible?"
**Assessment:**
- Understanding: replace re-tinted placeholder models with generated ones, by a repeatable tool, not by hand.
- Approach: a tool `tools/meshgen` that reads an asset list (asset key, approved prompt or concept image, kind, triangle budget, rig), calls the Meshy API (text or image to 3D, remesh to budget, rig and animate for humanoids), downloads glTF, checks it (triangles, texture size, bones and clips the client expects, file size), and writes it into a new theme pack `themes/<game>/` with its `asset-manifest.json`. The default theme stays the placeholder (its 3 MB budget cannot hold real models). Content and code keep using asset keys only (rule 3). The API key is read from an environment variable the owner sets; it is never written to the repository. The tool is a development tool: nothing of it ships in the client.
- Impact: new tool, new theme folder, ARCHITECTURE §9 budgets for a real theme, THEMES.md; no engine change expected. The exact Meshy endpoints, limits and licence terms are to be read from its current documentation in the task.
- Risks: cost per model (credits, the owner's money and account); generated meshes over the mobile budget; non-humanoid monsters cannot be auto-rigged, so they get the existing simple rigs or a static mesh with procedural motion; style drift between models; licence of generated assets depends on the Meshy plan; outputs are not reproducible.
- Tests: manifest and budget checks on the new theme, the tool's validation on fixture glTF files (no network in tests).
- Done when: the pilot batch approved in 1035 is in the new theme pack, passes the checks, and shows in the client within §9 budgets (measured).
- Depends on: 1035 approved.
- Size: L.
**Open questions:**
1. Meshy account and API key: the owner creates the account, picks the plan and sets `MESHY_API_KEY` in the environment. Recommended: yes, a paid plan whose licence allows commercial use.
2. Credit budget for the pilot batch. Recommended: the owner sets a cap; the tool stops at it and reports credits used per model.
3. Where the models live. Recommended: a new theme pack with its own budget, default theme untouched.
**Decisions:** From D-1035 (approved round 2, .task-queue/designs/1035/index.html): style is chibi hand-painted, outline off; route is image-to-3D from the approved sketches, faces painted by hand; trial the whole route on the Exhaust Cloud first; up to 3 generations per asset then stop and report; monsters bound by script to existing rigs (blob, blob, sprout, insect), clock static, nurse as modular parts with the generated mesh as reference only; visual Done when: each model matches its card in index.html (cloud A, umbrella A, clock plain dial). Check in Meshy docs first: prompt length (722-992 chars), negative prompt, image input, triangle target, texture and rigging options. Still open: account and API key, credit cap. Theme location: new theme pack (recommended, not yet confirmed). From D-1038 (approved round 2, .task-queue/designs/1038/index.html, jobs-1.html, jobs-2.html): the player art list is 62 models for fourteen jobs (2 bodies, 1 face shell with 6 face cells, 8 hairstyles, 14 uniforms fitted to both bodies, 13 head pieces, 7 back/belt/foot pieces, 15 weapons, 2 off-hand items); generators only for weapons and rigid pieces (33 prompts on the cards), uniforms and bodies built by hand (ADR-006 point 6); first jobs: Trainee, Customer Service, Software Developer; confirm one skinned uniform follows both bodies. Job pieces need look.pieces in content (none today). Sharing hairstyles between genders is a content change in appearance.yaml. From D-1040 (approved round 1, .task-queue/designs/1040/): equipment adds 2 models for today's content (Company Cap, Aircon Jacket), 64 in all; the Noise-Cancel Headset reuses the Customer Service head-piece model; accessories and refine get no model; ask whether equipment can take the job colour by vertex colour. T-1041's four items add 4 models if it runs. From D-1042 (approved round 2, .task-queue/designs/1042/): 26 more models (9 bosses, 4 summons/seasonal, 13 monsters; Rubber Duck needs its own asset key), about 10 status visuals, boss textures 1024, no new rig required (dragon and serpent rigs optional).
**Review code:** no
**Result:**

## 1037. Art direction record: chibi hand-painted style replaces the flat toon look
**Type:** implement
**Request:** Owner on D-1035 round 2: "Yes, this style" (chibi low-poly with hand-painted textures and painted faces, as in the reference picture), replacing the current flat look.
**Assessment:**
- Understanding: the art direction on record is ADR-003 ("storybook toon", flat colours, the client's outline and cel shading). The owner chose a different look; it must be recorded before any model is made, so every later art task follows one rule.
- Approach: a new ADR (ADR-006) that supersedes ADR-003 for this game: proportions (head about half the height), painted face as a texture, hand-painted diffuse textures, unlit or soft shading, outline and cel shading off for the game theme (by the theme's own materials, THEMES 1.6 and 2, no client code), the modular player kept (body, face, hair, worn pieces) and what a generator may be used for (monsters, props, weapons, NPCs; a reference only for player parts). Update THEMES.md's model contract and ARCHITECTURE 9 with texture budgets for a real theme (proposals from D-1035 round 2, to be measured in T-1036). The default placeholder theme stays as it is. Docs only: no model, no code.
- Impact: docs/decisions, THEMES.md, ARCHITECTURE 9, ADR-005 pointer. No behaviour change.
- Risks: budgets written before they are measured: mark them as targets until T-1036 measures on a phone.
- Tests: none (docs); build and tests unchanged.
- Done when: the ADR and the two documents state the new look and its limits, and T-1036's brief can cite them.
- Depends on: 1035. Runs before 1036.
- Size: S.
**Open questions:** none
**Decisions:** Owner: "go 1037" (2026-12-07); runs right after T-1017 is committed, before T-1018.
**Review code:** no
**Result:** done, commit e705075. docs/decisions/ADR-006-chibi-hand-painted-art.md (supersedes ADR-003 for the game), THEMES 1.12, ARCHITECTURE 9 target budgets (unmeasured), pointers in ADR-003 and ADR-005. Docs only; agent full run 5195 passed / 138 skipped; docs tests rerun by orchestrator pass. Finding for T-1036: THEMES 1.6 says unlit models skip the outline but client ModelVisual.SetOutline does not check the material; ADR-006 relies only on mat.outline and outline:false. Other open points: eye whites tinted by skin tone, one vs two character images, cost of a do-nothing outline material.

## 1038. Chibi concept sheets for the other jobs
**Type:** design
**Request:** "can you create also the proposed chibi design for other jobs"
**Assessment:**
- Understanding: the Company Nurse was drawn in D-1035 round 2; the owner wants the same for every other job, in the approved chibi hand-painted style (ADR-006).
- Approach: one HTML page in `.task-queue/designs/1038/`, one card per job (the Trainee and the twelve other jobs): front and 3/4 chibi sketch with the job's uniform, signature weapon and job colour, a three-player line-up strip, the worn pieces it needs as modular parts (ADR-006 point 6), palette, and the generator prompt for the weapon and pieces. A line-up of all fourteen at the top to check they read apart at phone size.
- Done when: the owner can say yes, no or change per job.
- Size: M.
**Open questions:** none
**Decisions:** owner asked to create it (2026-12-07); started at once since it writes only to its design folder.
**Design feedback:** Round 1 (2026-12-08): owner: "in your proposed chibi design, i did not see male characters? all are female? am i right?" Round 2 adds a male and a female version of every job. Round 2 (2026-12-08): asked whether male and female read apart well enough as drawn or a uniform per gender is wanted, the owner answered "Good as drawn": one uniform fitted to both bodies (62 models), body difference kept slight. Per-job yes/no and the other options (Billing helmet, accessories as job pieces, shared hairstyles) not yet answered; not yet approved. APPROVED round 2 (owner: "approve 1038", 2026-12-08) with the recommendations: all thirteen jobs as drawn on both bodies, one uniform for both, Billing with the half helmet, back and belt items as job pieces, teal jobs keep their colours, all eight hairstyles offered to both genders (small content task later).

## 1039. Sound effects for the game theme, with an AI sound generator pipeline
**Type:** implement
**Request:** "can we also create a task to include a sound effects. we also need ai tool to generate sound effects. can you recommend any?"
**Assessment:**
- Understanding: the game's new content (about 70 skills, 20 monsters, 10 bosses, items, UI, map ambience) mostly has no sound of its own; new maps share the old music and ambience keys because the placeholder theme's 8 MB sound budget is full.
- Approach: sound is already data: content names sounds by asset key (skills `sfx_asset_key`, monsters `sounds.aggro|hit|die`, items `use_sfx`/`equip_sfx`; ARCHITECTURE 7.8) and the theme maps keys to files; `tools/soundgen` makes the placeholder sounds. So: (1) a sound list from content: every key that should exist, with a one-line description of the sound in the game's comedic office tone; (2) a tool beside `tools/soundgen` that sends each description to a text-to-sound-effect API, downloads, trims, normalises loudness, converts to the theme's format and checks length and size; (3) the files go into the game's theme pack (the one T-1036 creates), not the placeholder theme; (4) content gets the missing sound keys. API key from an environment variable, never stored. No client code expected.
- Recommended tools (terms and prices to be checked on their sites in the task; not verified here): ElevenLabs Sound Effects as the main generator (text to short effects, has an API, commercial use on paid plans); Stability AI Stable Audio for longer ambience and music loops; free non-AI sources for the simple ones: jsfxr-style generators for UI clicks and hits, and CC0 packs (for example Kenney) as a no-cost base. Open models such as Meta AudioGen can run locally but their published weights are licensed for non-commercial use, so not recommended for a game to be sold.
- Risks: cost per generation (owner's account and money); licence of generated audio depends on the plan; inconsistent loudness and style between clips (handled by normalising and one shared style line); the install-size budget (ARCHITECTURE 9) and a sound budget for the new theme must be set; voice-like sounds must not imitate real people.
- Tests: every sound key in content resolves in the theme; format, length and size checks on fixture files (no network in tests).
- Done when: a first batch (UI, the 14 jobs' signature skills, the skywalk monsters, the bosses' main casts) plays in the client from the new theme within budget.
- Depends on: the theme pack of 1036. Size: L.
**Open questions:**
1. Which service and account: the owner creates it and sets the API key in the environment. Recommended: ElevenLabs for effects.
2. Credit cap for the first batch. Recommended: the owner sets one; the tool stops at it.
3. Music and ambience too, or effects only? Recommended: effects only first.
**Decisions:**
**Review code:** no
**Result:**

## 1040. Equipment look sheets (weapons, head, body, accessories) in the chibi style
**Type:** design
**Request:** "do you also included the designs for the equipments? so that when they are equiped to the characters, they will have different looks"
**Assessment:**
- Understanding: D-1038 draws each job's uniform and signature weapon and one example of a changed look; it does not draw every equipment item. The game already shows worn gear on the character (worn visual per item, merged into the character mesh), so each equippable item needs a look.
- Approach: one HTML page in `.task-queue/designs/1040/`: every equippable item in `content/items/` grouped by slot, each drawn alone and worn on a neutral chibi body, with which jobs can wear it, palette, triangle target (ADR-006) and generator prompt; refine levels shown as a glow or trim change only if the content supports a visual for it; a mix-and-match strip showing one job with three different gear sets.
- Done when: the owner can say yes, no or change per item, and the list of models to make is complete.
- Size: M. After D-1038 (same designer, same style).
**Open questions:** none
**Decisions:** Owner: "go 1040" (2026-12-08).
**Design feedback:** APPROVED round 1 (owner: "approve 1040", 2026-12-08) with the recommendations: headgear and body wear may hide the job's look; no engine work for accessories now (Company ID first if ever); one item per empty slot to start as a separate content task (T-1041); refine visuals later (two steps, weapons only); the headset item reuses the Customer Service headset model; garment items replace the job's back piece; the cap's patch is a plain disc.

## 1041. Four new equipment items for the empty slots (glasses, mask, blanket, slippers)
**Type:** implement
**Request:** From D-1040, approved by the owner with the recommendation "one item per empty slot to start, as a separate content task": Blue-Light Glasses (`head_mid`), Commute Mask (`head_low`), Office Blanket (`garment`), Desk Tsinelas (`footgear`).
**Assessment:**
- Understanding: the content has no item for four of the ten equip slots, so players cannot vary those parts of their look or stats.
- Approach: content only: four item files with modest stats continuing the existing curve (no new tier), where they come from (a shop or drops on existing maps), icons, and placeholder worn visuals by asset key (variants or small generated shapes; the placeholder theme has about 60 KB left). Display names in the ADR-005 style (the sheet's names are placeholders). No engine change expected: the slots exist.
- Impact: content/items, a shop or drop tables, asset manifest, balance goldens grow by rows, content counts in tests.
- Risks: balance (four more stat sources on a character: keep them small and test the derived-stat goldens); the worn visual for garment replaces the job's back piece (accepted in D-1040).
- Tests: load and validation, equip and unequip on the real pipeline, golden rows, the client bundle.
- Done when: the four items can be obtained, equipped and seen on a character in the placeholder theme.
- Size: M.
**Open questions:** none
**Decisions:** Owner: "go 1041" (2026-12-08); runs after T-1024, before 1036/1039. Note: placeholder theme has about 6 KB left after T-1020, so the task must first make room (compress minimap pictures or count only what ships) without weakening the budget test, or reuse existing models by variant and generate no new model files.
**Review code:** no
**Result:** Committed 72b1916. item.blue_light_glasses "Anti-Rad Specs" (head_mid, hit +2, Suki Corner 150), item.commute_mask "Rush-Hour Mask" (head_low, mdef +2, drop.duskwing_moth 6%), item.office_blanket "Cubicle Kumot" (garment, def +2, Suki Corner 220), item.desk_tsinelas "Under-Desk Tsinelas" (footgear, flee +2, drop.dewhare 6%). Four generated placeholder models (tools/themegen/Gear.cs) and icons; new -Run gear. Checks by orchestrator: plain build 0 warnings, client build, 5856 passed / 154 skipped / 0 failed, validate and export check OK; screenshots viewed. Theme pack: 26 KB left of 3 MB. Deviations: drops in the basement, not the skywalk (a golden says skywalk monsters drop no equipment); glasses and mask attach at bone head. Not verified: phones; blanket replacing a job back piece (no job has one in content).

## 1042. Chibi concept sheets for the bosses and the remaining monsters
**Type:** design
**Request:** "do we have proposed design already for bosses and monsters?"
**Assessment:**
- Understanding: D-1035 drew four monsters (Exhaust Cloud, Wet Floor Sign, Stray Umbrella, Broken Turnstile). Nothing is drawn for the ten bosses, their three summons, the Christmas Inaanak, the other four skywalk monsters or the early-map monsters. All are placeholder re-tints today.
- Approach: pages in `.task-queue/designs/1042/` in the approved style (ADR-006): one card per boss (people as archetypes, never a likeness of a real person; front and 3/4, size against a player, a phase strip where a phase changes the look, palette, rig and animation needs, generator prompt) and one per remaining monster; a line-up by map and by size to check they read apart from players and from each other. NPCs are not included.
- Done when: the owner can say yes, no or change per boss and monster, and the model list for T-1036 is complete for everything players fight.
- Size: M to L (about 30 cards).
**Open questions:** none
**Decisions:** Owner: "go 1042" (2026-12-08).
**Design feedback:** Before round 1 was shown (2026-12-08): owner: "the 'boss' design is not scary enough." Bosses must read as threatening within the chibi style. Same day: "i think because they are small" (size is the main reason; propose a boss size ladder, human bosses about 2.5 to 3 player-heights, big creatures several cells). And: "i think, the only suitable boss to become small in size is the kid (inaanak)" (every boss big except the Christmas Inaanak). APPROVED round 2 (owner: "approve 1042", 2026-12-09) with the recommendations: the size ladder (human bosses 2.5 to 3.0 player-heights, Leviathan 7x3 cells, Dragon 5x5, Scope Creep growing to 3.2) with a camera that pulls back in boss rooms; menacing version A for all nine; Inaanak small (0.6, fifteen at once); Manager on Duty 2.0, Rumor and Change Request small; boss rooms at least 11x9 with bosses at the north wall; a hit radius for wide monsters; people built from the player kit with generated menace pieces; phase looks as status visuals with one shared enraged aura; Leviathan on the existing rig; the other seventeen monster designs as drawn.

## 1043. Big bosses in play: size ladder, boss-room camera, larger boss rooms, hit radius
**Type:** implement
**Request:** Owner on D-1042: "the 'boss' design is not scary enough", "i think because they are small", "the only suitable boss to become small in size is the kid (inaanak)"; then "approve 1042" with the recommended size ladder, camera, rooms and hit radius.
**Assessment:**
- Understanding: the approved designs only work if the game can show a boss three players tall. Today the placeholder bosses are 1.3 to 2.6 scale, the fixed camera cuts off anything over about 2 player-heights near the player (designer's estimate from ARCHITECTURE 7.2, to be measured), boss rooms are 5 to 6 cells deep with 2x2 bays, and a monster occupies one cell.
- Approach: (1) the size ladder of D-1042 `size.html` as variant `scale` values in the asset manifest, on today's placeholder models, the Inaanak unchanged; (2) a camera distance per map zone or per map from content (a `boss_room` camera rule the client applies smoothly; this touches ADR-001's "fixed-pitch 3/4 camera": pitch stays fixed, only distance changes, to be recorded in the ADR as an amendment, a locked-decision detail the owner approved through D-1042); (3) `tools/mapgen/dungeons.py`: boss rooms at least 11x9 with bosses at the north wall, re-export, theme budget checked (63 KB free); (4) a generic `MonsterDef.hit_radius` (cells) so melee range and skill range measure from the body's edge, server-side, with the client's target marker and damage-number offsets following the model's size; (5) an occlusion answer for tall bosses (short leash from content or a client fade: pick the cheaper).
- Impact: content (manifest, monsters, maps), client camera and offsets, server range checks (combat), map script, tests for dungeons; mobile budgets re-measured with a pulled-back camera (more in view).
- Risks: range changes affect balance tests for bosses; a pulled-back camera raises draw calls and shrinks UI-relative character size; map growth vs the 3 MB placeholder budget; scripted dungeon runs.
- Tests: hit radius in range checks, camera rule from content, dungeon map tests, budgets measured in boss rooms with five players.
- Done when: in a client, each boss stands at its ladder size in its room, fully visible with the party, and melee players stand at its edge, within ARCHITECTURE 9.
- Depends on: 1042 approved, 1020. Should run before 1036 so generated boss models are made for the real sizes.
- Size: L. Code review recommended (combat range rules).
**Open questions:** none
**Decisions:** Owner: "go 1043" (2026-12-20); runs after T-1024 and T-1041, before 1036/1039.
**Review code:** no
**Result:** Committed f0d3bce. Size ladder as manifest scales (human bosses 4.4 to 5.3 cells tall); zone kind camera with camera_distance_scale 1.8 or 2.0 (pitch fixed, ADR-001 amendment 1); dungeon plan 32x37 with boss rooms 11x9 or larger and 4-cell walls between room rows; MonsterDef.hit_radius (range = distance less radii; one cell for movement; server only); client fade for models taller than 2.5 cells. No restricted-area change. Checks by orchestrator: plain build 0 warnings, client build, 5977 passed / 154 skipped / 0 failed, validate and export check OK, screenshots viewed; agent ran e2e dungeon, queue, trial, duo, ui headless. 59 draw calls peak with five players in a boss room (desktop). Theme pack 21 KB left. Short of the design: the four non-human bosses stand lower than the ladder on placeholder models (Dragon 2.56 of 5.7); Leviathan body 3x3 not 7x3; Scope Creep does not grow; Leviathan room 12x9 not 15x9. Not verified: phones, a full boss fight with effects, real models. Follow-ups raised: rectangular bodies, size following status stacks, ring target marker for wide bodies, scripted party of five, stroll limit.

## 1044. Fix the package advisory that breaks a plain build (Microsoft.Bcl.Cryptography)
**Type:** implement
**Request:** Found while verifying T-1023 (2026-12-20): `dotnet build Game.sln` fails at restore with NU1903 (warnings are errors): advisory GHSA-jhxf-6qff-p2jg, high severity, on `Microsoft.Bcl.Cryptography` 10.0.2, pulled into `Game.Admin` (and so `Game.Tests`) through `Microsoft.AspNetCore.Authentication.OpenIdConnect` 10.0.15 -> `Microsoft.IdentityModel.*` 8.19.2. Not caused by any task; the advisory is newer than the last clean build. Runs now under the owner's standing instruction to proceed without approval prompts, because every later task needs a plain build.
**Assessment:**
- Approach: in `Directory.Packages.props` move to patched versions: bump `Microsoft.AspNetCore.Authentication.OpenIdConnect` to the latest 10.0.x (10.0.16 exists) and, if the flagged package is still resolved, pin `Microsoft.Bcl.Cryptography` to a patched 10.0.x through central transitive pinning or a direct reference in `Game.Admin`. Never switch the audit off or lower its severity in the repository.
- Impact: package versions only; the admin panel's sign-in code is untouched (`src/Game.Server/Admin/**` is not touched; `src/Game.Admin` only gets a package reference if needed).
- Risks: a patch-level bump of the sign-in middleware: run the admin panel tests.
- Done when: a plain `dotnet build Game.sln` restores and builds with 0 warnings, `dotnet list package --vulnerable --include-transitive` is clean, all tests pass.
- Size: S.
**Open questions:** none
**Decisions:** proceed (continuous mode); told the owner.
**Review code:** no
**Result:** done, commit 71fdaf3. Directory.Packages.props: OpenIdConnect 10.0.15 to 10.0.16, new pin Microsoft.Bcl.Cryptography 10.0.16; Game.Admin.csproj references it directly (comment says when it can go). Plain build 0 warnings, vulnerable list clean for all 10 projects, agent full run 5735 passed / 151 skipped / 0 failed, AdminPanel tests rerun by orchestrator 135 passed. Unverified: a real OpenID Connect sign-in. Note: the advisory also covers the .NET 10 runtime up to 10.0.15, so hosts need runtime 10.0.16.

## 1045. UI proposal: HUD and panels (skills, shop, bag) in the chibi corporate style
**Type:** design
**Request:** "another task - enhancement of the HUD, and all panels (skill, store, item box), create ui design proposal first" (2026-12-23)
**Assessment:**
- Understanding: today's UI is developer placeholder: grey text buttons in the screen corners (Chat, Quests, Skills, Bag, Options, Log out, UI 100%), plain HP/SP bars with text, six numbered hotbar squares, and every panel a dark translucent rectangle with text rows and no icons, frames or hierarchy (`client/Scene/Hud.cs` 2027 lines, `SkillPanel.cs`, `ShopPanel.cs`, `InventoryPanel.cs`, `StoragePanel.cs`; rules in ARCHITECTURE 7.4). It does not match the approved chibi hand-painted art (ADR-006) or the corporate parody (ADR-005).
- Screens to show (1280x720 landscape and a narrow phone, 19.5:9, with safe areas): (1) HUD: portrait with HP/SP/EXP, status icons, target frame with boss bar and phase cue, skill hotbar with cooldown and SP cost for thumbs, movement and attack area, minimap with channel and event markers, menu access, chat strip, quest tracker, notifications; (2) skill panel: job tree, levels, points, drag to hotbar; (3) shop: buy and sell, quantity, compare with worn gear, cannot-afford and full-bag states; (4) bag ("item box"): grid with icons, tabs, equipment slots with the character preview, item detail sheet, weight and pesos; storage shown as the bag's sibling. One shared component kit (panel frame, tabs, buttons, list row, item cell, tooltip sheet, confirmation) that the other eighteen panels can adopt later.
- States: empty, loading, disabled, error or refused, long names, large numbers, the 100% to 150% UI scale, colour-blind safe (never colour alone), touch targets at least 44 px (ARCHITECTURE 7.4 and STORE_COMPLIANCE).
- Alternatives to show: two visual directions (A: "office stationery" skin: paper, sticky notes, ID-card portrait, stamp buttons; B: clean flat with painted accents), and two HUD layouts (skills in a bottom-right arc for the right thumb against the bottom-centre bar of today).
- Done when: the owner can choose a direction and a HUD layout and say yes, no or change per screen, and the component list for the build is complete.
- Risks: mock-ups must stay inside the mobile budgets (UI node count about 1,400 today, draw calls, the 3 MB placeholder theme pack with 21 KB left, so textures need the new theme pack of T-1036 or nine-patch frames of a few KB).
- Size: M to L.
**Open questions:** (1) Does "item box" mean the bag, or the bag and storage? Recommended: both, drawn as siblings. (2) Only the HUD and these three panels in round 1, the other panels adopting the kit later? Recommended: yes.
**Decisions:** Owner: "go 1045" (2026-12-23), questions unanswered so the recommendations stand: item box = bag and storage as siblings; round 1 = HUD, skills, shop, bag and storage, other panels adopt the kit later.
**Design feedback:** APPROVED round 1 (owner: "approve 1045", 2026-12-23) with the recommendations: direction A office stationery; arc layout with an Attack button (floating stick as a later task); direct buy; Attack with no target picks the nearest monster in view; six skill slots; quick slots later; portrait is a still of the own character; 96 px icons in 1024 pages; the needs-data fields included in the build (skill SP cost and cooldown per level, item modifiers and weight in the bundle, boss flag and phase event), narrow.
**Result:** Round 1 drawn (2026-12-23): index.html, hud.html, skills.html, shop.html, bag.html, kit.html. Designer recommends direction A (office stationery), arc layout with an Attack button, direct buy. Needs data the client lacks today: skill SP cost and cooldown per level, item modifiers and weight in the bundle, a boss flag and phase event.

## 1046. Build the approved HUD and panel design
**Type:** implement
**Request:** Same message: the enhancement itself, after the proposal is approved.
**Assessment:**
- Understanding: apply the approved D-1045 design to the client.
- Approach: build the component kit once (a Godot theme resource and shared controls, textures by asset key from the theme manifest), then restyle the HUD, skill panel, shop and bag (and storage) on it; no change to what the server sends; display text through the existing text system; other panels pick up the theme where it is free.
- Impact: `client/Scene/Hud.cs` and the four panels, `client/Core/Ui*`, theme manifest and files, the `ui` layout matrix run (48 screen and scale combinations), UI tests; no server change expected.
- Risks: the `ui` run already takes about 560 s of 720 s; theme budget; every scripted run finds controls by name, so names must stay or the runs change with them; phone readability unverified without a device.
- Tests: layout matrix with 0 problems, client state tests, touch target and contrast checks, budgets measured.
- Done when: matches `.task-queue/designs/1045/index.html` in the approved option, within ARCHITECTURE 9.
- Depends on: 1045 approved. Best before or with T-1036 so the art and the UI share one theme pack.
- Size: L. Code review recommended only if input handling changes.
**Open questions:** none until the design is approved
**Decisions:** Design approved 2026-12-23: build .task-queue/designs/1045/ (index, hud, skills, shop, bag, kit), direction A, arc layout. Components per kit.html: Theme resource, PanelFrame, TabBar, ItemCell, ListRow, Stepper, DetailSheet, Tag/Stamp/Pips/CoinAmount, ProgressBar variants, Confirm, Tooltip sheet, MessageLine, SkillTree, EquipmentDoll; HUD pieces IdCard, StatusRow, TargetFrame, BossFrame, PartyBlock, TrackerNote, DtrChip, RiskChip, MinimapFrame, MenuSheet, ChatStrip, SkillSlot, SkillArc, AttackButton. Textures (one 1024 UI atlas, icon pages, one rounded open-licence font) go in a new game theme pack, not the full placeholder pack. Needs-data fields in scope, narrow Net and bundle changes listed line by line. Visual Done when: matches the mock-ups in direction A, arc. Out of scope: floating stick, quick slots, the other panels beyond what the shared theme gives for free. Owner: "go 1046" (2026-12-23): run here with generated textures (painted UI art and icons are a later art task); starts after T-1026 is committed.
**Review code:** no
**Result:** Committed d7fdad4 (2026-12-23). UI kit (client/Core/Ui/Kit, client/Scene/Kit), theme pack themes/office (93 ui keys, own 192 KB budget test), HUD (ID card, statuses, target and boss frame with phase notice, party, tracker, arc of six slots with Attack, Menu sheet), rebuilt skill panel, shop, bag, storage; bundle gained skill sp/currency cost, cooldown, cast times and item weight, limits, weapon attack, modifiers; wire gained phase (Net: 14 lines). Orchestrator run: builds 0 errors, 6464 passed / 154 skipped / 0 failed, validate default and office OK, export check up to date. Deviations: skill currency cost now in the bundle (two tests changed); placeholder budget test leaves out themes/office (limit unchanged); ui run limit 720 to 1500 s; no font added (none with an open licence on the machine); differences from the mock-ups listed in tasks/prompts/T-1046.md report (no tilt, dashed squares for empty slots, bag preview is the head still, shop title is Shop). Not verified: phones, PostgreSQL runs, a live boss, Attack on a live monster.

## 1047. 2D icon style sheet: items, equipment, skills, statuses, jobs, avatars
**Type:** design
**Request:** "can we also create 2d designs for the icon of the items , skills , equips, avatar (all that are not 3d assets)" (2026-12-23)
**Assessment:**
- Understanding: every 2D picture in the game is a generated 64 px placeholder today (`themes/default/icons/`: about 74 items including equipment, about 100 skills, 65 statuses, 14 jobs, guild emblems, outfits; made by `tools/themegen`). The approved UI (D-1045) shows icons at 96 px in cells and needs them to read at a glance and match the chibi art (ADR-006) and the parody (ADR-005).
- Screens to show in `.task-queue/designs/1047/`: the icon grammar (canvas 96 px, safe area, line weight, palette from ADR-006, background shape per category so an item, a skill, a status and a job never look alike, rarity or refine marks left to the UI); a sample of about 40 real icons drawn as SVG (about 12 items and supplies, 10 equipment over the ten slots, 10 skills over several jobs with active and passive, 6 statuses with buff and debuff shapes, the 14 job emblems or a subset, 2 guild emblems); each at 96, 64 and 32 px on light and dark cells; the same sample inside the approved bag, shop, skill panel and HUD status row. Avatars: the options for the portrait (a still of the own 3D character as approved in D-1045, against a drawn 2D bust per job and body).
- Alternatives: two rendering styles (A flat vector with a plum outline and two-tone shading, as in the D-1045 mock-ups; B soft painted look with gradients and highlights), and for avatars 3D still against drawn busts.
- Limits to state honestly: what is drawn here is vector art by code; a true hand-painted finish needs an artist or an image generator, and the sheet then serves as the brief and the prompts.
- Done when: the owner can choose a style and say yes, no or change per category, and the full icon list with a one-line brief per icon is complete for production.
- Size: M.
**Open questions:** (1) "avatar": keep the approved still of the own character, or drawn 2D portraits per job? Recommended: show both in the sheet and decide there. (2) Produce the final icons here as vector art, or use the sheet as a brief for an image tool or artist? Recommended: vector here for all, replaceable later by asset key.
**Decisions:** Owner (2026-12-23): "1. keep the approved 3d" (avatar stays the still of the own 3D character; no drawn 2D portraits, so the sheet shows no avatar alternative, only how the still is framed); "2. go reco" (final icons produced here as vector art, replaceable later by asset key).
**Design feedback:** APPROVED round 1 (owner: "approve 1047", 2026-12-23) with the recommendations: style A flat vector; equipment slot corner and status frame are part of the icon; no monster skill icons; 20 px job emblem on the HUD ID card; no stills in the party block yet.
**Result:** Round 1 drawn (2026-12-23): index, grammar, items, skills, jobs, in-ui, styles, list. 60 sample icons; production list 223 icons (39 items, 35 equipment, 64 skills, 64 statuses, 14 jobs, 4 emblems, 3 outfits); 36 monster skills have no icon key. Designer recommends style A flat vector; slot corner and status frame as part of the icon; no monster skill icons; 20 px job emblem on the HUD ID card; no stills in the party block yet.

## 1048. Produce the full 2D icon set in the approved style
**Type:** implement
**Request:** Same message: the icons themselves, after the style is approved.
**Assessment:**
- Understanding: replace the placeholder icons with the approved style: 223 icons (39 items, 35 equipment, 64 skills, 64 statuses, 14 jobs, 4 emblems, 3 outfits). The 36 monster skills get no icon.
- Approach: one icon per content id by asset key, drawn as SVG sources kept in the repository and rendered to PNG pages for the game's own theme pack (the new pack that T-1046 creates; the placeholder pack is full and keeps its placeholders); a script that renders, packs the 1024 atlas pages and checks that every icon key in content has a picture; no content or code ids change.
- Impact: the game theme pack and its manifest, a render script under `tools/`, theme tests (every key resolved, budget of the new pack); no server change.
- Risks: about 250 drawings is a lot of hand-written vector art, quality will vary and each needs a look; memory of icon pages on phones unmeasured; names and pictures must stay original (no brand logos).
- Tests: every `icon.*` key in content resolves in the game pack, atlas size and count, pictures differ from each other (no duplicates by hash).
- Done when: every item, equipment, skill, status and job shows its own icon in the client, matching `.task-queue/designs/1047/index.html` style A (grammar.html for the rules, list.html for the production list): slot corner on equipment, frame on statuses, 20 px job emblem on the HUD ID card; within ARCHITECTURE 9. Drawn in four batches, each looked at before the next: items and equipment 74, skills 64, statuses 64, jobs, emblems and outfits 21.
- Depends on: 1047 approved; 1046 (the game theme pack and the 96 px cells).
- Size: L.
**Open questions:** none
**Decisions:** Owner: "go 1048" (2026-12-23); starts once T-1046 is committed. Owner withdrew the go on 2026-12-23 ("dont go 1048 and 1049"): do not run until a new go.
**Review code:** no
**Result:**

## 1049. Background music: a track list by map and the tracks for the game theme
**Type:** implement
**Request:** "can we create a task related to background music while playing, or is it already included?"
**Assessment:**
- Understanding: music playback is already built (ARCHITECTURE 7.8): a map names its music by `music_asset_key`, the client streams it and crossfades on every map change, and the player has a music volume. What is missing is the music itself: 2 placeholder tracks (`music.map.starter_meadow` on 6 maps, `music.map.thistle_hollow` on 2) and 8 of 16 maps with none. T-1039 lists music only as an open question, recommended "effects only first".
- Approach: (1) a track list: about 6 to 8 looping tracks shared by map kind (plaza and hub, office floors, commute and skywalk, field, dungeon, boss room, war, rest area), each with a one-line brief in the game's comedic office tone; (2) every map gets a `music_asset_key`; (3) the tracks go into the game theme pack as OGG loops within the documented music limits (THEMES.md: -18 LUFS, 1536 KB a loop); (4) where the tracks come from is the owner's choice. No new playback code expected; boss or battle music that changes during a fight is out of scope (it needs a new event-to-music rule).
- Impact: `content/maps/*.yaml`, the game theme manifest and audio files, theme tests; no server or Net change.
- Risks: install size (8 loops at the limit is about 12 MB; ARCHITECTURE 9 budget to be checked); licence of each track must allow commercial use and be recorded in `licences.json`; AI music services cost money and their terms vary; the 3D and sound AI back-ends in this repo refuse `music.*` keys, so a music tool is separate.
- Tests: every map's music key resolves in the game theme; format, loudness, length and size checks; a map run that confirms the crossfade on warp.
- Done when: every map plays a fitting loop in the client from the game theme, within budget.
- Depends on: the game theme pack (T-1046 creates it). Size: M.
**Open questions:**
1. Source of the tracks. Recommended: free CC0 loops first (no cost, no account), replaceable later by key; AI-generated or commissioned music as a later swap.
2. How many tracks. Recommended: 8 by map kind, not one per map.
**Decisions:** Owner: "Go 1049" (2026-12-23) with the recommendations: free CC0 loops first, replaceable later by key; 8 tracks by map kind. Each download is asked first (name, source, size). Runs after T-1046 and T-1048. Owner withdrew the go on 2026-12-23 ("dont go 1048 and 1049"): do not run until a new go.
**Review code:** no
**Result:**

## 1050. Staff tools for vending stalls and channels (admin API and panel)
**Type:** implement
**Request:** "add staff tools task for stalls and channels"
**Assessment:**
- Understanding: stalls (T-1024) and channels (T-1025) have no staff view or command. A stall stays open after logout, so today staff can only kick or ban its owner; a channel's load is visible only as map instances on the Status page. The owner's request is the explicit instruction the restricted areas need: this task touches `src/Game.Server/Admin/**`, and `Net/**` where the gateway holds stalls (`Gateway.EndOfflineStall`, `PlayersHeld`).
- Approach: extend the existing mechanism, no second one: new commands in the server's command table (`AdminCommands`, `WorldCommands`; role table at `GET /admin/v1/commands`), read endpoints in `AdminApi`, pages in `src/Game.Admin` by the pattern of ADMIN_PANEL.md 4 (fields in `CommandForms.Known`, an `ActionLink` button, required reason, confirmation, audit row). Stalls: a Stalls page (open stalls of the picked world: owner, map, channel, title, item count, online or offline) and a stall's detail (items, prices, proceeds held), linked from the character page; command `close_stall` (role `gm`): closes the stall, items and held proceeds stay with the owner, nothing is deleted. Channels: a Channels section on the Server page (each channelled map: channel number, players, limit, tick time); the character page shows the character's map and channel; command `move_character_channel` (role `gm`) through the same switch rules players use, staff refusals in words. Closing a whole channel is left out (see questions).
- Impact: Admin/** (commands, API, status source), a narrow Net/** change to close a stall from a command (listed line by line in the report), `src/Game.Admin` pages and forms, `docs/ADMIN_API.md`, `docs/ADMIN_PANEL.md`, VOCABULARY if a command term is added. No migration expected: stalls are in the `quests` document.
- Risks: a stall's title is player text (personal data rules of the panel: never copied into a reason or log); closing a stall during a purchase must stay atomic (hard rule 10); the read endpoints must not load every character from the database on each refresh (list from memory only: stalls that are open now); privileged area, so a code review is recommended.
- Tests: role checks for each command (refused below `gm`, audited when run); close during a purchase leaves items and currency consistent; closing an offline stall; the list and detail endpoints (paging, world scope of T-821); a move refused when the target channel is full or the character is in a fight; panel page tests like `PanelPageTests`.
- Done when: a `gm` can see open stalls and close one, see each channel's load and move a character, each with a reason, a confirmation and an audit row; `support` sees the pages but not the buttons; documents updated.
- Depends on: 1024, 1025 (done). Independent of 1046, 1048, 1049 except that it must not run alongside a task editing the same files. Size: M-L.
- Code review: recommended (privileged API, item and currency safety).
**Open questions:**
1. Trade tracing (a list of a stall's past sales to spot currency passing): include? Recommended: not now; it needs a saved sales log, which is a new table and a migration. Own task before launch.
2. Close a whole channel (move everyone out): include? Recommended: no; moving one character and the existing maintenance switch cover it until real load shows a need.
**Decisions:** Owner asked for the task ("add staff tools task for stalls and channels", 2026-12-23), gave "go 1050" and withdrew it the same day ("sorry dont go"). No go: do not run until a new one.
**Review code:** no
**Result:**

## 1051. ADR-008: what the game sells and what it never sells
**Type:** implement
**Request:** "i agree with all your suggestion, can you add those tasks for me?" (2026-12-23), agreeing to: sell looks and convenience, never power; cosmetics plus a season pass first, a subscription second, rewarded ads for non-payers; no paid power, no loot boxes; first step a design task for the shop and pass screens plus an ADR on what is and is not sold.
**Assessment:**
- Understanding: fix the monetization rules in writing before any code, so later tasks cannot drift into paid power.
- Approach: `docs/decisions/ADR-008-monetization.md`: sold = cosmetics, a season pass with cosmetic rewards, a subscription with convenience perks, convenience purchases, optional rewarded ads; never sold = stats, gear with modifiers, refine success, EXP or drop rates, random paid draws. Premium currency is account-bound, never tradable, never in a stall or trade (stalls and trades move ordinary currency between accounts). The server grants everything; the client never decides a purchase (rules 1, 11). Add a content-validation rule idea for later tasks: a premium catalogue entry may not grant an item with modifiers. Update `docs/STORE_COMPLIANCE.md` section 5 with what a paid game must add (rating, data safety answers, refunds, purchase data kept) and ARCHITECTURE 13 roadmap. Documents only, no code.
- Risks: tax, business registration and consumer law in the Philippines are outside what this can settle: the ADR lists them as the owner's questions for an accountant or lawyer.
- Done when: the ADR and the compliance notes are in, and each later task cites the ADR's rule numbers.
- Size: S.
**Open questions:** none
**Decisions:**
**Review code:** no
**Result:**

## 1052. Premium shop, season pass and subscription screens
**Type:** design
**Request:** "i agree with all your suggestion, can you add those tasks for me?" (2026-12-23), agreeing to: sell looks and convenience, never power; cosmetics plus a season pass first, a subscription second, rewarded ads for non-payers; no paid power, no loot boxes; first step a design task for the shop and pass screens plus an ADR on what is and is not sold.
**Assessment:**
- Understanding: show the buying screens before they are built, in the approved UI (D-1045 direction A, office stationery) with the D-1047 icons.
- Screens and states: premium shop (categories, an outfit's preview on the own 3D character, price, owned, not enough currency, confirm, bought); buy-currency sheet (store price tiers, pending, failed, restored); season pass (free and paid lanes, levels, claim, locked, season end, buy the pass); subscription (perks list, active until, expired, manage at the store); the rewarded-ad offer (optional, daily cap reached); where the entry points sit on the HUD and Menu sheet. Alternatives to show: pass as its own screen or a tab of the daily track; currency shown on the HUD or only in the shop.
- Must match: `.task-queue/designs/1045/` (kit, shop, bag) and `.task-queue/designs/1047/`.
- Done when: the owner can decide the layout, the entry points, the names ("Performance Review", "HMO Plan") and what a purchase confirmation says; store rules shown on the mock-up (price from the store, restore purchases, no pressure timers).
- Depends on: 1051 (the rules), 1046 (the kit as built). Size: M.
**Open questions:** none
**Decisions:**
**Design feedback:**
**Result:**

## 1053. Premium currency and purchase ledger (server)
**Type:** implement
**Request:** "i agree with all your suggestion, can you add those tasks for me?" (2026-12-23), agreeing to: sell looks and convenience, never power; cosmetics plus a season pass first, a subscription second, rewarded ads for non-payers; no paid power, no loot boxes; first step a design task for the shop and pass screens plus an ADR on what is and is not sold.
**Assessment:**
- Understanding: an account-level balance of a paid currency with a record of every grant and spend that cannot be edited, as the base for every sale.
- Approach: a new account-level store beside `PostgresPersonalStorageStore` (a balance row and an append-only ledger: who, what, amount, reason, order id, time), a server wallet service used through the event bus, idempotent grants by order id (the same order never pays twice), spend and grant in one transaction with what is bought (rule 10). The currency has no item form: it cannot be traded, dropped, stalled or mailed. Admin API: read an account's balance and ledger; a `gm`/`admin` grant and revoke command with a reason (refunds and support). Client: read-only balance in the bundle of the session.
- Impact: `src/Game.Server/Persistence/**` with a migration and `src/Game.Server/Admin/**` (both restricted: the owner's request for this task is the explicit instruction), `Net/**` for one balance message, `balance.yaml`, VOCABULARY, ADMIN_API.md, STORE_COMPLIANCE.md (purchase data stored, kept after account deletion as the law requires: to be decided in 1051).
- Risks: money-like data: a double grant or a lost spend is a real loss; needs PostgreSQL tests, which are skipped on this machine's default run.
- Tests: idempotent grant, concurrent spends never go below zero, spend and delivery are atomic, ledger rows are append-only, role checks on the admin commands. Separation from player trading (owner, 2026-12-23): tests that the premium currency cannot enter a trade, a stall, a drop, guild or personal storage, or any message that moves ordinary currency.
- Done when: a test order grants once, a purchase spends and delivers atomically, and staff can read the ledger.
- Depends on: 1051. Size: L. Code review: recommended (money, migration, restricted areas).
**Open questions:** none
**Decisions:**
**Review code:** no
**Result:**

## 1054. Store billing: Google Play and Apple purchases checked by the server
**Type:** implement
**Request:** "i agree with all your suggestion, can you add those tasks for me?" (2026-12-23), agreeing to: sell looks and convenience, never power; cosmetics plus a season pass first, a subscription second, rewarded ads for non-payers; no paid power, no loot boxes; first step a design task for the shop and pass screens plus an ADR on what is and is not sold.
**Assessment:**
- Understanding: real-money purchases of premium currency (and later the pass and subscription) through the stores, which both stores require for digital goods.
- Approach: the client starts a store purchase and sends only the receipt or purchase token as an intent; the server verifies it with the store's server API, grants through the 1053 ledger by order id, then acknowledges or consumes it. Product ids and what each grants live in content (no prices or grants in code). Restore purchases, pending purchases, refunds and chargebacks (store notifications revoke through the ledger). A Godot billing plugin for Android and StoreKit for iOS: which plugin and its licence to be checked in the task. A fake verifier for local and tests; no real store call in tests.
- Impact: client purchase flow, `Net/**` (purchase intent and result), a server verifier with the store credentials read from the environment, MOBILE_BUILD.md, STORE_COMPLIANCE.md.
- Risks: cannot be finished or verified without the owner's store accounts and test products; iOS needs a Mac to build; stores take 15 to 30 percent; store review rules.
- Done when: a sandbox purchase on a test device grants currency once, a refund revokes it, and a forged receipt is refused.
- Depends on: 1053. Size: L. Code review: recommended.
**Open questions:**
1. Store accounts: the owner creates the Google Play developer account and the Apple developer account (both paid), the test products, and sets the server credentials as environment variables. Recommended: Android first, iOS when a Mac is available.
2. Price tiers. Recommended: decide in D-1052.
**Decisions:**
**Review code:** no
**Result:**

## 1055. Cosmetic shop: outfits and looks bought with premium currency
**Type:** implement
**Request:** "i agree with all your suggestion, can you add those tasks for me?" (2026-12-23), agreeing to: sell looks and convenience, never power; cosmetics plus a season pass first, a subscription second, rewarded ads for non-payers; no paid power, no loot boxes; first step a design task for the shop and pass screens plus an ADR on what is and is not sold.
**Assessment:**
- Understanding: the first thing to sell: looks. The wardrobe exists (`OutfitDef`, `src/Game.Server/World/Outfits`, `WardrobePanel`); what is missing is a catalogue priced in premium currency and the buying.
- Approach: extend the existing shop mechanism, no second one: a currency field on `ShopDef` entries (or a `premium_shop.` definition if the shop service cannot carry it) listing outfits and other looks; a buy intent that spends through the 1053 ledger and unlocks the outfit atomically; content validation refuses a premium entry that grants anything with modifiers (ADR-008). Panel built from D-1052 with the kit. A handful of original office-parody outfits as content; real models wait for T-1036, so placeholders by variant until then.
- Impact: `Game.Shared` definitions and schema, content, server shop and outfit code, client panel, VOCABULARY.
- Tests: buy unlocks once, not enough currency refused, owned refused, the validation rule, golden values for prices.
- Done when: a character buys an outfit with premium currency and wears it; matches the approved D-1052 screen.
- Depends on: 1052 approved, 1053. Size: M-L.
**Open questions:** none
**Decisions:**
**Review code:** no
**Result:**

## 1056. Season pass ("Performance Review") on the track system
**Type:** implement
**Request:** "i agree with all your suggestion, can you add those tasks for me?" (2026-12-23), agreeing to: sell looks and convenience, never power; cosmetics plus a season pass first, a subscription second, rewarded ads for non-payers; no paid power, no loot boxes; first step a design task for the shop and pass screens plus an ADR on what is and is not sold.
**Assessment:**
- Understanding: a monthly track with a free lane and a paid lane of cosmetic rewards.
- Approach: build on `TrackDef` and `src/Game.Server/World/Tracks` (the daily track of T-1016) and the schedule of `ScheduleDef`/`LiveEventDef`: a season = a track with a start and end, two reward lanes, the paid lane unlocked by an entitlement bought through the 1053 ledger. Paid-lane rewards are cosmetics and premium currency only (ADR-008); no levels for sale at first. Season end closes claims after a grace period.
- Impact: track definitions and schema, content for one sample season, server track code, client panel from D-1052, VOCABULARY.
- Tests: lanes and claims, entitlement bought mid-season grants earlier paid levels, season roll-over, nothing with modifiers in the paid lane.
- Done when: a sample season runs start to end in tests and in the client, matching D-1052.
- Depends on: 1052 approved, 1053. Size: M-L.
**Open questions:** none
**Decisions:**
**Review code:** no
**Result:**

## 1057. Subscription ("HMO Plan"): convenience perks while active
**Type:** implement
**Request:** "i agree with all your suggestion, can you add those tasks for me?" (2026-12-23), agreeing to: sell looks and convenience, never power; cosmetics plus a season pass first, a subscription second, rewarded ads for non-payers; no paid power, no loot boxes; first step a design task for the shop and pass screens plus an ADR on what is and is not sold.
**Assessment:**
- Understanding: a monthly store subscription that gives comfort, not power: more personal storage entries, more stall slots, longer offline stall time.
- Approach: an account entitlement with an end time, set by the verified store subscription of 1054 (renewal, lapse, refund by store notification); perks are data (`balance.yaml`: a perk set by entitlement id) read where the limits are checked today (`storage`, `vending`). On lapse nothing is deleted: items over the limit can be taken out but not added.
- Impact: entitlement store (Persistence, restricted), limits in storage and vending, client status from D-1052.
- Risks: subscription rules of both stores (clear price, cancel at the store); a perk must never be a stat.
- Tests: perks on and off by time, lapse with storage over the limit, renewal, refund.
- Done when: an active test subscription raises the limits and a lapsed one lowers them without loss.
- Depends on: 1052 approved, 1054. Size: M.
**Open questions:** none
**Decisions:**
**Review code:** no
**Result:**

## 1058. Convenience purchases: storage pages, character slots, name and appearance change
**Type:** implement
**Request:** "i agree with all your suggestion, can you add those tasks for me?" (2026-12-23), agreeing to: sell looks and convenience, never power; cosmetics plus a season pass first, a subscription second, rewarded ads for non-payers; no paid power, no loot boxes; first step a design task for the shop and pass screens plus an ADR on what is and is not sold.
**Assessment:**
- Understanding: small one-off purchases with premium currency.
- Approach: account unlocks bought through the 1053 ledger: extra personal storage entries, extra character slots (today `max_slots: 3` in `balance.yaml`), a name-change token (through the existing name rules and moderation checks) and an appearance-change token (through `AppearanceDef` and the creation panel). Each is a catalogue entry in content with its limit.
- Impact: account data (Persistence, restricted), creation and storage limits, client entries in the premium shop.
- Tests: each unlock applies once and to the right limit, the maximum is enforced, a name change keeps the name rules and leaves an audit row.
- Done when: each of the four can be bought and takes effect.
- Depends on: 1053 (and 1055 for the shop panel it sits in). Size: M.
**Open questions:** none
**Decisions:**
**Review code:** no
**Result:**

## 1059. Rewarded ads: an optional, capped bonus
**Type:** implement
**Request:** "i agree with all your suggestion, can you add those tasks for me?" (2026-12-23), agreeing to: sell looks and convenience, never power; cosmetics plus a season pass first, a subscription second, rewarded ads for non-payers; no paid power, no loot boxes; first step a design task for the shop and pass screens plus an ADR on what is and is not sold.
**Assessment:**
- Understanding: a way for players who never pay to contribute: they choose to watch an ad for a small bonus.
- Approach: the ad network's server-to-server reward callback grants the bonus on the server (the client's word is never trusted); a daily cap and the bonus are data; the bonus is cosmetic currency or a small non-combat comfort, never power (ADR-008). An ad SDK plugin for Godot Android and iOS: which one and its licence to be checked in the task.
- Impact: client SDK, a server callback endpoint (`Net/**`, restricted), STORE_COMPLIANCE.md: an ad SDK collects device identifiers, which changes the "Not collected" answers, the data safety form, the privacy text and the consent prompts (and age rules).
- Risks: privacy and consent duties; SDK size and start-up time against ARCHITECTURE 9; ads in a game rated for young players are restricted.
- Done when: a test ad grants the capped bonus once through the server callback.
- Depends on: 1051. Size: M.
**Open questions:**
1. Ad network and account (the owner creates it). Recommended: decide after the first players arrive; build this last.
**Decisions:**
**Review code:** no
**Result:**

## 1060. Compliance for a paid game: store forms, privacy text, refunds, purchase data
**Type:** implement
**Request:** "including these items (What it would take to build); create tasks for these" (2026-12-23). The four items: store purchases checked by the server (T-1054); a premium currency with an audited record (T-1053); compliance (this task); premium currency kept apart from player trading (T-1051 rule, T-1053 tests).
**Assessment:**
- Understanding: the game collects no payments or purchase data today (`docs/STORE_COMPLIANCE.md` "Not collected"). Selling changes what is stored, what the stores must be told, and what staff must be able to do.
- Approach: (1) STORE_COMPLIANCE.md: purchase records in section 2 (what, why, how long; kept after account deletion where the law requires, without the rest of the account), new Google Play data safety answers and Apple privacy labels, the rating questionnaire answers for in-app purchases; (2) the account data export and deletion (section 6, the panel's Complete on a request) include or keep purchase records as decided; (3) refunds: a staff procedure in ADMIN_PANEL.md using the 1053 revoke command and the stores' refund notifications of 1054; (4) in the client: a purchase terms and privacy link on the buy sheet, "restore purchases", the price always shown from the store; (5) a checklist in FORKING.md of what the owner must do outside the code: business registration, tax on digital sales, store merchant and tax forms, consumer-law refund terms. No legal advice: the checklist says which questions go to an accountant or lawyer.
- Impact: documents, the export and deletion code (`Persistence/**` and `Admin/**`, restricted: the owner's request is the explicit instruction), small client texts.
- Tests: an export contains purchase records; a deletion keeps only what the document says is kept; the terms link and restore button exist on the buy sheet.
- Done when: the compliance documents describe the paid game as built, export and deletion handle purchase data, and the owner has the outside-the-code checklist.
- Depends on: 1051, 1053, 1054. Size: M.
**Open questions:** none
**Decisions:**
**Review code:** no
**Result:**

## Standing instructions
- Owner, 2026-12-23: "when all tasks are done , commit and push to current branch including the handover". Applies once T-1046 is verified and committed (1048, 1049, 1050 have no go; 1036 and 1039 wait on the owner). The handover goes into git as `docs/HANDOVER.md`. Push to `origin extend/job-based-mmorpg`, no force, nothing to `main`.
- Owner, same day: "Commit them too": the design mock-ups (`.task-queue/designs/`) and the queue file are committed with the handover (copies under `docs/handover/`: `HANDOVER.md`, `task-queue.md`, `designs/`), handover paths adjusted. Check the copies for secrets and personal data before committing. `.task-queue/shots` is not included.
