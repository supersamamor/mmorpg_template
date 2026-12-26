# The hub and outdoor maps of the game's theme in the look of D-1074 option B (T-1075 batch 2): Sinag Plaza (map.starter_meadow), the Sinag Skywalk
# (map.skywalk) and Sinag Tower Rooftop and Server Room (map.tower_rooftop), each a preset and a plan for look.py's writer.
#   python tools/mapgen/office_maps.py <repo root> <godot console exe> [plaza|skywalk|rooftop]
# The plans are the template's looks (redress.py's plaza, skywalk.py and rooftop.py, which still write themes/default) carried over piece by piece onto the
# committed grid, with D-1074's per-map changes (maps.html) and, for the rooftop, D-1066's recolours and landing mark. Those writers write their scenes when they
# run, so their plan parts (constants and cell grid) are read with look.template_plan, which checks them against the committed grid; the plaza's cells come from
# the grid (DioramaLook.cell_runs). Nothing here changes collision, grids or minimaps.
# The skywalk and the rooftop have their walkable floor in the merged mesh (a deck with holes, a roof twelve floors up) and the ground plane far below them (the
# street, the city): their presets name the floor's tones ("deck") for the readability rule and put the ground "below" (look.py write_office).
import math

from redress import COLORS, mix
from look import DioramaLook, template_plan

COLORS.update({
    "screen": (0.62, 0.86, 1.0),            # a monitor's glow (look.py desk_clutter)
    # the plaza
    "court_inset": (0.74, 0.66, 0.54),      # an NPC's mat: an inset of darker stone with a thin inlay in the stall's colour
    "lily": (0.42, 0.66, 0.38),
    "lily_flower": (0.96, 0.72, 0.78),
    "awning_cream": (0.93, 0.88, 0.78),
    # the skywalk
    "sw_deck": (0.70, 0.69, 0.66),          # the lanes' deck tiles, a cell each
    "sw_deck_b": (0.67, 0.66, 0.63),
    "sw_deck_joint": (0.60, 0.59, 0.57),
    "sw_rail_cap": (0.22, 0.52, 0.55),      # the chunkier railings' coloured cap (teal, darker than the deck: it stands on open air)
    "sw_post": (0.30, 0.34, 0.40),
    "sw_lamp_post": (0.25, 0.42, 0.36),
    "sw_street": (0.27, 0.28, 0.32),
    "sw_mark": (0.55, 0.55, 0.53),          # lane markings far below: dim, so the deck stays the brightest thing in view
    "deck_joint": (0.55, 0.54, 0.52),       # skywalk.py's tones (its colours are set after its plan part, which is all template_plan runs)
    "deck_side": (0.43, 0.43, 0.45),
    "station_tile": (0.71, 0.74, 0.77),
    "station_line": (0.60, 0.65, 0.71),
    "mall_tile": (0.78, 0.75, 0.69),
    "mall_line": (0.70, 0.64, 0.56),
    "mall_wall": (0.80, 0.68, 0.58),
    "grate": (0.48, 0.53, 0.58),
    "grate_line": (0.40, 0.44, 0.50),
    "street_yellow": (0.56, 0.48, 0.24),
    "pavement": (0.38, 0.38, 0.40),
    "droppings": (0.86, 0.86, 0.83),
    "soot": (0.56, 0.55, 0.54),
    # the rooftop (D-1066 mood board: warm grey membrane, slab walkway, pale condensers, cobalt tanks, yellow rails and pad ring, the wing's blues)
    "r_membrane": (0.761, 0.733, 0.647),     # #c2bba5
    "r_membrane_b": (0.735, 0.707, 0.622),
    "r_seam": (0.66, 0.635, 0.56),
    "r_walk": (0.741, 0.722, 0.651),         # #bdb8a6
    "r_unit": (0.902, 0.922, 0.949),         # #e6ebf2
    "r_tank": (0.353, 0.561, 0.847),         # #5a8fd8
    "r_rail": (0.969, 0.733, 0.188),         # #f7bb30
    "r_pad": (0.341, 0.365, 0.40),           # #575d66
    "r_pad_cream": (0.93, 0.89, 0.78),
    "r_mint": (0.50, 0.85, 0.69),
    "r_floor": (0.788, 0.816, 0.847),        # #c9d0d8 the raised floor
    "r_floor_b": (0.76, 0.79, 0.82),
    "r_floor_joint": (0.69, 0.72, 0.76),
    "r_perf": (0.62, 0.66, 0.71),            # a perforated tile
    "r_rack": (0.310, 0.373, 0.561),         # #4f5f8f
    "r_cold": (0.451, 0.722, 0.949),         # #73b8f2
    "r_hot": (1.0, 0.604, 0.353),            # #ff9a5a
    "r_wall": (0.353, 0.392, 0.533),         # #5a6488
    "r_core": (0.953, 0.910, 0.776),         # #f3e8c6
    "r_coral": (1.0, 0.604, 0.647),          # #ff9aa5 the helpdesk's coral
    "r_amber_led": (1.0, 0.75, 0.30),
    "r_parapet": (0.62, 0.61, 0.58),
    "r_cable_a": (0.85, 0.36, 0.40),
    "r_cable_b": (0.32, 0.62, 0.85),
    "r_city": (0.22, 0.24, 0.30),
    "parapet_top": (0.70, 0.69, 0.66),       # rooftop.py's tones
    "unit_fan": (0.30, 0.33, 0.37),
    "mast": (0.55, 0.58, 0.62),
    "rack_led": (0.45, 0.95, 0.55),
    "city_line": (0.36, 0.37, 0.40),
    "r_block": (0.30, 0.33, 0.40),
})

PRESETS = {
    # Outdoor, morning (D-1074 "Sinag Plaza"): blue overhead to a warm cream horizon, a warm key light and a little less ambient for more shape, haze from 18 to
    # 58 in the horizon's cream; warm sandstone slabs of 2 x 2 cells with painted joints, a per-slab tint and a lit bevel; no cutaway tops (an open plaza).
    "starter_meadow": {
        "sky": ("#6bb2f2", "#fcf0d6"),
        "key": ("#ffedd1", 1.0),
        "ambient": ("#e0dbfa", 0.5),
        "haze": ("#f4ead6", 18, 58),
        "ground": {"pattern": "slabs", "tone_a": "#c6b59b", "tone_b": "#bdac92", "tile": 2, "joint": "#a89880", "joint_width": 0.035, "joint_mix": 0.6,
                   "bevel": 0.06, "grain": 0.03},
        "wear": 0.15,
        "contact": 0.35,
        "cutaway": None,
        "rim": "#ede2cc",
    },
    # Outdoor, midday (D-1074 "Sinag Skywalk"): a deeper blue overhead, cool-neutral light, haze from 16 to 50 so the street six units below reads as a drop;
    # the ground plane is that street, asphalt with a fine grain; the deck is a cell's tile with a faint joint in the mesh; slate cutaway tops at half strength.
    "skywalk": {
        "sky": ("#5ca3ed", "#e6f2ff"),
        "key": ("#fff5e0", 1.08),
        "ambient": ("#d1e0ff", 0.55),
        "haze": ("#d8e4f2", 16, 50),
        "ground": {"pattern": "asphalt", "tone_a": "#45474f", "tone_b": "#45474f", "tile": 1, "joint": "#45474f", "bevel": 0.0, "grain": 0.08,
                   "below": -6.0, "pad": (32, 24), "shift": 4},
        "deck": ["#b2b0a9", "#aaa8a1", "#b5bcc4", "#c8bfaf", "#7a8794"],   # the lanes, the concourse, the mall, the grating (skywalk.py's tones, lifted)
        "wear": 0.15,
        "contact": 0.35,
        "cutaway": ("#40455c", 0.5),
        "rim": "#d6dde6",
    },
    # Outdoor, dusk (D-1074 and D-1066 "Sinag Tower Rooftop"): navy overhead to a peach horizon, a warm low key light, haze in the afternoon's pink-grey from 17
    # to 55 toward the city below; the ground plane is that city, asphalt; the roof's membrane and the wing's raised floor are in the mesh; navy cutaway tops.
    "tower_rooftop": {
        "sky": ("#384c8c", "#ffc799"),
        "key": ("#ffe6c7", 1.05),
        "ambient": ("#c2c7ff", 0.55),
        "haze": ("#ccb8bd", 17, 55),
        "ground": {"pattern": "asphalt", "tone_a": "#3a3e4a", "tone_b": "#3a3e4a", "tile": 1, "joint": "#3a3e4a", "bevel": 0.0, "grain": 0.08,
                   "below": -12.0, "pad": (40, 36), "shift": 4},
        "deck": ["#bbb49f", "#c9d0d8", "#c2c9d1"],   # the membrane (its darker slab), the raised floor, its darker tile
        "wear": 0.18,
        "contact": 0.4,
        "cutaway": ("#333d5c", 0.6),
        "rim": "#e2d6c8",
    },
}


# ================================================================ Sinag Plaza ================================================================
def plaza():
    """redress.py's plaza (T-1034) in the look of D-1074: sandstone slabs under the paint, stone mats instead of flat colour squares, the pool with a kerb, lily
    pads and four planters on its corners, trees behind the north fronts, shrubs on the divider, bollards on the south kerb, a morning sky. Hero props H2 (the
    sun sculpture) and H3 (the fountain) are batch 5's: the template's sculpture and basin stand on their cells until then (placing the models means changing
    their asset-plan rows, outside this batch); H1, the market stall, needs a blocked cell behind the merchant."""
    L = DioramaLook("starter_meadow", PRESETS["starter_meadow"])

    # ---- outside the map: the road to the south and its traffic, drawn as they are (no wear, no cutaway) ----
    with L.code("plain"):
        L.flat(-14, 32, 62, 33.3, "kerb", -0.02)
        L.flat(-14, 33.3, 62, 38.7, "asphalt", -0.02)
        L.flat(-14, 38.7, 62, 42, "skirt", -0.02)
        L.flat(-14, 33.3, 62, 33.45, "sun", -0.015)
        for x in range(-12, 62, 5):
            L.flat(x, 35.92, x + 2.2, 36.08, "white", -0.015)
        for (x, z, body, length) in ((5, 34.0, "berry", 2.3), (20, 36.6, "cream", 2.3), (33, 34.0, "sun", 3.4)):
            L.box(x, 0.12, z, x + length, 0.6, z + 1.2, body)
            L.box(x + 0.45, 0.6, z + 0.12, x + length - 0.5, 0.95, z + 1.08, "glass_deep")

    # North: a row of shop fronts and offices; their south face is the map's north wall; awnings over row 1 above head height. Behind them, a row of trees:
    # tall, but only cells outside the map lie behind them.
    fronts = [
        (0, 7, 3.2, "cream", "lumen_blue", "glass_deep"),
        (7, 13, 2.6, mix("rose", "cream", 0.5), "berry", "bark"),
        (13, 19, 3.4, "steel", None, "glass_deep"),
        (19, 30, 2.4, mix("mint", "cream", 0.55), "leaf", "bark"),
        (30, 44, 3.0, "concrete", None, None),
        (44, 48, 3.4, "navy", None, "glass_deep"),
    ]
    for x in range(-5, 54, 5):
        L.tree(x + 0.5 + (x % 3) * 0.4, -2.6 - (x % 2) * 0.8, 0, 3.0, 1.1, "hedge" if x % 10 else "moss")
    for (x0, x1, h, wall, awning, door) in fronts:
        L.box(x0, 0, -6, x1, h, 1, wall, foot=0.15)
        L.box(x0, h, -6, x1, h + 0.08, 1.04, _deeper(wall), "ts")            # a cornice on each roofline
        L.box(x0, 0, 1, x1, 0.12, 1.02, "foot_band", "s")
        if door is None:
            for dx in range(int(x0) + 2, int(x1) - 3, 4):
                L.box(dx, 0, 1, dx + 3, 1.9, 1.05, "steel_deep", "s")
                for i in range(3):
                    L.box(dx, 0.35 + i * 0.5, 1.05, dx + 3, 0.42 + i * 0.5, 1.07, "steel", "s")
                L.bars_x(dx, 1.0, dx + 3, 1.3, 0.375, "sun", "navy")
                for bx in (dx, dx + 3):
                    L.flat(bx - 0.04, 1.3, bx + 0.04, 3.4, "sun", 0.02)
            continue
        mid = (x0 + x1) / 2
        L.box(mid - 0.5, 0, 1, mid + 0.5, 1.6, 1.05, door, "s")
        for wx in (x0 + 0.7, x1 - 2.3):
            if abs(wx + 0.8 - mid) > 1.4:
                L.box(wx, 0.5, 1, wx + 1.6, 1.5, 1.05, "glass", "s")
                L.box(wx - 0.05, 0.45, 1, wx + 1.65, 0.5, 1.09, "white", "ts")   # a sill
        L.rug(mid - 0.7, 1.05, mid + 0.7, 1.8, "terracotta" if awning else "steel_deep", "court_inset", 0.02, 0.06)
        if awning:
            L.box(x0 + 0.5, 2.0, 1, x1 - 0.5, 2.1, 1.55, "awning_cream", "ts")
            x = x0 + 0.5
            while x < x1 - 0.5 - 1e-6:
                L.flat(x, 1, min(x + 0.5, x1 - 0.5), 1.55, awning, 2.102)
                x += 1.0
    L.box(1.2, 3.2, -4.5, 2.6, 3.6, -3.3, "steel_deep")
    L.box(32, 3.0, -4.5, 33.4, 3.4, -3.3, "steel_deep")

    # West: Sinag Tower, its glass lobby at the lift (the warp at 1,10), a canopy with the sun emblem, a carpet out to the walking line.
    L.box(-12, 0, -6, 0, 4.2, 15, "tower", "tse")
    L.box(0, 0, 1, 1, 2.2, 9.3, "navy", "tse", foot=0.25)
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
    L.box(0, 0, 11.7, 1, 2.2, 15, "navy", "tse", foot=0.25)
    L.box(1, 0.5, 12.1, 1.04, 1.7, 14.6, "glass", "e")
    # The tower's low annex behind a planter wall; between its halves the stairs up to the skywalk (the warp at 1,19).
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
    for i in range(3):
        L.box(0.2 + i * 0.2, 2.32, 18.44, 0.8, 2.47 + i * 0.16, 18.46 + i * 0.001, "white", "s")
    for z in (17.5, 23.5, 29.5):
        L.lamp_post(0.5, z, 1.0)

    # East: the parking building, its ramp down at the warp (46,16) between its two halves; a striped arm, hazard paint, a sign of shapes.
    L.box(48, 0, -6, 60, 2.8, 15, "concrete", "tsw")
    L.box(48, 0, 18, 60, 2.8, 33.3, "concrete", "tsw")
    L.box(54, 0, 15, 60, 2.8, 18, "concrete", "tw")
    for z0, z1 in ((-6, 15), (18, 33.3)):
        L.box(47.96, 1.7, z0, 48, 2.1, z1, "concrete_deep", "w")
    for (z0, z1) in ((1, 15), (18, 32)):                                    # its low wall toward the plaza, with pilasters and service panels
        L.box(47, 0, z0, 48, 1.3, z1, "concrete", "tsw", foot=0.3)
        L.trim(47, z0, 48, z1, 1.3, "concrete", "tsw", side="w", kit=("teal", "amber", "berry"), cap=None)
        L.flat(47.15, z0, 47.85, z1, "sun", 1.302)
    L.flat(47, 15, 48, 18, "asphalt", 0.01)
    L.poly([(48, 0, 15), (54, -2.2, 15), (54, -2.2, 18), (48, 0, 18)], (0.34, 1, 0), "asphalt")
    for i in range(3):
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

    # South: a hedge on a kerb with lamps, and bollards along it; the road behind.
    L.box(1, 0, 31, 47, 0.4, 32, "kerb", "ts", foot=0.2)
    for x in range(1, 47, 12):
        L.box(x + 0.6, 0.4, 31.15, min(x + 12, 47) - 0.05, 0.85, 31.85, "hedge")
        L.shrub(x + 3.5, 31.5, 0.32, 0.85, 1.1)
        L.shrub(x + 8.5, 31.5, 0.3, 0.85, 1.05)
        L.lamp_post(x + 0.3, 31.5, 0.4)
    for x in range(3, 46, 3):
        if x % 12 != 1:
            L.bollard(x + 0.5, 31.12, 0.55)

    # ---- inside: the ground's paint. The palest is a walking line, the court is the safe zone, the slabs are the rest ----
    L.flat(31, 1, 47, 13, "cobble")
    L.joints(31, 1, 47, 13, 1, "cobble_light", 0.012, 0.04)
    L.flat(31, 13, 47, 19, "asphalt")
    L.flat(31, 19, 47, 31, "gravel")
    L.flat(19, 1, 30, 12.5, "sand")
    L.flat(20, 18, 30, 31, "slate")
    L.flat(8, 7, 18, 14, "court")
    L.joints(8, 7, 18, 14, 1, "court_inset", 0.013, 0.03)
    for (x0, z0, x1, z1) in ((7.85, 6.85, 18.15, 7), (7.85, 14, 18.15, 14.15), (7.85, 7, 8, 14), (18, 7, 18.15, 14)):
        L.flat(x0, z0, x1, z1, "lumen_blue", 0.02)
    L.flat(2, 9, 7.85, 12, "path", 0.012)
    L.flat(11, 14.15, 14, 19, "path", 0.012)
    L.flat(14, 14.15, 21, 17, "path", 0.012)
    L.flat(28, 14, 31, 17, "path", 0.012)
    L.flat(18.15, 9, 19, 12, "path", 0.012)
    for z in (14, 17):
        L.flat(31.05, z - 0.06, 44.5, z + 0.06, "sun", 0.02)
    for x in range(32, 44, 3):
        L.flat(x, 15.44, x + 1.5, 15.56, "white", 0.02)
    L.arrow(36.5, 16.3, 2.2, "white")
    L.arrow(41.5, 16.3, 2.2, "white")
    L.flat(30.9, 13, 31.05, 19, "sun", 0.02)

    # The pool (the blocked cross west of the deck): four planters on its corners, water with lily pads, a kerb along every edge of the water, a ring of the
    # walking tone around it, and the sun sculpture (H2) in its middle.
    pool = {(x, y) for y in range(16, 28) for x in range(6, 22) if not L.walkable[y][x] and not L.blocks_los[y][x]}
    corners = {(min(x for (x, y) in pool if y == row), row) for row in (20, 24)} | {(max(x for (x, y) in pool if y == row), row) for row in (20, 24)}
    water = pool - corners
    _paint_runs(L, {(x, y) for y in range(15, 29) for x in range(5, 23)
                    if (x, y) not in pool and L.walkable[y][x] and any((x + dx, y + dy) in pool for dx in (-1, 0, 1) for dy in (-1, 0, 1))}, "path", 0.014)
    _paint_runs(L, water, "water", 0.03)
    k, kh = 0.14, 0.16
    for (y, a, b) in _edge_runs(water, 0, -1):
        L.box(a, 0, y, b + 1, kh, y + k, "kerb", "ts")
    for (y, a, b) in _edge_runs(water, 0, 1):
        L.box(a, 0, y + 1 - k, b + 1, kh, y + 1, "kerb", "ts")
    for (x, a, b) in _edge_runs(water, -1, 0):
        L.box(x, 0, a, x + k, kh, b + 1, "kerb", "tse")
    for (x, a, b) in _edge_runs(water, 1, 0):
        L.box(x + 1 - k, 0, a, x + 1, kh, b + 1, "kerb", "tsw")
    for (x, y) in sorted(corners):
        L.planter(x + 0.06, y + 0.06, x + 0.94, y + 0.94, 0.42, "terracotta")
    for (x0, z0, x1) in ((11.6, 21.3, 13.4), (15.4, 23.5, 17.6), (12.2, 23.9, 13.3), (15.8, 20.9, 16.9)):
        L.flat(x0, z0, x1, z0 + 0.1, "water_light", 0.04)
    for (x, z, r) in ((10.4, 22.3, 0.28), (11.3, 21.6, 0.22), (17.6, 22.7, 0.3), (16.9, 21.4, 0.2), (13.2, 24.4, 0.24), (15.6, 19.9, 0.22), (12.6, 20.6, 0.2)):
        L.disc(x, z, r, "lily", 0.035, 7)
    for (x, z) in ((10.5, 22.2), (17.5, 22.8)):
        L.disc(x, z, 0.08, "lily_flower", 0.037, 5)
    L.cyl(14.5, 22.5, 0.55, 0, 0.4, "kerb")                             # the template's low sculpture until H2 (batch 5) stands here
    L.box(14.25, 0.4, 22.25, 14.75, 1.0, 22.75, "gold")
    L.box(14.35, 1.0, 22.35, 14.65, 1.45, 22.65, "sun")

    # The fountain (H3) the first quests send a newcomer to (the reach cell is 40,12): the 3 x 2 block north of it, on a round court.
    L.disc(39.5, 9.6, 3.3, "cobble_light", 0.015, 20)
    L.disc(39.5, 9.6, 2.8, "path", 0.02, 20)
    L.sunburst(40.5, 12.4, 0.5, 0.025, "sun", "gold")
    L.box(38, 0, 8, 41, 0.5, 10, "kerb")                                # the template's basin until H3 (batch 5) stands here
    L.flat(38.2, 8.2, 40.8, 9.8, "water", 0.502)
    L.cyl(39.5, 9, 0.3, 0.5, 1.0, "kerb")
    L.cyl(39.5, 9, 0.62, 1.0, 1.12, "stone", 10)
    L.disc(39.5, 9, 0.45, "water_light", 1.123, 10)
    L.box(39.42, 1.12, 8.92, 39.58, 1.55, 9.08, "white", glow=True)

    # The hedge between the park and the fountain court, shrubs along it; the lot's hoarding.
    L.hedge(30, 4, 31, 13)
    for z in (4.6, 6.9, 9.2, 11.6):
        L.shrub(30.5, z, 0.34, 1.0, 1.35)
    L.box(30.3, 0, 20, 30.7, 1.0, 28, "white")
    for z in range(20, 28, 2):
        L.box(30.29, 0, z, 30.71, 1.005, z + 1, "amber", "tew")
    L.bars_x(31, 19, 47, 19.3, 0.5, "amber", "navy")
    for (x, z, r) in ((34.5, 23.2, 0.9), (39.8, 26.4, 1.1), (43.6, 21.8, 0.7), (36.2, 28.6, 0.8), (44.2, 28.9, 0.6)):
        L.disc(x, z, r, "gravel_deep", 0.02)
        L.puddle(x + 0.1, z + 0.05, r * 0.62)

    # The pocket park: the pots the Desk Plants got out of, painted flat, a seedling left in each.
    for (x, z) in ((20.5, 2.5), (23.5, 4.5), (26.5, 2.5), (21.5, 7.5), (25.5, 8.5), (28.5, 5.5), (23.5, 10.5), (27.5, 11.0), (20.5, 10.5)):
        L.disc(x, z, 0.4, "terracotta", 0.02, 8)
        L.disc(x, z, 0.3, "soil", 0.025, 8)
        L.flat(x - 0.1, z - 0.1, x + 0.1, z + 0.1, "leaf", 0.03)

    # The cafe terrace: lighter tiles in a grid and what the Coffee Spills left.
    for x in range(20, 30, 2):
        for z in range(18 + (x // 2) % 2 * 2, 31, 4):
            L.flat(x, z, x + 2, min(z + 2, 31), "slate_light", 0.012)
    for (x, z, r) in ((21.4, 19.6, 0.33), (26.7, 21.2, 0.42), (23.3, 24.5, 0.3), (28.4, 26.6, 0.36), (21.8, 28.3, 0.4), (25.6, 29.2, 0.28)):
        L.disc(x, z, r, "coffee", 0.02, 8)

    # The deck and its ramps (collision that was there): planks, a yellow edge where each ramp starts.
    L.box(23, -0.2, 13, 26, 0.5, 18, "deck", "ts", ground=True)
    L.poly([(21, 0, 13), (23, 0.5, 13), (23, 0.5, 18), (21, 0, 18)], (-0.2425, 0.9701, 0), "deck")
    L.poly([(26, 0.5, 13), (28, 0, 13), (28, 0, 18), (26, 0, 18)], (0.2425, 0.9701, 0), "deck")
    L.poly([(21, 0, 18), (23, 0.5, 18), (23, 0, 18)], (0, 0, 1), "deck_line")
    L.poly([(26, 0.5, 18), (28, 0, 18), (26, 0, 18)], (0, 0, 1), "deck_line")
    for z in range(14, 18):
        L.flat(23, z - 0.03, 26, z + 0.03, "deck_line", 0.51)
    L.flat(20.85, 13, 21.0, 18, "sun", 0.02)
    L.flat(28.0, 13, 28.15, 18, "sun", 0.02)

    # ---- the welcome court: each NPC's stall on that NPC's own cell or above head height; in front of each, a stone mat with an inlay in the stall's colour ----
    L.sunburst(12.5, 12.5, 1.1, 0.016, "sun", "gold", 16)
    L.box(12.06, 0, 9.04, 12.94, 1.0, 9.24, "bark")
    for i, c in enumerate(("berry", "sun", "teal", "leaf")):
        L.box(12.1 + i * 0.21, 1.0, 9.06, 12.27 + i * 0.21, 1.18, 9.22, c, "ts")
    for px in (12.1, 12.9):
        L.post(px, 9.08, 0, 2.25)
    L.box(11.5, 2.25, 8.7, 13.5, 2.33, 9.7, "awning_cream")
    L.box(11.5, 2.12, 9.66, 13.5, 2.25, 9.7, "awning_cream", "s")
    for i in range(4):
        L.flat(11.5 + i * 0.5, 8.7, 11.75 + i * 0.5, 9.7, "berry", 2.332)
        L.box(11.5 + i * 0.5, 2.12, 9.7, 11.75 + i * 0.5, 2.25, 9.702, "berry", "s")
    L.box(9.06, 0, 10.04, 9.94, 1.15, 10.2, "navy")
    L.box(9.2, 0.62, 10.2, 9.8, 1.05, 10.23, "glass", "s", glow=True)
    L.post(9.5, 10.1, 1.15, 2.3)
    L.box(8.95, 2.3, 9.75, 10.05, 2.4, 10.55, "teal")
    L.box(14.58, 0, 10.05, 14.96, 1.75, 10.1, "lumen_blue", "sew")
    L.box(14.63, 1.3, 10.1, 14.91, 1.62, 10.12, "white", "s")
    for i in range(3):
        L.box(14.63, 0.5 + i * 0.25, 10.1, 14.85 - i * 0.06, 0.6 + i * 0.25, 10.12, "gold", "s")
    L.post(11.1, 10.08, 0, 2.2)
    L.box(10.62, 2.2, 10.04, 11.58, 2.95, 10.1, "lumen_blue")
    L.box(10.88, 2.35, 10.1, 11.32, 2.8, 10.13, "sun", "s", glow=True)
    L.box(10.72, 2.52, 10.1, 11.48, 2.63, 10.12, "gold", "s")
    L.box(11.045, 2.26, 10.1, 11.155, 2.89, 10.12, "gold", "s")
    for (x, z, tone) in ((12.1, 10.15, "berry"), (9.1, 11.15, "teal"), (14.1, 11.15, "lumen_blue"), (11.1, 11.15, "amber")):
        L.rug(x, z, x + 0.8, z + 0.55, "court_inset", tone, 0.02, 0.05)

    for cell in L.warps:
        L.warp_pad(cell)
    L.rug(2, 9.94, 7, 11.06, "berry", "gold", 0.02, 0.06)
    return L


# ================================================================ Sinag Skywalk ================================================================
SKYWALK_STREET = -6.0
SKYWALK_SEEN_SOUTH = -SKYWALK_STREET / math.tan(math.radians(50))


def skywalk():
    """skywalk.py's look (T-1033, T-1018, T-1020, T-1069) in the look of D-1074: a cell's deck tile with a faint joint, chunkier railings with a teal cap,
    lamp posts every six cells, planters with shrubs along the closed span and potted plants by the catwalk, the street below as asphalt with parked cars and lane
    markings, a midday sky. The umbrella stall (H6) and the pigeon lamp posts (H7) are batch 5's: the alcoves' stalls are placeholders for H6."""
    T = template_plan("skywalk.py")
    L = DioramaLook("skywalk", PRESETS["skywalk"])
    W, H = L.w, L.h
    open_air = lambda x, y: not (0 <= x < W and 0 <= y < H) or T["grid"][y][x] == " "   # noqa: E731
    SW_WEST_LANE, SW_EAST_LANE, SW_CONCOURSE, SW_CONCOURSE_DOOR = T["WEST_LANE"], T["EAST_LANE"], T["CONCOURSE"], T["CONCOURSE_DOOR"]
    SW_LINK, SW_MALL, SW_MALL_DOOR, SW_ANNEX = T["LINK"], T["MALL"], T["MALL_DOOR"], T["ANNEX"]
    SW_CATWALK, SW_CATWALK_WEST, SW_CATWALK_EAST = T["CATWALK"], T["CATWALK_WEST"], T["CATWALK_EAST"]
    SW_WEST_STALL, SW_EAST_STALL, SW_PILLARS, SW_RESPAWN = T["WEST_STALL"], T["EAST_STALL"], T["PILLARS"], T["RESPAWN"]
    SW_WEST_STAIRS, SW_EAST_STAIRS, SW_UNDERPASS_STAIRS, SW_STATION_DOOR = T["WEST_STAIRS"], T["EAST_STAIRS"], T["UNDERPASS_STAIRS"], T["STATION_DOOR"]

    def area(a, color, y=0.0):
        L.flat(a[0], a[1], a[2] + 1, a[3] + 1, color, y)

    # The deck: a tile a cell with a faint joint and a slight tint every other tile; the concourse has the station's cool tiles, the mall the warm ones, the
    # catwalk, its ramps and the link steel grating.
    for lane in (SW_WEST_LANE, SW_EAST_LANE):
        area(lane, "sw_deck")
        _checker(L, lane, "sw_deck_b", 0.003)
        L.joints(lane[0], lane[1], lane[2] + 1, lane[3] + 1, 1, "sw_deck_joint", 0.005, 0.03)
        x = lane[0] + 0.5
        while x < lane[2]:
            L.flat(x, 11.96, x + 1.1, 12.04, "sun", 0.01)
            x += 2.6
    for stall in (SW_WEST_STALL, SW_EAST_STALL):
        area(stall, "sw_deck")
        L.rug(stall[0], stall[1], stall[2] + 1, stall[1] + 0.9, "terracotta", "court_inset", 0.006, 0.06)
    for c in (SW_WEST_STAIRS, SW_EAST_STAIRS, SW_UNDERPASS_STAIRS):
        area((c[0], c[1], c[0], c[1]), "sw_deck")
    area(SW_CONCOURSE, "station_tile")
    area(SW_CONCOURSE_DOOR, "station_tile")
    area(SW_ANNEX, "station_tile")
    L.joints(1, 1, 33, 9, 2, "station_line", 0.006, 0.03)
    area(SW_MALL, "mall_tile")
    area(SW_MALL_DOOR, "mall_tile")
    L.joints(37, 1, 56, 9, 2, "mall_line", 0.006, 0.03)
    L.flat(13, 2.9, 33, 3.1, "sun", 0.008)
    for part in (SW_LINK, SW_CATWALK, SW_CATWALK_WEST, SW_CATWALK_EAST):
        area(part, "grate")
    for x in range(SW_CATWALK[0] + 2, SW_CATWALK[2] + 1, 2):
        L.flat(x - 0.03, 18, x + 0.03, 20, "grate_line", 0.006)
    for x in (34, 35, 36):
        L.flat(x - 0.03, 3, x + 0.03, 6, "grate_line", 0.006)
    for (x0, z0, x1, z1) in ((21, 18, 43, 18.1), (23, 19.9, 41, 20), (21, 19.9, 43, 20), (21, 15, 21.1, 18), (22.9, 15, 23, 18), (41, 15, 41.1, 18), (42.9, 15, 43, 18),
                             (33, 3, 37, 3.1), (33, 5.9, 37, 6)):
        L.flat(x0, z0, x1, z1, "sun", 0.01)

    # The two landings are the safe zones: the welcome court in small, the respawn's sun.
    for (sx, sy, sw, sh) in L.zone_areas("safe"):
        L.flat(sx, sy, sx + sw, sy + sh, "court", 0.012)
        for (x0, z0, x1, z1) in ((sx, sy, sx + sw, sy + 0.14), (sx, sy + sh - 0.14, sx + sw, sy + sh), (sx, sy, sx + 0.14, sy + sh), (sx + sw - 0.14, sy, sx + sw, sy + sh)):
            L.flat(x0, z0, x1, z1, "lumen_blue", 0.016)
    L.sunburst(SW_RESPAWN[0] + 0.5, SW_RESPAWN[1] + 0.5, 0.9, 0.02, "sun", "gold", 12)

    # What the monsters left: droppings, puddles on the concourse, tyre marks, soot.
    for (x, z, r) in ((14.4, 10.2, 0.11), (16.7, 13.3, 0.14), (18.2, 9.8, 0.1), (19.6, 12.9, 0.12), (21.3, 10.6, 0.14), (22.4, 13.6, 0.1), (15.5, 11.1, 0.09), (20.5, 9.5, 0.09)):
        L.disc(x, z, r, "droppings", 0.014, 6)
    for (x, z, r) in ((15.3, 5.2, 0.6), (19.4, 3.9, 0.45), (20.8, 6.3, 0.55)):
        L.puddle(x, z, r)
    for (x0, x1, z) in ((23.5, 30.5, 4.6), (24.5, 31.5, 6.2)):
        L.flat(x0, z - 0.05, x1, z + 0.05, "station_line", 0.012)
        L.flat(x0 + 0.3, z + 0.35, x1 + 0.3, z + 0.45, "station_line", 0.012)
    for (x, z, r) in ((41.5, 10.4, 0.8), (44.6, 13.2, 0.95), (47.3, 10.9, 0.7), (29.5, 18.9, 0.7), (35.2, 19.1, 0.6)):
        L.stain(x, z, r, "soot")

    # ---- the edges: the deck's thickness on every side that faces open air, and chunkier railings with a teal cap on the open side ----
    RAIL, BAR = 0.55, 0.09

    def edge_runs(dx, dy):
        cells = {(x, y) for y in range(H) for x in range(W) if L.walkable[y][x] and open_air(x + dx, y + dy)}
        return _edge_runs(cells, dx, dy)

    for (y, a, b) in edge_runs(0, -1):
        L.box(a, 0, y - 0.12, b + 1, 0.32, y, "deck_side", "ts")
        L.box(a, RAIL, y - 0.11, b + 1, RAIL + BAR, y - 0.01, "sw_rail_cap", "ts")
        for x in range(a, b + 2, 3):
            L.box(min(x, b + 1) - 0.05, 0.32, y - 0.1, min(x, b + 1) + 0.05, RAIL, y - 0.02, "sw_post", "s")
    for (y, a, b) in edge_runs(0, 1):
        L.box(a, -0.5, y + 0.98, b + 1, 0, y + 1, "deck_side", "s", ground=True)
        L.box(a, RAIL, y + 1.01, b + 1, RAIL + BAR, y + 1.1, "sw_rail_cap", "ts")
        for x in range(a, b + 2, 3):
            L.box(min(x, b + 1) - 0.05, 0, y + 1.01, min(x, b + 1) + 0.05, RAIL, y + 1.09, "sw_post", "s")
    for (x, a, b) in edge_runs(-1, 0):
        L.box(x - 0.02, -0.5, a, x, 0, b + 1, "deck_side", "w", ground=True)
        L.box(x - 0.11, RAIL, a, x - 0.02, RAIL + BAR, b + 1, "sw_rail_cap", "tw")
        L.box(x - 0.1, 0, b + 0.92, x - 0.02, RAIL, b + 1, "sw_post", "s")
    for (x, a, b) in edge_runs(1, 0):
        L.box(x + 1, -0.5, a, x + 1.02, 0, b + 1, "deck_side", "e", ground=True)
        L.box(x + 1.02, RAIL, a, x + 1.11, RAIL + BAR, b + 1, "sw_rail_cap", "te")
        L.box(x + 1.02, 0, b + 0.92, x + 1.1, RAIL, b + 1, "sw_post", "s")
    for x in list(range(5, 24, 6)) + list(range(41, 62, 6)):
        L.box(x, SKYWALK_STREET, 14.4, x + 0.6, -0.5, 15, "deck_side", "sew", ground=True)
    for x in range(24, 43, 8):
        L.box(x, SKYWALK_STREET, 19.5, x + 0.5, -0.5, 20, "deck_side", "sew", ground=True)

    # ---- the street below (the scene's plane is the asphalt): pavement, lane markings, the yellow centre lines, parked cars along the kerbs and traffic ----
    S = SKYWALK_STREET
    with L.code("plain"):
        L.flat(-16, 1, W + 16, 2.6, "pavement", S + 0.02)
        L.flat(-16, 2.6, W + 16, 2.72, "kerb", S + 0.025)
        for z in (5.4, 8.6, 14.6, 17.6):
            x = -16
            while x < W + 16:
                L.flat(x, z - 0.07, x + 1.6, z + 0.07, "sw_mark", S + 0.02)
                x += 3.2
        L.flat(-16, 11.5, W + 16, 11.62, "street_yellow", S + 0.02)
        L.flat(-16, 11.74, W + 16, 11.86, "street_yellow", S + 0.02)
        for x in range(-12, W + 12, 14):                                 # crossings
            for i in range(6):
                L.flat(x + i * 0.5, 2.8, x + i * 0.5 + 0.28, 4.6, "sw_mark", S + 0.02)

    def seen_through(x0, z0, x1, z1):
        for cz in range(math.floor(z0 + SKYWALK_SEEN_SOUTH), math.ceil(z1 + SKYWALK_SEEN_SOUTH)):
            for cx in range(math.floor(x0), math.ceil(x1)):
                if not (0 <= cx < W and 0 <= cz < H and open_air(cx, cz)):
                    return False
        return True

    cars = ["berry", "cream", "sun", "sky", "white", "teal", "amber", "steel"]
    with L.code("plain"):
        for row, z in enumerate((3.2, 6.3, 9.4, 12.5, 15.4, 18.4)):
            x = -6.0 + row * 2.3
            n = row
            while x < W + 6:
                length = 3.4 if n % 5 == 0 else 2.2
                if seen_through(x, z, x + length, z + 1.2):
                    body = mix(COLORS[cars[(n * 3 + row) % len(cars)]], COLORS["sw_street"], 0.5)
                    L.box(x, S + 0.1, z, x + length, S + 0.7, z + 1.2, body, "ts", ground=True)
                    L.box(x + 0.4, S + 0.7, z + 0.12, x + length - 0.5, S + 1.05, z + 1.08, mix(COLORS["glass_deep"], COLORS["sw_street"], 0.45), "t", ground=True)
                x += length + 2.1 + (n * 7 % 4) * 1.3
                n += 1

    # ---- the north side: the buildings the skywalk runs along (tall: nobody stands north of them), windows down to the street ----
    for (x0, x1, top, color) in ((-16, 13, 3.0, "tower"), (13, 33, 3.4, "steel"), (33, 37, 2.6, "concrete"), (37, 56, 3.2, "mall_wall"), (56, W + 16, 2.8, "concrete")):
        L.box(x0, SKYWALK_STREET, -8, x1, top, 1, color, "ts", ground=True)
        L.box(x0, top, -8, x1, top + 0.08, 1.04, _deeper(color), "ts", ground=True)
    for y0 in (-2.6, -0.9, 0.8):
        L.box(-15, y0, 1, 7.4, y0 + 1.1, 1.03, "glass", "s", ground=True)
        L.box(56.6, y0, 1, W + 15, y0 + 1.1, 1.03, "glass_deep", "s", ground=True)
    L.box(13, 2.3, 1, 33, 3.0, 1.06, "lumen_blue", "s")
    for (x0, x1) in ((19.2, 21.0), (21.2, 23.0), (23.2, 25.0)):
        L.box(x0, 2.45, 1.06, x1, 2.85, 1.09, "white", "s")
        L.box(x0 + 0.25, 2.6, 1.09, x1 - 0.25, 2.78, 1.1, "lumen_blue", "s")
    for x in range(14, 33, 3):
        if x not in (20, 23):
            L.box(x, 0, 1, x + 2, 1.7, 1.04, "navy", "s")
            L.box(x + 0.2, 0.9, 1.04, x + 1.8, 1.5, 1.06, "glass", "s", glow=(x % 6 == 2))
    L.box(22, 0, 1, 24, 1.5, 2, "navy", "tsew", foot=0.25)
    L.box(22.2, 0.8, 2, 23.8, 1.3, 2.03, "glass", "s", glow=True)
    L.box(21.9, 1.5, 0.95, 24.1, 1.62, 2.1, "sun", "tsew")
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

    # The end walls: the tower's side at the west end (with trims toward the landing), the parking building's at the east end with the station door.
    L.box(-16, SKYWALK_STREET, 1, 0, 3.0, 16, "tower", "tse", ground=True)
    L.wall(0, 1, 1, 16, 2.2, "navy", "tse", side="e", kit=("lumen_blue", "teal"), skip=((9.4, 14.6),))
    for z in (9.6, 11.4, 13.2):
        L.box(1, 0.6, z, 1.03, 1.6, z + 1.2, "glass", "e")
    L.box(W, SKYWALK_STREET, 1, W + 16, 2.8, 16, "concrete", "tsw", ground=True)
    sdx, sdy = SW_STATION_DOOR
    for (z0, z1) in ((1, sdy), (sdy + 1, 16)):
        L.box(W - 1, 0, z0, W, 1.6, z1, "concrete_deep", "tsw", foot=0.3)
        L.flat(W - 0.85, z0, W - 0.15, z1, "sun", 1.602)
    L.box(W - 1, 0, sdy - 0.12, W, 1.8, sdy, "gold", "tsw", glow=True)
    L.box(W - 1, 0, sdy + 1, W, 1.8, sdy + 1.12, "gold", "tsw", glow=True)
    L.flat(W - 1, sdy, W, sdy + 1, "tunnel", 0.02)
    L.chevron(W - 2.5, sdy + 0.5, 0.7, "gold", east=True)

    # The vendors' alcoves (the umbrella stall H6 is batch 5's): a back wall and a counter with goods, a striped awning over them.
    for (x0, x1, stripe, goods) in ((8, 13, "leaf", ("sun", "berry", "amber", "mint")), (57, 62, "lumen_blue", ("rose", "sun", "teal", "cream"))):
        L.box(x0, 0, 6, x1, 1.9, 6.5, "bark", "ts", foot=0.25)
        L.box(x0 + 0.2, 0, 6.5, x1 - 0.2, 0.85, 7, "hair_ash", "ts", foot=0.2)
        for i, c in enumerate(goods):
            L.box(x0 + 0.5 + i * 1.05, 0.85, 6.58, x0 + 1.3 + i * 1.05, 1.08, 6.9, c, "ts")
        L.box(x0 - 0.1, 2.05, 6.3, x1 + 0.1, 2.13, 7.4, "awning_cream", "ts")
        for i in range(0, (x1 - x0) * 2 + 1, 2):
            L.flat(x0 - 0.1 + i * 0.5, 6.3, min(x0 + 0.4 + i * 0.5, x1 + 0.1), 7.4, stripe, 2.132)

    # Pillars with hazard feet, the bench, the planters on the mall bridge (now with shrubs).
    for (x, y) in SW_PILLARS:
        L.box(x + 0.2, 0, y + 0.2, x + 0.8, 2.0, y + 0.8, "concrete", "tsew", foot=0.3)
        L.box(x + 0.2, 0, y + 0.8, x + 0.8, 0.4, y + 0.82, "sun", "s")
    L.box(24.1, 0, 6.25, 25.9, 0.42, 6.75, "leather", "tsew", foot=0.2)
    for x in (39, 53):
        L.planter(x + 0.08, 7.08, x + 0.92, 7.92, 0.42)

    # The closed span between the lanes: striped barriers at both ends, cones, the sign, the one piece of old roof over the hole; planters with shrubs along the
    # span's north and south edges (on the open air, hiding only open air) and potted plants by the catwalk's ramps.
    for x in (24, 39.7):
        L.box(x, 0, 9.2, x + 0.3, 0.85, 14.8, "white", "tsew")
        for i in range(3):
            L.box(x - 0.005, 0, 9.2 + i * 2.0, x + 0.305, 0.855, 10.2 + i * 2.0, "amber", "tew")
    for (x, z) in ((24.7, 9.6), (24.7, 14.4), (39.3, 9.6), (39.3, 14.4)):
        L.cone(x, z, 0.5)
    for x in (24.9, 38.4):
        L.box(x, 0.9, 12.0, x + 0.7, 1.6, 12.06, "sun", "tsew")
        L.box(x + 0.32, 0, 12.0, x + 0.38, 0.9, 12.06, "steel_deep", "s")
        L.box(x + 0.1, 1.18, 12.06, x + 0.6, 1.32, 12.07, "ink", "s")
    for (x, z) in ((27, 10.6), (36.5, 10.6), (27, 12.4), (36.5, 12.4)):
        L.post(x, z, SKYWALK_STREET, 2.6, "steel_deep", 0.06)
    L.box(26.6, 2.6, 10.4, 37, 2.7, 12.6, "glass_deep", "tsew")
    L.box(26.6, 2.7, 11.42, 37, 2.78, 11.58, "steel", "ts")
    for x in (30, 33.5):
        L.box(x, -1.3, 12.2, x + 2.2, -1.1, 14.6, "deck_side", "tsew", ground=True)
    for x in (24.4, 38.9):                                       # behind each barrier, on the span's open air: a long planter (it hides only the hole)
        L.planter(x, 9.3, x + 0.7, 14.7, 0.35, height=0.5)
    for (x, z) in ((20, 15), (23, 15), (40, 15), (43, 15)):          # pots beside the catwalk's ramps, as low as the railings they stand by
        if open_air(x, z):
            L.planter(x + 0.2, z + 0.2, x + 0.8, z + 0.8, 0.22, "terracotta", height=0.38)

    # Lamp posts along the north side of the lanes, every six cells, on the open air: a green post with an arm and a glowing head (H7 replaces some).
    for x in range(1, W - 1, 6):
        if not open_air(x, 8):
            continue
        L.box(x + 0.42, 0, 8.52, x + 0.58, 2.5, 8.68, "sw_lamp_post", "sew")
        L.box(x + 0.4, 0, 8.5, x + 0.6, 0.3, 8.7, "sw_post", "sew")
        L.box(x + 0.44, 2.5, 8.55, x + 0.56, 2.58, 9.5, "sw_lamp_post", "tsew")
        L.box(x + 0.34, 2.36, 9.28, x + 0.66, 2.5, 9.58, "lamp", "tsew", glow=True)

    # The two stairs going down south from their landings; the panels painted on the landing that say where each goes; the underpass hatch.
    slope = (0, 0.78, 0.62)
    for ((sx, sy), sign) in ((SW_WEST_STAIRS, "sun"), (SW_EAST_STAIRS, "p")):
        top, low = sy + 1.0, sy + 8.5
        L.poly([(sx - 0.5, 0, top), (sx + 1.5, 0, top), (sx + 1.5, SKYWALK_STREET, low), (sx - 0.5, SKYWALK_STREET, low)], slope, "concrete")
        for i in range(1, 9):
            z = top + i * (low - top) / 9
            y = SKYWALK_STREET * (z - top) / (low - top)
            L.poly([(sx - 0.5, y + 0.02, z), (sx + 1.5, y + 0.02, z), (sx + 1.5, y - 0.09, z + 0.14), (sx - 0.5, y - 0.09, z + 0.14)], slope, "deck_joint")
        for x in (sx - 0.56, sx + 1.5):
            L.poly([(x, 0.45, top), (x + 0.06, 0.45, top), (x + 0.06, SKYWALK_STREET + 0.45, low), (x, SKYWALK_STREET + 0.45, low)], slope, "sw_rail_cap")
        px = sx + 1.0 if sign == "sun" else sx - 1.0
        L.flat(px, sy - 1.0, px + 1.0, sy, "lumen_blue", 0.02)
        L.flat(sx + 0.42, sy - 0.85, sx + 0.58, sy - 0.4, "lumen_blue", 0.022)
        L.poly([(sx + 0.2, 0.022, sy - 0.45), (sx + 0.8, 0.022, sy - 0.45), (sx + 0.5, 0.022, sy - 0.08)], (0, 1, 0), "lumen_blue")
        if sign == "sun":
            L.sunburst(px + 0.5, sy - 0.5, 0.36, 0.024, "sun", "gold", 8)
        else:
            for (x0, z0, x1, z1) in ((0.3, 0.2, 0.42, 0.8), (0.42, 0.2, 0.7, 0.32), (0.58, 0.32, 0.7, 0.5), (0.42, 0.44, 0.7, 0.56)):
                L.flat(px + x0, sy - 1.0 + z0, px + x1, sy - 1.0 + z1, "white", 0.024)
    ux, uy = SW_UNDERPASS_STAIRS
    L.flat(ux, uy - 1.0, ux + 1.0, uy, "amber", 0.02)
    L.flat(ux + 0.12, uy - 0.88, ux + 0.88, uy - 0.12, "deck_side", 0.022)
    L.poly([(ux + 0.25, 0.024, uy - 0.7), (ux + 0.75, 0.024, uy - 0.7), (ux + 0.5, 0.024, uy - 0.25)], (0, 1, 0), "amber")
    for cell in L.warps:
        L.warp_pad(cell)
    return L


# ================================================================ Sinag Tower Rooftop and Server Room ================================================================
RT_CITY = -12.0


def rooftop():
    """rooftop.py's look (T-1065) in the look of D-1074 and D-1066: dusk; the membrane with seams every two cells, wear and puddles under the condensers;
    the condensers recoloured with fans and slats; hazard stripes at the hatch; chunky yellow rails round the hatch and along the pad; vents on the roof;
    cable trays on the parapet; the helipad's landing mark of four chevrons round a yellow dot (no letter, ADR-006 point 8); the wing's raised floor with
    tile joints and a few perforated tiles, navy cutaway tops, racks with green and amber lights, a cable tray along the north wall. The D-1066 hero props
    (water tanks, masts, hatch, cooling units, console, counter, extinguisher, spool) are batch 5's: the template's shapes stand in their place."""
    T = template_plan("rooftop.py")
    L = DioramaLook("tower_rooftop", PRESETS["tower_rooftop"])
    W, H = L.w, L.h
    RT_AIRCON, RT_TANKS, RT_MASTS, RT_HELIPAD, RT_STAIRS = T["AIRCON"], T["WATER_TANKS"], T["MASTS"], T["HELIPAD"], T["STAIRS"]
    RT_RACKS, RT_CONSOLE, RT_RESPAWN, RT_HALL = T["RACKS"], T["CONSOLE"], T["RESPAWN"], T["HALL"]

    def area(a, color, y=0.0):
        L.flat(a[0], a[1], a[2] + 1, a[3] + 1, color, y)

    # ---- the roof: the membrane in two-cell slabs with seams, the walkway from the hatch, the helipad ----
    area((1, 1, 23, 27), "r_membrane")
    for x in range(1, 24, 2):
        for z in range(1 + (x // 2) % 2 * 2, 28, 4):
            L.flat(x, z, x + 2, min(z + 2, 28), "r_membrane_b", 0.002)
    L.joints(1, 1, 24, 28, 2, "r_seam", 0.004, 0.04)
    L.flat(3, 13.2, 4, 27, "r_walk", 0.008)
    L.flat(3, 12.2, 24, 13.2, "r_walk", 0.008)
    for z in range(14, 27, 2):
        L.flat(3, z - 0.02, 4, z + 0.02, "r_seam", 0.009)
    hx, hz, hr = RT_HELIPAD
    L.disc(hx, hz, hr * 0.62, "r_rail", 0.01, 16)              # the yellow ring
    L.disc(hx, hz, hr * 0.56, "r_pad_cream", 0.012, 16)        # the cream ring
    L.disc(hx, hz, hr * 0.5, "r_pad", 0.014, 16)
    for i in range(4):                                         # the landing mark: four chevrons pointing in to a yellow dot
        a = math.tau * i / 4 + math.pi / 4
        _chevron_to(L, hx + math.cos(a) * 1.7, hz + math.sin(a) * 1.7, -math.cos(a), -math.sin(a), 1.1, 0.26, "r_pad_cream", 0.016)
    L.disc(hx, hz, 0.42, "r_rail", 0.017, 10)
    for i in range(8):                                         # the edge lights, mint
        a = math.tau * i / 8
        L.disc(hx + math.cos(a) * hr * 0.59, hz + math.sin(a) * hr * 0.59, 0.1, "r_mint", 0.018, 6, glow=True)

    # The landing: the welcome court with its blue border, the respawn's sun, the hatch's arrow, hazard stripes round the hatch.
    for (sx, sy, sw, sh) in L.zone_areas("safe"):
        L.flat(sx, sy, sx + sw, sy + sh, "court", 0.012)
        for (x0, z0, x1, z1) in ((sx, sy, sx + sw, sy + 0.14), (sx, sy + sh - 0.14, sx + sw, sy + sh), (sx, sy, sx + 0.14, sy + sh), (sx + sw - 0.14, sy, sx + sw, sy + sh)):
            L.flat(x0, z0, x1, z1, "lumen_blue", 0.016)
    L.sunburst(RT_RESPAWN[0] + 0.5, RT_RESPAWN[1] + 0.5, 0.9, 0.02, "sun", "gold", 8)
    sx, sy = RT_STAIRS
    L.bars_x(sx - 0.6, sy - 0.25, sx + 1.6, sy, 0.2, "asphalt_deep", "sun", 0.02)
    L.flat(sx, sy - 1.0, sx + 1.0, sy - 0.25, "lumen_blue", 0.02)
    L.poly([(sx + 0.2, 0.022, sy - 0.85), (sx + 0.8, 0.022, sy - 0.85), (sx + 0.5, 0.022, sy - 0.4)], (0, 1, 0), "white")

    # The parapet: low all round with a cap, a cable tray on its inner face along the west; the hatch's stairs go down south through a gap in it, with chunky
    # yellow rails each side.
    air = {(x, y) for (x0, y0, x1, y1) in RT_AIRCON for y in range(y0, y1 + 1) for x in range(x0, x1 + 1)} | set(RT_MASTS) | \
          {(x, y) for y in range(RT_CONSOLE[1], RT_CONSOLE[3] + 1) for x in range(RT_CONSOLE[0], RT_CONSOLE[2] + 1)}
    for (x0, y0, x1, y1) in L.cell_runs(lambda x, y: not L.walkable[y][x] and not L.blocks_los[y][x] and (x, y) not in air):
        L.box(x0, 0, y0, x1 + 1, 0.55, y1 + 1, "r_parapet", "te" if x0 == x1 == 0 else "ts", foot=0.3)
        L.box(x0 - 0.02, 0.55, y0, x1 + 1.02, 0.61, y1 + 1.04, "parapet_top", "ts")
    for z0, z1 in ((2.0, 11.0), (14.0, 26.5)):                 # the cable tray on the west parapet's top
        L.box(0.2, 0.61, z0, 0.8, 0.66, z1, "steel_deep", "tse")
        z = z0 + 0.3
        while z < z1 - 0.2:
            L.box(0.28, 0.66, z, 0.72, 0.7, z + 0.25, "r_cable_a" if int(z) % 2 else "r_cable_b", "ts")
            z += 0.9
    for x in (sx - 0.14, sx + 1.0):
        L.box(x, 0, sy, x + 0.14, 0.9, sy + 1, "r_rail", "tsew")
    L.poly([(sx, 0, sy + 1.0), (sx + 1, 0, sy + 1.0), (sx + 1, -3, sy + 4.6), (sx, -3, sy + 4.6)], (0, 0.77, 0.64), "concrete")
    L.box(-3, RT_CITY, 29, 24, -0.6, 29.6, "tower", "ts", ground=True)
    L.box(-3, RT_CITY, -8, 0, 0.3, 29.6, "tower", "tse", ground=True)
    for x in range(1, 23, 3):                                   # vents along the north parapet (on it: they hide only the parapet)
        L.vent(x + 0.5, 0.5)

    # The condensers: pale boxes with a dark fan and slats on the front, a puddle under each (D-1066: 0.8 high, lanes between them).
    for (x0, y0, x1, y1) in RT_AIRCON:
        L.box(x0 + 0.06, 0, y0 + 0.1, x1 + 0.94, 0.8, y1 + 0.9, "r_unit", "tsew", foot=0.25)
        for x in range(x0, x1 + 1):
            L.disc(x + 0.5, y0 + 0.5, 0.32, "unit_fan", 0.81, 6)
            L.disc(x + 0.5, y0 + 0.5, 0.08, "steel", 0.812, 5)
        for i in range(3):
            L.box(x0 + 0.15, 0.2 + i * 0.18, y1 + 0.9, x1 + 0.85, 0.26 + i * 0.18, y1 + 0.92, "steel_deep", "s")
        L.puddle((x0 + x1 + 1) / 2, y1 + 1.15, 0.32)

    # The water tanks (D-1066's hero prop, on their stands' cells against the north parapet) and the masts with their dishes and a red beacon (H: batch 5).
    for (x0, y0, x1, y1) in RT_TANKS:                                   # the template's tanks in D-1066's cobalt until the water tank model (batch 5)
        cx, cz = (x0 + x1 + 1) / 2, (y0 + y1 + 1) / 2
        L.box(x0 + 0.1, 0, y0 + 0.1, x1 + 0.9, 0.5, y1 + 0.9, "steel_deep", "sew")
        L.cyl(cx, cz, 0.95, 0.5, 2.8, "r_tank", 8)
        L.disc(cx, cz, 0.95, "r_unit", 2.81, 8)
    for (x, y) in RT_MASTS:
        L.box(x + 0.2, 0, y + 0.2, x + 0.8, 0.15, y + 0.8, "steel_deep", "tsew")
        L.post(x + 0.5, y + 0.5, 0.15, 2.0, "mast", 0.05)
        L.poly([(x + 0.1, 1.5, y + 0.4), (x + 0.9, 1.5, y + 0.4), (x + 0.8, 2.1, y + 0.55), (x + 0.2, 2.1, y + 0.55)], (0, 0.25, 0.97), "white")
        with L.code("blink"):
            L.box(x + 0.44, 2.0, y + 0.44, x + 0.56, 2.1, y + 0.56, "berry", "tsew", glow=True)

    # ---- the server-room wing: the raised floor with tile joints and a few perforated tiles, the light strips, the core room's beige ----
    L.flat(24, 1, 43, 28, "r_floor", 0.004)
    _checker(L, (24, 1, 42, 27), "r_floor_b", 0.005)
    L.joints(24, 1, 43, 28, 1, "r_floor_joint", 0.006, 0.03)
    for (x, z) in ((33, 3), (34, 6), (36, 2), (37, 8), (33, 19), (34, 23), (36, 20), (31, 13), (40, 14)):
        L.flat(x + 0.15, z + 0.15, x + 0.85, z + 0.85, "r_perf", 0.007)
    for x in (33.5, 36.5):
        L.flat(x - 0.1, 1, x + 0.1, 10, "r_cold", 0.008, glow=True)
        L.flat(x - 0.1, 17, x + 0.1, 27, "r_cold", 0.008, glow=True)
    L.flat(25, 12.9, 31, 13.1, "r_hot", 0.008, glow=True)
    L.flat(37, 17, 43, 28, "r_core", 0.006)
    L.joints(37, 17, 43, 28, 1, "r_floor_joint", 0.0065, 0.03)
    L.flat(39, 1, 43, 10, "r_floor_joint", 0.006)
    hall = RT_HALL
    L.rug(hall[0] + 0.2, hall[1] + 1.2, hall[2] + 0.8, hall[3] - 0.2, "r_floor", "r_coral", 0.0075, 0.1)

    # The wing's walls and racks, one box per run: 1.2 high, a sill of 0.45 where a walkable cell lies north of a run; the north wall the backdrop, with a
    # cable tray along it. Racks are dark blue cabinets with green and amber lights on the sides facing the aisles.
    racks = {(x, y) for (x0, y0, x1, y1) in RT_RACKS for y in range(y0, y1 + 1) for x in range(x0, x1 + 1)}
    for (x0, y0, x1, y1) in L.cell_runs(lambda x, y: L.blocks_los[y][x] and x >= 24):
        rack = (x0, y0) in racks
        color = "r_rack" if rack else "r_wall"
        if y0 == 0:
            L.box(x0, 0, y0, x1 + 1, 1.9, y1 + 1, "r_wall", "ts", foot=0.3)
            continue

        def faces(ya, yb, south):
            return ("t" + ("s" if south else "") + ("e" if any(L.walkable[y][x1 + 1] for y in range(ya, yb + 1) if x1 + 1 < W) else "")
                    + ("w" if any(L.walkable[y][x0 - 1] for y in range(ya, yb + 1)) else ""))
        start = y0
        if any(L.walkable[y0 - 1][x] for x in range(x0, x1 + 1)):
            L.box(x0, 0, y0, x1 + 1, 0.45, y0 + 1, color, faces(y0, y0, y0 == y1), foot=0.3)
            start = y0 + 1
        if start <= y1:
            L.box(x0, 0, start, x1 + 1, 1.2, y1 + 1, color, faces(start, y1, y1 < H - 1), foot=0.3)
    L.cable_tray(24.5, 42.5, 0.3, 0.85, 1.92)
    for i, (x0, y0, x1, y1) in enumerate(RT_RACKS):
        for (side, x) in (("w", x0 - 0.02), ("e", x1 + 1)):
            for y in range(y0 + 1, y1 + 1):
                tone = "r_amber_led" if (y + i) % 3 == 0 else "rack_led"
                if (y + i) % 2:
                    with L.code("blink"):
                        L.box(x, 0.8, y + 0.2, x + 0.02, 0.88, y + 0.5, tone, side, glow=True)
                else:
                    L.box(x, 0.8, y + 0.2, x + 0.02, 0.88, y + 0.5, tone, side, glow=True)
    for y in range(1, 10, 2):
        L.box(41.98, 0.7, y + 0.3, 42, 0.8, y + 0.7, "r_mint", "w", glow=True)
    L.box(RT_CONSOLE[0] + 0.1, 0, RT_CONSOLE[1] + 0.1, RT_CONSOLE[2] + 0.9, 0.42, RT_CONSOLE[3] + 0.9, "r_core", "tsew", foot=0.25)
    for x in range(RT_CONSOLE[0], RT_CONSOLE[2] + 1):
        L.flat(x + 0.3, RT_CONSOLE[1] + 0.3, x + 0.7, RT_CONSOLE[1] + 0.5, "sun" if x % 2 else "berry", 0.43, glow=True)
    L.flat(23.4, 12, 24, 14, "r_cold", 0.02, glow=True)

    # ---- the city below: lower roofs beyond the parapet, its streets on the plane ----
    with L.code("plain"):
        for (x0, z0, x1, z1, top) in ((-14, 31, -4, 40, RT_CITY + 4), (6, 33, 16, 42, RT_CITY + 2.5), (26, 31, 38, 40, RT_CITY + 5), (46, 4, 56, 16, RT_CITY + 3),
                                      (46, 20, 56, 34, RT_CITY + 6)):
            L.box(x0, RT_CITY, z0, x1, top, z1, "r_block", "ts", ground=True)
            for wx in range(int(x0) + 1, int(x1) - 1, 3):
                L.box(wx, top - 1.2, z1, wx + 1.2, top - 0.6, z1 + 0.02, "lamp", "s", glow=True, ground=True)
        L.flat(-20, 44, 64, 46, "city_line", RT_CITY + 0.02)
        L.flat(58, -10, 60, 50, "city_line", RT_CITY + 0.02)
    L.warp_pad(RT_STAIRS)
    return L


# ================================================================ helpers ================================================================
def _deeper(tone):
    c = COLORS[tone] if isinstance(tone, str) else tone
    return tuple(v * 0.82 for v in c)


def _chevron_to(L, x, z, ux, uz, size, thick, tone, y):
    """A flat chevron at x, z whose point aims along (ux, uz) (Look.chevron, turned)."""
    px, pz = -uz, ux
    for s in (-1, 1):
        back = (x - ux * size / 2 + px * s * size / 2, z - uz * size / 2 + pz * s * size / 2)
        tip = (x + ux * size / 2, z + uz * size / 2)
        L.poly([(back[0], y, back[1]), (back[0] + ux * thick, y, back[1] + uz * thick), (tip[0], y, tip[1]), (tip[0] - ux * thick, y, tip[1] - uz * thick)],
               (0, 1, 0), tone)


def _checker(L, a, tone, y):
    """Every other cell of the area (x0, y0, x1, y1 inclusive) in a second tone: a slight per-tile tint on a floor drawn in the mesh."""
    for z in range(a[1], a[3] + 1):
        for x in range(a[0] + (z + a[0]) % 2, a[2] + 1, 2):
            L.flat(x, z, x + 1, z + 1, tone, y)


def _paint_runs(L, cells, color, y):
    """Flat paint over a set of cells, one piece per run in a row (Look.runs, by its other name: DioramaLook.runs reads the grid)."""
    for cy in sorted({c[1] for c in cells}):
        xs = sorted(c[0] for c in cells if c[1] == cy)
        start = prev = xs[0]
        for x in xs[1:] + [None]:
            if x is None or x != prev + 1:
                L.flat(start, cy, prev + 1, cy + 1, color, y)
                start = x
            prev = x


def _edge_runs(cells, dx, dy):
    """The cells whose neighbour at dx, dy is not in the set, as runs along the other axis: (fixed, from, to)."""
    out = []
    edge = sorted(((c[1], c[0]) if dy else (c[0], c[1])) for c in cells if (c[0] + dx, c[1] + dy) not in cells)
    for (fixed, at) in edge:
        if out and out[-1][0] == fixed and out[-1][2] == at - 1:
            out[-1][2] = at
        else:
            out.append([fixed, at, at])
    return out


MAPS = (("plaza", plaza), ("skywalk", skywalk), ("rooftop", rooftop))
