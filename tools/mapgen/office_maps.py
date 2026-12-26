# The maps of the game's theme in the look of D-1074 option B (T-1075): each map's preset and plan, written into themes/office/maps by look.py.
#   python tools/mapgen/office_maps.py <repo root> <godot console exe> [basement]
# Batch 1 converts Basement Parking (map.thistle_hollow); the other maps follow in batches 2 to 4 with the same system (T-1075 in docs/TASKS.md).
# The presets are D-1074's "Presets per map" (system.html), tuned on the pictures; a phone may tune them again. Colours are sRGB.
# The plans are the source to edit, as redress.py's: they read the committed grid, and a piece that stands up from the ground must stand on blocked cells or
# outside the map (Look's check). Nothing here changes collision, grids or minimaps.
import sys

from redress import COLORS, ONLY
from look import DioramaLook, write_office

COLORS.update({
    "lamp_cool": (0.86, 0.95, 1.0),         # a fluorescent tube
    "stain": (0.25, 0.26, 0.29),            # oil on concrete
    "cap": (0.70, 0.72, 0.76),              # a wall's light cap lip
    "foot_band": (0.24, 0.25, 0.29),        # a wall's dark foot band
    "b_panel_blue": (0.25, 0.45, 0.66),     # service panels: a fuse box, a fire hose cabinet, a meter cupboard (never writing)
    "b_panel_red": (0.66, 0.27, 0.30),
    "b_panel_yellow": (0.80, 0.66, 0.30),
})

PRESETS = {
    # Underground: no sky, a near-black blue background, cool fluorescent key light and a cool ambient, haze from 26 to 52 in the background colour;
    # concrete slabs of 3 x 3 cells with thin joints, cutaway tops in the dark tone (0.8).
    "thistle_hollow": {
        "background": "#171721",
        "key": ("#e8f0ff", 0.85),
        "ambient": ("#c8d4f0", 0.62),
        "haze": ("#171721", 26, 52),
        "ground": {"pattern": "slabs", "tone_a": "#6b6e78", "tone_b": "#62656f", "tile": 3, "joint": "#555862", "joint_width": 0.035, "joint_mix": 0.7,
                   "bevel": 0.05, "grain": 0.04},
        "wear": 0.2,
        "contact": 0.45,
        "cutaway": ("#232634", 0.8),
        "rim": "#9aa3b6",
    },
}


# ================================================================ Basement Parking ================================================================
def basement():
    L = DioramaLook("thistle_hollow", PRESETS["thistle_hollow"])
    kit = ("b_panel_blue", "b_panel_red", "b_panel_yellow")

    # ---- the walls, with trims on the faces toward the floor; what is behind them is dark earth (its tops take the cutaway) ----
    L.wall(0, 0, 20, 1, 1.6, "b_wall", "ts", side="s", kit=kit)                     # north: the tallest, a backdrop
    L.box(-14, 0, -8, 34, 1.61, 0, "b_earth", "t")
    L.wall(0, 1, 1, 6, 1.0, "b_wall", "tse", side="e", kit=kit)                     # west, north of the ramp
    L.wall(0, 9, 1, 14, 1.0, "b_wall", "tse", side="e", kit=kit, skip=((10.3, 11.7),))   # west, with the stairwell's door
    L.box(-14, 0, 0, 0, 1.01, 5.6, "b_earth", "ts")
    L.box(-14, 0, 9, 0, 1.01, 14, "b_earth", "ts")
    L.wall(19, 1, 20, 14, 1.0, "b_wall", "tsw", side="w", kit=kit, skip=((5.9, 7.1),))   # east, its lamp left clear
    L.box(20, 0, 0, 34, 1.01, 14, "b_earth", "ts")
    L.wall(1, 13, 19, 14, 0.6, "b_wall", "ts")                                       # south: a sill, so the last rows are seen over it
    L.box(-14, 0, 14, 34, 0.61, 22, "b_earth", "t")
    L.bars_x(1, 13, 19, 13.12, 0.5, "sun", "asphalt_deep", 0.662)

    # Along the north wall, above it (it hides no cell): a fire main and a conduit on its face, a cable tray and three fluorescent tubes on top, one flickering.
    L.pipe(0, 20, 1.0, 1.0, 0.08, "berry")
    L.pipe(0, 20, 1.0, 1.22, 0.06, "steel")
    L.cable_tray(0.5, 19.5, 0.25, 0.55, 1.66)
    for (x0, x1, blink) in ((2.0, 5.0, False), (8.5, 11.5, True), (15.0, 18.0, False)):
        L.tube_light(x0, x1, 0.75, 1.66, blink)

    # The ramp at the warp (1,7): it rises west out of the opening in the wall, paler toward the daylight; a striped arm across it and green exit marks.
    # Outside the map, so drawn as it is ("plain": no cutaway on its slope).
    L.flat(0, 6, 1, 9, "asphalt", 0.01)
    with L.code("plain"):
        for (x, y, nx, ny, tone) in ((0, 0.0, -2.5, 0.75, "asphalt"), (-2.5, 0.75, -5, 1.5, "b_wall"), (-5, 1.5, -8, 2.4, "concrete")):
            L.poly([(x, y, 6), (nx, ny, 6), (nx, ny, 9), (x, y, 9)], (0.3, 1, 0), tone)
            L.poly([(x - 1.0, y + 0.32, 6.9), (x - 1.25, y + 0.395, 6.9), (x - 1.7, y + 0.53, 7.5), (x - 1.45, y + 0.455, 7.5)], (0.3, 1, 0), "mint")
            L.poly([(x - 1.0, y + 0.32, 8.1), (x - 1.25, y + 0.395, 8.1), (x - 1.7, y + 0.53, 7.5), (x - 1.45, y + 0.455, 7.5)], (0.3, 1, 0), "mint")
        L.poly([(-8, 2.4, 6), (-14, 2.4, 6), (-14, 2.4, 9), (-8, 2.4, 9)], (0, 1, 0), "daylight", glow=True)
        L.poly([(0, 0, 9), (-8, 2.4, 9), (-14, 2.4, 9), (-14, 0, 9)], (0, 0, 1), "b_wall_deep")
    L.box(-14, 0, 5.6, 0, 3.0, 6, "b_wall_deep", "ts")         # the ramp's north wall, a backdrop
    L.boom_gate(0.5, 6, 9, "tse")
    for x in (2.6, 3.5):
        L.chevron(x, 7.5, 0.7, "mint", east=False)
    L.box(0.2, 1.0, 5.4, 0.8, 1.3, 5.9, "mint", glow=True)     # the exit light on the wall beside the opening

    # The stairwell up to the skywalk (the warp at 1,11): a door in the west wall with a lit frame, and the same green marks on the floor.
    L.box(1, 0, 10.6, 1.03, 0.92, 11.4, "tunnel", "e")
    L.box(1, 0.92, 10.5, 1.06, 1.1, 11.5, "mint", "tse", glow=True)
    for i in range(3):
        L.box(1.03, 0.1 + i * 0.26, 10.7, 1.05, 0.2 + i * 0.26, 11.3, "b_wall", "e")
    for x in (2.6, 3.5):
        L.chevron(x, 11.5, 0.7, "mint", east=False)

    # ---- the floor: bays along the north and south walls with wheel stops, the driving lane between them, oil stains and puddles ----
    for x in (1, 3.5, 6, 8.5, 11, 13.5, 16, 18.5):
        L.flat(x - 0.04, 1.1, x + 0.04, 3.0, "b_paint", 0.02)
        if x != 1:
            L.flat(x - 0.04, 11.2, x + 0.04, 13, "b_paint", 0.02)
    for x in (6, 8.5, 11, 13.5, 16):                           # the heads of the north bays (the pillar stands in the first two)
        L.wheel_stop(x + 0.55, x + 1.95, 1.45)
    for x in (3.5, 6, 8.5):                                    # and of the south bays west of the van's
        L.wheel_stop(x + 0.55, x + 1.95, 12.6)
    L.flat(1.5, 11.2, 19, 11.28, "b_paint", 0.02)
    for x in range(4, 18, 3):
        L.flat(x, 7.44, x + 1.4, 7.56, "sun", 0.02)
    L.arrow(6.2, 6.6, 2.0, "b_paint")
    L.arrow(11.5, 8.4, 2.0, "b_paint", east=False)
    L.arrow(16.3, 6.6, 2.0, "b_paint")
    for (x, z, r) in ((9.7, 2.3, 0.45), (14.8, 2.1, 0.35), (7.2, 12.2, 0.4), (17.2, 9.6, 0.3)):
        L.stain(x, z, r)
    for (x, z, r) in ((12.4, 5.3, 0.55), (3.2, 9.6, 0.4), (17.6, 4.2, 0.45)):
        L.puddle(x, z, r)

    # The pillar (the 2 x 2 block at 4..5, 3..4): concrete with hazard stripes all round its foot, a lamp on it.
    L.box(4, 0, 3, 6, 1.2, 5, "b_pillar", foot=0.25)
    L.hazard_south(4, 6, 5.0, 0, 0.45)
    L.box(3.98, 0, 3.0, 4.0, 0.45, 5.0, "sun", "w")
    L.box(6.0, 0, 3.0, 6.02, 0.45, 5.0, "sun", "e")
    L.box(4.7, 0.9, 5.03, 5.3, 1.05, 5.09, "lamp", "ts", glow=True)

    # The parked shuttle van (the 3 x 2 block at 13..15, 9..10, which does not block the line of sight): low, in its own bay. A hero prop replaces it in batch 5.
    L.flat(12.96, 8.9, 13.04, 11.1, "b_paint", 0.02)
    L.flat(15.96, 8.9, 16.04, 11.1, "b_paint", 0.02)
    L.flat(13.1, 9.1, 15.9, 10.95, "b_earth", 0.015)
    L.box(13.15, 0.14, 9.22, 15.85, 0.62, 10.78, "amber", foot=0.2)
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
        L.box(x - 0.3, 0.66, 13.2, x + 0.3, 0.78, 13.5, "lamp", "ts", glow=True)
        L.disc(x, 12.3, 1.7, "b_pool", 0.012, 16)
        L.disc(x, 12.5, 1.0, "b_pool_core", 0.014, 14)
    L.box(18.9, 0.85, 6.2, 18.93, 0.97, 6.8, "lamp", "w", glow=True)
    L.disc(18.0, 6.5, 1.5, "b_pool", 0.012, 16)
    L.disc(18.3, 6.5, 0.85, "b_pool_core", 0.014, 14)
    L.disc(5.0, 5.9, 1.3, "b_pool", 0.012, 16)

    for cell in L.warps:
        L.warp_pad(cell)
    return L


if __name__ == "__main__":
    for (key, build) in (("basement", basement),):
        if ONLY in ("", key):
            look = build()
            write_office(look.name, look)
    if ONLY not in ("", "basement"):
        sys.exit("unknown map '%s': basement" % ONLY)
