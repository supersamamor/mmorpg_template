# Handover: icons, music, staff tools, 3D models, sound, and earning money (T-1036 to T-1060)

Written 2026-12-23 for the move to another laptop. Branch `extend/job-based-mmorpg`.
The full record of every task is `docs/handover/task-queue.md` (a copy of the working queue file); this page is the short version for the tasks below. The approved design mock-ups are in `docs/handover/designs/`: open an `index.html` in a browser.

## Where things stand

| # | Task | State | Needs |
|---|---|---|---|
| D-1047 | 2D icon style sheet | Approved, round 1 | Nothing. It is the input for T-1048 |
| T-1048 | Produce the full 2D icon set | Assessed. Go given, then withdrawn | A new `go 1048`; T-1046 committed first |
| T-1049 | Background music | Assessed. Go given, then withdrawn | A new `go 1049`; T-1046 committed first; a yes per download |
| T-1050 | Staff tools for stalls and channels | Assessed. Go given, then withdrawn | A new `go 1050` |
| T-1036 | Meshy AI 3D models into a game theme pack | Waiting on the owner, never started | Account, API key, credit cap, then a go |
| T-1039 | Sound effects with an AI sound generator | Waiting on the owner, never started | Service, API key, credit cap, then a go |
| T-1051 to T-1060 | Earning money: rules, screens, premium currency, store billing, cosmetic shop, season pass, subscription, convenience purchases, rewarded ads, compliance | Assessed, no go given | A go per task; store and ad accounts for T-1054 and T-1059 |

Nothing has been built for any of these implement tasks. No file in the repository was changed for them.

## Before starting on the other laptop

1. Clone the repository and check out `extend/job-based-mmorpg`. T-1046 (the HUD and panels, with the theme pack `themes/office`) is committed as `d7fdad4`, so everything that depended on it can start.
2. Put the queue back where the task-queue skill looks for it: copy `docs/handover/task-queue.md` to `.task-queue/extend-job-based-mmorpg.md` and `docs/handover/designs/` to `.task-queue/designs/`. Add `/.task-queue/` to `.git/info/exclude`. The working copy stays out of git; this folder is the snapshot of 2026-12-23.
3. Set up the tools: on Windows `setup-prereqs.ps1`; on Ubuntu see "Working on Ubuntu" below.
4. Run `/task-queue`, then give the go for the task you want.

## D-1047. Icon style sheet (approved)

- **Mock-ups:** `docs/handover/designs/1047/index.html` (start here), `grammar.html` (the drawing rules), `items.html`, `skills.html`, `jobs.html`, `in-ui.html` (icons inside the approved HUD and panels), `styles.html` (the alternatives), `list.html` (the production list).
- **Approved choices:**
  - Style A, flat vector.
  - Equipment icons carry a slot corner; status icons carry a frame. Both are part of the icon.
  - Monster skills get no icon (36 of them have no icon key).
  - A 20 px job emblem on the HUD ID card.
  - No character stills in the party block yet.
- **Owner decisions made earlier:** the avatar stays the still of the player's own 3D character (no drawn 2D portraits); the final icons are produced as vector art, replaceable later by asset key.

## T-1048. Produce the full 2D icon set

- **Scope:** 223 icons: 39 items, 35 equipment, 64 skills, 64 statuses, 14 jobs, 4 emblems, 3 outfits.
- **How:** one icon per content id by asset key, drawn as SVG sources kept in the repository and rendered to PNG atlas pages (1024) for the game theme pack. A script under `tools/` renders, packs and checks that every icon key in content has a picture. No content or code ids change. The placeholder theme keeps its placeholders (it has 7.8 KB of its 3 MB budget left; never weaken that budget test).
- **Batches, each looked at before the next:** items and equipment (74), skills (64), statuses (64), jobs, emblems and outfits (21).
- **Tests:** every `icon.*` key in content resolves in the game pack; atlas size and count; no two icons identical by hash.
- **Done when:** every item, equipment, skill, status and job shows its own icon in the client, matching style A of the D-1047 sheet, within the mobile budgets of ARCHITECTURE 9.
- **Risks:** 223 hand-written drawings vary in quality, so each batch needs a look; memory of the icon pages on phones is unmeasured; pictures must be original (no brand logos).
- **Depends on:** D-1047 approved (done), T-1046 committed. Size: L.

## T-1049. Background music

- **What exists:** playback is built (ARCHITECTURE 7.8). A map names its track by `music_asset_key`; the client streams it, crossfades on every map change, and the player has a music volume. Only 2 placeholder tracks exist (`music.map.starter_meadow` on 6 maps, `music.map.thistle_hollow` on 2), and 8 of the 16 maps have none.
- **Scope:** about 8 looping tracks by map kind (plaza and hub, office floors, commute and skywalk, field, dungeon, boss room, war, rest area); every map gets a `music_asset_key`; the files go into the game theme pack as OGG loops within the limits in `docs/THEMES.md` (-18 LUFS, 1536 KB a loop).
- **Decisions already taken (they came with the withdrawn go, confirm again when you give a new one):** free CC0 loops first, replaceable later by key; 8 tracks by map kind, not one per map.
- **Stops for the owner:** every download is asked first with the file name, source and size. Each track's licence is recorded in the pack's `licences.json`.
- **Out of scope:** music that changes during a fight (it needs a new rule from an event to a track).
- **Tests:** every map's music key resolves in the game theme; format, loudness, length and size checks; a map run that confirms the crossfade on a warp.
- **Risks:** install size (8 loops at the limit is about 12 MB; check against ARCHITECTURE 9).
- **Related:** T-1039 (sound effects) is a separate task still waiting on an account and API key; the AI back-ends in this repository refuse `music.*` keys.
- **Depends on:** T-1046 committed. Size: M.

## T-1050. Staff tools for vending stalls and channels

- **Why:** stalls (T-1024) and channels (T-1025) have no staff view or command. A stall stays open after its owner logs out, so staff can only kick or ban the owner.
- **Restricted areas:** this task changes `src/Game.Server/Admin/**` and a small part of `src/Game.Server/Net/**` (closing a stall from a command; `Gateway.EndOfflineStall`). The owner's request for this task is the explicit instruction CLAUDE.md asks for. The report must list the `Net/**` changes line by line.
- **Scope:**
  - Stalls page: open stalls of the picked world (owner, map, channel, title, item count, online or offline), with a detail view (items, prices, held proceeds), linked from the character page.
  - Command `close_stall` (role `gm`): closes the stall; items and held proceeds stay with the owner; nothing is deleted.
  - Channels section on the Server page: per channel the players, limit and tick time. The character page shows the character's map and channel.
  - Command `move_character_channel` (role `gm`), using the same rules as a player's own switch.
- **How:** extend the existing mechanism, no second one: the server's command table (`AdminCommands`, `WorldCommands`), read endpoints in `AdminApi`, pages in `src/Game.Admin` by the pattern in `docs/ADMIN_PANEL.md` section 4 (fields in `CommandForms.Known`, an `ActionLink` button, a required reason, a confirmation, an audit row). Update `docs/ADMIN_API.md` and `docs/ADMIN_PANEL.md`.
- **Left out by recommendation (confirm with the new go):** trade tracing of past sales (needs a saved sales log, a new table and a migration; its own task before launch); closing a whole channel.
- **Tests:** role checks per command (refused below `gm`, audited when run); closing a stall during a purchase keeps items and currency consistent; closing an offline stall; list and detail endpoints (paging, world scope); a move refused when the channel is full; panel page tests.
- **Risks:** a stall's title is player text and falls under the panel's personal-data rules; the stall list must come from memory, not from loading every character.
- **Code review:** recommended (privileged API that touches items and currency). It runs only if asked: `go 1050 with review`.
- **Depends on:** T-1024, T-1025 (both committed). No migration expected. Size: M to L.

## T-1036. Meshy AI pipeline for 3D models

- **Goal:** replace the re-tinted placeholder models with generated ones through a repeatable tool, not by hand.
- **Scope:** a development tool `tools/meshgen` that reads an asset list (asset key, approved sketch or prompt, kind, triangle budget, rig), calls the Meshy API, downloads glTF, checks it (triangles, texture size, the bones and clips the client expects, file size) and writes it into the game theme pack with its manifest. Content and code keep using asset keys only. Nothing of the tool ships in the client.
- **What the owner must do first (the task cannot start without these):**
  1. Create the Meshy account and pick a paid plan whose licence allows commercial use.
  2. Set the key as the environment variable `MESHY_API_KEY` on the laptop that runs the task. Never paste it into chat or a file in the repository.
  3. Give a credit cap for the pilot batch; the tool stops at it and reports credits used per model.
  4. Confirm that the models go into the game theme pack, not the placeholder theme (recommended).
- **Approved designs it builds from (all in `docs/handover/designs/`):**
  - `1035/index.html` (round 2): chibi hand-painted style, outline off; image-to-3D from the approved sketches, faces painted by hand; trial the whole route on the Exhaust Cloud first; at most 3 generations per asset, then stop and report; monsters bound by script to the existing rigs, the clock static, the nurse as modular parts.
  - `1038/index.html`, `jobs-1.html`, `jobs-2.html` (round 2): 62 player models for the fourteen jobs (2 bodies, 1 face shell with 6 face cells, 8 hairstyles, 14 uniforms, 13 head pieces, 7 back, belt and foot pieces, 15 weapons, 2 off-hand items). Generators only for weapons and rigid pieces (33 prompts on the cards); uniforms and bodies are built by hand (ADR-006 point 6). First jobs: Trainee, Customer Service, Software Developer.
  - `1040/` (round 1): 2 equipment models (Company Cap, Aircon Jacket); the Noise-Cancel Headset reuses the Customer Service head piece; T-1041's four items add 4 more.
  - `1042/` (round 2): 26 more models (9 bosses, 4 summons and seasonal, 13 monsters), about 10 status visuals, boss textures 1024.
- **To check in Meshy's current documentation at the start:** prompt length, negative prompt, image input, triangle target, texture and rigging options, licence terms. None of this was verified here.
- **Risks:** cost per model; meshes over the mobile budget; non-humanoid monsters cannot be auto-rigged; style drift between models; outputs are not reproducible.
- **Done when:** the pilot batch from D-1035 is in the game theme pack, passes the checks and shows in the client within the budgets of ARCHITECTURE 9 (measured).
- **Agreed timing:** the owner asked for this to run last, after the systems are finished. Size: L.

## T-1039. Sound effects with an AI sound generator

- **What exists:** sound is already data. Content names sounds by asset key (skills `sfx_asset_key`, monsters `sounds.aggro|hit|die`, items `use_sfx` and `equip_sfx`; ARCHITECTURE 7.8) and the theme maps keys to files. `tools/soundgen` makes the placeholder sounds. The placeholder theme's 8 MB sound budget is full.
- **Scope:** (1) a sound list from content: every key that should exist, each with a one-line description in the game's comedic office tone; (2) a tool beside `tools/soundgen` that sends each description to a text-to-sound-effect API, downloads, trims, normalises loudness, converts to the theme's format and checks length and size; (3) the files go into the game theme pack; (4) content gets the missing sound keys. No client code expected.
- **What the owner must do first:**
  1. Choose the service and create the account. Recommended: ElevenLabs Sound Effects for effects. Prices and licence terms were not verified here; check them on the provider's site.
  2. Set the API key as an environment variable on the laptop that runs the task. Never paste it into chat or the repository.
  3. Give a credit cap for the first batch.
  4. Decide effects only, or ambience too. Recommended: effects only first; music is T-1049.
- **Other sources named in the assessment:** Stability AI Stable Audio for longer ambience; free generators in the jsfxr style for UI clicks and hits; CC0 packs as a no-cost base. Open models such as Meta AudioGen are licensed for non-commercial use, so not recommended for a game to be sold.
- **Tests:** every sound key in content resolves in the theme; format, length and size checks on fixture files (no network in tests).
- **Done when:** a first batch (UI, the fourteen jobs' signature skills, the skywalk monsters, the bosses' main casts) plays in the client from the game theme within budget.
- **Risks:** cost per generation; licence depends on the plan; uneven loudness and style between clips; install size; voice-like sounds must not imitate real people.
- **Depends on:** the game theme pack. Size: L.

## T-1051 to T-1060. Earning money in the game

Agreed by the owner on 2026-12-23: sell looks and convenience, never power. Cosmetics and a season pass first, a subscription second, rewarded ads for players who never pay. No paid stats, gear, refine success, EXP or drop rates, and no loot boxes. None of these tasks has a go. The full assessment of each is in the queue file.

| # | Type | Task | Size | Depends on |
|---|---|---|---|---|
| T-1051 | implement | ADR-008: what the game sells and what it never sells (documents only) | S | - |
| D-1052 | design | Premium shop, season pass and subscription screens, in the approved UI | M | T-1051, T-1046 |
| T-1053 | implement | Premium currency and purchase ledger on the server | L | T-1051 |
| T-1054 | implement | Store billing: Google Play and Apple purchases checked by the server | L | T-1053, the owner's store accounts |
| T-1055 | implement | Cosmetic shop: outfits and looks bought with premium currency | M to L | D-1052 approved, T-1053 |
| T-1056 | implement | Season pass ("Performance Review") on the track system | M to L | D-1052 approved, T-1053 |
| T-1057 | implement | Subscription ("HMO Plan"): more storage, more stall slots, longer offline stall time | M | D-1052 approved, T-1054 |
| T-1058 | implement | Convenience purchases: storage pages, character slots, name and appearance change | M | T-1053 |
| T-1059 | implement | Rewarded ads: optional, capped, granted by the server | M | T-1051, the owner's ad network account |
| T-1060 | implement | Compliance for a paid game: store forms, privacy text, refunds, purchase data | M | T-1051, T-1053, T-1054 |

- **Order:** T-1051, then D-1052 and T-1053, then T-1055, T-1056 and T-1058. T-1054, T-1057 and T-1060 follow once the store accounts exist. T-1059 last.
- **Rules every one of them follows (to be written down by T-1051):**
  - The server grants everything; the client only sends a receipt or an intent.
  - Premium currency belongs to the account and can never enter a trade, a stall, a drop or storage, because those move ordinary currency between accounts. T-1053 tests this.
  - A premium catalogue entry may not grant anything with stat modifiers; content validation refuses it.
  - Every grant and spend is one row in a ledger that cannot be edited, and an order never pays twice.
- **What the owner must do:**
  - T-1054: a Google Play developer account and an Apple developer account (both paid), test products, and the server credentials set as environment variables. Android first; iOS needs a Mac.
  - T-1059: an ad network account. An ad SDK collects device identifiers, which changes the privacy answers.
  - Tax, business registration and refund law in the Philippines: questions for an accountant or lawyer. T-1060 produces the checklist.
- **Restricted areas:** T-1053, T-1057, T-1058 and T-1060 change `src/Game.Server/Persistence/**` (with migrations), and some change `Admin/**` and `Net/**`. The owner's request for these tasks is recorded as the explicit instruction.
- **Code review:** recommended for T-1053 and T-1054 (money). It runs only if asked: `go 1053 with review`.
- **Needs PostgreSQL:** the database tests are skipped in the default test run, so these tasks must run them against the `mmo-postgres` container.
- **Cosmetics depend on art:** real outfits need the 3D models of T-1036; until then the shop sells placeholder variants.

## Working on Ubuntu

This project was built and run on Windows 11 only. Nothing below has been tried on Ubuntu.

- **Runs in Docker as it is:** the game server and its database (the root `Dockerfile` and `docker-compose.yml`), the staff panel (`src/Game.Admin/Dockerfile`), the development database (`mmo-postgres`).
- **Needs installing, or a container nobody has built yet:** the .NET 10 SDK (build, tests, tools) and PowerShell (`pwsh`), because every script in the repository is PowerShell.
- **Godot:** download Godot 4 .NET for Linux (a portable folder, no system install) and set the environment variable `GODOT` to its binary. It needs the .NET SDK on the laptop to build the client's C# code.
- **Scripts with Windows assumptions:**
  - `setup-prereqs.ps1` uses winget: do its installs by hand.
  - `play-local.ps1` starts a Windows build of the client: use the Linux route in `docs/LOCAL_PLAY.md` section 8 (the `Linux (release check)` preset and the certificate setting).
  - `client/run-e2e.ps1` has a Linux branch for the release build; the other run modes are untested there.
- **A window for the game inside Docker** needs the display socket and the graphics card shared with the container: possible, fiddly. Run the Godot client on the laptop itself and keep everything else in Docker.
- **Phone builds:** Android export needs the Android SDK and the scripts assume Windows paths; iOS export needs a Mac.
- **Line endings:** check `git config core.autocrlf` after cloning; the repository was edited on Windows.
- **A possible first task there:** a dev container (`.devcontainer` with the .NET SDK, Godot, PowerShell). Not in the queue.

## Suggested order

T-1048, then T-1049, then T-1050. T-1050 does not depend on the other two and can go first if the staff tools matter sooner.

T-1036 and T-1039 come last and only once the owner's steps above are done.

## Also open

- T-1046 (HUD and panels) is committed as `d7fdad4`. Its follow-ups, none queued: a font file for the UI (none with an open licence was on the build machine), status descriptions and shop names in the bundle, a full-body still for the bag, a scripted check that fights a live boss, the PostgreSQL-backed runs, and a phone check.
- Nothing is pushed unless `push` is given.
