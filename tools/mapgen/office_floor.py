# Writes the office floor's two scenes (T-1032): themes/default/maps/office_floor.tscn (collision and look) and office_floor.authoring.tscn (size, markers).
#   python tools/mapgen/office_floor.py <repo root> <godot console exe>      then: .\client\export-maps.ps1 -Map office_floor
# The plan below is the source: boxes on cells, with a height and a palette colour. Each blocking box becomes a CollisionShape3D of one of three bodies
# (walls block line of sight too, glass and furniture do not), exactly as the hand-written maps have them, so the map export bakes the grid from them.
# What is seen is not one MeshInstance3D per box, as on those maps, but ONE mesh for everything (walls, furniture, carpets, signs), with the colours as
# vertex colours: a furnished floor of about 75 pieces is then one draw call instead of up to 20 in view (ARCHITECTURE §9; measured in T-1032). The
# mesh is built by merge_look.gd in a headless Godot and pasted into the scene as a text sub-resource. A change to the look alone needs no new export
# (docs/MAP_AUTHORING.md); a change to a blocking box does.
# The camera looks north at a 50 degree pitch (ARCHITECTURE §7.2): anything h high hides 0.84 h cells north of it, so nothing tall stands south of a
# walkable cell, the south wall is a sill, and every NPC faces south.
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
from collections import deque

W, H = 48, 36
ROOT, GODOT = sys.argv[1], sys.argv[2]

# themes/default/palette.json, by name.
PAL = {
    "cream": "#efe3c8", "steel": "#a9b3bf", "steel_deep": "#7d8896", "lumen_blue": "#2f6fa8", "navy": "#3e4a5c", "violet": "#6a4a9c", "teal": "#2b8a8f",
    "gold": "#d4a843", "leaf": "#7fbf5a", "sun": "#f2c94c", "amber": "#e0913a", "berry": "#c8506a", "rose": "#ef9aa8", "sky": "#78b8e8", "lilac": "#a98bd8",
    "bark": "#7a5536", "mint": "#7fd8b0", "leather": "#8a5a33", "hair_ash": "#c9b79a",
}


def rgb(name):
    h = PAL[name].lstrip("#")
    return tuple(int(h[i:i + 2], 16) / 255 for i in (0, 2, 4))


def mix(a, b, t):
    return tuple(a[i] * (1 - t) + b[i] * t for i in range(3))


FLOOR = (0.80, 0.79, 0.74)   # the ground's tile, between its two checker colours
colors = {name: rgb(name) for name in PAL}   # sRGB
colors["glass"] = (0.58, 0.78, 0.92)
colors["white"] = (0.86, 0.89, 0.9)
colors["wall"] = mix(rgb("cream"), rgb("bark"), 0.3)


def pale(name):
    """A team's colour as a carpet: mostly the floor's own."""
    colors[name + "_floor"] = mix(FLOOR, rgb(name), 0.42)
    return name + "_floor"


# ---- the plan: cells are inclusive ranges ----
walls, glass, furniture, tables, deco_boxes, planes = [], [], [], [], [], []


def wall(name, x0, y0, x1, y1, h, m):
    walls.append((name, x0, y0, x1, y1, h, m))


def pane(name, x0, y0, x1, y1, h=0.9):
    glass.append((name, x0, y0, x1, y1, h, "glass"))


def desk(name, x0, y0, x1, y1, h, m):
    furniture.append((name, x0, y0, x1, y1, h, m))


def carpet(name, x0, y0, x1, y1, m, lift=0.01):
    planes.append((name, x0, y0, x1, y1, m, lift))


def box(name, cx, cy, cz, sx, sy, sz, m):
    deco_boxes.append((name, cx, cy, cz, sx, sy, sz, m))


# Outer walls: the north one is tall (a backdrop that hides nothing), the south one a low sill so the camera, which looks north, sees the last row.
wall("North", 0, 0, 47, 0, 1.6, "wall")
wall("West", 0, 1, 0, 35, 1.0, "steel_deep")
wall("East", 47, 1, 47, 35, 1.0, "steel_deep")
wall("SouthSill", 1, 35, 46, 35, 0.4, "glass")

# North band (y 1..7): clinic, HR office, PMO at the head of the spine, meeting room A, the server corner.
wall("ClinicSide", 9, 1, 9, 5, 1.2, "steel")
wall("HrSide", 21, 1, 21, 5, 1.2, "steel")
wall("ServerSide", 34, 1, 34, 6, 1.2, "steel")
wall("MedicineCabinet", 6, 1, 8, 1, 1.4, "white")
wall("HrShelf", 10, 1, 12, 1, 1.4, "leather")
wall("ServerRacks", 37, 1, 45, 1, 1.6, "navy")
desk("ClinicBedA", 1, 1, 1, 2, 0.45, "white")
desk("ClinicBedB", 3, 1, 3, 2, 0.45, "white")
desk("ClinicCounter", 3, 5, 6, 5, 0.7, "mint")
desk("HrCounter", 13, 4, 17, 4, 0.7, "rose")
desk("HrSofa", 18, 1, 20, 1, 0.5, "berry")
desk("PmoDesk", 22, 1, 25, 1, 0.7, "gold")
desk("ItAssetCounter", 43, 5, 45, 5, 0.7, "steel")
pane("MeetingAWest", 26, 1, 26, 6)
pane("MeetingASouthW", 27, 6, 29, 6, 0.6)
pane("MeetingASouthE", 31, 6, 33, 6, 0.6)
desk("MeetingATable", 29, 3, 31, 3, 0.6, "leather")

# Middle band: four cubicle pods (y 12..15); each team lead stands in front of its pod, on the edge of the south aisle.
PODS = [("Sales", 3, "berry"), ("Qa", 13, "lilac"), ("Dev", 29, "violet"), ("Analyst", 39, "sky")]
for name, x, color in PODS:
    desk(name + "Pod", x, 12, x + 5, 15, 0.7, "hair_ash")
    box(name + "PartitionEw", x + 3, 0.95, 14, 6, 0.5, 0.16, color)
    box(name + "PartitionNs", x + 3, 0.95, 14, 0.16, 0.5, 4, color)
    carpet(name + "Carpet", x - 1, 11, x + 6, 16, pale(color))

# South band (y 21..34): finance (south-west), procurement, the lobby with reception and the lift, meeting room B, the pantry (south-east).
wall("FinanceCabinets", 1, 22, 1, 33, 1.2, "steel_deep")
desk("FinanceCounter", 3, 26, 11, 26, 0.7, "amber")
desk("FinanceDeskA", 3, 22, 5, 22, 0.7, "hair_ash")
desk("FinanceDeskB", 8, 22, 10, 22, 0.7, "hair_ash")
desk("SupplyPallet", 14, 22, 18, 23, 0.7, "bark")
box("SupplyCrates", 15, 0.95, 23, 2, 0.5, 1.6, "leather")
box("SupplyCrate", 17.5, 0.9, 22.6, 0.9, 0.4, 0.9, "hair_ash")
desk("ReceptionCounter", 18, 29, 20, 29, 0.7, "lumen_blue")
pane("MeetingBNorthW", 28, 22, 30, 22)
pane("MeetingBNorthE", 32, 22, 34, 22)
pane("MeetingBWest", 28, 23, 28, 28)
pane("MeetingBEast", 34, 23, 34, 28)
pane("MeetingBSouth", 28, 29, 34, 29, 0.5)
desk("MeetingBTable", 30, 25, 32, 26, 0.6, "leather")
desk("PantryCounter", 46, 23, 46, 30, 0.8, "hair_ash")
wall("PantryFridge", 46, 22, 46, 22, 1.6, "white")
tables += [("PantryTableA", 39, 25), ("PantryTableB", 42, 29), ("PantryTableC", 38, 32)]   # centred on a cell corner: radius 0.9 covers the four cells around it

carpet("ClinicCarpet", 1, 1, 8, 7, pale("mint"))
carpet("HrCarpet", 10, 1, 20, 7, pale("rose"))
carpet("PmoCarpet", 22, 2, 25, 7, pale("gold"))
carpet("MeetingACarpet", 27, 1, 33, 5, pale("steel"))
carpet("ServerCarpet", 35, 1, 46, 7, pale("teal"))
carpet("FinanceCarpet", 1, 21, 12, 34, pale("amber"))
carpet("SupplyCarpet", 13, 21, 19, 25, pale("bark"))
carpet("LobbyCarpet", 17, 27, 26, 34, pale("lumen_blue"))
carpet("MeetingBCarpet", 29, 23, 33, 28, pale("steel"))
carpet("PantryCarpet", 36, 21, 46, 34, pale("leaf"))
carpet("LiftFloor", 22, 33, 25, 34, "steel", 0.015)
carpet("TimeClockSpot", 21, 29, 21, 29, "sun", 0.02)
# T-1017: the turnstile lane, painted on the floor where the checkpoint zone is (look only: nobody is stopped by it).
carpet("TurnstileLane", 22, 30, 27, 30, "amber", 0.02)
# The Bundy clock (T-1016): a small box on the east end of the reception counter, beside the spot where its timekeeper stands. Look only: the counter blocks the cell already.
box("BundyClock", 20.72, 0.92, 29.5, 0.4, 0.44, 0.5, "navy")
box("BundyClockFace", 20.72, 0.98, 29.76, 0.26, 0.22, 0.04, "sun")
box("BundyClockSlot", 20.72, 1.15, 29.5, 0.24, 0.03, 0.12, "white")

# Signs on the north wall (its south face is at z = 1), low enough to be on screen from the north aisle and above the furniture in front of them.
box("ClinicSign", 4.75, 1.0, 1.04, 1.5, 0.9, 0.08, "white")
box("ClinicCrossV", 4.75, 1.0, 1.09, 0.22, 0.7, 0.06, "berry")
box("ClinicCrossH", 4.75, 1.0, 1.09, 0.7, 0.22, 0.06, "berry")
box("HrSign", 15.5, 0.95, 1.04, 4.0, 0.6, 0.08, "rose")
box("PmoBoard", 24, 1.12, 1.04, 3.6, 0.8, 0.08, "white")
box("PmoBarA", 23.2, 1.34, 1.09, 1.4, 0.14, 0.06, "gold")
box("PmoBarB", 24.1, 1.12, 1.09, 1.8, 0.14, 0.06, "berry")
box("PmoBarC", 24.8, 0.9, 1.09, 1.2, 0.14, 0.06, "teal")
# T-1020: the back door of meeting room A, on the north wall behind the table: the way into the After-Hours Floor, a party dungeon. A dark door with a
# sun-yellow handle, and the warp's colour on the cell in front of it. Look only: the cell is a warp in the grid (DUNGEON_DOOR below).
box("AfterHoursDoor", 30.5, 0.7, 1.04, 0.9, 1.4, 0.08, "navy")
box("AfterHoursHandle", 30.82, 0.7, 1.09, 0.08, 0.16, 0.04, "sun")
carpet("AfterHoursMat", 30, 1, 30, 1, "violet", 0.02)
# T-1021: the pantry's service door, on the east wall south of the counter: the way into Coffee Break, the duo trial. The same dark door and warp colour.
box("CoffeeBreakDoor", 46.96, 0.7, 32.5, 0.08, 1.4, 0.9, "navy")
box("CoffeeBreakHandle", 46.91, 0.7, 32.18, 0.04, 0.16, 0.08, "sun")
carpet("CoffeeBreakMat", 46, 32, 46, 32, "violet", 0.02)
# T-1065: the fire exit in the server corner's north-east nook, beside the racks: the stairs up to the roof (Sinag Tower Rooftop, the hunting map for levels
# 22 to 35). A green door with a white bar, and the warp's colour on the cell in front of it. Look only: the cell is a warp in the grid (FIRE_DOOR below).
box("FireExitDoor", 46.5, 0.7, 1.04, 0.9, 1.4, 0.08, "leaf")
box("FireExitBar", 46.5, 0.62, 1.09, 0.6, 0.08, 0.04, "white")
box("FireExitSign", 46.5, 1.5, 1.04, 0.6, 0.18, 0.06, "leaf")
carpet("FireExitMat", 46, 1, 46, 1, "violet", 0.02)

NPCS = [   # id, x, y, facing
    ("npc.receptionist", 20, 28, "s"),
    ("npc.clinic_nurse", 4, 4, "s"),
    ("npc.hr_officer", 15, 3, "s"),
    ("npc.pmo_lead", 23, 3, "s"),
    ("npc.network_lead", 41, 3, "s"),
    ("npc.sales_lead", 5, 16, "s"),
    ("npc.qa_lead", 15, 16, "s"),
    ("npc.dev_lead", 31, 16, "s"),
    ("npc.analyst_lead", 41, 16, "s"),
    ("npc.finance_lead", 4, 25, "s"),
    ("npc.payables_lead", 7, 25, "s"),
    ("npc.billing_lead", 10, 25, "s"),
    ("npc.procurement_lead", 16, 24, "s"),
    ("npc.timekeeper", 21, 29, "s"),   # T-1016: at the Bundy clock, on the cell T-1032 kept for it
    ("npc.gatekeeper", 26, 29, "s"),   # T-1017: the turnstile guard, behind the checkpoint lane in front of the lift, east of the main aisle (x 22..25), which stays free
]
# T-1017: the checkpoint zone (x, y, w, h, dialogue, npc): the lane between the lift lobby and the floor. Whoever walks into it gets the guard's dialogue, once per entry.
CHECKPOINT = (22, 30, 6, 1, "dialogue.gatekeeper_check", "npc.gatekeeper")
WARPS = [(23, 34), (24, 34)]
PLAZA = ("map.starter_meadow", 3, 10)
ARRIVAL = (24, 31)
DUNGEON_DOOR = (30, 1)                           # T-1020: at the back of meeting room A, a dead end: nobody crosses it on the way to anything
AFTER_HOURS = ("map.after_hours_floor", 3, 2)    # the dungeon's entry room
DUNGEON_ARRIVAL = (30, 5)                        # where the dungeon's way out arrives: inside the meeting room, by its door to the floor
TRIAL_DOOR = (46, 32)                            # T-1021: in the pantry's south-east corner, past the counter: a dead end
COFFEE_BREAK = ("map.coffee_break", 3, 2)        # the trial's entry room
TRIAL_ARRIVAL = (44, 31)                         # where the trial's way out arrives: in the pantry, two steps from the door
TIME_CLOCK = (21, 29)
FIRE_DOOR = (46, 1)                              # T-1065: in the server corner's north-east nook, a dead end beside the racks: nobody crosses it on the way to anything
ROOFTOP = ("map.tower_rooftop", 3, 26)           # where the stairs let out: the landing at the top of them
ROOF_ARRIVAL = (45, 3)                           # where the stairs down arrive: in the server corner, two steps from the door

# ---- the grid this plan bakes to, for the sketch and the checks (the real grid is the export's) ----
grid = [["." for _ in range(W)] for _ in range(H)]
for group, mark in ((walls, "#"), (glass, "g"), (furniture, "d")):
    for (_, x0, y0, x1, y1, _, _) in group:
        for y in range(y0, y1 + 1):
            for x in range(x0, x1 + 1):
                assert grid[y][x] == ".", (x, y, "two bodies on one cell")
                grid[y][x] = mark
for (_, cx, cy) in tables:
    for y in (cy - 1, cy):
        for x in (cx - 1, cx):
            assert grid[y][x] == "."
            grid[y][x] = "o"


def walkable(x, y):
    return 0 <= x < W and 0 <= y < H and grid[y][x] == "."


seen = {ARRIVAL}
queue = deque([ARRIVAL])
while queue:
    x, y = queue.popleft()
    for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
        n = (x + dx, y + dy)
        if walkable(*n) and n not in seen:
            seen.add(n)
            queue.append(n)
for (npc, x, y, _) in NPCS:
    assert (x, y) in seen, npc
for cell in WARPS + [TIME_CLOCK, ARRIVAL, DUNGEON_DOOR, DUNGEON_ARRIVAL, TRIAL_DOOR, TRIAL_ARRIVAL, FIRE_DOOR, ROOF_ARRIVAL]:
    assert cell in seen, cell
for y in range(CHECKPOINT[1], CHECKPOINT[1] + CHECKPOINT[3]):
    for x in range(CHECKPOINT[0], CHECKPOINT[0] + CHECKPOINT[2]):
        assert (x, y) in seen and (x, y) != ARRIVAL and (x, y) not in WARPS, (x, y, "the checkpoint is walked into: not a wall, not the arrival cell, not a warp")
unreached = [(x, y) for y in range(H) for x in range(W) if walkable(x, y) and (x, y) not in seen]
assert not unreached, unreached

sketch = [row[:] for row in grid]
for i, (_, x, y, _) in enumerate(NPCS):
    sketch[y][x] = "RNHPWSQDAFYBCtG"[i]
for x, y in WARPS:
    sketch[y][x] = "L"
sketch[ARRIVAL[1]][ARRIVAL[0]] = "*"
sketch[TIME_CLOCK[1]][TIME_CLOCK[0]] = "t"
print("\n".join("".join(r) for r in sketch))

# ---- the look: one mesh ----
def linear(c):
    return [round(((v + 0.055) / 1.055) ** 2.4 if v > 0.04045 else v / 12.92, 5) for v in c]


SINK = 0.2   # a collision box starts a little under the floor
TABLE_R, TABLE_H = 0.9, 0.6
look = {"boxes": [], "planes": [], "cylinders": []}
for (_, x0, y0, x1, y1, h, m) in walls + glass + furniture:
    look["boxes"].append({"min": [x0, 0, y0], "max": [x1 + 1, h, y1 + 1], "color": linear(colors[m])})
for (_, cx, cy, cz, sx, sy, sz, m) in deco_boxes:
    look["boxes"].append({"min": [cx - sx / 2, cy - sy / 2, cz - sz / 2], "max": [cx + sx / 2, cy + sy / 2, cz + sz / 2], "color": linear(colors[m])})
for (_, x0, y0, x1, y1, m, lift) in planes:
    look["planes"].append({"x0": x0, "z0": y0, "x1": x1 + 1, "z1": y1 + 1, "y": lift, "color": linear(colors[m])})
for (_, cx, cy) in tables:
    look["cylinders"].append({"x": cx, "z": cy, "radius": TABLE_R, "height": TABLE_H, "segments": 16, "color": linear(colors["leather"])})

here = os.path.dirname(os.path.abspath(__file__))
work = tempfile.mkdtemp(prefix="mapgen-")
try:
    shutil.copy(os.path.join(here, "merge_look.gd"), work)
    with open(os.path.join(work, "project.godot"), "w", newline="\n") as out:
        out.write('config_version=5\n\n[application]\n\nconfig/name="mapgen"\n')
    with open(os.path.join(work, "plan.json"), "w", newline="\n") as out:
        json.dump(look, out)
    done = subprocess.run([GODOT, "--headless", "--path", work, "--script", "merge_look.gd", "--", os.path.join(work, "plan.json"), os.path.join(work, "look.tres")],
                          capture_output=True, text=True, timeout=120)
    print("\n".join(line for line in done.stdout.splitlines() if line.startswith("[merge_look]")))
    surfaces = re.search(r"^_surfaces = \[\{.*?^\}\]$", open(os.path.join(work, "look.tres"), encoding="utf-8").read(), re.S | re.M).group(0)
finally:
    shutil.rmtree(work, ignore_errors=True)

# ---- writing ----
subs, nodes = [], []


def f(v):
    s = ("%.4f" % v).rstrip("0").rstrip(".")
    return "0" if s in ("", "-0") else s


def t3(x, y, z):
    return "Transform3D(1, 0, 0, 0, 1, 0, 0, 0, 1, %s, %s, %s)" % (f(x), f(y), f(z))


subs.append('[sub_resource type="BoxShape3D" id="ground_shape"]\nsize = Vector3(%d, 1, %d)' % (W, H))
subs.append('''[sub_resource type="Shader" id="checker"]
code = "shader_type spatial;
#include \\"../render/toon_light.gdshaderinc\\"
uniform vec3 a : source_color = vec3(0.8, 0.79, 0.74);
uniform vec3 b : source_color = vec3(0.77, 0.76, 0.71);
varying vec3 world;
void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}
void fragment() {
	ALBEDO = mod(floor(world.x) + floor(world.z), 2.0) < 0.5 ? a : b;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}
"''')
subs.append('[sub_resource type="ShaderMaterial" id="ground_mat"]\nrender_priority = 0\nshader = SubResource("checker")\nshader_parameter/a = null\nshader_parameter/b = null')
subs.append('[sub_resource type="PlaneMesh" id="ground_mesh"]\nmaterial = SubResource("ground_mat")\nsize = Vector2(%d, %d)' % (W, H))
# White, with the vertex colours as its colour: the toon material that replaces it in the game reads them too (ARCHITECTURE §7.9).
subs.append('[sub_resource type="StandardMaterial3D" id="look_mat"]\nvertex_color_use_as_albedo = true\nmetallic_specular = 0.0')
subs.append('[sub_resource type="ArrayMesh" id="look_mesh"]\n' + surfaces.replace('"index_count"', '"material": SubResource("look_mat"),\n"index_count"', 1))
subs.append('[sub_resource type="StandardMaterial3D" id="warp_mat"]\nshading_mode = 0\nalbedo_color = Color(0.55, 0.3, 0.8, 1)\nmetallic_specular = 0.0')
subs.append('[sub_resource type="PlaneMesh" id="warp_mesh"]\nmaterial = SubResource("warp_mat")\nsize = Vector2(%d, 1)' % len(WARPS))

nodes.append('[node name="OfficeFloor" type="Node3D"]')
nodes.append('[node name="Ground" type="StaticBody3D" parent="."]\ntransform = %s' % t3(W / 2, -0.5, H / 2))
nodes.append('[node name="Shape" type="CollisionShape3D" parent="Ground"]\nshape = SubResource("ground_shape")')
nodes.append('[node name="Mesh" type="MeshInstance3D" parent="Ground"]\ntransform = %s\nmesh = SubResource("ground_mesh")' % t3(0, 0.5, 0))


def body(name, items, meta):
    nodes.append('[node name="%s" type="StaticBody3D" parent="."]\ntransform = %s\n%s' % (name, t3(0, 0, 0), meta))
    for (item, x0, y0, x1, y1, h, _) in items:
        sx, sz, sy = x1 - x0 + 1, y1 - y0 + 1, h + SINK
        subs.append('[sub_resource type="BoxShape3D" id="%s_shape"]\nsize = Vector3(%s, %s, %s)' % (item, f(sx), f(sy), f(sz)))
        nodes.append('[node name="%s" type="CollisionShape3D" parent="%s"]\ntransform = %s\nshape = SubResource("%s_shape")' % (item, name, t3(x0 + sx / 2, (h - SINK) / 2, y0 + sz / 2), item))


body("Walls", walls, "metadata/map_walkable = false\nmetadata/map_blocks_los = true")
body("Glass", glass, "metadata/map_walkable = false")
body("Furniture", furniture, "metadata/map_walkable = false")
subs.append('[sub_resource type="CylinderShape3D" id="table_shape"]\nheight = %s\nradius = %s' % (f(TABLE_H + SINK), f(TABLE_R)))
for (item, cx, cy) in tables:
    nodes.append('[node name="%s" type="CollisionShape3D" parent="Furniture"]\ntransform = %s\nshape = SubResource("table_shape")' % (item, t3(cx, (TABLE_H - SINK) / 2, cy)))

nodes.append('[node name="Decoration" type="Node3D" parent="."]')
nodes.append('[node name="Look" type="MeshInstance3D" parent="Decoration"]\nmesh = SubResource("look_mesh")')
warp_x = sum(x for x, _ in WARPS) / len(WARPS) + 0.5
nodes.append('[node name="WarpPad" type="MeshInstance3D" parent="Decoration"]\ntransform = %s\nmesh = SubResource("warp_mesh")' % t3(warp_x, 0.025, WARPS[0][1] + 0.5))

maps = os.path.join(ROOT, "themes", "default", "maps")
with open(os.path.join(maps, "office_floor.tscn"), "w", newline="\n", encoding="utf-8") as out:
    out.write("[gd_scene format=4]\n\n" + "\n\n".join(subs) + "\n\n" + "\n\n".join(nodes) + "\n")

a = ['[gd_scene format=3]', '[ext_resource type="PackedScene" path="res://themes/default/maps/office_floor.tscn" id="1_visual"]',
     '[node name="OfficeFloorAuthoring" type="Node3D"]\nmetadata/map_id = "map.office_floor"\nmetadata/map_width = %d\nmetadata/map_height = %d\nmetadata/map_slope_limit_degrees = 40.0' % (W, H),
     '[node name="Visual" parent="." instance=ExtResource("1_visual")]', '[node name="Markers" type="Node3D" parent="."]']
for i, (x, y) in enumerate(WARPS):
    a.append('[node name="Warp_starter_meadow_%d" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "warp"\nmetadata/map_target_map_id = "%s"\nmetadata/map_target_x = %d\nmetadata/map_target_y = %d'
             % (i + 1, t3(x + 0.5, 0, y + 0.5), PLAZA[0], PLAZA[1], PLAZA[2]))
a.append('[node name="Warp_after_hours_floor" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "warp"\nmetadata/map_target_map_id = "%s"\nmetadata/map_target_x = %d\nmetadata/map_target_y = %d'
         % (t3(DUNGEON_DOOR[0] + 0.5, 0, DUNGEON_DOOR[1] + 0.5), AFTER_HOURS[0], AFTER_HOURS[1], AFTER_HOURS[2]))
a.append('[node name="Warp_coffee_break" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "warp"\nmetadata/map_target_map_id = "%s"\nmetadata/map_target_x = %d\nmetadata/map_target_y = %d'
         % (t3(TRIAL_DOOR[0] + 0.5, 0, TRIAL_DOOR[1] + 0.5), COFFEE_BREAK[0], COFFEE_BREAK[1], COFFEE_BREAK[2]))
a.append('[node name="Warp_tower_rooftop" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "warp"\nmetadata/map_target_map_id = "%s"\nmetadata/map_target_x = %d\nmetadata/map_target_y = %d'
         % (t3(FIRE_DOOR[0] + 0.5, 0, FIRE_DOOR[1] + 0.5), ROOFTOP[0], ROOFTOP[1], ROOFTOP[2]))
for (npc, x, y, facing) in NPCS:
    a.append('[node name="Npc_%s" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "npc"\nmetadata/map_npc_id = "%s"\nmetadata/map_facing = "%s"'
             % (npc.split(".")[1], t3(x + 0.5, 0, y + 0.5), npc, facing))
a.append('[node name="Zone_safe" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "zone"\nmetadata/map_zone_kind = "safe"\nmetadata/map_w = %d\nmetadata/map_h = %d' % (t3(0.5, 0, 0.5), W, H))
a.append('[node name="Zone_checkpoint" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "zone"\nmetadata/map_zone_kind = "checkpoint"\nmetadata/map_w = %d\nmetadata/map_h = %d\n'
         'metadata/map_dialogue_id = "%s"\nmetadata/map_npc_id = "%s"' % (t3(CHECKPOINT[0] + 0.5, 0, CHECKPOINT[1] + 0.5), CHECKPOINT[2], CHECKPOINT[3], CHECKPOINT[4], CHECKPOINT[5]))
with open(os.path.join(maps, "office_floor.authoring.tscn"), "w", newline="\n", encoding="utf-8") as out:
    out.write("\n\n".join(a) + "\n")
print("pieces:", len(look["boxes"]) + len(look["planes"]) + len(look["cylinders"]), "in one mesh; collision shapes:", len(walls) + len(glass) + len(furniture) + len(tables))
