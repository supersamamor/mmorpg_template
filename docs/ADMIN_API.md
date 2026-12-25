# Admin API (T-804)

The server's private HTTP API for staff tooling (ARCHITECTURE §12). The panel (`Game.Admin`, T-805) is its only intended caller; T-806 adds the moderation and support
commands. Code: `src/Game.Server/Admin/`; contracts and terms: `Game.Shared` (`AdminPaths`, `AdminHeaders`, `StaffRoles`, `AdminActions`, `AdminErrors`, `AdminOutcomes`).

## Running it

Off unless a port is set. Options are `--admin-<name> <value>` or `GAME_ADMIN_<NAME>` (the command line wins); `Game.Server --help`-style usage is printed on a bad option.

| Option | Default | Meaning |
|--------|---------|---------|
| `port` | off | TCP port; never the game's |
| `bind-address` | loopback | Anything else needs `private-network true`, and development allows only loopback |
| `private-network` | false | Says the address is reachable only from staff tooling (a VPN, or an allowlist) |
| `certificate-path`, `certificate-password-env` | none, `GAME_ADMIN_CERTIFICATE_PASSWORD` | A `.pfx`; **required outside development** (HTTPS only) |
| `credential-env` | `GAME_ADMIN_CREDENTIAL` | The environment variable holding the service credential (at least 32 characters; never an option, never logged) |
| `max-body-bytes`, `request-timeout-ms`, `step-timeout-ms` | 8192, 10000, 3000 | Bounds of a request and of a command's step on the tick |
| `rate-limit-per-second`, `rate-limit-burst` | 10, 30 | Per credential |
| `failure-burst`, `failures-per-minute` | 5, 10 | Requests with a missing or wrong credential, per address |
| `max-page-size` | 100 | Largest page of a lookup (the default page is 25) |

It needs the database (its audit log is there); without one the server refuses to start. It refuses to start, too, on the game's port, outside development without a
certificate, on a non-loopback address without `private-network true`, or without a credential.

**Locally** (development, loopback, plain HTTP):

```powershell
$env:GAME_ADMIN_CREDENTIAL = [Convert]::ToBase64String((1..32 | ForEach-Object { Get-Random -Maximum 256 }))   # any 32+ characters; use a real random secret anywhere else
dotnet run --project src/Game.Server -- --admin-port 7781
```

**Behind a VPN or an allowlist** (production): bind it to the VPN interface's address (or a private one the firewall only lets staff tooling reach), give it a certificate, and say so:
`--admin-bind-address 10.8.0.1 --admin-private-network true --admin-certificate-path /etc/game/admin.pfx`. Never publish the port on a public address (in a container, publish it on the private
interface only, as T-807 publishes the game's on `127.0.0.1`). The panel then calls `https://10.8.0.1:7781`.

## Every request

```
Authorization: Bearer <service credential>
X-Staff-Id:   <the identity provider's subject>     1-128 of A-Z a-z 0-9 . _ - @ : |
X-Staff-Name: <display name, percent-encoded>       1-64 characters
X-Staff-Role: support | gm | admin
X-Staff-Worlds: * | <world id>,<world id>,...       T-821; left out: every world (callers from before it)
X-Request-Id: <optional>                            1-64 of A-Z a-z 0-9 . _ -; made by the server when missing, sent back on every answer
```

Checked in this order: the address is not locked out by failed credentials (429); the credential is right (401, counted against the address); the credential is within its rate (429 with
`Retry-After`); the staff member is well formed (400 `invalid_staff`) and the role is a role (403 `unknown_role`); the world scope is well formed (400 `invalid_staff`) and reaches the world answering (403
`out_of_scope`, T-821). Every answer is JSON, `Cache-Control: no-store`, with the request id; a refusal is
`{"error":"<Admin errors term>","request_id":"..."}`. Nothing outside `/admin/v1` is served (404), and the game's paths are not on this listener at all.

```powershell
$h = @{ Authorization = "Bearer $env:GAME_ADMIN_CREDENTIAL"; "X-Staff-Id" = "dev"; "X-Staff-Name" = "Dev"; "X-Staff-Role" = "support" }
```

## Worlds and scopes (T-821)

Every world (ADR-004: one `Game.Server` process, `--world-id`) has its own admin listener; the panel is configured with each one's address. A staff member's role has a **world scope**,
`X-Staff-Worlds`: `*` (every world) or 1 to 32 world ids (`a-z 0-9 -`, at most 24 characters) separated by `,`, each once. Left out, it is every world: callers from before T-821 (the e2e
script, an older panel) had no scope, and the server takes the scope from the panel exactly as it takes the role ("Trust" below). Malformed (empty, upper case, twice, `*` with ids, more than 32):
400 `invalid_staff`.

- A scope that does not hold the **world answering** reads and runs nothing there: 403 `out_of_scope` for every endpoint.
- **What a scope reaches is in one place**, `AdminCommandTable.Rules` (the server's role table): each command's lowest role and what a world-scoped role must reach.

| Scope needed (`scope` in `/commands`) | Commands | A world-scoped role also needs |
|------|----------|---------------------|
| `world` | `announce`, `start_maintenance`, `end_maintenance`, `set_player_limit`, `open_logins`, `close_logins`, `open_new_characters`, `close_new_characters` | the world answering |
| `world` | `give_item`, `remove_item`, `change_currency`, `unstick`, `close_stall`, `move_character_channel` (T-1050) | the world answering and the character's world (`characters.world_id`) |
| `world` | `kick` | the world answering, where the account plays **now** (a kick ends the account's sessions, which every world shares) |
| `every_world` | `ban`, `unban`, `mute`, `unmute`, `open_request`, `complete_request`, `cancel_request`, `close_report`, `premium_grant`, `premium_revoke` (T-1053) | refused: account-wide, they follow the person into every world |

  A field that does not parse, or a character that is not there, is left to the command (`invalid_request`, `unknown_target`). An every-world scope reaches everything, as before T-821 (it may
  fix another world's character through this world's API, offline, as before).
- **Reads by a world scope:** `/requests`, `/chat-reports`, `/accounts/{id}/moderation` and `/accounts/{id}/premium` (T-1053) are account-wide: 403 `out_of_scope`. Accounts are shared, so `/accounts` and `/accounts/{id}`
  answer, but count and list **only the scope's worlds' characters**; `/characters` lists only those; `/characters/{id}` and its `/staff-changes` of a character on another world are 404
  `unknown_target`, as if it were not there. `/audit` shows only the scope's worlds' rows, and `?world=` naming another world is 403 `out_of_scope`.
  Why not show the other worlds' characters read-only: a world's GM has no task there, every command that would need the whole person is account-wide (and so an every-world role's), and
  a list of someone's characters elsewhere is personal data a world's staff does not need.

```powershell
$h["X-Staff-Worlds"] = "east"          # a GM of world east only
```

## Reads (any role)

| Endpoint | Answer |
|----------|--------|
| `GET /admin/v1/status` | `content_hash` (`ClientBundleExporter.Hash`), `started_at`, `players_online`, `sessions`, `instances[]` (`map_id`, `tick`, `tick_p50_micros`, `tick_p99_micros`, `tick_max_micros`, `tick_lifetime_max_micros`, `system_errors`, `handler_errors`, `intents_dropped`), `saves` (or null), `errors` (`logged_errors`, `logged_warnings`, `server_error_byes`) |
| `GET /admin/v1/accounts?name=&id=&after=&limit=` | `items[]` (`id`, `username`, `created_at`, `password_changed_at`, `erase_after`, `characters`, `sessions`, `online`) and `next` (pass it as `after`). `name` is a username prefix |
| `GET /admin/v1/accounts/{id}` | `account` and its `characters[]` (deleted ones too) |
| `GET /admin/v1/characters?name=&id=&account=&after=&limit=` | `items[]` (`id`, `account_id`, `slot`, `name`, `job_id`, `created_at`, `deleted_at`, `online`) and `next`. `name` is a name prefix, any letter case |
| `GET /admin/v1/characters/{id}` | `character` and its saved `state` (null when never saved): place, vitals, save point, levels, EXP, job, points, currency, stats, skills, quests, cooldowns, set-aside, outfits, items |
| `GET /admin/v1/audit?target=&staff=&action=&from=&to=&before=&limit=` | `items[]` newest first (`id`, `at`, `request_id`, `staff_id`, `staff_name`, `staff_role`, `action`, `target_kind`, `target_id`, `before`, `after`, `reason`) and `next` (pass it as `before`). `from` and `to` are ISO 8601 |
| `GET /admin/v1/commands` | Every command with its `lowest_role` and (T-821) `scope` (`world` or `every_world`: account-wide), the `read_role`, the `roles` and the `world` answering |
| `GET /admin/v1/worlds` (T-821) | `current` (the world answering) and `worlds[]` of the staff member's scope, by id, from the shared list every world writes at its heartbeat: `id`, `name`, `status` (a "World statuses" term, as players see it), `players`, `player_limit`, `open_for_logins`, `open_for_characters`. Without a database, this world alone |
| `GET /admin/v1/accounts/{id}/moderation` (T-806) | `account_id`, `banned`, `muted` (in force now), `bans[]` and `mutes[]` newest first (`id`, `kind`, `from`, `until` (null: no end), `in_force`, `audit_id`, `lifted_at`, `lifted_audit_id`), `requests[]` (as below) |
| `GET /admin/v1/accounts/{id}/premium?before=&limit=` (T-1053) | The account's premium currency (ADR-008 R14; account-wide, an every-world scope only): `account_id`, `balance`, `paid`, `earned`, and its premium ledger newest first, `items[]` (`id`, `at`, `world` (a spend's; null for account-wide grants and revokes), `kind` ("Premium ledger kinds"), `reason` ("Premium ledger reasons"), `ref_id` (the order, callback or request id), `amount`, `paid`, `earned`, `unrecovered` (a refund's shortfall: spent already, for staff to decide), `balance_after`, `entry_id` (a purchase's catalogue entry), `staff_id`, `audit_id`), and `next` (pass it as `before`). 404 `unknown_target` for no such account |
| `GET /admin/v1/characters/{id}/staff-changes?before=&limit=` (T-806) | The item, currency and place changes staff made to the character: its audit rows (as `/audit`), newest first, and `next` |
| `GET /admin/v1/requests?status=&account=&before=&limit=` (T-806) | The support queue, newest first: `items[]` (`id`, `account_id`, `kind`, `status`, `opened_at`, `opened_audit_id`, `closed_at`, `closed_audit_id`) and `next` (pass it as `before`). `status` is a "Support request statuses" term |
| `GET /admin/v1/stalls?after=&limit=` (T-1050) | The vending stalls open in this world **now**, oldest first: `items[]` (`character_id`, `name`, `map_id`, `channel` (0 on a map without channels), `stall` (its number, new at each opening on this server run), `sign` (a "Stall signs" term: there is no player-written text), `items` (listings), `owner_online` (false: it stands with nobody playing its owner)) and `next` (pass it as `after`). From memory only: each map instance keeps a board of its open stalls, made again at the end of a tick that changed one; nothing is read from the database. A development login's stall is left out |
| `GET /admin/v1/stalls/{character id}` (T-1050) | One open stall read on its owner's tick: `stall` (as above), `listings[]` (`entry_id`, `item_id`, `quantity` for sale, `price` of one, `refine`, `cards`), `proceeds` (currency it holds for the owner). 404 `unknown_target` when that character has no open stall here; 504 `timeout` when the world does not answer |
| `GET /admin/v1/chat-reports?status=&account=&before=&limit=` (T-901) | Players' reports of chat lines, newest first: `items[]` (`id`, `reported_at`, `reporter_account_id`, `reporter_character_id`, `sender_account_id`, `sender_character_id`, `channel`, `text` (what was said: the server's copy, never the reporter's), `said_at`, `status` (a "Chat report statuses" term), `closed_at`, `closed_audit_id`) and `next` (pass it as `before`). `account` matches the sender or the reporter |

`/status` (T-806) also has `maintenance`: `on`, `since`, `games_end_at` (null once the games have ended), and (T-821) `world`: `id`, `name`, `players` (as the player limit counts them),
`player_limit`, `open_for_logins`, `logins_closed` (staff's `close_logins`, maintenance apart), `open_for_characters`, (T-1050) `channels[]`: each open channel of each channeled map (`map_id`, `channel`, `players` inside or on their way in (a stall whose owner is away counts), `limit`
(the map's `channels.players`), `max_channels`, `tick_p50_micros`, `tick_p99_micros`), and each of `instances[]` has `channel` (its number, or null on a map without channels), and (T-824) `row_lost`: true once another process took this world's
row (this one was silent for `worlds.offline_after_ms` or more). This process then keeps its games and takes no new login (`bye maintenance` at `hello`; a resume still gets back in); stop it.
`/worlds` shows the row, which is then the other process's. `/characters/{id}` has (T-1050) `place`: where the character is in this world now, from memory (`map_id`, `channel`, `stall_open`,
`away`: it stands as its stall with nobody playing it), or null when it is not here. Characters (`/characters`, `/accounts/{id}`, `/characters/{id}`) have `world`;
audit rows have `world` (whose admin API ran the command), and `/audit` takes `world=`.

No answer ever holds a password hash, a session token or its hash. A query parameter that is malformed, given twice, or over 128 characters is `invalid_request`; `limit` is 1 to `max-page-size`.

```powershell
Invoke-RestMethod -Headers $h http://127.0.0.1:7781/admin/v1/status
Invoke-RestMethod -Headers $h "http://127.0.0.1:7781/admin/v1/accounts?name=ada"
```

## Commands

`POST /admin/v1/commands/{action}` with a JSON object; every command has `reason` (1 to 500 characters, required). The answer is
`{"outcome":"done|accepted|refused","request_id":"...","audit_id":7,"error":null,"result":{...}}`: 200 when done or accepted, otherwise 400 (`invalid_request`, `reason_required`), 403 (`forbidden`: the role is below
the command's; `out_of_scope`: the world scope does not reach it, T-821), 404 (`not_found`: no such command), 409 (`unknown_target`), 503 (`unavailable`), 504 (`timeout`: the world did not answer; nothing was changed).

| Action | Lowest role | Body | What it does |
|--------|-------------|------|--------------|
| `kick` | `support` | `account_id`, `reason` | Ends every session of the account and its live game, as a password change does (T-710): `bye kicked`, the character (also one in its grace period) leaves on its next tick, saved, its resume token dead. The player signs in again. `accepted` when it was in the world, `done` when not; `result`: `was_online`, `sessions_ended` |

T-806's commands (ARCHITECTURE §12.7). Every one is refused with nothing changed and no row for a field that is missing or out of range (`invalid_request`), and `unavailable` without a database.
Times in answers and rows are ISO 8601, UTC.

| Action | Lowest role | Body | What it does |
|--------|-------------|------|--------------|
| `ban` | `gm` | `account_id`, `minutes` (1 to 5,270,400; leave it out for a ban without an end), `reason` | In one transaction: the ban, every session of the account ended, the row. Then `bye banned` (with `retry_after`) to whatever plays here, and the character leaves saved; sign-in answers `account_banned`, every `hello` `bye banned`, on every process; a game on another process ends at its ban watch (10 s). `accepted` when it was playing here, else `done`; `result`: `until`, `was_online`, `sessions_ended`. Refused: `unknown_target`, `already_banned` |
| `unban` | `gm` | `account_id`, `reason` | Lifts the ban in force; `result.sanction_id`. Refused: `unknown_target`, `not_banned` |
| `mute` | `support` | `account_id`, `minutes` (required), `reason` | Stores the mute; chat (T-901) asks `ModerationChecks.MaySpeakAsync`. `result.until`. Refused: `unknown_target`, `already_muted` |
| `unmute` | `support` | `account_id`, `reason` | Lifts the mute. Refused: `unknown_target`, `not_muted` |
| `give_item` | `gm` | `character_id`, `item_id`, `quantity` (1 to 10,000), `reason` | New entries with new ids (never into a stack), marked `source = admin` in `admin_items`. In the world: on the tick, the player sees it (`inventory_changed`, cause `staff`), and the row lands with the next save (`done` with `audit_id`, or `accepted` with `result.saving = "pending"` after 10 s). Not in the world: in the database (`done`). `result`: `carried`, `entry_ids` (comma-separated), `was_online`. Refused: `unknown_item`, `unknown_target`, `never_saved`, `character_busy` (another server holds it, or its last save has not landed: retry, or kick first), `inventory_full`. Weight is not checked |
| `remove_item` | `gm` | `character_id`, `entry_id` (the permanent instance id, from `/characters/{id}`), `quantity`, `reason` | Takes units of that entry; a worn one comes off first. Roads as `give_item`; `result.quantity` (what is left). Refused: `item_gone`, `not_enough`, and as `give_item` |
| `change_currency` | `gm` | `character_id`, `amount` (not 0; below 0 takes), `reason` | Roads as `give_item`; `result.currency`. Refused: `not_enough`, `currency_limit`, and as `give_item` |
| `unstick` | `gm` | `character_id`, `reason` | To its save point: in the world as a respawn moves it (its fight ends; a dead one respawns), else its stored place (the content's start when it has no save point). `result`: where from and to |
| `announce` | `gm` | `text` (1 to 80 characters, one line: two lines on the smallest phone HUD at its largest scale), `reason` | An `announcement` to every session playing on this server; `result.sent`. The text is in the row |
| `start_maintenance` | `admin` | `warning_seconds` (0 to 3,600), `reason` | No new login here from now (`bye maintenance`); those playing get an `announcement` of kind `maintenance`; when the warning is over every game here ends (`bye maintenance`, saved) and the server runs on. `accepted`; `result`: `warned`, `games_end_at`. Refused: `maintenance_on` |
| `end_maintenance` | `admin` | `reason` | Logins open again; a pending end of the games is called off (`result.games_end_called_off`). Refused: `maintenance_off` |
| `open_request` | `support` | `account_id`, `kind` (`deletion`, `export`), `reason` | Puts a request that came in through support in the queue, once support has checked it is the owner's; `result.request_id` |
| `complete_request` | `support` | `request_id`, `reason` | A `deletion`: T-703's path, with its wait (`--account-erase-days`): every session and game ends, nobody signs in, it is erased after the wait unless the owner keeps it; `result`: `erase_after`, `sessions_ended`. An `export`: `result.export`, everything stored about the account as JSON, for staff to send (no e-mail is sent); the row says it was done, never the data. Refused: `unknown_target`, `request_closed`, `account_deleting` |
| `cancel_request` | `support` | `request_id`, `reason` | Closes the request without handling it. Refused: `unknown_target`, `request_closed` |
| `close_report` (T-901) | `support` | `report_id`, `reason` | Closes a player's report of a chat line: the status and the audit row in one transaction; the row holds the report's number, status and ids, never the line. What staff do about the sender is its own command (`mute`, `ban`). A closed report is erased 30 days later (`--chat-closed-report-days`). `result.closed_at`. Refused: `unknown_target`, `report_closed` |

T-821's commands: a world's live settings (ARCHITECTURE §12.10). Each writes its row first (a database that does not answer changes nothing: `unavailable`), then changes the world; the
world's row shows it at its next heartbeat (`--world-heartbeat-ms`, 5 s), so the players' server list and `/worlds` do. A change to what it already is is still `done` and audited
(`result.changed` false). `result`: `target_kind` `world`, `target_id` the world id, `changed`. A restart takes the start options again (`--net-max-sessions`, `--world-new-characters`, logins open).

| Action | Lowest role | Body | What it does |
|--------|-------------|------|--------------|
| `set_player_limit` | `admin` | `limit` (0 to 100,000), `reason` | The player limit now (`Gateway.SetPlayerLimit`). Lowering it ends no game: new logins get `server_full` until the players fall below it. 0 closes the world to new logins; the list shows `full`. The row's `before` has the limit and the players |
| `close_logins` | `admin` | `reason` | No new login here (`bye maintenance` at `hello`, as in maintenance; a resume still gets back in); the list shows `closed`. Nobody playing is warned or sent away. Maintenance is apart: `end_maintenance` does not open a world staff closed |
| `open_logins` | `admin` | `reason` | Logins open again, unless maintenance is on. Refused: `row_lost` (T-824: another process took this world's row; stop this one) |
| `close_new_characters` | `admin` | `reason` | No new character on this world (`world_closed` at creation, also from another world's gateway once the row says so); existing ones play on |
| `open_new_characters` | `admin` | `reason` | New characters may be made here again |

T-1050's commands: stalls and channels. Both act on a character the world answering holds **now** (playing, in its grace period, or standing as its stall), found in memory; else
`not_in_world`. Each runs as a step on the tick of the character's instance, then writes its row before it answers (the change is not in the database); `result` and the row hold ids, numbers
and terms only (a stall's sign is a term).

| Action | Lowest role | Body | What it does |
|--------|-------------|------|--------------|
| `close_stall` | `gm` | `character_id`, `reason` | Closes the character's open vending stall, its owner playing or away, as the owner's own close does (the player is told `closed`): in turn with that tick's purchases (a purchase before it is whole, one after it finds the stall closed). **Nothing is deleted**: the listed items never left the owner's bag; the proceeds it held are paid to an owner who plays, or kept (saved with the character) for one who is away until its next login. A stall without its owner leaves nothing to stand for, so that character leaves the world, saved. `result`: `stall`, `sign`, `listings`, `owner_online`, `proceeds_paid`, `proceeds_held`. Refused: `not_in_world`, `no_stall` |
| `premium_grant` (T-1053) | `admin` | `account_id`, `amount` (1 to 100,000,000), `reason` | Gives the account premium currency (ADR-008 R14), **earned** (never paid: paid currency comes only from a store order), on every world. The premium ledger row (`staff_grant`, its id the request id, the staff member and the audit row named on it) and the audit row (before and after: `premium_balance`, `paid`, `earned`) are one transaction. The same request id again gives nothing and answers the first change (`result.repeated`: true). `result`: `ledger_id`, `balance`, `repeated`. Refused: `unknown_target`, `currency_limit` (over 1,000,000,000) |
| `premium_revoke` (T-1053) | `gm` | `account_id`, `amount` (1 to 100,000,000), `reason` | Takes premium currency back (support; a refund settled by hand), **never more than the account holds** (paid first, then earned): a ledger row (`staff_revoke`) and the audit row in one transaction; the same request again takes nothing. A store refund or chargeback goes by its order id instead (T-1054), down to zero. `result` as `premium_grant`. Refused: `unknown_target`, `not_enough` |
| `move_character_channel` | `gm` | `character_id`, `channel` (1 to 1,000), `reason` | Moves the character to that channel of the map it is on, by a player's own switch rules: refused `dead`, `in_combat`, `trading`, `stall_open` (close the stall first), `on_cooldown` (the switch cooldown holds for staff too), then under the world's lock `unknown_channel`, `same_channel`, `channel_full`; `not_channeled` on a map without channels. A refusal changes nothing and the player is told nothing; a move is the player's switch (same cell, a fresh view, its cooldown starts). `result`: `map`, `from_channel`, `to_channel` |

Not built (T-1050, the owner's call): a record of past stall sales to trace a trade (it needs a table of its own; the server log has one `[stall]` line a sale), and closing a whole channel.

Maintenance, announcements and the live settings are this server process's only (ADR-002 row 320); bans and mutes are the database's.

```powershell
$body = @{ account_id = "<id>"; reason = "spamming the start square" } | ConvertTo-Json
Invoke-RestMethod -Method Post -Headers $h -ContentType application/json -Body $body http://127.0.0.1:7781/admin/v1/commands/kick
```

`client/run-e2e.ps1 -Run kick` does exactly this against a real client; `-Run moderation` gives an item, bans and unbans (T-806); `-Run chat` reads and closes a player's report and mutes the sender, whose next line is refused (T-901).

```powershell
$gm = $h.Clone(); $gm["X-Staff-Role"] = "gm"
$body = @{ character_id = "<id>"; item_id = "<item id>"; quantity = 1; reason = "ticket 1234: reward lost in a crash" } | ConvertTo-Json
Invoke-RestMethod -Method Post -Headers $gm -ContentType application/json -Body $body http://127.0.0.1:7781/admin/v1/commands/give_item
```

## Trust: what the server checks, and what it takes from the panel

The panel signs staff in with OIDC and MFA (§12.2); the server has no identity provider of its own. So:

- **The server checks** that the caller holds the service credential (constant time: both sides are SHA-256 digests compared with `FixedTimeEquals`), the shape of the staff member, that the role is one of
  `support`, `gm`, `admin`, the command's lowest role and world scope in `AdminCommandTable` (one table, on the server, for every command, whatever the panel shows), the reason, the rate limits, and every field of every command.
- **It takes from the panel** that the person is who the id says and holds that role on those worlds (T-821: the scope is the panel's word, as the role is). Only something with the credential can say it, and the credential lives with the panel on the private network.
- **Why:** verifying the OIDC token itself would need the identity provider's configuration in the game server and a second trust path to keep working; the template keeps one boundary (the private network
  and the credential). Its cost: whoever has the credential can name any staff member and role. Keep it in a secret store, rotate it (restart with a new one), and never give it to a person.
  A fork that wants the server to check staff itself has the panel forward the provider's signed ID token (or its own signed assertion) in a header and verifies it here against the provider's keys: a
  follow-up, not built.

## Audit log

Table `admin_audit` (one row per change: `id`, `at`, `request_id`, `staff_id`, `staff_role`, `action`, `target_kind`, `target_id`, `before`, `after` (JSON), `reason`, and (T-821, migration
`AdminAuditWorld`) `world_id`: the world whose admin API ran the command; rows from before are `main`) and `admin_staff` (the staff the
rows name: id, display name, last role, first and last seen). A change in the database and its row are **one transaction** (kick ends the sessions and writes its row together); a change that is not in the
database gets its row written before the answer (`IAdminStore.AppendAuditAsync`). A refused command changed nothing and writes no row.

**Append-only:** triggers refuse every `UPDATE`, `DELETE` and `TRUNCATE` of `admin_audit`, whoever asks, the table's owner included (the template's server runs as the owner of its tables, so
grants alone could not hold it); a staff row named by the log cannot be deleted either. What still gets past them is DDL (dropping a trigger), which the server only runs in migrations. A deployment that
wants even that closed runs migrations as the owner role and the game server as another role with `SELECT, INSERT` on `admin_audit`, `SELECT, INSERT, UPDATE` on `admin_staff` and its usual rights
elsewhere. Erasing an account leaves its rows (docs/STORE_COMPLIANCE.md §6 "Audit rows").

## Events and the road into the tick

After a change is made and audited, `AdminActionApplied` (audit id, request id, staff id and role, action, target) is raised on the **admin event bus** (`AdminEvents`, an `EventBus` like an instance's,
dispatched at once on the request's thread). A subscriber that must touch the world queues an intent, as the gateway does.

A command that reads or changes the world does it in a **step on the tick**: `AdminRoad.OnTickAsync(entity, action, step)` queues an `AdminIntent` on the instance that holds the entity; `AdminSystem`
(last before the AOI) runs it there with the tick's context, like any intent, and the command waits up to `step-timeout-ms`. Kick reads the character's place this way for its `before`.

## Chat (T-901)

`mute` is what chat asks (`ModerationChecks.SpeakAsync`, cached 5 s per account; a mute made through this server is seen at once). Reports come from players (`report` on the game's socket) and
are read with `GET /chat-reports` and closed with `close_report`. **For T-805** the panel needs: a reports page (open first; the line, the channel and both times; the sender's and the
reporter's character names looked up by id with `/characters/{id}`; links to the sender's moderation page), a Close button that asks for the reason, and Mute and Ban beside it (the
existing commands). Tell staff that the line in a report is personal data: do not copy it into a reason.

## How T-805 and T-806 build on it

- **T-805 (the panel)** references `Game.Shared` for the paths, headers and terms, does OIDC and MFA, maps its groups to the three roles, sends the five headers on every call, shows `GET /commands` to grey out
  what a role cannot do (the server checks anyway), and tells staff to keep personal data out of reasons. It keeps the credential in a secret store and calls only over the private network.
- **T-806 (moderation and support)** adds each command as an `IAdminCommand` with a row in `AdminCommandTable` and its action in `AdminActions` (and VOCABULARY). A command whose change is in the database
  makes it and its row in one transaction in `PostgresAdminStore` (as `EndSessionsAsync` does); one that changes a character in the world does it in a step on the tick (`OnTickAsync`) and writes its row
  before answering, or, for items and currency, through the character's next save. Mute and ban need checks at login and on the live session (a new `bye` reason for a ban); maintenance mode needs a
  timed kick of everyone (this command, in a loop). Items it creates get new ids and `source = admin` (§12.3).
