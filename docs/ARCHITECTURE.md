# Architecture

## 1. Goal

A reusable MMORPG **template**: the engine is generic, the game is data.
Replacing `/content` and `/themes/<name>` should produce a different game with zero code changes.

The game ships as a **3D** title on **Android and iOS** phones (landscape). Desktop builds
(Windows/macOS/Linux) exist only for development and testing. Why 3D on a 2D grid, and why
Godot: see [ADR-001](decisions/ADR-001-3d-mobile.md).

## 2. Solution layout

```
/src
  Game.Shared      Pure domain: definition records, stat/modifier pipeline,
                   formula evaluator, effect model, combat & leveling math,
                   grid math (cells, directions, LOS), message contracts.
                   No I/O. Referenced by server, tools, client.
  Game.Content     YAML loading, registries, cross-reference validation,
                   JSON Schema generation, client bundle export. Hot-reload in dev (§5.5).
  Game.Server      Host: tick loop, world/map instances, AOI, entity systems,
                   WebSocket gateway, persistence (PostgreSQL), event bus,
                   internal admin API (§12).
  Game.Admin       Internal web panel for live operations (§12). Staff only, never shipped.
  Game.Tools       CLI: `validate`, `schema`, `stats`, `export-client`, `editor` (§5.6).
/tests
  Game.Tests       Unit + golden-value tests (xUnit).
/client            Godot 4 .NET project (3D). Renders state, plays effects, sends intents.
  addons/map_authoring   Editor plugin: bakes + exports map logic grids.
/content           Game definitions (YAML) + map logic grids (exported JSON).
/themes/default    Models, animations, textures, map scenes, VFX, audio, UI, fonts
                   + asset-manifest.json.
/docs              This folder. Decisions in /docs/decisions (ADRs).
```

Dependency direction: `Shared ← Content ← Server/Tools/Admin`, `Shared ← Client`.
`Game.Admin` never references `Game.Server`; it talks to it over the admin API (§12).
`Game.Shared` must never reference anything else in the solution.

`Game.Shared` targets `net10.0;netstandard2.1` with C# 9. Godot's .NET runtime is older than
.NET 10, and iOS builds are AOT-compiled and trimmed, so Shared must also avoid reflection-heavy
code and runtime code generation. `Game.Content` is server/tools only — the client never parses YAML.

**Machine-enforced rules (CI).** `.github/workflows/ci.yml` runs on every push and pull request, on Windows and Linux, with the SDK
from `global.json`: restore, `dotnet build` with warnings as errors, `dotnet test`, `validate`, `schema` followed by
`git diff --exit-code schemas/` (stale schemas fail), and `export-client --check content/client-content.reference.json --allow-missing`
(fails when the client bundle differs from the committed reference; before a reference is committed it prints the current hash and passes).
Rule 8 is enforced by the compiler: `Game.Shared` uses `Microsoft.CodeAnalysis.BannedApiAnalyzers` with `src/Game.Shared/BannedSymbols.txt`
(clock, `Random`, `Guid.NewGuid`, `Stopwatch`, `File` and `Directory` are errors) and the AOT/trim analyzers on its `net10.0` target.
`validate` also checks every YAML document against its generated `schemas/*.schema.json`; the JSON Schema library is referenced by
`Game.Tools` only. Formula-string properties carry `[Formula]`, and a test fails when `FormulaSources` and the markers disagree.

## 3. Runtime model

```
 Godot client (Android/iOS)       .NET server (authoritative, 10 Hz)
 ──────────────────────────       ──────────────────────────────────
 tap → Intent ──── wss ──────►    Gateway → session → intent queue
                                  Tick: drain intents → validate → systems
                                        (movement, AI, combat, status, regen,
                                         spawn, quest) → events → AOI diff
 3D render ◄── Snapshot/Delta ──  Outbound per-client deltas (nearby only)
```

- **Tick phases.** Each map instance ticks on its own (one thread per instance, 10 Hz, scheduled against its start
  time). Every tick, in this order:
  1. **Drain** the intents (and queued spawns/despawns/warp arrivals) that arrived before the tick began, in arrival
     order; route each intent to the one system that owns its type. Intents for unknown or dead entities are dropped
     and counted.
  2. **Systems** run in their fixed registered order (`ITickSystem.Tick(TickContext)`), each seeing its own intents.
     A system that throws is logged (instance, tick, system) and the tick goes on.
  3. **Structural changes** (entity add/remove, warp departures) are applied, never mid-system. A warp leaves the source
     here and joins the target instance in the target's next tick; an unwalkable target cell rejects it.
  4. **Events** raised this tick are dispatched on the instance's event bus in raise order. Events published by
     handlers wait for the next tick.
  5. **Outbound:** systems that implement `IOutboundPhase` (the AOI) see the tick's final state and send each observer
     what changed near it. Events published here wait for the next tick.
- **Triggers in the tick** (T-1006, §6.3 "Triggers"). The trigger system (`triggers`) runs right after `combat` in phase 2. It only reads what phase 4 delivered: an
  event raised in tick N is heard at the end of tick N; in tick N+1 the system sorts the triggers that listened (owner id, source, list order), applies caps, internal
  cooldowns and chances and raises `TriggerFired`; combat hears those at the end of N+1 and runs the effects in tick N+2, after the skills and before the consumables.
  So a trigger's effects always run at one fixed point of a tick, two ticks after their event, in a deterministic order.
- **Auras in the tick** (T-1007, §6.3 "Auras"). The aura system (`auras`) runs after `triggers` in phase 2, so after `combat`. Every `auras.refresh_ticks` ticks (and on
  the tick after a bearer died, left, learned or lost an aura) it reads the entities as combat left them, works out who is covered in a fixed order (bearer id, the
  bearer's auras in order, targets by distance then id) and raises only the differences, `AuraCovered` and `AuraUncovered`, sorted by target id and status id; combat
  hears them at the end of that tick and holds or ends the statuses in the next one, after the triggers and before the consumables. It draws no random number.
- **Ground zones in the tick** (T-1008, §6.3 "Ground zones"). The ground zone system (`zones`) runs after `auras` in phase 2, so after `combat`. A skill that resolves
  in tick N raises `ZoneRequested`; the system hears it at the end of N and places the zone in N+1 (`ZonePlaced`; past a cap the oldest zone ends first). In every tick
  with zones it steps each one in the order they were placed: arm it if its delay is over, `on_enter` for whoever is inside and has not fired this stay (entity id
  order), `on_tick` when the interval is due, then the end of its time. Each decision is a `ZoneTriggered`; combat hears it at the end of that tick and runs the list in
  the next one, after the aura statuses and before the consumables. So a zone acts two ticks after what set it off, at one fixed point of a tick, and draws no random
  number. An instance with no zone and no request costs two comparisons.
- **The calendar in the tick** (T-1014, §6.12). The calendar system (`calendar`) is the first system of phase 2. The simulation still reads no clock: the world process's calendar
  service reads the wall clock every `calendar.check_interval_ms`, off the tick threads, into one shared instant (`WorldTime`); the calendar system takes that instant at the start of a
  tick and, when it moved, works out the game day, the game week and every schedule's state and raises the edges (`DailyReset`, `WeeklyReset`, each `ScheduleEnded`, each
  `ScheduleStarted`). So every system of a tick reads one unchanging calendar view (`TickContext.Calendar`), the edges are delivered in phase 4 of the tick the view changed in, and
  what a system does about them happens from the next tick. Instances see the same instants, at most one tick apart. A tick with no new instant costs one comparison.
- **Live events in the tick** (T-1015, §6.13). The live event system (`live_events`) is the second system of phase 2, right after the calendar system. It hears the calendar's
  `ScheduleStarted` and `ScheduleEnded` on the bus, so the tick after a schedule's edge it reads the calendar view, sets the instance's active bonuses (`TickContext.Bonuses`) and
  raises `LiveEventEnded` and `LiveEventStarted`. Every system of a tick reads one unchanging set of bonuses. A tick with no edge costs two comparisons and allocates nothing.
- **Daily quests and tracks in the tick** (T-1016, §6.14). The quest system hears the calendar's `DailyReset` on the bus and, the tick after the edge, resets the daily
  quests of every player on its instance whose stored game day is not the calendar view's (and of every player that arrives), raising `DailyQuestsReset`. The track
  system (`tracks`) runs right after the quest system; it hears that event and `QuestCompleted` and acts on them in its next tick. A tick with no edge, no arrival
  and no claim costs both a few comparisons.
- **Intents in, state out.** Clients never send results.
- **3D presentation, 2D simulation.** The server simulates on a cell grid on the ground plane
  (§4). The client turns cells into 3D positions, terrain height, animation and effects.
- **Area of Interest** (`Game.Server/World/Aoi`): each map is split into square AOI buckets of `balance.yaml` `aoi.bucket_size`
  cells. An **observer** (an entity with a view sink, `Entity.View`) sees every entity whose bucket is within `aoi.view_radius`
  buckets (Chebyshev) of its own, itself included. In phase 5 the AOI compares every entity with what observers were last told
  (one pass, O(entities)) and moves it between buckets when it crosses a boundary; walking state comes from the movement events.
  An observer whose window of buckets had no change this tick costs a few array reads; otherwise its window is gathered, cut to the
  crowd cap and merged with the last visible set (O(window)). It gets a **snapshot** when it starts observing, arrives on a map (warps
  included) or sends `RequestSnapshot`, and otherwise at most one **delta** per tick, none when nothing in view changed. The sink
  (`IViewSink`, implemented by the gateway) is called on the tick thread: it copies or serializes and queues, never does I/O;
  one that throws is logged and detached.
- **Crowd cap** (T-215, T-217, `VisibleCap`): an observer sees at most `aoi.max_visible` entities of its window. Always visible, and counted
  toward the cap: itself, its current attack target (from `AttackStarted` until `AttackStopped`), any living entity attacking it
  (from its first `DamageDealt` until `AttackStopped` or `AggroLost`), and the nearest `aoi.cap_pinned_chasers` living monsters that have
  taken it as their target (from `AggroGained` until `AggroLost`), as long as they are in the window. Party members join this list
  when parties exist (a documented hook in `VisibleCap.AlwaysVisible`). Attackers are never cut, so more of them than the cap go over it; a
  chaser only stays pinned within the limit plus `aoi.cap_reserved_margin`, so a long train cannot bypass the cap. Past that limit a chaser
  ranks like any monster and, if it does land a hit from out of view, arrives in the same delta as the hit.
  Next, monsters, NPCs and ground items each get a **reservation** (`aoi.cap_reserved_monsters`, `_npcs`, `_items`), filled with the nearest of
  the kind; what is pinned of a kind counts toward it, and a kind with fewer entities leaves the rest of its share to the others. The
  remaining slots go nearest first, whatever the kind. Rank is Chebyshev distance, then entity id, except that a ground item another player
  has loot priority on ranks behind everything else, in its reservation and in the remaining slots, until the priority ends.
  **No flicker:** a new entity enters within its reservation, or at rank `max_visible - cap_hysteresis` or better overall (the cutoff).
  Once shown, it stays up to `aoi.cap_reserved_margin` ranks past its reservation, or until it ranks past `max_visible`, or until it leaves the
  window. So the cap is never passed by ranked entities, and an entity at either edge does not flicker, also when its reservation shrinks
  because something of its kind was just pinned. A window that has never held more than the cap is not cut at
  all; once capped, a view stays capped until its window is back at the cutoff. Anything cut is simply not in view: no changes for it,
  and the client cannot target it. Being cut is not visibly different from walking out of the window: it arrives in `disappeared`.
- **Tick timing and stats.** A tick's start is scheduled against the instance's start time, never against the previous tick, so a late
  wake-up does not push later ticks back; simulated time still comes from the tick count. On Windows the wait uses a high-resolution
  waitable timer (`CREATE_WAITABLE_TIMER_HIGH_RESOLUTION`) up to 1 ms before the due time and spins for the rest, because an ordinary
  `WaitOne(ms)` wakes on the ~15.6 ms system timer period; other operating systems keep the ordinary wait (`--legacy-timer` forces it
  on Windows, to measure the difference). Each runner logs start lateness (p50 / p99 / max) every 600 ticks. Each `MapInstance` records
  its tick durations in a fixed 600-sample ring (`TickTimings`, no allocation per tick); `GetStats()` returns an immutable
  `InstanceStats` (p50 / p99 / max of the window, lifetime max, tick number, counters) that is safe to read from another thread. The
  admin API's `GET /admin/v1/status` reads it (T-804, §12.6).
- **One content boot.** `ContentBoot` (`Game.Content/Loading`) loads the content and runs every validation rule, including the theme
  manifest's asset keys and audio data. The server calls it at start and refuses to run on an error, printing the same lines
  `Game.Tools validate` prints; `validate` adds only the JSON Schema check (YAML documents and `maps/*.grid.json`) and the map scene check (§5.3).
- **Map instances:** each shared map runs in its own instance, made when the world starts; warps move a character between instances. A **private map** (T-1020,
  §5.3.1: `instance: party`) has no instance until a party's first member walks in, then one per party, each with a tick thread of its own, dropped when it closes.
  A shared map with **channels** (T-1025, §5.3.3: `channels`) runs as several instances of itself: channel 1 from the start, more as players arrive, each
  closed again when it has been empty for a while. A **guild war's map** (T-1026, §6.19: `instance: war`) is a private map with one instance per match of two
  guilds; on it, and nowhere else, players of different teams fight (`hostility: teams`).
- **Persistence:** player state is saved on an interval, on map change and when a character leaves ("Saving characters" below, T-702). Content is never in the DB.
  **Base** (T-701, `Game.Server/Persistence`): EF Core with Npgsql. The connection string is the environment variable `GAME_DB_CONNECTION` (not an option: those
  show up in process listings); it is never committed or logged, and database error details (which quote row values) are off. Without it a development server runs with
  the dev login only; any other server refuses to start. At start the applied migrations are compared with the build's: a missing or older schema is migrated in
  development and refused elsewhere (`Game.Server --migrate` applies it and exits), and a newer one is always refused. A statement may take 5 s while playing and 10 minutes in a migration (T-710: making a database on a busy machine took longer than 5 s). Every operation opens its own `GameDb` through
  `GameDatabase.Open`, which throws on a tick thread (`TickThread`), so database work cannot run there. Tables: `accounts` (`id`, `username`, `password_hash`,
  `created_at`, `password_changed_at`), `account_sessions` (`token_hash`, `account_id`, `created_at`, `expires_at`), `characters` (`id`, `account_id`, `slot`, `name`,
  `name_key`, `job_id`, `created_at`, `deleted_at`). Unique indexes decide: `username`; `name_key` over **every** row (a deleted character keeps its name); and
  `account_id, slot` over characters that are not deleted. A character's `id` is a GUID, separate from its runtime `EntityId`; the saved state (T-702) and T-705's data hang off it.
  A new table is one row class, its block in `GameDb.OnModelCreating` and `dotnet ef migrations add <Name> --project src/Game.Server --output-dir Persistence/Migrations`.
- **Saving characters** (T-702; `Game.Server/World/Saving`, `PostgresCharacterStore`). An account's character is loaded before it enters the world and saved as it plays and leaves. Dev-login
  characters, and every character of a server without a database, live in memory only. The in-memory stores (`IPlayerProgressionStore`, `IInventoryStore`, `ISavePointStore`) stay what the systems
  use: a loaded character is put into them in its spawn's initializer, before any system sees it, and copied out of them whole.
  - **What is saved.** Ids and numbers only:

    | state | saved | why |
    |-------|-------|-----|
    | map, cell, facing; HP and SP | yes (inside a private instance, T-1020: the instance's exit, §5.3.1) | HP 0 (dead) comes back as if it had pressed respawn: at its save point, else the map's respawn point, with `death.respawn_hp_percent`; the EXP penalty was paid at death |
    | save point; levels, EXP, job, points, stats, skills; unlocked jobs | yes | |
    | active quests (step, counters, turn-in number), completed quests, the turn-in counter, rewards owed but not paid yet | yes | see "Nothing is split" |
    | inventory entries (id, item, quantity, slot, cards, refine, the crafter's stamp: T-1022), currency, the turn-ins the bag has paid | yes | |
    | skill cooldowns (row 214), item cooldowns | yes, as time left; time away counts | signing in again must not reset them |
    | the autopilot's daily usage and when its day began (row 293) | yes | likewise |
    | the game day its daily quests are of; per daily track: its game day and points, the entries done, the milestones claimed, the vouchers and their week, the missed day, a claim being paid (T-1016, §6.14) | yes | a daily task or a chest must not come back by signing in again, and a claim is paid once |
    | the maps it has stood on (T-1019, §6.16) | yes | the duo bond's teleport goes only to a map its caster has reached; signing in again must not forget them |
    | the game day it last cleared each private map on (T-1020, §5.3.1) | yes | the daily lockout must not end by signing in again |
    | a vending stall's held proceeds, and how the stall ended if its owner has not been told (T-1024, §6.18) | yes | money a buyer paid is never lost with a session or a server; the listings are not saved: a listed item never leaves the bag, and no stall is open after a restart |
    | what the content has no place for ("Loading") | yes | nothing disappears |
    | an autopilot run; statuses; an open dialogue, service or shop; a cast, auto-attack, walk or pending pick-up; "in combat" | no | they belong to a moment and a map; statuses end on every map change too. An out-of-combat reset is possible right after signing in: accepted, the character is out of the fight |
    | owned outfits (each once), what each outfit slot shows, the hide switch (T-708) | yes | an id the content has lost is kept and ignored, and comes back with it |
    | stat sheet, weapon, look, weight, load, NPC markers, views, the inventory `rev`, a held quest's reason | no | worked out again from the rest |
    | items on the ground | no | a crash loses them (see "Between characters") |

  - **Tables.** `server_runs` (`id` from an identity sequence, `started_at`, `seen_at`, `ended_at`), `character_states` (`character_id`, `claim`, `held_by` → run, `version`, `saved_at`, and the state: one
    column per number or id, `jsonb` for stats, skills, quests, cooldowns and what is set aside; `version` 0 = never saved; T-1016 added two keys to the `quests` document, `day` and `tracks`, and no
    column: a document written before has neither and reads as day 0 and no tracks, "never seen a day", so an old save loads unchanged and starts its first day on arrival, with no migration; T-1019 added one more, `maps` (the maps the character has stood on): a document without it reads as none, and the maps it visits from then on are added; T-1020 added `dungeons` (the game day of its last clear of each private map, for the daily lockout, §5.3.1): a document without it reads as none; T-1023 added `risk`; T-1024 added `stall` (`{proceeds, ended}`, §6.18): a document without it reads as nothing held), `character_items` (`id` primary key over **all** characters,
    `character_id`, `item_id`, `quantity`, `slot`, `cards`, `refine`, `crafter` (T-1022: a nullable `uuid` with no foreign key, also on `guild_storage_items`, `guild_storage_holds` and `account_storage`; migration `CrafterStamp`, old rows are NULL), `aside`; one item per worn slot), and (T-708) `character_outfits` (`character_id`, `outfit_id`; the primary key keeps each outfit once) with `outfit_slots` (`jsonb`) and `outfits_hidden` on
    `character_states`. A check keeps the currency from going negative. T-705 and T-905 add tables or columns beside these. T-819 (§10 "Worlds") adds `world_id` to `characters`, `guilds` and
    `account_storage` (every row from before it in `main`), the tables `worlds` (one row per world: `id`, `name`, `public_address`, `players`, `player_limit`, `open_for_logins`,
    `open_for_characters`, `instance`, `started_at`, `seen_at`, `stopped_at`) and `account_presence` (`account_id`, `world_id`, `since`: the world of the account's newest game).
  - **Item ids** are permanent: the run's number, which the database gives to no other run, shifted left 40 bits, plus a counter from 1 (`CharacterSaves.NextItemId`). No restart repeats one, and a
    tick thread gets one without the database. An entry keeps its id for life; equipment also keeps it from hand to hand.
  - **A copy** is made on the tick thread that holds the character, in phase 5 (`SaveSystem`), after every system has run and every event of the tick is out, so it is always consistent; the
    entries in it are immutable. It costs 5 µs and 3.4 KB for a character with 40 entries, 8 skills and 35 quests; 100 due in one tick cost 0.5 ms (max 2 ms) with the database answering
    nothing; with none due, 2 to 5 µs. The database work runs on up to 4 tasks of its own (100 saves of 40 items: 0.5 s; `GameDatabase.Open` refuses a tick thread).
  - **When:** every `--save-interval` seconds (60; each character has its own phase), after arriving on a map (entering the world included), in the tick it puts an item down, and last when it leaves:
    logout, end of the grace period, an account switch, shutdown. A leaving character stays one to three ticks longer, until nothing it began is half done.
  - **One transaction per save**, with a number: `version` only goes up, so an older copy never overwrites a newer one and the same save twice is harmless (an answer lost after the commit). **Only the
    newest claim saves:** entering the world counts `claim` up and sets `held_by`; a save whose claim is not the stored one is refused and that server has lost the character. Another server may not claim
    it while the holder's run is alive (not ended, heard of within 20 s by the database's clock). So two servers, or a late save, never both win. After a crash the next server can enter its characters once those 20 s are over.
  - **Nothing is split.** Some things span ticks. A quest turn-in keeps its number (`QuestProgress.Token`, per character, never reused) until the step has advanced, and the bag keeps the numbers it has
    paid (`InventoryState.SettledTurnIns`), set in the step that pays; on every arrival (a warp, a load) a paid turn-in advances and is never asked again (row 264). A completed quest's other rewards are owed
    (`ProgressionState.OwedRewards`) until combat pays them on whatever map the character is. So a copy at **any** tick of a turn-in comes out right. An item's or a dialogue's effects follow a tick or
    two after its price: copies, and leaving, wait for them (at most 10 ticks).
  - **Between characters: the giver's save lands first, or together.** In the tick a saved character puts an item down, `CharacterTicket.PutDown` gives the ground item a link to its next copy (the first one
    without the item); whoever picks it up takes the link (`DependOn`). `CharacterSaves` writes a copy only when every copy it links to has landed, or in one transaction with those copies (and theirs). A crash at
    any point therefore finds the item with the giver, with the receiver, or (put down and saved, not yet landed with the receiver) nowhere: **it may be lost, never doubled.** It holds for stacks too,
    which the primary key alone would not catch. T-903 and T-905 use the same two calls, on both sides for a trade: in the swap's tick each side's `PutDown`, then each `DependOn` the other's link,
    so each copy waits for the other's and `CharacterSaves` writes the two in one transaction (§6.10; no `Persistence/**` change was needed). The primary key is the second line: a save with an item that is another character's is
    refused whole and reported (`DUPLICATED ITEMS`).
  - **A guild founding rides the save** (T-904, §6.11): the inventory system takes the cost on the tick and puts a `StaffNote.ForGuild` on the ticket (the road T-806's staff changes use); the first save
    without the cost founds the reserved guild in its transaction (`UPDATE guilds SET founded_at`), so the cost and the guild land together or not at all, and a save that lands twice founds nothing twice.
  - **A guild storage move rides the save too** (T-905, §6.11): the storage's side is first a **hold** in the database (`guild_storage_holds`); the inventory system moves the bag's side on the tick
    and puts a `StaffNote.ForStorage` on the ticket; the first save with the bag's side settles the hold in its transaction (`PostgresGuildStorageStore.LandAsync`: a deposit's entry and currency
    go into the storage, a withdrawal's hold goes, a log line is written). A hold whose save never lands is undone by the server when the note settles as not landed, else in the transaction of
    the character's **next claim** (`ClaimAsync`), when no older stay of it can save any more. No new dependency between saves: the storage's side is not another character's.
  - **So does a personal storage move** (T-818, §6.8.1): the same road with the account as owner (`account_storage`, `StaffNote.ForPersonalStorage`, `PostgresPersonalStorageStore.LandAsync`); a
    claim undoes the holds of the claimed character and of the account's other characters that no live run holds.
  - **A lost character** (claimed elsewhere, deleted, or with a duplicated item) is not saved any more: its session gets `bye save_lost` and it leaves. Whoever holds something it gave away after its last landed
    save is lost with it (for them it is a crash), and what it put down can no longer be picked up.
  - **Loading.** Claimed and read in one transaction, which also re-checks that the character is not deleted (row 289; a held character cannot be deleted: both take the same row lock). Then `CharacterLoader`
    checks it against the content; every change is logged. A removed **item** is set aside with its id, cards and refine, and returns to the bag when the content has it again; a removed **card** stays
    in its socket and does nothing; a stack over `max_stack` splits; a worn item that may not be worn any more goes to the bag. A removed **skill**, or levels above a lower `max_level`, give their points back. A removed
    **job** leaves the start job at job level 1, with a record of what it was. A removed **quest** (active or completed) or unlocked job is set aside and comes back with it; a quest whose step changed starts
    that step over. A removed **map** moves the character to its save point, else the start; a **blocked cell**, to the map's respawn point; a save point that is gone is cleared.
  - **Failure.** A load that fails refuses the login (`bye load_failed`) and changes nothing; a failure is never read as a new character. A failed save is tried again for as long as the server runs (0.5 s doubling
    to 15 s) with whatever is newest by then, and the character plays on: the player sees nothing. After 30 s it is **at risk** (logged once as an error, counted in `CharacterSaves.Stats`). A character whose last save
    has not landed cannot be entered again: the login waits up to 3 s, then `bye save_pending`.
  - **Shutdown.** Every character is asked to leave, the instances go on ticking, and the server waits up to `--save-shutdown-wait` seconds (20) for the saves, without backoff. Any that failed are listed
    (`NOT SAVED`) and the exit code is 3.
- **Mobile sessions are flaky** — the network layer assumes drops and app suspension (§10).

## 4. World space & movement

- **Cell = 1 world unit.** The logic grid lies on the X/Z plane (Godot is Y-up). Cell `(x, y)`
  maps to world `(x + 0.5, ground_height, y + 0.5)`.
- **8-direction movement.** A diagonal step is allowed only if both orthogonal neighbours are
  walkable (no corner cutting) and costs √2 in pathing and in time.
- **Pathfinding** (`Game.Shared/World`): A* over the 8 neighbours, visited in the order n, ne, e, se, s, sw, w, nw. Costs are integers
  (10 orthogonal, 14 diagonal) so ties never depend on floating point; among equal-`f` nodes the lower heuristic wins, then the lower
  cell index (`y * width + x`). Paths exclude the start and include the goal. Limits (max path length, max nodes expanded) are
  `balance.yaml` `movement`; a search that exceeds either returns "no path" with a reason.
- **Facing** is one of 8 directions (VOCABULARY). The client rotates the model smoothly toward it.
- **Speed:** derived stat `move_speed`, in cells per second.
- **Movement system** (`Game.Server/World/MovementSystem`): `MoveTo` and `StopMove` intents; the last intent per entity in a tick wins. The path is searched on the tick from the entity's current cell and a rejected `MoveTo` (reason term in `MoveRejected`) leaves a move in progress running. Each tick a walking entity advances by 100 ms at its `move_speed` (read from its stat sheet when the move starts and after every tick in which a cell was reached; an entity with no speed cannot move), in entity id order. **Entities do not block each other in v1**: they may share a cell. Reaching a cell that has a warp (only by arriving, never by spawning or standing there) stops a **player** and requests the warp; other kinds (monsters) walk over warp cells as over any walkable cell. Other systems see movement only through `Entity.Cell` / `Facing` and the events `MovementStarted`, `CellReached`, `MovementStopped`, `MoveRejected`.
- **Ranges and AoE** are in cells, Chebyshev distance. **Line of sight** is a grid line test
  over cells flagged `blocks_los`.
  It is a supercover walk between cell centres, symmetric, and the two end cells never block. A line that passes exactly through a
  cell corner is blocked only if *both* cells beside that corner block; grazing a single blocking corner is allowed.
- **Hit radius (T-1043).** A monster may have a **body** wider than its cell: `MonsterDef.hit_radius` `r` (cells, 0 to 4, default 0; VOCABULARY "Hit
  radius") makes its body the square of cells within `r` of its cell (1: 3 x 3, 2: 5 x 5). It is the simplest rule that is sound on the grid:
  - **The monster still stands on one cell.** Movement, pathfinding, spawning, warps, the AOI, facing and line of sight know only that cell, and "entities do
    not block each other" still holds: a player may walk into a body, nothing stops it there, and it is hit from there as from anywhere in range. No footprint is
    reserved on the grid and no path goes around a body.
  - **Every range to or from the monster is counted to the body's edge**: the *reach*, `GridDistance.Reach` = the Chebyshev distance of the two cells less both
    radii, never below 0 (a player's radius is 0, so radius 0 is the old distance exactly). That is: a player's auto-attack range and an aimed skill's range (so
    the walk toward the monster's cell that both start ends at the body's edge); the monster's own `attack_range` and its skills' ranges (so a chasing monster
    stops with its edge beside its target instead of walking its body over it); an `area` (it reaches a body whose edge is inside it, and an area around the
    caster's own cell starts at the caster's edge); a ground zone and an aura (the same); a `chain`'s jump; a status's `struck_range` and `redirect_range`; the
    formula variable `distance`; and a `pull`, which ends at the body's edge instead of the cell next to the origin.
  - **What stays cell to cell**: line of sight (to the monster's cell; a range of 1 still needs none), `ai.aggro_range` and `ai.chase_range` (the monster's eyes
    and its leash are at its cell), the EXP, kill-credit, party and duo ranges (between players, or to a death cell), talk, trade, pick-up and stall ranges,
    auto-battle's search areas, and a `knockback`'s direction.
  - **A radius is a square and does not turn.** A long body (the Leviathan's 7 x 3 cells) takes the radius of its short side (1); the rest of it is seen, not
    counted. A rectangle that follows the facing would need the rules to know which way a body lies; that is not built.
  - The radius is on the entity (`Entity.HitRadius`, set by the spawner from the definition) and in the effect runner's `EffectActor`; it is server only and
    never sent. The client draws the model at the theme's size; its rings, bars, numbers and tap area follow the model, not the radius (§7.2).
- **Height is visual only.** The client places entities on the terrain by raycast. The server
  never uses height in v1. Multi-floor maps, bridges, jumping and flying are non-goals.

## 5. Content system

### 5.1 Registry
On startup, `Game.Content` loads every YAML file under `/content` into typed registries
(`Registry<ItemDef>`, `Registry<SkillDef>`, …) keyed by string id, then runs validation:

- schema validity (shape, required fields, enums)
- id uniqueness and namespace prefix matches type
- every referenced id exists (job → skills, quest → items/monsters/npcs, map → monsters/warps)
- every asset key exists in the active theme's manifest
- every formula parses and only uses known variables
- every map has a logic grid; spawns, warps and NPCs sit on walkable cells; warp targets exist
- every map grid was exported from the current version of its scene (§5.3)

Any failure prevents startup and is reported with file + path.

### 5.2 Definition types (initial)
`JobDef`, `SkillDef`, `ItemDef` (consumable | equip | card | etc), `MonsterDef`,
`StatusDef` (buffs/debuffs), `QuestDef`, `NpcDef`, `DialogueDef`, `DropTableDef`,
`MapDef` (metadata + grid reference), `ExpTableDef`, `ElementTableDef`, `ScheduleDef` (`content/schedules/`, T-1014: when something is on, by the server's calendar, §6.12),
`LiveEventDef` (`content/events/`, `event.*`, T-1015: bonuses and announcements while a schedule is active, §6.13),
`TrackDef` (`content/tracks/`, `track.*`, T-1016: daily quests worth points, milestones and catch-up vouchers, §6.14).
Singleton root files: `FormulaSetDef` (`formulas.yaml`), `BalanceDef` (`balance.yaml`: stat/skill point rules, stat range, damage and chance clamps, movement and path search limits, AOI bucket size and view radius, new-character start, monster AI timings). `AppearanceDef` (`appearance.yaml`: character-creation options, cosmetic only, §7.5.1). `OutfitDef` (`content/outfits/`, T-708: looks only, §7.5.2). `BalanceDef` also holds the calendar's settings (`calendar`: time zone, daily reset, week start, T-1014).
**Adding a definition type** (as `ScheduleDef` did): the record with its `IdPrefix` (`Game.Shared/Definitions`), the prefix in `IdPrefixes` and `DefinitionIdPrefixes`, the folder in
`ContentLayout.Folders`, a `LoadFolder` line and a registry on `ContentDatabase`, the schema's stem in `SchemaGenerator.RootTypes` and `Game.Tools`' `SchemaCheck`, a `RefKind` with its
registry and a `...Id` suffix in `SchemaRules.ReferenceSuffixes` for whatever refers to it, the references in `ContentWalker.Refs`, a validation rule, and the VOCABULARY row. The
hot reload compares it without more code (`ContentDiff`).

### 5.3 Maps
A map has three parts that share its id:

| Part | Where | Used by |
|------|-------|---------|
| Visual scene | Godot 3D scene in the theme, by asset key (`scene.map.starter_town`) | client |
| Logic grid | `content/maps/<name>.grid.json`, generated, committed | server, validator |
| Metadata | `content/maps/<name>.yaml` (`MapDef`: name, scene key, music key, grid file, optional `respawn` cell for players who die here) | all |

- **Authoring** (T-208; how-to: [MAP_AUTHORING.md](MAP_AUTHORING.md)): in the Godot editor. A map has two scene files in the theme. `maps/<name>.tscn` (the asset key's file) holds the look and the
  collision and ships in the app. `maps/<name>.authoring.tscn` instances it and adds the root's `map_*` metadata (size, slope limit, painted cells) and the marker nodes. It holds spawn data, so hard rule 11 keeps it
  out of the app: every export preset excludes it and the plugin (a test checks the presets).
- **Bake:** one downward ray per cell centre against the scene's collision shapes, in its own physics world, in a separate headless process (`ExportRunner`), so the editor's camera and selection cannot reach it. A cell
  is walkable when the ray hits a surface no steeper than `map_slope_limit_degrees` on a body not marked `map_walkable = false`; it blocks line of sight when that body has `map_blocks_los = true`. No hit is not walkable.
  The limit lives in the scene so the hash covers it; the plugin's `config.json` only gives new maps their first value. Paint (`map_overrides`, sorted lines like `3,4:block+los`) goes on top after every bake.
- **Export:** `client/export-maps.ps1 [-Map name] [-Check]` or the editor's Map dock (the same process). Markers are `Marker3D` nodes with `map_marker` (a `MapObjectTypes` term) and metadata that reference content ids
  (VOCABULARY "Map authoring metadata"). A marker on a blocked cell or naming an unknown id (checked against the display bundle) is an error shown in the dock, and nothing is written. Output is canonical: lists sorted, the
  same bytes as `GridFileJson.Write` (a test holds them together), so an unchanged scene exports to identical bytes.
- **Staleness:** `validate` fails with `grid.scene_stale` (file and `source_scene_hash`) when a grid's hash differs from its scene's. `MapSceneHash` reads the `.tscn` text with no Godot, and the exporter uses the same code. It covers the
  root, physics and unknown nodes, instanced scenes, `map_*` metadata, and the transforms of their ancestors, with resource references replaced by their content. It leaves out purely visual nodes, `uid`, `unique_id`, resource ids, section order, white space and line endings.
  A non-text theme file counts by its SHA-256 (an LFS pointer's `oid` is the same value, so CI needs no LFS); its own dependencies are not followed. A map scene must be `.tscn`. The check is in `validate`, not in `ContentBoot`: the server reads grids, never scenes.
- **Client** (`ThemeMapView`): shows the scene key's file through the fallback chain; a missing scene is `PlaceholderMap` with one warning. A few frames after a map loads, one ray per walkable cell fills `GroundHeights`, and entities read that, blended between cell centres, so nothing queries physics per frame.
- **Grid file format** (`MapGridFile`, schema `schemas/map-grid.schema.json`, `format_version` 1; the loader rejects other versions).
  Cell `(0, 0)` is the north-west corner, `+x` is east, `+y` is south, so cell `(x, y)` maps to world `(x + 0.5, y + 0.5)` as in §4.
  Anything outside the grid is not walkable and blocks line of sight.

  | Key | Type | Meaning |
  |-----|------|---------|
  | `format_version` | int | `1` |
  | `map_id` | string | must equal the `MapDef` that names the file |
  | `width`, `height` | int | 1 to 4096 |
  | `cells` | string | base64 of `width * height` bytes, row-major (`index = y * width + x`). Bit `i` is the `i`-th term of `CellFlags.All`: bit 0 `walkable`, bit 1 `blocks_los`; other bits must be 0 |
  | `source_scene_hash` | string | `MapSceneHash` of the authoring scene at export; `validate` compares it (the loader allows empty, `validate` does not) |
  | `spawns[]` | object | `monster_id`, `area {x, y, w, h}`, `count` (≥ 1), `respawn_seconds` (≥ 0) |
  | `warps[]` | object | `cell {x, y}`, `target_map_id` (may be this map), `target_cell {x, y}` |
  | `npcs[]` | object | `npc_id`, `cell {x, y}`, `facing` (a `Directions` term) |
  | `zones[]` | object | `kind` (a `ZoneKinds` term), `area {x, y, w, h}`, and on a `checkpoint` zone (T-1017, §6.15) `dialogue_id` and `npc_id`, both left out on every other kind |

  Runtime access is the immutable `MapGrid` (`Game.Shared/World`), exposed by `ContentDatabase.GetGrid(mapId)`.
- **Minimap picture** (T-812): the export also draws `themes/<theme>/maps/<name>.minimap.png` from the same cells as the grid (after the paint): one colour per kind of cell (walkable, blocked, blocks line
  of sight, from the plugin's `config.json` `minimap` section), 4 pixels a cell (fewer for a map over 512 cells, at most 2048 a side), north at the top. Canonical bytes (an indexed PNG of two bits a pixel, `MinimapPicture`; T-1021: until then eight bits a pixel, four times the size;
  T-1088: compressed with the shared deterministic deflate `CanonicalZlib` instead of stored blocks), so `export-maps.ps1 -Check` compares them and fails a missing or stale picture; a test compares the committed pictures with the committed grids without Godot. Its asset key is
  `minimap.` + the map's id (`MinimapKeys`, shared by `validate` and the client), so the display bundle does not change; `validate` fails a map whose key is not in the manifest. The picture shows
  only what the bundle's cell flags already tell the client. A theme may point the key at painted art instead (THEMES.md §1.10).
- **Theme caveat:** a theme re-skins maps, it does not re-lay them out. A replacement scene must
  match the existing grid, or the grid must be re-exported (that is a content change). The same collision and markers give the same hash, so a pure re-skin stays valid.

### 5.3.1 Private instances: party dungeons (T-1020)
A map with `instance: party` (VOCABULARY "Map instance modes") is a **private map**: the world keeps its grid and makes an instance of it per party. Everything
is data on the `MapDef`; no map, monster or number is named in C#.

- **Making one.** `GameWorld` builds a shared map's instance at the start and none for a private map. A warp (a warp cell, a teleport, a staff move: every warp
  goes the same way) whose target is another map is resolved by the world in phase 3 of the tick of the instance the character stands on (`GameWorld.Admit`): a
  shared map's one instance, or the private instance of the character's **group**. Who is a group and who is kept out is the policy's (`IInstancePolicy`; the
  game's is `PartyInstancePolicy`: the party of `PartyRoster`, else the character alone, and the lockout below); the world keeps the instances, who is inside and
  the caps. The pipeline carries both (`SystemPipeline.Instancing`, set by `ServerPipeline.Create`), so every world built with the server's pipeline has them. A
  warp to the map the character is on never leaves its instance, shared or private. A private map's instance cannot be found by its map id
  (`GameWorld.TryGetInstance` knows shared maps; `TryGetInstanceOf(entity)` finds either), and nobody is spawned into one.
- **A new instance** gets its own systems from the pipeline, the tick number of the instance its first character came from (so the simulated times a character
  carries, "in combat until" and cooldowns, mean the same on both sides of the door), and a random stream of its own: the world's seed with a stream number from
  the map id and the instance's **ordinal** (0 for the map's first instance since the server started, then 1, ...). So a run with the same seed that makes its
  instances in the same order repeats, two instances of one map differ, and no shared map's stream moves. Whoever subscribes to instances' events registers once
  (`GameWorld.OnInstance`: the gateway, the tick threads' host) and is called for every instance there is and every one made later, before its first tick. The
  host (`InstanceRunners`) starts a tick thread per instance; a dropped instance's thread ends by itself. A hot reload (§5.5) reaches the instances there are, and
  one made afterwards takes the newest content before its first tick. The world's cap is `Instancing.MaxOpen` (64): one more is refused (`instances_busy`).
- **Entering.** Refused, with a `WarpRejected` whose reason the gateway sends the owner as a `rejected` `move` (VOCABULARY "Instance reasons"): in combat; a party
  larger than `max_players`; locked out; the party's instance full; the world's cap. Otherwise the character is counted as inside from that moment (so the cap holds
  for characters still between maps) and arrives on the instance's next tick. A member who comes late, or who joins the party later, enters the same instance for
  as long as it lives; a character that left the party stays inside until it walks out.
- **Ending** (`InstanceSystem`, on the instance's own tick; on a shared map it costs one comparison). An instance closes when its `lifetime_seconds` are over,
  when it has been cleared for `cleared_grace_seconds`, or when nobody has been inside or on the way in for `empty_grace_seconds`. Closing: the world takes nobody
  in any more (the party's next warp makes a fresh instance), `InstanceClosing` is raised and every player inside, dead or alive, is warped to the map's `exit`; when
  the last has gone the instance leaves the world (`GameWorld.InstanceDropped`). What lay on its ground is gone with it.
- **Completed without a clear** (T-1026). A system whose instance has done what it was made for raises `InstanceCompleted` (a guild war's match ended, §6.19):
  the instance system starts the cleared grace from there and closes with `cleared`, with no `DungeonCleared`, no lockout and no clear reward. A map with
  `instance: war` is such a private map: its group is a match's fighters (`WarInstancePolicy`: the key is the match, a character without a place is refused
  `no_match`), and it has no `clear_monster_ids`.
- **Cleared.** When every monster of `clear_monster_ids` has died in the instance at least once, `DungeonCleared` is raised for the players inside at that tick
  (the quest system counts their `clear_dungeon` objectives: systems talk over the bus). Monsters are what the content says: nothing scales with the party.
- **The lockout** (`lockout: daily`, the simpler of the two rules the task allowed, and enough to stop one boss being farmed in a loop): the clear writes the game
  day into each present character's `ProgressionState.DungeonClears` (saved in the `quests` document's `dungeons` key, §3). While that day is the calendar's, the
  character enters no instance of the map it is not already part of: it cannot start a new one, alone or as its party's first, and it cannot be carried through a
  friend's fresh run; it may step out of and back into the cleared instance until that closes. A boss placed with a respawn longer than the lifetime is fought
  once per instance, so with the lockout once a day. A cooldown in seconds was not built.
- **A wipe.** A player who dies inside respawns at the map's own `respawn` cell, inside the same instance, whatever its save point (`CombatSystem`); the monsters
  are as the fight left them (a boss that walks home heals and starts over, §6.6). A dead player in a closing instance is put at the exit dead and respawns from
  there by the exit map's rule.
- **Disconnect, logout, crash.** A character whose connection drops stays in the world for the gateway's grace period (§10), so it keeps its place in the
  instance and a resume finds it there; a party member who is "away" is still a member (§6.9). When the grace period ends the character leaves the world and the
  instance, which then waits out its own empty grace. A character inside a private instance (or on its way into one) is always **saved at the exit**
  (`Entity.SavedAt`, read by `CharacterKeeper` when it copies the position): a logout inside, the end of the grace period, a periodic save before a crash, all
  come back at the exit; walking back in finds the party's instance if it still lives. The loader moves a character saved on a map that has since become private
  to that map's exit.
- **What does not work inside.** The quest autopilot and auto-battle do not start (`instance`), and a run ends at the door (`left_area`). The duo bond's teleport
  never crosses into an instance (§6.16). A private map places no NPC, so there is no save point, shop or storage inside.
- **Known limits.** One tick thread per open instance (the cap bounds them). The map chat channel is by map id, so two parties in the same dungeon read each
  other's map chat (T-1025 made it per channel on a map with channels, §5.3.3; a private map has none). The admin status lists each private instance under its map id. The client is told the map, never the instance: it shows a dungeon like any
  map and has no indicator of the time left.
- **The sample's two dungeons** (ADR-005 "The dungeons"): `map.after_hours_floor`, entered through the back door of meeting room A on the office floor, and
  `map.dagsa_underpass`, entered by a stair head on the skywalk's east landing; five characters, 30 minutes, 2 minutes empty, 1 minute after the clear, daily.

### 5.3.2 The dungeon queue, the short-role bonus and the duo trial (T-1021)
`Game.Server/DungeonQueue` (`QueueService`, off the tick, beside the party service) and `Game.Server/World/DungeonQueue` (`QueueRoster`, `QueueSystem`, `QueueContent`,
`RunBonus`); the pure rules are `Game.Shared/DungeonQueue/QueueRules`; the client's `QueueBook` and `QueuePanel`. Vocabulary: VOCABULARY "Job roles", "Queue slot
roles", "Queue states", "Queue reasons", "Queue notices", "Queue terms". Everything is data: a job's `role`, a map's `queue` and `clear_reward`, `balance.yaml`
`queue`. No map, job or number is named in C#.

- **Where the queue lives.** In the memory of one server process, like a party (§6.9): nothing of it is stored, and **a restart empties it**: nobody is queued any
  more, a group that was being confirmed is gone, and a bonus being carried ends with the instance it was carried in (instances do not survive a restart either).
  A player queues again. Cross-process queues are out of scope, for the same reason as cross-process parties.
- **Roles.** `JobDef.role` (`tank`, `healer`, `damage`, `support`; default `damage`). A character queues as its job's role; it cannot choose another. The
  sample's table is in ADR-005 "The job roles".
- **A map's queue** (`MapDef.queue`, only with `instance: party`): `composition` (slots: a role, or `any`, and a count; no more slots than `max_players`),
  `min_level` and `max_level` (base levels). The sample's two dungeons: one tank, one healer, three of any role, from level 10.
- **Joining** (`queue_join`: the maps wanted, or none for "any dungeon"). A character alone, or a party through its leader (every member must be playing; a
  member who is not the leader is refused `not_leader`). The service does not read the world: it asks, through the roster, the tick of the instance each member
  stands on for a **profile** (the job's role, the base level, whether the instance is private, the dungeons the instance policy says the character is locked out
  of today), and decides on its next pulse (`QueueOptions.PulseMs`, 250 ms; `unavailable` if no profile came within 3 s). Refused: `in_instance` (somebody stands in
  a private instance), and per dungeon `level`, `locked_out`, `party_too_large` (the party does not fit the composition by itself); the unit is queued for every
  dungeon asked for that is left, or refused with the first reason (and the member's name). `queue_look` answers with the same reading and queues nothing: the
  panel's marks and reasons.
- **Matching** (`QueueRules.Fill`, pure): per dungeon, in map id order, over the waiting units in arrival order. First come first served within a role: each
  character takes a slot of its own role while one is free, else an `any` slot. A party is taken whole or passed over; two parties are never merged; a unit that
  does not fit is passed over and does not hold up those behind it; when the pass from the longest-waiting unit cannot fill the group, the pass is tried from the
  next. **Blocks**: two characters either of whom blocks the other (chat's blocks, T-901) are never grouped; the blocked one is told nothing and waits. A unit with
  a member in its disconnect grace period keeps its place and is not matched until the member is back. A group forms only when every slot is filled.
- **Confirming** (`queue_match` to each member, `queue_answer`): `queue.confirm_timeout_ms` (30 s). A decline, or no answer in time, takes that member's unit out
  of the queue (`dropped`); the other units keep their arrival number, so they are back where they stood (`requeued`), and are matched again at once if they can
  be. A confirmation counts for that group only.
- **Entering.** When all confirmed, the party service makes them one party without invites (`PartyService.Assemble`: the party that queued together takes the
  others in and keeps its leader; with none, the longest waiting leads). Each member is handed to the tick (`QueueTravel`), which warps it to the dungeon's
  `respawn` cell **through T-1020's admission** like any warp: the party's instance is made or joined there, with its cap, lockout and refusals. **Combat and
  death**: nobody is pulled out of a fight: a member is sent once it is alive and out of combat, within `queue.enter_timeout_ms` (60 s); after that it is not sent
  (`not_entered`) and may walk in through the door, where the party's instance takes it.
- **Leaving the queue**: `queue_leave` (a party's leader for the party); leaving the world (a logout, the end of the grace period: seen at the next pulse); the
  party changing in any way while queued (`party_changed`); a **job change** (`job_changed`: a place in the queue is a role's); walking into a private instance
  (`in_instance`). **Locked out for the day**: refused at joining for that dungeon and left out of "any"; the admission at the door checks again.
- **The short-role bonus** ("Hazard Pay", `balance.yaml` `queue.short_role_bonus`). A role is **short** in a dungeon's queue while its share of the characters
  queued for that dungeon is below its share of the composition's slots, or none of it is queued (`QueueRules.IsShort`; one tank among five slots: tanks are short
  while fewer than one in five of the queued are tanks). The `queue` message lists each dungeon's short roles, so the panel shows them before queueing. **Fixed at
  the match from what was true at joining**: a member's roles are marked short per dungeon as the queue stood when its unit joined, the `queue_match` says
  whether the bonus comes with this group, and nothing later adds it. It is a **run bonus** (`Entity.RunBonus`): given with the warp in, bound to the private
  instance of that map the character first arrives in, counted only there, and taken away when the character arrives anywhere else: for that run only. Not
  carried inside before the time to enter is over: lost. **Job change**: after the match, before entering or inside, a job change takes the bonus away
  (`bonus_lost`); it does not refuse the job change.
- **What the bonus raises, exactly.** Monsters drop no currency, so "+30% Gold" is: (1) the map's **`clear_reward`** (`MapDef.clear_reward.currency`, new with
  this task: paid by the instance system to each player inside at the clear, through `CurrencyRewardRequested` to the inventory; the sample's dungeons pay 80 and
  100, the duo trial 30), and (2) the currency of a **quest turned in inside that instance** (the daily Dungeon Run completes there). "+30% Loot": for every kill
  the carrier is credited with (it dealt damage), the monster's drop tables are rolled **once more at 30% of each chance** (`DropRoller.RollShare`), and what that
  roll drops is the carrier's by loot priority; the kill's own roll and everybody else's loot are untouched, and without a carrier no extra random number is drawn.
  Both go **through the live events' path and cap** (§6.13): the carrier's percent of a kind is the events' plus its own, cut at `events.max_bonus_percent`
  (`RunBonus.Total`); the extra roll is what the bonus adds under the cap. It raises no EXP. No number of it reaches a client: the client is told the bonus's
  name and the content's one line of text.
- **The duo trial** (`instance: duo`, VOCABULARY "Map instance modes"): a private map whose group is a duo bond (T-1019). The instance policy refuses a character
  without a bond (`no_bond`) or whose partner does not play (`partner_away`); the two share one instance whatever party they are in, and nobody else gets in
  (`max_players` must be 2). Its clear is the two's **check-in**: the duo system hears `DungeonCleared` on a `duo` map and raises `DuoCheckedIn` and the bond's
  check-in earning exactly as the Check in button does (which works as before), when both are inside; the quest system counts a duo map's clear for a
  `clear_dungeon` objective only when the objective names the map, so the trial is not the daily "Dungeon Run". The sample: `map.coffee_break` (Coffee Break),
  16 x 12 cells, ten minutes, behind the service door in the office floor's pantry; catching the Runaway Trolley clears it.
- **Messages** (the `Net/**` change, §10): `queue_join`, `queue_leave`, `queue_answer`, `queue_look` from the client; `queue` (state, own role, seconds waited,
  each dungeon with its composition, level range, short roles, whether queued and why closed, the bonus's name and text as an offer and as carried),
  `queue_match`, `queue_notice`, `queue_refused` to it. Display data only: no percent, no count of who waits, nobody else's name.
- **The client**: Queue in the party panel opens the queue panel (the role, the wait, a row for any dungeon and one per dungeon with its short roles in words,
  Queue up, Leave queue); a found group's prompt comes up by itself under a party invite and a duo ask; a carried bonus is a mark at the head of the HUD's event
  marks, its letter on the same gold tile with no time under it, and is said in the chat line ("Hazard Pay is on for this run.").
- **Measured** (§9; this machine, debug builds). Server: a tick with nothing asked and nobody to send costs the queue system two reads of an empty set, and
  takes no lock; a profile is one small record per asked character; the service works on its pulse only (4 a second), off the tick. Network: a `queue`
  message with the sample's two dungeons is about 0.5 KB (counted from its JSON shape, not captured), sent on a look (the open panel asks every 4 s), on each change of the character's place, and on a
  welcome while queued; nothing while the panel is closed and the character idle. Client, `run-e2e.ps1 -Run ui` (headless): the queue panel with three dungeons of
  the longest names, every role short, a closed row and the match prompt over it has no layout problem in the 48 combinations (6 screens x notch x 4 scales); a
  touch on the panel or the prompt never reaches the world; 1,096 UI nodes in all with every panel built (the queue panel and its prompt add 17 and 7 a row, made when first
  shown and kept); the frame path allocated 672 bytes in 98 frames with no message, as before this task (the panel's refresh is two comparisons while nothing
  changed, and one string a second while waiting). The panel redraws only when the queue's version moves or a second of waiting passes. The bonus's mark is one
  of the event marks' three slots (3 nodes). `-Run queue` and `-Run trial`, two headless clients each: 20 s and 28 s. The trial's map: 132 triangles with the
  ground, loaded in 5 to 11 ms. Draw calls were not measured anew (the panel is one more `PanelContainer` of labels and buttons like the party panel's; a
  headless run reports none).
- **Known limits.** No estimate of the waiting time. A group is exactly the composition: a party of three cannot ask for a dungeon to be started short. The
  queue's rate limit and pulse are fixed server settings (`QueueOptions`), without `--queue-*` options. A hot reload reaches the tick's queue content; the service
  keeps the content it started with until a restart, as the party service does.

### 5.3.3 Channels of hub maps (T-1025)
`Game.Server/World/Channels` (`ChannelContent`, `ChannelSystem`, `MapChannel`, `PartyChannelPolicy`), the world's part in `GameWorld`, the gate
`Game.Server/Channels/ChannelGate`; the pure rules are `Game.Shared/World/ChannelRules`; the client's `ChannelBook` and `MapChannelPanel`. Vocabulary: VOCABULARY
"Map channels", "Channel reasons", "Channel terms". A hub fills up; the crowd cap (§3) bounds what a phone draws but not how packed the place feels, and a
world (ADR-004) is the whole game. A **channel** is one of several full copies of one shared map inside a world. Everything is data: a map's `channels` block
and `balance.yaml` `channels`. No map or number is named in C#.

- **A channel is a map instance**, made by the machinery of §5.3.1 and nothing else: its own systems from the pipeline, its own tick thread (`InstanceRunners`),
  its own random stream (the map's ordinal stream, as a private instance's), its subscribers through `GameWorld.OnInstance`, the newest content after a hot
  reload. What differs from a private instance is who gets in and when it ends, so a channel has `MapInstance.Channel` (its number, who is inside) and no
  `Private`: every rule that asks "is this a private instance" (the autopilot, the respawn, the save at an exit, the dungeon queue) reads a channel as the
  shared map it is. **Channel 1** is the map's instance as the world makes it at the start (`GameWorld.TryGetInstance` finds it) and never closes. The
  pipeline carries which maps have channels and whom an arrival follows (`SystemPipeline.Channeling`, set by `ServerPipeline.Create`).
- **The content.** `channels: { players, max }` on a map with `instance: shared`: `players` (1 to 1000) is how many characters a channel holds before
  arrivals go elsewhere, `max` (2 to 20) the most channels open at once. `balance.yaml` `channels`: `switch_cooldown_seconds` (30), `empty_close_seconds`
  (300), `remember_seconds` (1800). A block on a private map or a number out of range is a load error. The sample: the plaza and the office floor, 60
  characters and 6 channels each (the phone draws 50, `aoi.max_visible`, so a full channel is a full screen). The office floor has them because it is where
  everybody stands still (the Bundy clock, storage, the job desks, the dungeon doors); it has no monsters, so a channel of it is cheap.
- **Who counts.** A channel's load is every character inside it or let in and still on its way (`MapChannel.Inside`, under the world's lock, as a private
  instance's cap is counted): players, players in their disconnect grace period, and characters standing as a stall without their owner. The world's
  population (the gateway's player slots, §10) is counted as before: a channel changes where a character stands, not whether it plays.
- **Arrival** (`ChannelRules.Choose`, pure; decided by the world under its lock, in phase 3 of the tick the character leaves from, or on the login's
  thread). Every way onto a channeled map goes through it: a login, a warp cell, a respawn on another map, the way out of a dungeon, the duo
  teleport. In this order:
  1. the channel of the **party's leader**, then of the **duo partner**, if they stand on that map and their channel has room (`PartyChannelPolicy`; a
     teleport to the partner names it first);
  2. the channel the character **last stood on** of that map, while it is open and has room (`Entity.LastChannels`, by the channel's serial, which no other
     channel of the run has: a closed channel's number is given again, its serial never);
  3. the **fullest channel that has room**, the lowest number among equals, so channels fill before another opens;
  4. a **new channel**, with the lowest free number from 2, while fewer than `max` are open;
  5. the **least full** channel, the lowest number among equals: a soft cap. Nobody is refused entry to a hub.
  A warp to a cell of the map the character is on stays on its channel (§5.3.1's rule), except the duo teleport, which goes to the partner's channel while
  that has room and else lands on the partner's cell of the caster's own channel.
- **A login.** A character that enters the world is new to the server (a new entity): it has no party, and its bond reaches the roster a moment after the
  spawn, so a login follows nobody. It goes back to the channel it left the world on (rule 2): the world keeps a leaving character's channels by its
  permanent id (a development login: by its name) for `remember_seconds`, in memory. **Nothing is saved**: channels do not survive a restart, so a saved
  number would mean nothing; no `Persistence/**` change. A resume and an account's takeover find the character where it stands, which is its channel.
- **The list** (`channel_list`, and with every fresh view of a channeled map): the open channels by number with how many characters each holds, how many
  other members of the reader's party and whether its duo partner are on each, the reader's own channel, what a channel holds, and the seconds until its
  next switch. Counts only: no name, no cell.
- **The switch** (`channel_switch`: a number, never a cell or a map). The gate first (a rate limit per account, `rate_limited`). On the tick the channel
  system decides what is the player's own, in this order: `not_channeled`, `dead`, `in_combat`, `trading` (a trade is open), `stall_open`, `on_cooldown`.
  What is the channel's is decided by the world in phase 3 of the same tick, under its lock, so two players who ask for the last place never both get it:
  `unknown_channel`, `same_channel`, `channel_full`. A switch that goes through is a map change to the **same cell** of the other instance: the old channel
  raises `ChannelSwitched` and `EntityLeftMap`, the new one `EntityEnteredMap`; statuses end as on any map change (the other channel is another world with
  its own clock), whatever a warp ends ends (a walk, an attack, a cast, an open dialogue), the view is a fresh snapshot followed by `channels`, and
  the cooldown starts (`Entity.ChannelReadyAtMs`, on the clock, so it holds on every channel; not saved). A refused switch changes nothing, starts no
  cooldown and is followed by the list as it stands. Following the duo partner by teleport is not the player's own switch and starts none.
- **Closing** (`ChannelSystem`, on the channel's own tick; one comparison on every other map). A channel other than the first that has held no player for
  `empty_close_seconds` asks the world to let it go; the world refuses while anybody is inside or on the way in. A closed channel leaves the world's list,
  its tick thread ends, its monsters, NPCs and ground items are gone with it (`InstanceDropped`), and its number is free.
- **What belongs to a channel**, because each is an instance with its own systems:

  | Thing | Rule |
  |-------|------|
  | Monsters, their spawns and respawn timers, ground items, ground zones, auras | each channel has its own: a kill on one changes nothing on another |
  | NPCs, scheduled NPCs, guards, checkpoints, safe zones | in every channel, from the same grid and the same calendar (§6.12: instances see the same instants, at most a tick apart) |
  | Live events (§6.13) | on in every channel; the world-wide announcement is said once (the announcer hears the instances the world started with, and channel 1 is one of them) |
  | **Vending stalls** (§6.18) | a stall belongs to the channel it was opened on: one stall a cell **per channel**, seen and bought from on that channel only. Its owner does not switch while it is open (`stall_open`). A **stall without its owner** is a character of its channel: it counts toward the channel's load and keeps the channel open. The owner's next login takes the character over where it stands, so it is back on the stall's channel. After a restart there is no stall and one channel |
  | **Map chat** | per channel: a line on the `map` channel is heard by whoever stands on the speaker's channel (`ChatPeer.Channel`; 0 on every map without channels) |
  | Whisper, party chat, guild chat | world-wide, as before |
  | Party, duo bond, guild | world-wide: a party's members may stand on different channels; the list says how many are on each. Party EXP sharing, auras and the duo's range need the members in one instance, as on any two maps |
  | An invite by a tap on a player | only somebody in view, so on the own channel |
  | Dungeon doors and the dungeon queue | work from any channel (a private instance is the party's, whatever channels its members came from); the way out leads back by the arrival rule, so to the channel a player left |
  | Save point, respawn | a cell of a map: a respawn on the map the character died on stays on its channel, one on another map goes by the arrival rule |
  | The world's population, the player limit, staff tools | unchanged: by character, not by channel. The admin status lists each channel under its map id, as it lists private instances |

- **Messages** (the `Net/**` change, §10): `channel_list`, `channel_switch` from the client; `channels` to it (own only). A refusal is a `rejected` with a
  "Channel reasons" term. Display data only: numbers and counts; the client is never told who is on a channel, and never decides anything.
- **The client** (§7.4). On a map with channels the HUD's connection line reads "Channel 2" where it reads "Online" elsewhere (the same place and colour:
  it says the character is online, and where). The full map's heading (opened by the corner map, or by Map in the chat panel) has a channel button beside
  the map's name; it opens the channel list: where the character is and the wait until the next switch, then a row per channel with its load, who of the
  party and whether the duo partner is there (in words, and in the event marks' gold), and Switch, or "You are here" or "Full" in its place. The list asks
  the server again every 4 s while open. A switch that went through is said on the flash line; a refusal says its reason there. The HUD got no new
  button: it has no room for one (§7.4), and the channel is a property of the place, so its control is with the map.
- **Measured** (§9; this machine, debug builds). Server: opening a channel of the sample's plaza, with its first two ticks, took 3 to 5 ms in a
  test (`ChannelRulesTests`; 32 entities after them); it happens on the thread of whoever arrives, at most `max` - 1 times per map between two
  closings. The channel system costs a map without channels two comparisons a tick, a channel with nothing asked three more; the list is built only when asked
  for or with a fresh view (one lock, one small array). Each open channel is one more tick thread and one more copy of the map's simulation, bounded by
  `max` per map (the sample: at most 10 extra threads for its two hubs). Network: a `channels` message of six full channels with party and duo marks is
  305 bytes of JSON; one with every fresh view of a channeled map, one every 4 s while the list is open, none otherwise. Client, `run-e2e.ps1
  -Run ui` (headless): the channel list with twenty channels of the largest numbers, every row with party members and the duo partner, and the full map's
  heading with the channel button at its longest have no layout problem in the 48 combinations (6 screens x notch x 4 scales) each (the first build failed
  the smallest screen: the button's text minimum at the font of the screen laid out before held the map's panel 34 units too wide for a frame; its text is
  clipped to the button now); a touch on the list never reaches the world; 1,379 UI nodes with every panel drawn once (the list: 7 a row, made when
  first shown and kept: six rows on the sample's hubs, twenty in the check); the frame path allocated 384 bytes in 95 frames with no message, as before
  this task (the HUD's part is one comparison a frame for the connection line, the map's one for its button, the list's nothing while closed and one
  string a second while a wait runs). The two more layout matrices took that run's client from about 500 s to 561 s of the script's 720 s. `-Run
  channels`, three clients on one server: 30 s headless, the same with the leader windowed at 1280x720. Draw calls were not measured anew
  (the list is a `PanelContainer` of labels and buttons like the queue panel's, made when first shown; a headless run reports none).
- **Known limits.** One tick thread per open channel. A map's `channels` block and the `channels` section are read when the world starts: a hot reload
  (§5.5) does not reach them until a restart. A login follows no party leader or duo partner (above). The party panel and
  the minimap show a member's map and cell, not its channel: a member on another channel of the same map is marked where it stands there. Staff tools do
  not name channels (the admin status lists instances by map id). The remembered channels are in memory: a restart
  forgets them, with the channels themselves. The gate's rates are fixed server settings (`ChannelGateOptions`), without options.
- **The sample**: `map.starter_meadow` (Sinag Plaza) and `map.office_floor` (Sinag Tower, 12F): 60 characters a channel, 6 channels; 30 s between
  switches, 5 minutes empty, 30 minutes remembered.

### 5.4 Server content vs client content
The server loads everything. The client gets only what it needs to display: names,
descriptions, asset keys, skill targeting info, UI text. That is the **client bundle**.

- `dotnet run --project src/Game.Tools -- export-client [out.json] [--content dir] [--check file]` writes the bundle from the
  loaded registries (default `build/client-content.json`, gitignored; never commit a generated bundle) and prints its content hash.
  `--check <file>` writes nothing and exits 1 when the file differs from what the current content produces. The bundle is packed into the app.
- **Whitelist, not blacklist.** `Game.Shared/ClientContent` holds one plain record per definition type, and
  `Game.Content/ClientBundle/ClientBundleBuilder` copies each field by hand. A field added to a server definition reaches the client
  only when someone maps it there; a test fails if a client record gains a field without the table below changing.
- **Format:** `format_version` (now `8`; 2 added the sound keys, 3 the appearance options, 4 item `card_slots` / `refinable` and the `refine` steps, 5 dropped the dialogue graphs and an NPC's dialogue id: the server runs dialogue, T-601; 6 added `currency_name`, T-602; 7 added the looks of jobs and the start job, T-706; 8 added the outfits, T-708; later optional fields, left out when empty, kept 8: zone `camera` and `team`, and T-1046's skill costs, item lines and `boss`) is the first field. The client refuses a bundle with a version it does not know. Bump it
  on any change to the bundle's shape.
- **Canonical output:** compact JSON, UTF-8 without BOM, one final `\n`, fixed property order, lists ordered by id,
  integers and booleans only, non-ASCII (and `<>&'"+`) escaped as `\uXXXX`, null values left out. Two exports of the same content are byte-identical on any OS.
- **Content hash:** SHA-256, lowercase hex, over the bundle JSON **without** the `content_hash` property and without the final `\n`.
  The file is the same JSON with `"content_hash"` inserted right after `format_version`. The server computes the same hash with the same builder at
  boot and logs it. Only displayed data is in the bundle, so a change to drops, monster stats, formulas, balance, EXP or spawns does **not**
  change the hash (a balance hotfix needs no app update); a change to any displayed field does.
- **Login check** (§10): a client whose hash differs gets `bye update_required`. A missing hash is allowed in development (logged) and refused elsewhere.

| Definition | In the bundle | Never in the bundle |
|------------|---------------|---------------------|
| Items | id, name, description, kind, icon, ground visual, equip slots (card slots for cards), weapon type, worn visual, use and equip sound keys, card slot count and `refinable` (T-402); what the item sheet prints (T-1046): `weight`, `min_level` and `jobs` (equipment's limits), `weapon_attack` (a weapon's own number), `modifiers` of equipment and cards as `{stat, op, amounts}` (see below); a weapon's `attack_range` (T-1063: where the own character's predicted walk toward a monster stops) | prices, stack size, consumable effects and cooldown, element, a modifier's formula |
| Refine (`refine.yaml`) | `max_level`, per level: `success_percent`, material item and quantity, failure outcome (all of it: it is what a player decides on) | — |
| Skills | id, name, description, max level, passive, target range / ground / friendly, area shape (`square`) and radius, cast time **only if a plain number**, animation id, icon, vfx, sfx; by level, as numbers (T-1046, see below): `sp_cost`, `currency_cost`, `cooldown_ms`, and `cast_times_ms` when the cast time changes with the level | every formula as text, effects and their numbers, passive modifiers, triggers, auras, weapon requirement |
| Jobs | id, name, description, parent job, usable weapon types, model, icon, skill tree (skill, max level, required skills), look: cloth colour and pieces (model, gender, slot; T-706) | stat bonuses, change requirements, EXP table id |
| Statuses | id, name, description, buff or debuff, icon, vfx; `aura_radius` (T-1092 batch b: how far its aura reaches in cells, the widest of its auras, left out when it has none: where the client draws the aura's ring) | effects, tick interval, stacks, tags, `prevents_*` flags, an aura's side, status and conditions |
| Monsters | id, name, model, sound keys (aggro, hit, die), `boss` when true (T-1046: the HUD draws the boss frame) | level, race, size, element, stats, attack range, hit radius, EXP, drop table links, AI, phases and their thresholds, schedule |
| NPCs | id, name, title, model, portrait, look (T-1100: appearance ids, the worked-out cloth colour, piece keys) | dialogue id, schedule, the look's job id |
| Dialogue | — | the whole graph: nodes, texts, conditions, actions and quest ids (the server runs it and sends one node at a time, T-601) |
| Quests | id, name, description, giver NPC, display text of each step | prerequisites, objectives and counts, rewards, repeatable flag |
| Maps | id, name, scene, music, ambience key, width, height, cell flags (`walkable`, `blocks_los`; base64, as in the grid file), warps (cell, target map, target cell), NPC placements, zones | `spawns`, `source_scene_hash` |
| Outfits (T-708) | id, name, description, icon, the colour roles it takes, pieces (slot, model, gender) | — (an outfit has nothing else: no stats, effects, requirements, prices or drops) |
| Appearance | genders (body model, faces, hairstyles, defaults), skin tones and hair colours: ids, names, asset keys, colours; the job a new character starts in (the creation preview wears its look, T-706) | — (cosmetic only) |
| Elements, stats | element ids and stat ids, for labels | element multipliers, derived-stat formulas |
| Balance | `currency_name` (the bag shows the balance with it, T-602); `unarmed_attack_range` (`combat.player_attack_range`, T-1063) | every other number of `balance.yaml` |
| Schedules (T-1014) | — | all of it: ids, names, windows; and the calendar's time zone and reset times |
| Live events (T-1015) | — (the name, description and end time of the events that are on arrive in the `events` message, §6.13) | all of it: ids, schedules, bonus kinds and percents, the cap, announcements |
| Daily tracks (T-1016) | — (names, today's numbers and marks arrive in the owner's `track` message, §6.14) | all of it: ids, entries and points, milestones and their rewards, the voucher numbers; a quest's `reset` |
| Duo bond (T-1019) | — (the card's option lists with their names, the level's and the unlocks' names arrive in the owner's `duo_profile` and `duo` messages, §6.16) | all of it: affinity per kill and per check-in, the daily cap, every level's threshold, the range, the cooldowns |
| Dungeon queue (T-1021) | — (the own role, each dungeon's name, composition, level range and short roles, and the bonus's name and text arrive in the owner's `queue` message, §5.3.2) | all of it: a job's `role`, a map's `queue` and `clear_reward`, the `queue` section with the bonus's kinds and percents |
| Risk modes (T-1023) | — (each mode's name, description, risk text and pouch name, the mode that is on and the pouch arrive in the owner's `risk` message, §6.17; the status is a status like any other) | all of it: a mode's bonuses and percents, the status's interval, the pouch's rules, the cooldown |
| Vending stalls (T-1024) | — (the rules of opening one and the own stall arrive in the owner's `stall` message, another player's listings in `stall_shown`, §6.18; the sign on a player is a "Stall signs" term in its view record) | all of it: the `vending` section; where a stall may stand is in the map's zones, which the bundle has |
| Channels (T-1025) | — (the channels of the map the character stands on, the one it is on, what a channel holds and the wait arrive in the owner's `channels` message, §5.3.3) | all of it: which maps have channels, a map's `channels` block, the `channels` section |
| Guild wars (T-1026) | a `team_base` zone's `team` with the map's zones (what the client paints a base in); everything else arrives in the owner's `war`, `war_match` and `war_result` messages (§6.19): names, phases, times, scores, who holds a point, the teams of the fighters inside | all of it: the `war.*` definitions (schedule, team size, score, rewards, respawn numbers), a map's `instance` and `hostility`, the `war` section (the PvP damage scale, the rematch cut) |
| — | — | drop tables and chances, `formulas.yaml`, `balance.yaml`, EXP tables |

**Numbers worked out at build time (T-1046).** The skill panel shows what a cast costs and the item sheet prints stat lines. Those are formulas on the server, and the
client must not get a formula it would have to evaluate. So the builder evaluates them and writes whole numbers:

- A skill's `sp_cost`, `currency_cost`, `cooldown_ms` and `cast_times_ms` are lists by level: **one entry** when every level gives the same, else **one entry per
  level**, 1 to `max_level`. Each is the formula's own number, floored and never below 0 as `SkillRules` floors it (a test compares every skill and level with
  `SkillRules`). Left out when 0 at every level, for a passive skill, and when the formula reads anything but `level`: a cost that depends on the character is not
  shipped at all (no skill of the content has one today). They are **base values**: the caster's `sp_cost_mod`, `cooldown_mod` and `cast_time_mod` are not in them.
- An item modifier's `amounts` is one entry when the value is the same at every refine level, else one per refine level, 0 to `refine.max_level`. A line whose
  value reads anything but `refine`, or is not a whole number, is left out.
- They are display hints. The server charges, cools down and applies modifiers by its own definitions; a client that changed these numbers changes only what it draws.
- The hash covers them: a change to a skill's cost, a cooldown, an item's weight or a stat line now needs a new bundle. Effects, drops, monster stats and
  `formulas.yaml` still do not.

The leak tests (`tests/Game.Tests/ClientBundle`) fail if a key names server-only data (`drop`, `chance`, `spawn`, `formula`, `ai`, `exp`, `respawn`, `hp`, `atk`, ...),
if a server-only value (formula, scene hash, `drop.*` / `exp.*` id) appears, or if server-only fields set to unique values change a byte of the output.

### 5.5 Hot reload in development (T-801)

`Game.Server --hot-reload` (off by default) watches `content/` and the theme's `asset-manifest.json` and swaps a valid change into the running server
without a restart. How to use it: [CONTENT_EDITING.md](CONTENT_EDITING.md).

- **Who may.** A debug build (`dotnet run`), `--environment Development`, and a gateway on a loopback address. Anything else (a release build, another
  environment, `--net-bind-address 0.0.0.0`) refuses the option at start, with the reason, and the server does not start (exit code 1; `HotReloadGate`).
  The option is never on in production, and the server never writes a content file.
- **Loading.** 300 ms after the files go quiet (`ContentReloader`; an editor's `*.tmp` files are ignored), the whole set is loaded and validated off the tick
  threads by `ContentBoot`, exactly as at boot: every rule, every cross-reference (hard rule 5), the theme's asset keys. Then the systems' content is built
  (`ServerContent.Build`, which runs the boot checks of the movement, AI, AOI, combat and inventory numbers). A set with any error is **refused**: the errors are
  logged as `validate` prints them and the running content stays. A set whose content is the same (a comment, white space) does nothing.
- **What cannot reload (v1)** refuses the whole reload with a plain `NEEDS A RESTART` line naming it, so what runs is always one validated set, never a mix
  (`HotReloadRules`): map grids and map definitions (instances are built on them at start); removing an item, skill, job, quest or outfit (a playing character may
  hold it, and only a load sets such things aside, §3 "Loading"); `appearance.yaml` and the `balance.yaml` sections `aoi`, `calendar`, `characters`, `guild`, `inventory`,
  `new_character` and `party` (read once at start outside the tick: the AOI grids, the account, guild and party services, the gateway's own inventory messages,
  the new characters' start, which every login must see the same, and the calendar's time zone, reset time, week start and check interval, T-1014: a game day that
  moved under a running server could go back). **Schedules reload live**: each instance compares the new calendar with its view by schedule id, so a schedule whose
  state the edit changed ends or starts once, one that is gone and was active ends, and a new one that is active starts. **Daily tracks reload live** too (T-1016):
  a character's standing is kept by track id, and points already earned stay as they are.
- **The gateway reads the live set** (`LiveContent`; scope widened by the lead on 2026-11-28): its own-player `exp`, `skills`, `stats`, `quest_log` and `wardrobe`
  messages (`OwnProgress`) and the stat sheets of logins (`NewCharacters`) take one snapshot of the content in effect per message or login, so jobs, skills,
  quests, EXP tables and outfits reload live and no answer mixes two sets.
- **The swap** (`MapInstance.ApplyReload`): the new set is handed to every instance, and each swaps it in at the start of its next tick, before that tick's intents,
  all at once for the instance (instances may be up to one tick apart). Per kind:

  | What | On a swap |
  |------|-----------|
  | numbers in definitions, formulas, the other `balance.yaml` sections, drop tables, statuses, dialogue, shops, refine, elements | apply from that tick |
  | monsters | **every** monster is removed (not killed: no EXP, no drop) and the map's spawns are filled again in the same tick with the new definitions; summons and corpses go. Every monster, not only changed ones: a monster is built from many definitions (skills, statuses, drops, formulas), and respawning all is the one rule that is never half stale. A monster whose definition vanished (only one that no map spawns can) is gone and not spawned again |
  | NPCs | removed and placed again from the grid with the new definitions; open dialogues end (`warped`) |
  | players | stay connected and in the world. Each is taken off the map and put back on its cell as a same-map warp (`EntityLeftMap` / `EntityEnteredMap`, reason `warp`), with a stat sheet built from the new content; worn items and passives go back on it from the new definitions, HP and SP stand (a dead player stays dead), statuses end. What belongs to a moment ends as on a map change: a cast or auto-attack, a pending pick-up, an open trade, an autopilot run |
  | ground items | stay (an item cannot vanish: removing one needs a restart) |
  | the database | nothing is written by a reload. Saves go on as usual; the character loader checks every later load against the new set |

  Events still waiting from the last tick's handlers are dispatched at the swap, a tick early. On the sample content a swap took 5 ms on the hollow and
  30 ms on the meadow (40 entities removed and spawned again, one player); the first one in a process also pays the JIT. Development only, so no budget is set.
- **Clients.** When the display bundle's hash changed, the gateway wants the new hash from then on (a client packed with the old one gets `update_required` at its
  next sign-in, as at boot) and sends every playing session one `content_changed` with the new hash (§10; the one `Net/**` change of T-801). v1 does not take a
  bundle while it plays: the client's HUD says "Content changed on the server. Restart the game to see it." on the announcement line until the game is restarted.
  A change to server-only data (monster stats, drops, formulas) keeps the hash and sends nothing. The bundle is still built by the same whitelist (§5.4, hard rule 11).
- **Not reloaded:** what outside the tick read content at start (the admin API's checks in `Admin/**`, the account service, the gateway's own inventory messages);
  the rules above refuse what would make them disagree with the tick.

### 5.6 The content editor (T-801)

`dotnet run --project src/Game.Tools -- editor` serves a small local web page for the common kinds: items, monsters, skills, NPCs, dialogue, shops and quests
(`ContentEditor.FirstKinds`: the kinds a designer touches most, with mostly plain fields; jobs, statuses, drops and outfits are next; maps and the root files are not
offered). How to use it: [CONTENT_EDITING.md](CONTENT_EDITING.md).

- **Loopback only, no sign-in.** It listens on 127.0.0.1 (or `::1`) and refuses any other `--host` (exit code 2). It answers only requests whose `Host` is a loopback
  name, and a save must come from its own page (a JSON body with an `X-Editor` header, which a form or another site's page cannot send).
- **Driven by the schemas.** A kind is a content folder whose generated `schemas/*.schema.json` (matched by title to `ContentLayout.Folders`) exists; the page
  builds each form from the schema at run time (types, enums, required, descriptions). A string whose pattern names a namespace (`^item\.`) is a reference and offers
  the ids that exist with that prefix, from the content and from the theme's asset keys. No C# or page code lists a kind's fields (hard rule 2). A document's
  `id` is shown, not editable (a new id is a removal and an addition), and the editor changes existing documents only.
- **Every save validates the whole set first**, exactly as `validate` does (every rule, the JSON Schemas, the map scenes), on a copy of `content/` in a temporary
  folder with the change, and writes nothing when there is an error: the page lists the errors with file, line and path. A file changed on disk since it was opened
  is not overwritten. A save takes a few seconds on the sample content (the whole check).
- **Writes.** One file per save, atomically: a temporary file beside it, flushed, then a replace. A save that only changes values edits each value where it stands
  (YamlDotNet's marks), so comments, key order, quoting and layout are kept byte for byte. A save that changes the shape (a key or list item added or removed) writes
  the document again: key order is kept and new keys follow, but **comments are lost** (YamlDotNet's model has none), flow lists become block lists, and only the
  `yaml-language-server` line at the top is kept. The page says which happened.
- With a server running `--hot-reload` on the same `content/`, a save is live within about a second.

## 6. Core mechanics model

### 6.1 Stats & modifiers
`FinalStat = (Base + ΣFlat) × (1 + ΣPercent)` evaluated in priority order.
Modifier sources: base allocation, job bonus, equipment, cards, refine, statuses.
Each modifier carries its source so it can be removed cleanly (unequip, buff expiry).
Derived stats (ATK, MATK, DEF, HIT, FLEE, CRIT, ASPD, MaxHP, MaxSP, move speed) come from formulas.
An `override` modifier replaces the final value (flat and percent included; the latest added wins).
**Listed stats** (T-1030): a sheet's base may give a derived stat outright (`StatBlock.SetListed`), which is how a monster's `stats` are applied: the listed
value stands in for the formula as the stat's **base**, so flat and percent modifiers count on top of it (a DEF or MDEF shred, a slow, an attack cut on a
monster), where an `override` would ignore them. With no flat and no percent on the stat the result is the listed number itself, bit for bit, so a monster
nobody debuffed has exactly the numbers of its file. An `override` modifier still wins over a listed value (a root's `move_speed` 0). Until T-1030 a monster's
listed stats were `override` modifiers, and no flat or percent modifier moved them.
**Bonus stats** (T-1001: `crit_damage`, `damage_dealt`, `damage_taken`, `heal_power`, `heal_taken`, `skill_range`; T-1004: `threat`, read by the monster AI, §6.6; T-1006: `cooldown_mod` and `sp_cost_mod`, read where a player's cast is paid, §6.5; T-1009: `shop_buy_mod` and `shop_sell_mod`, read where a shop prices a purchase or a sale, and `item_power` and `item_cooldown_mod`, read where a consumable is used, §6.8; units in VOCABULARY "Derived stats")
and T-1019's `exp_gain` (read where a kill's EXP share is granted, §6.7 and §6.16)
are derived stats that need no formula: a derived stat without one has the base 0, and 0 is "no bonus" for all fourteen (percent points, or cells), so they
change no number until a modifier moves them. That neutral base is the pipeline's own default, not a `balance.yaml` number: there is nothing to tune in
"no bonus", and a fork that wants a base writes a `derived` formula for the stat. `StatSheet.GetMultiplier` turns a percent stat into
(100 + value) / 100, never below 0.

### 6.2 Formulas
Expression strings in `content/formulas.yaml`, evaluated with a sandboxed expression
library. Variables are whitelisted (stats, levels, skill level, target stats). Compiled once at load.
**Situation variables** (T-1001: `hp_percent`, `t_hp_percent`, `distance`, `carried_weight`) describe the fight at the moment an effect or an attack
resolves. The effect runner and the resolver fill them (`EffectActor.HpPercent` / `CarriedWeight`, `AttackContext`), so they are valid in effect formulas
and the combat formulas only; a formula evaluated outside a fight (a cost, a timing, a modifier, a derived stat) is checked against
`FormulaSymbols.Standing` and refuses them at load.
**Trigger variables** (T-1006: `event_amount`, `event_sp_cost`) are what the event that fired a trigger carried. The runner fills them while it runs a trigger's
effects (`EffectRunner.RunTrigger`; through `AttackContext` for the resolver) and `TriggerRules.Chance` for the trigger's `chance`; everywhere else they are 0, and
every other formula is checked against `FormulaSymbols.Fighting` (the whitelist without them), so reading one outside a trigger is a load error.

### 6.3 Effects
Skills, consumables, cards and statuses are lists of **effects**. Effect types are the
only place gameplay behavior lives in code (see VOCABULARY.md). New skill = new YAML.
New *kind* of behavior = new effect type + tests.

- **One runner** (T-501, `Game.Shared/Effects/EffectRunner`): pure and deterministic, so the server and `stats --duel` run the same code. It runs a compiled
  effect list (`EffectLibrary`: every skill, consumable and status compiled once at boot) for a caster, a primary target (an entity, a ground cell, or both)
  and a skill level, with the instance's random source and tick clock. It decides every number; an `IEffectWorld` applies the outcome and raises the
  events. On the server that world is combat's (§6.7), because `damage` must take the auto-attack's HP, death and EXP-share path.
- **Numbers** come from the effect's own formulas and `formulas.yaml`, with the caster as caster variables, the target as `t_` variables and `level`.
  `damage`: `CombatResolver` with the effect's multiplier and element (a status tick always lands and never crits: no rolls). `heal` / `restore_sp`: the
  amount, floored, never below 0, never above max. `apply_status`: `chance` (a roll only strictly between 0 and 1) then `duration_ms` (0 or less applies
  nothing). `remove_status`: every status with a listed id or tag (T-1003: optionally only buffs or only debuffs, and at most `max_count`, newest first). `modify_stat`: in a status's `on_apply`, a modifier with the source `status:<id>` (§6.1).
- **Damage options and bonus stats** (T-1001), all in `CombatResolver`, so skills, status ticks and auto-attacks share them. `ignore_def`: the damage
  formula alone sees `t_def` and `t_mdef` scaled by 1 minus the share (clamped to 0..1; a defence below 0 is left alone), so `formulas.yaml` needs no pierce
  variable and every other formula of the hit (the multiplier, the chances) sees the real defence. `true_damage`: as `ignore_def` 1 and an element
  multiplier of 1. `always_crit`: a landed hit is critical and no crit roll is drawn. Then, after the element multiplier and the damage modifiers: × the
  attacker's `damage_dealt` × the defender's `damage_taken` (each (100 + stat) / 100, never below 0), and a crit multiplies by
  `crit_multiplier` + `crit_damage` / 100 (never below 0). `heal`: the amount × the caster's `heal_power` × the target's `heal_taken`, then floored.
  With the situation variables (§6.2) an execute, a distance bonus or a weight scaling is a `multiplier` expression, not code. A stat at 0 multiplies by
  exactly 1, so content that does not use them resolves to the same numbers as before.
- **Order.** Effects run in list order on the primary target; one on a dead or vanished target is skipped (a killing `damage` ends the list there).
  `area` collects its targets first, then runs all its children on one before the next: living entities within `radius` (Chebyshev) of its center (the
  ground cell, else the target's cell, else the caster's), on the caster's side (`friendly`, the caster included) or the other side (players and monsters
  are the two sides in v1), in line of sight of the center, never a player in a safe zone for a hostile area; ordered by distance from the center, then
  entity id. The area's `friendly` must match its skill's `target.friendly` (load error otherwise).
- **Moves.** `knockback` pushes the target away from the caster (in an area, from its center) along the nearest of the 8 directions, one cell at a time,
  stopping before a cell that is not walkable or a diagonal that would cut a corner; `teleport` sends the caster to its save point (a player's: the respawn
  point of its map, until save points exist), a cell (of another map with `map_id`) or a random walkable cell of its map. Both are warps (phase 3);
  movement ends an interrupted walk with `warped`, and observers see a cell change (the client glides or snaps, §7). Forced moves ignore `prevents_move`.
  **T-1005** (terms and the full rules in VOCABULARY "Forced movement"; geometry in `ForcedMove`, one step rule for everything that goes cell by cell):
  - *`pull`* is the inverse of `knockback`: the target comes toward the caster (in an area, toward its center), re-aimed along the nearest of the 8
    directions each cell, by the same wall and corner rule, and stops on a cell next to it (never on it). Event `Pulled`; the move is the same warp.
  - *`teleport` with a `mode`* is a blink of the caster on its own map; the runner picks the cell and the world warps (`IEffectWorld.Blink`, event
    `Teleported`). `behind_target`: the target's neighbour on the far side from the caster, else the target's other neighbours in a fixed order going
    round it from there (45° clockwise, 45° counter-clockwise, 90°, 135°, the cell in front last), else the caster stays. `away`: `cells` cells straight
    away from the target (a ground skill: from its cell; no target: opposite to the caster's facing), by the step rule. A blink that finds no cell, or
    would not move the caster, raises nothing, and the rest of the effect list runs either way.
  - *Who may be moved.* Combat refuses a `knockback` and a `pull` (nothing is raised, nothing moves) for a monster whose definition is `immovable`
    (server only, not in the client bundle) and for a player standing in a safe zone when the mover is of the other side. A blink is the caster's own
    move and is never refused: it may enter a safe zone.
  - *One tick.* Warps are applied in phase 3, so within one effect list every effect still sees the cells from before the moves ("blink behind, then
    hit" resolves the hit from the old cell); the last warp of a tick decides where an entity moved twice ends. A cell with a warp on it is an ordinary
    cell for a forced move: only walking onto it takes the warp. Nothing here is sent to the client beyond the cell change it already shows for a knockback.
- **Summon** asks the spawner (`SummonRequested`): the summons are ordinary monsters with `Entity.Owner` set, created on a random walkable cell within one
  cell of the target cell. **Cap:** an owner has at most the effect's `count` live summons of that monster (casting again tops them up). They are never
  respawned and are despawned after `duration_ms` (or as a corpse when killed). **Allied summons** (T-502): a summon of a player has `Entity.SummonedByPlayer`, which
  puts it on the players' side (`Entity.OnPlayerSide`) for every side check (skill targets, `area`, auto-attack). It is described in §6.6.
- **Statuses** (`StatusSet` on `Entity.Statuses`). **Stacking:** applying a status the bearer lacks starts it (1 stack); again below `max_stacks` adds a stack
  and runs `on_apply` once more (a stacked `modify_stat` counts per stack); at `max_stacks` it only refreshes. Either way its end becomes the later of the
  current end and now + the new duration, its tick schedule stays, and the newest applier becomes its source. `on_tick` runs once per stack every
  `tick_interval_ms` of simulated time, with ticks at or before the end included (8 s of 1 s poison = 8 ticks), then the status expires (`StatusExpired`),
  all on the instance's tick clock. Tick damage is credited to the applier (kill credit; the EXP share while it is on the map). Every status ends on death
  (`died`) and when its bearer arrives on another map (`warped`; each instance has its own tick clock and the applier stays behind); a warp within the map
  keeps them. Removal always takes the `status:<id>` modifiers off. `prevents_move`, `prevents_attack`, `prevents_skills` are read through
  `Entity.CannotMove` / `CannotAttack` / `CannotUseSkills` by movement (`cannot_move`), combat (`cannot_attack`; a running auto-attack pauses) and skill
  resolution (`cannot_use_skills`).
- **Damage intake** (T-1002; fields in VOCABULARY "Status damage fields"). Nothing but this stage stands between a resolved hit and HP:
  `EffectRunner.TakeDamage`, called by every world where it applies damage (the server's `CombatSystem.Land`, the duel), so auto-attacks, `damage` effects
  and status ticks share it and players and monsters are treated alike. The bearer's statuses act in a fixed order, each on what the one before left:
  **`immune`** (all of it; nothing else acts), **`redirect`** (each status's share, floored, goes to its applier if that is another living entity of the
  instance within `redirect_range` and the world accepts it: not a player in a safe zone), **`absorb`** (the pools soak; an emptied one ends its status,
  `depleted`), **`on_lethal`** (what is left would take the last HP: it is lowered to HP − 1 and the cooldown starts). The world applies the rest to HP and
  then asks the runner for the reactions: `RunLethal` (the prevented death's effects, on the bearer) and `RunStruck` (`on_struck`, on the attacker of a
  landed attack within `struck_range`, unless the hit killed the bearer).
  - *Evaluated when applied.* The `absorb` pool and the `redirect` share are numbers on the active status (`ActiveStatus.AbsorbLeft`, `RedirectShare`), from
    the applier's stats, the bearer's as `t_` and `level` at application; the stacking rule above decides how a re-application changes the pool.
  - *No loops.* A redirected share is landed with `redirected` set: it is never redirected again and triggers no `on_struck`, so two bearers guarding
    each other split one hit once. The reactions run as status effects (they always land, never crit, result `status`), and status damage triggers no
    `on_struck`. `on_lethal` starts its cooldown before its effects run, so damage they deal to the bearer cannot be prevented again.
  - *The lethal cooldown lives on the bearer*, in its `StatusSet` by status id (`Entity.Statuses` stays with the entity when its statuses end), in the
    map's simulated time. So expiry, removal, re-application, death and respawn keep it; leaving a map turns it into time left and arriving counts it from
    the new clock (`SuspendCooldowns` / `ResumeCooldowns`, as `SkillCooldowns` does). It is not saved with the character: like the statuses, it ends with
    the session.
  - *What a delta shows.* `DamageDealt.Amount`, and so the wire's `hits`, is the damage that reached HP. A hit that lost all of it is `immune` or
    `absorbed` with 0; the applier's share is its own `DamageDealt` with `redirected`, raised before the bearer's so the attack link observers see (§10)
    ends on the entity that was attacked. Pools, shares and cooldowns are in `DamageAbsorbed`, `DamageRedirected` and `DeathPrevented` on the server's bus
    only (hard rule 11).
  - *Aggro.* The monster AI reads `DamageDealt` as before: a hit provokes its target whatever the intake left of it (absorbed and `immune` hits too, as a
    miss does), and a monster that takes a redirected share is provoked by the original attacker. Kill credit and EXP: §6.7.
- **Status rules** (T-1003; terms in VOCABULARY "Status rules"). Five additions, all data, so a sleep, an interrupt, a limited dispel, a detonate and a drain are YAML:
  - *`breaks_on_damage`.* After the intake, where the world applies HP, it calls `EffectRunner.BreakOnDamage` when the target **lost HP and lives**: every such
    status of it ends (`broken`). So the rule is "HP went down": a miss and a hit that `immune`, a pool or a full redirect took whole break nothing, and what
    gets past a shield does. The runner remembers which status's own list it is running (`on_apply`, `on_tick`, `on_lethal`, `on_struck`) and spares that
    one, so a status that hurts its bearer does not end itself; damage from a status it applied in turn is not its own. Death ends it as `died`.
  - *`interrupt`.* The runner hands it to the world (`IEffectWorld.Interrupt`). Whoever runs a cast ends it (hard rule 7): combat marks a player's running cast
    and ends it the next time it pursues that cast (the same tick when the interrupt came from a skill, because skills resolve before the casts are pursued);
    for a monster combat raises `InterruptRequested` and the monster AI, hearing it at the end of that tick, drops the cast before its next tick could finish
    it. Both raise `SkillCastEnded` (`interrupted`) and then `SkillInterrupted`. A cast is running once its cast time has started: an instant skill, a
    caster still walking into range and a non-caster are untouched. Nothing is paid and no cooldown starts. The duel (`stats --duel`) ignores it.
  - *`remove_status` with `debuff` and `max_count`.* The set is kept in application order, so "newest first" walks it from the end; without `max_count`
    the order and the result are as before T-1003.
  - *`stacks_of`.* `damage`, `heal` and `restore_sp` may name a status; the runner reads its stacks on the caster and the target when the effect runs and
    gives them to the formulas as `stacks` and `t_stacks` (through `AttackContext` for the resolver, so `multiplier` and `ignore_def` see them). For a tick
    the caster is the applier: its stacks are looked up live, 0 once it is gone.
  - *`leech_hp` / `leech_sp`.* `IEffectWorld.Damage` returns the HP the target lost (after the intake, capped by the HP it had); the runner restores the
    shares to the caster through the world's `Heal` / `RestoreSp`, which already refuse a dead or absent entity, so a tick whose applier died or left
    restores nothing. No leech from one's own HP (caster and target the same).
  - *Tethers and beams* are statuses with `on_tick` (`heal` and `restore_sp` there aim at the bearer, with the applier as source). They last their
    duration: a channel that breaks when its caster moves is not built.
- **Taunt** (T-1004; terms in VOCABULARY "Threat and taunt"). The runner evaluates `duration_ms` (caster and `t_` target variables, `level`; floored, below 1
  nothing happens) and hands the taunt to the world (`IEffectWorld.Taunt`). Combat lets it through only for a living monster of the wild side taunted by a
  living entity of the players' side, and then only asks (`TauntRequested`, hard rule 7): a monster's target is the monster AI's (§6.6), which also rolls
  the monster's `ai.taunt_resist`. A player, a player's summon and the caster's own side are not affected; the duel (`stats --duel`) ignores it.
- **Triggers** (T-1006; terms, the event table and the load errors in VOCABULARY "Triggers"). "When X happens to its owner, run effects": `triggers` on a passive skill
  (`SkillDef`, active while learned, at the learned level) and on a status (`StatusDef`, active while it lasts, the bearer as owner, at the level it was applied with).
  - *Fed from the bus, not from combat.* `TriggerSystem` (`Game.Server/World/Triggers`, after combat in the pipeline) subscribes to `DamageDealt` (`hit`, `crit`,
    `weakness_hit`, `status_tick` for the source, `damaged` for the target; only when HP was lost), `EntityDied` (`kill`), `SkillUsed` (`skill_used`) and
    `SkillInterrupted` (`interrupted_other`). Combat never calls it (hard rule 7). `boss_phase` comes from the monster AI's `BossPhaseChanged`
    (T-1018, §6.6 "Phases"), which the system subscribes to and passes to `TriggerSystem.BossPhaseChanged`. Two fields were added to events for it, server bus only: `DamageDealt.Weakness` (an attack that took
    HP with an element multiplier above 1) and `SkillRequested` / `SkillUsed.SpCost`.
  - *Who has triggers.* A player's learned ones are a compiled list on `Entity.Triggers`, **null when it has none**; the system rebuilds it when the player arrives
    (a hot reload included), learns a skill (`SkillLearned`) or resets its skills (`SkillsReset`), from the shared progression store. A status's are on its
    `CompiledStatus`, with a flag on the `StatusSet` (`HasTriggers`). So an event between entities without triggers costs two entity lookups and two null checks and
    allocates nothing; a trigger that listens is noted as a struct in a reused list.
  - *The decision* (the system's tick, §3): the noted triggers sorted by owner id, a passive skill's before a status's, source id, list order, event order; then, in
    that order, the owner alive on the instance, the caps (`balance.yaml` `triggers.max_per_owner_per_tick`, `max_per_instance_per_tick`: over them a trigger is dropped
    for the tick and counted, with no roll), the internal cooldown (`cooldown_ms`, per owner and trigger on the instance's tick clock, kept by the system and dropped
    when the owner leaves the instance: not persisted), and the `chance` (`TriggerRules`: evaluated with the owner, the other party as `t_`, `level`, the stacks of
    `stacks_of` and the event's numbers; a roll from the instance's random source only strictly between 0 and 1, as `apply_status`). What passes is raised as `TriggerFired`.
  - *The effects* are combat's to run, like a dialogue's: on its next tick, between the skills and the consumables, `CombatSystem.ResolveTriggers` runs each fired
    trigger through the one runner (`EffectRunner.RunTrigger`) with the owner as caster, once per target: `self`; `other` (the event's other party if it is still on the
    map; never a player of the other side in a safe zone); `party` (the owner, then its party's members from the `PartyRoster`, the seam kill sharing reads, in party
    order: alive, on this instance, within `triggers.party_range` of the owner). They run as status effects, like `on_struck`: damage always lands and is `status` damage.
  - *Depth 1.* Combat brackets each run with `TriggerRunStarted` / `TriggerRunEnded`; the bus delivers in raise order, so the trigger system ignores every event between
    them. Effects run by a trigger therefore never fire a trigger (nobody's), whatever they raise. What a trigger leaves behind still counts later (a status it applied
    ticks as any status), which is why validation refuses a trigger that would feed itself through such a status.
  - *Cost of the delay.* Two ticks between the event and the effects (§3). Conditions are read at the decision: two casts one tick apart see each other's stacks, two
    events of the same tick do not.
- **Auras** (T-1007; terms, sides and the load errors in VOCABULARY "Auras"). A bearer keeps a status on those of a side who stand within a radius, for as long as they
  do: `auras` on a passive skill (`SkillDef`, active while learned, at the learned level) and on a status (`StatusDef`, active while it lasts, its bearer as the aura's
  bearer, at the level it was applied with).
  - *A held status, not a refreshed one.* The status has **no timer**: `StatusSet.Hold` starts it with the end time `StatusSet.NoEnd`, which no tick clock reaches, so
    `TickStatuses` never expires it and its `on_tick` schedule runs as usual. The alternative, a short duration re-applied on a cadence, would raise `StatusApplied` at
    every refresh for every covered entity and resend each status look; a held status raises one event when it starts and one when it ends. `ActiveStatus.Held` marks
    it: `remove_status` skips it, a timed `apply_status` of it does nothing, and only `EffectRunner.Release` (or death, or a change of map) ends it. The wire needs no
    change: the view writer already clamps a status's time left to what an `int` holds, so a client is told the longest time there is (`Net/**` untouched).
  - *Who decides, who applies.* `AuraSystem` (`Game.Server/World/Auras`, after the trigger system in the pipeline) only works out coverage and raises `AuraCovered` /
    `AuraUncovered`; combat, the runner's host, holds and ends the statuses on its next tick (`CombatSystem.ResolveAuras` → `EffectRunner.Hold` / `Release`), so a held
    status is applied through the one runner and announced with `StatusApplied` / `StatusRemoved` (`aura_ended`) like any other (hard rule 7: neither calls the
    other). Combat re-checks what a tick may have changed (bearer and target alive here, the status still in the content, no player of the other side in a safe zone).
  - *Who has auras.* A player's learned ones are a compiled list on `Entity.Auras`, **null when it has none**, rebuilt when the player arrives (a hot reload
    included), learns a skill or resets its skills, as `Entity.Triggers` is. A status's are on its `CompiledStatus`, with a flag on the `StatusSet` (`HasAuras`) and one
    on the library (`EffectLibrary.HasStatusAuras`). The system keeps a sorted list of the entities that have an aura: a learner is put on it when its list is built,
    a status's bearer when `StatusApplied` names a status that carries one; an entity is dropped at the refresh that finds it gone or without auras.
  - *The refresh.* For each bearer in id order, its auras up to `auras.max_per_bearer` (learned first, then its statuses'), each noting whom it covers up to
    `auras.max_targets`. `party`: the bearer, then its party's members from the `PartyRoster` (the seam a trigger's `party` target reads; §6.9) who are players, alive,
    on the instance and in range; a monster and a player in no party cover only themselves, and summons are not covered. `enemies`: the living players and monsters of
    the other side in range, never a player in a safe zone and none while a player bearer stands in one, with `only_debuffed` only those with a debuff no aura holds.
    The notes are sorted (target id, status id, level descending, bearer id) and compared with what each entity has: nothing is raised for a status already held by a
    covering bearer at the winning level (so the holder keeps it between equal levels), `AuraCovered` otherwise (a start, or a take-over: `Hold` on a status that is
    there swaps its applier and level and works its modifiers out again, one `StatusApplied` `refreshed`). What the last refresh wanted and this one does not is
    `AuraUncovered`, if an aura still holds it there. The state is read from the entities each time, so a status that ended some other way (death, a warp) or a
    request combat could not carry out is simply seen again at the next refresh.
  - *Cost.* With no entity on the list a tick is two comparisons and no refresh ever runs; an event about an entity without auras costs a count check (or one flag for
    status events). A refresh allocates nothing (reused lists, cached comparers; a test holds it at 0 bytes with 50 players and five bearers): only a change of
    coverage allocates, its event. There is no shared spatial index a system may query (the AOI's buckets are the AOI system's own, and combat's `area` walks its
    combatants): an `enemies` aura walks the instance's entities once per refresh, as an `area` does per cast; a `party` aura only reads the party's members. With
    `refresh_ticks` 5 that is a fifth of one `area` per enemies aura per tick.
  - *Limits (v1).* A monster's `party` aura covers itself only. `damage_taken` held on an enemy raises damage from everyone, not only the bearer's party
    (VOCABULARY "Auras"). The duel (`stats --duel`) runs no auras. No status is saved, a held one included: it is there again one refresh after its entity is back.
- **Ground zones** (T-1008; fields, sides, phases, end reasons and the load errors in VOCABULARY "Ground zones, chains and random picks"). The effect `zone` leaves a
  timed square on the map that runs effect lists on who enters it (`on_enter`), stands in it (`on_tick`) or is there when its time is up (`on_expire`). It stands only
  directly in a skill's `effects`.
  - *Who decides, who applies.* The runner evaluates `duration_ms` and hands the compiled zone to the world (`IEffectWorld.PlaceZone`); combat, the runner's host,
    only asks for it (`ZoneRequested`). `GroundZoneSystem` (`Game.Server/World/GroundZones`, after the aura system in the pipeline) keeps the zones of its map instance
    and decides everything about time and place: arming, who is inside, who entered, ticks, caps, the end. It runs no effect: each decision is a `ZoneTriggered`, and
    combat runs that list on its next tick (`CombatSystem.ResolveZones` → `EffectRunner.RunZone` for one entity, `RunZoneArea` for `on_expire`), so zone damage takes
    the one HP, death and EXP-share path (hard rule 7: neither calls the other). Combat re-checks what a tick may have changed: the caster still on the instance, the
    target alive, on the zone's side and not a player of the other side in a safe zone. It does not re-check that the target is still inside.
  - *As status effects.* A zone's lists run like a status's ticks: damage always lands, is `status` damage with the zone's caster as source and killer, and triggers no
    `on_struck`. The caster's numbers are read when the list runs, not when the zone was placed.
  - *The caster: on the instance, dead or alive.* A zone needs its caster on the map instance to run (combat reads its sheet there, on the instance's own thread). A
    dead caster is still on the instance, so its zones go on and credit it. A caster that leaves (another map, a logout, a despawned corpse) ends its zones
    (`caster_gone`). The alternative, a copy of the caster's numbers kept with the zone as a status keeps its applier's, would read the live stat sheet of a player
    who is by then on another instance's thread; ending the zone avoids that and matches what players expect of a trap whose owner left.
  - *Who is inside* follows `area`: a living player or monster of the zone's side within the radius, in line of sight of the zone's cell, never a player in a safe
    zone for a zone that acts on enemies. `on_enter` keeps, per zone, the sorted ids that fired during their current stay: an id that is no longer inside is dropped, so
    coming back fires again. `only_moving` / `only_casting` ask the system who walks and who casts; it learns that from `MovementStarted` / `MovementStopped` and
    `SkillCastStarted` / `SkillCastEnded` (a tick late, like every event), and keeps nothing when no zone of the content asks (`EffectLibrary.HasZoneFilters`).
  - *Not an entity; on the wire through the AOI* (T-1081). A ground zone is state of the zone system, not an `Entity`. The AOI hears `ZonePlaced` and `ZoneEnded`
    and keeps the zones that are **not `hidden`** (a hidden one is dropped there and reaches no client at all, not even its caster's side: hard rule 11; a test
    holds every observer's snapshots and deltas free of it, and a tripwire keeps `ZoneTriggered`, `ZoneRequested`, `ZoneArmed` and the compiled zone out of the
    AOI, and every zone event out of `Net/**` and the protocol). Visibility is the entities' AOI rule, without the crowd cap: an observer sees a zone while the
    bucket of its centre cell is in its window. A zone is told once, in full, in the `zones` of the snapshot or delta in which it comes into view (placed, or the
    observer came near): its id, centre, radius, `friend` (the caster's `Side` when it placed the zone, the same as the observer's when it is told: an observer
    whose side changes keeps the flag until the zone leaves its view; sides change only on arrival on a map, which sends a new snapshot), the milliseconds left to its
    end by time, the milliseconds until it arms and the skill's vfx key. It is told by id in `zones_gone` when it ends (any reason) or leaves view, and never in
    between. A placed or ended zone touches its AOI bucket, so quiet views keep the fast path; zones are pooled; a hot reload drops them (the zone system drops
    its zones without an event, and every observer gets a new snapshot). The display bundle is unchanged (the client needs nothing of the skill's zone to draw
    one); a targeting ring for a zone skill would need the radius there later. Measured (`GroundZoneViewTests`): a zone coming into view costs about 42 bytes,
    one going about 6; one observer with 6 to 7 zones placed and ended per second in its view receives 0.31 KB/s of zone data, 3% of the §9 budget. The client
    draws them as procedural decals (§7.4, `GroundZoneDecals`).
  - *Cost.* A zone with `on_enter` walks the instance's entities once per tick, one with only `on_tick` once per interval, one with only `on_expire` never (combat
    collects its area when it runs). `zones.max_per_instance` (64) bounds that. Nothing is allocated while zones lie there (pooled zones, reused lists; a test holds
    it at 0 bytes with three zones and seventy entities); what a zone does allocates its events. With no zone and no request a tick is two comparisons.
  - *Limits (v1).* No projectiles: ranged hits are instant, so a zone blocks nothing. A zone does not move with its caster or target. `stats --duel` has no ground and
    places none. Zones are not saved and a hot reload drops them.
- **`chain`** (T-1008). `EffectRunner.RunChain` runs the children on the target, then asks the world for the area of `range` cells around the entity hit last
  (`IEffectWorld.CollectArea`: distance, then entity id; line of sight from that cell; the safe-zone rule) and takes the first entity it has not reached, up to `jumps`
  times. The side is the first target's, relative to the caster. `falloff` is evaluated per jump with the entity jumped to as target, and the running product goes into
  the resolver as `AttackContext.Scale`: one more multiplier before the crit multiplier and the `min_damage` / `max_damage` clamp (breakdown step `chain_falloff`,
  recorded only when it is not 1, so every existing golden value is untouched), and a factor on a fixed `amount`. A multiplier, not a formula variable such as
  `chain_index`: content writes one number and every damage child follows, and no formula can forget to read it. The scale is reset around what a hit sets off
  (`on_struck`, `on_lethal`) and around the `on_apply` of a status the chain applies. A chain allocates nothing (two pooled lists) and draws no random number.
- **`random`** (T-1008). `EffectRunner.RunRandom` draws once from the instance's random source (`IRandom.Next` of the sum of the weights) and runs that choice's
  children in place, with the caster, target, cell and level the `random` had. One draw per run whatever the choices are, so the sequence of a seed does not depend
  on what the choices hold.
- **`reduce_cooldown`** (T-1006). The runner evaluates `percent` (clamped to 0..100) and `ms` (floored, never below 0) and hands them to the world
  (`IEffectWorld.ReduceCooldown`); combat shortens the target's running `SkillCooldowns` (`Reduce`: the percent of the time left first, then the milliseconds, never
  below 0) and raises `SkillCooldownStarted` with the time now left for each one that changed, which the gateway already sends as `cooldown` (no `Net/**` change; a
  cooldown cut to nothing goes out as 1 ms because the client ignores 0). A monster's skill timers are the monster AI's own: a monster target is not affected. The
  duel ignores it.
- **A fixed `amount`** on `damage` (T-1006) is resolved in `CombatResolver` before any roll: exactly that many HP (floored, capped at `combat.max_damage`), no damage
  formula, element table, multiplier or crit. The runner does not land an amount of 0 or less at all. It is what "echo 15% of the hit" is made of
  (`amount: event_amount * 0.15` in a trigger).
- **Load errors, not runtime refusals.** `EffectSupport` (validation code `effect.unsupported`) refuses an effect the runner cannot run where it stands
  (VOCABULARY "Effect types"); a status applying itself is refused, and nesting of statuses' `on_apply` stops at `EffectRunner.MaxDepth`.
  A constant `ignore_def` outside 0..1 is refused the same way (T-1001); a misspelt option is the loader's unknown-key error and an unknown variable the
  formula rule's, each with file and path.
  The damage fields of a status are checked the same way (T-1002, `EffectSupport.CheckIntake` and the `effect` rule): values out of range, a range or
  cooldown without its field, `immune` beside a field it would switch off, an effect `on_lethal` / `on_struck` cannot run, and a status that applies
  itself from them, directly or through other statuses' `on_apply`.
  The status rules too (T-1003): `interrupt` or a leech where the target is the caster itself, a constant leech below 0, a `max_count` below 1,
  `stacks_of` naming a missing status (a missing reference) or read by no formula, `stacks` / `t_stacks` without `stacks_of`, and `breaks_on_damage` beside `immune`.
  And taunts (T-1004): a `taunt` where the target is the caster itself, in a friendly skill or a friendly `area`, or with a constant `duration_ms` below 1;
  a monster's `ai.taunt_resist` outside 0 to 1.
  And forced moves (T-1005): a `pull` of the caster itself or of less than 1 cell; a `teleport` whose `mode` is unknown (`vocab.unknown`), stands beside
  a destination (`to_save_point`, `map_id`, `x`, `y`), is `behind_target` anywhere but directly in a skill aimed at an entity or with `cells`, or is
  `away` without `cells` of at least 1; `cells` on a teleport without `mode: away`.
  And triggers (T-1006, `EffectSupport.CheckTrigger` and the `effect` rule; the full list in VOCABULARY "Triggers"): an unknown `on` or `target` (`vocab.unknown`), a
  bad `chance`, `cooldown_ms` or `stacks_of`, no effects, triggers on a skill that is not passive, an effect that may not stand in a trigger, an event variable
  outside one, and a trigger that would fire itself through a status it applies; a `reduce_cooldown` that takes nothing off or a constant amount out of range; a
  `damage` `amount` below 1 or beside an option it switches off; `balance.yaml` `triggers` caps below 1 and `skills` bounds that would let a cost or cooldown go below 0.
  And auras (T-1007, `EffectSupport.CheckAura` / `CheckHeld` and the `effect` rule; the full list in VOCABULARY "Auras"): an unknown `side` (`vocab.unknown`), a
  `radius` below 1, a missing or unknown `status_id`, `only_debuffed` on `side: party`, auras on a skill that is not passive, and a status that cannot be held without a
  timer (it carries auras itself, or has `absorb`, `breaks_on_damage` or `max_stacks` above 1); `balance.yaml` `auras` numbers below 1.
  And ground zones, chains and random picks (T-1008, `EffectSupport.Check` / `CheckZoneCaps` and the `effect` rule, which walks the lists inside them; the full list in
  VOCABULARY "Ground zones, chains and random picks"): a `zone` anywhere but directly in a skill's `effects`, on the other side than its skill's `target.friendly`,
  with an unknown `side` (`vocab.unknown`), a field out of range or over the `zones` caps, a field without the list it belongs to, or no list; a `chain` in an `area`,
  a `chain`, a zone's `on_tick` / `on_expire` or directly in a ground skill, with `jumps` or `range` below 1, a constant `falloff` below 0 or no effect; a `random` in a
  `random`, with fewer than two choices, a weight outside 1 to 1000000 or no effect at all; `modify_stat`, a reset or a `zone` inside any of them; `balance.yaml`
  `zones` numbers out of range.
- **Reset effects** (T-503). `reset_stats` and `reset_skills` run through the same runner as every effect, so a consumable (and, with T-601, an NPC service) uses them as data.
  They are load-validated: only directly in a consumable, never in a skill, a status or an `area`, and they act on the user. The world applies them through
  `IEffectWorld.ResetStats` / `ResetSkills` (combat hosts them) and announces `StatsReset` / `SkillsReset`. See §6.5 for what they change.
- **Events** (hard rule 7): `DamageDealt` (result `status` for ticks), `HpRestored`, `SpRestored`, `StatusApplied`, `StatusExpired`, `StatusRemoved`,
  `KnockedBack`, `Teleported`, `SummonRequested` → `MonsterSummoned`, `AreaApplied`, `DamageAbsorbed`, `DamageRedirected`, `DeathPrevented` (T-1002),
  `InterruptRequested` → `SkillInterrupted` (T-1003), `TauntRequested` → `AggroGained` `taunted` (T-1004), `Pulled` (T-1005), `TriggerFired` → `TriggerRunStarted` … `TriggerRunEnded` (T-1006), `AuraCovered` / `AuraUncovered` → `StatusApplied` / `StatusRemoved` `aura_ended` (T-1007), `ZoneRequested` → `ZonePlaced` → `ZoneArmed` → `ZoneTriggered` … → `ZoneEnded` (T-1008); skills: `SkillCastStarted`, `SkillRequested`, `SkillUsed`, `SkillRefused`.

### 6.4 Quests
State machine per quest: `prerequisites → steps[objective] → rewards` (T-602). `QuestSystem` (`Game.Server/World/Quests`, after the inventory in the tick) drives it from the
event bus only (hard rule 7): it never calls combat, the inventory or dialogue. The rules are pure, `Game.Shared/Quests/QuestRules`.
- **State** per character, in the progression store (`ProgressionState.ActiveQuests`: `{questId, stepIndex, counters}`, beside `CompletedQuests` and `UnlockedJobs`): not started,
  active (step and one counter per objective of the step), completed. Saved with the character (§3).
- **Accepting.** A dialogue's `start_quest` raises `QuestStartRequested`; the quest starts when it is known, not active, not completed (unless `repeatable`), the base level, job and
  prerequisite quests are met and fewer than `balance.yaml` `quests.max_active` are active. Each refusal is a "Quest reasons" term the player gets as `rejected` (`intent`
  `dialogue_choice`, `quest`). **Abandoning** (`abandon_quest`) drops the progress and gives nothing back; the items a step would consume stay.
- **Objectives** count only while their step is current (VOCABULARY "Quest objective types"): `kill` on `MonsterKilled` for every player with **kill credit** (§6.7: everyone with a
  damage share who is still on the map), `collect` the bag's carried quantity (live), `talk` on `NpcTalked`, `reach` a cell and radius on a map (`CellReached`, arrival; latched),
  `level` the base level and `job` the current job (both already met when the step starts), `use_item` on `ItemUsed`, `equip` on `ItemEquipped` or worn at the step's start,
  `refine` on `ItemRefined` (T-1016: every try counts, §6.14), `duo_check_in` on `DuoCheckedIn` (T-1019: for both of a bonded pair, §6.16).
  A step completes when every objective is met.
- **Turning in.** A `talk` objective counts only when every other objective of its step is met, so talking to that NPC is the step's turn-in; a step with only a `talk` completes when
  the player talks to the NPC. The step's `collect` objectives with `consume: true` are taken then, and for the last step the `item` and `currency` rewards are given, in **one**
  inventory transaction (`QuestItemsRequested` → `InventoryRules.TryExchange` plus the currency → `QuestItemsResolved`; rule 10). Then the next step starts (and is checked at once)
  or the quest completes: `CompletedQuests`, `QuestCompleted`, and the other rewards go to the progression host, combat (`QuestRewardsRequested`: EXP through `ProgressionRules`,
  stat and skill points, `unlock_job` into `UnlockedJobs`, `status` through the effect runner), none of which can fail.
- **Full bag: the quest waits.** When the turn-in's items do not fit (`inventory_full`, `too_heavy`) nothing changed: the step stays met and *held* (the reason is in the owner's
  `quest` message) and is tried again whenever the player's bag changes or it arrives on a map. Nothing is dropped on the ground, so no reward can be lost or taken by someone else.
- **Dialogue follows the log.** The quest conditions `quest_state` (`not_started`, `available`, `active`, `completed`) and `quest_step` are on T-601's seam; the guide's and the trainer's
  graphs use them to offer, track and thank. A turn-in by talking lands a tick or two after the node was shown, so the dialogue system shows the open node again when a quest
  event (or a level or job) changes which of its choices hold.
- **Markers** (`QuestRules.Markers`, sent in `quest_log`): `offer` over the giver of every quest that is `available`, `turn_in` over the NPC of an unmet `talk` whose other objectives
  are met. The quest system announces a change (`QuestMarkersChanged`) and the gateway sends the whole log again.
- **Load checks** (`QuestRule`): steps and objectives exist, counts, levels, radii and reward amounts are in range, prerequisites do not loop; the giver is placed on a map and its
  dialogue has a reachable `start_quest` for the quest (and no other NPC's does); every `talk` NPC is placed and has a dialogue. Ids are `ReferenceRule`'s, reach cells `MapGridRule`'s.
- **The Warden path** (rows 211, 212): Captain Brannoc offers the Warden's Trial to a Wanderer of base level 5; base level 10, three Sting Wasps, then reporting to him completes it
  and unlocks the Warden; `change_job` is then accepted (§6.5); the Warden's Oath (offered once the trial is done) completes when the character is a Warden.
- **Paid exactly once** (T-702, row 264): a turn-in has a number (`QuestProgress.Token`) that stays until its step has advanced, and the bag that paid it keeps that number, so a player who warps between the two
  advances on arrival, and one whose turn-in was not paid yet has it asked again there. The rewards combat pays are kept in `ProgressionState.OwedRewards` until paid, on whichever map. `abandon_quest` waits while a turn-in is
  being paid (it used to be able to keep the rewards and the quest).
- **Daily quests** (T-1016): a quest with `reset: daily` loses its completed mark at the calendar's daily reset, and a copy in progress is dropped; §6.14.
Dialogue graphs, NPCs and their services are T-601; quests are T-602. The sections below are the dialogue half of this chapter.

#### 6.4.1 NPCs and dialogue (T-601)
`DialogueSystem` (`Game.Server/World/Dialogue`) owns the NPC entities and the dialogues players have with them. It runs after the monster AI and before combat.
- **NPC entities.** On an instance's first tick every `npcs` placement of its map grid becomes an `EntityKind.Npc` entity on its cell and facing, `DefinitionId` the NPC id. A placement of an
  NPC the content does not have throws at that first tick (the validator reports it earlier: `ref.missing`). An NPC has no stats and no vitals: it never moves, is not a combatant (an attack
  is refused `invalid_target`, a skill `target_gone`, areas skip it) and the AOI treats it like any entity (view radius and the crowd cap's `cap_reserved_npcs` apply).
  **Blocking:** an NPC does **not** block its cell. Entities do not block each other in v1 (`MovementSystem`), the pathfinder works on the immutable grid, and a tap on an NPC is a `talk`
  that stops the player beside it; making NPC cells unwalkable per instance is a later change if players standing on NPCs turns out to matter.
- **Talking.** `talk` (`target`: an NPC entity in view; the gateway answers `target_gone` / `invalid_target` itself, like `attack`) is refused with a "Dialogue reasons" term when the player is dead,
  the target is gone or not an NPC, or the NPC has no dialogue. From beyond `dialogue.talk_range` (Chebyshev, `balance.yaml`) the player is walked in with a `MoveTo` like an auto-attack or a pick-up
  (another order cancels it, `unreachable` when there is no way); then the dialogue starts and `NpcTalked` is raised. One dialogue per player: a new talk ends the old one (`replaced`). It ends
  (`dialogue_ended`) when the player walks beyond the range, warps, dies or leaves the world, or the NPC is gone.
- **The graph.** The server keeps the player's node and sends it (`dialogue`: the speaker's NPC id, an optional portrait key, the text and the *shown* choices with their original indices).
  `dialogue_choice` (`index`) moves on; the client never decides where a choice leads. A choice is *shown* when every one of its `conditions` holds, and is checked again when picked
  (`invalid_choice`). A node without shown choices is a "continue": index 0 follows its `next`, and a null `next` ends the dialogue (`finished`) after the player has read the node.
  The client gets no graph, condition or action in its display bundle (format 5): only the NPCs' names, titles and portraits.
- **Conditions** (`Game.Shared/Dialogue/DialogueRules`, pure over `IDialoguePlayer`): `base_level` / `job_level` (`min`, `max`), `job_is`, `job_is_not`, `has_item` (`item_id`, `quantity`), `has_status`,
  and since T-602 `quest_state` (`quest_id`, `state`), `quest_step` (`quest_id`, `step` from 1) and `out_of_combat` (row 253: no hit dealt or taken within `regen.out_of_combat_delay_ms`),
  and since T-1014 `schedule_active` / `schedule_inactive` (`schedule_id`: the calendar view of the tick, §6.12; `IDialoguePlayer.ScheduleActive`). When a schedule starts or ends,
  every open node's choices are checked again on the next tick and a node whose shown choices changed is sent again, as for a quest change.
  Since T-1017 `has_equipped` (`item_id`, `slot`), checked again on an equip or unequip. T-1017 also added a node's wait (`min_ms`), checkpoint zones that open a
  dialogue for whoever walks in, and NPCs that are there only while a schedule is active: §6.15.
  **The seam:** a condition is a record in `Discriminators.DialogueConditions`, a term in `DialogueConditionTypes`, a member on `IDialoguePlayer` and a case in `DialogueRules.Matches`. An unknown condition type hides its choice.
- **Actions**, in order when a choice is picked: `start_quest` raises `QuestStartRequested` (the quest system's, T-602; it replaces the old `start_quest_id`), `set_save_point` (a cell of the NPC's map),
  `run_effects` (an effect list, `EffectSite.Service`: the player is caster and target, resets allowed), `take_item` / `give_item`, `open_service`. Systems talk by events (rule 7):
  - **Items.** A choice's `take_item` / `give_item` actions are one transaction: the dialogue system publishes `DialogueItemsRequested`, the inventory applies all takes then all gives
    (`InventoryRules.TryExchange`, all or nothing, rule 10) and answers `DialogueItemsResolved`. Meanwhile the dialogue is `busy`. On a refusal (`missing_item`, `inventory_full`, `too_heavy`) nothing
    changed and the player stays at the node (`rejected` on the wire); on success the other actions run and the dialogue moves on. The inventory change goes out as `inventory_changed` (`exchanged`).
  - **Effects.** `DialogueEffectsRequested` is run by combat's effect runner on its next tick, like a consumable's effects (so they apply one tick later; row 203's edge case).
  - **Save point.** `ISavePointStore` (shared by every instance, saved with the character) holds a character's save point. **The rule:** `teleport` with `to_save_point` and the respawn after death both go
    to it; a character without one uses the respawn point of the map it is on (`CombatContent.RespawnPointFor`). It is forgotten when the character leaves the world.
  - **Services.** `open_service` sets `Entity.OpenService` (and, for `shop`, `Entity.OpenShopId` and `Entity.OpenServiceNpc`) and sends `service_opened`; it stays open until the player walks beyond the talk range, warps, dies, closes or talks to someone else (a
    finished graph leaves it open). **Refine:** with `dialogue.refine_needs_service` (on in `balance.yaml`) the `refine` intent is refused `service_required` unless a `refine` service is open;
    the starter meadow's smith opens it, and so does a skill with the `open_service` effect, for its caster (T-1022, §6.8 "Refining through a skill"). `insert_card` stays free anywhere. **Resets:** Odalys offers a free stat reset and skill reset to characters below base level 10 (`base_level` condition and
    `run_effects`), the same line as `progression.reset.free_below_base_level`; the reset items stay. Since T-602 the choices also need `out_of_combat`, the window of `progression.reset.refuse_in_combat`.
    **Shop** (T-603): a service that needs data takes it from a field of the action, not from a generic parameter bag: `open_service` with `service: shop` also names `shop_id: shop.*`
    (required for `shop`, refused for any other service; checked at load). The shop is data (`content/shops/*.yaml`, `ShopDef`): its stock, each row an item id and an optional own `price`
    (else the item's `buy_price`); §6.8 has the trading rules.

#### 6.4.2 Quest autopilot (T-604)
`AutopilotSystem` (`Game.Server/World/Autopilot`) plays a player's ticked quests, one after the other: it travels, hunts, gathers, walks, talks and turns in. It runs after the quest system. Numbers:
`balance.yaml` `autopilot`; terms: VOCABULARY "Autopilot ...". The rules that need no world are pure, in `Game.Shared/Autopilot` (what may start, the next objective, skills, dialogue) and
`Game.Shared/World` (`DistanceField`, `TravelMap`, `Pathfinder.FindNearest`).
- **It only decides.** It queues the intents a player would (`MoveTo`, `StopMove`, `AttackTarget`, `StopAttack`, `UseSkill`, `PickUp`, `TalkTo`, `DialogueChoose`, `DialogueClose`) on its instance's
  queue, and the systems that own them check them as ever: range, cooldown, SP, loot priority, weight, safe zones. It grants, teleports and bypasses nothing, calls no other system (rule 7: events and
  intents only), draws no randomness, and tells the client nothing of monsters, spawns or routes (rule 11). It aims only at what the player is sure to see (`aoi.view_radius` x `aoi.bucket_size`
  cells) and walks up to anything farther first.
- **The run** is on `Entity.Autopilot`, so it follows the character through warps; it is not stored. Each thought (every `decide_interval_ms`, or at once on the event it waits for) starts from
  what is true now, so a warp, a stolen kill or a vanished item needs no handling of its own. A finished quest moves on to the next of the list, skipping what is no longer active; the list's end is `finished`.
- **Objectives.** The current step's next unmet one: first what it can play (`kill`, `collect`, `reach`) in list order, then what only the player may do (`level`, `job`, `equip`, `use_item`:
  it pauses), then `talk`, which is the turn-in.
- **Hunting.** The nearest living wanted monster by walking distance (one bounded search outwards; not in a safe zone, not one that proved unreachable within `avoid_ms`). `collect` hunts every monster whose drop
  table has the item. Between fights it fetches ground items an unmet `collect` objective of the step wants, and no others, within `gather_range` and when the loot priority allows. From a safe zone it
  steps out first. With nothing alive in reach it goes to the nearest spawn area and waits there. **Retaliation:** on a journey, to an item or to an NPC it walks on when attacked; at the
  hunting ground, between fights, an attacker blocks the plan (it keeps hitting a character that waits or looks for a target), so whatever hit it within `retaliate_ms` is fought first.
- **Skills** (`AutopilotSkill`): the shortcut slots in slot order; the first one that is learned, allowed with the weapon, off cooldown and affordable (the same rules combat checks, so nothing is sent to be
  refused) and that has a use; else the auto-attack. Hostile skills with a range go on the target; hostile areas around the user when the target is within the smallest of them; friendly skills on the player
  only, and only when they would do something (`heal` / `restore_sp` below `support_below_percent`, a status not on yet, something to cleanse). **Ground skills** only when aimed at enemies and every effect is
  a hostile `area` with `damage` in it, on the target's cell. Never: passive, `teleport`, `summon`, `reset_*`, and (T-1009) a skill with a `currency_cost` that is not the constant 0: the autopilot never spends a player's currency. No consumables at all.
- **Travel.** "Nearest" is the fewest warps, then the shortest walk. `TravelMap` is built at boot: a distance field (one integer and one byte per cell) for every warp and every place a quest objective needs
  (NPC, `reach` cell, spawn area), and what is left of each journey after each warp. A route is then array reads, with no search. Fields go around warp cells that are not meant; a journey is
  walked in legs of at most `leg_cells`, shortened while a shortest walk could cross such a warp, halved when a leg is refused.
- **Dialogue.** A `talk` counts when it starts, so the dialogue is closed as soon as the quest moved. Otherwise `AutopilotRules.ChooseDialogue` picks, among what is shown, a choice whose actions are all
  `start_quest` for ticked quests, or one without any action that is about a step of a ticked quest (`quest_step`, or `quest_state` `active`); else a choice (or continue) without actions that leads there over such ones.
  Any other action (service, effects, save point, items, another quest) is never picked. Nothing safe: it closes the dialogue and pauses.
- **Ending.** The player's own order ends the run: the gateway queues `ManualInput` just before it. `ManualInput` and `StopAutopilot` are `ICancelsAutomation`: every `Automated` intent of the character drained in
  the same tick is dropped, whichever came first, so an order queued a moment ago never overrules the player; one that arrives while the character is between maps is kept until it arrived. `stop_autopilot`,
  death, leaving the world, the end of the connection (or its takeover), a bag without room for what is wanted, the daily limit and dropping the quest end it too; the character stops. A resume or a
  respawn does not restart it. **The player's order also ends a paused run.** A pause ends by itself when the quest's step or counters move (an `unreachable` one also on another map).
- **Daily limit.** `daily_limit_minutes` of simulated running time per 24 hours of the server's clock, counted from the first run of that day (the clock has no calendar); pauses are free. Saved with the character (T-702), so signing in again does not reset it.
- **Cost** (Release, sample meadow, the system's own share of a tick): one hunting run 5 us on average; 100 hunting runs 0.27 ms; 100 waiting runs 0.02 ms; 100 runs whose every search fails 0.5 ms. All runs of an
  instance share `searches_per_tick` searches, each within `movement`'s limits; a run whose search failed waits 3 s before the next; what no walk leads to is ruled out without a search.
- **Limits.** Monsters never block and are never avoided on the way; a monster that moves around all the time is only re-chosen when a fight ends; a `collect` hunts the nearest source, however dangerous; parties are not considered.

#### 6.4.3 Auto-battle (T-811)
The autopilot's second mode: no quest, the server fights the monsters around where the player turned it on, with the skill bar, until it ends. It is the same run on the same system
(`AutopilotSystem.Battle.cs` beside the hunt), so everything §6.4.2 says about deciding, intents, skills, searches and ending holds; only what differs is here. Numbers: `balance.yaml` `auto_battle`
(and `autopilot` for the shared ones); terms: VOCABULARY "Auto-battle ...".
- **One run, either mode.** `start_autopilot` with `battle` (an "Auto-battle filters" term) and no quests starts it; a run in progress of either mode is replaced (a quest run's walk and fight are
  stopped first, so its journey does not carry the battle away), and a quest start replaces a battle. Refusals: `battle_disabled` (`auto_battle.enabled`), `dead`, `time_limit`, `quests_given` (both at
  once), `unknown_filter`, then the skill bar's as for a quest run. Its `autopilot` status has **no quest**: that is how the client tells the modes apart (§10). `doing`: `fighting`, `gathering`, `returning`, `waiting`.
- **The anchor and the area.** The cell it was started on. It fights only monsters within `auto_battle.radius_cells` (Chebyshev) of the anchor, outside safe zones, not avoided (`autopilot.avoid_ms`), within
  sight of the player and walkable to: the nearest by walking distance (one bounded search, shared `searches_per_tick`). The radius is at most half of what every player is sure to see, so the whole area is in
  view from anywhere in it. Its own walks (`MoveTo`) only go to the anchor; combat's approach stands it beside a target in the area, so the character is at most one cell outside it, or `retaliate_extra_cells` + 1
  for a retaliation. A target that leaves the area (or the filter) is let go of with `StopAttack`, so combat never chases it away. With nothing in reach it walks back to the anchor (`returning`) and waits there
  (`waiting`) for respawns.
- **Retaliation.** As at a quest's hunting ground: whatever hit it within `autopilot.retaliate_ms` is fought first, up to `auto_battle.retaliate_extra_cells` beyond the radius (3 in the sample: a monster that
  strikes from just outside is answered, nothing draws it farther). Held to the filter like everything else.
- **The filter** (`AutopilotRules.Fights`, pure): never more than `auto_battle.max_levels_above` levels above the character's base level (lower ones always); never a boss (`MonsterDef.boss`, server only) unless
  the filter is `with_bosses`; with `attackers`, only what hit it lately (no proactive search at all). The client offers the three; the server checks the term and never fights what it refuses.
- **Loot.** With `auto_battle.loot`, between fights it picks up its own kills' drops (`GroundItem.Owner` is the character and the loot priority lets it) lying in the area within `autopilot.gather_range`,
  through `PickUp` like a player. Others' drops are left alone. A drop that does not fit (`inventory_full`, `too_heavy`) or a load too heavy to fight ends the run `bag_full`, as the quest autopilot does: a
  bag that cannot take its own loot is the player's to sort out, and going on would leave its drops to others.
- **Staying alive.** No consumables. Supportive skills on the bar are cast as for a quest run (a heal below `autopilot.support_below_percent`). Below `auto_battle.stop_below_hp_percent` of the maximum HP it first
  casts a supportive skill that still has a use; when none has, it **stops** (`low_hp`) rather than pausing: a paused character keeps standing in the fight, while a stop hands it back at once and the flash says why.
- **Ends.** As §6.4.2 (the player's own order, `stop_autopilot`, death, leaving the world, the connection's end, the shared daily limit, a full bag), and: arriving anywhere (a warp, another map, a same-map warp)
  ends it `left_area`, because the anchor is the place the player chose; no kill for `auto_battle.idle_stop_ms` ends it `nothing_to_fight`, so an empty area does not use up the day. It never pauses.
- **Daily limit: shared.** Auto-battle counts against `autopilot.daily_limit_minutes` with the quest autopilot, in the same `AutopilotUsage` saved with the character (T-702): both are the server playing for the
  player, a limit of its own would let a fork's cap be doubled by switching modes, and it needs no new saved state (`Persistence/**`).
- **Parties** (T-817, `AutopilotSystem.Party.cs`). Two members of one party are **partners** while both are alive on the same map instance within `auto_battle.party_range_cells` (12, at most
  `party.exp_range`, so partners always share each other's EXP). Always on for a party, no fight choice (being in a party side by side is the choice); `auto_battle.party_enabled` false makes everyone
  fight alone. Partners are read in each thought from the `PartyRoster` (read only; the party service writes it): one roster read and one entity read per other member, never the other runs.
  - **Shared target.** Before its own search for the nearest, a run with no target takes the monster that most of its partners' auto-battle runs are fighting (then the nearest to it, then the
    lowest entity id), if it would have picked it itself: in its own area (no retaliation margin), in sight, outside safe zones, not avoided, allowed by its filter, walkable to. No search: combat's
    approach walks it there. The first to think picks its nearest and the others join, so a party converges on one monster and stays on it while the fight lasts. A run already fighting keeps its
    target. A partner playing by hand is not followed (its target is combat's, not a run's); its attackers are.
  - **Helping.** Fighting back extends to partners: when nothing hit the run itself, the monster that hit a partner most lately (within `autopilot.retaliate_ms`) is fought, held to the run's own
    bounds (area plus `retaliate_extra_cells`, its own sight, safe zones) and filter; with `attackers` a hit on a partner counts as a hit. A friendly skill with a range that has no use for the caster
    is cast on the partner it helps most, by the same "has a use" rules (`AutopilotSkill.IsUseful`) on the partner's HP, SP and statuses, already within the skill's range (the cast walks
    nowhere): the lowest share of HP, then party order. The caster always comes first: its own low HP ends its run. Range-0 friendly skills stay on the caster.
  - **Loot: unchanged.** Each member picks up only what the loot priority gives it (`GroundItem.Owner`, the kill's top damage dealer, ties to the first hitter): a drop of a monster a partner
    dealt the most damage to is the partner's, even when this member struck last, and it is never picked up by this member, during or after the priority time.
  - **Progress.** A partner's kill nearby (`PartyKillCredit`) counts as a kill for `idle_stop_ms`. A member who leaves the party, the map or the range is no partner from the next thought on.
  - Each run still queues only its own intents; nothing in combat, the party service or the wire changed.
- **Cost** (Release, sample meadow, the system's share of a tick, on a loaded development PC): one run 20 us on average; 100 runs on one spot of the slimes 1.1 ms (10.8 us a run; most wait for respawns,
  every think looks at every entity), within the 5 ms bound the quest autopilot's test sets. Searches never exceed `searches_per_tick`. T-817, same machine and spot: one full party of five 8 us a tick;
  100 runs in twenty parties of five 141 us against 209 us for the same 100 alone (shared targets save searches), at most 348 partner reads in a tick (bound: 4 a run).
- **Limits.** Monsters on the way back to the anchor are not avoided. Partners do not follow each other across maps or anchors (each fights around its own).

#### 6.4.4 Support mode (T-1097)
The autopilot's third mode, for a healer or buffer in a party: the server follows a chosen party member on the same map and casts the bar's heals and buffs on the party. Same run, same system
(`AutopilotSystem.Support.cs` beside the hunt and the battle), so §6.4.2's deciding, intents, skills, searches and ending hold; only what differs is here. Numbers: `balance.yaml` `support` (and
`autopilot` for the shared ones; nothing in `formulas.yaml`); terms: VOCABULARY "Autopilot activities", "Autopilot stops", "Support reasons".
- **Start.** `start_autopilot` with `support` (the leader's entity id), no quests and no `battle`, and the optional `heal_below` (a percent) and `assist` (default false). The skill bar is sent as for the
  other modes; the run uses only those skills. A run in progress of any mode is replaced; a support start for a run that is already support keeps the follower's anti-leech record, so the client
  sends the same start again to change an option. Refusals, in order (`AutopilotRules.CheckSupportStart`, pure): `support_disabled` (`support.enabled`), `dead`, `time_limit`, `mixed_modes` (quests or
  `battle` too), `leader_is_self`, `not_in_party`, `leader_away` (not on this map instance), `leader_dead`, `heal_below_out_of_range` (outside `support.heal_below_min_percent`..`max_percent`), then the
  skill bar's. Private instances: allowed only in a **party dungeon** (`MapInstanceModes.Party`); any other refuses `instance` as the other modes do.
- **Deciding** (every `support.decide_interval_ms`), first that applies: (1) **heal**: a heal on the bar (`AutopilotSkills.Heals`) with a use, on the member with the lowest HP share below the heal share among
  the follower and its party members alive on the instance within the skill's range (never walking to reach one); (2) **buff**: a self-buff (`AutopilotSkills.Buffs`) with a use: its status missing, or
  ending within `support.buff_refresh_ms`, follower first then party order; (3) **follow**: farther than `support.follow_distance_cells` (Chebyshev) from the leader, one bounded search to the leader's
  cell (shared `searches_per_tick`), re-planned when the leader moved; (4) **assist** (only with `assist` on, when nobody needs a heal): the monster the leader is attacking, through the same fight as
  auto-battle with attack skills only; (5) otherwise it stands (`following`). Cooldowns, SP, ranges and statuses are combat's and the skill system's, as for every run. `doing`: `following`, `healing`,
  `buffing`, `assisting` (only support runs say these: that is how the client tells the mode, §10).
- **Same-map warps.** When the leader steps on a warp of its own map, the run walks to that warp cell, crosses it and goes on following on the far side. Another map is not followed.
- **Staying alive.** Below `support.stop_below_hp_percent` the follower first heals itself if it can, even when a partner is more hurt (the caster first, as auto-battle); otherwise it stops `low_hp`.
- **Ends.** §6.4.2's (own order, `stop_autopilot`, death, leaving, the daily limit) and: `leader_left_map` (the leader is no longer on the instance), `left_party` (either left the party),
  `leader_died`, `leader_lost` (three walks to the leader in a row refused: no way there), and `left_area` when the follower itself arrives on another map. It never pauses.
- **Anti-leech.** A follower earns its party EXP share only while it has cast a heal or a buff **for someone else** within `support.share_window_ms`: a `SkillRequested` of one on another party
  member, or a friendly area that reaches another member where it lands. A buff or heal on itself alone does not count. A fresh run starts not earning until its first one. Each change publishes
  `SupportShareChanged` on the event bus, and combat treats a withheld member as in no party for a kill: its own damage is its own share (split by damage as between players in no party) and it
  takes no part of the party's (the others share as if it were not there). Assisting earns no share. When the run ends the follower earns again.
- **Daily limit.** The same `AutopilotUsage` saved with the character (no new saved state, no `Persistence/**` change), held to the lower of `support.daily_limit_minutes` and
  `autopilot.daily_limit_minutes` (0 = none).
- **Cost.** Searches never exceed `searches_per_tick`, however many follow (the test runs 12 followers on 2 searches a tick). Partner reads as §6.4.3's parties: one roster read and one entity read per member.
- **Limits.** The follower does not dodge monsters while following; it does not follow across maps; area heals are cast for the most hurt member like single ones.

### 6.5 Progression
Base level + job level, separate EXP tables. Stat points per base level and skill points
per job level, stat point cost, the stat range and combat clamps come from `balance.yaml`
(`BalanceDef`); the max base level is the base EXP table length + 1. Job change requirements from `JobDef`.

**Player skills** (T-502; combat hosts them, `CombatSystem.PlayerSkills.cs`, rules in `Game.Shared/Skills` and `Progression`). State per character is the `ProgressionState`
in the progression store (saved with the character, §3): skill points, learned levels, job, completed quests and unlocked jobs.
- **Learning.** `learn_skill` spends one point on a skill of the current job's tree or a parent job's (`ProgressionRules.LearnSkill`): up to the tree entry's `max_level`
  (else the skill's), only when every `requires` entry is met. Refusals are "Skill reasons" terms (`SkillLearnRefused`).
- **Job change.** `change_job` to a job whose `parent_job_id` is the current job and whose `requirements` are met (base level, job level, `quest_ids` all in
  `CompletedQuests`, and `requires_unlock` in `UnlockedJobs`; refused with the first failure's term). **Carried over:** base level and EXP, stats and stat points, **unspent skill
  points and every learned skill** (parent jobs' skills stay usable and passive). **Reset:** job level to 1 and job EXP to 0 (the new job has its own EXP table). The old
  job's stat bonuses (`job:<id>` modifiers) are removed and the new job's added at job level 1; the player's `DefinitionId` becomes the job id, which is what usable
  weapon types and the look follow. `JobChanged` goes out as `PlayerProgressed`. `quest_ids` are read from `CompletedQuests` and `requires_unlock` from `UnlockedJobs`, both filled by
  completed quests (T-602, §6.4): the sample's Warden needs the Warden's Trial.
- **Raising stats** (T-503). `raise_stat` (`stat`, `amount`) runs `ProgressionRules.RaiseStat` on the progression store: each +1 step costs `stat_point_cost` of the value before it, up to
  `max_stat_value`, all or nothing. The new base value goes on the stat sheet in the same tick (`sheet.Base[stat]`), so every derived stat and the HP and SP pools follow at once.
  Refusals are "Stat reasons" terms (`StatRaiseRefused`, on the wire `rejected` with `stat`). `stats` tells the client the points, each stat's next cost and the panel's derived stats.
- **Resets** (T-503). `ProgressionRules.ResetStats` puts every stat back to `starting_stat_value` and refunds exactly the cost of the steps taken (`StatPointsSpent`); `ResetSkills` drops every
  skill to 0 and refunds one skill point per level learned; the host then takes the passive modifiers off the sheet and cancels a running cast; cooldowns are kept (they are timed on
  the clock). Levels, EXP, the job and unspent points never change. **Rules for the item** are data in `balance.yaml` `progression.reset`, checked by the inventory *before* anything is
  used up (`InventorySystem.CheckReset`, which reads the shared progression store and `Entity.InCombatUntilMs`, both plain data): `refuse_when_dead` → `reset_dead`, `refuse_in_combat`
  (a hit dealt or taken within `regen.out_of_combat_delay_ms`) → `reset_in_combat`, nothing allocated or learned → `nothing_to_reset`; below `free_below_base_level` the reset runs and the
  item is **kept** (its cooldown still runs). A reset costs the item itself: there is no currency yet (T-601 adds NPC services that reuse the same effects).
- **Passives.** A learned `passive` skill (and since T-1022 a learned active skill that has any) adds its `passive_modifiers` to the stat sheet with the source `skill:<id>` (formulas of `level` and the sheet's own variables),
  removed and added again on every level change and when the character enters a map; it cannot be cast (`passive_skill`).
- **Passive triggers** (T-1006). A passive skill may also carry `triggers` (§6.3 "Triggers"): effects that run when something happens to the player, at the learned level.
- **Passive auras** (T-1007). A passive skill may also carry `auras` (§6.3 "Auras"): a status held on the party or the enemies near the player, at the learned level.
- **Casting.** See §6.7 (player skills). Cooldowns live on `Entity.Cooldowns` (`SkillCooldowns`), counted on the map's tick clock and carried across a map change as time
  left, so a warp neither resets nor stretches a cooldown.
- **Cost and cooldown stats** (T-1006). `SkillRules.SpCost` and `SkillRules.Cooldown` are the one place a player skill's cost and cooldown are worked out: the skill's
  formula × (100 + the caster's `sp_cost_mod` / `cooldown_mod`) / 100, floored, with the stat counted only within `balance.yaml` `skills.sp_cost_mod_min` .. `_max` and
  `skills.cooldown_mod_min` .. `_max` (the lowest bound is at least -100, so neither goes below 0). Beside `cast_time_mod`, which is a multiplier with a formula of its
  own; these two are bonus stats (§6.1), 0 without a modifier, and at 0 the skill's numbers are untouched. The cost is the same in the order's check, the payment and
  the autopilot's look ahead; the cooldown is fixed when the cast starts it (a running one is changed only by `reduce_cooldown`). Monsters' skills use neither.
- **Currency cost** (T-1009). A skill may cost currency: `currency_cost`, a formula of `level` and the caster's numbers like `sp_cost` (default "0"; `SkillRules.CurrencyCost`: floored, never below 0, at most 10^12; no stat changes it). "Spend gold for a burst" is `currency_cost: 100 * level` on an ordinary damage skill. Only a **player** pays it: a monster or a summon has no bag and casts the skill for nothing, so a cost on a skill only monsters use is harmless. It is checked wherever the SP is checked and refused with `cannot_afford`; it is taken where the SP is taken, when the cast time is up, so an interrupted, cancelled or refused cast costs nothing (§6.7 for how combat and the inventory do this without calling each other). The autopilot and auto-battle **never** cast a skill whose `currency_cost` is not the constant 0 (`AutopilotSkill`, §6.4.2): the server does not spend a player's money on its behalf. The server decides the cost; the display bundle carries its number by level as a hint for the skill panel when the formula reads only `level` (T-1046, §5.4).

### 6.6 Monster AI
Two systems in `Game.Server/World/Monsters`, after movement in the tick (`ServerPipeline`: movement, `monster_spawner`, `monster_ai`, `combat`, AOI).

- **Spawner.** On an instance's first tick every `spawns` entry of the grid gets `count` monsters on random walkable cells of its
  area (the instance's seeded random). A monster is a `Monster` entity with `DefinitionId` = its monster id and a stat sheet from the
  stats pipeline (primary stats as base, listed derived stats as **listed** bases that a status's flat and percent modifiers count on, §6.1; T-1030); its spawn cell is its **home** (`EntitySpawned`). Each entry
  has `count` slots, so it never holds more. On `EntityDied` (combat) the slot is freed and refilled
  `respawn_seconds` of simulated time after the tick of the death, anywhere in the area. Respawn timers always run. The dead monster stays
  in the world as a corpse (`Dead`, not targetable) for `death.corpse_ms` so clients can play its death animation, then the spawner
  despawns it; the respawn timer does not wait for the corpse, so a short `respawn_seconds` may put the new monster beside the old corpse.
- **State machine** (`AiStates`), per monster, in entity id order; numbers from `MonsterDef` (`ai.*`, `attack_range`, `aspd`) and
  `balance.yaml` `ai` (think, wander, re-path, return timeout):

  ```
  idle ──pause (wander_pause_min..max)──► wander ──arrived──► idle
   │  aggressive: nearest player within aggro_range with line of sight (every think_interval)   ┐
   │  or hit (DamageDealt)                                                                        ├─► chase  (AggroGained)
  wander ─────────── same ─────────────────────────────────────────────────────────────────────── ┘
  chase ──Chebyshev ≤ attack_range──► attack ──out of range──► chase      (re-path ≤ every repath_interval)
  attack: one AttackRequested per 1000 / aspd ms
  chase / attack ──target gone or dead · farther than chase_range from home · no path──► return (AggroLost)
  return ──home──► idle   (ignores players and hits; after return_timeout it is put on its home cell)
  ```
  A monster back on its home cell raises `MonsterReturned`; combat then resets its damage shares and, if `ai.heal_on_return` (default true), heals it to full.
- **Threat and taunt** (T-1004; terms and the full rule in VOCABULARY "Threat and taunt"). Monsters of the wild side only. The rule above is unchanged: a
  monster takes its target (the latest attacker of the tick it was provoked in, or the player it sighted) and **keeps it**. Two things can now change a
  target a monster already has, and neither sends it home (no `AggroLost`):
  - *Threat.* Each monster has a threat table: two fixed arrays of `MonsterAiSystem.ThreatSlots` (8) attackers, part of its per-monster state, never grown.
    The AI's `DamageDealt` handler adds damage × the attacker's `threat` stat / 100 to the attacker's entry, so with `threat` 0 (every sample job and
    monster) every entry stays 0. Only in a tick after the table changed does the monster compare: it turns to the living attacker whose entry is strictly
    above its target's (`AggroGained` `threat`). Zero everywhere means no entry is ever above another, so **without threat and taunts the behaviour is
    exactly the old one**; an idle monster hit by several in one tick takes the highest entry instead of the latest attacker, which again is the latest
    attacker when all are 0. `EntityDied` drops the dead from every table; giving up (leash, unreachable, target gone) clears it.
  - *Taunt.* `TauntRequested` (from combat, §6.3) is handled when the tick's events are delivered: a returning monster, a player's summon and a taunter
    standing beyond the monster's leash are ignored; otherwise `ai.taunt_resist` is rolled from the instance's random source (only for a chance strictly
    between 0 and 1, so content without resist draws nothing) and the taunt is noted, replacing any earlier one. On the monster's next tick it takes hold
    (`AggroGained` `taunted`, unless the taunter already was the target) and from then on the monster's choice is skipped while the taunter lives on the
    instance, the time is not up and the taunter stands within `ai.chase_range` of the monster's home. When it ends the monster goes back to the target it
    had before the first taunt if that one is alive here (`AggroGained` `taunt_ended`), else it keeps the taunter as an ordinary target, and the table is
    compared again. The pursuit that follows is the old one: target gone, the monster's own leash and "no path" still send it home and clear taunt and table.
  - *Cost.* A monster that is not taunted and whose table did not change reads two fields per tick; a taunted one does one entity lookup per tick; neither
    allocates (tested: 0 bytes in the AI's tick with full tables rewritten every tick).
  - *Auto-battle and the quest autopilot* (§6.4.2, §6.4.3) do not read a monster's target and choose skills by their target shape, not by effect type: they are unchanged.
- **Skills** (T-501). When an attack is due, the AI first looks at the monster's `ai.skills` in order and casts the first one that is off cooldown, whose target
  is within the skill's `target.range` (a self skill always is; a ground skill aims at the target's cell) and whose `chance` roll wins; the cast takes that
  attack's place. A cast stands the monster still for `cast_time_ms` × its `cast_time_mod` (`SkillCastStarted`), then raises `SkillRequested`, which combat
  resolves on its next tick like an attack request (caster alive and free to cast, target alive and on the right side, range, line of sight above range 1,
  no hostile skill on a player in a safe zone; else `SkillRefused`), running the skill's effects through the runner (§6.3). The cooldown (`cooldown_ms`)
  starts when the cast ends. A lost target, `prevents_skills` or an `interrupt` effect (T-1003: `InterruptRequested` from combat, §6.3) drops a cast, and a dropped cast starts no cooldown. A monster held by `prevents_move` sends no moves and one held by
  `prevents_attack` requests no attacks. `stats --duel` models the same choice (ADR-002 row 118).
- **Phases** (T-1018; terms and the full rule in VOCABULARY "Monster phases"). A monster's `phases` are a list of `{ at_hp_percent, skills }` from the highest
  threshold to the lowest. They are the AI's, because the AI already owns what a monster decides to do and when: its per-monster state gains one number, the phases
  fired, and nothing is added to the pipeline. On every tick of a monster that has a phase left and is not walking home, **before the dormancy check**, the AI
  compares its HP with the next threshold (`Entity.Vitals`, whole numbers) and fires each phase the HP is at or below, in list order: it raises `BossPhaseChanged`
  and, for each of the phase's skills, a `SkillRequested` on the monster itself marked `Phase`. Combat resolves those like any skill request on its next tick,
  with one difference: a `prevents_skills` status does not refuse a request marked `Phase` (a phase is not a cast; a dead caster still does nothing). So everything
  a phase does goes through the one effect runner: there is no phase effect list, and `teleport`, `summon` and `zone`, which may stand only in a skill, are usable.
  - *Unlocking.* An `ai.skills` entry with `from_phase` n is passed over until n phases have fired; the rest of the skill choice is unchanged.
  - *The trigger.* `TriggerSystem` subscribes to `BossPhaseChanged` and notes the `boss_phase` triggers of every living entity of the instance, with the monster
    as the event's other party (§6.3): the Manager's Milestone Pay heals its party two ticks later.
  - *Starting over.* `MonsterReturned` with `ai.heal_on_return`: the AI sets the phases fired back to 0 and clears its skill cooldowns before it raises the event;
    combat, which hears it, ends every status of a monster that has phases (`removed`) before it heals it, so the max HP it heals to is the plain one. Without
    `heal_on_return` neither happens. A respawn is a new entity with a new state. A hot reload removes every monster, so it also starts every fight over.
  - *Cost.* A monster without phases, or with all of them fired: one comparison a tick. One with a phase ahead: two multiplications. No allocation until a phase
    fires (its event and its skill requests), and no random number.
  - *Limits.* The duel (`stats --duel`) runs no phases. A phase's skills have no target to aim at, so they are self skills; what must reach the players is an
    `area` in one. Nothing tells a client which phase a boss is in: it sees the skills used and the statuses, like everything else (a boss HP bar is not built).
- **Monsters with a schedule** (T-1018). `MonsterDef.schedule_id` is the spawner's: an entry of the grid whose monster has one is filled only while the
  instance's calendar view (§6.12) says the schedule is active, and its living monsters are despawned when it is not (one lookup per such entry and tick; an
  unknown calendar counts as not active; out of season no random number is drawn for the entry). It mirrors the scheduled NPC of §6.15. The game's use is the
  December horde, which shares `schedule.december` with the live event that announces it (§6.13): the event carries no spawn list, the schedule is the link.
- **A player's summon** (T-502, ADR-002 row 205). The rule: it is on its owner's side. `Ally` replaces the wild state machine for a monster with
  `SummonedByPlayer`: it never scans for or targets a player; it attacks the nearest living monster that is not a player's summon within its `chase_range` of itself **and**
  of its owner (a scan every `think_interval_ms`), or whoever just hit its owner or itself; with nothing to fight it follows its owner to within `ai.wander_radius` cells
  (re-pathing every `repath_interval_ms`). It has no home and no leash and stays idle while its owner is gone. It earns nobody EXP or loot (credit goes to players only).
  Combat refuses a player's `attack` on it (`invalid_target`), and areas and skills treat it as an ally.
- **Cast events** (T-502). A monster's cast with a cast time also raises `SkillCastEnded` (`done`, or `interrupted` when it loses its target, is stunned or is hit by an `interrupt` effect), for the cast bars.
- **The AI only decides.** It walks with `MoveTo` / `StopMove` intents (applied on the next tick) and follows the movement events; it asks
  combat to attack with the `AttackRequested` event (attacker, target, both cells, range, time). Combat (§6.7) re-checks and resolves the hit and
  publishes `DamageDealt` / `EntityDied`, which the AI and the spawner listen to. Nobody calls another system.
- **Dormancy.** An `idle` or `wander` monster that no player could be seeing (no player's AOI window, `aoi.view_radius` buckets of
  `aoi.bucket_size`, covers its bucket) does nothing. Players come from the instance's player list (`MapInstance.Players`), bucketed once per
  AI tick, so the cost is O(players) plus a few bucket reads per awake monster, never O(entities). A dormant map allocates nothing per tick.

### 6.7 Combat loop
One system, `Game.Server/World/Combat` (`combat`), after the monster AI. Numbers from `MonsterDef` and `balance.yaml` `combat`, `death`, `loot`.

- **Vitals.** Players and monsters with a stat sheet get `Entity.Vitals` (current HP/SP) when they enter a map, full at `max_hp`; they travel
  with the entity across warps. Every tick they are clamped to a changed sheet's maxima (a higher max does not refill). HP never goes below 0.
- **Weight.** A player at `burdened` (§6.8) does not regenerate; one at `overweight` cannot attack: `AttackTarget` is refused and a running auto-attack
  ends, both with `overweight`.
- **Regeneration.** Each tick every living player and monster regenerates `hp_regen` / `sp_regen` points per second of simulated time (the derived
  stats; fractions of a point are carried, so the total follows the rate whatever the tick length), never above max. Dealing or taking an
  attack (a miss included) pauses it for `regen.out_of_combat_delay_ms`. The dead never regenerate. A monster healed back to full by it
  forgets its damage shares, as when a hit leaves it at full HP.
- **Effects and statuses** (T-501): combat hosts the instance's effect runner (§6.3): each tick, after regeneration, every living entity's statuses tick and
  expire (entity id order); after the attack requests, last tick's `SkillRequested` events resolve (above, §6.6) and last tick's `ItemUsed` events run their
  consumable's effects on the user (a user that left the map or died in between is not affected; the item stays used). A status's damage lands through the
  same path as a hit, with the applier as source and killer. Every entity's statuses go on `Entity.StatusLook` at the end of the tick for the AOI.
- **Per tick:** intents (`AttackTarget`, `StopAttack`, `Respawn`) → vitals clamp and regeneration → status ticks → the monster `AttackRequested` events raised last tick,
  in order, each re-checked (both alive on this map, a player target not in a `safe` zone, Chebyshev distance within the request's range,
  and for a ranged attack (range above 1) line of sight between the two cells, and an attacker free of `prevents_attack`; otherwise `AttackRefused` with a reason) →
  skill requests → triggers fired last tick (T-1006, §6.3) → aura statuses to hold or end (T-1007, §6.3) → ground zone lists to run (T-1008, §6.3) → consumables used → player auto-attacks in entity id order → ground item expiry → status looks.
- **Player skills** (T-502). `UseSkill` is an intent combat owns (with `LearnSkill` and `ChangeJob`). It is checked on arrival, in this order: caster alive, skill known,
  learned (`not_learned`), not passive, level up to the learned level (`level_too_high`), not held by `prevents_skills`, weapon type in `weapon_types` (`unarmed` without a
  weapon: `wrong_weapon`), off cooldown, SP for the cost at that level (`not_enough_sp`), a hostile skill not from a safe zone, then the aim: a ground skill needs an
  in-bounds cell, an entity skill a living target on the right side (`friendly` against the players' side; none given: a friendly skill is cast on the caster).
  An accepted order replaces any auto-attack or cast and **walks into range** like an auto-attack (the skill's range, `SkillRules.Range`: `target.range` plus the caster's `skill_range`, never below 1, T-1001; Chebyshev, and line of sight above range 1), then
  **casts standing still** for `cast_time_ms` × the caster's `cast_time_mod` (floored; `SkillCastStarted` when above 0). A move, `stop`, a new order, death,
  `prevents_skills`, a lost target or an `interrupt` effect (T-1003, with `SkillInterrupted`) ends the cast without cost (`SkillCastEnded` `cancelled` or `interrupted`). **When the cast time is up** the SP is spent and the cooldown
  starts (`SkillCooldownStarted`, `SkillCastEnded` `done`) and a `SkillRequested` goes out, which the effect runner's host resolves on the next tick with all the checks of
  §6.6 (range and sight again; a refusal there still costs the SP). Cost, cast time and cooldown are formulas of the skill `level`.
- **A skill's currency cost** (T-1009, §6.5). The currency is in the bag, and the bag is the inventory's (rule 7), so combat neither reads nor changes it. *The check:* the inventory keeps a copy of the balance on the entity (`Entity.Currency`, set with `Entity.Load` on every inventory tick and every change), and combat compares the cost with it wherever it checks the SP (the order, the start and the end of the cast): `cannot_afford`. *The payment:* when the cast time is up combat takes the SP, starts the cooldown and raises `SkillCostRequested` (player, skill, amount) right before the cast's `SkillRequested`, which carries the amount (`CurrencyCost`). On its next tick the inventory takes the amount from the bag in one step or not at all, before that tick's intents, and answers `SkillCostResolved`; taken, the owner is sent `inventory_changed` with the cause `skill_cost` and the new `currency` (an existing message and a new vocabulary term: nothing in the protocol changed). **Combat runs the skill's effects only when the answer says the cost was taken.** Events are delivered at the end of a tick, so that answer arrives one tick after a skill without a cost would resolve: a request with a cost is held that one tick and resolves **two ticks after the cast ended instead of one** (100 ms later; requests that waited resolve first). A cost that was not taken (something spent the currency between combat's check and the inventory's tick, such as a trade confirmed on the same tick or a second cast in the tick before the copy was refreshed; or nobody answered) refuses the skill with `cannot_afford`, runs nothing, changes nothing in the bag, and gives back what the cast took: the SP (never above the maximum) and the cooldown (the owner is told a cooldown of 1 ms, as for a `reduce_cooldown` to nothing). A cost that was taken stays taken when the re-check then refuses the skill (the target died in between), like the SP. A character's bag can never go below 0: the inventory's check and its subtraction are one step.
- **Player auto-attack.** `AttackTarget` (monsters only; refused in a `safe` zone) keeps attacking until the target dies or leaves, the player
  sends `StopAttack`, a new move order (seen as a `MovementStarted` / `MovementStopped` combat did not cause), or no path leads into range.
  The player walks in with `MoveTo` (re-path at most every `combat.player_repath_interval_ms`) and attacks at its `aspd` within
  `combat.player_attack_range`; a ranged attack also needs line of sight, and without it the player walks closer as when out of range.
  Standing in a safe zone it neither hits nor can be hit.
- **Disconnected characters fight on.** A character in its disconnect grace period (§10) is an ordinary player entity: it stops
  walking but can still be attacked and killed (disconnecting is no escape), stays dead, and a resumed session sees it dead and sends
  `Respawn`. Combat has no special case for it.
- **Hits.** Every attack goes through `CombatResolver` with one reused `AttackContext` (monster element, race and size from `MonsterDef`;
  a player's `weapon_atk`, `refine` and attack element from its equipped weapon, `Entity.Weapon`, set by the inventory, §6.8; 0 and neutral unarmed).
  A weapon's `attack_range` replaces `combat.player_attack_range`. The target's statuses act on the damage first (the damage intake, T-1002, §6.3: `immune`, `redirect`, `absorb`,
  `on_lethal`); HP changes by what is left, clamped to 0..max; `DamageDealt` carries that amount, a "Hit results" term and HP left.
  A target that lost HP and lives then loses its `breaks_on_damage` statuses (T-1003), and the HP lost is what a `damage` effect's leech takes its share of.
  An auto-attack reads the attacker's `damage_dealt` and `crit_damage` and the target's `damage_taken`, and its formulas see the situation variables
  (HP percent of both, their distance, the attacker's `Entity.CarriedWeight`, which the inventory keeps) (T-1001, §6.3). The same `SkillRules.Range` is
  used when a skill resolves, by the monster AI before it starts a cast, and by the autopilot when it looks for a partner to help.
- **Death** at 0 HP, in the same step: `Dead = true` (movement stops it, the router drops its intents, combat ignores it), `EntityDied`. A monster
  stays as a corpse for `death.corpse_ms`, is then despawned, and is respawned by the spawner. A player stays dead on its cell until `Respawn`, then comes back with
  `death.respawn_hp_percent` of max HP at the respawn point of the map it died on (the map's `respawn` cell, else the first warp arriving on it, else the `new_character` start); on death it loses
  `death.exp_penalty_percent` of its level's requirement, never more than its EXP (`ProgressionRules.LoseBaseExp`: no level loss).
- **Shields and shares in the credit** (T-1002). The damage shares below count the HP a monster **really lost** to each player's hits, so the intake needs no rule of its own:
  damage an `absorb` pool or `immune` took earns no share (no HP was lost); a redirected share is credited on the monster that took it, to the original attacker, who is also
  its killer if it dies of it; `on_struck` damage is the bearer's own (a player wearing thorns earns its share). A monster kept alive by `on_lethal` keeps its shares.
- **Kill credit** (T-602): when a monster dies combat raises `MonsterKilled` with every player that has a damage share in it and is still on the map, in first-hit order: the
  same players who share its EXP. Quests count `kill` objectives from it; party members near the kill get credit through `PartyKillCredit` (T-902, §6.9).
- **EXP.** Per monster, the HP each player took since its last full-HP moment. On death the players still on the map share `base_exp` /
  `job_exp` in proportion (largest remainder; ties to the first hitter; the shares add up exactly) through `ProgressionRules`, which raise
  `ExpGained` and `PlayerProgressed` (`LevelUp` / `JobLevelUp`); the sheet takes the new levels and job bonuses. Progression is kept per
  character in an `IPlayerProgressionStore` shared by all instances (saved with the character, §3).
- **Drops.** Each `drop_table_ids` table rolls every entry on its own (`chance`, then a quantity in `min..max`) with the instance random.
  Each drop is an `EntityKind.Item` entity on a random walkable cell within `loot.spread_radius` of the death cell (`ItemDropped`); for
  `loot.priority_ms` only the top damager may take it (`LootRules.MayPickUp`), and after `loot.lifetime_ms` it is despawned
  (`ItemExpired`). Clients see ground items as kind `item` (§10) with their quantity and whether they may take them now, never the owner or the timers.
  Picking them up is the inventory's (§6.8).

### 6.8 Inventory
One system, `Game.Server/World/Inventory` (`inventory`), after combat and before the AOI; the rules are pure functions in `Game.Shared/Items`
(`InventoryRules`, `InventoryState`), shared with the tests. Numbers from `balance.yaml` `inventory` and `new_character.start_items`; the weight limit is the
derived stat `weight_limit` (`formulas.yaml`).

- **Model.** Per character, an `InventoryState` in an `IInventoryStore` shared by every instance (saved with the character, §3). An **entry** is a
  stack of one item up to its `max_stack`, or one equipment item with its own instance id, its socketed cards (in socket order) and its refine level. Entry ids come from the store,
  permanent and unique over all characters and server runs (§3 "Item ids"; without a database only for the run); an equipment item dropped and picked up again keeps its id, cards and refine level (they ride on the ground item, which clients never see them on). Worn entries stay in the inventory (their slot is set), so they count
  toward `inventory.max_entries` and the weight, and putting something on never needs room. **Weight** = Σ `weight × quantity`.
- **Weight states** (`WeightStates`, from the weight as a share of `weight_limit`): `normal`; `burdened` from `inventory.burdened_percent` (50%): no natural
  HP and SP regeneration; `overweight` from `inventory.overweight_percent` (90%): no regeneration and no attacks (§6.7). A pick-up that would pass 100% is
  refused (`too_heavy`). The state is on `Entity.Load`; the limit is re-read whenever the stat sheet changes (a level, STR from equipment), and the owner is told.
- **Atomic operations.** Every change (pick up, use, equip, unequip, drop) checks everything first and returns an "Item reasons" term with nothing changed;
  only then does it change the state, in steps that cannot fail, inside one tick. So the state is whole at the end of every tick, which is when it is copied for a save
  (§3). A refusal is an `ItemRefused` event and a `rejected` message.
- **Intents** (`PickUp`, `UseItem`, `Equip`, `Unequip`, `DropItem`, `InsertCard`, `RefineItem`; rate-limited like every client message).
  - *Pick up:* the gateway checks the target is a ground item the client sees and stops the auto-attack; the inventory walks the player with `MoveTo`
    until it is within `inventory.pickup_range` (1, Chebyshev) of the item, then checks `LootRules.MayPickUp`, the weight and the free entries, and takes
    it (`ItemAcquired`; the entity is despawned). A new move order or a stop cancels the walk (`cancelled`), no path ends it (`unreachable`), and an item taken
    or expired meanwhile is `item_gone`. Two players on one item in the same tick: the intent that arrived first wins.
  - *Use:* a consumable that is not worn, off its cooldown (`cooldown_ms` per item id, on the server clock so it holds across maps). Its effects go through
    the effect runner (T-501, §6.3): the inventory uses the item up and raises `ItemUsed`, and combat runs its effects on the user on its next tick, at level 1.
    **Item stats** (T-1009): the cooldown a use starts is the item's `cooldown_ms` × (100 + the user's `item_cooldown_mod`) / 100, floored, with the stat counted only within
    `inventory.item_cooldown_mod_min` .. `_max` (`InventoryRules.ItemCooldown`; cooldowns are per item id, there is no shared one, and a running one is not changed). While the item's own
    effect list runs (`EffectRunner.RunItem`), every `heal` and `restore_sp` amount is multiplied by the user's `item_power`, (100 + value) / 100, never below 0: first, then `heal_power` and
    `heal_taken` for a `heal`, then one flooring. What a status the item applies does is that status's and is not scaled. "+50% potion effectiveness, -50% item cooldown" is a passive with
    `item_power` flat 50 and `item_cooldown_mod` flat -50.
    Every effect type runs (an effect that could not is a load error), so the antidote cures poison and the Swift Elixir applies Swift. `consumed: false` items stay.
  - *Equip:* kind `equip`; `slot` (any one of the item's `slots`; without one, the first of them that is free, else the first); `min_base_level`;
    `job_ids`, and for a weapon its type in the job's `weapon_types`. A filled slot swaps in the same operation. **Two-handed rule (data):** a weapon whose
    `weapon_type` is in `inventory.two_handed_weapon_types` (`sword_2h`, `staff`, `bow`) placed in `weapon` also takes `shield`: putting it on takes a
    shield off, and putting a shield on takes it off. Modifiers are evaluated once, with `refine` = the entry's refine level, and go onto the stat sheet with the source
    `equip:<entry id>`; each socketed card's modifiers go on with their own source `card:<entry id>:<socket>` (§6.1); taking the entry off removes exactly those sources.
  - *Unequip:* a worn slot (`not_equipped` otherwise). *Drop:* a carried entry (worn ones are `item_equipped`), 1..its quantity, onto the player's cell
    as a ground item with no owner (`ItemDiscarded`), gone after `inventory.dropped_lifetime_ms`.
  - *Insert card* (T-402, `InsertCard`): a card entry into an equipment entry, carried or worn, when one of the card's `slots` is one of the item's
    `slots` and it has a free one of its `card_slots`; refusals `item_gone`, `not_a_card`, `not_equipment`, `card_does_not_fit`, `no_free_socket`. For good
    (removing cards is a later NPC service). One card unit is used up (its weight goes; the equipment's own weight stays). Worn, the card counts at once (`CardInserted`).
  - *Refine* (T-402, `RefineItem`): a `refinable` equipment entry, carried or worn, one level up using `content/refine.yaml` (`RefineDef`, validated at load:
    one step per level 1..`max_level`, `success_percent` 1–100, `material_item_id` a `material` item, `material_quantity` ≥ 1, `failure` a "Refine failures" term).
    Refusals `item_gone`, `not_equipment`, `not_refinable`, `at_max_refine`, `missing_material` (carried units only). Then the material is used up, one
    `Next(100)` of the instance's seeded random decides: below `success_percent` the level goes up, else the step's failure: `keep`, `down` (not below 0) or
    `break` (the entry is gone with its cards). A worn entry's modifiers are re-evaluated (or removed when it broke) and the weapon's `refine` reaches combat
    (`Entity.Weapon`). `ItemRefined` → the owner's `refine_result`. **Armour rule:** refine affects armour only through the item's own modifiers, which may use
    the formula variable `refine` (Padded Vest `def: 4 + refine * 2`, Wooden Buckler `def: 2 + refine`); no formula change. Refining costs no currency until currency exists.
    Sample data: max +7; +1 and +2 always succeed, then 90/75/60/45/30 %, Temper Shards ×1–3, failures keep up to +4, down at +5 and +6, break at +7.
  - *Refining through a skill* (T-1022). A skill's `open_service` effect (`service: refine`, VOCABULARY "Effect types") opens the refine service for its **caster only**, with no NPC:
    combat raises `ServiceRequested` (hard rule 7), and the dialogue system, which owns what is open, opens it on its next tick for a living player on the map
    (`Entity.OpenService` = `refine`, `Entity.ServiceBySkill` = true, `ServiceOpened` with no NPC → the owner's `service_opened` with `npc` 0), ending a dialogue or an NPC's
    service the player had (`replaced`). It has no range; it ends (`DialogueEnded`) when the player dies, leaves the map, starts a dialogue or closes it, and a cast while it is open
    keeps it. v1 refines the caster's **own** items only. The `refine` intent is the one above, unchanged: the same gate (`service_required` without an open service), checks,
    material, single roll and failure outcomes. Two things differ while `ServiceBySkill` is set, both in `InventoryRules` (`SkillRefine`):
    - **The chance** is `success_percent` + the refiner's stat `refine_bonus`, the stat counted within 0 .. `refine.yaml` `skill_bonus_cap` and the sum never above 100
      (`InventoryRules.SuccessPercent`). The stat comes from the skill's own `passive_modifiers` (an active skill may have them since T-1022: they are on the sheet while it is learned).
      Sample data: `skill_bonus_cap: 10`; Asset Appraisal gives 2 per level, so +10 at level 5 (90/75/60/45/30 % become 100/85/70/55/40 %). An NPC's refine never reads the stat.
    - **The crafter's stamp.** A **success** sets the entry's `Crafter` to the refiner's permanent character id (`Entity.CrafterId`), replacing an earlier stamp; a failure, and any NPC's
      refine, neither writes nor removes one. The stamp is part of the entry, so it goes wherever the entry goes: a trade, a drop and pick-up (on the ground item, never sent), the
      personal and the guild storage, a save and a load. Only an id is stored. `CrafterDirectory` turns it into a name **when the item is sent**: it knows every character that joined
      this server run, and asks the database for the ids on a loaded character's items and on a storage withdrawal before they are shown; a name from the database is read again
      after 10 minutes. So a renamed character shows its new name, and a deleted or erased one shows nothing (deleting a character or erasing an account also blanks its stamps on
      every stored item in the same transaction, STORE_COMPLIANCE §6 point 3e). The name is in the owner's `inventory` / `inventory_changed` entry and in a `trade`'s item as `crafter`, display text only; a
      storage's entry list does not carry it. A character that is not stored (a dev login on a server with a database) stamps nothing; without a database a dev login gets an id
      made from its name, for the run.
    The client is told no number of the bonus: the refine offer shows the bundle's chance and says that the skill adds to it.
- **What other systems read** (hard rule 7, no calls): the sheet's modifiers; `Entity.Weapon` (type, `weapon_atk`, refine, range, element) for combat;
  `Entity.Look` (weapon type and the worn item ids that have a worn visual, in slot order) for the AOI; `Entity.Load` for combat; `Entity.Currency` (T-1009) for combat's check of a
  skill's `currency_cost` (§6.7).
- **Currency** (T-602): one balance per character, `InventoryState.Currency`, kept with the bag so one transaction can take items and pay or spend currency;
  sent as `currency` in `inventory` and `inventory_changed` and shown in the bag with the bundle's `currency_name`. Quest rewards and shop sales add to it; shop purchases spend it,
  and so does a skill with a `currency_cost` (T-1009: `SkillCostRequested` → the amount taken in one step, `inventory_changed` `skill_cost`, `SkillCostResolved`; §6.7).
- **Real money** (game branch): what may be sold and never sold, and why pesos and a premium currency never convert or meet in a trade, stall, drop or storage, is [ADR-008](decisions/ADR-008-monetisation.md) (rules R1-R18).
- **Premium currency** (T-1053, ADR-008 R9-R15, R17): engine id `premium_currency`, the **account's** on every world (display name `premium_currency_name` in `balance.yaml`), never the bag's
  `currency`. `Game.Shared/Premium/PremiumBalance.cs` holds its rules (paid and earned parts, never below zero; a spend takes earned first, a revoke paid first down to zero and records the
  shortfall); `Game.Server/Premium`: `PremiumWallet` (the service: grants, purchases, refunds by order id, staff changes; it raises `PremiumBalanceChanged` and `PremiumShortfall` on its own
  bus, and the gateway sends the account's sessions `premium_balance`, display only), `IPremiumStore` (`MemoryPremiumStore`, `PostgresPremiumStore`). In PostgreSQL (migration `PremiumLedger`):
  `premium_balances` (one row per account, locked `FOR UPDATE` by every change, a check that both parts are never below zero) and `premium_ledger` (append-only: triggers refuse `UPDATE`, `DELETE`,
  `TRUNCATE`; unique `(reason, ref_id)`, and `(account_id, ref_id)` for purchases, so an order, callback or request changes the balance once and a repeat answers the first row). A spend and the
  delivery of what it bought are one transaction (`PremiumDelivery`, hard rule 10). No trade, stall, drop, storage, guild, inventory or shop code has a type that holds it, and no client message
  carries it (`PremiumSeparationTests`). Staff read, grant and revoke it through the admin API (§12, docs/ADMIN_API.md). The premium catalogue (`content/premium/`, `premium.*`, empty for now) is an
  allow-list checked at load (`PremiumCatalogueRule`, R15); the shop that spends it is T-1055, store billing T-1054.
- **Shops** (T-603, `ShopContent`, `InventorySystem`, `Game.Shared/Shop/ShopRules.cs`). A shop is a `ShopDef` (`shop.*`, `content/shops/`): a stock list of item ids with an optional own price; load
  validation needs at least one row, no item twice, every price from 1 to `ShopRules.MaxUnitPrice` (1,000,000,000; the item's `buy_price` counts when a row sets none) and every item to exist.
  `shop.max_buy_quantity` (`balance.yaml`, 99) caps one purchase. A dialogue opens it with `open_service` (`service: shop`, `shop_id`). The **inventory** system (not the dialogue system) owns the two
  intents, because the items and the currency are one transaction (rule 10): `shop_buy` (item, quantity) and `shop_sell` (entry, quantity). **The client never sends a price**; every price is the
  server's: a buy costs the stock row's price, a sale pays the item's own `sell_price`. Both need a living player with a `shop` service open and the NPC within `dialogue.talk_range`
  (`service_required`, `out_of_range`, `dead`). **Buy** is refused unless the item is in the open shop's stock (`not_in_stock`), the quantity is from 1 to the limit (`invalid_quantity`,
  `quantity_limit`), the total is affordable (`cannot_afford`; a price × quantity beyond the `long` range counts as unaffordable: `ShopRules.TryTotal` never wraps) and the bag takes it
  (`inventory_full`, `too_heavy`). **Sell** works on a carried entry and is refused for a missing one (`item_gone`), a worn one (`item_equipped`), a bad quantity (`invalid_quantity`), a quest item or an
  item with `sell_price` 0 (`not_sellable`: the two reset items are priced to buy, not to sell back) and a balance that could not hold the proceeds (`currency_full`). **Decisions:** any carried item with a
  sell price sells to any shop, not only the shop's own stock; starter items sell like any other once they are in the bag (a worn one must come off first); quest-kind items never sell; an
  item that an active quest still needs can be sold, and the quest's counter simply drops (nothing is lost for good: it can be gathered again). Every check runs before anything changes and the last
  one that can fail is the add or the remove itself, which changes nothing when it refuses; so items and currency move together or not at all, in one `inventory_changed` (`shop_buy` / `shop_sell`,
  with the new `currency`). A refusal is `ItemRefused` → `rejected` (`intent` `shop_buy` / `shop_sell`, `entry` or `item`). When the shop opens the inventory answers `ServiceOpened` with `ShopOpened`
  (the owner's `shop` message: the priced stock, the sell prices of every item a shop buys, the buy limit). The display bundle has no prices (§5.4): the sell prices ride in `shop`, which only a
  player at a shop is sent.
- **Shop price stats** (T-1009, `ShopRules.BuyPrice` / `SellPrice`). A character's `shop_buy_mod` and `shop_sell_mod` (bonus stats, §6.1; 0 without a modifier) change what it pays and is paid, on the server, when
  the purchase or sale is priced: a buy costs the stock row's price × (100 + `shop_buy_mod`) / 100 **rounded up**, a sale pays the item's `sell_price` × (100 + `shop_sell_mod`) / 100 **rounded down**, neither below 1
  nor above `ShopRules.MaxUnitPrice`, worked out in exact decimal arithmetic per unit and then multiplied by the quantity. Each stat counts only within its bounds in `balance.yaml` `shop`
  (`buy_mod_min` .. `buy_mod_max`, `sell_mod_min` .. `sell_mod_max`; the sample: -50 .. 100 and -50 .. 50; a lowest bound from -99 to 0, a highest from 0 to 900; left out they are 0 and the stats do nothing).
  **The arbitrage guard:** for every row of every shop, the lowest price anyone can pay (at `buy_mod_min`, rounded up) must not be below the highest price a shop pays for that item (its `sell_price` at
  `sell_mod_max`, rounded down); otherwise buying and selling back would make currency. A content set that breaks it is a load error on the stock row naming the item and the shop (`ShopRule`; with both bounds at 0 it is the plain rule that a
  shop does not sell below the sell price), and `ShopContent` refuses to boot with it whenever a bound lets the stats move a price; since both stats count only within the bounds the guard was checked at, no build of passives, items and buffs can break it at run time. **What the client shows:** the `shop` message
  already carries a price per entry, so the inventory builds it with this player's prices (the shared lists when both stats are 0) and raises `ShopOpened` again when one of the two stats changes while the shop is
  open (a buff ran out), so the list a client shows is the list the server charges by; nothing in the protocol changed. The total a purchase or sale moved reaches the client as the `currency` of its
  `inventory_changed`. "NPC shop discount, higher sell value" is a passive with `shop_buy_mod` flat -5 × level and `shop_sell_mod` flat 5 × level.
- **Personal storage** (T-818, §6.8.1 below).
- **Quest turn-ins** (T-602): `QuestItemsRequested` takes the consumed items and gives the item rewards (`TryExchange`, all or nothing) and adds the currency, then `inventory_changed`
  (`quest`) and `QuestItemsResolved`; a refusal changes nothing and the quest waits (§6.4).
- **Starting items** are data: `new_character.start_items` (`item_id`, `quantity`, `equipped`), validated at load. A new character gets them when the
  inventory first sees it; today the Bone Dirk (worn) and three Healing Draughts.

#### 6.8.1 Personal storage (T-818)

A bank at an NPC: items and currency kept beyond the bag's weight and room. `Game.Server/Storage/PersonalStorage` (the service), `IPersonalStorageStore`, `Persistence/PostgresPersonalStorageStore`,
`World/Storage/StorageTransfer` (the bag's side on the tick); the bag's rules are guild storage's `Game.Shared/Guild/GuildStorageRules` (T-905), used as they are; migration `20261130031125_AccountStorage`
(one table, `account_storage`). ADR-002 rows 600-609. Per account per world (ADR-004 point 4, T-819): a `world_id` column (default `main`) on every row, the head row's unique index and every
account filter on (account, world), and `PostgresPersonalStorageStore` serves the world of its process; a save lands a move on the mover's world (ADR-002 rows 601, 623).

- **Whose: the account's.** Every character of an account sees one storage: moving things between one's own characters is what a bank is for, and trade (T-903) needs two players online.
  A deleted character takes nothing with it (its storage was never its own), so deleting a character is never refused for it; erasing the account (T-703) deletes the storage with the account,
  in the erasure's transaction. Items content marks `tradeable: false` stay in the bag (`not_tradeable`): they are bound to their character, and an account storage would hand them to another one
  (the quest token is one). Cosmetics (T-708, T-709) are the wardrobe's, not items, and never pass through it.
- **Opening** is an NPC service: a dialogue's `open_service` with `service: storage` (the sample: the meadow merchant's second choice). It stays open while the character is within
  `dialogue.talk_range` of the NPC, as a shop does (walking away, warping, dying, closing or another talk end it). `storage.open_fee` (0 in the sample) is taken **with the choice**: the
  dialogue's item request carries it, and the inventory takes it in the same all-or-nothing step as the choice's item actions, so a fee the bag cannot pay refuses the choice (`cannot_afford`,
  a "Dialogue reasons" term) and nothing opens or is taken. When the service opens, the gateway reads the account's storage off the tick and sends `storage` (after `service_opened`).
- **Rules** (`balance.yaml` `storage`): at most `storage.max_entries` entries (100; moves under way count) and `storage.max_currency` (1,000,000,000; deposits under way count). **Never limited
  by weight**: a storage counts entries only; what it holds weighs nothing until it is back in a bag. Entries keep their permanent id, cards and refine level; a part of a stack is a new entry
  with a new id (ADR-002 row 485), and entries are not merged on the way in or out, as in guild storage. A deposit takes a carried, unworn, tradeable entry (or units of a stack) or currency;
  a withdrawal must fit the bag: a free entry (`inventory_full`), the weight limit (`too_heavy`) and the most currency a bag holds (`currency_full`).
- **A move is atomic** (rule 10), guild storage's road (ADR-002 row 480): (1) a **hold** in the database, one transaction that locks the account's head row of `account_storage` and checks
  the room or the stock; a withdrawal takes the entry (or the part, or the coins) out of the storage at once, a deposit keeps a place (or its coins' room). (2) The **bag's side** on the tick
  (`StorageTransfer`, run by the inventory): the `storage` service must still be open and its NPC within range (`service_required`, `out_of_range`), then `GuildStorageRules` moves it all or
  nothing and puts `StaffNote.ForPersonalStorage` on the character's save. (3) The **save** that first has that side lands the storage's side in its own transaction (`LandAsync`: a deposit's
  entry and coins go in, a withdrawal's hold is settled). A refusal on the tick, a tick that never runs it (`--guild-payment-wait-ms`, then `TryAbandon`), or a stay that ends before the save
  undoes the hold (`ReleaseAsync`). After a **crash** the hold waits for the next claim of a character of the account, which undoes the holds of that character and of every other character of
  the account that no live server run holds (none of their stays can save any more). A withdrawal whose hold is gone at landing throws and rolls the save back rather than make an item twice.
  A crash or a lost connection anywhere in this leaves each id in exactly one place (tests: `PersonalStorageDatabaseTests`).
- **Answers.** A landed move is answered with `storage` (the storage read again); a refusal with `rejected` (`intent` `storage_deposit` / `storage_withdraw`, a "Storage reasons" term; the
  bag-side terms are the guild storage's words). The bag's change is an `inventory_changed` (`storage`). Moves are rate-limited per account (the guild intents' numbers) and handled one after
  the other per session, off the tick and off the receive loop. A dev login has no account: its moves are `unavailable`.
- **This process only** for the window: a second process's moves show at the next open. There is no log (it is one player's).

### 6.9 Party (T-902)
`Game.Server/Party` (`PartyService`, off the tick) and `Game.Server/World/Party` (`PartyRoster`, `PartySystem`, `PartyKillCredit`); the client's `PartyBook` and `PartyPanel`. Numbers from
`balance.yaml` `party` (game rules) and `formulas.yaml` `party_exp`; the invite rate and the state interval are server configuration (`PartyOptions`, `--party-<name>` or `GAME_PARTY_<NAME>`:
`invites-per-minute` 6, `invite-burst` 4, `status-interval-ms` 1000).
- **Where a party lives.** In the memory of one server process, never in the database: nothing about a person is stored (STORE_COMPLIANCE unchanged), and a restart ends every party. Its members are
  characters this process's gateway holds, so all are on this process: v1 runs one game process per world (§3), so a member on another process cannot happen; an invite finds only characters playing
  here, and a member who leaves the world (logout, end of the grace period, a staff kick) leaves the party. Cross-process parties are out of scope (a later task would move the roster behind a shared store).
- **Rules.** One party per character; `party.max_members` (5) including the leader. Only the leader invites, kicks and hands over. **Invite** by name (as names compare, T-701) or by tapping a player on
  the same map (`target`): rate-limited per account (a dev login per entity), then refused `not_online` (also when the invited **blocks** the inviter through T-901's blocks: the same answer), `invalid_target`,
  `not_leader`, `full`, `already_in_party`, `invite_pending`. The invited gets `party_invited` and answers with `party_answer`; it expires after `party.invite_timeout_ms` (30 s) and both are told
  (`expired`). An accept joins the inviter's party, or makes one the inviter leads; it is checked again then (`full`, `already_in_party`, `no_invite`).
  **Leader leaving**: the earliest-joined member who plays now leads, else the earliest-joined (the order is the join order, shown in the panel). **A party of one ends** (`disbanded`).
- **Disconnects.** A member in its grace period (§10) stays a member, shown `away` to the others, and gets its party and any invite again with its next `welcome`: a phone that drops on a lift comes
  back to its party. When the grace period ends it leaves like a `party_leave`. The party service looks at who the gateway still holds on each pulse (`status-interval-ms`), so a member leaves at most
  a second after the world let it go. It cannot be made leader while away.
- **EXP share** (combat, §6.7, reading the roster). With nobody of the kill's damage dealers in a party, the split is exactly the old one (golden tests). Otherwise the monster's EXP is first split
  by damage between **shares**, by the same `ExpSplit`: each player in no party is one share, each party one share with its members' damage added up, in first-hit order. A player's share is its
  own. A party's share goes to the members who **share the kill**: alive, on the kill's map instance and within `party.exp_range` (12, Chebyshev) of the death cell, in party order. They split
  `party_exp` of it evenly (the odd points to the first in party order): `floor(exp * (100 + (share_count - 1) * 10) / 100)`, so one member alone gets exactly its part, two 110%, a full party
  140%. **Level gap**: when the base levels of those members differ by more than `party.exp_level_gap` (15), or none of them may share (all dead or far), the party's damage dealers split its
  share by damage as without a party. Base and job EXP the same way, through the same expression (one rule to learn; the job tables already scale per job). Kill credit for loot priority is unchanged.
- **Quest kill credit** (hard rule 7): the instance's `PartySystem` turns `MonsterKilled` into `PartyKillCredit` for the party members of credited players who are alive, on the instance and within
  `party.kill_credit_range` (12) of the death cell and had no credit of their own; the quest system counts their `kill` objectives from it (a tick later). Quests never call the party, the party never calls quests.
- **Members' state.** Each instance's `PartySystem` reports its party members every `status-interval-ms` (map, cell, HP and SP as whole percent, rounded up so a living member never shows 0, dead) to the
  roster; the party service sends each member the others' (`party_members`), only when they changed, and only to members. Whole percent is all a bar needs and costs a byte or two each: a party
  of five moving all the time is about 1 KB a second in all, nothing when it stands still. The area of interest is untouched: members out of view stay out of the world view; the client shows
  them by these cells only. (The AOI's `VisibleCap.AlwaysVisible` hook for party members is not used yet: ADR-002 row 427.)
- **Party chat**: the party service is the `party` channel's `IChannelMembers` (T-901's seam): the members who play now hear a line, with the mute, rate, text, blocks and reports of every channel.
- **No client authority**: the client sends intents (`party_*`, a tap's entity id) and shows what the server sends; who is in range, who gets EXP and who killed what are the server's.

### 6.10 Trade (T-903)
`Game.Server/World/Trade` (`TradeSystem`, the intents and events, on the tick), `Game.Server/Trade` (`TradeGate`, `TradeOptions`, off the tick), the swap in `InventorySystem` with the pure
`Game.Shared/Items/TradeRules`; the client's `TradeBook`, `TradePanel` and the party panel's Trade buttons. Numbers from `balance.yaml` `trade` (`range` 4 cells, `ask_timeout_ms` 20 s,
`max_entries` 10 per side); the ask rate is server configuration (`--trade-asks-per-minute` 6, `--trade-ask-burst` 3, or `GAME_TRADE_<NAME>`). Items have `tradeable` (default true;
`item.warden_token` is false), validated with the item schema; the bundle marks `untradeable` ones so the window does not list them (a hint: the server decides).
- **Asking.** A tap on a player opens the party panel with **Trade** beside its invite; each party member's row has Trade too. The gate takes the per-account rate limit and answers
  `not_online` for a player who does not play now or whose account blocks the asker (the same answer, as T-902), `invalid_target` for oneself; the rest is the tick's: both on one map instance
  (else `not_online`), alive, within `trade.range` (Chebyshev), neither in a trade nor with an ask of its own (`busy`), the asker not already waiting (`ask_pending`), and both saved or both
  development logins (`cannot_trade`: nothing may move between a saved character and one that is never saved). An ask expires after `trade.ask_timeout_ms`; a decline tells the asker.
- **Offers.** Each side offers carried entries, whole or part of a stack (`trade_offer` with a quantity, 0 takes it out; the same entry again replaces its line), at most `trade.max_entries`, and
  currency up to what it carries. Worn (`item_equipped`) and not-tradeable items are refused. The server keeps each offered entry **exactly as it was** (id, quantity, cards, refine) and sends
  both sides the two offers as it holds them (`trade`, with a `version`). When the inventory changes under an offer (the entry dropped, sold, used, equipped, refined) the offer follows what is
  carried now and both sides unlock.
- **Two steps.** Each side **locks**; any change to either offer, and `trade_unlock`, unlocks both and clears both confirms; every change raises the version. With both locked each side **confirms
  the version it saw** (`stale` for another, `not_locked` before), so a last-moment change voids a confirm. When both confirmed the same version the trade is frozen (`swapping`) and the swap is
  asked for (`TradeSwapRequested`).
- **Ends.** A cancel, a dropped connection or a takeover by another session (the gateway queues `TradeCancel disconnected`; a resume never finds a trade under way), death, a warp
  (`left_map`), leaving the world (logout, server stop, staff: `left`), and being farther apart than `trade.range` end the trade; nothing moves. Being attacked does not end it (dying does): a
  trade is two clicks from done, and a monster hitting a trader should not lose the trade it was confirming. Once both confirmed only the swap's answer ends it.
- **The swap**, on the inventory's next tick, before that tick's intents, in one step for both characters (`TradeRules.TrySwap`): it checks again that each side carries exactly what it offered
  (else `offer_changed`), that the receiver stays within `inventory.max_entries` (`inventory_full`) and its weight limit unless the swap makes it lighter (`too_heavy`), and that no currency
  passes what a bag holds (`currency_full`); then it moves everything or nothing. A whole entry moves with its permanent id, cards and refine; part of a stack becomes a new entry with a new id on
  the receiving side, never merged into a stack there (so the log says where each unit went). Each side gets one `inventory_changed` `traded`; `ItemsTraded` says what moved (for quests and
  logs); the trade closes `done`. A side that left, or whose save was lost, refuses the swap (`left`).
- **Saving** (§3): in the swap's tick both `PutDown` and both `DependOn` the other's link, so the two copies always land in **one transaction** or not at all: a crash before the commit finds both
  characters before the swap, after it both after (tested at every step of the save against PostgreSQL, with a save already on its way, and with a stop in the middle of a trade).
- **Logs.** One line per swap, `[trade] {"trade":…,"at":"<UTC>","a":"<character id>","b":"<character id>","a_gave":[{"from":<entry>,"to":<entry>,"item":…,"quantity":…}],"a_currency":…,
  "b_gave":[…],"b_currency":…}`: permanent ids only, never names or anything else about the people. How long logs are kept is the fork's (STORE_COMPLIANCE §2: the template keeps no log files).
- **No client authority**: the client sends intents only; what is in an offer, who is in range and whether a swap happened come from the server.

### 6.11 Guilds (T-904)
`Game.Server/Guild` (`GuildService`, `GuildOptions`, `IGuildStore`; off the tick), `Game.Server/Persistence/PostgresGuildStore` (`guilds`, `guild_ranks`, `guild_members`, migration
`20261127125839_Guilds`), `Game.Server/World/Guild/GuildFoundingPayment` (the cost, on the tick, taken by the inventory system), the pure `Game.Shared/Guild/GuildRules`; the client's `GuildBook`
and `GuildPanel`. Rules from `balance.yaml` `guild` (name lengths and separators, `found_cost`, `max_members` 30, `max_ranks` 6, `rank_name_max_length` 16, `invite_timeout_ms` 30 s,
`default_ranks`, `emblems`); server configuration `--guild-notice-length` 120, `--guild-intents-per-minute` 20, `--guild-intent-burst` 6, `--guild-pulse-ms` 1000, `--guild-refresh-ms` 5000,
`--guild-payment-wait-ms` 10000, `--guild-storage-lease-ms` 15000 (T-810; at least 6000) (or `GAME_GUILD_<NAME>`). A server without a database (development's dev login) has no guilds.
- **The database decides.** Every change is one transaction that locks the guild's row (`FOR UPDATE`), reads its ranks and members, and runs `GuildRules` on what it read: two officers on two
  server processes acting at once are run one after the other, and the second sees the first's change (tested on two connection pools). Whatever adds a member row takes the character's row
  first (`FOR KEY SHARE`), as erasing and deleting take the character and then the guild, so the two never wait on each other in a circle. Every change raises the guild's `version`.
- **Founding** (`guild_found`): the name by the character naming rules (their letters and separators, plus `guild.name_separators`, with the guild's own lengths), unique by its lower-case key;
  an emblem of `guild.emblems`; one guild per character (a unique index on `guild_members.character_id`). The guild is first **reserved** (`founded_at` null: the name is held, nobody can join);
  then the inventory system takes `guild.found_cost` on the tick (currency, carried units of an item, or nothing) and puts a note on the founder's save (§3, T-806's `StaffNote` road), so the
  save that first lacks the cost also founds the guild, in **one transaction**. A cost refused, a tick that never starts it (`--guild-payment-wait-ms`, then nothing is taken) or a stay that ends
  before the save lands drops the reservation; a reservation a crash left is dropped at the founder's next sign-in or founding.
- **Invites** (`guild_invite` by name or by tapping a player on the same map, `guild_answer`): as for a party (§6.9): per-account rate limit, a block reads as `not_online`, one pending invite per
  character, `guild.invite_timeout_ms`, held in this process's memory. The inviter needs `invite`; the accept checks again in the database that the inviter is still a member with `invite` and that
  there is room. A new member joins at the last rank.
- **Ranks.** Place 0 is the leader's; the leader names and orders the places below (`guild_ranks`, 1 to `max_ranks` - 1 of them, names cleaned like chat, permissions from "Guild permissions");
  members keep their place, and those on a place the new list no longer has go to its last. `guild_rank` (`set_rank`) moves a member of a lower rank to a rank also below the actor's;
  `guild_kick` (`kick`) takes out a member of a lower rank; nobody acts on the same or a higher rank. `guild_lead` (leader only) gives the leader rank to a member, and the old leader takes that
  member's old rank. The leader edits the list in the client's rank editor (T-810, §7.4), which sends all of it as one `guild_ranks`.
- **Leaving and the end.** `guild_leave`; a leader who leaves hands over to the **successor** (the highest rank, the earliest to join among equals); the last member leaving disbands the guild
  (its rows go and its name is free). Erasing an account (T-703) and deleting a character take the character out by the same rule, in their own transactions.
- **Notice** (`guild_notice`, `edit_notice`): cleaned by chat's text rules (format characters out, spaces folded; over `--guild-notice-length` refused `too_long`; empty clears it). It is in the
  `guild` message; the client shows it once on the flash line at sign-in and when it changed.
- **What members get.** `guild` after every change, at every welcome (sign-in, resume, takeover; read in the background) and when a member's online state changes here: the name, emblem,
  notice, ranks, and members highest rank first with their **member number**, name, rank, base level as last saved and whether they play on this process. **No map or cell**: a guild can be
  thirty people a member never met, and where someone stands is for a party (§6.9), which they choose to join for it.
- **Worlds** (T-819, ADR-004). A guild belongs to its founder's world (`guilds.world_id`), and its name is unique on that world only (`ux_guilds_world_name_key`). An invite of a character of
  another world is `invalid_target`, a join `no_invite` (both re-checked in the database); the refresh reads the versions of its own world's guilds only. Several processes of **one** world
  are not run (a second one refuses to start), so "other server processes" below means processes that share the database: today a guild's members are all on its world's process.
- **Other server processes** (v1). Guilds, ranks and every rule hold across processes (the database). What one process changes, another sees within `--guild-refresh-ms` (it reads the versions of
  the guilds its players are in and reloads a changed one). **Online** means playing on this process: members on another one show offline here. **Guild chat** reaches the members on the
  speaker's process only, as T-901's whispers do. A follow-up would relay both through the database (PostgreSQL `LISTEN`/`NOTIFY` on a `guild_events` channel: a line or a presence change is
  published once and each process delivers it to its members) or a message bus once there is one.
- **Guild chat**: the service is the `guild` channel's `IChannelMembers` (`ChatService.Register`): chat does the mute, rate limit, text rules, blocks and reports as on every channel.
- **Storage** (T-905; `Game.Server/Guild/GuildStorage`, `IGuildStorageStore`, `Persistence/PostgresGuildStorageStore`, `World/Guild/GuildStorageTransfer`, pure `Game.Shared/Guild/GuildStorageRules`;
  migration `20261127224051_GuildStorage`: `guild_storage_items`, `guild_storage_holds`, `guild_storage_log`, `guilds.storage_currency`). Per guild: item entries under their permanent ids (cards
  and refine kept) and currency, at most `guild.storage.max_entries` entries (50) and `guild.storage.max_currency`. Any member may look (`guild_storage_open`); `storage_deposit` puts in,
  `storage_items` and `storage_currency` take out, `storage_log` reads the log. **No daily withdrawal limit** in v1: taking out is a rank's permission the leader gives, and every move is in the
  log. **No storage NPC**: it opens from the guild panel, because nothing the server checks depends on where the character stands and a phone player reaches the panel anywhere.
  - **A move, in three steps** (rule 10): (1) a **hold**, one transaction that locks the guild's row (`FOR UPDATE`, as every rank change does) and then reads the member's rank: a rank change
    racing a withdrawal commits before it (and refuses it) or after it, never in between; two members withdrawing the last unit on two server processes are run one after the other and the
    second gets `item_gone`. A deposit's hold keeps a place (holds count toward `max_entries`) and its currency toward `max_currency`; a withdrawal's hold takes the entry (or part of a stack, as a
    new entry with a new id from `CharacterSaves.NextItemId`) or the currency out of the storage at once. (2) The **bag's side** on the tick (`GuildStorageRules`): a deposit checks again that
    the bag carries the entry in that quantity, not worn and tradeable (content's `tradeable`), and the currency; a withdrawal that the bag stays within `inventory.max_entries`, its weight
    limit and the most currency a bag holds; a whole entry keeps its id, part of a stack becomes a new entry, never merged. (3) The character's **save** settles the hold (§3). A refusal on the
    tick, a tick that never starts it (`--guild-payment-wait-ms`), or a stay that ends before the save undoes the hold (a withdrawal's units go back onto a stack of the same item if one is
    there); a crash leaves it to the next claim. The same entry twice: the second finds it gone on the tick; a drop or use first: the same.
  - **Log**: every landed move (who by character id, the move, item and entry id, units, currency, when: the save's time), newest first in `guild_storage`, at most `guild.storage.log_shown`,
    kept `guild.storage.log_days` (older lines are deleted when the storage is read). Names are read at that time from `characters`; an erased account's moves stay without the id (§13).
  - **Disbanding**: the last member cannot leave (`storage_not_empty`) nor its character be deleted (`guild_storage_not_empty`) while the storage holds an entry, currency or a move under way:
    nothing in it is ever deleted unasked; they take it out first. Erasing an account (T-703) cannot be refused: a guild its last member's erasure ends goes with its storage, as the rest of that
    account's things do.
  - **Live** (T-810): `guild_storage_open` also gives the member a **lease** of `--guild-storage-lease-ms` (15 s) on this process; the client opens again every 5 s while its window is open,
    which renews it and reads the database anew. A lease, not an open and a close intent: a close can be lost (a dropped connection, an app put in the background or killed) or never sent (a
    modified client), so an end by time is needed anyway, and it needs no new message. After a move lands, or a withdrawal is undone (its hold had taken from the storage), every member with a
    running lease on that guild gets the new `guild_storage`, and so does the mover, whose answer this is. One flush per tick (100 ms) sends them, so **at most one per member per tick** however
    many moves landed, and none while nothing changes; each is read from the database for that member at that moment: still in that guild, and the log only with `storage_log`. A member who closed
    the window may still get changes until its lease ends (data it may read anyway). Opening has a rate bucket of its own, with the guild intents' numbers, so renewals do not spend what the
    other guild intents may. **Other server processes** (v1, as row 466): no push; their moves show when the window is opened again, which the renewal also does, so within 5 s while it is open.
    Claim-time undos and erasures (made in the database, not by this service) show the same way.
- **Emblems** (rule 3): asset keys (`icon.emblem.*`) the theme maps to files and `guild.emblems` lists, validated at load (each must be a key of the theme; at least one, none twice); the bundle
  has them as `guild_emblems`; never uploaded. The placeholder theme has four plain ones from `tools/themegen`. Every pulse (`--guild-pulse-ms`), each player gets the emblems of the guild
  members on its map instance when that list changed for it (`guild_tags`); the client shows the emblem beside a member's name in the target frame, and on the guild panel and its invite prompt.
  (Characters have no name plates over their heads: the target frame is where a name shows in the world.)
- **No client authority**: the client hides the buttons a rank cannot use; the server checks every act in its database.

### 6.12 Calendar (T-1014)
The server's notion of real-world time, so content can say "between 22:00 and 06:00", "on the 15th" or "what resets at noon" without an hour or a date in code.
Vocabulary: VOCABULARY "Schedule terms", "Weekdays". Nothing of it is sent to a client or saved.

- **Three clocks.** The tick's simulated time (`TickContext.SimTimeMs`: tick count × 100 ms) drives the simulation. `IClock` is monotonic with no epoch (a stopwatch: tick pacing,
  item cooldowns, slow-system warnings). The **wall clock** is `IWallClock` (`Game.Shared/Time`: `UtcNowMilliseconds`, since the Unix epoch), used by the calendar only; the server's
  is `SystemWallClock` over `TimeProvider`, which accounts, chat and saves already use. `Game.Shared` reads none of them itself (hard rule 8).
- **Settings** (`balance.yaml` `calendar`): `timezone`, `daily_reset`, `week_starts`, `check_interval_ms`. The C# defaults are neutral (UTC, `00:00`, `mon`, 1000); the sample
  content sets Manila, noon and Monday.
- **Time zone.** `timezone` is an IANA id or `UTC`. `Game.Content`'s `TimeZoneResolver` asks the platform (`TimeZoneInfo`: tzdata on Linux, ICU on Windows) once at load and turns
  the zone into plain data, a `TimeZoneTable`: every change of offset from 1970 to 2200, found to the millisecond (after that the last offset stays). Only ids that load everywhere
  are taken: an id the machine does not know, a Windows-only name (`Singapore Standard Time`) and a misspelt case (`asia/manila`, which Windows alone would accept) are load errors
  (`calendar.invalid`). `Game.Shared` never touches the platform's zone data, so the calendar is the same pure arithmetic on every target. A server without IANA data (invariant
  globalization on Windows) refuses every zone but `UTC`.
- **Schedules** (`content/schedules/*.yaml`, `ScheduleDef`, `schedule.*`): a schedule is **active** while the local date and time match any of its `windows`. A window combines optional
  parts that must all match, and needs at least one: `time { from, to }` (`"HH:MM"`, `from` included, `to` not; `to` earlier than `from` runs past midnight; equal is an error),
  `weekdays`, `days_of_month`, `months`, `dates { from, to }` (`"MM-DD"`, both ends included, may run past the year's end; `02-29` is allowed).
  - **Month ends.** A listed day the month does not have means its last day: `30` is February's 28th or 29th, `31` is every month's last day. There is no `last` word: `31` says it.
  - **"The night of the 12th".** Date parts are about a local calendar day, midnight to midnight. With a `time` that runs past midnight they are about the day the range **began** on:
    `22:00` to `06:00` with `days_of_month: [12]` is on from the 12th at 22:00 to the 13th at 06:00, so it includes 02:00 on the 13th and not 02:00 on the 12th. The same holds for
    `weekdays`, `months` and `dates`.
  - **Daylight saving.** The local clock decides. A local hour the clocks skip does not happen that day (a window inside it is not on; a night across it is an hour shorter); an hour
    they show twice counts both times.
  - The sample set: `schedule.night_shift` (22:00 to 06:00), `schedule.danger_days` (the 12th to 14th and 27th to 29th), `schedule.payday` (the 15th and the 30th),
    `schedule.december`.
- **The pure calendar** (`Game.Shared/Calendar/GameCalendar`, built by `CalendarCompiler` from the settings, the table and the schedules; immutable, no query allocates). Given an
  instant it answers `LocalAt` (date, time, weekday), `IsActive(schedule)`, `NextChange(schedule)` (the next start or end to the millisecond, or `Never` when nothing changes within
  nine years: it walks the local midnights, the schedule's own time bounds and the zone's transitions, the only instants a state can change at), `GameDay`, `GameWeek`,
  `NextDailyReset`, `NextWeeklyReset`.
  - **Game day** `n` begins at the first instant the local clock reads `daily_reset` or later on local date `n` (its day number: days since 1970-01-01). So a reset time the clocks
    skip happens at the jump, one they show twice happens the first time, and the game day never goes back. With the sample settings a game day runs from noon to noon in Manila.
  - **Game week** `w` begins with the game day whose date is the `week_starts` weekday (Monday noon in the sample).
- **Load checks** (`CalendarRule`, over `CalendarRules` in `Game.Shared`, so the server's calendar refuses exactly what `validate` reports): `schedule.invalid` with file and path for
  an empty `windows`, a window with no part, a time or a day of the year that does not exist, an empty time range, a weekday, day or month out of range or listed twice;
  `calendar.invalid` in `balance.yaml` for the settings; `ref.missing` for a `schedule_id` that names no schedule. A misspelt key is the loader's `yaml.unknown_key`.
- **On the server.** `CalendarService` (`Game.Server/Calendar`, one per world process, started before the first tick) only samples the wall clock into `WorldTime`
  (`Game.Server/World/Calendar`), every `check_interval_ms`. `WorldTime` never goes back: a clock set backwards holds the calendar still until real time has caught up, so no
  schedule un-starts and no game day is lived twice. Each instance's `CalendarSystem` does the rest on the tick (§3 "The calendar in the tick"), on the instance's own content, so a
  hot reload swaps an instance's schedules together with everything else it runs.
  - **The view** (`TickContext.Calendar`, `ICalendarView`): `IsActive(scheduleId)`, `GameDay`, `GameWeek`, `UtcNowMs`, and the `GameCalendar` for questions about other instants.
    It is read-only, the same for every system of a tick, and **the truth**. No system calls the service or another system (hard rule 7). `Known` is false until the instance has
    seen an instant (a pipeline without the calendar system, or a server whose service never ran): then nothing is active and the day and week are 0.
  - **The events are edges**: `DailyReset(gameDay)`, `WeeklyReset(gameWeek)`, `ScheduleEnded(scheduleId)`, `ScheduleStarted(scheduleId)`, in that order, schedules by id. The first
    look raises nothing, so a server that boots at night raises no `ScheduleStarted` for the night: whoever needs the state at start, or joins late, reads the view; whoever applies
    something on an edge must be able to find it already applied. Days that passed unseen (a suspended process) raise one `DailyReset`, carrying the newest day; consumers compare
    the day they stored with the view's. An edge is noticed at most `check_interval_ms` plus one tick late.
- **Development.** `Game.Server --calendar-now <instant>` (`2026-12-15T13:59:00Z`) makes the calendar's clock read that instant at start and run on from there; it moves only the
  calendar (accounts, chat and saves keep the real time) and is refused outside `--environment Development` (the server does not start). Tests use a fake `IWallClock` and call
  `CalendarService.Sample()` by hand. There is no admin command for the clock.
- **Measured** (debug build, this machine): sampling Europe/Berlin's 230 years for its table (460 transitions) took about 10 ms, once per process and zone; a calendar query allocates nothing (test), and a
  tick without a new instant allocates nothing (test).

### 6.13 Live events (T-1015)
What is on while a schedule (§6.12) is active: bonuses for everyone playing, an announcement at the start and at the end, and a list the client shows. Vocabulary: VOCABULARY
"Bonus kinds", "Live event terms". Nothing of it is saved, and no number of it reaches a client.

- **Definitions** (`content/events/*.yaml`, `LiveEventDef`, `event.*`): `schedule_id`, `name`, `description`, `bonuses` (`kind`, `percent`), `start_announcement`,
  `end_announcement`. The sample set: `event.night_differential` (+20% `exp`, `job_exp` and `currency` during `schedule.night_shift`) and `event.side_hustle_surge` (+50%
  `affinity` during `schedule.danger_days`).
- **Only available during an event** is not a field of the definition. A quest, a shop or a line that exists only then is a dialogue choice with a `schedule_active` condition on
  the event's schedule (§6.4.1): the server checks it when the choice is picked, and an open node is sent again when the schedule starts or ends. Nothing new was needed for it.
  The sample: Kuya Ben (`dialogue.merchant_intro`) offers three repeatable raket bounties (`quest.raket_*`, no `giver_npc_id`, so no offer marker on other days) and opens
  `shop.street_food` (the 1-peso `item.tipid_meal`) on the danger days; a bounty pays `item.sweldo_iou`, which Ma'am Cora (`dialogue.payables_lead_intro`) changes for
  `item.sweldo_envelope` on `schedule.payday` (`take_item` and `give_item`, one transaction), and any shop buys the envelope. A bounty taken before the days end is turned in on
  any day; a shop already open when its schedule ends stays open until the player leaves it (as every service does).
- **Bonus kinds and where each is applied.** One read of `TickContext.Bonuses` at each place the server already computes the number; no system calls another (hard rule 7).

  | kind | applied in | to |
  |------|------------|----|
  | `exp`, `job_exp` | `CombatSystem.Grant` | each player's share of a kill's base and job EXP, after the damage and party split |
  | `exp`, `job_exp` | `QuestSystem.Advance` | a completed quest's EXP reward, as it is written into what is owed (`OwedQuestRewards`), so paying later changes nothing |
  | `currency` | `QuestSystem.Evaluate` | a quest's currency reward, as the turn-in is asked (the bag pays a turn-in once, by its number) |
  | `drop_rate` | `DropRoller.Roll` (from `CombatSystem.DropLoot`) | every drop table entry's chance for that roll, never above 1; the number of random draws does not change |
  | `affinity` | `DuoSystem` (read), `DuoRules.Earn` (applied) | each earning of a duo bond, a shared kill or the check-in: the points counted under the daily cap, plus the percent of them (T-1019, §6.16) |

  Monsters drop no currency, so there is none to raise on a kill. Shop prices are left alone on purpose: a bonus on selling would let a round trip through a shop make
  currency (the arbitrage guard of T-1009 knows nothing of events). Dialogue exchanges give items, not currency.
- **The arithmetic** (`Game.Shared/LiveEvents/LiveEventRules`, pure): an amount with `p` percent is `amount + floor(amount * p / 100)`, stopping at the largest number instead of
  wrapping; a chance is `min(1, chance * (100 + p) / 100)`. At 0 both return their input unchanged (a chance bit for bit), so with no event on every number, every roll and
  every golden value is what it was.
- **Stacking and the cap.** The bonuses of every event that is on add up per kind, and each sum is cut at `balance.yaml` `events.max_bonus_percent` (0 to 1000; the C# default
  0 means no bonus counts; the sample sets 100, so nothing is ever more than doubled).
- **On the server.** `LiveEventContent` (the events in id order and the cap; built with the rest of `ServerContent`, so events and the cap hot-reload live, §5.5).
  `LiveEventSystem` (`Game.Server/World/LiveEvents`) is fed by the calendar over the bus and keeps the instance's `InstanceBonuses` (§3 "Live events in the tick").
  - **Edges.** `LiveEventEnded(eventId, announcement)` then `LiveEventStarted(eventId, announcement)`, each in event id order, one tick after the schedule's own edge. The first
    look at a known calendar raises nothing (a server that boots at night raises no start): `TickContext.Bonuses` is the truth, the events are its edges. Without the calendar
    service (most tests) the calendar is never known and nothing is ever on.
  - **The announcement.** `LiveEventAnnouncer` (`Game.Server/Calendar`, one per world process) listens to every instance and says each change of an event once, through the
    gateway's existing `Announce` (an `announcement` of kind `event`, T-806's message): whichever instance raises the edge first speaks, the others find it said. An event that
    was already on at boot is still announced when it ends. An event without a text for an edge says nothing.
- **What a client is told** (the only `Net/**` change): one message, `events`, `{"type":"events","now":...,"events":[{"id","name","text","ends_at"}]}`: the events that are on, in id
  order, each with its display name, its description and when its schedule next changes (Unix milliseconds, UTC; left out when unknown), and the calendar's own time `now` as
  the list was made (left out while the calendar is unknown). It is sent with every fresh view (join,
  resume, warp: beside `exp`, `quest_log` and the rest) and to every player of an instance when that instance's list changes. It carries no percent, kind or schedule: the client
  shows it and computes nothing (hard rules 1 and 11).
- **The client** (`client/Core/Events/EventBook`, `Hud`): an **event mark** per event that is on, at the head of the status row under the bars (up to three): the first letter of
  the name on a gold tile and, under it, the time left in its largest unit (`7h`, `45m`, `2d`): `ends_at` less the message's `now`, counted down from the message's arrival and
  redrawn once a minute, so a device with a wrong date (or a server started with `--calendar-now`) still shows the right time. On a short screen at a
  large UI scale (the compact centre's case, §7.4: 360 dp tall at 1.5x) the left column has no row to spare, so there the marks are the tiles alone, on the HP line beside its
  text (the read-outs stop growing at scale 1, which leaves the column's right end free). The events that were already on at login are also written to the chat log ("Event on
  now: Night Differential. ..."); a start or an end during play arrives as the announcement, on the announcement line and in the log. The marks take no touches.
- **Development.** `Game.Server --calendar-now 2026-12-08T15:00:00Z` starts the calendar at 23:00 in Manila, in the night shift (§6.12); `run-e2e.ps1 -ServerArgs` passes it to a
  scripted run's server (`-Run tour -TourStops "plaza@14,13" -ServerArgs "--calendar-now","2026-12-08T15:00:00Z"` prints the events that are on and the HUD's marks). A
  scripted run without it starts its server at a pinned instant, `2026-11-10T02:00:00Z` (a Tuesday, 10:00 in Manila: no schedule of `content/schedules` is active then:
  not the night shift, a danger day, a payday or December), so a run does not depend on the day or the hour it is started (T-1018; `$QuietCalendarNow` in `run-e2e.ps1`.
  Until then it used the real clock, and `-Run ui` failed whenever an event was on: the cramped HUD's autopilot indicator steps aside for the chat lines an event
  writes at login, which that check does not expect). A new schedule must be checked against that instant.
- **Measured** (§9; this machine, debug builds). Server: a tick without an edge allocates nothing (test); the system does its work only on the tick after a schedule's edge.
  Network: one `events` message per fresh view and per change of the list (about 30 bytes with nothing on, about 200 with the night differential). Client, `run-e2e.ps1 -Run ui`
  (headless, 48 screens x scales, three marks sampled on every one): no layout problem, the marks on the HP line at the four 360 dp x 1.5 combinations and in the status row
  elsewhere; 987 UI nodes with the marks (3 nodes a mark, made when first shown); the frame path allocated 288 and 672 bytes in about 100 frames with no message in two runs (3 to 6 bytes a frame, HUD included; the
  marks' own refresh is two comparisons and no allocation while the list is unchanged); a redraw only when the list changes or a minute passes. Draw calls, windowed 1280x720 on the plaza (`-Run tour`): 51 with no event, 55 with one mark and its log line, 58 with two (budget: 100).

### 6.14 Daily tracks (T-1016)
A checklist on top of quests, not a second quest system: daily quests worth points, milestones that pay once a day, and vouchers for a missed day. The sample is the
DTR (`track.dtr`): five daily tasks that add up to 100 "KPI Points" (T-1019 added the fifth, the Duo Check-In), chests at 25, 50, 75 and 100, two "PTO Vouchers" a week. Vocabulary: VOCABULARY "Quest resets", "Track terms",
"Track reasons". Every name a player sees (the track, its points, a chest, a voucher) is content; no hour, date or id of it is in code.

- **Daily quests** (`QuestDef.reset: daily`). A quest with it comes back at the calendar's daily reset (§6.12: `balance.yaml` `calendar.daily_reset` in
  `calendar.timezone`; noon in Manila in the sample). The character keeps the game day its daily quests are of (`ProgressionState.DailyQuestDay`); the quest system
  compares it with the calendar view's `GameDay` for every player on its instance at the `DailyReset` edge, and for every player that arrives (a login, a warp).
  When they differ: every daily quest loses its completed mark (it is `available` again, so its giver shows an offer and its dialogue choice returns), **a copy in
  progress is dropped** with its counters, as if abandoned (nothing comes back; it is taken again from its giver, from nothing), the day is set, the owner's quest log
  is sent again and `DailyQuestsReset(player, fromDay, gameDay, dropped)` is raised, once per character and day.
  - **To the millisecond, and never mid-payment.** The edge is the calendar's (at most `calendar.check_interval_ms` plus a tick late). A daily quest whose turn-in is
    being paid at that moment (asked of the bag within the last four ticks, or paid and not yet advanced) holds the character's reset back until it has gone through, so
    that completion counts for the day it was asked in.
  - **Away over the boundary.** The comparison on arrival does the same for a character that was offline, however many days: one reset to today.
  - **Without a calendar** (a pipeline with no calendar service: most tests) the day is never known, nothing resets, and a daily quest behaves like any other.
  - **Load checks** (`QuestRule`): `reset` is a known term and not together with `repeatable`; no quest's `prerequisites.quest_ids` and no job's
    `requirements.quest_ids` may name a quest that resets (its completed mark does not last).
- **The `refine` objective** (`RefineObjective`, `count`): counts `ItemRefined`, so every refine **try** the inventory accepted, whatever its result (the material is
  used up either way, and a daily task must not hang on luck or break an item to finish); a refused try (no service open, no material) counts nothing. The quest
  autopilot does not play it: it pauses (`no_source`).
- **Definitions** (`content/tracks/*.yaml`, `TrackDef`, `track.*`): `name`, `description`, `points_name`, `entries` (`quest_id`, `points`), `milestones` (`points`,
  `name`, `rewards` of the quest reward types except `status`), `catch_up` (`voucher_name`, `vouchers_per_week`, `max_vouchers`). **Load checks** (`TrackRule` over
  `TrackRules.Problems`, `track.invalid` with file and path): names; at least one entry, each worth at least 1 and listed once, each a quest with `reset: daily`;
  every milestone within the entries' sum, no two at the same points, with at least one reward in range; the catch-up numbers. An unknown quest or reward id is
  `ref.missing`; a misspelt key is the loader's `yaml.unknown_key`.
  - **Adding an entry later** is content only: a quest with `reset: daily` and a line under
    `entries`, with the points re-divided so the milestones stay within the sum (the load check says when they do not). T-1019 did it for the "Duo Check-In"
    (`quest.dtr_duo_check_in`, the new objective `duo_check_in`) and T-1020 for the brief's "1 Dungeon Run" (`quest.dtr_dungeon_run`, the new objective
    `clear_dungeon`, §5.3.1): the three tasks anybody can do alone keep 25 each, so punching in still opens the first chest and a player without a duo and without
    a dungeon run still reaches 75; the upgrade is 10, the check-in 5 and the dungeon run 10, so the chest at 100 is for a day with a duo and a party.
- **State** per character and track (`ProgressionState.Tracks`, `TrackProgress`): the game day it is for, that day's points, the entries done and the milestones
  claimed, the vouchers held and the game week of their last grant, the **missed day** (its day, points and claimed milestones), and a claim being paid. Saved with the
  character (§3). The rules are pure, `Game.Shared/Tracks/TrackRules`.
- **`TrackSystem`** (`Game.Server/World/Tracks`, right after the quest system) is driven by the bus only (hard rule 7): `QuestCompleted` credits the entry (once a
  day; the day's points never pass the entries' sum), `DailyQuestsReset` rolls the track to the quests' day, `QuestItemsResolved` settles a claim. **The day is the
  quest system's**: a track follows `DailyQuestDay`, so a daily quest's completed mark and its points are always of the same game day; the game week of that day
  (`GameCalendar.WeekOf`) grants the vouchers, which is the `WeeklyReset` edge for a character online and the next arrival for one that was away.
- **Reset rule (exact).** When the day changes, the day's points, done marks and claimed marks start at nothing. What was reached and not claimed is gone, except
  through a voucher.
- **Claim rule (exact).** `track_claim` with `points` claims that milestone for today when today's points reach it and it is not claimed today. Refusals, in order:
  `unknown_track`, `busy`, `unknown_milestone`, `already_claimed`, `not_enough_points`; then the bag's `inventory_full` or `too_heavy`. The server decides; the client
  only asks. A milestone's rewards are what the content says: live event bonuses (§6.13) do not touch them.
  - **Once, and atomic with the reward (hard rule 10).** A claim with items or currency takes a turn-in number of the character (`TurnInSequence`, the quests' own) and
    is **pending** on the track; the inventory applies items and currency as one all-or-nothing exchange under that number (`QuestItemsRequested`, the quests'
    request) and keeps the number in the step that pays (`InventoryState.SettledTurnIns`, kept while anything still holds it: `ProgressionState.HoldsTurnIn`). The
    milestone is marked when the answer is heard, two ticks after the ask. A copy saved at **any** tick comes out right: pending and paid means claimed (marked on the
    next arrival), pending and not paid means never asked (forgotten on arrival; the player may ask again), marked means paid. While a claim is pending a second one
    is refused `busy` and the track's day does not roll, so a claim asked a moment before the reset lands on the day it was asked in. A full bag refuses the whole
    claim: no item, no currency, no mark. EXP and the other non-bag rewards are owed in the progression (`OwedRewards`, under the track's id) from the step that marks
    the claim, and combat pays them as it pays a quest's (`QuestRewardsRequested`).
- **Voucher rule (exact).**
  - **Grant.** When a game week the track has not seen begins (Monday noon in the sample), `vouchers_per_week` are added, never above `max_vouchers`: once, however
    many weeks passed. A character's first day on a track counts as a new week. The sample grants 2 and holds at most 2.
  - **The missed day** is the most recent past game day that ended with a milestone unclaimed. At a day change: after two or more days away it is yesterday, with no
    points; else it is the day that just ended, with its points and its claimed milestones, unless every milestone of it was claimed, in which case an older missed
    day stays. Only this one day is remembered: a newer missed day replaces an older one. A character's first day has no past. Today is never the missed day.
  - **Use.** `track_claim` with `voucher: true`, refused `busy`, `no_voucher` (none held) or `no_missed_day`. One voucher fills the missed day to the track's maximum
    and pays every milestone that day had **not** claimed, each once, in one bag transaction with the voucher being spent (the same pending claim as above); then the
    day is no longer missed, so a second voucher has nothing to pay ("once per missed day"), and the day's own maximum is never passed (what it had claimed is not
    paid again). Today's points and claims are not touched: a voucher cannot be used for today.
- **What a client is told** (`Net/**`: one message, one intent). `track`, owner only: `{"type":"track","now":...,"tracks":[{"id","name","points_name","points","max",
  "resets_at","entries":[{"quest","points","done"}],"milestones":[{"points","name","claimed"}],"voucher_name","vouchers","missed"}]}`: display data (names from the
  definition, today's numbers, the missed day's points when a voucher has something to make up for, and when today ends with the calendar's own `now`). Sent with every
  fresh view (join, resume, warp: `InstanceTracks`, set by the track system) when the content has a track, and on `TrackChanged`. `track_claim`
  (`{"type":"track_claim","track":"track.dtr","points":50}` or `"voucher":true`; one of the two) becomes the `ClaimTrack` intent; a refusal comes back as `rejected`
  with a "Track reasons" term. Quest names are the display bundle's; a milestone's rewards are not sent (as a quest's are not).
- **The client** (`client/Core/Tracks/TrackBook`, `QuestPanel`): the **checklist** is the quest log's second page. A button in the log's header, named after the track
  by the server, turns to it and back; it shows only when the server has sent a track. The page: the track's name, when it starts over ("Starts over in 7h", from the
  server's two times, as an event mark's), the points as words and as a bar, each task with a text mark (`[x]`), a row per milestone with one button that says its
  state in a word (Claim, Claimed, Locked: never colour alone; at least the touch target high), and the voucher row (how many, the missed day, and a button that asks
  once more before it spends one). It computes nothing that matters: a button only sends `track_claim`, and the page redraws when the server's `track` arrives.
- **The sample.** Manong Dado stands at the Bundy clock on the office floor (`npc.timekeeper`, cell 21,29, the cell T-1032 kept). His "Time in for today" choice is
  shown while `quest.dtr_time_in` is `available` and starts the day's daily quests in one choice (five since T-1019); the time-in is a `reach` of his own cell with a radius past the
  talk range, so it completes on the spot (25 points). The coffee run is two talks (Kuya Ben on the plaza, Ate Joy at the front desk), the inbox 30 Coffee Spills, the
  upgrade one refine try at the IT asset desk. A task that was abandoned is taken again the same day from its own choice.
- **Hot reload.** Tracks reload live (§5.5): the system takes the new rules; a character's standing is kept by track id.
- **Measured** (§9; this machine, debug builds). Server: a tick without a claim, an arrival, a completed quest or an edge costs the quest system and the track system a few
  comparisons of empty collections each and allocates nothing (the suite's per-tick allocation tests run the whole pipeline). Network: one `track` message per fresh
  view and per change, about 600 bytes for the DTR. Client, `run-e2e.ps1 -Run ui` (headless, the 48 screens x scales, the checklist filled with its longest names, six entries, four milestones
  and the voucher row): no layout problem on any; the page is rebuilt only when a `track` message arrives or a button is pressed, and while the log is closed its
  refresh is one comparison (the run's quiet frames allocated 968 bytes in 104 frames, HUD included, as before the task). `-Run office -OfficeNpcs npc.timekeeper
  -OfficeChoice "Time in"`, windowed 1280x720 on the office floor: 50 draw calls with the HUD, 71 with the checklist open (budget: 100), 490 UI nodes with it open;
  the Bundy clock is three more boxes in the floor's one merged mesh (780 map triangles, no new draw call).

### 6.15 Guard primitives (T-1017)

The owner's brief asks for four security guards: a turnstile check with a lanyard, a five-second logbook and a visitor vest; a bag inspection that gives a buff; a
patrol that deals with monsters led into a safe plaza; a watchman who is there at night with a cheap shop. None of them is a class (hard rule 2). The bag inspection
needed nothing new (a dialogue choice with `run_effects` and `apply_status`). The others are five small primitives, each generic, each data:

- **`has_equipped`**, a dialogue condition (§6.4.1): `item_id`, `slot` or both; true when the character wears that item (in any equipment slot), anything in that
  slot, or that item in that slot. `IDialoguePlayer.HasEquipped` reads the bag's worn entries; an open node is sent again when an equip or unequip changed its choices.
- **A node's wait.** `DialogueNodeDef.min_ms` (0 to 60,000): the server takes no continue and no choice of the node before it has been shown that long on the
  instance's clock, and refuses a sooner one `too_soon`. The owner's `dialogue` message carries what is left as `wait_ms` (left out when 0); a node sent again
  because its choices changed keeps the wait that is running. The client keeps the node's buttons off and shows the seconds left, with a 200 ms margin for the tick
  the server counts in; a modified client gains nothing by pressing early. The quest autopilot does not wait (it never opens a node it did not ask for); keep
  `min_ms` off nodes a quest's turn-in passes.
- **Checkpoint zones.** A map zone of kind `checkpoint` (§5.3) carries `dialogue_id` and `npc_id`. `DialogueSystem` hears `CellReached` and, on its next tick, opens
  the dialogue for a living player whose step went from outside the zone to inside it: once per entry, never while standing or walking inside, and not for an arrival
  by warp or teleport. The dialogue is held with the nearest NPC of `npc_id` on the map (none there: nothing opens), so the wire needs nothing new. It is **not** a
  talk: no `NpcTalked` (no quest objective counts it), and it never replaces what the player is doing: it opens nothing for a player in a dialogue, holding a
  service, walking to an NPC to talk, or with the autopilot on. **Nobody is stopped**: the player keeps walking, and the dialogue ends like any other, except that it
  lasts while the player is in the zone or within `dialogue.talk_range` of the NPC. A checkpoint is a courtesy the content writes consequences for (a status, an
  item), not a wall; a wall is cells. Both ids are checked at load (`ref.missing`, `grid.zone_invalid`: missing, on another kind of zone, or an NPC that is not
  placed on the map) and again at the map's first tick, like an unknown NPC placement.
- **NPCs that keep a schedule.** `NpcDef.schedule_id` (a `schedule.*`, §6.12). `DialogueSystem`, which owns the NPC entities, keeps such a placement there exactly
  while the calendar view says the schedule is active: it looks when the map's NPCs are placed (boot, a hot reload), on the tick after `ScheduleStarted` or
  `ScheduleEnded`, and when the calendar becomes known; the view is the truth, the events only say when to look, so a server started at night has its night NPC with
  no edge raised. While the calendar is unknown the NPC is not there. A dialogue or service open with it ends `npc_gone`, so a shop it opened closes with it and
  `shop_buy` is refused as for any shop that is not open. The client bundle lists no placement of a scheduled NPC (the minimap marks placements); the entity
  reaches the client through the AOI like any other.
- **A status that shows an outfit.** `StatusDef.shown_outfit` (an `outfit.*`). `WardrobeRules.Shown(state, gender, statusIds)` is the wardrobe's shown rule with the
  active statuses' outfits laid over it: each takes the slots it has a piece for on that gender, in place of the character's choice, needs not be owned and shows
  while outfits are hidden (it is not the character's choice); of two the later applied wins. `OutfitSystem` works the look out again on `StatusApplied`,
  `StatusExpired` and `StatusRemoved` and sets `Entity.Outfit`, the same view field (§7.5.2), so observers and the owner see it with no new message. The wardrobe is
  never written: nothing is saved, and the look ends with the status. **Statuses end when their bearer changes map** (§6.3), so a status outfit, like any status,
  lasts on the map it was given on.
- **`safe_zone_monsters`**, a map rule (`MapDef`; "Safe zone monster rules"). `ignore` is the default and what every map did before. With `slay`, combat checks
  every living monster that is not on the players' side once a tick (one array lookup each) and kills the ones standing in a safe zone, whatever brought them there:
  `Entity.Dead`, every status ended, `EntityDied` with **no killer**, and `MonsterSlain`. No `MonsterKilled` is raised and no reward is worked out, so no EXP, no
  drops and no quest credit, whoever damaged it before; nothing saves it (it is not damage: no shield, `immune` or `on_lethal` is asked). The spawner replaces it as
  any dead monster. This closes leading monsters into a safe zone to park them or to shed them onto bystanders. `safe_zone_guard_npc_id` is looks: the AOI turns
  `MonsterSlain` into one `hit` from the nearest NPC of that id, for the HP the monster had, to whoever sees either, which the client already draws as a swing, a
  number and the death. No `DamageDealt` is published, so no trigger, threat or EXP share sees a hit. With `slay` a map must have a safe zone and no spawn area may
  overlap one (`map.rule_invalid`). The rule does not ask why the monster is there: one that strolls in while wandering (`ai.wander_radius` cells from its spawn
  cell) is slain like one that was led in, so a spawn area closer than that to a safe zone loses a monster now and then, in front of whoever is near (a dormant
  monster does not wander).

**The four guards as content** (ADR-005 has the names): `npc.gatekeeper` on `map.office_floor` behind a `checkpoint` lane in front of the lift
(`dialogue.gatekeeper_check`: a worn `item.company_id` is waved through, the logbook node waits 5,000 ms and its choice applies `status.visitor_pass` for 600,000 ms,
which shows `outfit.visitor_vest`); `npc.bag_inspector` at the entrance of `map.thistle_hollow` (`status.cleared_inspection`: `def` +5% for 900,000 ms);
`npc.patrol_guard` in the safe zone of `map.starter_meadow`, which says `safe_zone_monsters: slay` and names him its guard; `npc.night_watchman` on the same map with
`schedule_id: schedule.night_shift` and `shop.night_thermos`.

**Restricted area.** `Net/**` gained one field: `wait_ms` on the owner's `dialogue` message (`ProtocolJson` writes it when above 0 and reads it; `Gateway` passes
`DialogueShown.WaitMs`). Nothing in `Persistence/**`, `Admin/**` or `formulas.yaml`.

**Client and budget** (§9). The only new drawing is one label in the dialogue panel (hidden unless a node waits; its text changes once a second) and the placeholder
vest, one more piece in a character's one merged mesh. A slain monster costs nothing new: one hit record on the existing path. Measured on the desktop build, windowed 1280x720, as §9's
other numbers of this branch (not on a phone): `run-e2e -Run office -OfficeNpcs npc.gatekeeper -OfficeChoice "sign the logbook;Done"` on the office floor: 51 draw
calls at the arrival and 50 at the guard (50 before the task; budget 100), 67 with the dialogue panel open in the lane (`-Run tour -TourStops "lift@2,10;warp;lane@24,30"`),
71 with the checklist open while wearing the vest (71 before); 495 UI nodes with the checklist open (490 before: the wait label and the dialogue's pooled choice buttons,
of which this dialogue shows one more); 782 map triangles (780: the lane's paint), still one merged mesh. The waiting node passed the HUD's layout check and the
buttons came on 5.0 to 5.2 s after the node arrived for a 5,000 ms wait. `-Run ui` (48 combinations per screen): 0 problems. On the server the slay check is one
array lookup per monster and tick on a map that says `slay` and nothing elsewhere; the combat, monster and autopilot budget tests are unchanged and pass. The theme
pack grew by 25 KB (the vest's model 17 KB, seven icons).

### 6.16 Duo bond (T-1019)
Two characters who chose each other: a profile card to be found by, a bond, affinity that levels the bond, and three things a level unlocks. "Looking for Duo" only:
there is no romance mode and no romantic wording (ADR-005). Vocabulary: VOCABULARY "Duo card option namespaces", "Duo reasons", "Duo notices", "Duo unlocks", "Duo terms".

`Game.Server/Duo` (`DuoService`, `DuoOptions`, `IDuoStore`, `MemoryDuoStore`; off the tick), `Game.Server/Persistence/PostgresDuoStore` (`duo_profiles`, `duo_bonds`,
migration `20261207185954_Duo`), `Game.Server/World/Duo` (`DuoRoster`, `DuoSystem`, `DuoContent`, the intents and events; on the tick), the pure
`Game.Shared/Duo/DuoRules`; the client's `DuoBook`, `DuoPanel`. Every number and every option is `balance.yaml` `duo`; how often an account may send duo messages is
server configuration (`DuoOptions`, `--duo-<name>` or `GAME_DUO_<NAME>`: `intents-per-minute` 20, `intent-burst` 6, `looks-per-minute` 20, `look-burst` 5, `pulse-ms` 500).

- **Not a service of its own.** The brief asked for a REST service; a duo is game state between two characters, like a party or a guild, so it is a service inside the
  game server, on the same WebSocket, the same sessions and the same database (ADR-005 "Declined"). It needs no second login and no trusted road into the world.
- **Where it lives.** Cards and bonds are stored (`IDuoStore`): PostgreSQL on a server with a database; this process's memory on one without (development's dev
  login, whose characters are keyed by name there, so two dev logins can bond; a dev login on a server *with* a database has no duo: `unavailable`). The service keeps a
  copy for the characters that play here and the tick reads the shared `DuoRoster` (who is bonded with whom, at which level), as it reads the party roster. One world
  is one process (§3), so "plays here" is "plays on this world".
- **The profile card** (`duo_card`): one playstyle, one shift, one voice chat answer, up to `duo.max_tags` department tags, and the Looking for Duo flag. Each value is
  an option id of the content's lists (`duo.playstyles`, `shifts`, `voices`, `tags`), or left out; anything else is refused `invalid_card` (`DuoRules.CheckCard`).
  **No free text**: nothing to moderate, nothing to report, and no way to pass a phone number or a handle. An option the content later drops is left out when a stored
  card is read (`DuoRules.Clean`).
- **The discover list** (`duo_discover`, a page number): the characters that play on this world now, have the flag on, have no bond, and are neither blocked by the
  asker's account nor block it (T-901's blocks, either way); by name, `duo.discover_page_size` a page, with `more` when a page follows. Its own rate bucket
  (`looks-per-minute`). A card on the list shows the option ids and the name, nothing else: no level, no map.
- **Asking** (`duo_ask` by name or by a list entry's id, `duo_answer`): as a party invite (§6.9): the per-account rate limit, a block either way reads as `not_online`,
  one waiting ask per asked character and one per asker, `duo.ask_timeout_ms`, held in memory. What is about the asker alone is refused first (`already_bonded`, its
  own `cooldown` with the time left). The accept is decided by the store in one transaction that holds both characters' rows: **one bond per character**
  (`already_bonded`), the wait after a break (`cooldown`), both of this world and not deleted (`unavailable`); a block made since the ask refuses it (`no_ask`).
- **Affinity** (`DuoRules`, pure). A bond earns **points**: `duo.affinity.per_kill` for a monster either of the two has kill credit for while both are alive and within
  `duo.range` of the death cell (once per kill), and `duo.affinity.check_in` for the game day's first check-in. At most `duo.affinity.daily_cap` points count in a
  game day; the day is the calendar's (§6.12), so the count starts again at the daily reset (a bond away over several days starts anew once; without a calendar the
  day is always 0 and never changes). Each earning becomes affinity as `points + floor(points * percent / 100)` with the live events' `affinity` bonus of the tick it
  was earned on (§6.13: the sample's Side-Hustle Surge, +50%). **The cap counts the points, the bonus is on top**, so an event is worth having even on a full day.
  Affinity stops at the last level's start. Nothing takes affinity away but breaking the bond.
  - **On the tick and off it.** The instance's `DuoSystem` puts each earning in the roster (bond, game day, points, bonus percent); every `pulse-ms` the service has the
    store count what came (`PostgresDuoStore.EarnAsync`: the bond's row `FOR UPDATE`, `DuoRules` on what it read, one transaction), then tells both. A database that
    does not answer leaves the earnings queued for the next pulse; a crash loses at most a pulse of them.
  - **Levels** (`duo.levels`): level 1 at 0; the level is the highest whose `affinity` the bond reached. The sample: Seatmates 0, Lunch Buddies 200, Carpool Crew 600,
    Work Besties 1400, with 2 a kill, 40 a check-in and 120 a day: two, five and twelve days at the cap.
- **The check-in** (`duo_check_in`): the service checks the bond and that the partner plays, the tick that both are alive and within `duo.range` on one map instance;
  then `DuoCheckedIn` is raised (the quests' `duo_check_in` objective counts it for both: the DTR's "Duo Check-In", §6.14) and the day's first one earns its points.
- **What a level unlocks** (`duo.exp_status`, `duo.teleport`, `duo.revive`: each with its `level`; left out, the content has none of it):
  - **The shared-EXP status**: while the two are near each other, each holds `status_id` with the other as its applier. It is held through the aura's own road
    (`AuraCovered` / `AuraUncovered`, §6.3: combat holds it, no timer, `aura_ended` when it goes), looked at every `--party-status-interval-ms`; it ends when they
    part, when either dies, on a warp and when the bond is broken. The sample's "Tandem" is `modify_stat exp_gain +5`: a new bonus stat (§6.1) read where a kill's
    EXP share is granted, after the live events' bonus. A load check wants a status that can be held without a timer (`EffectSupport.CheckHeld`).
  - **The teleport** ("Sabay Uwi"; `duo_teleport`): to the partner's cell, on this map or another. Refused, in this order: `not_bonded`, `locked`, `on_cooldown`
    (`retry_after`), `dead`, `in_combat` (within `regen.out_of_combat_delay_ms` of dealing or taking damage), `partner_away`, `unreached_map`, `already_there`. A
    partner who is dead is not a refusal: that is how the revive gets there. **Reached maps**: a character's progression keeps the maps it has stood on
    (`ProgressionState.ReachedMaps`, saved with it, §3), and the teleport goes to another map only when it is one of them: a bond does not carry a new character past
    content it has not walked to. **Private instances** (T-1020, §5.3.1): the teleport never crosses into one. A partner inside a private instance the caster is
    not in is refused (`instance`), from outside and from another instance of the same map alike: the way in is the door, where the party, the cap and the lockout
    are checked. Inside one instance the two teleport as on any map, and a caster inside may teleport out to a partner on a shared map.
  - **The revive** (`duo_revive`): the effects of `skill_id` run at level 1 with the caster as caster and its dead partner as target; the sample's skill is one
    `revive` effect (VOCABULARY "Effect types": alive again where it lies with `hp_percent` of max HP). Refused: `not_bonded`, `locked`, `on_cooldown`, `dead` (the
    caster), `partner_away`, `too_far` (another map), `not_dead`, `too_far` (beyond the skill's `target.range`). It is the partner's only: the intent names no target,
    and an ordinary cast cannot aim at the dead. The duo system asks combat over the bus (`DuoSkillRequested`); combat runs the list and raises `SkillUsed`, so others
    see the skill's animation and effect. The skill's SP cost, cast time and own cooldown are not read: the bond's `cooldown_ms` paces it.
  - **Cooldowns** are per character and kind, on the server's monotonic clock, in this process's memory: a new login does not clear them, a restart does (as it ends
    every party). The owner is told the time left in its `duo` message and counts it down itself.
- **Break Bond** (`duo_break`): at once, by either side, nothing asked of the other. The bond's row goes, both characters are stamped, and both wait
  `duo.rebond_cooldown_ms` before a new bond with anyone (an hour in the sample: a bond is not swapped for each teleport). There is no other penalty.
- **Nothing is shared.** No storage, no items, no currency, no gear unlock: a bond is two ids, four numbers and a time. So there is nothing to split when it ends and
  nothing to steal through it. A deleted character and an erased account take their card and their bond with them (`PostgresDuoStore.ForgetAsync`, in the same
  transaction; STORE_COMPLIANCE §6); the one who stays keeps its card and does not wait. The service learns it the next time it counts or breaks that bond.
- **Persistence** (rule 10). `duo_profiles`: `character_id` (primary key), `playstyle`, `shift`, `voice`, `tags` (`text[]`), `looking`, `unbonded_at`, `updated_at`.
  `duo_bonds`: `id`, `world_id`, `character_a`, `character_b` (each unique), `affinity`, `day`, `day_points`, `check_in_day`, `created_at`. Whatever makes or breaks a
  bond locks the two character rows first (`FOR NO KEY UPDATE`, in id order), so "one bond per character" is checked on rows nobody else can bond meanwhile, on any
  process; erasing and deleting hold their characters (`FOR UPDATE`) before they come here, so the two never wait on each other in a circle.
- **What a client is told** (`Net/**`). Client to server: `duo_card`, `duo_discover`, `duo_ask`, `duo_answer`, `duo_break`, `duo_check_in`, `duo_teleport`,
  `duo_revive`. Server to client: `duo_profile` (the option lists with their names, and the own card: at every welcome and after a card was stored), `duo` (the bond:
  the partner's name and, while it plays, its entity id, map and whether it is dead; affinity, level and its name, the next level's start, today's points and the cap,
  whether the two checked in today, each unlock with its name, level, state and cooldown left; without a bond the unlocks and the wait: at every welcome and when
  any of it changes, never for a mere countdown), `duo_list`, `duo_asked`, `duo_notice`, `duo_refused`. The three with structure nest it under `duo`, so their keys never
  meet another message's. **No cell of the partner** (the teleport is the server's), no points-per-kill, no thresholds beyond the next one: display data only.
- **The client** (`client/Core/Duo/DuoBook`, `client/Scene/DuoPanel`; §7.4): the party panel's heading has **Duo**, which opens the duo panel; an ask comes up as a
  prompt at the top of the safe area. The client decides nothing: every button sends an intent.
- **Logs.** `[duo] bond <n> made.` and `[duo] bond <n> broken.`: a number only, never a name or an id of a person.
- **Hot reload** (§5.5): each instance's duo system takes the new rules; the service keeps its own until a restart, as the party and guild services do.
- **Other server processes of one world** are not run (§3); the store's transactions hold across processes all the same.
- **Measured** (§9; this machine, debug builds). Server: a tick without a duo intent costs the duo system one comparison; every `--party-status-interval-ms` it
  looks once at each player of the instance (a dictionary read, and for a bonded one a small status record). The service's pulse builds the `duo` message of each
  bonded member playing here and sends it only when its mark changed. Network: `duo_profile` about 1.1 KB with the sample's 22 options, once per welcome and per
  stored card; `duo` about 430 bytes, on a change only (a kill that counted, a check-in, the partner's map or death, a cooldown's start and end). Client,
  `run-e2e.ps1 -Run duo -Windowed` (1280x720, the plaza, 6 to 7 entities on screen): 51 draw calls with the HUD and the panel closed, 74 with the card page, 67 with
  the discover page (one card), 80 with the bond page and its three unlocks (budget: 100); 523 UI nodes before the panel was first opened, 541 with every page
  drawn once (rows are made when first needed and kept). The panel's refresh, which the HUD calls once a frame, allocated nothing in 1,000 calls with nothing new
  from the server (the 40 bytes read are the loop's own) and took about 2 microseconds; it redraws only when the book's version moves, and once a second while a
  cooldown or the wait after a break counts down. `-Run ui` (headless, the 48 screens x scales, each of the three pages filled with its longest words, nine options
  a field, a full discover page, the break confirmation and the ask prompt): no layout problem; the run's quiet frames allocated 872 bytes in 98 frames, HUD
  included (968 in 104 before the task). Two icons were added to the theme pack (about 2.4 KB); no model, no audio.

### 6.17 Risk modes: the toggle, the growing status and the pouch (T-1023)

The owner's brief: "Overtime (OT) Risk-Reward Mode: Optional post-stamina farming toggle (+50% rare drop rate, stacking Burnout debuff; dying loses unbanked OT
loot)". The engine knows no "overtime": it knows **risk modes**, `risk_mode.*` definitions in `content/risk_modes/` (a namespace and a folder, not a section of
`balance.yaml`: a mode has a name, texts, bonuses and a status of its own, and a second mode is one more file). The game has no stamina and none was added, so a
mode is switched on at any time outside a safe zone ("post-stamina" is dropped). Drop tables have no rarity, so `drop_rate` raises every entry, as it does for a
live event ("rare" is dropped; no rarity system was invented).

**State** is `Entity.Risk` (`RiskState`): the mode that is on, the status and the stacks the character is owed, when the next stack is due, when the next switch
is taken, and the pouch. It travels with the entity across maps and instances and is saved with the character. Times are the server's monotonic clock (`IClock`),
so they hold across maps. Two systems write it, on the tick thread of the instance the character stands on: `RiskModeSystem` (the mode, the stacks, the times;
it empties the pouch on death) and the inventory (`InventorySystem.Pouch.cs`: it alone moves items, so it fills the pouch and banks it). They call each other
nowhere (hard rule 7): what the risk system asks of combat is an event, and both tell the owner with `RiskChanged`.

**The toggle** (`risk_toggle`, the intent `ToggleRiskMode`). On is refused for an unknown mode, while a mode is on (one at a time), **inside a safe zone**, and
within `toggle_cooldown_seconds` of the last switch. Off is refused when that mode is not on, **while in combat** (damage dealt or taken within
`regen.out_of_combat_delay_ms`) and within the cooldown. Every switch, and the death that ends a mode, starts the cooldown: the toggle cannot be flipped around a
fight. A dead character's toggle never arrives. Switching off moves nothing: the pouch stays at risk until it is banked. Entering a safe zone does not switch the
mode off.

**The bonus** goes through the live events' path and cap (§6.13): at the two places a kill is paid, combat reads `RiskBonus.Total(player, kind, others)`, where
`others` is the events' percent and, for drops, the run bonus's (§5.3.2) already under the cap; the mode's percent is added last and the sum cut at
`events.max_bonus_percent`. `exp` and `job_exp` raise the player's share in `Grant`. `drop_rate` is the run bonus's mechanism: **one more roll** of the monster's
tables for each credited player with a bonus of its own, at that percent of every chance, owned by that player; nobody else's roll changes. When any of that roll
is the mode's, its drops are **pouch loot** (`GroundItem.Pouch`): the owner's alone for their whole lifetime (`OwnerUntilMs` is `ExpiresAtMs`), and pouched
whatever the owner's mode is when it picks them up. So a friend who is not at risk cannot collect the bonus, and neither can its owner by switching off first.

**The status** (`status_id`, `status_interval_seconds`): while the mode is on the character is owed one more stack per interval, up to the status's own
`max_stacks`. The count is kept on `RiskState`, not on the status: every tick the risk system compares it with the status on the entity and, when they differ,
asks combat to hold the status at that count (`StatusHoldRequested`; a held status has no timer, and since this task `StatusSet.Hold` takes a stack count, its
`modify_stat` effects counting once per stack). So a map change (statuses end on one, T-1017), a login and a cleanse do not lose the stacks: they are held again
within two ticks. The stacks go when the mode is **off and** the character stands in a safe zone, and on death. Off and on again does not reset them.

**The pouch.** While a mode is on, a monster's drop the character picks up (`GroundItem.Loot`; never an item a player put down) goes to the pouch instead of the
bag, and pouch loot always does. The pouch holds item ids with quantities, each id once, at most `pouch_slots` different items (a full pouch refuses a new item
with `pouch_full`; the item stays on the ground). It has no weight and is no bag entry: it has no entry id, so nothing that names one can reach it: use, equip,
drop, sell, refine, card, trade offer, personal and guild storage. A collect objective counts the bag, so pouched loot counts once banked.

**Banking.** Every tick the inventory looks at each tracked player with a non-empty pouch: alive and in a `safe` zone, each stack goes to the bag by the bag's own
rule (`InventoryRules.TryAdd`: entries and weight); of a stack that is too heavy the part that fits goes. One tick, one `InventoryChanged` (`banked`): an item is
in the pouch or in the bag, never both or neither, and one saved copy holds both (hard rule 10). What does not fit stays, the owner is told why (`bank_refused`
with `inventory_full` or `too_heavy`), and it is tried again when the bag's revision or the weight limit changed and at the next arrival in a safe zone, not every
tick. So walking in banks, arriving by a warp banks, and switching off inside one banks nothing more than standing there did.

**Death** (`EntityDied`, heard on the bus in the tick it happens, before that tick's saved copy): the pouch is **destroyed**, the mode goes off, the stacks go and
the cooldown starts. Nothing is put on the ground: a pouch that dropped would be handed to whoever stood by, or to a second character of the same player.

**Decided for each way around the loss:**

| What | Rule |
|------|------|
| Logout, a dropped connection | The whole state is saved (an optional `risk` key of the `quests` document, like `maps` and `dungeons`): the mode, the stacks, the time to the next stack, the cooldown left and the pouch. Nothing is banked and nothing is cleared; a character in its disconnect grace period still stands in the world and still dies. The cooldown runs while away; the mode's own time does not |
| Dying right after switching off | The pouch is lost whatever the mode: only a safe zone banks it |
| A warp, a door, a duo teleport, an instance closing | The state travels with the entity; arriving on a safe cell banks |
| A friend collecting the loot | The bonus roll's drops are the owner's alone and always pouched. The monster's own roll is what anyone gets without the mode: no bonus to launder |
| Trade, storage, guild storage, shop, drop, use, equip | Cannot name a pouch item (no entry id) |
| Vending (T-1024, §6.18) | A stall lists bag entries by entry id, so a pouch item can never be listed. A stall is not opened while a mode is on (`risk_on`); a pouch left over from a mode that is off banks into the seller's bag as usual, and what it adds is not for sale |
| Party | Nothing shared: the pouch, the bonus and the status are one character's. A party member's own roll is untouched |
| Revive where it lies (the duo's) | The pouch went with the death; a revive brings back the character, not the loot |
| Auto-battle and the quest autopilot | Allowed: it is a farming mode. A pick-up into the pouch is an `ItemAcquired` like any other, and `pouch_full` stops the looting as a full bag does. A collect step counts the bag, so it completes after the bank |
| Hot reload | A mode the content lost goes off (`ended`); its pouch stays and is banked as usual. A pouch item the content lost stays in the pouch |
| A save from before this task | No `risk` key: the mode off, an empty pouch. No migration |

**The wire** (§10): `risk_toggle` from the client; `risk` to the owner alone, with every fresh view and after every change: the modes (id, name, description,
risk text, pouch name), the one that is on, the wait before the next switch, the pouch's slots and contents, and a notice. Words and the pouch only: no percent
and no interval (hard rule 11).

**The client** (§7.4): the bag's heading has a button (wearing the mode's name when the game has one mode) that opens the risk panel: a row per mode with Switch
on or Switch off (or the seconds to wait), **one confirmation** that states the mode's own `risk_text` before switching on, and the pouch as a list with its
count and the line "Lost if you die. Banked when you stand in a safe zone." While a mode is on its first letter is a mark at the head of the HUD's event row; the
status and its stacks show in the status row like any status.

**Costs.** A tick with nobody in a mode costs one null check per player in the risk system and one in the inventory's holder loop. Nothing is allocated except on
a change (a message for the owner).

### 6.18 Vending stalls (T-1024)

A character sells from its bag to whoever walks up, and goes on selling after its player has closed the app. `Game.Server/World/Inventory/InventorySystem.Stall.cs`
(the inventory owns stalls, as it owns shops: items and currency are one step, hard rule 10), `Game.Server/World/Vending` (the intents, the state, the events,
`StallWire`), the pure `Game.Shared/Items/StallRules`, `Game.Server/Vending/StallGate` (off the tick), the gateway's stall-without-its-owner links, and the
client's `StallBook`, `StallPanel` and the presenter's stalls. Numbers from `balance.yaml` `vending`; the gate's rates are server configuration
(`GAME_VENDING_OPENS_PER_MINUTE` 4, `_OPEN_BURST` 2, `_BUYS_PER_MINUTE` 60, `_BUY_BURST` 20).

**The one idea that keeps it safe: a listed item never leaves its seller's bag until the moment it is sold.** A stall is a list of *which entries of the bag are
for sale, how many units of each and at what price*. It holds no item. So closing a stall, a crash, a restart, a deleted character or an expired stall has
nothing to give back and nothing to lose or double: the items are where the last save has them. The only thing a stall holds is **the proceeds**, one number,
saved with the character.

**Opening.** The stall skill (`skill.plaza_vending_stall`, on `job.accounts_payable`) has an `open_service` effect with `service: vending` (the primitive T-1022
added; `vending` joins `refine` in `ServiceIds.BySkill`): the dialogue system opens the service for the caster and the client opens the stall window. `stall_open`
then names a sign and up to `vending.max_listings` lines of (entry, quantity, unit price). Refused, in this order, when the character is dead, has a stall open,
has no `vending` service open, is below `vending.min_base_level`, is in combat, has a risk mode on, names a sign that is not a "Stall signs" term, does not stand
in a `stall` zone, or stands on a cell that already has a stall (**one stall a cell**, so a zone's cells bound how many stalls a map holds); then the list
(`StallRules.Plan`: every entry carried, not worn, tradeable as a trade understands it and not a quest item, no entry twice, a quantity it holds, a price from 1
to `vending.max_unit_price`, and all listings together worth at most `vending.max_stall_value`); last the fee. Then `vending.open_fee` is taken (a sink) and the
stall is open: `StallOpened`, the owner's `stall` message, and the sign on the character for everyone who sees it (`Entity.StallLook` → the view record's `stall`).

**The hold.** While its stall is open a character does not walk, attack or cast (`Entity.CannotMove` / `CannotAttack` / `CannotUseSkills` are true), talks to no
NPC (`busy`), trades with nobody (`busy` both ways; a trade under way ends), and **its whole bag is held**: every pick-up, use, equip, unequip, drop, card,
refine, shop purchase and sale, storage move and guild founding is refused `stall_open`. Holding the whole bag, not only the listed entries, is the simple rule
that cannot be got around: nothing leaves the bag but through a sale. What may still change it is the server's own doing (a staff fix, a reward, a banked pouch):
whenever the bag's revision moved, listings the bag no longer backs (the entry gone, worn, changed, or fewer units than listed) are taken off, and a stall with
none left closes.

**Looking and buying.** `stall_view` and `stall_buy` pass the gate first (the per-account rate, `own_stall`, and **blocks both ways**: the seller's account
blocking the buyer's character or the buyer's the seller's is `blocked`; the seller's list is kept while its stall stands). On the tick the buyer must be alive,
have no stall of its own open, be within `vending.range` of an open stall on its instance, and name the **stall id it was shown** (a stall opened again has a new
id: `stale`, answered with the stall as it is, so a price the buyer never saw is never charged). The purchase is one step on one tick for both characters
(`StallRules.TrySell`): the listing must still be backed by the seller's bag; the total is the listing's price × the units (overflow-safe; **the client sends no
price and no total**); the buyer must hold it; the seller's proceeds must be able to take it; then the trade's own swap (`TradeRules.TrySwap`) moves the units
with all its checks (the buyer's free entries and weight; a whole entry keeps its id, cards, refine level and crafter's stamp, part of a stack becomes a new entry),
the price leaves the buyer's bag and the price less the tax is added to the stall's proceeds. Any refusal changes nothing. **Two buyers of one listing**: both
intents run in arrival order on the same tick; the first buys, the second finds what is left (`item_gone`). Both saves are linked both ways (`PutDown` /
`DependOn`, §3), so seller and buyer land in **one transaction** or not at all, exactly as a trade does. A saved character and a development login do not deal
(`cannot_trade`).

**The tax and the fee** are the stall's two sinks: `open_fee` once per opening, and `tax_percent` of each sale, whole percent of the price rounded down
(`StallRules.Tax`, exact decimal arithmetic), paid by the seller out of the price.

**The proceeds** are held outside the bag (`StallState.Proceeds`) and move into it in one step (`StallRules.Collect`, an `inventory_changed` `stall_collected`):
when the stall closes while its owner is at it, and when an owner comes back. What a bag's currency cannot hold stays held and is tried again at the next
occasion: nothing is lost to the cap.

**A stall without its owner ("AFK").** When the session of a character whose stall is open ends (a `logout`, the app closed, the connection dropped) the gateway
does not release the character and starts no grace period: the link stays with no session, marked `OfflineStall`, and the character stands in the world as its
stall, its view detached. The inventory is told (`StallOwnerPresence`) and from then keeps the time; sales go to the proceeds and nobody is told.
- **Who holds the claim:** this server run, as for any character in the world. The character is saved on its interval like any other; nothing about the saving
  model changed. No other server can claim it while this run lives.
- **It counts as nobody:** it holds no player slot (`SlotsInUse`, so not the world's population), is no chat peer (not `Online`: no whisper, party invite, trade
  ask, duo ask or discover list finds it), and `IPartyDirectory.Holds` is false for it, so the party, the duo service and the dungeon queue let it go on their
  next pulse as they do when a character leaves.
- **Coming back:** a login of the account with the same character (or a resume after a drop; for a development login, the same name) takes the link over where
  it stands, as a resume does. The stall is **still open**; the proceeds are collected at once and said (`collected`). After a `logout` the resume token is dead;
  after a drop it still works.
- **The time limit:** `vending.offline_limit_seconds` after its owner went away the stall closes (`expired`); a stall that closes for any reason while its owner
  is away (expired, sold out) leaves nothing to stand for, so the gateway releases the character, which leaves saved. The owner hears why, and is paid, at its
  next login (`StallState.Ended`, saved).
- **Another character, a kick, ended sessions, a ban, another world:** all release the link as they release any character (§10): the stall is over, the
  character saved. **Deleting the character** first closes a stall it left standing and waits for its save (`AccountService.Vacate`), so the deletion is not
  refused as "in use"; **erasing the account** ends its sessions, which releases the link, and then deletes the character rows, the held proceeds with them.
- **A restart or a crash:** no stall is open afterwards. Every copy taken while a stall is open records the proceeds and `ended: restart`; the listed items are
  in the bag in that same copy. At the next login the inventory pays the proceeds into the bag and says the stall closed. A sale's two saves land together, so a
  crash finds a sale done on both sides or on neither.
- **Death, a push, a map or instance closing:** a stall zone lies inside a safe zone (a load error otherwise), where nothing hits a player. Should the owner die
  or be off its cell all the same, the stall closes (`dead`, `zone`); leaving the instance for any reason closes it (`left`). Nothing is lost in any of them.

**Logs.** One line per sale, `[stall] {"stall":…,"at":"<UTC>","seller":"<character id>","buyer":"<character id>","from":<entry>,"to":<entry>,"item":…,
"quantity":…,"unit_price":…,"total":…,"tax":…}`, beside the `[trade]` lines and with the same rule: permanent ids only, never a name. The template keeps no
log files (STORE_COMPLIANCE §2); a fork that reviews real-money trading reads these.

**What makes laundering harder, and what does not.** A listing's price is bounded (`max_unit_price`), a stall's worth is bounded (`max_stall_value`), openings
and purchases are rate-limited per account, every sale is taxed and logged with both ids, and a throwaway character cannot open a stall (`min_base_level`, and
the skill sits on a second job). None of this stops two accounts from agreeing on a price: it bounds how much one sale moves and leaves a trail.

**The client** (§7.4): the stall window has three views. *Setting up*: the server's rules in a line, a row per carried entry that may be sold with − and + for
the units and a price field, the sign button (it goes round the closed list), and Open stall. *The own stall*: its listings, what is held, Close stall; a tap on
the own character brings the window back. *Another player's stall* (a tap on a player with a sign opens it instead of the party panel): the listings with refine
level, cards and crafter as a trade shows them, the price of one, − and +, Buy. In the world a stall is the theme's stall model beside the seller (the manifest's
`fallbacks.stall` names its key, so no asset key is in code) and its sign in words over the seller's head; at most twelve are drawn.

**Costs.** A tick with no stall open costs one null check per player in the inventory's holder loop; an open stall costs a few comparisons a tick. Nothing is
allocated except on a change.

### 6.19 Guild war (T-1026, ADR-007)
`Game.Server/War` (`WarService`, `IWarGuilds`, `MemoryWarGuilds`, off the tick, beside the dungeon queue) and `Game.Server/World/War` (`WarContent`, `WarRoster`,
`WarMatch`, `WarSystem`, `WarInstancePolicy`); the pure rules are `Game.Shared/War/WarRules`; the client's `WarBook`, `WarPanel` and `WarMarks`. Vocabulary:
VOCABULARY "Map hostility", "War phases", "War outcomes", "War reward states", "War reasons", "War notices", "War terms". A guild war is a scheduled match
between two guilds on a private map whose rule makes the two teams enemies. Everything is data: a `war.*` definition, its map's `instance: war` and
`hostility: teams`, the map's `capture` and `team_base` zones, `balance.yaml` `war`. No war, map, guild, reward or number is named in C#.

**Before this task no player could damage a player.** Combat knew two sides (`Entity.OnPlayerSide`); an attack on anything but a monster was refused by the
gateway and by combat. What changed: an entity has a **team** (`Entity.Team`: 0, 1 or 2) and combat asks one question, **`Entity.Side`**: 0 for the monsters'
side, for the players' side 1 plus the team. Every place that compared `OnPlayerSide` compares `Side` now: an auto-attack's target, a skill's target, an area, a
chain, a ground zone, an enemy aura, a party aura, a trigger's party, a knockback or pull into a safe zone, a held status, a duo skill. Outside a match every
player's team is 0, so every comparison gives what it gave before (a test holds it). The resolver and `formulas.yaml` are untouched.

- **Where the war lives.** In the memory of one server process, like a party and the queue: **nothing is stored**, a restart ends a running war, and no war
  record is kept (ADR-007 point 9). The service decides who is signed up, paired and has a place; each instance's war system does what needs the world; the
  two share `WarRoster` and, per match, a `WarMatch` (plain data, hard rule 7). The **scores live on the match**, not on an instance, so a match whose instance
  closed for being empty goes on in the next one.
- **The schedule** (the service's pulse, 250 ms, by the calendar's wall time, §6.12). When the war's `schedule_id` becomes active the **sign-up** opens for
  `signup_seconds`; then the guilds are paired and the **matches** run for `match_seconds` at most; when every match has ended the war is **over**, and
  **idle** again once the schedule is no longer active. A war that began runs to its end whatever the schedule does. A server that starts inside a window opens
  the sign-up then.
- **Sign-up** (`war_signup`, `war_withdraw`): the guild's leader (rank 0), while the sign-up is open. Nothing is paid or held. Refusals: VOCABULARY "War
  reasons".
- **Pairing** (`WarRules.Pair`, pure): over the sign-ups in order, the first unpaired guild takes the next guild it has **not met this game day**, and a
  guild it has met only when no other is left (a **rematch**). An odd guild out is told (`bye`): it has no match and nothing was taken. Who met whom today is
  in the service's memory.
- **Entry** (`war_join`). The service gives the member a **place** on its guild's team, first come first in, up to `team_size` (`WarMatch.TryReserve`, under
  the match's lock, so two members never both get the last place), and hands it to the tick (`WarTravel`). The war system of the instance the character
  stands on refuses a character that is dead, in combat, has a stall open, has a risk mode on or a pouch to lose, or stands in a private instance (the place is
  free again); otherwise it warps it to a cell of its team's base **through T-1020's admission**: `WarInstancePolicy` says the group is the match (owner key
  `war:<match>`) and refuses anybody without a place (`no_match`), so walking in by a warp never works. The first arrival makes the instance; a late joiner
  enters while its team has room. A full team of 20 arrives on 20 different cells.
- **Inside.** The war system gives an arriving fighter its team, its base as its respawn cell (`Entity.RespawnOverride`) and the respawn protection; a
  character that arrives anywhere else has all three taken away. Once a second, each `capture` zone is **held** by the team with more living fighters standing
  in it (`WarRules.Holder`; equal numbers hold nothing) and gives its holder `capture_score_per_second` (`WarPointChanged` on a change).
- **Fighting** (combat, by `Side`): hostile skills, auto-attacks, hostile areas, chains, ground zones, enemy auras, knockbacks, pulls, interrupts and debuffs
  reach the other team; friendly skills, heals, revives, friendly areas, party auras, party triggers and a duo's skill reach the own team only. **Friendly fire
  is off.** Two characters of one party or one bond who stand on different teams are enemies: a held status that is not a debuff is not held across sides.
  Taunts stay monster-only; a fighter's summon has its owner's team, attacks monsters only and may be attacked. **The one PvP scale:** on a map with
  `hostility: teams`, damage a player-side attacker deals to a player-side target is multiplied by `war.pvp_damage_percent` (`CombatSystem.Land`; at least 1
  for a hit that dealt damage; not a redirected share, which was scaled when dealt). A `teams` map has no `safe` and no `stall` zone (a load error), a risk
  mode cannot be switched on inside (`not_here`), and chat's blocks never stopped combat.
- **Death and respawn.** A death on a `teams` map costs **no EXP** (`CombatSystem.Die`); nothing else is lost by a death anywhere, and a risk mode's pouch
  cannot be carried in. The fighter's own respawn is refused until `respawn_seconds` are over (`Entity.RespawnNotBeforeMs`); then the war system asks for it
  with combat's own `Respawn` intent, and combat puts the fighter on its base cell. The war's `protection_status_id` is held on it for
  `respawn_protection_seconds` (`StatusHoldRequested`, let go with `AuraUncovered`, as a risk mode's status is): the sample's status is immune to damage.
- **The end.** By score (`score_to_win`) or by time (the instance's calendar against the match's end); the higher score wins, equal scores are a tie; a match
  nobody is inside when its time is over is ended by the service a moment later. `WarMatch.TryFinish` counts once. Then: `WarMatchEnded`; every fighter's team
  is taken away (nobody is an enemy any more); `InstanceCompleted` starts the instance's `cleared_grace_seconds` (§5.3.1), after which everybody is put at the
  map's exit and the instance is dropped.
- **Rewards.** To each fighter inside at the end, once: the war's `rewards.winner` or `rewards.loser` (a tie pays both the loser's), currency and items only,
  as **one transaction in the bag** under a number of the character's own (`QuestItemsRequested`, the quests' turn-in path: paid once however often it is
  asked, saved with the character). A bag that cannot take the items is paid the currency alone (`bag_full`). Cut to `low_turnout_reward_percent` when either
  side had fewer than `min_fighters` different fighters inside, and to `war.rematch_reward_percent` for a rematch (0: `withheld`).
- **Leaving.** `war_leave`, and a fighter that is no longer in its match's guild (read again every two seconds), are sent to the map's exit by the tick;
  whoever leaves the instance, however, gives its place up. A dropped connection keeps its character in the world for the gateway's grace period (§10), so it
  keeps its place; when the grace period ends the place is free.
- **Logs.** One line per sign-up, pairing and match (`[war] <war>: match <n> ended, guild <id> won; guild <id> <score>, guild <id> <score>; fighters <n> and
  <n>`) and one per reward (`[war] reward: match <n> character <permanent id> team <n> <outcome>: currency <n>, items <n> (<percent>%)`): ids only, never a name.
- **Abuse.** War messages are rate-limited per account (30 a minute after a burst of 10). Win trading is bounded by the pairing rule, the rematch cut and the
  turnout cut, and a reward needs presence at the end. It is not prevented: two guilds that are the only ones signed up meet once a day for full pay.
- **Guilds.** The service asks `IWarGuilds` who is in which guild and who leads: `GuildService` answers from the copy of the guilds it holds (no database
  call). A development server without a database has no guilds (§6.11); `--war-dev-guilds "Guild=Name,Name;Guild=Name"` gives it some for the run
  (`MemoryWarGuilds`; refused outside development and beside a database), so a war can be played with development logins, as the duo bond is kept in memory there.
- **Messages** (the `Net/**` change, §10): `war_look`, `war_signup`, `war_withdraw`, `war_join`, `war_leave` from the client; `war`, `war_match`,
  `war_result`, `war_notice`, `war_refused` to it, all own only. What a fighter may see and no more: both scores, each point's holder, the time left, and
  which entity is on which team (the fighters inside, as `guild_tags` tells emblems). Never the damage scale, the cut of a reward before the result, or
  anything of a match the reader's guild is not in.
- **The client** (§7.4): **Guild war** in the guild panel opens the war panel (the guild's part, a row per war with its phase and time, and one button: Sign
  up, Withdraw, Join or Leave). Inside a match a **score line** is at the top of the screen (both scores, the score that wins, the time, each point's
  holder), and the **result** takes its place at the end with what was paid. In the world the map's capture points and bases are painted on the ground from
  the bundle's zones and each fighter carries its team's mark. **A team is a colour and a shape**, in words and in the world: Blue ● (round) and Orange ■
  (square); a point nobody holds is a grey ring. A tap on a fighter of the other team asks to attack it.
- **Content at load.** `war.invalid`: what `WarRules.Problems` reports; a map that is not `instance: war` with `hostility: teams`; `2 x team_size` above the
  map's `max_players`; **`2 x team_size` above `aoi.max_visible`** (with the cap at 50: 20 a side loads, 30 a side is refused with the reason); a match longer
  than the map's lifetime. `map.rule_invalid`: `hostility: teams` on a shared map or beside a `safe` or `stall` zone; a war map without exactly one base for
  each team or without a capture point; such zones on any other map. `grid.zone_invalid`: a team base without a team, a team on another kind.
- **Measured** (§9; this machine, debug builds). Server: on an instance with no war and nobody to send, the war system costs three comparisons a tick; in a
  match, once a second, one pass over the players per capture point (40 x 3 cell tests) and no allocation but a small array; the service works on its pulse
  only, off the tick. One tick thread per running match (T-1020's cost), inside the world's instance cap. Network (counted from the JSON shapes, not
  captured): a `war_match` without the roster, with three points of which two are contested and four-digit scores, is 215 bytes and is sent to each fighter at
  most once a second while a score moves (about 0.2 KB/s of the 10 KB/s budget); with the roster of 40 fighters 948 bytes, only when somebody came or
  went; a `war` message with the sample's one war and the reader's match is 369 bytes, on a look (the open panel asks every 4 s) and when the guild's part
  changes. Client, `run-e2e.ps1 -Run war`, four clients on one server (headless, and the leader windowed at 1280x720): see
  §9 "Guild war". What 40 fighting characters cost a phone was **not measured**: no device, and this machine cannot run 40 clients.
- **Known limits.** One process: a war is one server's. No saved record, ladder or territory. A summon does not attack players. Protection does not end when
  the protected fighter attacks. A hidden ground zone is not shown to anybody yet (§6.3), so traps are invisible to both teams. A hot reload reaches the tick's
  war content; the service keeps the wars it started with until a restart, as the queue service does. The war's rates are fixed server settings
  (`WarOptions`). The map chat channel is by map id, so two matches on the same map read each other's map chat (§5.3.1).
- **The sample** (ADR-005 naming): `war.hostile_takeover` ("Hostile Takeover") on `map.boardroom_floor` ("The Boardroom Floor", 36 x 22 cells, written by
  `tools/mapgen/takeover.py`: a base of 24 cells at each end, three capture points down the middle, room for 40), `schedule.takeover_bid` (Saturday and Sunday,
  8 PM to 9 PM Manila time), 20 a side, 10 minutes to sign up, 15 to fight, 1,200 points to win, respawn after 8 s with 4 s of `status.gardening_leave`;
  400 pesos and three Healing Draughts to each winner, 120 pesos to each loser; `war.pvp_damage_percent` 40.

## 7. Client

**Shape** (T-206). `client/Core` is the pure part, with no Godot namespace, and is compiled into `Game.Tests` too: settings, bundle reader, protocol parsing, the
connection state machine, the view model, interpolation, gestures, camera geometry and UI state (`client/Core/UiText.cs` holds the client's own words). `client/Scene`
is the thin Godot layer: its nodes read the model and draw it. Time comes into the core as a parameter. The protocol mapping is `Game.Server/Net/ProtocolJson.cs`, linked
as a source file: it has no server dependencies. Seams: `IMapView` (T-208's scenes replace `PlaceholderMap`), `IEntityVisualSource` (T-207's theme loader replaces
`PlaceholderEntities`), `IClientSocket` (the socket). All placeholder art sits behind the first two.

**Threads.** One socket thread per connection polls Godot's `WebSocketPeer` and parses frames; the main thread drains parsed messages once a frame and applies them.
The client bundle is packed into the project by the `PackClientBundle` MSBuild target (generated, gitignored) and read at start. A `format_version` it does not know
stops at a refusal screen, before any connection. The client is not in `Game.sln`.

**Interpolation.** Each entity keeps a short queue of timed steps from `cell` to `next`, drawn `render_delay_ticks / tick_rate` behind arrival (200 ms at 10 Hz). A step
after a step follows on with no gap, at its length over `speed`, so a diagonal takes √2 as long. A late delta makes the walker wait at the cell and pick up from the render
time, never jump. A step behind schedule is shortened, down to half its time, so a burst catches up. A new order mid-step turns from where the entity is drawn; a correction
glides, and snaps beyond `snap_distance_cells`. Only the own character's walk is predicted (below); everyone else is drawn this way. A frame with nothing new allocates
nothing, and only what changed touches a node.

**Smoothed paths (T-1062).** The server's path is 8-direction and turns only on cell centres; drawn as it is, every turn is a 45° or 90° kink. Where two walked steps
follow on with no gap, the corner between them is drawn as a curve (`CornerTurn`): a quadratic Bézier from `corner_radius_cells` (0.35) before the corner's centre along the
way in to as far after it along the way out, the centre as its control point, timed so the speed and the direction carry on through it. The radius is at most half a cell
(and half of a shorter step), so the whole curve stays inside the corner's cell: it never enters a cell the path does not cross, so it never cuts a wall's corner. The drawn
point is at most about 0.12 cells off the corner's centre and back on the server's line after it; a stop, the last step, still ends on the cell's centre. A turn is rounded
only when the next step is known before render time reaches the curve (normally it is 200 ms ahead); a late step, a U-turn sharper than 135°, a new order and a correction stay
as before. While it walks, an entity faces the way it is drawn moving (the turn rate smoothing what is left of a sharp turn) and takes the server's facing once it stands; a
correction's glide (knock-back, pull) keeps its facing. `CornerTurn` takes cell centres from any source, so a predicted path (T-1063) can be drawn the same way.
Measured (`run-e2e.ps1 -Run tour`'s steps by hand on Linux, 1280x720 windowed, an integrated desktop GPU, the drawn position logged each frame around the plaza's wall): with
the curve the drawn direction changes by at most 15° a frame at 30 fps, against 41° to 45° at each kink with `corner_radius_cells=0`; frame time 33.3 ms at the cap and 16.7 ms
(vsync) uncapped either way, and the curve allocates nothing (`PathSmoothingTests`).

**Predicted own walk (T-1063).** A tap still sends one `move` with the cell, and the server still decides where the character is. What changed is when the own
character starts moving: before, a tap waited a round trip, up to a tick and the 200 ms render delay before anything moved. Now the client also searches the path
itself, with the same `Pathfinder` (`Game.Shared`, deterministic) on the map's walkable cells from the bundle (`MapData.Cells`, which the bundle always had), and
draws the own character walking it at once, at the view clock with **no render delay**, its corners rounded as in T-1062 (`EntityView.QueuePredicted` keeps three
steps queued ahead). A tap while walking keeps the step being walked and turns at its cell. `MovePrediction` (`Game.Shared/World`, pure, no clock) compares each
server step with the drawing:
- a step of the predicted route, or a step of the route the server's own search gives from a cell the walk knows (the route it replaced, a cell the server
  reported since the tap: the server took a second tap from a cell behind the drawing) **agrees**, and nothing drawn changes; the server's speed is taken
  for the steps not yet drawn;
- before the server's first agreeing step, what it reports about the order the tap replaced is ignored;
- a stop on the predicted end cell **arrives**: once the drawing stands there too the own character goes back to the server's steps with the render delay
  (standing, so nothing moves);
- anything else **differs**: a `rejected` move to that cell, an attack refused or stopped, a stop on another cell (stun, root, the order cancelled), a step to
  a cell the walk does not know (knock-back, pull, a re-path of a chase), death, or no agreeing step within `prediction_confirm_seconds` (1). The predicted
  steps are dropped and it heads for the server's position from where it is drawn: a glide, a snap beyond `snap_distance_cells`. A snapshot (a warp, a resume)
  places it anew.
A tap on a monster out of reach walks the path toward the monster's cell to the first cell within the weapon's `attack_range` (or the unarmed range; both in the
bundle since T-1063); within reach and standing it swings at once (look only, not in a safe zone), and the server's first swing at that target within
`predicted_swing_seconds` (1) is not played again; the hit, its number and the damage are the server's. Not predicted: the first walk after a login (the walk
speed is only known once the server walked it: standing entities carry no speed, and `move_speed` is not in the stats message), a walk longer than
`predict_max_path_cells` (32, below the server's 64), NPC talks, pick-ups, skills and other players. `predict_own_movement` (on) turns it off.
Known differences that end in a correction: a monster with a hit radius (server only, §4) is reached a cell or two earlier than drawn; a monster that moves
during the walk; a weapon whose range changes the server's way. Measured (2026-12-24, Linux, 1280x720 windowed, integrated GPU, a local server on loopback, the
`fps_cap` of 30; a temporary probe in `Main` tapped a cell 2 to 4 away through the real input path 12 times and logged the time from the finger's release to the
first frame the own character's drawn position changed): **before** (`predict_own_movement=0`) 235 to 334 ms, about 300 ms, 7 to 10 frames (a tick's wait
plus the 200 ms delay; a phone network adds its round trip); **after** 0.2 to 4 ms, the same frame as the tap, 0 corrections in 18 predicted walks, each ending on
the server's cell. Frame time 33.3 ms on average at the cap either way (max 34.7 ms after, 37.8 before); advancing a predicted walk allocates nothing
(`PredictedWalkTests`, `MovePredictionTests`).

### 7.1 Platforms & rendering
- Android 8.0+ (API 26), arm64-v8a. iOS 15+, arm64. Landscape only.
- Godot **Mobile** renderer (Vulkan / Metal). The **Compatibility** renderer (OpenGL ES 3) is
  the fallback for Android devices with poor Vulkan drivers — T-005 decides when it is used.
- Desktop builds use the same renderer and input code (mouse acts as touch).

### 7.2 Camera
Fixed-pitch 3/4 perspective that follows the player. Pinch (or scroll wheel) zooms within a
clamped range; optional rotation in 45° steps (not built yet). Camera numbers are client config, not content (`client/client_settings.json`).

Measured (T-206, pitch 50°, vertical field of view 30°, default distance 15; the engine's own camera rays agree with `CameraMath`), in cells from the player:

| Screen | Top edge, each side | Through the player, each side | Bottom edge, each side | Ahead | Behind |
|--------|--------------------:|------------------------------:|-----------------------:|------:|-------:|
| 1280×720 (16:9) | 9.2 | 7.1 | 5.8 | 6.8 | 4.3 |
| 1560×720 (19.5:9) | 11.2 | 8.7 | 7.1 | 6.8 | 4.3 |

The AOI always sends 12 cells (`view_radius` × `bucket_size`), so nothing pops in on screen. The zoom clamp keeps that true: at the farthest zoom (15.5) the top corners of a 19.5:9 screen
are 11.6 cells away, and a test fails if the settings or `balance.yaml` break it. A phone wider than 19.5:9 needs this checked again.

**Camera zones (T-1043, ADR-001 amendment 1).** The one thing about the camera that is content: a map zone of kind `camera` carries `camera_distance_scale` (1 to
2.5), and while the player's own character stands on one of its cells the camera's distance is the player's own (pinch or wheel, within the clamp) times that
scale. The client eases to it and back (`CameraMath.Ease`, about 95% of the way in `camera_zone_seconds`, 0.6 s; the pitch never moves). The scale travels in the
client bundle as the zone's `camera`; it is display data. Why: how tall a model may be and still be whole on screen is `CameraMath.VisibleHeight` = 0.316 × distance
− 0.70 × cells north of the player (pitch 50°, field of view 30°):

| Distance | 1 cell north | 3 cells | 5 cells | 7 cells | A player on a 720-line screen |
|----------|-------------:|--------:|--------:|--------:|------------------------------:|
| 15 (usual) | 4.0 | 2.6 | 1.2 | off screen | 128 px |
| 27 (scale 1.8) | 7.8 | 6.4 | 5.0 | 3.6 | 71 px |
| 30 (scale 2.0) | 8.8 | 7.4 | 6.0 | 4.6 | 64 px |

So a boss 4.4 to 5.0 cells tall is whole from five cells south at 1.8, and one of 5.3 to 5.7 at 2.0; from the south wall of a room 9 deep (seven or eight cells)
its head is cut off at either, which is what a fixed pitch costs. A pulled-back camera shows more ground than the AOI sends (at 2.0 the top corners of a 19.5:9
screen are 22 cells away), so a camera zone is at most 13 cells a side (`CameraZoneRules.MaxSide`, checked at load): wherever a player stands in it, every cell of
the zone is within the 12 the server sends. What lies beyond the room (other rooms' monsters) may appear late at the screen's edges; the dungeons' walls and the
dark around them are what is there. `BossSizeTests` holds each boss room's scale against its boss's height.

**Tall models (T-1043).** What is drawn around an entity follows its model's size, read from the model once it is loaded (`IEntityVisual.Height` and `Radius`, a
variant's scale included; `EntitySizing`): for a model taller than 2.5 cells (`EntitySizing.TallHeight`: above any character) the HP bar, the status mark and the cast bar sit 0.25 above its head, floating
numbers start at 0.6 of its height and a tap anywhere on it picks it; the target ring is as wide as the body. For a model up to a
character's size every one of these is where it always was. A living monster taller than 2.5 cells becomes see-through (`occluder_fade`, 0.65) while it stands
between the camera and a player's character, the client's own or another's (`CameraMath.Hides`: the character is within its width and level with it or north of
it within height / tan(pitch) cells), and loses its outline for as long. The theme's toon material is opaque, and an instance's own transparency is not drawn through it, so a see-through model is drawn with a
blending material in place of its own (shared, one per twentieth of see-through; its vertex colours kept, the toon steps and a variant's tint not) and gets its
own back afterwards. This was chosen over a short leash from content: it costs one loop over the entities while a tall model is
in view and one blended draw while it is faded, and it changes nobody's balance. Bosses also start against a north wall (MAP_AUTHORING "Boss rooms"), so the fade
is for the chase, not the opening.

### 7.3 Input
One path for touch and mouse (`InputRouter`; a mouse arrives as touch index 0, so a click, a press-and-hold and the wheel behave as fingers do). The pure part is
`client/Core/Input/TapGestures.cs`; thresholds are client config, in dp (times the screen's units per dp), never canvas pixels.
- **Tap** (a press that lifts within the drag threshold, 12 dp, before the long-press time, 0.5 s). Ground → raycast to the plane → cell → `move`. A tap marker shows
  at once; the character moves when the server confirms (≤ 1 tick). `rejected` removes the marker quietly.
- **Tap a monster** → `attack`, with a target ring. It is picked on screen, at least half the platform's minimum touch target (48 dp Android, 44 pt iOS) on each side
  of its centre, or as wide as the shape looks if that is more. The client checks no range, path or walkability. A tap that is not on a monster but on a ground
  item (the same pick radius, at the bag's height) sends `pick_up`; the loot ring shows what this client may take, the server decides. **Tap an NPC** (T-601) → `talk`: the same pick radius; the nearest of monster, item and NPC within reach wins (a monster wins a tie, then an item), so an NPC tapped directly beats the ground under it. The server walks the character up and starts the dialogue. A skill waiting for its target ignores NPCs.
- **Long-press** (still for 0.5 s) on any entity shows a small info panel with what the display bundle says (name, stack count, kind) and nothing else; on the ground it
  does nothing. It fires once, while the finger is down, and the lift that ends it is never a tap. Any later touch hides the panel.
- **Drag** (past the threshold) is neither tap nor long-press. **Pinch** (two fingers, past an 8 dp dead zone) and the scroll wheel zoom the camera inside its clamp;
  a pinch never taps, and neither does the finger left after it.
- **UI first.** A touch that begins on a button, field or panel belongs to the UI until it ends and never reaches the world. A full-screen panel blocks everything.
- **Hotbar** buttons call `HotbarModel.Press(slot)`. T-502 binds them to the skill bar: `SkillBook` is the `IHotbarContent` (the learned active skills in the player's slot order (T-815, below), a slot's cooldown fraction, and a
  version that moves every frame a cooldown runs) and `ClientSession.PressSkill` the activator. A skill on the caster is sent at once; one that needs an enemy is sent on the
  current target if it is alive, else it **waits for a tap** on one (the slot is lit and the flash says so; a second press cancels); a ground skill waits for a tap on the
  ground (a tap on an enemy aims at its cell). A tap on the ground while an enemy skill waits is a walk and cancels the wait. The slot shows a dark sweep over the
  cooldown and its whole seconds; a press during the cooldown is refused by the bar and sends nothing. Friendly skills that need a target are cast on the caster in v1.
- **Skill bar order** (T-815, ADR-002 rows 560–569). The bar is the player's order, not tree order: `SkillBook.Bar` (`SkillBarLayout`) says which skill sits on which slot,
  and `SkillAt`/`Slot` read it, so the cooldown sweep, a press and the autopilot's "skills in slot order" all follow it. **Long press, then drag:** a finger resting on a
  filled slot for `long_press_seconds` (the info panel's hold) without sliding off starts a drag (`HotbarDrag`, engine-free); a quick tap never does and is still the
  slot's press. The skill then follows the finger, drawn centred above it and kept inside the safe area; the slot under the finger is lit, the one it came from dimmed.
  A lift over another slot swaps the two (or moves onto an empty one) through `HotbarModel.Move` → `IHotbarArranger` → `ClientSession.MoveSkillOnBar`; a lift anywhere
  else, or back on its own slot, cancels (the skill glides back and fades in 0.15 s). The lift that ends a drag is never a press. A drag starting while a skill waits for
  its target tap ends that wait first. The order is kept **on the device, per character** (`ISkillBarStore`; `skill_bars` in `user://preferences.json`, keyed
  `character:<id>` for an account's character, `dev:<name>` for a dev login), never on the server: a new device shows tree order; a newly learned skill takes the first
  empty slot (or waits off a full bar for one); a skill forgotten by a reset or gone from content leaves its slot empty and the rest stay. Mouse in development builds
  goes the same way (press and hold, then drag), because on a phone the engine sends a touch to a button as mouse events.
- **From the Skills panel, and off the bar** (T-816, ADR-002 rows 580–589). A learned active skill's row in the Skills panel lifts with the same long press (a second
  `HotbarDrag`; a quick tap still selects the row); a passive or unlearned row never lifts and carries no bar tag. While a row is lifted the panel turns see-through
  (`SkillPanel.LiftedAlpha`, 0.22) so the bar it lies over shows on every phone, and its scroll stands still (the hold gives up if the rows scroll before the lift; after it
  the motion is the drag's, `AcceptEvent`, and the scroll is held where it was). The same ghost follows the finger. A lift over a slot puts the skill there
  (`ClientSession.PlaceSkillOnBar` → `SkillBarLayout.Place`): a skill already on the bar swaps as a bar drag does; one off the bar takes the slot and the skill that was
  there goes off the bar. **Off the bar:** while a skill that is on the bar is dragged (from the bar or its row), the remove target shows in the Attack button's
  place (T-1046: a red "Remove" with a bin; it was the Skills button, which the HUD no longer has), and only then; a drop there takes the skill off (`HotbarModel.TakeOff` / `ClientSession.TakeSkillOffBar`). A skill taken or pushed off stays learned and is kept off
  (`SkillBarLayout.Off`, stored as `skill_bars_off` beside `skill_bars`): it never comes back by itself, nor does a skill that was waiting for a free slot, until the player
  drags it back from the panel; a newly learned skill still lands by itself. The bar never holds a skill twice. The autopilot uses only what is on the bar.
  **The bar in the panel** (T-1046, design D-1045): on every screen but a short one the Skills panel draws the bar itself (`SkillBarStrip`: the six slots with their
  skills' icons and numbers, and an **Off the bar** target), so a lifted skill is dropped inside the panel and the panel stays solid: while it is open there
  (`SkillPanel.BarInPanel`) the HUD's drag asks the panel for the slot under the finger (`Hud.SlotUnder`) and for the remove target (`OverRemove`), and the panel's bar
  lights the slot (`SkillPanel.SetDrag`). On a short screen (`KitMetrics.Short`, or where the detail lies over the list) the bar is a row of slots in the detail and a
  lift still turns the panel see-through over the HUD's arc, as above. **Put on bar** is the way without a drag, which every drag must have: a tap on the button arms it
  for the selected skill ("Tap a slot of your bar."; the slots light with a dashed ring), a tap on a slot of the panel's bar calls the same `ClientSession.PlaceSkillOnBar`,
  and a second tap on the button gives up (`BarPlacement`, pure). A tap on **Off the bar** takes the selected skill off (`TakeSkillOffBar`).
- **Pages of the skill bar** (T-1082, D-1067 finding F2: a promoted character has 11 to 15 actives). The bar has `hotbar_slots` (18) slots in pages of
  `hotbar_page_slots` (6, the arc's designed six); the arc shows one page (`HotbarModel.Page`, `PageSize`, `PageCount`; `BarIndex` turns a slot of the page shown
  into a bar index, and every call into the model, the drag, a drop from the Skills panel and a press goes through it). With more than one page the **page
  button** (`SkillArc.Page`, the HUD's chip as Menu and Bag, 48 dp; 44 short) sits under the outer ring's first slot along the bottom edge, as near the thumb as
  slot 4 (where that has no room: above the arc at the screen's edge; else left of the arc). It shows the page's number over a pip per page, the page shown
  filled, and its tooltip says "Skill page 2 of 3. Tap for the next page."; a tap shows the next page, after the last the first, and ends a hold or a drag on a
  slot first. The Skills panel's bar shows the same page, numbered as the bar (7 to 12 on page 2), with the same button after its slots, so a skill from the panel
  goes onto any page. The order of every page is kept per character on the device as before (`skill_bars`, 18 entries; a six-entry bar stored before comes back
  on page 1). A login starts on page 1; the page shown is not stored. The autopilot and auto-battle take page 1, as the six-slot bar was. Chosen over a second
  arc (a third ring, `hotbar_page_slots: 9`): pages keep every slot within slot 4's reach of the Attack button and the D-1045 look, and reach 15 actives; a
  third ring reaches into the middle of the screen, holds 9, and on a short screen makes the arc give way. A shared message line narrower than
  `HudLayout.MinSharedBandDp` (60) makes the arc grow less, as the buttons above it do.
- **The Attack button** (T-1046, design D-1045; `Hud.OnAttack`, `client/Core/Ui/Hud/HudRules.cs` `NearestTarget`). The large button in the bottom right corner sends the
  usual `attack` intent on the current target if it lives (`ClientSession.Attack`: what a tap on it sends while no skill waits; a waiting skill stops waiting). With no
  target it picks the nearest living monster on the screen by the positions the client has (of two as near, the lower id; "on the screen" is the camera's answer for the
  entity's point, `Hud.InView`) and sends the same intent; the server decides range, sight and the rest. With nothing to pick it sends nothing and says "Nothing to attack
  here." on the message line, as a refusal. It never picks a player: in a guild war's match an enemy fighter is attacked by a tap, as before.
- **Walking by a held direction** (T-1064). Three inputs give a direction, and one `SteerController` (`client/Core/Input/Steering.cs`, pure, time as a parameter)
  turns it into the `move` a tap sends; no new message, no server change. The direction is one of the 8 grid directions (screen up is north: the camera looks north
  and never turns), snapped by `StickQuantizer` with a dead zone and hysteresis: a held direction stays while the thumb is within 22.5° plus
  `joystick_hysteresis_degrees` (10) of its middle, so a thumb on the line between two does not flicker, and it lets go only below 80% of the dead zone.
  - **The floating stick.** A touch that starts in the stick zone (and not on a control: UI first, as always) puts the ring under the thumb and the knob follows it
    up to the ring's edge; the direction is the knob's offset over the radius (`joystick_dead_zone`, 0.25). The zone is the lower part of the safe area's left
    third, as high as the ring and the margin under it (`HudLayout`, `HudLayoutResult.Stick`): the left column ends above it and the chat strip moved right of it
    (centred where there is room, else beside it with the one shared line). The ring's radius is `joystick_radius_dp` (56 dp, not scaled by the UI size: it is the
    thumb's reach); where the left column needs the room (a short phone at 150%) it gives way in 4 dp steps down to 32 dp. While no thumb holds it a faint ring rests
    in the zone's corner. It is drawn from the kit's own pieces (`ui.slot.ring`, `ui.slot.mask` tinted plum) on the HUD's fast canvas, only when it changes
    (`StickPart`). The stick finger never reaches the tap gestures, so a second finger elsewhere is a tap, not a pinch. **Options** has **Stick on/off** and
    **Stick left/right** (kept on the device in `user://preferences.json` as `joystick` and `stick_right`; the build's defaults are `joystick_enabled`, on, and
    `joystick_swap_sides`, off). Right mirrors the whole HUD (`HudLayout.Mirror`): the stick on the right third, the skill arc and Attack on the left, the ID card
    top right, Menu, Bag and the corner map top left; mirroring keeps every rule of the layout, so the overlap checks hold either way. The two switches make a fifth row of Options; on a screen too short for it the rows scroll inside the panel.
  - **Hold to move.** A lone finger on the ground (outside the zone, not on an entity, no skill waiting for its target tap) held for `hold_move_seconds` (0.2) or
    dragged past the tap distance walks the character toward the finger, following it as it moves; within `hold_dead_zone_cells` (0.6) of the character it
    stands. A finger that lifts while it is still a tap (under the long-press time, within the tap distance) is a tap, exactly as before, and its own `move`
    replaces the walk. A second finger ends the hold (a pinch). A long-press on the ground did nothing and a drag did nothing, so taps, long-presses on
    entities and pinches are unchanged.
  - **WASD** in desktop development builds only: compiled only where the Godot SDK defines `GODOT_PC` (Windows, Linux, macOS; not `GODOT_ANDROID`/`GODOT_IOS`),
    active only when `ScreenProbe.Platform` is `Desktop` and no text field has the keyboard. Opposite keys cancel. A mouse click and hold is the touch hold above.
  - **What is sent.** `SteerAhead` picks the farthest of up to `steer_look_ahead_cells` (3) cells along the direction from where the walk is (the cell the drawn
    walk heads to, `WorldView.SteerFrom`), each step onto a walkable cell and a diagonal cutting no corner (the server's rules), so it never asks for a wall; a
    diagonal that cannot step slides along the wall on its free half. It sends `move` to that cell when the direction changes or the walk is within
    `steer_retarget_cells` (1) of the last cell asked for, and the walk is predicted as a tap's is (T-1063), so it starts on the same frame and a new cell
    continues it with no pause (the step being walked is kept and the walk turns at its cell). Let go, it sends `move` to the cell the drawn walk is heading to
    (`WorldView.PredictStop`: the step being walked is finished and the rest dropped; `MovePrediction.StopAt` keeps the cells it knew, so the server's walk there
    agrees), or to the cell the server walks to or stands on without a prediction: the server's mover keeps the step in progress and stops on that cell. Never
    two orders within `steer_min_interval_seconds` (0.15; at least a tick): an order that comes sooner waits and the newest wins. No tap marker is drawn for a
    held direction.
  - **Rate.** The gateway allows 20 messages a second on average with a burst of 40 (`GatewayOptions`, read only; 50 drops in a row end the session). Walking
    straight at 3.5 cells a second the stick sends one `move` every two cells, under 2 a second; a thumb swung across three directions four times a second sends
    at most one per 0.15 s, 6 to 7 a second (`SteeringTests`). Measured (2026-12-24, Linux, 1280x720 and 1600x720 windowed, integrated Intel UHD GPU, a local
    server on loopback with the easy content copy, a temporary probe feeding `InputEventScreenTouch`/`Drag` and key events through the real input path): a stick
    walk east, north-east and north for 4 s moved every frame at 3.5 cells a second with no frame standing still, 9 orders; let go, it stood 0.73 to 0.79 cells
    from where it was drawn at the release, on the server's cell, 0 corrections; the 4 s wiggle sent 6 orders in each second (24 to 26 in all); the server
    counted 0 rate-limited messages. Frame time with `fps_cap` 30: 33.3 ms on average (max 34.1 ms outside the probe's screenshot frames); uncapped 16.7 ms
    (vsync), max 22.7 ms. Not measured on a phone.

### 7.4 UI
The HUD is built in code (`client/Scene/Hud*.cs`) under one `CanvasLayer`; its rules are pure (`client/Core/Ui/`, tested). Since T-1046 it has the game's own look
(design D-1045, direction A "office stationery", arc layout) and is drawn by **parts** (`client/Scene/HudParts/`) that are not nodes: see **Parts** below.
- **Safe area.** Everything sits inside one root that is placed and sized to the device's safe area (notch, rounded corners, home indicator), so nothing needs its own
  inset. It is recalculated when the viewport resizes and when the OS reports a different safe area (turning the phone over). On a desktop the window is wholly
  safe; `debug_notch` (debug builds only, ignored in a release build) simulates a landscape notch and home indicator, with insets in dp.
- **Touch targets.** Minimum 48 dp (Android and desktop) / 44 pt (iOS), as rules (`TouchTargetRules`) using the screen's density: Android's dp is 1/160 inch and iOS's
  point 1/163 inch, and the stretch from window pixels to canvas units is undone. A desktop monitor never counts below the base density. Every button, slot and field is
  at least the minimum at every UI scale (a small scale never shrinks a target below it); a scripted check measures them.
- **UI scale.** A step setting (`ui_scale_min`/`max`/`step`/`default` in client config: 0.75 to 1.5 in steps of 0.25) the player cycles with the size button (in Options since T-1046: Menu, Options). The choice is
  stored in the engine's per-user storage (`user://preferences.json`, `UserPreferences`; a scripted run uses a file of its own that starts empty, T-710), never in `client_settings.json` and never on the server, and is clamped to the
  range when read. It scales sizes and the font together; it is applied by the HUD itself and does not use the window's content scale, so the camera and picking see no change.
- **Text is never baked into textures.** Every size is dp times the scale; labels wrap rather than cut. A scripted check lays the HUD out for six screen shapes (small
  16:9, 19.5:9, a large phone, an iPhone, two desktop windows) with and without the notch at every UI scale, filled with the longest words, and fails on anything outside
  the safe area, smaller than its text needs, or under the touch minimum.
- **Layout** (T-1046). `HudLayout.Compute` (`client/Core/Ui/Hud/HudLayout.cs`, pure) says where every part is for a screen, a UI scale and what there is to show
  (a party, a risk mode, a boss, a daily track, the corner map); `Hud.Relayout` places the parts, on a layout and when one of those changes, never on a frame with no
  news. Sizes are the design's in dp (`UiSizes`, with its short-screen column for a safe area under 480 dp high) times the UI scale.
  **Top left:** the ID card (262 x 88; 214 x 68 on a short screen, where EXP is a thin line), under it the status row, the risk chip, the party block, the quest
  tracker (a sticky note) and the daily track's chip. **Top centre:** the target frame (280 x 44; the target's name and the share of HP the server sends as a bar
  and a percentage, redrawn when the entity's `HpVersion` moves; never a number) or the boss frame (520 x 84; 300 x 62 short), and under it one column for the
  reconnect banner, the autopilot indicator and staff's announcement. **Top right:** Menu and Bag (54; 48 short) beside the corner map (132; 92 short) with the
  live event's chip under it. **Bottom centre:** the chat strip (the Chat button with the last two lines on a plum band) and one message line above it.
  **Bottom right:** the skill arc (`SkillArcLayout`): Attack (92; 80 short) in the corner, slots 1 to 3 on a ring around it at 0, 45 and 90 degrees and 4 to 6 on a
  second ring at 15, 45 and 75 (60; 50 short); the slot count stays client config (`hotbar_page_slots`, the slots of one page; up to nine are placed, only six are designed;
  T-1082: `hotbar_slots` is every page together, and the page button sits under slot 4).
  The lower left is kept empty for walking: since T-1064 it is the floating stick's zone (§7.3), the chat strip centred right of it, the whole HUD mirrored when
  the player puts the stick on the right. A level-up pulses the ID card for `level_up_flash_seconds`.
  **Where a screen has no room** the design's fallbacks apply, in this order, and a test checks every screen of the matrix (48 x party, risk, boss, track and map on
  or off) for parts lying over each other: the corner map is hidden (the map is in Menu); the arc grows less (on a short screen it stops at 120% and the ID card at
  125%; under the buttons it gives way down to 80%, never under the touch minimum); the tracker and the daily track share one chip (always on a short screen in a
  party or at 150%); the party block is a grid two wide (a short screen), then one line "Party 4/5" (a short screen at 150%), then that line beside the tracker; the
  chat lines, the messages and the announcements share the one line beside the Chat button, from the left edge (a short screen at 150%, and any screen where the
  centred strip would meet the left column or the arc); the risk chip goes under the corner map on a short screen where a 44 dp target clears the arc, else into
  the left column, else it is the mark at the head of the status row it was before the chip existed (T-1023). The live events are marks in the status row
  (T-1015) wherever the corner map has no chip under it.
  The login, death, stop and refusal screens are one full-screen panel whose content stays inside the safe area.
- **Parts** (T-1046, `client/Scene/HudParts/`). A part (`HudPart`: `IdCardPart`, `StatusRowPart`, `TargetFramePart`, `PartyBlockPart`, `TrackerPart`,
  `DailyTrackPart`, `LineChipPart`, `HudButtonPart`, `MinimapFramePart`, `ChatStripPart`, `SkillArcPart`) is not a node. It paints its frames, bars and glyphs from
  the UI atlas onto one of two canvases (`HudCanvas`: one for what changes with the game's state, one for what changes many times a second: cooldown sweeps, a
  cast bar, the phase cue), owns its lines of text (`HudText`: a shaped line drawn by the canvas, with an ellipsis when a name is too long; a number is given its
  natural width and the bar beside it gives up the room) and one touch target (a button that draws nothing). The canvas draws in passes that keep what shares a
  texture together: the atlas's nine-patches, then its sprites, then the pictures (icons, the portrait), then the atlas pieces that lie over them, then the text,
  outlines first, sorted by size. So the whole HUD's chrome is a handful of draw calls (the renderer starts a new one at every change of texture and at every
  change from a nine-patch to a sprite), and a part redraws its canvas only when what it shows changed.
  - **ID card:** the portrait is a still of the player's own character (`LookView`, not turning: it renders once when the character, its gear or its outfit
    changes, never every frame), with the level on it; the name and the job; HP and SP as bars with numbers ("128,450 / 128,450" fits: the bar gives way); EXP
    with its share. A tap opens Stats.
  - **Status row:** up to as many icons as fit the card's width, drawn through the one icon control (`UiIcon.Paint`). A buff has a rounded frame and an arrow up,
    a debuff a frame with cut corners and an arrow down (the bundle's status record says which): shape and mark, never colour alone. Stacks ("×3") and the time
    left under each ("42s", "4m", "on" for a status with no timer). The row is one touch target: it opens the status sheet, which lists every status and live
    event with its name, kind in words, stacks and time left. The bundle has no description of a status, so the sheet shows none.
  - **Boss frame:** for a monster the bundle marks `boss`. A BOSS tag, the name (cut with an ellipsis; the long-press info shows it whole), a tall bar with the
    percentage, a stamp for each phase that has begun ("Phase 2"; the wire's `phase`, nothing for a phase to come), the boss's statuses, and its cast bar while it
    casts (the same casts the bars over the casters draw). When `PhaseBeganCount` moves while the boss is the target, a large stamp lands under the frame for
    1.6 s and fades (`PhaseCue`); a boss that was already in a later phase when it came into view fires none.
  - **Party block:** a row per other member (a crown for the leader, the name, HP and SP, "Fallen" in words with the name struck through, "Away" or the other
    map's name in words). A tap opens the Party panel.
  - **Tracker and daily track:** the tracked quest's name and its first line with the server's counter; the track's name as the server sends it, its points out
    of the most on a bar with a tick at each milestone, and how many are claimed. A tap opens the quest log (the daily track's: on the checklist).
  - **Skill slot:** the icon in a ring, the SP cost at the learned level on a badge under it ("26"; "16 · 22p" when it also costs currency, the letter being the
    first of the bundle's currency name). A cooldown is a dark sweep with the whole seconds, redrawn in 64 steps. Not enough SP (the own SP against the bundle's
    cost) dims the icon and the badge reads "SP 26"; a target beyond the bundle's range (by the positions the client has) dims it under "Too far"; a skill that
    waits for its target has a dashed frame and "Tap a target"; an empty slot is a dashed outline. These are hints: a press is still sent and the server decides.
  - **Menu and Bag:** Bag opens the bag. **Menu** opens the Menu sheet (`MenuSheet`): large tiles with a glyph and a word for Bag, Skills, Quests, Party, Duo,
    Guild, Map, Options, Stats, Outfits, Queue, Modes (the risk modes), Guild war and Chat; a count on Skills and on Stats says unspent points wait there, and
    their sum is on the Menu button. A tile closes the sheet and opens its panel (a second press closes the panel); a panel that has nothing to show opens on its
    own empty state; Map is off while the map has no picture. The footer says the connection ("Online · world · Channel 2") and has **Log out**, apart, in the
    danger style: it asks once more (`ConfirmSheet`) and only "Yes, log out" sends `logout`. The UI size and the corner map's switch are in Options (the sound
    panel). The old ways into a panel from another panel (Party, Guild and Map from Chat; Duo and Queue from Party; Stats from Skills; Outfits and the risk
    modes from the bag; the war from Guild) all still work.
  - **Message line:** one line in the server's words (`MessageLine`): a toast (a tick, a solid outline) for something that happened, a refusal (a warning sign, a
    dashed outline) for an intent the server refused (`UiState.FlashKind`: every `rejected` and every `*_refused` message; `MessageRules`), an announcement on a
    navy band. It replaces the flash line: wherever this document says "the flash line", read the message line. Where the layout shares the line, an
    announcement has it while it shows.
  - **Older entries.** The entries below and in §5, §6 and §9 that place a control by the layout before T-1046 (the Chat button beside the tracker, the corner
    map under Log out, the autopilot indicator stepping aside for the flash line on a cramped screen, the Skills button as the remove target, the events' marks on
    the HP line, a panel "opened from the chat panel" as its only way in) say where it was. What each control does is unchanged; where it is now is in **Layout**
    and **Parts** above. The indicator has its own place under the target frame on every screen and never steps aside.
- **Server select** (T-820, ADR-004 point 8; `client/Core/Accounts/AccountFlow.cs`, `client/Scene/AccountPanel.cs`). Players say **server**, code says **world**. The account screens run
  sign-in → **server select** (`AccountScreen.Worlds`) → character list → creation. The select always shows, even with one world, so players learn it exists.
  - **The list** comes from `GET /account/worlds` (any world answers; the account endpoints always go to the configured address). Each row is the world's name, its status in words (`UiText.WorldStatus`,
    one line per VOCABULARY "World statuses" term: Open, Busy, Full, Closed, Offline; a term this build does not know is "Unknown" and left to the server) and the account's character count there,
    then a mark: "no new characters" on a world closed to new characters, "cannot be entered now" on a `closed` or `offline` one. A row's button is "Choose", "[ Chosen ]" on the chosen world,
    and "Unavailable" (it cannot be pressed, and the row is dimmed) on a `closed` or `offline` world: **such a world is listed but never entered, and the client never offers to create a
    character or to play there, whatever its row says about new characters** (the lead's decision on ADR-002 row 632's question 1). Under the rows: Enter server, Refresh, then the account-wide
    things, Change password, Delete account and Sign out (ADR-004 point 4: they are about the person). An empty list says so and Enter cannot be pressed.
  - **Refresh.** The Refresh button; each return to the select (from the character list, after `bye wrong_world` or `bye replaced`); and, while the select shows, by itself every
    `world_list_refresh_seconds` (client config, 30, at least 5), as its hint line says. The automatic one is quiet: the screen neither waits for it nor says "One moment...", and what the player
    presses meanwhile (Enter, Sign out) is done once it has come, so a tap is never lost. A failed automatic refresh says "Could not reach the server." until one works.
  - **The default choice** is the world last played by this account on this device (a device preference, `user://preferences.json` `last_worlds`, keyed by a hash of the username as the server
    compares it, so the file names no account; written when a character is played), else the world that answered the list, else the first that can be entered; never a `closed` or
    `offline` one. A choice the player made stays across refreshes while it can be entered.
  - **Back.** There is no Back on the select: Sign out is the way out, as it was on the character list. The character list says whose world it is ("Characters on Alderglen") and has
    **Change server** back to the select (Sign out moved to the select). New character shows only where the world takes new characters (else the line "This server takes no new characters
    now."); a creation refused with `world_closed` (closed meanwhile) is said in words on the creation screen. Every character request names the world (`?world=` on the list and a deletion,
    `"world"` in a creation's body).
  - **Playing** connects the game socket to the chosen world's `address` (`AccountFlow.PlayAddress`; null, a single world, is the configured address), checked by `TransportPolicy` exactly as the
    configured address is: in a release build a `ws://` or malformed world address shows the **refusal screen** ("This server's address is not secure (wss://)...") with Back to servers, and no
    request or socket goes there; Enter checks it before the characters are asked for, and `ClientSession.Play` checks it again before the socket opens. A resume goes to the same world's address
    (`ClientSession.PlayUrl` is kept for the whole game). `bye wrong_world` ("That character lives on another server...") goes straight to the select; `bye replaced` (now "Your account is now
    playing on another device or server, so this game has ended.", the cross-world case of ADR-004 point 5 included) waits on its stop screen, whose button is **Back to servers** for an
    account's game, and the select still says why. Every other end of a game goes back to the same world's character list, as before.
  - **No world list.** A server that answers `GET /account/worlds` with 404 and no account error (one from before T-819) is shown as one world, "This server", status Open, with no count; its
    character requests name no world and it is played at the configured address. A single process that answers with one world is just that one row.
  - **Checked** in the `-Run ui` matrix (rows for every status with 20 wide letters each and the marks, and an empty list), and by the `worlds` e2e run (two server processes on one database,
    ADR-002 row 692). **§9:** a frame with the select open allocates nothing: 0 bytes in 240 in-process frames of the session's update and the HUD's refresh in the `ui` run, and 0 bytes in about
    90 whole frames (`Main.Allocations`) of the `worlds` run against live servers. The automatic refresh is one small request per 30 s while the select shows; nothing while playing.
- **Character creation** (T-706, `client/Scene/CreationPanel.cs`, view model `client/Core/Accounts/CharacterCreator.cs`). "New character" in the character list opens it (`AccountScreen.Creation`, a
  screen of the client's own: the server is asked nothing until Create). Left: the turning 3D preview (`LookView`, §7.5.1) and Random; right: the name, then Body, Face, Hairstyle, Skin tone and Hair
  colour in a scroll container, and under it, always in reach, the line about the server's answer, Back and Create. Every option is a button of at least the touch target with its **name**, the colours
  too (a chip of the colour beside "Deep"), and the chosen one is framed and marked `[ Deep ]`, so nothing depends on telling colours apart. An option is as wide as its name and wraps when that is wider than the
  column. The options are the bundle's only, and the server decides: every refusal is said on the line and keeps the choices; Back keeps them too, as does a session that ended by itself; a created character or
  signing out starts over from the defaults. **Switching gender** keeps the colours, and a face or hairstyle the other gender has as well; else it takes the one last chosen for that gender, else its default.
  **Random** draws gender, face, hairstyle and both colours from the injected RNG and keeps the name. The screen has a solid background (the HUD's empty hotbar would show through the panel's veil).
  **Character select** shows a picture of each character (the same `LookView`, still) beside its name and job. Both are in the `-Run ui` matrix with the longest words: 0 problems in 48 combinations each; the server select (T-820) too, with every status and with an empty list.
- **Bag** (T-401, rebuilt on the kit in T-1046 after design D-1045; `client/Scene/InventoryPanel.cs`, its painted parts `BagParts.cs`, view model
  `client/Core/Items/InventoryView.cs`, pure rules `client/Core/Items/BagViews.cs`). The Bag button (top right, while online) and Menu, Bag open a `PanelFrame` titled Bag
  with **Outfits**, the risk mode's button (§6.17: shown once the server has named a mode, wearing its name when there is only one) and Close. **Three columns** where
  each has 300 dp (`BagRules.Columns`: 1280x720 up to 125%):
  - **The doll** (`EquipmentDoll`, one painted control): "WORN · n of 10 slots", a still of the own character with the name and "Lv n · job" under it, and the ten
    "Equipment slots" in the vocabulary's order around it, each with its name under it. The still is the ID card's (§7.4 "Parts": rendered when the look changes), so
    the bag costs no render of its own, open or closed. A worn slot shows the item's icon and its refine mark; an empty slot is a dashed cell (a shape, not a colour).
    A tap on a worn slot **selects** it (ring and tick) and the sheet offers Take off; an empty slot does nothing.
  - **The grid:** kind tabs **All n / Gear n / Supplies n / Materials n / Cards n** from the bundle's item kind (`BagTabs`: ammunition is with the supplies, quest items
    and any kind without a tab are with the materials, so nothing is ever hidden; where five tabs with their counts have no room they are chips without counts, which
    wrap); then the carried entries (never the worn ones: those are on the doll) as a painted `KitGrid` of 62 dp cells (50 on a short screen, never under the touch
    minimum) with the count bottom right, the refine level top left ("+4"), the cannot-trade mark top right (the bundle's `tradeable`), and a ring and tick on the picked
    one. It scrolls (100 entries). Nothing carried: "Your bag is empty" with a help sentence. **The footer** (`BagFooter`, painted) stays: "Bag 19 / 100" (with the
    word **Full** when no entry is free), the weight bar with "1,870 / 4,046", and the money after the coin glyph; while the server's weight state is `burdened` or
    `overweight` the bar is the striped one and the state is written under it ("Heavy: no regeneration", "Too heavy to fight").
  - **The item sheet** (`DetailSheet`): the icon, the name with its refine level ("+4 Rubber Stamp Hammer"), "kind · weapon type · weight n" (for a stack "you
    carry n", for a worn piece "worn"; the weight is the bundle's, §5.4) and who may wear it; **Refine +4 of 7** in words and pips (the highest level is the bundle's
    `refine.max_level`); **Refined by <name>** as a stamp when the entry carries a crafter (T-1022); the stat lines from the bundle at the entry's refine level: for
    a carried piece of gear compared with what is worn in its slot (`ItemCompare`, as in the shop: "ATK 36 ▲ 24 more"), for a worn piece or a card plain
    (`BagSheet.StatLines`); **CARD SLOTS · n** with each slot's card by name or "Empty. A card for the <slot> slot goes here." (what the bundle says fits: a card
    names the slots it goes into); the description; and for an item that cannot be traded the tag and the sentence "Not offered in a trade, a stall or the guild
    storage." **Actions** (pinned, wrapping on a narrow sheet) by kind and whether it is worn (`InventoryView.ActionsFor`): **Use** (an item the bundle marks
    `confirm_use` asks first: the sheet shows what it does and **Use it** / Cancel), **Equip**, **Take off**, **Set card** (the sheet lists the equipment the card
    fits that has a free slot; a tap sends `insert_card`), **Upgrade** (the sheet shows the next refine step from the bundle and, in a service the player's own skill
    opened, that the bonus is added, then **Refine now** / Cancel) and **Drop**. Upgrade is the lit button while a refine service is open (the service opens the
    bag, §6.4.1); without one it stays pressable and a line under the buttons says where upgrading works, naming no place or skill: whether a service is needed is a
    server-only setting (`refine_needs_service`), so the client cannot turn the button off, and the server's refusal goes on the message line. Drop is the danger
    style and asks once (`ConfirmSheet`) for a stack or a refined piece (`BagRules.DropAsks`); one plain item is dropped at once. It sends the whole stack, as before.
  **Two columns** (a short screen, or 125% and up at 1280 wide): the doll is a page of its own; a switch in the title bar ("Worn 8/10" / "Items") turns the page, each
  beside the sheet, and Outfits and the risk mode's button are on the Worn page. On a short screen the doll is the character as a line and the slots as a grid.
  **One column** (under 600 dp of width): the sheet lies over the page while something is picked, with Back. It only sends intents; the server's `inventory_changed`
  redraws it. It redraws only when the view's `Version`, the open service, the character's line or the layout changed, and costs nothing while closed (the `ui` run:
  240 refreshes with nothing changed allocate 0 bytes). The layout check runs it at every screen shape and scale in ten states: gear picked (comparison, pips, card
  slots, the longest crafter), a supply, a worn slot, cannot be traded, empty, full and heavy, the Worn page, the longest refine offer, a card's targets, Drop asking.
- **Skills** (T-502, rebuilt on the kit in T-1046 after design D-1045; `client/Scene/SkillPanel.cs`, its painted parts `SkillPanelParts.cs`, view models
  `client/Core/Skills/SkillBook.cs`, `SkillTreeLayout.cs`, `SkillPanelRules.cs`). Menu, Skills opens a `PanelFrame` titled Skills with **Stats** and Close. **Head line:**
  the job's name, "Job Lv n · Base Lv n" (from the `exp` message) and the unspent points in one badge ("Skill points: 3": yellow while there are some, outlined at 0).
  **The tree** (`SkillTreeView`, laid out by the pure `SkillTreeLayout` from the requirements the bundle states, `SkillRow.Requires`): the own job's skills first, then
  each parent job's under "FROM <job>", nearest parent first. In a section a skill that needs none of the section's skills starts a column; a skill sits one row under
  the deepest skill it needs, in that skill's column when the place is free, else the next free place to the right (past the last column, the first free place below).
  A connector with an arrow head runs from each needed skill to the skill that needs it, dashed while the requirement is not met (a connector that passes a row runs down
  the gutter beside the column, so it crosses no node); a requirement from another job's section draws no line and is named in the detail. **A node** is the icon
  (`UiIcon`), the name (wrapped, never cut), "Lv x/max" with pips, and the state in tags: "Can learn" (filled yellow), "Max", "Passive" (outlined), "Locked" (with a
  dashed frame, a padlock and a grey icon), and for a learned active skill "Bar n" or "Not on bar" (`SkillNodeView`; a test checks every state has words). The selected
  node has a navy ring. The tree scrolls inside its well; the title, the head line, the bar and the actions never do. **Detail** (`DetailSheet`): name, "Lv x / max",
  pips, an Active or Passive tag and the bar tag; the bundle's description; a **Now · Lv x / Next · Lv x+1** table (`SkillCostTable`, drawn by `SkillCostView`) of SP
  cost, the currency a use costs (the row shows only for a skill that has one, named with the bundle's currency) and cooldown in seconds, with the change at the next
  level as an arrow and a signed number; a row the bundle does not state is left out, at level 0 there is no "Now" and at the highest level no "Next" (the numbers are
  the bundle's base values, §5.4: the server charges what it computes); a **Target** line (whom in words · range in cells · cast time or "instant cast"); and one line
  for each requirement, "Needs <skill> Lv n (you have Lv m)", with a padlock and bold red words while it is lacking and a tick when met. **Actions, pinned:** **Learn Lv
  n · uses 1 of p points** sends `learn_skill`; when the client can tell the server would refuse it the button is off and says what to do instead
  (`SkillLearnRules`): "Learn <skill> first" for a missing requirement, "Learn Lv n · needs 1 point" with "No skill points left." at 0 points; at the highest level
  there is no Learn and **Put on bar** is the main button; a passive skill has Learn and the line "Works by itself…" in place of the bar's controls. **Put on bar** and
  the bar drawn in the panel are §7.3's. **Short screen** (`KitMetrics.Short`): the tree is a list in the tree's reading order (rows with the kit's list-row look, the
  rest scroll), the detail is beside it with its header in the scrolling middle and only the actions pinned (a 360 dp phone at scale 1.5 has 172 dp under the title
  bar), and the bar is a row of slots at the touch minimum in the detail. **One column:** where two columns would be under 300 dp each (`KitRules.Columns`: a phone at
  1.25 or 1.5) the detail lies over the list while something is selected, with a Back button. It only sends `learn_skill` and `change_job`, and places skills on the
  bar through `ClientSession`; the new `skills` message redraws it. It redraws when the server's list, the bar's order, the selection, a prompt or the levels change:
  never for a cooldown frame (`SkillBook.JobListVersion` and `BarVersion`, not `Version`). **§9:** the tree, the bar and the table are painted controls (`KitCanvas`), a
  handful of draw calls each plus one for each different icon in view; see the §9 entry. **Cast bars:** one amber bar above any caster in view (the player's own and monsters'), a
  second multimesh next to the HP bars (one draw call, none while nobody casts), filled by the cast time the server sent and closed by `cast_ends`, death or leaving view.
- **Ground zones on the floor** (T-1081; view model `WorldView.Zones` / `client/Core/World/GroundZoneMark.cs`, drawn by `client/Scene/GroundZoneDecals.cs`). Every ground
  zone the server shows (§6.3: never a hidden one) is a flat procedural decal over its square of cells, slightly above the ground and the stall and war tiles: no asset,
  one multimesh with one shader (one draw call, none while no zone is in view; two comparisons a frame then). Its side is a colour **and** a pattern: a foe's zone is
  red-orange with diagonal stripes, a friend's teal and plain. Its time left is the rim, which drains clockwise from the top (from when it armed, or from when it came
  into view for one seen late: the record says what is left, not how long it lasted), the drained part faint. Before it arms its fill is faint and pulses. It fades in
  over 0.4 s, fades out over its last 0.4 s, or at once over 0.4 s when the server says it is gone (spent, its caster left, out of view); a mark whose `zones_gone`
  never comes is dropped 2 s after its end. When a zone first shows, its skill's vfx key plays once at its centre (`CombatFx.OnZoneShown`, half the effect pool, as
  others' fights). A snapshot replaces the set (a zone still in view keeps its mark); another map clears it. Per frame with zones: one pass, no allocation (the view
  model's part is a test; `Sync` writes the multimesh in place). Measured in the running client (Linux, Intel UHD integrated, 1280x720 windowed, Mobile renderer, a
  content copy whose monsters hit for 1 and a Drip Tray that cannot die; `--e2e-tour "before@12,10;zone=monster.drip_tray"`, the tour's new `zone` stop): standing
  by the trays 37 draw calls, then fighting a tray with two puddles drawn 46 avg / 48 peak and 23.2k triangles, the rise being the fight (target frame, HP bars,
  numbers, the puddle's vfx) as much as the decals, which are one multimesh by construction (budget 100). Not run on a phone.
- **Job list** (T-1031; view model `client/Core/Skills/JobChoices.cs`, in `SkillPanel`; T-1046: the rows are painted by `SkillTreeView` with the kit's list-row look, the offer is
  in the detail sheet and the question is a `ConfirmSheet`). Under the skills, as the last section of the same scrolling tree (or list), the heading "CHANGE JOB" and one row for
  every job that follows the player's own in the bundle (`DisplayBundle.ChildJobs`), as many as the data has: it replaced a fixed row of four buttons that hid the rest. A job
  that leads nowhere has no section. **A row** is one touch target (at least the minimum, wrapping, never cut): the job's icon (`icon.*` key from the bundle), its
  name, its state as a tag in words, "Open to you now" or "Not available yet", and under them the bundle's short description. **Order:** the jobs the `skills` message lists as open
  first, then the others; each group in the bundle's order (a job the server opens that the bundle does not list under the current one is still offered, after the other open
  ones). A closed row has the dashed frame, the padlock and the grey icon of a locked skill; the tag says it in words, and the selected row has the navy ring, so nothing is
  told by colour alone. **What a closed row cannot say:** the bundle carries no job requirements and `skills` only the open jobs, so the client does not know whether a level or
  a quest is missing and computes nothing; a refused `change_job` still gets the server's "Skill reasons" words on the flash line. **Choosing** takes three taps, because a job
  change is a big step and the client knows no way back: a tap on a row selects it and shows it in the detail sheet (its line says "… is open to you now. Tap Change job to move to it.", or "… is not
  available yet."; a tap on a skill row or on the same row again clears it); **Change job** asks once more, naming the job and the one left ("Become Customer Service and
  leave Trainee? There may be no way back."), with **Yes, change job** (the danger button, with a glyph) and **Cancel** on a confirmation sheet over the panel (a touch beside it is Cancel); only the confirmation
  sends `change_job` (`JobChangePrompt`). The server's next list
  decides what shows: a selected job that left the list is forgotten, a question about a job that closed is taken back. While jobs are open and none is selected, a
  **Jobs open: n** button in the title bar, beside Stats, scrolls to the list, because the rows can lie below the skill rows. **Checked:** `-Run ui` lays the panel out with 13 rows of the longest
  names and descriptions, open and closed, with the offer and with the question, at every screen, notch and scale (2 x 48 combinations); `-Run jobs` plays it against a server
  on a content copy where levels alone open every job (every row listed closed, then all open in the bundle's order, each scrolled into view, Cancel sends nothing, the
  confirmation changes to the last job); `-Run skills` changes job through the list. **§9:** a row is one touch target that draws nothing, made once and kept; the rows are painted with the tree, only those in view; they redraw only when the server's list or the selection changes (`SkillBook.JobListVersion`, which a cooldown frame does not move);
  see the §9 entry.
- **Stats** (T-503, `client/Scene/StatsPanel.cs`, view model `client/Core/Stats/StatBook.cs`). Opened by a tap on the ID card or with Menu, Stats (T-1046), and as before with the Stats button in the skill panel's header (the stats panel has a Skills button back). It shows the unspent stat points, the six stats as label and `+ (cost)`
  button pairs in a two-column grid (the cost is the server's `next cost`; the button is greyed when the points do not cover it, and the server decides anyway) and the derived stats
  (ATK, MATK, DEF, HIT, FLEE, ASPD, max HP and SP) as one wrapping line, in a scroll container, every button at the touch minimum. It only sends `raise_stat`.
  **Reset items** (the bundle marks them `confirm_use`): Use in the bag first shows what the item does and a "Use it" button; only that sends `use_item`. The server's refusal
  (`reset_in_combat` and so on) appears on the flash line and the item stays. The skill panel redraws on the `skills` message the reset sends.
- **Dialogue** (T-601, `client/Scene/DialoguePanel.cs`, view model `client/Core/Dialogue/DialogueView.cs`). A panel at the bottom of the safe area, so the world stays in view: the speaker's
  portrait (the theme's `portrait.*` texture, else the first letter of the name, §7.7), name and title (from the display bundle), the line, and the choices as buttons of at least the touch
  target (48 dp), in a scroll container; a Close button. It only sends `dialogue_choice` and `dialogue_close`; it closes when the server says `dialogue_ended`. A `service_opened` for `refine`
  opens the bag, where the refine button is (also when the character's own skill opened it, T-1022: the offer then says that the skill's bonus is added, and a selected item that is stamped shows "Refined by <name>" as a line at the top of the bag's scrolling part, since the fixed part has no room on the smallest screen; a trade's entry shows it as a second line); `rejected` `service_required` is said on the flash line.
- **Shop** (T-603, rebuilt on the kit in T-1046 after design D-1045; `client/Scene/ShopPanel.cs`, view models `client/Core/Shop/ShopBook.cs`, `ShopViews.cs`,
  `client/Core/Items/ItemCompare.cs`). Opened by the `shop` message and closed when the server ends the dialogue or the service (the panel follows `Dialogue.Service`; a
  `rejected` `service_required` / `out_of_range` closes it too). **Title bar:** the bundle carries no shop names, so the title is "Shop" with the keeper's name and
  title from the bundle's NPC record beside it ("Kuya Ben, Store Clerk"; left out on a short screen), the balance as a coin amount on both tabs, and Close (which sends
  `dialogue_close`). **Tabs** Buy / Sell. **Buy:** filter chips All n / Supplies / Gear / Other (`ShopFilters`: a client display rule from the item kind the bundle
  carries: consumables and ammunition, equipment, the rest; the chosen chip is filled and has a tick), then the stock as **cards** in a grid (228 x 72 with a 56 dp
  icon, 196 x 56 and 40 on a short screen; as many columns as fit, the cards widening to fill the row): icon, the name wrapped (every card is as high as the longest
  name needs: never cut), the price after the coin glyph, and a red "Short" tag in words when the balance does not cover one. The chosen card has a navy ring and a
  tick. **Sell:** the carried bag as item cells with what the shop pays under each ("15 each"), the count, the refine mark and the cannot-trade mark; a cell the shop
  does not take has a grey icon and "Not bought" under it and cannot be picked; worn gear is not listed. With nothing the shop buys: "Nothing to sell" and a sentence.
  **Sheet** (`DetailSheet`): the item's name, its kind and weapon type or slot ("Weapon · Mace"), who may wear it ("<job names> · from base Lv n", left out for all
  jobs from level 1), the bundle's description, and for equipment **Compared with what you wear: <worn piece with its refine level>** (`ItemCompare`, pure: against
  the piece in the first slot the item takes, naming the slot for a kind with two; one line for the weapon's attack, for each modifier either piece has at its own
  refine level (flat "+1", percent "+5%"), for card slots and for the refine level; each line is the offered value, an arrow and the difference in words: "24 more",
  "3% less", "yours is +2", "same"). The comparison is display only: nothing is decided by it, and cards, set bonuses and job limits are not in it. **How many:** the
  kit's stepper (minus, the number, plus, Max); Max never passes what the balance covers on Buy (`ShopPreview.MaxBuy`, with the shop's limit for one purchase) or the
  carried count on Sell. **Total** and "You have n · m left after" (Sell: "You get n", "p each · m after") are previews from `ShopRules`; the one main button reads
  **Buy n · total** / **Sell n · total** and sends `shop_buy` (item, count) / `shop_sell` (entry, count) only. **Said before the press** (`ShopPreview.BuyHint`),
  where the client can tell: a total the balance does not cover turns Buy off with "You have 440: 310 short."; a full bag (the entry count against the bag's size,
  unless the item is not equipment and the bag already carries some: the rule by which stacks join) turns Buy off with "Bag full: 100 / 100. Sell or store something
  first."; a purchase heavier than the bag carries by the bundle's weights shows "Too heavy to carry. The store decides when you press Buy." and **leaves Buy on**,
  because the weight limit follows stats the client hears of only in the server's next message. **After the press** the server's refusal shows in its words beside the
  button (`ShopBook.Refusal`, from the `rejected` message) and on the HUD's message line, until the player picks something else, changes the count or a trade goes
  through. An NPC shop has no stock counts, so there is no "Sold out" here. **Short screen and one column:** as the skill panel: the header, the comparison, the
  stepper and the totals are in the sheet's scrolling middle and only the button is pinned; where two columns have no room the sheet lies over the list while something
  is picked (the tabs and chips make room for it), with Back. **§9:** the cards, the cells, the chips and the comparison are painted (`KitGrid`, `KitChipBar`,
  `KitCompareView`), and a grid paints only the rows in view. The panel is in the `-Run ui` layout matrix in six states on every screen, notch and scale; `-Run
  dialogue` buys and sells through it against a server.
- **Left column on a small phone** (T-408). On a 360 dp phone at UI scale 1.25 and 1.5 the bars' text lines (level and EXP, HP, SP) stop growing with the scale at 1.0: they are read-outs, not touch targets, and at
  the larger scales their wrapped longest text pushed the tracker into the Skills button. The bars, the tracker and every button still scale. The Skills button is as tall as a button, anchored to the bottom of its
  spacer (it used to fill the spacer, as tall as a wrapped hotbar). `-Run ui` fails when the tracker, long or one-line, lies over the Skills button, the hotbar slots, the bag, size, sound or log out buttons or the target
  frame in any of the 48 combinations of a matrix (panels opened over the tracker are meant to cover it). Device behaviour stays unverified (ADR-002 row 112).
- **Quests** (T-602, `client/Scene/QuestPanel.cs`, view model `client/Core/Quests/QuestBook.cs`). **Tracker:** a compact button under the bars on the top left (13 dp text, the left column's
  width, at least the touch target): the tracked quest's name and, in the corner's two-line cap (`QuestBook.MaxTrackerLines`, T-406), its first objective or held reason with the server's counter (`Defeat Gel Slime 3/5`),
  a longer line trimmed with an ellipsis by the label; the log shows everything; or "Quests" when none is active; the quest
  last accepted or advanced is tracked, and the log's Track button picks another. A tap opens the **quest log**, a panel like the stats panel: active quests with their step text
  (from the bundle), objectives and a held reason, each with Track and Abandon (asks once more before sending `abandon_quest`), then the completed quests. **Markers:** a "!" drawn
  by a billboard shader above every NPC the server marks, gold to offer and green to turn in, one multimesh (one draw call, none when no NPC is marked), rewritten only when the
  markers or the NPCs in view change. The client decides no count, step or completion; quest changes go on the flash line. The bag's first line shows the currency.
- **Wardrobe** (T-708, `client/Scene/WardrobePanel.cs`, view model `client/Core/Outfits/WardrobeBook.cs`). Opened with the Outfits button in the bag's header (the full phone HUD has no room for
  another button; it has a Bag button back), as the stats are opened from the skills. Left: a turning preview (`LookView`) of the own character drawn from **its own view record**, the one everyone else gets (its
  looks, worn gear and shown outfits), so it shows exactly what others see, and the switch that hides every outfit ("Hide outfits" / "Show outfits"). Right, in a scroll container: one row per outfit slot that an
  owned outfit has a piece for on this character's gender, each with "My gear" and one button per such outfit (icon and name); the chosen one is framed and marked `[ Name ]`. Under them a line that says outfits are
  looks only. It sends `set_outfit` only; what is chosen is the server's `wardrobe`, and a refusal goes on the flash line. A new outfit is said on the flash line ("New outfit: ..."). It redraws only when the
  wardrobe or the own character's gender changes; the preview renders every frame only while it is open (it is freed when it closes). It is in the `-Run ui` matrix with the longest words (48 combinations).
- **Daily checklist** (T-1016, §6.14; `client/Core/Tracks/TrackBook.cs`, drawn by `QuestPanel`): the quest log's second page. A button beside Close, named after the track by the
  server (the sample's "DTR"), turns to it and back ("Quests"); it is hidden until the server has sent a track. The page lists the day's points as words and a bar, the tasks with
  a text mark, a row per milestone with a Claim / Claimed / Locked button, and the voucher row, whose button asks once more before it spends one. Every name is the server's; the
  page decides nothing and sends only `track_claim`. The log always opens on its first page.
- **Quest autopilot** (T-605, view model `client/Core/Autopilot/AutopilotModel.cs`, controls in `QuestPanel`, indicator in `Hud`). **Ticks:** each active quest in the log has a tick ("Add to
  autopilot", then "Autopilot: #n" with its place in the run); a tick is this player's own wish, kept only in memory, sent nowhere until Start, and dropped when the quest is completed or abandoned
  or the login ends. **Order:** a ticked quest gets Earlier and Later buttons that swap it one place; not dragging, because a drag inside a scrolling list fights the scroll and needs a precise
  finger on a phone, while a button is a plain 48 dp target and the "#n" stays readable. **Start and Stop** are pinned under the log's title, outside the scroll: Start sends `start_autopilot` (the ticked
  quests in run order, the skill bar's skills in slot order, level 0) and is disabled with nothing ticked, while dead or offline; Stop sends `stop_autopilot` while a run is on. The server still decides;
  every refusal (`rejected` with `intent` `start_autopilot`) goes on the flash line with its reason, naming the quest or skill. **Indicator:** while a run is running or paused, a 48 dp high, at most 260 dp wide button in the
  centre column of the top row, under the target frame (so it lies over nothing and nothing lies over it): "Stop autopilot: hunting" and the quest's name, or "Stop autopilot: paused" and what the player can
  do ("Reach level 10 to go on."), trimmed with an ellipsis; a tap sends `stop_autopilot`. Off shows nothing. A run that ends says why on the flash line (finished, stopped, "you took over", died, bag full ...).
  **Only the server's word:** the state is the last `autopilot` message, reset at a new login and told again after a resume; the client never ends, pauses or restarts a run. It sends no message of its own that
  counts as manual input (the dialogue and shop panels send `dialogue_close` only from their Close buttons); the dialogue a turn-in opens stays down while a run plays, so it cannot cover the indicator or be
  pressed by mistake (a paused run shows it).
- **Auto-battle** (T-811, §6.4.3; the same `AutopilotModel`, quest log and indicator). **Start:** in the quest log, a second row under Start and Stop: **Auto-battle here**, which sends `start_autopilot`
  with no quests, the skill bar as for a quest run and `battle` (the fight choice), and closes the log so the fight is in view; and the **fight choice** ("Fight: Nearby" / "Attackers" / "+ Bosses"), whose tap
  picks the next one, kept in memory only like the ticks. Both 140 x 48 dp; enabled with nothing ticked, disabled while dead or offline. Not on the HUD: the only free place is the indicator's, and at
  scale 1.5 on a 360 dp-tall phone it overlaps the flash line and the hotbar (ADR-002 row 526). **Indicator:** a status without a quest is auto-battle: "Stop auto-battle: fighting" / "returning" / "waiting"
  (or "gathering") over "Around where it started"; a tap sends `stop_autopilot`. Ends and refusals go on the flash line in auto-battle's words ("Auto-battle stopped: your HP is low.", "... you left the area.",
  "... nothing to fight here.", "Auto-battle is switched off here."): a refusal is told as auto-battle's when the last start sent was one. Only the server's word decides what the indicator shows. The new row
  is in the `-Run ui` matrix with the quest log open (longest choice); the HUD gets no new node, so its draw calls and per-frame work are T-605's.
- **Support mode** (T-1097, §6.4.4; the same `AutopilotModel` and indicator). **Start:** in the party panel, **Follow** beside another member on this map who is alive (the row's buttons wrap onto a
  second line where they do not fit) closes the panel and opens the **support sheet** (`SupportPanel`, a kit `PanelFrame`): what the run does now for that member, or what Follow will do; **Heal below**
  (default, 30, 50, 70, 90 %; a tap picks the next, "default" is the server's) and **Assist** on or off (off by default) with a line on what it does; the skill bar's skills as switches, one a line
  ("On: name" / "Off: name" with a check or cross glyph, never colour alone; a long name ends in an ellipsis); then one primary action pinned under the scroll, **Follow (name)** or **Stop following**. An option changed while it runs sends the same
  start again. The choices are kept in memory only. **Indicator:** "Stop support: following" / "healing" / "buffing" / "assisting" over "Following (name)"; a tap sends `stop_autopilot`. Ends and
  refusals go on the flash line in support mode's words ("Support stopped: the leader left the map.", "You can only follow a member of your party."): a refusal is told as support mode's when the last
  start sent was one. The sheet is in the `-Run ui` matrix with the longest name, a full page of the longest skill names and a run going.
- **Short screens at a large scale** (T-811, ADR-002 row 528). Where the safe area is under 260 dp divided by the UI scale (360 dp at 1.5x) the centre column is compact: the autopilot indicator
  is one line at the 48 dp touch minimum and the target's name one line with an ellipsis (the label keeps the whole name; the long-press info shows it). Where that centre column is also under
  120 dp divided by the scale (640x360 dp with a notch at 1.5x) the flash line wraps up to just under the target frame, so the indicator steps aside while the flash area is in use (a flash or
  announcement line, or the chat strip's lines) and comes back when it is free; the run is still stopped by any manual order or by Stop in the quest log. The `-Run ui` matrix checks the
  indicator online, as a real run's status draws it, and offline (no indicator, the reconnecting banner).
- **Where the client's own words live (ADR-002 row 120).** In `client/Core/UiText.cs`: one static class of constants and small formatting functions in English, and nowhere
  else (a test fails on a literal assigned to a text property in `client/Scene`). Why: the refusal and update screens must read even when the bundle, theme or any data
  file is missing or broken, which rules out loading them; the pure core and its tests can use them; a typo or a missing word is a compile error; and the number of
  words is small. Names of game things never come from there; they come from the bundle by `display_key`. Translation later replaces the bodies of these members with
  lookups into a per-language table (the members are the keys, and their parameters the placeholders) without touching any caller. Localisation itself is not built.
- **Budgets (§9).** T-1046, windowed 1280x720 on the starter map: the HUD as a new character sees it (the ID card, Menu, Bag, the corner map, the chat strip,
  six empty slots and Attack) adds **11** draw calls (28 with it, 17 without; the layout before the redesign added 24 plain and 42 with the theme's frames); the
  quiet sample (a target, three statuses, the tracker, the daily track, six skills with icons, a toast) adds **28**; the busy sample (the boss frame with a stamp,
  a status and a cast, a party of five, five statuses, the risk chip, every slot state, a refusal) adds **36** (53 in all; 38 and 57 on an 844x390 window with a
  notch; budget 100); with the Menu sheet open 46 (63 in all), with the status sheet 48. Most of what is left are the icons, one draw call each until they share
  an atlas. The static canvas drew 0 times and the fast one 0 times in 121 quiet frames; the portrait's view rendered in none of them; 240 refreshes of the HUD while
  playing with nothing new allocated 0 bytes (the whole frame path, HUD included: 384 to 1,160 bytes in about 100 frames over six runs; 768 before). The frame cap is 30 fps and the HUD does work only when a version counter changes, plus
  one size comparison per frame and one comparison while no finger is down. See the §9 entry.

- **Chat** (T-901, §10 "Chat"): the Chat button sits beside the quest tracker in the left column (the two share the column's width, so it adds no row), and the last two lines take the
  flash line's place at the bottom while no flash or announcement shows (as T-806's announcements share it; they take no touches). A 640x360 dp phone at UI scale 1.25 and 1.5 has no row to
  spare: the layout check found a strip above the flash line covering the left column's read-outs, and one at the top of the centre column pushing it off the screen. The panel opens at the
  top of the safe area so the on-screen keyboard, which comes up from the bottom, never covers the field being typed in: each frame the keyboard's height changes, the panel is cut to what
  is left (`DisplayServer.VirtualKeyboardGetHeight`). The layout check runs the button in every "playing" combination, the last lines in the flash line's place ("chat lines shown"), and the
  open panel with its longest lines with and without a keyboard taking 60% of the screen's height (the field, Send, the switch and Close must stay above it); nothing of it may lie over
  another part of the HUD.
- **Duo** (T-1019, §6.16; `client/Core/Duo/DuoBook.cs`, `client/Scene/DuoPanel.cs`): the party panel's heading has a **Duo** button, which closes it and opens the duo
  panel (the chat panel's row of Party, Guild, Map and Close has no room for a fifth button on a 640x360 dp phone at 1.5). One panel, three pages chosen in its
  heading (Bond, Card, Find), one scroll area. **Bond**: the partner with the level's name and where it is, the affinity as a bar and as words, today's points
  and whether the two checked in, Check in and Break Bond, and a row per unlock whose button says its state in a word (Go, Revive, Locked, "On when near", or the
  time left); without a bond, what to do, the wait after a broken bond and a name field with Ask. **Break Bond asks once** ("Break the bond with Bo? Affinity is
  lost. Nothing else changes." with "Yes, break it" and "Keep it") and sends nothing before the yes. **Card**: a button per field that moves to the next choice at
  a tap and back to "not said" after the last (no drop-down to open on a phone), Looking for Duo as a switch that says On or Off, the department tags as toggles
  with a text mark (`[x]`), and Save, which is off until something changed; a full card takes no more tags. **Find**: a page of cards (name, the card in one line),
  Ask on each, Back and More. An **ask** comes up as a prompt at the top of the safe area with the seconds left, Team up and No, under a party invite's prompt
  when both wait. Nothing is typed but a name to ask. States are words, never colour alone; every button is at least the touch target at every UI scale (64 dp
  wide, so 48 dp at 0.75); the rows clip long names. The client decides nothing: a button sends an intent and the panel redraws when the server's message arrives.
- **Party** (T-902, §6.9; `PartyPanel`): the panel opens from the chat panel's **Party** button (the HUD's columns have no button to spare on a 640x360 dp phone at 1.5, as the wardrobe opens
  from the bag): the members in party order with the leader's mark, where each is (here, a map's name, fallen, away) and HP and SP bars, Lead and Kick for the leader, a name field with Invite, the
  invite of a player tapped in the world beside it (a tap on another player opens the panel and sends nothing), and Leave in the heading. The **invite prompt** (who asks, seconds left, Join and No) comes up by itself at
  the top of the safe area. Members on this map who are off the screen get a **mark at the screen's edge**, an arrow and the name, pushed in from the edge toward them; since T-812 only those the
  corner minimap does not show (it is hidden, switched off, or the member is outside its square): the minimap says where they are, and an arrow on the same member would say it twice. The layout check runs a full party of
  the longest names with the leader's buttons on every row, the prompt over it and four marks, at every screen, notch and scale.
- **Minimap** (T-812; `MinimapView`, pure rules in `client/Core/Ui/Minimap.cs`). **Corner map:** a square under Log out in the right column, as wide as the column (104 dp times the scale), down to the
  hotbar row with a margin above and below, shown where that leaves at least `minimap_corner_min_dp` (72 dp after the scale); it shows `minimap_corner_cells` (24) cells across around the player, kept
  inside the map (a smaller map is shown whole). While it shows, the flash and announcement lines keep clear of the right column on both sides (they stay centred and wrap in that width). Where it sits,
  as the `ui` matrix prints it: on every phone at 0.75 (78 dp); at 1.0 on 640x360 (99 dp), 780x360 (94 dp; 73 with the notch), 891x411 and the iPhone (104 dp; 102 with the notch); at 1.25 on 891x411
  without the notch (76 dp); on both desktop windows at every scale (78 to 156 dp). Everywhere else (640x360 at 1.0 with the notch, and every phone at 1.5, and at 1.25 except that one) it has no room
  and the full map is the chat panel's **Map** button, beside Party and Guild,
  as the party and guild panels are; the button is there on every layout. A tap on the corner map opens the **full map**: a panel over the safe area with the map's name, "Tap a place to walk there."
  and Close, the whole map as large as fits. A tap on it sends one `move` to the cell (the same intent as a ground tap; a path longer than `movement.max_path_length` is the server's refusal, said on the
  flash line) and closes the map so the walk is in view; never a skill's ground target. No pinch or zoom: the full map already shows the whole map. **Picture:** the theme's `minimap.<map id>`
  texture, made at map export (§5.3); a map without one has no corner map and the Map button is disabled. **Marks**, only what the client already has (hard rule 11): warps and NPC places from the
  display bundle (an NPC the server marks with a quest "!" is gold, or green to turn in: the quest markers it already sends; no objective areas), monsters and other players only while in the area of
  interest, party members on this map (as seen, else where `party_members` says), the player last with its facing. North is up, as the camera looks. Shapes differ as well as colours (ring, square, dot,
  diamond, arrow). **Option:** "Minimap on/off" in the options panel (the Sound button became **Options**), kept in `user://preferences.json` (`minimap`). **Cost (§9):** no camera or viewport: one
  texture rectangle and one triangle array for all the marks (3 draw calls), redrawn only when a mark or the window moved by a pixel; every frame the marks are collected (no allocation) and compared
  (7.9 µs measured); see the §9 entry. The layout check holds the corner map to every other part of the HUD (nothing under it), runs the full map at every screen, notch and scale, and prints where the corner shows.
- **Guild war** (T-1026, §6.19; `client/Core/War/WarBook.cs`, `client/Scene/WarPanel.cs`, `client/Scene/WarMarks.cs`). The guild panel's list begins with
  a **Guild war** button (in the list, not the heading: the heading has no width to spare on the smallest screen); it closes the guild panel and opens the
  **war panel**, in the queue panel's style: a line that says whose guild the character fights for and whether it may sign it up, then a row per war: its
  name, where it stands with the time counted by the second, the guild's own part in the event marks' gold, and **one button** whose words say what it does
  now (Sign up or Withdraw for the leader during the sign-up, Join while the guild's match runs, Leave inside it; none when there is nothing to do). The
  panel asks the server again every 4 s while open. Inside a match the **score line** is at the top of the safe area, under a party invite's and a duo
  ask's prompt: both scores with each team's name and shape, the score that wins, the time left, and a letter and the holder's shape for each capture point
  ("!" when both teams stand in it); it takes no touch, so taps under it reach the world. When the match ends the **result** takes the line's place, with
  what was paid and OK. **Colour-blind players**: a team is never a colour alone. In words it is "Blue ●" and "Orange ■" (nobody: "○"); in the world
  `WarMarks` draws, from one shader, a round blue mark and a square orange mark over the fighters of the match (one multimesh, at most 64 instances), and
  paints the map's `capture` and `team_base` zones on the ground from the bundle's zones (one multimesh, at most 256 tiles): a base in its team's colour and
  shape, a capture point in its holder's, a grey ring while nobody holds it. A tap on a fighter of the other team asks to attack it, as a tap on a monster
  does; inside a match a skill that waits for its target takes a fighter too. Empty and loading states: "Asking how the wars stand..." until the server
  answers, "No guild war is planned." when the content has none, "You are in no guild. Wars are fought by guilds." without a guild (the rows still show, with
  no button). Off line the panel closes and the score line hides.
- **Channels** (T-1025, §5.3.3; `client/Core/Channels/ChannelBook.cs`, `client/Scene/MapChannelPanel.cs`): on a map with channels only. The HUD's
  connection line reads "Channel 2" where it reads "Online" on other maps. The full map's heading has a **channel button** beside the map's name (its text
  is the channel; clipped to the button, so it never widens the heading); it closes the map and opens the **channel list**, in the queue panel's style: a
  line with the own channel and the seconds until the next switch, then a row per open channel: its name, "41 / 60 players", who of the party and whether
  the duo partner is there (words, in the event marks' gold), and **Switch**, or "You are here" or "Full" in the button's place. The list asks the server
  again every 4 s while open and closes when the character leaves the map. A switch that went through is said on the flash line ("You are on channel 2
  now."), a refusal says its reason there. The client keeps what the server last said and forgets it when a view of another map arrives; it decides nothing.
- **Trade** (T-903, §6.10; `TradePanel`): the **ask prompt** (who asks, seconds left, Trade and No) at the top of the safe area; while a trade is open the **window** fills the safe area: the
  heading (whom with, the state line, Cancel), two columns (what this side gives, each line a button that takes it out, with **Add** opening the bag's tradeable carried entries in the columns'
  place, with a quantity picker for stacks; what the other side gives), and a footer (currency field, Set, Lock or Unlock, Confirm). Both columns are the server's last `trade`; Confirm sends the
  version on the screen. How a trade ended goes on the flash line. The layout check runs both columns full of the longest lines with the longest name and the prompt, and the picker, at every
  screen, notch and scale. It redraws only when the trade's or the bag's version moves.
- **Guild** (T-904, §6.11; `GuildPanel`): opened from the chat panel's **Guild** button beside Party. A heading (the emblem, the name, who is online, Leave, Close); a scroll list with the
  notice (a field and Save for a rank with `edit_notice`) and the members highest rank first (online dot, name, rank, level; **Up**, **Down**, **Kick** and **Lead** only where this character's
  rank may act on that member); a name field with Invite and the tapped player's invite for a rank with `invite`. In no guild: the name field with **Found** and the theme's emblems as toggle
  buttons. The **invite prompt** (who, which guild with its emblem, seconds left, Join and No) at the top of the safe area. The chat switch goes map, whisper, party, guild while in them. The
  target frame shows a guild member's emblem before its name (one texture, no extra draw call beyond the frame's). The leader also has **Ranks** at the top of the list, which opens the rank
  editor (below). The layout check runs the panel with the longest names, rank names and notice,
  every button on every row and the prompt, and the founding form with the picker, at every screen, notch and scale.
- **Storage window** (`StoragePanel`, one window over an `IStorageSource`: the guild's or the account's personal one, T-818; rebuilt on the kit in T-1046 after design
  D-1045 as the bag's sibling; pure rules `client/Core/Storage/StorageViews.cs`). A `PanelFrame` titled Storage (a personal storage names its keeper as the shop
  does) with Close. **Both sides at once:** one row of kind tabs (the bag's, counting both sides) filters two painted grids, "Storage · shared by your characters
  14 / 100" on the left and "Bag 19 / 100" on the right (carried entries that are not worn and are tradeable, by the bundle: the server would refuse the rest).
  **Between them the move controls:** a tap on a cell of either side picks it (`StorageSelection`: a second tap lets go): its icon, name and "in your bag: 14",
  a stepper for a stack (1 to the count, Max; it starts at the whole stack) and the two buttons **Move n to storage** and **Move to bag**, of which only the one
  that applies is lit (`StorageRules.Lit`); with nothing picked a hint says so. Nothing moves on the tap: the press of the lit button sends the same intents as
  before (`storage_deposit` / `storage_withdraw`, or the guild's), and the server decides. **The coins row** under the grids: "In storage n pesos", "In bag n
  pesos", an amount field and **Put in** / **Take out** (1,000,000,000 fits). **Nothing stored:** "Nothing stored yet" and a help sentence in the grid's place.
  **Where two grids have no room** (`StorageRules.BothGrids`: each needs three cells across, and the move controls need the height between the tabs and the coins:
  a short screen above 100%, any screen under about 600 dp of width) one grid shows at a time behind a switch in the title bar ("Bag 19/100" / "Storage 14/100"),
  the move controls are a row under it, and that row, the kind tabs and the coins row scroll together when the screen has no height for them. On a short screen
  with both grids the words are brief ("To storage", "To bag", "n stored", "n in bag", Put, Take), the stepper has no Max, and once an item is picked only its side's
  button shows. **Personal storage** (§6.8.1): it opens by itself when a storage NPC's service sends `storage` and closes when the service ends; **Close** ends the
  dialogue (so the service). No log; every move is offered. A refused move's words stay beside the move buttons until the next move (`StorageBook.Moving`) or the
  next `storage`, and go on the HUD's message line. The layout check runs it full (100 entries a side, the largest currency) with a stack on its way in, empty and
  refused, each with the longest refusal. **§9** (T-818): it redraws only when the storage, the bag or the selection changed (the `ui` run: 240 refreshes with
  nothing changed allocate 0 bytes, and a full redraw's main-thread time is printed); network: one `storage` per open and per landed move, never per tick (100
  entries of the longest ids with four cards: under 25 KB, a test).
- **Guild storage** (T-905, §6.11; `StoragePanel` with the guild's source): the guild panel's **Storage** button (beside Leave). The same window: the caption says
  "Guild storage · shared by your guild n / size". **Rank:** without `storage_deposit` Move to storage stays off, without `storage_items` Move to bag stays off,
  each with the reason in words beside the buttons ("Your guild rank may not take items out."), and Put in and Take out show only with `storage_deposit` and
  `storage_currency`; the server refuses the same. **Log** (only with `storage_log`): a button in the title bar swaps the grids for the newest moves, and "Items"
  swaps back. The layout check runs it full with a stack on its way in, empty, refused and with a rank that may move nothing, and with fifty of the longest log
  lines. While it is open it opens the storage again every 5 s and redraws when a `guild_storage` arrives (T-810, §6.11); a picked stack that changed keeps the
  stepper inside the new count, and one whose stack went is let go.
- **Guild ranks** (T-810, §6.11; `GuildRanksPanel`, draft `Core/Guild/RankDraft`): the leader's. A heading (**Add**, **Save**, Close); the server's answer to Save in words under it ("Ranks
  saved.", or the refusal); a scroll list: a text saying that members stay at their **place** (moving or removing a rank changes what the members at that place are called and may do, those past
  the end go to the last rank, where new members join), then per rank below the leader's its name field with **Up**, **Down** and **Remove** (disabled for the only one), "Place n: m members"
  (who the server would put there on Save), and a box per "Guild permissions" term, wrapping to the width. Nothing is sent before Save; closing drops the draft; a saved answer reads the names
  back as the server cleaned them. The client does not know `guild.max_ranks` or the name length: the server refuses (`invalid_ranks`) and the editor shows it. The layout check runs it with five
  ranks of the longest names, every box ticked and the longest refusal.
  **§9** (T-810): no 3D draw, and both windows redraw only when the guild, storage or bag version moves (no per-frame work while nothing changes; a renewal redraws the storage once per 5 s). The
  `ui` run prints the main-thread time of a redraw of the full storage log and the full editor (ADR-002 row 516). Network: only while the storage window is open, one `guild_storage` per 5 s
  plus one per tick with a change; the largest (50 entries with four cards, 50 log lines, long ids) stays under 5 KB/s at that rate (a test), under half of the 10 KB/s budget.

### 7.5 Characters & equipment
Modular 3D characters. Each body type has one shared rig. Equipment is either:
- **skinned** to that rig (body armor, garment, footgear) — swapped as meshes, or
- **attached** to a named attach point (weapon, shield, headgear) — a bone attachment.

The item's visual asset key points to a manifest entry that says which (§8), so changing
equipment visuals is data only.

**Client** (T-403; pure rules in `client/Core/Theme/Equipment.cs`, tested; drawing in `client/Scene/Theme`). A player's view record carries its weapon type and worn item
ids (T-401); `EntityView.LookVersion` counts their changes.
- *Resolution:* item id → the bundle's `visual` key → the theme chain (§7.7) → an entry with exactly one of `attach` (a bone name) or `skinned` (a rig). A key no
  theme has, an entry with neither or both, or one skinned to another rig than the character's falls back to the theme's missing model (`fallbacks.missing`, else
  the built-in marker), drawn at 0.3 scale on the default point, with one warning per key; an item the bundle gives no visual draws nothing (one warning). Never a crash.
- *Default attach point:* the skeleton's first bone (the rig's root: `hips` on the humanoid). An attached piece whose bone the rig lacks goes there, with one warning
  per model and bone; a character model without a skin takes its pieces as plain meshes on its root.
- *Re-dressing:* the presenter hands the look to the visual when the entity's look changed; the visual's `Wardrobe` does nothing unless the counter moved, and then
  reports only the added and removed items (a multiset: the same accessory twice is two pieces). Only added pieces are loaded. A pooled visual keeps its pieces for
  the next entity and swaps only what differs. A two-handed weapon arrives with the shield already gone in the same change (ADR-002 row 170), so the off hand is empty.
- *One draw call per character (§9):* the body and its pieces are merged into the body's own skinned mesh, per level of detail (`GearMesher`). An attached piece becomes
  part of the skin, weighted fully to its bone, so it follows the bone exactly; a skinned piece keeps its weights, its skin's binds mapped onto the body's. Surfaces whose
  materials differ only in colour (opaque `StandardMaterial3D`, the same shading, and the same image or none) join one surface with the colour baked into the vertex colours. Since T-711 the image is
  told by **content**, not by file: every `.glb` embeds its own copy of a texture, so `ImageIdentity` (pure, `client/Core/Theme`) keys each texture once by a hash of its imported bytes (the
  `.ctex` file, read without touching the GPU; else its pixels), and parts that embed the same atlas merge although each file has its own texture object; the shared material keeps the first copy.
  Vertex colours keep multiplying the texture, so the character's colours still show on textured parts. A material that is see-through, has another texture than the base colour, or whose image
  cannot be read (one warning per texture) keeps a surface of its own, as does every other image: the theme's artist rule is one character atlas (THEMES.md §1.9, checked by `validate --theme`),
  not an atlas built on the phone (why: §1.9); `merge_by_image` off groups by texture object as before, for measuring. A merged character (both levels of detail together) is
  cached by body file, the character's colours and the set of parts in any order (`WornSet`, T-706: face, hairstyle and job pieces are parts too, §7.5.1), so a crowd with the same looks and gear shares one mesh
  and one skin per level. The cache keeps `look_cache_limit` (64) characters, the least recently used go first. A piece without a LOD1 mesh uses its LOD0 at both levels.
- *Loading:* a piece's file loads through the same `ModelStore` as characters (threaded with a renderer, on the main thread headless: ADR-002 row 141); its meshes are
  taken from the scene once and shared by every character wearing it, and the scene is let go. Making merges shares the per-frame instance budget (`instantiate_per_frame`). Since T-222 the merge runs on a worker over arrays read once per source mesh (§7.9); the character keeps its old look until it is done.
- *Preloading* (T-405, ADR-002 row 182): `GearPreload` (pure, `client/Core/Theme`) names the worn-visual models to load ahead of need: the pieces worn by characters on screen first,
  then the equipment in the player's own bag, each path once, at most `gear_preload_limit` (default 16; 0 turns it off). `ThemedEntities.WatchGear` re-plans when a character's look or the
  inventory changes; the models start loading through the same `ModelStore` (the row 141 rule) and, once loaded, their meshes are taken one per frame into the same piece cache that
  `TryDress` reads, so equipping a bag item finds them ready. Memory: preloaded pieces are the same entries worn pieces use, held at most `model_cache_limit` (48) per store (least
  recently used go first; a dressed character keeps its own references), so the preload adds at most 16 small meshes (the placeholder gear is 1–2 KB each; §9's 200 MB install and
  memory budgets are not touched). *Measured* (T-405, `run-e2e.ps1 -Run items -Windowed`, integrated desktop GPU, placeholder pack, 3 runs each): main-thread model work from the press of
  Equip until the weapon is on, 1.6, 1.6 and 3.6 ms without the preload and 0.00 ms with it. The frame that merges the piece into the body mesh is unchanged (about 60–105 ms in both
  modes, at 30 fps), which is the next thing to look at (see the T-405 follow-ups). Not run on a phone (ADR-002 row 112).
- *Clips by weapon type (§7.6):* an animation library may map `<animation id>.<weapon type>` (e.g. `attack.staff`, `idle.staff`) besides the plain id; the weapon's
  clip wins where the library has it, else the generic one. Hit timing is unchanged: T-303's `impact_delay`.
- *Casting and sitting (T-1090):* while an entity's cast bar runs (the `casts` it was told, `EntityView.CastSkill`), its model holds the skill's `animation_id` from
  the display bundle: `cast` loops the library's cast clip, `sit` plays the sit clip and holds its last pose; any other id keeps walking or idling. Hits, the
  released attack and dying play over it as one-shots and the held clip resumes after them (`AnimationDriver`, pure). A library without the clip casts with its
  attack and sits by idling (`AnimClips.NameIn`). An instant skill (no cast bar) tells the client nothing, so only its hit's swing is seen.
- *Measured* (T-403, integrated desktop GPU, 1280x720, `tools/loadtest --bots 70 --fighters 0.7 --spare-slots 3` and `--measure 40`, about 40 players on screen; the
  client's debug-only `--measure-dress <item ids>` draws every player in those items): peak draw calls 75 with no gear, 77 with the real gear (every bot wears its
  starting dagger), 79 with dagger, cap, vest and buckler on everyone (92 with `--fight`, where the player also hunts), so worn pieces cost no draw call; triangles peak 11.8k, 15.4k, 29.5k. Drawn as separate
  nodes (the first version), one weapon each took the crowd peak to 117. None of it has run on a phone (ADR-002 row 112).

### 7.5.1 Character appearance (creation)
Chosen once at character creation; **cosmetic only** (never changes stats or rules).

| Choice | Options (content) | Rendering |
|--------|-------------------|-----------|
| Gender | `male`, `female` — one body type and rig each | Selects the body mesh and rig; equipment visuals exist per gender where the mesh differs |
| Skin tone | A palette of colours | Baked into the vertex colours where the body and face are painted skin (T-706; no extra material) |
| Face | Face variants per gender | A part merged into the body's mesh |
| Hairstyle | Styles per gender, by asset key | Attached to the `head` attach point, merged into the body's mesh |
| Hair colour | A palette of colours | Baked into the hairstyle's vertex colours |

- **Data, not code:** options live in `content/appearance.yaml` (ids and asset keys). The validator checks every asset key and
  that each face and hairstyle fits its gender's rig. A face or hairstyle fits when its model has the body's rig, or has no rig and is attached at `head` in the asset manifest. The options are in the client bundle (§5.4). Headgear can declare that it hides the hair (`hides_hair` in its manifest entry, §8).
- **Server authoritative:** the server checks creation choices against `appearance.yaml` and stores them with the character.
  A modified client cannot pick an option that does not exist.
- **Network:** appearance is a few ids in the view record of a **snapshot / appeared** entry; deltas never repeat it.
- **Client:** the creation screen shows a rotating 3D preview of the choices.

**On the server** (T-705). The ids are `AppearanceRecord { gender, skin, face, hair, hair_color }` (`Game.Shared`).
- **Creation:** `POST /account/characters` takes an optional `"appearance":{"gender":..,"skin":..,"face":..,"hair":..,"hair_color":..}`; every part is optional. `AppearanceRules.Choose` checks each id against
  `appearance.yaml` (the face and hairstyle must belong to the chosen gender; an id of the wrong palette is unknown) and answers a bad one with `invalid_appearance`; nothing is created then, and no name is taken.
  A part left out is the default of the gender chosen. **A request without a gender gets the first term of `Genders` (`male`)**: the vocabulary is code, its order is fixed, and every `appearance.yaml` must offer every
  term, so that gender's own defaults always exist; a content id would make the default depend on the file's key order. An appearance of the wrong type, a repeated or unknown field in it is `invalid_request`.
- **Storage:** five nullable id columns on `characters` (`gender`, `skin_tone_id`, `face_id`, `hairstyle_id`, `hair_color_id`), written in the creation's own transaction. Ids only: no content in the migration.
  A NULL part means "the content's default": characters that existed before T-705 have all five NULL and show the defaults of the content of the day; a load never writes anything back.
- **Content changes:** at login and in the list, `AppearanceRules.Resolve` shows the default for any stored id the file no longer offers (a removed gender: the default gender and its defaults; a face or hairstyle the
  gender lacks: the gender's default), and logs one warning per character and server run. The row keeps the old id, so putting the option back restores the look.
- **In the world:** `Entity.Appearance` is set once in the spawn initializer (`Gateway.SpawnCharacter`) from the login (`LoginResult.Appearance`; the dev login and a login without a character get
  `NewCharacters.Appearance`, the defaults), is never reassigned, follows warps (the entity object moves) and is read by nothing but the AOI: cosmetic only. A resume keeps the entity, so the looks too.
- **Wire:** an `EntityRecord` of a snapshot or an `appeared` entry for a player has `"appearance":{"gender":"female","skin":"skin.deep","face":"face.female_sly","hair":"hair.female_curls","hair_color":"haircolor.ember"}`
  (about 135 bytes of JSON a player; about 5 after deflate, as the ids repeat). No `ViewFields` flag exists for it and `changed` records never carry it, so a delta cannot repeat it. At the AOI cap of 50 visible
  entities a snapshot of all players grows by at most about 6.7 KB uncompressed, once. If it ever matters, an index into the bundle's lists (5 small numbers, about 20 bytes) is possible because the client checks
  the bundle's content hash in `hello`; the ids stay until measured on a phone. `GET /account/characters` has the same object per character, so a select screen can draw it.
- **Client** (`client/Core`): `EntityView.Appearance` (set at `Reset`), `CharacterRecord.Appearance`, and `AccountApi.Write(CreateCharacterRequest)` write and read the ids as they are; an id the
  bundle does not have is kept as a string and drawn as the default ("Drawing it" below).
- **Outfits** (T-708) are worn cosmetic state that changes, so they do not share fields with the fixed appearance: §7.5.2.

**Drawing it** (T-706; pure rules in `client/Core/Theme/Appearance.cs` and `Recolor.cs`, tested; drawing in `client/Scene/Theme`).
- *Ids to a look:* `AppearanceCatalog` turns the ids and the job (the display key) into a `CharacterLook` through the bundle and the theme chain: the gender's body, the face, the hairstyle, the colours and what the job
  adds. Looks are cached, so equal ones share one object. The visual is pooled by its **body**, and stays hidden until its look is on (a pooled one would show the last entity's face for some frames).
- *Fallbacks* (§7.7; each logged once, never a crash): an id the bundle lacks is drawn as the gender's default (an unknown gender as the first one); a face or hairstyle no theme has, or on another rig, as the gender's
  default one, and when that is missing too as the missing model, small, at the default point; a body no theme has means the character is drawn by its job's model, as before T-706. So is a player without ids
  (an older server) and a bundle without options. `draw_appearance` off draws everyone that way, for measuring.
- *Jobs.* Before T-706 a player was its job's model. Now the body, face and hair are the character's own, so a job shows as **what it adds**, data in `content/jobs/*.yaml`: `look.cloth_color` (the body's cloth takes it) and
  `look.pieces` (worn-piece models merged like equipment, each with an optional `gender` and an optional equipment `slot`; equipment worn in that slot is drawn instead of the piece). Why: a job model is a whole
  body with a head, so it cannot keep the chosen face, skin and hair, and a model per job, gender, face and hairstyle is not affordable. A colour needs no art and no draw call and works on every body at once, so it is what
  the template uses (its three jobs have the identity colours of `palette.json`); colour alone is weak for people who cannot tell colours apart and gives no silhouette (ADR-003 point 3), so a fork adds pieces (a hat, a
  tabard, pauldrons). The template ships no such art and lists no pieces. `model_asset_key` stays: it is the fallback body, and since T-711 (ADR-002 row 314) it is not preloaded while looks are drawn and every gender's body is in the theme (`ModelPreload`, with the
  players' kind fallback): the first character drawn by one loads it then, on a worker like any model and hidden until it is in. A job change puts the new job's look on the same body at once. Monsters and NPCs are drawn as before.
- *What is merged* (`DressPlan`), over the body: the face; the hairstyle, unless a worn piece or a drawn job piece has `hides_hair`; the job's pieces whose slot no equipment takes; the worn equipment (§7.5). All in one
  `GearMesher` merge, so a character stays one surface and one draw call (two with the outline).
- *Colours* (`Recolor`): baked into the vertex colours during the merge. A model says what it is painted with per colour role (VOCABULARY "Appearance colour roles") in its manifest entry's `recolor`, else the contract's
  colours (`AppearancePaint`, THEMES.md 1.7): a vertex painted with the first colour of a role's list takes the character's colour, the others in the list keep their relation to the first (a cheek on deep skin is a deep
  cheek). `skin` and `hair` apply to the body and the face, `cloth` to the body. A hairstyle takes the hair colour as a whole, keeping each vertex's relation to its most common colour, unless its entry names its `hair`
  paint (then the rest, a ribbon, stays). Glowing vertices (alpha 0) never change. Equipment and job pieces keep their own colours. A textured surface keeps its texture and has only its vertex colours replaced, so skin
  in an atlas is painted white there and by vertex colour; parts on the same atlas stay one surface (T-711, §7.5).
- *Cache.* The template offers 864 looks (2 x 3 faces x 4 hairstyles x 6 skin tones x 6 hair colours), times the jobs' looks, times gear; a crowd is bounded, the product is not. So the mesher keeps at most
  `look_cache_limit` (64) merged characters, least recently used out first, above the 50 entities a client can see: a crowd of all different characters merges each one once and never thrashes. Characters on screen hold their
  own meshes, and idle pooled ones too (`pool_idle_limit` per body). Placeholder cost about 0.14 MB of video memory a look, so 9 MB at the limit; art at the §9 limits (5k + 2k triangles) is about 0.4 MB a look, 26 MB.
  At most two merges run on workers at once, and making the results shares `instantiate_per_frame` (6), so a crowd of 40 new looks comes in over about half a second with no long frame. Measured: §9 "Looks".
- *Preview and pictures* (`LookView`): `ThemedEntities.Preview` makes a visual of its own from the same models, merges, materials and outline as the world's, in a small world lit by the theme's `scene.environment`, inside a
  `SubViewport`. The creation preview renders while it is open and turns by itself (`preview_turn_degrees`, 30 a second) or by drag (`Turntable`, pure); a picture in the character list renders once, when the character is
  dressed. Hidden, both free the character and shrink their render target. The preview wears the start job's look (the bundle's `start_job`) and no equipment.
- *Outfits (T-708)* join `DressPlan` as parts with a role of their own (§7.5.2).
- *Every equipment slot has an item since T-1041* (`head_mid`, `head_low`, `garment` and `footgear` had none; no engine change: the slots, the bundle's `slots` and the two
  ways of wearing were there). The placeholder pieces are glasses and a mask attached at `head`, a shawl skinned to `spine` and slippers skinned to the legs; `themegen` picks
  their shapes by the palette's `look` (`glasses`, `mask`, `shawl`, `slippers`), as it does for outfits. `run-e2e.ps1 -Run gear` puts the pieces named by `-GearItems` on a new
  character through the bag and takes them off; windowed (1280x720, an integrated desktop GPU, not a phone) the frame was 51 draw calls before and 51 with all four on: the
  pieces merge into the character's one mesh.

### 7.5.2 Outfits (T-708)
Something a character owns and shows in place of its gear. **An outfit only ever changes how a character looks**: it has no modifiers, effects, requirements, price or drop, and cannot have them.
- **Data, not code** (`content/outfits/*.yaml`, `OutfitDef`): `id` (`outfit.*`), `name`, `description`, `icon_asset_key`, `takes_colors` (colour roles, VOCABULARY "Appearance colour roles") and `pieces`
  (`slot`, an "Outfit slots" term; `model_asset_key`; optional `gender`). The slots it covers are the ones that have a piece; a slot has one piece for everyone or at most one per gender. The loader knows no
  other field, so `modifiers`, `effects`, `buy_price` or a drop table in an outfit file is a load error, and no item, shop or drop table can name an `outfit.*` id (the reference rule says it is not an item).
  `validate` checks the terms, that pieces are `model.*` keys of the manifest, and (`validate --theme`) that they are worn pieces (`attach` or `skinned`), and warns when an outfit takes a colour none of its
  pieces is painted with. The template has two placeholder outfits from `themegen`, the Harvest Garland (a wreath and a sash) and the Rain Cloak (a hood that hides the hair, a coat cut per gender that takes
  the job's cloth colour, a cape). The first quest (First Hunt) gives both, so every character has a wardrobe early; a character that completed it before T-708 has none.
- **Slots** (VOCABULARY "Outfit slots") are a set of their own and vocabulary, not data: which equipment slots one covers is part of drawing a character, the client and the server must agree on the words,
  and the set is small and fixed. `head` covers `head_top`; `face` `head_mid` and `head_low`; `body`; `back` the garment; `feet` the footgear. **Nothing covers the weapon and the shield**: what a character
  fights with stays readable (and its weapon-type clips stay right), and an accessory has no look.
- **Owning** (`ProgressionState.Wardrobe`, `WardrobeState`): a set of ids, each once, saved with the character in T-702's transaction (`character_outfits`, §3). **The one primitive** is
  `WardrobeRules.Grant`: the reward type `outfit` uses it when a quest's rewards are paid (owed like its other rewards until then, so nothing is lost or given twice), and the server intent `GrantOutfit` uses it
  for whatever grants outfits elsewhere (T-709's store). Granting what is owned does nothing. Outfits belong to the **character**, not the account, as everything else that is saved: a deleted character's
  outfits go with it (soft-deleted with it, erased with the account). T-709 must therefore keep its purchases per account and deliver each to a character (and again, to another, after a deletion, as its
  restore rule says); the grant is idempotent, so delivering twice is harmless.
- **Content changes:** an owned or chosen id the content has lost is kept and ignored (not told, not drawn), like a look (T-705), and comes back with the content; the load notes it.
- **Choosing** (`OutfitSystem`, `set_outfit`): one intent sets what shows in a slot (an outfit, or nothing), or turns the switch that hides every outfit (the choices stay). The server checks, in order:
  the slot, that the outfit exists, that it is owned, that it has a piece for the slot, and one for the character's gender, and answers a refusal with an "Outfit reasons" term. Looks only, so it works in a
  fight and while dead; the session's rate limit is the only limit. A choice survives a save and a reconnect (it is part of the saved state, and a resume keeps the entity).
- **Others see it:** `Entity.Outfit` (an immutable `OutfitLook`, set by the outfit system and read only by the AOI) is the record field `outfit` (`{"head":"outfit.x"}`, left out when none shows) of a
  snapshot and an `appeared` entry, and a change has its own `ViewFields.Outfit` flag: the change record carries the whole field once (`{}` when it goes). Not the job change's way (the display key), because
  outfits are several ids and change apart from the job. Measured on the wire (`GatewayOutfitTests`): a player's record grows by 38 bytes with one outfit and 97 with three slots (from 313 for a snapshot of one
  record with looks and a weapon); a change is an 85-byte delta, once, to each observer. Hidden outfits send nothing.
- **Drawing** (`DressPlan`, `AppearanceCatalog.ResolveOutfit`): an outfit's pieces are parts of the one merged mesh (`PartRole.Outfit`), the gender's piece for each shown slot. In the drawing only they take
  the place of the worn equipment whose slots they cover (an item that fits several slots gives way when any of them is covered: the record does not say which it is worn in) and of the job's pieces of those
  slots; `hides_hair` counts for what is drawn (a hood hides the hair; a wreath over a cap that hides it lets it show). A piece takes the colours its outfit names through its `recolor` or the contract's paint,
  and is part of the `WornSet` key with them. Same merge, same cache, still one surface and one draw call. An outfit the bundle lacks, or with no piece for the slot and gender, is left out (one warning) and the
  gear shows. Measured: §9 "Outfits".
- **A status's outfit** (T-1017, §6.15): `StatusDef.shown_outfit` lays an outfit over the choices while the status lasts, by the same shown rule and in the same `outfit` field, whether or not it is owned
  and even while outfits are hidden. Still looks only, and never written to the wardrobe.

### 7.6 Animation
Animation ids (VOCABULARY) are shared by every model on the same rig. Server events
(`attack`, `cast`, `hit`, `die`) map to animation ids. The client may delay a damage number to
the impact frame, but that is visual only — outcomes are already decided by the server.

**Hit timing (T-303).** A delta's `hits` go to `WorldView.Combat` (`CombatTimeline`, pure and tested). A hit received at view time `t` swings the attacker at
`t + render delay` (the moment the attacker's movement reaches the same cell on screen, so a swing never shows before it is in range) and **lands** at the swing
plus the attacker's impact delay: `impact_delay` on its model's manifest entry, else its animation library's (per rig), else the client default (`impact_delay_seconds`,
0.2 s), clamped to `max_impact_delay_seconds`. At the landing the target plays its hit clip (not on a miss) and `CombatTimeline.Impact` fires once with a `HitImpact`
(attacker, target, amount, hit/crit/miss, dealt/taken/other, world position, time). **That event is the one timing source**: damage numbers, effects and audio (T-305)
subscribe to it. A hit still pending when the clock is more than `stale_hit_seconds` past its moment (a stall, a resume) is dropped, a snapshot (the end of a catch-up,
row 101) clears everything pending, and a delta tick that is not newer than the last is ignored, so old hits are never replayed. A death waits for the last pending
hit on the entity (`EntityView.DeadShown`), then plays the die clip once, holds the last frame, and starts the death effect; an entity that appears already dead lies
down at once. A dead body that leaves view fades out and sinks over `corpse_fade_seconds` before its visual returns to the pool. The player's own death screen is
unchanged (row 102).

**Damage numbers.** `DamageNumberPool` (pure) holds up to `max_damage_numbers` (16) numbers; at the cap the **oldest is dropped** (not merged) and counted. Numbers on
one target within `damage_number_lane_seconds` take different sideways lanes (0, +1, -1, +2, -2, ...). Style = who (dealt by you, taken by you, others) x hit/crit/miss;
a crit is larger with a pop and an accent colour, a miss shows `UiText.MissWord`. `client/Scene/CombatFx.cs` draws them all from one canvas item (outlines, then fills, grouped by font size, so they batch into a few draw calls; T-220) on a canvas layer under the
HUD's, anchored to the world through the camera, sized in dp x UI scale like the HUD, and moves nothing when no number is showing. Digit strings are cached, so a hit
allocates nothing after warm-up.

**Effects.** `effect.hit`, `effect.crit`, `effect.death` and `effect.level_up` (VOCABULARY "Effect names") resolve through `ThemeCatalog.ResolveEffect` (the manifest entry tagged with that name in
each theme layer, then the name chain) to a tiny scene; instances are pooled per scene, at most `max_effects` (10) play at once (the oldest ends early; hits between others use only half of them), and the client pops and
shrinks them (no animation player, no transparency), so each costs one draw call and a few dozen triangles.

**Recipe effects (T-1092, D-1091).** A skill's or status's vfx key whose theme entry is a recipe (THEMES.md §9: family, colours, motif) plays in **one effect
batch**: every sprite of every playing effect is one instance of one multimesh of quads with the theme's 256x256 sprite sheet and one unlit shader (a texel times the
sprite's colour, billboards turned in the vertex shader, flat sprites on the ground), so all of them together are **one draw call** and none while nothing plays
(`client/Scene/FxBatch.cs`). The family players, the pool and the rules are pure and tested (`client/Core/Fx/`): `FxFamilies` writes each effect's sprites for the
frame (at most 16 each), `FxBatchModel` keeps at most `max_effects` (the oldest ends early) and writes one buffer with no allocation after warm-up, `FxDirector`
decides: a skill's hit (the wire names the skill, §10) plays the skill's recipe on landing instead of `effect.hit`; a **bolt** sets off when its hit swings
(`CombatTimeline.Swing`) and lands with it; an **area** plays once per use at its centre (the caster for a self skill, else its first hit) with its edge on the
server's square (Chebyshev, `area_radius` from the bundle) and a small star on each body; a skill that hit nothing (`uses`, §10) plays at its target or cell when
render time reaches it (`CombatTimeline.Used`); a status plays once when it starts on its bearer; `effect.death` plays the theme's death recipe where the body lies.
Others' fights take only half the pool, counted over the batch and the scenes together. Anything on the ground shows its side from the viewer (a player not on the
other war team is a friend; teal plain or red-orange dashed, as the decals). Batch a plays strike, bolt, burst, heal, buff, debuff and death. Batch b adds a
**chain** (one hop per hit of the use, a missed one included, in the order the hits came, which the timeline now keeps: each from the target before, 0.12 s later and thinner), a
**displace** (a line from the attacker, a loop, dust), a **warp** (played on its hit's swing, or on its use, from where the caster stands to where it lands; the
use's cell names the landing), a **summon** (a circle in the summoner's side), the **zone accent** (played when the T-1081 decal shows, over its square in its side,
and never on the zone skill's hit or use as well, so a hidden zone, a trap that never shows a decal, shows nothing when placed: it shows the status it gives
when sprung; T-1105: the server does not send that use at all, to anybody, by the zones' own rule (§6.3: a hidden zone reaches no client, not even its caster's
side), so a modified client cannot draw the trap either: a skill whose effects placed a `hidden` zone of its caster's (`SkillUsed.PlacedHiddenZone`, set by
combat from the zone's `hidden` flag) is no `uses` entry, and its hits that tick keep their damage but name no skill), and the start of an **aura** (its edge grows to the square of the status's `aura_radius`), a **control** and a
**shield**. An aura status whose recipe is of the aura family keeps its **ring** on the ground while its bearer has it: the rim of the server's square in the
bearer's side look, one more instance of the ground-zone multimesh (`GroundZoneDecals`, `AuraRings`: one ring per character, the widest, at most 16), so no draw
call of its own. Lines (a chain's zig-zag, a pull's cable, a dash's streak) are **beams** in the effect batch, so they need no ribbon pass. Batch c: a status whose
recipe has a `lasting` place keeps its **lasting look** on its bearer while it lasts, after its start (VOCABULARY "Lasting look": a control's motifs circle over the
head, a root's coil at the feet, a shield's faint bubble round the body, a cheat-death ring over the head), drawn in the same batch behind the one-shots (room for
8 more looks of at most 4 sprites, so still one draw call). `LastingLooks` picks them in one pass over the entities a frame: **one per place** per character (a
control before a shield) and **at most 8 on screen**, the own first, then the target, the party and the nearest; nothing is drawn while no lasting status is in
view; a look kept off for under 1 s goes on where it was. Aura rings stay outside the cap (D-1091 rule 6) but a rooted bearer shows its root, not its ring.
**One start per body:** a skill's look of a status kind on a body and the start of a status on it within 1 s never both play when both are good or both bad
(`FxDirector`; the status comes first on the wire); an area's reach always plays. The single status dot of T-501 became **pips** (`StatusPips`, still one multimesh and one draw call): a
diamond for a control, a triangle down for a debuff, up for a buff, one per stack up to 5, at most 7 a head. **Reduced effects** (Options, kept on the device,
`UserPreferences.ReducedEffects`): only the own character's lasting looks and aura ring, and no zone accents. All of it is display: the server decides every status and sends no
more for it (no `Net/**` change).

### 7.7 Theme mounting
`themes/<theme>` is mounted into the Godot project at `res://themes/<theme>` (a directory junction in dev, made by `client/mount-themes.ps1`; copied and packed at export).
Downloading themes after install is a non-goal. The active theme is the client setting `theme` (default `default`). A theme may be **partial**: lookups search the active
theme, then `default`, so a theme contains only what it changes.

**UI art** (T-1046, THEMES.md §6). The game's own theme `office` holds the UI atlas: one image whose pieces are the `ui.*` asset keys (`UiKeys`: frames as
nine-patches, sprites, one-colour glyphs), each an entry of the manifest with a `region`; `validate` checks every region lies inside its image (`theme.atlas`).
`UiSkin` (`client/Scene/Kit/`) draws a piece by key at the UI scale and builds two engine themes: `UiSkin.Theme` on the HUD's root (text drawn over the world:
cream with a plum edge) and `UiSkin.PaperTheme` on every paper or cream surface (ink). A theme without a `ui.*` key (`default`, `test`) is drawn with flat boxes
in the same colours, built in code: never an error. Code holds keys, never paths (hard rule 3).

**Icons** (T-1061, THEMES.md §6.4). The game's icons (design D-1047, style A) are SVG drawings in `tools/themegen/icons/`, one per `icon.*` key, painted and
packed by `tools/themegen` into atlas pages of `office` (96 px cells, up to 100 a 1024 page); the plate of each icon is a template chosen from the content (item
kind and equipment slot, active or passive skill in its job's cloth colour, buff or debuff frame, the job's crest). All 223 keys are drawn; nothing comes from
`default`. `UiSkin.Icon` gives a paged icon as its piece of the page and the painters draw it from the page, so the icons of one page in view are one draw call;
a status icon carries its own frame (`UiSkin.IconHasPlate`). The HUD ID card shows the job's emblem, 20 dp, before the name. Memory: three pages, about 10 MB
uncompressed (estimated from the image sizes, not measured on a phone), within §9's 1 GB; draw calls measured in THEMES.md §6.4 (none added).

**The asset plan** (T-1085, THEMES.md §8). `themes/office/asset-plan.yaml` has one row per model, scene, animation clip, effect, sound and music key the content
uses (route: Meshy, ElevenLabs, hand, code, CC0; status: needs_design to in_game). `validate --theme office` and `AssetPlanTests` fail on a key without a row, so new
content cannot pass with its art unplanned; `validate --theme office --assets` prints the work list. A development file: the client never reads it and it is not exported.

**Entity visuals** (T-207; a player with looks is drawn on its own body instead of its job's model, §7.5.1): `display_key` -> the bundle's model key (a job's `model`, a monster's or NPC's `model`, an item's `ground`) -> the theme's file -> a pooled scene
instance. The pure part (`client/Core/Theme`: manifest parser, `ThemeCatalog` fallback chain) is tested; `client/Scene/Theme` loads and shows. Model contract: faces -Z (north at
yaw 0), origin on the ground, meshes named `Body_LOD0` and optionally `Body_LOD1` (one material); a rigged model has `Armature/Skeleton3D`, and its clips live in the `anim.*`
library file on the same skeleton. Animation follows the view model: idle, walk, dead, and one-shot attack and hit when a delta's `hits` name the entity (delayed by the render
delay so they line up with movement). The nearest 8 animated characters draw at LOD0, the rest at LOD1; the nearest 40 animate every frame, the rest every 4th (`lod0_count`,
`full_rate_animated_count`, `reduced_animation_divisor`). Loading is threaded and the bundle's models start loading at start; at most `instantiate_per_frame` (6) instances are made
per frame, so a warp spreads over a few frames. With no renderer (the headless display server, which uses Godot's dummy renderer) everything loads on the main thread instead: that renderer's mesh allocator is not
thread-safe, and creating meshes from several threads there corrupts memory and crashes the process (T-218, `ModelLoading`). Any new threaded resource loading must follow the same
rule. Memory is bounded: `model_cache_limit` (48) loaded scenes (least recently used, never one in use) and `pool_idle_limit` (12) idle
instances per model.

### 7.8 Audio
Every sound is an **asset key** resolved by the theme (§8), so replacing a sound never touches code or content.

- **Content names sounds by key, all optional:** skills (`sfx_asset_key`), monsters (`sounds.aggro|hit|die`), items (`use_sfx`, `equip_sfx`),
  maps (`music_asset_key`, `ambience_asset_key`). Weapon swing and impact sounds are not content fields: weapon types are vocabulary, so
  they are theme defaults (`weapon.<weapon_type>.swing|impact`). A missing key is not an error: the client falls back (below).
- **Fallback order** (`AudioResolver` in `Game.Shared/Audio`, shared by the client and the tests): the key content names → the
  theme's `audio.defaults` entry for the category → silence. Events have no content key: `audio.events` → silence.
- **Fallbacks live in the theme:** the manifest's `audio.defaults` gives a category default (e.g. any monster's death sound,
  any weapon impact), so a theme can sound complete with a handful of files and get more specific over time.
- **Game events without content** (level up, quest complete, item pickup, UI tap, warp) map to keys in the manifest's
  `audio.events` table, keyed by `EventNames` terms. A theme re-sounds them by editing one table.
- **Variations and mix are theme data:** a sound entry may list several files (one picked at random), a volume, a pitch range,
  and a bus (`music`, `sfx`, `ui`, `ambient`). Bus volumes are player settings.
- **Playback:** music crossfades on map change; sound effects play from a pool with a voice cap and per-key cooldown so 30 hits in one
  tick don't stack; sounds far outside the camera are skipped. On mobile the client pauses audio in the background, follows the iOS
  silent switch for effects, and gives up audio focus on Android when another app plays.
- **Client implementation** (T-305): the pure rules are in `client/Core/Audio` (tested without the engine), the players and buses in `client/Scene/Audio`.
  - *Resolution:* every request goes through `AudioResolver` and the theme chain (`SoundCatalog`: active theme, then `default`; a key counts as found when an entry lists it
    and a file exists). The order is the content key, then the category default, then silence with one warning per key. A variation is picked at random from `files`
    with the injected `IRandom`, with the entry's `volume_db`, a random pitch from its range, and its bus. Loading is always on the main thread (§7.7: the headless dummy renderer).
  - *Voices (§9, client config `audio_*`):* 24 players made at start, no allocation per sound after warm-up. A per-key cooldown (0.08 s) comes first, then a free voice,
    then stealing: lowest priority, then oldest; a sound is never cut for a less important one (priorities: interface and events > own actions > ordinary > other
    characters' combat). Sounds further than `audio_cull_distance` (30 world units) from the camera focus are skipped; interface sounds and events have no place and are not.
  - *Music and ambience:* one `CrossfadeChannel` each with two players, an equal-power fade of `audio_crossfade_seconds` (2 s), started on every map load, a warp included.
    A map without music fades the old one out. OGG is decoded as it plays, from the compressed bytes in memory (Godot does not read OGG from disk while playing); only the
    streams in use are kept.
  - *Effects memory:* each loaded effect is charged its decoded size (length × 44.1 kHz × 2 channels × 2 bytes, an upper bound) to a `SoundBudget`; over `audio_effects_budget_mb`
    (48) the least recently used are let go.
  - *Buses and settings:* `music`, `sfx`, `ui`, `ambient` (`default_bus_layout.tres`). The player's volume per bus and the mute switch live in `UserPreferences` and are set in
    the HUD's Sound panel; the engine's bus volume is their decibel value.
  - *What plays when:* map music and ambience on load; a monster's aggro sound the first time it hits anyone (the wire has no aggro message); hit and die sounds from the bundle's
    `sounds` or the defaults; a weapon's swing and impact from `weapon.<type>.swing|impact`, on the same moments as the combat visuals (`IImpactSource`: swing = the attack clip
    starts, impact = the hit lands, from T-303's `CombatTimeline.Impact` through `CombatImpactSource`); level up from `audio.events`; the interface tap on HUD
    buttons. A player swings with the weapon type its view record says (`weapon`, T-401). Own `inventory_changed` messages call the hooks: `picked_up` ->
    `OnItemAcquired` (the `ItemAcquired` event sound), `used` -> `OnItemUsed`, `equipped` -> `OnItemEquipped` (the item's sound key, else the category default).
  - *Debug trace:* client setting `audio_trace` (`--set audio_trace=1`, or `run-e2e.ps1 -AudioTrace`) logs one `[audio]` line per play, skip (with the reason), steal, crossfade, bus change and pause.
  - *Phone:* the pause in the background is the engine's pause notification and is pure state (`AppAudioState`, which also freezes the audio clock). **Godot 4.7.2 cannot do from C#:**
    the iOS silent switch (it has no API for reading it; making effects follow it while music does not needs native code that sets the audio session category and reads the switch)
    and Android audio focus (the engine never requests it; it needs a small Android plugin calling `AudioManager`). `PlatformAudio` reads an engine singleton `GameAudioPlatform`
    (`is_silent_switch_on()`, `has_audio_focus()`) if a plugin provides one; none exists yet. None of it has run on a device (ADR-002 row 112).
- **Validated at load** (`validate`, the `audio` rule): every sound key used by content, defaults or events exists in the manifest with the right
  prefix (`sfx.` for monster, item, skill, default and event sounds; `music.`, `ambience.` for maps); categories, weapon types, events and buses
  are known terms; `volume_db` is within -60 to 12; `pitch` is `[min, max]` with 0 < min ≤ max; `files` is not empty and every file ends in `.ogg`.
  The manifest is theme data and is **not** in the client bundle; the bundle carries only the content's sound keys.
- **Made by a tool, with a licence record** (T-813): `tools/soundgen` makes takes from the theme's sound sheet (a local model, a hosted API or a placeholder synthesizer), post-processes them to
  OGG Vorbis at 44.1 kHz within per-file budgets and 8 MB a theme, and copies the chosen ones into the theme. `validate`'s theme check fails an audio file without a line in
  `audio/licences.json` (THEMES.md §1.11, §5).

### 7.9 Look: storybook toon (ADR-003)
T-222 draws ADR-003's storybook toon in the Mobile renderer. Pure parts in `client/Core/Theme/RenderLook.cs` (tested), drawing in `client/Scene/Theme/ToonLook.cs`.
- **From the theme.** Three render roles (VOCABULARY "Render roles"): a manifest entry tagged `"render": "toon"` (`mat.toon`, a `ShaderMaterial`), `"outline"` (`mat.outline`) and
  `"environment"` (`scene.environment`), resolved through the theme chain (`RenderPlan`). A chain without a role draws that part as before T-222, with **one** warning naming
  what is missing. The setting `toon_shading` (default on) switches the whole look off, for measuring and as a fallback for weak phones.
- **Toon material.** Three cel steps (shadow, mid, lit) from one directional light, in `light()` (`toon_light.gdshaderinc`, shared with the map ground so terrain uses the same
  ramp); the shadow map folds into the steps; the flat ambient lights the shadow step; no specular. `ToonLook` gives every surface of a model, worn piece and map mesh whose
  material is an untextured or textured opaque `BaseMaterial3D` a toon material with the same colour and texture (a surface override; identical looks share one material),
  so a dressed character is still one surface. Unshaded, transparent and shader materials are left alone. Vertex colours always count: glTF's `COLOR_0` multiplies the
  base colour, which Godot's importer leaves off, and the placeholders keep their palette colours there. A vertex with alpha 0 glows: drawn unlit at its full colour.
- **Outlines.** An inverted hull: the theme's outline material as the `material_overlay` of a character, monster, NPC or ground item that is alive, within
  `outline_distance_cells` (10) of the camera target, and among the nearest `outline_max_count` (6) of those (`OutlinePlanner`, planned with the levels of detail).
  Never on terrain or props. Each vertex moves out along its outline direction (the `TANGENT` the generated models carry: the normal averaged over the vertices at the
  same place, so the hull stays closed at hard edges; `GearMesher` carries it through the merge), by `width_px` pixels of a 720-pixel-high view. A dressed character
  with its outline is one surface and one overlay: at most 2 draw calls.
- **World.** `scene.environment` holds a sky shader (a soft gradient; at the 50° camera mostly its lower half shows past the map's edge), a flat ambient (colour, not sky),
  depth haze from 17 to 60 units, no tone mapping, and the warm key light with the one shadow (§9: only the player casts). The shadow map is 1024² (project
  setting, also on mobile), orthogonal, 24 units, hard edges.
- **A map's own environment (T-1075, D-1074).** A map scene may bring its own (a `WorldEnvironment` and one key light, at the theme's sun angle): `ToonLook.UseEnvironmentOf`
  takes the theme's environment out of the world before such a scene enters it and puts it back for a map without one, so there is always one environment and one light.
  The game theme's map scenes (`themes/office/maps`, THEMES.md §6.5) all bring one: no sky and a dark background underground and indoors, a sky gradient outdoors.
- **Haze follows the camera (T-1075, #1086).** Haze is authored for the usual camera distance (15). When a camera zone (§7.2) or the player's zoom moves the camera
  further back, the shown environment's haze moves back by the same distance (`HazeRange.Follow`, every frame, changed only when the distance changes), so a boss
  room 27 to 30 units away is never drawn through it; closer than usual it stays where it was authored. `OfficeMapLookTests` checks every environment against every
  camera zone of the content.
- **Placeholders** (`tools/themegen`): the humanoid's head is about a third of its height and its face sits above the head's equator, tipped toward the camera;
  silhouettes differ by headgear (hood, crested helm, pointed hat) and shoulders. Colours come from `themes/<theme>/palette.json` (ADR-003 point 4): each job's two
  colours, monsters two colours from the shared creature list. Rigs, bones, attach points and clip names are unchanged.
- **Skill bar text** (ADR-002 rows 217, 220): a slot shows its number (and the whole seconds of a running cooldown) and the name below; the font is the largest step
  from 13 dp down to 9 dp at which every word fits the slot, so a name wraps only between words (`HotbarText`). The text is set again only when the skill or a whole
  second changes; the sweep moves every frame.
- **Equip frame** (ADR-002 row 223): `GearMesher` merges on a worker; the main thread reads each source mesh's arrays once (worn pieces when they are preloaded) and
  only turns the result into a mesh and a skin. **Retry** (row 225): a worn piece that failed to load is not "present"; the preload tries it again, `piece_load_attempts`
  (3) tries in all, then it is drawn as the missing model for good.
- *Measured:* see §9 "Toon look". None of it has run on a phone (ADR-002 row 112); the shader's cost there is on the T-803 checklist.

## 8. Theming (asset swap)

**The theme contract** (T-224) is [THEMES.md](THEMES.md): what a theme must provide per asset kind (rig and bone names, required clips, scale and facing,
attach points, the §9 budgets per model, how the toon look applies), which of it `validate` checks, manifest **variants**, and `tools/themeimport`, which turns an
art pack into a theme from a mapping file. Forks apply a theme with [FORKING.md](FORKING.md); this template keeps only the generated placeholders.

`themes/<theme>/asset-manifest.json` maps asset keys to files plus metadata:

```json
{
  "model.monster.slime":    { "file": "models/monsters/slime.glb", "rig": "blob", "anims": "anim.blob" },
  "anim.humanoid":          { "file": "anims/humanoid.glb", "rig": "humanoid",
                              "clips": { "idle": "Idle", "walk": "Walk", "attack": "Slash", "die": "Death" } },
  "model.equip.short_blade":{ "file": "models/weapons/short_blade.glb", "attach": "hand_r" },
  "model.equip.leather_vest":{ "file": "models/armor/leather_vest.glb", "skinned": "humanoid" },
  "scene.map.starter_town": { "file": "maps/starter_town.tscn" },
  "icon.item.short_blade":  { "file": "icons/short_blade.png" },
  "sfx.hit.light":          { "file": "audio/hit_light.ogg" }
}
```

**Sound entries** (`sfx.*`, `ambience.*`, `music.*`) take the plain form above or a richer one; every field except the file is optional:

```json
{
  "sfx.weapon.impact.slash": { "files": ["audio/slash_1.ogg", "audio/slash_2.ogg"],
                               "volume_db": -3, "pitch": [0.95, 1.05], "bus": "sfx", "loop": false },
  "ambience.map.starter_meadow": { "file": "audio/meadow_loop.ogg", "loop": true, "bus": "ambient" },
  "audio": {
    "defaults": { "monster.die": "sfx.monster.die.generic", "weapon.dagger.swing": "sfx.weapon.swing.light", "ui.tap": "sfx.ui.tap" },
    "events":   { "LevelUp": "sfx.event.level_up", "QuestCompleted": "sfx.event.quest_complete" }
  }
}
```

`file` or `files` (one is picked at random; not both), `volume_db` (decibels), `pitch` (`[min, max]` scale, picked at random per play), `bus`
(VOCABULARY "Audio buses"; default follows the key prefix), `loop`. `audio.defaults` maps a category (VOCABULARY "Audio default categories") and
`audio.events` maps an `EventNames` term to an `sfx.` key. The `audio` object is not an asset key. Replacing a sound means editing its entry or file.

**Fallback chain** (T-207, `ThemeCatalog`). A key is found when a theme lists it and its file exists. A model that is not found goes to the manifest's `fallbacks` entry for the
entity kind (`player`, `monster`, `npc`, `item`), then `fallbacks.missing` (a visible magenta marker), then a built-in marker: one logged warning per key, never a crash. An entity
whose content names no model uses the kind stand-in silently. `fallbacks` is a table like `audio`, not an asset key.

**Generated placeholder pack** (ADR-002 row 31): `themes/default` holds one real file per manifest key, written by `dotnet run --project tools/themegen` (`-- --check` verifies).
Models are low-poly rigs (five shared rigs) with LOD0 and LOD1 and one material; icons are 64x64 PNG, sounds one silent OGG (until the owner chooses real ones, THEMES.md §5), effects an empty `.tscn`. Map scenes are not generated: they are authored (§5.3).
**Colours** (T-222, ADR-003 point 4): with a `palette.json` in the theme, the model's colours are **vertex colours** taken from the palette (a job's or a creature's identity colours;
gear and other creatures pick two palette colours by a hash of the key) and the material's base colour is white, so the toon material (§7.9) multiplies them and a dressed
character's pieces bake into one surface. Icons and portraits are still a flat colour taken from the key's hash (`KeyColor`). Without a `palette.json` the old behaviour stands: one material
tinted with the colour of the key. The generator also writes the second theme with every hue turned, so a swap is visible. A theme's own art follows its palette file; the game never reads it.
`themes/test` is a partial theme (three models in other colours) used by tests.

Rig names are theme-internal; the validator checks that a model, its animation library and its
skinned equipment use the same rig. Active theme is a config setting.

**Variants** (T-224, THEMES.md §2): an entry with `"variant_of": "<key>"` draws that key's model (looked up through the chain) with an optional `tint` (`#rrggbb`,
multiplied into its materials: one more material per variant), `scale` (0.1–4) and `outline` (`false` or a colour), so one model serves a recolour, an elite or an
alias. It takes the base's file, rig, animations and clips. Only whole models (monsters, NPCs, job models, props) can be variants. The client resolves it in
`ThemeCatalog.TryFind` (pure, tested); `ModelVisual` scales the instance, `ToonLook` makes the tinted material and the outline copy. A tinted variant pools apart from
its base. `default` has one example, `model.monster.gel_slime_elite`.

**Equipment entries** (T-403, §7.5): `"attach": "<bone>"` for a rigid piece, modelled in its bone's space (origin at the bone, facing -Z), or `"skinned": "<rig>"` for a
mesh skinned to that rig in the body's own mesh space; exactly one of the two. An animation library's `clips` may add `<animation id>.<weapon type>` entries (VOCABULARY
"Weapon types"), which a character holding that weapon type plays instead of the generic clip. Equipment should use an untextured or atlas-shared material so it merges
into the character's single draw call. The placeholder pack shows both kinds: weapons, the buckler and the cap are attached, the vest is skinned; the humanoid library
has `attack.dagger`, `idle.staff` and `attack.staff`.

**Appearance fields** (T-706, §7.5.1; THEMES.md 1.7): `"hides_hair": true` on a worn piece hides the hairstyle while it is worn (`default` has one example, `model.equip.leather_cap`); `"recolor": { "skin": ["#f1c7a1",
"#e9a08a"], "cloth": "#efe3c8" }` on a body, face or hairstyle names what it is painted with, per colour role (an empty list: nothing takes that colour). `validate` checks both, warns about a body without its skin
paint (or without cloth paint while a job has a cloth colour) and about a face or hairstyle with a texture of its own, and fails a body that with its largest face and hairstyle is over the §9 character budgets.

**Checked at build time** (T-405, `validate`, `Game.Content/Validation/ThemeCheck.cs`): each `model.equip.*` entry has exactly one of `attach` or `skinned`; an `attach` bone exists in the
rig of every body model of `appearance.yaml` (the bones are read from the glTF skin); a `skinned` rig is one a model of the theme chain declares; every clip suffix is a weapon type;
a theme `.glb` that is a Git LFS pointer is an error ("run `git lfs pull`"); an item's worn visual key with no model file in the theme chain is a warning that names the missing
model the client draws instead. Since T-224 it also checks the theme contract (THEMES.md §1): variants; every model's `Body_LOD0`, one material, textures ≤ 1024², the
triangle budgets (5k/2k for living models, 1k for worn pieces, 2k for props); a rigged model's skin under `Armature`, the shared humanoid bones and its facing (right
hand on +X); a living model's height (0.1–8 units); a library's rig, required clips (idle, walk, attack, hit, die), clip names and tracks; warnings for see-through
materials, missing outline directions and an origin off the ground. The facts are read from the glTF (`Game.Content/Themes`: `GltfFile`, `ModelFacts`), without Godot. Each finding names the manifest file, the key and the reason. **Placeholder weapons** take their shape from the item's `weapon_type`
(`tools/themegen/Weapons.cs`; themegen reads `content/items`, or `--content <dir>`): a dagger is a short blade, a staff stands up, and so on.

| Asset | Format |
|-------|--------|
| Models, rigs, animations | glTF 2.0 binary (`.glb`), authored in Blender |
| Textures | PNG source; imported as VRAM-compressed (ASTC, ETC2 fallback) |
| Map scenes | Godot scenes (`.tscn`) |
| Audio | OGG Vorbis |
| Fonts | TTF / OTF |

Binary assets are stored with Git LFS.

## 9. Mobile budgets

These are requirements, not goals. **Reference devices:** a 2020-era mid-range Android phone
(4 GB RAM, Adreno 610 / Mali-G52 class) and an iPhone 11. T-005 confirms or adjusts these numbers.

| Budget | Value |
|--------|-------|
| Frame rate | 30 fps locked on reference devices; 60 fps option on high-end |
| Draw calls | ≤ 100 in a typical scene |
| Visible triangles | ≤ 150k |
| Character | LOD0 ≤ 5k triangles (the nearest 8 characters), LOD1 ≤ 2k triangles (everyone else); 1 material, ≤ 1024² texture, one atlas image shared by all of a character's parts (THEMES.md §1.9, T-711). Worst case 8 × 5k + 32 × 2k = 104k, leaving ≥ 45k of the 150k for map, props and VFX (ADR-002) |
| Animated characters on screen | 40 at full rate; further ones at reduced animation rate |
| Real-time shadows | Player only by default; off on low settings. One 1024² directional shadow map (4 MB of 32-bit depth, hard edges, 24 units; T-222): one extra draw call (the player) in the shadow pass |
| App memory | ≤ 1 GB |
| Initial install | ≤ 200 MB |
| Network | ≤ 10 KB/s average per client with 50 visible entities |
| Battery | No per-frame work while nothing changes; 30 fps cap in menus |
| Audio | ≤ 24 simultaneous voices; ≤ 48 MB decoded sound effects in memory; music and ambience streamed (proposed — T-803 confirms) |

**Toon look (T-222, §7.9), measured** on an integrated desktop GPU (AMD Radeon), 1280x720 windowed, 30 fps cap, `tools/loadtest --bots 70 --fighters 0.7 --spare-slots 3`
and the client's `--measure 40 --fight` (crowd numbers vary with how many bots stand on screen, so each figure names it):
- *Before* (the plain look and the T-405 placeholders): peak 88 draw calls (29 on screen), triangles peak 12.9k; fully dressed (`--measure-dress` dagger, cap, vest,
  buckler) peak 82, triangles 23.1k; 30.0 fps, worst frame 98 ms.
- *After* (toon, outlines within 10 cells on the nearest 6): peak **97** (37 on screen), triangles peak 57k; fully dressed peak **95** (37 on screen), triangles 83k;
  29.9 fps, worst frame 73–75 ms. The same build with `toon_shading=0`: peak 93 (34 on screen). The new placeholders are rounder (cylinders, domes, eyes), hence
  the triangles; still well inside 150k and the per-model budgets (the pack tests check 8 × LOD0 + 32 × LOD1).
- *Outlines and the counter:* the engine's draw-call monitor did not rise when the scripted run turned three outlines off and on (59 both ways) nor per outlined
  character in a crowd, so Godot's Mobile renderer does not count the overlay pass there. Counting it as one draw each, the worst case is the peak plus
  `outline_max_count` (6): 97 + 6 = 103 at 37 on screen (over §9), 88 + 6 = 94 at the 29 on screen of the before run. That is why the default count is 6 and not 12; a phone measurement
  (T-803) settles it.
- *Equip frame* (`run-e2e.ps1 -Run items -Windowed`): worst frame from the press of Equip until dressed 58.9 ms before (T-405 build), 84.2 ms with the toon models
  and the merge still on the main thread (the re-dress alone 81.9 ms), **35.1 ms** with the merge on a worker (frames 33 ms at the cap; no frame stands out).
- None of it has run on a phone (ADR-002 row 112). The toon shader's cost there, the overlay draw count and the shadow map are on the T-803 checklist.

**Looks (T-706, §7.5.1), measured** on the same machine (AMD Radeon integrated, 1280x720 in a window off the screen, 30 fps cap), `tools/loadtest --bots 70 --fighters 0.7 --spare-slots 3` and the client's
`--measure 36 --measure-looks --measure-dress <dagger, cap, vest, buckler>`: one run on one crowd, 10 s a phase. Bots move between phases, so each peak names how many entities were on screen.

| Phase | Players in view, different looks | Draw calls avg / peak (on screen) | Triangles peak | Worst frame | Putting the looks on | Static / video memory |
|---|---|---|---|---|---|---|
| Before: job models (`draw_appearance=0`) | 34.0, 0 | 88.7 / 104 (42) | 56.1k | 36.1 ms | 0.41 s | 57.1 / 36.4 MB |
| Own looks, all the default | 35.2, 1 | 69.1 / 91 (31) | 66.1k | 35.9 ms | 0.29 s | 57.3 / 36.6 MB |
| All different | 39.4, 38 | 74.3 / 84 (41) | 65.2k | 35.0 ms | 0.46 s, worst frame 34.3 ms; 67 merges, 88 ms of main thread in all | 58.5 / 45.3 MB |
| All different, dressed | 38.5, 38 | 80.7 / 90 (36) | 84.7k | 35.1 ms | 0.77 s, worst frame 73.7 ms | 59.7 / 52.7 MB |

Every player is one surface in every phase, so looks add no draw call (the differences are monsters, drops and effects on screen); 30.0 fps throughout; a face and a hairstyle add about 350 triangles at each level (the
placeholder parts have no LOD1); 64 merged characters cached. The single 73.7 ms frame is 38 characters changing gear at once. Not run on a phone (ADR-002 row 112).

**Outfits (T-708, §7.5.2), measured** on the same machine and the same way as "Looks" (one windowed run off the screen, `--measure 36 --measure-looks --measure-dress <dagger, cap, vest, buckler>`), with a last
phase that also puts every player in the template's outfits in every slot they have for its gender (head, body and back: they replace the cap and the vest; the dagger and buckler stay):

| Phase | Players in view, different looks | Draw calls avg / peak (on screen) | Triangles peak | Worst frame | Putting it on | Static / video memory |
|---|---|---|---|---|---|---|
| Before: job models | 37.9, 0 | 75.0 / 82 (32) | 53.3k | 38.1 ms | 0.49 s | 56.0 / 35.8 MB |
| All different, dressed (no outfits) | 39.7, 34 | 73.9 / 77 (37) | 73.6k | 43.6 ms | 0.65 s, worst frame 112.6 ms | 59.3 / 49.7 MB |
| All different, dressed, in outfits | 36.7, 26 | 72.4 / 79 (35) | 96.9k | 48.7 ms | 0.61 s, worst frame 41.8 ms; 43 merges, 90 ms of main thread in all | 58.8 / 52.0 MB |

Every player is one surface in every phase, so outfits add no draw call; 30.0 fps throughout. The placeholder outfits are rounder than the gear they replace (a hood, a long coat, a cape), hence the triangles,
still well inside 150k. Not run on a phone (ADR-002 row 112).

**Textured characters (T-711, §7.5), measured** on the same machine and the same way as "Outfits", on the textured test theme (`tools/themegen --textured`: every character part embeds one 64² atlas in its own
file; two non-default hairstyles, Curls and Topknot, another image; job models stay `default`'s, untextured), one windowed run moved off the screen by the client (`--offscreen`: Godot 4.7.2 put a
window given `--position` off every screen back on it, ADR-002 row 346; a watcher saw the window only off screen for the whole run). The last phase is the same crowd merged by file as before T-711
(`merge_by_image=0`):

| Phase | Players in view, different looks | Surfaces per player | Draw calls avg / peak (on screen) | Triangles peak | Worst frame | Putting it on | Static / video memory |
|---|---|---|---|---|---|---|---|
| Job models (loaded now on demand) | 37.3, 0 | 2 (job model untextured, dagger textured) | 71.2 / 74 (29) | 48.8k | 83.0 ms | 0.52 s, worst frame 34.5 ms | 57.0 / 35.8 MB |
| Own looks, all the default | 38.2, 1 | 1 | 73.7 / 76 (37) | 60.9k | 80.5 ms | 0.28 s | 57.0 / 36.1 MB |
| All different | 37.9, 43 | 1 (33), 2 (10: the other image) | 76.9 / 80 (36) | 62.6k | 66.4 ms | 0.89 s, worst frame 35.1 ms | 59.8 / 45.4 MB |
| All different, dressed | 35.5, 42 | 1 (the cap hides the hair) | 79.5 / 84 (42) | 83.4k | 41.0 ms | 0.83 s, worst frame 33.4 ms | 61.2 / 55.9 MB |
| All different, dressed, in outfits | 38.7, 42 | 1 (33), 2 (10) | 80.9 / 87 (39) | 107.4k | 54.8 ms | 0.92 s, worst frame 36.1 ms; 65 merges, 73 ms of main thread | 63.2 / 71.5 MB |
| The same, merged by file (before T-711) | 38.6, 38 | **8** (39) | 85.2 / 95 (42) | 110.1k | 89.5 ms | 2.07 s, worst frame **559.9 ms**; 62 merges, 1,332 ms of main thread | 66.4 / 51.6 MB |

By image every player is one surface, two with a part on another image; by file a character in outfits was eight (body, face, hair and five pieces, each file's own copy of the atlas). The engine's
draw-call monitor rose by far less than the surfaces did (peak 87 → 95 for about 7 more surfaces per character on screen): like the outline pass (T-222), Godot's Mobile renderer on this desktop does
not count what a phone pays for each surface, so the surfaces are the budget's measure and a phone run (T-803) settles the count. Telling the images apart read 23 textures as 2 images in 32 ms of main
thread over the run (once per texture). The job models are no longer preloaded: none is loaded before the first phase; the first character drawn by one waited 0.52 s for it, hidden, with no frame over 35 ms
(`run-e2e.ps1 -Run textured`, headless, where loading runs on the main thread: 0.06 s). The 80 ms worst frames are outside the changes (the crowd moving in, as in earlier runs); 30 fps throughout.
A headless run of the same (no draw calls or triangles without a renderer) gave the same surfaces and 64.7 MB static memory dressed in outfits against 75.7 MB merged by file. Not run on a phone (ADR-002 row 112).

**The game theme's character image (T-1089, THEMES.md §1.9 and §7), measured** on an integrated desktop GPU (Intel UHD, CML GT2), 1280x720 windowed, theme `office`, the starter map, the client's
`--measure 3 --measure-dress` with all eight worn slots filled (level 10: Letter Opener blade set, router shield, Company Cap, Blue-Light Glasses, mask, vest, blanket, tsinelas; tier 22-35; tier 35-50):
every entity one surface (14 to 18 meshes, 14 to 18 surfaces), so the dressed character is one draw call; draw calls average 41.7, 40.9 and 47.0 (peaks 49, 55 and 70 with effects up), triangles at most
34.0k to 35.3k, 29.6 to 30.0 fps. One image for every character part: 1024 x 1024, RGBA8 with mipmaps, **5.6 MB** of video memory once (the parts name it, so the engine shares one texture), 760 KB on disk.
The largest body, face and hairstyle with the largest piece of every slot is **3,803 triangles** at LOD0 (5,000); at LOD1 the pieces have no far mesh, so a fully geared far character is about
2,300 (2,000): a follow-up (far meshes for worn pieces, or small head pieces left out far away). Not run on a phone (ADR-002 row 112).

**Minimap (T-812, §7.4), measured** on the same machine, windowed 1280x720 off the screen (`run-e2e.ps1 -Run minimap -Windowed`): **3 draw calls** for the corner map (54 with it, 51 without, 30 fps):
the background, the picture (one texture rectangle) and every mark with the border as one triangle array; drawing each mark with its own primitive had cost 22 (the Mobile renderer did not batch them).
Headless (`-Run ui`): the per-frame refresh 7.9 µs with 19 marks, redrawn only when a mark or the window moved by a pixel (29 redraws in 61 frames with monsters walking in view); collecting the marks
allocates nothing (a test). No camera, viewport or second render of the world: the picture is drawn once by the map export (§5.3); the meadow's is 192x128 pixels, 96 KB as RGBA8. Not run on a phone (ADR-002 row 112).

**The HUD and the Menu sheet (T-1046, §7.4), measured** on an integrated desktop GPU, 1280x720 windowed, the starter map (17 draw calls without the UI).
`run-e2e.ps1 -Run ui -Windowed -UiViews measure` (the HUD as a new character sees it): 28 draw calls with the HUD, **11** added; the static canvas and the fast
canvas drew 0 times in 121 frames, the portrait's view rendered in none, and 240 refreshes of the HUD with nothing new allocated **0 bytes**. The whole frame
path with no message, HUD included, allocated 384, 480, 480, 672, 1,152 and 1,160 bytes in 89 to 104 frames over six runs (3.8 to 12.9 bytes a frame; 768 bytes in
99 frames, 7.8 a frame, before the task: the spread is the run's, not the HUD's). `run-e2e.ps1 -Run shots -Windowed` (sample states at the window's size):

| State | Draw calls with the UI | The UI adds | The same on 844x390 with a notch |
|-------|------------------------|-------------|----------------------------------|
| quiet: a target, three statuses, tracker, daily track, six skills, a toast | 45 | 28 | 48 / 29 |
| busy: the boss frame, a party of five, five statuses, the risk chip, every slot state, a refusal | 53 | 36 | 57 / 38 |
| the Menu sheet open over the quiet HUD | 63 | 46 | 66 / 47 |
| the status sheet open over the busy HUD | 65 | 48 | 70 / 52 |
| the longest names and largest numbers | 50 | 33 | 51 / 34 |

The layout before the task added about 24 draw calls plain (T-211) and 42 with the theme's frames on it; a first cut of the new HUD that mixed nine-patches and
sprites in one pass added 44 quiet and 70 busy, and with the Menu sheet's tiles as ordinary buttons the open sheet came to 103: the passes (§7.4 "Parts") and one
canvas for the tiles (`MenuTilesCanvas`) brought them to the table's numbers. What is left is mostly the icons (a texture each: 10 to 12 of the calls) and the
kit controls that are nodes (the message line, the chat lines, the open sheets). UI nodes: 647 after the first layout with every panel built but not yet drawn
(625 before), 1,446 after every panel was drawn once (1,412 before): the HUD's own parts are three layers and a touch target each; the Menu sheet, the status
sheet, the logout question and the two message lines are kit controls and make up the difference. Headless (`-Run ui`): the four HUD states and the worst case at 48 screens x scales, 0 problems; 240 refreshes of the skill panel and 240 moves
of a drag still allocate 0 bytes. The `ui` run's client part took 813 and 817 s (698 s before; its limit went from 720 to 1200 s), and `-UiViews` runs named parts alone
(the four HUD states and the Menu's checks: 51 s). Not run on a phone (ADR-002 row 112).

**Skill bar drag (T-815, §7.4), measured** headless (`-Run ui`): moving a drag 240 times along the bar (the hit test over every slot, the ghost's placement, the lit slot) allocated
**0 bytes** (`GC.GetAllocatedBytesForCurrentThread`); `HotbarDrag` and `SkillBarLayout` allocate nothing (tests). No node per drag (the ghost is one hidden button made with the HUD), the slots
redraw colours only when the lit slot changes, and a start, a drop or a cancel's glide makes one tween each, as a press always did. The layout check draws the drag over the first and last slot
and past the bar's end at every screen, notch and scale. Not run on a phone (ADR-002 row 112).
**From the Skills panel (T-816), measured** the same way: a skill lifted from the panel and moved 240 times over the panel, along the bar and onto the remove target and back
(`Hud.RowPointer`: the hit test over every slot and the remove target, the ghost's placement) allocated **0 bytes**; `SkillBarLayout.Place` and `TakeOff` allocate nothing
(a test). No node is added: the lift reuses the bar's ghost, the panel's see-through look is one `Modulate`, and the remove target is the Skills button. The layout check
adds, at every screen, notch and scale, a bar drag over the remove target and a lift from the panel over the panel, the first and last slot and the remove target, with
the same rules and no allowance.

**Office floor (T-1032, §5.3), measured** on the same machine, windowed 1280x720 (`run-e2e.ps1 -Run office -Windowed`), one second at each stop with 2 to 4 entities on
screen: **47 to 49 draw calls** at the arrival and at twelve desks all over the floor, against 50 on the plaza's safe zone in the same run (5 entities on screen); the
map's own meshes are 750 triangles (the plaza's 192), the frame's peak 21.5k. The map is 3 draw calls: the ground, one mesh for all 76 pieces of walls, furniture,
carpets and signs (vertex colours on one material), and the lift's mat. The first version, with one `MeshInstance3D` per piece as the two template maps have them,
measured 53 to 63 draw calls at the same stops (1,008 triangles): up to 13 more than the plaza before anyone else stands there, which a hub cannot afford next to the
97 a crowd of 37 already costs (above). Ground heights: 1,307 rays in about 5 ms once per load. Not run on a phone (ADR-002 row 112), and not measured with a crowd
on it: the crowd figures above are the plaza's.

**Plaza and basement re-dressed (T-1034, §5.3), measured** on the same machine, windowed 1280x720 off the screen (`run-e2e.ps1 -Run tour -Windowed -ClientArgs "--offscreen"`,
the weak-monster copy), one second at each stop, the same stops before and after. Before, each wall, pond piece, pad and hill piece was its own `MeshInstance3D` (21 on the
plaza, 8 in the basement); after, each map is **2 draw calls**: the tiled ground and one vertex-coloured mesh for everything else (`tools/mapgen/redress.py`).

| Stop (cell) | Before: draw calls avg (entities on screen) | After |
|---|---|---|
| Plaza, start cell (12,12) | 50.0 (5) | 50.0 (5) |
| Plaza, store (12,11) | 50.0 (5) | 50.0 (5) |
| Plaza, tower entrance (3,10) | 49.0 (2) | 47.0 (2) |
| Plaza, south of the pool (14,27) | 56.0 (3) | 49.3 (3) |
| Plaza, cafe terrace by the deck (20,18) | 60.0 (6) | 51.0 (6) |
| Plaza, pocket park (24,8) | 57.0 (7) | 51.0 (6) |
| Plaza, fountain (40,12) | 54.0 (5) | 54.0 (8) |
| Plaza, vacant lot (37,24) | 54.0 (6) | 51.0 (4) |
| Plaza, basement ramp (44,16) | 51.3 (3) | 51.7 (7) |
| Basement, arrival (2,7) | 53.0 (4) | 50.0 (4) |
| Basement, among the monsters (9,5) | 57.0 (8) | 54.0 (8) |
| Basement, far end (17,11) | 50.0 (2) | 48.0 (2) |

The start cell had only the ground and the safe zone's patch in view before, so it stays at 50; where walls, water or the hill were in view the map now costs up to 9 draw
calls less (the monsters on screen differ from run to run, which is the rest of the difference). The maps' own meshes are 1,750 triangles (the plaza; 192 before) and 539 (the
basement; 76 before); the frame's peak was 26.4k at the start cell (24.6k before), 23k at most elsewhere. No light, texture or material was added: one white material with vertex
colours per map, lamps and signs as glowing vertices (§7.9), a lamp's light as paint on the floor. The two scenes are 88 KB and 26 KB of text (11 KB and 5 KB before), which
leaves the theme pack about 40 KB under its 3 MB test budget on a checkout that has Godot's `.import` files (they are counted): the next thing added to the default theme has
to make room first. Ground heights: 1,312 and 206 rays, as before. Not run on a phone (ADR-002 row 112), and not measured with a crowd on it.

**Sinag Skywalk (T-1033, §5.3), measured** on the same machine, windowed 1280x720 off the screen (`run-e2e.ps1 -Run tour -Windowed -ClientArgs "--offscreen"`, the
weak-monster copy), one second at each stop. The map is **2 draw calls**: the tiled plane (the street, six units under the deck) and one vertex-coloured mesh for
everything else, the deck itself included (`tools/mapgen/skywalk.py`); its own meshes are **1,712 triangles** (the plaza's 1,821).

| Stop (cell) | Draw calls avg (entities on screen) | Triangles peak |
|---|---|---|
| West landing (4,11) | 46.9 (1) | 13.0k |
| West lane among umbrellas and pigeons (16,12) | 58.8 (12) | 22.3k |
| Station concourse (22,5) | 56.3 (7) | 21.9k |
| The link between the platforms (34,4) | 52.0 (5) | 22.0k |
| Mall bridge (45,4) | 51.0 (5) | 17.7k |
| Beside the elite (51,3) | 50.0 (5) | 18.0k |
| East lane (46,12) | 54.9 (8) | 20.0k |
| Catwalk (32,18) | 52.0 (6) | 18.9k |
| The closed span's edge (23,12) | 57.0 (8) | 22.4k |
| East landing (59,11) | 49.0 (3) | 16.6k |

An empty view is 46 to 47 draw calls, as on the plaza (46 at its new stairs, 3,19) and the basement (49 at its stairwell with 4 entities); every entity on screen
adds about one, so the densest stop, twelve monsters in view, is 59 of the 100. The map has more monsters per cell than the plaza (41 on 633 cells of deck), which is
where a crowd of players will cost: not measured with one. The scene is 94 KB of text. With it and nine icons the theme pack holds 2.86 MB of its 3 MB test budget
(146 KB left): `ThemePackTests` no longer counts Godot's `.import` sidecars, which are the editor's and are not in the repository (the 40 KB above was with
about 300 KB of them counted). Ground heights: 633 rays in under 3 ms. Not run on a phone (ADR-002 row 112).

**Sinag Tower Rooftop (T-1065, §5.3), measured** on this Linux laptop (Intel UHD), windowed 1280x720 in view, one second at each stop: a local server on the
real content with every monster's ATK set to 1 and the start cell on the landing, and the client started by hand with the tour's flags
(`godot --path client --resolution 1280x720 --print-fps -- --e2e-tour "<stops>" --server ws://127.0.0.1:<port>/ws --screenshot <file>`; `run-e2e.ps1` needs
PowerShell). Draw calls and triangles are the tour's own lines (`RenderCostAsync`), the frame time Godot's `--print-fps`. The map is **2 draw calls** (the city
plane twelve floors down and one vertex-coloured mesh, `tools/mapgen/rooftop.py`); its own meshes are **645 triangles**.

| Stop (cell) | Draw calls avg (entities on screen) | Triangles peak | Frame time |
|---|---|---|---|
| Landing (4,24) | 22.0 (1) | 11.5k | 33.3 ms (the 30 fps cap) |
| Helipad, five crows on the player (11,18) | 38.7 (9) | 20.9k | 33.3 ms |
| Among the condensers (5,6) | 42.4, peak 47 (9) | 17.6k | 33.3 ms |
| Water tanks (17,6), dishes (19,13), the wing's door (22,12) | 26 to 36 (5 to 13) | 16.0k to 19.9k | not timed (below) |
| Cable corridor (27,12), helpdesk hall (36,13), rack aisle (33,5), south aisle (34,20), core room (39,24) | 24 to 32 (3 to 10) | 15.4k to 21.7k | not timed |

Every stop is inside the 100 draw calls and the 150k triangles, and lower than the skywalk's (the HUD of T-1046 draws from one atlas since that table was made). The
frame held the 30 fps cap at every stop timed with the window in view (33.3 ms each second, one second of 34.5 ms while the scene loaded); in a second run the
window was behind another and Godot drew one frame a second, so the frame time of the later stops is not measured. Not run on a phone (ADR-002 row 112), not with a
crowd of players.

**Map look, batch 1: Basement Parking in the game theme (T-1075, D-1074 option B), measured** on this Linux laptop (Intel UHD Graphics, CML GT2), windowed
1280x720 in view. A local server on a copy of the content (every monster harmless and not aggressive, the start cell 2,7 of the basement, the quiet calendar), the
client started by hand (`run-e2e.ps1` needs PowerShell): the tour (`godot --path client --resolution 1280x720 --print-fps -- --e2e-tour "arrival@2,7;mid@9,6;far@15,12"
--server ws://127.0.0.1:<port>/ws --screenshot .task-queue/shots/T-1075_<before|after>.png`) for draw calls and triangles at D-1074's stops, and the measuring run
uncapped (`--disable-vsync -- --measure 4 --set fps_cap=0`, 15 s at the start cell, twice each) for the frame time. *Before* is the same build with the office
manifest's `scene.map.thistle_hollow` entry left out, so the template's scene and the theme's environment draw it.

| | Map triangles | Map draw calls | Draw calls avg at arrival / mid / far (entities on screen) | Triangles peak (stops) | Uncapped, 15 s at arrival | At the 30 fps cap |
|---|---:|---:|---|---|---|---|
| Before | 563 | 2 | 31.0 (5) / 36.3 (8) / 35.0 (7) | 18.4k to 21.5k | 244 and 249 fps (4.0 ms), worst 12.7 ms | 33.3 ms |
| After | 1,039 | 2 | 32.0 (6) / 34.0 (8) / 34.0 (6) | 20.0k to 20.1k | 220 and 220 fps (4.5 ms), worst 13.7 ms | 33.3 ms (one second of 34.5 while loading) |

- The map is still **2 draw calls** (the ground and one merged mesh; the measuring run's breakdown: 3D 2). Its shadow-pass line reads 1 after and 0 before only
  because the key light now lives in the map scene, so hiding the scene hides the player's shadow too: no new shadow caster.
- **The shaders cost about 0.45 ms a frame** uncapped on this GPU (the ground's pattern arithmetic and one mask read in each of the two shaders), with the
  background colour in place of the sky shader. At the 30 fps cap the frame time does not change. D-1074's per-pixel prototype lost 17 to 30 % on the same machine;
  the baked mask keeps the loss near 10 % of an uncapped frame. A phone may differ (ADR-002 row 112): T-803's checklist.
- **Sizes:** the game theme's maps and map shaders are 62 KB of their 1.5 MB budget (the scene 50 KB of text, the mask 80x56 at 4.1 KB, the shaders 7.6 KB;
  `OfficeMapLookTests`); `themes/default` is unchanged and inside its 3 MB. Memory: static 73 MB, video 110 to 118 MB, as before.
- **Haze in a boss room (#1086):** with the camera at 27 units in the After-Hours Floor's boss room, the haze now starts at 29 instead of 17 (it moves back with
  the camera, §7.9); the picture's saturation went from 30.5 to 36.8 (`.task-queue/shots/T-1075_boss_before-room.png`, `..._after-room.png`). Draw calls there 34 and
  35 (7 on screen).
- Not run on a phone, not with a crowd of players.

**Map look, batches 2 to 4: the other eight maps in the game theme (T-1075, D-1074 option B), measured** on this Linux laptop (Intel UHD Graphics, CML GT2),
windowed 1280x720 in view, as batch 1: a local development server on a copy of the content (every monster at 12 HP, ATK 1, none aggressive; the start cell set to
the first stop; an instanced map's instance keys removed so it can be the start map; for the Boardroom Floor its team and capture zones and the war removed, with a
display bundle exported from that copy and passed with `--bundle`), the client by hand: the tour (`godot --path client --resolution 1280x720 --print-fps --
--e2e-tour "<stops>" --server ws://127.0.0.1:<port>/ws --screenshot .task-queue/shots/T-1075_<map>-<before|after>.png`) for draw calls and triangles at each
stop, and the measuring run uncapped at the first stop (`--disable-vsync -- --measure <n> --set fps_cap=0`, 15 s, twice where both runs finished) for the frame
time. *Before* is the same build before the map's office scene existed (the template's scene and the theme's environment).

| Map (stops) | Map triangles before / after | Draw calls avg at the stops, before / after | Triangles peak at the stops, after | Uncapped at the first stop, before / after |
|---|---:|---|---|---|
| Plaza (court, pool, fountain) | 1,821 / 3,486 | 32.5, 30, 33 / 32.5, 30, 33 | 20.9k to 34.8k | 235 and 229 fps (4.3 ms) / 199 and 200 fps (5.0 ms) |
| Skywalk (landing, lane, concourse, catwalk) | 1,793 / 3,351 | 29, 42, 37, 34 / 29, 42, 37, 34 | 18.6k to 30.9k | 234 fps (4.3 ms) / 175 fps (5.7 ms) |
| Rooftop (landing, helipad, aircon, aisle, core) | 645 / 2,739 | 28, 37, 36, 32, 31 / 28, 37, 36, 32, 33 | 16.4k to 27.1k | 217 and 230 fps (4.5 ms) / 162 and 160 fps (6.2 ms) |
| 12F (lobby, desks, north, pantry) | 858 / 2,328 | 32, 29, 28, 27 / 31, 29, 28, 27 | 15.0k to 27.4k | 256 and 256 fps (3.9 ms) / 198 and 194 fps (5.1 ms) |
| Coffee Break (entry, room) | 132 / 467 | 30, 35 / 30, 35 | 15.0k to 19.9k | 239 and 253 fps (4.1 ms) / 201 and 198 fps (5.0 ms) |
| After-Hours (entry, room, hall, boss) | 256 / 993 | 28, 35, 30, 31 / 28, 35, 30, 31 | 14.6k to 20.7k | 252 and 254 fps (4.0 ms) / 206 and 205 fps (4.9 ms) |
| Dagsa (entry, room, hall, boss) | 294 / 1,704 | 29, 32, 29, 30 / 29, 32, 29, 30 | 16.0k to 22.9k | 260 and 257 fps (3.9 ms) / 204 and 202 fps (4.9 ms) |
| Boardroom (base, mid, north) | 86 / 518 | 27, 27, 27 / 27, 27, 27 | 13.2k at every stop | 278 and 274 fps (3.6 ms) / 235 and 233 fps (4.3 ms) |

- Every map is still **2 draw calls** (ground and one merged mesh): the draw calls at each stop are the same before and after within one (the rooftop's core stop
  32 to 33 is a character more on screen). No hero prop is placed in these batches (batch 5).
- **The look costs 0.7 to 1.7 ms a frame uncapped** on this GPU: about 0.9 ms indoors (the ground's pattern and the mask read, as batch 1's 0.45 ms plus a larger
  share of the screen covered by floor and tops), 1.4 to 1.7 ms on the skywalk and the rooftop, where the sky shader and a ground plane far below the deck add
  overdraw. At the 30 fps cap (33.3 ms) all of it is headroom; a phone may differ (ADR-002 row 112, T-803's checklist). Worst frames 8 to 15.7 ms, as before.
- **Sizes:** the game theme's maps and map shaders are **1.15 MB of their 1.5 MB budget** (`OfficeMapLookTests`): scenes of 29 KB (Coffee Break) to 183 KB
  (Plaza) of text, masks of 3 to 24 KB; `themes/default` unchanged (3.08 MB of its 3.15 MB).
- The Boardroom Floor can only be toured as a plain map (above): with no one else there, the whole small floor is in view from every stop, so the three stops
  read the same.
- Pictures: `.task-queue/shots/T-1075_<map>-<before|after>-<stop>.png` for the eight maps. Not run on a phone, not with a crowd of players.

**Sinag Central Station and Train Depot (T-1069, §5.3), measured** on this Linux laptop (Intel UHD Graphics, CML GT2), windowed 1280x720 in view. A local
development server (no database) on a copy of the content with every monster's ATK set to 1 and none aggressive, the start cell on the station's landing (3,24);
the client started by hand (`run-e2e.ps1` needs PowerShell), theme `office`: the tour (`godot --path client --resolution 1280x720 --print-fps -- --e2e-tour
"landing@3,24;concourse@6,12;platform@20,11;hall@22,24;depot@40,12;yard@40,20" --server ws://127.0.0.1:7780/ws --screenshot .task-queue/shots/T-1069_station.png`)
for draw calls and triangles (`RenderCostAsync`) and the frame time at the 30 fps cap (`--print-fps`), and the measuring run uncapped at the landing
(`--disable-vsync -- --measure 1 --set fps_cap=0`, 15 s, twice per theme) against the default theme's scene of the same map.

| Stop (cell) | Draw calls avg (entities on screen) | Triangles peak | Frame time at the cap |
|---|---|---|---|
| Landing (3,24) | 35.0 (1) | 14.8k | 33.3 ms after the load (66.7 ms in the loading second) |
| Concourse, passes and machines (6,12) | 42.0 (6) | 21.8k | 33.3 to 34.5 ms (one second of 41.7 while walking in) |
| Platform B, doors and The Last Trip (20,11) | 39.5 (4) | 23.3k | 33.3 ms (one of 37.0) |
| Hall, backpacks and rats (22,24) | 44.8 (9) | 26.3k | 32.3 to 34.5 ms |
| Depot bays, carts and the gantry (40,12) | 46.0 (9) | 29.2k | 33.3 ms (one of 40.0) |
| Signal yard (40,20) | 46.0 (6) | 31.9k | 33.3 to 35.7 ms |

| Landing, uncapped, 15 s | Map triangles | Map draw calls | Draw calls | fps (frame), worst |
|---|---:|---:|---:|---|
| office scene (two runs) | 1,870 + 6,212 in the five props | 2 | 35 | 118 and 166 fps (8.5 / 6.0 ms), worst 33.1 / 14.8 ms |
| default scene (two runs) | 781 | 2 | 67-68 (the default HUD has no atlas) | 159 and 237 fps (6.3 / 4.2 ms), worst 32.4 / 12.6 ms |

- The map is **2 draw calls** in both themes (the measuring run's breakdown "map scene: 3D 2"); each hero prop in view is **one more** (the five are one mesh
  and one material each, near mesh only: the far mesh is dropped when placed). Every stop is inside the 100 draw calls and the 150k triangles.
- The first run of each theme was slower than the second (shader and model loading on the first frames); the second is the steady figure. The office scene
  costs about 1.8 ms a frame more than the default one uncapped here (the look's two shaders over a 48 x 30 mask, the dusk sky's gradient shader in place of a
  background colour, the props); at the 30 fps cap it does not show.
- **Sizes:** the office scene 104 KB of text and its mask 20 KB (192x120); the office theme's maps and map shaders 190 KB of their 1.5 MB. The default theme's
  scene 49 KB, its pack 3.08 MB of its 3 MB budget's 3.15 MB (`ThemePackTests`). Memory: static 76 MB, video 141 MB.
- Not run on a phone (ADR-002 row 112), not with a crowd of players.

**The skywalk's loading bay and annex (T-1018), measured** the same way on the same machine (`run-e2e.ps1 -Run tour -Windowed -ClientArgs "--offscreen"`, 1280x720,
the weak-monster copy, the server on the real clock in December, so the horde and two event marks were there), one second at each stop. The map is still **2 draw
calls**; its own meshes are **1,882 triangles** (1,712 before: the bay, its two ramps, the annex and their edges and railings).

| Stop (cell) | Draw calls avg (entities on screen) | Triangles peak |
|---|---|---|
| Station annex, among the inaanaks (13,3) | 65.0 (11) | 32.6k |
| West lane (20,12) | 68.4 (12) | 24.4k |
| Foot of the west ramp (22,21) | 58.0 (2) | 22.2k |
| Beside the Scope Creep (20,25) | 57.0 (5) | 20.7k |
| Beside the leviathan (14,25) | 56.0 (3) | 17.6k |
| Beside the dragon (8,25) | 56.0 (4) | 17.6k |
| Beside the Micromanager (26,25) | 59.0 (6) | 21.9k |
| Beside the Urgent Revision (32,26) | 59.0 (4) | 24.0k |
| Beside Mamser (38,25) | 60.0 (5) | 22.5k |
| Beside Marites (45,25) | 58.0 (4) | 26.2k |
| Beside the trainee (50,26) | 56.0 (4) | 23.6k |
| Beside Karen (55,25) | 56.0 (4) | 24.0k |

All inside the 100 draw calls and the 150k triangles. The figures are about ten draw calls above T-1033's for the same kind of view (the lane was 58.8 with twelve
entities and is 68.4): the HUD drew two event marks and two chat lines in this run, and nothing was done to tell that share from the map's. A boss costs what
any monster costs, one draw call and its model's triangles, whatever its scale; the annex is the map's heaviest view because fifteen people-shaped monsters are
the NPC model (the peak there is with eleven of them and the concourse's monsters in view). A boss fight with a party of five, its summons and its effects on
screen was not measured, and neither was any of it on a phone (ADR-002 row 112). The scene is 103 KB of text (94 before) and the pack gained 22 icons of 1.2 KB:
the theme pack now holds 2.94 MB of its 3 MB test budget (63 KB left).

**The party dungeons (T-1020).** Two maps of 32 x 20 cells written by `tools/mapgen/dungeons.py`, each the scene's tiled ground and ONE merged mesh (2 draw calls
for the map): the After-Hours Floor's look is 59 pieces, 266 triangles (the client counts 268 map triangles with the ground), the Dagsa Underpass's 78 pieces,
304 triangles (306). *Measured* with `run-e2e.ps1 -Run tour -Windowed -TourStart ... -TourStops ...` (the tour's own `RenderCostAsync`: draw calls averaged and
peaked over the frames at each stop, the frame's triangle peak; 1280 x 720, integrated desktop GPU, placeholder pack, weak-monster content copy, one run each):

| Stop | Draw calls avg / peak | Triangles peak | Entities on screen |
|------|-----------------------|----------------|--------------------|
| After-Hours Floor, entry room | 50.0 / 50 | 15,878 | 3 |
| trash room (Wet Floor Signs) | 53.0 / 53 | 18,492 | 6 |
| Ghosting Trainee | 53.1 / 54 | 21,672 | 6 |
| Marites | 51.0 / 51 | 20,534 | 5 |
| Un-Muted Micromanager | 55.4 / 56 | 23,594 | 10 |
| Karen | 57.0 / 57 | 23,256 | 9 |
| store room (Runaway Trolleys) | 52.0 / 52 | 21,304 | 6 |
| Mamser Per My Last Email | 49.0 / 49 | 18,686 | 3 |
| Dagsa Underpass, entry room | 49.0 / 49 | 13,950 | 3 |
| trash (Exhaust Clouds) | 53.6 / 54 | 19,120 | 7 |
| 4:59 PM Urgent Revision | 53.0 / 53 | 19,096 | 6 |
| Dagsa Gridlock Leviathan | 52.0 / 52 | 18,856 | 4 |
| The Sudden Scope Creep | 53.8 / 54 | 19,736 | 6 |
| trash (Cable Tangles) | 53.0 / 53 | 18,902 | 6 |
| Tax-Season Dragon | 51.0 / 51 | 18,246 | 6 |

All inside the 100 draw calls and the 150k triangles, and below the skywalk's views: a dungeon holds one character in these runs and at most five by its
rules, where a hunting map holds whoever comes. The two doors: the office floor's meeting room 47 draw calls and 14,670 triangles, the skywalk's east landing
50 and 17,449. Not measured: a party of five in a boss fight with its summons and effects on screen, and anything on a phone (ADR-002 row 112).
**The server's side**: making an instance (the pipeline's systems built once more, the grid shared) and its first two ticks, which fill its spawns, took a median
of 1.6 ms for the After-Hours Floor and 1.3 ms for the underpass (max 21 and 11 ms over 20 instances in one process; `InstanceContentRuleTests`, logged); on a
shared map the instance system costs one comparison a tick. Each open instance is one more tick thread at 10 Hz (a dungeon's tick with a party of two was not
separately timed); the world refuses a 65th. **The pack**: the skywalk's scene went from 103 KB back to 96 KB and its minimap from 32 KB to 23 KB with the
loading bay; the two dungeons add 21 and 23 KB of scene, 10 KB of minimap picture and 4 KB of authoring scene each. The theme pack now holds 2.994 MB of its 3 MB
test budget: **6 KB left**. The next file added to the placeholder theme does not fit: either the budget of the test is raised by the owner, or something is
taken out first (a map's minimap picture is 16 bytes a cell, stored uncompressed by design: compressing the canonical PNG would free about 100 KB).

**Big bosses (T-1043): the boss rooms with the camera moved back, measured** the same way (`run-e2e.ps1 -Run tour -Windowed`, 1280 x 720, the same machine,
placeholder pack, weak-monster copy, one run each; the tour now also prints the camera zone's scale and, for every tall model in view, whether its top is on
screen). The two maps are 32 x 37 cells now (the table above was taken on 32 x 20): the After-Hours Floor's look is 59 pieces and 254 triangles (256 with the
ground), the underpass's 78 and 292 (294); each map is still 2 draw calls. Every stop is inside a camera zone, the character four or five cells south of the boss:

| Stop | Camera | Draw calls avg / peak | Triangles peak | Entities on screen | The boss as drawn |
|------|--------|-----------------------|----------------|--------------------|-------------------|
| Ghosting Trainee | 1.8 (distance 27) | 57.0 / 57 | 19,484 | 9 | 4.40 tall, whole |
| Marites | 1.8 | 50.7 / 51 | 17,398 | 5 | 4.61 tall, whole |
| Un-Muted Micromanager | 1.8 | 54.0 / 54 | 18,990 | 8 | 4.90 tall, whole |
| Karen | 1.8 | 52.0 / 52 | 16,104 | 7 | 4.88 tall, whole; see-through with the character behind it |
| Mamser Per My Last Email | 2.0 (distance 30) | 49.0 / 49 | 11,438 | 4 | 5.29 tall, whole |
| 4:59 PM Urgent Revision | 1.8 | 55.3 / 56 | 14,784 | 9 | placeholder 3.12 tall, 3.36 wide, whole |
| Dagsa Gridlock Leviathan | 1.8 | 53.0 / 53 | 15,092 | 6 | placeholder 3.84 tall, 6.6 long, whole |
| The Sudden Scope Creep | 2.0 | 53.0 / 53 | 14,184 | 5 | placeholder 3.00 tall, whole |
| Tax-Season Dragon | 2.0 | 50.0 / 50 | 10,622 | 4 | placeholder 2.56 tall, 5.1 long, whole |
| **Five players** beside the Ghosting Trainee | 1.8 | **58.5 / 59** | **31,294** | 12 | 4.40 tall, whole |

All inside the 100 draw calls and the 150k triangles. A boss costs what any monster costs, one draw call and its model's triangles, whatever its scale; a
pulled-back camera draws more of the map and more entities at once, and the dungeons' whole look is under 300 triangles, so the counts are those of the first
table, not higher. The see-through boss is one more blended draw in place of its opaque one and its outline's (52 draw calls with Karen see-through, as
without). **Five players** is five clients on one server (four headless ones standing in room 1, the fifth windowed and measuring), on a scratch copy of the
content in which the After-Hours Floor is a shared map, since a party of five cannot be formed by a script yet; nothing else of the copy differs from the tour's.
Not measured: a boss fight with skills, summons and effects on screen, the real models (T-1036: a boss's own triangles and its 1,024 texture), frame time, and
anything on a phone (ADR-002 row 112): at scale 2.0 a player is 64 pixels tall on a 720-line screen, which has to be looked at on a device. **The pack**:
the two larger maps cost 5.0 KB (scenes 0.9 KB less and 1.0 KB less, two minimap pictures 2.2 KB more each, authoring scenes 1.4 and 1.1 KB more): the theme
pack holds 3,124,502 of the test's 3,145,728 bytes, **21.2 KB left** (26.2 KB before).

**Risk modes (T-1023).** `run-e2e.ps1 -Run ui` (headless, the 48 screens x scales): the risk panel filled with two modes of the longest names, the
confirmation and a pouch of six long item names, and the bag with the third button in its heading, have no layout problem (the bag's title is now one clipped
line: beside three buttons on the narrowest screen at the largest scale it wrapped letter by letter and pushed the panel out of the safe area). The run's quiet
frames allocated 968 bytes in 102 frames, HUD included, and 240 frames with the server select open allocated 0 bytes: what they were before the task. The first
build of the panel failed that check with 24 bytes a frame: a lambda in its `Refresh` captured a variable, and C# allocates the closure on entry to the
method, open or not; it is a loop now. The HUD has 1,131 UI nodes after every panel was drawn once (the count before the task was not taken), and the panel redraws only when the book's version
moves or a second of the cooldown passes. Draw calls were not measured (the windowed runs took pictures only). One icon was added to the theme pack (1.2 KB); no
model, no audio. On the server a tick with nobody in a mode costs one null check per player in each of the two systems; neither was profiled beyond the suite's
existing budget tests, which pass.

**Vending stalls (T-1024).** Measured with `run-e2e.ps1 -Run vending -Windowed` (1280x720, an integrated desktop GPU, the 30 fps cap), at the end of the
seller's second login: the client is told of twelve more players around the character (not the server's: nothing is sent), first with no stall and then with
one each, the most the presenter draws (`MaxStalls`). **Draw calls, two runs: 93.0 and 94.5 on average with the twelve stalls against 68.0 and 71.0 with the same twelve
players without them: about 2 per stall** (2.08 and 1.96: the stall model, a variant of the loot bag, and its sign, a `Label3D`); the frame stayed at 33.3 ms
(the cap) both ways, and the frame path allocated 384 bytes in 92 quiet frames and 192 in 81 with the stalls standing (4.2 and 2.4 a frame, HUD included: under
what the HUD alone allocated before the task, T-1023's 968 in 102). So twelve stalls cost about 25 draw calls: inside the 100 of the budget in that scene, but a quarter of it. The plaza's zone has six cells (about 12.5
draw calls when every one is taken), and a map author who paints a longer row should know the price; batching the stall models and the signs into one
multimesh each (as the bars and the quest marks are) would make it two for any number, and is the first thing to do if a fork wants a market street (a
follow-up, not done). The cells of a stall zone are one multimesh (one draw call on a map that has a zone, none elsewhere). The stall and its signs are
rewritten only when a stall opens, closes or enters or leaves view: nothing per frame. `run-e2e.ps1 -Run ui` (headless) draws the stall window at its fullest in both
views (twelve rows of the longest lines, the largest numbers, the crafter's line) on the 48 screens x scales with no layout problem (the first build failed it
on the smallest screen at the largest scale: the rules line stood above the list and left the panel 16 px too tall; it is the list's first row now and scrolls
with it); the run's quiet frames allocated 384 bytes in 98 frames, HUD included, and the HUD has 1,229 UI nodes after every panel was drawn once (1,131 before
the stall window's twelve rows). The two more layout matrices took that run's client to about 500 s, over the script's 480 s limit, which is 720 s now. Nothing was added to the theme pack but the
skill's icon (1.2 KB): the stall model is a manifest variant of a model the pack has. On the server a tick with no stall open costs one null check per player in
the inventory's holder loop; the suite's budget tests pass. Not measured: a phone (T-803), and the server with hundreds of stalls (a map holds as many as its
stall zones have cells).

**Channels (T-1025).** §5.3.3 "Measured" has the numbers: a channel of the plaza opens in 3 to 5 ms on the arriving thread; each open channel is one more tick
thread and one more copy of its map's simulation, at most `max` per map (the sample: ten more for its two hubs); a `channels` message of six channels is 305
bytes, sent with a fresh view of a channeled map and every 4 s while the list is open; the client's frame path allocated what it did before. What a channel
buys on a phone is the point of it and was **not measured**: with `players: 60` a full channel sends each client at most the crowd cap's 50 entities, as a
full map without channels does, so the draw calls and the network of one client do not change; what changes is that at most 10 characters of its channel are cut
from its view instead of hundreds. Not measured: a phone (T-803), a hub with all six channels full (360 characters on six threads; the tick's cost per instance is T-214's), and
the theme pack is untouched (no file added: 21.2 KB of the 3 MB test budget left, as before).

**Guild war (T-1026).** Measured with `run-e2e.ps1 -Run war -Windowed` (1280x720, an integrated desktop GPU, the 30 fps cap; four clients on one server,
three of them headless), inside the match on the Boardroom Floor (36 x 22 cells, 96 zone tiles painted). **A full match in view**: the leader's client is
told of 36 more players around it and handed a roster of 40 fighters, 20 a team (players and a roster of the client's own for the measurement, as the
vending run's stalls are: the server sends nothing): with 38 fighters in view, each under its team's mark, **95.0 draw calls** on average against 94.9 for
the same characters with no marks (the marks are one multimesh, the zone tiles another: two draw calls for the whole war, whatever the crowd; of the budget's
100, with the placeholder pack's characters), **49,976 triangles** at the peak (of 150k), 33.3 ms a frame either way (the cap). The frame path allocated
2,680 bytes in 102 frames with no message (26 a frame): the score line's text, written once a second while its seconds move; nothing per frame for the
marks or the tiles. With the war panel closed and no match, the HUD's refresh allocates nothing (the `ui` run's server-select check holds it: 0 bytes in
240 frames). That is the placeholder pack's characters on a
desktop GPU: what 40 **fighting** characters cost a reference phone (skill effects, damage numbers, 40 moving characters at full animation rate) was **not
measured**, and the scripted match itself is 2 against 2. Server: `WarMatchTests` run whole matches on the pipeline by hand; no tick time was measured with
40 real fighters (the tick's cost per player is T-214's; a match adds 120 cell tests a second). Network: §6.19 "Measured" (a score message is 215 bytes a
second per fighter). The run: about 125 s for each of the four clients, of which 75 s is the content copy's sign-up. **The theme pack** (`ThemePackTests`:
3 MB): 21.2 KB were left before; the war's map added 13.3 KB (scene 8,280 bytes, authoring scene 1,611, minimap 3,360) and no other file (the protection
status shows Sick Leave's icon; the panel and the marks are code): **7.8 KB are left**. The budget test is unchanged.

**The duo trial and the room for it (T-1021).** The budget was not raised. The minimap pictures are now written with two bits a pixel instead of eight (three
colours need no more; still stored, so still canonical without a compressor): 4 bytes a cell, and the seven pictures went from 101 KB to 27 KB. With that the trial
is a map of its own: `coffee_break.tscn` 11 KB (31 pieces, 130 triangles in one mesh), its picture 0.9 KB, its authoring scene 2 KB; the office floor's scene
grew by a door. The pack holds 2.94 MB of its 3 MB: **63 KB left**.

**Job list (T-1031, §7.4), measured** headless (`-Run ui`): a redraw of a list of 13 jobs with the longest names and descriptions took **0.1 ms** of main thread (once per
change of the server's list or of the selection), and 240 refreshes of the open skill panel with nothing changed allocated **0 bytes**. One touch target per job, made once and kept
(13 nodes for a Trainee; since T-1046 the rows are painted with the tree and the heading is painted too, see the next entry). The
icons are the theme's `icon.*` textures the skills' nodes already use (loaded once per key). No 3D draw and no network cost: the list is drawn from the `skills` message and the
bundle the client already has. Not run on a phone (ADR-002 row 112).

**Skill panel and shop on the kit (T-1046, §7.4), measured** windowed with the game's theme at UI scale 1 (`run-e2e.ps1 -Run shots -Windowed`, the sample states `skills`,
`shop-buy`, `shop-sell`: the frame with the panel open against the same frame with it closed; the playing HUD alone adds 10 draw calls):

| State | Window | The panel adds | Whole frame | UI nodes |
|---|---|---|---|---|
| Skills: a tree of 7 nodes with connectors, a skill selected, Put on bar armed, the bar in the panel | 1280x720 | 60 | 87 | 739 |
| the same as a list, the bar in the detail | 844x390, notch | 47 | 76 | 739 |
| Shop, Buy: 38 cards, gear selected with its comparison | 1280x720 | 49 | 76 | 781 |
| the same (two columns of cards) | 844x390, notch | 37 | 66 | 781 |
| Shop, Sell: 100 cells with every mark | 1280x720 | 45 | 72 | 881 |
| the same | 844x390, notch | 33 | 61 | 881 |

All under the budget of 100 for a scene, with the world's 17 to 19. **How:** a grid made of one control per cell costs several draw calls a cell, because the renderer
starts a new one at every change of texture and at every change from nine-patch to sprite, and a frame and its words use different textures (the kit's gallery: 256
controls, 131 draw calls). So the tree, the bar, the cost table, the cards, the cells, the filter chips and the comparison are **painted controls** (`KitCanvas` with a
`KitPainter`, `client/Scene/Kit/KitPaint.cs`; `KitGrid`, `KitChipBar`, `KitCompareView` in `KitGrid.cs`): each collects what it draws and flushes it kind by kind (the
atlas's nine-patches, its sprites, plain lines, the pictures, the atlas pieces over pictures, then the words sorted by size and font), with touch targets that draw
nothing. A painted control costs about 5 to 9 draw calls whatever its length, and inside a scroll container it paints only the rows in view (`KitCanvas.Window`), so 38
cards or 100 cells cost what the window shows. **Icons:** the themes ship each icon as a file of its own, so every different icon in view was a draw call of its own
(measured before the sheet, with the bundle's real icons in the samples: Skills 68, Buy 72, Sell 100 added at 1280x720, the Sell frame at 127). The skin now copies
an icon's pixels onto one **icon sheet** the first time a painted control draws it (`UiSkin.TryIconRegion`: a 1024 x 1024 image, 4 MB on the GPU, 225 cells of 64 x 64
with a clear pixel between them; sent to the GPU once per draw that added icons), and every icon on the sheet is drawn from that one texture: one draw call for all
the icons of a painted control. An icon larger than 64 x 64, or one past the sheet's room, is still drawn from its own file. The table above is with the sheet and
the bundle's real icons. What is left is the kit's node
controls around them (the frame, the title bar's buttons, the detail sheet's labels and buttons: about two draw calls for each box with words). **Per frame:** a panel
that is open and unchanged draws nothing and its refresh allocates **0 bytes** (240 refreshes each, measured headless by `-Run ui`, with a skill selected and with an
item picked); the skill panel no longer follows the book's cooldown counter. A redraw happens once per change (a selection, the server's list, the bar's order, a scroll
step) and allocates only for words it has not measured before. **Open:** the sheet is a second copy of each icon it holds (the file's own texture stays loaded for the
HUD and the panels not yet redrawn); an icon set shipped as one atlas with `region`s in the manifest would make it unnecessary, which is the icon task's to decide.
**Not measured:** any phone (ADR-002 row 112).

**Bag and storage on the kit (T-1046, §7.4), measured** the same way (`run-e2e.ps1 -Run shots -Windowed`, the sample states `bag`, `bag-worn`, `bag-full`, `storage`,
`storage-empty`; the playing HUD alone adds 10 draw calls):

| State | Window | The panel adds | Whole frame | UI nodes |
|---|---|---|---|---|
| Bag: the doll, 19 cells, gear picked with its comparison, pips, the crafter's stamp and three actions | 1280x720 | 59 | 86 | 901 |
| the same (the Items page beside the sheet) | 844x390, notch | 48 | 77 | 901 |
| Bag: a worn slot picked | 1280x720 | 55 | 82 | 901 |
| the same (the Worn page) | 844x390, notch | 36 | 65 | 901 |
| Bag: full and heavy, 90 carried cells with every mark | 1280x720 | 59 | 86 | 972 |
| the same | 844x390, notch | 49 | 77 | 972 |
| Storage: both grids full (100 entries a side), a stack on its way in | 1280x720 | 58 | 85 | 1,172 |
| the same | 844x390, notch | 49 | 76 | 1,172 |
| Storage: nothing stored | 1280x720 | 44 | 71 | 1,172 |

All under the budget of 100 for a scene and the task's target of 60 for a panel. The grids, the doll and the bag's footer are painted controls (`KitGrid`,
`EquipmentDoll`, `BagFooter`): two full grids of 100 entries cost what the rows in view cost. What is left is one draw call or two for each label, tab and button of
the sheet, the tabs and the title bar; the bag's Outfits, risk mode, Use, Equip and Upgrade buttons have words and no glyph for that reason (a glyph is a draw call
of its own between the button's box and its words). The doll shows the ID card's still, so the bag adds no viewport render, open or closed. A quiet frame: 240
refreshes of the open bag and of the open storage window with nothing changed allocate 0 bytes (the `ui` run checks both), and a full redraw of the storage window
takes about 0.2 to 0.5 ms of main thread once per change. Not measured on a phone (ADR-002 row 112).

**Chibi hand-painted look (ADR-006, T-1037): targets, not measured.** The game's own theme uses a hand-painted texture on every model (THEMES.md §1.12), so textures
enter the budget for the first time: the placeholder theme has none. The figures below are the proposals of the concept sheets ADR-006 was decided from. They are
**targets pending measurement on a reference phone in T-1036**, not requirements; the requirements stay the table at the top of this section and the per-model limits
`validate` checks (§8, THEMES.md §1).

| Model | Triangles: target (hard limit) | Texture: target (hard limit) |
|---|---|---|
| Player, dressed | 4,500 near, 1,800 far (5,000 and 2,000) | A share of one 1,024² character image: about 256² for a job's pieces, 128² a face, 128 × 256 a hairstyle (one image of at most 1,024² for all of a character's parts) |
| Weapon or other worn piece | 500 (1,000) | On the character image |
| Monster with one level of detail | 800 to 1,800 (2,000 without a far mesh) | 256²; 512² where a face blurs close up (1,024²) |
| Static prop | 500 (2,000) | 128²; 256² where needed (1,024²) |

Expected, and to be measured: a character stays one surface while every part uses the one image with the same settings (THEMES.md §1.9); a second character image is
one more draw call for every character, 40 more with 40 on screen. A textured prop cannot join an untextured merged map mesh such as the office floor's, so it costs
one draw call of its own there. A 256² image is about 0.26 MB and a 1,024² one 4 MB uncompressed; textures are VRAM-compressed on import (§8), so the memory on a
phone is not these figures. The game's theme pack gets a size budget of its own after that measurement; the placeholder theme's 3 MB test budget is unchanged.

**The first generated model, measured (T-1036, desktop, not a phone).** The Exhaust Cloud from `tools/meshgen` (THEMES.md §7) in `themes/office`: **1,652 triangles**
(card 1,600, limit 2,000, one level of detail), one unlit material, a **256²** base colour image (256 KB as RGBA8, 341 KB with mipmaps; 43 KB at 4 bits a texel, ETC2 or
ASTC 4x4, if imported VRAM-compressed), a 163 KB file, the whole mesh on the `blob` rig. **One surface a cloud** and no outline pass (`"outline": false`), where the
placeholder it replaces was one surface plus the outline overlay near the camera. A tour on the skywalk (1280x720 windowed, integrated AMD GPU, `--e2e-tour` with
a player standing among 2 to 4 clouds): **30 to 42 draw calls** and at most 22.8k triangles in the frame (budget 100 and 150k). The same stops with `--set theme=default`
(the placeholder cloud and the flat UI fallback) drew 56 to 62, so the two runs differ mostly in the UI, not the cloud. Not yet measured: a phone; the texture as Godot
imports it outside the editor (a headless import kept it lossless, so a desktop holds the 341 KB figure; VRAM compression on import is for the export to settle).

**Recipe effects, batch a (T-1092, D-1091, desktop, not a phone).** Every recipe effect on screen is **one** `MultiMesh` of up to 160 quads (`max_effects` 10 effects of at most 16 sprites) (`client/Scene/FxBatch.cs`)
sampling the shared 256x256 sheet (`vfx.fx_sheet`, 16 cells, about 27 KB): one draw call however many play, and no ribbon pass yet (batch a needs none; the brief's
second call is for batch b's chains). Measured on Intel UHD Graphics (CML GT2), Linux, `tools/loadtest --bots 30 --fighters 0.7`, client `--measure 20 --fight`
(30 fps cap), before = HEAD 33d9670, after = this change:

| Run | Resolution | fps | Draw calls avg / max | Recipe effects at once |
|---|---|---|---|---|
| before | 1280x720 | 30.0 | 58.2 / 68 | (none: one model per effect) |
| after | 1280x720 | 30.0 | 55.6 / 73 | 3 playing, 9 sprites |
| before | 844x390 | 18.8 (screen locked) | 53.4 / 59 | (none) |
| after | 844x390 | 30.0 | 51.7 / 65 | 5 playing, 15 sprites |
| after, `--measure-fx` (every batch a family fired on top) | 1280x720 | 30.0 | 66.3 / 78 | 8 playing, 46 sprites |
| after, `--measure-fx` | 844x390 | 22.6 | 78.5 / 89 | 9 playing, 56 sprites |

The fight runs before and after are within the run-to-run spread (the crowd on screen differs between runs); the `--measure-fx` runs are a stress case with seven
families firing every 0.3 s on top of the fight and stay under the budget of 100. The pool and the sprite buffer are fixed: `EffectBatchTests` checks that playing and
updating allocate nothing a frame. Screenshots: `meshgen-out/screenshots/fx-a-*.png` (one per family). Not measured on a phone (ADR-002 row 112).

**Recipe effects, batch b (T-1092, desktop, not a phone).** Still one draw call for every recipe effect: batch b's lines (a chain's zig-zag, a pull's cable, a dash's
streak) are **beams** in the same multimesh (a quad stretched between two points and turned about its length to face the camera, `FxSprite.Beam`), so the ribbon
pass the brief allowed for is not needed. An aura's lasting ring is one more instance of the ground-zone decal multimesh (at most 16 rings, `AuraRings`), so it adds
no draw call either; collecting the rings each frame allocates nothing (`EffectBatchTests`). Measured as batch a (same machine, `tools/loadtest --bots 30 --fighters
0.7 --spare-slots 2`, client `--measure 20 --fight`, 30 fps cap); compared with batch a's rows above rather than re-measured before (the crowd on screen differs
between runs):

| Run | Resolution | fps | Draw calls avg / max | Recipe effects at once |
|---|---|---|---|---|
| batch b | 1280x720 | 30.0 | 59.4 / 68 | 4 playing, 12 sprites (20 entities on screen) |
| batch b | 844x390 | 30.0 | 71.1 / 85 | 3 playing, 12 sprites (19 on screen, peak 27) |
| batch b, `--measure-fx` (all 15 families fired on top, a chain hopping to 2 more) | 1280x720 | 29.7 | 54.1 / 69 | 8 playing, 43 sprites |
| batch b, `--measure-fx` | 844x390 | 30.0 | 61.3 / 71 | 7 playing, 43 sprites |

Every run stays under the budget of 100. The fight on the starter map has no aura monster, so its rings were measured in the `--measure-fx` gallery: the aura frame
with its ring on the ground draws 46 calls at 1280x720 and 68 at 844x390, the same spread as the frames before and after it. Screenshots:
`meshgen-out/screenshots/fx-b-*.png` (`fx-b-fx-<resolution>-fx-<family>.png` one per family). Not measured on a phone (ADR-002 row 112).

**Recipe effects, batch c (T-1092, desktop, not a phone).** Lasting looks are drawn in the same one multimesh as the one-shots (room for 8 more looks of at most 4
sprites, 32 quads), and the pips replaced the status dots in their multimesh, so batch c adds **no draw call**. **There is no phone on this machine**: the closest
desktop stand-in is the same laptop as batches a and b (Intel UHD Graphics CML GT2, Linux, Godot 4.7.2 Mobile renderer, a window of the phone's 844x390 at the
default zoom, 30 fps cap). Measured with `tools/loadtest --bots 30 --fighters 0.7 --spare-slots 2 --port 7791` and the client's `--measure 20 --fight` (15 s
sampled), on top `--measure-fx` (every family fired every 0.3 s) or the new `--measure-lasting` (measuring only: every living entity in view is given a lasting
control and a lasting shield status, picked from the bundle by their recipes, through the delta path, re-sent every 20 frames, so the crowd wants far more lasting
looks than the cap):

| Run | Resolution | fps | Draw calls avg / max | Entities on screen avg | Recipe effects at once | Lasting looks shown / wanted (max) |
|---|---|---|---|---|---|---|
| fight | 1280x720 | 29.9 | 55.6 / 63 | 16.0 | 4 playing, 12 sprites | 0 / 0 |
| fight | 844x390 | 30.0 | 65.7 / 79 | 13.5 | 5 playing, 17 sprites | 0 / 0 |
| `--measure-fx` | 1280x720 | 30.0 | 62.5 / 74 | 16.9 | 7 playing, 42 sprites | 0 / 0 (3 starts merged) |
| `--measure-fx` | 844x390 | 30.0 | 82.0 / 92 | 25.0 | 7 playing, 38 sprites | 0 / 0 (3 starts merged) |
| `--measure-lasting` (crowd) | 1280x720 | 30.0 | 55.3 / 74 | 12.7 | 6 playing, 37 sprites | **8 / 36** (38 statused, 68 pips) |
| `--measure-lasting` (crowd) | 844x390 | 30.0 | 51.3 / 61 | 12.1 | 8 playing, 43 sprites | **8 / 42** (44 statused, 80 pips) |

The cap holds: never more than 8 lasting looks however many want to show (36 and 42). The crowded fight's draw calls match the plain fight's (the looks and pips
add instances, not calls). The `--measure-fx` run at 844x390 had the most entities on screen of any run (25 on average, peak 28), which explains its 82 / 92: still
under the budget of 100. (`--measure-fx` starts statuses directly, so its lasting column is 0; its 3 merged starts are the one-start-per-body rule at work.) The
frame path allocated 27 to 100 KB over 300 frames with no message in these runs, the same range as batch b; `LastingLookTests` checks that collecting the looks,
drawing the loops and the pips allocate nothing a frame. Screenshots: `meshgen-out/screenshots/fx-c-<run>-<resolution>.png`, `fx-c-lasting-<resolution>-lasting.png`
(the crowd with its loops faded in and its pips) and `fx-c-fx-<resolution>-fx-<family>.png`. Not measured on a phone (ADR-002 row 112).

## 10. Networking on mobile

- **TLS required:** `wss://` everywhere except local dev. Cleartext `ws://` is allowed only in
  debug builds, and **the client enforces that itself** (T-216): Godot's WebSocket uses native sockets, which Android's network-security
  config and iOS ATS do not police. A release build shows a refusal screen for a `ws://` or invalid server address and opens no socket;
  the allowance is set once at start-up from the engine's debug-build flag and cannot be changed by `client_settings.json` or the command line
  (`TransportPolicy`, MOBILE_BUILD §8.4). The iOS preset still states ATS explicitly; no Android network-security config is shipped (it would need the Gradle export and would not cover these sockets).
- **Disconnects are normal.** When a socket drops or the app is backgrounded, the server keeps
  the character in the world for a grace period (`grace-period-ms`, server config, default 60 s), then saves it and logs it out.
- **Resume** (T-210): the client reconnects with a resume token and receives a full snapshot, then deltas (lifecycle step 6 below).
- **Statuses on the wire** (T-501). Every view record carries the entity's active statuses, `statuses: [{id, stacks, left_ms, debuff}]` (left out when none;
  `debuff` only when true; `left_ms` = simulated ms left at the message's tick), and a delta's `changed` carries the whole list when one starts, stacks, is
  refreshed or ends (empty when none is left). Never per tick: the client counts down itself. Never a chance, a number, an interval, tags, `prevents_*` or
  the applier (the bundle already says buff or debuff; it is repeated so a marker needs no lookup). The client shows the own character's statuses as icons
  under its bars (the bundle's `icon`, else the first letter of the name, §7.7), a dot above every other character with any (one multimesh: one draw call),
  and plays the status `vfx` key once when one starts. Status damage arrives in `hits` with the result `status`: a number, no swing. A monster's cast is an
  event on the server only (`SkillCastStarted`); cast bars are T-502.
- **A monster's phase on the wire** (T-1046). A view record carries `phase`: how many of the monster's phases have begun in this fight (1 for the first), left out
  while none has; a delta's `changed` carries it when it changes (`{"id":7,"phase":2}`; `"phase":0` when the fight started over because the monster went home
  and `ai.heal_on_return` healed it). It is a view field like `statuses`, not a message of its own: whoever sees the monster is told, nobody else is, and a
  client that comes into view mid-fight gets the number with the record. The AI does not send anything: it raises `BossPhaseChanged` (§6.6) and the AOI, which
  already listens to the bus for what an entity does not carry, keeps the number and reports the change in the same tick. Only the number goes out: never a
  threshold, never how many phases a monster has, never what a phase does. Whether the monster is a boss is the bundle's `boss` flag (§5.4). The client keeps
  `Phase`, `PhaseVersion` and `PhaseBeganCount` on its entity (the last counts only the phases it saw begin, so the HUD's cue does not play for a boss met
  mid-fight). Cost: 18 bytes in a delta that goes out anyway (the hit that crossed the threshold is in it), once per phase per observer; 10 bytes in a record
  of a monster in a phase; nothing for every other entity.
- **Snapshot / delta shape** (T-204, T-307, T-401): a view record is `id, kind, display_key, cell, facing, next, speed, hp, dead` (`next` and
  `speed` only while walking, `hp` only for entities that fight, `dead` only when true; a ground item adds `quantity` and `mine`; a player adds `weapon`, its
  weapon type, and `worn`, the item ids it wears that have a worn visual, left out when empty: the client finds the visuals in its bundle for T-403, and never gets stats; and, in a snapshot or an `appeared` entry only,
  `appearance`, its looks as ids, T-705; and `outfit`, the outfits it shows by slot, in every record and, when they change, in a change, T-708); a delta is
  `appeared` (records), `changed` (id + changed fields only), `disappeared` (ids), each ordered by entity id, plus `hits` and `vitals`.
  A walker produces one change per cell reached, not per tick; the client interpolates from `cell` to `next`.
- **Combat on the wire** (T-307). Others' HP is a fraction rounded to 0.01 (`hp`), sent only when that rounded value changes, so exact HP
  never leaks; the owner gets its exact `hp/max_hp/sp/max_sp` as `vitals` in every snapshot and in a delta when they changed. `hits` is one
  batch per tick per observer: every attack whose attacker or target is in view (after the crowd cap, §3), `[attacker, target, amount, result]`. A death is the `dead`
  flag (a dead monster stays in view until the spawner removes it). A ground item says only whether this client may pick it up now
  (`mine`): the priority holder and the loot timers stay on the server. The owner alone gets `exp` (after every snapshot and on every change),
  `level_up`, `you_died`, `respawned` and `attack_stopped`; a refused attack comes back as `rejected` with an "Attack reasons" term.
- **Latency:** the client renders ~2 ticks behind the newest snapshot and interpolates; the own character's walk is predicted from the tap with no delay (T-1063, §7).
  It tolerates cellular jitter and does not predict combat.
- **Bandwidth:** JSON first. Switch to MessagePack if measured traffic exceeds the §9 budget. Measured (T-205): 50 loopback
  clients walking in each other's view receive 8.1 KB/s each on the wire (payload + WebSocket header). With combat (T-307: 20 of
  the 50 auto-attacking gel slimes nonstop, 30 walking; about 52 entities and 15 hits per second in every view) it is 6.9–7.2 KB/s, so
  full keys and JSON stay; no key shortening or distance rate limit on `hits` was needed.
  **Load test (T-214, `tools/loadtest`):** a real server process with bots on the same machine (Ryzen 7 7735U, 8 cores, Release
  build), half walking and half fighting on the start map, 60 s measured after a 30 s warm-up. Per-client payload: 5.2 KB/s at 50
  bots, 9.3 KB/s at 100, 15.3 KB/s at 200 (everyone in everyone's view, so 200 is over the §9 budget, which assumes 50 visible).
  **permessage-deflate** (`--net-compression`, off by default): at 50 bots it cut the wire from 5.16 to 0.79 KB/s per client (−85%),
  but server CPU went from 6.6 to 12.0 ms per 100 ms tick (+5.5 ms, mostly on the send threads, not the tick) and memory by about
  0.3 MB per connection. The rule was ≥ 30% for < 1 ms/tick, so it stays off; turn it on per server if bandwidth matters more than
  CPU. Shared serialized delta pieces were not built: the view sinks cost 1.5 ms/tick at 100 observers (rule: build above 2 ms);
  4.4 ms at 200.
  **Crowd cap (T-215, §3):** same load test and machine. At 200 bots the per-client payload (mean / p50 / max) went from 13.4 / 16.7 / 18.2
  KB/s to 7.2 / 9.1 / 9.8 and 7.3 / 9.2 / 9.95 (two runs) at `aoi.max_visible` 50. A cap of 60 gave 8.5 / 10.6 / 11.3 and 80 gave 10.7 / 12.6 / 13.4. Hits are why it does
  not fall in step with the view: a hit is sent when either side is in view, so crowds around shown monsters still arrive. At 50 bots, whose
  views hold 61–78 entities (bots, monsters, ground items) before the cap, it went from 5.4 to 4.4 KB/s. So the cap applies there too.
  **Reservations (T-217, §3):** same load test and machine, after the T-309 rebalance, 2–4 runs each. Max per-client KB/s and mean kills / deaths per
  run: at 200 bots, no cap 18.2–20.4 and 2062 / 189, distance only 10.1–10.2 and 1510 / 70, reservations 8.1–8.3 and 1935 / 160. At 50 bots, no cap
  6.1 and 665 / 37, distance only 4.9–5.2 and 437 / 50, reservations 4.9–5.3 and 650 / 29. The runs are noisy (at 50 bots with reservations, 387–797 kills
  and 11–46 deaths), but both kills and deaths move back toward no cap, and the payload fell.
- **Gateway** (`Game.Server/Net`, T-205): Kestrel WebSockets on one path (`/ws`). In development it listens on loopback with plain
  `ws://`; otherwise it listens on every interface with TLS only (a `.pfx` set in config; the server refuses to start without one).
  All ports, limits and timeouts are in `GatewayOptions`, which has defaults and can be overridden with `--net-<name>` or
  `GAME_NET_<NAME>`. They are server config, not content.
- **Messages** (contracts in `Game.Shared/Protocol`, JSON mapping in `Game.Server/Net/ProtocolJson`; the mapping is written by hand,
  with no reflection, so the client can compile the same file). Every message is one JSON text frame with a `type`. Cells are
  `[x,y]`, speeds are rounded to 0.01, and unknown fields are ignored. The protocol version is sent in `hello`.

  | type | direction | fields |
  |------|-----------|--------|
  | `hello` | C→S (first) | `version`, `content` (the hash of the client bundle, §5.4; optional in development), and exactly one of: `session` and `character` (an account's session token and its character's id, T-701), `resume` (a resume token), `name` (the dev login, development only) |
  | `move` | C→S | `cell` (a request; it may come back `rejected`) |
  | `stop` | C→S | — (stops walking **and** auto-attacking: a stop while standing still has no movement event, so combat could not see it) |
  | `attack` | C→S | `target` (an entity id the client sees; a request, it may come back `rejected`). T-1026: a monster or a player; combat refuses a player (`invalid_target`) unless the two are on different sides of a map where teams fight (§6.19) |
  | `stop_attack` | C→S | — |
  | `respawn` | C→S | — (ignored while alive) |
  | `ping` | C→S | `seq` |
  | `logout` | C→S | — (leave now: `bye logout`, the character is removed on the next tick, no grace period) |
  | `pick_up` | C→S | `target` (a ground item the client sees; it walks there first; may come back `rejected` with an "Item reasons" term) |
  | `use_item` | C→S | `entry` (an inventory entry id) |
  | `equip` | C→S | `entry`, optional `slot` (an "Equipment slots" term; without it the server picks) |
  | `unequip` | C→S | `slot` |
  | `drop_item` | C→S | `entry`, `quantity` (onto the character's cell, for anyone) |
  | `insert_card` | C→S | `entry` (the equipment entry, carried or worn), `card` (the card entry); for good (T-402) |
  | `refine` | C→S | `entry` (an equipment entry, carried or worn); the outcome comes back as `inventory_changed` (`refined`) then `refine_result` (T-402) |
  | `use_skill` | C→S | `skill`, optional `level` (up to the learned level), `target` (an entity id in view) or `cell` (ground); a request, it may come back `rejected` (T-502) |
  | `learn_skill` | C→S | `skill` (spend one skill point) (T-502) |
  | `change_job` | C→S | `job` (T-502) |
  | `raise_stat` | C→S | `stat` (a primary stat id), `amount` (steps of +1, default 1, at most 99) (T-503) |
  | `talk` | C→S | `target` (an NPC entity in view): the server walks the character into `dialogue.talk_range` and starts its dialogue; a request, it may come back `rejected` with a "Dialogue reasons" term (T-601) |
  | `dialogue_choice` | C→S | `index` (a shown choice's index from `dialogue`; 0 at a node without choices) (T-601) |
  | `dialogue_close` | C→S | none: end the dialogue and any service it opened (T-601) |
  | `shop_buy` | C→S | `item` (a stock item id), `quantity`: buy from the open shop; the price is the server's. Comes back `inventory_changed` (`shop_buy`, with the new `currency`) or `rejected` (`intent` `shop_buy`, `reason` an "Item reasons" term, `item`) (T-603) |
  | `shop_sell` | C→S | `entry` (a carried inventory entry), `quantity`: sell to the open shop at the item's sell price. Comes back `inventory_changed` (`shop_sell`) or `rejected` (`intent` `shop_sell`, `entry`) (T-603) |
  | `storage_deposit` | C→S | `entry` and `quantity`, or `currency` (exactly one of the two), while a `storage` service is open: answered by `storage` once it landed and `inventory_changed` (`storage`), or `rejected` (`intent` `storage_deposit`, a "Storage reasons" term, `entry`) (T-818, §6.8.1) |
  | `storage_withdraw` | C→S | `entry` and `quantity`, or `currency`: as `storage_deposit` (T-818) |
  | `abandon_quest` | C→S | `quest`: drop an active quest, its progress is lost; may come back `rejected` (`not_active`, with `quest`) (T-602) |
  | `track_claim` | C→S | `track` and either `points` (claim that milestone of the daily track for today) or `voucher: true` (use a catch-up voucher on the track's missed day), never both; may come back `rejected` with a "Track reasons" term (T-1016, §6.14) |
  | `duo_card` | C→S | `playstyle`, `shift`, `voice` (option ids, each may be left out), `tags` (option ids), `looking`: store the own profile card. `duo_refused` `invalid_card` for anything the content does not list (T-1019, §6.16) |
  | `duo_discover` | C→S | `page`: a page of the characters looking for a duo; answered with `duo_list` |
  | `duo_ask`, `duo_answer` | C→S | `name` or `target` (an entity id of the list), exactly one; `accept`: ask a character to bond, answer the ask one has |
  | `duo_break`, `duo_check_in`, `duo_teleport`, `duo_revive` | C→S | no fields: break the bond at once; check in with the partner; teleport to it; revive it. A refusal is a `duo_refused` with a "Duo reasons" term |
  | `start_autopilot` | C→S | `quests` (active quest ids, in the order to play), `skills` (`[["skill.x",level],...]`: the shortcut slots in order; level 0 = the learned one; may be left out). Replaces a run in progress; may come back `rejected` with an "Autopilot reasons" term and the `quest` or `skill` (T-604). With `battle` (an "Auto-battle filters" term; `quests` then empty or left out) it starts auto-battle around the cell the character stands on; refusals may also carry an "Auto-battle reasons" term (T-811). With `support` (a party member's entity id; no quests, no `battle`) and the optional `heal_below` (percent) and `assist` (bool) it starts support mode, or changes its options when one runs; refusals may also carry a "Support reasons" term (T-1097) |
  | `stop_autopilot` | C→S | none: switch it off; ignored when it is off (T-604) |
  | `set_outfit` | C→S | either `slot` (an "Outfit slots" term) and `outfit` (left out: nothing), or `hidden` (true hides every outfit, false shows the choices again); a request, it may come back `rejected` (`intent` `set_outfit`, an "Outfit reasons" term, `slot`, `item` the outfit) (T-708) |
  | `chat` | C→S | `channel` (a "Chat channels" term a player may send on), `to` (a whisper's character name, any letter case), `text`: an intent; the server answers with `chat_line` to everyone it reaches (the sender included) or `chat_refused` (T-901, "Chat" below) |
  | `block` | C→S | `name`: that character's lines no longer reach this account; answered by `chat_state` or `chat_refused` (T-901) |
  | `unblock` | C→S | `name` (T-901) |
  | `report` | C→S | `line` (a `chat_line`'s number this client received): the server stores its own copy of the line; answered by `chat_reported` or `chat_refused` (T-901) |
  | `party_invite` | C→S | `name` (a character's name) or `target` (a player's entity id on this map), exactly one: answered by `party_notice` `invite_sent` or `party_refused` (T-902, §6.9) |
  | `party_answer` | C→S | `accept` (true or false): the invite this character has |
  | `party_leave` | C→S | (none): leave the party |
  | `party_kick` | C→S | `target` (a member's entity id), leader only |
  | `party_lead` | C→S | `target` (a member who plays now), leader only |
  | `trade_ask` | C→S | `target` (a player's entity id on this map instance): answered by `trade_notice` `ask_sent` or `trade_refused` (T-903, §6.10) |
  | `trade_answer` | C→S | `accept` (true or false): the ask this character has |
  | `trade_offer` | C→S | `entry` (a carried entry's id), `quantity` (0 takes it out): replaces that entry's line in this side's offer |
  | `trade_currency` | C→S | `currency` (0 to what it carries): the currency in this side's offer |
  | `trade_lock` / `trade_unlock` | C→S | (none): lock this side's offer / unlock both |
  | `trade_confirm` | C→S | `version` (of the `trade` message whose offers the player saw); `stale` when they changed since |
  | `trade_cancel` | C→S | (none): end this character's ask or trade |
  | `guild_found` | C→S | `name`, `emblem` (a `guild_emblems` key): answered by `guild` and `guild_news` `founded`, or `guild_refused` (T-904, §6.11) |
  | `guild_invite` | C→S | `name` or `target` (a player's entity id on this map), exactly one: answered by `guild_news` `invite_sent` or `guild_refused` |
  | `guild_answer` | C→S | `accept`: the invite this character has |
  | `guild_leave` | C→S | (none) |
  | `guild_kick` | C→S | `member` (a member number) |
  | `guild_rank` | C→S | `member`, `rank` (a rank place, 1 or more) |
  | `guild_ranks` | C→S | `ranks` (`[{"name":"Officer","permissions":["invite"]},...]`, the places below the leader's), leader only |
  | `guild_lead` | C→S | `member`, leader only |
  | `guild_notice` | C→S | `text` (empty clears it) |
  | `guild_storage_open` | C→S | none: answered by `guild_storage` (T-905, §6.11); also starts or renews the lease under which others' moves are sent (T-810) |
  | `guild_deposit` | C→S | `entry` and `quantity`, or `currency` (exactly one of the two; `storage_deposit`): answered by `guild_storage` once it landed, or `guild_refused` (T-905) |
  | `guild_withdraw` | C→S | `entry` and `quantity` (`storage_items`), or `currency` (`storage_currency`): as `guild_deposit` (T-905) |
  | `welcome` | S→C | `version`, `id` (your entity), `map`, `tick_rate`, `content` (the server's content hash, §5.4), `token` (a new resume token) |
  | `snapshot` | S→C | `tick`, `map`, `id`, `entities` (view records), `vitals` (own `hp`, `max_hp`, `sp`, `max_sp`). Replaces the view; a new `map` means you changed maps. A monster's record has `phase` when one of its phases has begun (T-1046, below). `zones` (T-1081): every ground zone in view, as in a delta |
  | `delta` | S→C | `tick`, `appeared` (records), `changed` (id + changed fields; `"next":null` = stopped), `disappeared` (ids), `hits` (`[attacker,target,amount,"hit"|"crit"|"miss"]`, and the skill id as a fifth element when a skill's effects dealt it, T-1092), `uses` (T-1092: `[caster,"skill",target|null,x,y]`, skills used in view that hit nothing: the target, the caster for a self skill, null for a ground skill, and the cell; never effects, numbers or elements, and never a use that placed a `hidden` zone, whose hits then carry no skill id either, T-1105), `casts` (`[caster,"skill",ms]`: a cast with a cast time began in view; never costs or numbers), `cast_ends` (`[caster,"skill","done"|"cancelled"|"interrupted"]`), `vitals` (when changed), `zones` (T-1081: ground zones that came into view, `[id,x,y,radius,friend,ms,arm_ms,"vfx"|null]`: centre cell, radius in cells (a square, Chebyshev), `friend` when its caster is on your side, ms left to its end by time, ms until it arms, the skill's vfx key; never its effects, numbers or caster, and never a `hidden` zone), `zones_gone` (ids of zones that ended or left view); empty ones left out |
  | `rejected` | S→C | `intent` (`move`, `attack`, an item intent, or `use_skill`, `learn_skill`, `change_job`, `raise_stat`, `talk`, `dialogue_choice`), `reason` (a `MoveRejected`, "Attack reasons", "Item reasons", "Skill reasons" or "Dialogue reasons" term), `cell` (move), `target` (attack, `pick_up`, `use_skill`, `talk`), `entry` (`use_item`, `equip`, `drop_item`; the equipment entry for `insert_card`, `refine`), `slot` (`equip`, `unequip`), `skill` (the skill, or for `change_job` the job), `quest` (a refused quest start, `intent` `dialogue_choice`, or `abandon_quest`; a "Quest reasons" term, T-602), `item` (a refused `shop_buy`, T-603) |
  | `attack_stopped` | S→C (owner) | `target`, `reason` (an "Attack reasons" term) |
  | `exp` | S→C (owner) | `base_level`, `base_exp`, `base_next`, `job_level`, `job_exp`, `job_next` (`*_next` = EXP the level needs, 0 at the cap) |
  | `level_up` | S→C (owner) | `base_level` or `job_level` (one message per level reached) |
  | `you_died` | S→C (owner) | `killer` (entity id, if any); send `respawn` to come back |
  | `respawned` | S→C (owner) | `map`, `cell`, `hp`; a snapshot of the respawn point follows |
  | `inventory` | S→C (owner) | `rev`, `slots` (most entries), `weight`, `weight_limit`, `load` (a "Weight states" term), `currency` (T-602), `entries` (`[{id, item, quantity, slot?, cards?, refine?, crafter?}]`, by id; `cards` and `refine` only when the equipment has any, and only ever to the owner; `crafter` (T-1022) is the current name of the character whose skill refine last succeeded on it, left out when there is no stamp or that character is gone). After every snapshot (join, resume, warp, resync); it replaces what the client had |
  | `inventory_changed` | S→C (owner) | `rev` (one more than the last), `cause` (an "Inventory changes" term), `item`, `weight`, `weight_limit`, `load`, `currency` (T-602), `entries` (added or changed, as they are now), `removed` (ids); empty lists left out. A client that sees a gap in `rev` keeps what it has until the next `inventory` |
  | `refine_result` | S→C (owner) | `entry`, `item`, `result` (a "Refine results" term: `success`, `keep`, `down`, `break`), `refine` (the level now; what it had when it broke) |
  | `dialogue` | S→C (owner) | `npc` (entity id), `speaker` (an `npc.*` id: name, title and portrait are in the display bundle), `portrait` (a key overriding the speaker's, if any), `text`, `choices` (`[{index,text}]`, the shown ones), `more` (only with no choices: the dialogue goes on after this node), `wait_ms` (T-1017, only when above 0: milliseconds before the server takes a choice or a continue of this node, §6.15) (T-601) |
  | `dialogue_ended` | S→C (owner) | `reason` (a "Dialogue end reasons" term) (T-601) |
  | `service_opened` | S→C (owner) | `service` (a "Service ids" term), `npc` (T-601; 0 when the character's own skill opened it, T-1022) |
  | `shop` | S→C (owner) | `npc`, `shop` (the `shop.*` id), `max_quantity`, `stock` (`[{item, price}]`, in display order), `sell` (`[{item, price}]`: what a shop pays per unit for every item it buys). Sent right after `service_opened` for the `shop` service (T-603) |
  | `storage` | S→C (owner) | `size` (`storage.max_entries`), `currency`, `entries` (inventory entry records, oldest first): the account's personal storage, after `service_opened` for the `storage` service and after every landed move (T-818, §6.8.1) |
  | `quest_log` | S→C (owner) | `active` (`[{quest, step, objectives:[{type, target?, have, need}], held?}]`, by id; `step` indexes the bundle's step texts), `completed` (quest ids), `offer`, `turn_in` (NPC ids for the markers). After every snapshot and whenever the markers change; it replaces what the client had (T-602) |
  | `track` | S→C (owner) | `now` (the calendar's time, left out while unknown) and `tracks`: `[{id, name, points_name, points, max, resets_at?, entries:[{quest, points, done?}], milestones:[{points, name?, claimed?}], voucher_name?, vouchers?, missed?}]`, by id: the character's daily tracks, display only. After every snapshot when the content has a track, and whenever one changes (T-1016, §6.14) |
  | `duo_profile` | S→C (owner) | `duo`: `{playstyles, shifts, voices, tags: [{id, name}], max_tags, card: {playstyle?, shift?, voice?, tags?, looking?}}`: what a card may say and the own card. At every welcome and after a card was stored (T-1019, §6.16) |
  | `duo` | S→C (owner) | `duo`: `{partner?: {name, id?, online?, map?, dead?}, affinity, level, level_name?, level_at, next_at?, today, checked_in?, cap, unlocks: [{kind, name, level, unlocked?, cooldown_ms?}], rebond_ms?}`; without a bond only `cap`, `unlocks` and `rebond_ms`. At every welcome and whenever any of it changes; a cooldown's countdown is the client's |
  | `duo_list` | S→C (owner) | `duo`: `{page, more?, entries: [{id, name, playstyle?, shift?, voice?, tags?}]}`: one page of the discover list |
  | `duo_asked`, `duo_notice`, `duo_refused` | S→C | `from`, `name`, `expires_in`; `notice` (a "Duo notices" term), `name?`; `intent`, `reason` (a "Duo reasons" term), `retry_after?`, `name?` |
  | `queue_join`, `queue_leave`, `queue_answer`, `queue_look` | C→S | `dungeons?` (map ids; none: any dungeon); nothing; `accept`; nothing. Intents of the dungeon queue (T-1021, §5.3.2): the server decides |
  | `queue` | S→C (owner) | `queue`: `{state, role?, waited?, dungeons: [{id, name, needs: [{role, count}], min, max?, short?, queued?, closed?}], offer?: {name, text?}, bonus?: {name, text?}}`: the queue as this character sees it: after a `queue_look`, whenever its place changes, and with a welcome while it is queued or carries the bonus. No percent and no count of who waits |
  | `queue_match` | S→C (each member of a found group) | `queue`: `{id, name, expires_in, size, bonus?}`: answer with `queue_answer` |
  | `queue_notice`, `queue_refused` | S→C (owner) | `notice` (a "Queue notices" term), `name?`; `intent`, `reason` (a "Queue reasons" term), `retry_after?`, `name?` |
  | `risk_toggle` | C→S | `mode` (a `risk_mode.*` id), `on` (true or false). Refused as `rejected` with `intent` `risk_toggle`, a "Risk reasons" term and the mode id in `item` (T-1023) |
  | `risk` | S→C (owner) | `risk`: `{on?, cooldown_ms?, slots, notice?, reason?, modes: [{id, name, text, risk, pouch}], pouch: [{item, quantity}]}`: with every fresh view and after every change of the mode or the pouch; `notice` is a "Risk notices" term (T-1023, §6.17) |
  | `stall_open` | C→S | `stall`: `{sign, items: [[entry, quantity, price], ...]}` (at most 64 lines are read; the game's limit is `vending.max_listings`). Refused as `rejected` with `intent` `stall_open` and a "Stall reasons" term (T-1024, §6.18) |
  | `stall_close`, `stall_view` | C→S | nothing; `target` (the entity whose stall to look at) |
  | `stall_buy` | C→S | `stall`: `{target, id, entry, quantity}`: the stall id the buyer was shown, the listing's entry id and the units. **No price**: the server charges its listing's |
  | `stall` | S→C (owner) | `stall`: `{open, id?, sign?, proceeds, notice?, reason?, amount?, rules: {min_level, max_listings, max_price, max_value, fee, tax_percent, offline_seconds}, items: [{entry, item, quantity, price, cards?, refine?, crafter?}]}`: with every fresh view and after every change |
  | `stall_shown` | S→C (the asker) | `stall`: `{target, name, id, sign, open, items: [...]}`: after a `stall_view`, after each of the asker's own purchases, and with a `stale` refusal. Never the proceeds |
  | `channel_list` | C→S | nothing: the channels of the map the character stands on. Refused as `rejected` with `intent` `channel_list` and a "Channel reasons" term (`rate_limited`, `not_channeled`) (T-1025, §5.3.3) |
  | `channel_switch` | C→S | `number`: the channel to stand on. **No map and no cell**: the server moves the character to the cell it stands on. Refused as `rejected` with `intent` `channel_switch` and a "Channel reasons" term, followed by `channels` |
  | `war_look` | C→S | nothing: how the wars stand; answered with `war` (T-1026, §6.19). Every war intent is refused as `war_refused` with a "War reasons" term |
  | `war_signup`, `war_withdraw` | C→S | `war` (a `war.*`): the guild's leader signs the guild up, or takes that back, while the sign-up is open |
  | `war_join` | C→S | `war`: a place in the guild's match. **No team and no cell**: the server gives the place and puts the character at its team's base |
  | `war_leave` | C→S | nothing: leave the match the character is inside |
  | `war` | S→C (owner) | `war`: `{guild?, leader?, wars: [{id, name, description, map, phase, seconds?, team_size, guilds, signed_up?, match?: {opponent, team, own, other, inside?, over?}}]}`: after a `war_look` and whenever the guild's part changes. `map` is the map's name; `seconds` until the phase ends; `own` and `other` count the fighters inside |
  | `war_match` | S→C (owner) | `war`: `{id, team, score: [first, second], target, seconds, points: [{n, holder, contested?}], fighters?: [{e, t}]}`: to a fighter inside its match, on arrival and at most once a pulse while something changes. `fighters` (entity id and team of everybody inside) only when somebody came or went: the client keeps the list it has |
  | `war_result` | S→C (owner) | `war`: `{id, outcome, team, score, reward, currency?, items?: [{item, count}]}`: the match ended; `outcome` is a "War outcomes" term for the reader's team, `reward` a "War reward states" term |
  | `war_notice` | S→C (owner) | `notice` (a "War notices" term), `war?`, `name?` (the war's name, or the other guild's for `paired`) |
  | `war_refused` | S→C (owner) | `intent`, `reason` (a "War reasons" term), `retry_after?` (seconds, for `rate_limited`) |
  | `channels` | S→C (owner) | `channels`: `{map, current, capacity, cooldown?, list: [{n, players, party?, duo?}]}`: with every fresh view of a map with channels (none on any other map: a client forgets its list when a view of another map arrives), after a `channel_list` and with a refused switch. `cooldown` is seconds; `party` counts the other members of the reader's party on that channel; no name and no cell |
  | `quest` | S→C (owner) | `change` (a "Quest changes" term), `quest`, `state` (the quest as it is now, the shape of an `active` entry; absent for `completed` and `abandoned`) (T-602) |
  | `wardrobe` | S→C (owner) | `owned` (outfit ids the content has, by id), `chosen` (`{"<slot>":"outfit.x"}`, also while hidden), `hidden` (only when true). After every snapshot and every change; it replaces what the client had (T-708) |
  | `autopilot` | S→C (owner) | `mode` (an "Autopilot modes" term), `quest` (while running or paused; none while running or paused means auto-battle, T-811, or support mode when `doing` is `following`, `healing`, `buffing` or `assisting`, T-1097), `doing` (an "Autopilot activities" term, while running), `reason` (why it paused or ended). On change only, and once after the first snapshot of a connection that took over a character that has had a run. Never anything about monsters, spawns or routes (T-604) |
  | `skills` | S→C (owner) | `job`, `points` (unspent), `levels` (`[["skill.x",2],...]`), `cooldowns` (`[["skill.x",ms left],...]`), `jobs` (the jobs `change_job` would accept now). After every snapshot, a learn, a job change and a level (T-502) |
  | `stats` | S→C (owner) | `points` (unspent stat points), `stats` (`[["str",3,2],...]`: stat id, base value, the cost of its next +1, 0 at the maximum), `derived` (`[["atk",12],...]`: `DerivedStats.Panel`, floored from the sheet). After every snapshot, a raise, a stat reset, a level, a job change, a learned skill, a skill reset and a gear change (T-503). The client never computes a cost or a derived value |
  | `cooldown` | S→C (owner) | `skill`, `ms`: the skill went on cooldown when its cast ended (T-502) |
  | `chat_line` | S→C | `line` (its number on this server), `channel`, `from` (the sender's entity id), `name` (its character name), `to` (a whisper's receiver), `text` (the server's cleaned copy). The same bytes to everyone it reaches; never before the server took it (T-901) |
  | `chat_refused` | S→C (own) | `intent` (`chat`, `block`, `unblock`, `report`), `reason` (a "Chat reasons" term), `retry_after` (seconds: `muted`, `rate_limited`), `channel`, `to`, `line` (T-901) |
  | `chat_state` | S→C (own) | `max_length` (the longest line, UTF-16 code units), `blocked` (the names this account blocks). After every `welcome` and every block change; it replaces what the client had (T-901) |
  | `chat_reported` | S→C (own) | `line`: the report is stored (T-901) |
  | `party` | S→C (members) | `party` (its number), `leader` (entity id), `members` (`[{"id":42,"name":"Ada"},...]`, party order); in no party `{"type":"party","members":[]}`. After every change and every `welcome` (T-902) |
  | `party_members` | S→C (members) | `status` (`[{"id":43,"hp":80,"sp":100,"map":"map.x","cell":[3,4]},...]`: whole percent; `dead` and `away` only when true, `away` alone in its grace period): the other members, at most every `status-interval-ms` and only on change |
  | `party_invited` | S→C (the invited) | `from` (entity id), `name`, `expires_in` (seconds) |
  | `party_notice` | S→C | `notice` (a "Party notices" term), `name` (whom it is about) |
  | `party_refused` | S→C (own) | `intent` (a `party_*` type), `reason` (a "Party reasons" term), `retry_after` (`rate_limited`), `name` (the name an invite named) |
  | `trade_asked` | S→C (the asked) | `from` (entity id), `name`, `expires_in` (seconds) |
  | `trade` | S→C (the two) | `partner` (entity id), `name`, `version`, `mine` and `theirs` (`{"items":[{"entry":1207,"item":"item.x","quantity":3,"cards":[...],"refine":4,"crafter":"Mika"}],"currency":0,"locked":true,"confirmed":true}`, flags, cards and `crafter` (T-1022: the crafter's name, as in `inventory`) only when set): after every change |
  | `trade_notice` | S→C (own) | `notice` (a "Trade notices" term), `name` (the other character) |
  | `trade_closed` | S→C (the two) | `reason` (a "Trade ends" term), `name` (the other side), `own` (true when this side caused it); after the swap's `inventory_changed` |
  | `trade_refused` | S→C (own) | `intent` (a `trade_*` type), `reason` (a "Trade reasons" term), `retry_after` (`rate_limited`) |
  | `guild` | S→C (members) | `guild`: `{"id","name","emblem","notice","own" (this character's member number),"ranks":[{"name","permissions"}],"members":[{"member","name","rank","level","online"}]}` (`online` only when true); no `guild` field when in none. After every change, welcome and online change (T-904) |
  | `guild_invited` | S→C (the invited) | `name` (the inviter), `title` (the guild), `emblem`, `expires_in` (seconds) |
  | `guild_news` | S→C | `news` (a "Guild news" term), `name` (whom it is about) |
  | `guild_refused` | S→C (own) | `intent` (a `guild_*` type), `reason` (a "Guild reasons" term), `retry_after` (`rate_limited`), `name` (an invited character, or the name taken) |
  | `guild_tags` | S→C | `tags` (`[{"entity":42,"emblem":"icon.emblem.oak"}]`: the guild members on this map instance), when the list changes for this player |
  | `guild_storage` | S→C (own) | `size`, `currency`, `entries` (inventory entry records, oldest first), `log` (only for `storage_log`: `[{"at" (unix s),"name" (empty once erased),"move","item","entry","quantity","currency"}]`, newest first) (T-905) |
  | `pong` | S→C | `seq` |
  | `bye` | S→C (last) | `reason` (VOCABULARY "Bye reasons"), followed by the close frame |

  A view record is `{"id":7,"kind":"monster","display_key":"monster.x","cell":[3,4],"facing":"e","next":[4,4],"speed":3.51,"hp":0.37}`;
  a ground item is `{"id":9,"kind":"item","display_key":"item.x","cell":[4,5],"facing":"s","quantity":2,"mine":true}`; a player is
  `{"id":42,"kind":"player","display_key":"job.wanderer","cell":[12,12],"facing":"n","hp":1,"weapon":"dagger","worn":["item.bone_dirk"]}`; a monster with a status adds
  `"statuses":[{"id":"status.poison","stacks":1,"left_ms":7400,"debuff":true}]`.
- **Session lifecycle:**
  1. The client connects and must send `hello` within `hello-timeout-ms`.
  2. The server checks the protocol version, then the content hash (T-209): a `content` that differs from the server's ends in `bye update_required`; a missing one is accepted in development (logged as a warning) and refused elsewhere. Then it checks the login: a live session and one of its account's characters (T-701, "Accounts" below), or the dev
     login (`name`), which any environment but development refuses. The check may read the database; it runs on the session's receive loop, never on a tick. Messages that arrive meanwhile wait for it, and a
     connection that drops, times out or is shut down meanwhile leaves no slot and no character behind. A `hello` with `resume` goes to step 6.
     An account's character that the gateway does not hold is then claimed and loaded (T-702, §3): `bye load_failed`, `save_pending` or (deleted meanwhile) `login_refused` when that fails, with nothing changed.
  3. The server queues the character with `GameWorld.Spawn(..., initialize)` at `balance.yaml` `new_character`, or where a loaded one was. On the start
     instance's tick, the initializer sets its stats (from the stats pipeline), its display key (the job id) and its view sink, and
     queues `welcome`. The AOI then sends the first `snapshot` in phase 5 of that tick, and deltas follow.
  4. `move`/`stop`/`attack`/`stop_attack`/`respawn` and the item intents are parsed and checked on the socket thread (shape; a cell inside the current map; an
     attack target the client currently sees, not itself, a monster) and queued as `MoveTo`/`StopMove`+`StopAttack`/`AttackTarget`/
     `StopAttack`/`Respawn` wherever the character is now. When the connection drops, the grace period stops walking, attacking and the autopilot.
     Before a move, stop, attack, skill, item, dialogue, shop or respawn message's own intent goes `ManualInput`, which ends an autopilot run (§6.4.2); `ping`, `learn_skill`, `raise_stat`, `change_job` and `abandon_quest` do not. Warps are followed through the world's entity directory. Each session has a token-bucket rate
     limit: messages over it are dropped and counted, and sustained flooding ends in `bye rate_limit`.
  5. Malformed JSON, an unknown type, an oversize message, a wrong version, a message before `hello`, or silence longer than
     `idle-timeout-ms` all end in `bye <reason>` and the close frame.
  6. **Grace period and resume** (T-210). Every `welcome` carries a **resume token** for the character.
     - **The connection ends without `logout`** (the client closed or vanished, idle `timeout`, `too_slow`, a protocol error such as
       `malformed` or `rate_limit`, `server_error`): the character is **not** removed. It is stopped (`StopMove`, `StopAttack`), its view is detached
       (`AttachView` with no sink), and it stays where it is, visible to others, for `grace-period-ms`. When that ends it is saved and leaves
       the world (§3). A buggy or hostile message must not delete a character, so protocol errors are no exception.
       A character whose session ended before its `welcome` was queued (no token yet) is removed at once.
     - **`logout`**: `bye logout`, the close frame, and the character leaves on its instance's next tick (a saved one within a few ticks, §3); its token stops working.
     - **Resume:** `hello` with `resume` (the protocol version and content hash are still checked first). If the token is live, the
       new session takes the character over wherever it is now (it may have warped since the drop): `welcome` (same `id`, current
       `map`, a **new** token), then a full `snapshot`, then deltas. A session still playing that character (the server had not
       noticed the drop yet) gets `bye replaced`. A character never has two sessions. An unknown, used or expired token gets
       `bye resume_failed`. Resume works in every environment; the token check sits in `ILoginService` (T-701 plugs in there).
     - **Abuse:** failed resumes are counted per remote address in a token bucket (`resume-failure-burst`,
       `resume-failures-per-minute`); an address that runs out gets `bye rate_limit` and may not resume for `resume-lockout-ms`.
     - **Shutdown:** every session gets `bye shutdown`; characters in their grace period leave too. Each is saved as it leaves, and the server waits for the saves (§3).
     - **The token:** 256 bits from the OS CSPRNG, base64url without padding (43 characters), bound to one character, **single use and
       rotated** (every successful resume returns a new one). The server keeps only its SHA-256 and
       compares in constant time; tokens never appear in logs (at most a 6-hex-digit fingerprint of the hash). Tokens live in server
       memory only: **a server restart invalidates every token**. T-701 decided to keep it so: a resume token stands for a place in a running world, and after
       a restart there is none. What is durable is the account's session: after a restart the client says `hello` with the same `session` and `character`, without asking the player.
     - **Acknowledgement** (T-214): the `welcome` of a resume can be lost if the connection drops again before it arrives. So the token
       the resume used keeps working until the client's **first message on the new session** (any message: that is the implicit
       acknowledgement), then it stops. Resuming with it again before that rotates once more and kills the token issued in between. It
       never outlives the character's grace period: both tokens die when the character leaves.
     - **Capacity** (T-214): `max-sessions` counts characters, not sockets: every character the server holds, played or in its grace
       period, plus logins still joining. A new login on a full server gets `bye server_full` at its `hello`; nobody is evicted to make
       room. A resume is always let in, since it reuses its character's slot. Connections that have not said `hello` are refused with
       `server_full` only when more than `max-sessions` of them are open at once.
     - **The live player limit** (T-819, ADR-004 point 10): `--net-max-sessions` is the start value of `Gateway.PlayerLimit`; `Gateway.SetPlayerLimit` changes it while the world runs (any
       thread, under the link lock; zero or more). Lowering it ends no game: new logins wait until the characters held fall below it. It is published in the world's row at the next
       heartbeat, so the list shows `full`. The admin API calls it (T-821).
- **Accounts** (T-701, `Game.Server/Accounts`). HTTPS on the gateway's own host and port, so the transport rule is the socket's: TLS everywhere, plain HTTP on loopback in
  development only. Bodies are JSON objects of at most 2 KB that must arrive within 5 s; answers are JSON with `Cache-Control: no-store`. The session token travels as
  `Authorization: Bearer <token>`, never in a URL. A refusal is `{"error": <an "Account errors" term>}`, with `retry_after` (seconds) when waiting helps.

  | endpoint | request | answer |
  |----------|---------|--------|
  | `POST /account/register` | `username`, `password` | 201 `token`, `expires_in` (seconds): registered and signed in |
  | `POST /account/login` | `username`, `password` | 200 `token`, `expires_in` |
  | `POST /account/logout` | token | 204; the session has ended |
  | `POST /account/password` | token, `current`, `new` | 200 `token`, `expires_in`: the password is changed, every session of the account has ended, and this is the caller's new one (T-710) |
  | `POST /account/delete` | token, `password` | 200 `erased_in` (seconds): every session of the account has ended, nobody can sign in, and it will be erased (T-703) |
  | `POST /account/keep` | `username`, `password` | 200 `token`, `expires_in`: the deletion is taken back and the player signed in (T-703) |
  | `GET /account/worlds` | token | 200 `current` (the world answering), `worlds` (`[{id, name, address, status, new_characters, characters}]`, by id): the server select (T-819, "Worlds" below) |
  | `GET /account/characters[?world=<id>]` | token | 200 `world`, `slots`, `name_min`, `name_max`, `characters` (`[{id, slot, name, job, appearance}]`, by slot) of that world |
  | `POST /account/characters` | token, `name`, optional `appearance` (§7.5.1), optional `world` (T-819) | 201 `id`, `slot`, `name`, `job`, `appearance` (the lowest free slot on that world); 400 `invalid_appearance`; 404 `unknown_world`; 409 `world_closed` |
  | `DELETE /account/characters/{id}[?world=<id>]` | token | 204 (a soft delete: the row and its name stay); `character_in_use` while it is in the world, on this server or another (T-710); `unknown_character` for one of another world |

  Status: 400 invalid, 401 `invalid_credentials` / `invalid_session`, 404 `unknown_character` / `unknown_world`, 409 taken / full / in use / `account_deleting` / `world_closed`, 429 `rate_limited`, 503 `unavailable`.
  A world left out of a character request is the world answering (T-819), so a client that names none plays on the world it connects to.
  - **Slots and names** come from `balance.yaml` `characters` (slots, name lengths, letters, separators). Names that differ in letter case are the same name. Slots count per account per world,
    and a name is unique per world (T-819).
  - **An account plays one character at a time**, across every world (T-819). A login with the character the gateway already holds (played elsewhere, or in its grace period) takes it over where it
    stands, as a resume would: the old session gets `bye replaced` and its resume token stops working. A login with another character ends the first one (`bye replaced`,
    and it leaves the world). A login of the same account that is still joining is replaced too, so there is never a second one. A login on another world ends the game here at this
    world's next heartbeat ("Worlds" below).
  - **A session that ends takes its game along** (T-710). Signing out, being pushed out by a newer sign-in, and a password change end the connection that signed in with the session
    (`bye session_ended`). Its character, also one in its grace period, leaves the world at once, saved like on any other leave, and its resume token stops working. A resume keeps the session
    the character was entered with; an account login that takes the character over brings its own. A login still pending with that session ends too. The gateway is told after the database has
    the session ended (`Gateway.EndSessions`); nothing is looked up per tick or per message. Two limits: a session whose 24 hours merely run out does not end a game in progress (nobody decided
    to end it, and being put out in the middle of a fight helps nobody; the next login needs a new one, and a password change ends that game too), and a session ended through another server
    process on the same database does not reach the game played on this one.
  - **Password change** (T-710). The caller proves the current password although it is signed in, so a stolen session cannot take the account. It gets a new session at once: it has just shown
    the password, and everyone else is out. If that last step fails the answer is `invalid_session` (sign in with the new password). The account's lock for wrong current passwords is kept under
    its id, apart from the sign-in's lock under its username: a stolen session must not be able to lock the owner out. The address's lock is the same one.
  - **Account deletion** (T-703; what a fork owes the stores: docs/STORE_COMPLIANCE.md). A request proves the password again, under the rules of a password change, ends every session with its game and sets `accounts.erase_after`
    (`--account-erase-days`, default 14). While it is set a sign-in answers `account_deleting`, a session cannot be added and a character cannot be made, whatever raced the request: all of them lock the account's row. `keep`
    takes it back. `AccountEraser` then erases what is due in one transaction per account, a pass a minute on a task of its own: the account's row first (one that another server is at is skipped), then its characters in the
    order a save locks them. A character held by a live run puts it off; entering the world takes the same lock, so a character is entered or erased, never both; a save that comes late finds nothing and is refused as lost.
    Usernames and character names become free. `account_deletions` keeps the account's id and the two times, for support and for cleaning a restored backup. The cascade rules stay: nothing but this removes an account.
  - **The client** (`client/Core/Accounts`, `Scene/AccountPanel`) keeps the session token in memory only: Godot offers no secure storage (Keychain, Keystore) without
    native code. The password is never kept. A restarted app signs in again. `TransportPolicy.AccountBase` gives the endpoints' address: a release build has none for `ws://`.
- **Worlds** (T-819, ADR-004; `Game.Server/Worlds`, `Persistence/PostgresWorldStore`). Players call a world a **server**; one `Game.Server` process is one world, with its own maps and
  players, and every world shares the one database of accounts, sessions, bans and staff. A session token signs in once and works on every world.
  - **Identity.** `--world-id` (a slug of `a-z0-9-`, at most 24), `--world-name` (at most 20; else `balance.yaml` `worlds.default_name`), `--public-address` (`wss://` outside
    development; left out, the list says null: connect where you signed in), `--world-heartbeat-ms` (5000; at most half of `worlds.offline_after_ms`), `--world-new-characters` (true), or
    `GAME_WORLD_*` / `GAME_PUBLIC_ADDRESS`. A bad value is a start error. Without them the process is world `main`, named by content, and behaves as before: every character, guild and storage
    from before T-819 is in `main`.
  - **The row.** At start, before the server run and the listener, the world takes its `worlds` row (`WorldBeacon.ClaimAsync`): one statement that inserts it, or updates it only where it is
    stopped, the same process's, or not written for `worlds.offline_after_ms`. A fresh row of another process is watched (every 0.5 s): written again, that process is alive and **a second
    process with the same world id refuses to start**; not written again, it crashed or was killed, and the row is taken once stale (a restart waits at most `worlds.offline_after_ms`). The
    refusal is for the reason a second `server_runs` holder is refused a character: two processes of one world would both run its maps and spawns, and its characters' claims would fight. Every
    `--world-heartbeat-ms`, on a task of its own (never a tick thread), it writes the players (`SlotsInUse`, as the player limit counts them), the live player limit, open for logins (not in
    maintenance), open for new characters, and `seen_at = now()` by the database's clock; only while the row's `instance` is still its own. A clean stop sets `stopped_at`.
  - **The list** (`GET /account/worlds`, any world answers, signed in, rate-limited like every account request): each world's id, name, address, status term (VOCABULARY "World statuses":
    `offline` when stopped or silent for `worlds.offline_after_ms`, else `closed` in maintenance, else `full` at the limit, else `busy` at `worlds.busy_percent`, else `normal`), whether it takes
    new characters, and the account's character count there. Never a player count or a limit.
  - **Characters per world.** `characters.world_id` is set at creation and never changes. The name's unique index is (world, name key); the slot index (account, world, slot). A creation on a
    world closed to new characters is `world_closed`: this world's setting is read live, another's from its row; a world the list does not know is `unknown_world`. A deletion names the
    character's world (left out: the world answering) and is `unknown_character` for another.
  - **`hello`.** A character of the account but of another world gets `bye wrong_world` (after the session and the ban are checked, as any refusal of an own character).
  - **One character in play across worlds** (ADR-004 point 5). A login writes the account's `account_presence` row (`WorldPresence.TakeAsync`) before its character is claimed or anything
    here is taken over; a database that does not answer refuses the login (`server_error`). Every heartbeat each world asks once, for all the accounts it plays (in the world, in a grace period
    or joining), which have a presence on another world, and ends those games (`bye replaced`, saved like any leave, the resume token dead: `Gateway.EndAccount`). **How fast:** within one
    `--world-heartbeat-ms` (5 s by default) plus a query; nothing per tick or per message. A game that began here again after the question was asked is kept (the answer is older). Characters
    of two worlds are different characters, so nothing they own can be in two places: the claim (T-702) still decides each character's own process, and a personal storage is per world.
  - **Guilds** belong to their founder's world (§6.11); **personal storage** is per account per world (§6.8.1). Chat, parties, trade and the AOI live inside one process, so they never
    cross worlds; a whisper reaches only characters on the same world.
  - **Tests** run two worlds as two gateways in one test process on one database (`WorldDatabaseTests`): nothing of a world is static.
  - **The client** (T-820, §7.4 "Server select"): after sign-in the player picks a world from this list; its characters and creations are that world's, and the game socket goes to its
    `address` (checked by `TransportPolicy`), a resume too. `closed` and `offline` worlds are listed but never entered. `bye wrong_world` and `bye replaced` lead back to the select. A server
    without the list is one world, "This server". The e2e run `worlds` starts two processes (`--world-id`, `--public-address`, `--world-heartbeat-ms 1000`) on one database.
- **Chat** (T-901, `Game.Server/Chat`, `ChatService`; the client's `ChatBook` and `ChatPanel`). The server decides every line; the client sends an intent and shows a line only when the server sends it back.
  - **Order of the checks** (each refusal is a `chat_refused`, and the line goes nowhere): the **mute** (`ModerationChecks.SpeakAsync`, T-806: cached 5 s per account, so a burst costs one read, and it
    fails closed: `unavailable` when the database is away; a muted sender gets `muted` with `retry_after`), the **rate** (`ChatLimits`), the **text** (`ChatText`), the **channel**, then **blocks**.
    Sending a line reads nothing else: block lists are read when an account signs in (on the receive loop, before its character enters) and kept in memory while it plays; a sweep a minute
    forgets those of accounts that left. A session's chat messages are handled in order, off its receive loop (the mute check may read the database), never on a tick.
  - **Channels** (a "Chat channels" term each). `map`: every playing character on the sender's **map instance**, not its area of interest: the AOI window is a few buckets and the crowd
    cap cuts players out of it unpredictably, so a conversation beside someone could miss them; and the AOI's state is the tick thread's. A map is what players see as "here", the line
    costs one pass over the gateway's characters (bounded by the rate limit), and a fork that wants a local channel can register one (below). `whisper`: one playing character by name
    (a character in its grace period is not playing); nobody of that name, and one who blocks the sender, both answer `not_online`, so a block does not show; oneself is `invalid_target`.
    `system`: the server's; no player sends on it. Staff's announcements (T-806) stay their own `announcement` message (they also reach players not looking at chat); the client also
    writes them into the chat log under "Server". One server process: a whisper does not cross to another process on the same database.
  - **The seam** for party (T-902) and guild (T-904): `ChatService.Register(kind, IChannelMembers)`, with a new "Chat channels" term. Chat asks the members for the characters who hear a
    line (the speaker included; empty when the speaker is in none, `invalid_channel`) and routes it like the map, with every rule above. Chat knows nothing of parties or guilds; a test
    double shows it works.
  - **Text** (`ChatText`): NFC; format characters (zero-width ones, the bidirectional controls such as U+202E, the BOM, tags, the soft hyphen), private use, unassigned code points and the
    letters that draw nothing are **removed**, not refused; line breaks, tabs, other controls and every space become one space; combining marks are kept up to `marks-per-letter` after a
    letter; trimmed; then `empty` or `too_long` (`max-length`, UTF-16 code units, never cut). Right-to-left letters stay. **No word filter**: a list is language- and community-specific, easy
    to get round and wrong about innocent words; moderation is reports, mutes and blocks. A fork that wants one adds it after the text rules, with its list in content or theme data.
  - **Rate**: a token bucket per **account** (`burst` lines, `lines-per-minute` back): a connection is cheap to replace (a resume or a new sign-in brings a fresh one), an account is not. Blocks,
    unblocks and reports take from it too. A dev login is counted by its entity.
  - **Blocks** (`chat_blocks`): on the server and saved, per account and blocked character, at most `block-limit`; so they hold on every device, survive reinstalling the app, and let a
    whisper be refused for the sender. They go when either account is erased.
  - **Reports** (`chat_reports`): `report` names a line by number. The server keeps every line in memory for `report-window-seconds` (600) and, per account, the numbers of the last
    `reportable-lines-per-player` (200) lines that reached it, at most `recent-lines-max` (20,000) lines in all; a report must name one of those, not one's own, once. It stores the server's
    copy with who said it, who reported it (account and character ids) and both times; staff read and close it through the admin API (§12.9). The client never sends a text.
  - **Nothing a player wrote is logged**: chat logs ids and numbers only (a failure's exception type, never its message). A report is the only place a line is kept. The client keeps the
    last 50 lines of this session in memory, and empties them when the player signs out.
  - **Settings**: `ChatOptions`, server configuration (`--chat-<name>` or `GAME_CHAT_<NAME>`): `max-length` 120, `marks-per-letter` 3, `lines-per-minute` 20, `burst` 5, `block-limit` 100,
    `report-window-seconds` 600, `reportable-lines-per-player` 200, `recent-lines-max` 20,000, `closed-report-days` 30. The server refuses to start when `max-length` cannot fit the gateway's
    `max-message-bytes` (a code unit may take six bytes escaped).
  - **The panel** (§7.4): the Chat button beside the quest tracker, the last two lines in the flash line's place while no flash or announcement shows (they take no touches), and, opened by the button, a panel at the top of the safe area with the input
    first and the log below, cut to what the on-screen keyboard leaves. The log is one `RichTextLabel` without BBCode: names (the server's, a colour per channel) and texts go in with
    `AddText`, so nothing a player typed can colour, style or move a name. A tap on a name gives Whisper, Report and Block (or Unblock).
- **Client resume flow** (for T-206):
  1. Keep the token from the latest `welcome` **in memory only** (never on disk or in preferences); replace it on every `welcome`.
  2. On a socket drop, or when the app comes back to the foreground and the socket is gone, reconnect with backoff (e.g. 0.5 s,
     1 s, 2 s, 4 s, capped, with jitter) and send `hello` with `resume`, `version` and `content`. Stop trying once the grace period
     must be over.
  3. On `welcome`: keep the new token, keep the `id`, load `map` if it changed, then replace the view with the `snapshot` that follows.
  4. On `bye resume_failed` (or no token, e.g. the app was killed): go to the login screen. On `bye rate_limit` during a resume: same,
     and do not retry automatically.
  5. On `bye logout` or `bye replaced`: do not reconnect (`replaced` means the same player is on another connection, or the account plays on another world: T-820 leads it back to the
     server select). On `bye wrong_world`: go to the server select.
     On `bye update_required`: go to the store; `shutdown`: show a message and retry later with a normal login. On `bye session_ended`: go to the sign-in screen.
  6. To leave on purpose, send `logout` and wait for `bye logout`.

  **What the client does** (`client/Core/Net/ConnectionMachine.cs`; the numbers are in `client_settings`):
  - Backoff 0.5, 1, 2, 4, 4... s, ±25%. It gives up at the last message heard + `grace_seconds` (60, a copy of the server's `grace-period-ms`, which the protocol does not send)
    + `grace_margin_seconds` (30, since the server may notice a silent client late). Those timers run on the wall clock, which keeps going while the app is suspended.
  - The other reasons (`timeout`, `too_slow`, `server_error`, `malformed`, `unknown_type`, `oversize`, `before_hello`, `duplicate_hello`, and `rate_limit` outside a resume) leave the character
    in its grace period, so they count as a drop. `bad_version` is treated as `update_required`. `login_refused` and, on a new login, `server_full` go to the login screen.
    During a resume `server_full` keeps trying.
  - It sends a `ping` right after every `welcome` (the acknowledgement of T-214), then every `ping_interval_seconds`. `silence_timeout_seconds` without any message counts as a drop.
    A server message it cannot read counts as a drop too, since the view can no longer be trusted, and an unknown `type` is ignored.
  - In the background it keeps the socket, sends nothing and starts no reconnect. On return it retries at once if the socket is gone, and otherwise a ping must be answered
    within `foreground_probe_seconds`, because a socket can look open after a suspension.
  - **`bye` also comes from the close frame.** The server writes the reason into the close frame as well, and that is needed: when `bye` and the close frame arrive in one poll,
    `WebSocketPeer` clears its packets before they can be read. Found by T-206's live run with a stale hash, where the `bye update_required` was lost.
    A `bye` with `retry_after` writes it after the reason, separated by a space (`banned 3600`; `ProtocolJson.CloseReasonOf`), so a ban's time left survives the same loss (T-806's live run found it).
- **Back-pressure:** the sink serializes on the tick thread into a bounded per-session queue, and the socket drains that queue. When
  the queue is full, queued views are dropped and later deltas are skipped. Once the queue has drained, the session asks for a fresh
  snapshot (`RequestSnapshot`). A client that stays behind for `slow-client-timeout-ms` gets `bye too_slow`.
  **`hits` are dropped while a client catches up** (ADR-002 #101): they ride in the deltas that are skipped, and the snapshot that
  ends the catch-up carries state, not history. That is accepted. Hits are cosmetic (numbers and swing animations), while HP (`hp`,
  `vitals`), deaths (`dead`, `you_died`) and drops (ground items) are state, which the snapshot restores in full.
- **Warps and removal** (T-214): a character removed while it is between maps (a drop or `logout` during a cross-map warp, or while it
  is still joining) stays removed. The world marks the removal, the target instance drops the arrival, and a removal that reaches a map
  the character has just left follows it. The gateway needs no workaround for this.

## 11. Security baseline
- Server validates every intent (range, cooldown, SP, line of sight, ownership).
- Rate-limit intents per session.
- **Passwords** (T-701): Argon2id through NSec (libsodium): 19 MiB, 2 passes, 1 lane, 16-byte salt, 32-byte hash, stored in PHC format with its parameters and rehashed at
  the next login when they change. At most a quarter of the cores hash at once, with a bounded line behind them, so a flood of logins does not take the tick's cores.
  Usernames are stored and compared in one normalised form (NFKC, lower case, `a-z 0-9 . _ -`). No e-mail or other personal data.
- **Session tokens, not credentials, on the socket** (T-701): 256 random bits, only the SHA-256 stored, 24 hours, at most 10 per account; logout and a password change end them, with the game played on them (T-710, §10).
- **Guessing** (T-701): an unknown username and a wrong password get the same answer after the same work (a dummy hash). Failed logins lock the username (whether or not it
  exists) after 5 and the address (an IPv6 /64 counts as one) after 20, for 5 s doubling to 5 min; attempts count when they start, so a burst gains nothing. A wrong current password at a
  password change counts the same way (T-710). Requests and registrations
  per address, creations per account and failed `hello`s per address are limited too. Every table of the limiter is bounded.
- **Nothing secret in logs:** no password, token, connection string or username (accounts appear by id); records that hold a secret do not print it.
- Item operations are atomic in the tick and saved whole, in one transaction, giver before receiver (§3 "Between characters"); every item has a permanent id, unique in the database (dupe auditing:
  a save with another character's item is refused and logged as `DUPLICATED ITEMS`).
- The client is untrusted (CLAUDE.md rule 11); the client bundle holds display data only.
- No plaintext outside debug builds (§10): release clients refuse `ws://`. The Android APK carries only what runs on a device (arm64-v8a; the Mono static
  archives are stripped, MOBILE_BUILD §8.3), and CI exports it on every push (MOBILE_BUILD §9).
- Store rules (docs/STORE_COMPLIANCE.md): in-app account deletion (built: T-703); Sign in with Apple only if another
  third-party login is offered (the template has none); iOS privacy manifest and Play data-safety form kept current.

## 12. Admin panel & live operations
A live game needs staff tooling: player support, moderation, fixing mistakes, and watching
server health. Account deletion and data-export requests are also store requirements (§11).

### 12.1 Shape
```
Staff browser ──HTTPS + SSO──► Game.Admin (ASP.NET Core, Blazor Server)
                                   │  service credential, private network only
                                   ▼
                        Game.Server admin API (src/Game.Server/Admin)
                                   │  admin commands queued into the tick loop
                                   ▼
                        game systems + event bus + PostgreSQL (transactions)
```
- **`Game.Admin`** is a separate ASP.NET Core app (Blazor Server, so logic stays server-side).
  It references `Game.Shared` (admin command contracts) and `Game.Content` (to show item and
  monster names), never `Game.Server`. It has no game rules of its own.
- **The admin API** is a separate HTTP listener inside `Game.Server`, bound to a private
  interface/port and authenticated with a service credential. It is never reachable from the
  public internet or from the game client's `wss` endpoint.
- **Writes go through the game, not around it.** Every change (ban, item restore, currency fix)
  is an *admin command* that the server queues into the tick loop and applies like a player
  intent: validated, transactional (rule 10), and published on the event bus. The panel never
  writes game tables directly. Reads (player lookup, history) may use a read-only database role.

### 12.2 Access control
- Staff sign in through an OIDC identity provider with MFA. There are no local panel passwords.
- Roles: `support` (read, kick, mute, handle deletion/export requests), `gm` (+ ban, item and
  currency restore, announcements), `admin` (+ maintenance mode, role management).
- The server re-checks the role on every admin command. The panel's UI is not trusted for this.
- A role has a **world scope** (ADR-004 point 9, T-821): every world, or some worlds. A world-scoped role runs its worlds only (kick and fix
  their characters, announce, maintenance, the live player limit and openings); bans, mutes, the deletion and export queue and role
  management are account-wide and need every world (§12.10).
- Reachable only from a VPN or IP allowlist in production; `localhost` in development.

### 12.3 Audit log
- Every admin command writes an append-only audit row in the same transaction: staff id, role,
  action, target, before/after values, a required free-text reason, time, request id.
- No role can edit or delete audit rows. The panel can search them.
- Items created by staff get new instance ids and `source = admin`, so dupe audits (§11) can tell
  them apart.

### 12.4 Features (v1)
- **Players:** search accounts and characters; view inventory, equipment, level, location,
  login history and item history.
- **Moderation:** kick, mute (timed), ban (timed or permanent, account level), with reasons.
  Bans are enforced by the server at login and on the live session.
- **Support fixes:** restore or remove items and currency; move a stuck character to its save
  point.
- **Server:** players online, map instances, tick duration (p50/p99), error rate, loaded
  content hash; server-wide announcements; maintenance mode (blocks new logins, then a timed
  kick).
- **Store compliance:** a queue for account deletion and data-export requests. In-app deletion
  still runs without staff; the queue covers requests that come in through support.

### 12.5 Not in the panel
- **Content editing.** Items, monsters, drop rates and formulas stay in YAML in git, reviewed
  and validated (`validate`) before they ship. The panel can show content, not change it.
- Running arbitrary SQL or scripts against the live database.
- Anything a player can see. The panel is internal; it is not the "web client" excluded in §13.

### 12.6 The admin API as built (T-804)
Endpoints, headers and local use: **docs/ADMIN_API.md**. Code: `src/Game.Server/Admin`; contracts and terms in `Game.Shared` (`AdminPaths`, `AdminHeaders`, "Staff roles", "Admin actions", "Admin errors").
- **Listener.** A second Kestrel listener (`AdminHost`), off unless `--admin-port` is set, never on the game's port, serving `/admin/v1` only. Loopback by default; development allows only loopback and
  plain HTTP; outside development it needs a certificate, and a non-loopback address needs `--admin-private-network true` (the deployer's word that only a VPN or an allowlist reaches it). Headers 8 KB,
  bodies 8 KB, 10 s a request, 64 connections; every answer `no-store`. It needs the database (the audit log): without one the server refuses to start.
- **Who calls.** The **service credential** (an environment variable, 32+ characters, never logged) proves the panel: kept as a SHA-256 digest and compared in constant time. Each request names the
  **staff member** (`X-Staff-Id`, `-Name`, `-Role`). The server checks the credential, the shape, that the role is a role, the command's lowest role, the reason and the rate limits (per credential, and
  failed credentials per address); it **takes from the panel** that the person is who it says and holds that role, because the panel did the OIDC sign-in and only the credential's holder can say it. A
  forwarded, signed ID token checked here is the way to close that gap (not built).
- **Commands** (`IAdminCommand`) go through `AdminCommands`: the role table (`AdminCommandTable`, one place, `kick` → `support`), a required reason (1-500 characters), then the command. A command
  that touches the world runs a **step on the tick** (`AdminRoad.OnTickAsync` → `AdminIntent` → `AdminSystem`, last before the AOI) and waits for it (3 s, else `timeout` and nothing is changed). The
  answer is an outcome: `done`, `accepted` (the world applies it on a coming tick) or `refused` with an "Admin errors" term.
- **Audit log.** `admin_audit` (+ `admin_staff` for the names). A change in the database is written with its row in one transaction (rule 10); one that is not gets its row before the answer. Before and
  after are JSON of ids and numbers only. **Triggers** refuse `UPDATE`, `DELETE` and `TRUNCATE` for every role, the owner included (the server owns its tables, so grants alone could not); only DDL gets past,
  which only migrations run (docs/ADMIN_API.md says how a deployment closes that with a second role). Erasing an account leaves its rows: they name only ids (docs/STORE_COMPLIANCE.md §6).
- **Events.** After the change and its row, `AdminActionApplied` is raised on the **admin event bus** (`AdminEvents`, an `EventBus` dispatched at once on the request's thread; a subscriber that must
  touch the world queues an intent). Admin commands do not belong to one instance, so they have a bus of their own.
- **Reads.** Status (players online, sessions, every instance's tick p50/p99/max and counters, saving, errors logged, the content hash `ClientBundleExporter.Hash`), accounts and characters by name prefix
  or id (paged), one character's saved state, the audit log by target, staff, action and time. No answer holds a password hash or a token.
- **Kick** (`support`): every session of the account ends with its row in one transaction; the gateway says `bye kicked` and the character (in its grace period too) leaves, saved, its resume token dead,
  exactly as T-710's session end. The client says so and goes to the sign-in screen.

### 12.7 Moderation and support as built (T-806)
Every endpoint and field: **docs/ADMIN_API.md**. Code: `src/Game.Server/Admin` (`ModerationCommands`, `ModerationChecks`, `IModerationStore`), `PostgresModerationStore`, the `Moderation` migration
(`account_sanctions`, `support_requests`, `admin_items`). Roles (`AdminCommandTable`): `support` mutes and runs the support queue; `gm` bans, gives and removes items and currency, unsticks and announces;
`admin` runs maintenance.
- **Bans** are the database's: a ban, its sessions' end and its audit row are one transaction; sign-in and every `hello` ask the database (after the password or the session is proved, so only
  the owner hears of it), so a ban holds on every server process and through restarts. Sign-in answers `account_banned` with `retry_after` (seconds; none for a ban without an end), `hello` and
  a game it ends `bye banned` with the same. Staff's reason is never shown: it is written for staff and may name others. The game the ban's own server holds ends at once; a game on **another
  process** ends at that process's **ban watch**, which asks every 10 s which accounts playing there are banned: such a player keeps playing at most about 10 s (row 320's limit, for bans).
- **Mutes** are stored the same way (always timed). There is no chat yet: `ModerationChecks.MaySpeakAsync(account)` is the check T-901 calls before it sends a line; it caches an answer 5 s per
  account (a mute made here is seen at once, one made through another process within 5 s) and fails closed when the database is away.
- **Support fixes to a character** go one of two roads, never both (`CharacterFix`): in this server's world, the system that owns the thing changes it on the tick (`StaffItemChange` in the
  inventory system, `StaffUnstick` in combat, which knows the save point), a step that either runs or is given up for good, so `timeout` means nothing changed. An item or currency change of a
  saved character carries its audit row as a **staff note** on the character's ticket into the next save's transaction (§3): the change and its row land together, a retried or later save never
  writes it twice (only notes above the stored save number are written), and a character the server loses takes its note with it. The command waits for that save (10 s) and answers `done` with
  the row, else `accepted`. Not in the world, the change is made in the database under the claim rules: the character and its state are locked in a save's order, a live holder is refused
  (`character_busy`), and the claim number moves on, so a late save of an earlier stay is refused (`Lost`) instead of undoing the fix.
- **Items staff make** are new entries with new permanent ids, never merged into a stack (`InventoryRules.TryAdd(separate: true)`), and each id is put in `admin_items` with its audit row:
  that table is where `source = admin` lives (§12.3). It names no character, because the item may change hands. A worn entry staff remove comes off first. Weight is not checked.
- **Unstick**: in the world as a respawn moves (a dead one respawns); offline to the stored save point, or the content's start when there is none or it is gone.
- **Server**: `announce` sends an `announcement` (at most 80 characters: two lines on the smallest phone at the largest UI scale) to every session playing here, which the HUD shows for 12 s on the flash line's place, in the tracker's font; `start_maintenance` refuses new logins (`bye maintenance` at `hello`; a resume still gets back in), announces
  the warning, and after it ends every game here (`bye maintenance`, characters leave saved) with the server still running; `end_maintenance` opens logins and calls off a pending end. Both are
  this process's only, and end with it.
- **Support queue** (§12.4 "Store compliance"): `open_request` (deletion or export, after support checked who asked), `complete_request`, `cancel_request`. A deletion takes T-703's own path: the
  erasure wait, `account_deletions`, every session and game ended; the owner can still keep the account by signing in. An export answers with everything stored about the account
  (docs/STORE_COMPLIANCE.md §2) as JSON for staff to send, read in one snapshot; never a hash or a token, not who of staff did what or why. The server sends no e-mail.
- **Erasing** an account takes its sanctions, requests and the `admin_items` marks of the items erased with it; its audit rows stay (§12.6).
- **Premium currency** (T-1053, ADR-008 R14): `GET /accounts/{id}/premium` (balance and ledger), `premium_grant` (`admin`) and `premium_revoke` (`gm`), all account-wide (every-world scope). A
  staff change's ledger row and audit row are one transaction; the admin request id is the ledger id, so a repeated request changes nothing. Erasing an account leaves its premium rows (they
  name only its id): what purchase records are kept and for how long is T-1060's (R18).

### 12.8 The panel as built (T-805)
Setup, local use and a fork's security notes: **docs/ADMIN_PANEL.md**. Code: `src/Game.Admin` (references `Game.Shared` and `Game.Content` only).
- **Shape.** Blazor Server: pages are rendered on the server per request, so each one checks the sign-in again; only the status page holds a live connection, and asks again on a timer
  (10 s, never under 5). Commands are plain posts with antiforgery.
- **Sign-in.** OIDC authorization code with PKCE; configured groups give the role (the highest); MFA is the provider's. The cookie holds the staff id, name, role and end only; it is never extended
  and signing out ends it. A development sign-in works in `Development` on loopback only; switched on anywhere else the panel does not start.
- **Calls.** One typed client: the five headers, no retry, redirect, proxy or request logging, a timeout. A write with no usable answer is shown as "may have happened" with its request id.
- **Commands.** The server's list, greyed out below each lowest role (the server decides). Reason, then a confirmation showing the exact JSON, sent once (a one-time ticket held by the panel). A command
  without a page gets a general form of named, typed fields.
- **Exposure.** Loopback unless told it is on a private network, HTTPS outside development, only named hosts, a content security policy of this origin only.
- **Not built:** the login and item history of §12.4 (the admin API has no read for them), an IP allowlist in the panel (a VPN or firewall does it), a real provider's test.

### 12.9 Chat reports as built (T-901)
Endpoints: **docs/ADMIN_API.md**. Code: `Admin/ChatReportCommands.cs`, the `/chat-reports` read in `AdminApi`, `Persistence/PostgresChatStore`, the `Chat` migration (`chat_blocks`, `chat_reports`).
- **Read** (`GET /admin/v1/chat-reports`, any staff role): reports newest first by status and account (as sender or reporter), with what was said (the server's copy), the channel, both
  times, and the account and character ids of the sender and the reporter. Staff look the names up by id (`/characters/{id}`).
- **Close** (`close_report`, `support`): the report's status and its audit row in one transaction; before and after hold the status and ids, never the line. What staff do about the sender
  (a mute, a ban) is its own command and row. A closed report is erased `--chat-closed-report-days` (30) after it was closed (the chat sweep, hourly); an open one stays until it is closed.
- **Erasing** either account takes the reports that name it (as sender or reporter) and the blocks it made or that name its characters (docs/STORE_COMPLIANCE.md §2, §6). The data export
  holds its blocks, the reports it made and the reports of its own lines (without who reported them).

### 12.10 Staff per world as built (T-821)
Decided in ADR-004 points 9 and 10; details in ADR-002 rows 640-654. Endpoints: **docs/ADMIN_API.md** "Worlds and scopes"; panel settings: **docs/ADMIN_PANEL.md** §2.1, §3.1.
- **Scope.** The panel sends the staff member's worlds in `X-Staff-Worlds` (`*`, or up to 32 world ids; left out, every world, as callers from before T-821 had none), taken from the provider's
  groups as the role is: `Oidc:Roles` give a role on every world, `Oidc:WorldRoles` on some worlds; a sign-in has one role and one scope (the highest role, and the worlds of the groups that
  give it). The server checks the shape (`invalid_staff`) and takes the rest from the panel, as it does the role (§12.6 "Who calls").
- **One table.** `AdminCommandTable.Rules` holds each command's lowest role and what a world-scoped role must reach (`AdminScopeTarget`): the world answering (announce, maintenance, the live
  settings), also the character's world (item, currency and place fixes), also a game on this world (kick, because it ends the account's sessions, which every world shares), or every world
  (bans, mutes, the support queue, chat reports). `AdminCommands.ReachesAsync` checks it for every command, once, before the command runs; refused is `out_of_scope` (403) and nothing is written.
  A scope without the world answering reads and runs nothing there; the account-wide reads need every world; a world-scoped reader sees the accounts (shared) but only its worlds' characters
  and audit rows.
- **Live world settings.** `set_player_limit` (T-819's `Gateway.SetPlayerLimit`; lowering it ends no game), `close_logins`/`open_logins`, `close_new_characters`/`open_new_characters`
  (`LocalWorld.OpenForCharacters`), `admin` and world-scoped. Each writes its audit row, then changes the gateway or the world (thread-safe values the tick does not hold: no step on the tick);
  `WorldBeacon` writes them into the world's row at the next heartbeat, so the players' server list and `GET /admin/v1/worlds` show them. Logins closed by staff and maintenance are two reasons
  on the gateway's one switch (`WorldLogins`): a login gets `bye maintenance` for either, and ending one does not lift the other. **A restart takes the start options again** (`--net-max-sessions`,
  `--world-new-characters`, logins open), not the database's last value.
- **Audit.** `admin_audit.world_id` (migration `AdminAuditWorld`, existing rows `main`): the world whose admin API ran the command. The append-only triggers are unchanged and hold for the new
  column. `/audit` filters by `world`.
- **Panel.** `Worlds:<id>:Url` names each world's admin API; a world picker shows the worlds of the staff member's scope and every page calls the picked one. The status page has the picked world
  and a row per world (status term, players, limit) from the shared list; the Server page has the live settings; an account-wide command says so and is greyed out for a world scope; a
  confirmation goes to the world it was made for.

### 12.11 Stalls and channels for staff as built (T-1050)
Endpoints: **docs/ADMIN_API.md**; pages: **docs/ADMIN_PANEL.md** §4. Code: `Admin/StallChannelCommands.cs`, the `/stalls` reads in `AdminApi`, `AdminStatusSource` (channels).
- **Reads from memory.** Each map instance keeps a board of its open stalls (`InstanceStalls.Board`, made by the inventory at the end of a tick that opened, closed, sold from or changed the
  presence of a stall; immutable, read on any thread); the gateway names the owners. A stall's listings and held proceeds are read on its owner's tick. Nothing is loaded from the database.
- **Commands on the tick.** `close_stall` (`gm`) is a `StaffStallClose` the inventory runs in turn with the tick's purchases and ends as the owner's own close (hard rule 10: nothing is lost
  or doubled; nothing is deleted). `move_character_channel` (`gm`) is a `StaffChannelMove` the channel system runs with a player's switch rules; phase 3 decides the channel under the world's
  lock and answers staff instead of telling the player of a refusal. Both are world-scoped by the character, as unstick is, and write their row after the step, before the answer.
- **Not built:** tracing past sales (needs a sales table and a migration), closing a whole channel.

## 13. Non-goals for v1
Sharding one world across processes and transfers between worlds (separate worlds, each one process, are in v1: ADR-004), client prediction beyond the own character's walk (T-1063, §7: skills, other players and combat outcomes are never predicted),
open-world PvP (by zone, on shared maps), cash shop / in-app purchases, multi-floor maps / jumping / flying,
downloading content or themes after install, web client, tablets-first layout, controller support.

**Guild war is built** (T-1026, ADR-007, §6.19): it was listed here as planned for v2, and the owner ordered it for the game's branch. What v1 kept open for
it was used as planned: the combat resolver was target-agnostic already; guild membership is asked through one seam (`IWarGuilds`). One point was decided
differently: PvP is switched on by a **map's rule** (`hostility: teams` on a private map), not by the `pvp` zone kind, which stays in the grid format,
reserved and unread, for open-world PvP if that is ever wanted. Still not built, and waiting for what this list said they wait for:
- **30 a side.** Both teams must fit the crowd cap (`aoi.max_visible`, 50), so 20 a side loads and 30 a side is a load error. Raising the cap needs a load
  test of crowds above the §9 budget of 50 visible characters on a reference phone (LOD, cheaper animation for distant characters, MessagePack).
- **PvP balance** beyond one damage scale (`war.pvp_damage_percent`): stuns, immunities and burst were tuned against monsters (BALANCING §14).
- A saved war record, a ladder, territory that stays owned, wars across server processes.
