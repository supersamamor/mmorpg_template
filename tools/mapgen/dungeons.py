# Writes the two party dungeons' scenes (T-1020): themes/default/maps/after_hours_floor.tscn and dagsa_underpass.tscn (collision and look), and their
# .authoring.tscn (size, markers); and the duo trial's (T-1021): coffee_break.tscn, a smaller plan of its own (see coffee_break below).
#   python tools/mapgen/dungeons.py <repo root> <godot console exe> [after_hours_floor|dagsa_underpass|coffee_break]
#   then: .\client\export-maps.ps1 -Map after_hours_floor   and   .\client\export-maps.ps1 -Map dagsa_underpass   and   .\client\export-maps.ps1 -Map coffee_break
# Both are private maps (content/maps/<name>.yaml: instance: party): the server makes one instance per party. The two share one plan of rooms, 32 x 37
# cells, the second mirrored east to west: an entry room (a safe zone: the respawn cell and the way out), then five rooms and a hall in an S, each reached
# through a two-cell door. The plan below is the source: the rooms, the furniture, the spawns, the camera zones, the way out.
# T-1043 (the size ladder of D-1042): a boss stands two and a half to three players tall, so a room with a boss is at least 11 x 9 cells, the boss stands
# against the room's north wall (its body's north edge at the wall: nobody walks behind it, and it hides nobody), the doors open into the south half, and
# the room is a camera zone: inside it the client's camera is farther away (docs/MAP_AUTHORING.md "Boss rooms"). A camera zone is at most 13 cells a side.
# The walls between the three rows of rooms are four cells thick: an idle monster strolls to any walkable cell within four of where it spawned
# (balance.yaml ai.wander_radius), and through a thin wall that cell is in the next room, the long way round by the doors. As on the skywalk (skywalk.py), the collision
# is one ground box and one box per run of cells that cannot be walked (walls block the line of sight, furniture does not), and what is seen is ONE mesh
# with the colours as vertex colours (merge_look.gd) over the scene's tiled ground: 2 draw calls a map (ARCHITECTURE §9).
# The theme pack has little room left (ThemePackTests: 3 MB), so the look is small on purpose: the walls, a carpet per room, a mark where each boss
# stands, a few pieces of furniture. (The minimap pictures are two bits a cell since T-1021; the larger plan of T-1043 cost about 1.5 KB a map.)
# The camera looks north at a 50 degree pitch (§7.2): a piece h high hides 0.84 h cells north of it. The north wall is tall; every other wall is 0.6.
import base64
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from redress import COLORS, GROUND_SHADER, ROOT, Look, f, merge, mix   # noqa: E402

ONLY = sys.argv[3] if len(sys.argv) > 3 else ""
W, H = 32, 37
WANDER = 4                 # balance.yaml ai.wander_radius: how far from its spawn cell an idle monster strolls
CAMERA_SIDE = 13           # a camera zone is no wider or deeper: the server always sends 12 cells around a player (balance.yaml aoi), so the whole room is there

# ---- the rooms both maps share: inclusive cell ranges ----
ENTRY = (1, 1, 5, 5)
ROOMS = [
    ENTRY,
    (6, 2, 6, 3),          # door
    (7, 1, 17, 9),         # room 1, 11 x 9
    (18, 6, 18, 7),        # door, into the south half
    (19, 1, 30, 9),        # room 2, the large one, 12 x 9
    (27, 10, 30, 13),      # the way south, at the east wall: room 3's boss stands clear of it on the north wall
    (20, 14, 30, 22),      # room 3, 11 x 9
    (19, 19, 19, 20),      # door
    (8, 14, 18, 22),       # room 4, 11 x 9
    (7, 19, 7, 20),        # door
    (1, 14, 6, 22),        # room 5, no boss: 6 x 9
    (2, 23, 4, 26),        # the way south
    (1, 27, 30, 35),       # the hall, 30 x 9: the last boss at the east end of its north wall
]
# The rooms a boss may stand in, as camera zones (x, y, w, h): rooms 1 to 4 whole, and the east end of the hall.
ROOM_1, ROOM_2, ROOM_3, ROOM_4, HALL_END = (7, 1, 11, 9), (19, 1, 12, 9), (20, 14, 11, 9), (8, 14, 11, 9), (18, 27, 13, 9)
ARRIVAL = (3, 2)           # where the warp from outside arrives, and the respawn cell
WAY_OUT = (1, 2)           # the warp cell, on the entry room's far wall: nobody walking on into the dungeon crosses it
BOSS_SECONDS = 7200        # longer than any instance lives: a boss is fought once per instance
TRASH_SECONDS = 900


def mirror_rect(r):
    return (W - 1 - r[2], r[1], W - 1 - r[0], r[3])


def mirror_cell(c):
    return (W - 1 - c[0], c[1])


def build(name, map_id, node, mirrored, furniture, spawns, way_out_to, tiles, palette, dress, plan=None, bodies=None, cameras=()):
    """furniture: inclusive rects of low pieces; spawns: (name, monster, x, y, w, h, count, respawn); way_out_to: (map id, x, y).
    plan (T-1021): a plan of rooms of its own, (width, height, rooms, entry, arrival, way out); without one, the two dungeons' shared plan. Not with mirrored.
    bodies (T-1043): spawn name -> the monster's hit_radius in content (DungeonContentTests compares): the mark on the floor is its body, and the body's
    north edge is at a wall. cameras (T-1043): camera zones, (x, y, w, h, distance scale); with any, every boss must stand in one, at its north wall."""
    bodies = bodies or {}
    assert plan is None or not mirrored
    W, H, plan_rooms, plan_entry, plan_arrival, plan_way_out = plan or (globals()["W"], globals()["H"], ROOMS, ENTRY, ARRIVAL, WAY_OUT)
    flip_r = mirror_rect if mirrored else (lambda r: r)
    flip_c = mirror_cell if mirrored else (lambda c: c)
    rooms = [flip_r(r) for r in plan_rooms]
    furniture = [flip_r(r) for r in furniture]
    arrival, way_out, entry = flip_c(plan_arrival), flip_c(plan_way_out), flip_r(plan_entry)
    spawns = [(n, m) + (flip_r((x, y, x + w - 1, y + h - 1))[0], y, w, h, c, s) for (n, m, x, y, w, h, c, s) in spawns]
    cameras = [(flip_r((x, y, x + w - 1, y + h - 1))[0], y, w, h, scale) for (x, y, w, h, scale) in cameras]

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
    # T-1043: a camera zone covers floor, is small enough for the AOI and overlaps no other; a boss stands in one, the north edge of its body at a wall.
    for i, (x, y, w, h, scale) in enumerate(cameras):
        assert w <= CAMERA_SIDE and h <= CAMERA_SIDE and 1.0 <= scale <= 2.5, (name, "camera zone", x, y, w, h, scale)
        assert all(walkable(cx, cy) or grid[cy][cx] == "b" for cy in range(y, y + h) for cx in range(x, x + w)), (name, "camera zone off the floor", x, y)
        assert not any(x < ox + ow and ox < x + w and y < oy + oh and oy < y + h for (ox, oy, ow, oh, _) in cameras[:i]), (name, "camera zones overlap", x, y)
    for (spawn, _, x, y, w, h, _, seconds) in spawns:
        if cameras and seconds >= BOSS_SECONDS:
            r = bodies.get(spawn, 0)
            assert any(zx <= x and x + w <= zx + zw and zy <= y and y + h <= zy + zh for (zx, zy, zw, zh, _) in cameras), (name, spawn, "no camera zone")
            assert all(grid[y - r - 1][cx] == "#" for cx in range(x, x + w)), (name, spawn, "not at a north wall")
            # Wherever it may stroll (WANDER cells from any cell of its area) is a short walk away: not a cell of the next room behind a wall.
            steps, queue = {(cx, cy): 0 for cy in range(y, y + h) for cx in range(x, x + w)}, [(cx, cy) for cy in range(y, y + h) for cx in range(x, x + w)]
            while queue:
                cx, cy = queue.pop(0)
                for dx in (-1, 0, 1):
                    for dy in (-1, 0, 1):
                        n = (cx + dx, cy + dy)
                        if walkable(*n) and n not in steps and (dx == 0 or dy == 0 or (walkable(cx + dx, cy) and walkable(cx, cy + dy))):
                            steps[n] = steps[(cx, cy)] + 1
                            queue.append(n)
            far = [(cx, cy) for cy in range(y - WANDER, y + h + WANDER) for cx in range(x - WANDER, x + w + WANDER) if walkable(cx, cy) and steps[(cx, cy)] > 2 * WANDER]
            assert not far, (name, spawn, "a stroll would leave the room", far)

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
    for (spawn, _, x, y, w, h, _, seconds) in spawns:     # where a boss stands: hazard paint under its 2 x 2 cells and, for a wide one, its body (hit_radius)
        if seconds >= BOSS_SECONDS:
            r = bodies.get(spawn, 0)
            L.flat(x - r - 0.4, y - r - 0.4, x + w + r + 0.4, y + h + r + 0.4, "amber", 0.014)
            L.flat(x - r - 0.25, y - r - 0.25, x + w + r + 0.25, y + h + r + 0.25, "d_carpet_a", 0.016)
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
    for i, (x, y, w, h, scale) in enumerate(cameras):
        a.append('[node name="Zone_camera_%d" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "zone"\nmetadata/map_zone_kind = "camera"\nmetadata/map_w = %d\nmetadata/map_h = %d\nmetadata/map_camera_distance_scale = %s'
                 % (i + 1, t3(x + 0.5, 0, y + 0.5), w, h, "%.2f" % scale))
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
        for (x0, y0, x1, y1, color) in ((20, 1, 22, 1, "mint"), (24, 18, 26, 19, "leather"), (15, 14, 18, 14, "lumen_blue"), (29, 27, 30, 28, "gold")):
            r = flip((x0, y0, x1, y1))               # a strip of colour on what each room is known by: the pantry counter, the meeting table, the help desk, the big desk
            L.flat(r[0] + 0.3, r[1] + 0.3, r[2] + 0.7, r[3] + 0.7, color, 0.556)

    build("after_hours_floor", "map.after_hours_floor", "AfterHoursFloor", False,
          furniture=[(20, 1, 22, 1), (24, 18, 26, 19), (15, 14, 18, 14), (5, 31, 6, 31), (15, 31, 17, 31), (29, 27, 30, 28)],
          spawns=[      # the trash in the south half of a room, the boss at its north wall
              ("trash_signs", "monster.wet_floor_sign", 8, 5, 4, 4, 3, TRASH_SECONDS),
              ("boss_trainee", "monster.ghosting_trainee", 13, 1, 2, 2, 1, BOSS_SECONDS),
              ("trash_trolleys", "monster.runaway_trolley", 20, 5, 5, 4, 3, TRASH_SECONDS),
              ("boss_marites", "monster.marites", 25, 1, 2, 2, 1, BOSS_SECONDS),
              ("trash_cables", "monster.cable_tangle", 25, 20, 5, 2, 2, TRASH_SECONDS),
              ("boss_micromanager", "monster.unmuted_micromanager", 23, 14, 2, 2, 1, BOSS_SECONDS),
              ("trash_turnstiles", "monster.broken_turnstile", 14, 18, 4, 4, 2, TRASH_SECONDS),
              ("boss_karen", "monster.karen", 11, 14, 2, 2, 1, BOSS_SECONDS),
              ("trash_trolleys_west", "monster.runaway_trolley", 1, 14, 6, 5, 2, TRASH_SECONDS),
              ("trash_cables_hall", "monster.cable_tangle", 8, 29, 5, 5, 3, TRASH_SECONDS),
              ("boss_email", "monster.per_my_last_email", 24, 27, 2, 2, 1, BOSS_SECONDS),
          ],
          # The five people are 4.4 to 4.9 cells tall on the ladder and Mamser 5.3 (6.3 with the pen): 1.8 times the distance shows a model 5.2 tall five cells
          # north of the player, 2.0 times one 5.3 tall six cells north (CameraMath.VisibleHeight; ARCHITECTURE §7.2 "Camera zones").
          cameras=[ROOM_1 + (1.8,), ROOM_2 + (1.8,), ROOM_3 + (1.8,), ROOM_4 + (1.8,), HALL_END + (2.0,)],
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
        for (x0, y0, x1, y1) in ((7, 6, 17, 6), (19, 6, 30, 6), (20, 19, 30, 19), (1, 32, 30, 32)):
            r = flip((x0, y0, x1, y1))               # the lane line every tunnel has, down the middle of each long room
            x = r[0] + 0.5
            while x < r[2]:
                L.flat(x, r[1] + 0.46, min(x + 1.2, r[2] + 1), r[1] + 0.54, "sun", 0.012)
                x += 2.4

    build("dagsa_underpass", "map.dagsa_underpass", "DagsaUnderpass", True,
          furniture=[(20, 1, 21, 1), (10, 22, 11, 22), (3, 21, 4, 22), (9, 27, 10, 27), (15, 35, 16, 35), (29, 34, 30, 35)],
          spawns=[      # a wide boss stands its hit_radius off the north wall, so its body's edge is at the wall
              ("trash_exhaust", "monster.exhaust_cloud", 8, 5, 4, 4, 3, TRASH_SECONDS),
              ("boss_revision", "monster.urgent_revision", 13, 2, 2, 2, 1, BOSS_SECONDS),
              ("trash_turnstiles", "monster.broken_turnstile", 20, 5, 5, 4, 3, TRASH_SECONDS),
              ("boss_leviathan", "monster.gridlock_leviathan", 24, 2, 2, 2, 1, BOSS_SECONDS),
              ("trash_cables", "monster.cable_tangle", 25, 20, 5, 2, 2, TRASH_SECONDS),
              ("boss_scope", "monster.sudden_scope_creep", 23, 15, 2, 2, 1, BOSS_SECONDS),
              ("trash_escalator", "monster.stuck_escalator", 10, 17, 6, 4, 1, TRASH_SECONDS),
              ("trash_cables_west", "monster.cable_tangle", 1, 14, 6, 3, 2, TRASH_SECONDS),
              ("trash_escalators_hall", "monster.stuck_escalator", 8, 29, 6, 4, 2, TRASH_SECONDS),
              ("boss_dragon", "monster.tax_season_dragon", 24, 29, 2, 2, 1, BOSS_SECONDS),
          ],
          bodies={"boss_revision": 1, "boss_leviathan": 1, "boss_scope": 1, "boss_dragon": 2},
          # The four things are 4.2 to 5.7 cells tall on the ladder (the placeholders stand lower: THEMES §2); the Scope Creep (grown) and the Dragon are the
          # 5.7, so their rooms are 2.0. No boss in room 4, so it keeps the usual camera.
          cameras=[ROOM_1 + (1.8,), ROOM_2 + (1.8,), ROOM_3 + (2.0,), HALL_END + (2.0,)],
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
