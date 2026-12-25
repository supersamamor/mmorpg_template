# T-1098: the pilot's generated characters posed by the theme's own humanoid clips, beside the placeholder, at the game's camera and closer.
#   godot --script tools/meshgen/pilot_preview.gd -- <out.png> <anims.glb> <row>...
# A row is "label|body.glb|piece.glb@bone,shell.glb,...": the body, then rigid pieces (path@bone) and skinned shells (path) on it. Every row is drawn standing,
# walking and attacking (Walk and Attack clips of the library at a fixed time), at the game camera (pitch 50 degrees, fov 30, distance 15) and at 6 cells.
# Run it with --path client (from the repository root: godot --path client --script ../tools/meshgen/pilot_preview.gd -- ...) and absolute paths, so the
# character image the parts name is the client's imported one. Needs a display; loads the .glb files at run time (vertex colours shown as painted: the client's own skin tone and job colour are in the client's pictures).
extends SceneTree

const CELL := 240
const LABEL_H := 22
const BACKGROUND := Color(0.95, 0.88, 0.74)
const POSES := [["stand", "", 0.0], ["walk", "Walk", 0.2], ["attack", "Attack", 0.22]]
const CAMERAS := [["game camera", 15.0], ["closer", 5.0]]

func _init() -> void:
	var args := OS.get_cmdline_user_args()
	if args.size() < 3:
		printerr("usage: godot --script pilot_preview.gd -- <out.png> <anims.glb> <label|body.glb|piece@bone,shell,...> ...")
		quit(2)
		return
	_run.call_deferred(args)

func _load(path: String) -> Node3D:
	var doc := GLTFDocument.new()
	var state := GLTFState.new()
	var err := doc.append_from_file(path, state)
	if err != OK:
		printerr("cannot read ", path)
		return null
	var scene := doc.generate_scene(state) as Node3D
	_realize(scene)
	for mi in scene.find_children("*", "MeshInstance3D", true, false):
		var mesh := (mi as MeshInstance3D).mesh
		for s in mesh.get_surface_count():
			var m := mesh.surface_get_material(s)
			if m is BaseMaterial3D:
				(m as BaseMaterial3D).vertex_color_use_as_albedo = true
	return scene

func _skeleton(root: Node) -> Skeleton3D:
	var found := root.find_children("*", "Skeleton3D", true, false)
	return found[0] as Skeleton3D if found.size() > 0 else null

func _run(args: PackedStringArray) -> void:
	var out := args[0]
	var library_scene := _load(args[1])
	var library_player := library_scene.find_children("*", "AnimationPlayer", true, false)[0] as AnimationPlayer
	var rows := args.slice(2)
	var columns := POSES.size() * CAMERAS.size()
	var sheet := Image.create(columns * CELL, rows.size() * (CELL + LABEL_H), false, Image.FORMAT_RGBA8)
	sheet.fill(BACKGROUND)
	var viewport := SubViewport.new()
	viewport.size = Vector2i(CELL, CELL)
	viewport.transparent_bg = false
	viewport.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	viewport.own_world_3d = true
	get_root().add_child(viewport)
	var env := WorldEnvironment.new()
	env.environment = Environment.new()
	env.environment.background_mode = Environment.BG_COLOR
	env.environment.background_color = BACKGROUND
	env.environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.environment.ambient_light_color = Color(1, 1, 1)
	env.environment.ambient_light_energy = 0.6
	viewport.add_child(env)
	var sun := DirectionalLight3D.new()
	sun.rotation_degrees = Vector3(-55, -30, 0)
	sun.light_energy = 0.9
	viewport.add_child(sun)
	var camera := Camera3D.new()
	camera.fov = 30
	viewport.add_child(camera)
	var labels := []
	for r in rows.size():
		var parts: PackedStringArray = rows[r].split("|")
		labels.append(parts[0])
		for p in POSES.size():
			var holder := Node3D.new()
			viewport.add_child(holder)
			var actors := []
			var body := _load(parts[1])
			holder.add_child(body)
			actors.append(body)
			var skeleton := _skeleton(body)
			if parts.size() > 2 and parts[2] != "":
				for item in parts[2].split(","):
					if item.contains("@"):
						var bits := item.split("@")
						var attach := BoneAttachment3D.new()
						skeleton.add_child(attach)
						attach.bone_name = bits[1]
						attach.add_child(_load(bits[0]))
					else:
						var shell := _load(item)
						holder.add_child(shell)
						actors.append(shell)
			var clip: String = POSES[p][1]
			if clip != "":
				for actor in actors:
					var player := AnimationPlayer.new()
					actor.add_child(player)
					var lib := AnimationLibrary.new()
					lib.add_animation(clip, library_player.get_animation(clip))
					player.add_animation_library("", lib)
					player.play(clip)
					player.seek(POSES[p][2], true)
					player.pause()
			for c in CAMERAS.size():
				var distance: float = CAMERAS[c][1]
				var pitch := deg_to_rad(50.0)
				var target := Vector3(0, 0.8, 0)
				camera.position = target + Vector3(0, sin(pitch), -cos(pitch)) * distance  # in front: the models face -Z
				camera.look_at(target, Vector3.UP)
				await process_frame
				await process_frame
				await process_frame
				var image := viewport.get_texture().get_image()
				image.convert(Image.FORMAT_RGBA8)
				if distance > 10.0:
					# The game camera sees the character small: the middle of the frame, enlarged, so the picture shows what the phone shows, pixels and all.
					var crop := image.get_region(Rect2i(CELL / 2 - 40, CELL / 2 - 46, 80, 80))
					crop.resize(CELL, CELL, Image.INTERPOLATE_NEAREST)
					image = crop
				var column := c * POSES.size() + p
				sheet.blit_rect(image, Rect2i(0, 0, CELL, CELL), Vector2i(column * CELL, r * (CELL + LABEL_H) + LABEL_H))
			holder.queue_free()
			await process_frame
	sheet.save_png(out)
	print("pilot preview: ", out, " (", rows.size(), " rows; columns: ", ", ".join(CAMERAS.map(func(c): return c[0])), " x stand, walk, attack; rows: ", ", ".join(labels), ")")
	quit(0)

# The run-time import can leave ImporterMeshInstance3D nodes (as contact_sheet.gd does): turn them into MeshInstance3D.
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
