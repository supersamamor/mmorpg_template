// The material of a map's one merged mesh in the game's theme (T-1075, D-1074 option B): the vertex colours lit in the theme's three toon steps, and from the
// baked look mask (map_mask.gdshaderinc): cutaway tops on whatever blocks the line of sight (the map's dark tone, a light rim where it meets floor), every top on
// a blocked cell kept darker than the walkable floor (D-1074 "Readability rules"), and the floor's wear and contact shadow on paint lying on walkable floor.
// The vertex alpha is a code (tools/mapgen/merge_look.gd, VOCABULARY "Map look codes"): 0 glows, 0.25 glows and blinks, 0.5 sways, 0.75 plain (outside the map:
// drawn as it is), 1 an ordinary surface. No texture but the mask, one surface, one draw call.
shader_type spatial;
render_mode cull_back, specular_disabled;

#include "../../default/render/toon_light.gdshaderinc"
#include "map_mask.gdshaderinc"

uniform vec3 cutaway_tone : source_color = vec3(0.1);
uniform float cutaway : hint_range(0.0, 1.0) = 0.8;          // how far a cutaway top goes toward the dark tone (perceptually)
uniform vec3 rim_tone : source_color = vec3(0.7);
uniform float obstacle_max : hint_range(0.0, 1.0) = 1.0;     // the brightest (linear luminance) a top on a blocked cell may be: below the walkable floor's darkest
uniform float floor_paint_top = 0.08;                        // a top this high or lower is floor paint
uniform float blink_seconds = 2.6;
uniform float sway_amount = 0.035;                           // a swaying piece moves this much a unit of its height

varying vec3 world;
varying vec3 world_normal;
varying float code;

void vertex() {
	code = COLOR.a;
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	if (code > 0.375 && code < 0.625) {
		float phase = TIME * 1.6 + world.x * 0.9 + world.z * 0.7;
		VERTEX.x += sin(phase) * sway_amount * max(VERTEX.y, 0.0);
		VERTEX.z += cos(phase * 0.8) * sway_amount * 0.5 * max(VERTEX.y, 0.0);
	}
	world_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
	vec3 base = COLOR.rgb;
	ROUGHNESS = 1.0;
	METALLIC = 0.0;
	SPECULAR = 0.0;
	if (code < 0.375) {
		float on = 1.0;
		if (code > 0.125) on = 0.3 + 0.7 * step(0.12, fract(TIME / blink_seconds + look_hash(floor(world.xz))));
		ALBEDO = vec3(0.0);
		EMISSION = base * on;
	} else {
		if (code < 0.875) {
			ALBEDO = base;   // plain: outside the map
		} else {
			vec4 m = look_at(world.xz);
			if (world_normal.y > 0.9) {
				if (world.y <= floor_paint_top) {
					base *= look_floor(m);
				} else {
					// G ramps across a pixel at a cell's edge (the mask is filtered), so its value says how far inside the wall a point is: the rim is the
					// thin band where it crosses from floor to wall, the cutaway everything further in.
					float wall = smoothstep(0.74, 0.8, m.g);
					float blocked = smoothstep(0.3, 0.45, m.g);
					float rim = (smoothstep(0.33, 0.38, m.g) - smoothstep(0.7, 0.76, m.g)) * smoothstep(0.5, 0.9, m.b);
					// mixed in a roughly perceptual space (square roots), so "0.8 of the way to the dark tone" looks it; in linear light a pale wall stays pale
					base = pow(mix(sqrt(base), sqrt(cutaway_tone), cutaway * wall), vec3(2.0));
					float luma = look_luma(base);
					if (blocked > 0.5 && luma > obstacle_max) base *= obstacle_max / luma;
					base = mix(base, rim_tone, rim);
				}
			}
			ALBEDO = base;
		}
	}
}
