# Writes the Sinag Skywalk's two scenes (T-1033): themes/default/maps/skywalk.tscn (collision and look) and skywalk.authoring.tscn (size, markers).
#   python tools/mapgen/skywalk.py <repo root> <godot console exe>      then: .\client\export-maps.ps1 -Map skywalk
# The plan below is the source: a grid of cells ('.' deck, ' ' open air over the street, '#' a wall that blocks the line of sight, 'b' low furniture), the
# markers, and the look. The collision is one ground box under everything and one box per run of cells that cannot be walked: the walls on a body that blocks
# the line of sight, the open air and the furniture on one that does not (a railing does not stop a shot or a look across a gap). The export bakes the grid
# from them, as for the office floor (office_floor.py).
# What is seen is ONE mesh with the colours as vertex colours (merge_look.gd), built with the pieces and the check of redress.py: what stands up from the deck
# stands on cells that cannot be walked. The deck itself is part of that mesh, because it has holes; the scene's tiled ground plane is the street, six
# units below, so the map is 2 draw calls (ARCHITECTURE §9).
# The camera looks north at a 50 degree pitch (§7.2): a piece h high hides 0.84 h cells north of it, and a point d below the deck is seen where the deck
# 0.84 d south of it would be. So railings south of a lane are one thin bar on posts, the tall things are on the north side, and the street shows through
# every gap with its traffic sliding under the deck as the camera moves.
# T-1018 added the station annex in the north-west corner, where the December horde gathers, and a loading bay south of the catwalk where the nine bosses
# stood until the dungeons existed. T-1020 moved the bosses into the two dungeons (dungeons.py) and took the bay away again: the map is back to 22 rows and
# is a hunting map. What T-1020 added is a second stair head on the east landing, the way down to the Dagsa Underpass.
import base64
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from redress import COLORS, GROUND_SHADER, ROOT, Look, f, merge, mix   # noqa: E402  (redress.py reads the repo root and the Godot binary from the same arguments)

W, H = 64, 22
STREET = -6.0            # the street's height under the deck
SEEN_SOUTH = -STREET / math.tan(math.radians(50))   # how far south of itself a point on the street is seen on the deck's plane

# ---- the plan: cells are inclusive ranges ----
grid = [[" " for _ in range(W)] for _ in range(H)]


def cells(x0, y0, x1, y1, mark):
    for y in range(y0, y1 + 1):
        for x in range(x0, x1 + 1):
            grid[y][x] = mark


cells(0, 0, 63, 0, "#")        # the north side: the station, the mall and the buildings between them
cells(0, 1, 0, 15, "#")        # the tower the west end hangs on
cells(63, 1, 63, 15, "#")      # the parking building at the east end
WEST_LANE = (1, 9, 23, 14)     # the west landing (x 1..6) and the lane, 6 wide
EAST_LANE = (40, 9, 62, 14)    # the lane and the east landing (x 57..62); between the two lanes the deck is closed for repairs: open air
CONCOURSE = (13, 1, 32, 7)     # the station concourse
CONCOURSE_DOOR = (15, 8, 20, 8)
LINK = (33, 3, 36, 5)          # a 3-wide bridge between the two platforms
MALL = (37, 1, 55, 7)          # the mall bridge
MALL_DOOR = (44, 8, 49, 8)
CATWALK = (21, 18, 42, 19)     # the maintenance catwalk under the closed span: 2 wide, the short way between the lanes
CATWALK_WEST = (21, 15, 22, 17)
CATWALK_EAST = (41, 15, 42, 17)
WEST_STALL = (9, 7, 11, 8)     # a vendor's alcove off each lane, its stall on the wall cells north of it
EAST_STALL = (58, 7, 60, 8)
ANNEX = (1, 1, 12, 5)          # T-1018: the station annex west of the concourse, open to it along its whole east side: the December horde's corner
for area in (WEST_LANE, EAST_LANE, CONCOURSE, CONCOURSE_DOOR, LINK, MALL, MALL_DOOR, CATWALK, CATWALK_WEST, CATWALK_EAST, WEST_STALL, EAST_STALL,
             ANNEX):
    cells(*area, ".")
cells(8, 6, 12, 6, "#")
cells(57, 6, 61, 6, "#")
WEST_STAIRS, EAST_STAIRS = (2, 15), (61, 15)   # a stair head south of each landing: the warp cell, one step off the landing so nobody takes it in passing
grid[WEST_STAIRS[1]][WEST_STAIRS[0]] = "."
grid[EAST_STAIRS[1]][EAST_STAIRS[0]] = "."
UNDERPASS_STAIRS = (58, 15)    # T-1020: a third stair head, at the east landing's other end: down to the Dagsa Underpass, a party dungeon
grid[UNDERPASS_STAIRS[1]][UNDERPASS_STAIRS[0]] = "."
STATION_DOOR = (63, 11)        # T-1069: a door in the east wall, one step off the east landing: the walkway into Sinag Central Station and Train Depot
grid[STATION_DOOR[1]][STATION_DOOR[0]] = "."
cells(22, 1, 23, 1, "#")       # the ticket booth
PILLARS = [(17, 4), (28, 4), (42, 4), (50, 4)]
for (x, y) in PILLARS:
    grid[y][x] = "#"
BENCHES = [(24, 6, 25, 6), (39, 7, 39, 7), (53, 7, 53, 7)]   # a bench on the concourse, two planters on the mall bridge
for bench in BENCHES:
    cells(*bench, "b")

SAFE = [(1, 9, 6, 6), (57, 9, 6, 6)]           # x, y, w, h: the two landings
RESPAWN = (4, 11)
WEST_ARRIVAL, EAST_ARRIVAL = (2, 13), (61, 13)
PLAZA = ("map.starter_meadow", 3, 19)          # where the west stairs let out on Sinag Plaza
BASEMENT = ("map.thistle_hollow", 3, 11)       # where the east stairs let out in Basement Parking
UNDERPASS = ("map.dagsa_underpass", 28, 2)      # T-1020: where the underpass stairs let out: the dungeon's entry room
UNDERPASS_ARRIVAL = (58, 13)                   # and where the dungeon's way out arrives, on the east landing
STATION = ("map.central_station", 2, 25)       # T-1069: where the station door lets out: the station's landing inside its door
STATION_ARRIVAL = (61, 11)                     # and where the station's door back arrives, on the east landing beside the door
SPAWNS = [   # name, monster, x, y, w, h, count, respawn seconds
    ("umbrella_west", "monster.stray_umbrella", 7, 9, 12, 6, 5, 12),
    ("pigeon", "monster.rush_pigeon", 13, 9, 11, 6, 6, 12),
    ("sign", "monster.wet_floor_sign", 13, 2, 10, 6, 5, 15),
    ("trolley", "monster.runaway_trolley", 22, 3, 11, 5, 4, 18),
    ("turnstile", "monster.broken_turnstile", 24, 1, 9, 2, 3, 20),
    ("cable_mall", "monster.cable_tangle", 37, 1, 11, 7, 4, 18),
    ("escalator", "monster.stuck_escalator", 49, 1, 6, 3, 1, 120),
    ("exhaust_east", "monster.exhaust_cloud", 40, 9, 9, 6, 4, 18),
    ("umbrella_east", "monster.stray_umbrella", 49, 9, 8, 6, 4, 12),
    ("cable_catwalk", "monster.cable_tangle", 23, 18, 18, 2, 3, 18),
    ("exhaust_catwalk", "monster.exhaust_cloud", 26, 18, 12, 2, 2, 18),
    # The Horde of 15 Inaanaks: one area, fifteen slots. The monster keeps schedule.december, so the area is empty outside December (the spawner's rule).
    ("horde_inaanak", "monster.christmas_inaanak", 1, 1, 12, 5, 15, 180),
]


def walkable(x, y):
    return 0 <= x < W and 0 <= y < H and grid[y][x] == "."


def open_air(x, y):
    return not (0 <= x < W and 0 <= y < H) or grid[y][x] == " "


# ---- checks on the plan itself: everything is reached from the respawn cell, markers stand on the deck, spawn areas are outside the safe zones ----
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
for cell in (RESPAWN, WEST_ARRIVAL, EAST_ARRIVAL, WEST_STAIRS, EAST_STAIRS, UNDERPASS_STAIRS, UNDERPASS_ARRIVAL, STATION_DOOR, STATION_ARRIVAL):
    assert walkable(*cell), cell
for (name, _, x, y, w, h, count, _) in SPAWNS:
    free = [(cx, cy) for cy in range(y, y + h) for cx in range(x, x + w) if walkable(cx, cy)]
    assert len(free) >= count * 4, (name, len(free))
    assert not any(sx <= cx < sx + sw and sy <= cy < sy + sh for (cx, cy) in free for (sx, sy, sw, sh) in SAFE), name

sketch = [row[:] for row in grid]
for (sx, sy, sw, sh) in SAFE:
    for y in range(sy, sy + sh):
        for x in range(sx, sx + sw):
            sketch[y][x] = "s"
sketch[RESPAWN[1]][RESPAWN[0]] = "*"
for (x, y) in (WEST_STAIRS, EAST_STAIRS, UNDERPASS_STAIRS, STATION_DOOR):
    sketch[y][x] = "W"
print("\n".join("".join(r).replace(" ", "~") for r in sketch))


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
    "deck": (0.66, 0.65, 0.62),
    "deck_worn": (0.735, 0.72, 0.68),         # where everybody walks: the middle of a lane
    "deck_joint": (0.55, 0.54, 0.52),
    "deck_side": (0.43, 0.43, 0.45),          # the deck's edge and what holds it up
    "station_tile": (0.69, 0.73, 0.77),
    "station_line": (0.56, 0.62, 0.69),
    "mall_tile": (0.80, 0.75, 0.66),
    "mall_line": (0.70, 0.62, 0.52),
    "mall_wall": (0.80, 0.68, 0.58),          # the lit cream of the palette draws nearly white: a wall needs a tone the doors stand out on
    "grate": (0.47, 0.53, 0.59),              # the catwalk and the link: steel grating
    "grate_line": (0.37, 0.42, 0.48),
    "street": (0.27, 0.28, 0.32),
    "street_line": (0.50, 0.50, 0.50),        # paint on the road: dim, so the deck stays the brightest thing in view
    "street_yellow": (0.56, 0.48, 0.24),
    "pavement": (0.38, 0.38, 0.40),
    "droppings": (0.86, 0.86, 0.83),
    "soot": (0.50, 0.49, 0.48),
})
STREET_TILES = ((0.27, 0.28, 0.32), (0.262, 0.272, 0.312))

cell_bytes = bytes((1 if grid[y][x] == "." else 2 if grid[y][x] == "#" else 0) for y in range(H) for x in range(W))
L = Look("skywalk", {"width": W, "height": H, "cells": base64.b64encode(cell_bytes).decode(), "npcs": [],
                     "warps": [{"cell": {"x": x, "y": y}} for (x, y) in (WEST_STAIRS, EAST_STAIRS, UNDERPASS_STAIRS, STATION_DOOR)]})


def area(a, color, y=0.0):
    L.flat(a[0], a[1], a[2] + 1, a[3] + 1, color, y)


# The deck: one flat piece per part, in the tone of what it is. A lane is concrete with a worn middle and a joint every four cells; the concourse has the
# station's cool tiles, the mall bridge the mall's warm ones, and the catwalk, its two ramps and the link are steel grating.
for lane in (WEST_LANE, EAST_LANE):
    area(lane, "deck")
    L.flat(lane[0], 11.3, lane[2] + 1, 12.7, "deck_worn", 0.006)
    for x in range(lane[0] + 3, lane[2] + 1, 4):
        L.flat(x - 0.03, 9, x + 0.03, 15, "deck_joint", 0.008)
    x = lane[0] + 0.5
    while x < lane[2]:                       # what is left of a yellow guide line
        L.flat(x, 11.96, x + 1.1, 12.04, "sun", 0.01)
        x += 2.6
for stall in (WEST_STALL, EAST_STALL):
    area(stall, "deck")
    L.flat(stall[0], stall[1], stall[2] + 1, stall[1] + 0.9, "terracotta", 0.006)      # a mat in front of the counter
area((WEST_STAIRS[0], WEST_STAIRS[1], WEST_STAIRS[0], WEST_STAIRS[1]), "deck")
area((EAST_STAIRS[0], EAST_STAIRS[1], EAST_STAIRS[0], EAST_STAIRS[1]), "deck")
area((UNDERPASS_STAIRS[0], UNDERPASS_STAIRS[1], UNDERPASS_STAIRS[0], UNDERPASS_STAIRS[1]), "deck")
area(CONCOURSE, "station_tile")
area(CONCOURSE_DOOR, "station_tile")
area(MALL, "mall_tile")
area(MALL_DOOR, "mall_tile")
for x in range(CONCOURSE[0] + 4, CONCOURSE[2] + 1, 4):
    L.flat(x - 0.03, 1, x + 0.03, 8, "station_line", 0.006)
L.flat(13, 2.9, 33, 3.1, "sun", 0.008)                                                  # the tactile strip in front of the gates
for x in range(MALL[0] + 3, MALL[2] + 1, 4):
    L.flat(x - 0.03, 1, x + 0.03, 8, "mall_line", 0.006)
L.flat(37, 4.47, 56, 4.53, "mall_line", 0.006)
for part in (LINK, CATWALK, CATWALK_WEST, CATWALK_EAST):
    area(part, "grate")
# T-1018: the annex has the station's tiles.
area(ANNEX, "station_tile")
for x in range(CATWALK[0] + 2, CATWALK[2] + 1, 2):
    L.flat(x - 0.03, 18, x + 0.03, 20, "grate_line", 0.006)
for x in (34, 35, 36):
    L.flat(x - 0.03, 3, x + 0.03, 6, "grate_line", 0.006)
for (x0, z0, x1, z1) in ((21, 18, 43, 18.1), (23, 19.9, 41, 20), (21, 19.9, 43, 20), (21, 15, 21.1, 18), (22.9, 15, 23, 18), (41, 15, 41.1, 18), (42.9, 15, 43, 18),
                         (33, 3, 37, 3.1), (33, 5.9, 37, 6)):
    L.flat(x0, z0, x1, z1, "sun", 0.01)                                                 # hazard edges on the narrow ways

# The two landings are the safe zones: the plaza's welcome court in small (the warm tone with a blue border means "safe" on every map).
for (sx, sy, sw, sh) in SAFE:
    L.flat(sx, sy, sx + sw, sy + sh, "court", 0.012)
    for (x0, z0, x1, z1) in ((sx, sy, sx + sw, sy + 0.14), (sx, sy + sh - 0.14, sx + sw, sy + sh), (sx, sy, sx + 0.14, sy + sh), (sx + sw - 0.14, sy, sx + sw, sy + sh)):
        L.flat(x0, z0, x1, z1, "lumen_blue", 0.016)
L.sunburst(RESPAWN[0] + 0.5, RESPAWN[1] + 0.5, 0.9, 0.02, "sun", "gold", 12)

# What the monsters left on their ground: droppings where the pigeons are, puddles on the concourse, tyre marks, soot where the exhaust comes up.
for (x, z, r) in ((14.4, 10.2, 0.11), (16.7, 13.3, 0.14), (18.2, 9.8, 0.1), (19.6, 12.9, 0.12), (21.3, 10.6, 0.14), (22.4, 13.6, 0.1), (15.5, 11.1, 0.09), (20.5, 9.5, 0.09)):
    L.disc(x, z, r, "droppings", 0.014, 6)
for (x, z, r) in ((15.3, 5.2, 0.6), (19.4, 3.9, 0.45), (20.8, 6.3, 0.55)):
    L.disc(x, z, r, "puddle", 0.012, 10)
for (x0, x1, z) in ((23.5, 30.5, 4.6), (24.5, 31.5, 6.2)):
    L.flat(x0, z - 0.05, x1, z + 0.05, "station_line", 0.012)
    L.flat(x0 + 0.3, z + 0.35, x1 + 0.3, z + 0.45, "station_line", 0.012)
for (x, z, r) in ((41.5, 10.4, 0.8), (44.6, 13.2, 0.95), (47.3, 10.9, 0.7), (29.5, 18.9, 0.7), (35.2, 19.1, 0.6)):
    L.disc(x, z, r, "soot", 0.012, 10)

# ---- the edges: every side of the deck that faces open air gets the deck's thickness, and a railing on the open side ----
RAIL, BAR = 0.52, 0.05


def edge_runs(dx, dy):
    """Walkable cells whose neighbour at dx, dy is open air, as runs along the other axis: (fixed, from, to)."""
    out = []
    edge = sorted(((y, x) if dy else (x, y)) for y in range(H) for x in range(W) if walkable(x, y) and open_air(x + dx, y + dy))
    for (fixed, at) in edge:
        if out and out[-1][0] == fixed and out[-1][2] == at - 1:
            out[-1][2] = at
        else:
            out.append([fixed, at, at])
    return out


for (y, a, b) in edge_runs(0, -1):           # open air to the north: a low parapet under the bar (it hides nothing: nobody stands north of it)
    L.box(a, 0, y - 0.1, b + 1, 0.3, y, "deck_side", "ts")
    L.box(a, RAIL, y - 0.08, b + 1, RAIL + BAR, y - 0.02, "steel", "ts")
    for x in range(a, b + 2, 4):
        L.box(min(x, b + 1) - 0.03, 0.3, y - 0.08, min(x, b + 1) + 0.03, RAIL, y - 0.02, "steel_deep", "s")
for (y, a, b) in edge_runs(0, 1):            # open air to the south: the deck's edge, and one thin bar on posts, so the last row is seen through it
    L.box(a, -0.5, y + 0.98, b + 1, 0, y + 1, "deck_side", "s", ground=True)
    L.box(a, RAIL, y + 1.02, b + 1, RAIL + BAR, y + 1.07, "steel", "ts")
    for x in range(a, b + 2, 3):
        L.box(min(x, b + 1) - 0.03, 0, y + 1.02, min(x, b + 1) + 0.03, RAIL, y + 1.07, "steel_deep", "s")
for (x, a, b) in edge_runs(-1, 0):
    L.box(x - 0.02, -0.5, a, x, 0, b + 1, "deck_side", "w", ground=True)
    L.box(x - 0.07, RAIL, a, x - 0.02, RAIL + BAR, b + 1, "steel", "tw")
    L.box(x - 0.07, 0, b + 0.94, x - 0.02, RAIL, b + 1, "steel_deep", "s")
for (x, a, b) in edge_runs(1, 0):
    L.box(x + 1, -0.5, a, x + 1.02, 0, b + 1, "deck_side", "e", ground=True)
    L.box(x + 1.02, RAIL, a, x + 1.07, RAIL + BAR, b + 1, "steel", "te")
    L.box(x + 1.02, 0, b + 0.94, x + 1.07, RAIL, b + 1, "steel_deep", "s")
for x in list(range(5, 24, 6)) + list(range(41, 62, 6)):      # what holds the lanes up, seen through the gaps
    L.box(x, STREET, 14.4, x + 0.6, -0.5, 15, "deck_side", "sew", ground=True)
for x in range(24, 43, 8):
    L.box(x, STREET, 19.5, x + 0.5, -0.5, 20, "deck_side", "sew", ground=True)

# ---- the street below: the scene's tiled plane is the road; here its lane lines, the pavement and the traffic, flat and dark and out of reach ----
L.flat(-16, 1, W + 16, 2.6, "pavement", STREET + 0.02)
for z in (5.4, 8.6, 14.6, 17.6):
    L.flat(-16, z - 0.07, W + 16, z + 0.07, "street_line", STREET + 0.02)
L.flat(-16, 11.5, W + 16, 11.62, "street_yellow", STREET + 0.02)
L.flat(-16, 11.74, W + 16, 11.86, "street_yellow", STREET + 0.02)


def seen_through(x0, z0, x1, z1):
    """Whether all of a patch of street shows through the deck: the cells it is seen on are open air inside the map (past its edges nobody looks long)."""
    for cz in range(math.floor(z0 + SEEN_SOUTH), math.ceil(z1 + SEEN_SOUTH)):
        for cx in range(math.floor(x0), math.ceil(x1)):
            if not (0 <= cx < W and 0 <= cz < H and grid[cz][cx] == " "):
                return False
    return True


CARS = ["berry", "cream", "sun", "sky", "white", "teal", "amber", "steel"]
cars = 0
for row, z in enumerate((3.2, 6.3, 9.4, 12.5, 15.4, 18.4)):
    x = -6.0 + row * 2.3
    n = row
    while x < W + 6:
        length = 3.4 if n % 5 == 0 else 2.2                    # every fifth is a jeep-length van
        if seen_through(x, z, x + length, z + 1.2):
            body = mix(COLORS[CARS[(n * 3 + row) % len(CARS)]], COLORS["street"], 0.55)   # dulled toward the road: far below, not something to walk to
            L.box(x, STREET + 0.1, z, x + length, STREET + 0.7, z + 1.2, body, "ts", ground=True)
            L.box(x + 0.4, STREET + 0.7, z + 0.12, x + length - 0.5, STREET + 1.05, z + 1.08, mix(COLORS["glass_deep"], COLORS["street"], 0.5), "t", ground=True)
            cars += 1
        x += length + 2.1 + (n * 7 % 4) * 1.3
        n += 1

# ---- the north side (row 0 and beyond): what the skywalk runs along. Tall, because nobody stands north of it. ----
FRONTS = [   # x0, x1, top, colour; from the street up where open air is in front of it, from the deck where a platform is
    (-16, 13, 3.0, "tower"), (13, 33, 3.4, "steel"), (33, 37, 2.6, "concrete"), (37, 56, 3.2, "mall_wall"), (56, W + 16, 2.8, "concrete"),
]
for (x0, x1, top, color) in FRONTS:
    L.box(x0, STREET, -8, x1, top, 1, color, "ts")
for y0 in (-2.6, -0.9, 0.8):                                  # bands of windows, down to the street
    L.box(-15, y0, 1, 7.4, y0 + 1.1, 1.03, "glass", "s")
    L.box(56.6, y0, 1, W + 15, y0 + 1.1, 1.03, "glass_deep", "s")
# The station: a blue band with a train of white boxes, and gates under it (the Broken Turnstiles are what is left of them).
L.box(13, 2.3, 1, 33, 3.0, 1.06, "lumen_blue", "s")
for (x0, x1) in ((19.2, 21.0), (21.2, 23.0), (23.2, 25.0)):
    L.box(x0, 2.45, 1.06, x1, 2.85, 1.09, "white", "s")
    L.box(x0 + 0.25, 2.6, 1.09, x1 - 0.25, 2.78, 1.1, "lumen_blue", "s")
for x in range(14, 33, 3):
    if x not in (20, 23):
        L.box(x, 0, 1, x + 2, 1.7, 1.04, "navy", "s")
        L.box(x + 0.2, 0.9, 1.04, x + 1.8, 1.5, 1.06, "glass", "s", glow=(x % 6 == 2))
L.box(22, 0, 1, 24, 1.5, 2, "navy", "tsew")                   # the ticket booth (blocked cells)
L.box(22.2, 0.8, 2, 23.8, 1.3, 2.03, "glass", "s", glow=True)
L.box(21.9, 1.5, 0.95, 24.1, 1.62, 2.1, "sun", "tsew")
# The mall: glass doors that glow, a striped awning over its own wall, and a sun for a sign.
L.box(37, 2.2, 1, 56, 2.32, 1.5, "white", "ts")
for i in range(19):
    if i % 2 == 0:
        L.flat(37 + i, 1, 38 + i, 1.5, "berry", 2.322)
for x in (40, 44, 48, 52):
    L.box(x, 0, 1, x + 2.4, 1.8, 1.04, "glass", "s", glow=(x in (44, 48)))
    L.box(x + 1.17, 0, 1.04, x + 1.23, 1.8, 1.05, "gold", "s")
L.box(44.6, 2.45, 1, 48.4, 3.1, 1.06, "berry", "s")
L.box(46.2, 2.55, 1.06, 46.8, 3.0, 1.09, "sun", "s", glow=True)
L.box(45.2, 2.72, 1.06, 47.8, 2.83, 1.08, "gold", "s")

# The end walls: the tower's side at the west end, the parking building's at the east end.
L.box(-16, STREET, 1, 0, 3.0, 16, "tower", "tse")
L.box(0, 0, 1, 1, 2.2, 16, "navy", "tse")
for z in (9.6, 11.4, 13.2):
    L.box(1, 0.6, z, 1.03, 1.6, z + 1.2, "glass", "e")
L.box(W, STREET, 1, W + 16, 2.8, 16, "concrete", "tsw")
sdx, sdy = STATION_DOOR                                   # T-1069: the parking building's wall, with the station door in it
for (z0, z1) in ((1, sdy), (sdy + 1, 16)):
    L.box(W - 1, 0, z0, W, 1.6, z1, "concrete_deep", "tsw")
    L.flat(W - 0.85, z0, W - 0.15, z1, "sun", 1.602)
L.box(W - 1, 0, sdy - 0.12, W, 1.8, sdy, "gold", "tsw", glow=True)       # the door's lit frame, on the wall cells either side of it
L.box(W - 1, 0, sdy + 1, W, 1.8, sdy + 1.12, "gold", "tsw", glow=True)
L.flat(W - 1, sdy, W, sdy + 1, "tunnel", 0.02)
L.chevron(W - 2.5, sdy + 0.5, 0.7, "gold", east=True)

# The stalls: a back wall and a counter with goods on the wall cells, a striped awning over them.
for (x0, x1, stripe, goods) in ((8, 13, "leaf", ("sun", "berry", "amber", "mint")), (57, 62, "lumen_blue", ("rose", "sun", "teal", "cream"))):
    L.box(x0, 0, 6, x1, 1.9, 6.5, "bark", "ts")
    L.box(x0 + 0.2, 0, 6.5, x1 - 0.2, 0.85, 7, "hair_ash", "ts")
    for i, c in enumerate(goods):
        L.box(x0 + 0.5 + i * 1.05, 0.85, 6.58, x0 + 1.3 + i * 1.05, 1.08, 6.9, c, "ts")
    L.box(x0 - 0.1, 2.05, 6.3, x1 + 0.1, 2.13, 7.4, "white", "ts")
    for i in range(0, (x1 - x0) * 2 + 1, 2):
        L.flat(x0 - 0.1 + i * 0.5, 6.3, min(x0 + 0.4 + i * 0.5, x1 + 0.1), 7.4, stripe, 2.132)

# Pillars, the bench and the planters (all on cells that cannot be walked).
for (x, y) in PILLARS:
    L.box(x + 0.2, 0, y + 0.2, x + 0.8, 2.0, y + 0.8, "concrete", "tsew")
    L.box(x + 0.2, 0, y + 0.8, x + 0.8, 0.4, y + 0.82, "sun", "s")
L.box(24.1, 0, 6.25, 25.9, 0.42, 6.75, "leather", "tsew")
for x in (39, 53):
    L.box(x + 0.08, 0, 7.08, x + 0.92, 0.42, 7.92, "kerb", "tsew")
    L.box(x + 0.2, 0.42, 7.2, x + 0.8, 0.8, 7.8, "hedge", "tsew")

# The closed span between the lanes: striped barriers on the open air at both ends, cones, a sign, and the one piece of the old roof that still stands
# over the hole (it hides only open air; its posts go down to the street).
for (x, side) in ((24, "tsew"), (39.7, "tsew")):
    L.box(x, 0, 9.2, x + 0.3, 0.85, 14.8, "white", side)
    for i in range(3):
        L.box(x - 0.005, 0, 9.2 + i * 2.0, x + 0.305, 0.855, 10.2 + i * 2.0, "amber", "tew")
for (x, z) in ((24.7, 9.6), (24.7, 14.4), (39.3, 9.6), (39.3, 14.4)):
    L.box(x - 0.13, 0, z - 0.13, x + 0.13, 0.5, z + 0.13, "amber", "tsew")
for x in (24.9, 38.4):                                         # the sign every commuter knows: a yellow board on a post, a black bar across it, facing the camera
    L.box(x, 0.9, 12.0, x + 0.7, 1.6, 12.06, "sun", "tsew")
    L.box(x + 0.32, 0, 12.0, x + 0.38, 0.9, 12.06, "steel_deep", "s")
    L.box(x + 0.1, 1.18, 12.06, x + 0.6, 1.32, 12.07, "ink", "s")
for (x, z) in ((27, 10.6), (36.5, 10.6), (27, 12.4), (36.5, 12.4)):
    L.post(x, z, STREET, 2.6, "steel_deep", 0.06)
L.box(26.6, 2.6, 10.4, 37, 2.7, 12.6, "glass_deep", "tsew")
L.box(26.6, 2.7, 11.42, 37, 2.78, 11.58, "steel", "ts")
for x in (30, 33.5):                                           # two slabs still hanging in the hole, lower than the deck
    L.box(x, -1.3, 12.2, x + 2.2, -1.1, 14.6, "deck_side", "tsew", ground=True)

# Lamps along the north side of the lanes, on the open air: a post and a short arm with a glowing head. Nothing stands south of a lane but its one bar.
for x in (7, 13, 23, 40, 50, 54):
    assert open_air(x, 8), x
    L.box(x + 0.45, 0, 8.55, x + 0.55, 2.5, 8.65, "steel_deep", "s")
    L.box(x + 0.44, 2.5, 8.55, x + 0.56, 2.58, 9.5, "steel", "tsew")
    L.box(x + 0.36, 2.38, 9.3, x + 0.64, 2.5, 9.56, "lamp", "tsew", glow=True)

# The two stairs, each going down south from its landing's stair head toward the camera: the west one to Sinag Plaza, the east one to Basement Parking.
# Steps are stripes on one slope. What says where each goes is paint on the landing (a sign on a post there would stand between the camera and the players):
# a blue panel with an arrow down the stairs, and the district's sun or the P the plaza's ramp has.
SLOPE = (0, 0.78, 0.62)
for ((sx, sy), sign) in ((WEST_STAIRS, "sun"), (EAST_STAIRS, "p")):
    top, low = sy + 1.0, sy + 8.5
    L.poly([(sx - 0.5, 0, top), (sx + 1.5, 0, top), (sx + 1.5, STREET, low), (sx - 0.5, STREET, low)], SLOPE, "concrete")
    for i in range(1, 9):
        z = top + i * (low - top) / 9
        y = STREET * (z - top) / (low - top)
        L.poly([(sx - 0.5, y + 0.02, z), (sx + 1.5, y + 0.02, z), (sx + 1.5, y - 0.09, z + 0.14), (sx - 0.5, y - 0.09, z + 0.14)], SLOPE, "deck_joint")
    for x in (sx - 0.56, sx + 1.5):
        L.poly([(x, 0.45, top), (x + 0.06, 0.45, top), (x + 0.06, STREET + 0.45, low), (x, STREET + 0.45, low)], SLOPE, "steel")
    px = sx + 1.0 if sign == "sun" else sx - 1.0                # the panel: the two cells beside and north of the stair head, away from the end wall
    L.flat(px, sy - 1.0, px + 1.0, sy, "lumen_blue", 0.02)
    L.flat(sx + 0.42, sy - 0.85, sx + 0.58, sy - 0.4, "lumen_blue", 0.022)
    L.poly([(sx + 0.2, 0.022, sy - 0.45), (sx + 0.8, 0.022, sy - 0.45), (sx + 0.5, 0.022, sy - 0.08)], (0, 1, 0), "lumen_blue")
    if sign == "sun":
        L.sunburst(px + 0.5, sy - 0.5, 0.36, 0.024, "sun", "gold", 8)
    else:
        for (x0, z0, x1, z1) in ((0.3, 0.2, 0.42, 0.8), (0.42, 0.2, 0.7, 0.32), (0.58, 0.32, 0.7, 0.5), (0.42, 0.44, 0.7, 0.56)):
            L.flat(px + x0, sy - 1.0 + z0, px + x1, sy - 1.0 + z1, "white", 0.024)
# T-1020: the underpass stairs are a hatch, not a flight: an amber frame on the landing in front of the stair head and an arrow down, so the two ways off the
# east landing are told apart (blue: the basement; amber: the underpass, which takes a party).
ux, uy = UNDERPASS_STAIRS
L.flat(ux, uy - 1.0, ux + 1.0, uy, "amber", 0.02)
L.flat(ux + 0.12, uy - 0.88, ux + 0.88, uy - 0.12, "deck_side", 0.022)
L.poly([(ux + 0.25, 0.024, uy - 0.7), (ux + 0.75, 0.024, uy - 0.7), (ux + 0.5, 0.024, uy - 0.25)], (0, 1, 0), "amber")
for cell in L.warps:
    L.warp_pad(cell)

if L.problems:
    raise SystemExit("skywalk: the look disagrees with the plan:\n  " + "\n  ".join(L.problems))

# ---- writing ----
subs, nodes = [], []


def t3(x, y, z):
    return "Transform3D(1, 0, 0, 0, 1, 0, 0, 0, 1, %s, %s, %s)" % (f(x), f(y), f(z))


subs.append('[sub_resource type="BoxShape3D" id="ground_shape"]\nsize = Vector3(%d, 1, %d)' % (W, H))
subs.append(GROUND_SHADER % tuple(f(v) for v in STREET_TILES[0] + STREET_TILES[1]))
subs.append('[sub_resource type="ShaderMaterial" id="ground_mat"]\nrender_priority = 0\nshader = SubResource("checker")\nshader_parameter/a = null\nshader_parameter/b = null')
subs.append('[sub_resource type="PlaneMesh" id="ground_mesh"]\nmaterial = SubResource("ground_mat")\nsize = Vector2(%d, %d)' % (W + 32, H + 24))
subs.append('[sub_resource type="StandardMaterial3D" id="look_mat"]\nvertex_color_use_as_albedo = true\nmetallic_specular = 0.0')
subs.append('[sub_resource type="ArrayMesh" id="look_mesh"]\n' + merge(L.plan).replace('"index_count"', '"material": SubResource("look_mat"),\n"index_count"', 1))

nodes.append('[node name="Skywalk" type="Node3D"]')
nodes.append('[node name="Ground" type="StaticBody3D" parent="."]\ntransform = %s' % t3(W / 2, -0.5, H / 2))
nodes.append('[node name="Shape" type="CollisionShape3D" parent="Ground"]\nshape = SubResource("ground_shape")')
# The tiled plane every map has is the street here, far below the deck's collision; the deck is part of the one mesh.
nodes.append('[node name="Mesh" type="MeshInstance3D" parent="Ground"]\ntransform = %s\nmesh = SubResource("ground_mesh")' % t3(0, STREET + 0.5, 4))

HEIGHTS = {"#": 2.0, " ": 0.1, "b": 0.5}   # collision only: the top of an open-air box is just above the deck, so the bake's ray meets it first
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
air = body("OpenAir", [" ", "b"], "metadata/map_walkable = false")
nodes.append('[node name="Decoration" type="Node3D" parent="."]')
nodes.append('[node name="Look" type="MeshInstance3D" parent="Decoration"]\nmesh = SubResource("look_mesh")')

maps = os.path.join(ROOT, "themes", "default", "maps")
path = os.path.join(maps, "skywalk.tscn")
with open(path, "w", newline="\n", encoding="utf-8") as out:
    out.write("[gd_scene format=4]\n\n" + "\n\n".join(subs) + "\n\n" + "\n\n".join(nodes) + "\n")

a = ['[gd_scene format=3]', '[ext_resource type="PackedScene" path="res://themes/default/maps/skywalk.tscn" id="1_visual"]',
     '[node name="SkywalkAuthoring" type="Node3D"]\nmetadata/map_id = "map.skywalk"\nmetadata/map_width = %d\nmetadata/map_height = %d\nmetadata/map_slope_limit_degrees = 40.0' % (W, H),
     '[node name="Visual" parent="." instance=ExtResource("1_visual")]', '[node name="Markers" type="Node3D" parent="."]']
for (name, monster, x, y, w, h, count, respawn) in SPAWNS:
    a.append('[node name="Spawn_%s" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "spawn"\nmetadata/map_monster_id = "%s"\nmetadata/map_w = %d\nmetadata/map_h = %d\nmetadata/map_count = %d\nmetadata/map_respawn_seconds = %s'
             % (name, t3(x + 0.5, 0, y + 0.5), monster, w, h, count, "%.1f" % respawn))
for (name, (x, y), (target, tx, ty)) in (("starter_meadow", WEST_STAIRS, PLAZA), ("thistle_hollow", EAST_STAIRS, BASEMENT), ("dagsa_underpass", UNDERPASS_STAIRS, UNDERPASS),
                                         ("central_station", STATION_DOOR, STATION)):
    a.append('[node name="Warp_%s" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "warp"\nmetadata/map_target_map_id = "%s"\nmetadata/map_target_x = %d\nmetadata/map_target_y = %d'
             % (name, t3(x + 0.5, 0, y + 0.5), target, tx, ty))
for (name, (x, y, w, h)) in zip(("west", "east"), SAFE):
    a.append('[node name="Zone_safe_%s" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "zone"\nmetadata/map_zone_kind = "safe"\nmetadata/map_w = %d\nmetadata/map_h = %d'
             % (name, t3(x + 0.5, 0, y + 0.5), w, h))
with open(os.path.join(maps, "skywalk.authoring.tscn"), "w", newline="\n", encoding="utf-8") as out:
    out.write("\n\n".join(a) + "\n")
print("skywalk: %d pieces in one mesh, %d vertices (%d overhead), %d cars seen through the gaps; collision shapes: %d walls, %d open air and furniture; %d bytes"
      % (L.count(), L.vertices, L.overhead, cars, walls, air, os.path.getsize(path)))
