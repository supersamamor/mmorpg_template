# Writes Sinag Tower Rooftop's two scenes (T-1065): themes/default/maps/tower_rooftop.tscn (collision and look) and tower_rooftop.authoring.tscn (size, markers).
#   python tools/mapgen/rooftop.py <repo root> <godot console exe>      then: the headless export of the map (docs/MAP_AUTHORING.md "A rooftop and a server room")
# The hunting map for levels 22 to 35, above the office floor (map.office_floor, Sinag Tower 12F): an open rooftop (aircon units, water tanks, antennas, a helipad)
# and, east of it, the chilled server-room wing (rows of racks, a cable corridor, the helpdesk's hall, the UPS bay and the core room). It is reached by the office
# floor's fire stairs and comes out of a hatch on the south edge of the roof, beside a safe landing.
# The plan below is the source: a grid of cells ('.' floor, '#' a wall or a rack, which blocks the line of sight, 'b' something low that cannot be walked: the
# parapet, the aircon units, the masts' footings), the markers, and the look. As on the skywalk (skywalk.py, whose writer this follows), the collision is one
# ground box and one box per run of cells that cannot be walked: the walls and racks on a body that blocks the line of sight, the rest on one that does not
# (a parapet stops nobody's look or shot). What is seen is ONE mesh with the colours as vertex colours (merge_look.gd), built with the pieces and the check of
# redress.py; the scene's tiled plane is the city twelve floors down, so the map is 2 draw calls (ARCHITECTURE §9).
# The camera looks north at a 50 degree pitch (§7.2): a piece h high hides 0.84 h cells north of it. So the water tanks stand against the north edge, the
# wing's walls are low wherever a walkable cell lies north of them (a sill, as on the office floor), the racks run north to south, and the parapet is low.
# The theme pack has a size budget (ThemePackTests): pieces are spare with their vertices, as in redress.py.
import base64
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from redress import COLORS, GROUND_SHADER, ROOT, Look, f, merge, mix   # noqa: E402  (redress.py reads the repo root and the Godot binary from the same arguments)

NAME, MAP_ID = "tower_rooftop", "map.tower_rooftop"
W, H = 44, 29
CITY = -12.0             # the street, twelve floors down: the scene's tiled plane

grid = [["." for _ in range(W)] for _ in range(H)]


def cells(x0, y0, x1, y1, mark):
    for y in range(y0, y1 + 1):
        for x in range(x0, x1 + 1):
            grid[y][x] = mark


# ---- the rooftop (x 0..23): a parapet all round, the hatch of the fire stairs in its south edge ----
ROOF = (1, 1, 23, 27)
cells(0, 0, 23, 0, "b")        # the parapet
cells(0, 0, 0, 28, "b")
cells(0, 28, 23, 28, "b")
WATER_TANKS = [(14, 1, 16, 2), (18, 1, 20, 2)]   # two tanks on stands against the north parapet: tall, so nothing stands north of them
for t in WATER_TANKS:
    cells(*t, "#")
AIRCON = [(2, 4, 4, 4), (6, 4, 8, 4), (10, 4, 11, 4), (2, 7, 3, 7), (5, 7, 8, 7), (10, 7, 11, 7), (2, 10, 4, 10), (6, 10, 8, 10), (10, 10, 11, 10)]   # condensers in rows: lanes between
for a in AIRCON:
    cells(*a, "b")
MASTS = [(18, 9), (21, 12), (18, 15), (22, 17)]   # antenna masts and the dishes' stands, on the east of the roof
for (x, y) in MASTS:
    grid[y][x] = "b"
HELIPAD = (11, 19, 6.5)                           # its centre (x, z) and radius: paint only, the crows' ground
STAIRS = (3, 28)                                  # the hatch: one step off the landing, in the parapet's row
grid[STAIRS[1]][STAIRS[0]] = "."

# ---- the server-room wing (x 24..43): walls, a cable corridor in from the roof, racks north to south, the helpdesk's hall across the middle ----
cells(24, 0, 43, 0, "#")
cells(24, 0, 24, 28, "#")
cells(43, 0, 43, 28, "#")
cells(24, 28, 43, 28, "#")
WING_DOOR = (24, 12, 24, 13)                      # the door from the roof, two cells wide
cells(*WING_DOOR, ".")
cells(25, 1, 30, 10, "#")                         # the cable room and the electrical room: closed, solid
cells(25, 15, 30, 27, "#")
CORRIDOR = (25, 11, 30, 14)                       # the cable corridor, four wide: where the LAN cables lasso from
RACKS = [(32, 1, 32, 9), (35, 1, 35, 9), (38, 1, 38, 9), (32, 17, 32, 26), (35, 17, 35, 26)]   # rows of racks, each a line of cells north to south
for r in RACKS:
    cells(*r, "#")
cells(40, 10, 42, 10, "#")                        # the UPS bay's south wall, its way in at its west end (39, 10)
cells(42, 1, 42, 9, "#")                          # the battery cabinets along the bay's east wall
HALL = (31, 11, 42, 15)                           # the helpdesk's hall across the wing
UPS_BAY = (39, 1, 41, 9)
CORE = (37, 17, 42, 27)                           # the core room: the Legacy Mainframe's
cells(36, 17, 36, 21, "#")                        # the core room's west wall, open to the aisle at its south end
CONSOLE = (38, 27, 42, 27)                        # the mainframe's old console along the core room's south sill: low
cells(*CONSOLE, "b")
LANDING = (1, 22, 6, 6)                           # x, y, w, h: the safe zone at the top of the stairs
RESPAWN = (4, 24)
ARRIVAL = (3, 26)                                 # where the office floor's fire stairs let out (and the respawn's neighbour)
OFFICE = ("map.office_floor", 45, 3)              # where the stairs down let out on the office floor: in the server corner, beside its fire door

SPAWNS = [   # name, monster, x, y, w, h, count, respawn seconds
    ("crow_pad_west", "monster.rooftop_crow", 8, 15, 4, 3, 3, 15),
    ("crow_pad_east", "monster.rooftop_crow", 13, 20, 4, 3, 3, 15),
    ("crow_pad_north", "monster.rooftop_crow", 13, 12, 4, 3, 2, 15),
    ("drip_aircon", "monster.drip_tray", 6, 2, 7, 9, 5, 15),
    ("compressor_aircon", "monster.aircon_compressor", 1, 2, 6, 10, 4, 18),
    ("dish_east", "monster.satellite_dish", 17, 8, 7, 12, 5, 18),
    ("tank_north", "monster.tank_overflow", 13, 3, 9, 4, 3, 20),
    ("cable_corridor", "monster.feral_lan_cable", 25, 11, 6, 4, 4, 18),
    ("rack_aisles", "monster.server_rack", 33, 1, 5, 9, 4, 20),
    ("queue_hall", "monster.ticket_queue", 31, 11, 12, 5, 4, 20),
    ("bot_aisles", "monster.blue_screen_bot", 31, 16, 5, 12, 4, 20),
    ("ups_bay", "monster.ups_battery", 40, 2, 2, 3, 1, 600),
    ("mainframe_core", "monster.legacy_mainframe", 38, 20, 4, 4, 1, 900),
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
for cell in (RESPAWN, ARRIVAL, STAIRS):
    assert walkable(*cell), cell
lx, ly, lw, lh = LANDING
in_landing = lambda cx, cy: lx <= cx < lx + lw and ly <= cy < ly + lh   # noqa: E731
assert in_landing(*RESPAWN) and in_landing(*ARRIVAL) and not in_landing(*STAIRS)
for (name, monster, x, y, w, h, count, _) in SPAWNS:
    free = [(cx, cy) for cy in range(y, y + h) for cx in range(x, x + w) if walkable(cx, cy)]
    assert len(free) >= count * 4, (name, len(free))
    assert not any(in_landing(cx, cy) for (cx, cy) in free), name
    # an aggressive monster spawns beyond its sight (5, the dish 6) of the arrival cell
    assert min(max(abs(cx - ARRIVAL[0]), abs(cy - ARRIVAL[1])) for (cx, cy) in free) > 6, name

sketch = [row[:] for row in grid]
for y in range(ly, ly + lh):
    for x in range(lx, lx + lw):
        sketch[y][x] = "s"
sketch[RESPAWN[1]][RESPAWN[0]] = "*"
sketch[STAIRS[1]][STAIRS[0]] = "W"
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


# ---- the look ----
COLORS.update({
    "roof": (0.58, 0.60, 0.58),               # the roofing membrane
    "roof_seam": (0.50, 0.52, 0.51),
    "roof_walk": (0.66, 0.64, 0.58),           # the paving slabs of the walkway from the hatch
    "pad": (0.33, 0.36, 0.40),                 # the helipad
    "pad_ring": (0.86, 0.72, 0.30),
    "parapet": (0.70, 0.69, 0.66),
    "parapet_top": (0.78, 0.77, 0.74),
    "unit": (0.78, 0.80, 0.82),                # an aircon condenser
    "unit_fan": (0.30, 0.33, 0.37),
    "tank_blue": (0.40, 0.62, 0.78),
    "mast": (0.55, 0.58, 0.62),
    "floor_tile": (0.72, 0.75, 0.78),          # the raised floor of the server room
    "floor_line": (0.62, 0.66, 0.70),
    "cold": (0.45, 0.72, 0.95),                # a cold aisle's light strip
    "hot": (0.95, 0.55, 0.30),
    "wing_wall": (0.56, 0.60, 0.66),
    "wing_wall_top": (0.66, 0.70, 0.75),
    "rack": (0.20, 0.22, 0.27),
    "rack_led": (0.45, 0.95, 0.55),
    "ups": (0.28, 0.30, 0.30),
    "core": (0.84, 0.80, 0.68),                # the mainframe room's old beige
    "city": (0.24, 0.26, 0.30),
    "city_line": (0.36, 0.37, 0.40),
    "block": (0.32, 0.35, 0.40),
})
CITY_TILES = ((0.24, 0.26, 0.30), (0.23, 0.25, 0.29))

cell_bytes = bytes((1 if grid[y][x] == "." else 2 if grid[y][x] == "#" else 0) for y in range(H) for x in range(W))
L = Look(NAME, {"width": W, "height": H, "cells": base64.b64encode(cell_bytes).decode(), "npcs": [], "warps": [{"cell": {"x": STAIRS[0], "y": STAIRS[1]}}]})


def area(a, color, y=0.0):
    L.flat(a[0], a[1], a[2] + 1, a[3] + 1, color, y)


# The floors. The roof is one membrane with seams every four cells and a slab walkway from the hatch to the helipad and the wing's door; the wing has the raised
# floor of a server room, a blue light strip down each cold aisle and an orange one in the corridor where the hot air goes out.
area(ROOF, "roof")
for x in range(4, 24, 4):
    L.flat(x - 0.03, 1, x + 0.03, 28, "roof_seam", 0.004)
for z in range(5, 28, 6):
    L.flat(1, z - 0.03, 24, z + 0.03, "roof_seam", 0.004)
L.flat(3, 13.2, 4, 27, "roof_walk", 0.008)                 # from the landing north, then east to the wing's door
L.flat(3, 12.2, 24, 13.2, "roof_walk", 0.008)
L.disc(HELIPAD[0], HELIPAD[1], HELIPAD[2] * 0.62, "pad", 0.01, 12)
L.disc(HELIPAD[0], HELIPAD[1], HELIPAD[2] * 0.5, "roof", 0.012, 12)
L.disc(HELIPAD[0], HELIPAD[1], HELIPAD[2] * 0.46, "pad", 0.014, 12)
for (x0, z0, x1, z1) in ((-1.1, -1.4, -0.5, 1.4), (0.5, -1.4, 1.1, 1.4), (-0.5, -0.25, 0.5, 0.25)):   # the H
    L.flat(HELIPAD[0] + x0, HELIPAD[1] + z0, HELIPAD[0] + x1, HELIPAD[1] + z1, "white", 0.016)
for i in range(8):                                          # the ring's lights
    a = math.tau * i / 8
    L.flat(HELIPAD[0] + math.cos(a) * 3.65 - 0.08, HELIPAD[1] + math.sin(a) * 3.65 - 0.08, HELIPAD[0] + math.cos(a) * 3.65 + 0.08,
           HELIPAD[1] + math.sin(a) * 3.65 + 0.08, "pad_ring", 0.018, glow=True)

L.flat(24, 1, 43, 28, "floor_tile", 0.004)
for x in (33.5, 36.5):
    L.flat(x - 0.1, 1, x + 0.1, 10, "cold", 0.008, glow=True)
    L.flat(x - 0.1, 17, x + 0.1, 27, "cold", 0.008, glow=True)
L.flat(25, 12.9, 31, 13.1, "hot", 0.008, glow=True)
for x in range(31, 43, 3):
    L.flat(x - 0.02, 11, x + 0.02, 16, "floor_line", 0.006)
L.flat(37, 17, 43, 28, "core", 0.006)
L.flat(39, 1, 43, 10, "floor_line", 0.006)

# The landing: the welcome court's warm tone with a blue border, as every safe landing has it; the respawn's sun; the hatch's arrow and frame.
(sx, sy, sw, sh) = LANDING
L.flat(sx, sy, sx + sw, sy + sh, "court", 0.012)
for (x0, z0, x1, z1) in ((sx, sy, sx + sw, sy + 0.14), (sx, sy + sh - 0.14, sx + sw, sy + sh), (sx, sy, sx + 0.14, sy + sh), (sx + sw - 0.14, sy, sx + sw, sy + sh)):
    L.flat(x0, z0, x1, z1, "lumen_blue", 0.016)
L.sunburst(RESPAWN[0] + 0.5, RESPAWN[1] + 0.5, 0.9, 0.02, "sun", "gold", 8)
hx, hy = STAIRS
L.flat(hx, hy - 1.0, hx + 1.0, hy, "lumen_blue", 0.02)
L.poly([(hx + 0.2, 0.022, hy - 0.75), (hx + 0.8, 0.022, hy - 0.75), (hx + 0.5, 0.022, hy - 0.3)], (0, 1, 0), "white")

# The parapet: low all round (0.55), a cap on top; the hatch's stairs go down south toward the camera through a gap in it, with a rail each side.
for (x0, y0, x1, y1) in runs("b"):
    if (x0, y0, x1, y1) in [tuple(a) for a in AIRCON] + [CONSOLE] or (x0 == x1 and y0 == y1 and (x0, y0) in MASTS):
        continue
    L.box(x0, 0, y0, x1 + 1, 0.55, y1 + 1, "parapet", "te" if x0 == x1 == 0 else "ts")
    L.flat(x0, y0, x1 + 1, y1 + 1, "parapet_top", 0.551)
for x in (hx - 0.06, hx + 1.0):
    L.box(x, 0, hy, x + 0.06, 0.6, hy + 1, "steel", "tsew")
L.poly([(hx, 0, hy + 1.0), (hx + 1, 0, hy + 1.0), (hx + 1, -3, hy + 4.6), (hx, -3, hy + 4.6)], (0, 0.77, 0.64), "concrete")
L.box(-3, CITY, 29, 24, -0.6, 29.6, "tower", "ts", ground=True)                                # the tower's face below the south parapet
L.box(-3, CITY, -8, 0, 0.3, 29.6, "tower", "tse", ground=True)                                 # and its west side

# The aircon condensers: grey boxes with a dark fan on top, 0.8 high (lanes between them: the compressors charge along them).
for (x0, y0, x1, y1) in AIRCON:
    L.box(x0 + 0.06, 0, y0 + 0.1, x1 + 0.94, 0.8, y1 + 0.9, "unit", "tsew")
    L.disc((x0 + x1 + 1) / 2, y0 + 0.5, 0.34, "unit_fan", 0.81, 6)
    L.flat(x0 + 0.06, y1 + 0.95, x1 + 0.94, y1 + 1.15, "puddle", 0.006)                      # what drips under them

# The water tanks on their stands against the north parapet; the masts with their dishes.
for (x0, y0, x1, y1) in WATER_TANKS:
    cx, cz = (x0 + x1 + 1) / 2, (y0 + y1 + 1) / 2
    L.box(x0 + 0.1, 0, y0 + 0.1, x1 + 0.9, 0.5, y1 + 0.9, "steel_deep", "sew")
    L.cyl(cx, cz, 0.95, 0.5, 2.8, "tank_blue", 8)
    L.disc(cx, cz, 0.95, "white", 2.81, 8)
for (x, y) in MASTS:
    L.post(x + 0.5, y + 0.5, 0, 2.0, "mast", 0.05)
    L.poly([(x + 0.1, 1.5, y + 0.4), (x + 0.9, 1.5, y + 0.4), (x + 0.8, 2.1, y + 0.55), (x + 0.2, 2.1, y + 0.55)], (0, 0.25, 0.97), "white")

# The wing's walls and racks, one box per run of cells: 1.2 high (a piece h high hides 0.84 h cells north of it, so that is the row in front of it), and where a
# walkable cell lies north of a run its first row is a sill of 0.45 instead, so the camera sees over everything it looks across. The north wall is the backdrop.
# The racks are dark cabinets with green lights on the sides that face the aisles.
TALL, SILL = 1.2, 0.45
for (x0, y0, x1, y1) in runs("#"):
    if x1 < 24 and y0 >= 1:     # the water tanks: drawn above
        continue
    rack = any(r[0] <= x0 <= r[2] and r[1] <= y0 <= r[3] for r in RACKS)
    color = "rack" if rack else "wing_wall"
    if y0 == 0:
        L.box(x0, 0, y0, x1 + 1, 1.9, y1 + 1, "wing_wall", "ts")
        continue
    def faces(ya, yb, south):
        """Only the sides the camera can see: the top, the south side where nothing of the run is in front of it, east and west where a floor is beside it."""
        return ("t" + ("s" if south else "") + ("e" if any(walkable(x1 + 1, y) for y in range(ya, yb + 1)) else "")
                + ("w" if any(walkable(x0 - 1, y) for y in range(ya, yb + 1)) else ""))
    start = y0
    if any(walkable(x, y0 - 1) for x in range(x0, x1 + 1)):
        L.box(x0, 0, y0, x1 + 1, SILL, y0 + 1, color, faces(y0, y0, y0 == y1))
        start = y0 + 1
    if start <= y1:
        L.box(x0, 0, start, x1 + 1, TALL, y1 + 1, color, faces(start, y1, y1 < H - 1))
for (x0, y0, x1, y1) in RACKS:                                   # the lights on both long sides of a rack row
    L.box(x0 - 0.02, 0.8, y0 + 1.2, x0, 0.88, y1 + 0.8, "rack_led", "w", glow=True)
    L.box(x1 + 1, 0.8, y0 + 1.2, x1 + 1.02, 0.88, y1 + 0.8, "rack_led", "e", glow=True)
for y in range(1, 10, 2):                                        # the UPS bay's battery cabinets: green charge lights
    L.box(41.98, 0.7, y + 0.3, 42, 0.8, y + 0.7, "leaf", "w", glow=True)
L.box(CONSOLE[0] + 0.1, 0, CONSOLE[1] + 0.1, CONSOLE[2] + 0.9, 0.42, CONSOLE[3] + 0.9, "core", "tsew")   # the core room's old console, low
for x in range(CONSOLE[0], CONSOLE[2] + 1):
    L.flat(x + 0.3, CONSOLE[1] + 0.3, x + 0.7, CONSOLE[1] + 0.5, "sun" if x % 2 else "berry", 0.43, glow=True)

# The wing's door from the roof: a dark frame and a sign of the cold inside.
L.flat(23.4, 12, 24, 14, "cold", 0.02, glow=True)

# ---- the city below: the scene's tiled plane is the street grid, twelve floors down; a few roofs of lower buildings show beyond the parapet ----
for (x0, z0, x1, z1, top) in ((-14, 31, -4, 40, CITY + 4), (6, 33, 16, 42, CITY + 2.5), (26, 31, 38, 40, CITY + 5), (46, 4, 56, 16, CITY + 3), (46, 20, 56, 34, CITY + 6)):
    L.box(x0, CITY, z0, x1, top, z1, "block", "ts", ground=True)
L.flat(-20, 44, 64, 46, "city_line", CITY + 0.02)
L.flat(58, -10, 60, 50, "city_line", CITY + 0.02)
L.warp_pad(STAIRS)

if L.problems:
    raise SystemExit(NAME + ": the look disagrees with the plan:\n  " + "\n  ".join(L.problems))

# ---- writing ----
subs, nodes = [], []


def t3(x, y, z):
    return "Transform3D(1, 0, 0, 0, 1, 0, 0, 0, 1, %s, %s, %s)" % (f(x), f(y), f(z))


subs.append('[sub_resource type="BoxShape3D" id="ground_shape"]\nsize = Vector3(%d, 1, %d)' % (W, H))
subs.append(GROUND_SHADER % tuple(f(v) for v in CITY_TILES[0] + CITY_TILES[1]))
subs.append('[sub_resource type="ShaderMaterial" id="ground_mat"]\nrender_priority = 0\nshader = SubResource("checker")\nshader_parameter/a = null\nshader_parameter/b = null')
subs.append('[sub_resource type="PlaneMesh" id="ground_mesh"]\nmaterial = SubResource("ground_mat")\nsize = Vector2(%d, %d)' % (W + 40, H + 36))
subs.append('[sub_resource type="StandardMaterial3D" id="look_mat"]\nvertex_color_use_as_albedo = true\nmetallic_specular = 0.0')
subs.append('[sub_resource type="ArrayMesh" id="look_mesh"]\n' + merge(L.plan).replace('"index_count"', '"material": SubResource("look_mat"),\n"index_count"', 1))

nodes.append('[node name="TowerRooftop" type="Node3D"]')
nodes.append('[node name="Ground" type="StaticBody3D" parent="."]\ntransform = %s' % t3(W / 2, -0.5, H / 2))
nodes.append('[node name="Shape" type="CollisionShape3D" parent="Ground"]\nshape = SubResource("ground_shape")')
# The tiled plane every map has is the city here, far below the roof's collision; the roof itself is part of the one mesh.
nodes.append('[node name="Mesh" type="MeshInstance3D" parent="Ground"]\ntransform = %s\nmesh = SubResource("ground_mesh")' % t3(0, CITY + 0.5, 4))

HEIGHTS = {"#": 2.0, "b": 0.5}   # collision only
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
low = body("LowObstacles", ["b"], "metadata/map_walkable = false")
nodes.append('[node name="Decoration" type="Node3D" parent="."]')
nodes.append('[node name="Look" type="MeshInstance3D" parent="Decoration"]\nmesh = SubResource("look_mesh")')

maps = os.path.join(ROOT, "themes", "default", "maps")
path = os.path.join(maps, NAME + ".tscn")
with open(path, "w", newline="\n", encoding="utf-8") as out:
    out.write("[gd_scene format=4]\n\n" + "\n\n".join(subs) + "\n\n" + "\n\n".join(nodes) + "\n")

a = ['[gd_scene format=3]', '[ext_resource type="PackedScene" path="res://themes/default/maps/%s.tscn" id="1_visual"]' % NAME,
     '[node name="TowerRooftopAuthoring" type="Node3D"]\nmetadata/map_id = "%s"\nmetadata/map_width = %d\nmetadata/map_height = %d\nmetadata/map_slope_limit_degrees = 40.0' % (MAP_ID, W, H),
     '[node name="Visual" parent="." instance=ExtResource("1_visual")]', '[node name="Markers" type="Node3D" parent="."]']
for (name, monster, x, y, w, h, count, respawn) in SPAWNS:
    a.append('[node name="Spawn_%s" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "spawn"\nmetadata/map_monster_id = "%s"\nmetadata/map_w = %d\nmetadata/map_h = %d\nmetadata/map_count = %d\nmetadata/map_respawn_seconds = %s'
             % (name, t3(x + 0.5, 0, y + 0.5), monster, w, h, count, "%.1f" % respawn))
a.append('[node name="Warp_office_floor" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "warp"\nmetadata/map_target_map_id = "%s"\nmetadata/map_target_x = %d\nmetadata/map_target_y = %d'
         % (t3(STAIRS[0] + 0.5, 0, STAIRS[1] + 0.5), OFFICE[0], OFFICE[1], OFFICE[2]))
a.append('[node name="Zone_safe_landing" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "zone"\nmetadata/map_zone_kind = "safe"\nmetadata/map_w = %d\nmetadata/map_h = %d'
         % (t3(lx + 0.5, 0, ly + 0.5), lw, lh))
with open(os.path.join(maps, NAME + ".authoring.tscn"), "w", newline="\n", encoding="utf-8") as out:
    out.write("\n\n".join(a) + "\n")
print("%s: %d pieces in one mesh, %d vertices (%d overhead); collision shapes: %d walls and racks, %d low; %d bytes"
      % (NAME, L.count(), L.vertices, L.overhead, walls, low, os.path.getsize(path)))
