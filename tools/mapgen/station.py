# Writes Sinag Central Station and Train Depot's two scenes (T-1069): themes/default/maps/central_station.tscn (collision and look) and
# central_station.authoring.tscn (size, markers).
#   python tools/mapgen/station.py <repo root> <godot console exe>      then: the headless export of the map (docs/MAP_AUTHORING.md "A station and a depot")
# The hunting map for levels 35 to 50, entered from the skywalk's far end (map.skywalk, its east wall): the station's terminus concourse in the west (the
# ticket machines, the ticket booth, the departures board), a row of ticket gates, three platforms between four tracks, and east of a depot fence the train
# depot (the maintenance bays, the signal gantry, the crane, the yard with its points and the dead-end siding where a coach came off the rails).
# The plan below is the source: a grid of cells ('.' floor, '#' a wall, which blocks the line of sight, 'b' something low that cannot be walked: the gates,
# the fence, the platform edge; 't' a track bed: blocked, open to the line of sight, drawn dark between the platforms' white edges), the markers, and the look. As on the
# rooftop (rooftop.py, whose writer this follows), the collision is one ground box and one box per run of cells that cannot be walked: the walls on a body
# that blocks the line of sight, the rest (gates, fence, tracks) on one that does not. What is seen is ONE mesh with the colours as vertex colours
# (merge_look.gd), built with the pieces and the check of redress.py, and the scene's tiled plane: 2 draw calls (ARCHITECTURE §9).
# The game's theme draws this map in its own look (office_maps.py "Sinag Central Station", D-1074) with the D-1070 hero props; this is the template's.
# The camera looks north at a 50 degree pitch (§7.2): a piece h high hides 0.84 h cells north of it. So the tall things (the parked train car, the gantry,
# the crane, the booth and the departures board) stand against the north wall on cells that cannot be walked, and everything south of the floor is low.
import base64
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from redress import COLORS, GROUND_SHADER, ROOT, Look, f, merge, mix   # noqa: E402  (redress.py reads the repo root and the Godot binary from the same arguments)

NAME, MAP_ID = "central_station", "map.central_station"
W, H = 48, 30

grid = [["." for _ in range(W)] for _ in range(H)]


def cells(x0, y0, x1, y1, mark):
    for y in range(y0, y1 + 1):
        for x in range(x0, x1 + 1):
            grid[y][x] = mark


# ---- the shell: the north wall (the backdrop), the west and east walls, a low edge along the south ----
cells(0, 0, W - 1, 0, "#")
cells(0, 0, 0, H - 1, "#")
cells(W - 1, 0, W - 1, H - 1, "#")
cells(0, H - 1, W - 1, H - 1, "b")

# ---- the terminus concourse (x 1..12): the ticket booth against the north wall; the ticket gates (x 13) between it and the platforms ----
CONCOURSE = (1, 1, 12, 28)
BOOTH = (8, 1, 10, 3)                 # the ticket booth, a hero prop of the game's theme: tall, so against the north wall
cells(*BOOTH, "#")
BOARD = (3, 6)                        # the departures board (x from, to): in a niche of the north wall, a hero prop of the game's theme
cells(BOARD[0], 1, BOARD[1], 1, "#")
GATES = 13                            # the row of ticket gates, low, with a way through at each platform's head and to the south hall
cells(GATES, 1, GATES, 28, "b")
GATE_GAPS = [(11, 12), (17, 17), (23, 25)]
for (a, b) in GATE_GAPS:
    cells(GATES, a, GATES, b, ".")

# ---- the tracks (blocked, low) and the platforms between them, x 14..46; the depot fence (x 31) with a gate at each platform and the hall ----
TRACKS = [(1, 2), (8, 9), (14, 15)]   # the rows of each track: T1 along the north wall (it ends at the crane's foot), T2, T3
for (a, b) in TRACKS:
    cells(14, a, 42 if a == 1 else W - 2, b, "t")
PLATFORM_A = (14, 3, 30, 7)           # the far platform: closed at its west head; reached across the depot
PLATFORM_B = (14, 10, 30, 13)
PLATFORM_C = (14, 16, 30, 18)
cells(14, 19, 30, 19, "b")            # platform C's south edge, a low rail with the stairs down to the south hall in its middle
STAIRS_DOWN = (21, 23)
cells(STAIRS_DOWN[0], 19, STAIRS_DOWN[1], 19, ".")
HALL = (14, 20, 30, 28)               # the south hall under the platforms: luggage and lost property
TRAIN = (16, 25)                      # the parked train car on T1 (x from, to): 10 long, a hero prop of the game's theme
FENCE = 31
cells(FENCE, 3, FENCE, 28, "b")
FENCE_GAPS = [(5, 5), (11, 12), (17, 17), (24, 25)]
for (a, b) in FENCE_GAPS:
    cells(FENCE, a, FENCE, b, ".")
CROSSINGS = (40, 41)                  # the depot's level crossing over T2 and T3 (x from, to): the only way between its strips
for (a, b) in TRACKS[1:]:
    cells(CROSSINGS[0], a, CROSSINGS[1], b, ".")

# ---- the depot (x 32..46): its north strip, the maintenance bays, the yard with a dead-end siding; the crane against the north wall ----
GANTRY = (36, 39)                     # the signal gantry over T1 (x from, to)
CRANE = (43, 1, 46, 2)                # the crane's foot, a hero prop of the game's theme
cells(*CRANE, "#")
SIDING = (36, 26, W - 2, 27)          # the dead-end siding where the coach came off the rails
cells(*SIDING, "t")
BUFFER = (35, 26, 35, 27)             # the buffer stop at its west end
cells(*BUFFER, "#")
DRUMS = [(33, 20), (34, 20), (45, 17), (45, 18)]   # oil drums, low
for (x, y) in DRUMS:
    grid[y][x] = "b"

LANDING = (1, 22, 6, 6)               # x, y, w, h: the safe zone inside the skywalk's door
RESPAWN = (3, 24)
DOOR = (0, 25)                        # the warp to the skywalk: in the west wall, one step off the landing
grid[DOOR[1]][DOOR[0]] = "."
ARRIVAL = (2, 25)                     # where the skywalk's door lets out
SKYWALK = ("map.skywalk", 61, 11)     # and where this door lets out on the skywalk: its east landing, beside its new door

SPAWNS = [   # name, monster, x, y, w, h, count, respawn seconds
    ("pass_concourse", "monster.demagnetized_pass", 3, 7, 9, 11, 5, 15),
    ("ticket_machines", "monster.ticket_machine", 1, 1, 8, 5, 4, 18),
    ("doors_platform_b", "monster.closing_door", 14, 10, 17, 4, 5, 18),
    ("backpacks_hall", "monster.overstuffed_backpack", 14, 20, 17, 5, 4, 20),
    ("rats_platform_c", "monster.platform_rat", 15, 16, 14, 3, 4, 15),
    ("rats_hall", "monster.platform_rat", 22, 25, 9, 4, 3, 15),
    ("carts_bays", "monster.maintenance_cart", 32, 10, 15, 4, 4, 18),
    ("sparks_north", "monster.third_rail_spark", 32, 3, 15, 5, 4, 18),
    ("signals_yard", "monster.signal_light", 32, 16, 6, 8, 3, 20),
    ("switches_yard", "monster.track_switch", 38, 16, 9, 4, 4, 20),
    ("coach_siding", "monster.derailed_coach", 38, 21, 7, 4, 1, 600),
    ("last_trip_platform_a", "monster.last_trip", 15, 3, 15, 5, 1, 900),
]


def walkable(x, y):
    return 0 <= x < W and 0 <= y < H and grid[y][x] == "."


# ---- checks on the plan itself: everything is reached from the respawn cell, markers stand on the floor, spawn areas are off the landing ----
seen = {RESPAWN}
queue = [RESPAWN]
while queue:
    x, y = queue.pop()
    for dx in (-1, 0, 1):
        for dy in (-1, 0, 1):
            n = (x + dx, y + dy)
            if walkable(*n) and n not in seen and (dx == 0 or dy == 0 or (walkable(x + dx, y) and walkable(x, y + dy))):
                seen.add(n)
                queue.append(n)
unreached = [(x, y) for y in range(H) for x in range(W) if walkable(x, y) and (x, y) not in seen]
assert not unreached, unreached
for cell in (RESPAWN, ARRIVAL, DOOR):
    assert walkable(*cell), cell
lx, ly, lw, lh = LANDING
in_landing = lambda cx, cy: lx <= cx < lx + lw and ly <= cy < ly + lh   # noqa: E731
assert in_landing(*RESPAWN) and in_landing(*ARRIVAL) and not in_landing(*DOOR)
for (name, monster, x, y, w, h, count, _) in SPAWNS:
    free = [(cx, cy) for cy in range(y, y + h) for cx in range(x, x + w) if walkable(cx, cy)]
    assert len(free) >= count * 4, (name, len(free))
    assert not any(in_landing(cx, cy) for (cx, cy) in free), name
    # a monster spawns beyond sight (6 at the most) of the arrival cell
    assert min(max(abs(cx - ARRIVAL[0]), abs(cy - ARRIVAL[1])) for (cx, cy) in free) > 6, name
# the tall things stand on cells that cannot be walked, against the north wall
assert all(grid[1][x] == "t" for x in range(TRAIN[0], TRAIN[1] + 1)) and all(grid[1][x] == "t" for x in range(GANTRY[0], GANTRY[1] + 1))

sketch = [row[:] for row in grid]
for y in range(ly, ly + lh):
    for x in range(lx, lx + lw):
        sketch[y][x] = "s"
sketch[RESPAWN[1]][RESPAWN[0]] = "*"
sketch[DOOR[1]][DOOR[0]] = "W"
print("\n".join("".join(r) for r in sketch))


def runs(marks):
    """The cells with one of these marks as rectangles: runs along a row, joined with the same run in the rows below."""
    out, open_runs = [], {}
    for y in range(H + 1):
        row, x = {}, 0
        while y < H and x < W:
            if grid[y][x] in marks:
                start = x
                while x < W and grid[y][x] in marks:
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


# ---- the look: the template's, in its palette (the game's theme has its own) ----
COLORS.update({
    "terrazzo": (0.86, 0.82, 0.72),
    "terrazzo_joint": (0.74, 0.66, 0.46),
    "platform": (0.70, 0.70, 0.68),
    "hall": (0.62, 0.60, 0.57),
    "tactile": (0.92, 0.76, 0.24),
    "edge_cap": (0.88, 0.88, 0.86),
    "ballast": (0.34, 0.35, 0.38),
    "sleeper": (0.40, 0.33, 0.27),
    "rail": (0.66, 0.68, 0.72),
    "depot": (0.52, 0.52, 0.50),
    "bay_line": (0.86, 0.70, 0.30),
    "station_wall": (0.24, 0.30, 0.44),
    "brass": (0.79, 0.64, 0.29),
    "hivis": (1.0, 0.54, 0.12),
    "rust": (0.71, 0.40, 0.23),
    "signal_red": (0.84, 0.27, 0.24),
    "signal_green": (0.25, 0.68, 0.42),
})
TILES = ((0.30, 0.32, 0.38), (0.28, 0.30, 0.36))   # what the scene's tiled plane shows round the map: the city at night

cell_bytes = bytes((1 if grid[y][x] == "." else 2 if grid[y][x] == "#" else 0) for y in range(H) for x in range(W))
L = Look(NAME, {"width": W, "height": H, "cells": base64.b64encode(cell_bytes).decode(), "npcs": [], "warps": [{"cell": {"x": DOOR[0], "y": DOOR[1]}}]})


def area(a, color, y=0.0):
    L.flat(a[0], a[1], a[2] + 1, a[3] + 1, color, y)


# The floors: the concourse's terrazzo with brass joints every four cells, the platforms with a yellow tactile strip and a white cap along each edge,
# the depot's concrete with yellow bay lines, the south hall.
area(CONCOURSE, "terrazzo", 0.004)
for x in range(5, 13, 4):
    L.flat(x - 0.03, 1, x + 0.03, 29, "terrazzo_joint", 0.008)
for z in range(5, 29, 4):
    L.flat(1, z - 0.03, 13, z + 0.03, "terrazzo_joint", 0.008)
for p in (PLATFORM_A, PLATFORM_B, PLATFORM_C):
    area(p, "platform", 0.004)
    for (z, s) in ((p[1], 1), (p[3] + 1, -1)):
        L.flat(p[0], min(z, z + s * 0.12), p[2] + 1, max(z, z + s * 0.12), "edge_cap", 0.008)
        L.flat(p[0], min(z + s * 0.3, z + s * 0.5), p[2] + 1, max(z + s * 0.3, z + s * 0.5), "tactile", 0.008)
area(HALL, "hall", 0.004)
area((14, 19, 30, 19), "platform", 0.002)
L.flat(32, 3, 47, 29, "depot", 0.004)
for x in range(34, 47, 3):
    L.flat(x - 0.05, 10, x + 0.05, 14, "bay_line", 0.008)
L.flat(32, 21, 47, 21.08, "bay_line", 0.008)

# The tracks: dark ballast, sleepers every cell, two low rails (the bed reads as sunk by its tone and the platforms' white edges: the ground is level, §7.2);
# the level crossing's boards over T2 and T3.
for (x0, y0, x1, y1) in runs("t"):
    L.flat(x0, y0, x1 + 1, y1 + 1, "ballast", 0.004)
    for x in range(x0, x1 + 1):
        L.flat(x + 0.35, y0 + 0.15, x + 0.65, y1 + 0.85, "sleeper", 0.008)
    for z in (y0 + 0.55, y1 + 0.45):
        L.box(x0, 0, z - 0.05, x1 + 1, 0.1, z + 0.05, "rail", "t")
for (a, b) in TRACKS[1:]:
    L.flat(CROSSINGS[0], a, CROSSINGS[1] + 1, b + 1, "sleeper", 0.006)

# The landing: the welcome court's warm tone with a blue border, as every safe landing has it; the respawn's sun; the door's arrow and frame.
(sx, sy, sw, sh) = LANDING
L.flat(sx, sy, sx + sw, sy + sh, "court", 0.012)
for (x0, z0, x1, z1) in ((sx, sy, sx + sw, sy + 0.14), (sx, sy + sh - 0.14, sx + sw, sy + sh), (sx, sy, sx + 0.14, sy + sh), (sx + sw - 0.14, sy, sx + sw, sy + sh)):
    L.flat(x0, z0, x1, z1, "lumen_blue", 0.016)
L.sunburst(RESPAWN[0] + 0.5, RESPAWN[1] + 0.5, 0.9, 0.02, "sun", "gold", 8)
dx, dy = DOOR
L.flat(dx + 1.0, dy, dx + 2.0, dy + 1.0, "lumen_blue", 0.02)
L.poly([(dx + 1.75, 0.022, dy + 0.2), (dx + 1.75, 0.022, dy + 0.8), (dx + 1.3, 0.022, dy + 0.5)], (0, 1, 0), "white")

# The walls: the north wall tall (the backdrop: it hides nothing), the side walls 1.2 with the door in the west one, the booth and the crane's foot.
L.box(0, 0, 0, W, 2.2, 1, "station_wall", "ts")
L.box(0, 2.2, 0, W, 2.3, 1, "brass", "ts")
for (x0, y0, x1, y1) in runs("#"):
    if y0 == 0:
        continue
    if (x0, y0, x1, y1) == (BOARD[0], 1, BOARD[1], 1):                                   # the departures board's niche: dark, with lit rows
        L.box(x0, 0, y0, x1 + 1, 2.0, y0 + 0.9, "ink", "ts")
        for i in range(4):
            L.box(x0 + 0.3, 1.1 + i * 0.2, y0 + 0.9, x1 + 0.7, 1.2 + i * 0.2, y0 + 0.92, "sun" if i % 2 else "amber", "s", glow=True)
        continue
    if (x0, y0, x1, y1) == (BOOTH[0], BOOTH[1], BOOTH[2], BOOTH[3]):
        L.box(x0 + 0.05, 0, y0, x1 + 0.95, 1.9, y1 + 0.95, "brass", "tsew")
        L.box(x0 + 0.3, 0.9, y1 + 0.95, x1 + 0.7, 1.5, y1 + 0.97, "glass", "s", glow=True)
        continue
    if x0 == x1 == 0 or x0 == x1 == W - 1:
        L.box(x0, 0, y0, x1 + 1, 1.2, y1 + 1, "station_wall", "te" if x0 == 0 else "tw")
        continue
    L.box(x0 + 0.1, 0, y0 + 0.1, x1 + 0.9, 1.0, y1 + 0.9, "rust", "tsew")             # the crane's foot and the buffer stop
L.box(CRANE[0] + 1.4, 1.0, 1.2, CRANE[0] + 1.6, 2.8, 1.4, "hivis", "tsew")
L.box(CRANE[0] + 0.2, 2.8, 1.1, CRANE[2] + 0.8, 3.0, 1.5, "hivis", "tsew")

# The low runs: the ticket gates (grey with a green light), the depot fence (hi-vis posts), the platform edge rail, the drums, the south edge.
for (x0, y0, x1, y1) in runs("b"):
    if x0 == x1 == GATES:
        L.box(x0 + 0.3, 0, y0, x0 + 0.7, 0.9, y1 + 1, "steel", "tsew")
        for y in range(y0, y1 + 1):
            L.box(x0 + 0.35, 0.9, y + 0.4, x0 + 0.65, 0.95, y + 0.6, "signal_green", "t", glow=True)
    elif x0 == x1 == FENCE:
        L.box(x0 + 0.45, 0.6, y0, x0 + 0.55, 0.7, y1 + 1, "steel_deep", "tsew")
        for y in range(y0, y1 + 1, 2):
            L.box(x0 + 0.4, 0, y + 0.4, x0 + 0.6, 0.8, y + 0.6, "hivis", "tsew")
    elif y0 == y1 == H - 1:
        L.box(x0, 0, y0, x1 + 1, 0.4, y1 + 1, "station_wall", "ts")
    elif y0 == y1 == 19:
        L.box(x0, 0, y0 + 0.4, x1 + 1, 0.7, y0 + 0.6, "brass", "tsew")
    else:
        for x in range(x0, x1 + 1):
            for y in range(y0, y1 + 1):
                L.cyl(x + 0.5, y + 0.5, 0.35, 0, 0.8, "rust", 6)

# The signal gantry over T1: two posts and a beam, red and green lamps (template stand-in for the game theme's hero prop).
L.post(GANTRY[0] + 0.2, 1.5, 0, 2.4, "steel_deep", 0.07)
L.post(GANTRY[1] + 0.8, 1.5, 0, 2.4, "steel_deep", 0.07)
L.box(GANTRY[0], 2.3, 1.4, GANTRY[1] + 1, 2.45, 1.6, "steel_deep", "tsew")
L.box(GANTRY[0] + 1.2, 1.9, 1.6, GANTRY[0] + 1.5, 2.25, 1.65, "signal_red", "s", glow=True)
L.box(GANTRY[0] + 2.5, 1.9, 1.6, GANTRY[0] + 2.8, 2.25, 1.65, "signal_green", "s", glow=True)
# The parked train car on T1 (stand-in): a long navy body with a brass band and lit windows.
L.box(TRAIN[0], 0, 1.2, TRAIN[1] + 1, 1.5, 2.8, "navy", "tsew")
L.box(TRAIN[0], 0.55, 2.8, TRAIN[1] + 1, 0.65, 2.82, "brass", "s")
for x in range(TRAIN[0], TRAIN[1] + 1, 2):
    L.box(x + 0.3, 0.8, 2.8, x + 1.5, 1.25, 2.82, "glass", "s", glow=True)

for cell in L.warps:
    L.warp_pad(cell)

if L.problems:
    raise SystemExit(NAME + ": the look disagrees with the plan:\n  " + "\n  ".join(L.problems))

# ---- writing ----
subs, nodes = [], []


def t3(x, y, z):
    return "Transform3D(1, 0, 0, 0, 1, 0, 0, 0, 1, %s, %s, %s)" % (f(x), f(y), f(z))


subs.append('[sub_resource type="BoxShape3D" id="ground_shape"]\nsize = Vector3(%d, 1, %d)' % (W, H))
subs.append(GROUND_SHADER % tuple(f(v) for v in TILES[0] + TILES[1]))
subs.append('[sub_resource type="ShaderMaterial" id="ground_mat"]\nrender_priority = 0\nshader = SubResource("checker")\nshader_parameter/a = null\nshader_parameter/b = null')
subs.append('[sub_resource type="PlaneMesh" id="ground_mesh"]\nmaterial = SubResource("ground_mat")\nsize = Vector2(%d, %d)' % (W + 40, H + 36))
subs.append('[sub_resource type="StandardMaterial3D" id="look_mat"]\nvertex_color_use_as_albedo = true\nmetallic_specular = 0.0')
subs.append('[sub_resource type="ArrayMesh" id="look_mesh"]\n' + merge(L.plan).replace('"index_count"', '"material": SubResource("look_mat"),\n"index_count"', 1))

nodes.append('[node name="CentralStation" type="Node3D"]')
nodes.append('[node name="Ground" type="StaticBody3D" parent="."]\ntransform = %s' % t3(W / 2, -0.5, H / 2))
nodes.append('[node name="Shape" type="CollisionShape3D" parent="Ground"]\nshape = SubResource("ground_shape")')
nodes.append('[node name="Mesh" type="MeshInstance3D" parent="Ground"]\ntransform = %s\nmesh = SubResource("ground_mesh")' % t3(0, 0.5, 0))

HEIGHTS = {"#": 2.0, "b": 0.5, "t": 0.5}   # collision only (a track bed is drawn flat; its box only keeps its cells blocked)
SINK = 0.2
shapes = {}


def body(name, marks, meta):
    nodes.append('[node name="%s" type="StaticBody3D" parent="."]\ntransform = %s\n%s' % (name, t3(0, 0, 0), meta))
    count = 0
    for mark in marks:
        for (x0, y0, x1, y1) in runs(mark):
            sx, sz, sy = x1 - x0 + 1, y1 - y0 + 1, HEIGHTS[mark] + SINK
            key = (sx, sy, sz)
            if key not in shapes:
                shapes[key] = "box_%d" % len(shapes)
                subs.append('[sub_resource type="BoxShape3D" id="%s"]\nsize = Vector3(%s, %s, %s)' % (shapes[key], f(sx), f(sy), f(sz)))
            count += 1
            nodes.append('[node name="%s%d" type="CollisionShape3D" parent="%s"]\ntransform = %s\nshape = SubResource("%s")'
                         % (name, count, name, t3(x0 + sx / 2, (HEIGHTS[mark] - SINK) / 2, y0 + sz / 2), shapes[key]))
    return count


walls = body("Walls", ["#"], "metadata/map_walkable = false\nmetadata/map_blocks_los = true")
low = body("LowObstacles", ["b", "t"], "metadata/map_walkable = false")
nodes.append('[node name="Decoration" type="Node3D" parent="."]')
nodes.append('[node name="Look" type="MeshInstance3D" parent="Decoration"]\nmesh = SubResource("look_mesh")')

maps = os.path.join(ROOT, "themes", "default", "maps")
path = os.path.join(maps, NAME + ".tscn")
with open(path, "w", newline="\n", encoding="utf-8") as out:
    out.write("[gd_scene format=4]\n\n" + "\n\n".join(subs) + "\n\n" + "\n\n".join(nodes) + "\n")

a = ['[gd_scene format=3]', '[ext_resource type="PackedScene" path="res://themes/default/maps/%s.tscn" id="1_visual"]' % NAME,
     '[node name="CentralStationAuthoring" type="Node3D"]\nmetadata/map_id = "%s"\nmetadata/map_width = %d\nmetadata/map_height = %d\nmetadata/map_slope_limit_degrees = 40.0' % (MAP_ID, W, H),
     '[node name="Visual" parent="." instance=ExtResource("1_visual")]', '[node name="Markers" type="Node3D" parent="."]']
for (name, monster, x, y, w, h, count, respawn) in SPAWNS:
    a.append('[node name="Spawn_%s" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "spawn"\nmetadata/map_monster_id = "%s"\nmetadata/map_w = %d\nmetadata/map_h = %d\nmetadata/map_count = %d\nmetadata/map_respawn_seconds = %s'
             % (name, t3(x + 0.5, 0, y + 0.5), monster, w, h, count, "%.1f" % respawn))
a.append('[node name="Warp_skywalk" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "warp"\nmetadata/map_target_map_id = "%s"\nmetadata/map_target_x = %d\nmetadata/map_target_y = %d'
         % (t3(DOOR[0] + 0.5, 0, DOOR[1] + 0.5), SKYWALK[0], SKYWALK[1], SKYWALK[2]))
a.append('[node name="Zone_safe_landing" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "zone"\nmetadata/map_zone_kind = "safe"\nmetadata/map_w = %d\nmetadata/map_h = %d'
         % (t3(lx + 0.5, 0, ly + 0.5), lw, lh))
with open(os.path.join(maps, NAME + ".authoring.tscn"), "w", newline="\n", encoding="utf-8") as out:
    out.write("\n\n".join(a) + "\n")
print("%s: %d pieces in one mesh, %d vertices (%d overhead); collision shapes: %d walls, %d low and track; %d bytes"
      % (NAME, L.count(), L.vertices, L.overhead, walls, low, os.path.getsize(path)))
