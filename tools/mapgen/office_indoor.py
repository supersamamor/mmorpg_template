# The indoor maps of the game's theme in the look of D-1074 option B (T-1075 batches 3 and 4): Sinag Tower 12F (map.office_floor), Coffee Break
# (map.coffee_break), the After-Hours Floor (map.after_hours_floor), the Boardroom Floor (map.boardroom_floor) and, underground, the Dagsa Underpass
# (map.dagsa_underpass, the After-Hours Floor's plan mirrored), each a preset and a plan for look.py's writer.
#   python tools/mapgen/office_maps.py <repo root> <godot console exe> [office|coffee_break|after_hours|boardroom|dagsa]
# The plans carry the template's looks (office_floor.py, dungeons.py, takeover.py, which still write themes/default) over onto the committed grid with
# D-1074's per-map changes (maps.html). Those writers write their scenes when they run, so their plan parts (constants, the office floor's lists of boxes)
# are read with look.template_plan; walls, furniture and rooms are otherwise read from the grid. Nothing here changes collision, grids or minimaps.
# Every map here has no sky: a dark background in the map's tone, haze from 26 cells in it (the client moves it back in a boss room's camera zone), and
# cutaway tops on whatever blocks the line of sight, so thick walls read as dark masses and the rooms as lit floor.
import os
import re

from redress import COLORS, ROOT, mix
from look import DioramaLook, template_plan

COLORS.update({
    "screen": (0.62, 0.86, 1.0),
    "cap_warm": (0.78, 0.74, 0.68),
    # the office floor
    "o_wall": (0.80, 0.74, 0.66),
    "o_wall_deep": (0.55, 0.57, 0.62),
    # coffee break
    "c_wall": (0.72, 0.60, 0.50),
    "c_rug": (0.55, 0.36, 0.30),
    "c_rug_border": (0.86, 0.72, 0.52),
    "c_counter": (0.47, 0.33, 0.26),
    # the after-hours floor
    "a_wall": (0.43, 0.45, 0.58),
    "a_rug_blue": (0.33, 0.39, 0.56),
    "a_rug_violet": (0.43, 0.36, 0.55),
    "a_rug_border": (0.64, 0.60, 0.70),
    "a_wood": (0.36, 0.25, 0.19),
    "a_coral": (0.93, 0.52, 0.47),
    "a_desk": (0.42, 0.37, 0.36),
    # the boardroom floor
    "k_wall": (0.42, 0.46, 0.58),
    "k_rug": (0.18, 0.23, 0.38),
    "k_gold": (0.80, 0.65, 0.30),
    "k_table": (0.20, 0.25, 0.40),
    "k_west": mix("lumen_blue", "cream", 0.35),
    "k_east": mix("amber", "cream", 0.35),
    # the underpass
    "u_wall": (0.52, 0.47, 0.42),
    "u_lane": (0.80, 0.66, 0.30),
    "u_lamp": (1.0, 0.70, 0.35),
    "u_oil": (0.20, 0.19, 0.19),
    "u_works": (0.50, 0.46, 0.42),
})

PRESETS = {
    # Indoor, no sky (D-1074 "Sinag Tower 12F"): a plum-grey background, warm light, carpet tiles a cell each with a soft joint, plum cutaway tops at 0.75.
    "office_floor": {
        "background": "#332b38",
        "key": ("#fff2db", 1.0),
        "ambient": ("#faebdb", 0.55),
        "haze": ("#332b38", 26, 52),
        "ground": {"pattern": "tiles", "tone_a": "#cbc6b9", "tone_b": "#c5c0b3", "tile": 1, "joint": "#b4aea1", "joint_width": 0.03,
                   "joint_mix": 0.6, "bevel": 0.04, "grain": 0.04},
        "wear": 0.15,
        "contact": 0.4,
        "cutaway": ("#4c4054", 0.75),
        "rim": "#e8dccd",
    },
    # Indoor, no sky (D-1074 "Coffee Break"): a dark warm background, warm light, a wood-plank pantry floor of half-cell planks, espresso cutaway tops at 0.85.
    "coffee_break": {
        "background": "#2b1f1f",
        "key": ("#ffe6bd", 1.0),
        "ambient": ("#ffe0c2", 0.55),
        "haze": ("#2b1f1f", 26, 52),
        "ground": {"pattern": "planks", "tone_a": "#b08a68", "tone_b": "#a68161", "tile": 0.5, "joint": "#91704f", "joint_width": 0.025, "joint_mix": 0.55,
                   "bevel": 0.05, "grain": 0.05},
        "wear": 0.15,
        "contact": 0.45,
        "cutaway": ("#4c332e", 0.85),
        "rim": "#e6c9a3",
    },
    # Indoor, night (D-1074 "After-Hours Floor"): a navy background, a dim warm key light and a cool blue ambient, carpet speckle, navy cutaway tops at 0.85.
    "after_hours_floor": {
        "background": "#141429",
        "key": ("#ffd6a3", 0.8),
        "ambient": ("#99a8fa", 0.7),
        "haze": ("#141429", 26, 52),
        "ground": {"pattern": "carpet", "tone_a": "#8d8ba0", "tone_b": "#878599", "tile": 1, "joint": "#7a788c", "joint_width": 0.02, "joint_mix": 0.35,
                   "bevel": 0.02, "grain": 0.1},
        "wear": 0.15,
        "contact": 0.45,
        "cutaway": ("#292947", 0.85),
        "rim": "#b9bde6",
    },
    # Indoor, no sky (D-1074 "The Boardroom Floor"): a navy background, cool white light, polished stone slabs of 2 x 2, navy cutaway partitions at 0.85.
    "boardroom_floor": {
        "background": "#1a1f30",
        "key": ("#faf7ff", 1.0),
        "ambient": ("#d6e0ff", 0.6),
        "haze": ("#1a1f30", 26, 52),
        "ground": {"pattern": "slabs", "tone_a": "#b7bac2", "tone_b": "#afb2ba", "tile": 2, "joint": "#9b9ea7", "joint_width": 0.03, "joint_mix": 0.65,
                   "bevel": 0.06, "grain": 0.02},
        "wear": 0.12,
        "contact": 0.4,
        "cutaway": ("#242b47", 0.85),
        "rim": "#dfe5f5",
    },
    # Underground (D-1074 "Dagsa Underpass"): sodium lamps, a near-black background, warm orange-brown light, asphalt with grain, dark brown cutaway tops.
    "dagsa_underpass": {
        "background": "#141214",
        "key": ("#ffdba8", 0.85),
        "ambient": ("#ffcc94", 0.58),
        "haze": ("#141214", 26, 52),
        "ground": {"pattern": "asphalt", "tone_a": "#6c6866", "tone_b": "#6c6866", "tile": 1, "joint": "#6c6866", "bevel": 0.0, "grain": 0.1},
        "wear": 0.22,
        "contact": 0.45,
        "cutaway": ("#332926", 0.85),
        "rim": "#d9b48a",
    },
}


# ================================================================ shared ================================================================
def grid_walls(L, tone, height, kit=(), sills=True):
    """Every run of wall cells (the grid's blocks-the-line-of-sight cells) as one block, `height(x0, y0, x1, y1)` high: its sides darker toward the floor, a
    light cap lip, and on each face toward walkable floor the foot band, pilasters and (on a wall 0.9 or higher) accent panels in the `kit` colours."""
    for (x0, y0, x1, y1) in L.cell_runs(lambda x, y: L.blocks_los[y][x]):
        h = height(x0, y0, x1, y1)
        sides = [s for (s, cells) in (("s", [(x, y1 + 1) for x in range(x0, x1 + 1)]), ("e", [(x1 + 1, y) for y in range(y0, y1 + 1)]),
                                      ("w", [(x0 - 1, y) for y in range(y0, y1 + 1)])) if any(not L.blocked(*c) for c in cells)]
        faces = "ts" + "".join(s for s in sides if s != "s")
        L.box(x0, 0, y0, x1 + 1, h, y1 + 1, tone, faces, foot=0.3)
        L.trim(x0, y0, x1 + 1, y1 + 1, h, tone, faces)
        for s in sides:
            L.trim(x0, y0, x1 + 1, y1 + 1, h, tone, faces, side=s, kit=kit, cap=None)


def furniture_runs(L):
    """The grid's low blocked cells (furniture), as rectangles."""
    return L.cell_runs(lambda x, y: not L.walkable[y][x] and not L.blocks_los[y][x])


def bosses(L):
    """The boss spawns (a respawn longer than an instance lives, dungeons.py BOSS_SECONDS) with the monster's body (hit_radius, content/monsters)."""
    out = []
    for s in L.spawns:
        if s["respawn_seconds"] >= 7200:
            text = open(os.path.join(ROOT, "content", "monsters", s["monster_id"].split(".", 1)[1] + ".yaml"), encoding="utf-8").read()
            found = re.search(r"(?m)^hit_radius:\s*(\d+)", text)
            radius = int(found.group(1)) if found else 0
            a = s["area"]
            out.append((a["x"], a["y"], a["w"], a["h"], radius))
    return out


def safe_court(L):
    """Each safe zone as the warm court with a blue border (every map's sign for safe)."""
    for (sx, sy, sw, sh) in L.zone_areas("safe"):
        L.flat(sx, sy, sx + sw, sy + sh, "court", 0.012)
        for (x0, z0, x1, z1) in ((sx, sy, sx + sw, sy + 0.14), (sx, sy + sh - 0.14, sx + sw, sy + sh), (sx, sy, sx + 0.14, sy + sh), (sx + sw - 0.14, sy, sx + sw, sy + sh)):
            L.flat(x0, z0, x1, z1, "lumen_blue", 0.016)


def scatter(L, seed, count, test):
    """`count` walkable cells picked from the grid by a fixed hash (stains, puddles), each passing test(x, y)."""
    cells = [(x, y) for y in range(L.h) for x in range(L.w) if L.walkable[y][x] and test(x, y)]
    cells.sort(key=lambda c: ((c[0] * 73856093) ^ (c[1] * 19349663) ^ (seed * 83492791)) & 0xFFFFFF)
    return cells[:count]


# ================================================================ Sinag Tower 12F ================================================================
def office_floor():
    """office_floor.py's look (T-1032 and after) in the look of D-1074: carpet tiles under department carpets that keep their colour with the tile joint and
    wear; desks with monitors, mugs and paper; walls with pilasters and pin boards in each department's colour, plum cutaway tops; warm light and a plum-grey
    background. The water dispenser (H8), copier (H9), ferns (H10) and vending machine (H11) are batch 5's."""
    T = template_plan("office_floor.py", "# ---- the look: one mesh ----", "office_floor")
    L = DioramaLook("office_floor", PRESETS["office_floor"])
    colors = T["colors"]

    def c(name):
        return colors[name] if name in colors else name

    # The carpets: each department's colour, a little paler than the template's zoning blocks, with the tile joint and the floor's wear.
    for (name, x0, y0, x1, y1, m, lift) in T["planes"]:
        if name.endswith("Mat"):
            continue                                                         # the doors' mats: the warp pads below
        tone = mix(c(m), (0.80, 0.79, 0.74), 0.25) if name.endswith("Carpet") else c(m)
        L.flat(x0, y0, x1 + 1, y1 + 1, tone, lift)
        if name.endswith("Carpet"):
            L.joints(x0, y0, x1 + 1, y1 + 1, 1, tuple(v * 0.9 for v in tone), lift + 0.002, 0.025)

    # The walls: the outer ones and the department sides with trims toward the floor; pin boards and cabinets in each department's colour on the north wall.
    walls = {w[0]: w for w in T["walls"]}
    north_kit = ((0, 9, "mint"), (9, 21, "rose"), (21, 26, "gold"), (26, 34, "steel"), (34, 48, "teal"))
    signs = ((3.9, 5.6), (13.4, 17.6), (22.1, 25.9), (29.9, 31.1), (45.9, 47.1), (6, 9), (10, 13), (37, 46))   # signs, doors and what stands against the wall
    _, x0, y0, x1, y1, h, m = walls["North"]
    L.box(x0, 0, y0, x1 + 1, h, y1 + 1, "o_wall", "ts", foot=0.3)
    L.trim(x0, y0, x1 + 1, y1 + 1, h, "o_wall", "ts")
    for (a, b, tone) in north_kit:
        L.trim(a, y0, b, y1 + 1, h, "o_wall", "ts", side="s", kit=(tone,), skip=signs, cap=None)
    for (name, side, kit) in (("West", "e", ("amber", "lumen_blue")), ("East", "w", ("teal", "leaf")), ("ClinicSide", "e", ("rose",)), ("HrSide", "e", ("gold",)),
                              ("ServerSide", "w", ("steel",)), ("FinanceCabinets", "e", ("amber",))):
        _, x0, y0, x1, y1, h, m = walls[name]
        L.wall(x0, y0, x1 + 1, y1 + 1, h, "o_wall_deep" if m == "steel_deep" else "o_wall", "tse" if side == "e" else "tsw", side=side, kit=kit)
    for name in ("ClinicSide", "HrSide"):                                   # their west faces, toward the clinic and HR
        _, x0, y0, x1, y1, h, m = walls[name]
        L.trim(x0, y0, x1 + 1, y1 + 1, h, "o_wall", "tsw", side="w", kit=(), cap=None)
    _, x0, y0, x1, y1, h, m = walls["SouthSill"]
    L.box(x0, 0, y0, x1 + 1, h, y1 + 1, c(m), "ts", foot=0.2)
    for (name, x0, y0, x1, y1, h, m) in T["walls"]:
        if name in ("MedicineCabinet", "HrShelf", "ServerRacks", "PantryFridge"):
            L.box(x0, 0, y0, x1 + 1, h, y1 + 1, c(m), "tsew", foot=0.25)
    for x in range(37, 46):                                                 # the server racks' lights
        L.box(x + 0.2, 0.9, 2.0, x + 0.5, 0.98, 2.02, "rack_led" if x % 3 else "amber", "s", glow=True)

    # Glass panes (meeting rooms) on low sills; desks, counters and the pods, with what lies on them.
    for (name, x0, y0, x1, y1, h, m) in T["glass"]:
        L.box(x0, 0, y0, x1 + 1, 0.3, y1 + 1, "o_wall_deep", "tsew", foot=0.2)
        L.box(x0 + 0.1, 0.3, y0 + 0.1, x1 + 0.9, h, y1 + 0.9, "glass", "tsew")
    for (name, x0, y0, x1, y1, h, m) in T["furniture"]:
        L.box(x0 + 0.04, 0, y0 + 0.04, x1 + 0.96, h, y1 + 0.96, c(m), "tsew", foot=0.25)
        if name.endswith("Pod"):
            for (a, b, za, zb) in ((x0, x0 + 3, y0, y0 + 1), (x0 + 3, x1 + 1, y0, y0 + 1), (x0, x0 + 3, y0 + 2.1, y0 + 3), (x0 + 3.1, x1 + 1, y0 + 2.1, y0 + 3)):
                L.desk_clutter(a + 0.1, za + 0.05, b - 0.1, zb, h, int(a))
        elif name.startswith(("FinanceDesk", "PmoDesk", "ReceptionCounter")):
            L.desk_clutter(x0 + 0.1, y0 + 0.05, x1 + 0.9, y1 + 1, h, x0)
    for (name, cx, cy, cz, sx, sy, sz, m) in T["deco_boxes"]:
        if name in ("ClinicCrossV", "ClinicCrossH"):
            m = "leaf"                                                       # the clinic's sign: a green cross, not the protected red emblem
        if name in ("AfterHoursDoor", "CoffeeBreakDoor", "FireExitDoor"):
            m = "navy" if name != "FireExitDoor" else "leaf"
        x0, x1, z0, z1 = cx - sx / 2, cx + sx / 2, cz - sz / 2, cz + sz / 2
        if 1.0 <= z0 and z1 < 1.2:                                          # on the north wall's face: pressed a quarter flatter, inside the facade skin
            z0, z1 = 1.0 + (z0 - 1.0) * 0.75, 1.0 + (z1 - 1.0) * 0.75
        if x0 > 46.8 and x1 <= 47.0:                                        # on the east wall's face
            x0, x1 = 47.0 - (47.0 - x0) * 0.75, 47.0 - (47.0 - x1) * 0.75
        L.box(x0, cy - sy / 2, z0, x1, cy + sy / 2, z1, c(m), "tsew")
    for (name, cx, cy) in T["tables"]:
        L.cyl(cx, cy, 0.9, 0, 0.6, "leather", 12)
        L.disc(cx, cy, 0.25, "white", 0.602, 6)

    for cell in L.warps:
        L.warp_pad(cell)
    return L


# ================================================================ the dungeons' look ================================================================
def dungeon(name, preset, wall_tone, rug_tones, rooms, entry_rug, kit, dress):
    """dungeons.py's look in the look of D-1074: walls from the grid (the north wall tall, the others low) with trims and cutaway tops, a bordered rug in each
    room, the safe court, a mark where each boss stands (its body), the furniture, then the map's own dressing."""
    L = DioramaLook(name, preset)
    grid_walls(L, wall_tone, lambda x0, y0, x1, y1: 1.8 if y0 == 0 else 0.6, kit)
    for i, r in enumerate(rooms):
        if (r[2] - r[0] + 1) * (r[3] - r[1] + 1) > 8:
            L.rug(r[0] + 0.3, r[1] + 0.3, r[2] + 0.7, r[3] + 0.7, rug_tones[i % len(rug_tones)], rug_tones[-1] if len(rug_tones) > 2 else "cap_warm", 0.008, 0.14)
    safe_court(L)
    if entry_rug:
        (sx, sy, sw, sh) = L.zone_areas("safe")[0]
        L.rug(sx + 0.8, sy + 0.8, sx + sw - 0.8, sy + sh - 0.8, entry_rug[0], entry_rug[1], 0.014, 0.1)
    for (x, y, w, h, r) in bosses(L):
        L.rug(x - r - 0.4, y - r - 0.4, x + w + r + 0.4, y + h + r + 0.4, rug_tones[0], "amber", 0.014, 0.15)
    dress(L)
    for cell in L.warps:
        L.warp_pad(cell)
    return L


def coffee_break():
    """The duo trial's back rooms (dungeons.py coffee_break) in the look of D-1074: espresso cutaway tops so the south wall is a thin frame, plank floor, mint
    service panels on pilastered walls, a rug in the entry room. The espresso counter (H12) and the fridge (H13) are batch 5's."""
    rooms = [(1, 1, 4, 4), (5, 2, 5, 3), (6, 1, 14, 5), (11, 6, 13, 6), (1, 7, 14, 10)]

    def dress(L):
        for (x0, y0, x1, y1) in furniture_runs(L):
            L.box(x0 + 0.06, 0, y0 + 0.06, x1 + 0.94, 0.55, y1 + 0.94, "c_counter" if y0 < 5 else "leather", "tsew", foot=0.25)
            if y0 < 5:                                                       # the counter: its mint top, cups on it
                L.flat(x0 + 0.1, y0 + 0.1, x1 + 0.9, y1 + 0.9, "mint", 0.556)
                for x in range(x0, x1 + 1, 2):
                    L.cyl(x + 0.5, y0 + 0.5, 0.07, 0.556, 0.68, "cream", 5)
            else:
                L.flat(x0 + 0.3, y0 + 0.3, x1 + 0.7, y1 + 0.7, "bark", 0.556)
        for (x, y) in scatter(L, 3, 6, lambda x, y: y >= 2):
            L.stain(x + 0.5, y + 0.5, 0.3, "coffee")

    return dungeon("coffee_break", PRESETS["coffee_break"], "c_wall", ("c_rug", "c_rug", "c_rug_border"), rooms, ("c_rug", "c_rug_border"), ("mint", "teal"), dress)


def after_hours():
    """The After-Hours Floor (dungeons.py after_hours) in the look of D-1074: night, navy cutaway tops on the thick walls, a bordered rug per room in muted
    blue and violet, carpet speckle, pilasters with dark-wood and coral panels; monitors still glowing on the dark desks. The dark cubicles (H14), the executive
    desk (H15), the water dispenser and copier (H8, H9) are batch 5's."""
    D = template_plan("dungeons.py", "def build(")
    strips = {(20, 1): "mint", (24, 18): "leather", (15, 14): "lumen_blue", (29, 27): "gold"}

    def dress(L):
        for (x0, y0, x1, y1) in furniture_runs(L):
            L.box(x0 + 0.08, 0, y0 + 0.08, x1 + 0.92, 0.55, y1 + 0.92, "a_desk", "tsew", foot=0.25)
            if (x0, y0) in strips:
                L.flat(x0 + 0.3, y0 + 0.3, x1 + 0.7, y1 + 0.7, strips[(x0, y0)], 0.556)
            else:
                L.desk_clutter(x0 + 0.1, y0 + 0.1, x1 + 0.9, y1 + 0.9, 0.55, x0)

    return dungeon("after_hours_floor", PRESETS["after_hours_floor"], "a_wall", ("a_rug_blue", "a_rug_violet", "a_rug_border"), D["ROOMS"], None,
                   ("a_wood", "a_coral"), dress)


def dagsa():
    """The Dagsa Underpass (dungeons.py underpass, the floor's plan mirrored) in the look of D-1074: sodium lamps, glowing lamp strips along the north walls,
    asphalt with puddles and oil, lane lines, hazard stripes and cones at the works, dark brown cutaway tops. The roadworks barriers (H16) and the Bureau
    counter (H17) are batch 5's."""
    D = template_plan("dungeons.py", "def build(")
    rooms = [D["mirror_rect"](r) for r in D["ROOMS"]]

    def dress(L):
        for (x0, y0, x1, y1) in L.cell_runs(lambda x, y: L.blocks_los[y][x] and y < L.h - 1 and L.walkable[y + 1][x]):
            if x1 - x0 >= 3:                                                 # a lamp strip on each north wall's face, a segment of three cells in four
                for a in range(x0, x1 - 1, 4):
                    L.lamp_strip(a + 0.4, min(a + 2.6, x1 + 0.6), y1 + 1, 1.25 if y0 == 0 else 0.42, "u_lamp", blink=(a // 4) % 5 == 2)
        for (x0, y0, x1, y1) in ((7, 6, 17, 6), (19, 6, 30, 6), (20, 19, 30, 19), (1, 32, 30, 32)):
            r = D["mirror_rect"]((x0, y0, x1, y1))                           # the lane line down the middle of each long room
            x = r[0] + 0.5
            while x < r[2]:
                L.flat(x, r[1] + 0.46, min(x + 1.2, r[2] + 1), r[1] + 0.54, "u_lane", 0.012)
                x += 2.4
        for (x0, y0, x1, y1) in furniture_runs(L):                          # the works: a low striped barrier on their cells, a cone at each end
            L.box(x0 + 0.08, 0, y0 + 0.08, x1 + 0.92, 0.5, y1 + 0.92, "u_works", "tsew", foot=0.3)
            L.hazard_south(x0 + 0.08, x1 + 0.92, y1 + 0.92, 0.1, 0.45)
            L.cone(x0 + 0.3, y0 + 0.3, 0.42)
            L.cone(x1 + 0.7, y0 + 0.3, 0.42)
        for (x, y) in scatter(L, 11, 9, lambda x, y: True):
            L.stain(x + 0.5, y + 0.5, 0.35, "u_oil")
        for (x, y) in scatter(L, 29, 7, lambda x, y: True):
            L.puddle(x + 0.5, y + 0.5, 0.42)

    return dungeon("dagsa_underpass", PRESETS["dagsa_underpass"], "u_wall", ("asphalt", "asphalt_deep"), rooms, None, ("sun", "amber"), dress)


# ================================================================ The Boardroom Floor ================================================================
def boardroom():
    """The guild war's floor (takeover.py) in the look of D-1074: polished stone, cool white light, navy cutaway partitions with a light rim, a navy rug with a
    gold border across the middle (neutral to both teams), each base's tint and a thin trim in its team's colour on the wall beside it, the two tables in navy
    with gold edging. The boardroom tables (H18) and ferns (H10) are batch 5's: a fern beside a partition needs a blocked cell there."""
    L = DioramaLook("boardroom_floor", PRESETS["boardroom_floor"])
    grid_walls(L, "k_wall", lambda x0, y0, x1, y1: 1.8 if y0 == 0 else 0.6, ("k_gold", "steel"))
    L.rug(11.4, 9.2, 24.6, 12.8, "k_rug", "k_gold", 0.008, 0.14)
    for z in (1, 19):
        L.rug(11.4, z + 0.2, 24.6, z + 1.8, "k_rug", "k_gold", 0.008, 0.1)
    for team in L.zones:
        if team["kind"] != "team_base":
            continue
        a = team["area"]
        tone = "k_west" if team["team"] == 1 else "k_east"
        L.flat(a["x"], a["y"], a["x"] + a["w"], a["y"] + a["h"], tone, 0.012)
        if a["x"] <= 1:
            L.box(1.0, 0.08, a["y"], 1.03, 0.5, a["y"] + a["h"], tone, "e")
        else:
            L.box(L.w - 1.03, 0.08, a["y"], L.w - 1.0, 0.5, a["y"] + a["h"], tone, "w")
    for (x0, y0, x1, y1) in furniture_runs(L):
        L.box(x0 + 0.08, 0, y0 + 0.08, x1 + 0.92, 0.55, y1 + 0.92, "k_table", "tsew", foot=0.25)
        L.box(x0 + 0.06, 0.5, y0 + 0.06, x1 + 0.94, 0.56, y1 + 0.94, "k_gold", "tsew")
        L.flat(x0 + 0.14, y0 + 0.14, x1 + 0.86, y1 + 0.86, "k_table", 0.562)
    return L


MAPS = (("office", office_floor), ("coffee_break", coffee_break), ("after_hours", after_hours), ("boardroom", boardroom), ("dagsa", dagsa))
