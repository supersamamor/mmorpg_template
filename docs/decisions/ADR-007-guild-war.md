# ADR-007 — Guild war ("Hostile Takeover"): team hostility on a private map, capture points, scheduled matches

| Field | Value |
|-------|-------|
| Status | Accepted (built in T-1026). 30 a side is refused at load until device measurements exist; what is open is listed under "Not decided" |
| Date | 2026-12-22 |
| Decided by | Project owner, in the game brief: "20v20/30v30 Guild Wars (Hostile Takeover turf battles)", and the order to build it now although ARCHITECTURE §13 listed guild war and PvP balance as v2 |
| Applies to | The game on the branch `extend/job-based-mmorpg` (ADR-005). Every piece is a generic primitive read from content |
| Options considered | Where the fight is: A the `pvp` zone kind on a shared map, B a private map whose rule makes teams hostile. What a team is: A the party, B the guild. Where the match lives: A one tick system, B a service off the tick with a tick system per instance |

## Context
What the code had on 2026-12-22 (HEAD `f5dd7f5`), read from the code and not from the plans:

- **No player could damage a player anywhere.** Combat knew two sides: the players' side (`Entity.OnPlayerSide`: a player or a player's summon) and the
  monsters'. An auto-attack on anything but a monster was refused twice: by the gateway (`ClientSession.RequestAttack`: "no PvP in v1") and by combat
  (`CombatSystem.CanStart`). A skill, an area, a chain, a ground zone, an aura and a trigger all asked "same side or not" by comparing `OnPlayerSide`.
  `Game.Tools stats --duel` only simulates two stat sheets through the resolver; it is not play. The resolver itself (`CombatResolver`) was already
  target-agnostic, as §13 asked: it reads two stat sheets and never asks what the target is.
- **The `pvp` zone kind** is in the vocabulary and the grid format since v1 and nothing reads it.
- **Guilds** (T-904, `GuildService`) are the database's: a guild, its ranks and members are rows; the service keeps who of them plays on this process.
  A server without a database (the development login) has no guilds at all. The guild row has no free document or counter for a record.
- **Private map instances** (T-1020): a map with `instance: party` or `duo` gets an instance per group, with a lifetime, an empty grace, a cleared grace, an
  exit, a cap of 1 to 50 characters, and a policy (`IInstancePolicy`) that says who is a group. A character in its disconnect grace period stays inside.
- **The dungeon queue** (T-1021): a service off the tick (`QueueService`) that decides, a roster of plain data both sides share (`QueueRoster`) and a tick
  system per instance (`QueueSystem`) that reads the characters and sends them in through the world's admission.
- **The calendar** (T-1014) and **live events** (T-1015): a `schedule.*` is on or off by the server's wall clock; `--calendar-now` moves it in development.
- **Channels** (T-1025) are for shared hubs; a private map has none.
- **The crowd cap**: `aoi.max_visible` is 50 entities a client is sent, itself included (ARCHITECTURE §9: 10 KB/s at 50 visible, 40 animated characters at
  full rate, a worst case of 8 LOD0 + 32 LOD1 characters inside 150k triangles). T-214 measured 11.3 KB/s at 60 and 13.4 KB/s at 80.
- **Rewards**: a bag transaction with a number of its own (`QuestItemsRequested`, paid once however often it is asked) and a plain currency grant
  (`CurrencyRewardRequested`).

## Decision
A guild war is a **scheduled match between two guilds on a private map whose rule makes the two teams hostile**. Nothing about the sample war is in C#.

1. **The fight is on a private map (option B), not in a `pvp` zone.** A new "Map instance modes" term `war` and a new map field `hostility`
   ("Map hostility": `none`, `teams`). On a `teams` map, players of different teams are on different sides; everybody else is as before. Open-world PvP
   by zone is not built: the `pvp` zone kind stays reserved and unread. A zone on a shared map would let bystanders be attacked, could not cap the crowd,
   and would put the fight on a map with shops, stalls and save points.
2. **A team is a guild (option B).** A team is a number on the entity (`Entity.Team`: 0 none, 1 or 2), set by the war system when the character arrives in
   the match's instance and cleared when it arrives anywhere else. Combat's one question, "same side?", is now `Entity.Side`: 0 for the monsters' side, and
   for the players' side 1 plus the team. Outside a war every player's team is 0, so every comparison gives what it gave before.
3. **The war definition** (`war.*`, `content/wars/`): `schedule_id`, `map_id`, `team_size`, `min_fighters`, `low_turnout_reward_percent`, `signup_seconds`,
   `match_seconds`, `score_to_win`, `capture_score_per_second`, `respawn_seconds`, `respawn_protection_seconds`, `protection_status_id`, `rewards.winner`
   and `rewards.loser`. `balance.yaml` gets a `war` section: `pvp_damage_percent`, `rematch_reward_percent`.
4. **Team size against the phone.** Both full teams must fit what a phone is sent: `2 x team_size <= aoi.max_visible`, checked at load (`war.invalid`), and
   the war's map must hold them (`max_players >= 2 x team_size`). With the cap at 50, 20 a side loads and **30 a side is a load error that says why**.
   The cap is not raised here: 60 characters in one view was measured above the network budget (T-214), and no phone has drawn 60 fighting characters.
   30 a side waits for those measurements.
5. **The match.**
   - *Schedule.* When the war's schedule becomes active, sign-up opens for `signup_seconds`; then the match runs for `match_seconds`. A war that began runs to
     its end whatever the schedule does; the next one begins the next time the schedule becomes active. A server that starts inside a window opens the
     sign-up then.
   - *Sign-up.* The guild's leader (rank 0) signs the guild up and may withdraw while the sign-up is open. Nothing is paid or held.
   - *Pairing* (`WarRules.Pair`, pure): in sign-up order; each guild takes the next guild it has not met this game day, and a guild it has met only when no
     other is left. An odd guild out is told (`bye`) and nothing was taken from it.
   - *Entry.* Each pair gets one private instance of the war's map, made by T-1020's machinery when its first fighter arrives (key `war:<match>`). A member
     who plays asks to join (`war_join`); the service gives places first come first in, up to `team_size` a team, and hands the character to the tick,
     which sends it to its team's base through the world's admission. Late joiners enter while there is room. Walking in by a door finds no place and is
     refused (`no_match`).
   - *End.* By score (`score_to_win`) or by time; a higher score at the time wins, equal scores are a tie. A match nobody entered ends 0 to 0 as a tie.
6. **Fighting.** Server authoritative, on the existing combat path and formulas. One scale: damage a player-side attacker deals to a player-side target
   on a `teams` map is multiplied by `war.pvp_damage_percent` (at least 1 for a hit that dealt damage). `formulas.yaml` is not changed.
   - Hostile skills, auto-attacks, hostile areas, chains, ground zones, enemy auras, knockbacks, pulls, interrupts and statuses reach the other team.
   - Friendly skills, heals, revives, friendly areas, party auras and party triggers reach the own team only: **friendly fire is off**, and nothing friendly
     crosses teams, also for two characters of one party or one duo bond that stand on different teams (a held status that is not a debuff is never
     held across sides; a duo skill is not run across sides).
   - Taunts stay monster-only. A player's summon is on its owner's team; it attacks monsters only, and may be attacked by the other team.
   - **Overtime** (T-1023) cannot be on inside: joining is refused while a risk mode is on or its pouch holds anything, and the toggle is refused on a
     `teams` map. **Vending stalls** (T-1024): a `teams` map may have no `stall` and no `safe` zone (validated), and joining is refused with a stall open.
   - Chat's blocks do not stop combat (combat never knew them); chat's own rules are unchanged.
7. **Capture points and bases.** Two new zone kinds: `capture` (held by the team with more living fighters standing in it; equal numbers hold nothing; each
   held point gives its holder `capture_score_per_second` every second) and `team_base` with a new zone field `team` (1 or 2): where the team arrives and
   respawns.
8. **Death and leaving.** A death on a `teams` map costs no EXP, and nothing else is lost (the game drops nothing on death, and Overtime cannot be on). The
   dead fighter is put back at its base after `respawn_seconds`, with `protection_status_id` held for `respawn_protection_seconds` (the sample's status is
   immune to damage). A disconnected fighter keeps its place for the gateway's grace period. A fighter that leaves the guild, is kicked, or asks to leave
   is sent to the map's exit and its place is free.
9. **Rewards and record.** From content, through the bag's transaction (`QuestItemsRequested` with a number of the character's own): paid once per character
   per match, to the fighters inside when the match ends; a bag that cannot take the items is paid the currency alone. Reduced by
   `low_turnout_reward_percent` when either side had fewer than `min_fighters`, and by `war.rematch_reward_percent` when the pair already met that game day.
   **No war record is saved**: the day's pairings and results are kept in the server's memory for the pairing rule, and each match and each reward is one
   log line with ids only. A saved win and loss count needs a migration (the guild row has no place for it) and is left for a task of its own.
10. **Abuse.** Sign-up, join and look are rate-limited per account; the pairing rule and the two reward cuts bound win trading; a reward needs presence at
    the end.
11. **Guilds without a database.** The war asks one seam who is in which guild (`IWarGuilds`): the guild service in a server with a database. A development
    server without one can be given guilds for a run (`--war-dev-guilds`, refused outside development), as the duo bond is kept in memory there, so the war
    can be played and scripted with development logins.

## Consequences
- Combat compares `Side`, not `OnPlayerSide`, wherever it asked "same side". A test holds that two players with no team behave exactly as before.
- The gateway lets an attack on a player through to the tick; combat refuses it (`invalid_target`) unless the two are on different sides.
- The client is told the teams of the fighters in its match (entity and team number), the scores, the points' holders and the time left: all of it what a
  fighter may see. It is never told a hidden number (the damage scale, the reward cut before the result).
- A `teams` map has no safe zone, so no rule of combat keeps a fighter out of reach but the respawn protection.
- One tick thread per running match (T-1020's cost), bounded by the world's instance cap.

## Not decided
- 30 a side: needs the crowd measurements of a reference phone (§9) and a decision on the crowd cap.
- A saved war record, a ladder, seasons, territory that stays owned between wars ("turf").
- PvP balance: one scale is a start. Stuns, immunities and burst were tuned against monsters.
- Summons that fight players; kills as score; a spectator view; wars between more than two guilds.
- Cross-process wars (a war is one server process's, as parties and the queue are).
