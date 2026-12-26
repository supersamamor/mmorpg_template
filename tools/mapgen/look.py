# The map look system of the game's theme (T-1075, D-1074 option B), shared by every map writer: a preset per map (sky or background, key light, ambient, haze,
# ground pattern, cutaway tops), the look mask baked from the grid, wall trims (a cap lip, a foot band, pilasters every 3 cells and accent panels on faces toward
# the floor), dressing pieces for the one merged mesh, and the writer of the map scene into themes/office/maps.
#   imported by office_maps.py:  python tools/mapgen/office_maps.py <repo root> <godot console exe> [<map key>]
# Only the LOOK is new. The collision of the map's scene in themes/default (every StaticBody3D and CollisionShape3D, their shapes, transforms and map_* metadata)
# is copied text for text, and nothing in themes/default or content/ is written, so the grid, the minimap picture and `export-maps -Check` stay as they are
# (OfficeMapLookTests compares the collision). The client draws the office scene because the game's theme comes first in the chain; themes/default keeps the
# template's scene for every other theme.
# The scene has two meshes, two draw calls (ARCHITECTURE §9): the ground (themes/office/render/map_ground.gdshader) and one merged mesh
# (map_look.gdshader); both read the look mask <map>.look.png, 4 pixels a cell, baked here (per-pixel noise and neighbour taps were too slow on an Intel UHD).
# And its own environment (sky or a background colour, ambient, haze, the key light at the theme's sun angle): the client uses it instead of the theme's
# one environment while the map is shown (ToonLook.UseEnvironmentOf).
import base64
import contextlib
import io
import json
import math
import os
import re
import struct
import zlib

from redress import COLORS, Look, ROOT, linear, merge, f, LOW

MASK_PER_CELL = 4                       # pixels a cell in the look mask
MASK_SUFFIX = ".look.png"
OFFICE_MAPS = os.path.join(ROOT, "themes", "office", "maps")
OFFICE_MANIFEST = os.path.join(ROOT, "themes", "office", "asset-manifest.json")
PROP_META = "prop_asset_key"            # a map prop marker's metadata (T-1069, Game.Content.Maps.MapPropMarker)
DEFAULT_MAPS = os.path.join(ROOT, "themes", "default", "maps")
THEME_ENVIRONMENT = os.path.join(ROOT, "themes", "default", "render", "environment.tscn")
PATTERNS = {"soft_tiles": 0, "tiles": 1, "planks": 2, "slabs": 3, "carpet": 4, "asphalt": 5}   # map_ground.gdshader's `pattern`
OBSTACLE_SHARE = 0.9                    # a top on a blocked cell is at most this share of the walkable floor's darkest (linear luminance)
JOINT_SHARE = 0.7                       # a joint is at least this share of the darker tone (linear; about 15 % in sRGB, D-1074 "Readability rules")
FOOT = 0.3                              # wall sides this much darker at the floor
WALL_TRIM_STEP = 3                      # a pilaster every this many cells on a long face


def template_plan(script, marker="# ---- the look ----", grid_name=None):
    """T-1075 batches 2-4: the plan part of a template map writer (skywalk.py, rooftop.py, office_floor.py, dungeons.py, takeover.py): its source run up to
    `marker` in a namespace of its own, so its constants (and its cell grid, where it makes one: '.' walkable, '#' a wall, anything else blocked) can be read
    without writing its scenes (those writers write when they run). A grid it makes is checked against the committed one: the office look follows the grid
    the server has."""
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), script)
    text = open(path, encoding="utf-8").read()
    assert marker in text, (script, "no marker", marker)
    space = {"__name__": "template_plan", "__file__": path}
    with contextlib.redirect_stdout(io.StringIO()):
        exec(compile(text[:text.index(marker)], path, "exec"), space)
    if "grid" in space:
        grid = space["grid"]
        committed = json.load(open(os.path.join(ROOT, "content", "maps", (grid_name or space.get("NAME", script[:-3])) + ".grid.json"), encoding="utf-8"))
        cells = base64.b64decode(committed["cells"])
        for y, row in enumerate(grid):
            for x, mark in enumerate(row):
                assert (cells[y * committed["width"] + x] & 3) == (1 if mark == "." else 2 if mark == "#" else 0), (script, x, y, mark, "the template's plan and the committed grid differ")
    return space


def hex_rgb(h):
    h = h.lstrip("#")
    return tuple(int(h[i:i + 2], 16) / 255 for i in (0, 2, 4))


def luma(srgb):
    """Relative luminance of an sRGB colour, in linear light (as the shaders compare)."""
    r, g, b = linear(srgb)
    return 0.2126 * r + 0.7152 * g + 0.0722 * b


def walkable_min(ground, wear):
    """The darkest the walkable floor's large areas draw (before light): the darker tone, its shaded bevel, grain and the most wear. The contact shadow is an
    edge cue at a wall's foot and the joints thin lines (held to JOINT_SHARE), so neither counts here (OfficeMapLookTests repeats this sum)."""
    tone = min(luma(hex_rgb(ground["tone_a"])), luma(hex_rgb(ground["tone_b"])))
    return tone * (1 - ground.get("bevel", 0.06)) * (1 - ground.get("grain", 0.0) / 2) * (1 - wear)


def deck_min(tones, wear):
    """T-1075 batches 2-4: on a map whose walkable floor is drawn in the merged mesh (the skywalk's deck, the rooftop's membrane: the ground plane is the street
    far below), the darkest the floor's large areas draw: the darkest of the preset's "deck" tones and the most wear (OfficeMapLookTests repeats this)."""
    return min(luma(hex_rgb(c)) for c in tones) * (1 - wear)


def color(srgb):
    return "Color(%s, %s, %s, 1)" % tuple(f(v) for v in srgb)


# ================================================================ the mesh, with trims and dressing ================================================================
class DioramaLook(Look):
    """A map's one merged mesh in the look of D-1074 option B: Look's pieces and checks, plus codes for the map look shader, wall runs with trims, dressing."""

    def __init__(self, name, preset):
        super().__init__(name)
        self.name = name
        self.preset = preset
        self.motion = None
        self.props = []
        grid = json.load(open(os.path.join(ROOT, "content", "maps", name + ".grid.json"), encoding="utf-8"))
        self.zones = grid["zones"]          # T-1075 batches 2-4: the safe zones, bases and camera zones a plan paints or dresses around
        self.spawns = grid.get("spawns", [])

    def blocked(self, x, y):
        """Whether cell x, y cannot be walked (outside the map counts as blocked)."""
        return not (0 <= x < self.w and 0 <= y < self.h) or not self.walkable[y][x]

    def wall_cell(self, x, y):
        """Whether cell x, y blocks the line of sight (a wall; outside the map counts as one)."""
        return not (0 <= x < self.w and 0 <= y < self.h) or self.blocks_los[y][x]

    def cell_runs(self, test):
        """The cells for which test(x, y) holds, as rectangles (x0, y0, x1, y1), inclusive: runs along a row, joined with the same run in the rows below (as
        the template writers' runs(), but read from the committed grid)."""
        out, open_runs = [], {}
        for y in range(self.h + 1):
            row, x = {}, 0
            while y < self.h and x < self.w:
                if test(x, y):
                    start = x
                    while x < self.w and test(x, y):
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

    def zone_areas(self, kind):
        """The areas (x, y, w, h) of the grid's zones of this kind."""
        return [(z["area"]["x"], z["area"]["y"], z["area"]["w"], z["area"]["h"]) for z in self.zones if z["kind"] == kind]

    # A code for the pieces added inside `with L.code("plain"):` (merge_look.gd's "motion"). "plain" is only for what lies outside the map or far below it:
    # on it, every top must take the cutaway and the floor's wear, or the readability rule would not hold.
    class _Code:
        def __init__(self, look, motion):
            self.look, self.motion = look, motion

        def __enter__(self):
            self.look.motion = self.motion

        def __exit__(self, *_):
            self.look.motion = None

    def code(self, motion):
        assert motion in ("blink", "sway", "plain"), motion
        return DioramaLook._Code(self, motion)

    def _add(self, kind, piece, glow, vertices):
        # blink is a glow's code; sway and plain are a surface's (a glowing piece inside them stays a glow)
        if self.motion and glow == (self.motion == "blink"):
            piece.pop("glow", None)
            piece["motion"] = self.motion
            glow = False
            if self.motion == "plain":
                x0, z0, x1, z1 = _extent(kind, piece)
                # outside the map, or (T-1075 batches 2-4) far below its floor: the street under the skywalk, the city under the rooftop
                if x1 > 0 and z1 > 0 and x0 < self.w and z0 < self.h and _top(kind, piece) > BELOW:
                    self.problems.append("a plain piece (%s) lies over the map at %.2f,%.2f to %.2f,%.2f" % (kind, x0, z0, x1, z1))
        super()._add(kind, piece, glow, vertices)

    def box(self, x0, y0, z0, x1, y1, z1, color, faces="tsew", glow=False, ground=False, foot=0.0):
        super().box(x0, y0, z0, x1, y1, z1, color, faces, glow, ground)
        if foot:
            self.plan["boxes"][-1]["foot"] = foot

    def _floor_side(self, x0, z0, x1, z1, side):
        """The cells across the face `side` of the block x0..x1, z0..z1 that are walkable: trims go only on faces toward the floor (D-1074)."""
        cells = []
        if side == "s":
            cells = [(x, int(z1)) for x in range(int(x0), int(math.ceil(x1)))]
        elif side == "e":
            cells = [(int(x1), z) for z in range(int(z0), int(math.ceil(z1)))]
        elif side == "w":
            cells = [(int(x0) - 1, z) for z in range(int(z0), int(math.ceil(z1)))]
        return [c for c in cells if 0 <= c[0] < self.w and 0 <= c[1] < self.h and self.walkable[c[1]][c[0]]]

    def wall(self, x0, z0, x1, z1, height, tone, faces="tse", side=None, kit=(), skip=(), cap="cap", band="foot_band"):
        """A wall run on blocked cells: the block with its sides darker toward the floor, a light cap lip, and on the face `side` (s, e or w) toward walkable
        floor a dark foot band, a pilaster every 3 cells and, every other bay, an accent panel in one of the `kit` colours (never writing). `skip`: (from, to)
        spans along the face that get no trim (a door, an opening)."""
        self.box(x0, 0, z0, x1, height, z1, tone, faces, foot=FOOT)
        self.trim(x0, z0, x1, z1, height, tone, faces, side, kit, skip, cap, band)

    def trim(self, x0, z0, x1, z1, height, tone, faces="tse", side=None, kit=(), skip=(), cap="cap", band="foot_band"):
        """wall()'s trims alone, on a block drawn otherwise (T-1075 batches 2-4: a shop front, a rack row): the cap lip and, on the face toward the floor, the
        foot band, the pilasters and the accent panels. `cap` None leaves the lip out."""
        lip = 0.05
        grow = {"s": (0, 0, 0, lip), "e": (0, 0, lip, 0), "w": (-lip, 0, 0, 0)}.get(side, (0, 0, 0, 0))
        if cap:
            self.box(x0 + grow[0], height, z0 + grow[1], x1 + grow[2], height + 0.06, z1 + grow[3], cap, faces)
        if side is None or not self._floor_side(x0, z0, x1, z1, side):
            return
        along = (x0, x1) if side == "s" else (z0, z1)
        free = _spans(along, skip)
        for (a, b) in free:
            self._face_box(side, x0, z0, x1, z1, a, b, 0.0, 0.1, 0.02, band)
        # pilasters on whole-cell steps, then the bays between them
        stops = [along[0]] + [s for s in range(int(math.ceil(along[0])) + WALL_TRIM_STEP, int(along[1]) - 1, WALL_TRIM_STEP)] + [along[1]]
        for s in stops[1:-1]:
            if any(a <= s <= b for (a, b) in free):
                self._face_box(side, x0, z0, x1, z1, s - 0.14, s + 0.14, 0.0, height, 0.07, _lighter(tone), foot=FOOT)
        if height < 0.9 or not kit:
            return
        for i, (a, b) in enumerate(zip(stops, stops[1:])):
            if i % 2 == 1 and b - a >= 2 and any(fa <= a + 0.3 and b - 0.3 <= fb for (fa, fb) in free):
                self._face_box(side, x0, z0, x1, z1, a + 0.4, b - 0.4, 0.3, height - 0.25, 0.03, kit[(i // 2) % len(kit)])

    def _face_box(self, side, x0, z0, x1, z1, a, b, y0, y1, proud, tone, foot=0.0):
        if side == "s":
            self.box(a, y0, z1, b, y1, z1 + proud, tone, "tsew", foot=foot)
        elif side == "e":
            self.box(x1, y0, a, x1 + proud, y1, b, tone, "tse", foot=foot)
        elif side == "w":
            self.box(x0 - proud, y0, a, x0, y1, b, tone, "tsw", foot=foot)

    # ---- dressing: repeated pieces in the one mesh (D-1074 "Props") ----
    def pipe(self, x0, x1, z, y, thick, tone):
        """A pipe or conduit along x, against a face (its top and south side)."""
        self.box(x0, y, z, x1, y + thick, z + thick, tone, "ts")

    def cable_tray(self, x0, x1, z0, z1, y, tone="steel_deep"):
        self.box(x0, y, z0, x1, y + 0.05, z1, tone, "ts")
        x = x0 + 0.4
        while x < x1 - 0.1:
            self.box(x, y + 0.05, z0 + 0.05, x + 0.3, y + 0.1, z1 - 0.05, "navy" if int(x) % 2 else "steel", "ts")
            x += 1.1

    def tube_light(self, x0, x1, z, y, blink=False):
        """A glowing fluorescent tube in a dark housing; blink: it flickers (the map shader's blink code)."""
        self.box(x0 - 0.05, y, z - 0.08, x1 + 0.05, y + 0.06, z + 0.08, "navy", "ts")
        if blink:
            with self.code("blink"):
                self.box(x0, y + 0.06, z - 0.04, x1, y + 0.1, z + 0.04, "lamp_cool", "ts", glow=True)
        else:
            self.box(x0, y + 0.06, z - 0.04, x1, y + 0.1, z + 0.04, "lamp_cool", "ts", glow=True)

    def puddle(self, x, z, radius):
        self.disc(x, z, radius, "puddle", 0.013, 12)
        self.disc(x + radius * 0.2, z - radius * 0.15, radius * 0.45, "water_light", 0.014, 10)

    def stain(self, x, z, radius, tone="stain"):
        self.disc(x, z, radius, tone, 0.012, 10)

    def wheel_stop(self, x0, x1, z):
        """A low concrete stop at a bay's head: under LOW, so it may lie on walkable floor."""
        self.box(x0, 0, z - 0.1, x1, LOW * 0.6, z + 0.1, "concrete", "tsew")
        self.box(x0 + 0.1, LOW * 0.6, z - 0.1, x0 + 0.35, LOW * 0.6 + 0.002, z + 0.1, "sun", "t")
        self.box(x1 - 0.35, LOW * 0.6, z - 0.1, x1 - 0.1, LOW * 0.6 + 0.002, z + 0.1, "sun", "t")

    def hazard_south(self, x0, x1, z, y0, y1, step=0.25):
        """Yellow and ink stripes on a south face."""
        self.box(x0, y0, z, x1, y1, z + 0.02, "sun", "s")
        x = x0 + step / 2
        while x < x1 - 1e-6:
            self.box(x, y0, z + 0.02, min(x + step, x1), y1, z + 0.03, "asphalt_deep", "s")
            x += 2 * step

    # ---- dressing of T-1075 batches 2-4 (D-1074 "Props": repeated pieces in the one mesh, spare with their vertices) ----
    def shrub(self, x, z, radius, y0, y1, tone="hedge", segments=5):
        """A rounded green clump that sways: a short cylinder with a smaller one on top (on a blocked cell, or outside the map)."""
        with self.code("sway"):
            self.cyl(x, z, radius, y0, y0 + (y1 - y0) * 0.65, tone, segments)
            self.cyl(x, z, radius * 0.62, y0 + (y1 - y0) * 0.65, y1, _lighter(tone), segments)

    def planter(self, x0, z0, x1, z1, top=0.45, tone="kerb", plant="hedge", faces="tsew", height=0.55):
        """A low box of soil with a shrub `height` high in it, on blocked cells (a pool's corner, beside a partition); a long one gets a shrub a cell."""
        self.box(x0, 0, z0, x1, top, z1, tone, faces, foot=0.2)
        self.flat(x0 + 0.06, z0 + 0.06, x1 - 0.06, z1 - 0.06, "soil", top + 0.002)
        long_x = (x1 - x0) >= (z1 - z0)
        n = max(1, int(round((x1 - x0) if long_x else (z1 - z0))))
        r = min(x1 - x0, z1 - z0, 1.0) * 0.42
        for i in range(n):
            t = (i + 0.5) / n
            cx, cz = (x0 + (x1 - x0) * t, (z0 + z1) / 2) if long_x else ((x0 + x1) / 2, z0 + (z1 - z0) * t)
            self.shrub(cx, cz, r, top, top + height, plant)

    def tree(self, x, z, base=0.0, trunk=1.4, crown=0.9, tone="hedge"):
        """A tree: a trunk and a crown of two stacked cylinders that sway. Only outside the map or on blocked cells north of everything (it is tall)."""
        self.box(x - 0.08, base, z - 0.08, x + 0.08, base + trunk, z + 0.08, "bark", "sew")
        with self.code("sway"):
            self.cyl(x, z, crown, base + trunk - 0.2, base + trunk + crown * 0.8, tone, 6)
            self.cyl(x, z, crown * 0.6, base + trunk + crown * 0.8, base + trunk + crown * 1.3, _lighter(tone), 5)

    def bollard(self, x, z, height=0.6, tone="steel_deep"):
        self.cyl(x, z, 0.09, 0, height, tone, 6)
        self.disc(x, z, 0.09, "sun", height + 0.001, 6)

    def cone(self, x, z, height=0.45):
        """A traffic cone: a square base and an orange post with a white band."""
        self.box(x - 0.16, 0, z - 0.16, x + 0.16, 0.04, z + 0.16, "asphalt_deep", "tsew")
        self.box(x - 0.08, 0.04, z - 0.08, x + 0.08, height, z + 0.08, "amber", "tsew")
        self.box(x - 0.085, height * 0.55, z - 0.085, x + 0.085, height * 0.7, z + 0.085, "white", "sew")

    def vent(self, x, z, tone="steel"):
        """A mushroom roof vent, 0.5 high (on a blocked cell)."""
        self.cyl(x, z, 0.1, 0, 0.35, tone, 6)
        self.cyl(x, z, 0.24, 0.35, 0.48, _lighter(tone), 6)

    def rug(self, x0, z0, x1, z1, tone, border, y=0.009, edge=0.16):
        """A bordered rug lying on the floor (paint: it takes the floor's wear and contact shadow)."""
        self.flat(x0, z0, x1, z1, border, y)
        self.flat(x0 + edge, z0 + edge, x1 - edge, z1 - edge, tone, y + 0.001)

    def joints(self, x0, z0, x1, z1, step, tone, y=0.008, width=0.03, along="xz"):
        """Thin joint lines every `step` cells across a floor drawn in the mesh (a deck's tiles, a membrane's seams)."""
        if "x" in along:
            x = math.floor(x0 / step) * step + step
            while x < x1 - 1e-6:
                self.flat(x - width / 2, z0, x + width / 2, z1, tone, y)
                x += step
        if "z" in along:
            z = math.floor(z0 / step) * step + step
            while z < z1 - 1e-6:
                self.flat(x0, z - width / 2, x1, z + width / 2, tone, y)
                z += step

    def desk_clutter(self, x0, z0, x1, z1, top, seed=0):
        """What lies on a desk: a monitor with a glowing screen every other place, a mug, a sheet of paper. Deterministic from the desk and the seed."""
        places = max(1, int((x1 - x0) // 1))
        for i in range(places):
            cx = x0 + (i + 0.5) * (x1 - x0) / places
            k = (i + seed + int(x0 * 7 + z0 * 3)) % 4
            if k in (0, 2):
                self.box(cx - 0.28, top, z0 + 0.12, cx + 0.28, top + 0.36, z0 + 0.18, "ink", "tsew")
                self.box(cx - 0.24, top + 0.06, z0 + 0.18, cx + 0.24, top + 0.32, z0 + 0.185, "screen", "s", glow=True)
            if k in (1, 2):
                self.flat(cx - 0.18, z1 - 0.42, cx + 0.12, z1 - 0.2, "white", top + 0.003)
            if k in (0, 3):
                self.cyl(cx + 0.3, z1 - 0.3, 0.06, top, top + 0.12, ("berry", "sun", "teal", "lumen_blue")[(i + seed) % 4], 5)

    def lamp_strip(self, x0, x1, z, y, tone="lamp", blink=False):
        """A glowing strip lamp along x on a wall's face (z) in a dark housing; blink: it flickers."""
        self.box(x0 - 0.04, y - 0.03, z, x1 + 0.04, y + 0.09, z + 0.06, "ink", "ts")
        if blink:
            with self.code("blink"):
                self.box(x0, y, z + 0.06, x1, y + 0.06, z + 0.08, tone, "ts", glow=True)
        else:
            self.box(x0, y, z + 0.06, x1, y + 0.06, z + 0.08, tone, "ts", glow=True)

    # ---- hero props (T-1069): models of the theme, placed by key ----
    def prop(self, key, x, z, yaw=0):
        """A map prop marker: the client puts the model of `key` (a model.prop.* key of the game theme) at x, z on the ground, turned `yaw` degrees (0, 90,
        180, 270) about the up axis. Its footprint, read from the model, must lie on blocked cells as every piece that stands up (Look's check): a prop is
        look only, the collision already holds its cells."""
        assert yaw in (0, 90, 180, 270), yaw
        (x0, y0, z0), (x1, y1, z1) = _prop_extent(key)
        if yaw in (90, 270):
            x0, z0, x1, z1 = z0, x0, z1, x1
        self._stands("the prop " + key, x + x0, z + z0, x + x1, z + z1, y0, y1, False)
        self.props.append((key, x, z, yaw))


def _lighter(tone):
    c = COLORS[tone] if isinstance(tone, str) else tone
    return tuple(min(1.0, v * 0.88 + 0.12) for v in c)


def _spans(along, skip):
    """The parts of `along` (a, b) outside every skipped span."""
    spans = [along]
    for (s0, s1) in skip:
        nxt = []
        for (a, b) in spans:
            if s1 <= a or s0 >= b:
                nxt.append((a, b))
                continue
            if s0 > a:
                nxt.append((a, s0))
            if s1 < b:
                nxt.append((s1, b))
        spans = nxt
    return [(a, b) for (a, b) in spans if b - a > 1e-6]


BELOW = -1.0                            # a piece whose top is lower than this lies under the map (a street, a city), not on it


def _top(kind, piece):
    """The highest y of a piece."""
    if kind == "boxes":
        return piece["max"][1]
    if kind == "planes":
        return piece["y"]
    if kind == "cylinders":
        return piece["y"] + piece["height"]
    if kind == "discs":
        return piece["y"]
    return max(p[1] for p in piece["points"])


def _extent(kind, piece):
    if kind == "boxes":
        return piece["min"][0], piece["min"][2], piece["max"][0], piece["max"][2]
    if kind == "planes":
        return piece["x0"], piece["z0"], piece["x1"], piece["z1"]
    if kind in ("cylinders", "discs"):
        r = piece["radius"]
        return piece["x"] - r, piece["z"] - r, piece["x"] + r, piece["z"] + r
    xs = [p[0] for p in piece["points"]]
    zs = [p[2] for p in piece["points"]]
    return min(xs), min(zs), max(xs), max(zs)


# ================================================================ the look mask ================================================================
def _noise(seed, x, z):
    """Value noise in 0..1, smooth, from a seeded lattice hash (so the bake is the same on every machine)."""
    def lattice(i, j):
        h = (i * 374761393 + j * 668265263 + seed * 2147483647) & 0xFFFFFFFF
        h = ((h ^ (h >> 13)) * 1274126177) & 0xFFFFFFFF
        return ((h ^ (h >> 16)) & 0xFFFF) / 65535.0
    i, j = math.floor(x), math.floor(z)
    fx, fz = x - i, z - j
    sx, sz = fx * fx * (3 - 2 * fx), fz * fz * (3 - 2 * fz)
    a, b = lattice(i, j), lattice(i + 1, j)
    c, d = lattice(i, j + 1), lattice(i + 1, j + 1)
    return (a * (1 - sx) + b * sx) * (1 - sz) + (c * (1 - sx) + d * sx) * sz


def _prop_extent(key):
    """The model's extent at rest (min and max x, y, z of its Body_LOD0 in metres), read from its .glb through the game theme's manifest."""
    entry = json.load(open(OFFICE_MANIFEST, encoding="utf-8"))[key]
    data = open(os.path.join(ROOT, "themes", "office", entry["file"]), "rb").read()
    length = struct.unpack("<I", data[12:16])[0]
    gltf = json.loads(data[20:20 + length])
    node = next(n for n in gltf["nodes"] if n.get("name") == "Body_LOD0" and "mesh" in n)
    accessor = gltf["accessors"][gltf["meshes"][node["mesh"]]["primitives"][0]["attributes"]["POSITION"]]
    assert not any(k in node for k in ("translation", "rotation", "scale", "matrix")), key + ": Body_LOD0 is not at the model's origin"
    return accessor["min"], accessor["max"]


def bake_mask(look):
    """The look mask (map_mask.gdshaderinc): R contact shadow, G cell class, B cutaway rim, A wear, MASK_PER_CELL pixels a cell. Returns (width, height, rgba)."""
    n = MASK_PER_CELL
    w, h = look.w * n, look.h * n
    seed = sum(ord(c) * (i + 1) for i, c in enumerate(look.name)) & 0xFFFF
    reach = 0.6                                                          # cells the contact shadow reaches out from a blocked cell

    def blocked(cx, cy):
        return not (0 <= cx < look.w and 0 <= cy < look.h) or not look.walkable[cy][cx]

    def wall(cx, cy):
        return not (0 <= cx < look.w and 0 <= cy < look.h) or look.blocks_los[cy][cx]

    rgba = bytearray(w * h * 4)
    for py in range(h):
        for px in range(w):
            x, z = (px + 0.5) / n, (py + 0.5) / n
            cx, cy = int(x), int(z)
            r = g = b = 0
            # B marks the pixels on both sides of an edge between a wall and walkable floor: the shader draws the rim where G passes from floor to wall
            # there (filtering makes G a ramp a pixel wide across the edge, so the rim is a hairline at the edge itself, not a pixel's width).
            fx, fz = x - cx, z - cy
            here_wall = look.blocks_los[cy][cx]
            for (dx, dy, near) in ((1, 0, fx > 1 - 1 / n), (-1, 0, fx < 1 / n), (0, 1, fz > 1 - 1 / n), (0, -1, fz < 1 / n)):
                if near and 0 <= cx + dx < look.w and 0 <= cy + dy < look.h:
                    there_wall, there_walkable = look.blocks_los[cy + dy][cx + dx], look.walkable[cy + dy][cx + dx]
                    if (here_wall and there_walkable) or (look.walkable[cy][cx] and there_wall):
                        b = 255
            if here_wall:
                g = 255
            elif not look.walkable[cy][cx]:
                g = 128
            else:
                # distance to the nearest of the eight cells around that is blocked
                d = reach
                for dy in (-1, 0, 1):
                    for dx in (-1, 0, 1):
                        if (dx or dy) and blocked(cx + dx, cy + dy):
                            bx, bz = cx + dx, cy + dy
                            d = min(d, math.hypot(max(bx - x, 0, x - (bx + 1)), max(bz - z, 0, z - (bz + 1))))
                r = int(round(255 * max(0.0, 1 - d / reach) ** 2))
            wear = _noise(seed, x / 3.1, z / 3.1) * 0.65 + _noise(seed + 7, x / 1.1, z / 1.1) * 0.35
            wear = max(0.0, min(1.0, (wear - 0.5) / 0.3))
            a = int(round(64 + 191 * wear))
            i = (py * w + px) * 4
            rgba[i:i + 4] = bytes((r, g, b, a))
    return w, h, bytes(rgba)


def png(width, height, rgba):
    """An RGBA8 PNG, no filter, zlib level 9 (no library)."""
    raw = b"".join(b"\x00" + rgba[y * width * 4:(y + 1) * width * 4] for y in range(height))

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))


# ================================================================ the scene ================================================================
def _theme_key_light():
    """The theme environment's key light node, minus its colour and strength: the sun's angle and the one shadow stay the theme's (D-1074)."""
    text = open(THEME_ENVIRONMENT, encoding="utf-8").read().replace("\r\n", "\n")
    node = re.search(r'(?ms)^\[node name="KeyLight" type="DirectionalLight3D" parent="\."\]\n(.*?)(?:\n\n|\Z)', text).group(1)
    return [line for line in node.split("\n") if line and not line.startswith(("light_color", "light_energy"))]


def environment(preset):
    """The sub-resources and nodes of the map's own environment (sky or background, ambient, haze, key light)."""
    subs = []
    env = ['[sub_resource type="Environment" id="environment"]']
    if preset.get("sky"):
        zenith, horizon = (hex_rgb(c) for c in preset["sky"])
        below = tuple(h * 0.8 + z * 0.2 for h, z in zip(horizon, zenith))
        subs.append('[sub_resource type="Shader" id="sky_shader"]\ncode = "shader_type sky;\nuniform vec3 zenith : source_color;\nuniform vec3 horizon : source_color;\n'
                    'uniform vec3 below : source_color;\nvoid sky() {\n\tfloat y = EYEDIR.y;\n\tCOLOR = y >= 0.0 ? mix(horizon, zenith, pow(y, 0.8)) : mix(horizon, below, pow(-y, 0.7));\n}\n"')
        subs.append('[sub_resource type="ShaderMaterial" id="sky_material"]\nshader = SubResource("sky_shader")\nshader_parameter/zenith = %s\nshader_parameter/horizon = %s\n'
                    'shader_parameter/below = %s' % (_vec3(zenith), _vec3(horizon), _vec3(below)))
        subs.append('[sub_resource type="Sky" id="sky"]\nsky_material = SubResource("sky_material")\nradiance_size = 0')
        env += ["background_mode = 2", 'sky = SubResource("sky")']
    else:
        env += ["background_mode = 1", "background_color = " + color(hex_rgb(preset["background"]))]
    ambient, ambient_energy = preset["ambient"]
    haze, begin, end = preset["haze"]
    env += ["ambient_light_source = 2", "ambient_light_color = " + color(hex_rgb(ambient)), "ambient_light_energy = " + f(ambient_energy),
            "reflected_light_source = 1", "tonemap_mode = 0", "fog_enabled = true", "fog_mode = 1", "fog_light_color = " + color(hex_rgb(haze)),
            "fog_light_energy = 1.0", "fog_sun_scatter = 0.0", "fog_density = 0.45", "fog_sky_affect = 0.0", "fog_depth_curve = 1.4",
            "fog_depth_begin = " + f(begin), "fog_depth_end = " + f(end)]
    subs.append("\n".join(env))
    key, key_energy = preset["key"]
    nodes = [
        '[node name="Environment" type="Node3D" parent="."]\nmetadata/about = "This map\'s own look (T-1075, D-1074): the client shows it instead of the theme\'s environment while the map is shown."',
        '[node name="WorldEnvironment" type="WorldEnvironment" parent="Environment"]\nenvironment = SubResource("environment")',
        '[node name="KeyLight" type="DirectionalLight3D" parent="Environment"]\n' + "\n".join(
            [_theme_key_light()[0], "light_color = " + color(hex_rgb(key)), "light_energy = " + f(key_energy)] + _theme_key_light()[1:]),
    ]
    return subs, nodes


def _vec3(c):
    return "Vector3(%s, %s, %s)" % tuple(f(v) for v in c)


def write_office(name, look):
    """Writes themes/office/maps/<name>.tscn and <name>.look.png from the map's scene in themes/default, keeping its collision text for text."""
    if look.problems:
        raise SystemExit(name + ": the look disagrees with the grid:\n  " + "\n  ".join(look.problems))
    preset = look.preset
    ground, wear, contact = preset["ground"], preset.get("wear", 0.15), preset.get("contact", 0.35)
    deck = preset.get("deck")               # the walkable floor's tones when it is drawn in the mesh, over a ground far below (the skywalk, the rooftop)
    floor = deck_min(deck, wear) if deck else walkable_min(ground, wear)
    obstacle = round(floor * OBSTACLE_SHARE, 4)
    darker = min(luma(hex_rgb(ground["tone_a"])), luma(hex_rgb(ground["tone_b"])))
    assert luma(hex_rgb(ground["joint"])) >= JOINT_SHARE * darker, name + ": the joints are darker than the readability rule allows"
    if preset.get("cutaway"):
        assert luma(hex_rgb(preset["cutaway"][0])) < obstacle, name + ": the cutaway tone is not darker than the walkable floor"

    text = open(os.path.join(DEFAULT_MAPS, name + ".tscn"), encoding="utf-8").read().replace("\r\n", "\n")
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
                continue                    # the template's look
            kept_nodes.append(s)            # the root, the bodies, their shapes, their containers: as they are
        else:
            raise SystemExit(name + ": a section this script does not know: " + head)

    os.makedirs(OFFICE_MAPS, exist_ok=True)
    width, height, rgba = bake_mask(look)
    mask_file = name + MASK_SUFFIX
    with open(os.path.join(OFFICE_MAPS, mask_file), "wb") as out:
        out.write(png(width, height, rgba))

    size = "Vector2(%d, %d)" % (look.w, look.h)
    common = ['shader_parameter/look_mask = ExtResource("look_mask")', "shader_parameter/map_size = " + size,
              "shader_parameter/wear = " + f(wear), "shader_parameter/contact = " + f(contact)]
    # A ground far below the walkable floor (the street under the skywalk, the city under the rooftop) lies under the mask's map, not on it: no wear, no contact
    # shadow on it, and it reaches past the map's edges as the template's plane did.
    below = ground.get("below")
    ground_common = common if below is None else common[:2] + ["shader_parameter/wear = 0", "shader_parameter/contact = 0"]
    pad_x, pad_z = ground.get("pad", (0, 0))
    ground_size = "Vector2(%s, %s)" % (f(look.w + pad_x), f(look.h + pad_z))
    exts = ['[ext_resource type="Shader" path="../render/map_ground.gdshader" id="ground_shader"]',
            '[ext_resource type="Shader" path="../render/map_look.gdshader" id="look_shader"]',
            '[ext_resource type="Texture2D" path="%s" id="look_mask"]' % mask_file]
    ground_mat = ['[sub_resource type="ShaderMaterial" id="ground_mat"]', 'shader = ExtResource("ground_shader")'] + ground_common + [
        "shader_parameter/pattern = %d" % PATTERNS[ground["pattern"]],
        "shader_parameter/tone_a = " + color(hex_rgb(ground["tone_a"])),
        "shader_parameter/tone_b = " + color(hex_rgb(ground["tone_b"])),
        "shader_parameter/tile = " + f(ground["tile"]),
        "shader_parameter/joint_color = " + color(hex_rgb(ground["joint"])),
        "shader_parameter/joint_width = " + f(ground.get("joint_width", 0.04)),
        "shader_parameter/joint_mix = " + f(ground.get("joint_mix", 0.8)),
        "shader_parameter/bevel = " + f(ground.get("bevel", 0.06)),
        "shader_parameter/grain = " + f(ground.get("grain", 0.0))]
    cut_tone, cut = preset.get("cutaway") or ("#000000", 0.0)
    look_mat = ['[sub_resource type="ShaderMaterial" id="look_mat"]', 'shader = ExtResource("look_shader")'] + common + [
        "shader_parameter/cutaway_tone = " + color(hex_rgb(cut_tone)),
        "shader_parameter/cutaway = " + f(cut),
        "shader_parameter/rim_tone = " + color(hex_rgb(preset.get("rim", "#b0b8c8"))),
        "shader_parameter/obstacle_max = " + f(obstacle)]
    env_subs, env_nodes = environment(preset)
    subs = kept_subs + ["\n".join(ground_mat),
                        '[sub_resource type="PlaneMesh" id="ground_mesh"]\nmaterial = SubResource("ground_mat")\nsize = ' + ground_size,
                        "\n".join(look_mat),
                        '[sub_resource type="ArrayMesh" id="look_mesh"]\n' + merge(look.plan).replace('"index_count"', '"material": SubResource("look_mat"),\n"index_count"', 1)] + env_subs
    nodes = []
    for s in kept_nodes:
        nodes.append(s)
        if s.startswith('[node name="Shape" type="CollisionShape3D" parent="Ground"]'):
            nodes.append('[node name="Mesh" type="MeshInstance3D" parent="Ground"]\ntransform = Transform3D(1, 0, 0, 0, 1, 0, 0, 0, 1, 0, %s, %s)\nmesh = SubResource("ground_mesh")'
                         % (f(0.5 + (below or 0)), f(ground.get("shift", 0))))
    assert len(nodes) == len(kept_nodes) + 1, "the ground's shape was not found"
    nodes.append('[node name="Decoration" type="Node3D" parent="."]')
    nodes.append('[node name="Look" type="MeshInstance3D" parent="Decoration"]\nmesh = SubResource("look_mesh")' + (
        "" if not deck else "\nmetadata/walkable_tones = PackedColorArray(%s)" % ", ".join("%s, %s, %s, 1" % tuple(f(v) for v in hex_rgb(c)) for c in deck)))
    if look.props:
        nodes.append('[node name="Props" type="Node3D" parent="."]\nmetadata/about = "Map prop markers (T-1069): the client puts each marker\'s model here, by its asset key."')
        for (key, x, z, yaw) in look.props:
            c, s = round(math.cos(math.radians(yaw)), 6), round(math.sin(math.radians(yaw)), 6)
            nodes.append('[node name="%s" type="Node3D" parent="Props"]\ntransform = Transform3D(%s, 0, %s, 0, 1, 0, %s, 0, %s, %s, 0, %s)\nmetadata/%s = "%s"'
                         % (key.split(".")[-1], f(c), f(s), f(-s), f(c), f(x), f(z), PROP_META, key))
    nodes += env_nodes
    path = os.path.join(OFFICE_MAPS, name + ".tscn")
    with open(path, "w", newline="\n", encoding="utf-8") as out:
        out.write("[gd_scene format=4]\n\n" + "\n\n".join(exts) + "\n\n" + "\n\n".join(subs) + "\n\n" + "\n\n".join(nodes) + "\n")
    print("%s: %d pieces in one mesh, %d vertices, %d props; %d collision sections kept as they were; scene %d bytes, mask %dx%d %d bytes; floor %.4f, tops at most %.4f"
          % (name, look.count(), look.vertices, len(look.props), len(kept_subs) + len(kept_nodes), os.path.getsize(path), width, height,
             os.path.getsize(os.path.join(OFFICE_MAPS, mask_file)), floor, obstacle))
