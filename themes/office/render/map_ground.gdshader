// The map ground of the game's theme (T-1075, D-1074 option B): one pattern of six in two tones, with joints and a painted bevel per tile, the baked look
// mask's wear and contact shadow on top, lit in the theme's three toon steps. Replaces the checker; each map scene sets its preset's parameters.
// Patterns (VOCABULARY "Ground patterns"): 0 soft tiles, 1 tiles with joints, 2 planks, 3 large slabs, 4 carpet speckle, 5 asphalt.
shader_type spatial;
render_mode cull_back, specular_disabled;

#include "../../default/render/toon_light.gdshaderinc"
#include "map_mask.gdshaderinc"

uniform int pattern : hint_range(0, 5) = 3;
uniform vec3 tone_a : source_color = vec3(0.5);
uniform vec3 tone_b : source_color = vec3(0.45);
uniform float tile = 1.0;                                    // the tile's side in cells (a plank's width; planks are four times as long)
uniform vec3 joint_color : source_color = vec3(0.4);
uniform float joint_width : hint_range(0.0, 0.2) = 0.04;     // in cells
uniform float joint_mix : hint_range(0.0, 1.0) = 0.8;        // how much of the joint colour shows in the joint
uniform float bevel : hint_range(0.0, 0.3) = 0.06;           // a tile's lit north-west and shaded south-east edge, as a share of its tone
uniform float bevel_width = 0.08;                            // in cells
uniform float grain : hint_range(0.0, 0.3) = 0.0;            // speckle (carpet) or grain (asphalt), as a share of the tone
uniform float grain_scale = 10.0;                            // grains a cell

varying vec3 world;

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	vec2 w = world.xz;
	vec2 size = pattern == 2 ? vec2(tile * 4.0, tile) : vec2(tile);
	vec2 q = w / size;
	if (pattern == 2) q.x += look_hash(vec2(0.0, floor(q.y)));   // planks: each row starts somewhere else
	vec2 id = floor(q);
	vec2 f = fract(q);
	vec3 base = mix(tone_a, tone_b, pattern == 5 ? 0.5 : look_hash(id));
	if (pattern != 5) {
		vec2 near = f * size;
		vec2 far = (1.0 - f) * size;
		float lit = 1.0 - smoothstep(0.0, bevel_width, min(near.x, near.y));
		float shade = 1.0 - smoothstep(0.0, bevel_width, min(far.x, far.y));
		base *= 1.0 + bevel * (lit - shade);
	}
	if (grain > 0.0) base *= 1.0 + grain * (look_hash(floor(w * grain_scale)) - 0.5);
	if (pattern != 5) {
		vec2 edge = min(f, 1.0 - f) * size;
		float joint = 1.0 - smoothstep(joint_width * 0.5, joint_width * 0.5 + 0.012, min(edge.x, edge.y));
		base = mix(base, joint_color, joint * joint_mix);
	}
	base *= look_floor(look_at(w));
	ALBEDO = base;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
}
