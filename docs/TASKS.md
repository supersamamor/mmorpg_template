# Task Tracker

Single source of truth for all AI-assisted work. **No vibecoding without a task row here.**
Each task has a prompt file in `tasks/prompts/` — paste it into the assigned agent as-is.

## Status legend
| Status        | Meaning                                                        |
|---------------|----------------------------------------------------------------|
| `Backlog`     | Identified, prompt not written yet                             |
| `Ready`       | Prompt written — can start once every dependency is `Done`     |
| `In Progress` | An agent is working on it (one task per agent at a time)       |
| `Review`      | Agent finished; human/reviewer agent checking                  |
| `Done`        | Merged; build + tests + `validate` green                       |
| `Blocked`     | Waiting on a decision or another task (say why in Notes)       |

## Model selection guide
| Tier | Agent / Model | Use for |
|------|---------------|---------|
| **A — Architect** | Claude Code · Claude Opus 5.5 | Core abstractions, math-heavy systems, netcode, persistence, anything in CLAUDE.md "restricted areas" |
| **B — Builder** | Claude Code · Claude Sonnet 5.5 | Well-specified systems, CLI tools, loaders, tests, refactors |
| **C — Content** | Claude Code · Claude Haiku 5.5 | Bulk YAML content against existing schemas, boilerplate, docs touch-ups |
| **R — Reviewer** | Codex (default model) | Independent review of Tier A work — a different vendor isn't anchored on the author's reasoning |

Rule of thumb: if a bug in it would be silent (balance, concurrency, dupes) → Tier A + Tier R review.

## Phase 0 — Contracts

| ID | Task | Agent | Model | Prompt | Depends on | Status | Notes |
|----|------|-------|-------|--------|------------|--------|-------|
| T-001 | Solution skeleton & build config | Claude Code | Sonnet 5.5 | [T-001](../tasks/prompts/T-001.md) | — | Review | |
| T-002 | Definition records (Game.Shared) | Claude Code | Opus 5.5 | [T-002](../tasks/prompts/T-002.md) | T-001 | Review | Core contract — review carefully |
| T-003 | JSON Schema generation (`schema` CLI) | Claude Code | Sonnet 5.5 | [T-003](../tasks/prompts/T-003.md) | T-002 | Review | |
| T-004 | Sample content set (YAML) | Claude Code | Sonnet 5.5 | [T-004](../tasks/prompts/T-004.md) | T-003 | Review | Original names only |
| T-005 | Mobile export spike (Godot .NET → Android + iOS) | Claude Code | Opus 5.5 | [T-005](../tasks/prompts/T-005.md) | T-001 | In Progress | Engine go/no-go (ADR-001). iOS half needs a Mac |
| T-006 | Update prereqs script for 3D mobile (Blender, Android SDK/JDK, Git LFS + `.gitattributes`) | Claude Code | Sonnet 5.5 | [T-006](../tasks/prompts/T-006.md) | — | Review | Drop Tiled/Pixelorama; edits the script only, never runs it |
| T-007 | Prereqs script: Android SDK licences + pinned packages via `sdkmanager` | Claude Code | Sonnet 5.5 | [T-007](../tasks/prompts/T-007.md) | T-006 | Review | ADR-002 #75 |

## Phase 1 — Headless simulation

| ID | Task | Agent | Model | Prompt | Depends on | Status | Notes |
|----|------|-------|-------|--------|------------|--------|-------|
| T-101 | YAML loader + typed registries | Claude Code | Sonnet 5.5 | [T-101](../tasks/prompts/T-101.md) | T-004 | Review | |
| T-102 | Cross-reference validator + `validate` CLI | Claude Code | Sonnet 5.5 | [T-102](../tasks/prompts/T-102.md) | T-101 | Review | |
| T-103 | Formula evaluator (sandboxed, whitelisted vars) | Claude Code | Opus 5.5 | [T-103](../tasks/prompts/T-103.md) | T-101 | Review | |
| T-104 | Stat / modifier pipeline | Claude Code | Opus 5.5 | [T-104](../tasks/prompts/T-104.md) | T-103 | Review | |
| T-105 | Leveling, EXP tables, stat & skill points | Claude Code | Sonnet 5.5 | [T-105](../tasks/prompts/T-105.md) | T-104, T-109 | Review | |
| T-106 | Combat resolution (hit/crit/element/damage) | Claude Code | Opus 5.5 | [T-106](../tasks/prompts/T-106.md) | T-104, T-109 | Review | |
| T-107 | Golden-value tests + `stats` balance report | Claude Code | Sonnet 5.5 | [T-107](../tasks/prompts/T-107.md) | T-105, T-106 | Review | |
| T-108 | Independent review of Phase 0–1 | Codex | default | [T-108](../tasks/prompts/T-108.md) | T-107 | Ready | Findings → new tasks |
| T-109 | Balance constants (`BalanceDef` + `balance.yaml`) | Claude Code | Sonnet 5.5 | [T-109](../tasks/prompts/T-109.md) | T-103 | Review | Added: T-105/T-106 need it |
| T-110 | Tooling guardrails: CI workflow, banned-API + AOT analyzers on `Game.Shared`, schema-checked `validate`, `[Formula]` marker | Claude Code | Sonnet 5.5 | [T-110](../tasks/prompts/T-110.md) | T-102, T-103, T-107, T-209 | Review | ADR-002 #2–9, 17, 19, 23 |
| T-111 | Vocabulary + content hygiene: `zeny` → `currency` (original name), drop `MapEntered`, start-job and reach-cell checks, Twin Strike level 1 | Claude Code | Sonnet 5.5 | [T-111](../tasks/prompts/T-111.md) | T-302, T-110 | Review | Starts after T-302 and T-110 merge; ADR-002 #11–22, 29 |
| T-112 | Naming cleanup: `job.novice` → `job.wanderer`, neutral `job.swordsman` examples; robust `BannedSymbolsTests` | Claude Code | Sonnet 5.5 | [T-112](../tasks/prompts/T-112.md) | T-111 | Review | ADR-002 #103–105 |

## Phase 2 — World slice

| ID | Task | Agent | Model | Prompt | Depends on | Status | Notes |
|----|------|-------|-------|--------|------------|--------|-------|
| T-201 | Map grid loader (`.grid.json` + MapDef: collision, spawns, warps) | Claude Code | Sonnet 5.5 | [T-201](../tasks/prompts/T-201.md) | T-101, T-102 | Review | Defines the grid format T-208 must export |
| T-202 | Tick loop + map instances + event bus | Claude Code | Opus 5.5 | [T-202](../tasks/prompts/T-202.md) | T-201 | Review | Tier R review recommended (concurrency) |
| T-203 | A* pathfinding + 8-direction grid movement, LOS | Claude Code | Sonnet 5.5 | [T-203](../tasks/prompts/T-203.md) | T-201 | Review | Pure `Game.Shared`; wired in by T-212 |
| T-212 | Movement system: `MoveTo` intent → path → grid mover in the tick loop | Claude Code | Sonnet 5.5 | [T-212](../tasks/prompts/T-212.md) | T-202, T-203 | Review | |
| T-204 | AOI grid + delta snapshots | Claude Code | Opus 5.5 | [T-204](../tasks/prompts/T-204.md) | T-202, T-212 | Review | Adds tick phase 5; Tier R review recommended |
| T-205 | WebSocket gateway (`wss`) + message contracts | Claude Code | Opus 5.5 | [T-205](../tasks/prompts/T-205.md) | T-204 | Review | Restricted `Net/**` — approved by owner; Tier R review required |
| T-209 | Client content bundle (`export-client`) + content hash check | Claude Code | Sonnet 5.5 | [T-209](../tasks/prompts/T-209.md) | T-205 | Review | `Net/**` only for the hash check — approved by owner |
| T-210 | Mobile session lifecycle: background, grace period, resume token | Claude Code | Opus 5.5 | [T-210](../tasks/prompts/T-210.md) | T-205, T-209 | Review | Restricted `Net/**` — approved by owner; Tier R review required |
| T-213 | Server boot + tick hygiene: shared content boot (with audio checks), Windows high-res tick timer, tick p50/p99 stats, AOI crowd + Ctrl+C tests | Claude Code | Sonnet 5.5 | [T-213](../tasks/prompts/T-213.md) | T-302, T-110 | Review | ADR-002 #47–52 |
| T-214 | Gateway hardening: resume-token ack, grace cap, load test, permessage-deflate if it pays | Claude Code | Opus 5.5 | [T-214](../tasks/prompts/T-214.md) | T-210, T-307 | Review | Restricted `Net/**` — **approved by owner 2026-11-02**; ADR-002 #55–59 |
| T-215 | AOI crowd cap: `aoi.max_visible` per observer, nearest first, always-visible target/attackers, hysteresis | Claude Code | Opus 5.5 | [T-215](../tasks/prompts/T-215.md) | T-204, T-214 | Review | ADR-002 #108 |
| T-206 | Godot 3D client: bundle, connect + resume, map from grid, camera, tap to move/attack, interpolation, minimum combat display | Claude Code | Opus 5.5 | [T-206](../tasks/prompts/T-206.md) | T-005, T-209, T-210, T-307 | Review | Started before the T-005 phone test (ADR-002 #112) |
| T-207 | Theme mounting + asset manifest loader, generated placeholder pack | Claude Code | Sonnet 5.5 | [T-207](../tasks/prompts/T-207.md) | T-206 | Review | ADR-002 #31 |
| T-216 | Client build hardening: refuse `ws://` outside debug, strip the APK, CI export job, live `bye` tests | Claude Code | Sonnet 5.5 | [T-216](../tasks/prompts/T-216.md) | T-206 | Review | ADR-002 #64, #122 |
| T-217 | AOI cap fairness: reserved slots by kind, own loot first, chasing monsters visible | Claude Code | Opus 5.5 | [T-217](../tasks/prompts/T-217.md) | T-215 | Review | ADR-002 #113, #121 |
| T-208 | Map authoring plugin: bake walkability, markers, grid export, staleness check, authored sample maps | Claude Code | Opus 5.5 | [T-208](../tasks/prompts/T-208.md) | T-201, T-207 | Review | |
| T-211 | Touch input + mobile UI shell: safe area, scaling, gestures, hotbar seam | Claude Code | Sonnet 5.5 | [T-211](../tasks/prompts/T-211.md) | T-206, T-207 | Review | ADR-002 #120 |
| T-218 | Client robustness: root-cause the headless exit crash with model preload; validator check for manifest `fallbacks` | Claude Code | Opus 5.5 | [T-218](../tasks/prompts/T-218.md) | T-207 | Review | ADR-002 #133, #135 |
| T-219 | Phase 2 leftovers: terrain-aware tap picking, theme-chain key checks, `MapGridFile` comment, `export-maps -Check` in CI | Claude Code | Sonnet 5.5 | [T-219](../tasks/prompts/T-219.md) | T-208, T-218 | Review | ADR-002 #142, #143, #145, #146 |
| T-220 | Phase 3 leftovers: crowd draw calls under 100, release-export guard in `run-e2e.ps1`, scripted hill tap, audio key chain | Claude Code | Opus 5.5 | [T-220](../tasks/prompts/T-220.md) | T-219, T-303, T-305 | Review | ADR-002 #148, #149, #155, #163 |
| T-221 | Godot tooling hangs: one bounded, retried helper for import and export, bounded harness waits, root cause of the import and export-exit hangs | Claude Code | Opus 5.5 | [T-221](../tasks/prompts/T-221.md) | T-218, T-220 | Review | ADR-002 #163, #176, #190 |
| T-222 | Storybook toon rendering (ADR-003): toon material, near-only outlines, lighting and haze, toon placeholders | Claude Code | Opus 5.5 | [T-222](../tasks/prompts/T-222.md) | T-403, T-405, T-501, T-502 | Review | Starts when T-502 and T-405 are merged (shared client and themegen files); ADR-003 |
| T-223 | Quiet test runs: `BannedSymbolsTests` starts `dotnet build` with `CreateNoWindow`, so no Windows Terminal window pops up on the desktop | Lead | Opus 5.5 | — | T-104 | Review | Lead fix on the user's request; ADR-002 #270 |
| T-224 | Theme kit for forks: theme contract (`docs/THEMES.md`), manifest variants (tint, scale), import tool from a mapping file, fork guide (`docs/FORKING.md`); tested on a generated synthetic pack | Claude Code | Opus 5.5 | [T-224](../tasks/prompts/T-224.md) | T-405, T-222, T-407 | Review | Template keeps the placeholder theme; no downloads |
| T-226 | Safe process cleanup: the client scripts stop a child process only if it was created after its parent, so a reused process id can never hit an unrelated process | Lead | Opus 5.5 | — | T-221 | Review | Found by T-702; ADR-002 #301 |

## Phase 3 — Combat loop

| ID | Task | Agent | Model | Prompt | Depends on | Status | Notes |
|----|------|-------|-------|--------|------------|--------|-------|
| T-301 | Monster spawns, respawn, data-driven AI | Claude Code | Opus 5.5 | [T-301](../tasks/prompts/T-301.md) | T-201, T-204, T-212 | Review | Server-side; started before Phase 2 client work because that waits on T-005 |
| T-304 | Audio data: sound keys, theme `audio.defaults` / `audio.events`, validation | Claude Code | Sonnet 5.5 | [T-304](../tasks/prompts/T-304.md) | T-102, T-209 | Review | Data only; client audio system is T-305 |
| T-302 | Auto-attack, death, EXP distribution, drops | Claude Code | Opus 5.5 | [T-302](../tasks/prompts/T-302.md) | T-105, T-106, T-301 | Review | Server world only; wire side (attack messages, HP and ground items in views) is a follow-up in `Net/**` |
| T-307 | Combat over the wire: attack/respawn messages, HP fraction + dead flag + ground items in views, hits batch, own EXP/HP | Claude Code | Opus 5.5 | [T-307](../tasks/prompts/T-307.md) | T-302, T-205, T-204 | Review | Restricted `Net/**` — **approved by owner 2026-11-02**; ADR-002 #60 |
| T-308 | Combat + AI polish: HP/SP regen, heal on return, corpse time, only players trigger warps | Claude Code | Sonnet 5.5 | [T-308](../tasks/prompts/T-308.md) | T-302 | Review | Starts after T-302 merges; ADR-002 #37–39 |
| T-303 | Combat presentation: attack and hit timing, damage numbers, hit and death effects, target HP bar, level-up flash | Claude Code | Sonnet 5.5 | [T-303](../tasks/prompts/T-303.md) | T-207, T-211, T-307 | Review | ADR-002 #139 |
| T-305 | Client audio: theme resolution and fallback, music crossfade, voice pool and cooldowns, buses and volume settings, mobile background / silent switch / audio focus | Claude Code | Sonnet 5.5 | [T-305](../tasks/prompts/T-305.md) | T-207, T-304 | Review | Proven by a debug trace until T-306 sounds exist |
| T-309 | Early-game balance: a new character beats a Gel Slime without spending points; pinned matchups + seeded duel sim | Claude Code | Sonnet 5.5 | [T-309](../tasks/prompts/T-309.md) | T-307, T-112 | Review | Found by the T-307 smoke test; ADR-002 #99 |

## Phase 4 — Items

| ID | Task | Agent | Model | Prompt | Depends on | Status | Notes |
|----|------|-------|-------|--------|------------|--------|-------|
| T-401 | Inventory, equip slots, weight: pick up, use, equip, unequip, drop; own-inventory messages; HUD inventory panel | Claude Code | Opus 5.5 | [T-401](../tasks/prompts/T-401.md) | T-302, T-307, T-211, T-305 | Review | Touches `Net/**` for the item messages only (approved by the user 2026-11-15); ADR-002 #160 |
| T-402 | Cards and refining: socket cards, refine with data-driven chances and failure outcomes, bag panel | Claude Code | Sonnet 5.5 | [T-402](../tasks/prompts/T-402.md) | T-401 | Review | Touches `Net/**` for the two item messages only (approved by the user 2026-11-16) |
| T-403 | Worn equipment on 3D characters: attach points, skinned meshes, weapon-type clips | Claude Code | Sonnet 5.5 | [T-403](../tasks/prompts/T-403.md) | T-401, T-207 | Review | ADR-002 #164, #170, #173 |
| T-404 | Early balance with weapons, skills and stat points: Rock Beetle, Thornback Boar, Thistle Hollow, time to level 10; job-change weapon rule; reset item drops | Claude Code | Sonnet 5.5 | [T-404](../tasks/prompts/T-404.md) | T-309, T-401, T-501, T-502, T-503 | Review | ADR-002 #117, #175, #219, #235 |
| T-405 | Equipment manifest validation, preloading worn visuals, placeholder weapon shapes by type, LFS pointer message | Claude Code | Sonnet 5.5 | [T-405](../tasks/prompts/T-405.md) | T-403, T-501 | Review | ADR-002 #181, #182, #208 |
| T-406 | Load-proof tests (gateway reader first), stats re-post on status changes, reset item icons, stats and quest panels in the layout check, toon leftovers | Claude Code | Sonnet 5.5 | [T-406](../tasks/prompts/T-406.md) | T-222, T-503, T-602 | Review | Restricted `Net/**`: test seam and stats re-post only (standing approval 2026-11-18); ADR-002 #232–236, #252, #266, #267, #269 |
| T-407 | Thistle Hollow monsters: 2–3 original monsters with toon placeholders, spawns, tuned to 50–80% with `stats --duel` | Claude Code | Sonnet 5.5 | [T-407](../tasks/prompts/T-407.md) | T-404, T-222 | Review | ADR-002 #249 |
| T-408 | Small-phone HUD layout (left column vs the Skills hotbar), tracker cap test, the last load-sensitive gateway tests | Claude Code | Sonnet 5.5 | [T-408](../tasks/prompts/T-408.md) | T-406 | Review | ADR-002 #280, #282 |

## Phase 5 — Skills & statuses

| ID | Task | Agent | Model | Prompt | Depends on | Status | Notes |
|----|------|-------|-------|--------|------------|--------|-------|
| T-501 | Effect runner + statuses: every effect type, status apply/stack/tick/expire, consumables, monster skills, statuses on the wire and client | Claude Code | Opus 5.5 | [T-501](../tasks/prompts/T-501.md) | T-401, T-402, T-303, T-309 | Review | Touches `Net/**` for status fields only (approved by the user 2026-11-17); ADR-002 #118, #171 |
| T-502 | Player skills: learning, skill trees, job change, casting, cooldowns, passives, allied summons, cast bars | Claude Code | Sonnet 5.5 | [T-502](../tasks/prompts/T-502.md) | T-501 | Review | Touches `Net/**` for skill, job and cast messages only (approved by the user 2026-11-18); ADR-002 #204, #205 |
| T-503 | Stat allocation (raise_stat, stats panel) and respec items: reset_stats / reset_skills effects, data-driven rules | Claude Code | Sonnet 5.5 | [T-503](../tasks/prompts/T-503.md) | T-501, T-502 | Review | Touches `Net/**` for raise_stat and own stat fields only (standing approval 2026-11-18) |

## Phase 6 — NPCs & quests

| ID | Task | Agent | Model | Prompt | Depends on | Status | Notes |
|----|------|-------|-------|--------|------------|--------|-------|
| T-601 | NPCs in the world, dialogue graphs, conditions and actions, NPC services (save point, refine decision, resets) | Claude Code | Sonnet 5.5 | [T-601](../tasks/prompts/T-601.md) | T-501, T-502, T-503, T-222 | Review | Touches `Net/**` for talk and dialogue messages only (standing approval 2026-11-18); ADR-002 #187, #202, #234 |
| T-602 | Quest state machine on the event bus: objectives, turn-in, atomic rewards, currency balance, quest conditions in dialogue, quest log and tracker, the Warden path | Claude Code | Opus 5.5 | [T-602](../tasks/prompts/T-602.md) | T-601, T-404 | Review | Touches `Net/**` for quest messages and the currency field only (standing approval 2026-11-18); ADR-002 #211, #212, #253 |
| T-603 | Shop NPC service: buy and sell for currency in one inventory transaction, shops as data, merchant NPC, shop panel | Claude Code | Sonnet 5.5 | [T-603](../tasks/prompts/T-603.md) | T-601, T-602 | Review | Touches `Net/**` for shop intents and the shop message only (standing approval 2026-11-18); ADR-002 #251, #268 |
| T-604 | Quest autopilot, server: plays a player's ticked quests in sequence (travel, hunt, gather, walk, talk, turn in) through the same intents and rules as manual play | Claude Code | Opus 5.5 | [T-604](../tasks/prompts/T-604.md) | T-502, T-601, T-602, T-701 | Review | Restricted `Net/**`, limited scope approved by owner 2026-11-25 |
| T-605 | Quest autopilot, client: an autopilot tick per quest in the log, run order, start and stop, an on/off indicator with the current action on the HUD, pause and end reasons | Claude Code | Sonnet 5.5 | [T-605](../tasks/prompts/T-605.md) | T-604 | Review | No restricted area |

## Phase 7 — Persistence & accounts

| ID | Task | Agent | Model | Prompt | Depends on | Status | Notes |
|----|------|-------|-------|--------|------------|--------|-------|
| T-701 | Accounts, login and character slots: EF Core + PostgreSQL base, account endpoints, sessions, sign-in and character-select screens | Claude Code | Opus 5.5 | [T-701](../tasks/prompts/T-701.md) | T-210, T-214, T-704 | Review | Restricted `Net/**` and `Persistence/**`, limited scope approved by owner 2026-11-25 |
| T-702 | Saving characters: whole state in one versioned transaction, loaded before entering the world, crash-safe items between characters | Claude Code | Opus 5.5 | [T-702](../tasks/prompts/T-702.md) | T-701, T-604 | Review | Restricted `Persistence/**` and `Net/**`, limited scope; owner's go-ahead 2026-11-25 |
| T-704 | Appearance definitions: `appearance.yaml` (gender male/female, skin, faces, hair) + validation | Claude Code | Sonnet 5.5 | [T-704](../tasks/prompts/T-704.md) | T-102, T-209 | Review | Data only, started early; server flow is T-705 |
| T-705 | Appearance on the server: checked at creation, stored with the character, sent in snapshots | Claude Code | Sonnet 5.5 | [T-705](../tasks/prompts/T-705.md) | T-701, T-702, T-704 | Review | Restricted `Persistence/**` and `Net/**`, the scope in the prompt only (owner's instructions of 2026-11-25) |
| T-706 | Character creation screen with rotating 3D preview, and drawing appearance in the world | Claude Code | Opus 5.5 | [T-706](../tasks/prompts/T-706.md) | T-206, T-207, T-222, T-403, T-405, T-705 | Review | No restricted area |
| T-710 | Account leftovers: password change, a session that ends closes its game, `character_in_use` across servers, a failed `ui` run restores preferences, flaky tests, docs of the `saving` and `appearance` runs | Claude Code | Sonnet 5.5 | [T-710](../tasks/prompts/T-710.md) | T-701, T-702, T-706 | Review | Restricted `Net/**` and `Persistence/**` scopes in the prompt's header; ADR-002 #289, #300, #316 |
| T-703 | Store compliance: account deletion in the app with a waiting time, erasing, privacy disclosures (no Sign in with Apple: no other third-party login) | Claude Code | Opus 5.5 | [T-703](../tasks/prompts/T-703.md) | T-701, T-702, T-705, T-710 | Review | Restricted `Persistence/**` scope in the prompt's header; Opus instead of Sonnet: erasing data under concurrency |
| T-708 | Cosmetic wardrobe: outfits as data that change only the look, owned outfits saved with the character, a wardrobe panel, others see them; two placeholder outfits | Claude Code | Opus 5.5 | [T-708](../tasks/prompts/T-708.md) | T-403, T-405, T-702, T-703, T-705, T-706 | Review | Restricted `Net/**` and `Persistence/**` scopes in the prompt's header |
| T-807 | Local play on one PC: the server in a container behind a compose profile, a Windows game build, one script to start and stop it | Claude Code | Sonnet 5.5 | [T-807](../tasks/prompts/T-807.md) | T-213, T-216, T-701, T-702, T-708 | Review | Moved up by the owner on 2026-11-26; restricted `Net/**` only for a listen option, if needed |
| T-804 | Admin API in the server: a private listener, service credential and staff roles, admin commands through the tick, append-only audit log, status and lookup reads, kick | Claude Code | Opus 5.5 | [T-804](../tasks/prompts/T-804.md) | T-213, T-214, T-701, T-702, T-703, T-710 | Review | Restricted `Admin/**` (new), `Persistence/**` and `Net/**` scopes in the prompt's header |
| T-806 | Moderation and support: ban, mute, item and currency fixes, unstick, announcements, maintenance, the support queue for deletion and export | Claude Code | Opus 5.5 | [T-806](../tasks/prompts/T-806.md) | T-702, T-703, T-804 | Review | Restricted `Admin/**`, `Persistence/**` and `Net/**` scopes in the prompt's header; Opus instead of Sonnet: item changes against saves |
| T-805 | Staff web panel `Game.Admin`: OIDC sign-in and roles, status, player lookup, audit search, commands by role | Claude Code | Sonnet 5.5 | [T-805](../tasks/prompts/T-805.md) | T-804 | Review | Built beside T-806; no restricted area |
| T-711 | Textured characters in one draw call: merge parts by image content, the artist rule and its checks, job models loaded only when needed | Claude Code | Opus 5.5 | [T-711](../tasks/prompts/T-711.md) | T-405, T-706, T-708 | Review | Built beside T-805 and T-806; client only |
| T-901 | Chat: map and whisper channels, a seam for party and guild channels, mute check (T-806), rate limit, blocking, reports for staff | Claude Code | Opus 5.5 | [T-901](../tasks/prompts/T-901.md) | T-701, T-806 | Review | Restricted `Net/**`, `Persistence/**` and `Admin/**` scopes in the prompt's header; Opus instead of Sonnet: restricted areas and stored reports |
| T-902 | Party: invite, leave, leader, members' HP and place, EXP share formula, quest kill credit via the event bus, party chat through T-901's seam | Claude Code | Opus 5.5 | [T-902](../tasks/prompts/T-902.md) | T-901 | Review | Restricted `content/formulas.yaml` (new party expressions only) and `Net/**` scopes in the prompt's header |
| T-903 | Player trade: ask, two-step lock and confirm, atomic swap on the tick, both saves land together, dupe-safe (rule 10) | Claude Code | Opus 5.5 | [T-903](../tasks/prompts/T-903.md) | T-702, T-902 | Review | Restricted `Net/**` and, only if T-702's save links cannot do it, `Persistence/**` scopes in the prompt's header |
| T-904 | Guilds: found, invite, ranks with permissions, notice, guild chat through T-901's seam, emblem from the theme's set, erased with the account | Claude Code | Opus 5.5 | [T-904](../tasks/prompts/T-904.md) | T-901, T-902, T-703 | Review | Restricted `Persistence/**` (one migration) and `Net/**` scopes in the prompt's header |
| T-905 | Guild storage: deposit and withdraw by rank, atomic with the character's save, move log, dupe-safe (rule 10) | Claude Code | Opus 5.5 | [T-905](../tasks/prompts/T-905.md) | T-903, T-904 | Review | Restricted `Persistence/**` (one migration) and `Net/**` scopes in the prompt's header |
| T-809 | Staff panel pages for moderation, support, server and chat reports (ADR-002 rows 387 (1), 412 (1)) | Claude Code | Sonnet 5.5 | [T-809](../tasks/prompts/T-809.md) | T-805, T-806, T-901 | Review | Built beside T-905; `src/Game.Admin` only |
| T-801 | Content hot-reload in development (whole set validated, swapped between ticks) and a local schema-driven content editor | Claude Code | Opus 5.5 | [T-801](../tasks/prompts/T-801.md) | T-805, T-807 | Review | One `Net/**` message (bundle changed) in the prompt's header; Opus instead of Sonnet: swapping content under a live world |
| T-810 | Guild rank editor in the panel and live storage refresh for members with it open (ADR-002 rows 469 (5), 487 (1)) | Claude Code | Sonnet 5.5 | [T-810](../tasks/prompts/T-810.md) | T-904, T-905 | Review | Built beside T-801 and T-808; one narrow `Net/**` scope in the prompt's header |
| T-811 | Auto-battle: the server fights monsters near where it was started, using the skill bar, as a second mode of the quest autopilot | Claude Code | Opus 5.5 | [T-811](../tasks/prompts/T-811.md) | T-604, T-605 | Review | The owner's request of 2026-11-28; one narrow `Net/**` scope in the prompt's header |
| T-812 | Minimap: a picture made at map export, the player, party, warps, NPCs and what is in view; collapsible corner map and a full map, within the HUD budget | Claude Code | Opus 5.5 | [T-812](../tasks/prompts/T-812.md) | T-208, T-902, T-811 | Review | The owner's request of 2026-11-28 (reverses ADR-002 row 428); starts after T-811 is merged, both change the HUD |
| T-813 | Sound generation pipeline for T-306: a prompt sheet for every audio key, AI back-ends (local AudioGen, a hosted API by environment key, a placeholder), post-processing, licence records, a review page | Claude Code | Sonnet 5.5 | [T-813](../tasks/prompts/T-813.md) | T-305, T-224 | Review | The owner's request of 2026-11-28; tools and theme audio only; the owner installs models or sets keys and picks the final sounds. ADR-002 #540–#547; the test run with the database is still owed (#547) |
| T-814 | Digits and underscores in character names (and so guild names): content only, `characters.name_letters` and `name_separators` | Claude Code | Opus 5.5 | [T-814](../tasks/prompts/T-814.md) | T-701, T-112 | Review | The owner's request of 2026-11-28; done in the lead session |
| T-815 | Drag to rearrange the skill bar: swap or move skills between slots, the order kept per character on the device (autopilot follows it) | Claude Code | Opus 5.5 | [T-815](../tasks/prompts/T-815.md) | T-502, T-811, T-812 | Review | The owner's request of 2026-11-28; client only; starts after T-812 is merged (both change the HUD) |
| T-816 | Drag a skill from the Skills panel onto the bar, and take one off (ADR-002 row 567 (1)) | Claude Code | Opus 5.5 | [T-816](../tasks/prompts/T-816.md) | T-502, T-815 | Review | The owner's "continue with other features" of 2026-11-30; client only |
| T-817 | Party-aware auto-battle: party members near each other share targets and help each other (ADR-002 row 527 (1)) | Claude Code | Opus 5.5 | [T-817](../tasks/prompts/T-817.md) | T-811, T-902 | Review | The owner's "continue with other features" of 2026-11-30; server autopilot, content `auto_battle` |
| T-818 | Personal storage: a bank opened at an NPC, items and currency, atomic moves (ADR-002 row 487 (4)) | Claude Code | Opus 5.5 | [T-818](../tasks/prompts/T-818.md) | T-603, T-702, T-905 | Review | The owner's "continue with other features" of 2026-11-30; restricted `Persistence/**` and `Net/**` scope set by the lead |
| T-819 | Worlds on the server: `--world-*` options, the `worlds` list (`GET /account/worlds`), characters and guilds per world, `bye wrong_world`, one character in play across worlds, the live player limit hook (ADR-004) | Claude Code | Opus 5.5 | [T-819](../tasks/prompts/T-819.md) | T-214, T-701, T-702, T-710, T-818, T-904 | Review | The owner's server select request of 2026-11-30; restricted `Persistence/**` and `Net/**` scope in the prompt's header |
| T-820 | Server select screen: pick a world after sign-in, its characters and creation, connect to its address (ADR-004) | Claude Code | Opus 5.5 | [T-820](../tasks/prompts/T-820.md) | T-819, T-701, T-706, T-216 | Review | Client only; can run beside T-821 after T-819 |
| T-821 | Staff per world: scoped roles (a GM for some worlds), a world picker in the panel, live player limit and open/close for logins and new characters (ADR-004) | Claude Code | Opus 5.5 | [T-821](../tasks/prompts/T-821.md) | T-819, T-804, T-805, T-806 | Review | The owner's "assign different GM per server" of 2026-11-30; restricted `Admin/**`, `Persistence/**` and `Net/**` scope in the prompt's header |
| T-822 | Local play with two worlds: `play-local.ps1 -Worlds 2`, the panel for both, a scoped sample GM (ADR-004) | Claude Code | Sonnet 5.5 | [T-822](../tasks/prompts/T-822.md) | T-807, T-819, T-820, T-821 | Review | Last of the four |
| T-823 | The `guild` e2e run: the leader's last leave hits the guild rate limit about half the time (ADR-002 row 633) | Claude Code | Sonnet 5.5 | [T-823](../tasks/prompts/T-823.md) | T-904, T-905, T-819 | Review | Found by T-819's verification; e2e script only |
| T-824 | A world whose row was taken by another process stops taking logins and shows `row_lost` in the admin status (ADR-002 rows 632, 651) | Claude Code | Sonnet 5.5 | [T-824](../tasks/prompts/T-824.md) | T-819, T-821 | Review | Found by T-819 and T-821; narrow `Admin/**` scope (status) set by the lead |
| T-825 | The `party_battle` e2e run: the ally stalls four cells from the leader by the slimes (ADR-002 row 654) | Claude Code | Sonnet 5.5 | [T-825](../tasks/prompts/T-825.md) | T-817 | Review | Found by T-821's verification; e2e script only |
| T-826 | The Windows game build's fingerprint read single files with `-Recurse`, so Windows PowerShell 5.1 scanned every worktree and stopped at a broken `client	hemes` junction | Claude Code | Opus 5.5 | [T-826](../tasks/prompts/T-826.md) | T-807 | Review | Found restarting local play with `-Worlds 2`; done in the lead session |
| T-827 | The `party` e2e run: the leader sometimes gets twice the expected EXP (ADR-002 rows 712, 713) | Claude Code | Sonnet 5.5 | [T-827](../tasks/prompts/T-827.md) | T-902 | Review | Found by T-825's verification; e2e script only |
| T-808 | Flaky tests: the password-change and deletion sign-in races, the saving link test, the trade class clean-up, the admin kick test (ADR-002 rows 450, 470, 488, 497) | Claude Code | Opus 5.5 | [T-808](../tasks/prompts/T-808.md) | T-701, T-703, T-710, T-804, T-903 | Review | Restricted `Persistence/**`: only `PostgresAccountStore.TryAddSessionAsync`, `TryChangePasswordAsync` and `RunAsync`, if the race is real |

## Phase 10 - Game extension (corporate parody)

Branch `extend/job-based-mmorpg` only: the template extended into a job-based game. Engine tasks add generic primitives; the jobs' skills come later as YAML.

| ID | Task | Agent | Model | Prompt | Depends on | Status | Notes |
|----|------|-------|-------|--------|------------|--------|-------|
| T-1001 | Combat stats and damage options: bonus stats (`crit_damage`, `damage_dealt`, `damage_taken`, `heal_power`, `heal_taken`, `skill_range`), `damage` options (`ignore_def`, `always_crit`, `true_damage`), situation formula variables (`hp_percent`, `t_hp_percent`, `distance`, `carried_weight`) | Claude Code | Fable 5.2 | [T-1001](../tasks/prompts/T-1001.md) | T-501, T-502 | Review | First of nine engine tasks; no restricted area (`content/formulas.yaml` not edited); the reference client bundle re-exported because its stat list grew |
| T-1002 | Shields, immunity, damage redirect, cheat death: one damage intake between a resolved hit and HP, and the status fields `absorb`, `immune`, `redirect` / `redirect_range`, `on_lethal` / `lethal_cooldown_ms`, `on_struck` / `struck_range`; hit results `immune`, `absorbed`, `redirected`; events `DamageAbsorbed`, `DamageRedirected`, `DeathPrevented` | Claude Code | Fable 5.2 | [T-1002](../tasks/prompts/T-1002.md) | T-501, T-1001 | Review | Second of nine engine tasks; no restricted area (nothing in `Net/**`: the wire's `hits` already carry any result term); no content, no client UI (the client shows the three new results as a plain hit of 0 until its own task) |
| T-1003 | Status rules: break on damage, interrupt, limited dispel, consume stacks, leech: the status field `breaks_on_damage` (end reason `broken`), the effect `interrupt` (events `InterruptRequested`, `SkillInterrupted`), `remove_status` options `debuff` and `max_count`, `stacks_of` with the formula variables `stacks` / `t_stacks` on `damage`, `heal` and `restore_sp`, and `leech_hp` / `leech_sp` on `damage` | Claude Code | Fable 5.2 | [T-1003](../tasks/prompts/T-1003.md) | T-501, T-502, T-1001, T-1002 | Review | Third of nine engine tasks; no restricted area (nothing in `Net/**`: an interrupted cast uses the existing `cast_ends` result `interrupted`); no content, no client UI; a tether or beam lasts its duration (no channel that breaks on movement) |
| T-1004 | Threat and taunt: the effect `taunt` (`duration_ms`; event `TauntRequested`; aggro reasons `taunted`, `threat`, `taunt_ended`), the monster field `ai.taunt_resist`, the bonus stat `threat` and a per-monster threat table in the monster AI | Claude Code | Fable 5.2 | [T-1004](../tasks/prompts/T-1004.md) | T-301, T-501, T-1001, T-1003 | Review | Fourth of nine engine tasks; no restricted area (nothing in `Net/**`: aggro reasons and the taunt stay on the server); no content, no client UI; without threat and taunts the AI behaves exactly as before; the reference client bundle re-exported because its stat list grew (`threat`); players and players' summons cannot be taunted (v1) |
| T-1005 | Forced movement: pull and relative blink: the effect `pull` (`cells`; event `Pulled`), `teleport` with `mode` `behind_target` or `away` (`cells`), the monster field `immovable`, and the safe-zone rule for forced moves | Claude Code | Fable 5.2 | [T-1005](../tasks/prompts/T-1005.md) | T-501, T-1004 | Review | Fifth of nine engine tasks; no restricted area (nothing in `Net/**`: the client sees a pull and a blink as the cell change it already shows for a knockback and a teleport); no content, no client UI or animation; `immovable` is server only (the client bundle is unchanged); a decoy is `summon`, already there; a `knockback` now also leaves a player in a safe zone where it is when the mover is of the other side |
| T-1006 | Triggers (procs) and cooldown / cost / cast modifiers: `triggers` on passive skills and statuses (`on`, `chance`, `cooldown_ms`, `target`, `stacks_of`, `effects`; trigger events and targets; events `TriggerFired`, `TriggerRunStarted`, `TriggerRunEnded`), a trigger system fed from the event bus, the effect `reduce_cooldown`, `damage` option `amount`, the formula variables `event_amount` / `event_sp_cost`, the bonus stats `cooldown_mod` and `sp_cost_mod`, and the `balance.yaml` blocks `triggers` and `skills` | Claude Code | Fable 5.2 | [T-1006](../tasks/prompts/T-1006.md) | T-501, T-502, T-902, T-1001, T-1003 | Review | Sixth of nine engine tasks; no restricted area (nothing in `Net/**`: a shortened cooldown uses the existing `cooldown` message, and one cut to nothing is sent as 1 ms); no content skills, no client UI; triggers are server only (the client bundle's skills and statuses are unchanged); the reference client bundle re-exported because its stat list grew (`cooldown_mod`, `sp_cost_mod`); `boss_phase` is reserved (nothing raises it yet) and there is no "wave cleared" event; a trigger's effects run two ticks after its event; internal trigger cooldowns are per map instance and not saved |
| T-1007 | Auras: `auras` on passive skills and statuses (`side`, `radius`, `status_id`, `only_debuffed`; aura sides `party` and `enemies`), an aura system that works out coverage on a cadence, statuses held without a timer (`StatusSet.Hold`, `EffectRunner.Hold` / `Release`; status end reason `aura_ended`; events `AuraCovered`, `AuraUncovered`), and the `balance.yaml` block `auras` | Claude Code | Fable 5.2 | [T-1007](../tasks/prompts/T-1007.md) | T-501, T-902, T-1001, T-1006 | Review | Seventh of nine engine tasks; no restricted area (nothing in `Net/**`: a held status goes out through the existing status view, its time left clamped as before); no content skills, no client UI (a client shows a held status with the longest timer the wire carries until a UI task hides it); auras are server only (the client bundle is unchanged, not re-exported); a monster's `party` aura covers itself only and summons are not covered (v1); `damage_taken` on an enemy counts for every attacker, not only the bearer's party; an `enemies` aura walks the instance's entities per refresh (there is no shared spatial index); coverage changes are felt up to `refresh_ticks` + 1 ticks later |

## Backlog (prompts written when the previous phase is Done)

| ID | Phase | Task | Agent | Model | Status |
|----|-------|------|-------|-------|--------|
| T-306 | 3 | Default theme sound pack: music, ambience, combat, UI and event sounds (CC0 libraries, AI audio or a sound designer). T-813's `tools/soundgen` makes effects and ambience from the theme's sound sheet (music needs another tool); the owner checks each licence before publishing (THEMES.md §5) | Human / sound designer | — | Backlog |
| T-225 | 2 | AI asset pipeline for forks (after T-224): scripts drive a 3D generation API (Meshy, Tripo or Rodin; key from an environment variable, never committed) from an approved brief, then cleanup in headless Blender, rigging or scripted motion, import through the T-224 tool, and an in-game review loop (scripted runs, screenshots at the game camera next to existing art, ThemeCheck and §9 budgets) that adjusts scale, tint, outline and pose for consistency, retrying within a set credit limit. Art is generated in a fork only | Claude Code | Opus 5.5 | Backlog |
| T-707 | 7 | Appearance art: 2 genders, skin tones, faces, hairstyles in the chosen art style (art direction: ADR-003, storybook toon) | Human / artist | — | Backlog |
| T-709 | 7 | Cosmetics store: Apple and Google in-app purchases with receipts checked on the server (never trusted from the client), grants outfits from T-708 atomically, refunds revoke, store compliance; the template ships the hook and a sandbox setup, no real products or keys (needs T-701, T-702, T-703, T-708; restricted `Net/**` and `Persistence/**`) | Claude Code | Opus 5.5 | Backlog |
| T-802 | 8 | Mobile build pipeline (Android AAB, iOS on macOS CI, TestFlight / Play internal) | Claude Code | Sonnet 5.5 | Backlog |
| T-803 | 8 | On-device performance capture vs ARCHITECTURE §9 budgets | Claude Code | Sonnet 5.5 | Backlog |

## Workflow
1. Pick the lowest-ID `Ready` task whose dependencies are `Done`. Set it `In Progress`.
2. Paste the prompt file into the assigned agent with the assigned model.
3. Agent finishes → status `Review`. Check the acceptance criteria yourself.
4. Green build + tests + `validate` → `Done`, commit as `T-xxx: <task>`.
5. Anything discovered mid-task becomes a **new row**, not scope creep in the current one.
6. Changing an agent/model for a task? Update the row and note why.
