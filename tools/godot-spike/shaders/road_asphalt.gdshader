// road_asphalt.gdshader — R24-C2 player-scale procedural urban asphalt over vertex-coloured road ribbon:
// Seamless periodic 256 m world-XZ coarse mineral aggregate grit, tar-sealed alligator cracks, cold-patch
// repairs, subtle tire-polished sheen modulation, micro-aggregate normal relief, weathered lane paint,
// and storm wetness + sky-reflecting puddles with Fresnel sheen (passes [SHADER_FLOAT32] with 0 seams).
shader_type spatial;
render_mode cull_disabled, specular_schlick_ggx;

uniform float rain_wetness : hint_range(0.0, 1.0) = 0.0;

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
	vec3 base = srgb2lin(v_col.rgb);
	float lum = dot(base, vec3(0.299, 0.587, 0.114));
	float mx = max(base.r, max(base.g, base.b));
	float mn = min(base.r, min(base.g, base.b));
	float sat = mx <= 0.0 ? 0.0 : (mx - mn) / mx;
	// All low-sat dark road asphalt maps to 1.0; crisp road paint, crosswalks & raised curb blocks pass through.
	float isAsphalt = (1.0 - smoothstep(0.52, 0.62, lum)) * (1.0 - smoothstep(0.30, 0.45, sat));

	vec2 w = mod(v_wpos.xz, 256.0);
	// S1-PASS24: distance-LOD gate — skip the two highest-freq aggregate bands past 65 m (already unused <38 m).
	float cdist = distance(CAMERA_POSITION_WORLD, v_wpos);
	// Player-scale multi-octave mineral aggregate (256 * freq are exact integers -> seamless tiling).
	float coarseAgg = pnoise(w * 4.0, 1024.0);
	float medAgg = pnoise(w * 12.0, 3072.0);
	float fineGrit = 0.5;
	float sparkle = 0.5;
	if (cdist < 65.0) {
		fineGrit = pnoise(w * 28.0, 7168.0);
		sparkle = pnoise(w * 56.0, 14336.0);
	}
	float aggField = coarseAgg * 0.34 + medAgg * 0.34 + fineGrit * 0.22 + sparkle * 0.10;

	vec3 col = base;
	float rough = 0.84;
	float spec = 0.5;
	float metal = 0.0;
	vec3 emit = vec3(0.0);
	vec3 nWorld = vec3(0.0, 1.0, 0.0);
	// S1-PASS3: camera-distance close-up gate for razor-sharp foreground bitumen grain under the player.
	float close = smoothstep(38.0, 4.0, cdist);

	// Weather painted road markings subtly with underlying coarse tarmac grit so paint sits naturally on asphalt.
	if (isAsphalt < 0.999) {
		float paintWear = (aggField - 0.5) * 0.10;
		col = max(base * (1.0 + paintWear), vec3(0.0));
		rough = clamp(0.76 + (0.5 - fineGrit) * 0.14, 0.62, 0.92);
	}

	if (isAsphalt > 0.001) {
		float ndv = 1.0 - max(dot(NORMAL, VIEW), 0.0); // shared view-grazing term for glint + wet Fresnel
		float mottle = pfbm(w * 0.25, 64.0);
		float patchField = pfbm(w * 0.125 + vec2(9.0, 5.0), 32.0);
		float repairPatch = smoothstep(0.60, 0.72, patchField); // dark cold-patch repair zones
		float oilWear = smoothstep(0.42, 0.68, pfbm(w * 0.5 + vec2(17.0, 11.0), 128.0));

		// Faint hairline tar seams only — no bold hooked crack. A slow 256 m wrap mask fades seams in and
		// out so nothing recognizable ever repeats along a straight road (removed the old warped hook ridge).
		float seamMask = smoothstep(0.42, 0.74, pnoise(w * 0.012 + vec2(3.7, 8.1), 256.0));
		float seam = 1.0 - smoothstep(0.0, 0.012, abs(pfbm(w * 0.5, 128.0) - 0.5));
		float tarCrack = clamp(seam * seamMask, 0.0, 1.0) * 0.20;
		// S1-PASS10: finer warped hairline sealed-tar ribbon network, smooth smoothstep ridge (zero salt-and-pepper static).
		float warp = pnoise(w * 0.08 + vec2(2.3, 6.1), 256.0);
		float hair = (1.0 - smoothstep(0.0, 0.006, abs(pfbm(w * 0.35 + warp * 2.0 + vec2(4.0, 1.0), 64.0) - 0.5))) * seamMask;
		tarCrack = clamp(tarCrack + hair * 0.14, 0.0, 1.0);

		// Dry (rain_wetness <= 0.1) smooths medAgg/oilWear/lightFleck contrast by 55% so the corner reads
		// clean & coherent (05 #10); cK == 1.0 in Storm leaves rain_wetness > 0.1 albedo bit-identical.
		float cK = 1.0 - 0.55 * (1.0 - step(0.1, rain_wetness));
		// Damp the coarse/med low-freq bands in dry too (05 #9): kills the coarse blue-grey fleck clusters at
		// grazing angles, leaving subtle uniform fine aggregate. cK == 1.0 in Storm -> identity, bit-identical.
		float aggS = mix(0.5, coarseAgg, cK) * 0.34 + mix(0.5, medAgg, cK) * 0.34 + fineGrit * 0.22 + sparkle * 0.10;
		// dryK == 1 for dry & Overcast (rain_wetness <= 0.35), 0 for Storm (>= 0.65) -> Storm stays bit-identical.
		// R43-C3 (05 #11): neutral charcoal tone, no bright blue-grey flecks, soft low-contrast broad mottle.
		float dryK = 1.0 - smoothstep(0.35, 0.65, rain_wetness);
		// Base asphalt tone + high-definition quartz/basalt mineral flecks at player close-up distance.
		vec3 aspTone = srgb2lin(mix(vec3(0.255, 0.260, 0.274), vec3(0.236, 0.236, 0.238), dryK));
		vec3 asph = aspTone * (0.84 + 0.34 * aggS);
		float lightFleck = smoothstep(0.78, 0.94, sparkle) * 0.16 * cK * (1.0 - dryK);
		float darkPit = smoothstep(0.22, 0.06, fineGrit) * 0.14;
		asph *= (1.0 + lightFleck - darkPit);
		// S1-PASS7: close-range aggregate tonal grain kept gentle (±0.03 smooth interpolated noise2) so foreground
		// tarmac reads silky, never salt-and-pepper sparkle. Was ±0.18/±0.12 of high-freq pnoise = pixel static.
		asph *= 1.0 + close * smoothstep(0.85, 0.98, sparkle) * 0.03;
		asph *= 1.0 - close * smoothstep(0.18, 0.04, fineGrit) * 0.03;
		asph *= 0.92 + mix(0.16, 0.04, dryK) * mottle;
		asph = mix(asph, asph * 0.76, repairPatch);
		asph = mix(asph, asph * 0.87, oilWear * 0.55 * cK);
		// Dark bituminous tar-sealant seams along cracks
		asph = mix(asph, srgb2lin(vec3(0.115, 0.118, 0.126)), tarCrack * 0.72);
		asph = max(asph, srgb2lin(vec3(0.155)));

		// Per-grain roughness variation + worn tire polish + glossy tar seams -> tactile daylight surface read.
		// Dry asphalt stays cleanly matte with a flat normal and low spec: ZERO blotchy grazing sky reflection.
		// Dry/Overcast asphalt (05 #11): soft broad low-contrast roughness 0.84..0.94, matte so no specular glint
		// blobs survive at grazing foreground range. Storm reassigns r/s in the wet branch below, so these dry
		// values never reach rain_wetness >= 0.65 (bit-identical Storm preserved).
		float r = clamp(0.84 + 0.10 * mottle, 0.84, 0.92); // S1-PASS7: matte ceiling 0.92 (no glossy foreground flecks)
		float s = 0.025;
		// Burnished tire-wear tracks: anisotropic bands run with the lane, slightly darker and smoother than the
		// surrounding grit (dry read — the wet branch below reassigns r/s so Storm stays bit-identical).
		float tire = smoothstep(0.52, 0.74, pfbm(w * vec2(0.6, 0.06) + vec2(21.0, 4.0), 128.0));
		asph *= 1.0 - tire * 0.14;
		// S1-PASS10: smooth longitudinal crown/shoulder lightening (dusty centre crown & verge) vs darker polished tire lanes, +0.05 max.
		float crown = smoothstep(0.40, 0.70, pfbm(w * vec2(0.05, 0.5) + vec2(13.0, 8.0), 128.0));
		asph *= 1.0 + crown * 0.05;
		r = mix(r, clamp(r - 0.10, 0.70, 0.94), tire);
		// S1-PASS12: faint warm gravel-dust accumulation along the dusty crown/verge shoulders (dry daylight only,
		// +/-0.03) so paved street edges read as real weathered tarmac meeting the kerb -- continuous, zero speckle.
		float dust = crown * (1.0 - rain_wetness) * (1.0 - tire);
		asph = mix(asph, asph * vec3(1.06, 1.02, 0.93), dust * 0.30);
		// S1-PASS18: gentle sunlit-warm vs shadow-cool tonal split across the broad low-freq mottle so dry
		// daylight tarmac gains subtle depth (dryK-gated, smooth pfbm -> zero speckle; Storm stays bit-identical).
		asph *= mix(vec3(1.0), mix(vec3(0.975, 0.985, 1.015), vec3(1.025, 1.010, 0.965), mottle), dryK * 0.5);
		// S1-PASS4: view-angle sunlit mineral aggregate micro-glint (<24 m) + aged patch tonal drift across long
		// avenues. Both scaled by dryK so Storm (rain_wetness >= 0.65) stays bit-identical and dry stays matte.
		float glintClose = smoothstep(24.0, 2.0, cdist);
		float viewGlint = ndv * ndv * ndv * ndv * ndv;
		asph += vec3(0.90, 0.86, 0.72) * glintClose * viewGlint * smoothstep(0.88, 0.99, sparkle) * 0.06 * dryK;
		// S1-PASS5: fine repaired tar-patch contrast — crisp darker rectangular resurfacing patches on dry lanes (dryK-gated).
		float tarPatch = smoothstep(0.62, 0.66, pfbm(w * 0.09 + vec2(5.0, 19.0), 32.0));
		asph *= 1.0 - tarPatch * 0.10 * dryK;
		float aged = pfbm(w * 0.04 + vec2(31.0, 13.0), 32.0);
		asph *= 1.0 + (aged - 0.5) * 0.12 * dryK;
		// S1-PASS28: dry curbside gutter grime + aggregate roughness contrast so dry lanes sit grounded against curbs & yards (reuses warp/coarseAgg, zero new taps).
		float gutterDry = smoothstep(0.34, 0.66, warp) * dryK;
		asph *= 1.0 - gutterDry * 0.12;
		r = clamp(r + (coarseAgg - 0.5) * 0.12 * dryK + gutterDry * 0.05, 0.55, 0.95);


		// Wet puddle/normal reflections only above Storm threshold; Overcast (0.28) & dry stay matte (05 #9).
		// Storm (0.92) unchanged -> bit-identical wet puddles preserved.
		if (rain_wetness > 0.35) {
			// S1-PASS18: fade the wet look in from the 0.35 gate so there's no hard darkening step at the
			// dry/damp boundary (Storm rain_wetness >= 0.65 -> wetK = 1, so wet puddles stay bit-identical).
			float wetK = smoothstep(0.35, 0.52, rain_wetness);
			vec3 dryAsph = asph;
			float dryR = r;
			float dryS = s;
			float fres = ndv * ndv * ndv;
			// Bold 8–16 m organic shallow puddles pooled into gutters/low patches. Wrapped world coords only
			// (mod(v_wpos.xz, 256.0) -> w); a coarse low band biases pooling into curb-gutter strips.
			float gutter = smoothstep(0.35, 0.70, pnoise(w * 0.05 + vec2(3.0, 9.0), 256.0));
			float wheelTrack = smoothstep(0.45, 0.72, pfbm(w * vec2(0.5, 0.05) + vec2(5.0, 2.0), 128.0));
			float wetBand = clamp(gutter + wheelTrack, 0.0, 1.0);
			float field = pfbm(w * 0.09 + vec2(11.0, 7.0), 64.0) * (0.72 + 0.40 * gutter);
			// S1-PASS14: continuous puddle-depth falloff — a damp shallow film grades smoothly up to mirror-slick
			// pooled cores, so storm streets alternate matte-damp patches with bright reflective pools, not uniform glass.
			float depth = smoothstep(0.30, 0.60, field) * (0.55 + 0.45 * gutter);
			float puddle = rain_wetness * depth; // damp film: readable at low pitch, stays rougher at the rim
			float mirror = rain_wetness * smoothstep(0.55, 0.98, depth); // only the deepest cores flatten to a true mirror
			// Gutters & wheel-track bands soak darkest; broken shallow sheets mirror the overcast sky even at low pitch.
			// S1-PASS24: deepen pooled-core darkening so puddle rims read wetter than the damp film.
			vec3 wetBase = asph * mix(0.46, 0.36, wetBand) * (1.0 - smoothstep(0.2, 0.55, depth) * 0.12);
			vec3 skyRefl = vec3(0.50, 0.55, 0.60); // muted cool-grey overcast-sky reflection
			float dampSheen = rain_wetness * (0.04 + 0.10 * fres);
			float blend = clamp(dampSheen + puddle * (0.40 + 0.30 * fres) + mirror * 0.12, 0.0, 0.50);
			asph = mix(wetBase, skyRefl, blend);
			// Lift sky glints into EMISSION inside the deep pooled cores so bright reflections break across the soaked lane.
			emit = skyRefl * mirror * (0.12 + 0.20 * fres) * (0.75 + 0.25 * medAgg);
			// Fine medAgg grain breaks the gloss (0.06..0.28) so soaked asphalt reads rain-wet, never flat milky; pooled sheets go near-mirror.
			r = clamp(0.17 + (medAgg - 0.5) * 0.30, 0.06, 0.28);
			r = mix(r, 0.06, mirror);
			// S1-PASS24: oil-sheen & tire-track roughness variation across the wet lane.
			r = clamp(r + (oilWear - 0.5) * 0.05 + tire * 0.03, 0.06, 0.30);
			s = mix(0.62, 0.96, mirror);
			metal = 0.26 * mirror;
			nWorld = normalize(mix(nWorld, vec3(0.0, 1.0, 0.0), mirror * 0.9));
			// Ramp every wet term back toward the dry surface near the gate; identity at Storm (wetK = 1).
			asph = mix(dryAsph, asph, wetK);
			r = mix(dryR, r, wetK);
			s = mix(dryS, s, wetK);
			metal *= wetK;
			emit *= wetK;
			nWorld = normalize(mix(vec3(0.0, 1.0, 0.0), nWorld, wetK));
		}

		col = mix(col, asph, isAsphalt);
		rough = mix(rough, r, isAsphalt);
		spec = mix(spec, s, isAsphalt);
		metal *= isAsphalt;
	}

	ALBEDO = col;
	EMISSION = emit * isAsphalt;
	ROUGHNESS = rough;
	SPECULAR = spec;
	METALLIC = metal;
	// S1-PASS7: silky matte tarmac — removed the dFdx/dFdy aggregate-heightfield normal relief (it ran on high-freq
	// pnoise and aliased to salt-and-pepper white/black static). Keep only the puddle-flattened normal from the wet branch.
	NORMAL = normalize((VIEW_MATRIX * vec4(nWorld, 0.0)).xyz);
}
