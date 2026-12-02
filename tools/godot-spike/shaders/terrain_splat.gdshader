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
uniform vec3 far_forest : source_color = vec3(0.17, 0.24, 0.14);
uniform vec3 far_sunlit : source_color = vec3(0.46, 0.41, 0.34);
uniform vec3 far_shadow : source_color = vec3(0.18, 0.19, 0.26);
uniform vec3 sand_color : source_color = vec3(0.46, 0.42, 0.31);
uniform float wetness : hint_range(0.0, 1.0) = 0.0;
uniform vec4 editable_chunk_rects[8];
uniform int editable_chunk_count = 0;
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
	vec3 an = abs(n); vec3 w = an * an; w *= w; w /= (w.x + w.y + w.z);
	vec3 u = mod(pw, 256.0) / 256.0;
	vec2 pv = vec2(90.0, 282.0) * m; vec2 ph = vec2(90.0, 90.0) * m;
	float x = fbm_tile(vec2(u.z, u.y) * pv, pv);
	float y = fbm_tile(u.xz * ph, ph);
	float z = fbm_tile(vec2(u.x, u.y) * pv, pv);
	return x * w.x + y * w.y + z * w.z;
}

// MicroSplat-style height blend: sharpens a linear weight `t` (0..1 toward B) by each layer's heightfield
// (reusing the already-computed mid/micro/strata/macro noise — zero extra octaves) so the taller surface
// punches crisply through the seam: grass tufts poke through dirt/sand, rock strata ledges through grass.
float height_blend(float t, float hA, float hB, float contrast) {
	float a = hA + (1.0 - t);
	float b = hB + t;
	float m = max(a, b) - contrast;
	float wa = max(a - m, 0.0);
	float wb = max(b - m, 0.0);
	return wb / (wa + wb + 1e-5);
}

void vertex() { v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; v_world_norm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz); }

void fragment() {
	for (int i = 0; i < editable_chunk_count; i++) {
		vec4 r = editable_chunk_rects[i];
		if (v_world_pos.x >= r.x && v_world_pos.x <= r.z && v_world_pos.z >= r.y && v_world_pos.z <= r.w) { discard; }
	}
	// EXP-053: 4-tap 16 m inward erosion using explicit LOD 0 so FarGround cleanly underlaps near tile borders.
	vec2 nuv = (v_world_pos.xz - near_bounds.xy) * near_bounds.zw;
	vec2 npad = vec2(16.0) * near_bounds.zw;
	float n_in = min(
		min(textureLod(near_cells, nuv + vec2(npad.x, 0.0), 0.0).r, textureLod(near_cells, nuv - vec2(npad.x, 0.0), 0.0).r),
		min(textureLod(near_cells, nuv + vec2(0.0, npad.y), 0.0).r, textureLod(near_cells, nuv - vec2(0.0, npad.y), 0.0).r));
	if (far_ground && n_in > 0.5) discard;
	// R26-C1: distant alpine slopes shade cleanly from smooth vertex normals + a broad low-frequency height
	// gradient only — no micro/scree stipple, no pixel normal jitter, and no illegal return in fragment().
	if (far_ground) {
		float alp = smoothstep(140.0, 310.0, v_world_pos.y);
		float lit = clamp(dot(normalize(v_world_norm), normalize(vec3(0.45, 0.78, 0.35))), 0.0, 1.0);
		// R34-C1: broad wrapped macro relief so sculpted shoulders catch the low golden-hour sun and gullies sink into blue haze.
		vec2 fw = mod(v_world_pos.xz, 256.0) * (1.0 / 256.0);
		float macro = fbm_tile(fw, vec2(1.0));
		float ridge_lit = clamp(lit * mix(0.80, 1.20, macro), 0.0, 1.0);
		// R36-C1: steep high far slopes must read through golden-hour haze — dark slate cliff
		// facets in shadow, warm sunlit scree on lit crests, contrast sharpened by steepness.
		float slope = clamp(1.0 - normalize(v_world_norm).y, 0.0, 1.0);
		float facet = smoothstep(0.35, 0.80, slope) * alp;
		ridge_lit = clamp(mix(ridge_lit, ridge_lit * ridge_lit * (3.0 - 2.0 * ridge_lit), facet), 0.0, 1.0);
		vec3 fcol = mix(far_forest, mix(far_shadow, far_sunlit, ridge_lit), alp);
		// S1-PASS25: meadow->woodland tonal drift on distant hills (reuses macro fbm, zero new taps) so Probe 15 sunlit slopes read layered, not flat green.
		fcol *= mix(vec3(0.90, 0.98, 0.88), vec3(1.08, 1.04, 0.95), macro);
		vec3 cliff = mix(alpine_rock * 0.62, far_sunlit * 1.12, ridge_lit);
		fcol = mix(fcol, rock_color, alp * macro * 0.18);
		fcol = mix(fcol, cliff, facet * mix(0.35, 0.85, macro));
		// R37-C1: pre-fog side-lit alpine relief — deepen shadowed gullies to cool violet-slate and warm sunlit ridge
		// spurs so the far mountain face punches through golden-hour haze while the base (y < 80 m) stays softly hazy.
		float relief = smoothstep(80.0, 95.0, v_world_pos.y);
		float side = dot(normalize(v_world_norm), normalize(vec3(0.45, 0.78, 0.35)));
		float shade = smoothstep(0.15, -0.10, side) * relief;
		float sunlit = smoothstep(0.35, 0.75, side) * relief;
		fcol = mix(fcol, vec3(0.19, 0.17, 0.27), shade * 0.55);
		fcol = mix(fcol, far_sunlit * 1.15, sunlit * 0.45);
		// R41-C1: sharpen lit/shaded rock-facet contrast only on steep high crags so serrated alpine
		// peaks catch bright golden-hour faces against crisp dark-slate shaded gullies.
		float crag_hi = slope * smoothstep(170.0, 300.0, v_world_pos.y);
		fcol = mix(fcol, mix(vec3(0.16, 0.15, 0.22), alpine_rock * 1.25, sunlit), crag_hi * 0.55);
		// R45-C1: deepen the tallest central peaks (y > 120 m) into rich slate-granite / warm alpine shadow so summit ridges separate from the pale golden-hour sky; lower hills & town untouched.
		float peak_hi = smoothstep(120.0, 210.0, v_world_pos.y);
		float peak_tone = mix(0.58, 0.72, smoothstep(-0.1, 0.5, side));
		fcol *= mix(1.0, peak_tone, peak_hi);
		// R46-C1: cut a bold crisp crest silhouette — deepen summit rock faces to dark slate-basalt and sink shadowed gullies above 115 m so the central peaks & the saddle between them separate sharply from the bright golden-hour sky; lower hills & town untouched.
		float crest_hi = smoothstep(115.0, 180.0, v_world_pos.y);
		float crest_tone = mix(0.44, 0.60, smoothstep(-0.2, 0.6, side));
		fcol *= mix(1.0, crest_tone, crest_hi);
		EMISSION = far_sunlit * (sunlit * 0.10);
		fcol *= mix(1.0, 0.68, wetness * 0.65);
		ALBEDO = clamp(fcol, vec3(0.0), vec3(0.92));
		ROUGHNESS = mix(0.90, 0.55, wetness * 0.65);
		SPECULAR = 0.20;
	} else {
		vec2 u = mod(v_world_pos.xz, 256.0) / 256.0;
		// Stochastic dual-scale anti-tiling: a 90-degree axis-swapped second octave (period stays integer -> seamless)
		// decorrelates the primary field so no visible grid repeat reads across meadow, dry grass or forest floor.
		float macro = 0.6 * fbm_tile(u * 5.0 + 3.0, vec2(5.0)) + 0.4 * fbm_tile(vec2(u.y, -u.x) * 7.0 + 1.0, vec2(7.0));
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
		// Broad countryside patchwork (~30-120 m): clover-green flushes and rich-loam drift across open hillsides.
		float patch = fbm_tile(u * 3.0 + 11.0, vec2(3.0));
		grass = mix(grass, grass_lush * 1.08, smoothstep(0.58, 0.90, patch) * 0.35);
		grass = mix(grass, mix(grass, dirt_color, 0.4), smoothstep(0.42, 0.10, patch) * 0.30);
		grass = mix(grass, grass_lush, smoothstep(0.55, 0.86, biome) * 0.85);
		grass = mix(grass, grass_lush, smoothstep(0.12, 0.6, shore) * 0.25); // moist lush verge near the waterline
		grass = mix(grass, grass_dry, smoothstep(0.52, 0.16, biome) * 0.70);
		// S1-PASS16: coastal marram-dune belt — pale dry dune grass just above the wet sand, easing into lush lawn by
		// ~4.2 m (continuous smoothstep, zero hash) so the shoreline reads as one dune gradient, not a hard contour ring.
		float dune = smoothstep(1.6, 2.6, v_world_pos.y) * (1.0 - smoothstep(3.2, 4.2, v_world_pos.y)) * (1.0 - rock_mask) * (1.0 - sand_mask);
		grass = mix(grass, grass_dry, dune * 0.45);
		grass *= 0.86 + 0.26 * mid + 0.06 * micro;
		// S1-PASS10: warm clover/dry-grass meadow mottling (12 m & 3 m) so flat lawns read organic & sunlit, not flat green.
		float flatYard = 1.0 - smoothstep(0.04, 0.16, slope);
		float meadow12 = fbm_tile(u * 21.0 + 2.0, vec2(21.0));
		float meadow3 = fbm_tile(u * 85.0 + 6.0, vec2(85.0));
		grass = mix(grass, grass * vec3(1.10, 1.06, 0.80), smoothstep(0.52, 0.80, meadow12) * flatYard * 0.30); // warm dry clover flush
		grass = mix(grass, grass_lush * 1.06, smoothstep(0.60, 0.85, meadow3) * flatYard * 0.18); // fine green clover speckle
		// S1-PASS17: ultra-subtle warm dry-clover/sun-dappled tonal richness on sunlit meadow flats (+/-0.03 continuous fbm, zero speckle).
		float cloverRich = (fbm_tile(u * 7.0 + 13.0, vec2(7.0)) - 0.5) * 0.06 * flatYard;
		grass *= vec3(1.0 + cloverRich * 1.1, 1.0 + cloverRich, 1.0 + cloverRich * 0.7); // warm-biased drift, ~+/-0.03
		grass = mix(grass, dirt_color * (0.9 + 0.2 * macro), smoothstep(0.04, 0.14, slope) * 0.40);
		vec3 col = mix(grass, dirt_color * (0.85 + 0.3 * mid), height_blend(dirt_mask * 0.72, mid, macro, 0.25));
		// Crisper cliff strata: a sharper second octave bands the triplanar rock.
		vec3 wmod3 = mod(v_world_pos, 256.0);
		float strata = triplanar_rock(wmod3, v_world_norm, 1.0);
		float bands = triplanar_rock(wmod3, v_world_norm, 3.0);
		vec3 rock = rock_color * (0.60 + 0.55 * strata + 0.20 * bands * bands);
		col = mix(col, rock, height_blend(rock_mask, mid, strata, 0.22));
		// S1-PASS10/14: steep cliff strata math — flat inland grass (slope<=0.25) skips the sin/fbm taps entirely.
		float cliffFace = 0.0;
		if (slope > 0.25) {
			cliffFace = smoothstep(0.45, 0.62, slope);
			float strataBand = 0.5 + 0.5 * sin(v_world_pos.y * 2.3 + strata * 4.0);
			col = mix(col, col * mix(vec3(0.80, 0.76, 0.70), vec3(1.06, 1.03, 0.98), smoothstep(0.42, 0.58, strataBand)), cliffFace * 0.5);
			float seamTone = smoothstep(0.38, 0.62, fbm_tile(u * 16.0 + 9.0, vec2(16.0)) + (strata - 0.5) * 0.30);
			col = mix(col, col * mix(vec3(1.10, 1.00, 0.80), vec3(0.72, 0.70, 0.68), seamTone), cliffFace * 0.32);
		}
		// S1-PASS5: cool moss/olive lichen pockets tucked into shaded upward-angled rock shelves (not sheer faces).
		float moss = rock_mask * smoothstep(0.2, 0.65, v_world_norm.y) * smoothstep(0.45, 0.75, fbm_tile(u * 9.0 + 4.0, vec2(9.0)));
		col = mix(col, vec3(0.16, 0.22, 0.12), moss * 0.45);
		// Crisp scree/talus gravel apron on the grass->cliff transition (slope 0.34..0.68).
		float scree = smoothstep(0.34, 0.50, slope) * (1.0 - smoothstep(0.58, 0.68, slope)) * (1.0 - rock_mask * 0.5);
		vec3 gravel = mix(dirt_color, rock_color, 0.5) * (0.7 + 0.5 * mid + 0.2 * micro);
		col = mix(col, gravel, scree * 0.6);
		// High-altitude alpine crag strata & treeline mottling strictly above town plateau (y > 185 m, source_color linear).
		float alpine = smoothstep(185.0, 320.0, v_world_pos.y);
		vec3 treeline = alpine_treeline * (0.72 + 0.50 * biome);
		vec3 peak_rock = alpine_rock * (0.55 + 0.60 * strata + 0.28 * bands);
		float crag_mask = smoothstep(0.28, 0.68, alpine * 0.75 + slope * 1.15 + (strata - 0.5) * 0.35);
		col = mix(col, mix(treeline, peak_rock, crag_mask), alpine * 0.88);
		col = mix(col, sand_color * (0.9 + 0.2 * micro), height_blend(sand_mask * (1.0 - rock_mask), mid, micro, 0.30));
		col *= 0.92 + 0.16 * micro;
		// Crevice AO: steep rock faces and valley gullies sink their strata creases into soft contact shadow.
		float crevice = smoothstep(0.34, 0.62, slope) * (1.0 - smoothstep(0.34, 0.52, strata));
		col *= 1.0 - crevice * 0.34;
		// S1-PASS4: slope-aspect tint — sun-facing slopes lean warm golden-ochre, shaded faces cool moss-slate.
		// Scaled by slope so flat town lots (slope~0) stay neutral; crisper strata-crevice AO on steep rock.
		float aspect = dot(normalize(v_world_norm), normalize(vec3(0.45, 0.78, 0.35)));
		float aspAmt = smoothstep(0.08, 0.45, slope);
		col = mix(col, col * vec3(1.10, 1.05, 0.88), smoothstep(0.10, 0.60, aspect) * aspAmt * 0.35);
		col = mix(col, col * vec3(0.86, 0.94, 1.06), smoothstep(0.10, -0.30, aspect) * aspAmt * 0.35);
		// S1-PASS12: broad rolling-hill relief on the gentle grassy slopes the slope-gated aspect tint above skips —
		// sun-facing ridge brows warm & lift, shaded valley hollows sink to a cooler ambient so towns sit in
		// painterly hills, not a uniform lime-olive slope (keyed on v_world_norm.y & aspect, zero speckle).
		float grassHill = (1.0 - rock_mask) * (1.0 - sand_mask) * smoothstep(0.55, 0.92, v_world_norm.y);
		col = mix(col, col * vec3(1.06, 1.04, 0.95), smoothstep(0.0, 0.6, aspect) * grassHill * 0.26);
		col *= 1.0 - smoothstep(0.4, -0.2, aspect) * grassHill * 0.14;
		col *= 1.0 - smoothstep(0.40, 0.70, slope) * (1.0 - smoothstep(0.30, 0.55, bands)) * 0.22;
		// Wet sand: darker and glossier at the waterline, always; rain wets everything.
		float wet_sand = sand_mask * smoothstep(0.2, 1.0, shore);
		// S1-PASS10: damp wet shoreline right at sea level — sand darkens & smooths as it meets the water (y < 1.65).
		// Only near sea level matters (smoothstep is 0 above 1.65 m); inland terrain skips it.
		float shoreWet = 0.0;
		if (v_world_pos.y < 5.0) shoreWet = sand_mask * (1.0 - smoothstep(0.2, 1.65, v_world_pos.y));
		float wet = max(max(wetness * 0.65, wet_sand * 0.45), shoreWet * 0.55);
		// Rain puddles collect in flat low-frequency hollows.
		float hollow = smoothstep(0.52, 0.62, fbm_tile(u * 12.0 + 7.0, vec2(12.0))) * (1.0 - smoothstep(0.015, 0.05, slope));
		float puddle = smoothstep(0.35, 0.55, wetness) * hollow * (1.0 - rock_mask);
		col *= mix(1.0, 0.62, wet);
		col = mix(col, col * 0.45 + vec3(0.02, 0.025, 0.03), puddle);
		// S1-PASS28: narrow tide-line damp band — extra satin darkening right where wet sand meets dry dune grass, smoothly (reuses shoreWet, zero new taps).
		col *= mix(1.0, 0.88, shoreWet);
		// S1-PASS3: razor-sharp close-range (<38 m) ground tactility under the player's boots — ultra-fine grass
		// blade clusters, clover flush and pebble speckle, fading with distance so the overview stays natural.
		float cdist = distance(CAMERA_POSITION_WORLD, v_world_pos);
		// Blade/clover/pebble micro-detail fades out by 38 m — skip its 3 high-freq noise taps beyond 45 m.
		if (cdist < 45.0) {
			float close = smoothstep(38.0, 4.0, cdist) * (1.0 - rock_mask) * (1.0 - sand_mask) * (1.0 - puddle);
			float blades = noise2_tile(u * 1400.0, vec2(1400.0));
			float clover = noise2_tile(u * 760.0 + 5.0, vec2(760.0));
			float pebble = noise2_tile(u * 2200.0 + 2.0, vec2(2200.0));
			col = mix(col, grass_lush * 1.10, close * smoothstep(0.60, 0.90, blades) * 0.30);
			col = mix(col, grass_lush * 0.82, close * smoothstep(0.70, 0.95, clover) * 0.18);
			col = mix(col, rock_color * 0.90, close * smoothstep(0.82, 0.97, pebble) * 0.22);
		}
		// S1-PASS5: gentle grazing-angle sunlit sheen on dry meadow grass — subtle warm rim, never blown out.
		float grazeV = 1.0 - clamp(dot(normalize(v_world_norm), normalize(CAMERA_POSITION_WORLD - v_world_pos)), 0.0, 1.0);
		float grassDry = (1.0 - rock_mask) * (1.0 - sand_mask) * smoothstep(0.52, 0.16, biome);
		col += vec3(0.05, 0.045, 0.02) * (grazeV * grazeV * grazeV) * grassDry;
		ALBEDO = clamp(col, vec3(0.0), vec3(0.92));
		ROUGHNESS = mix(mix(0.96, 0.80, max(rock_mask, alpine * 0.65)), 0.18, max(wet * 0.8, puddle));
		ROUGHNESS = mix(ROUGHNESS, 0.04, puddle);
		// S1-PASS10: damp sand at the waterline keeps a matte-satin 0.38..0.55, not a glassy puddle.
		ROUGHNESS = mix(ROUGHNESS, clamp(0.55 - shoreWet * 0.17, 0.38, 0.55), shoreWet);
		// S1-PASS14: rained cliff rock/soil softens to a damp satin 0.42..0.60 (wetness > 0.1) while dry ground stays earthy matte 0.78..0.96.
		ROUGHNESS = mix(ROUGHNESS, clamp(0.60 - wetness * 0.18, 0.42, 0.60), cliffFace * smoothstep(0.1, 0.5, wetness));
		SPECULAR = mix(0.25, 0.65, max(wet, puddle));
		SPECULAR = mix(SPECULAR, 0.68, shoreWet); // S1-PASS28: tide-line wet sand takes a low satin specular so the damp band reads mirror-wet against dry dune grass.
		// Tactile tangent-free micro-relief: perturb the shading normal from the aggregate heightfield via screen-space
		// derivatives (no tangent/UV needed) so grass tufts, gravel grain and cliff ledges catch raking sunlight.
		// S1-PASS7: heightfield for the derivative uses ONLY smooth continuous fbm_tile fields (mid, strata). The old
		// high-freq noise2_tile terms (micro 320x, blades 1400x, pebble 2200x) aliased under dFdx into pixel static.
		float hgt = mid * 0.55 + strata * 0.20;
		vec3 dpx = dFdx(v_world_pos);
		vec3 dpy = dFdy(v_world_pos);
		float det = dot(dpx, cross(dpy, v_world_norm));
		vec3 surfGrad = abs(det) > 1e-6
			? clamp((dFdx(hgt) * cross(dpy, v_world_norm) + dFdy(hgt) * cross(v_world_norm, dpx)) / det, vec3(-0.08), vec3(0.08)) : vec3(0.0);
		float bumpAmt = mix(0.6, 1.5, max(rock_mask, alpine * 0.6)) * (1.0 - puddle);
		vec3 pn = normalize(v_world_norm - bumpAmt * surfGrad);
		pn = normalize(mix(pn, vec3(0.0, 1.0, 0.0), puddle * 0.9));
		NORMAL = normalize((VIEW_MATRIX * vec4(pn, 0.0)).xyz);
	}
}
