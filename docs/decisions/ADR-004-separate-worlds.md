# ADR-004 — Separate servers (worlds) with a server select before the character list

| Field | Value |
|-------|-------|
| Status | Accepted |
| Date | 2026-11-30 |
| Decided by | Project owner: "on the beginning of the screen, there is a server selection before we create a character", and staff can "handle the game per server" or "assign different GM per server" |
| Options considered | A separate worlds (a character belongs to one server), B shared characters with channels, C one world only (the v1 plan) |

## Context
ARCHITECTURE §13 listed "Sharding/multi-server" as a v1 non-goal. Today one `Game.Server` process is the whole world: each map runs once, there is no server list, and the player limit is the start option
`--max-sessions` (T-214). Several processes can already share one database: characters are claimed by one live run at a time (`server_runs`, `character_states.held_by`, T-702), and guilds hold across
processes (`--guild-refresh-ms`, T-904). The owner wants players to pick a server before they create a character, and staff to run each server on its own, with GMs who may be assigned to only some servers.

## Decision
Option **A: separate worlds.** Players call them **servers**; code and docs call one a **world**, because "server" already means the process.

1. **A world is one `Game.Server` process** with its own maps, map instances and players. It is not a shard of a bigger world: splitting one world's maps across processes stays a non-goal (§13).
   A world is set when the process starts: `--world-id` (a slug, `[a-z0-9-]`, at most 24 characters; it is operations configuration, not content, so it is not a namespaced content id),
   `--world-name` (shown to players, at most 20 characters), and `--public-address` (the `wss://` address players connect to). A process without `--world-id` is world `main`, so a single-world deployment
   and every existing test keep working.
2. **One account, many worlds.** Accounts, sessions, bans and staff stay shared in one database. Signing in happens once; the session token works on every world.
3. **A character belongs to one world**, forever in v1 (no transfers). `characters.world_id` is set at creation. Slots (`characters.slots`) count per account per world. Names are unique **per world**
   (the name key's unique index gains the world), so the same name can exist on two worlds. Guilds belong to their founder's world, and guild names are unique per world. A migration puts every existing
   character and guild in world `main`.
4. **Anything else that hangs off the account but lives in the game is per account per world**, for example an account-wide storage (T-818, if it chooses that) or future account unlocks that act in the world.
   Things about the person stay account-wide: bans, the password, deletion and export.
5. **One character in play per account, across every world.** A login to world B ends a game the account has on world A (`bye replaced`, saved like any leave), through the shared database, the same
   way T-702's claim decides between processes. The account limit of T-701 therefore holds across worlds.
6. **The world list.** Every world writes its row in a `worlds` table (id, name, public address, players, player limit, open for logins, open for new characters, `seen_at`) at start and every few
   seconds, from its own gateway, off the tick thread. `GET /account/worlds` (any world's gateway answers, signed in) lists them with a **status term** per world: `normal`, `busy`, `full`, `closed`
   (no new logins), `offline` (not heard from within a set time), and whether new characters may be made there. The thresholds are content (`balance.yaml` `worlds`). Exact player counts are not sent.
   The account's character count per world is in the answer so the select screen can show it.
7. **Characters per world.** `GET /account/characters` and `POST /account/characters` take the world. `hello` on a world refuses a character of another world (`bye wrong_world`).
8. **The client** shows a **server select** after sign-in and before the character list: each world's name, status and the account's character count; the last world played is remembered on the device
   and chosen by default. Picking one shows that world's characters and makes new ones there. Playing connects to that world's `public_address`, which must pass `TransportPolicy` (`wss://` in a release build).
   A single world skips nothing: the screen still shows, so players learn it exists.
9. **Staff per world.** A staff role has a **scope**: every world, or a list of worlds. The panel gets the scope from the identity provider's groups (configuration, as roles are today) and sends it
   with each request; each world's admin API refuses a command outside its scope (`out_of_scope`), and the audit row records the world.
   - A world-scoped role may do what touches its world: kick and unstick that world's characters, item and currency fixes on them, announcements and maintenance on that world, and (new) open or close
     the world for logins and for new characters and change its player limit live.
   - Account-wide actions need an every-world scope: bans, mutes (they follow the person into every world), the deletion and export queue, and role management.
   - The panel shows a world picker. Every world keeps its own admin listener; the panel is configured with each one's address.
10. **The player limit becomes live.** `--max-sessions` stays the start value; an admin command changes it while the world runs (never below zero, and lowering it never kicks anyone: new logins wait).
    It is published in the world's row, so the list shows `full`.

## Built
- [x] 1. A world is one process: `--world-id`, `--world-name`, `--public-address`, checked at start; no options is world `main` (T-819, ADR-002 row 620).
- [x] 2. One account, many worlds: accounts, sessions, bans and staff unchanged and shared (T-819).
- [x] 3. A character belongs to one world: `characters.world_id`, slots and names per world, guilds per founder's world, existing rows in `main` (T-819, rows 623, 627).
- [x] 4. Per account per world: the personal storage (T-818's `account_storage`) gets `world_id` (T-819, row 623).
- [x] 5. One character in play across worlds: `account_presence`, read at each heartbeat (T-819, row 626).
- [x] 6. The world list: the `worlds` row and `GET /account/worlds` with status terms from `balance.yaml` `worlds` (T-819, rows 621, 622, 624).
- [x] 7. Characters per world in the endpoints, `bye wrong_world` at `hello` (T-819, rows 624, 625).
- [x] 8. The client's server select (T-820, ADR-002 rows 690-695; ARCHITECTURE §7.4 "Server select"). `closed` and `offline` worlds are listed but never entered.
- [x] 9. Staff per world (T-821, ADR-002 rows 640-654): `X-Staff-Worlds`, the scopes in `AdminCommandTable`, `out_of_scope`, `admin_audit.world_id`, the panel's world picker.
- [x] 10. The live player limit, published in the row: `Gateway.SetPlayerLimit` (T-819, row 628); the admin command that calls it, `set_player_limit` (T-821, row 646).

## Consequences
- §13's "Sharding/multi-server" becomes "Sharding one world across processes, transfers between worlds".
- T-819 (server), T-820 (client), T-821 (admin) and T-822 (local play with two worlds) build it, in that order; T-820 and T-821 can run side by side after T-819.
- Chat, parties, trade and the AOI need no change: they already live inside one process. Whispers reach only characters on the same world.
- A test or a run that never names a world keeps working in world `main`.
- Open for later: character transfers between worlds, merging two worlds, a "recommended" or "new" badge, and a region per world (latency) for a mobile player far away.
