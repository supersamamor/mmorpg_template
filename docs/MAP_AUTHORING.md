# Making a map

A map is built as a 3D scene in the Godot editor and exported to a logic grid the server reads. What each part is: [ARCHITECTURE §5.3](ARCHITECTURE.md). Height is for looking at only (§4).

## Two scene files

| File | Holds | In the app? |
|------|-------|-------------|
| `themes/<theme>/maps/<name>.tscn` | What you see, and the collision shapes | Yes |
| `themes/<theme>/maps/<name>.authoring.tscn` | The size, the slope limit, painted cells and marker nodes, with the first file instanced inside it | **Never** (the export presets exclude it): it names spawns, and the client must not get those (hard rule 11) |

## From nothing to a playable map

1. **Run the setup once per checkout:** `.\client\mount-themes.ps1`, then `dotnet build client/GameClient.csproj`. Open `client/project.godot`. The **Map** dock is on the right.
2. **Build the look and the ground.** Make a new 3D scene, save it as `res://themes/default/maps/<name>.tscn`. 1 world unit is 1 cell; cell `(x, y)` covers `x..x+1`, `z = y..y+1`, and `(0, 0)` is the north-west corner, so the map lies on the positive X and Z side of the origin.
   - The ground needs collision: a `StaticBody3D` with `CollisionShape3D` children. A cell with nothing under it is not walkable.
   - A body with metadata `map_walkable = false` is not walkable (water). Add `map_blocks_los = true` if it also blocks line of sight (walls, rocks). The flat top of a wall is otherwise walkable.
   - Meshes without collision (decoration) do not affect the grid at all, and changing them never needs a new export.
3. **Create the authoring scene.** With that scene open, set the size in the Map dock and press **Create authoring scene from this scene**. It opens `<name>.authoring.tscn`; the slope limit starts at the plugin's `default_slope_limit_degrees` (`client/addons/map_authoring/config.json`) and stays in the scene as `map_slope_limit_degrees`.
4. **Press Bake.** The overlay shows each cell: green walkable, red blocked, purple blocks line of sight. A yellow dot marks a painted cell.
5. **Paint what the bake gets wrong.** Pick a brush and drag with the left mouse in the 3D view: force walkable, force blocked, blocks line of sight, line of sight open, or clear. Set the brush back to **Off** to select nodes again. Paint is saved in the scene (`map_overrides`), so a new bake keeps it. Undo works.
6. **Add markers.** Add a `Marker3D` under `Markers` and put it on a cell. Set its metadata (Inspector, bottom, **Add Metadata**). An area's marker stands on its north-west cell.

   | `map_marker` | Other metadata |
   |--------------|----------------|
   | `spawn` | `map_monster_id`, `map_w`, `map_h`, `map_count`, `map_respawn_seconds` |
   | `warp` | `map_target_map_id`, `map_target_x`, `map_target_y` |
   | `npc` | `map_npc_id`, `map_facing` (`n`, `ne`, `e`, ...) |
   | `zone` | `map_zone_kind` (`safe`, `pvp`, `checkpoint`, `stall`, `camera`, `capture`, `team_base`), `map_w`, `map_h` |
   | `zone` with `map_zone_kind = "team_base"` (T-1026) | also `map_team` (1 or 2: whose base it is; "A guild war's map" below). A `capture` zone takes no other field |
   | `zone` with `map_zone_kind = "camera"` (T-1043) | also `map_camera_distance_scale` (1 to 2.5: how many times farther the camera stands inside the zone; "Boss rooms" below) |
   | `zone` with `map_zone_kind = "checkpoint"` (T-1017) | also `map_dialogue_id` (the `dialogue.*` that opens for a player who walks in) and `map_npc_id` (the `npc.*` of this map who speaks) |

   A **stall** zone (T-1024, ARCHITECTURE §6.18) is where players may open a vending stall. **One stall stands on a cell**, so the zone's walkable cells are
   how many stalls the map holds: a row of six to twelve is a market that still reads on a phone (the client draws at most twelve stalls at once). It must lie
   wholly inside one `safe` zone (`validate` and the export's own check refuse it otherwise: a stall must not be attackable) and needs a walkable cell. Keep it
   off warps, off NPC cells and off the cell new characters arrive on, and leave the row in front of it free so buyers can stand there (a buyer reads and buys
   within `vending.range`, 3 cells). A character with an open stall does not move, so do not put the zone where people must walk through. It carries no other
   metadata. The plaza's is `Zone_stall`: six cells along the south edge of the welcome court, one row below the start cell.

   A **checkpoint** opens its dialogue for whoever walks into the area from outside it, once per entry, and stops nobody (ARCHITECTURE §6.15). Put it where people walk
   through, one row deep is enough; keep it off the cell a warp arrives on (arriving is not walking in, so a player who arrives inside the zone is never asked) and
   off warps. Its NPC needs its own `npc` marker on the same map; the dialogue is not in the client bundle, so the export checks the NPC and
   `validate` checks the dialogue and that the NPC stands on the map. A map with `safe_zone_monsters: slay` in its YAML (§6.15) may have no spawn area that overlaps a
   `safe` zone: `validate` says which. Monsters wander up to `ai.wander_radius` cells (`balance.yaml`) from where they spawned, and one that strolls into the zone
   is slain too: keep spawn areas farther than that from the zone, or accept it (the plaza's two nearest fields are two cells away, so its guard has something to do).

7. **Press Export.** It saves the scene and writes `content/maps/<name>.grid.json` and the minimap picture `themes/default/maps/<name>.minimap.png` (T-812: drawn from the same cells, one colour per kind of
   cell, so the game never draws the map a second time). Problems show in the dock (a marker on a blocked cell, an unknown id); click one to select its node. Nothing is written while there is a problem.
8. **Connect it to the content.** Add the scene key and the minimap key to `themes/default/asset-manifest.json` (`"scene.map.<name>": { "file": "maps/<name>.tscn" }` and `"minimap.map.<name>": { "file":
   "maps/<name>.minimap.png" }`: `minimap.` and the map's id) and write `content/maps/<name>.yaml` (`MapDef`: `scene_asset_key`, music, `grid_file: <name>.grid.json`). Do this after the first export: the
   content does not load with a `grid_file` that does not exist yet. Build the client again, so marker ids and warps to this map are known to the export, and export once more.
9. **Check it:** `dotnet run --project src/Game.Tools -- validate` (it fails while the minimap key is missing). Commit both scenes, the grid, the picture and the YAML. Until the picture exists the game
   still runs: the minimap hides itself on that map and the chat panel's Map button is disabled.

## After that

- **Changed collision, paint or a marker?** Export again. `validate` fails with `grid.scene_stale` until you do, and it needs no Godot. A change to meshes, materials or lights does not count.
- **Headless:** `.\client\export-maps.ps1` exports every map, `-Map <name>` one, and `-Check` writes nothing and fails if a fresh export differs from a committed grid or minimap picture by a byte, or a
  picture is missing.
- **The minimap picture's look** is the plugin's `config.json` `minimap` section (`pixels_per_cell`, `max_side_px`, and `#rrggbbaa` colours for `walkable`, `blocked`, `blocks_los`); change it and export
  every map again. A painted picture instead: THEMES.md §1.10. The dock's buttons run this same process, so a grid never depends on the editor's camera or selection.
- **Instanced art:** an instanced `.tscn` in a theme is read too. A `.glb` or `.res` counts by its file content, so replacing one calls for a new export even if only its look changed. Map scenes themselves must be `.tscn`, because `validate` reads them as text.
- **A theme that re-skins a map** keeps the layout: use the same collision and markers, and the hash stays the same (§5.3).

## A map without the editor (T-1032)

Both scenes are text, so a blockout can be written by a script and exported headlessly; the office floor (`office_floor.tscn`) is made that way by
`python tools/mapgen/office_floor.py <repo root> <godot console exe>`, whose plan (boxes on cells with a height and a palette colour, the markers) is the source to edit. (T-1016 added the timekeeper's marker on the cell kept for the time clock and the clock itself, three boxes on the reception counter's end, there: run the script, then `.\client\export-maps.ps1 -Map office_floor`. T-1017 added the turnstile guard's marker, the checkpoint zone marker (`CHECKPOINT` in the plan: its cells must be walkable and neither the arrival cell nor a warp, the script checks) and an amber strip of floor paint where the zone is.)
What the export needs is the same as from the editor:
- the look scene: a `StaticBody3D` for the ground with a `CollisionShape3D`, and one body per kind of obstacle (`map_walkable = false`, and `map_blocks_los = true` for
  walls) with a `CollisionShape3D` per obstacle. A cell is baked by one ray down its centre, so a shape must cover the centres of the cells it blocks;
- the authoring scene: the root's `map_id`, `map_width`, `map_height` and `map_slope_limit_degrees`, the look scene instanced as `Visual`, and the `Marker3D` nodes
  under `Markers`, each at its cell's centre (`x + 0.5, 0, y + 0.5`);
- the order of step 8 still holds: an NPC a marker names must be in the client bundle before the export, and the map's YAML is written after its first export.

Three things a map author needs to know about the look:
- **One `MeshInstance3D` is one draw call**, and §9 leaves a map few of them once a crowd stands on it. The office floor's 76 pieces are one mesh with the colours as
  vertex colours (linear, on a white material with `vertex_color_use_as_albedo`; the toon material reads them): 3 draw calls for the whole map. `merge_look.gd` builds
  that mesh in a headless Godot and the script pastes it into the scene as a text sub-resource. The ground's shader must include `../render/toon_light.gdshaderinc`
  (a test checks every map scene for it).
- **The camera looks north, 50° down** (§7.2): a piece `h` high hides about `0.84 h` cells north of it. Keep what stands south of a walkable cell low (the floor's
  desks are 0.7, its south wall a 0.4 sill), put tall pieces against the north wall or against other blocked cells, and face NPCs south so their faces show.
- **A warp is taken by walking onto its cell**, also in passing. Put one at an edge, off the straight lines between places, and let the cell it arrives on be
  walkable and no warp. `balance.yaml` `movement.max_nodes_expanded` should stay above the cell count of the largest map (the floor is 1,728 of 2,048).

## A new look for a map that exists (T-1034)

`python tools/mapgen/redress.py <repo root> <godot console exe> [plaza|basement]` gives Sinag Plaza (`starter_meadow.tscn`) and Basement Parking (`thistle_hollow.tscn`) their
look. It is the case "a change to meshes, materials or lights does not count" above, done by a script:
- **It copies the collision and writes only the look.** Every `StaticBody3D` and `CollisionShape3D` with its shape, transform and `map_*` metadata is kept text for text; every
  `MeshInstance3D` and the `Decoration` node are replaced by the tiled ground and one merged mesh. The authoring scene is not touched. So the scene hash, the grid and the minimap
  picture stay what they are: run `.\client\export-maps.ps1 -Check` afterwards and do **not** export. A test compares each scene's hash with its committed grid's.
- **The plan reads the grid** (`content/maps/<name>.grid.json`) and stops if the look disagrees with it: a piece that stands up from the ground (higher than 0.2, starting below
  2.0) must be on blocked cells, outside the map, or on the cell of an NPC, whose stall it is. Flat paint is free, and so is what hangs above head height, but a canopy hides
  whoever stands north of it under it: keep one over blocked cells or small.
- **What the camera never sees costs bytes.** The scene is text and the theme pack has a size budget, so a box gets only the faces that can be seen (never the north one; `faces`
  in the plan), stripes are paint on one box, round paint is a fan with shared corners, and the mesh is saved with compressed attributes (`"compress": true`). `merge_look.gd`
  also takes free polygons (ramps, arrows) and `"glow": true` for a piece drawn unlit at its full colour (lamps, a warp's mat). The office floor's plan uses none of these and its
  scene comes out byte for byte as before.
- **Readability rules that came out of the pictures:** the lit ground draws about a tenth brighter than its colour, so pale paving stops well short of white; choose a field's
  ground against its monsters' colours (mint plants were lost on a lawn, yellow spills on terracotta); at the top of the screen only what is lower than about `4.7 - 0.7 d` is seen
  `d` cells north of the player, so a sign above an NPC is read from two cells away and not from six; what is outside the map (roads, buildings, the dark behind a basement's
  walls) is worth drawing, because the camera sees up to 9 cells past an edge.
- **Looking at it:** `.\client\run-e2e.ps1 -Run tour -Windowed -Screenshot shots\map.png -TourStops "start@12,12;ramp@44,16;warp;arrival@2,7"` walks a new character to each
  cell (`warp` takes the nearest warp), and at each saves `map-<label>.png` and prints the frame's draw calls and triangles.

## The game theme's look for a map (T-1075, D-1074)

`python tools/mapgen/office_maps.py <repo root> <godot console exe> [<map key>]`, then `dotnet run --project tools/themegen`, writes a map's scene in the game's
theme (`themes/office/maps`, THEMES.md §6.5) in the approved look: the template scene's collision copied text for text, a ground pattern and a look mask baked from
the grid, cutaway wall tops with a light rim, trimmed walls, dressing in the one merged mesh and the map's own sky, light and haze. Every map of the game has one
(batch 1 the basement and, with T-1069, the station, in `office_maps.py`; batches 2 to 4 the plaza, skywalk and rooftop in `office_outdoor.py`, the office floors
and the underpass in `office_indoor.py`); the map keys are `basement`, `station`, `plaza`, `skywalk`, `rooftop`, `office`, `coffee_break`, `after_hours`,
`boardroom`, `dagsa`.
- **A preset per map** (`PRESETS`): sky or background, key light and ambient (colour, strength; the sun's angle stays the theme's), haze (colour, start and end at
  the usual camera distance: the client moves it back in a camera zone), ground (pattern, two tones, tile size, joint, bevel, grain), wear, contact shadow, cutaway
  tone and strength, rim. The writer refuses a preset whose joints are darker than about 15 % below the tile tone or whose cutaway tone is not darker than the floor.
- **A plan per map** uses `DioramaLook`: everything of `Look` (redress.py) plus `wall(...)` (a block with sides darker at the floor, a light cap lip and, on the face
  toward walkable floor only, a foot band, pilasters every 3 cells and accent panels every other bay; `skip` leaves a door clear), dressing (`pipe`, `cable_tray`,
  `tube_light`, `puddle`, `stain`, `wheel_stop`, `hazard_south`) and codes: `with L.code("plain"):` for pieces outside the map that must not take the cutaway (a
  ramp, or the street far below a deck), `"blink"` for a glow that blinks, `"sway"` for leaves. The same stand-up check as redress.py applies.
- **Batches 2 to 4 added** `trim(...)` (a wall's cap, foot band, pilasters and panels on a box drawn some other way), `shrub`, `planter`, `tree`, `bollard`, `cone`,
  `vent`, `rug` (a bordered rug or mat), `joints` (painted tile joints on a floor drawn in the mesh), `desk_clutter` (monitors, mugs and paper on a desk top),
  `lamp_strip`, and grid readers: `cell_runs(test)` (rectangles of cells), `zone_areas(kind)`, `blocked`, `wall_cell`, the grid's `spawns`. A plan never imports a
  template writer (they write `themes/default` when they run): `look.template_plan(script, marker)` runs a writer's plan part only, up to its look, and checks its
  cell grid against the committed one, so the office look follows the server's grid.
- **A floor in the mesh, the plane below** (the skywalk's deck, the rooftop's roof): the preset's `ground` gets `below` (the plane's height: the street, the
  city), `pad` and `shift` (its size and place beyond the map), and `deck` names the walkable floor's tones for the readability rule (the Look node carries them
  as `metadata/walkable_tones`); the ground below takes no wear or contact shadow.
- **Readability** (`OfficeMapLookTests`): every top on a blocked cell draws darker than the walkable floor's darkest large area (the shader holds it below
  `obstacle_max`, which the writer sets from the preset), and the cutaway tone is darker still. Walkable versus blocked is also told by height, the rim and the contact
  shadow, never by colour alone.
- **After a change:** run the import (`godot --headless --path client --import`) before looking at it in the client, since a running game does not reimport the mask;
  then the tour, as above. Do not export the map.

## A hunting map with holes in it (T-1033)

`python tools/mapgen/skywalk.py <repo root> <godot console exe>` writes the Sinag Skywalk's two scenes (`skywalk.tscn`, `skywalk.authoring.tscn`) from a plan of
cells: deck, open air, walls, furniture, and the spawn, warp and zone markers. It uses the pieces and the check of `redress.py` (what stands up from the deck
stands on cells that cannot be walked) and the mesh of `merge_look.gd`. What is new for the next map of this kind:
- **A cell nobody can walk on that is not a wall.** The bake's ray needs to meet something on a body with `map_walkable = false`: over the open air there is a
  thin collision box just above the deck's height, on a body without `map_blocks_los`, so a railing stops nobody's look or shot across a gap. Only the walls'
  body blocks the line of sight. Runs of cells are joined into rectangles, so 775 blocked cells are 36 shapes.
- **A ground with holes is part of the mesh.** A `PlaneMesh` cannot have holes, so the deck is flat pieces of the one mesh, and the scene's tiled plane (every map
  scene has it, with the toon ramp's include) is the street, six units below. Still 2 draw calls.
- **Depth is read from what slides.** A point `d` below the deck is seen where the deck `0.84 d` south of it would be, so the street under a lane shows in the
  gap south of it and moves against the deck as the camera does. In a still picture, cars four units down read as stalls beside the catwalk: they went to six
  units down and were dulled toward the road's colour; the road's paint is dim, so the deck is the brightest thing in view. Cars the deck hides are not built.
- **South of a lane, one bar.** A railing south of walkable cells is a thin bar on a post every three cells; a parapet, lamps and everything tall go on the north
  side. A sign on a post south of a landing stood between the camera and the players: what says where a stair goes is paint on the landing.
- **A tint multiplies.** A variant's `tint` (THEMES.md §2) darkens its base model's colours, it cannot replace them: a yellow blob tinted grey is olive. Pick the
  base model by its colours, or give the monster a model of its own.
- **A warp one step off the floor.** Each stair head is a single cell south of its landing with open air on its other sides: nobody takes it in passing, and
  it needs no room on the landing.
- **Long maps and one tap.** A path longer than `movement.max_path_length` (64 cells) is refused, and the walk from one end of this map to the other is about 55 to
  60: a tap from end to end still works, a longer map would need stops. The autopilot walks in legs of 24 and is not affected. Order of work as for any new map
  (step 8 above): export the new map first (its warps name maps that exist), write its YAML, then add the warps that lead to it on the other maps and export all.

T-1018 grew this map by nine rows for the boss roster (the loading bay south of the catwalk and the station annex; ADR-005 "The boss roster" has the cells). What
that showed about changing a scripted map that has tests:
- **A spawn entry moves every random draw after it.** The grid's spawns are sorted by monster id, the spawner fills them in that order from the instance's seeded
  random source, and every later draw of the instance follows. A new entry on a map changes where that map's monsters stand in every seeded test and scripted
  run. That is why the bosses went to the newest map and not to the plaza. A monster with a `schedule_id` (VOCABULARY "Monster phases") draws nothing while its
  schedule is off.
- **Grow where no test measures.** The lanes, the catwalk and its ramps are held to their widths by tests of the cells beside them; rows 20 and below and the
  corner west of the concourse were free. The stairs go down south past the deck's ends (to z 23.5 at x 1.5 to 3.5 and 60.5 to 62.5), so the bay starts at x 5.
- **Stay under the cell count.** 64 x 31 is 1,984 cells of `movement.max_nodes_expanded` 2,048: one more row is all this map can grow.
- To move a boss: change its row of `SPAWNS`, run the script, `.\client\export-maps.ps1 -Map skywalk`, and change its row of `Bosses.Roster` in `BossRosterTests`.

T-1020 took the loading bay and the nine bosses off this map again (it is 64 x 22 as T-1033 made it, with the annex and its December horde) and added one cell:
a third stair head at 58,15, off the east landing, the door of the Dagsa Underpass.

## A rooftop and a server room (T-1065)

`python tools/mapgen/rooftop.py <repo root> <godot console exe>` writes Sinag Tower Rooftop's two scenes (`tower_rooftop.tscn`, `tower_rooftop.authoring.tscn`)
with the skywalk's writer and `redress.py`'s pieces and check. What it adds for the next map of this kind:
- **Two looks in one map.** The roof (a membrane, low parapet, condensers 0.8 high in rows, two water tanks against the north edge) and an indoor wing drawn as a
  cutaway (no roof over it, as the office floor has none). The wing's walls and racks are one box per run of cells, 1.2 high, except the first row of a run that
  has a walkable cell north of it: that row is a sill of 0.45, so the camera sees over every wall it looks across (`TALL`, `SILL` in the script).
- **Racks run north to south.** A row of racks is a line of cells along the camera's look, so a rack only hides more rack; the north block's rows touch the north
  wall, so their aisles are dead ends where the rack's aura fills the aisle from wall to wall.
- **The tiled plane is the city, twelve floors down** (`CITY`), with a few lower roofs beside the tower: what is outside the map is worth drawing.
- **A warp one step off the landing** as on the skywalk: the hatch is in the parapet's row. The office floor's door to it is a nook in the north-east corner of the
  server corner (46,1), walled on three sides; it sorts second in that grid's warps (by row), after the After-Hours door, before the trial door and the lift.
- **Bytes.** 44 x 29 cells and about 150 pieces are 40 KB of scene, 5 KB of authoring scene and 5 KB of picture: a box gets only the sides a floor is beside.
- Order of work: run the script, export the map (its warp names the office floor, which exists), write its YAML and the manifest's two keys, build the client,
  run `office_floor.py` for the door and export the office floor. `client/export-maps.ps1` is the PowerShell wrapper of these steps; without PowerShell the same
  is `dotnet build client/GameClient.csproj`, `godot --headless --path client --import`, then
  `godot --headless --path client res://addons/map_authoring/ExportRunner.tscn -- --map <name>` (and `-- --all --content <dir> --pictures <dir>` to compare).

## A station and a train depot (T-1069)

`python tools/mapgen/station.py <repo root> <godot console exe>` writes Sinag Central Station and Train Depot's two scenes in `themes/default/maps`
(`central_station.tscn`, `central_station.authoring.tscn`) with the skywalk's writer and `redress.py`'s pieces and check; `office_maps.py ... station` writes its
office diorama (`themes/office/maps/central_station.tscn`, D-1074's station page). What it adds:
- **Tracks are low obstacles.** A rail bed is a cell nobody walks that blocks no line of sight (the open-air box of the skywalk, flat and dark): a coin spray or a
  spark's chain crosses the tracks, a character crosses them only at the depot's two-cell crossing. The ticket gates and the depot fence are the same kind of cell,
  with gaps (three in the gates, five in the fence) where the fights bunch up.
- **Four zones in one 48 x 30 grid:** the concourse west of the gates (landing, booth, departures board), three platforms between tracks, the hall south of them,
  and the depot east of the fence (bays, the yard, a siding with its buffer stop). 1,440 cells of `movement.max_nodes_expanded` 2,048.
- **The skywalk's far door.** The skywalk got a door in its east wall at 63,11 (the wall box is split round it, with a frame and a chevron on the deck); it is the
  skywalk's first warp in the grid's order (by row) and now its farthest from the west landing: a scripted run with `--e2e-warp-far` from there reaches the
  station, not the basement; the nearest warp is unchanged. The station's door is in its west wall at 0,25, one step off the landing.
- **Hero props** in the office scene: `L.prop("model.prop.parked_train_car", x, z, yaw)` (THEMES.md §6.5); each must stand on blocked cells, so the booth and the
  board's niche are wall cells in the plan (`BOOTH`, `BOARD`) and the train car stands on the north track.
- Order of work as for the rooftop: run `station.py`, export the station, write its YAML and the default manifest's keys, build the client, run `skywalk.py` for the
  door and export the skywalk, then `office_maps.py ... station` and `dotnet run --project tools/themegen` (it writes the office manifest's scene entry).

## A hub with channels (T-1025)

A shared map that fills up can run as several full copies of itself, its channels (ARCHITECTURE §5.3.3, VOCABULARY "Map channels"). Nothing in the scene or the
grid knows it: it is two lines of the map's YAML.

```yaml
channels:
  players: 60   # a channel holds this many before arrivals go to another (1 to 1000)
  max: 6        # the most channels open at once (2 to 20); past it the least full takes the next arrival
```

- **Only on a map with `instance: shared`** (the default). A party or duo map is one instance per group already: `validate` refuses the block there.
- **Pick `players` by what a phone draws**, not by what the map holds: `balance.yaml` `aoi.max_visible` (50) is the most entities one player is sent, so a
  channel much fuller than that is a crowd most of which nobody sees. The sample's two hubs hold 60.
- **Every channel is a whole map**: its own monsters (their respawns, their drops on the ground), its own NPCs and guards, its own stall cells. A stall zone of
  six cells is six stalls a channel. A boss placed on a channeled map is there once per channel: do not put one on a hub.
- **`max` is a cost**: each open channel is a tick thread and a copy of the map's simulation. A hub without monsters (the office floor) is cheap; a hunting map
  is not, and it has no reason to have channels: its crowd is bounded by its spawns.
- **Nothing to export**: the block is not in the grid, the scene or the client bundle, so the bundle hash does not change and no map is re-exported. Changing
  it needs a server restart (a hot reload does not reach it).
- The times (how soon a player may switch again, when an empty channel closes, how long a logout's channel is remembered) are `balance.yaml` `channels`, for
  every map.

## A guild war's map (T-1026)

`python tools/mapgen/takeover.py <repo root> <godot console exe>` writes the sample war's map (`boardroom_floor`: scene and authoring scene); then
`.\client\export-maps.ps1 -Map boardroom_floor`. A war's map is a private map whose YAML says `instance: war` and `hostility: teams` (ARCHITECTURE §6.19,
ADR-007, VOCABULARY "Map instance modes", "Map hostility"). What is particular to writing one:
- **The YAML carries the rules** a private map has (`max_players`, `lifetime_seconds`, `empty_grace_seconds`, `cleared_grace_seconds`, `exit`, `respawn`),
  read this way: `max_players` is at least twice the war's `team_size`; `lifetime_seconds` is at least the war's `match_seconds`; `cleared_grace_seconds`
  is how long the result is read before everybody is put at the `exit`; `respawn` is only the map's own fallback (a fighter comes back at its base). No
  `clear_monster_ids`, `clear_reward` or `queue`. `validate` refuses the rest.
- **Two `team_base` zones**, one with `map_team = 1` and one with `2`: where a team arrives and respawns. A base has at least as many walkable cells as a
  team has fighters, so a full team arrives on cells of its own (the script asserts it; a smaller base still works, fighters share cells).
- **`capture` zones**: at least one; the sample has three. A point is held by the team with more living fighters on its cells, so its size decides how a
  fight over it reads: 4 x 4 holds eight a side shoulder to shoulder and still fits a phone's view. The points are numbered in the order of their markers in
  the grid file (sorted by cell), which is the order the client's score line letters them (A, B, C).
- **Fair by construction.** The sample's plan is the same east to west and north to south, and every point is as far from one base as from the other; the
  script refuses a plan that is not. Partitions (walls, they block the line of sight) keep a base from being shot at from the middle.
- **No `safe` zone, no `stall` zone, no NPC, no monster needed, no door.** Nobody is out of reach on a map made for fighting (`validate` refuses a safe or a
  stall zone beside `hostility: teams`); fighters enter and leave through the war panel, and walking in by a warp is refused, so no other map needs a door.
- **The client paints the zones**: a base in its team's colour and shape, a capture point in its holder's (from the grid's zones, in the display bundle). The
  scene needs no paint for them; the sample's has only a tint under each base.
- **The theme pack's size decides the map's**, as for a dungeon: 36 x 22 cells cost 8.3 KB of scene (16 pieces, 168 vertices), 1.6 KB of authoring scene and
  3.4 KB of picture, 13.3 KB in all, with 7.8 KB of the pack's 3 MB test budget left afterwards.
- Order of work: run the script, export the map, write its YAML and the manifest's two keys, then the war (`content/wars/<name>.yaml`). The exporter needs
  content that validates: export before the map's YAML exists, or with it moved aside (a map YAML without its grid is a load error).

## A party dungeon (T-1020)

`python tools/mapgen/dungeons.py <repo root> <godot console exe> [after_hours_floor|dagsa_underpass]` writes the two party dungeons' scenes. A dungeon is an
ordinary map whose YAML says `instance: party` (ARCHITECTURE §5.3.1, VOCABULARY "Map instance modes"); nothing in the scene or the grid knows it is one. What is
particular to writing one:
- **The YAML carries the rules**: `max_players`, `lifetime_seconds`, `empty_grace_seconds`, `cleared_grace_seconds`, `clear_monster_ids`, `lockout`, and two
  cells: `exit` (on a shared map: where a closed instance puts its players and where a character inside is saved) and `respawn` (inside: where a wipe comes back).
  `validate` refuses a private map without either, with an NPC on it, or whose `clear_monster_ids` names a monster the grid does not place.
- **An entry room that is a safe zone**, with the arrival cell (the respawn cell) and the way out in it and no spawn area touching it: a party gathers there, a
  wipe comes back there, and a latecomer does not arrive in a fight. The way out is a warp on the room's far wall, where nobody walking on into the dungeon
  crosses it, and it leads to the same cell as `exit`. The exit cell is no warp: a player put outside is not sent straight back in.
- **One door in, on a shared map**: a warp cell nobody takes in passing (a dead end, or one step off the floor as on the skywalk). A door refuses with a reason
  (party too large, instance full, cleared today, in combat), so put it where a party can stand and read it: beside a safe zone if the map has one.
- **A boss's `respawn_seconds` longer than the map's `lifetime_seconds`** makes it once per instance. Trash that should come back for a long run gets a shorter one.
- **Spawn draws are the instance's own**: each instance has its own random stream, so the rule above about spawn entries moving every draw holds per dungeon and
  touches no other map.
- **The theme pack's size decides the map's.** A map's minimap picture is 4 bytes a cell before it is packed (T-1021: two bits a pixel; it was 16 bytes when the two dungeons were sized) and its scene about 27 bytes a vertex of the look mesh: the two
  dungeons were 32 x 20 cells and 60 to 80 pieces each because the placeholder pack had about 80 KB left once the skywalk's bay was gone. T-1043 made them
  32 x 37 for the boss rooms below (20 and 22 KB of scene, 5 KB of picture each): 5 KB more in all, with 21 KB of the pack's 3 MB test budget left.
  They share one plan of rooms, the second mirrored, and differ in palette, furniture, spawns, camera zones and the door they are reached by.
- **Boss rooms (T-1043).** A boss two and a half to three players tall (the size ladder of design D-1042) needs four things of its room, and `dungeons.py`
  refuses a plan that lacks one:
  - **At least 11 x 9 cells.** A body of 3 x 3 to 5 x 5 cells in a room 5 deep leaves nowhere to stand apart. The shared plan's rooms are 11 x 9 and 12 x 9,
    the hall 30 x 9.
  - **The boss against the north wall.** The camera looks north from 50 degrees up, so a piece `h` high hides `0.84 h` cells north of it: a boss 5 cells tall
    hides 4 cells. Its 2 x 2 spawn area is the room's north rows, moved south by the monster's `hit_radius` (so the north edge of its body is at the wall and
    no walkable cell lies behind it); pass `bodies={spawn name: radius}` with the same radii as the monsters' YAML (`BossSizeTests` compares). The hazard mark
    on the floor is the body. Doors open into the south half of a room and the trash stands there, so a party meets the boss face on.
  - **A camera zone over the room** (`cameras=[(x, y, w, h, scale)]` in the script; a `zone` marker with `map_zone_kind = "camera"` and
    `map_camera_distance_scale` in a scene made by hand). 1.8 shows a boss up to 5.0 cells tall whole from five cells south, 2.0 one up to 6.0 (the table in
    ARCHITECTURE §7.2 "Camera zones"). No more than needed: at 2.0 a player is 64 pixels tall on a 720-line screen. A zone is at most 13 cells a side
    (`validate`: the server always sends 12 cells around a player, so the whole zone is there for whoever stands in it), which is why the hall's zone is its
    east end only, and two camera zones never overlap. A room with no boss gets no zone.
  - **Walls four cells thick between a boss room and the room behind its north wall.** An idle monster strolls to any walkable cell within
    `ai.wander_radius` (4) of where it spawned, and through a thin wall that cell is in the next room: the boss walks there the long way round, out of its
    room and its camera zone. The shared plan's three rows of rooms are 4 cells apart for this, and the script refuses a boss whose stroll would be longer
    than 8 steps (`BossSizeTests` checks the exported grids the same way). A boss strolls like any monster, so it is not always on the wall: it starts
    there, and stays in the north half of its room until it is fought.
  - **Nothing tall south of where players stand**, as on every map; the client fades a tall boss that walks between the camera and a character
    (ARCHITECTURE §7.2 "Tall models"), so a chase needs no map work.
  A boss on an open hunting map needs none of this unless it is tall: the December horde on the skywalk's annex is fifteen small monsters and has no room.
- Order of work as for any new map: run the script, export the two dungeons, write their YAML and the manifest's two keys each (`scene.map.<name>`,
  `minimap.map.<name>`), then add the doors on the other maps (`office_floor.py`, `skywalk.py`) and export everything. An export of a map whose warp names a
  dungeon's cell reads the dungeon's committed grid, so after changing a dungeon's size export twice.
