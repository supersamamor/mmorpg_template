// The map look's shared part (T-1075, D-1074 option B): the look mask the map writer bakes from the grid (tools/mapgen/look.py), read once a pixel by world
// position, and the arithmetic both map shaders use. No per-pixel noise and no neighbour taps: those are baked (the per-pixel prototype lost 17-30% of the
// frame rate on an Intel UHD). The mask, 4 pixels a cell over the map's width and height (VOCABULARY "Look mask"):
//   R  contact shadow on walkable floor next to anything blocked (0 none, 1 darkest)
//   G  the cell's class: 0 walkable, 0.5 blocked (a low obstacle), 1 blocks the line of sight (a wall: its top is cut away)
//   B  1 on the pixels either side of an edge between a wall and walkable floor: the rim of a cutaway top is drawn there, where G ramps from 0 to 1
//   A  painted wear and stains, stored from 0.25 (none) to 1 (most), so no pixel is fully transparent
uniform sampler2D look_mask : filter_linear, repeat_disable, hint_default_black;
uniform vec2 map_size = vec2(1.0);          // the map's width and height in cells: the mask covers (0,0) to this
uniform float wear : hint_range(0.0, 1.0) = 0.15;      // how much the most worn floor darkens
uniform float contact : hint_range(0.0, 1.0) = 0.35;   // how much the contact shadow darkens at its darkest

vec4 look_at(vec2 ground) {
	return texture(look_mask, ground / map_size);
}

float look_wear(vec4 m) {
	return clamp((m.a - 0.25) / 0.75, 0.0, 1.0);
}

// Floor darkening from the mask: wear and contact shadow (walkable floor and the paint on it).
float look_floor(vec4 m) {
	return (1.0 - wear * look_wear(m)) * (1.0 - contact * m.r);
}

float look_luma(vec3 c) {
	return dot(c, vec3(0.2126, 0.7152, 0.0722));
}

float look_hash(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}
