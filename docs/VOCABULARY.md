# Vocabulary

The single source of truth for names used across code, content, and formulas.
Add new terms here in the same change that introduces them.

## Id namespaces
| Prefix       | Type                  | Example                 |
|--------------|-----------------------|-------------------------|
| `job.`       | Job / class           | `job.warden`         |
| `skill.`     | Skill                 | `skill.bash`            |
| `item.`      | Item (any kind)       | `item.red_potion`       |
| `monster.`   | Monster               | `monster.slime`         |
| `status.`    | Buff / debuff         | `status.stun`           |
| `quest.`     | Quest                 | `quest.first_hunt`      |
| `npc.`       | NPC                   | `npc.guide`             |
| `dialogue.`  | Dialogue graph        | `dialogue.guide_intro`  |
| `shop.`      | Shop (T-603)          | `shop.meadow_goods`     |
| `outfit.`    | Outfit, looks only (T-708) | `outfit.rain_cloak` |
| `schedule.`  | Schedule: when something is on, by the server's calendar (T-1014) | `schedule.night_shift` |
| `event.`     | Live event: bonuses and announcements while a schedule is active (T-1015) | `event.night_differential` |
| `track.`     | Daily track: daily quests worth points, milestones with rewards, catch-up vouchers (T-1016) | `track.dtr` |
| `risk_mode.` | Risk mode: a toggle with bonuses, a growing status and a pouch that is lost on death (T-1023) | `risk_mode.overtime` |
| `war.`       | Guild war: a scheduled match between two guilds on a map whose rule makes the teams hostile (T-1026) | `war.hostile_takeover` |
| `premium.`   | Premium catalogue entry: what premium currency buys, an allow-list checked at load (T-1053, ADR-008 R15) | `premium.rain_cloak` |
| `map.`       | Map                   | `map.starter_town`      |
| `drop.`      | Drop table            | `drop.slime`            |
| `exp.`       | EXP table             | `exp.base`              |

Ids: lowercase, `a-z0-9_`, one prefix. Display names are separate fields.

## Appearance option namespaces
Options defined inside `content/appearance.yaml` (ARCHITECTURE §7.5.1), not registry definitions. Unique in the file; cosmetic only.

| Prefix       | Option       | Example              |
|--------------|--------------|----------------------|
| `face.`      | Face variant | `face.male_calm`     |
| `hair.`      | Hairstyle    | `hair.male_crop`     |
| `skin.`      | Skin tone    | `skin.fair`          |
| `haircolor.` | Hair colour  | `haircolor.chestnut` |

## Duo card option namespaces
Options defined inside `content/balance.yaml` `duo` (T-1019, ARCHITECTURE §6.16), not registry definitions: what a profile card may say. Unique in their list;
lower-case letters, digits and underscores after the prefix, 40 characters in all. A card holds ids only, never text a player typed.

| Prefix       | Option                | Example            |
|--------------|-----------------------|--------------------|
| `playstyle.` | How its owner plays   | `playstyle.chill`  |
| `shift.`     | When its owner plays  | `shift.night`      |
| `voice.`     | Voice chat            | `voice.sometimes`  |
| `dept.`      | A department tag      | `dept.finance`     |

## Genders
`male`, `female` (character creation; one body type and rig each; cosmetic only)

## Appearance colour roles
`skin`, `hair`, `cloth` (T-706: the painted colours of a character's models that its own colours replace, in a manifest entry's `recolor`; `skin` takes the skin tone, `hair` the hair colour, `cloth` the job's `look.cloth_color`)

## NPC look
`look` on an NPC (T-1100, D-1093 option A, ARCHITECTURE §7.5.1): the NPC as a person on the player kit, drawn by the player merge (one surface). Fields: `gender`,
`skin`, `face`, `hair`, `hair_color` (the ids of a player's appearance, from `appearance.yaml`; the face and hairstyle of that gender), `job_id` (a lead wears its
job's `look.cloth_color`, not the job's pieces) or `cloth_color` (`#RRGGBB`), never both, and `pieces` (`model_asset_key` each: held props, headgear, a job's head
piece; always drawn, no slot). Every id and key is checked at load (`npc.look`, references, asset keys). The display bundle carries it with the cloth colour worked
out and no job id. An NPC without a look is drawn by its `model_asset_key`, which stays the fallback for a theme without the character bodies. Cosmetic only.

## Asset key prefixes
| Prefix      | Asset                                              |
|-------------|----------------------------------------------------|
| `model.`    | 3D model (`.glb`): character, monster, equipment, prop |
| `anim.`     | Animation library for one rig                      |
| `scene.`    | Godot scene, e.g. a map's visual scene             |
| `tex.`      | Standalone texture                                 |
| `mat.`      | Material                                           |
| `vfx.`      | Visual effect (particles, decals)                  |
| `sprite.`   | 2D image used in the 3D world (billboard, ground marker) |
| `icon.`     | UI icon                                            |
| `ui.`       | Other UI art                                       |
| `portrait.` | Dialogue portrait                                  |
| `sfx.`      | Sound effect                                       |
| `music.`    | Music track. A map's track is named by the **kind of map**, not the map (T-1049): `music.map.plaza`, `music.map.office`, `music.map.commute`, `music.map.field`, `music.map.dungeon`, `music.map.boss_room`, `music.map.war`, `music.map.break_room`; maps of one kind share it |
| `font.`     | Font                                               |
| `ambience.` | Ambience loop (a map's background sound)           |
| `minimap.`  | A map's minimap picture (T-812): `minimap.` + the map's id (`minimap.map.starter_meadow`), drawn by the map export; never named in content |

## Prop size classes
`large` — a theme manifest entry's `size_class` (T-1104, THEMES.md §1.1), on a whole static prop (`model.prop.*`) only: big scenery with its own limits (16 units
long, 4 high, near mesh 3,000 triangles, a far mesh of at most 1,500 required, texture 512). Without it a prop is at most 4 units across. Theme data, not content.

## Job steps
`starting job`, `first job`, `promotion` — how many steps a job is from a job with no `parent_job_id` (T-1102): a starting job has none (`job.wanderer`), a first
job's parent is a starting job, and a promotion is two or more steps away (its parent is a first job, D-1068). Worked out from the content's `parent_job_id`
chain, never named in code; themegen draws a promotion's emblem on the **senior crest** (`icons/templates/job_senior.svg`, THEMES.md §6.4).

## Icon palette colours
`brass`, `brass_light` — the named colours of `tools/themegen/icons/palette.json` (T-1102) that icon templates use as `{palette.<name>}`: the senior crest's band
and its star. Tool data, not content; a template naming a colour the file lacks fails the generator.

## Character image cells
`cell` (128 x 128), `small cell` (64 x 64, four to a cell), `white cell` — the regions of a game theme's one character image (T-1106, THEMES.md §7), made by
`meshgen pack`: a generated base body takes a 3 x 3 block of cells, a rigid piece (a worn piece or a generated hairstyle) a cell or a small cell by the **cell
rule** (a small cell when its near mesh has at most 1.25 square cells of surface), and the white cell (a small cell, the first quarter of cell 0) is what the
placeholder parts read. Tool data, not content.

## World units
Distances, ranges and AoE sizes are in **cells** (1 cell = 1 world unit, Chebyshev distance).
`move_speed` is in **cells per second**.

## Asset plan kinds
`model`, `scene`, `animation`, `vfx`, `sfx`, `ambience`, `music` — the `kind` of a row of a theme's asset plan (T-1085, THEMES.md §8), from the key's prefix
(`model.`, `scene.`, `anim.`, `vfx.`, `sfx.`, `ambience.`, `music.`). An `animation` row names a clip a skill's `animation_id` needs on a rig's library:
`<library key>.<animation id>` (`anim.blob.cast`). Icons are not in the plan: T-1061's coverage check holds them.

## Asset routes
`meshy`, `elevenlabs`, `hand`, `code`, `cc0`, `placeholder_ok` — how a planned asset is made (T-1085): Meshy's image-to-3D through `tools/meshgen`; ElevenLabs'
sound-effects API through `tools/soundgen`; by hand (a skinned part, a keyed clip, a built effect); by a generator in the repository (`tools/themegen`,
`tools/mapgen`); a free CC0 asset imported with the owner's approval; or the template's placeholder, accepted for release.

## Asset plan statuses
`needs_design`, `designed`, `generated`, `in_game` — how far a planned asset is (T-1085), in order: no approved card or sound line yet; a card or line is
approved; made but not chosen into the game's theme; the game's theme ships it (an animation: the rig's library has the clip).

## Audio buses
`music`, `sfx`, `ui`, `ambient` — the bus a sound plays on (ARCHITECTURE §7.8). Without a `bus`, a manifest sound follows its key prefix: `music.` → `music`, `ambience.` → `ambient`, `sfx.` → `sfx`.

## Audio default categories
Keys of the manifest's `audio.defaults` (category → `sfx.` key): `monster.aggro`, `monster.hit`, `monster.die`, `item.use`, `item.equip`, `ui.tap`, `ui.open`, `ui.close`, `ui.error`,
and for every weapon type: `weapon.<weapon_type>.swing`, `weapon.<weapon_type>.impact` (e.g. `weapon.dagger.swing`).
Keys of `audio.events` are "Events (event bus)" names.

## Directions (facing)
`n`, `ne`, `e`, `se`, `s`, `sw`, `w`, `nw`

## Cell flags
`walkable`, `blocks_los`

## Map object types
`spawn`, `warp`, `npc`, `zone` — zone kinds: `safe`, `pvp`, `checkpoint` (T-1017), `stall` (T-1024), `camera` (T-1043), `capture` and `team_base` (T-1026)

A **capture** zone and a **team_base** zone (T-1026, ADR-007, ARCHITECTURE §6.19) belong to a guild war's map (`instance: war`) and are refused on any other
(`map.rule_invalid`). A capture point is **held** by the team with more living fighters standing on its cells (equal numbers hold nothing) and gives its holder the
war's `capture_score_per_second` every second; the points are numbered from 1 in the grid file's order, which is the client bundle's. A team base carries `team`
(1 or 2): where that team's fighters arrive and respawn; the field is required on a team base and refused on any other kind (`grid.zone_invalid`), left out of the
grid file when null, and in the client bundle (a zone's `team`). Each has a walkable cell. A war's map has exactly one base for each team and at least one capture
point. The `pvp` kind stays reserved and unread: players fight players by a map's `hostility`, not by a zone.

A **camera** zone (T-1043, ARCHITECTURE §7.2 "Camera zones") is where the client's camera stands farther away: a boss room. It carries `camera_distance_scale`, what
the client multiplies its camera distance by while the player's own character stands on one of the zone's cells: 1 (the usual distance) to 2.5. Only the distance
changes, never the pitch (ADR-001). Display only: the server does nothing with it, and it is in the client bundle (a zone's `camera`). The scale is required on a
camera zone and refused on any other kind; a camera zone is at most `aoi.view_radius` x `aoi.bucket_size` + 1 cells wide and deep (13: the server always sends 12
cells around a player, so the whole zone is sent to whoever stands in it); two camera zones of a map never overlap. Each of these is `grid.zone_invalid`. In the grid
file the scale is left out when null.

A **stall** zone (T-1024, ARCHITECTURE §6.18) is where players may open a vending stall: one stall on a cell, so the zone's walkable cells are how many stalls a
map holds. It lies wholly inside one `safe` zone of its map (a stall cannot be attacked) and has a walkable cell; a zone that does not is `grid.zone_invalid`.
It carries no other field.

A **checkpoint** zone (T-1017, ARCHITECTURE §6.4.1) carries `dialogue_id` (a `dialogue.*`) and `npc_id` (an `npc.*` placed on the same map): the dialogue opens, held
with the nearest NPC of that id on the map, for a living player who **walks into** the zone (a step from outside it to inside: once per entry, never again while
standing or walking inside; arriving by a warp or a teleport is not walking in). It opens nothing for a player who is in a dialogue, holds a service, is walking to an
NPC to talk or has the autopilot on, and nothing while no NPC of that id stands on the map. Nobody is stopped: it ends like any dialogue, but lasts while the player is
in the zone or within `dialogue.talk_range` of the NPC. It is not a talk: no `NpcTalked`, so no quest counts it. Both ids are required on a checkpoint and refused on
any other kind (`grid.zone_invalid`); in the grid file each is left out when null.

## Safe zone monster rules
`MapDef.safe_zone_monsters` (T-1017, ARCHITECTURE §6.7): `ignore` (the default: a monster in a `safe` zone just stands there), `slay` (it dies at once, credited to no
one: an `EntityDied` without a killer, no `MonsterKilled`, so no EXP, no drops and no quest credit; a monster summoned by a player is never slain; announced by
`MonsterSlain`). With `slay` the map needs a safe zone and no spawn area may overlap one (`map.rule_invalid`). `MapDef.safe_zone_guard_npc_id` (optional, an `npc.*`
placed on the map, only with `slay`) names who is shown dealing with it: observers get one `hit` from the nearest NPC of that id for the HP the monster had. Looks
only: the rule works with or without it.

## Map instance modes
`MapDef.instance` (T-1020, ARCHITECTURE §5.3.1): `shared` (the default: one instance of the map for the whole world), `party` (a **private map**: one instance per party,
made when the party's first member walks in through a warp, and one alone for a player in no party). A private map has, with their defaults: `max_players` (5: the
most characters one instance holds and the largest party that may enter; 1 to 50), `lifetime_seconds` (1800, from the instance's making; 60 or more),
`empty_grace_seconds` (120: how long it waits with nobody inside), `cleared_grace_seconds` (60: how long a cleared instance stays open), `clear_monster_ids` (the
completion rule: the map's monsters whose deaths, each at least once, clear the instance; empty: never cleared), `lockout` (below), `exit` (`map_id`, `x`, `y`: a
walkable cell of a shared map, required: where a closing instance puts its players and where a character inside is saved) and needs a `respawn` cell (a player who
dies inside comes back there, whatever its save point). It places no NPC. Every one of these on a `shared` map, a number out of range, an exit that is not on a shared
map, or a listed monster the map does not place is `map.rule_invalid`; an unknown term is `vocab.unknown`. None of it is in the client bundle.
`duo` (T-1021, ARCHITECTURE §5.3.2): a private map of a **duo bond**: one instance per bond, entered only by two characters bonded to each other who both play now,
whatever party they are in; `max_players` must be 2. Everything else is as for `party`. Its clear is the two's duo check-in (`DuoCheckedIn`) and counts for a
`clear_dungeon` objective only when the objective names the map.
A private map may also have `clear_reward` (T-1021: `currency`, 1 or more: paid to each player inside when the instance is cleared, raised by the `currency`
bonuses that hold for that player then; needs `clear_monster_ids`) and, with `party` only, `queue` (the dungeon queue: `composition`, a list of `role` (a "Queue
slot roles" term, none twice) and `count` (1 or more), adding up to no more than `max_players`; `min_level` (1) and `max_level` (0: none), base levels).
`war` (T-1026, ADR-007, ARCHITECTURE §6.19): a private map of a **guild war's match**: one instance per pair of guilds, entered only by a fighter the war service
gave a place (`war_join`), at its team's base; a warp by anybody else is refused (`no_match`). It needs `hostility: teams`, one `team_base` zone for each team and
a `capture` zone, and has no `clear_monster_ids`, `clear_reward` or `queue`. The match's end, not a clear, starts its `cleared_grace_seconds` (`InstanceCompleted`).

## Map hostility
`MapDef.hostility` (T-1026, ADR-007): `none` (the default: players never fight players), `teams` (players of different **teams** are enemies; players of one
team are allies as everywhere). A team is a number on the entity (1 or 2; 0: none), given by what runs on the map (a guild war). Only on a private map, which then
has no `safe` and no `stall` zone (`map.rule_invalid`). On such a map damage between players is multiplied by `war.pvp_damage_percent` (`balance.yaml` `war`: 1 to
100; a hit that dealt damage deals at least 1) and a death costs no EXP. **Side**: what every friendly / hostile question compares: 0 for the monsters' side, and
for the players' side 1 plus the team, so players without a team are one side and two teams are two.

## Map channels
`MapDef.channels` (T-1025, ARCHITECTURE §5.3.3), only on a map with `instance: shared`: the map runs as several full copies of itself, its **channels**.
`players` (1 to 1000: how many characters a channel holds before arrivals go to another, and the most a switch may find there) and `max` (2 to 20: the most
channels open at once). Without the block (the default) the whole world shares the map's one instance. A block on a `party` or `duo` map, or a number out of
range, is `map.rule_invalid`. The times are `balance.yaml` `channels`: `switch_cooldown_seconds` (30; 0 to 86400), `empty_close_seconds` (300; 1 to 86400),
`remember_seconds` (1800; 0 to 86400; 0: a login never goes back to its channel). None of it is in the client bundle: the server tells a player the channels of
the map it stands on in `channels`.

## Channel reasons
Why a channel intent was refused (T-1025); in `ChannelRefused` and on the wire as `rejected` with `intent` `channel_switch` or `channel_list`; nothing changed.
The gate first: `rate_limited`. Then the tick: `not_channeled` (the map the character stands on has no channels; the only reason a `channel_list` is refused
on the tick). A switch, the player's own state in this order: `dead`, `in_combat` (dealt or took damage within `regen.out_of_combat_delay_ms`), `trading` (a
trade is open; an ask that has not been answered is none), `stall_open` (the character's vending stall is open: a stall belongs to its channel), `on_cooldown`
(within `channels.switch_cooldown_seconds` of its last switch); then the channel's, decided under the world's lock in the same tick: `unknown_channel` (no open
channel has that number), `same_channel`, `channel_full` (it holds `players` characters, counting those on their way in). A refused switch on a channeled map
is followed by a `channels` message.

## War phases
Where a war stands (T-1026, ARCHITECTURE §6.19): the `phase` of a war in `war`. `idle` (nothing is on: the war begins the next time its schedule becomes
active), `signup` (guild leaders may sign their guild up, for the war's `signup_seconds`), `match` (the guilds are paired and their matches run, for
`match_seconds` at most), `over` (every match has ended; the war is idle again once its schedule is no longer active).

## War outcomes
How a match ended for one team (T-1026): `win` (the team reached `score_to_win` first, or had the higher score when the time was over), `loss`, `tie` (equal
scores). In `war_result`; the winner as a team number (0: a tie) is in `WarMatchEnded`.

## War reward states
What a fighter's reward was (T-1026): the `reward` of `war_result`. `full` (what the content says for the outcome), `reduced` (cut: a side had fewer than
`min_fighters` fighters inside and `low_turnout_reward_percent` is above 0, or the two guilds had met that game day and `war.rematch_reward_percent` is above 0),
`withheld` (the same at 0 percent: nothing), `bag_full` (the bag could not take the items: the currency alone was paid).

## War reasons
Why a war intent was refused (T-1026); the `reason` of `war_refused`, with the `intent`; nothing changed. Any intent: `rate_limited` (per account).
`war_signup` and `war_withdraw`, in this order: `unknown_war`, `no_guild`, `not_leader` (only the guild's leader, rank 0), `not_open` (the sign-up is not
open), then `already_signed_up` or `not_signed_up`. `war_join`, in this order: `unknown_war`, `no_guild`, `not_running` (no match of the war runs), `no_match`
(the guild has none: it did not sign up, or it was the odd one out), `match_over`, `already_inside` (the character has a place in a match), `team_full` (the
team has `team_size` places taken: first come, first in); then, on the tick of the instance the character stands on, with the place given back: `dead`,
`in_combat`, `stall_open` (its vending stall is open), `risk_on` (a risk mode is on, or its pouch holds something: a death inside would lose it),
`in_instance` (it stands in a private instance), `unavailable` (the world could not take it in: no instance free, or it was between maps too long).
`war_leave`: `not_inside`.

## War notices
What a `war_notice` says (T-1026): `signup_open`, `signed_up` and `withdrawn` (to every member of the guild who plays), `paired` (the guild's match begins;
`name` is the other guild), `bye` (the guild was the odd one out: no match, and nothing was taken), `entering` (the character is being sent in), `left` (it
left by its own choice), `removed` (it was taken out: it is no longer in the guild), `ended` (the guild's match ended).

## War terms
(T-1026, ADR-007, ARCHITECTURE §6.19.) **War**: a `war.*` definition: a schedule, a map, a team size, a sign-up, a match, a score, rewards. **Match**: two
guilds of one war in one private instance of the war's map; its number is unique for the run of the server. **Team**: 1 (the guild of the pair that signed up
first) or 2; a number, never content. **Place**: a member's right to stand in its guild's match, given by `war_join` while the team has fewer than `team_size`
and given back when the character leaves the instance. **Turnout**: how many different fighters of a team have stood inside. **Rematch**: a match between two
guilds that had met already that game day; made only when no other pairing is left. **Capture point**, **team base**: "Map object types". **Respawn
protection**: the war's `protection_status_id`, held for `respawn_protection_seconds` on a fighter that arrived or respawned at its base. **Development
guilds**: guilds given to a development server without a database for one run (`--war-dev-guilds "Guild=Name,Name;Guild=Name"`, a guild's first name leads
it), so a war can be played with development logins; refused outside development and beside a database.

## Channel terms
(T-1025, ARCHITECTURE §5.3.3.) **Channel**: one of several full instances of a shared map, numbered from 1; its own monsters, NPCs, guards, live events, ground
items, stalls and map chat. **Channel 1**: the channel that always exists (the map's instance as the world made it). **Extra channel**: any other; opened by an
arrival that finds every channel full, closed when nobody has been inside for `channels.empty_close_seconds`. **Arrival rule**: where a character that enters a
channeled map goes: the channel of its party's leader or its duo partner while that has room, else the channel it last stood on, else the fullest with room,
else a new one, else the least full. **Soft cap**: `players` is passed only when `max` channels are open and all are full; nobody is refused entry to a hub.
**Switch**: a player's own move to another channel of the map it stands on, to the same cell.

## Job roles
`JobDef.role` (T-1021): what a job does in a group, and the role its characters fill in the dungeon queue. `tank` (stands in front and takes the hits), `healer`
(keeps the group alive), `damage` (the default: brings the enemy down), `support` (strengthens the group or weakens the enemy). An unknown term is
`vocab.unknown`. Server-only: not in the client bundle (the server tells a player its own role in `queue`).

## Queue slot roles
The `role` of a line of `MapDef.queue.composition` (T-1021): a "Job roles" term (`tank`, `healer`, `damage`, `support`: a slot only a job of that role
fills), or `any` (a slot a job of any role fills). A character takes a slot of its own role while one is free, else an `any` slot.

## Queue states
The `state` of a `queue` message (T-1021): `idle` (not queued), `queued` (waiting for a group), `matched` (a group was found; every member is asked to confirm).

## Queue reasons
The `reason` of a `queue_refused`, and the `closed` of a dungeon in a `queue` message (T-1021): `already_queued`, `not_queued`, `not_leader` (a party is queued and
taken out by its leader), `member_away` (a member of the party does not play now), `no_dungeon` (a map asked for has no queue), `level` (a base level outside the
dungeon's range), `locked_out` (cleared since the last daily reset), `in_instance` (inside a private instance), `party_too_large` (the party does not fit the
composition: too many members, or too many of a role), `no_match` (no group to confirm), `rate_limited` (`retry_after` seconds), `unavailable` (the world could not
say in time who the character is; try again). For a party, `name` says which member a `level`, `locked_out` or `in_instance` is about.

## Queue notices
The `notice` of a `queue_notice` (T-1021): `queued`, `left`, `requeued` (the group it was asked to confirm fell through; it keeps its place), `dropped` (it declined
or did not answer in time, and is out of the queue), `job_changed` (it or a member changed job: out of the queue), `party_changed` (its party changed while queued:
out of the queue), `in_instance` (it walked into a private instance: out of the queue), `entering` (everyone confirmed; `name`: the dungeon), `bonus_on` (it carries
the short-role bonus on this run; `name`: the bonus), `bonus_off` (it left the instance: the bonus is over), `bonus_lost` (it did not enter in time, or changed job
after the match), `not_entered` (it was dead or in combat until the time to enter ran out; it may walk in).

## Risk reasons
Why a risk mode toggle was refused (T-1023, ARCHITECTURE §6.17); in `RiskModeRefused` and on the wire as `rejected` with `intent` `risk_toggle` (the mode id in
`item`); nothing changed. Switching on, checked in this order: `unknown_mode` (no `risk_mode.*` with this id), `already_on` (one mode at a time), `safe_zone`
(a mode is not switched on inside a safe zone), `on_cooldown` (within the mode's `toggle_cooldown_seconds` of the last switch or of the death that ended it).
Switching off: `not_on` (that mode is not on), `in_combat` (the character dealt or took damage within `regen.out_of_combat_delay_ms`), `on_cooldown`.
`not_here` (T-1026): switching on while the character has a team (inside a guild war's match): a death there costs nothing, so nothing is put at risk either;
checked after `safe_zone`.

## Risk notices
The `notice` of a `risk` message (T-1023); none for the plain state sent with a fresh view: `on`, `off` (the pouch stays at risk until banked), `ended` (the
content no longer has the mode: it went off), `pouched` (a pick-up went to the pouch), `banked` (the whole pouch moved to the bag in a safe zone), `bank_refused`
(some of it did not fit and stays; `reason` is the "Item reasons" term `inventory_full` or `too_heavy`), `lost` (the character died: the pouch was destroyed and
the mode went off).

## Risk terms
(T-1023, ARCHITECTURE §6.17.) **Risk mode**: a `risk_mode.*` definition (`content/risk_modes/`): `name`, `description`, `risk_text` (what the player confirms
before switching on), `pouch_name`, `bonuses` (each a "Bonus kinds" `kind` of `exp`, `job_exp` or `drop_rate` and a `percent`), `status_id` with
`status_interval_seconds` (optional: the status that grows a stack per interval while the mode is on, up to its own `max_stacks`), `pouch_slots` (1 to 100) and
`toggle_cooldown_seconds` (0 to 3600). Server only: a client is sent the names and texts, never a number. **Pouch**: what a character picked up at risk and has
not banked: item ids with quantities, each id once, at most `pouch_slots` different items; not part of the bag (no entry id, no weight). **Pouch loot**: a
ground item of the extra roll a mode's `drop_rate` gave: its owner's alone for its whole lifetime, and pouched whatever the owner's mode is by then.
**Banking**: the pouch moving to the bag while its owner stands alive in a `safe` zone. **Held at a count**: a status the server holds without a timer at a
number of stacks (`StatusHoldRequested`), as an aura's status is held.

## Stall reasons
Why a vending stall intent was refused (T-1024, ARCHITECTURE §6.18); in `StallRefused` and on the wire as `rejected` with `intent` `stall_open`, `stall_close`,
`stall_view` or `stall_buy` (the `target` and the `entry` it was about); nothing changed. Opening, checked in this order: `dead`, `already_open`,
`service_required` (the `vending` service is not open: the skill opens it), `level_too_low` (below `vending.min_base_level`), `in_combat` (dealt or took damage
within `regen.out_of_combat_delay_ms`), `risk_on` (a risk mode is on), `invalid_sign` (not a "Stall signs" term), `not_in_stall_zone`, `cell_taken` (another stall
stands on the cell), then the list: `no_listings`, `too_many_listings` (above `vending.max_listings`), `duplicate_item` (an entry twice), `item_gone` (not
carried), `item_equipped`, `not_tradeable` (`tradeable: false`, or a quest item), `invalid_quantity`, `invalid_price` (below 1 or above
`vending.max_unit_price`), `stall_value_limit` (the listings together above `vending.max_stall_value`), and last `cannot_afford` (the fee). Closing: `not_open`.
Looking and buying, the gate first: `rate_limited`, `own_stall`, `blocked` (the seller's account blocks the buyer's character or the buyer's the seller's); then the
tick: `dead`, `already_open` (a character whose own stall is open buys nothing), `stall_closed` (the target has no open stall here), `too_far` (beyond
`vending.range`), `stale` (the stall was opened again since the buyer saw it: answered with the stall as it is, nothing bought), `cannot_trade` (a saved character
and a development login), `item_gone` (no such listing, the bag no longer backs it, or fewer units than asked), `invalid_quantity`, `cannot_afford`,
`currency_full` (the seller's held proceeds could not take the payment), `inventory_full`, `too_heavy`.

## Stall ends
Why a vending stall closed (T-1024): in `StallClosed`, and the `reason` of a `stall` message whose notice is `closed`: `closed` (its owner closed it), `sold_out`
(its last listing was sold, or the bag backs none of its listings any more), `expired` (its owner was away for `vending.offline_limit_seconds`), `left` (its owner
left the map or the world: what the instance says when the character is gone from it), `dead` (its owner died), `zone` (its owner no longer stands on the stall's
cell in a stall zone), `restart` (what the owner is told at its next login when its character left the world with the stall open: the server stopped or crashed,
staff ended its game, another character of the account plays, the account's sessions ended).

## Stall notices
The `notice` of a `stall` message (T-1024); none for the plain state sent with a fresh view: `opened` (`amount`: the fee paid), `sold` (`amount`: what the held
proceeds grew by, the price less the tax), `closed` (`reason`: a "Stall ends" term; `amount`: what went to the bag), `collected` (`amount`: held proceeds that
went to the bag when the owner came back).

## Stall signs
What a vending stall's sign says (T-1024): `general`, `gear`, `supplies`, `materials`, `cards`. A closed list the seller picks from; the client draws its words.
There is no free text on a stall.

## Stall terms
(T-1024, ARCHITECTURE §6.18.) **Stall**: a player's list of bag entries for sale, each with a quantity and a unit price, standing on one cell of a `stall` zone.
**Listing**: one line of it. A listed item stays in its seller's bag until it is sold; the stall says only what of the bag is for sale. **Held bag**: while a
stall is open nothing of its owner's bag can be used, moved or lost but through a sale. **Proceeds**: what a stall's sales brought, less the tax, held for its
owner outside the bag until collected (when the owner is at its stall and it closes, or when it comes back); saved with the character. **Fee**:
`vending.open_fee`, taken when a stall opens. **Tax**: `vending.tax_percent` of every sale, rounded down, destroyed. **Stall without its owner**: a stall whose
owner's session ended: the character stays in the world as its stall, holds no player slot and counts as online for nothing, for at most
`vending.offline_limit_seconds`.

## Queue terms
(T-1021, ARCHITECTURE §5.3.2.) **Dungeon queue**: the list of characters waiting to be grouped for a private map with a `queue`; in one server process's memory,
never stored. **Unit**: a character alone, or a party queued by its leader: taken whole or not at all. **Composition**: the slots of a full group. **Short role**: a
role the composition names whose share of the characters queued for that dungeon is below its share of the composition's slots, or of which none is queued.
**Short-role bonus** (`balance.yaml` `queue.short_role_bonus`: `name`, `description`, `bonuses` of kind `currency` and `drop_rate` only; the sample's "Hazard Pay"):
what a character that was a short role when it joined carries on the run it is matched into. **Run bonus**: a bonus one character carries inside one private
instance (`Entity.RunBonus`). **Confirm**: every member of a found group answers within `queue.confirm_timeout_ms`. **Way in**: a confirmed member is warped to the
dungeon's `respawn` cell once it is alive and out of combat, within `queue.enter_timeout_ms`.

## Instance lockouts
`MapDef.lockout` (T-1020): `none` (a cleared map is started again at once), `daily` (the default: a character that was inside a private map's instance when it
was cleared enters no instance of that map it is not already part of until the calendar's next game day; the day is kept per character and map, saved in the
`quests` document's `dungeons` key). Without a known calendar nobody is locked out.

## Instance reasons
The `Reason` of a `WarpRejected` when a warp into a private map is refused (T-1020), sent to the owner as `rejected` with `intent` `move` and the warp's target cell.
`party_too_large` (the party has more members than `max_players`), `instance_full` (the party's instance holds `max_players` characters, counting those let in
and still on their way), `locked_out` (the lockout, for a character that is not part of the instance it would enter), `in_combat` (within
`regen.out_of_combat_delay_ms` of dealing or taking damage), `instances_busy` (the world runs as many private instances as it may, 64 unless the server is built
otherwise; only a new instance is refused), `no_bond` (T-1021: the map is a duo's and the character has no duo bond), `partner_away` (T-1021: the map is a duo's
and the character's partner does not play now; both are checked after `in_combat`), `no_match` (T-1026: the map is a guild war's and the character has no place in a
running match on it; checked where `no_bond` is). Checked in this order: `in_combat`, `party_too_large`, `locked_out`, `instance_full`, `instances_busy`. A warp to an unknown map or an unwalkable cell keeps its older plain-text reason and is not sent.

## Instance close reasons
The `Reason` of an `InstanceClosing` (T-1020): `expired` (the lifetime is over), `empty` (nobody inside or on the way in for the empty grace), `cleared` (cleared, and
the cleared grace is over).

## Map authoring metadata
Names on nodes of a map's authoring scene (ARCHITECTURE §5.3, `MapMeta`).
Root: `map_id`, `map_width`, `map_height`, `map_slope_limit_degrees`, `map_overrides`.
Collision bodies: `map_walkable`, `map_blocks_los`.
Markers: `map_marker` (a map object type); spawn `map_monster_id`, `map_w`, `map_h`, `map_count`, `map_respawn_seconds`; warp `map_target_map_id`, `map_target_x`, `map_target_y`; NPC `map_npc_id`, `map_facing`; zone `map_zone_kind`, `map_w`, `map_h`, for a `team_base` zone `map_team` (T-1026: 1 or 2), for a `checkpoint` zone `map_dialogue_id` and `map_npc_id` (T-1017), and for a `camera` zone `map_camera_distance_scale` (T-1043).
Paint terms in `map_overrides`: `walk`, `block`, `los`, `open`.

## Attach points
`head`, `face`, `mouth`, `back`, `hand_r`, `hand_l`

## Animation ids
`idle`, `walk`, `attack`, `cast`, `hit`, `die`, `sit`, `pick_up`

## Primary stats
| Id    | Name      | Primary influence                      |
|-------|-----------|----------------------------------------|
| `str` | Strength  | Melee ATK, carry weight                |
| `agi` | Agility   | ASPD, FLEE                             |
| `vit` | Vitality  | MaxHP, DEF, HP regen, status resist    |
| `int` | Intellect | MATK, MaxSP, SP regen, MDEF            |
| `dex` | Dexterity | HIT, ranged ATK, cast time             |
| `luk` | Luck      | CRIT, perfect dodge, status chance     |

## Derived stats
`max_hp`, `max_sp`, `atk`, `matk`, `def`, `mdef`, `hit`, `flee`, `crit`,
`aspd`, `move_speed`, `cast_time_mod`, `hp_regen`, `sp_regen`, `weight_limit`,
`crit_damage`, `damage_dealt`, `damage_taken`, `heal_power`, `heal_taken`, `skill_range`, `threat`, `cooldown_mod`, `sp_cost_mod`,
`shop_buy_mod`, `shop_sell_mod`, `item_power`, `item_cooldown_mod`, `exp_gain`, `refine_bonus`

**Bonus stats** (T-1001; `threat` T-1004; `cooldown_mod` and `sp_cost_mod` T-1006; `shop_buy_mod`, `shop_sell_mod`, `item_power` and `item_cooldown_mod` T-1009; `exp_gain` T-1019; `refine_bonus` T-1022): the last fifteen. They need no formula in `formulas.yaml`: without one their base is 0, which means "no bonus", so only modifiers
move them (a job's `stat_bonuses`, equipment, cards, passives, a status's `modify_stat`, a monster's `stats`). Use `flat` modifiers: a `percent` of 0 is 0.
A fork that wants a base gives the stat a formula under `derived` like any other derived stat.

| Id | Unit | Meaning |
|----|------|---------|
| `crit_damage` | percent points | Added to the critical multiplier (`balance.yaml` `combat.crit_multiplier`): 25 turns 1.5 into 1.75. The result is never below 0. Auto-attacks and skills |
| `damage_dealt` | percent | Damage its bearer deals is multiplied by (100 + value) / 100, never below 0. Auto-attacks, `damage` effects and status ticks (the applier's) |
| `damage_taken` | percent | Damage its bearer takes is multiplied by (100 + value) / 100, never below 0, whoever deals it. 12 on a debuffed enemy is "+12% from the whole party" |
| `heal_power` | percent | HP its bearer's `heal` effects restore is multiplied by (100 + value) / 100, never below 0, before flooring. Consumables it uses too; not regeneration, not `restore_sp` |
| `heal_taken` | percent | HP a `heal` effect restores on its bearer is multiplied by (100 + value) / 100, never below 0, before flooring |
| `skill_range` | cells | Added (floored) to `target.range` of its bearer's skills that have a range (above 0, ground skills included); the result is never below 1. A skill on the caster itself (range 0) is unchanged. Not the auto-attack range |
| `threat` | percent | T-1004. How much of its bearer's damage a monster counts as **threat** when it chooses between its attackers: each hit adds damage × value / 100 to the bearer's entry in that monster's threat table. 0 adds nothing (the monster keeps the target it has, as it always did); 50 on a tank pulls a monster off anyone without threat; a negative value hands the monster to any other attacker. See "Threat and taunt" |
| `cooldown_mod` | percent | T-1006. The cooldown of its bearer's skills is multiplied by (100 + value) / 100 when a cast starts it, floored. The value counts only within `balance.yaml` `skills.cooldown_mod_min` .. `skills.cooldown_mod_max`, so a cooldown is never negative: -25 on a party buff is "cooldowns 25% shorter". Players' casts only (a monster's skill timers are the monster AI's). A cooldown already running is not changed (that is the effect `reduce_cooldown`) |
| `sp_cost_mod` | percent | T-1006. The SP cost of its bearer's skills is multiplied by (100 + value) / 100, floored, wherever the cost is read (the check when the skill is ordered, the payment when the cast ends, the autopilot's look ahead). The value counts only within `skills.sp_cost_mod_min` .. `skills.sp_cost_mod_max`, so a cost is never negative |
| `shop_buy_mod` | percent | T-1009. What its bearer pays an NPC shop per unit is the stock row's price × (100 + value) / 100, **rounded up**, never below 1: -25 is a 25% discount. The value counts only within `balance.yaml` `shop.buy_mod_min` .. `shop.buy_mod_max`. Read by the server when the purchase is priced and when the `shop` answer is built, so the client is shown the price it is charged; players only |
| `shop_sell_mod` | percent | T-1009. What an NPC shop pays its bearer per unit is the item's `sell_price` × (100 + value) / 100, **rounded down**, never below 1 for an item a shop takes: 25 is "sells for a quarter more". The value counts only within `shop.sell_mod_min` .. `shop.sell_mod_max`. Content is refused at load when, at `buy_mod_min` and `sell_mod_max`, any shop would sell an item for less than shops pay for it (the arbitrage guard, ARCHITECTURE §6.8) |
| `item_power` | percent | T-1009. The amount of the `heal` and `restore_sp` effects of a **consumable its bearer uses** is multiplied by (100 + value) / 100, never below 0: first, before `heal_power` and `heal_taken`, with one flooring at the end. Only the item's own effect list (the children of its `area`, `chain` and `random` included): not a skill's heal, not regeneration, and not what a status the item applies does (`on_apply`, `on_tick`). No bounds |
| `item_cooldown_mod` | percent | T-1009. The cooldown of a consumable its bearer uses (`cooldown_ms`, per item id) is multiplied by (100 + value) / 100 when the use starts it, floored. The value counts only within `balance.yaml` `inventory.item_cooldown_mod_min` .. `inventory.item_cooldown_mod_max`, so a cooldown is never negative. A cooldown already running is not changed |
| `exp_gain` | percent | T-1019. The base and job EXP its bearer gets from a **kill** (its share, after the damage and party split and the live events' `exp` / `job_exp` bonuses) is multiplied by (100 + value) / 100, floored, never below 0. Not a quest's EXP reward, not a track's. No bounds. The duo bond's shared-EXP status is `modify_stat { stat: exp_gain, op: flat, value: "5" }` |
| `refine_bonus` | percentage points | T-1022. Added to a refine step's `success_percent` when its bearer refines through a service **its own skill opened** (the `open_service` effect), counted only within 0 .. `refine.yaml` `skill_bonus_cap`; the chance never passes 100, and a failure does what the step says. An NPC's refine never counts it. Granted by a skill's `passive_modifiers` (which an active skill may have too: they are on the sheet while the skill is learned). Content that grants more than the cap is a load error (`refine.range`). ARCHITECTURE §6.8 |

## Modifier ops
`flat`, `percent`, `override`

A stat's value is (base + Σ`flat`) × (100 + Σ`percent`) / 100; an `override` replaces that final value, flat and percent included (the latest one added wins).

**Listed stat** (T-1030): a derived stat whose base is given outright in place of its formula. A monster's `stats` lists them (`max_hp`, `atk`, `def`, `mdef`,
`move_speed` in the sample content; any derived stat may be). A listed value is a **base**, not an `override`: the stat's formula is skipped, and `flat` and
`percent` modifiers (a status's DEF shred, a slow, an attack cut) count on top of it; with none, the stat is the listed number exactly. Not a modifier op and not a
content field of its own: content cannot list a stat from a status or an item (`StatBlock.SetListed`, ARCHITECTURE §6.1).

## Elements
`neutral`, `fire`, `water`, `earth`, `wind`, `holy`, `shadow`, `poison`, `ghost`, `undead`
(multipliers in `content/elements.yaml`)

## Monster races / sizes
Races: `formless`, `beast`, `plant`, `insect`, `fish`, `demon`, `undead`, `humanoid`, `dragon`, `angel`
Sizes: `small`, `medium`, `large`

## Hit radius (T-1043)
`MonsterDef.hit_radius`: the radius of a monster's **body** in cells, 0 to 4, default 0, server only (never in the client bundle). The body is the square of cells
within that many of the monster's own cell: 0 is its one cell, 1 is 3 x 3, 2 is 5 x 5. It is not the monster's `size` (a term of the damage modifiers) and not its
model's size (the theme's). **Reach**: the distance between two bodies, edge to edge: the Chebyshev distance of their cells less both radii, never below 0
(`GridDistance.Reach`); a player's radius is 0. Every range between a monster and something else is compared with the reach (ARCHITECTURE §4 "Hit radius" has the
whole list and what stays cell to cell). Outside 0 to 4: `monster.hit_radius_invalid`.

## Effect types (v1)
| Type             | Purpose                                    |
|------------------|--------------------------------------------|
| `damage`         | Physical/magic damage via formula + element; options `ignore_def`, `always_crit`, `true_damage`, `leech_hp`, `leech_sp`, `stacks_of`, `amount` (below) |
| `heal`           | Restore HP; option `stacks_of`              |
| `restore_sp`     | Restore SP; option `stacks_of`              |
| `apply_status`   | Apply a `status.*` with chance/duration     |
| `remove_status`  | Cleanse statuses by id or tag; options `debuff`, `max_count` (T-1003, below) |
| `modify_stat`    | Temporary stat modifier (used by statuses)  |
| `knockback`      | Push target N cells                         |
| `teleport`       | Move caster (random/save point/map); option `mode` for a blink relative to the target (T-1005, "Teleport modes") |
| `summon`         | Spawn a monster                             |
| `area`           | Wrap child effects over an AoE shape        |
| `reset_stats`    | Allocated stats back to the start value, points refunded (T-503) |
| `reset_skills`   | Learned skills back to 0, points refunded, passives off (T-503) |
| `interrupt`      | End the target's running cast (T-1003)      |
| `taunt`          | Make the target monster fight the caster for `duration_ms` (T-1004, "Threat and taunt") |
| `pull`           | Pull target up to N cells toward the caster (T-1005, "Forced movement") |
| `reduce_cooldown` | Shorten the target's running skill cooldowns: `skill_id` (one skill; absent: every skill), `percent`, `ms` (T-1006, "Triggers") |
| `zone`           | Leave a timed area on the ground that acts on who enters it, stands in it or is there when it ends (T-1008, "Ground zones, chains and random picks") |
| `chain`          | Run child effects on the target, then jump to the nearest entities not yet hit: `jumps`, `range`, `falloff` (T-1008) |
| `random`         | Run the child effects of one of its `choices`, picked by `weight` (T-1008) |
| `revive`         | Bring a dead player back to life where it lies: `hp_percent` (T-1019, below) |
| `open_service`   | Open a service for the caster with no NPC: `service` (T-1022, below; today only `refine`) |

All twenty-one run in the one effect runner (T-501, ARCHITECTURE §6.3). Where each may stand is checked at load (`EffectSupport`, validation code `effect.unsupported`):
`modify_stat` only directly in a status's `on_apply` (its modifier has the source `status:<id>` and lasts as long as the status); `teleport` and `summon` only
directly in a skill or a consumable; no `area` inside an `area`; a ground skill's own effects aim at a cell (`area`, `summon`, `teleport`); `knockback` never on
the caster itself, and neither is `pull`, `interrupt`, `taunt` or a `damage` with a leech (a consumable, a self skill or an `on_lethal` outside an `area` aims at its own caster); `taunt` never in a friendly skill or a friendly `area` (its targets are enemies), and its constant `duration_ms` is at least 1; `knockback` and `pull` move at least 1 cell; a `teleport` with a `mode` takes no destination, `behind_target` stands only in a skill aimed at an entity and takes no `cells`, `away` needs `cells` of at least 1, and `cells` without `mode: away` is refused; a `reduce_cooldown` takes something off (`ms` or `percent` above 0; a constant `ms` below 0 or `percent` outside 0 to 100 is refused); a `damage` with `amount` takes no option the amount switches off; in a trigger's effects (T-1006) no `teleport`, `summon`, `modify_stat` or reset, and with `target: self` or `party` nothing that must aim at somebody else; a status never applies itself; a `zone` only directly in a skill's `effects`, a `chain` never in an `area`, a `chain` or a ground skill's own list, a `random` never in a `random` (T-1008: the whole list under "Ground zones, chains and random picks"); `reset_stats` and `reset_skills` only directly in a consumable or a dialogue `run_effects` action (an NPC service, T-601), never in a skill, a status, an `area` or a `random`, and they act on the
user only; a `revive` only directly in a skill aimed at a friendly entity, with `hp_percent` from 1 to 100. **Save point**: until save points exist (T-601), a player's is the respawn point of the map it is on.

**`damage` options** (T-1001), all optional: `ignore_def` (an expression from 0 to 1, default `0`: the share of the target's `def` and `mdef` the damage
formula does not see; a constant outside 0 to 1 is a load error, a computed value is clamped), `always_crit` (bool: a hit that lands is critical, no crit roll
is drawn; magic and status damage too), `true_damage` (bool: the damage formula sees no `def` / `mdef` and the element table is skipped, so no weakness,
resistance or immunity; `damage_dealt` and `damage_taken` still apply). A physical hit still rolls to hit with any of them.
**`amount`** (T-1006), optional: an expression. The hit then deals **exactly that many HP** (floored, at most `combat.max_damage`; 0 or less is no hit at all) instead
of going through the damage formula: it always lands, never crits and draws no roll, and no defence, element table, `damage_dealt`, `damage_taken` or
`combat.min_damage` applies. The target's statuses still act on it (shields, immunity, redirect: the damage intake). The options that shape the formula's result
(`magic`, `multiplier`, `element`, `hits`, `ignore_def`, `always_crit`, `true_damage`) are a load error beside it; `leech_hp`, `leech_sp` and `stacks_of` are
allowed. A constant below 1 is a load error. This is how a fixed or an echoed amount is written: `{ type: damage, amount: "event_amount * 0.15" }`.

**`open_service`** (T-1022): `service`, a "Service ids" term that needs no NPC (`refine`; `shop` and `storage` are a load error, `effect.unsupported`, and a term that
does not exist is `vocab.unknown`). Only directly in a skill its caster uses on itself (`target.range` 0, not `ground`): not in an `area`, a `chain`, a `random`, a status, a trigger,
a consumable or a dialogue. It opens the service for the **caster only**, a living player, on the tick after the cast (`ServiceRequested` → `ServiceOpened` with no NPC; the
owner's `service_opened` with `npc` 0). The service's own rules stay on the server and are the NPC's. It has no range and stays open until the caster dies, leaves the map,
talks to an NPC, closes it or casts again; the autopilot never casts such a skill, and a simulated duel ignores it. What a `refine` opened this way adds: "Service ids".

**`revive`** (T-1019): `hp_percent` (1 to 100, default 100). The target, a **dead player** on the caster's map instance, lives again **on the cell it lies on** with
that share of its max HP (at least 1 HP); its SP is as it was, its statuses ended when it died, and no EXP comes back. It is announced as a respawn
(`PlayerRespawned`, the owner's `respawned`). A living target and a monster are left alone: it is not a heal. It is the one entity effect that needs a dead target, and
an ordinary cast cannot aim at the dead (`target_dead`), so it is reached only through a list that is run on a dead target on purpose: today the duo bond's revive
(`balance.yaml` `duo.revive.skill_id`, ARCHITECTURE §6.16). `stats --duel` ends at the first death and ignores it.

## Status rules (T-1003)
All data, all optional. With them a sleep, an interrupt, "strip 1 buff", a detonate and a drain tether are YAML.

| Term | Where | Meaning |
|------|-------|---------|
| `breaks_on_damage` | a status | bool: the status ends (`broken`, "Status end reasons") when its bearer **loses HP** to anything but this status's own effect lists (`on_apply`, `on_tick`, `on_lethal`, `on_struck`). Damage that takes no HP does not break it: a miss, a hit that `immune`, an `absorb` pool or a full `redirect` took whole. What gets past a shield does. All stacks end together. A bearer that dies of the hit loses it as `died`. In one effect list the order decides: a `damage` before the `apply_status` does not break the sleep it brings, one after it does. Not with `immune` (load error) |
| `interrupt` | an effect | Ends the target's **running cast**: one with a cast time that has started and not yet finished. The cast ends with the cast result `interrupted`; no SP is spent and no cooldown starts (a monster's skill cooldown does not start either, so add a silence, `prevents_skills`, to keep it from casting again). A target that is not casting, or is still walking into range, is not affected. `SkillInterrupted` names who interrupted whom. Player and monster casts alike. `stats --duel` does not model it |
| `debuff`, `max_count` | `remove_status` | `debuff`: `true` removes only debuffs, `false` only buffs (the status's `debuff`); absent: no filter. With `status_ids` or `tags` a status must be named by one of them **and** pass the filter; with neither list, `debuff` alone selects ("any buff"). `max_count` (at least 1): remove at most that many, **newest first**: the status that started last goes first (a new stack or a refresh does not make a status newer). Absent: every match, in application order, as before. "Strip 1 buff" is `{ type: remove_status, debuff: false, max_count: 1 }` |
| `stacks_of` | `damage`, `heal`, `restore_sp` | A status id (a missing one is a load error). The effect's formulas then see `t_stacks` (the target's stacks of it) and `stacks` (the caster's), 0 when absent ("Formula variables"). A detonate is a `damage` with `multiplier: 1 + t_stacks * 0.5` and `stacks_of`, followed by a `remove_status` of that status. Load errors: `stacks_of` on an effect no formula of which reads either variable, and either variable on an effect without `stacks_of` |
| `leech_hp`, `leech_sp` | `damage` | Expressions of 0 (default) or more: that share of the **HP the target lost** to this hit (after its `immune`, `redirect`, `absorb` and `on_lethal`, and never more than the HP it had) is restored to the caster as HP or SP, floored, never above its maximum; `HpRestored` / `SpRestored` with the caster as source and target. Not scaled by `heal_power` or `heal_taken`: it is a share of damage, not a `heal`. In a status's `on_tick` the caster is the status's **applier**, who gets it only while alive and on the same map instance (the tick itself still lands). A constant below 0 is a load error; a computed value below 0 counts as 0 |

A **drain tether** is a status whose `on_tick` is a `damage` with `leech_hp` / `leech_sp`; a **healing beam** is a status whose `on_tick` is a `heal` (it heals the
bearer, with the applier as source). Both last their duration: nothing here ends a status when its applier moves, walks out of range or is interrupted.

## Threat and taunt (T-1004)
All data. With them an aggro tank, a single-target taunt, an AoE taunt and a boss that cannot be taunted are YAML. Only monsters of the wild side have a
target to choose: nothing here acts on a player or on a player's summon (v1), and `stats --duel` (one player, one monster) does not model it.

| Term | Where | Meaning |
|------|-------|---------|
| `taunt` | an effect | `duration_ms` (an expression; floored; below 1 the taunt does nothing, a constant below 1 is a load error). The target, a living monster of the wild side, **fights the caster for that long** whatever its own rule or its threat table says (`AggroGained` `taunted`, on the monster's next tick), then goes back to its own rule. The caster must be on the players' side: a player, or a player's summon. Inside an `area` it is an AoE taunt. It deals no damage and adds no threat. A running cast of the monster is not dropped: it finishes on the entity it was started on |
| taunt: who wins | | **The latest taunt that lands replaces the one before it**, whoever cast it and however long the earlier one still had: a monster is held by one taunter at a time. A taunt the monster resisted, or one from beyond its leash, replaces nothing |
| taunt: how it ends | | When `duration_ms` is over, or early when the taunter **dies**, **leaves the map instance**, or **stands farther from the monster's home than its `ai.chase_range`** (a taunt cannot drag a monster past its leash; one cast from out there does nothing). Then the monster goes back to the target it had **before the first taunt** if that one is still alive on the instance (`AggroGained` `taunt_ended`); with nobody to go back to it keeps the taunter as an ordinary target (and gives up as for any target: `target_gone` if the taunter is dead or gone). After that its threat table decides again. The monster's own leash, an unreachable target and the walk home are unchanged and end the taunt; a monster walking home ignores taunts as it ignores hits |
| `ai.taunt_resist` | a monster | The chance, 0 to 1 (default 0), that a taunt does nothing to this monster; each taunt on each monster rolls on its own (no roll is drawn for 0 or 1). 1 is "cannot be taunted" (a boss). Outside 0 to 1 is a load error. Server only: `ai` never goes to the client bundle |
| `threat` | a stat | A bonus stat ("Derived stats"), percent, neutral at 0. A monster's own rule is unchanged: it takes the one who attacked it (the latest attacker of the tick it was provoked in) or the one it sighted, and **keeps that target**. Each monster also keeps a **threat table** of up to 8 attackers: every hit adds its damage (the `DamageDealt` amount, never below 0) × the attacker's `threat` / 100, read at the moment of the hit, to that attacker's entry. After a hit the monster turns to the living attacker whose entry is **strictly above its target's** (`AggroGained` `threat`; the highest wins, a tie goes to the one who attacked first; a target that never hit it counts as 0). An idle monster hit by several in one tick takes the one with the most threat instead of the latest. With every `threat` at 0 every entry is 0 and nothing ever changes. An entry is dropped when its attacker dies, and when it is found gone from the instance the next time the monster chooses; the whole table is cleared when the monster gives up (leash, unreachable, target gone) and it records nothing on the way home. In a full table a new attacker takes the place of the lowest entry (never the target's or the taunter's) |

A taunt in force beats the table: threat built up meanwhile counts when the taunt ends. A **tank stance** is a status with
`modify_stat { stat: threat, op: flat, value: ... }`; an **AoE taunt with a shield** is a self skill whose hostile `area` holds the `taunt`, cast
together with a skill or status that gives the caster an `absorb` status.

## Forced movement (T-1005)
All data. With them a hook that drags an enemy in, a vortex, a "teleport behind the target and strike" and a backward blink are YAML. A forced move is a
same-map warp (ARCHITECTURE §6.3 "Moves"): it happens at the end of the tick its skill resolved in, a walker's walk ends there (`warped`), observers see a
cell change, and `prevents_move` does not stop it. Other entities never block a cell.

| Term | Where | Meaning |
|------|-------|---------|
| `pull` | an effect | `cells` (at least 1, default 1): the target comes **toward the caster** (inside an `area`: toward the area's center, which is the ground cell, else the skill's target, else the caster), the inverse of `knockback`. One cell at a time along the nearest of the 8 directions from where it then stands to that cell, so a straight or diagonal line is followed and any other line bends onto one. The step rule is the knockback's: a step needs a walkable cell, and a diagonal step also both orthogonal neighbours (no corner cutting); the pull stops before the first step that fails. It **stops on a cell next to the caster** and never enters the caster's cell; a target already next to it does not move. Raises `Pulled`. Never on the caster itself (load error) |
| `mode` | `teleport` | A "Teleport modes" term: the teleport is a **blink of the caster on its own map**, relative to the skill's target. Absent: a teleport to the save point, a cell or a random cell, as before. With a mode, `to_save_point`, `map_id`, `x` and `y` are load errors. Raises `Teleported`, like every teleport. It is the caster's own move: nothing refuses it, and it may enter or leave a safe zone |
| `cells` | `teleport` | How far an `away` blink goes at most (at least 1). A load error without `mode: away` |
| `immovable` | a monster | bool, default false, server only (never in the client bundle): a `knockback` and a `pull` do nothing to it; the rest of the skill still runs. Its own moves (walking, its own `teleport`) are unaffected |
| safe zones | | A `knockback` or a `pull` never moves **a player who stands in a safe zone** when the mover is of the other side (or is gone). A hostile skill or area does not reach such a player in the first place; this also covers a status whose `on_tick` or `on_apply` moves its bearer after the bearer walked into the zone. A player's own side may move it there. A forced move may end inside a safe zone, and a cell with a warp on it is an ordinary cell for it (only walking onto a warp takes it) |

### Teleport modes
`behind_target`, `away`

- **`behind_target`**: the caster arrives on the walkable cell **directly behind the target**: the target's neighbour on its far side from the caster, along
  the nearest of the 8 directions from the caster to the target (if both stand on one cell: along the caster's facing). If that cell is not walkable, the
  target's other neighbours are tried **in this fixed order**, going round the target from there: 45 degrees clockwise, 45 counter-clockwise, 90 clockwise,
  90 counter-clockwise, 135 clockwise, 135 counter-clockwise, and last the cell in front of the target (clockwise is the order `n`, `ne`, `e`, `se`, `s`,
  `sw`, `w`, `nw`). The first walkable one wins. If none is walkable, or the one found is the cell the caster stands on, **the caster stays and the rest of
  the skill's effects still run**. It is a teleport: what lies between the two cells does not matter. Needs a living entity target other than the caster,
  so it stands only directly in a skill aimed at an entity (a load error in a self skill, a ground skill, a consumable, a service, a status or an `area`).
- **`away`**: the caster moves up to `cells` cells **straight away from the target**, along the nearest of the 8 directions from the target's cell to its
  own, by the knockback's step rule (it stops before a cell that is not walkable or a diagonal that would cut a corner). In a ground skill "the target" is
  the ground cell. With no target (a self skill, a consumable), or a target on the caster's own cell, it goes **opposite to the caster's facing**: a
  backward blink.

All moves of one tick are applied at its end, each from the cells of that moment: a skill that blinks and then hits resolves its hit from where the caster
stood, and when two forced moves reach one entity in the same tick the later one decides the cell. "Cold Call" (teleport behind the target, guaranteed
crit) is `[{ type: teleport, mode: behind_target }, { type: damage, always_crit: true }]`; a hook is `[{ type: pull, cells: 5 }, { type: apply_status, ... }]`.
`stats --duel` has no map: its one geometry is the gap between the two fighters (T-1083, BALANCING §17), which a player's `behind_target` closes to
melee; it ignores every other forced move.

## Monster phases (T-1018)
A **phase** is "when the monster's HP first falls to a share of its maximum, it does this, once". All data: an enrage clock, a shield at 70%, a call for help at
half HP and a skill that only comes out near the end are YAML. A monster may carry `phases`, a list from the highest threshold to the lowest:

| Term | Where | Meaning |
|------|-------|---------|
| `phases` | a monster | A list of phases, in the order they fire. Empty or absent: none. Server only: never in the client bundle. Any monster may have them; "boss" in the names below is by habit, `boss: true` is not asked for |
| `at_hp_percent` | a phase | A whole number from 1 to 99. The phase fires when the monster's HP is **at or below** that percentage of its max HP (HP x 100 <= percent x max HP, whole numbers) for the first time in the fight. Each must be below the one before it |
| `skills` | a phase | `{ skill_id, level }` entries (`level` default 1), used **on the monster itself, at once, in list order**: no cast time, no cooldown, no chance roll, and a status that prevents skills does not stop them (a phase is not a cast). Each must be an active skill on its caster (`target.range` 0, not a ground skill) at a level it has. What such a skill may hold is what any self skill may: a status on the monster, an `area` around it (damage, statuses, `pull`, `interrupt`), a `heal`, a `summon`, a `zone`, a backward `teleport`. May be empty: the phase then only raises its event and unlocks skills |
| `from_phase` | an `ai.skills` entry | A whole number from 0 (default: from the start) to the number of phases: the monster casts that skill only once that many of its phases have fired. `from_phase: 1` is "after the first phase" |
| `BossPhaseChanged` | an event | Raised once per phase that fires: the monster, its monster id, the phase's number (1 is the first) and its `at_hp_percent`. It feeds the trigger event `boss_phase` ("Trigger events") for everybody alive on the map instance, and the view field `phase` ("View fields", T-1046): the number only, to whoever sees the monster |

- **When.** The monster AI looks at every monster with a phase still to fire on each of its ticks, whether or not a player is near (a sleeping boss a damage-over-time
  status brings down still changes phase), except while it walks home. Combat runs the phase's skills on its next tick: a phase is felt **two ticks (0.2 s)** after
  the hit that crossed the threshold.
- **Several at once.** A hit that crosses several thresholds fires every one of them **in list order in the same tick**: each phase's `BossPhaseChanged`, then its
  skills, then the next phase's.
- **Once.** A phase that has fired stays fired while the fight lasts: healing above the threshold (its own `heal`, a helper's) and falling below it again fires
  nothing. A monster killed outright from above a threshold fires nothing: the dead do not act.
- **Starting over.** A monster that gives up (leash, unreachable, target gone), arrives on its home cell and is healed there (`ai.heal_on_return`, `balance.yaml`)
  **starts over**: the phases it fired are forgotten and will fire again, the cooldowns of its `ai.skills` are over, and **every status it has ends** (`removed`):
  what its phases gave it and what players put on it. Its summons stay until their time is up. With `heal_on_return: false` it keeps its HP, its phases and its
  statuses. A respawned monster is a new monster.
- **Order and chance.** No random number is drawn. Monsters are looked at in entity id order.
- `stats --duel` runs no phases: none fires there, and an `ai.skills` entry with a `from_phase` above 0 is never cast.

**Load errors** (`effect.unsupported` unless noted): an `at_hp_percent` outside 1 to 99, or not below the phase before it; a phase skill that is passive, aimed at
an entity or a ground skill; a `level` outside 1 to the skill's `max_level`; a skill that does not exist (`ref.missing`); a `from_phase` below 0 or above the
number of phases; a misspelt field (the loader's unknown key).

**A monster with a schedule** (T-1018): a monster whose definition has `schedule_id` (a `schedule.*`) is on its maps only while that schedule is active ("Schedule
terms"). A map's spawn entries of it are filled when the schedule starts (every slot that is due, at once), refilled as usual while it lasts, and **emptied when
it ends**: its living monsters are despawned, with no kill credit, EXP or drops. While the calendar is unknown it is not there. Out of season an entry draws no
random number, so the other monsters of the map spawn where they would without it. Server only; a schedule that does not exist is `ref.missing`.

**Examples** (each is a boss of the game's roster, ADR-005 "The boss roster"):
- *An enrage clock*: `phases` at 80, 60, 40 and 20, each using a self skill that applies one stack of a status with `modify_stat` on `aspd` and `atk`.
- *A shield at 70% and at 40%, a fury at 15%*: three phases; the first two use the monster's own shield skill (an `absorb` status), the last a buff for the rest of the fight.
- *Calls for help at half HP*: a phase whose skill is a `summon` with a `duration_ms`.
- *A skill that only comes out later*: an `ai.skills` entry with `from_phase: 1`.
- *A pack that is only there in December*: `schedule_id: schedule.december` on the monster, one spawn area with `count: 15`.

## Triggers (T-1006)
A **trigger** (a "proc") is "when X happens to its owner, run effects". All data: a passive that does something on a crit, a kill, a cast or a hit taken is YAML.
A passive skill and a status may carry `triggers`, a list of:

| Field | Meaning |
|-------|---------|
| `on` | A "Trigger events" term: what it listens to |
| `chance` | An expression, default `1`: the probability it fires when its event comes. A roll (the instance's random source) is drawn only when the value is strictly between 0 and 1, so 0 and 1 are exact conditions. It sees the owner as caster variables, the event's other party as `t_` variables, `level`, `hp_percent`, `t_hp_percent`, `event_amount`, `event_sp_cost` and, with `stacks_of`, `stacks` / `t_stacks` |
| `cooldown_ms` | Internal cooldown, default 0: after it fired, this trigger of this owner stays quiet that long (simulated time of the map instance). It starts over when the owner changes map and is not saved |
| `target` | A "Trigger targets" term, default `self`: whom the effects run on |
| `stacks_of` | A status id: `chance` then reads the owner's stacks of it as `stacks` and the other party's as `t_stacks`. There is no `if`: "at 4 stacks" is `clamp(stacks - 3, 0, 1)` |
| `effects` | An ordinary effect list. The **owner is the caster**, at the trigger's level. Not allowed: `teleport`, `summon`, `modify_stat`, `reset_stats`, `reset_skills` |

- **Who owns it, and at which level.** A **passive skill**'s triggers are active while a player has the skill learned, at its learned level (only a passive skill may
  have them; they come with learning and go with a skill reset). A **status**'s triggers are active while the status lasts, with its bearer as owner and the level the
  status was applied with; that is how a monster gets triggers, and how a party buff gives every member one.
- **When.** The trigger system hears the event at the end of the tick that raised it, decides on its next tick and combat runs the effects on the tick after: **two
  ticks (0.2 s) after the event**. `chance` and `stacks_of` are read at the decision, so triggers set off by events of one tick all see the state before any of them ran.
- **Their effects are status effects**: damage always lands, never crits (unless `always_crit`), has the result `status` and sets off no `on_struck`; the owner gets the
  kill credit and the EXP share.
- **Depth 1: effects run by a trigger never fire a trigger**, of anybody: the echo of a hit is not a hit, a kill by a trigger's damage is not a `kill`, and the HP it
  takes is not `damaged`. A status a trigger applied does fire `status_tick` when it later ticks; a trigger that would feed itself that way is a load error (below).
- **Order.** One tick's triggers fire by owner entity id, then a passive skill's before a status's, then by skill or status id, then by place in the `triggers` list, then
  in the order the events came. Rolls are drawn in that order.
- **Caps** (`balance.yaml` `triggers`): at most `max_per_owner_per_tick` per owner and `max_per_instance_per_tick` per map instance fire in one tick; what is over is
  dropped for that tick (never queued), without a roll and without starting its cooldown.
- **Not sent to a client**: triggers, chances and cooldowns are server only and are not in the client bundle; a client sees their outcome (a hit, a status, SP).
- `stats --duel` runs no triggers.

### Trigger events
`hit`, `crit`, `kill`, `skill_used`, `status_tick`, `damaged`, `interrupted_other`, `weakness_hit`, `boss_phase`

| `on` | Fires for | The other party | `event_amount` | `event_sp_cost` |
|------|-----------|-----------------|----------------|-----------------|
| `hit` | the owner's auto-attack or skill damage landed and took HP (result `hit` or `crit`) | the entity hit | the HP taken | 0 |
| `crit` | as `hit`, and it was critical | the entity hit | the HP taken | 0 |
| `weakness_hit` | as `hit`, and its element multiplier was above 1 | the entity hit | the HP taken | 0 |
| `kill` | the owner took an entity's last HP (ticks of its statuses count) | the dead entity | 0 | 0 |
| `skill_used` | an active skill of the owner resolved (its effects ran) | the skill's entity target, else the owner | 0 | the SP it paid (0 for a monster) |
| `status_tick` | status damage credited to the owner took HP: a tick of a status it applied, or an `on_struck` / `on_lethal` of its own | the entity damaged | the HP taken | 0 |
| `damaged` | the owner lost HP to anything (a hit, a tick, a redirected share) | whoever dealt it | the HP lost | 0 |
| `interrupted_other` | the owner's `interrupt` ended somebody's cast (`SkillInterrupted`) | the interrupted caster | 0 | 0 |
| `boss_phase` | a monster on the owner's map instance fired a phase (`BossPhaseChanged`, T-1018, "Monster phases"): once per phase, for every living entity of the instance that has such a trigger, wherever it stands (`target: party` then reaches the party near the owner) | the monster | 0 | 0 |

Damage an entity deals itself fires `damaged` only. A miss and a hit that took no HP (absorbed, immune) fire nothing. `boss_phase` was reserved by T-1006 and is raised since
T-1018: the trigger system subscribes the monster AI's `BossPhaseChanged` to `TriggerSystem.BossPhaseChanged`. There is no "wave cleared" event.

### Trigger targets
`self`, `other`, `party`

- **`self`**: the owner.
- **`other`**: the event's other party (table above), if it is still on the map instance. For `kill` it is dead, so only an `area` (around the place it died) can do
  anything there: any other effect is a load error. A player of the other side standing in a safe zone is not reached.
- **`party`**: the owner first, then the members of its party, in party order, who are alive, on the same map instance and within `triggers.party_range` cells
  (Chebyshev) of the owner. An owner in no party (a lone player, a monster) is its whole party. It is not an aura: it reaches whoever is in range when it fires.

**Load errors** (`effect.unsupported` unless noted): an unknown `on` or `target` (`vocab.unknown`); a constant `chance` outside 0 to 1, or 0; a negative
`cooldown_ms`; no effects; `stacks` / `t_stacks` in `chance` without `stacks_of`, or `stacks_of` that `chance` does not read; an unknown `stacks_of` status
(`ref.missing`); triggers on a skill that is not passive; an effect that may not stand there; `event_amount` / `event_sp_cost` anywhere but a trigger's `chance` and
effects (`formula.unknown_variable`); and **a trigger that would fire itself**: `on: status_tick` whose effects apply a status with damage in its `on_tick`, and
`on: damaged` with `target: self` or `party` whose effects apply one (followed through the `on_apply` and `on_tick` of the statuses applied). A trigger that needs a
new outside event each time, like a status that refreshes itself whenever its bearer lands a hit, is not a loop.

**Examples** (the passives the engine was extended for; each is a test fixture, `TriggerFixture`):
- *Crit shortens cooldowns, kill restores SP*: `[{ on: crit, effects: [{ type: reduce_cooldown, ms: "1000 * level" }] }, { on: kill, effects: [{ type: restore_sp, amount: "5 + level * 5" }] }]`.
- *DoT ticks stack magic attack*: `{ on: status_tick, effects: [{ type: apply_status, status_id: <a stacking status with a modify_stat on matk>, duration_ms: "8000" }] }`.
- *Four casts stack, the fifth stuns the caster*: two `skill_used` triggers with `stacks_of` the stacking status: one with `chance: clamp(stacks - 3, 0, 1)` that
  removes the stacks (`remove_status`) and applies the stun, one with `chance: clamp(4 - stacks, 0, 1)` that adds a stack.
- *Interrupts and weakness hits stack the party's crit damage*: `on: interrupted_other` and `on: weakness_hit`, both `target: party`, applying a status with a
  `modify_stat` on `crit_damage`.
- *A chance for a skill to cost nothing*: a status with `{ on: skill_used, chance: "0.15", effects: [{ type: restore_sp, amount: event_sp_cost }] }`; a passive
  holds it on the party with an aura (`auras: [{ side: party, radius: 8, status_id: <that status> }]`, "Auras").
- *Cooldowns and cast times 25% shorter*: a status with `modify_stat` `cooldown_mod` flat -25 and `cast_time_mod` percent -25.
- *15% of a linked member's damage echoes onto the target*: a status with `{ on: hit, target: other, effects: [{ type: damage, amount: "event_amount * 0.15" }] }`.
- *A boss phase restores 8% of the party's HP and SP*: `{ on: boss_phase, target: party, effects: [{ type: heal, amount: "t_max_hp * 0.08" }, { type: restore_sp, amount: "t_max_sp * 0.08" }] }` (the game's Milestone Pay; it fires at every phase of every monster with `phases` on the map).
- *Thick Skin (max HP, and defence that stacks per attacker)*: `passive_modifiers` on `max_hp` plus `{ on: damaged, effects: [{ type: apply_status, status_id: <a stacking defence status>, duration_ms: "6000" }] }`.
  There is no "struck by a new attacker" event: `damaged` and a stacking status are the rule, one stack per hit taken up to `max_stacks`.

**`reduce_cooldown`** (an effect, not only for triggers): `skill_id` (optional: one skill; absent: every skill of the target), `percent` (expression, 0 to 100: of the time
left) and `ms` (expression), applied in that order to the cooldowns the target has **running**; never below 0, and a skill that is ready stays ready (nothing is
banked). **Players only**: a monster's skill timers belong to the monster AI and are not affected. The owner's client is told with the message a cast's cooldown uses
(`cooldown`, with the time now left; a cooldown cut to nothing is sent as 1 ms, because a client ignores 0).

## Auras (T-1007)
An **aura** keeps a status on others near its bearer for as long as they are near. All data: "the party near me hits harder", "debuffed enemies near me take more
damage" and "a monster that frightens whoever comes close" are YAML. A passive skill and a status may carry `auras`, a list of:

| Field | Meaning |
|-------|---------|
| `side` | An "Aura sides" term: whom it covers |
| `radius` | How far it reaches from its bearer, in cells (Chebyshev), at least 1. No line of sight is asked: an aura is a presence, not a shot |
| `status_id` | The status **held** on those it covers |
| `only_debuffed` | `true` (only with `side: enemies`), default `false`: held only on an enemy that has at least one debuff from another source, which means a debuff no aura holds |

- **Who bears it, and at which level.** A **passive skill**'s auras are active while a player has the skill learned, at its learned level (only a passive skill may
  have them; they come with learning and go with a skill reset). A **status**'s auras are active while the status lasts, with the status's bearer as the aura's
  bearer and the level the status was applied with: that is how a monster bears an aura, and how a buff gives a player one for a time. A dead bearer covers nobody.
- **A held status** is an ordinary status with three differences: it has **no timer** (it never runs out; its end time on the server is "none", and a client is told
  the longest time the wire can carry), the aura's **bearer is its applier** (its numbers and its level feed the status's formulas, and tick damage is credited to
  it), and it ends when its entity is no longer covered, with `StatusRemoved` and the reason `aura_ended`. It is applied through the one effect runner: `on_apply`
  runs once, `modify_stat` lasts while it is held, `on_tick` ticks, its triggers fire, `StatusApplied` is raised once and a client sees it like any status. It is held
  **once**, never stacked. While it is held a `remove_status` does not take it (it would be back at the next refresh) and a timed `apply_status` of the same status
  does nothing; an aura that covers an entity which has that status with a timer takes it over (it loses its timer and ends with the aura). Death and a change of
  map end it as they end every status (`died`, `warped`).
- **Several bearers of the same status.** The entity has the status once. The **highest level wins**; between equal levels **the bearer that holds it now keeps
  it**, and when nobody holds it yet the lowest bearer entity id does. It stays until the last bearer stops covering the entity: when the holder goes and another
  still covers, the status is **taken over without ending** (one `StatusApplied` with the change `refreshed`; its modifiers are worked out again with the new
  bearer's numbers and level; nothing else of `on_apply` runs again). The same happens when the bearer's learned level changes.
- **When.** Coverage is worked out every `auras.refresh_ticks` ticks (`balance.yaml`; 5, half a second), and on the next tick after a bearer died, left the map
  instance, learned or reset its skills, or gained or lost a status that carries an aura. Combat applies a change on the tick after: entering or leaving an aura is
  felt at most `refresh_ticks` + 1 ticks later. A party is read as it is at the refresh (joining and leaving need no event).
- **Order** (no random number is drawn): bearers by entity id; a bearer's learned auras by skill id, then list order, before its statuses' (application order, then
  list order); an aura's targets by distance, then entity id. Changes are raised by target entity id, then status id.
- **Caps** (`balance.yaml` `auras`): a bearer has at most `max_per_bearer` auras active (in the order above; the rest are left out) and one aura covers at most
  `max_targets` entities (the bearer first for `party`, then the nearest, then the lowest entity id).
- **Not sent to a client**: auras are server only and are not in the client bundle; a client sees the status they hold. One exception (T-1092 batch b, D-1091): a status that holds an aura gives the bundle its reach, `aura_radius` (the widest of its auras), so the client can draw the ring at the server's real square; its side, the status it holds and its conditions stay on the server.
- `stats --duel` runs no auras.

### Aura sides
`party`, `enemies`

- **`party`**: the bearer itself, then the members of its party who are players, alive, on the same map instance and within `radius` (the party is read the way a
  trigger's `party` target reads it). A bearer in no party covers only itself. **A monster bearer covers only itself** in v1 (a monster has no party), and **summons
  are not covered**: a player's summon is not a party member.
- **`enemies`**: the living players and monsters of the other side within `radius` (a player's summon is on the players' side, so a monster's aura covers it and a
  player's does not). The safe-zone rule of hostile areas holds: **never a player standing in a safe zone**; and a player bearer standing in a safe zone covers no
  enemy at all, as it cannot cast a hostile skill from there.

**Load errors** (`effect.unsupported` unless noted): an unknown `side` (`vocab.unknown`); a `radius` below 1; a missing `status_id`, or one that names no status
(`ref.missing`); `only_debuffed` with `side: party`; auras on a skill that is not passive; and a status that cannot be held: one that **carries auras itself** (no
chains: an aura does not hold up an aura, and a status may not hold itself up), one with `absorb` (emptied, the shield would be refilled at the next refresh),
with `breaks_on_damage` (broken, it would be back a moment later) or with `max_stacks` above 1 (a held status never stacks). `tick_interval_ms` and `on_tick` are
allowed: a held status ticks. `balance.yaml` `auras`: `refresh_ticks`, `max_per_bearer` and `max_targets` below 1 (`balance.range`).

**Examples** (the aura parts of the passives the engine was extended for; each is a test fixture, `TriggerFixture`):
- *The party near me has more weapon attack*: `auras: [{ side: party, radius: 6, status_id: <a status with modify_stat atk flat "level * 4"> }]`.
- *Debuffed enemies take 12% more damage*: `auras: [{ side: enemies, radius: 5, status_id: <a debuff with modify_stat damage_taken flat "12">, only_debuffed: true }]`.
  `damage_taken` is a stat of the **target**, so the enemy takes 12% more from **everyone** who hits it, not only from the bearer's party; in v1 only the players'
  side damages a monster, so the difference is other players fighting the same monster. A party-only bonus cannot be written yet: it needs a condition on the
  attacker ("the target has status X") that formulas do not have. A `damage` with a fixed `amount` ignores `damage_taken`, like every multiplier.
- *A chance for the party's skills to cost nothing*: a `party` aura whose status carries the `skill_used` trigger that restores `event_sp_cost` ("Triggers").

## Ground zones, chains and random picks (T-1008)
Three effect types that shape **where** and **on whom** other effects run. All data: a hidden trap, a burning barrier, a supply crate, a delayed blast, a slow field,
chain lightning and a flask with a random content are YAML.

### `zone`: a ground zone
A **ground zone** is a timed square a skill leaves on the map. It is **not** a map zone ("Map object types": `safe`, `pvp`) and not an entity: it lives in the map
instance's ground zone system. `zone` stands **only directly in a skill's `effects`**; the zone lies around the skill's cell (a ground skill), its target's cell when
the skill resolves (a skill aimed at an entity) or its caster's cell (a skill on itself).

| Field | Meaning |
|-------|---------|
| `radius` | Cells (Chebyshev) around the zone's cell; 0 is that cell only. At most `zones.max_radius` |
| `side` | A "Ground zone sides" term, relative to the caster's side. Default `enemies`. It must agree with the skill's `target.friendly` (`allies` with `true`), as an `area`'s `friendly` must |
| `arm_delay_ms` | Milliseconds it lies there doing nothing. Default 0. At most `zones.max_duration_ms` |
| `duration_ms` | How long it stays **once armed**: an expression of the caster's variables and `level` (no target, no situation variables). Floored; below 1 nothing is placed; a constant below 1 or above `zones.max_duration_ms` is a load error, a computed value is clamped |
| `tick_interval_ms` | Milliseconds between two `on_tick` runs; required with `on_tick`, refused without |
| `max_triggers` | The zone ends (`spent`) when `on_enter` has fired this many times (one entity each time). At least 1; absent: no limit. Needs `on_enter` |
| `hidden` | `true`: the side it acts on must never be told of it (below) |
| `only_moving`, `only_casting` | `true`: `on_enter` and `on_tick` take an entity only **while it has a walk under way** / **while a cast with a cast time is running** (both: either). Not for `on_expire` |
| `on_enter` | Effects run on an entity of `side` when it enters the armed zone, or is inside when it arms. **Once per stay**: leaving and coming back fires again. With a filter: the first time during a stay that it walks or casts |
| `on_tick` | Effects run on every entity of `side` inside, each `tick_interval_ms`: the first one interval after arming, the last at the end of its time; at most once per server tick |
| `on_expire` | Effects run **once, when its time is up**, on everybody of `side` inside then, as an `area` of its radius would (by distance from its cell, then entity id). Not when it ends any other way |
| `vfx_asset_key` | What shows it (`vfx.*`), optional |

- **Who is inside**: a living player or monster of the side (a player's summon is on the players' side) within `radius` of the zone's cell **and in line of sight of
  that cell**; for `side: enemies` **never a player standing in a safe zone**. The rules of an `area`.
- **Who runs the lists**: the one effect runner, with the **zone's caster as caster** and the skill's level, as status effects: damage always lands, has the result
  `status`, triggers no `on_struck`, and is credited to the caster for kill credit and EXP as a status tick is (so it fires the caster's `status_tick` and `kill`
  triggers). A `knockback` in a list pushes away from the zone's cell and a `pull` draws toward it. `on_enter` may hold an `area` (around the entity that stepped in:
  a mine) or a `chain` (from it); `on_tick` and `on_expire` already run on everybody inside and may not. No `teleport`, `summon`, `modify_stat`, reset or `zone` in any
  of them; in an `allies` zone's `on_enter` nothing that must aim at somebody else (`knockback`, `pull`, `interrupt`, `taunt`, a leech).
- **The caster.** A zone lives as long as its caster is **on the map instance, dead or alive**: a caster that died still gets the credit, and its numbers are read
  each time the zone acts. When the caster leaves the instance (a warp to another map, a logout, a monster's corpse despawning) the zone ends (`caster_gone`); a warp
  within the map keeps it. Zones are the instance's: they end with it, are not saved, and a content hot reload drops them.
- **Caps** (`balance.yaml` `zones`): a caster has at most `max_per_caster` zones on an instance and an instance at most `max_per_instance`; placing one more ends the
  oldest (the caster's own first, then the instance's), with the reason `replaced`. `max_radius` and `max_duration_ms` bound a single zone.
- **When.** A zone is placed on the tick after its skill resolved, and what it decides runs on the tick after that: a trap goes off two ticks after the step into it.
- **Order** (no random number is drawn): zones in the order they were placed; `on_enter` and `on_tick` targets by entity id; `on_expire` targets by distance from the
  zone's cell, then entity id.
- **Hidden zones and the client.** Since T-1081 the AOI shows every zone that is **not** `hidden` to the observers in view, in a snapshot's or delta's `zones`
  (`[id,x,y,radius,friend,ms,arm_ms,vfx]`) and `zones_gone` (ids; ARCHITECTURE §6.3, §10). A `hidden` zone is never sent to any client, not even to its caster's
  side. (`ZonePlaced.MayBeShownTo`, the T-1008 rule that would let a hidden trap be shown to the side it does not act on, is not used by the wire: showing a hidden
  trap to its own side would be a later, deliberate change.) The zone's lists, numbers and `max_triggers` are never for a client, and none of it is in the client
  bundle.
- **Not built: projectiles.** Ranged hits are instant in this simulation, so there is nothing for a wall to block. A "firewall" is a burning barrier: a zone with `on_tick` damage.
- `stats --duel` has no ground: a `zone` places nothing there.

### Ground zone sides
`enemies`, `allies`

`enemies`: the other side than the caster's. `allies`: the caster's own side, **the caster included** (not only its party: a crate serves any player).

### Ground zone phases
`enter`, `tick`, `expire`

Which list a `ZoneTriggered` event runs: `on_enter`, `on_tick`, `on_expire`.

### Ground zone end reasons
`expired`, `spent`, `replaced`, `caster_gone`

In `ZoneEnded`: `expired` (its time is up; `on_expire` was asked for first), `spent` (`on_enter` fired `max_triggers` times), `replaced` (a cap), `caster_gone` (its
caster left the map instance).

### `chain`
`{ jumps, range, falloff, effects }`. Runs `effects` on the target, then **jumps** up to `jumps` times. Each jump goes to the **nearest living entity of the first
target's side** (relative to the caster: a chain started on an enemy stays on enemies, one started on an ally on allies, the caster included) within `range` cells
(Chebyshev) **of the entity hit last** that this chain has **not reached yet**; ties go to the lowest entity id. A jump needs line of sight from the entity hit last
(the rule of an `area` around it), and a hostile chain never jumps to a player standing in a safe zone. When nobody is in reach the chain ends. A link that dies of
the chain still passes it on. So `jumps: 6` hits up to seven entities, each once.

- **`falloff`** (an expression, default `"1"`; caster variables, the entity jumped to as `t_` variables, `level`): each jump multiplies the chain's **damage** by it:
  the first target takes the full damage, the second that times the falloff, the third times the falloff again. It is one more multiplier of the damage formula (it
  still ends between `combat.min_damage` and `combat.max_damage`) and scales a fixed `amount` too (floored). A value below 0 counts as 0; a constant below 0 is a load
  error; above 1 the chain grows. Only `damage` directly among the chain's effects is scaled: not `heal`, not the lists of a status it applies, not what the hit sets
  off (`on_struck`).
- A `knockback` among its effects pushes the first target away from the caster, and each later one away from the link before it.
- **Where it may stand**: wherever its target is an entity (a skill aimed at an entity or on its caster, a consumable, a status list, a trigger, a zone's `on_enter`,
  a `random` there). **Not** in an `area`, in another `chain`, in a zone's `on_tick` / `on_expire`, or directly in a ground skill (it starts from an entity).
  `jumps` and `range` are at least 1, and it needs at least one effect. Its own effects are entity effects (no `area`, `chain`, `zone`, `teleport`, `summon`).
- It draws no random number. `stats --duel` has one opponent: a chain hits it once.

### `random`
`{ choices: [ { weight, effects } ] }`. Picks **exactly one** choice with the map instance's random source (one draw, whatever the number of choices) and runs its
`effects` where the `random` stands: same caster, same target, same level. A choice is picked with the probability `weight` / sum of the weights. `weight` is a whole
number from 1 to 1000000 (default 1). A choice may have no effects ("nothing happens"). The same seed gives the same picks.

- **Where it may stand**: anywhere; its effects are checked as if they stood in its place (in a ground skill they still need an `area`; in a status's `on_tick` no
  `teleport`). Inside an `area` or a `chain` it picks **once per entity**; an `area` or a `chain` inside it is picked once and then runs whole.
- **Not allowed**: a `random` inside a `random`; `zone`, `modify_stat` and the resets inside one (what lasts or is for good does not hang on a draw); fewer than two
  choices; a weight out of range; no effect in any choice.
- The autopilot never casts a skill that holds a `teleport` or a `summon`, inside a `random` too.

**Load errors** (`effect.unsupported` unless noted): everything named above under "where it may stand" and "not allowed"; an unknown `side` (`vocab.unknown`); a
`radius` or `arm_delay_ms` below 0, or above the `zones` caps; `duration_ms` a constant below 1 or above the cap; a zone with none of the three lists;
`tick_interval_ms` without `on_tick` or `on_tick` without it; `max_triggers` below 1 or without `on_enter`; `only_moving` / `only_casting` on a zone with `on_expire`
alone; a `side` that disagrees with the skill's `target.friendly`; an `area` in a zone's list on the other side than the zone; a status, monster or asset key that
does not exist anywhere inside them (`ref.missing`, `asset.missing`); a formula that reads a variable it may not (`formula.unknown_variable`: the trigger variables
anywhere here, any target or situation variable in a zone's `duration_ms`); a misspelt field (the loader's unknown key); `balance.yaml` `zones`: a count or
`max_duration_ms` below 1, a negative `max_radius` (`balance.range`).

**Examples** (the mechanics of the skills the engine was extended for; each is a test fixture, `TriggerFixture` in `ZoneFixture.cs`):
- *A hidden trap that roots and slows the first enemy to step in*: `{ type: zone, radius: 1, hidden: true, arm_delay_ms: 500, duration_ms: "20000", max_triggers: 1,
  on_enter: [apply_status root, apply_status slow] }`.
- *A burning barrier*: `{ type: zone, radius: 1, duration_ms: "2000", tick_interval_ms: 500, on_tick: [{ type: damage, amount: 3 + level }] }`.
- *A supply crate with three helpings*: `{ type: zone, side: allies, radius: 1, duration_ms: "30000", max_triggers: 3, on_enter: [heal, restore_sp, apply_status buff] }`
  in a skill with `target.friendly: true`.
- *A delayed blast*: a zone with **only `on_expire`**: `{ type: zone, radius: 2, duration_ms: "3000", on_expire: [{ type: damage, amount: 40 * level }] }`. For three
  seconds it is the warning on the ground, then it hits whoever is still inside. (`arm_delay_ms` is for a zone that should lie dormant first and then act for a time.)
- *A slow field*: `on_enter` and `on_tick` both apply a slow that lasts a little longer than the interval, so it holds inside and drops soon after leaving.
- *A trap for whoever moves or casts*: `{ type: zone, radius: 2, duration_ms: "15000", only_moving: true, only_casting: true, max_triggers: 3, on_enter: [apply_status stun] }`.
- *Chain lightning*: `{ type: chain, jumps: 6, range: 3, falloff: "0.8", effects: [{ type: damage, magic: true, element: wind }] }`.
- *A random debuff flask*: `{ type: random, choices: [{ weight: 5, effects: [...] }, { weight: 3, effects: [...] }, { weight: 2, effects: [...] }] }`.

## Status damage fields (T-1002)
Fields of a status (`content/statuses/*.yaml`), all optional and all data. They act in the **damage intake**: the one stage between a resolved hit and the
bearer's HP, for auto-attacks, skill `damage` and status ticks alike, for players and monsters. **Order: `immune`, then `redirect`, then `absorb`, then
`on_lethal`**; `on_struck` answers afterwards. Damage of 0 or less (a miss, an immune or healing element) passes untouched.

| Field | Meaning |
|-------|---------|
| `immune` | bool: the bearer takes no damage while the status lasts. Nothing else acts on that hit (no pool is used, nothing is redirected) |
| `redirect`, `redirect_range` | `redirect`: an expression from 0 to 1, evaluated when the status is applied: that share (floored) of the bearer's damage goes to the status's **applier** instead, if the applier is another living entity on the same map instance within `redirect_range` cells (Chebyshev, at least 1) and not a player in a safe zone; otherwise the bearer keeps it. The share lands on the applier through the same intake (its own `immune`, `absorb` and `on_lethal` act) but is never redirected again and triggers no `on_struck`. Several such statuses act in application order, each on what is left |
| `absorb` | An expression, evaluated when the status is applied (the applier as caster, the bearer as `t_`, `level`), floored: a pool that soaks damage before HP. A new stack adds its value; a refresh at `max_stacks` raises the pool to the new value if higher, never lowers it. The status ends (`depleted`) when a hit leaves the pool empty, or when its time is up. Several pools soak in application order |
| `on_lethal`, `lethal_cooldown_ms` | An effect list: when the damage left would take the bearer's last HP, it stays at **1 HP**, then the effects run with the bearer as caster and target (a `heal` of `max_hp * 0.15`), and the cooldown starts. While it runs the bearer dies as usual. The first such status (application order) that is ready acts. **The cooldown belongs to the bearer and the status id** (kept on the entity, not on the active status): it survives the status expiring, being removed and applied again, death and respawn, and a warp to another map (carried as time left, like skill cooldowns). It is not saved: it ends with the session, as statuses do |
| `on_struck`, `struck_range` | An effect list run on an **attacker whose hit landed** (not a miss; a hit that was absorbed or met `immune` still landed) from within `struck_range` cells (default 1), with the bearer as caster. Its damage is status damage (`status`: always lands, never crits, no swing), so it triggers no `on_struck` in turn. Not for status ticks or redirected damage, and not when the hit killed the bearer |

`absorb` and `redirect` see the same variables as any effect formula. The effects of `on_lethal` and `on_struck` use the status's `level`. Load errors
(`effect.unsupported`): a constant `absorb` below 1 or `redirect` outside 0 to 1; `redirect` without a `redirect_range` of at least 1; `struck_range` below 1;
a negative `lethal_cooldown_ms`; a range or cooldown without its field; `immune` together with `absorb`, `redirect` or `on_lethal` (they would never act);
in the two lists everything `on_tick` refuses (`modify_stat`, `teleport`, `summon`, the resets), a `knockback` in `on_lethal`, and a status that applies
itself, directly or through the `on_apply` of the statuses it applies (up to the runner's nesting limit of 4).
**What clients see:** only `hits` with the damage that reached HP (below, "Hit results"); never a pool, a share or a cooldown.

## Reset effects (T-503)
`reset_stats`: every primary stat goes back to `progression.starting_stat_value` and exactly the points those steps cost (the sum of `stat_point_cost` over each +1 step) come back
as unspent stat points. `reset_skills`: every learned skill goes to 0, exactly one skill point per level learned comes back, passive modifiers come off the sheet, a running cast is
cancelled and cooldowns are kept. Neither changes levels, EXP, job or unspent points. A reset that would change nothing does nothing. The rules for using a reset **item** are data,
`balance.yaml` `progression.reset`: `free_below_base_level` (below it the reset happens and the item is kept), `refuse_in_combat` (no reset within `regen.out_of_combat_delay_ms` of the
last damage dealt or taken) and `refuse_when_dead`. There is no currency yet, so a reset costs the item.

## Stat reasons
In `StatRaiseRefused` and on the wire as `rejected` (`intent` `raise_stat`, with `stat` naming the stat); nothing changed:
`unknown_stat` (not a primary stat), `invalid_amount` (below 1 or above 99 steps), `at_max_value` (would pass `progression.max_stat_value`), `not_enough_points`, `dead`.

## Status end reasons
In `StatusRemoved` (a status that runs out raises `StatusExpired` instead): `removed` (a `remove_status` by id or tag), `died` (every status ends on death),
`warped` (its bearer moved to another map: statuses are timed by one map instance's tick clock; a warp within the map keeps them),
`depleted` (T-1002: a hit emptied its `absorb` pool), `broken` (T-1003: its bearer lost HP and the status has `breaks_on_damage`),
`aura_ended` (T-1007: an aura held it and no longer covers its bearer: it left the range, or the aura's bearer died, left the map, lost the skill or the status that carries the aura).

## Skill reasons
In `SkillRefused` (a `SkillRequested` dropped before its effects ran): `caster_dead`, `target_dead`, `target_gone`, `out_of_range`, `no_line_of_sight`, `safe_zone`,
`invalid_target`, `cannot_use_skills` (a status with `prevents_skills`).
Player skills (T-502), in `SkillRefused` for a `use_skill`, in `SkillLearnRefused` for a `learn_skill` and in `JobChangeRefused` for a `change_job`, and on the wire as
`rejected` (`intent` `use_skill`, `learn_skill` or `change_job`, with `skill` naming the skill or job):
- use: `unknown_skill`, `not_learned` (level 0), `passive_skill` (cannot be cast), `level_too_high` (above the learned level), `not_enough_sp`,
  `cannot_afford` (T-1009: the skill's `currency_cost` at that level is more than the currency the caster carries; the same word the item, dialogue and guild reasons use for a price the bag cannot pay), `on_cooldown`,
  `wrong_weapon` (not in `weapon_types`; no weapon counts as `unarmed`). Range, sight, side and safe zone use the terms above.
- learn: `unknown_skill`, `not_in_tree` (not in the job's tree or a parent job's), `at_max_level`, `prerequisite_not_met`, `not_enough_points`.
- job change: `unknown_job`, `same_job`, `wrong_parent_job`, `base_level_too_low`, `job_level_too_low`, `quest_not_completed`, `not_unlocked`
  (the first failed requirement, in this order).

## Cast results
In `SkillCastEnded` and a delta's `cast_ends`: `done` (the cast time ran out), `cancelled` (the caster moved, gave a new order or stopped), `interrupted` (a stun,
death, lost target, SP or cooldown that no longer allow it, or an `interrupt` effect, T-1003).

## Inventory
**Entry**: one stack of an item, or one equipment item with its own instance id; worn entries stay in the inventory and count toward `inventory.max_entries`
and the weight. **Weight**: the sum of `weight × quantity` over every entry; the limit is the derived stat `weight_limit`. **Source** of an equipped entry's
stat modifiers: `equip:<entry id>`. **Rev**: the change counter of the own inventory messages.

## Equipment slots
`head_top`, `head_mid`, `head_low`, `body`, `weapon`, `shield`, `garment`, `footgear`, `accessory_1`, `accessory_2`
An item's `equip.slots` lists the slots it fits: it fits **any one** of them (an accessory listing `accessory_1` and `accessory_2` goes in either).

## Outfit slots
`head`, `face`, `body`, `back`, `feet` (T-708, ARCHITECTURE §7.5.2): where an outfit's piece is drawn. A set of their own, because one look may stand for several equipment slots and nothing may
hide what a character fights with. Each covers equipment slots: `head` → `head_top`; `face` → `head_mid`, `head_low`; `body` → `body`; `back` → `garment`; `feet` → `footgear`. No outfit slot
covers `weapon`, `shield` or the accessories. While an outfit shows in a slot, the equipment and the job's pieces of the slots it covers are not drawn (only drawn: every rule still counts them).

## Outfit reasons
Why a `set_outfit` was refused (T-708), in `OutfitRefused` and on the wire as `rejected` (`intent` `set_outfit`, with `slot` and `item`, the outfit); nothing changed. In this order: `unknown_slot`
(not an "Outfit slots" term), `unknown_outfit` (the content has none), `not_owned`, `slot_not_covered` (the outfit has no piece for the slot), `wrong_gender` (its piece for the slot is for the other gender).

## Weapon types
`unarmed`, `dagger`, `sword_1h`, `sword_2h`, `spear`, `axe`, `mace`, `staff`, `bow`, `knuckle`
Two-handed (`balance.yaml` `inventory.two_handed_weapon_types`): `sword_2h`, `staff`, `bow`. Such a weapon in `weapon` also takes the `shield` slot (ARCHITECTURE §6.8).

## Item kinds
`consumable`, `equip`, `card`, `material`, `quest`, `ammo`

## Quest objective types
`kill`, `collect`, `talk`, `reach`, `level`, `job`, `use_item`, `equip`, `refine`, `duo_check_in`, `clear_dungeon`

How each counts (T-602, ARCHITECTURE §6.4), only while its step is current: `kill` (`MonsterKilled` for each player with **kill credit**: every player with a damage
share in the monster who is still on the map, the same players who share its EXP), `collect` (the bag's carried quantity, live; `consume: true` takes the items when the
step is turned in), `talk` (`NpcTalked` with the NPC, counted only when every other objective of its step is met: talking is the turn-in), `reach` (standing within
`radius` cells, Chebyshev, of the cell on the map; latched), `level` (the base level; met at once if already reached), `job` (the current job), `use_item` (`ItemUsed`),
`equip` (`ItemEquipped`, or worn when the step starts; latched), `refine` (T-1016: `ItemRefined`, so every refine **try** the server accepted counts, whether the item went
up, stayed, went down or broke: the material is used up either way; a refused try counts nothing. `count` tries, default 1; any item), `duo_check_in` (T-1019:
`DuoCheckedIn`, raised when two bonded players stand near each other and either checks in from the duo panel; it counts for both, has no number and no target, and is
latched. A player without a duo cannot meet it. The quest autopilot does not play it: it pauses, `no_source`), `clear_dungeon` (T-1020: `DungeonCleared`, raised
when every monster of a private map's `clear_monster_ids` has died in one instance; it counts for every player inside that instance then, standing or fallen, and
for nobody outside it. `map_id` names the map, or is left out for any; `count` clears, default 1. A quest that names a map that is never cleared, or names none
when no map is, is `quest.unreachable`. The quest autopilot does not play it: it pauses, `no_source`).

## Quest resets
The `reset` of a quest (T-1016, ARCHITECTURE §6.14); left out, the quest never comes back: `daily` (at the calendar's daily reset, `balance.yaml` `calendar.daily_reset`, the
quest's completed mark is taken away, so it is `available` again, and a copy still in progress is dropped with its counters, like an abandoned quest; a turn-in already being
paid at that moment is let through first). Not together with `repeatable`, and no quest's prerequisites and no job's requirements may name a quest that resets.

## Reward types
`exp`, `item`, `currency`, `skill_point`, `stat_point`, `unlock_job`, `status`, `outfit`

Paid when the last step is turned in (T-602). `item` and `currency` go into the bag in the same inventory transaction as the step's consumed items (all or nothing);
when they do not fit (`inventory_full`, `too_heavy`) **the quest waits**: nothing changed, the step stays met and *held*, and it is tried again whenever the bag changes.
Then `exp` (through `ProgressionRules`), `skill_point`, `stat_point`, `unlock_job` (`UnlockedJobs`, a job change's `requires_unlock`) and `status` are paid by the
progression host; none of them can fail. `outfit` (T-708) is granted there too: the character owns it from then on, and owning it already changes nothing. It is never put on by itself.

## Quest states
The `state` of a `quest_state` dialogue condition (T-602): `not_started` (neither active nor completed; an abandoned quest is not started), `available` (a start would be
accepted now: prerequisites met, not active, not completed unless `repeatable`, below `quests.max_active`), `active`, `completed` (finished and not active again).

## Quest reasons
In `QuestRefused` and on the wire as `rejected` (`intent` `dialogue_choice` for a start, `abandon_quest` for an abandon, with `quest`); nothing changed. Checked in
this order for a start: `unknown_quest`, `already_active`, `already_completed`, `base_level_too_low`, `wrong_job`, `quest_not_completed` (a prerequisite quest),
`too_many_active`. An abandon: `not_active`. A met step whose turn-in waits says why in its `held` field: `inventory_full`, `too_heavy`, `missing_item`.

## Quest changes
The `change` of a `quest` message (T-602): `accepted`, `progress` (a counter moved, or the turn-in is held or no longer held), `step_done`, `completed`, `abandoned`.

## Quest markers
What the client shows over an NPC for the player (T-602; in `quest_log` `offer` and `turn_in`): `offer` (the NPC gives a quest that is `available`), `turn_in`
(talking to it would complete the current step of an active quest: every other objective of the step is met).

## Autopilot
The quest autopilot (T-604, ARCHITECTURE §6.4.2) plays a player's ticked quests on the server. **Run**: one list of quests, from its start until it ends.
**Auto-battle** (T-811, ARCHITECTURE §6.4.3): the autopilot's second mode, a run with no quest that fights the monsters around its **anchor** (the cell it was started on) within its **area**
(`auto_battle.radius_cells` of the anchor). A **boss** is a monster with `boss: true` (server only): auto-battle fights one only when asked (`with_bosses`).
**Partner** (T-817, ARCHITECTURE §6.4.3): another member of the run's party, alive on the same map instance within `auto_battle.party_range_cells`. The **shared target** is the monster most
of a run's partners' auto-battle runs are fighting, which it prefers over a nearer free one while it is in its own area; it also fights back what hit a partner and casts ranged friendly
skills on a hurt partner.
**Support mode** (T-1097, ARCHITECTURE §6.4.4): the autopilot's third mode, a run with no quest that follows a party member, its **leader**, on the same map within `support.follow_distance_cells`
and casts the bar's heals on the most hurt member in range and its buffs before they end; with **assist** on it fights the leader's target while nobody needs a heal. The **heal share** is the HP
percent below which a member needs a heal (`heal_below`, default `support.heal_below_percent`). **Anti-leech**: a follower earns its party EXP share only while it healed or buffed another member within
`support.share_window_ms`; withheld, it keeps only what its own damage earns.

## Autopilot modes
The `mode` of an `autopilot` message: `running`, `paused` (it waits; it goes on by itself when the quest moves), `off` (the run is over).

## Autopilot activities
The `doing` of an `autopilot` message while `running`: `travelling` (to a hunting ground, an NPC, a cell or a warp), `hunting` (after a monster, or fighting it), `gathering` (picking a
wanted item up; auto-battle: its own drops), `talking` (with the NPC, or turning the step in), `waiting` (at the hunting ground, nothing left to hunt until it respawns; auto-battle: at the anchor),
`fighting` (auto-battle: after a monster in the area, or fighting it), `returning` (auto-battle: walking back to the anchor), and for support mode only (T-1097; how the client tells the mode)
`following` (walking after the leader, or standing near it), `healing` (casting a heal), `buffing` (casting a buff), `assisting` (fighting the leader's target).

## Autopilot reasons
Why a `start_autopilot` was refused, in `AutopilotRefused` and on the wire as `rejected` (`intent` `start_autopilot`, with the `quest` or `skill` it is about). Nothing changed: a run in
progress goes on. Checked in this order: `disabled` (`autopilot.enabled` is false), `dead`, `time_limit` (today's `autopilot.daily_limit_minutes` are used up), `empty_queue`, `too_many_quests`
(`autopilot.max_quests`), `unknown_quest`, `duplicate_quest`, `not_active` (the character does not have it), `too_many_skills` (`autopilot.max_skills`), `unknown_skill`, `not_learned`,
`passive_skill`, `level_too_high` (above the learned level). Before all of them (T-1020): `instance` (the character is inside a private instance: neither the quest
autopilot nor auto-battle starts there, and a run that walks or is carried into one ends with the stop `left_area`).

## Autopilot pauses
The `reason` of an `autopilot` message with `mode` `paused`: `needs_level`, `needs_job`, `needs_equip`, `needs_item_use` (only the player may do what is left of the step), `no_source` (nothing
placed on any map gives what the objective wants), `unreachable` (no way there, warps included), `no_progress` (nothing got done for `autopilot.no_progress_ms`), `no_safe_choice` (the NPC's
dialogue offers nothing the autopilot may pick).

## Autopilot stops
The `reason` of an `autopilot` message with `mode` `off`: `finished` (every quest of the list is done), `stopped` (`stop_autopilot`), `manual_input` (the player's own order), `died`, `logout` (the
character left the world), `disconnected` (the connection ended, or another took the character over), `bag_full` (a wanted item or a turn-in does not fit, or the load is too heavy to fight),
`time_limit`, `quest_abandoned` (the player dropped the quest it was playing), and for auto-battle (T-811) `low_hp` (below `auto_battle.stop_below_hp_percent` with no heal left to cast),
`left_area` (it arrived somewhere else: a warp, another map), `nothing_to_fight` (no kill for `auto_battle.idle_stop_ms`), and for support mode (T-1097; `low_hp` is below
`support.stop_below_hp_percent`, `left_area` the follower arriving on another map) `leader_left_map` (the leader is no longer on the map instance), `left_party` (the follower or the leader
left the party), `leader_died`, `leader_lost` (no way to the leader: its walks were refused three times in a row).

## Auto-battle filters
The `battle` of an auto-battle `start_autopilot` (T-811): what it fights, always within `auto_battle.max_levels_above` of the character's base level. `nearby` (every monster in the area but bosses),
`attackers` (only one that hit the character within `autopilot.retaliate_ms`, no boss), `with_bosses` (every monster in the area, bosses too).

## Auto-battle reasons
Why an auto-battle start was refused, beside the "Autopilot reasons" it shares (`dead`, `time_limit`, the skill ones); on the wire as `rejected` with `intent` `start_autopilot`. Checked in this order:
`battle_disabled` (`auto_battle.enabled` is false), then `dead`, `time_limit`, then `quests_given` (a start is quests or a battle, not both), `unknown_filter`, then the skill bar's.

## Support reasons
Why a support start was refused (T-1097), beside the "Autopilot reasons" it shares (`dead`, `time_limit`, `instance`, the skill ones); on the wire as `rejected` with `intent` `start_autopilot`.
Checked in this order: `support_disabled` (`support.enabled` is false), `dead`, `time_limit` (the lower of `support.daily_limit_minutes` and `autopilot.daily_limit_minutes`), `mixed_modes` (quests or
a `battle` with it), `leader_is_self`, `not_in_party`, `leader_away` (not on the follower's map instance), `leader_dead`, `heal_below_out_of_range` (outside `support.heal_below_min_percent`..
`support.heal_below_max_percent`), then the skill bar's. Inside a private instance only a party dungeon allows it; any other refuses `instance`.

## Dialogue condition types
The `type` of a choice's `conditions` entry (T-601); a choice is shown only when every condition holds (ARCHITECTURE §6.4).
`base_level` (`min`, `max`: either may be left out), `job_level` (`min`, `max`), `job_is` (`job_id`), `job_is_not` (`job_id`), `has_item` (`item_id`, `quantity`, default 1; the bag, worn pieces excluded),
`has_status` (`status_id`), `quest_state` (`quest_id`, `state`: a "Quest states" term, T-602), `quest_step` (`quest_id`, `step`: the quest is active at this step, 1 being the first, T-602),
`out_of_combat` (no hit dealt or taken within `regen.out_of_combat_delay_ms`, T-602),
`schedule_active` (`schedule_id`: the schedule is active now, by the server's calendar, T-1014), `schedule_inactive` (`schedule_id`: it is not). A choice of an open node appears
and disappears as its schedule starts and ends: the node is sent again,
`has_equipped` (T-1017; `item_id`, `slot`, at least one: the character wears that item in any equipment slot, or anything in that "Equipment slots" slot, or that item
in that slot; the bag does not count, that is `has_item`). An open node is sent again when putting something on or taking it off changed its choices.

**Node wait** (T-1017): a node's `min_ms` (0 to 60,000, default 0) is how long it must have been shown before the server takes a continue or a choice of it; sooner is
refused `too_soon`. The `dialogue` message carries what is left as `wait_ms`, and a node sent again because its choices changed keeps the wait that is running.

## Dialogue action types
The `type` of a choice's `actions` entry (T-601); they run in order when the choice is picked:
`start_quest` (`quest_id`: raises `QuestStartRequested`, which the quest system handles, T-602), `set_save_point` (`x`, `y`: a cell of the NPC's map), `run_effects` (`effects`: run on the player as a consumable would, resets allowed),
`take_item` / `give_item` (`item_id`, `quantity`, default 1: a choice's item actions are one all-or-nothing transaction), `open_service` (`service`: a service id; `shop_id`: the shop, required for `shop` and refused for any other service, T-603)

## Service ids
What an `open_service` action opens: `refine`, `shop` (T-603: buying and selling; the action's `shop_id` names the shop, and `shop_buy` / `shop_sell` work while it is open), `storage` (T-818:
the account's personal storage; `storage_deposit` / `storage_withdraw` work while it is open, and opening it costs `storage.open_fee`, taken with the choice), `vending` (T-1024: setting
up a vending stall; `stall_open` works while it is open, in a `stall` zone; the stall, once open, stands whatever becomes of the service). A service stays open until the player walks beyond `dialogue.talk_range` of the NPC, warps, dies, closes or talks to someone else.
**Opened by a skill** (T-1022): the `open_service` effect opens `refine` or (T-1024) `vending`, and only these, for its caster with no NPC and no range. The refine is the same server path with the same steps, materials and
failure outcomes; the caster's `refine_bonus` is added to the chance (within `refine.yaml` `skill_bonus_cap`), and a **success** writes the **crafter's stamp** on the item: the refiner's permanent
character id, shown as "Refined by <name>" to whoever sees the item's details (its owner, a trade partner), the name resolved on the server when the item is sent.

## Dialogue reasons
In `DialogueRefused` and on the wire as `rejected` (`intent` `talk` or `dialogue_choice`); nothing changed (ARCHITECTURE §6.4):
`target_gone`, `invalid_target` (not an NPC), `dead`, `no_dialogue` (the NPC has nothing to say, or the player is in no dialogue), `unreachable`, `cancelled` (another order while walking to the NPC),
`invalid_choice` (no such choice, or its conditions do not hold), `busy` (the previous choice's items are still being applied), `missing_item`, `inventory_full`, `too_heavy` (an item action failed: nothing changed),
`cannot_afford` (T-818: the choice opens a storage whose `storage.open_fee` is more than the bag's currency; nothing opened or was taken),
`too_soon` (T-1017: the node's `min_ms` has not passed since it was shown).

## Dialogue end reasons
In `DialogueEnded` and on the wire as `dialogue_ended`: `finished` (the graph reached its end; a service it opened stays open), `closed`, `moved_away`, `warped`, `died`, `replaced` (talking to another NPC), `npc_gone`, `disconnected`.
Any reason other than `finished` ends the services the dialogue opened too.

## Events (event bus)
`EntitySpawned`, `EntityDied`, `MonsterKilled`, `DamageDealt`, `ItemAcquired`,
`ItemUsed`, `ItemEquipped`, `NpcTalked`, `ZoneEntered`,
`LevelUp`, `JobLevelUp`, `JobChanged`, `SkillLearned`, `QuestStarted`,
`QuestStepCompleted`, `QuestCompleted`, `StatusApplied`, `StatusExpired`,
`EntityEnteredMap`, `EntityLeftMap`, `WarpRejected`, `MovementStarted`, `CellReached`,
`MovementStopped`, `MoveRejected`, `AggroGained`, `AggroLost`, `MonsterReturned`, `AttackRequested`, `AttackRefused`, `AttackStarted`, `AttackStopped`,
`ExpGained`, `ExpLost`, `PlayerRespawned`, `ItemDropped`, `ItemExpired`, `ItemUnequipped`, `ItemDiscarded`, `ItemRefused`, `InventoryChanged`,
`CardInserted`, `ItemRefined`, `StatusRemoved`, `HpRestored`, `SpRestored`, `KnockedBack`, `Teleported`, `SummonRequested`, `MonsterSummoned`, `AreaApplied`,
`SkillCastStarted`, `SkillRequested`, `SkillUsed`, `SkillRefused`, `SkillCostRequested`, `SkillCostResolved` (T-1009: a player's cast ended on a skill with a `currency_cost`, and combat asks the inventory to take it: player, skill, amount; the inventory's answer: taken, or `cannot_afford` and nothing changed. Server bus only: the owner hears of the cost as `inventory_changed` `skill_cost`), `SkillCastEnded`, `SkillCooldownStarted`, `SkillLearnRefused`, `JobChangeRefused`,
`StatRaised`, `StatRaiseRefused`, `StatsReset`, `SkillsReset`,
`DialogueShown`, `DialogueEnded`, `DialogueRefused`, `ServiceOpened`, `ServiceRequested` (T-1022: an `open_service` effect ran, and combat asks the dialogue system to open the service for its caster with no NPC: player, service. Server bus only), `ShopOpened`, `QuestStartRequested`, `SavePointSet`, `DialogueEffectsRequested`, `DialogueItemsRequested`, `DialogueItemsResolved`,
`QuestProgressed`, `QuestAbandoned`, `QuestRefused`, `QuestItemsRequested`, `QuestItemsResolved`, `QuestRewardsRequested`, `QuestRewarded`, `QuestMarkersChanged`,
`AutopilotChanged`, `AutopilotRefused`, `SupportShareChanged` (T-1097: a support follower starts or stops earning its party EXP share (anti-leech); combat leaves a withheld member out of the
party's sharing. Server bus only),
`OutfitGranted`, `WardrobeChanged`, `OutfitRefused`,
`AdminActionApplied` (on the admin event bus, not an instance's: T-804),
`PartyKillCredit` (T-902: party members alive, on the instance and within `party.kill_credit_range` of a kill, who had no kill credit of their own; the quest system counts their `kill` objectives),
`TradeAsked`, `TradeNoticed`, `TradeChanged`, `TradeRefused`, `TradeClosed` (T-903: the trade system's news for the two players), `TradeSwapRequested` (both confirmed the same offers; the
inventory swaps them on its next tick), `TradeSwapResolved` (the inventory's answer: done, or a "Trade ends" term and nothing moved), `ItemsTraded` (two players swapped their offers: each
entry id given and received, the units, the currency and both permanent character ids; for quests, logs and dupe audits),
`DamageAbsorbed` (T-1002: a status's `absorb` pool soaked damage: source, target, status, amount, what the pool still holds), `DamageRedirected` (a `redirect` status sent a share of its
bearer's damage to its applier: source, from, to, status, amount; the applier's own `DamageDealt` follows), `DeathPrevented` (damage would have killed an entity and a status's `on_lethal`
kept it at 1 HP: entity, source, status, when it is ready again). All three stay on the server's bus: none is sent to a client,
`InterruptRequested` (T-1003: an `interrupt` effect landed on a monster: source, target; the monster AI, which runs monster casts, answers), `SkillInterrupted` (an `interrupt`
effect ended a running cast: source, target, skill; raised after that cast's `SkillCastEnded` `interrupted`, by combat for a player and by the monster AI for a monster),
`TauntRequested` (T-1004: a `taunt` effect of the players' side landed on a living monster of the wild side: source, target, duration in ms; the monster AI, which owns a
monster's target, rolls the monster's `ai.taunt_resist` and answers with `AggroGained` `taunted`; server bus only),
`Pulled` (T-1005: a `pull` effect drew an entity toward its source: source, target, from, to; the counterpart of `KnockedBack`, followed by the same same-map
warp; server bus only: the client sees the cell change),
`TriggerFired` (T-1006: the trigger system decided that a trigger fires: owner, the passive skill or status and the trigger's place in its list, level, the event's other party,
`event_amount`, `event_sp_cost`; combat runs its effects on its next tick), `TriggerRunStarted` / `TriggerRunEnded` (combat brackets the events those effects raise with them: what
lies between fires no trigger). All three stay on the server's bus. For triggers `DamageDealt` also says whether the hit met a weakness and `SkillRequested` / `SkillUsed` what the
skill cost in SP (server bus only),
`AuraCovered` (T-1007: the aura system decided that an aura's bearer covers an entity: bearer, target, status, level; combat holds the status on its next tick, or takes it
over from another bearer or level), `AuraUncovered` (no aura covers the entity with that status any more: target, status; combat ends it with `StatusRemoved` `aura_ended`).
Both stay on the server's bus,
`ZoneRequested` (T-1008: a `zone` effect ran: caster, the zone, its cell, level, duration; the ground zone system places it on its next tick), `ZonePlaced` (a ground
zone lies there: zone id, caster and its side (`CasterOnPlayerSide`, and since T-1081 `CasterSide`, the caster's `Side` for friend or foe), cell, radius, side,
hidden, when it arms and ends, vfx key), `ZoneArmed` (its `arm_delay_ms` is over), `ZoneTriggered`
(it acts: zone id, a "Ground zone phases" term, the entity for `enter` and `tick`; combat runs that list on its next tick), `ZoneEnded` (zone id and a "Ground zone end
reasons" term). All five are server events; since T-1081 the AOI hears `ZonePlaced` and `ZoneEnded` and shows a zone that is not hidden to the observers in view
(as a view record, never the event). None of them
is the map's `ZoneEntered`, which is about a map zone,
`ScheduleStarted` (T-1014: a schedule became active on this instance's calendar view: schedule id), `ScheduleEnded` (it stopped being active: schedule id), `DailyReset`
(a new game day began: the game day), `WeeklyReset` (a new game week began: the game week; right after the `DailyReset` that began it). Raised by each instance's calendar
system, first in its tick, in that order (resets, then ends, then starts, each by schedule id). They are **edges**: a schedule already active when an instance first sees the
time raises none, and days that passed unseen raise one `DailyReset` with the newest day; the calendar view (`TickContext.Calendar`) is the truth. All four stay on the
server's bus: nothing of the calendar is sent to a client
`LiveEventStarted` (T-1015: a live event became active on this instance: event id, its start announcement or nothing), `LiveEventEnded` (it stopped being active: event id, its
end announcement or nothing). Raised by each instance's live event system, second in its tick, the tick after the schedule's own edge: ends first, then starts, each by event
id. Edges like the calendar's: an event already on when the instance first looks raises none, and `TickContext.Bonuses` is the truth. The gateway sends the instance's players
the new `events` list on either; the world's announcer says each change once
`DailyQuestsReset` (T-1016: a character's daily quests were reset for a new game day: the player, the day they were for, the new game day, the quests dropped in progress.
Raised by the quest system once per character and day, at the `DailyReset` edge for a player online and on arrival for one who was away), `TrackChanged` (a character's daily
tracks changed: the player and the whole `track` message its owner is sent), `TrackRefused` (a milestone claim or a voucher was refused: the player, the track, a "Track
reasons" term; nothing changed). The track system raises the last two; a claim's items go through `QuestItemsRequested` / `QuestItemsResolved` and its other rewards through
`QuestRewardsRequested`, as a quest's do,
`MonsterSlain` (T-1017: a monster stood in a safe zone of a map whose `safe_zone_monsters` is `slay` and died, credited to no one: the monster, its id, the cell, the
NPC entity shown dealing with it or none, and the HP it had. Raised by combat with the monster's `EntityDied`, which has no killer; no `MonsterKilled` follows),
`BossPhaseChanged` (T-1018: a monster's HP was at or below a phase's `at_hp_percent` for the first time in its fight: the monster, its monster id, the phase's number from 1,
the threshold. Raised by the monster AI once per phase, in list order when one hit crossed several, each followed in the same tick by a `SkillRequested` per skill of the
phase, marked `Phase` so that a silence does not refuse it. The trigger system feeds it to `boss_phase`. Server bus only: no client is told a phase),
`DuoCheckedIn` (T-1019: a bonded player checked in with its partner, both alive and within `duo.range` on one map instance: the player and the partner. Raised by the
duo system for every accepted check-in; the quest system counts both players' `duo_check_in` objectives; affinity counts only the first of a game day, which is the duo
service's), `DuoRefused` (the duo system refused a check-in, a teleport or a revive: the player, the `duo_*` message type, a "Duo reasons" term, and the milliseconds a
cooldown still runs; the gateway sends its owner a `duo_refused`), `DuoSkillRequested` (the duo system checked that a player may use a duo skill on its partner and asks
combat to run the skill's effects on it at level 1: caster, target, skill id; combat answers with `SkillUsed`). The duo system also raises `Teleported` for its teleport and
`AuraCovered` / `AuraUncovered` for the shared-EXP status

`DungeonCleared` (T-1020: every monster of a private map's `clear_monster_ids` has died in this instance: the map id and the players inside at that tick, dead or
alive. Raised once per instance by the instance system; the quest system counts their `clear_dungeon` objectives), `InstanceClosing` (this private instance takes
nobody in any more: the map id, an "Instance close reasons" term and the players it sends to the exit; the instance leaves the world when the last of them has
gone). `WarpRejected` also carries the "Instance reasons" (above). `DungeonCleared` also carries the map's instance mode (T-1021: on a `duo` map the duo system
raises `DuoCheckedIn` for the two inside and the day's check-in points for their bond).
`CurrencyRewardRequested` (T-1021: a system asks the inventory, which alone keeps the bags, to add currency to a player's: the player and the amount. Raised by the
instance system for a cleared map's `clear_reward`; the inventory answers with `InventoryChanged`, cause `reward`)
Risk modes (T-1023, ARCHITECTURE §6.17): `RiskChanged` (a player's risk mode or pouch changed: the player and the `risk` message its owner is sent. Raised by the
risk mode system for a switch, an ended mode and a death, and by the inventory for a pick-up into the pouch and a bank), `RiskModeRefused` (a toggle was refused:
the player, the mode id and a "Risk reasons" term), `StatusHoldRequested` (a system asks combat, which alone changes statuses, to hold a status on a player at a
number of stacks with no timer: the target, the status id and the stacks. Combat does it on its next tick as it holds an aura's status; `AuraUncovered` ends it).
`ItemAcquired` is also raised for a pick-up that went to the pouch (no `InventoryChanged` follows that one until it is banked).

Vending stalls (T-1024, ARCHITECTURE §6.18), all raised by the inventory: `StallOpened` (a player opened a stall: the player, the stall's id and its cell),
`StallClosed` (a stall closed: the player, the stall's id and a "Stall ends" term; also raised, a tick later, for an owner that left the instance with its stall
open), `StallChanged` (the owner's `stall` message: the stall as it stands, with a "Stall notices" term, the reason and the amount when something happened),
`StallShown` (a player is shown another's stall: its `stall_shown` message), `StallRefused` (a stall intent was refused: the player, the intent, a "Stall reasons"
term, and the target and entry it was about), `StallSold` (a sale: the stall, seller and buyer with their permanent character ids, the seller's and the buyer's
entry ids, the item, the units, the unit price, the total and the tax; for quests, logs and dupe audits).
Channels (T-1025, ARCHITECTURE §5.3.3): `ChannelsShown` (a player is shown the channels of its map: its `channels` message; after a `channel_list` and with a
refused switch), `ChannelRefused` (a channel intent was refused: the player, the intent and a "Channel reasons" term), `ChannelSwitched` (a player left this
channel for another of the same map, by its own switch or by teleporting to its duo partner: the player, the map and both numbers; raised on the channel it left,
before that channel's `EntityLeftMap`).
Guild wars (T-1026, ARCHITECTURE §6.19): `InstanceCompleted` (what a private instance was made for is done without a monster dying: a war's match ended; the
instance system starts the cleared grace; no `DungeonCleared`, no lockout, nothing paid by it), `WarPointChanged` (a capture point of a match has another holder,
or none: the match, the point's number, the team), `WarMatchEnded` (a match ended on this instance: the match, the war, the winning team or 0 for a tie, both
scores, and who was inside).
Premium currency (T-1053, the premium wallet's own bus, not an instance's): `PremiumBalanceChanged` (an account's premium currency changed, or was read for a game that
started: the account and its whole balance; the gateway sends `premium_balance`), `PremiumShortfall` (a refund could not take back all its order granted because it was spent
already: the account, the order id, what is unrecovered and the ledger row; for staff).

## Area of interest
**Observer**: an entity with a view sink (`Entity.View`); it is sent what it can see. **AOI bucket**: a square of
`aoi.bucket_size` cells; an observer sees the buckets within `aoi.view_radius` of its own, up to the **crowd cap** (`aoi.max_visible`).
**Snapshot**: an observer's full view. **Delta**: one tick's `appeared` / `changed` / `disappeared`.

## View fields
In a view record and in a delta's `changed` field set: `cell`, `facing`, `next`, `speed`, `display_key`, `hp`, `dead`, `mine`, `weapon`, `worn`, `statuses`, `outfit`, `stall`, `phase`.
`hp`: HP as a fraction 0–1 in steps of 0.01 (never 0 while alive, never 1 while hurt), only for entities that fight. `dead`: true while dead.
`mine`: a ground item only, true when this client may pick it up now. `weapon` (a "Weapon types" term) and `worn` (item ids with a worn visual, in
"Equipment slots" order): players only, what they hold and wear; a change sends both.
`statuses` (T-501): every entity's active statuses, each `{id, stacks, left_ms, debuff}` (`left_ms`: simulated ms left at the message's tick; `debuff` only when
true), sent when one starts, stacks, is refreshed or ends (the whole list; empty when none is left), never per tick; never a chance, a number or the applier. A ground item's record also has `quantity` (it never changes).
A player's record in a snapshot or an `appeared` entry also has `appearance` (T-705): `{gender, skin, face, hair, hair_color}`, ids from `appearance.yaml`; it is not a view field, a `changed` record never carries it.
`stall` (T-1024): a player with an open vending stall: its sign, a "Stall signs" term; left out of a record when it has none, and `null` in a change when it closed. Looks only.
`phase` (T-1046): a monster only: how many of its phases have begun in this fight (1 for the first), left out of a record while none has; a change sends the number (0: the fight started over). Never a threshold or how many are to come.
`outfit` (T-708): a player's shown outfits by slot, `{"head":"outfit.x"}` ("Outfit slots" terms to outfit ids), left out of a record when none shows; a change sends all of them (`{}`: none). Looks only.
A delta may also carry `hits` (this tick's attacks the client can see: `[attacker, target, amount, result]` with a "Hit results" term, and as a fifth element the
skill id when a skill's effects dealt it, T-1092: `[attacker, target, amount, result, "skill.x"]`; never for an auto-attack, a status tick, a redirected share or a
zone), `uses` (T-1092: skills used this tick that hit nothing, whose caster or target the client sees: `[caster, "skill", target|null, x, y]`, the target the
caster for a self skill and null for a ground skill, `x, y` the ground cell or the target's cell; never effects or numbers) and
`vitals` (the client's own `hp`, `max_hp`, `sp`, `max_sp`, when they changed; also in every snapshot).

## Movement reasons
In `MoveRejected`: `out_of_bounds`, `not_walkable`, `start_not_walkable`, `no_path`, `path_too_long`, `search_limit`, `no_speed`, `cannot_move`
In `MovementStopped`: `arrived`, `cancelled`, `warped`, `died`, `no_speed`, `cannot_move`
`cannot_move`: a status with `prevents_move`, or (T-1024) its own open vending stall, holds the entity (refused, not queued; a walker stops on the last cell it reached). `warped` also ends a walk that a
same-map warp (a knockback, a pull, a teleport) interrupted.

## Monster AI states
`idle`, `wander`, `chase`, `attack`, `return` (ARCHITECTURE §6.6)

## Aggro reasons
In `AggroGained`: `sighted`, `attacked`, `taunted` (T-1004: a `taunt` effect of the target landed), `threat` (the target's threat on the monster
grew above that of the one it was fighting), `taunt_ended` (a taunt ended and the monster went back to the target it had before it). The last three change
the target of a monster that already had one: no `AggroLost` comes with them, because the monster does not walk home
In `AggroLost`: `target_gone`, `leash`, `unreachable`

## Attack reasons
In `AttackRefused` and `AttackStopped`: `attacker_dead`, `target_dead`, `target_gone`, `out_of_range`, `no_line_of_sight`, `safe_zone`, `invalid_target`,
`unreachable`, `cancelled`, `overweight`, `cannot_attack` (ARCHITECTURE §6.7; `overweight`: the player carries at least `inventory.overweight_percent` of its
weight limit; `cannot_attack`: a status with `prevents_attack` holds it: a new attack is refused, a running auto-attack pauses)
On the wire in `rejected` (`intent` `attack`) and `attack_stopped`. The gateway also refuses an `attack` itself: `target_gone` for an id the client
does not see, `invalid_target` for itself or anything but a monster.

## Item reasons
In `ItemRefused` and on the wire in `rejected` (`intent` `pick_up`, `use_item`, `equip`, `unequip`, `drop_item`, `insert_card` or `refine`); nothing changed (ARCHITECTURE §6.8):
`item_gone`, `not_yours`, `unreachable`, `cancelled`, `too_heavy`, `inventory_full`, `not_usable`, `cooldown`, `not_equipment`,
`wrong_slot`, `level_too_low`, `wrong_job`, `not_equipped`, `item_equipped`, `invalid_quantity`, `not_a_card`, `card_does_not_fit`, `no_free_socket`,
`not_refinable`, `at_max_refine`, `missing_material`, `reset_in_combat`, `reset_dead`, `nothing_to_reset`, `service_required`,
`out_of_range`, `not_in_stock`, `quantity_limit`, `cannot_afford`, `not_sellable`, `currency_full`, `dead`, `pouch_full`, `stall_open`.
`stall_open` (T-1024): the character's vending stall is open, and while it is its whole bag is held: nothing is picked up, used, worn, taken off, dropped, socketed,
refined, bought from or sold to a shop (and no storage move or guild founding is taken) until the stall closes.
`pouch_full` (T-1023): the pick-up belongs in the risk mode's pouch (a monster's drop with a mode on, or pouch loot) and the pouch has no slot for another item;
it stays on the ground and never falls through to the bag.
Shops (T-603), for `intent` `shop_buy` and `shop_sell`: `service_required` (no `shop` service open), `out_of_range` (the shop's NPC is beyond `dialogue.talk_range` or gone), `dead`,
`not_in_stock` (the open shop does not sell the item), `invalid_quantity` (below 1, or more than the entry holds when selling), `quantity_limit` (more than `shop.max_buy_quantity`),
`cannot_afford` (the total is beyond the balance, or beyond the number range), `inventory_full` and `too_heavy` (the bag cannot take the purchase), `item_gone` (no such entry), `item_equipped`,
`not_sellable` (a quest item, or `sell_price` 0), `currency_full` (the proceeds would pass the number range). A refusal changes nothing: items and currency move together or not at all.
`service_required` (T-601): `refine` works only while an NPC's `refine` service is open and in reach, or one the player's own skill opened (T-1022) is (`dialogue.refine_needs_service`).
Reset items (T-503): `reset_in_combat` and `reset_dead` follow `progression.reset`; `nothing_to_reset` means no stat was raised (or no skill learned). All three leave the item in the bag.
`card_does_not_fit`: none of the card's `slots` is one of the equipment's. `no_free_socket`: its `card_slots` are full (or it has none).
`at_max_refine`: at `refine.yaml` `max_level`. `missing_material`: fewer carried units of the next step's material than its quantity.
`not_yours`: another player still has loot priority. (T-501 removed `unsupported_effect`: every effect type runs, and one that cannot run where it stands is a load error.)
`wrong_job`: the item's `job_ids` leave the job out, or the job's `weapon_types` leave the weapon's type out. `item_equipped`: worn items are not used or dropped.

## Weight states
`normal`, `burdened` (at `inventory.burdened_percent` of `weight_limit`: no natural regeneration), `overweight` (at `inventory.overweight_percent`: no attacks either).
In `inventory` and `inventory_changed` (`load`).

## Inventory changes
In `inventory_changed` `cause`: `picked_up`, `used`, `equipped`, `unequipped`, `dropped`, `weight` (only the weight limit or state changed),
`card_inserted`, `refined` (any refine attempt: the material is used up whatever the result), `exchanged` (a dialogue's `take_item` / `give_item` actions, T-601),
`quest` (a quest step's turn-in: its consumed items taken and its item and currency rewards given, one transaction, T-602),
`shop_buy` (items bought; the currency went down in the same change, T-603), `shop_sell` (items sold; the currency went up, T-603), `staff` (staff gave or took items or currency through the admin API, T-806), `reward` (T-1021: currency the world paid by itself: a cleared dungeon's `clear_reward`), `traded` (a trade swapped both offers: items and currency in one change on each side, T-903), `guild_founded` (founding a guild took its cost, `guild.found_cost`; the guild and the change land in one transaction, T-904), `guild_storage` (items or currency went into or out of the guild's storage; the storage's side lands in the same transaction, T-905), `storage` (items or currency went into or out of the account's personal storage, the same way, T-818), `skill_cost` (T-1009: a skill's `currency_cost` was taken when its cast ended; only `currency` changed).
`banked` (T-1023: items of the risk mode's pouch moved to the bag in a safe zone, one change for the whole bank),
`stall_fee` (T-1024: opening a vending stall took `vending.open_fee`; only the currency changed), `stall_sold` (a buyer took units of a listing out of the
seller's bag; the payment went to the stall's held proceeds, not to the bag), `stall_bought` (items bought from a player's stall; the currency went down in the
same change), `stall_collected` (a stall's held proceeds went into the bag; only the currency changed).

## Refine failures
What a failed refine does, per step of `refine.yaml` (`failure`): `keep` (the level stays), `down` (one level down, not below 0), `break` (the item is gone, with its cards).

## Refine results
In `ItemRefined` and the owner's `refine_result` (`result`): `success` (one level up), then the failure terms `keep`, `down`, `break`.

## Effect families (client, T-1092)
`strike`, `bolt`, `chain`, `burst`, `zone`, `aura`, `buff`, `debuff`, `heal`, `shield`, `control`, `summon`, `warp`, `displace`, `death` — the `family` of an effect
recipe (`fx` on a `vfx.*` manifest entry, THEMES.md §9, D-1091): how the effect moves and where it plays. Theme data, not content. Keys are named
`vfx.<skill|status>.<family>.<variant>` (`vfx.skill.bolt.fire`). Played by the client's effect batch since T-1092 batch a: `strike` (a blow on the target),
`bolt` (flies from the caster on the hit's swing and lands with it), `burst` (an area's edge grows to its real square, once per use; a small star on each body hit),
`heal` (hearts rise), `buff` (a ring at the feet, motifs rise), `debuff` (a blot over the head, drips sink to a splat), `death` (a soot puff, stars rise); since
batch b: `chain` (a zig-zag line from the caster to the target, then one hop per further hit, each from the target before, 0.12 s later and thinner), `displace`
(a line to the target, a loop of the motif round it, dust along the ground), `warp` (a swirl where its caster leaves and where it lands, a streak between when the
two are within 8 cells; a dash plays on its hit's swing), `summon` (a circle in the summoner's side colour, a column and a puff), `zone` (motifs drop onto a ground
zone's decal once, when it shows; never on the skill's hit or use), `aura` (its edge grows to the server's square at the bearer's feet; while the status lasts its
ring stays on the ground in the decal multimesh), and the starts of `control` (a ring tightens, three motifs circle over the head) and `shield` (a bubble grows round
the body); since batch c their lasting loops (below).
Lasting places (`lasting`): `head`, `body`, `ground` — where a status's look stays while it lasts. Batch b reads it for where a start plays (a control with `ground`, a
root, circles at the feet; a shield with `head`, a cheat-death ring, sits over the head); batch c loops it while the status lasts.
**Lasting look** (client, T-1092 batch c, D-1091 status rules 2, 3 and 6): the loop a status with a `lasting` recipe keeps on its bearer while it lasts, after its
start: a `control`'s three motifs circle over the head (0.6 turns a second; a root's coil at the feet), a `shield`'s faint bubble round the body (a cheat-death ring
over the head) with a glint every 2.5 s; an `aura`'s is its ring on the ground (batch b). **One per place:** at most one look over the head or round the body (a
control before a shield; of equals the first applied) and one at the feet per character. **The cap:** at most 8 on screen, the own character's first, then the
target's, the party's and the nearest (`LastingLooks`); a look kept off for under 1 s (the cap, the screen's edge) goes on where it was. Drawn in the one effect
batch. Aura rings are not under the cap (all shown), but a character whose feet a root holds shows no ring.
**One start per body** (T-1092 batch c, the rule for a skill's look and the status it gives): a skill's look of a status kind (`buff`, `debuff`, `heal`,
`control`, `shield`) on one body and a status's start on that body within 1 s of each other never both play when both say the same (both good: buff, heal,
shield; both bad: debuff, control); the first to come plays (on the wire the status comes first: it arrives with the delta, the skill's use a render delay later).
A heal on a body a foe's poison just started on plays. A look that shows an area's reach always plays; the status's lasting look, pips
and icons always show.
**Status pips** (T-1092 batch c, D-1091 status rule 4): the marks over every other character's head that replace T-501's single dot, one per kind of status it
has, in this order: `control` (a diamond, cream: its status's look is of the control family), `debuff` (a triangle pointing down, violet), `buff` (a triangle
pointing up, gold); a kind whose status stacks shows one pip per stack, up to 5; at most 7 over a head, every kind keeping one. Shape and colour, never colour alone.
**Reduced effects** (client, T-1092 batch c, D-1091 choice 7): the Options switch "Effects full / Effects reduced", kept in the device's preferences
(`reduced_effects`, off by default): reduced, only the own character's lasting looks and aura ring show and the ground zones' accents do not play (the decals
still show).
A look on this device only: it changes nothing the server decides.

## Effect motifs (client, T-1092)
`dot` (soft, no outline), `spark`, `star`, `heart`, `drop`, `chevron`, `flame`, `feather`, `swirl`, `ring`, `shard`, `bubble`, `coil`, `puff`, `slip` (blank),
`snowflake` — the 16 cells of the effect sprite sheet, in this order row by row (4 x 4 cells of 64 px, white with an outline in the theme's darkest colour, tinted by
each sprite's colour), named by a recipe's `motif`. Nothing readable on any of them (ADR-006 point 8).

## Hit results
In `DamageDealt` (and the wire's `hits`): `hit`, `crit`, `miss`, `status` (damage from a status's `on_tick`, e.g. poison: not an attack, so it always lands, never
crits and shows no swing; its source is the status's applier; the damage of an `on_struck` list too, its source the status's bearer; and the damage of a
ground zone's lists, T-1008, its source the zone's caster),
`immune` (T-1002: the hit landed on a target with an `immune` status; amount 0), `absorbed` (the hit landed and the target's statuses took all of its damage, by an
`absorb` pool or a full `redirect`; amount 0), `redirected` (the share of a hit on someone else that a `redirect` status sent to this target: not an attack on it, so
no swing; its source is the original attacker).
The amount is always the damage that reached the target's HP: a hit partly soaked or shared keeps its own result (`hit`, `crit`, `status`) with what got through, so a
client is never told the size of a pool or a share.

## Effect names (client)
Presentation hooks the client plays on combat events; theme data, not content. A manifest entry names the effect it plays with an `"effect"` field (`vfx.hit.normal` -> `effect.hit`, `vfx.hit.crit` -> `effect.crit`,
`vfx.death.generic` -> `effect.death`, `vfx.level_up` -> `effect.level_up`), so a theme re-skins an effect by tagging another key. A theme that leaves a name out, or
whose file is missing, falls down the chain `effect.level_up` -> `effect.crit` -> `effect.hit`, `effect.death` -> `effect.hit`, then shows nothing.
A model or animation-library entry may carry `impact_delay` (seconds from the start of the attack clip to the blow landing; the client default applies when absent).

## Render roles (client)
`toon`, `outline`, `environment` — what a theme manifest entry is for in the storybook toon look (ADR-003, T-222), named with a `"render"` field: `mat.toon` -> `toon`
(the cel-shaded material), `mat.outline` -> `outline` (the near-only outline overlay), `scene.environment` -> `environment` (sky, ambient, haze and key light).
`fx_sheet` (T-1092): the effect sprite sheet (`vfx.fx_sheet` -> `vfx/fx_sheet.png`, 256x256, drawn by `tools/themegen`), the one picture of every recipe effect.
Theme data, not content and not asset keys. A theme chain that leaves a role out draws that part as before T-222, with one warning. A vertex with colour alpha 0
is a glowing part, drawn unlit by the toon material.

## Map look (client, game theme)
T-1075 (D-1074 option B): terms of the game theme's map scenes (`themes/office/maps`, written by `tools/mapgen/office_maps.py`). Theme data, not content.
- **Look mask:** `maps/<map>.look.png`, RGBA8, 4 pixels a cell over the map, baked from the grid by the map writer and read once a pixel by both map shaders:
  R contact shadow on walkable floor next to anything blocked; G the cell's class (0 walkable, 0.5 blocked, 1 blocks the line of sight); B 1 either side of an edge
  between a wall and walkable floor (the cutaway rim); A wear and stains, stored from 0.25 (none) to 1.
- **Ground patterns** (`map_ground.gdshader`'s `pattern`): `0` soft tiles, `1` tiles with joints, `2` planks, `3` large slabs, `4` carpet speckle, `5` asphalt.
- **Cutaway top:** the top of whatever blocks the line of sight, drawn toward the map's dark tone with a light rim where it meets walkable floor; every top on a
  blocked cell is held darker than the walkable floor (`obstacle_max`).
- **Map look codes** (the merged mesh's vertex alpha, `merge_look.gd`'s `motion`): `0` glow, `0.25` blink (a glow that blinks), `0.5` sway (moves a little by its
  height), `0.75` plain (outside the map: drawn as it is, no cutaway or wear), `1` an ordinary surface. The toon material of other themes still reads only "below
  0.5 glows".
- **Walkable tones** (T-1075 batches 2-4): `metadata/walkable_tones` on a map scene's `Look` node, a `PackedColorArray` of the walkable floor's colours when that
  floor is drawn in the merged mesh over a ground plane far below it (the skywalk's deck, the rooftop's roof); the readability rule compares tops with these
  instead of the ground plane's tones. Generator and test data only: the client does not read it.
- **Map environment:** a `WorldEnvironment` with one key light inside a map scene; the client shows it instead of the theme's `scene.environment` while the map is shown.
- **Map prop markers** (T-1069): an empty `Node3D` under a map scene's `Props` node with the metadata `prop_asset_key = "model.prop.<name>"`
  (`MapPropMarker.MetaKey`). The client puts the key's model (its `Body_LOD0`; the far mesh is dropped) at the marker's transform when the map is shown; the key
  resolves through the theme chain like any model, so only the manifest maps it to a file (CLAUDE.md rule 3). A prop is look only: it stands on cells the
  scene's collision already blocks (`look.py` checks its footprint) and the grid never sees it. `validate` checks every marker of every map scene of the theme and
  `default` (`map.prop`: not a `model.prop.*` key, no manifest of the chain has it, or no model file that exists); the asset plan counts the marker as the key's use.

## Currency
Engine id `currency`; the display name is data (`currency_name` in `balance.yaml`, default "crowns"; in the display bundle since format 6).
The reward type is also `currency`. Per character, kept and saved with the bag (`InventoryState.Currency`) and sent as `currency` in `inventory` and
`inventory_changed` (T-602). Earned from quests; nothing spends it yet (shops are later).

Engine id `premium_currency` (T-1053, ADR-008 R9-R11): the **premium currency**, the account's own on every world. Display name `premium_currency_name` in `balance.yaml` (a placeholder,
"credits", until D-1052 names it). Bought at a store (paid) or earned (ads, the pass, staff); one balance shown, kept as paid and earned parts. It is not the bag's `currency`: it has
no item form, is never a reward type, bonus kind, formula variable, inventory change, shop price or drop, never enters a trade, stall, storage, guild storage, gift or any message that moves
`currency`, and never converts to or from it (R8). Every change is a row of the append-only premium ledger; the client is told the balance in `premium_balance` (display only).

## Premium ledger kinds
(T-1053, ADR-008 R13.) What a ledger row does: `grant` (currency added), `spend` (spent on a premium catalogue entry, in the transaction that delivered it), `revoke` (taken back: a
refund by its order id down to zero, or staff). Rows are never changed or deleted; a correction is a new row.

## Premium ledger reasons
(T-1053.) Why a ledger row was written, with the id that makes it unique (the same reason and id twice is one change; a purchase's id is unique per account): `store_order` (a store purchase,
id the store's order id: the only **paid** reason), `ad_reward` (id the ad network's callback id), `pass_reward` (the season pass), `staff_grant` and `staff_revoke` (id the admin request id),
`refund` (id the refunded order's id), `purchase` (a spend; id the client's request id). Grants other than `store_order` are **earned**. A spend takes earned currency first, then paid; a
revoke takes paid first, then earned (to confirm with T-1060's accounting questions).

## Premium outcomes
(T-1053.) What came of a premium currency change: `done`, `repeated` (the reason and id were seen before: the first row is the answer, nothing changed), `refused` (with a "Premium refusals" term).

## Premium refusals
(T-1053.) Why a premium change was refused (nothing changed or was written): `invalid_amount` (not 1 to 100,000,000), `invalid_id` (an empty, overlong or control-character id, or a reason the
change does not take), `id_conflict` (the id was used for another account or amount), `not_enough` (a spend or a staff revoke over the balance: it never goes below zero), `balance_full` (over
1,000,000,000), `unknown_order` (a refund of an order that granted nothing), `not_delivered` (what was bought could not be delivered; the spend was rolled back with it).

## Premium grant kinds
(T-1053, ADR-008 R15.) What a premium catalogue entry (`content/premium/`) may grant, an allow-list: `outfit` (`outfit_id`), `premium_currency` (`amount`), `item` (`item_id`, `count`) only
for an item with no equipment or card block, no effects, modifiers, card slots or refining, a `sell_price` of 0, `tradeable: false`, and no other source in the content (drop tables, quests and
requisitions, shops, rewards, dialogue). Anything else (pesos included) is a load error (`premium.invalid`). The account unlocks (R4) and the pass entitlement (R2) join with T-1058 and T-1056.

## Formula variables (whitelist)
Caster: `base_level`, `job_level`, all primary & derived stat ids, `weapon_atk`, `refine`
Target: `t_` prefix (e.g. `t_def`, `t_vit`, `t_level`)
Skill: `level` (skill level)
Situation (T-1001): `hp_percent` (the caster's HP as a percent of its maximum, 0 to 100), `t_hp_percent` (the target's), `distance` (cells between caster
and target, Chebyshev; 0 on the same cell or without a target), `carried_weight` (the weight the caster carries: a player's inventory weight, 0 for
everything else), `stacks` and `t_stacks` (T-1003: the caster's and the target's stacks of the status the effect names with `stacks_of`, read when the effect runs;
0 without the status, and always 0 where there is no `stacks_of`: auto-attacks, `apply_status`, `modify_stat`, a status's `absorb` and `redirect`).
Filled for effect formulas (`multiplier`, `ignore_def`, `leech_hp`, `leech_sp`, `amount`, `chance`, `duration_ms`, a `modify_stat` value, a status's `absorb` and `redirect`) and the combat formulas
(`physical_damage`, `magic_damage`, `hit_chance`, `crit_chance`, `combat.crit_multiplier`), for skills, consumables, statuses and auto-attacks. Anywhere
else (`sp_cost`, `cast_time_ms`, `cooldown_ms`, modifier values of jobs, items, cards and passives, `derived`) they are a load error. A status's
`on_tick` sees its applier's `hp_percent`, `carried_weight` and cell as they were when the status was applied, and its bearer's as they are now.
There is no `if`: a threshold is `clamp(ceil(20 - t_hp_percent), 0, 1)` (1 below 20%, else 0), so "double below 20% HP" is the multiplier
`1 + clamp(ceil(20 - t_hp_percent), 0, 1)`.
A `chain`'s `falloff` (T-1008) is filled like an effect formula, with the entity it jumps to as the target. A `zone`'s `duration_ms` is evaluated when the zone is
placed, with its caster and `level` only: a target or situation variable there is a load error.
Trigger (T-1006): `event_amount` (the damage of the event that fired the trigger: the HP the hit took; 0 for an event without damage) and `event_sp_cost` (the SP the
skill of a `skill_used` event cost; 0 otherwise). Valid in a trigger's `chance` and in the formulas of its effects only ("Triggers"); anywhere else, the lists of a
status that trigger applies included, they are a load error.
Party EXP share only (T-902, `formulas.yaml` `party_exp`, and nothing else in it): `exp` (the party's part of a kill's base or job EXP), `share_count` (how many members share it),
`level_spread` (the highest base level of those members minus the lowest).
Balance-only: `stat_value` (current value of the stat being raised) is valid only in `balance.yaml` `progression.stat_point_cost`; `progression.stat_points_per_base_level` may use only `base_level`, `progression.skill_points_per_job_level` only `job_level`.
Functions: `min`, `max`, `floor`, `ceil`, `round`, `clamp`, `pow`, `sqrt`

## Message types (wire protocol)
Every message is a JSON object whose `type` field is one of these (shapes in ARCHITECTURE §10; constants in `Game.Shared/Protocol`).
Client → server: `hello`, `move`, `stop`, `attack`, `stop_attack`, `respawn`, `ping`, `logout`, `pick_up`, `use_item`, `equip`, `unequip`, `drop_item`, `insert_card`, `refine`, `use_skill`, `learn_skill`, `change_job`, `raise_stat`, `talk`, `dialogue_choice`, `dialogue_close`, `abandon_quest`, `track_claim`, `shop_buy`, `shop_sell`, `start_autopilot`, `stop_autopilot`, `set_outfit`, `chat`, `block`, `unblock`, `report`, `party_invite`, `party_answer`, `party_leave`, `party_kick`, `party_lead`, `trade_ask`, `trade_answer`, `trade_offer`, `trade_currency`, `trade_lock`, `trade_unlock`, `trade_confirm`, `trade_cancel`, `guild_found`, `guild_invite`, `guild_answer`, `guild_leave`, `guild_kick`, `guild_rank`, `guild_ranks`, `guild_lead`, `guild_notice`, `guild_storage_open`, `guild_deposit`, `guild_withdraw`, `storage_deposit`, `storage_withdraw`, `duo_card`, `duo_discover`, `duo_ask`, `duo_answer`, `duo_break`, `duo_check_in`, `duo_teleport`, `duo_revive`
Server → client: `welcome`, `snapshot`, `delta`, `rejected`, `attack_stopped`, `exp`, `level_up`, `you_died`, `respawned`, `inventory`, `inventory_changed`, `refine_result`, `skills`, `stats`, `cooldown`, `dialogue`, `dialogue_ended`, `service_opened`, `shop`, `quest_log`, `quest`, `autopilot`, `wardrobe`, `announcement`, `events`, `track`, `chat_line`, `chat_refused`, `chat_state`, `chat_reported`, `party`, `party_members`, `party_invited`, `party_notice`, `party_refused`, `trade_asked`, `trade`, `trade_notice`, `trade_closed`, `trade_refused`, `guild`, `guild_invited`, `guild_news`, `guild_refused`, `guild_tags`, `guild_storage`, `storage`, `duo_profile`, `duo`, `duo_list`, `duo_asked`, `duo_notice`, `duo_refused`, `premium_balance` (T-1053), `content_changed` (T-801, development servers with `--hot-reload` only), `pong`, `bye`
Party (T-902): client → server `party_invite`, `party_answer`, `party_leave`, `party_kick`, `party_lead`; server → client `party`, `party_members`, `party_invited`, `party_notice`,
`party_refused`. Only to the members: `party`, `party_members`; only to the invited: `party_invited`; own only: `party_refused`.
Trade (T-903): client → server `trade_ask`, `trade_answer`, `trade_offer`, `trade_currency`, `trade_lock`, `trade_unlock`, `trade_confirm`, `trade_cancel`; server → client `trade_asked`,
`trade`, `trade_notice`, `trade_closed`, `trade_refused`. Only to the two sides: `trade`, `trade_closed`; only to the asked: `trade_asked`; own only: `trade_notice`, `trade_refused`.
Guild (T-904): client → server `guild_found`, `guild_invite`, `guild_answer`, `guild_leave`, `guild_kick`, `guild_rank`, `guild_ranks`, `guild_lead`, `guild_notice`; server → client `guild`,
`guild_invited`, `guild_news`, `guild_refused`, `guild_tags`. Only to the members: `guild`; only to the invited: `guild_invited`; own only: `guild_refused`; to every player on the map:
`guild_tags`. Storage (T-905): client → server `guild_storage_open`, `guild_deposit`, `guild_withdraw`; server → client, own only: `guild_storage`.
Personal storage (T-818): client → server `storage_deposit`, `storage_withdraw` (while a `storage` service is open); server → client, own only: `storage` (a refusal is a `rejected` with a
"Storage reasons" term).
Duo (T-1019): client → server `duo_card`, `duo_discover`, `duo_ask`, `duo_answer`, `duo_break`, `duo_check_in`, `duo_teleport`, `duo_revive`; server → client `duo_profile`, `duo`,
`duo_list`, `duo_asked`, `duo_notice`, `duo_refused`. Own only: `duo_profile`, `duo`, `duo_list`, `duo_refused`; only to the asked: `duo_asked`; to one or both of a bond: `duo_notice`.
Dungeon queue (T-1021): client → server `queue_join`, `queue_leave`, `queue_answer`, `queue_look`; server → client `queue`, `queue_match`, `queue_notice`, `queue_refused`. All
own only; `queue_match` goes to each member of a found group.
Premium currency (T-1053): server → client, own only: `premium_balance` (`balance`: the account's premium currency, display only), when a game starts and after every change. No client
message carries premium currency, an amount or a price.
Risk modes (T-1023): client → server `risk_toggle`; server → client `risk` (own only: the modes, the one that is on, the wait before the next switch, the pouch).
Vending stalls (T-1024): client → server `stall_open` (a sign and lines of `[entry, quantity, price]`), `stall_close`, `stall_view` (`target`), `stall_buy`
(`target`, the stall's `id`, `entry`, `quantity`: never a price); server → client `stall` (own only: the own stall, its held proceeds and the rules of opening one,
with every fresh view and after every change) and `stall_shown` (the asker only: another player's listings, never its proceeds). A refusal is a `rejected` with a
"Stall reasons" term. The data of `stall_open`, `stall_buy`, `stall` and `stall_shown` is under `stall`.
Channels (T-1025): client → server `channel_list` (no data) and `channel_switch` (`number`: the channel to stand on; never a cell or a map); server → client
`channels` (own only: under `channels`, the `map`, the `current` channel's number, the `capacity` of a channel, the `cooldown` in seconds until the next switch
when there is one, and a `list` of the open channels, each `n`, `players`, and when not zero `party` (how many other members of the reader's party are on it)
and `duo` (its duo partner is); with every fresh view of a channeled map, after a `channel_list` and with a refused switch). A refusal is a `rejected` with a
"Channel reasons" term.
Guild wars (T-1026): client → server `war_look` (no data), `war_signup`, `war_withdraw` and `war_join` (`war`: a `war.*`; never a team, a cell or a guild) and
`war_leave` (no data); server → client, all own only: `war` (under `war`: the reader's `guild` by name and whether it is its `leader`, and `wars`, each `id`,
`name`, `description`, `map` (the map's name), `phase` (a "War phases" term), `seconds` until the phase ends, `team_size`, `guilds`, `signed_up`, and the
guild's `match`: `opponent`, `team`, `own` and `other` (fighters inside), `inside`, `over`), `war_match` (under `war`, to a fighter inside: `id`, `team`,
`score` (team 1's and team 2's), `target`, `seconds` left, `points` (each `n`, `holder` (a team, 0: nobody), `contested`) and, only when somebody came or
went, `fighters` (each `e`, an entity id, and `t`, its team)), `war_result` (under `war`: `id`, `outcome` (a "War outcomes" term), `team`, `score`, `reward` (a
"War reward states" term), `currency`, `items`), `war_notice` (`notice`, a "War notices" term, with the `war` and a `name` when it is about one) and
`war_refused` (`intent`, `reason`, a "War reasons" term, `retry_after`).
Owner only (about the client's own character): `attack_stopped`, `exp`, `level_up`, `you_died`, `respawned`, `inventory`, `inventory_changed`, `refine_result`, `skills`, `stats`, `cooldown`, `dialogue`, `dialogue_ended`, `service_opened`, `shop`, `quest_log`, `quest`, `autopilot`, `wardrobe`, `track` (T-1016: the own daily tracks); and (T-901) `chat_refused`, `chat_state`, `chat_reported`. To every player on a map instance (T-1015): `events`, the live events that are on there. A `chat_line` goes to everyone the line reaches, its sender included.

## Bye reasons
In `bye` (the server's last message before it closes the connection): `timeout`, `bad_version`, `malformed`, `unknown_type`,
`oversize`, `before_hello`, `duplicate_hello`, `rate_limit`, `login_refused`, `server_full`, `too_slow`, `shutdown`, `server_error`, `update_required`,
`logout`, `replaced`, `resume_failed`, `load_failed`, `save_pending`, `save_lost`, `session_ended`, `kicked`, `banned`, `maintenance`, `wrong_world`.
`wrong_world` (T-819, ADR-004): the `hello` named the account's own character, but of another world than this server's; connect to that world's `address` (`GET /account/worlds`). The client
does not retry here.
`banned` (T-806): staff banned the account; a timed ban carries `retry_after` (seconds left), one without an end none; sent at `hello` and to a game the ban ends. `maintenance` (T-806): the server is in maintenance: a new login is refused at `hello`, and every game ends (saved) when the warning time is up.
`login_refused`: the dev login outside development or with a bad name, a session token that is unknown, expired or revoked, or a character that is not the account's
(T-701: one answer for all of them). `server_error` also ends a `hello` whose login the database could not answer.
`update_required`: the client's content hash differs from the server's, or it sent none outside development (ARCHITECTURE §5.4).
`logout`: the client sent `logout`; its character left the world at once. `replaced`: another connection resumed this character with its token, or its account logged in again (an account plays one character at a time, T-701), on this world or, at this world's next heartbeat, on another one (T-819).
The client reconnects after neither. `resume_failed`: the token in `hello` `resume` is unknown, already used, or its grace period is over
(the client goes to the login screen). `rate_limit` also ends a resume from an address that failed too many resumes (ARCHITECTURE §10).
`load_failed`: the character's saved state could not be read; nothing was created or changed. `save_pending`: its last save has not landed yet (bounded wait), or another live server holds it.
`save_lost`: the server can no longer save the character it plays (it is held elsewhere, or deleted), so the session ends and the character goes back to its last save. After these three the
client goes to the login screen and does not retry by itself (T-702, ARCHITECTURE §3 "Saving characters").
`session_ended`: the account session the character is played with was ended (signed out, pushed out by a newer sign-in, or a password change), so the character left the world and is saved. The client goes to the login screen (T-710).
`kicked`: staff ended the account's game through the admin API (T-804): every session of the account ended with it, and the character left the world, saved. The client says so and goes to the sign-in screen.
A `rejected` message carries a "Movement reasons" (`MoveRejected`) term for `move`, an "Attack reasons" term for `attack`, or an "Item reasons" term for an
item intent (`shop_buy` and `shop_sell` included), or an "Outfit reasons" term for `set_outfit`, instead; the session goes on.

## Account errors
The `error` of a refused account request (T-701, ARCHITECTURE §10 "Accounts"): `invalid_request`, `invalid_username`, `invalid_password`, `same_password`, `username_taken`,
`invalid_credentials`, `account_deleting`, `invalid_session`, `rate_limited`, `invalid_name`, `invalid_appearance`, `name_taken`, `no_free_slot`, `unknown_character`, `character_in_use`, `unavailable`, `account_banned`, `guild_storage_not_empty` (T-905: the character is the last member of a guild whose storage holds something; it cannot be deleted until the storage is empty), `unknown_world`, `world_closed`.
`unknown_world` (T-819): a creation names a world the world list does not know (404). `world_closed` (T-819): the world takes no new characters now (409); its characters still play. A
character request that names another world than the character's is `unknown_character`.
`account_banned` (T-806): staff banned the account; told only to someone who has its password, with `retry_after` (seconds until the ban ends; none when it has no end); never staff's reason.
Appearance refusals (T-705): an id is unknown, or a face or hairstyle is not the chosen gender's. `invalid_credentials` answers an unknown username and a wrong password alike, and a password change whose current password is wrong. `same_password` (T-710): a password change to the one the account has. `account_deleting` (T-703): the account waits to be erased, told only to someone who has its password; it comes with `erased_in` (seconds). `rate_limited` and `unavailable` come with `retry_after` (seconds).

## World statuses
A world's `status` in `GET /account/worlds` (T-819, ADR-004), from its row and `balance.yaml` `worlds`, in this order of precedence: `normal`, `busy`, `full`, `closed`, `offline`.
`offline`: stopped cleanly, or its row not written for `worlds.offline_after_ms` or longer. `closed`: running but closed to new logins (maintenance). `full`: its players (as the player limit
counts them: characters held, in their grace period too, and logins joining) at or above its player limit. `busy`: at or above `worlds.busy_percent` percent of the limit. `normal`: else.
Exact player counts are never sent.
The client (T-820) says them as Open, Busy, Full, Closed and Offline; a `closed` or `offline` world is listed on the server select but never entered, and no character is made or played there.

## World terms
**World**: what players call a **server** (ADR-004): one `Game.Server` process with its own maps and players, sharing the accounts database with the other worlds. **World id**: a slug of
`a-z`, `0-9` and `-`, at most 24 characters (`--world-id`; operations configuration, not a namespaced content id); `main` is the world of a process started without one, and the world of every
character, guild and personal storage from before T-819. **World name**: what players see, at most 20 characters (`--world-name`, else `balance.yaml` `worlds.default_name`).
**Server select**: the client's screen after sign-in and before the character list (T-820), where the player picks a world. **Public address**: the `ws://`/`wss://` address players connect to for that world (`--public-address`; `wss://` outside development). **Presence**: the world an account's newest game
began on (`account_presence`); every other world ends the account's game there at its next heartbeat. Content keys (`balance.yaml` `worlds`): `default_name` (1 to 20 characters),
`busy_percent` (1 to 99), `offline_after_ms` (2,000 to 600,000; `--world-heartbeat-ms` at most half of it).

## Track reasons
Why a `track_claim` was refused (T-1016, ARCHITECTURE §6.14); in `TrackRefused` and on the wire as `rejected` (`intent` `track_claim`); nothing changed:
`unknown_track`, `unknown_milestone` (no milestone at these points), `not_enough_points`, `already_claimed` (today), `no_voucher` (none held, or the track has none),
`no_missed_day` (nothing to catch up; today is never a missed day), `busy` (an earlier claim of the track is still being paid), `inventory_full`, `too_heavy` (the rewards
do not fit: the whole claim is refused).

## Track terms
(T-1016, ARCHITECTURE §6.14.) **Daily track**: a `track.*` definition (`content/tracks/`): `name`, `description`, `points_name` (the display name of its points), `entries`
(each a `quest_id` of a quest with `reset: daily` and the `points` it is worth, once a day), `milestones` (each `points`, an optional `name` and `rewards` of the "Reward types"
except `status`; no two at the same points, none above the entries' sum) and an optional `catch_up` (`voucher_name`, `vouchers_per_week`, `max_vouchers`). **Day's points**:
the sum of the entries completed in the current game day, at most the entries' sum (the **maximum**). **Milestone**: paid once a day, on a `track_claim`, when the day's points
reach it; what was reached and not claimed is gone at the daily reset. **Missed day**: the most recent past game day that ended with a milestone unclaimed (yesterday with no
points after two or more days away). **Voucher**: granted `vouchers_per_week` at a time when a new game week is first seen (once, however many weeks passed), never above
`max_vouchers`; using one fills the missed day to its maximum and pays every milestone that day had not claimed, each once, then the day is no longer missed. A voucher never
adds points to today. **Checklist**: the client's page for a track, opened from the quest log.

## Bonus kinds
The `kind` of a live event's `bonuses` entry (T-1015, ARCHITECTURE §6.13); `percent` is in percent points (20 is +20%), 1 to 1000:
`exp` (base EXP of a kill's share and of a quest's reward), `job_exp` (job EXP likewise), `currency` (the currency of a quest's reward; not a shop's prices),
`drop_rate` (the chance of every drop table entry, never above 1), `affinity` (T-1019: the affinity a duo bond gains from each earning, a shared kill or the check-in:
the points counted, plus `floor(points * percent / 100)`. The daily cap counts the points before the bonus, so the bonus is always on top; an earning of 1 point gains
nothing from a bonus below 100).
T-1021: the dungeon queue's short-role bonus is a bonus of the kinds `currency` and `drop_rate` for one character on one run. Its `currency` is added to the live
events' and the sum cut at `events.max_bonus_percent`; it raises the map's `clear_reward` and the currency of a quest turned in inside that instance. Its
`drop_rate` is what it adds under the same cap, as one more roll of the drop tables of every kill the carrier is credited with, at that percent of each chance,
owned by the carrier.
T-1023: a risk mode's bonuses are of the kinds `exp`, `job_exp` and `drop_rate` for the one character that has the mode on, while it is on (`currency` and
`affinity` are load errors there: nothing a monster gives is currency, so the pouch could not put it at risk, and affinity is a bond's). Each is added last, after
the live events' and a run bonus, and the sum is cut at `events.max_bonus_percent`. Its `drop_rate` joins the run bonus's extra roll (one roll for both); when any
of the roll is the mode's, what it drops is pouch loot ("Risk terms"). Drop tables have no rarity, so the bonus is on every entry.

## Live event terms
(T-1015, ARCHITECTURE §6.13.) **Live event**: an `event.*` definition (`content/events/`): `schedule_id` (the schedule it is on with), `name` and `description` (shown to players
while it is on), `bonuses` (each a "Bonus kinds" `kind` and a `percent`; no kind twice; may be empty), `start_announcement` and `end_announcement` (one line each, at most 80
characters; left out, nothing is said). It is **on** while its schedule is active. **Active bonuses**: what a tick system reads (`TickContext.Bonuses`): per kind, the percent of
every event that is on added up and cut at **the cap**, `balance.yaml` `events.max_bonus_percent` (0 to 1000; the C# default is 0, so no bonus counts until a game sets it; the
sample sets 100). An amount with a bonus is rounded down (7 at +20% is 8); with no event on every number is what it was. What is only *available* during an event (a quest, a
shop, a dialogue line) is not part of the definition: it is a dialogue choice with a `schedule_active` condition on the same schedule. **Event mark**: the client's HUD mark of
an event that is on (its first letter on a gold tile and the time it has left; up to three), from the `events` message; the client computes no bonus.

## Weekdays
The `weekdays` of a schedule window and the calendar's `week_starts` (T-1014), Monday first: `mon`, `tue`, `wed`, `thu`, `fri`, `sat`, `sun`.

## Schedule terms
(T-1014, ARCHITECTURE §6.12.) **Calendar**: the server's notion of real-world time, read in one time zone. Content keys (`balance.yaml` `calendar`): `timezone` (an IANA id such as
`Asia/Manila`, or `UTC`; the defaults are UTC, `00:00`, `mon`), `daily_reset` (a local time of day, `"HH:MM"`), `week_starts` (a "Weekdays" term), `check_interval_ms` (100 to 60,000: how often
the server looks at the wall clock). **Wall clock**: real-world time (`IWallClock`, milliseconds since the Unix epoch), as opposed to the tick's simulated time and the monotonic `IClock`.
**Schedule**: a `schedule.*` definition (`content/schedules/`), **active** while the local date and time match any of its **windows**. **Window**: a combination of optional parts that must all
match: `time` (`from`, `to`, each `"HH:MM"`; `from` included, `to` not; a `to` earlier than `from` runs past midnight), `weekdays`, `days_of_month` (1 to 31; a day the month lacks means its last
day, so `31` is every month's last day), `months` (1 to 12) and `dates` (`from`, `to`, each `"MM-DD"`, both included; a `to` earlier than `from` runs past the year's end). A window needs at
least one part. The date parts are about a local calendar day; with a `time` that runs past midnight they are about the day the range **began** on (the night of the 12th includes 02:00 on
the 13th). An optional `name` is for the client later; schedules are server only for now. **Game day**: a number that goes up by one at each `daily_reset` (the day number, days since
1970-01-01, of the local date whose reset began it): the key of what resets daily. **Game week**: a number that goes up by one with the daily reset of each `week_starts` weekday.
**Calendar view**: what a tick system reads (`TickContext.Calendar`): whether a schedule is active, the game day and week, as of the start of the tick.
**Scheduled NPC** (T-1017): an NPC whose definition has `schedule_id` (a `schedule.*`). Its placements stand on their cells only while the schedule is active: the NPC
is spawned and despawned on the tick after `ScheduleStarted` / `ScheduleEnded`, and when a map's NPCs are placed (boot, a hot reload) it is there or not by what the
calendar view says then; while the calendar is unknown it is not there. A dialogue or service open with it ends `npc_gone` when it goes. The client bundle lists no
placement of a scheduled NPC (a minimap would mark an empty cell); its name and model are there like any NPC's.
**Scheduled monster** (T-1018): a monster whose definition has `schedule_id`; its spawn entries are filled only while the schedule is active ("Monster phases", last part).

## Account terms
**Account**: who signs in (a username and a password). **Session token**: proves a sign-in to the account endpoints and in `hello`; stored on the server as its SHA-256.
**Resume token**: takes a character back after a drop; server memory only (ARCHITECTURE §10). **Character id**: a character's permanent id, a GUID; not the runtime
entity id. **Slot**: a character's place in its account, from 0 (`characters.max_slots` in `balance.yaml`).

## Wardrobe terms
(T-708, ARCHITECTURE §7.5.2.) **Outfit**: an `outfit.*` definition, looks only. **Owned**: in the character's wardrobe, each outfit once, saved with it. **Chosen**: what a slot shows of the owned outfits. **Hidden**: the switch that shows every
outfit as nothing, keeping the choices. **Shown**: the choices that stand (owned, known to the content, with a piece for the slot and the character's gender), unless hidden; what others see.
**Status outfit** (T-1017): `StatusDef.shown_outfit`, an `outfit.*` drawn on a player while the status lasts. In the slots it has a piece for (on the character's
gender) it shows in place of the character's own choice, whether or not the character owns it and even while its outfits are hidden; of two such statuses the one
applied later shows. It is worked out by the same shown rule and sent in the same `outfit` view field; the wardrobe (owned, chosen, hidden) is never changed, so
nothing of it is saved and the look ends with the status (its time, a death, a warp to another map, a logout). Looks only, like every outfit.

## Saving terms
(T-702, ARCHITECTURE §3 "Saving characters".) **Copy**: a character's whole state, taken on the tick thread. **Save**: a copy in the database, with a number that only goes up. **Claim**: which stay of a character may
save it; the newest. **Run**: one server start, numbered by the database. **Link**: one save must not land before another. **Landed**: in the database. **At risk**: nothing has landed for 30 s.
**Lost**: this server may not save the character any more. **Set aside**: kept, but not in use, because the content has no place for it. Set-aside kinds: `active_quest`, `completed_quest`, `unlocked_job`, `job`, `skill`.

## Staff roles
(T-804, ARCHITECTURE §12.2.) In the `X-Staff-Role` header of an admin request, lowest first; each may do what the ones before it may: `support`, `gm`, `admin`. From T-821 a role has a
**world scope**, in the `X-Staff-Worlds` header: `*` for every world, or world ids separated by `,` (at most 32, each once); left out, every world. A world-scoped role reaches only those worlds,
and never an account-wide command ("Admin scopes").

## Admin actions
What an admin command does; the `action` of its audit row (T-804, T-806): `kick`, `ban`, `unban`, `mute`, `unmute`, `give_item`, `remove_item`, `change_currency`, `unstick`, `announce`,
`start_maintenance`, `end_maintenance`, `open_request`, `complete_request`, `cancel_request`, `close_report` (T-901: staff handled a player's report of a chat line), and (T-821, a world's live
settings) `set_player_limit` (the player limit now; lowering it ends no game), `open_logins`, `close_logins` (new logins refused, those playing stay; maintenance is apart),
`open_new_characters`, `close_new_characters`, and (T-1050) `close_stall` (closes a character's open vending stall, its owner playing or away; nothing is deleted, the held proceeds go
to the owner), `move_character_channel` (moves a playing character to another channel of its map, by a player's own switch rules), and (T-1053, ADR-008 R14, account-wide) `premium_grant`
(gives an account premium currency, earned; `admin`), `premium_revoke` (takes it back, never more than the account holds; `gm`): each a premium ledger row and an audit row in one transaction,
the admin request id the ledger id.

## Admin target kinds
What an admin command or audit row is about: `account`, `character`, `request` (a support request's number, T-806), `server` (this server process; its id is `server`, T-806), `chat_report` (a chat report's number, T-901), `world` (a world's live settings; its id is the world id, T-821).

## Admin errors
The `error` of a refused admin request or command (T-804, docs/ADMIN_API.md): `invalid_request`, `unauthorized`, `invalid_staff`, `unknown_role`, `forbidden`, `reason_required`, `not_found`,
`unknown_target`, `rate_limited`, `timeout`, `unavailable`, and (T-806) `already_banned`, `not_banned`, `already_muted`, `not_muted`, `character_busy` (a server holds the character but this one's world
does not have it), `never_saved`, `unknown_item`, `item_gone`, `not_enough`, `inventory_full`, `currency_limit`, `maintenance_on`, `maintenance_off`, `request_closed`, `account_deleting`, (T-901) `report_closed`, and (T-821) `out_of_scope` (the staff member's world scope does not reach the world answering, the target
character's world, an account that does not play here, or an account-wide command or read), and (T-824) `row_lost` (`open_logins` on a process whose world row another process took: it takes no
new login again), and (T-1050) `not_in_world` (the character is not in the world answering now), `no_stall` (it has no open stall), and a channel move's refusals with the words of
the "Channel reasons" terms of the same names: `not_channeled`, `unknown_channel`, `same_channel`, `channel_full`, `dead`, `in_combat`, `trading`, `stall_open`, `on_cooldown`.
`rate_limited` comes with a `Retry-After` header. A refused command changed nothing and wrote no audit row.

## Admin scopes
(T-821, ADR-004 point 9.) Which world scope an admin command needs: the `scope` of each command in `GET /admin/v1/commands`. `world`: a role scoped to some worlds may run it on one of them;
`every_world`: account-wide (bans, mutes, the deletion and export queue, chat reports), so only a role on every world may.

## Admin outcomes
The `outcome` of an admin command: `done` (made and audited), `accepted` (audited; the world applies it on a coming tick), `refused` (with an "Admin errors" term).

## Sanction kinds
An account restriction (T-806, `account_sanctions`): `ban` (no sign-in and no game; timed or without an end), `mute` (no speaking; always timed: the check chat calls, T-901).

## Support request kinds
A request that came in through support (T-806, `support_requests`): `deletion` (completing it starts T-703's erasure wait), `export` (completing it answers with the account's data as JSON).

## Support request statuses
`open`, `done`, `cancelled`.

## Announcement kinds
The `kind` of an `announcement` (T-806): `staff` (staff's words in `text`, at most 80 characters), `maintenance` (every game here ends, saved, in `in` seconds),
`event` (T-1015: a live event started or ended; the event's own `start_announcement` or `end_announcement` in `text`, at most 80 characters).

## Chat channels
Where a chat line goes (T-901, ARCHITECTURE §10 "Chat"): `map` (every playing character on the sender's map instance), `whisper` (one playing character, named by the sender), `party` (T-902: the
members of the sender's party who play now; registered by the party service through the seam), `guild` (T-904: the members of the sender's guild who play on this server process; registered by
the guild service through the seam), `system` (the server's own
lines: no player sends on it; the client lists staff's announcements under it). A channel whose members something else supplies (a party, T-902; a guild, T-904) is one more term here and
one `IChannelMembers` registered with the chat service; chat does not change.

## Chat reasons
The `reason` of a `chat_refused` (T-901): `muted` (with `retry_after`, seconds left), `rate_limited` (with `retry_after`), `not_online` (nobody of that name plays now, or the one named blocks
the sender: the same answer, so a block does not show), `invalid_target` (oneself), `empty`, `too_long`, `invalid_channel`, `unavailable` (the database is away, or a dev login, which has no
account), `unknown_character`, `already_blocked`, `not_blocked`, `block_limit`, `unknown_line` (a report of a line that did not reach the reporter, is its own, or is no longer kept),
`already_reported`.

## Chat report statuses
`open`, `closed` (`chat_reports.status`, T-901).

## Chat terms
(T-901.) **Line**: what one player said once, cleaned by the server, with a number the server gives it (`line`). **Block**: an account no longer hears a character (`chat_blocks`). **Report**:
a player's report of a line it received; the server stores its own copy of the line (`chat_reports`). **Recent lines**: the lines kept in server memory for a while so they can be reported.

## Party reasons
The `reason` of a `party_refused` (T-902, ARCHITECTURE §6.9): `not_online` (nobody of that name plays now, a tapped player is not on the inviter's map, or the invited blocks the inviter: the
same answer, so a block does not show; for `party_lead`, the member is away), `invalid_target` (oneself), `full` (`party.max_members`), `already_in_party`, `invite_pending` (the invited has an
invite it has not answered), `not_leader` (only the leader invites, kicks and hands over), `not_in_party`, `no_invite` (nothing to answer: none came, it expired, or its inviter left),
`rate_limited` (with `retry_after`).

## Party notices
The `notice` of a `party_notice` (T-902): `invite_sent`, `declined`, `expired`, `joined`, `left` (by itself, or at the end of its grace period), `kicked`, `leader` (a new leader),
`disbanded` (one member was left, so the party ended).

## Party terms
(T-902.) **Party**: up to `party.max_members` characters that share kills and a chat channel; it lives in one server process's memory and is never stored. **Leader**: the member who invites,
kicks and hands over; when it leaves, the earliest-joined member who plays now. **Invite**: one pending question to one character, ending after `party.invite_timeout_ms`. **Away**: a member in
its disconnect grace period; still a member until the grace period ends. **Sharing a kill**: the members alive, on the kill's map instance and within `party.exp_range` of the death cell, whose
base levels differ by at most `party.exp_level_gap`. **Members' state**: the others' HP and SP (whole percent), map and cell, sent to members only.

## Duo reasons
The `reason` of a `duo_refused` (T-1019, ARCHITECTURE §6.16): `not_online` (nobody of that name plays now, or either of the two blocks the other: the same answer, so a
block does not show), `invalid_target` (oneself), `already_bonded` (this character or the one asked has a bond), `ask_pending` (the one asked has an ask to answer, or
this character's own ask still waits), `no_ask` (nothing to answer: none came, it expired, its asker left, or a block was made since), `cooldown` (a bond of either
was broken less than `duo.rebond_cooldown_ms` ago; `retry_after` for one's own wait), `not_bonded`, `invalid_card` (an option the content does not list, a tag twice,
more tags than `duo.max_tags`), `locked` (the bond's level has not unlocked it), `partner_away` (the partner does not play now), `too_far` (on another map, or farther
than `duo.range` for the check-in, the revive skill's range for the revive), `dead` (this character is dead; for the check-in, either is), `not_dead` (the partner is
alive: nobody to revive), `in_combat` (the teleport, within `regen.out_of_combat_delay_ms` of dealing or taking damage), `unreached_map` (the teleport: the partner is on
a map this character has never been on), `instance` (T-1020, the teleport: the partner is inside a private instance this character is not in; nobody teleports into
one, from outside or from another instance: walk in through its door. Inside one instance the two teleport as on any map), `already_there` (the teleport: the two stand on one cell), `on_cooldown` (the teleport or the revive; `retry_after`),
`rate_limited` (with `retry_after`), `unavailable` (the database did not answer, the tick's queue was full, or a dev login on a server with a database).

## Duo notices
The `notice` of a `duo_notice` (T-1019): `ask_sent`, `declined`, `expired` (to both), `bonded` (to both, with the other's name), `broken` (to both, with the other's name;
also when the other's character was deleted or its account erased), `checked_in` (to both for the day's first, to the one who pressed for a later one), `level_up` (to
both; the name is the level's), `card_saved`.

## Duo unlocks
The `kind` of an entry of the `duo` message's `unlocks` (T-1019), each at the bond level `balance.yaml` `duo` gives it: `exp_status` (`duo.exp_status`: a status held on
both while they are near each other), `teleport` (`duo.teleport`: to the partner's cell), `revive` (`duo.revive`: a skill's effects on the dead partner). Nothing else is
ever unlocked or shared: no storage, no items, no gear.

## Duo terms
(T-1019.) **Profile card**: what a character says about itself to those looking for a duo: one playstyle, one shift, one voice chat answer, up to `duo.max_tags`
department tags and the **Looking for Duo** flag; every value is an option id of `balance.yaml` `duo`, never typed text. **Discover list**: the characters playing on
this world's server that are looking, have no bond, and neither block the asker nor are blocked by it. **Ask**: one pending question to one character, ending after
`duo.ask_timeout_ms`. **Bond**: two characters of one world who accepted each other; one per character; stored. **Affinity**: the bond's points, from kills the two
shared and the daily check-in. **Daily cap**: `duo.affinity.daily_cap` points a game day (before any bonus), starting again at the calendar's daily reset. **Level**: the
highest entry of `duo.levels` whose `affinity` the bond has reached (level 1 at 0); affinity stops at the last level's start. **Near each other**: both alive, on one map
instance, within `duo.range` cells (Chebyshev). **Sharing a kill**: either has kill credit and both are near the death cell. **Check-in**: either taps it while the two
are near each other; the day's first gives `duo.affinity.check_in`. **Break Bond**: either ends the bond at once; affinity is gone, nothing else changes, and both wait
`duo.rebond_cooldown_ms` before a new one. **Reached map**: a map the character has stood on (saved with it); the teleport goes only to those.

## Trade reasons
The `reason` of a `trade_refused` (T-903, ARCHITECTURE §6.10); nothing changed: `not_online` (the asked character does not play now or is not on the asker's map instance, or its account
blocks the asker: the same answer, so a block does not show), `invalid_target` (oneself, or not a player), `busy` (in a trade, or with an ask under way), `too_far` (more than `trade.range`
cells apart), `dead`, `ask_pending` (the asker already waits for an answer), `no_ask` (nothing to answer), `rate_limited` (with `retry_after`), `not_trading`, `not_tradeable` (the item's
`tradeable: false`), `item_gone`, `item_equipped`, `invalid_quantity` (units or currency below 0 or above what is carried), `offer_full` (`trade.max_entries`), `not_locked` (a confirm before
both locked), `stale` (a confirm of a version the trade is no longer at), `swapping` (both confirmed: the swap is under way), `cannot_trade` (a saved character and a development login).

## Trade notices
The `notice` of a `trade_notice` (T-903): `ask_sent` (to the asker), `declined` (to the asker), `expired` (no answer in time, the asker withdrew or went away; to both).

## Trade ends
The `reason` of a `trade_closed` (T-903); only `done` moved anything: `done`, `cancelled`, `too_far`, `dead`, `left_map` (a warp), `disconnected` (the connection dropped, or another session
took the character over), `left` (left the world: logout, server stop, staff), and at the swap, about the side `own` names: `too_heavy`, `inventory_full`, `currency_full`, `offer_changed` (it
no longer carried exactly what it offered).

## Trade terms
(T-903.) **Ask**: one pending question from one player to another on the same map instance, ending after `trade.ask_timeout_ms`. **Offer**: one side's entries (whole, or part of a stack;
at most `trade.max_entries`) and currency, each entry kept exactly as it was offered. **Lock**: a side says its offer is final; any change to either offer unlocks both. **Version**: the
trade's change counter; a **confirm** names the version whose two locked offers it accepts. **Swap**: when both confirmed the same version, the inventory moves both offers in one step, all or
nothing; whole entries keep their ids, a part of a stack becomes a new entry. **Tradeable**: an item field (default true); `false` keeps it with its owner.

## Guild permissions
What a guild rank may do (T-904, ARCHITECTURE §6.11): `invite` (invite characters), `kick` (take out a member of a lower rank), `edit_notice` (write the notice), `set_rank` (give a member of
a lower rank another rank, also below one's own); T-905: `storage_deposit` (put items and currency into the guild's storage), `storage_items` (take items out), `storage_currency` (take
currency out), `storage_log` (read the storage's log). The leader's rank holds every one; naming and ordering the ranks (`guild_ranks`) and handing the leader rank over (`guild_lead`) are the
leader's alone. Nobody acts on a member of the same or a higher rank.

## Guild reasons
The `reason` of a `guild_refused` (T-904): `not_online` (nobody of that name plays on this server process, a tapped player is not on the inviter's map, or the invited blocks the inviter: the same
answer, as for a party), `invalid_target` (oneself, or not a member), `invalid_name` (the naming rules), `name_taken` (letter case does not count), `invalid_emblem` (not one of `guild.emblems`),
`already_in_guild` (one guild per character), `not_in_guild`, `invite_pending`, `no_invite` (nothing to answer: none came, it expired, or the inviter may no longer invite), `full`
(`guild.max_members`), `not_allowed` (the rank lacks the permission, or the act is the leader's), `rank_too_high` (the member's rank, or the rank asked for, is the actor's own or above),
`invalid_ranks` (a rank list the rules refuse), `too_long` (the notice, `--guild-notice-length`), `cannot_afford` (the founding cost), `busy` (a founding of this character is under way),
`rate_limited` (with `retry_after`), `unavailable` (a dev login, or a database that does not answer); T-905's storage: `item_gone` (the entry is not there, or not in that quantity; too little
currency), `item_equipped` (worn items stay in the bag), `not_tradeable` (content's `tradeable: false`), `storage_full` (`guild.storage.max_entries` places, or `max_currency`), `inventory_full`,
`too_heavy`, `currency_full` (the bag's side of a withdrawal), `storage_not_empty` (the last member cannot leave while the storage holds anything).

## Guild storage moves
What a guild storage log line records (T-905, ARCHITECTURE §6.11): `deposit` (into the storage), `withdraw` (out of it). A personal storage's move under way (T-818) is marked with the same two
words.

## Storage reasons
The `reason` of a `rejected` for `storage_deposit` / `storage_withdraw` (T-818, ARCHITECTURE §6.8.1). The bag's side is guild storage's rules, so those terms are the same words as "Guild reasons":
`service_required` (no `storage` service open), `out_of_range` (its NPC is beyond `dialogue.talk_range`), `item_gone` (the entry is not there, or not in that quantity; too little currency: in
the bag for a deposit, in the storage for a withdrawal), `item_equipped` (worn items stay in the bag), `not_tradeable` (content's `tradeable: false`: bound to its character, it cannot go into an
account's storage), `storage_full` (`storage.max_entries` places, or `storage.max_currency`), `inventory_full`, `too_heavy`, `currency_full` (the bag's side of a withdrawal), `rate_limited`,
`unavailable` (a dev login, a database that does not answer, or a tick or save that never came: nothing moved).

## Storage terms
(T-818.) **Personal storage**: the account's entries and currency kept at a storage NPC (`balance.yaml` `storage`), one for all its characters; never limited by weight, only by entries and
currency. **Storage NPC**: an NPC whose dialogue opens the `storage` service. **Open fee**: `storage.open_fee`, taken with the choice that opens it. **Head row**: the account's one row of
`account_storage` with its currency, which every hold locks first. A **hold** is guild storage's (below): a move under way, made in the database before the tick moves the bag's side.

## Guild news
The `news` of a `guild_news` (T-904): `invite_sent`, `declined`, `expired`, `founded`, `joined`, `left`, `kicked`, `rank` (a member has another rank), `leader` (a new leader), `ranks` (the
leader renamed or reordered the ranks), `notice` (the notice changed), `disbanded` (the last member left).

## Guild terms
(T-904.) **Guild**: a named group of characters stored in the database (`guilds`), with an **emblem** (an asset key of the theme, `guild.emblems`; never uploaded), a **notice** (one text,
cleaned like a chat line, at most `--guild-notice-length`), ranks and members; it holds on every server process that shares the database. **Rank**: a place from 0 (the **leader**'s) down,
with a name and "Guild permissions"; a new member joins at the last. **Member number**: a member's id in the protocol (`member`), never the character's permanent id. **Founding**: the name is
reserved, the tick takes `guild.found_cost` and the founder's next save founds the guild in the same transaction (a **reservation** whose save never lands is dropped). **Successor**: when the
leader goes, the member of the highest rank, the earliest to join among equals; with nobody left the guild is **disbanded** and its name is free. **Tag**: a guild member's emblem shown where its
name shows (`guild_tags`). **Online**: playing on this server process (v1). **Storage** (T-905): the guild's shared entries and currency (`guild.storage`). **Storage lease** (T-810): the
time after `guild_storage_open` during which this server process sends that member the storage's changes. **Hold**: a move under way, made in
the database before the tick moves the bag's side and settled by the character's save that has it (undone when that save never lands). **Storage log**: the landed moves, by character id.

## Admin terms
(T-804, ARCHITECTURE §12.) **Admin API**: the server's private HTTP listener for staff tooling, on its own port. **Service credential**: the secret that proves a request comes from the panel.
**Staff member**: who the panel says makes the request (id, display name, role). **Admin command**: a write through the admin API, checked against the role table and the game like an intent.
**Admin step**: the part of a command that runs on an instance's tick (`AdminIntent`). **Audit row**: one append-only record of an admin change (staff, role, action, target, before, after,
reason, time, request id). **Reason**: the staff member's own words for a write; required.
(T-806.) **Ban** / **mute**: an account restriction the database holds, so every server process enforces it. **Ban watch**: each server's look, every 10 s, for banned accounts playing on it. **Staff note**: the audit row of a
staff change to a character in the world, written in the transaction of the save that first has the change. **`source = admin`**: an item entry whose permanent id is in `admin_items`. **Offline change**: a support fix
to a character no server holds, made in the database under T-702's claim rules. **Maintenance mode**: no new logins on this server, a warning, then every game ends. **Support queue**: deletion and data-export requests that came in through support.

## Entity kinds
In a view record's `kind`: `player`, `monster`, `npc`, `item` (a ground item a monster dropped, `EntityKind.Item`; its `display_key` is the item id).
