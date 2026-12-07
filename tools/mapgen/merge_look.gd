# Builds one mesh out of a list of boxes, floor planes, cylinders, discs and free polygons, each with its own colour as vertex colours, and saves it as a text resource.
# Run by office_floor.py and redress.py:  godot --headless --path <this folder> --script merge_look.gd -- <plan.json> <out.tres>
# One mesh with one surface is one draw call, whatever the number of pieces (ARCHITECTURE §9); the theme's toon material reads vertex colours.
# A piece with "glow": true gets vertex alpha 0, which the toon material draws unlit at its full colour (ARCHITECTURE §7.9): lamps, signs, a warp's mat.
extends SceneTree

var vertices := PackedVector3Array()
var normals := PackedVector3Array()
var colors := PackedColorArray()
var indices := PackedInt32Array()

func _init() -> void:
    var args := OS.get_cmdline_user_args()
    var plan: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(args[0]))
    for b in plan["boxes"]:
        _box(Vector3(b["min"][0], b["min"][1], b["min"][2]), Vector3(b["max"][0], b["max"][1], b["max"][2]), _color(b["color"], b.get("glow", false)), b.get("faces", "tsnew"))
    for p in plan["planes"]:
        _quad(Vector3(p["x0"], p["y"], p["z0"]), Vector3(p["x1"], p["y"], p["z0"]), Vector3(p["x1"], p["y"], p["z1"]), Vector3(p["x0"], p["y"], p["z1"]), Vector3.UP, _color(p["color"], p.get("glow", false)))
    for c in plan["cylinders"]:
        _cylinder(Vector3(c["x"], c.get("y", 0), c["z"]), c["radius"], c["height"], int(c["segments"]), _color(c["color"], c.get("glow", false)))
    for d in plan.get("discs", []):
        _disc(Vector3(d["x"], d["y"], d["z"]), d["radius"], int(d["segments"]), _color(d["color"], d.get("glow", false)))
    for g in plan.get("polys", []):   # three or four corners in order around the face, and the normal it is lit by
        var points := []
        for q in g["points"]:
            points.append(Vector3(q[0], q[1], q[2]))
        var normal := Vector3(g["normal"][0], g["normal"][1], g["normal"][2]).normalized()
        if points.size() == 4:
            _quad(points[0], points[1], points[2], points[3], normal, _color(g["color"], g.get("glow", false)))
        else:
            _triangle(points[0], points[1], points[2], normal, _color(g["color"], g.get("glow", false)))
    var arrays := []
    arrays.resize(Mesh.ARRAY_MAX)
    arrays[Mesh.ARRAY_VERTEX] = vertices
    arrays[Mesh.ARRAY_NORMAL] = normals
    arrays[Mesh.ARRAY_COLOR] = colors
    arrays[Mesh.ARRAY_INDEX] = indices
    var mesh := ArrayMesh.new()
    # "compress": positions in 16 bits over the mesh's bounds (about a millimetre on a map), which makes the scene's text a third smaller (the theme pack has a size budget).
    mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays, [], {}, Mesh.ARRAY_FLAG_COMPRESS_ATTRIBUTES if plan.get("compress", false) else 0)
    var error := ResourceSaver.save(mesh, args[1])
    print("[merge_look] %d vertices, %d triangles, save %d" % [vertices.size(), indices.size() / 3, error])
    quit(0 if error == OK else 1)

func _color(c: Array, glow: bool = false) -> Color:
    return Color(c[0], c[1], c[2], 0.0 if glow else 1.0)   # linear: the plan converts the palette's sRGB

# Four corners in order around the face. Godot's front faces are clockwise seen from outside, so the order is turned to suit the normal.
func _quad(a: Vector3, b: Vector3, c: Vector3, d: Vector3, normal: Vector3, color: Color) -> void:
    var first := vertices.size()
    var corners := [a, b, c, d]
    if (b - a).cross(c - a).dot(normal) > 0.0:
        corners = [a, d, c, b]
    for corner in corners:
        vertices.append(corner)
        normals.append(normal)
        colors.append(color)
    for i in [0, 1, 2, 0, 2, 3]:
        indices.append(first + i)

# The top and the four sides; the bottom is never seen. "faces" names the ones to build: t top, s south (+z), n north, e east (+x), w west. The camera looks
# north (ARCHITECTURE §7.2), so a north face is never seen, and a face against a wall or turned away from the map is not either: leaving them out is the saving.
func _box(lo: Vector3, hi: Vector3, color: Color, faces: String = "tsnew") -> void:
    if faces.contains("t"):
        _quad(Vector3(lo.x, hi.y, lo.z), Vector3(hi.x, hi.y, lo.z), Vector3(hi.x, hi.y, hi.z), Vector3(lo.x, hi.y, hi.z), Vector3.UP, color)
    if faces.contains("s"):
        _quad(Vector3(lo.x, lo.y, hi.z), Vector3(hi.x, lo.y, hi.z), Vector3(hi.x, hi.y, hi.z), Vector3(lo.x, hi.y, hi.z), Vector3.BACK, color)
    if faces.contains("n"):
        _quad(Vector3(lo.x, lo.y, lo.z), Vector3(hi.x, lo.y, lo.z), Vector3(hi.x, hi.y, lo.z), Vector3(lo.x, hi.y, lo.z), Vector3.FORWARD, color)
    if faces.contains("e"):
        _quad(Vector3(hi.x, lo.y, lo.z), Vector3(hi.x, lo.y, hi.z), Vector3(hi.x, hi.y, hi.z), Vector3(hi.x, hi.y, lo.z), Vector3.RIGHT, color)
    if faces.contains("w"):
        _quad(Vector3(lo.x, lo.y, lo.z), Vector3(lo.x, lo.y, hi.z), Vector3(lo.x, hi.y, hi.z), Vector3(lo.x, hi.y, lo.z), Vector3.LEFT, color)

func _cylinder(base: Vector3, radius: float, height: float, segments: int, color: Color) -> void:
    var top := base + Vector3(0, height, 0)
    for i in segments:
        var a0 := TAU * i / segments
        var a1 := TAU * (i + 1) / segments
        var d0 := Vector3(cos(a0), 0, sin(a0))
        var d1 := Vector3(cos(a1), 0, sin(a1))
        _quad(base + d0 * radius, base + d1 * radius, top + d1 * radius, top + d0 * radius, ((d0 + d1) * 0.5).normalized(), color)
        _triangle(top, top + d0 * radius, top + d1 * radius, Vector3.UP, color)

# A flat round patch lying at its centre's height: a fan whose triangles share their corners.
func _disc(centre: Vector3, radius: float, segments: int, color: Color) -> void:
    var first := vertices.size()
    vertices.append(centre)
    for i in segments:
        vertices.append(centre + Vector3(cos(TAU * i / segments), 0, sin(TAU * i / segments)) * radius)
    for i in segments + 1:
        normals.append(Vector3.UP)
        colors.append(color)
    for i in segments:   # clockwise seen from above, as _triangle turns them
        indices.append(first)
        indices.append(first + 1 + i)
        indices.append(first + 1 + (i + 1) % segments)

func _triangle(a: Vector3, b: Vector3, c: Vector3, normal: Vector3, color: Color) -> void:
    var first := vertices.size()
    var fan := [a, b, c]
    if (b - a).cross(c - a).dot(normal) > 0.0:
        fan = [a, c, b]
    for corner in fan:
        vertices.append(corner)
        normals.append(normal)
        colors.append(color)
    for k in 3:
        indices.append(first + k)
