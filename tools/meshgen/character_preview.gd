# T-1103 (after T-1098's pilot preview): dressed player characters from the theme's own files, posed by the humanoid clips, at the game camera and closer.
#   cd client && godot --path . --script ../tools/meshgen/character_preview.gd -- <out.png> <anims.glb> <row>...
# A row is "label|body.glb|face.glb|piece.glb@bone,...|#cloth,#skin,#hair". The parts are put together as the client's merge does (GearMesher): the face is
# skinned to the body's skeleton with its own binds, a rigid piece hangs on its bone where its file places it, and the contract's paint (THEMES 1.7: skin
# #f1c7a1 / #e9a08a, cloth #efe3c8 / #bbb19c) becomes the row's skin tone and job colour; a hairstyle (a piece on head whose file name starts with hair_) takes
# the hair colour by its brightness. Each row is drawn standing, walking and attacking at the game camera (pitch 50 degrees, fov 30, distance 15, the middle of the
# frame enlarged as a phone shows it) and at 5 cells, with the far meshes (Body_LOD1) hidden. Needs a display; loads the .glb files at run time.
extends SceneTree

const CELL := 240
const LABEL_H := 22
const BACKGROUND := Color(0.95, 0.88, 0.74)
const POSES := [["stand", "", 0.0], ["walk", "Walk", 0.2], ["attack", "Attack", 0.22]]
const CAMERAS := [["game camera", 15.0], ["closer", 5.0]]
const SKIN := ["#f1c7a1", "#e9a08a"]
const CLOTH := ["#efe3c8", "#bbb19c"]
const SHADE := [1.0, 0.8]

func _init() -> void:
	var args := OS.get_cmdline_user_args()
	if args.size() < 3:
		printerr("usage: godot --script character_preview.gd -- <out.png> <anims.glb> <label|body.glb|face.glb|piece@bone,...|#cloth,#skin,#hair> ...")
		quit(2)
		return
	_run.call_deferred(args)

func _load(path: String) -> Node3D:
	var doc := GLTFDocument.new()
	var state := GLTFState.new()
	if doc.append_from_file(path, state) != OK:
		printerr("cannot read ", path)
		return null
	var scene := doc.generate_scene(state) as Node3D
	_realize(scene)
	for mi in scene.find_children("*", "MeshInstance3D", true, false):
		if mi.name.begins_with("Body_LOD1"):
			mi.visible = false
	return scene

func _near(c: Color, hex: String) -> bool:
	var p := Color(hex)
	for q in [p, p.srgb_to_linear()]:
		if absf(c.r - q.r) < 0.02 and absf(c.g - q.g) < 0.02 and absf(c.b - q.b) < 0.02:
			return true
	return false

# The client's recolour, as near as a preview needs: paint colours become the character's, a hairstyle takes the hair colour by its brightness.
func _recolor(root: Node, colors: PackedStringArray, hair: bool) -> void:
	for node in root.find_children("*", "MeshInstance3D", true, false):
		var mi := node as MeshInstance3D
		var source := mi.mesh as ArrayMesh
		if source == null:
			continue
		var mesh := ArrayMesh.new()
		for s in source.get_surface_count():
			var arrays := source.surface_get_arrays(s)
			var vc = arrays[Mesh.ARRAY_COLOR]
			if vc != null and vc.size() > 0:
				var out := PackedColorArray(vc)
				for i in out.size():
					var c: Color = out[i]
					if hair:
						out[i] = Color(colors[2]) * clampf(c.get_luminance() / 0.75, 0.0, 1.3)
						continue
					for k in 2:
						if _near(c, SKIN[k]):
							out[i] = Color(colors[1]) * SHADE[k]
						elif _near(c, CLOTH[k]):
							out[i] = Color(colors[0]) * SHADE[k]
				arrays[Mesh.ARRAY_COLOR] = out
			mesh.add_surface_from_arrays(source.surface_get_primitive_type(s), arrays, [], {}, source.surface_get_format(s) & ~Mesh.ARRAY_FORMAT_VERTEX & ~Mesh.ARRAY_FORMAT_INDEX & Mesh.ARRAY_FLAG_USE_8_BONE_WEIGHTS)
			var m := source.surface_get_material(s)
			if m is BaseMaterial3D:
				m = (m as BaseMaterial3D).duplicate()
				(m as BaseMaterial3D).vertex_color_use_as_albedo = true
			mesh.surface_set_material(s, m)
		mi.mesh = mesh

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
		var colors: PackedStringArray = parts[4].split(",") if parts.size() > 4 else PackedStringArray(["#6f8f4e", "#ebc3a0", "#5a3825"])
		for p in POSES.size():
			var holder := Node3D.new()
			viewport.add_child(holder)
			var body := _load(parts[1])
			_recolor(body, colors, false)
			holder.add_child(body)
			var skeleton := _skeleton(body)
			if parts.size() > 2 and parts[2] != "":
				# The face: its mesh on the body's skeleton, with its own skin (its own bind poses), as the merge maps a skinned part's binds.
				var face := _load(parts[2])
				_recolor(face, colors, false)
				for node in face.find_children("*", "MeshInstance3D", true, false):
					var mi := node as MeshInstance3D
					if not mi.visible:
						continue
					var copy := MeshInstance3D.new()
					copy.mesh = mi.mesh
					copy.skin = mi.skin
					skeleton.add_child(copy)
					copy.skeleton = copy.get_path_to(skeleton)
				face.free()
			if parts.size() > 3 and parts[3] != "":
				for item in parts[3].split(","):
					var bits := item.split("@")
					var attach := BoneAttachment3D.new()
					skeleton.add_child(attach)
					attach.bone_name = bits[1]
					var piece := _load(bits[0])
					_recolor(piece, colors, bits[0].get_file().begins_with("hair_"))
					attach.add_child(piece)
			var clip: String = POSES[p][1]
			if clip != "":
				var player := AnimationPlayer.new()
				body.add_child(player)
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
	print("character preview: ", out, " (", rows.size(), " rows; columns: ", ", ".join(CAMERAS.map(func(c): return c[0])), " x stand, walk, attack; rows: ", " / ".join(labels), ")")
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
