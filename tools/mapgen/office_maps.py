# The maps of the game's theme in the look of D-1074 option B (T-1075): each map's preset and plan, written into themes/office/maps by look.py.
#   python tools/mapgen/office_maps.py <repo root> <godot console exe> [basement|station|plaza|skywalk|rooftop|office|coffee_break|after_hours|boardroom|dagsa]
# Batch 1 converted Basement Parking (map.thistle_hollow), below. Batches 2 to 4 convert the other maps with the same system: the hub and outdoor maps in
# office_outdoor.py, the indoor office maps and the Dagsa Underpass in office_indoor.py (each with its presets beside its plans); this script writes them all.
# T-1069 builds Sinag Central Station and Train Depot (map.central_station) in this look from the start, with the D-1070 hero props as map prop markers.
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
    # the station (D-1074 "Sinag Central Station": brass, signal green and red, navy, hi-vis, terrazzo, ballast, platform yellow, depot rust)
    "s_wall": (0.20, 0.25, 0.38),           # the station's navy walls
    "s_earth": (0.11, 0.14, 0.22),          # what lies beyond the walls: the night, dark navy
    "s_city": (0.16, 0.19, 0.29),
    "s_window": (0.95, 0.74, 0.42),
    "brass": (0.79, 0.64, 0.29),
    "s_green": (0.25, 0.68, 0.42),
    "s_red": (0.84, 0.27, 0.24),
    "hivis": (1.0, 0.54, 0.12),
    "terrazzo": (0.91, 0.87, 0.78),
    "terrazzo_b": (0.88, 0.84, 0.75),
    "platform": (0.76, 0.75, 0.72),
    "tactile": (0.95, 0.76, 0.19),
    "edge_cap": (0.93, 0.93, 0.91),
    "ledge": (0.30, 0.31, 0.35),
    "ballast": (0.36, 0.37, 0.40),
    "sleeper": (0.33, 0.27, 0.22),
    "rail": (0.70, 0.72, 0.76),
    "rust": (0.71, 0.40, 0.23),
    "hall": (0.70, 0.68, 0.64),
    "s_pool": (0.62, 0.58, 0.50),
    "s_bench": (0.42, 0.29, 0.20),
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
    # Evening into night (D-1074 "Sinag Central Station"): a night-navy sky to an orange glow at the horizon, a low warm key and a cool ambient, haze from 30
    # in the navy; the depot's oil-stained concrete is the ground (the darkest walkable floor: the concourse's terrazzo and the platforms are lighter, drawn
    # over it), cutaway tops in the navy with a brass rim.
    "central_station": {
        "sky": ("#1f2a4a", "#d9824a"),
        "key": ("#ffd9a8", 0.8),
        "ambient": ("#a8b6dc", 0.6),
        "haze": ("#1f2a4a", 30, 58),
        "ground": {"pattern": "slabs", "tone_a": "#8c8b86", "tone_b": "#83827d", "tile": 2, "joint": "#74736e", "joint_width": 0.03, "joint_mix": 0.7,
                   "bevel": 0.05, "grain": 0.05},
        "wear": 0.25,
        "contact": 0.4,
        "cutaway": ("#1f2a4a", 0.8),
        "rim": "#c9a24a",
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


# ================================================================ Sinag Central Station and Train Depot ================================================================
def station():
    """T-1069: the station's concourse, gates, platforms and tracks, the depot fence and the depot, on the grid tools/mapgen/station.py writes. The tall
    things are the D-1070 hero props, placed by key on the cells station.py blocks for them against the north wall."""
    L = DioramaLook("central_station", PRESETS["central_station"])
    W, H = L.w, L.h
    kit = ("brass", "s_green", "s_red")
    track_rows = ((1, 2), (8, 9), (14, 15))
    platforms = ((14, 3, 31, 8), (14, 10, 31, 14), (14, 16, 31, 19))       # x0, z0, x1, z1

    # ---- the shell: a tall navy north wall (the backdrop) with the night city beyond it, side walls with trims toward the floor, a low south edge ----
    L.wall(0, 0, W, 1, 2.2, "s_wall", "ts", side="s", kit=kit)
    L.box(-16, 0, -10, W + 16, 2.21, 0, "s_earth", "t", ground=True)
    for (x0, x1, top) in ((-12, -4, 6.0), (2, 9, 4.5), (14, 22, 7.0), (27, 33, 5.0), (38, 46, 6.5), (52, 60, 4.0)):
        L.box(x0, 0, -9, x1, top, -6, "s_city", "ts", ground=True)
        for wx in range(int(x0) + 1, int(x1) - 1, 2):
            L.box(wx, top - 1.4, -6.02, wx + 0.6, top - 0.9, -6.0, "s_window", "s", glow=True, ground=True)
    L.wall(0, 1, 1, 25, 1.0, "s_wall", "tse", side="e", kit=kit)
    L.wall(0, 26, 1, H - 1, 1.0, "s_wall", "tse", side="e")
    L.box(-16, 0, 0, 0, 1.01, H + 8, "s_earth", "ts", ground=True)
    L.wall(W - 1, 1, W, H - 1, 1.0, "s_wall", "tsw", side="w", kit=kit)
    L.box(W, 0, 0, W + 16, 1.01, H + 8, "s_earth", "ts", ground=True)
    L.wall(0, H - 1, W, H, 0.45, "s_wall", "ts")
    L.box(0, 0, H, W, 0.46, H + 8, "s_earth", "t", ground=True)
    L.cable_tray(0.5, W - 0.5, 0.25, 0.6, 2.26)
    for (x0, x1, blink) in ((1.5, 4.5, False), (14.5, 17.5, False), (27.0, 30.0, True), (33.5, 36.5, False)):
        L.tube_light(x0, x1, 0.8, 2.26, blink)

    # The skywalk's door in the west wall (the warp at 0,25): a lit brass frame and the landing's arrow toward it.
    L.box(0.97, 0, 25.0, 1.0, 0.95, 26.0, "s_earth", "e")
    for (z0, z1) in ((24.8, 25.0), (26.0, 26.2)):
        L.box(0.0, 0, z0, 1.06, 1.12, z1, "brass", "tse", glow=True)
    for x in (2.6, 3.5):
        L.chevron(x, 25.5, 0.7, "lumen_blue", east=False)

    # ---- the concourse: terrazzo with brass joints every two cells; the departures board in its niche, the ticket booth, both hero props ----
    L.flat(1, 1, 13, H - 1, "terrazzo", 0.006)
    for x in range(1, 13, 2):
        for z in range(1, H - 1, 2):
            if (x // 2 + z // 2) % 2:
                L.flat(x, z, x + 2, z + 2, "terrazzo_b", 0.007)
    for x in range(3, 13, 2):
        L.flat(x - 0.025, 1, x + 0.025, H - 1, "brass", 0.009)
    for z in range(3, H - 1, 2):
        L.flat(1, z - 0.025, 13, z + 0.025, "brass", 0.009)
    L.box(3, 0, 1, 7, 2.2, 1.35, "s_wall", "ts", foot=0.3)                    # the niche's back, the board stands in front of it
    L.prop("model.prop.departures_board", 5.0, 1.5)
    L.prop("model.prop.ticket_booth", 9.5, 2.4)
    for (x, z, r) in ((4.0, 9.0, 1.6), (9.0, 14.0, 1.6), (5.5, 19.0, 1.6)):     # the light of the lamps under the roof, painted
        L.disc(x, z, r, "s_pool", 0.012, 14)

    # The ticket gates (x 13): a grey cabinet a cell with a green arrow, brass pillars at the ends of each run.
    for (z0, z1) in ((1, 11), (13, 17), (18, 23), (26, 29)):
        L.box(13.3, 0, z0, 13.7, 0.85, z1, "steel", "tsew", foot=0.25)
        for z in range(z0, z1):
            L.box(13.35, 0.85, z + 0.35, 13.65, 0.88, z + 0.65, "s_green", "t", glow=True)
        L.box(13.2, 0, z1 - 0.6, 13.8, 2.0, z1, "s_wall", "tsew", foot=0.3)
        L.box(13.18, 1.2, z1 - 0.62, 13.82, 1.32, z1 + 0.02, "brass", "tsew")

    # ---- the tracks and the platforms: ballast, sleepers and two rails on every track; white caps and the yellow strip on every platform edge ----
    for (a, b) in track_rows:
        x1 = 43 if a == 1 else W - 1
        L.flat(14, a, x1, b + 1, "ballast", 0.006)
        for x in range(14, x1):
            L.flat(x + 0.35, a + 0.15, x + 0.65, b + 0.85, "sleeper", 0.01)
        for z in (a + 0.55, b + 0.45):
            L.box(14, 0, z - 0.04, x1, 0.12, z + 0.04, "rail", "t")
        L.box(14, 0, a, x1, 0.15, a + 0.1, "ledge", "ts")                    # the platform's face above the bed: the bed reads as sunk
    for (x0, z0, x1, z1) in platforms:
        L.flat(x0, z0, x1, z1, "platform", 0.006)
        for (z, s) in ((z0, 1), (z1, -1)):
            L.flat(x0, min(z, z + s * 0.14), x1, max(z, z + s * 0.14), "edge_cap", 0.01)
            L.flat(x0, min(z + s * 0.35, z + s * 0.6), x1, max(z + s * 0.35, z + s * 0.6), "tactile", 0.01)
    L.flat(14, 20, 31, H - 1, "hall", 0.006)
    L.flat(21, 19, 24, 20, "platform", 0.006)
    for x in (21.4, 22.4, 23.4):                                             # the stairs down from platform C to the hall, painted
        L.flat(x, 19.1, x + 0.6, 19.9, "edge_cap", 0.012)
    for (x0, x1) in ((14, 21), (24, 31)):                                    # platform C's south rail, benches on it
        L.box(x0, 0, 19.4, x1, 0.75, 19.6, "brass", "tsew")
        for x in range(x0 + 1, x1 - 1, 3):
            L.box(x, 0, 19.1, x + 1.6, 0.42, 19.9, "s_bench", "tsew")
    L.prop("model.prop.parked_train_car", 21.0, 2.0)

    # ---- the depot fence (x 31): a low rail with hi-vis posts, open at its gates ----
    for (z0, z1) in ((3, 5), (6, 8), (10, 11), (13, 14), (16, 17), (18, 24), (26, 29)):
        L.box(31.45, 0.55, z0, 31.55, 0.65, z1, "steel_deep", "tsew")
        for z in range(z0, z1):
            L.box(31.4, 0, z + 0.4, 31.6, 0.8, z + 0.6, "hivis", "tsew")
    for (a, b) in track_rows[1:]:
        L.box(31.4, 0, a + 0.3, 31.6, 0.8, b + 0.7, "hivis", "tsew")

    # ---- the depot: bay lines, oil, the level crossing, the drums, the siding's buffer stop; the gantry and the crane, both hero props ----
    for x in range(34, W - 1, 3):
        L.flat(x - 0.05, 10, x + 0.05, 14, "sun", 0.01)
    L.flat(32, 20.95, W - 1, 21.05, "hivis", 0.01)
    for (x, z, r) in ((35.5, 12.0, 0.5), (43.2, 11.0, 0.4), (38.0, 18.0, 0.5), (44.0, 24.0, 0.45), (34.0, 5.0, 0.4)):
        L.stain(x, z, r)
    for (x, z, r) in ((39.0, 6.0, 0.5), (45.0, 13.0, 0.4), (36.5, 23.5, 0.55)):
        L.puddle(x, z, r)
    for (a, b) in track_rows[1:]:
        for i in range(4):
            L.flat(40.05, a + 0.05 + i * 0.5, 41.95, a + 0.45 + i * 0.5, "sleeper", 0.014)
    for (x, z) in ((33, 20), (34, 20), (45, 17), (45, 18)):
        L.cyl(x + 0.5, z + 0.5, 0.36, 0, 0.85, "rust" if (x + z) % 2 else "hivis", 8)
        L.disc(x + 0.5, z + 0.5, 0.36, "steel_deep", 0.851, 8)
    L.flat(36, 26, W - 1, 28, "ballast", 0.006)
    for x in range(36, W - 1):
        L.flat(x + 0.35, 26.15, x + 0.65, 27.85, "sleeper", 0.01)
    for z in (26.55, 27.45):
        L.box(36, 0, z - 0.04, W - 1, 0.12, z + 0.04, "rail", "t")
    L.box(35.1, 0, 26.1, 35.9, 0.8, 27.9, "s_red", "tsew", foot=0.25)
    L.hazard_south(35.1, 35.9, 27.9, 0.3, 0.6)
    L.box(43, 0, 1, W - 1, 0.6, 3, "rust", "tsew", foot=0.3)                 # the crane's foot
    L.prop("model.prop.signal_gantry", 38.0, 1.5)
    L.prop("model.prop.depot_crane", 45.0, 1.5)

    # ---- the landing inside the door: the welcome court with its blue border, the respawn's sun ----
    L.flat(1, 22, 7, 28, "court", 0.012)
    for (x0, z0, x1, z1) in ((1, 22, 7, 22.14), (1, 27.86, 7, 28), (1, 22, 1.14, 28), (6.86, 22, 7, 28)):
        L.flat(x0, z0, x1, z1, "lumen_blue", 0.016)
    L.sunburst(3.5, 24.5, 0.9, 0.02, "sun", "gold", 8)

    for cell in L.warps:
        L.warp_pad(cell)
    return L


import office_indoor    # noqa: E402  (after COLORS above: their plans use this file's colours too)
import office_outdoor   # noqa: E402

MAPS = (("basement", basement), ("station", station)) + office_outdoor.MAPS + office_indoor.MAPS

if __name__ == "__main__":
    for (key, build) in MAPS:
        if ONLY in ("", key):
            look = build()
            write_office(look.name, look)
    if ONLY not in ("",) + tuple(k for (k, _) in MAPS):
        sys.exit("unknown map '%s': %s" % (ONLY, ", ".join(k for (k, _) in MAPS)))
