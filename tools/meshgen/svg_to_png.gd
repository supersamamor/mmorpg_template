# T-1036: renders one SVG to a PNG with Godot's own rasterizer (ThorVG), for tools/meshgen's concept images.
#   godot --headless --script svg_to_png.gd -- <in.svg> <out.png>
extends SceneTree

func _init() -> void:
	var args := OS.get_cmdline_user_args()
	if args.size() != 2:
		printerr("usage: godot --headless --script svg_to_png.gd -- <in.svg> <out.png>")
		quit(2)
		return
	var image := Image.new()
	var error := image.load_svg_from_string(FileAccess.get_file_as_string(args[0]), 1.0)
	if error != OK:
		printerr("could not read the SVG: ", error_string(error))
		quit(1)
		return
	error = image.save_png(args[1])
	if error != OK:
		printerr("could not write the PNG: ", error_string(error))
		quit(1)
		return
	quit(0)
