// terrain_splat.gdshader — procedural terrain splat: multi-octave biome grass (dry pasture / lush meadow / verge
// soil), crisper triplanar rock strata on slopes, high-altitude alpine crags/treeline, wet sand + rain puddle glints.
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;
uniform vec3 grass_color_a : source_color = vec3(0.19, 0.27, 0.14);
uniform vec3 grass_color_b : source_color = vec3(0.27, 0.33, 0.17);
uniform vec3 grass_dry : source_color = vec3(0.42, 0.40, 0.19);
uniform vec3 grass_lush : source_color = vec3(0.13, 0.25, 0.10);
uniform vec3 dirt_color : source_color = vec3(0.32, 0.26, 0.19);
uniform vec3 rock_color : source_color = vec3(0.34, 0.34, 0.36);
uniform vec3 alpine_treeline : source_color = vec3(0.16, 0.22, 0.14);
uniform vec3 alpine_rock : source_color = vec3(0.26, 0.27, 0.30);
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
// Seamless periodic value noise: cell corners wrap on `period`, so sampling mod(world, 256) never jumps at the tile seam.
float noise2_tile(vec2 p, vec2 period) {
	vec2 i = floor(p); vec2 f = fract(p); f = f * f * (3.0 - 2.0 * f);
	float a = hash21(mod(i, period));
	float b = hash21(mod(i + vec2(1.0, 0.0), period));
	float c = hash21(mod(i + vec2(0.0, 1.0), period));
	float d = hash21(mod(i + vec2(1.0, 1.0), period));
	return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}
float fbm_tile(vec2 p, vec2 period) { float v = 0.0; float amp = 0.5; for (int i = 0; i < 4; i++) { v += amp * noise2_tile(p, period); p *= 2.0; period *= 2.0; amp *= 0.5; } return v; }

// Triplanar strata noise, periodic per projection (integer cycles over the 256 m tile) so cliff faces tile seamlessly.
float triplanar_rock(vec3 pw, vec3 n, float m) {
	vec3 w = pow(abs(n), vec3(4.0)); w /= (w.x + w.y + w.z);
	vec3 u = mod(pw, 256.0) / 256.0;
	vec2 pv = vec2(90.0, 282.0) * m; vec2 ph = vec2(90.0, 90.0) * m;
	float x = fbm_tile(vec2(u.z, u.y) * pv, pv);
	float y = fbm_tile(u.xz * ph, ph);
	float z = fbm_tile(vec2(u.x, u.y) * pv, pv);
	return x * w.x + y * w.y + z * w.z;
}

void vertex() { v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; v_world_norm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz); }

void fragment() {
	// EXP-053: 4-tap 16 m inward erosion using explicit LOD 0 so FarGround cleanly underlaps near tile borders.
	vec2 nuv = (v_world_pos.xz - near_bounds.xy) * near_bounds.zw;
	vec2 npad = vec2(16.0) * near_bounds.zw;
	float n_in = min(
		min(textureLod(near_cells, nuv + vec2(npad.x, 0.0), 0.0).r, textureLod(near_cells, nuv - vec2(npad.x, 0.0), 0.0).r),
		min(textureLod(near_cells, nuv + vec2(0.0, npad.y), 0.0).r, textureLod(near_cells, nuv - vec2(0.0, npad.y), 0.0).r));
	if (far_ground && n_in > 0.5) discard;
	// R26-C1: distant alpine slopes shade cleanly from smooth vertex normals + a broad low-frequency height
	// gradient only — no micro/scree stipple, no pixel normal jitter — so far ridges read as monumental
	// sunlit-vs-shadowed granite, not bright TV-static cutouts.
	if (far_ground) {
		float alp = smoothstep(140.0, 310.0, v_world_pos.y);
		float lit = clamp(dot(normalize(v_world_norm), normalize(vec3(0.45, 0.78, 0.35))), 0.0, 1.0);
		vec3 forest = vec3(0.20, 0.26, 0.17);
		vec3 sunlit = vec3(0.62, 0.55, 0.42);
		vec3 shadow = vec3(0.24, 0.21, 0.30);
		ALBEDO = mix(forest, mix(shadow, sunlit, lit), alp);
		ROUGHNESS = 0.9;
		SPECULAR = 0.2;
		return;
	}
	vec2 u = mod(v_world_pos.xz, 256.0) / 256.0;
	float macro = fbm_tile(u * 5.0 + 3.0, vec2(5.0));
	float biome = fbm_tile(u * 2.0, vec2(2.0));
	float mid = fbm_tile(u * 28.0, vec2(28.0));
	float micro = noise2_tile(u * 320.0, vec2(320.0));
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
	float strata = triplanar_rock(mod(v_world_pos, 256.0), v_world_norm, 1.0);
	float bands = triplanar_rock(mod(v_world_pos, 256.0), v_world_norm, 3.0);
	vec3 rock = rock_color * (0.60 + 0.55 * strata + 0.20 * bands * bands);
	col = mix(col, rock, rock_mask);
	// High-altitude alpine crag strata & treeline mottling strictly above town plateau (y > 185 m, source_color linear).
	float alpine = smoothstep(185.0, 320.0, v_world_pos.y);
	vec3 treeline = alpine_treeline * (0.72 + 0.50 * biome);
	vec3 peak_rock = alpine_rock * (0.55 + 0.60 * strata + 0.28 * bands);
	float crag_mask = smoothstep(0.28, 0.68, alpine * 0.75 + slope * 1.15 + (strata - 0.5) * 0.35);
	col = mix(col, mix(treeline, peak_rock, crag_mask), alpine * 0.88);
	// Distant ridge relief: finite-difference the strata field to fake faceted slope shading + deepen crag contrast.
	if (far_ground || alpine > 0.05) {
		float sx = triplanar_rock(mod(v_world_pos + vec3(2.0, 0.0, 0.0), 256.0), v_world_norm, 1.0) - strata;
		float sz = triplanar_rock(mod(v_world_pos + vec3(0.0, 0.0, 2.0), 256.0), v_world_norm, 1.0) - strata;
		vec3 fn = normalize(v_world_norm + vec3(-sx, 0.0, -sz) * (6.0 + 10.0 * alpine));
		NORMAL = normalize((VIEW_MATRIX * vec4(fn, 0.0)).xyz);
		col *= 0.80 + 0.40 * smoothstep(0.35, 0.65, strata); col = mix(col, vec3(0.80, 0.81, 0.83), smoothstep(0.60, 0.96, alpine) * crag_mask * 0.42);
	}
	col = mix(col, sand_color * (0.9 + 0.2 * micro), sand_mask * (1.0 - rock_mask));
	col *= 0.92 + 0.16 * micro;
	// Wet sand: darker and glossier at the waterline, always; rain wets everything.
	float wet_sand = sand_mask * smoothstep(0.2, 1.0, shore);
	float wet = max(wetness * 0.65, wet_sand * 0.45);
	// Rain puddles collect in flat low-frequency hollows.
	float hollow = smoothstep(0.52, 0.62, fbm_tile(u * 12.0 + 7.0, vec2(12.0))) * (1.0 - smoothstep(0.015, 0.05, slope));
	float puddle = wetness * hollow * (1.0 - rock_mask);
	col *= mix(1.0, 0.62, wet);
	col = mix(col, col * 0.45 + vec3(0.02, 0.025, 0.03), puddle);
	ALBEDO = col;
	ROUGHNESS = mix(mix(0.88, 0.72, max(rock_mask, alpine * 0.65)), 0.18, max(wet * 0.8, puddle));
	ROUGHNESS = mix(ROUGHNESS, 0.04, puddle);
	SPECULAR = mix(0.25, 0.65, max(wet, puddle));
	if (puddle > 0.5) NORMAL = normalize((VIEW_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xyz);
}
