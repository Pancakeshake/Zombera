// terrain_splat.gdshader — procedural terrain splat: multi-octave biome grass (dry pasture / lush meadow / verge
// soil), crisper triplanar rock strata on slopes, wet sand + rain puddle glints along water. far_ground discards.
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;
uniform vec3 grass_color_a : source_color = vec3(0.19, 0.27, 0.14);
uniform vec3 grass_color_b : source_color = vec3(0.27, 0.33, 0.17);
uniform vec3 grass_dry : source_color = vec3(0.42, 0.40, 0.19);
uniform vec3 grass_lush : source_color = vec3(0.13, 0.25, 0.10);
uniform vec3 dirt_color : source_color = vec3(0.32, 0.26, 0.19);
uniform vec3 rock_color : source_color = vec3(0.34, 0.34, 0.36);
uniform vec3 sand_color : source_color = vec3(0.46, 0.42, 0.31);
uniform float wetness : hint_range(0.0, 1.0) = 0.0;
uniform sampler2D shore_mask : filter_linear, repeat_disable;
uniform vec4 shore_bounds;
uniform bool far_ground = false;
uniform sampler2D near_cells : filter_nearest, repeat_disable;
uniform vec4 near_bounds;
varying vec3 v_world_pos;
varying vec3 v_world_norm;

float hash21(vec2 p) { p = fract(p * vec2(123.34, 456.21)); p += dot(p, p + 45.32); return fract(p.x * p.y); }
float noise2(vec2 p) { vec2 i = floor(p); vec2 f = fract(p); f = f * f * (3.0 - 2.0 * f); return mix(mix(hash21(i), hash21(i + vec2(1, 0)), f.x), mix(hash21(i + vec2(0, 1)), hash21(i + vec2(1, 1)), f.x), f.y); }
float fbm(vec2 p) { float v = 0.0; float amp = 0.5; for (int i = 0; i < 4; i++) { v += amp * noise2(p); p *= 2.03; amp *= 0.5; } return v; }

// Triplanar strata noise so cliff faces are not stretched by the top-down projection.
float triplanar_rock(vec3 p, vec3 n) { vec3 w = pow(abs(n), vec3(4.0)); w /= (w.x + w.y + w.z); float x = fbm(p.zy * vec2(0.35, 1.1)); float y = fbm(p.xz * 0.35); float z = fbm(p.xy * vec2(0.35, 1.1)); return x * w.x + y * w.y + z * w.z; }

void vertex() { v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; v_world_norm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz); }

void fragment() {
	if (far_ground) {
		vec2 uv = (v_world_pos.xz - near_bounds.xy) * near_bounds.zw;
		vec2 pad = vec2(16.0) * near_bounds.zw;
		float inside = min(
			min(texture(near_cells, uv + vec2(pad.x, 0.0)).r, texture(near_cells, uv - vec2(pad.x, 0.0)).r),
			min(texture(near_cells, uv + vec2(0.0, pad.y)).r, texture(near_cells, uv - vec2(0.0, pad.y)).r));
		if (inside > 0.5) discard;
	}
	float macro = fbm(mod(v_world_pos.xz, 256.0) * 0.018);
	float biome = fbm(mod(v_world_pos.xz, 256.0) * 0.006 + 11.3);
	float mid = fbm(mod(v_world_pos.xz, 256.0) * 0.11);
	float micro = noise2(mod(v_world_pos.xz, 256.0) * 1.4);
	float slope = 1.0 - clamp(v_world_norm.y, 0.0, 1.0);
	float rock_mask = smoothstep(0.30, 0.52, slope + (mid - 0.5) * 0.08);
	float dirt_mask = smoothstep(0.05, 0.18, slope) * (1.0 - rock_mask * 0.7);
	float shore = shore_bounds.z > 0.0
		? texture(shore_mask, (v_world_pos.xz - shore_bounds.xy) * shore_bounds.zw).r : 0.0;
	float sand_mask = clamp(max(shore * (0.75 + 0.35 * mid), 1.0 - smoothstep(-1.5, 2.5, v_world_pos.y)), 0.0, 1.0);
	// Grass: lush meadow in sheltered low-frequency pockets, dry golden pasture on exposed ones, earthy verge on slope.
	vec3 grass = mix(grass_color_a, grass_color_b, macro);
	grass = mix(grass, grass_lush, smoothstep(0.55, 0.86, biome) * 0.85);
	grass = mix(grass, grass_dry, smoothstep(0.52, 0.16, biome) * 0.70);
	grass *= 0.86 + 0.26 * mid + 0.06 * micro;
	grass = mix(grass, dirt_color * (0.9 + 0.2 * macro), smoothstep(0.04, 0.14, slope) * 0.40);
	vec3 col = mix(grass, dirt_color * (0.85 + 0.3 * mid), dirt_mask * 0.72);
	// Crisper cliff strata: a sharper second octave bands the triplanar rock.
	float strata = triplanar_rock(mod(v_world_pos, 256.0), v_world_norm);
	float bands = triplanar_rock(mod(v_world_pos, 256.0) * 2.7, v_world_norm);
	vec3 rock = rock_color * (0.60 + 0.55 * strata + 0.20 * bands * bands);
	col = mix(col, rock, rock_mask);
	// High-altitude alpine crag strata & forest-line mottling so distant 4-8 km peaks read as weathered ridges, not smooth mounds.
	float alpine = smoothstep(65.0, 145.0, v_world_pos.y);
	if (alpine > 0.001) {
		vec2 w_alp = mod(v_world_pos.xz, 256.0);
		float y_alp = mod(v_world_pos.y, 256.0);
		float crag = fbm(vec2(w_alp.x * 0.025 + w_alp.y * 0.018, y_alp * 0.085));
		float mottle = fbm(w_alp * 0.022 + vec2(31.7, -19.4));
		vec3 treeline = vec3(0.14, 0.20, 0.13) * (0.72 + 0.50 * mottle);
		vec3 peak_rock = vec3(0.24, 0.25, 0.28) * (0.55 + 0.65 * crag + 0.25 * bands);
		float crag_mask = smoothstep(0.28, 0.68, alpine * 0.75 + slope * 1.15 + (crag - 0.5) * 0.35);
		vec3 alpine_col = mix(treeline, peak_rock, crag_mask);
		col = mix(col, alpine_col, alpine * 0.88);
	}
	col = mix(col, sand_color * (0.9 + 0.2 * micro), sand_mask * (1.0 - rock_mask));
	col *= 0.92 + 0.16 * micro;
	// Wet sand: darker and glossier at the waterline, always; rain wets everything.
	float wet_sand = sand_mask * smoothstep(0.2, 1.0, shore);
	float wet = max(wetness * 0.65, wet_sand * 0.45);
	// Rain puddles collect in flat low-frequency hollows.
	float hollow = smoothstep(0.52, 0.62, fbm(mod(v_world_pos.xz, 256.0) * 0.045 + 7.3)) * (1.0 - smoothstep(0.015, 0.05, slope));
	float puddle = wetness * hollow * (1.0 - rock_mask);
	col *= mix(1.0, 0.62, wet);
	col = mix(col, col * 0.45 + vec3(0.02, 0.025, 0.03), puddle);
	ALBEDO = col;
	ROUGHNESS = mix(mix(0.88, 0.72, max(rock_mask, alpine * 0.65)), 0.18, max(wet * 0.8, puddle));
	ROUGHNESS = mix(ROUGHNESS, 0.04, puddle);
	SPECULAR = mix(0.25, 0.65, max(wet, puddle));
	if (puddle > 0.5) NORMAL = normalize((VIEW_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xyz);
}
