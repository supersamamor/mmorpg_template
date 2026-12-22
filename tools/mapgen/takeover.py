# Writes the guild war's map (T-1026, ADR-007): themes/default/maps/boardroom_floor.tscn (collision and look) and its .authoring.tscn (size, markers).
#   python tools/mapgen/takeover.py <repo root> <godot console exe>
#   then: .\client\export-maps.ps1 -Map boardroom_floor
# A private map (content/maps/boardroom_floor.yaml: instance: war, hostility: teams): the server makes one instance per match of two guilds. One open
# floor, 36 x 22 cells, the same east to west and north to south so neither team has the better side: a base at each end (24 cells: 20 fighters arrive
# on cells of their own), three capture points down the middle, each as far from one base as from the other, and four partitions that block the line of
# sight between a base and the middle. Room for 40. No safe zone, no stall zone, no NPC, no monster and no door: a fighter enters and leaves through the
# war panel (war_join, war_leave), and everybody is put at the map's exit when the match is over.
# As in dungeons.py: the collision is one ground box and one box per run of cells that cannot be walked (partitions block the line of sight, desks do
# not), and what is seen is ONE mesh with the colours as vertex colours (merge_look.gd) over the scene's tiled ground: 2 draw calls (ARCHITECTURE section 9).
# The theme pack has about 21 KB left (ThemePackTests: 3 MB), so the look is the least that reads: the walls, a tint under each base in its team's colour
# (blue and orange, told apart without colour by the client's own shapes) and two desks. The capture points are not painted here: the client draws them
# on the ground from the grid's zones, in the holder's colour and shape.
# The camera looks north at a 50 degree pitch (section 7.2): a piece h high hides 0.84 h cells north of it. The north wall is tall; every other wall is 0.6.
import base64
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from redress import COLORS, GROUND_SHADER, ROOT, Look, f, merge, mix   # noqa: E402

NAME, MAP_ID, NODE = "boardroom_floor", "map.boardroom_floor", "BoardroomFloor"
W, H = 36, 22
TEAM_SIZE = 20                                      # content/wars/hostile_takeover.yaml team_size: a base holds a full team, a cell each
FLOOR = (1, 1, 34, 20)                              # inclusive
PARTITIONS = [(9, 4, 10, 8), (9, 13, 10, 17)]       # the west half; mirrored for the east
DESKS = [(17, 7, 18, 7)]                            # the north half; mirrored for the south
BASE_WEST = (1, 8, 4, 6)                            # x, y, w, h: team 1
POINTS = [(16, 2, 4, 4), (16, 9, 4, 4), (16, 16, 4, 4)]   # north, middle, south: on the map's east-west axis of symmetry


def mirror_x(r):
    return (W - 1 - r[2], r[1], W - 1 - r[0], r[3])


def mirror_y(r):
    return (r[0], H - 1 - r[3], r[2], H - 1 - r[1])


def build():
    partitions = PARTITIONS + [mirror_x(r) for r in PARTITIONS]
    desks = DESKS + [mirror_y(r) for r in DESKS]
    base_east = (W - BASE_WEST[0] - BASE_WEST[2], BASE_WEST[1], BASE_WEST[2], BASE_WEST[3])
    bases = [(1, BASE_WEST), (2, base_east)]

    grid = [["#" for _ in range(W)] for _ in range(H)]
    for y in range(FLOOR[1], FLOOR[3] + 1):
        for x in range(FLOOR[0], FLOOR[2] + 1):
            grid[y][x] = "."
    for (mark, rects) in (("#", partitions), ("b", desks)):
        for (x0, y0, x1, y1) in rects:
            for y in range(y0, y1 + 1):
                for x in range(x0, x1 + 1):
                    assert grid[y][x] == ".", (x, y, "stands on the floor")
                    grid[y][x] = mark

    def walkable(x, y):
        return 0 <= x < W and 0 <= y < H and grid[y][x] == "."

    # ---- checks on the plan ----
    start = (BASE_WEST[0], BASE_WEST[1])
    seen, queue = {start}, [start]
    while queue:
        x, y = queue.pop()
        for dx in (-1, 0, 1):
            for dy in (-1, 0, 1):
                n = (x + dx, y + dy)
                if walkable(*n) and n not in seen and (dx == 0 or dy == 0 or (walkable(x + dx, y) and walkable(x, y + dy))):
                    seen.add(n)
                    queue.append(n)
    assert not [(x, y) for y in range(H) for x in range(W) if walkable(x, y) and (x, y) not in seen], "a cell nobody can reach"
    for (_, (x, y, w, h)) in bases:
        assert sum(walkable(cx, cy) for cy in range(y, y + h) for cx in range(x, x + w)) >= TEAM_SIZE, "a base too small for a team"
    for (x, y, w, h) in POINTS:
        assert all(walkable(cx, cy) for cy in range(y, y + h) for cx in range(x, x + w)), ("a capture point off the floor", x, y)
        assert 2 * x + w == W, ("a capture point nearer one base than the other", x)
    for y in range(H):   # the same east to west and north to south: neither team has the better side
        for x in range(W):
            assert grid[y][x] == grid[y][W - 1 - x] == grid[H - 1 - y][x], ("the plan is not symmetric", x, y)
    assert sum(walkable(x, y) for y in range(H) for x in range(W)) >= 10 * 2 * TEAM_SIZE, "too small for 40"

    sketch = [row[:] for row in grid]
    for (team, (x, y, w, h)) in bases:
        for cy in range(y, y + h):
            for cx in range(x, x + w):
                sketch[cy][cx] = str(team)
    for i, (x, y, w, h) in enumerate(POINTS):
        for cy in range(y, y + h):
            for cx in range(x, x + w):
                sketch[cy][cx] = "ABC"[i]
    print("\n".join("".join(r) for r in sketch))

    def runs(mark):
        """The cells with this mark as rectangles: runs along a row, joined with the same run in the rows below."""
        out, open_runs = [], {}
        for y in range(H + 1):
            row, x = {}, 0
            while y < H and x < W:
                if grid[y][x] == mark:
                    first = x
                    while x < W and grid[y][x] == mark:
                        x += 1
                    row[(first, x - 1)] = True
                else:
                    x += 1
            for key in list(open_runs):
                if key not in row:
                    out.append((key[0], open_runs.pop(key), key[1], y - 1))
            for key in row:
                open_runs.setdefault(key, y)
        return sorted(out)

    # ---- the look ----
    COLORS.update({"t_dark": (0.13, 0.13, 0.16), "t_wall": mix("cream", "navy", 0.45), "t_desk": COLORS["hair_ash"],
                   "t_west": mix("lumen_blue", "cream", 0.35), "t_east": mix("amber", "cream", 0.35)})
    cell_bytes = bytes((1 if grid[y][x] == "." else 2 if grid[y][x] == "#" else 0) for y in range(H) for x in range(W))
    L = Look(NAME, {"width": W, "height": H, "cells": base64.b64encode(cell_bytes).decode(), "npcs": [], "warps": []})
    for (x0, z0, x1, z1) in ((-12, -10, W + 12, 0), (-12, H, W + 12, H + 12), (-12, 0, 0, H), (W, 0, W + 12, H)):   # past the edge: dark, no sky
        L.flat(x0, z0, x1, z1, "t_dark", 0.02)
    for (x0, y0, x1, y1) in runs("#"):
        L.box(x0, 0, y0, x1 + 1, 1.8 if y0 == 0 else 0.6, y1 + 1, "t_wall", "ts" if x1 - x0 >= 2 else "tsew")
    for (team, (x, y, w, h)) in bases:
        L.flat(x, y, x + w, y + h, "t_west" if team == 1 else "t_east", 0.012)
    for (x0, y0, x1, y1) in desks:
        L.box(x0 + 0.08, 0, y0 + 0.08, x1 + 0.92, 0.55, y1 + 0.92, "t_desk", "tsew")
    if L.problems:
        raise SystemExit(NAME + ": the look disagrees with the plan:\n  " + "\n  ".join(L.problems))

    # ---- writing ----
    subs, nodes = [], []

    def t3(x, y, z):
        return "Transform3D(1, 0, 0, 0, 1, 0, 0, 0, 1, %s, %s, %s)" % (f(x), f(y), f(z))

    tiles = ((0.50, 0.49, 0.47), (0.475, 0.465, 0.445))
    subs.append('[sub_resource type="BoxShape3D" id="ground_shape"]\nsize = Vector3(%d, 1, %d)' % (W, H))
    subs.append(GROUND_SHADER % tuple(f(v) for v in tiles[0] + tiles[1]))
    subs.append('[sub_resource type="ShaderMaterial" id="ground_mat"]\nrender_priority = 0\nshader = SubResource("checker")\nshader_parameter/a = null\nshader_parameter/b = null')
    subs.append('[sub_resource type="PlaneMesh" id="ground_mesh"]\nmaterial = SubResource("ground_mat")\nsize = Vector2(%d, %d)' % (W, H))
    subs.append('[sub_resource type="StandardMaterial3D" id="look_mat"]\nvertex_color_use_as_albedo = true\nmetallic_specular = 0.0')
    subs.append('[sub_resource type="ArrayMesh" id="look_mesh"]\n' + merge(L.plan).replace('"index_count"', '"material": SubResource("look_mat"),\n"index_count"', 1))
    nodes.append('[node name="%s" type="Node3D"]' % NODE)
    nodes.append('[node name="Ground" type="StaticBody3D" parent="."]\ntransform = %s' % t3(W / 2, -0.5, H / 2))
    nodes.append('[node name="Shape" type="CollisionShape3D" parent="Ground"]\nshape = SubResource("ground_shape")')
    nodes.append('[node name="Mesh" type="MeshInstance3D" parent="Ground"]\ntransform = %s\nmesh = SubResource("ground_mesh")' % t3(0, 0.5, 0))
    heights, sink, shapes = {"#": 2.0, "b": 0.5}, 0.2, {}

    def body(body_name, mark, meta):
        nodes.append('[node name="%s" type="StaticBody3D" parent="."]\ntransform = %s\n%s' % (body_name, t3(0, 0, 0), meta))
        count = 0
        for (x0, y0, x1, y1) in runs(mark):
            sx, sz, sy = x1 - x0 + 1, y1 - y0 + 1, heights[mark] + sink
            key = (sx, sy, sz)
            if key not in shapes:
                shapes[key] = "box_%d" % len(shapes)
                subs.append('[sub_resource type="BoxShape3D" id="%s"]\nsize = Vector3(%s, %s, %s)' % (shapes[key], f(sx), f(sy), f(sz)))
            count += 1
            nodes.append('[node name="%s%d" type="CollisionShape3D" parent="%s"]\ntransform = %s\nshape = SubResource("%s")'
                         % (body_name, count, body_name, t3(x0 + sx / 2, (heights[mark] - sink) / 2, y0 + sz / 2), shapes[key]))
        return count

    walls = body("Walls", "#", "metadata/map_walkable = false\nmetadata/map_blocks_los = true")
    low = body("Furniture", "b", "metadata/map_walkable = false")
    nodes.append('[node name="Decoration" type="Node3D" parent="."]')
    nodes.append('[node name="Look" type="MeshInstance3D" parent="Decoration"]\nmesh = SubResource("look_mesh")')
    maps = os.path.join(ROOT, "themes", "default", "maps")
    path = os.path.join(maps, NAME + ".tscn")
    with open(path, "w", newline="\n", encoding="utf-8") as out:
        out.write("[gd_scene format=4]\n\n" + "\n\n".join(subs) + "\n\n" + "\n\n".join(nodes) + "\n")

    a = ['[gd_scene format=3]', '[ext_resource type="PackedScene" path="res://themes/default/maps/%s.tscn" id="1_visual"]' % NAME,
         '[node name="%sAuthoring" type="Node3D"]\nmetadata/map_id = "%s"\nmetadata/map_width = %d\nmetadata/map_height = %d\nmetadata/map_slope_limit_degrees = 40.0' % (NODE, MAP_ID, W, H),
         '[node name="Visual" parent="." instance=ExtResource("1_visual")]', '[node name="Markers" type="Node3D" parent="."]']
    for (team, (x, y, w, h)) in bases:
        a.append('[node name="Zone_base_%d" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "zone"\nmetadata/map_zone_kind = "team_base"\nmetadata/map_w = %d\nmetadata/map_h = %d\nmetadata/map_team = %d'
                 % (team, t3(x + 0.5, 0, y + 0.5), w, h, team))
    for i, (x, y, w, h) in enumerate(POINTS):
        a.append('[node name="Zone_capture_%d" type="Marker3D" parent="Markers"]\ntransform = %s\nmetadata/map_marker = "zone"\nmetadata/map_zone_kind = "capture"\nmetadata/map_w = %d\nmetadata/map_h = %d'
                 % (i + 1, t3(x + 0.5, 0, y + 0.5), w, h))
    authoring = os.path.join(maps, NAME + ".authoring.tscn")
    with open(authoring, "w", newline="\n", encoding="utf-8") as out:
        out.write("\n\n".join(a) + "\n")
    print("%s: %d pieces in one mesh, %d vertices; collision shapes: %d walls, %d desks; scene %d bytes, authoring %d bytes"
          % (NAME, L.count(), L.vertices, walls, low, os.path.getsize(path), os.path.getsize(authoring)))


build()
