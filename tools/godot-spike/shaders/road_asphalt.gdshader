// Vertex-coloured asphalt, road paint and curbs with a rain film lit by the scene.
shader_type spatial;
render_mode cull_disabled, specular_schlick_ggx;

#include "rain_film.gdshaderinc"
#include "road_library_surfaces.gdshaderinc"

uniform float rain_wetness : hint_range(0.0, 1.0) = 0.0;
global uniform float world_surface_exposure;

varying vec3 v_wpos;
varying vec4 v_col;

float hash21(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}

// Period-wrapped value noise so mod(v_wpos.xz, 256.0) tiles with exact C1 continuity (zero 256m seams).
float pnoise(vec2 p, float period) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	vec2 i0 = mod(i, period);
	vec2 i1 = mod(i + 1.0, period);
	float a = hash21(vec2(i0.x, i0.y));
	float b = hash21(vec2(i1.x, i0.y));
	float c = hash21(vec2(i0.x, i1.y));
	float d = hash21(vec2(i1.x, i1.y));
	return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

float aggregate(vec2 w, float frequency, float pixel_m) {
	float span = frequency * pixel_m;
	if (span >= 1.0) {
		return 0.5;
	}
	return mix(pnoise(w * frequency, 256.0 * frequency), 0.5, smoothstep(0.35, 1.0, span));
}

float pfbm(vec2 p, float period) {
	float v = 0.0;
	float a = 0.5;
	float per = period;
	for (int i = 0; i < 4; i++) {
		v += a * pnoise(p, per);
		p *= 2.0;
		per *= 2.0;
		a *= 0.5;
	}
	return v;
}

vec3 srgb2lin(vec3 c) {
	return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(0.04045, c));
}

void vertex() {
	v_wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_col = COLOR;
}

void fragment() {
	vec2 dx_m = dFdx(v_wpos.xz);
	vec2 dy_m = dFdy(v_wpos.xz);
	if (all(lessThan(abs(UV - vec2(2.0)), vec2(1.0)))) discard;
	vec3 base = srgb2lin(v_col.rgb);
	// The generated deck and gutter palette is neutral to blue-grey, up to 0.27 sRGB.
	// Read the encoded vertex colour before lighting conversion to keep warm concrete, verge and stone distinct.
	float peak = max(v_col.r, max(v_col.g, v_col.b));
	float warm = max(v_col.r, v_col.g) - v_col.b;
	bool isEarth = v_col.r >= 0.456 && v_col.r <= 0.484 && abs(v_col.b - 0.23) < 0.004
			&& v_col.g >= 0.255 && v_col.g <= 0.474;
	float isAsphalt = (1.0 - smoothstep(0.275, 0.31, peak)) * (1.0 - smoothstep(0.001, 0.012, warm));

	vec2 w = mod(v_wpos.xz, 256.0);
	// Fade each grain band to its mean when the pixel spans a lattice cell.
	float pixel_m = max(length(dx_m), length(dy_m));
	float cdist = distance(CAMERA_POSITION_WORLD, v_wpos);
	float coarseAgg = aggregate(w, 4.0, pixel_m);
	float medAgg = aggregate(w, 12.0, pixel_m);
	float fineGrit = aggregate(w, 28.0, pixel_m);
	float sparkle = aggregate(w, 56.0, pixel_m);
	float aggField = coarseAgg * 0.34 + medAgg * 0.34 + fineGrit * 0.22 + sparkle * 0.10;

	vec3 col = base;
	float rough = 0.84;
	float spec = 0.5;
	float close = 1.0 - smoothstep(4.0, 38.0, cdist);

	// Weather painted road markings subtly with underlying coarse tarmac grit so paint sits naturally on asphalt.
	if (!isEarth && isAsphalt < 0.999) {
		float paintWear = (aggField - 0.5) * 0.10;
		col = max(base * (1.0 + paintWear), vec3(0.0));
		rough = clamp(0.76 + (0.5 - fineGrit) * 0.14, 0.62, 0.92);

		// Lane stripes, crosswalks and stop bars have distinct vertex colours from the tactile pads.
		bool white_stripe = v_col.r >= 0.815 && v_col.r <= 0.905 && v_col.b >= v_col.r - 0.004 &&
				v_col.b - v_col.r < 0.036 && abs(v_col.g - v_col.r) < 0.017;
		bool yellow_stripe = distance(v_col.rgb, vec3(0.92, 0.74, 0.18)) < 0.014;
		if (white_stripe || yellow_stripe) {
			float street_age = pnoise(w * 0.125 + vec2(3.2, 15.6), 32.0);
			street_age = mix(0.08 + 0.78 * street_age, 1.0, world_surface_exposure);
			float abrasion = pnoise(w, 256.0) * 0.58 + coarseAgg * 0.23 + fineGrit * 0.19;
			float onset = mix(0.80, 0.50, street_age);
			float chips = smoothstep(onset, onset + 0.13, abrasion);
			float worn = street_age * (0.08 + 0.81 * chips);
			vec3 exposed = terrain_turf_color(asphalt_albedo, terrain_turf_projection(v_wpos.xz, dx_m, dy_m));
			col = mix(col, exposed, worn);
			rough = mix(rough, 0.91, worn);
		}

		// Road mesh kerb caps and vertical faces use separate safety-yellow tags.
		bool kerb_cap = distance(v_col.rgb, vec3(0.80, 0.62, 0.17)) < 0.011;
		bool kerb_face = distance(v_col.rgb, vec3(0.80, 0.62, 0.17) * 0.76) < 0.011;
		if (kerb_cap || kerb_face) {
			vec3 face_world = abs(cross(dFdx(v_wpos), dFdy(v_wpos)));
			vec2 kerb_m = kerb_cap ? v_wpos.xz : vec2(face_world.x > face_world.z ? v_wpos.z : v_wpos.x, v_wpos.y);
			vec2 kd = dFdx(kerb_m), ke = dFdy(kerb_m);
			// A long scuffed section contains smaller chips; the cap takes more abrasion.
			float wear = pnoise(v_wpos.xz * 0.65, 256.0) * 0.55 + aggregate(mod(kerb_m, 256.0), 12.0, max(length(kd), length(ke))) * 0.45;
			float chips = smoothstep(0.53, 0.70, wear + (kerb_cap ? 0.04 : 0.0) + 0.12 * world_surface_exposure);
			vec2 uv = kerb_m * 0.25;
			vec3 raw = textureGrad(walk_albedo, uv, kd * 0.25, ke * 0.25).rgb;
			vec4 slab = textureGrad(walk_mask, uv, kd * 0.25, ke * 0.25);
			col = mix(col * 0.88, raw, chips);
			rough = mix(rough, 1.0 - slab.a, chips);
			AO = mix(1.0, slab.g, chips);
			METALLIC = slab.r * chips;
		}

		// Streamed sidewalks grade from warm grey curb tops (0.45 red) to paler slabs (0.51–0.54).
		// Follow that cross-section around bends; the hue gate excludes grass, asphalt and painted curbs.
		float concrete = smoothstep(0.40, 0.44, v_col.r) * (1.0 - smoothstep(0.54, 0.56, v_col.r))
				* (1.0 - smoothstep(0.005, 0.014, abs(v_col.r - v_col.g - 0.01)))
				* (1.0 - smoothstep(0.009, 0.022, abs(v_col.r - v_col.b - 0.035)));
		if (concrete > 0.0) {
			// Planar projection preserves the registered 4 m slab scale across curved road pieces.
			vec2 walk_uv = v_wpos.xz * 0.25;
			vec4 slab = textureGrad(walk_mask, walk_uv, dx_m * 0.25, dy_m * 0.25);
			vec3 paving = textureGrad(walk_albedo, walk_uv, dx_m * 0.25, dy_m * 0.25).rgb;
			col = mix(col, paving, concrete);
			rough = mix(rough, 1.0 - slab.a, concrete);
			AO = mix(1.0, slab.g, concrete);
			METALLIC = slab.r * concrete;
			if (pixel_m < 0.2) {
				vec2 slope = terrain_normal_slope(textureGrad(walk_normal, walk_uv, dx_m * 0.25, dy_m * 0.25).rg);
				NORMAL = road_detail_normal(NORMAL, mat3(VIEW_MATRIX), slope, 0.35 * concrete);
			}
			float curb = 1.0 - smoothstep(0.45, 0.53, v_col.r);
			float deposits = pnoise(w * 0.5, 128.0) + (coarseAgg - 0.5) * 0.34;
			float cover = concrete * curb * smoothstep(0.50, 0.80, deposits + 0.25 * world_surface_exposure);
			float moss = smoothstep(0.40, 0.73, pnoise(w * 0.125 + vec2(9.0, 7.0), 32.0));
			vec3 patina = srgb2lin(mix(vec3(0.30, 0.255, 0.20), vec3(0.23, 0.29, 0.18), moss));
			col = mix(col, patina, cover * 0.78);
			rough = mix(rough, 0.93, cover);
		}
	}

	// Local roads have a planted verge between the kerb and sidewalk. Both streamed
	// colour variants share the terrain turf projection, including its mip gradients.
	bool is_verge = v_col.r > 0.218 && v_col.r < 0.251 && v_col.g > 0.328 && v_col.g < 0.37
			&& v_col.b > 0.15 && v_col.b < 0.228;
	if (is_verge) {
		TerrainTurfUV verge_uv = terrain_turf_projection(v_wpos.xz, dx_m, dy_m);
		vec4 surface = terrain_layer_mask(verge_mask, verge_uv);
		col = terrain_turf_color(verge_albedo, verge_uv);
		rough = 1.0 - surface.a;
		AO = surface.g;
		METALLIC = surface.r;
		float detail = 1.0 - smoothstep(0.035, 0.20, pixel_m);
		NORMAL = road_detail_normal(NORMAL, mat3(VIEW_MATRIX), terrain_resolved_detail(verge_normal, verge_uv, detail), 0.4 * detail);
	}

	if (isAsphalt > 0.001) {
		float mottle = pfbm(w * 0.25, 64.0);
		float patchField = pfbm(w * 0.125 + vec2(9.0, 5.0), 32.0);
		float repairPatch = smoothstep(0.60, 0.72, patchField); // dark cold-patch repair zones
		float oilWear = smoothstep(0.42, 0.68, pfbm(w * 0.5 + vec2(17.0, 11.0), 128.0));

		// These repair fields do not make a whole number of cycles per tile. Wrap their lattice keys in pnoise.
		vec2 street_m = v_wpos.xz;
		float seamMask = smoothstep(0.42, 0.74, pnoise(street_m * 0.012 + vec2(3.7, 8.1), 256.0));
		float seam = 1.0 - smoothstep(0.0, 0.012, abs(pfbm(w * 0.5, 128.0) - 0.5));
		float tarCrack = clamp(seam * seamMask, 0.0, 1.0) * 0.20;
		// S1-PASS10: finer warped hairline sealed-tar ribbon network, smooth smoothstep ridge (zero salt-and-pepper static).
		float warp = pnoise(street_m * 0.08 + vec2(2.3, 6.1), 256.0);
		float hair = (1.0 - smoothstep(0.0, 0.006, abs(pfbm(street_m * 0.35 + warp * 2.0 + vec2(4.0, 1.0), 64.0) - 0.5))) * seamMask;
		tarCrack = clamp(tarCrack + hair * 0.14, 0.0, 1.0);

		// Wet aggregate has stronger mineral contrast.
		float cK = mix(0.45, 1.0, smoothstep(0.0, 0.35, rain_wetness));
		float aggS = mix(0.5, coarseAgg, cK) * 0.34 + mix(0.5, medAgg, cK) * 0.34 + fineGrit * 0.22 + sparkle * 0.10;
		float dryK = 1.0 - smoothstep(0.35, 0.65, rain_wetness);
		// Base asphalt tone + high-definition quartz/basalt mineral flecks at player close-up distance.
		vec3 aspTone = srgb2lin(mix(vec3(0.255, 0.260, 0.274), vec3(0.236, 0.236, 0.238), dryK));
		vec3 asph = aspTone * (0.84 + 0.34 * aggS);
		float lightFleck = smoothstep(0.78, 0.94, sparkle) * 0.16 * cK * (1.0 - dryK);
		float darkPit = (1.0 - smoothstep(0.06, 0.22, fineGrit)) * 0.14;
		asph *= (1.0 + lightFleck - darkPit);
		// S1-PASS7: close-range aggregate tonal grain kept gentle (±0.03 smooth interpolated noise2) so foreground
		// tarmac reads silky, never salt-and-pepper sparkle. Was ±0.18/±0.12 of high-freq pnoise = pixel static.
		asph *= 1.0 + close * smoothstep(0.85, 0.98, sparkle) * 0.03;
		asph *= 1.0 - close * (1.0 - smoothstep(0.04, 0.18, fineGrit)) * 0.03;
		asph *= 0.92 + mix(0.16, 0.04, dryK) * mottle;
		asph = mix(asph, asph * 0.76, repairPatch);
		asph = mix(asph, asph * 0.87, oilWear * 0.55 * cK);
		// Dark bituminous tar-sealant seams along cracks
		asph = mix(asph, srgb2lin(vec3(0.115, 0.118, 0.126)), tarCrack * 0.72);
		asph = max(asph, srgb2lin(vec3(0.155)));

		TerrainTurfUV road_uv = terrain_turf_projection(v_wpos.xz, dx_m, dy_m);
		vec3 aggregate_color = terrain_turf_color(asphalt_albedo, road_uv);
		vec4 surface = terrain_layer_mask(asphalt_mask, road_uv);
		// Preserve the repaired areas and blend in the library's measured aggregate and binder.
		asph = mix(asph, aggregate_color * (0.90 - 0.18 * repairPatch - 0.12 * tarCrack), 0.58);
		float r = 1.0 - surface.a;
		float detail = isAsphalt * (1.0 - smoothstep(0.035, 0.20, pixel_m));
		vec2 slope = terrain_resolved_detail(asphalt_normal, road_uv, detail);
		NORMAL = road_detail_normal(NORMAL, mat3(VIEW_MATRIX), slope, detail * 0.34);
		AO = mix(1.0, surface.g, isAsphalt);
		METALLIC = surface.r * isAsphalt;
		// S1-PASS18: gentle sunlit-warm vs shadow-cool tonal split across the broad low-freq mottle so dry
		// daylight tarmac gains subtle depth (dryK-gated, smooth pfbm -> zero speckle; Storm stays bit-identical).
		asph *= mix(vec3(1.0), mix(vec3(0.975, 0.985, 1.015), vec3(1.025, 1.010, 0.965), mottle), dryK * 0.5);
		// S1-PASS5: fine repaired tar-patch contrast — crisp darker rectangular resurfacing patches on dry lanes (dryK-gated).
		float tarPatch = smoothstep(0.62, 0.66, pfbm(street_m * 0.09 + vec2(5.0, 19.0), 32.0));
		asph *= 1.0 - tarPatch * 0.10 * dryK;
		float aged = pfbm(street_m * 0.04 + vec2(31.0, 13.0), 32.0);
		asph *= 1.0 + (aged - 0.5) * 0.12 * dryK;
		// S1-PASS28: dry curbside gutter grime + aggregate roughness contrast so dry lanes sit grounded against curbs & yards (reuses warp/coarseAgg, zero new taps).
		float gutterDry = smoothstep(0.34, 0.66, warp) * dryK;
		asph *= 1.0 - gutterDry * 0.12;
		r = clamp(r + (coarseAgg - 0.5) * 0.12 * dryK + gutterDry * 0.05, 0.55, 0.95);

		col = mix(col, asph, isAsphalt);
		rough = mix(rough, r, isAsphalt);
		spec = mix(spec, 0.16, isAsphalt);
	}

	float rut = 0.0;
	if (isEarth) {
		// Eroded verges expose the actual grass, gravel or graded lot underneath the track.
		float verge = clamp((v_col.g - 0.36) / 0.11, 0.0, 1.0);
		float cover = 0.50 + (aggregate(w, 0.75, pixel_m) - 0.5) * 0.55
				+ (aggregate(w, 2.75, pixel_m) - 0.5) * 0.48 + (medAgg - 0.5) * 0.35;
		if (verge > clamp(cover, 0.02, 0.98)) { discard; }
		TerrainTurfUV road_uv = terrain_turf_projection(v_wpos.xz, dx_m, dy_m);
		rut = clamp((0.36 - v_col.g) * 10.0, 0.0, 1.0);
		// The road builder encodes the five-metre graded junction approach in red.
		float apron = smoothstep(0.0, 1.0, (0.48 - v_col.r) / 0.02);
		float earth = mix(0.28 + 0.42 * coarseAgg + rut * 0.32, 0.07 + 0.10 * coarseAgg, apron);
		vec4 surface = mix(terrain_layer_mask(gravel_mask, road_uv), terrain_layer_mask(mud_mask, road_uv), earth);
		col = mix(terrain_turf_color(gravel_albedo, road_uv), terrain_turf_color(mud_albedo, road_uv), earth);
		col *= 1.0 - 0.16 * rut;
		rough = 1.0 - surface.a;
		spec = 0.32;
		float detail = (1.0 - smoothstep(0.035, 0.20, pixel_m)) * (0.54 - 0.23 * rut);
		vec2 slope = mix(terrain_resolved_detail(gravel_normal, road_uv, detail),
				terrain_resolved_detail(mud_normal, road_uv, detail), earth);
		NORMAL = road_detail_normal(NORMAL, mat3(VIEW_MATRIX), slope, detail);
		AO = surface.g;
		METALLIC = surface.r;
	}

	if (rain_wetness > 0.35) {
		// Exported decks use +Y normals. Recover their grade for wet reflections and pooling.
		vec3 up_view = VIEW_MATRIX[1].xyz;
		vec3 face = cross(dFdx(VERTEX), dFdy(VERTEX));
		face *= inversesqrt(max(dot(face, face), 1e-20));
		if (dot(face, NORMAL) < 0.0) {
			face = -face;
		}
		float film = smoothstep(0.35, 0.95, rain_wetness);
		float gutter = pnoise(w * 0.0625 + vec2(3.0, 9.0), 16.0);
		float hollow = pfbm(w * 0.09375 + vec2(11.0, 7.0), 24.0);
		float level = smoothstep(0.965, 0.998, dot(face, up_view));
		float pool = level * smoothstep(0.36, 0.66, hollow + (gutter - 0.5) * 0.32 + rut * 0.25);
		apply_rain_film(col, rough, spec, film, pool);

		float deck = smoothstep(0.99, 0.999, dot(NORMAL, up_view));
		vec3 wet_normal = mix(NORMAL, face, deck);
		vec3 water_normal = mat3(VIEW_MATRIX) * puddle_normal(v_wpos.xz, pixel_m, TIME);
		NORMAL = normalize(mix(NORMAL, mix(wet_normal, water_normal, pool), film));
	}
	ALBEDO = col;
	ROUGHNESS = rough;
	SPECULAR = spec;
}
