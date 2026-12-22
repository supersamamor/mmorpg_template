# Content

Game definitions as YAML. The engine is generic; replacing this folder (and `themes/<name>`) makes a
different game. This starter set ("Sinag Central": on this branch the display names are the office setting of [ADR-005](../docs/decisions/ADR-005-corporate-parody.md); the ids keep the template's names) is small on purpose: it is the fixture for the loader,
validator, formula and combat tests, and the reference for new content. All names are original.

Read [`docs/VOCABULARY.md`](../docs/VOCABULARY.md) for ids, enums and formula variables, and
[`docs/ARCHITECTURE.md`](../docs/ARCHITECTURE.md) §5 for how content is loaded and validated.

## Layout

| Path | Schema | Holds |
|------|--------|-------|
| `jobs/` | `job.schema.json` | `job.*` — skill tree, bonuses, change requirements |
| `skills/` | `skill.schema.json` | `skill.*` — active and passive skills (including monster skills) |
| `items/` | `item.schema.json` | `item.*` — consumables, equipment, cards, materials, quest items |
| `monsters/` | `monster.schema.json` | `monster.*` — stats, AI, drop table links |
| `statuses/` | `status.schema.json` | `status.*` — buffs and debuffs; `shown_outfit` (T-1017) draws an `outfit.*` on the bearer while it lasts, looks only |
| `quests/` | `quest.schema.json` | `quest.*` — prerequisites, steps, rewards |
| `npcs/` | `npc.schema.json` | `npc.*`; with `schedule_id` (T-1017) the NPC stands on its map only while that `schedule.*` is active |
| `dialogue/` | `dialogue.schema.json` | `dialogue.*` — node graphs; a node's `min_ms` (T-1017) is a wait before its choices or its continue are taken |
| `outfits/` | `outfit.schema.json` | `outfit.*` — what a character can show in place of its gear (T-708). Looks only: no stats, effects, requirements, prices or drops |
| `schedules/` | `schedule.schema.json` | `schedule.*` — when something is on, by the server's calendar (T-1014): `windows` of local time, weekdays, days of the month, months and day-of-year ranges, in the time zone of `balance.yaml` `calendar`. Server only |
| `events/` | `event.schema.json` | `event.*` — live events (T-1015): bonuses (`exp`, `job_exp`, `currency`, `drop_rate`, `affinity`, in percent) and announcements while a `schedule.*` is active; the sum per kind is cut at `balance.yaml` `events.max_bonus_percent`. Server only: a client is told the name and description of what is on |
| `risk_modes/` | `risk_mode.schema.json` | `risk_mode.*` — risk modes (T-1023): a toggle with `bonuses` (`exp`, `job_exp`, `drop_rate`, in percent, under `events.max_bonus_percent` with everything else), a `status_id` that grows a stack every `status_interval_seconds`, a pouch of `pouch_slots` items that is banked in a safe zone and lost on death, and a `toggle_cooldown_seconds`. Server only: a client is told the names and texts |
| `wars/` | `war.schema.json` | `war.*` — guild wars (T-1026, ADR-007): a `schedule_id` whose start opens the sign-up, a `map_id` (a map with `instance: war` and `hostility: teams`), `team_size` (twice it must fit `aoi.max_visible` and the map's `max_players`), `signup_seconds`, `match_seconds`, `score_to_win`, `capture_score_per_second`, `respawn_seconds`, `respawn_protection_seconds` with `protection_status_id`, `min_fighters` with `low_turnout_reward_percent`, and `rewards` (`winner`, `loser`: `currency` and `item` rewards only). Server only: a client is told names, times, scores and its own reward |
| `tracks/` | `track.schema.json` | `track.*` — daily tracks (T-1016): `entries` (a quest with `reset: daily` and the points it is worth that day), `milestones` (points and `rewards`, claimed once a day) and `catch_up` (vouchers a week and the most held). The day and the week are the calendar's (`balance.yaml` `calendar`). Server only: the owner is sent names, today's numbers and marks in the `track` message |
| `drops/` | `drop_table.schema.json` | `drop.*` |
| `maps/` | `map.schema.json`, `map-grid.schema.json` | `map.*` metadata, plus the logic grid `<name>.grid.json` named by its `grid_file` (format: ARCHITECTURE §5.3). Exported from the map's authoring scene: [docs/MAP_AUTHORING.md](../docs/MAP_AUTHORING.md). `safe_zone_monsters: slay` (T-1017, default `ignore`) kills a monster that enters a safe zone of the map, credited to no one; `safe_zone_guard_npc_id` names the NPC shown dealing with it |
| `formulas.yaml` | `formula_set.schema.json` | derived stats, damage, hit and crit formulas |
| `balance.yaml` | `balance.schema.json` | stat point awards and cost, stat range, damage and chance clamps |
| `appearance.yaml` | `appearance.schema.json` | character-creation options: per gender (`male`, `female`) the body, faces and hairstyles; shared skin-tone and hair-colour palettes; defaults. Cosmetic only |
| `refine.yaml` | `refine.schema.json` | refining: `max_level` and one step per level (`success_percent`, `material_item_id`, `material_quantity`, `failure`: `keep`, `down` or `break`). Shown to players before they refine |
| `elements.yaml` | `element_table.schema.json` | attacker element × defender element multipliers |
| `exp_tables.yaml` | `exp_table.schema.json` | `exp.*` — base and job level curves |

## Conventions

- **One definition per file**, named after the id without its prefix: `item.iron_blade` is
  `items/iron_blade.yaml`. The exception is `exp_tables.yaml`, a multi-document file (`---`) because the
  schema describes a single table.
- Every file starts with `# yaml-language-server: $schema=...` pointing at the schema in `/schemas`
  (`../../schemas/...` from a subfolder, `../schemas/...` from the content root). Schemas are generated
  from the C# records; never edit them by hand.
- Ids are `prefix.lowercase_name`. Every id you reference must exist, and every asset key must exist in
  `themes/<theme>/asset-manifest.json`. Content never contains file paths.
- Anything that is a formula in the schema (`sp_cost`, `multiplier`, `amount`, modifier `value`, ...) is a
  string expression over whitelisted variables, so write numbers there as quoted strings (`"0"`) or as an
  expression (`6 + level * 2`).
- No game content in code and no balance math outside `formulas.yaml` and the data files.
- `exp_tables.yaml` is generated from the expression in the comment above each table; change the
  expression, regenerate, and do not hand-edit the numbers.
- Run `dotnet run --project src/Game.Tools -- validate` after any change.

## Map grids from ASCII (old stopgap)

Maps come from authored scenes now ([docs/MAP_AUTHORING.md](../docs/MAP_AUTHORING.md)). The old command remains for test grids; `validate` fails on a real map's grid written with it, because it has no scene hash:

```bash
dotnet run --project src/Game.Tools -- grid from-ascii in.txt out.grid.json
```

The `.txt` file has header lines, a line `---`, then one text row per grid row (all rows the same length, north row first):

| Character | Cell |
|-----------|------|
| `.` | walkable |
| `#` | blocks walking and line of sight (wall, fence, rock) |
| `~` | blocks walking only (water) |

| Header line | Meaning |
|-------------|---------|
| `map: map.x` | required; the map id |
| `scene_hash: abc` | optional |
| `spawn: monster.x  x y w h  count  respawn_seconds` | monster spawn area |
| `warp: x y  map.target  target_x target_y` | warp |
| `npc: npc.x  x y  facing` | NPC placement |
| `zone: kind  x y w h` | rule zone (`safe`, `pvp`) |

Lines starting with `//` are comments.

## Sounds

Sounds are asset keys, all optional: `sounds: { aggro, hit, die }` on monsters, `use_sfx` / `equip_sfx` on items, `ambience_asset_key` on maps (`music_asset_key` and a
skill's `sfx_asset_key` already existed). Leave one out and the theme's `audio.defaults` supplies it; the files, variations, volume and pitch live in
`themes/<name>/asset-manifest.json` (ARCHITECTURE §7.8 and §8).

## Client bundle

`dotnet run --project src/Game.Tools -- export-client [out.json]` writes the display-only bundle the app packs, plus its content hash (default `build/client-content.json`, gitignored; `--check <file>` tests that a file is current). What is in it: ARCHITECTURE §5.4.
