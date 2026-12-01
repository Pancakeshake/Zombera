// road_asphalt.gdshader — procedural asphalt over the vertex-coloured road ribbon:
// STRICTLY isotropic world-XZ aggregate grain + tar-repair patches, with the asphalt albedo DECOUPLED
// from the striped road-mesh vertex colour (kills flat #4, parallel stripes #5 & dark banding #13),
// plus storm wetness + broken sky-reflecting puddles with Fresnel sheen (kills dry-in-rain #10/#13).
// Lane paint/curbs read from COLOR stay crisp; surface normal is forced world-up (R7's proven flat-road fix).
shader_type spatial;
render_mode cull_disabled, specular_schlick_ggx;

uniform float rain_wetness : hint_range(0.0, 1.0) = 0.0;

varying vec3 v_wpos;
varying vec4 v_col;

float hash21(vec2 p) { vec3 p3 = fract(vec3(p.xyx) * 0.1031); p3 += dot(p3, p3.yzx + 33.33); return fract((p3.x + p3.y) * p3.z); }
float noise2(vec2 p) {
	vec2 i = floor(p); vec2 f = fract(p); f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash21(i), hash21(i + vec2(1, 0)), f.x),
	           mix(hash21(i + vec2(0, 1)), hash21(i + vec2(1, 1)), f.x), f.y);
}
float fbm(vec2 p) { float v = 0.0; float a = 0.5; for (int i = 0; i < 4; i++) { v += a * noise2(p); p *= 2.03; a *= 0.5; } return v; }
vec3 srgb2lin(vec3 c) { return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(0.04045, c)); }

void vertex() { v_wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; v_col = COLOR; }

void fragment() {
	vec3 base = srgb2lin(v_col.rgb);
	float lum = dot(base, vec3(0.299, 0.587, 0.114));
	float mx = max(base.r, max(base.g, base.b)); float mn = min(base.r, min(base.g, base.b));
	float sat = mx <= 0.0 ? 0.0 : (mx - mn) / mx;
	// asphalt = low saturation + mid/dark luminance; paint, crosswalks, arrows and curbs pass through untouched
	// wide thresholds: ALL true asphalt (dark, low-sat) maps uniformly to 1.0 so per-strip micro-variation in the
	// road-mesh vertex colour can't modulate the blend into parallel bands; only bright/coloured paint passes through
	float isAsphalt = (1.0 - smoothstep(0.52, 0.62, lum)) * (1.0 - smoothstep(0.30, 0.45, sat));
	vec3 col = base; float rough = 0.86; float spec = 0.5; float metal = 0.0;
	if (isAsphalt > 0.001) {
		vec2 w = mod(v_wpos.xz, 256.0);
		// ISOTROPIC multi-scale aggregate speckle (equal X/Z frequency, zero directional streaks) + broad mottling
		float grain = fbm(w * 2.6) * 0.72 + noise2(w * 6.5) * 0.28;
		float mottle = fbm(w * 0.24);
		float patch = smoothstep(0.62, 0.75, fbm(w * 0.12)); // darker tar-repair patches
		float micro = noise2(w * 7.0); // micro-dither breaks 8-bit banding
		// CONSTANT asphalt tone decoupled from the striped vertex colour -> no parallel lane bands at grazing angles
		vec3 aspTone = srgb2lin(vec3(0.26, 0.265, 0.28));
		vec3 asph = aspTone * (0.90 + 0.22 * grain);
		asph *= 0.94 + 0.12 * mottle;
		asph = mix(asph, asph * 0.82, patch);
		asph += (micro - 0.5) * 0.012;
		// Break up flat grey: hairline tar cracks + broad worn darkening (isotropic — road mesh carries no lane UV).
		float cracks = smoothstep(0.66, 0.74, fbm(w * 6.0)) * 0.12;
		float wear = fbm(w * 0.9 + vec2(13.0, 7.0)) * 0.10;
		asph *= 1.0 - cracks - wear;
		asph = max(asph, srgb2lin(vec3(0.20))); // dark asphalt albedo floor >= 0.30 sRGB
		float r = 0.86; float s = 0.5;
		if (rain_wetness > 0.1) {
			// broken rain puddles mirror the overcast sky via restrained Fresnel sheen (isotropic fbm field)
			float puddle = smoothstep(0.38, 0.66, fbm(w * 0.30 + vec2(11.0, 7.0))) * rain_wetness;
			asph *= mix(1.0, 0.55, rain_wetness); // darker wet asphalt
			float fres = pow(1.0 - max(dot(NORMAL, VIEW), 0.0), 3.0);
			vec3 skyGlint = vec3(0.32, 0.36, 0.42) * fres * puddle * 0.90;
			asph += skyGlint;
			r = mix(0.86, mix(0.30, 0.08, puddle), rain_wetness);
			s = mix(0.5, 0.95, rain_wetness);
			metal = 0.24 * puddle * rain_wetness;
		}
		col = mix(base, asph, isAsphalt);
		rough = mix(0.86, r, isAsphalt);
		spec = mix(0.5, s, isAsphalt);
		metal *= isAsphalt;
	}
	ALBEDO = col; ROUGHNESS = rough; SPECULAR = spec; METALLIC = metal;
	NORMAL = normalize((VIEW_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xyz); // flat road -> world-up in view space
}
