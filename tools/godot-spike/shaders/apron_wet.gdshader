// apron_wet.gdshader — lightweight storm puddle breakup + overcast sky gleam for exposed shop aprons/plinths.
// Dry path (rain_wetness <= 0.05) is bit-identical to the source StandardMaterial3D (albedo_tint/base_roughness/
// base_metallic). Wet path (> 0.1) pools crisp broken puddles on upward concrete (world-y normal > 0.7) with a
// cool stormy sky Fresnel highlight and darkened wet rims, so exposed paving matches the glistening street (07 #13).
shader_type spatial;
render_mode specular_schlick_ggx;

uniform vec4 albedo_tint : source_color = vec4(0.46, 0.44, 0.41, 1.0);
uniform float base_roughness : hint_range(0.0, 1.0) = 0.95;
uniform float base_metallic : hint_range(0.0, 1.0) = 0.0;
uniform float rain_wetness : hint_range(0.0, 1.0) = 0.0;

varying vec3 v_wpos;
varying vec3 v_wnorm;

float hash21(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}

// Period-wrapped value noise so mod(v_wpos.xz, 256.0) tiles with no 256 m seam.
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

void vertex() {
	v_wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_wnorm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
	vec3 col = albedo_tint.rgb;
	float rough = base_roughness;
	float spec = 0.5;
	float metal = base_metallic;
	vec3 emit = vec3(0.0);

	// Upward-facing exposed paving only; mask is 0 unless rain_wetness > 0.1 so dry shots stay bit-identical.
	float storm = step(0.1, rain_wetness) * smoothstep(0.7, 0.85, v_wnorm.y);
	if (storm > 0.0) {
		vec2 w = mod(v_wpos.xz, 256.0);
		float field = pfbm(w * 0.6 + vec2(11.0, 7.0), 64.0);
		float puddle = rain_wetness * smoothstep(0.42, 0.60, field); // crisp patchy puddles
		float rim = smoothstep(0.34, 0.42, field) * (1.0 - smoothstep(0.60, 0.68, field)); // darker wet concrete at rims
		float fres = pow(1.0 - max(dot(NORMAL, VIEW), 0.0), 3.0);
		vec3 skyRefl = vec3(0.50, 0.55, 0.62); // cool stormy overcast-sky reflection

		vec3 wetCol = col * mix(1.0, 0.72, clamp(rim + puddle, 0.0, 1.0));
		float blend = clamp(puddle * (0.40 + 0.40 * fres), 0.0, 0.5);
		col = mix(wetCol, skyRefl, blend * storm);
		emit = skyRefl * puddle * (0.06 + 0.14 * fres) * storm;

		// Crisp puddle roughness 0.04..0.58 with drier matte patches preserved between pools; puddles go near-mirror.
		float wetRough = mix(0.58, 0.04, puddle);
		rough = mix(rough, wetRough, storm);
		spec = mix(spec, 0.85, storm);
		metal = mix(metal, 0.22 * puddle, storm);
	}

	ALBEDO = col;
	EMISSION = emit;
	ROUGHNESS = rough;
	SPECULAR = spec;
	METALLIC = metal;
}
