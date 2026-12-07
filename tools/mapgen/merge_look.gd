# Builds one mesh out of a list of boxes, floor planes and cylinders, each with its own colour as vertex colours, and saves it as a text resource.
# Run by office_floor.py:  godot --headless --path <this folder> --script merge_look.gd -- <plan.json> <out.tres>
# One mesh with one surface is one draw call, whatever the number of pieces (ARCHITECTURE §9); the theme's toon material reads vertex colours.
extends SceneTree

var vertices := PackedVector3Array()
var normals := PackedVector3Array()
var colors := PackedColorArray()
var indices := PackedInt32Array()

func _init() -> void:
    var args := OS.get_cmdline_user_args()
    var plan: Dictionary = JSON.parse_string(FileAccess.get_file_as_string(args[0]))
    for b in plan["boxes"]:
        _box(Vector3(b["min"][0], b["min"][1], b["min"][2]), Vector3(b["max"][0], b["max"][1], b["max"][2]), _color(b["color"]))
    for p in plan["planes"]:
        _quad(Vector3(p["x0"], p["y"], p["z0"]), Vector3(p["x1"], p["y"], p["z0"]), Vector3(p["x1"], p["y"], p["z1"]), Vector3(p["x0"], p["y"], p["z1"]), Vector3.UP, _color(p["color"]))
    for c in plan["cylinders"]:
        _cylinder(Vector3(c["x"], 0, c["z"]), c["radius"], c["height"], int(c["segments"]), _color(c["color"]))
    var arrays := []
    arrays.resize(Mesh.ARRAY_MAX)
    arrays[Mesh.ARRAY_VERTEX] = vertices
    arrays[Mesh.ARRAY_NORMAL] = normals
    arrays[Mesh.ARRAY_COLOR] = colors
    arrays[Mesh.ARRAY_INDEX] = indices
    var mesh := ArrayMesh.new()
    mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
    var error := ResourceSaver.save(mesh, args[1])
    print("[merge_look] %d vertices, %d triangles, save %d" % [vertices.size(), indices.size() / 3, error])
    quit(0 if error == OK else 1)

func _color(c: Array) -> Color:
    return Color(c[0], c[1], c[2], 1.0)   # linear: the plan converts the palette's sRGB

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

# The top and the four sides; the bottom is never seen.
func _box(lo: Vector3, hi: Vector3, color: Color) -> void:
    _quad(Vector3(lo.x, hi.y, lo.z), Vector3(hi.x, hi.y, lo.z), Vector3(hi.x, hi.y, hi.z), Vector3(lo.x, hi.y, hi.z), Vector3.UP, color)
    _quad(Vector3(lo.x, lo.y, hi.z), Vector3(hi.x, lo.y, hi.z), Vector3(hi.x, hi.y, hi.z), Vector3(lo.x, hi.y, hi.z), Vector3.BACK, color)
    _quad(Vector3(lo.x, lo.y, lo.z), Vector3(hi.x, lo.y, lo.z), Vector3(hi.x, hi.y, lo.z), Vector3(lo.x, hi.y, lo.z), Vector3.FORWARD, color)
    _quad(Vector3(hi.x, lo.y, lo.z), Vector3(hi.x, lo.y, hi.z), Vector3(hi.x, hi.y, hi.z), Vector3(hi.x, hi.y, lo.z), Vector3.RIGHT, color)
    _quad(Vector3(lo.x, lo.y, lo.z), Vector3(lo.x, lo.y, hi.z), Vector3(lo.x, hi.y, hi.z), Vector3(lo.x, hi.y, lo.z), Vector3.LEFT, color)

func _cylinder(base: Vector3, radius: float, height: float, segments: int, color: Color) -> void:
    var top := base + Vector3(0, height, 0)
    for i in segments:
        var a0 := TAU * i / segments
        var a1 := TAU * (i + 1) / segments
        var d0 := Vector3(cos(a0), 0, sin(a0))
        var d1 := Vector3(cos(a1), 0, sin(a1))
        _quad(base + d0 * radius, base + d1 * radius, top + d1 * radius, top + d0 * radius, ((d0 + d1) * 0.5).normalized(), color)
        var first := vertices.size()
        var fan := [top, top + d0 * radius, top + d1 * radius]
        if (fan[1] - fan[0]).cross(fan[2] - fan[0]).dot(Vector3.UP) > 0.0:
            fan = [top, top + d1 * radius, top + d0 * radius]
        for corner in fan:
            vertices.append(corner)
            normals.append(Vector3.UP)
            colors.append(color)
        for k in 3:
            indices.append(first + k)
