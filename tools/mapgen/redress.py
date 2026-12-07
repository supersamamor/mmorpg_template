# Re-dresses the two template maps for the game on this branch (T-1034): Sinag Plaza (themes/default/maps/starter_meadow.tscn) as a business-district plaza
# at the foot of an office tower, and Basement Parking (thistle_hollow.tscn) as an underground car park.
#   python tools/mapgen/redress.py <repo root> <godot console exe> [plaza|basement]
# Only the LOOK is written. The collision (every StaticBody3D and CollisionShape3D, their shapes, transforms and map_* metadata) is copied from the scene as it
# is, text for text, and the authoring scene (size, paint, markers) is not touched, so the logic grid, the minimap picture and the scene hash stay what they
# are: `client/export-maps.ps1 -Check` passes without a new export (docs/MAP_AUTHORING.md, ARCHITECTURE §5.3). Every MeshInstance3D of the scene and its
# "Decoration" node are replaced by two: the ground (a tiled shader on the toon ramp) and ONE mesh for everything else, with the colours as vertex colours,
# built by merge_look.gd as for the office floor (office_floor.py): 2 draw calls a map, whatever the number of pieces (ARCHITECTURE §9).
# The plans below are the source to edit. They read the committed grid (content/maps/<name>.grid.json) for two things: shapes that follow the blocked cells
# (the pool's kerb), and a check that the look agrees with the logic: a piece that stands up from the ground (higher than LOW, starting below OVERHEAD) must
# stand on blocked cells, outside the map, or on the cell of an NPC (its stall is part of it); the script stops otherwise. Flat paint and overhead pieces
# (awnings, signs) are free. The camera looks north at 50 degrees (§7.2): a piece h high hides 0.84 h cells north of it, and at the screen's top edge only
# what is lower than about 4.7 - 0.7 d is seen d cells north of the player, so nothing here is tall for its own sake.
# Size: the scene is text and the theme pack has a size budget (ThemePackTests), so pieces are spare with their vertices: a box has only the faces the
# camera can see (never the north one), stripes are paint on one box, and the mesh is saved with compressed attributes.
import base64
import json
import math
import os
import re
import shutil
import subprocess
import sys
import tempfile

ROOT, GODOT = sys.argv[1], sys.argv[2]
ONLY = sys.argv[3] if len(sys.argv) > 3 else ""
LOW, OVERHEAD, SKIN = 0.2, 2.0, 0.1   # SKIN: how far a facade detail (a door frame, a pipe) may stick out over the next cell

# themes/default/palette.json, by name (sRGB), and the colours mixed from it for the two maps.
PAL = {
    "ink": "#2a2226", "cream": "#efe3c8", "steel": "#a9b3bf", "steel_deep": "#7d8896", "lumen_blue": "#2f6fa8", "navy": "#3e4a5c", "violet": "#6a4a9c", "teal": "#2b8a8f",
    "gold": "#d4a843", "leaf": "#7fbf5a", "sun": "#f2c94c", "amber": "#e0913a", "berry": "#c8506a", "rose": "#ef9aa8", "sky": "#78b8e8", "lilac": "#a98bd8",
    "stone": "#9aa0a6", "bark": "#7a5536", "mint": "#7fd8b0", "leather": "#8a5a33", "hair_ash": "#c9b79a", "moss": "#6f8f4e", "moss_deep": "#4c6b3a",
}


def rgb(name):
    h = PAL[name].lstrip("#")
    return tuple(int(h[i:i + 2], 16) / 255 for i in (0, 2, 4))


def mix(a, b, t):
    a = rgb(a) if isinstance(a, str) else a
    b = rgb(b) if isinstance(b, str) else b
    return tuple(a[i] * (1 - t) + b[i] * t for i in range(3))


# The key light and the ambient together draw a lit, flat surface about a tenth brighter than its colour, so the pale tones stop short of white.
COLORS = {name: rgb(name) for name in PAL}
COLORS.update({
    "white": (0.86, 0.87, 0.86),
    "warp": (0.55, 0.3, 0.8),               # the pad every warp has had since the template (unshaded there, glowing here)
    "water": (0.36, 0.62, 0.80),
    "water_light": (0.55, 0.76, 0.90),
    "glass": (0.58, 0.78, 0.92),
    "glass_deep": (0.30, 0.52, 0.66),
    "hedge": mix("moss", "leaf", 0.35),
    # the plaza
    "path": (0.83, 0.79, 0.69),             # the walking lines: the palest paving
    "court": (0.80, 0.71, 0.57),            # the welcome court (the safe zone)
    "kerb": (0.62, 0.62, 0.61),
    "sand": (0.76, 0.69, 0.56),             # the pocket park
    "soil": (0.42, 0.30, 0.22),
    "terracotta": mix("amber", "bark", 0.45),
    "slate": (0.48, 0.57, 0.62),            # the cafe terrace
    "slate_light": (0.55, 0.64, 0.68),
    "coffee": (0.36, 0.24, 0.17),
    "deck": (0.70, 0.55, 0.39),
    "deck_line": (0.57, 0.43, 0.30),
    "cobble": (0.62, 0.65, 0.68),           # the fountain court and the loading bay
    "cobble_light": (0.72, 0.74, 0.74),
    "asphalt": (0.38, 0.40, 0.45),          # the driveway to the basement
    "asphalt_deep": (0.28, 0.29, 0.34),
    "gravel": (0.55, 0.50, 0.45),           # the vacant lot
    "gravel_deep": (0.47, 0.43, 0.39),
    "puddle": (0.40, 0.50, 0.58),
    "skirt": (0.52, 0.53, 0.55),            # the pavement outside the map
    "concrete": (0.68, 0.67, 0.64),
    "concrete_deep": (0.52, 0.52, 0.52),
    "tower": (0.36, 0.52, 0.68),
    "tunnel": (0.10, 0.10, 0.13),
    # the basement
    "b_earth": (0.17, 0.18, 0.21),          # what is behind the walls: dark, so no sky shows around a basement
    "b_wall": (0.50, 0.51, 0.54),
    "b_wall_deep": (0.36, 0.37, 0.41),
    "b_pillar": (0.64, 0.64, 0.65),
    "b_paint": (0.80, 0.80, 0.76),
    "b_pool": (0.41, 0.41, 0.43),           # a lamp's light on the floor, painted: the floor's own grey, lighter and a little warm
    "b_pool_core": (0.49, 0.48, 0.47),
    "lamp": (1.0, 0.86, 0.55),
    "daylight": (0.80, 0.86, 0.90),
})
PLAZA_TILES = ((0.71, 0.70, 0.67), (0.675, 0.665, 0.64))
BASEMENT_TILES = ((0.335, 0.345, 0.385), (0.31, 0.32, 0.36))


def linear(c):
    return [round(((v + 0.055) / 1.055) ** 2.4 if v > 0.04045 else v / 12.92, 5) for v in c]


class Look:
    """The pieces of one map's mesh, and the check that what stands up stands on blocked cells."""

    def __init__(self, name, grid=None):
        # grid: the exported grid's fields, for a map whose plan is where its grid comes from (skywalk.py, T-1033); else the committed file is read.
        grid = grid or json.load(open(os.path.join(ROOT, "content", "maps", name + ".grid.json"), encoding="utf-8"))
        self.w, self.h = grid["width"], grid["height"]
        cells = base64.b64decode(grid["cells"])
        self.walkable = [[cells[y * self.w + x] & 1 == 1 for x in range(self.w)] for y in range(self.h)]
        self.blocks_los = [[cells[y * self.w + x] & 2 == 2 for x in range(self.w)] for y in range(self.h)]
        self.npc_cells = {(n["cell"]["x"], n["cell"]["y"]) for n in grid["npcs"]}
        self.warps = [(p["cell"]["x"], p["cell"]["y"]) for p in grid["warps"]]
        self.plan = {"compress": True, "boxes": [], "planes": [], "cylinders": [], "discs": [], "polys": []}
        self.problems = []
        self.overhead = 0
        self.vertices = 0

    def _c(self, color):
        return linear(COLORS[color] if isinstance(color, str) else color)

    def _stands(self, what, x0, z0, x1, z1, y0, y1, ground):
        if ground or y1 <= LOW:
            return
        if y0 >= OVERHEAD:
            self.overhead += 1
            return
        for cy in range(max(0, math.floor(z0 + SKIN)), min(self.h - 1, math.ceil(z1 - SKIN) - 1) + 1):
            for cx in range(max(0, math.floor(x0 + SKIN)), min(self.w - 1, math.ceil(x1 - SKIN) - 1) + 1):
                if self.walkable[cy][cx] and (cx, cy) not in self.npc_cells:
                    self.problems.append("%s stands on the walkable cell %d,%d (y %.2f to %.2f)" % (what, cx, cy, y0, y1))
                    return

    def _add(self, kind, piece, glow, vertices):
        if glow:
            piece["glow"] = True
        self.plan[kind].append(piece)
        self.vertices += vertices

    def box(self, x0, y0, z0, x1, y1, z1, color, faces="tsew", glow=False, ground=False):
        """faces: t top, s south, e east, w west (n north is never seen by a camera that looks north)."""
        assert x1 > x0 and y1 > y0 and z1 > z0, (x0, y0, z0, x1, y1, z1)
        self._stands("a box", x0, z0, x1, z1, y0, y1, ground)
        self._add("boxes", {"min": [x0, y0, z0], "max": [x1, y1, z1], "color": self._c(color), "faces": faces}, glow, 4 * len(faces))

    def flat(self, x0, z0, x1, z1, color, y=0.01, glow=False):
        assert x1 > x0 and z1 > z0, (x0, z0, x1, z1)
        self._add("planes", {"x0": x0, "z0": z0, "x1": x1, "z1": z1, "y": y, "color": self._c(color)}, glow, 4)

    def cyl(self, x, z, radius, y0, y1, color, segments=8, glow=False):
        self._stands("a cylinder", x - radius, z - radius, x + radius, z + radius, y0, y1, False)
        self._add("cylinders", {"x": x, "y": y0, "z": z, "radius": radius, "height": y1 - y0, "segments": segments, "color": self._c(color)}, glow, 7 * segments)

    def disc(self, x, z, radius, color, y=0.02, segments=12, glow=False):
        self._add("discs", {"x": x, "y": y, "z": z, "radius": radius, "segments": segments, "color": self._c(color)}, glow, segments + 1)

    def poly(self, points, normal, color, glow=False):
        self._add("polys", {"points": [list(p) for p in points], "normal": list(normal), "color": self._c(color)}, glow, len(points))

    # ---- shapes made of the above ----
    def bars_x(self, x0, z0, x1, z1, step, base, bar, y=0.02):
        """A flat strip of one colour with bars of another every second step along x."""
        self.flat(x0, z0, x1, z1, base, y)
        x = x0
        while x < x1 - 1e-6:
            self.flat(x, z0, min(x + step, x1), z1, bar, y + 0.002)
            x += 2 * step

    def runs(self, cells, color, y):
        """Flat paint over a set of cells, one piece per run of cells in a row."""
        for cy in sorted({c[1] for c in cells}):
            xs = sorted(c[0] for c in cells if c[1] == cy)
            start = prev = xs[0]
            for x in xs[1:] + [None]:
                if x is None or x != prev + 1:
                    self.flat(start, cy, prev + 1, cy + 1, color, y)
                    start = x
                prev = x

    def arrow(self, x, z, length, color, y=0.03, east=True, width=0.22, head=0.55):
        """A flat arrow along x, its middle at x, z."""
        d = 1 if east else -1
        tail, neck, tip = x - d * length / 2, x + d * (length / 2 - head), x + d * length / 2
        self.flat(min(tail, neck), z - width / 2, max(tail, neck), z + width / 2, color, y)
        self.poly([(neck, y, z - head * 0.6), (tip, y, z), (neck, y, z + head * 0.6)], (0, 1, 0), color)

    def chevron(self, x, z, size, color, y=0.03, east=True, thick=0.22):
        """A flat > (or <) of two slanted bars."""
        d = 1 if east else -1
        for s in (-1, 1):
            self.poly([(x - d * size / 2, y, z + s * size / 2), (x - d * size / 2 + d * thick, y, z + s * size / 2), (x + d * size / 2, y, z), (x + d * size / 2 - d * thick, y, z)], (0, 1, 0), color)

    def sunburst(self, x, z, radius, y, core, rays, count=12):
        """The district's emblem, flat: a disc with rays (Sinag: a ray of the sun)."""
        for i in range(count):
            a = math.tau * i / count
            w = math.tau / count * 0.28
            self.poly([(x + math.cos(a - w) * radius * 0.62, y, z + math.sin(a - w) * radius * 0.62), (x + math.cos(a) * radius, y, z + math.sin(a) * radius),
                       (x + math.cos(a + w) * radius * 0.62, y, z + math.sin(a + w) * radius * 0.62)], (0, 1, 0), rays)
        self.disc(x, z, radius * 0.5, core, y + 0.002)

    def post(self, x, z, y0, y1, color="steel_deep", half=0.04):
        self.box(x - half, y0, z - half, x + half, y1, z + half, color, "sew")

    def lamp_post(self, x, z, base, top=2.3):
        """A thin post with a glowing head. Only ever on a blocked cell (the check sees its post)."""
        self.post(x, z, base, top, "navy", 0.05)
        self.box(x - 0.14, top, z - 0.14, x + 0.14, top + 0.2, z + 0.14, "lamp", glow=True)

    def hedge(self, x0, z0, x1, z1, base=0.35, top=1.0, faces="tsew"):
        self.box(x0, 0, z0, x1, base, z1, "kerb", faces.replace("t", ""))
        self.box(x0 + 0.1, base, z0 + 0.1, x1 - 0.1, top, z1 - 0.1, "hedge", faces)
        self.flat(x0, z0, x1, z1, "kerb", base)

    def boom_gate(self, x, z0, z1, faces):
        """A striped arm across an opening that is blocked in the grid: the way on is the warp's, not a walk."""
        self.box(x - 0.2, 0, z0, x + 0.2, 1.0, z0 + 0.3, "navy")
        self.box(x - 0.05, 0.72, z0 + 0.3, x + 0.05, 0.84, z1, "white", faces)
        z = z0 + 0.3
        while z < z1 - 1e-6:
            self.box(x - 0.055, 0.715, z, x + 0.055, 0.845, min(z + 0.45, z1), "amber", faces)
            z += 0.9

    def warp_pad(self, cell):
        self.flat(cell[0] + 0.06, cell[1] + 0.06, cell[0] + 0.94, cell[1] + 0.94, "warp", 0.035, glow=True)

    def count(self):
        return sum(len(v) for v in self.plan.values() if isinstance(v, list))


# ================================================================ Sinag Plaza ================================================================
def plaza():
    L = Look("starter_meadow")

    # ---- outside the map: the road to the south, and the buildings the plaza sits between (none of it can be walked on or stood behind) ----
    L.flat(-14, 32, 62, 33.3, "kerb", -0.02)
    L.flat(-14, 33.3, 62, 38.7, "asphalt", -0.02)
    L.flat(-14, 38.7, 62, 42, "skirt", -0.02)
    L.flat(-14, 33.3, 62, 33.45, "sun", -0.015)
    for x in range(-12, 62, 5):
        L.flat(x, 35.92, x + 2.2, 36.08, "white", -0.015)
    for (x, z, body, length) in ((5, 34.0, "berry", 2.3), (20, 36.6, "cream", 2.3), (33, 34.0, "sun", 3.4)):   # traffic, as blockouts
        L.box(x, 0.12, z, x + length, 0.6, z + 1.2, body)
        L.box(x + 0.45, 0.6, z + 0.12, x + length - 0.5, 0.95, z + 1.08, "glass_deep")

    # North: a row of shop fronts and offices. Their south face is the map's north wall; awnings hang over row 1 above head height.
    fronts = [  # x0, x1, height, wall, awning's colour or none, door colour or none (the loading bay's roller doors)
        (0, 7, 3.2, "cream", "lumen_blue", "glass_deep"),
        (7, 13, 2.6, mix("rose", "cream", 0.5), "berry", "bark"),
        (13, 19, 3.4, "steel", None, "glass_deep"),
        (19, 30, 2.4, mix("mint", "cream", 0.55), "leaf", "bark"),
        (30, 44, 3.0, "concrete", None, None),
        (44, 48, 3.4, "navy", None, "glass_deep"),
    ]
    for (x0, x1, h, wall, awning, door) in fronts:
        L.box(x0, 0, -6, x1, h, 1, wall)
        if door is None:
            for dx in range(int(x0) + 2, int(x1) - 3, 4):
                L.box(dx, 0, 1, dx + 3, 1.9, 1.05, "steel_deep", "s")
                for i in range(3):
                    L.box(dx, 0.35 + i * 0.5, 1.05, dx + 3, 0.42 + i * 0.5, 1.07, "steel", "s")
                L.bars_x(dx, 1.0, dx + 3, 1.3, 0.375, "sun", "navy")       # the dock's edge and its bay, painted
                for bx in (dx, dx + 3):
                    L.flat(bx - 0.04, 1.3, bx + 0.04, 3.4, "sun", 0.02)
            continue
        mid = (x0 + x1) / 2
        L.box(mid - 0.5, 0, 1, mid + 0.5, 1.6, 1.05, door, "s")
        for wx in (x0 + 0.7, x1 - 2.3):
            if abs(wx + 0.8 - mid) > 1.4:
                L.box(wx, 0.5, 1, wx + 1.6, 1.5, 1.05, "glass", "s")
        L.flat(mid - 0.7, 1.05, mid + 0.7, 1.8, "terracotta" if awning else "steel_deep", 0.02)   # a doormat
        if awning:
            L.box(x0 + 0.5, 2.0, 1, x1 - 0.5, 2.1, 1.55, "white", "ts")
            x = x0 + 0.5
            while x < x1 - 0.5 - 1e-6:
                L.flat(x, 1, min(x + 0.5, x1 - 0.5), 1.55, awning, 2.102)
                x += 1.0
    L.box(1.2, 3.2, -4.5, 2.6, 3.6, -3.3, "steel_deep")                    # aircon units on two roofs
    L.box(32, 3.0, -4.5, 33.4, 3.4, -3.3, "steel_deep")

    # West: Sinag Tower. The lift (the warp at 1,10) is its entrance: a glass lobby with gold door frames, a canopy with the sun emblem that stays over
    # the wall's own cells (a canopy over the warp cell would hide whoever stands north of it), and a carpet out to the walking line.
    L.box(-12, 0, -6, 0, 4.2, 15, "tower", "tse")
    L.box(0, 0, 1, 1, 2.2, 9.3, "navy", "tse")
    L.box(1, 0.5, 1.6, 1.04, 1.7, 8.9, "glass", "e")
    for y in (2.6, 3.4):
        L.box(0, y, 1, 0.04, y + 0.35, 15, "glass", "e")
    L.box(0, 0, 9.3, 1, 1.9, 11.7, "glass", "tse")
    L.box(1, 0, 9.72, 1.07, 1.72, 9.85, "gold", "se")
    L.box(1, 0, 11.15, 1.07, 1.72, 11.28, "gold", "se")
    L.box(1, 1.6, 9.85, 1.07, 1.72, 11.15, "gold", "e")
    L.box(1, 0, 9.85, 1.03, 1.6, 10.47, "glass_deep", "e")
    L.box(1, 0, 10.53, 1.03, 1.6, 11.15, "glass_deep", "e")
    L.box(-0.4, 2.05, 9.5, 1.3, 2.2, 11.5, "navy", "tse")
    L.sunburst(0.45, 10.5, 0.8, 2.21, "sun", "gold")
    L.box(0, 0, 11.7, 1, 2.2, 15, "navy", "tse")
    L.box(1, 0.5, 12.1, 1.04, 1.7, 14.6, "glass", "e")
    # The tower's low annex, behind a planter wall with lamps. Between its two halves the stairs up to the skywalk (T-1033; the warp at 1,19) rise west from
    # the warp's cell over the wall's own cells to a footbridge into the tower, under a blue sign with the stairs on it.
    L.box(-12, 0, 15, 0, 1.8, 18.3, "cream", "tse")
    L.box(-12, 0, 20.7, 0, 1.8, 33.3, "cream", "tse")
    L.box(-12, 0, 18.3, -7, 1.8, 20.7, "cream", "ts")
    L.hedge(0, 15, 1, 18.3, faces="tse")
    L.hedge(0, 20.7, 1, 32, faces="tse")
    L.poly([(1, 0, 18.5), (-7, 3.0, 18.5), (-7, 3.0, 20.5), (1, 0, 20.5)], (0.35, 0.94, 0), "concrete")
    for i in range(1, 8):
        x = 1 - i
        y = i * 3.0 / 8
        L.poly([(x, y + 0.02, 18.5), (x - 0.16, y + 0.08, 18.5), (x - 0.16, y + 0.08, 20.5), (x, y + 0.02, 20.5)], (0.35, 0.94, 0), "concrete_deep")
    L.poly([(1, 0, 20.5), (-7, 0, 20.5), (-7, 3.0, 20.5)], (0, 0, 1), "concrete_deep")
    L.poly([(1, 0.5, 20.5), (1, 0.56, 20.5), (-7, 3.56, 20.5), (-7, 3.5, 20.5)], (0, 0, 1), "steel")
    L.box(-9.5, 2.8, 15, -7, 3.0, 20.7, "concrete", "tse")
    L.box(-7.06, 3.5, 15, -7, 3.56, 18.5, "steel", "te")
    L.post(0.5, 18.4, 1.0, 2.2, "navy", 0.05)
    L.box(0.02, 2.2, 18.36, 0.98, 2.95, 18.44, "lumen_blue", "tse")
    for i in range(3):   # the sign: three steps going up
        L.box(0.2 + i * 0.2, 2.32, 18.44, 0.8, 2.47 + i * 0.16, 18.46 + i * 0.001, "white", "s")
    for z in (17.5, 23.5, 29.5):
        L.lamp_post(0.5, z, 1.0)

    # East: the parking building. The warp at 46,16 is its ramp down: an open cut between the building's two halves, a striped arm across the wall's
    # opening (those cells are blocked: the way down is the warp), hazard paint in front, and a parking sign of shapes on the wall beside it.
    L.box(48, 0, -6, 60, 2.8, 15, "concrete", "tsw")
    L.box(48, 0, 18, 60, 2.8, 33.3, "concrete", "tsw")
    L.box(54, 0, 15, 60, 2.8, 18, "concrete", "tw")
    for z0, z1 in ((-6, 15), (18, 33.3)):
        L.box(47.96, 1.7, z0, 48, 2.1, z1, "concrete_deep", "w")
    L.box(47, 0, 1, 48, 1.3, 15, "concrete", "tsw")
    L.box(47, 0, 18, 48, 1.3, 32, "concrete", "tsw")
    L.flat(47.15, 1, 47.85, 15, "sun", 1.302)
    L.flat(47.15, 18, 47.85, 32, "sun", 1.302)
    L.flat(47, 15, 48, 18, "asphalt", 0.01)
    L.poly([(48, 0, 15), (54, -2.2, 15), (54, -2.2, 18), (48, 0, 18)], (0.34, 1, 0), "asphalt")
    for i in range(3):   # arrows down the ramp, a hair above it
        x = 49.2 + i * 1.6
        y = -(x - 48) * 2.2 / 6 + 0.02
        L.poly([(x, y, 16.2), (x + 0.7, y - 0.26, 16.5), (x, y, 16.8)], (0.34, 1, 0), "white")
    L.poly([(48, 0, 15), (54, 0, 15), (54, -2.2, 15)], (0, 0, 1), "concrete_deep")
    L.poly([(54, -2.2, 15), (54, 0, 15), (54, 0, 18), (54, -2.2, 18)], (-1, 0, 0), "tunnel")
    L.boom_gate(47.5, 15, 18, "tsw")
    L.bars_x(44.5, 15, 47, 18, 0.5, "asphalt_deep", "sun")
    L.post(47.5, 14.89, 1.3, 1.5, "navy", 0.05)
    L.box(47.06, 1.5, 14.84, 47.94, 2.4, 14.92, "lumen_blue", "tsw")
    for (px0, py0, px1, py1) in ((47.28, 1.6, 47.42, 2.3), (47.42, 2.16, 47.72, 2.3), (47.6, 1.92, 47.72, 2.3), (47.42, 1.92, 47.72, 2.04)):
        L.box(px0, py0, 14.92, px1, py1, 14.95, "white", "s")

    # South: a hedge on a kerb with lamps, and the road behind it.
    L.box(1, 0, 31, 47, 0.4, 32, "kerb", "ts")
    for x in range(1, 47, 12):
        L.box(x + 0.6, 0.4, 31.15, min(x + 12, 47) - 0.05, 1.0, 31.85, "hedge")
        L.lamp_post(x + 0.3, 31.5, 0.4)

    # ---- inside: the ground's paint. Three tones show where to walk: the palest is a walking line, the court is the safe zone, the base tile is the rest ----
    L.flat(31, 1, 47, 13, "cobble")           # the fountain court, with the loading bay along its north side (Jammed Printers)
    L.flat(31, 13, 47, 19, "asphalt")         # the driveway to the basement (Rogue Pushcarts)
    L.flat(31, 19, 47, 31, "gravel")          # the vacant lot behind the hoarding (Plaza Mosquitoes)
    L.flat(19, 1, 30, 12.5, "sand")           # the pocket park (Desk Plants)
    L.flat(20, 18, 30, 31, "slate")           # the cafe terrace around the deck (Coffee Spills)
    L.flat(8, 7, 18, 14, "court")             # the welcome court: the safe zone
    for (x0, z0, x1, z1) in ((7.85, 6.85, 18.15, 7), (7.85, 14, 18.15, 14.15), (7.85, 7, 8, 14), (18, 7, 18.15, 14)):
        L.flat(x0, z0, x1, z1, "lumen_blue", 0.02)
    L.flat(2, 9, 7.85, 12, "path", 0.012)     # court to tower
    L.flat(11, 14.15, 14, 19, "path", 0.012)  # court to pool
    L.flat(14, 14.15, 21, 17, "path", 0.012)  # the boulevard: court to deck ...
    L.flat(28, 14, 31, 17, "path", 0.012)     # ... deck to driveway
    L.flat(18.15, 9, 19, 12, "path", 0.012)
    for z in (14, 17):                        # the boulevard's edge lines carry on across the driveway to the ramp
        L.flat(31.05, z - 0.06, 44.5, z + 0.06, "sun", 0.02)
    for x in range(32, 44, 3):
        L.flat(x, 15.44, x + 1.5, 15.56, "white", 0.02)
    L.arrow(36.5, 16.3, 2.2, "white")
    L.arrow(41.5, 16.3, 2.2, "white")
    L.flat(30.9, 13, 31.05, 19, "sun", 0.02)

    # The pool (the cross of water cells west of the deck): a kerb along every edge of it, a ring of the walking tone around it, a low sculpture.
    pool = {(x, y) for y in range(16, 28) for x in range(6, 22) if not L.walkable[y][x] and not L.blocks_los[y][x]}
    L.runs({(x, y) for y in range(15, 29) for x in range(5, 23)
            if (x, y) not in pool and L.walkable[y][x] and any((x + dx, y + dy) in pool for dx in (-1, 0, 1) for dy in (-1, 0, 1))}, "path", 0.014)
    L.runs(pool, "water", 0.03)
    k, kh = 0.14, 0.16

    def edge_runs(cells, dx, dy):
        """The pool's cells whose neighbour at dx, dy is not pool, as runs along the other axis: (fixed, from, to)."""
        out = []
        edge = sorted(((c[1], c[0]) if dy else (c[0], c[1])) for c in cells if (c[0] + dx, c[1] + dy) not in cells)
        for (fixed, at) in edge:
            if out and out[-1][0] == fixed and out[-1][2] == at - 1:
                out[-1][2] = at
            else:
                out.append([fixed, at, at])
        return out

    for (y, a, b) in edge_runs(pool, 0, -1):
        L.box(a, 0, y, b + 1, kh, y + k, "kerb", "ts")
    for (y, a, b) in edge_runs(pool, 0, 1):
        L.box(a, 0, y + 1 - k, b + 1, kh, y + 1, "kerb", "ts")
    for (x, a, b) in edge_runs(pool, -1, 0):
        L.box(x, 0, a, x + k, kh, b + 1, "kerb", "tse")
    for (x, a, b) in edge_runs(pool, 1, 0):
        L.box(x + 1 - k, 0, a, x + 1, kh, b + 1, "kerb", "tsw")
    for (x0, z0, x1) in ((11.6, 21.3, 13.4), (15.4, 23.5, 17.6), (12.2, 23.9, 13.3), (15.8, 20.9, 16.9)):
        L.flat(x0, z0, x1, z0 + 0.1, "water_light", 0.04)
    L.cyl(14.5, 22.5, 0.55, 0, 0.4, "kerb")
    L.box(14.25, 0.4, 22.25, 14.75, 1.0, 22.75, "gold")
    L.box(14.35, 1.0, 22.35, 14.65, 1.45, 22.65, "sun")

    # The fountain the first quests send a newcomer to (the reach cell is 40,12): the 3 x 2 block north of it, on a round court.
    L.disc(39.5, 9.6, 3.3, "cobble_light", 0.015, 20)
    L.disc(39.5, 9.6, 2.8, "path", 0.02, 20)
    L.sunburst(40.5, 12.4, 0.5, 0.025, "sun", "gold")
    L.box(38, 0, 8, 41, 0.5, 10, "kerb")
    L.flat(38.2, 8.2, 40.8, 9.8, "water", 0.502)
    L.cyl(39.5, 9, 0.3, 0.5, 1.0, "kerb")
    L.cyl(39.5, 9, 0.62, 1.0, 1.12, "stone", 10)
    L.disc(39.5, 9, 0.45, "water_light", 1.123, 10)
    L.box(39.42, 1.12, 8.92, 39.58, 1.55, 9.08, "white", glow=True)

    # The hedge between the park and the fountain court, and the lot's hoarding (the two inner walls).
    L.hedge(30, 4, 31, 13)
    L.box(30.3, 0, 20, 30.7, 1.0, 28, "white")
    for z in range(20, 28, 2):
        L.box(30.29, 0, z, 30.71, 1.005, z + 1, "amber", "tew")
    L.bars_x(31, 19, 47, 19.3, 0.5, "amber", "navy")
    for (x, z, r) in ((34.5, 23.2, 0.9), (39.8, 26.4, 1.1), (43.6, 21.8, 0.7), (36.2, 28.6, 0.8), (44.2, 28.9, 0.6)):
        L.disc(x, z, r, "gravel_deep", 0.02)
        L.disc(x + 0.1, z + 0.05, r * 0.62, "puddle", 0.025)

    # The pocket park: pots the Desk Plants got out of, painted flat (a pot that stood there would have to block the cell), each with a seedling left.
    for (x, z) in ((20.5, 2.5), (23.5, 4.5), (26.5, 2.5), (21.5, 7.5), (25.5, 8.5), (28.5, 5.5), (23.5, 10.5), (27.5, 11.0), (20.5, 10.5)):
        L.disc(x, z, 0.4, "terracotta", 0.02, 10)
        L.disc(x, z, 0.3, "soil", 0.025, 10)
        L.flat(x - 0.1, z - 0.1, x + 0.1, z + 0.1, "leaf", 0.03)

    # The cafe terrace: lighter tiles in a grid and what the Coffee Spills left.
    for x in range(20, 30, 2):
        for z in range(18 + (x // 2) % 2 * 2, 31, 4):
            L.flat(x, z, x + 2, min(z + 2, 31), "slate_light", 0.012)
    for (x, z, r) in ((21.4, 19.6, 0.33), (26.7, 21.2, 0.42), (23.3, 24.5, 0.3), (28.4, 26.6, 0.36), (21.8, 28.3, 0.4), (25.6, 29.2, 0.28)):
        L.disc(x, z, r, "coffee", 0.02, 9)

    # The deck (the raised cells 23..25 x 13..17 and their ramps: collision that was there): planks, and a yellow edge where each ramp starts.
    L.box(23, -0.2, 13, 26, 0.5, 18, "deck", "ts", ground=True)
    L.poly([(21, 0, 13), (23, 0.5, 13), (23, 0.5, 18), (21, 0, 18)], (-0.2425, 0.9701, 0), "deck")
    L.poly([(26, 0.5, 13), (28, 0, 13), (28, 0, 18), (26, 0.5, 18)], (0.2425, 0.9701, 0), "deck")
    L.poly([(21, 0, 18), (23, 0.5, 18), (23, 0, 18)], (0, 0, 1), "deck_line")
    L.poly([(26, 0.5, 18), (28, 0, 18), (26, 0, 18)], (0, 0, 1), "deck_line")
    for z in range(14, 18):
        L.flat(23, z - 0.03, 26, z + 0.03, "deck_line", 0.51)
    L.flat(20.85, 13, 21.0, 18, "sun", 0.02)
    L.flat(28.0, 13, 28.15, 18, "sun", 0.02)

    # ---- the welcome court: each NPC's stall stands on that NPC's own cell (nobody else can be expected to stand in it) or hangs above head height;
    # in front of each, a mat one cell wide in the stall's colour says where to stand to talk ----
    L.sunburst(12.5, 12.5, 1.1, 0.016, "sun", "gold", 16)                  # the start cell: the district's emblem set in the paving
    # Kuya Ben, Suki Corner (12,9): a shelf of goods behind him, a striped awning on two posts, a mat in front.
    L.box(12.06, 0, 9.04, 12.94, 1.0, 9.24, "bark")
    for i, c in enumerate(("berry", "sun", "teal", "leaf")):
        L.box(12.1 + i * 0.21, 1.0, 9.06, 12.27 + i * 0.21, 1.18, 9.22, c, "ts")
    for px in (12.1, 12.9):
        L.post(px, 9.08, 0, 2.25)
    L.box(11.5, 2.25, 8.7, 13.5, 2.33, 9.7, "white")
    L.box(11.5, 2.12, 9.66, 13.5, 2.25, 9.7, "white", "s")
    for i in range(4):
        L.flat(11.5 + i * 0.5, 8.7, 11.75 + i * 0.5, 9.7, "berry", 2.332)
        L.box(11.5 + i * 0.5, 2.12, 9.7, 11.75 + i * 0.5, 2.25, 9.702, "berry", "s")
    L.flat(12.1, 10.15, 12.9, 10.7, "berry", 0.02)
    # Jopet, IT Asset Desk (9,10): a service panel with a lit screen behind him, a flat roof, a mat.
    L.box(9.06, 0, 10.04, 9.94, 1.15, 10.2, "navy")
    L.box(9.2, 0.62, 10.2, 9.8, 1.05, 10.23, "glass", "s", glow=True)
    L.post(9.5, 10.1, 1.15, 2.3)
    L.box(8.95, 2.3, 9.75, 10.05, 2.4, 10.55, "teal")
    L.flat(9.1, 11.15, 9.9, 11.7, "teal", 0.02)
    # TL Carmela, CS Team Lead (14,10): a roll-up standee in the corner of her cell.
    L.box(14.58, 0, 10.05, 14.96, 1.75, 10.1, "lumen_blue", "sew")
    L.box(14.63, 1.3, 10.1, 14.91, 1.62, 10.12, "white", "s")
    for i in range(3):
        L.box(14.63, 0.5 + i * 0.25, 10.1, 14.85 - i * 0.06, 0.6 + i * 0.25, 10.12, "gold", "s")
    L.flat(14.1, 11.15, 14.9, 11.7, "lumen_blue", 0.02)
    # Ate Liza, Onboarding Buddy (11,10): the welcome sign, the sun on a board above head height, on a post in the corner of her cell.
    L.post(11.1, 10.08, 0, 2.2)
    L.box(10.62, 2.2, 10.04, 11.58, 2.95, 10.1, "lumen_blue")
    L.box(10.88, 2.35, 10.1, 11.32, 2.8, 10.13, "sun", "s", glow=True)
    L.box(10.72, 2.52, 10.1, 11.48, 2.63, 10.12, "gold", "s")
    L.box(11.045, 2.26, 10.1, 11.155, 2.89, 10.12, "gold", "s")
    L.flat(11.1, 11.15, 11.9, 11.7, "amber", 0.02)

    for cell in L.warps:
        L.warp_pad(cell)
    L.flat(2, 10, 7, 11, "berry", 0.02)       # the tower's carpet, from its doors to the walking line
    L.flat(2, 9.94, 7, 10.0, "gold", 0.022)
    L.flat(2, 11.0, 7, 11.06, "gold", 0.022)
    return L, PLAZA_TILES


# ================================================================ Basement Parking ================================================================
def basement():
    L = Look("thistle_hollow")

    # ---- the walls and what is behind them: dark, so no sky shows around a basement ----
    L.box(0, 0, 0, 20, 1.6, 1, "b_wall", "ts")                 # north: the tallest, a backdrop
    L.box(-14, 0, -8, 34, 1.61, 0, "b_earth", "t")
    L.box(0, 1.0, 1, 20, 1.08, 1.1, "berry", "ts")             # a fire main and a conduit along it
    L.box(0, 1.22, 1, 20, 1.28, 1.07, "steel", "ts")
    L.box(0, 0, 1, 1, 1.0, 6, "b_wall", "tse")
    L.box(0, 0, 9, 1, 1.0, 14, "b_wall", "tse")
    L.box(-14, 0, 0, 0, 1.01, 5.6, "b_earth", "ts")
    L.box(-14, 0, 9, 0, 1.01, 14, "b_earth", "ts")
    L.box(19, 0, 1, 20, 1.0, 14, "b_wall", "tsw")
    L.box(20, 0, 0, 34, 1.01, 14, "b_earth", "ts")
    L.box(1, 0, 13, 19, 0.6, 14, "b_wall", "ts")               # south: low, so the last rows are seen over it
    L.box(-14, 0, 14, 34, 0.61, 22, "b_earth", "t")
    L.bars_x(1, 13, 19, 13.12, 0.5, "sun", "asphalt_deep", 0.602)

    # The ramp at the warp (1,7): it rises west out of the opening in the wall, paler toward the daylight; a striped arm across it and green exit marks.
    L.flat(0, 6, 1, 9, "asphalt", 0.01)
    for (x, y, nx, ny, color) in ((0, 0.0, -2.5, 0.75, "asphalt"), (-2.5, 0.75, -5, 1.5, "b_wall"), (-5, 1.5, -8, 2.4, "concrete")):
        L.poly([(x, y, 6), (nx, ny, 6), (nx, ny, 9), (x, y, 9)], (0.3, 1, 0), color)
        L.poly([(x - 1.0, y + 0.32, 6.9), (x - 1.25, y + 0.395, 6.9), (x - 1.7, y + 0.53, 7.5), (x - 1.45, y + 0.455, 7.5)], (0.3, 1, 0), "mint")
        L.poly([(x - 1.0, y + 0.32, 8.1), (x - 1.25, y + 0.395, 8.1), (x - 1.7, y + 0.53, 7.5), (x - 1.45, y + 0.455, 7.5)], (0.3, 1, 0), "mint")
    L.poly([(-8, 2.4, 6), (-14, 2.4, 6), (-14, 2.4, 9), (-8, 2.4, 9)], (0, 1, 0), "daylight", glow=True)
    L.poly([(0, 0, 9), (-8, 2.4, 9), (-14, 2.4, 9), (-14, 0, 9)], (0, 0, 1), "b_wall_deep")
    L.box(-14, 0, 5.6, 0, 3.0, 6, "b_wall_deep", "ts")         # the ramp's north wall, a backdrop; its south side stays as low as the wall
    L.boom_gate(0.5, 6, 9, "tse")
    for x in (2.6, 3.5):
        L.chevron(x, 7.5, 0.7, "mint", east=False)
    L.box(0.2, 1.0, 5.4, 0.8, 1.3, 5.9, "mint", glow=True)     # the exit light on the wall beside the opening

    # The stairwell up to the skywalk (T-1033; the warp at 1,11): a door in the west wall with a lit frame, and the same green marks on the floor.
    L.box(1, 0, 10.6, 1.03, 0.92, 11.4, "tunnel", "e")
    L.box(1, 0.92, 10.5, 1.06, 1.1, 11.5, "mint", "tse", glow=True)
    for i in range(3):
        L.box(1.03, 0.1 + i * 0.26, 10.7, 1.05, 0.2 + i * 0.26, 11.3, "b_wall", "e")
    for x in (2.6, 3.5):
        L.chevron(x, 11.5, 0.7, "mint", east=False)

    # ---- the floor's paint: bays along the north and south walls, the driving lane between them ----
    for x in (1, 3.5, 6, 8.5, 11, 13.5, 16, 18.5):
        L.flat(x - 0.04, 1.1, x + 0.04, 3.0, "b_paint", 0.02)
        if x != 1:
            L.flat(x - 0.04, 11.2, x + 0.04, 13, "b_paint", 0.02)
    L.flat(1.5, 11.2, 19, 11.28, "b_paint", 0.02)
    for x in range(4, 18, 3):
        L.flat(x, 7.44, x + 1.4, 7.56, "sun", 0.02)
    L.arrow(6.2, 6.6, 2.0, "b_paint")
    L.arrow(11.5, 8.4, 2.0, "b_paint", east=False)
    L.arrow(16.3, 6.6, 2.0, "b_paint")

    # The pillar (the 2 x 2 block at 4..5, 3..4): concrete with a hazard band, a lamp on it.
    L.box(4, 0, 3, 6, 1.2, 5, "b_pillar")
    L.box(4, 0, 5.0, 6, 0.45, 5.02, "sun", "s")
    for i in range(4):
        L.box(4.25 + i * 0.5, 0, 5.02, 4.5 + i * 0.5, 0.45, 5.03, "asphalt_deep", "s")
    L.box(4.7, 0.9, 5.0, 5.3, 1.05, 5.06, "lamp", "ts", glow=True)

    # The parked shuttle van (the 3 x 2 block at 13..15, 9..10, which does not block the line of sight): low, in its own bay.
    L.flat(12.96, 8.9, 13.04, 11.1, "b_paint", 0.02)
    L.flat(15.96, 8.9, 16.04, 11.1, "b_paint", 0.02)
    L.flat(13.1, 9.1, 15.9, 10.95, "b_earth", 0.015)
    L.box(13.15, 0.14, 9.22, 15.85, 0.62, 10.78, "amber")
    L.box(13.75, 0.62, 9.34, 15.45, 0.98, 10.66, "cream")
    L.box(13.75, 0.66, 10.66, 15.45, 0.92, 10.69, "glass_deep", "s")
    L.box(15.45, 0.66, 9.44, 15.48, 0.92, 10.56, "glass_deep", "e")
    for wx in (13.55, 14.95):
        L.box(wx, 0, 10.74, wx + 0.5, 0.36, 10.82, "ink", "sew")
    L.box(15.85, 0.3, 9.35, 15.88, 0.45, 9.65, "lamp", "e", glow=True)
    L.box(15.85, 0.3, 10.35, 15.88, 0.45, 10.65, "lamp", "e", glow=True)

    # Low warm lamps on the walls, each with its light painted on the floor (no light source: one directional light is the budget, §9).
    for x in (2.5, 8.5, 14.5):
        L.box(x - 0.3, 1.3, 1.0, x + 0.3, 1.45, 1.1, "lamp", "ts", glow=True)
        L.disc(x, 2.0, 1.9, "b_pool", 0.012, 16)
        L.disc(x, 1.8, 1.15, "b_pool_core", 0.014, 14)
    for x in (5.5, 11.0, 16.5):
        L.box(x - 0.3, 0.6, 13.2, x + 0.3, 0.72, 13.5, "lamp", "ts", glow=True)
        L.disc(x, 12.3, 1.7, "b_pool", 0.012, 16)
        L.disc(x, 12.5, 1.0, "b_pool_core", 0.014, 14)
    L.box(19.0, 1.0, 6.2, 19.3, 1.12, 6.8, "lamp", "tsw", glow=True)
    L.disc(18.0, 6.5, 1.5, "b_pool", 0.012, 16)
    L.disc(18.3, 6.5, 0.85, "b_pool_core", 0.014, 14)
    L.disc(5.0, 5.9, 1.3, "b_pool", 0.012, 16)

    for cell in L.warps:
        L.warp_pad(cell)
    return L, BASEMENT_TILES


# ================================================================ writing ================================================================
GROUND_SHADER = '''[sub_resource type="Shader" id="checker"]
code = "shader_type spatial;
#include \\"../render/toon_light.gdshaderinc\\"
uniform vec3 a : source_color = vec3(%s, %s, %s);
uniform vec3 b : source_color = vec3(%s, %s, %s);
varying vec3 world;
void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}
void fragment() {
	ALBEDO = mod(floor(world.x) + floor(world.z), 2.0) < 0.5 ? a : b;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}
"'''


def merge(plan):
    here = os.path.dirname(os.path.abspath(__file__))
    work = tempfile.mkdtemp(prefix="mapgen-")
    try:
        shutil.copy(os.path.join(here, "merge_look.gd"), work)
        with open(os.path.join(work, "project.godot"), "w", newline="\n") as out:
            out.write('config_version=5\n\n[application]\n\nconfig/name="mapgen"\n')
        with open(os.path.join(work, "plan.json"), "w", newline="\n") as out:
            json.dump(plan, out)
        done = subprocess.run([GODOT, "--headless", "--path", work, "--script", "merge_look.gd", "--", os.path.join(work, "plan.json"), os.path.join(work, "look.tres")],
                              capture_output=True, text=True, timeout=180)
        print("\n".join(line for line in done.stdout.splitlines() if line.startswith("[merge_look]")))
        return re.search(r"^_surfaces = \[\{.*?^\}\]$", open(os.path.join(work, "look.tres"), encoding="utf-8").read(), re.S | re.M).group(0)
    finally:
        shutil.rmtree(work, ignore_errors=True)


def f(v):
    s = ("%.4f" % v).rstrip("0").rstrip(".")
    return "0" if s in ("", "-0") else s


def write(name, look, ground):
    if look.problems:
        raise SystemExit(name + ": the look disagrees with the grid:\n  " + "\n  ".join(look.problems))
    path = os.path.join(ROOT, "themes", "default", "maps", name + ".tscn")
    text = open(path, encoding="utf-8").read().replace("\r\n", "\n")
    sections = [s.rstrip("\n") for s in re.split(r"(?m)^(?=\[(?:gd_scene|sub_resource|ext_resource|node) )", text) if s.strip()]
    kept_subs, kept_nodes = [], []
    for s in sections[1:]:
        head = s.split("\n", 1)[0]
        kind = re.search(r'type="([^"]+)"', head)
        if head.startswith("[sub_resource"):
            if kind.group(1).endswith("Shape3D"):
                kept_subs.append(s)        # collision: as it is
        elif head.startswith("[node"):
            if kind.group(1) == "MeshInstance3D" or 'name="Decoration"' in head:
                continue                    # the old look
            kept_nodes.append(s)            # the root, the bodies, their shapes, their containers: as they are
        else:
            raise SystemExit(name + ": a section this script does not know: " + head)
    a, b = ground
    subs = kept_subs + [
        GROUND_SHADER % tuple(f(v) for v in a + b),
        '[sub_resource type="ShaderMaterial" id="ground_mat"]\nrender_priority = 0\nshader = SubResource("checker")\nshader_parameter/a = null\nshader_parameter/b = null',
        '[sub_resource type="PlaneMesh" id="ground_mesh"]\nmaterial = SubResource("ground_mat")\nsize = Vector2(%d, %d)' % (look.w, look.h),
        # White, with the vertex colours as its colour: the toon material that replaces it in the game reads them too (ARCHITECTURE §7.9).
        '[sub_resource type="StandardMaterial3D" id="look_mat"]\nvertex_color_use_as_albedo = true\nmetallic_specular = 0.0',
        '[sub_resource type="ArrayMesh" id="look_mesh"]\n' + merge(look.plan).replace('"index_count"', '"material": SubResource("look_mat"),\n"index_count"', 1),
    ]
    nodes = []
    for s in kept_nodes:
        nodes.append(s)
        if s.startswith('[node name="Shape" type="CollisionShape3D" parent="Ground"]'):
            nodes.append('[node name="Mesh" type="MeshInstance3D" parent="Ground"]\ntransform = Transform3D(1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0.5, 0)\nmesh = SubResource("ground_mesh")')
    assert len(nodes) == len(kept_nodes) + 1, "the ground's shape was not found"
    nodes.append('[node name="Decoration" type="Node3D" parent="."]')
    nodes.append('[node name="Look" type="MeshInstance3D" parent="Decoration"]\nmesh = SubResource("look_mesh")')
    with open(path, "w", newline="\n", encoding="utf-8") as out:
        out.write("[gd_scene format=4]\n\n" + "\n\n".join(subs) + "\n\n" + "\n\n".join(nodes) + "\n")
    print("%s: %d pieces in one mesh, %d vertices (%d pieces overhead); %d collision sections kept as they were; %d bytes"
          % (name, look.count(), look.vertices, look.overhead, len(kept_subs) + len(kept_nodes), os.path.getsize(path)))


if __name__ == "__main__":   # skywalk.py (T-1033) imports the pieces above
    for (key, name, build) in (("plaza", "starter_meadow", plaza), ("basement", "thistle_hollow", basement)):
        if ONLY in ("", key):
            write(name, *build())
