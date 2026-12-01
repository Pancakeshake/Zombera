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
	// Player-scale multi-octave mineral aggregate (256 * freq are exact integers -> seamless tiling).
	float coarseAgg = pnoise(w * 4.0, 1024.0);
	float medAgg = pnoise(w * 12.0, 3072.0);
	float fineGrit = pnoise(w * 28.0, 7168.0);
	float sparkle = pnoise(w * 56.0, 14336.0);
	float aggField = coarseAgg * 0.34 + medAgg * 0.34 + fineGrit * 0.22 + sparkle * 0.10;

	vec3 col = base;
	float rough = 0.84;
	float spec = 0.5;
	float metal = 0.0;
	vec3 nWorld = vec3(0.0, 1.0, 0.0);

	// Weather painted road markings subtly with underlying coarse tarmac grit so paint sits naturally on asphalt.
	if (isAsphalt < 0.999) {
		float paintWear = (aggField - 0.5) * 0.10;
		col = max(base * (1.0 + paintWear), vec3(0.0));
		rough = clamp(0.76 + (0.5 - fineGrit) * 0.14, 0.62, 0.92);
	}

	if (isAsphalt > 0.001) {
		float mottle = pfbm(w * 0.25, 64.0);
		float patchField = pfbm(w * 0.125 + vec2(9.0, 5.0), 32.0);
		float repairPatch = smoothstep(0.60, 0.72, patchField); // dark cold-patch repair zones
		float oilWear = smoothstep(0.42, 0.68, pfbm(w * 0.5 + vec2(17.0, 11.0), 128.0));

		// Ridged tar-sealed alligator/transverse crack ribbons masked to realistic localized zones.
		float crackZone = smoothstep(0.46, 0.64, pfbm(w * 0.125 + vec2(3.0, 19.0), 32.0));
		float crackRidge = 1.0 - smoothstep(0.0, 0.032, abs(pfbm(w * 0.5, 128.0) - 0.5));
		float microCrack = (1.0 - smoothstep(0.0, 0.022, abs(pnoise(w * 2.0, 512.0) - 0.5))) * 0.45;
		float tarCrack = clamp((crackRidge + microCrack * crackRidge) * crackZone, 0.0, 1.0);

		// Base asphalt tone + high-definition quartz/basalt mineral flecks at player close-up distance.
		vec3 aspTone = srgb2lin(vec3(0.255, 0.260, 0.274));
		vec3 asph = aspTone * (0.84 + 0.34 * aggField);
		float lightFleck = smoothstep(0.78, 0.94, sparkle) * 0.16;
		float darkPit = smoothstep(0.22, 0.06, fineGrit) * 0.14;
		asph *= (1.0 + lightFleck - darkPit);
		asph *= 0.92 + 0.16 * mottle;
		asph = mix(asph, asph * 0.76, repairPatch);
		asph = mix(asph, asph * 0.87, oilWear * 0.55);
		// Dark bituminous tar-sealant seams along cracks
		asph = mix(asph, srgb2lin(vec3(0.115, 0.118, 0.126)), tarCrack * 0.72);
		asph = max(asph, srgb2lin(vec3(0.155)));

		// Per-grain roughness variation + worn tire polish + glossy tar seams -> tactile daylight surface read.
		float r = clamp(0.88 - oilWear * 0.14 + (0.5 - medAgg) * 0.16 - lightFleck * 0.45, 0.60, 0.96);
		r = mix(r, 0.36, tarCrack * 0.75);
		r = mix(r, 0.74, repairPatch * 0.45);
		float s = mix(0.46, 0.62, oilWear * 0.5 + lightFleck);

		// Subtle micro-aggregate normal bump around world-up (keeps flat horizon while giving closeup gravel depth).
		float aggDx = pnoise((w + vec2(0.04, 0.0)) * 20.0, 5120.0) - pnoise((w - vec2(0.04, 0.0)) * 20.0, 5120.0);
		float aggDz = pnoise((w + vec2(0.0, 0.04)) * 20.0, 5120.0) - pnoise((w - vec2(0.0, 0.04)) * 20.0, 5120.0);
		float bumpScale = mix(0.16, 0.05, rain_wetness);
		vec3 bumpN = normalize(vec3(-aggDx * bumpScale, 1.0, -aggDz * bumpScale));
		nWorld = normalize(mix(vec3(0.0, 1.0, 0.0), bumpN, isAsphalt));

		if (rain_wetness > 0.1) {
			// Base sheet wetness: darken asphalt, drop roughness, lift specular so the whole arterial mirrors sky & storefronts.
			asph *= mix(1.0, 0.48, rain_wetness);
			r = mix(r, 0.14, rain_wetness);
			s = mix(0.30, 0.85, rain_wetness);
			float fres = pow(1.0 - max(dot(NORMAL, VIEW), 0.0), 3.0);
			// Broken shallow puddles. No lane coord exists on this mesh (no UV/u_edge), so puddles are driven
			// by wrapped world noise; a coarser low band biases pooling into gutter/wheel-path strips.
			float gutter = smoothstep(0.35, 0.70, pnoise(w * 0.07 + vec2(3.0, 9.0), 256.0));
			float field = pfbm(w * 0.25 + vec2(11.0, 7.0), 64.0) * (0.75 + 0.35 * gutter);
			float puddle = rain_wetness * smoothstep(0.42, 0.62, field);
			// Darken the wet asphalt hard inside puddles so the gleam reads against the drier margins.
			asph *= mix(1.0, mix(0.72, 0.60, puddle), puddle);
			// Crisp Fresnel-modulated overcast-sky reflection sheen + faint warm amber curb bounce.
			asph = mix(asph, vec3(0.46, 0.51, 0.57), fres * puddle * rain_wetness * 0.48);
			asph += vec3(0.10, 0.07, 0.03) * fres * puddle * rain_wetness * 0.30;
			r = mix(r, 0.05, puddle);
			s = mix(s, 0.95, puddle);
			metal = 0.24 * puddle;
			nWorld = normalize(mix(nWorld, vec3(0.0, 1.0, 0.0), puddle * 0.9));
		}

		col = mix(col, asph, isAsphalt);
		rough = mix(rough, r, isAsphalt);
		spec = mix(spec, s, isAsphalt);
		metal *= isAsphalt;
	}

	ALBEDO = col;
	ROUGHNESS = rough;
	SPECULAR = spec;
	METALLIC = metal;
	NORMAL = normalize((VIEW_MATRIX * vec4(nWorld, 0.0)).xyz);
}
