# Writes the two party dungeons' scenes (T-1020): themes/default/maps/after_hours_floor.tscn and dagsa_underpass.tscn (collision and look), and their
# .authoring.tscn (size, markers); and the duo trial's (T-1021): coffee_break.tscn, a smaller plan of its own (see coffee_break below).
#   python tools/mapgen/dungeons.py <repo root> <godot console exe> [after_hours_floor|dagsa_underpass|coffee_break]
#   then: .\client\export-maps.ps1 -Map after_hours_floor   and   .\client\export-maps.ps1 -Map dagsa_underpass   and   .\client\export-maps.ps1 -Map coffee_break
# Both are private maps (content/maps/<name>.yaml: instance: party): the server makes one instance per party. The two share one plan of rooms, 32 x 20
# cells, the second mirrored east to west: an entry room (a safe zone: the respawn cell and the way out), then five rooms and a hall in an S, each reached
# through a two-cell door. The plan below is the source: the rooms, the furniture, the spawns, the way out. As on the skywalk (skywalk.py), the collision
# is one ground box and one box per run of cells that cannot be walked (walls block the line of sight, furniture does not), and what is seen is ONE mesh
# with the colours as vertex colours (merge_look.gd) over the scene's tiled ground: 2 draw calls a map (ARCHITECTURE §9).
# The theme pack has little room left (ThemePackTests: 3 MB), so the look is small on purpose: the walls, a carpet per room, a mark where each boss
# stands, a few pieces of furniture. A map's minimap picture alone is 16 bytes a cell, which is why the maps are no larger.
# The camera looks north at a 50 degree pitch (§7.2): a piece h high hides 0.84 h cells north of it. The north wall is tall; every other wall is 0.6.
import base64
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from redress import COLORS, GROUND_SHADER, ROOT, Look, f, merge, mix   # noqa: E402

ONLY = sys.argv[3] if len(sys.argv) > 3 else ""
W, H = 32, 20

# ---- the rooms both maps share: inclusive cell ranges ----
ENTRY = (1, 1, 5, 5)
ROOMS = [
    ENTRY,
    (6, 2, 6, 3),          # door
    (7, 1, 15, 5),         # room 1
    (16, 2, 16, 3),        # door
    (17, 1, 30, 6),        # room 2, the large one
    (26, 7, 29, 7),        # the way south
    (19, 8, 30, 12),       # room 3
    (18, 10, 18, 11),      # door
    (8, 8, 17, 12),        # room 4
    (7, 10, 7, 11),        # door
    (1, 8, 6, 12),         # room 5
    (2, 13, 4, 13),        # the way south
    (1, 14, 30, 18),       # the hall
]
ARRIVAL = (3, 2)           # where the warp from outside arrives, and the respawn cell
WAY_OUT = (1, 2)           # the warp cell, on the entry room's far wall: nobody walking on into the dungeon crosses it
BOSS_SECONDS = 7200        # longer than any instance lives: a boss is fought once per instance
TRASH_SECONDS = 900


def mirror_rect(r):
    return (W - 1 - r[2], r[1], W - 1 - r[0], r[3])


def mirror_cell(c):
    return (W - 1 - c[0], c[1])


def build(name, map_id, node, mirrored, furniture, spawns, way_out_to, tiles, palette, dress, plan=None):
    """furniture: inclusive rects of low pieces; spawns: (name, monster, x, y, w, h, count, respawn); way_out_to: (map id, x, y).
    plan (T-1021): a plan of rooms of its own, (width, height, rooms, entry, arrival, way out); without one, the two dungeons' shared plan. Not with mirrored."""
    assert plan is None or not mirrored
    W, H, plan_rooms, plan_entry, plan_arrival, plan_way_out = plan or (globals()["W"], globals()["H"], ROOMS, ENTRY, ARRIVAL, WAY_OUT)
    flip_r = mirror_rect if mirrored else (lambda r: r)
    flip_c = mirror_cell if mirrored else (lambda c: c)
    rooms = [flip_r(r) for r in plan_rooms]
    furniture = [flip_r(r) for r in furniture]
    arrival, way_out, entry = flip_c(plan_arrival), flip_c(plan_way_out), flip_r(plan_entry)
    spawns = [(n, m) + (flip_r((x, y, x + w - 1, y + h - 1))[0], y, w, h, c, s) for (n, m, x, y, w, h, c, s) in spawns]

    grid = [["#" for _ in range(W)] for _ in range(H)]
    for (x0, y0, x1, y1) in rooms:
        for y in range(y0, y1 + 1):
            for x in range(x0, x1 + 1):
                grid[y][x] = "."
    for (x0, y0, x1, y1) in furniture:
        for y in range(y0, y1 + 1):
            for x in range(x0, x1 + 1):
                assert grid[y][x] == ".", (name, x, y, "furniture stands in a room")
                grid[y][x] = "b"

    def walkable(x, y):
        return 0 <= x < W and 0 <= y < H and grid[y][x] == "."

    # ---- checks on the plan: everything is reached from the arrival cell, markers stand on the floor, no spawn area touches the entry room ----
    seen, queue = {arrival}, [arrival]
    while queue:
        x, y = queue.pop()
        for dx in (-1, 0, 1):
            for dy in (-1, 0, 1):
                n = (x + dx, y + dy)
                if walkable(*n) and n not in seen and (dx == 0 or dy == 0 or (walkable(x + dx, y) and walkable(x, y + dy))):
                    seen.add(n)
                    queue.append(n)
    unreached = [(x, y) for y in range(H) for x in range(W) if walkable(x, y) and (x, y) not in seen]
    assert not unreached, (name, unreached)
    assert walkable(*arrival) and walkable(*way_out) and arrival != way_out, name
    for (spawn, _, x, y, w, h, count, _) in spawns:
        free = [(cx, cy) for cy in range(y, y + h) for cx in range(x, x + w) if walkable(cx, cy)]
        assert len(free) >= count * 4, (name, spawn, len(free))
        assert not any(entry[0] <= cx <= entry[2] and entry[1] <= cy <= entry[3] for (cx, cy) in free), (name, spawn, "in the entry room")

    sketch = [row[:] for row in grid]
    for (_, monster, x, y, w, h, count, seconds) in spawns:
        if seconds >= BOSS_SECONDS:
            sketch[y][x] = "B"
    sketch[arrival[1]][arrival[0]] = "*"
    sketch[way_out[1]][way_out[0]] = "W"
    print("\n".join("".join(r) for r in sketch))

    def runs(mark):
        """The cells with this mark as rectangles: runs along a row, joined with the same run in the rows below."""
        out, open_runs = [], {}
        for y in range(H + 1):
            row, x = {}, 0
            while y < H and x < W:
                if grid[y][x] == mark:
                    start = x
                    while x < W and grid[y][x] == mark:
                        x += 1
                    row[(start, x - 1)] = True
                else:
                    x += 1
            for key in list(open_runs):
                if key not in row:
                    out.append((key[0], open_runs.pop(key), key[1], y - 1))
            for key in row:
                open_runs.setdefault(key, y)
        return sorted(out)

    # ---- the look ----
    COLORS.update(palette)
    cell_bytes = bytes((1 if grid[y][x] == "." else 2 if grid[y][x] == "#" else 0) for y in range(H) for x in range(W))
    L = Look(name, {"width": W, "height": H, "cells": base64.b64encode(cell_bytes).decode(), "npcs": [], "warps": [{"cell": {"x": way_out[0], "y": way_out[1]}}]})
    # What is past the map's edge: dark, so no sky shows around a floor that is closed for the night or a tunnel (the camera sees 9 cells past an edge).
    for (x0, z0, x1, z1) in ((-12, -10, W + 12, 0), (-12, H, W + 12, H + 12), (-12, 0, 0, H), (W, 0, W + 12, H)):
        L.flat(x0, z0, x1, z1, "d_dark", 0.02)
    for (x0, y0, x1, y1) in runs("#"):
        # The north wall is tall (it hides nothing); every other wall is low. A long wall shows its top and its south face only: its ends are in other walls.
        L.box(x0, 0, y0, x1 + 1, 1.8 if y0 == 0 else 0.6, y1 + 1, "d_wall", "ts" if x1 - x0 >= 2 else "tsew")
    for i, room in enumerate(rooms):
        if (room[2] - room[0] + 1) * (room[3] - room[1] + 1) > 8:
            L.flat(room[0] + 0.3, room[1] + 0.3, room[2] + 0.7, room[3] + 0.7, "d_carpet_a" if i % 4 == 0 else "d_carpet_b", 0.008)
    # The entry room is the safe zone: the warm court with a blue border, as on every map, and a sun-yellow spot on the respawn cell.
    L.flat(entry[0], entry[1], entry[2] + 1, entry[3] + 1, "court", 0.012)
    for (x0, z0, x1, z1) in ((entry[0], entry[1], entry[2] + 1, entry[1] + 0.14), (entry[0], entry[3] + 0.86, entry[2] + 1, entry[3] + 1),
                             (entry[0], entry[1], entry[0] + 0.14, entry[3] + 1), (entry[2] + 0.86, entry[1], entry[2] + 1, entry[3] + 1)):
        L.flat(x0, z0, x1, z1, "lumen_blue", 0.016)
    L.disc(arrival[0] + 0.5, arrival[1] + 0.5, 0.42, "sun", 0.02, 8)
    for (_, _, x, y, w, h, _, seconds) in spawns:     # where a boss stands: hazard paint under its 2 x 2 cells
        if seconds >= BOSS_SECONDS:
            L.flat(x - 0.4, y - 0.4, x + w + 0.4, y + h + 0.4, "amber", 0.014)
            L.flat(x - 0.25, y - 0.25, x + w + 0.25, y + h + 0.25, "d_carpet_a", 0.016)
    for (x0, y0, x1, y1) in furniture:
        L.box(x0 + 0.08, 0, y0 + 0.08, x1 + 0.92, 0.55, y1 + 0.92, "d_furniture", "tsew")
    dress(L, flip_r)
    L.warp_pad(way_out)
    if L.problems:
        raise SystemExit(name + ": the look disagrees with the plan:\n  " + "\n  ".join(L.problems))

    # ---- writing ----
    subs, nodes = [], []

    def t3(x, y, z):
        return "Transform3D(1, 0, 0, 0, 1, 0, 0, 0, 1, %s, %s, %s)" % (f(x), f(y), f(z))

    subs.append('[sub_resource type="BoxShape3D" id="ground_shape"]\nsize = Vector3(%d, 1, %d)' % (W, H))
    subs.append(GROUND_SHADER % tuple(f(v) for v in tiles[0] + tiles[1]))
    subs.append('[sub_resource type="ShaderMaterial" id="ground_mat"]\nrender_priority = 0\nshader = SubResource("checker")\nshader_parameter/a = null\nshader_parameter/b = null')
    subs.append('[sub_resource type="PlaneMesh" id="ground_mesh"]\nmaterial = SubResource("ground_mat")\nsize = Vector2(%d, %d)' % (W, H))
    subs.append('[sub_resource type="StandardMaterial3D" id="look_mat"]\nvertex_color_use_as_albedo = true\nmetallic_specular = 0.0')
    subs.append('[sub_resource type="ArrayMesh" id="look_mesh"]\n' + merge(L.plan).replace('"index_count"', '"material": SubResource("look_mat"),\n"index_count"', 1))
    nodes.append('[node name="%s" type="Node3D"]' % node)
    nodes.append('[node name="Ground" type="StaticBody3D" parent="."]\ntransform = %s' % t3(W / 2, -0.5, H / 2))
    nodes.append('[node name="Shape" type="CollisionShape3D" parent="Ground"]\nshape = SubResource("ground_shape")')
    nodes.append('[node name="Mesh" type="MeshInstance3D" parent="Ground"]\ntransform = %s\nmesh = SubResource("ground_mesh")' % t3(0, 0.5, 0))
    heights, sink, shapes = {"#": 2.0, "b": 0.5}, 0.2, {}

    def body(body_name, mark, meta):
        nodes.append('[node name="%s" type="StaticBody3D" parent="."]\ntransform = %s\n%s' % (body_name, t3(0, 0, 0), meta))
        count = 0
        for (x0, y0, x1, y1) in runs(mark):
            sx, sz, sy = x1 - x0 + 1, y1 - y0 + 1, heights[mark] + sink
            key = (sx, sy, sz)
            if key not in shapes:
                shapes[key] = "box_%d" % len(shapes)
                subs.append('[sub_resource type="BoxShape3D" id="%s"]\nsize = Vector3(%s, %s, %s)' % (shapes[key], f(sx), f(sy), f(sz)))
            count += 1
            nodes.append('[node name="%s%d" type="CollisionShape3D" parent="%s"]\ntransform = %s\nshape = SubResource("%s")'
                         % (body_name, count, body_name, t3(x0 + sx / 2, (heights[mark] - sink) / 2, y0 + sz / 2), shapes[key]))
        return count

    walls = body("Walls", "#", "metadata/map_walkable = false\nmetadata/map_blocks_los = true")
    low = body("Furniture", "b", "metadata/map_walkable = false")
    nodes.append('[node name="Decoration" type="Node3D" parent="."]')
    nodes.append('[node name="Look" type="MeshInstance3D" parent="Decoration"]\nmesh = SubResource("look_mesh")')
    maps = os.path.join(ROOT, "themes", "default", "maps")
    path = os.path.join(maps, name + ".tscn")
    with open(path, "w", newline="\n", encoding="utf-8") as out:
        out.write("[gd_scene format=4]\n\n" + "\n\n".join(subs) + "\n\n" + "\n\n".join(nodes) + "\n")

    a = ['[gd_scene format=3]', '[ext_resource type="PackedScene" path="res://themes/default/maps/%s.tscn" id="1_visual"]' % name,
         '[node name="%sAuthoring" type="Node3D"]\nmetadata/map_id = "%s"\nmetadata/map_width = %d\nmetadata/map_height = %d\nmetadata/map_slope_limit_degrees = 40.0' % (node, map_id, W, H),
         '[node name="Visual" parent="." instance=ExtResource("1_visual")]', '[node name="Markers" type="Node3D" parent="."]']
    for (spawn, monster, x, y, w, h, count, respawn) in spawns:
        a.append('[node name="Spawn_%s" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "spawn"\nmetadata/map_monster_id = "%s"\nmetadata/map_w = %d\nmetadata/map_h = %d\nmetadata/map_count = %d\nmetadata/map_respawn_seconds = %s'
                 % (spawn, t3(x + 0.5, 0, y + 0.5), monster, w, h, count, "%.1f" % respawn))
    a.append('[node name="Warp_out" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "warp"\nmetadata/map_target_map_id = "%s"\nmetadata/map_target_x = %d\nmetadata/map_target_y = %d'
             % (t3(way_out[0] + 0.5, 0, way_out[1] + 0.5), way_out_to[0], way_out_to[1], way_out_to[2]))
    a.append('[node name="Zone_safe_entry" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "zone"\nmetadata/map_zone_kind = "safe"\nmetadata/map_w = %d\nmetadata/map_h = %d'
             % (t3(entry[0] + 0.5, 0, entry[1] + 0.5), entry[2] - entry[0] + 1, entry[3] - entry[1] + 1))
    with open(os.path.join(maps, name + ".authoring.tscn"), "w", newline="\n", encoding="utf-8") as out:
        out.write("\n\n".join(a) + "\n")
    print("%s: %d pieces in one mesh, %d vertices; collision shapes: %d walls, %d furniture; arrival %s, way out %s; %d bytes"
          % (name, L.count(), L.vertices, walls, low, arrival, way_out, os.path.getsize(path)))


# ================================================================ After-Hours Floor ================================================================
# Sinag Tower after closing time, entered through the back door of meeting room A on the office floor. Five of the roster's people keep it (ADR-005 "The
# boss roster"): the Ghosting Trainee by the dark cubicles, Marites in the pantry, the Un-Muted Micromanager in the meeting room, Karen at the help desk,
# and at the end of the executive hall Mamser Per My Last Email, whose death clears the floor. The skywalk's and the floor's own pests lead to each.
def after_hours():
    def dress(L, flip):
        for (x0, y0, x1, y1, color) in ((20, 1, 24, 1, "mint"), (24, 10, 26, 11, "leather"), (11, 8, 14, 8, "lumen_blue"), (29, 15, 30, 16, "gold")):
            r = flip((x0, y0, x1, y1))               # a strip of colour on what each room is known by: the pantry counter, the meeting table, the help desk, the big desk
            L.flat(r[0] + 0.3, r[1] + 0.3, r[2] + 0.7, r[3] + 0.7, color, 0.556)

    build("after_hours_floor", "map.after_hours_floor", "AfterHoursFloor", False,
          furniture=[(20, 1, 24, 1), (24, 10, 26, 11), (11, 8, 14, 8), (8, 16, 10, 16), (18, 16, 20, 16), (29, 15, 30, 16)],
          spawns=[
              ("trash_signs", "monster.wet_floor_sign", 8, 1, 3, 5, 3, TRASH_SECONDS),
              ("boss_trainee", "monster.ghosting_trainee", 12, 2, 2, 2, 1, BOSS_SECONDS),
              ("trash_trolleys", "monster.runaway_trolley", 17, 1, 5, 6, 3, TRASH_SECONDS),
              ("boss_marites", "monster.marites", 26, 2, 2, 2, 1, BOSS_SECONDS),
              ("trash_cables", "monster.cable_tangle", 25, 8, 6, 2, 2, TRASH_SECONDS),
              ("boss_micromanager", "monster.unmuted_micromanager", 21, 10, 2, 2, 1, BOSS_SECONDS),
              ("trash_turnstiles", "monster.broken_turnstile", 13, 9, 4, 4, 2, TRASH_SECONDS),
              ("boss_karen", "monster.karen", 9, 10, 2, 2, 1, BOSS_SECONDS),
              ("trash_trolleys_west", "monster.runaway_trolley", 1, 8, 6, 5, 2, TRASH_SECONDS),
              ("trash_cables_hall", "monster.cable_tangle", 11, 14, 5, 5, 3, TRASH_SECONDS),
              ("boss_email", "monster.per_my_last_email", 26, 15, 2, 2, 1, BOSS_SECONDS),
          ],
          way_out_to=("map.office_floor", 30, 5),
          tiles=((0.50, 0.49, 0.47), (0.475, 0.465, 0.445)),
          palette={"d_dark": (0.13, 0.13, 0.16), "d_wall": mix("cream", "navy", 0.55), "d_carpet_a": (0.44, 0.45, 0.52),
                   "d_carpet_b": (0.47, 0.44, 0.47), "d_furniture": COLORS["hair_ash"]},
          dress=dress)


# ================================================================ Dagsa Underpass ================================================================
# The pedestrian underpass below Dagsa Avenue, entered by a stair off the skywalk's east landing. Four of the roster's things keep it: the 4:59 PM Urgent
# Revision at the first turn, the Dagsa Gridlock Leviathan in the long tunnel, the Sudden Scope Creep where the works never ended, and in the Bureau of
# Resibo's hall at the far end the Tax-Season Dragon, whose death clears the underpass. The same plan as the floor above, mirrored.
def underpass():
    def dress(L, flip):
        for (x0, y0, x1, y1) in ((7, 3, 15, 3), (17, 3, 30, 3), (19, 10, 30, 10), (1, 16, 25, 16)):
            r = flip((x0, y0, x1, y1))               # the lane line every tunnel has, down the middle of each long room
            x = r[0] + 0.5
            while x < r[2]:
                L.flat(x, r[1] + 0.46, min(x + 1.2, r[2] + 1), r[1] + 0.54, "sun", 0.012)
                x += 2.4

    build("dagsa_underpass", "map.dagsa_underpass", "DagsaUnderpass", True,
          furniture=[(21, 1, 23, 1), (13, 8, 14, 8), (3, 11, 4, 12), (9, 14, 10, 14), (18, 18, 19, 18), (29, 15, 30, 16)],
          spawns=[
              ("trash_exhaust", "monster.exhaust_cloud", 8, 1, 3, 5, 3, TRASH_SECONDS),
              ("boss_revision", "monster.urgent_revision", 12, 2, 2, 2, 1, BOSS_SECONDS),
              ("trash_turnstiles", "monster.broken_turnstile", 17, 1, 5, 6, 3, TRASH_SECONDS),
              ("boss_leviathan", "monster.gridlock_leviathan", 26, 2, 2, 2, 1, BOSS_SECONDS),
              ("trash_cables", "monster.cable_tangle", 25, 8, 6, 2, 2, TRASH_SECONDS),
              ("boss_scope", "monster.sudden_scope_creep", 21, 10, 2, 2, 1, BOSS_SECONDS),
              ("trash_escalator", "monster.stuck_escalator", 10, 9, 6, 4, 1, TRASH_SECONDS),
              ("trash_cables_west", "monster.cable_tangle", 1, 8, 6, 3, 2, TRASH_SECONDS),
              ("trash_escalators_hall", "monster.stuck_escalator", 11, 14, 6, 4, 2, TRASH_SECONDS),
              ("boss_dragon", "monster.tax_season_dragon", 26, 15, 2, 2, 1, BOSS_SECONDS),
          ],
          way_out_to=("map.skywalk", 58, 13),
          tiles=((0.335, 0.345, 0.385), (0.31, 0.32, 0.36)),
          palette={"d_dark": COLORS["b_earth"], "d_wall": COLORS["b_wall"], "d_carpet_a": (0.37, 0.38, 0.42),
                   "d_carpet_b": (0.35, 0.36, 0.40), "d_furniture": COLORS["concrete_deep"]},
          dress=dress)


# ================================================================ Coffee Break ================================================================
# The duo trial (T-1021; content/maps/coffee_break.yaml: instance: duo, ten minutes): the pantry's back rooms at break time, entered by the service door in
# the pantry of the office floor. Two bonded players only. A small plan of its own, 16 x 12 cells: the entry room (the safe zone), the kitchenette with
# spilled coffee and a jammed printer somebody wheeled in, and the store corridor behind it, where the snack trolley has got loose: catching the Runaway
# Trolley clears the trial. A fight, no puzzle. It is its own scene and picture: T-1021 made the room for them by writing the minimap pictures with two
# bits a pixel (MinimapPicture), which took about 75 KB off the pack.
def coffee_break():
    def dress(L, flip):
        L.flat(7.3, 1.3, 11.7, 1.7, "mint", 0.556)                  # the counter's top: the pantry's mint, as on the office floor
        L.flat(9.3, 8.3, 10.7, 8.7, "leather", 0.556)                # the crates in the corridor

    build("coffee_break", "map.coffee_break", "CoffeeBreak", False,
          furniture=[(7, 1, 11, 1), (9, 8, 10, 8)],
          spawns=[
              ("trash_spills", "monster.gel_slime", 6, 2, 4, 4, 3, TRASH_SECONDS),
              ("trash_printer", "monster.rock_beetle", 11, 2, 4, 4, 2, TRASH_SECONDS),
              ("trash_signs", "monster.wet_floor_sign", 6, 7, 8, 4, 2, TRASH_SECONDS),
              ("boss_trolley", "monster.runaway_trolley", 2, 8, 2, 2, 1, BOSS_SECONDS),
          ],
          way_out_to=("map.office_floor", 44, 31),
          tiles=((0.52, 0.50, 0.46), (0.495, 0.475, 0.435)),
          palette={"d_dark": (0.13, 0.13, 0.16), "d_wall": mix("cream", "bark", 0.45), "d_carpet_a": (0.50, 0.47, 0.42),
                   "d_carpet_b": (0.46, 0.48, 0.44), "d_furniture": COLORS["hair_ash"]},
          dress=dress,
          plan=(16, 12, [
              (1, 1, 4, 4),          # the entry room
              (5, 2, 5, 3),          # door
              (6, 1, 14, 5),         # the kitchenette
              (11, 6, 13, 6),        # the way south
              (1, 7, 14, 10),        # the store corridor
          ], (1, 1, 4, 4), (3, 2), (1, 2)))


for (key, make) in (("after_hours_floor", after_hours), ("dagsa_underpass", underpass), ("coffee_break", coffee_break)):
    if ONLY in ("", key):
        make()
