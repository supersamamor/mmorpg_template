# T-1036: a contact sheet of generated models: each model from the front and at the game's 3/4 view, with its name, on one PNG.
#   godot --script contact_sheet.gd -- <out.png> <model.glb>=<label> [...]
# Needs a display (it renders with the GPU); it loads the .glb files at run time, so no Godot project is needed.
extends SceneTree

const CELL := 256
const LABEL_H := 22
const COLUMNS := 4
const BACKGROUND := Color(0.93, 0.91, 0.86)

func _init() -> void:
	var args := OS.get_cmdline_user_args()
	if args.size() < 2:
		printerr("usage: godot --script contact_sheet.gd -- <out.png> <model.glb>=<label> ...")
		quit(2)
		return
	_run.call_deferred(args)

func _run(args: PackedStringArray) -> void:
	var out := args[0]
	var items := args.slice(1)
	var rows := int(ceil(items.size() / float(COLUMNS)))
	var sheet := Image.create(COLUMNS * CELL * 2, rows * (CELL + LABEL_H), false, Image.FORMAT_RGBA8)
	sheet.fill(BACKGROUND)
	var font := ThemeDB.fallback_font
	for i in items.size():
		var parts := items[i].split("=", true, 1)
		var label := parts[1] if parts.size() > 1 else parts[0].get_file()
		var x := (i % COLUMNS) * CELL * 2
		var y := (i / COLUMNS) * (CELL + LABEL_H)
		for view in 2:
			var img := await _render(parts[0], view)
			if img != null:
				sheet.blit_rect(img, Rect2i(0, 0, CELL, CELL), Vector2i(x + view * CELL, y + LABEL_H))
		var text := await _label(label, font)
		sheet.blit_rect(text, Rect2i(0, 0, CELL * 2, LABEL_H), Vector2i(x, y))
	sheet.save_png(out)
	print("contact sheet: ", out, " (", items.size(), " models)")
	quit(0)

func _render(path: String, view: int) -> Image:
	var doc := GLTFDocument.new()
	var state := GLTFState.new()
	if doc.append_from_file(path, state) != OK:
		printerr("cannot read ", path)
		return null
	var model := doc.generate_scene(state) as Node3D
	_realize(model)
	var vp := SubViewport.new()
	vp.size = Vector2i(CELL, CELL)
	vp.transparent_bg = false
	vp.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	var env := WorldEnvironment.new()
	env.environment = Environment.new()
	env.environment.background_mode = Environment.BG_COLOR
	env.environment.background_color = BACKGROUND
	env.environment.ambient_light_color = Color.WHITE
	env.environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	vp.add_child(env)
	var light := DirectionalLight3D.new()
	light.rotation_degrees = Vector3(-50, 30, 0)
	vp.add_child(light)
	vp.add_child(model)
	root.add_child(vp)
	var aabb := _bounds(model)
	if OS.get_environment("SHEET_DEBUG") != "": print(path.get_file(), " ", aabb, " meshes ", model.find_children("*", "MeshInstance3D", true, false).size())
	var center := aabb.get_center()
	var radius: float = max(aabb.size.length() * 0.5, 0.05)
	var cam := Camera3D.new()
	cam.projection = Camera3D.PROJECTION_ORTHOGONAL
	cam.size = radius * 2.1
	# The model faces -Z (THEMES §1.1): the front view looks at it from -Z; the 3/4 view from -Z and +X at the game's pitch.
	var dir := Vector3(0, 0, -1) if view == 0 else Vector3(0.7, 0.9, -0.9).normalized()
	cam.position = center + dir * radius * 4.0
	vp.add_child(cam)
	cam.look_at(center, Vector3.UP)
	cam.current = true
	await process_frame
	await process_frame
	await process_frame
	var img := vp.get_texture().get_image()
	vp.queue_free()
	img.convert(Image.FORMAT_RGBA8)
	return img

func _label(text: String, font: Font) -> Image:
	var vp := SubViewport.new()
	vp.size = Vector2i(CELL * 2, LABEL_H)
	vp.transparent_bg = false
	vp.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	var panel := ColorRect.new()
	panel.color = Color(0.29, 0.23, 0.36)
	panel.size = Vector2(CELL * 2, LABEL_H)
	vp.add_child(panel)
	var l := Label.new()
	l.text = text
	l.position = Vector2(6, 1)
	l.add_theme_color_override("font_color", Color(1, 0.98, 0.94))
	l.add_theme_font_size_override("font_size", 14)
	vp.add_child(l)
	root.add_child(vp)
	await process_frame
	await process_frame
	var img := vp.get_texture().get_image()
	vp.queue_free()
	img.convert(Image.FORMAT_RGBA8)
	return img

func _bounds(node: Node) -> AABB:
	var box := AABB()
	var first := true
	for child in node.find_children("*", "MeshInstance3D", true, false):
		var mi := child as MeshInstance3D
		var b := mi.global_transform * mi.get_aabb()
		box = b if first else box.merge(b)
		first = false
	return box

# The run-time import can leave ImporterMeshInstance3D nodes (the editor's import step turns them into MeshInstance3D): turn them here.
func _realize(node: Node) -> void:
	for child in node.find_children("*", "ImporterMeshInstance3D", true, false):
		var src := child as ImporterMeshInstance3D
		var mi := MeshInstance3D.new()
		mi.name = src.name
		mi.mesh = src.mesh.get_mesh()
		mi.skin = src.skin
		mi.transform = src.transform
		var parent := src.get_parent()
		parent.add_child(mi)
		mi.skeleton = mi.get_path_to(parent) if parent is Skeleton3D else src.skeleton_path
		parent.remove_child(src)
		src.free()
