// building_tint.gdshader — shared material for merged kit buildings. COLOR.rgb = slot albedo, COLOR.a = 1 on
// KitSlot_wall only, UV = (roughness, metallic). Walls take RES/COMMERCIAL wall tint from INSTANCE_CUSTOM.rgb
// (MultiMesh) or tint_override (standalone cutaway); INSTANCE_CUSTOM.a in (0.02, 0.97) encodes 6 distinct
// commercial flat-roof architectural finishes (bitumen, zinc, terracotta, slate, pebble, heritage green).
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

instance uniform vec3 tint_override = vec3(-1.0);
instance uniform float clip_y = 100000.0;
uniform float night_windows : hint_range(0.0, 1.0) = 0.0;
uniform float rain_wetness : hint_range(0.0, 1.0) = 0.0;

varying vec3 v_tint;
varying float v_roof_style;
varying float v_world_y;
varying float v_up;
varying vec3 v_wpos;

void vertex() {
	vec3 tint = tint_override.r >= 0.0 ? tint_override : INSTANCE_CUSTOM.rgb;
	// MultiMesh custom data defaults to 0 when unset: treat as neutral.
	if (tint.r + tint.g + tint.b < 0.01) tint = vec3(1.0);
	v_tint = mix(vec3(1.0), tint, COLOR.a);
	float rs = INSTANCE_CUSTOM.a;
	v_roof_style = (tint_override.r >= 0.0 || rs < 0.02 || rs > 0.97) ? 0.0 : rs;
	v_wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; v_world_y = v_wpos.y;
	v_up = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz).y;
}

float hash31(vec3 p) { p = fract(p * 0.3183099 + 0.1); p *= 17.0; return fract(p.x * p.y * p.z * (p.x + p.y + p.z)); }

void fragment() {
	if (v_world_y > clip_y) discard;
	vec3 albedo = COLOR.rgb * v_tint;
	float rough = UV.x;
	float metal = UV.y;
	// Glass panes = low baked roughness. Sky-reflective glazing with recessed dark framing.
	float glass = 1.0 - smoothstep(0.12, 0.3, UV.x);
	float frame = smoothstep(0.35, 0.65, UV.x) * (1.0 - glass);
	albedo *= mix(1.0, 0.45, frame);
	rough = mix(rough, 0.12, glass);
	metal = mix(metal, 0.15, glass);
	// Varied commercial flat-roof finishes (float32-safe mod 256 m coordinates).
	float flat_roof = smoothstep(0.70, 0.90, v_up) * (1.0 - glass) * (1.0 - COLOR.a) * step(0.02, v_roof_style);
	if (flat_roof > 0.01) {
		vec2 wmod = mod(v_wpos.xz, 256.0);
		float grain = hash31(vec3(floor(wmod * 2.5), 1.7)) * 0.08 - 0.04;
		float rib_x = sin(wmod.x * 9.0) * 0.035;
		float rib_z = sin(wmod.y * 6.5) * 0.035;
		int ridx = int(floor(v_roof_style * 6.0));
		vec3 rc = vec3(0.20, 0.21, 0.23) + grain;
		float rr = 0.86;
		float rm = 0.05;
		if (ridx == 1) { rc = vec3(0.54, 0.57, 0.61) + rib_x; rr = 0.44; rm = 0.38; }
		else if (ridx == 2) { rc = vec3(0.49, 0.27, 0.21) + rib_z; rr = 0.56; rm = 0.18; }
		else if (ridx == 3) { rc = vec3(0.27, 0.36, 0.44) + rib_x; rr = 0.46; rm = 0.32; }
		else if (ridx == 4) { rc = vec3(0.54, 0.50, 0.43) + grain; rr = 0.88; rm = 0.04; }
		else if (ridx >= 5) { rc = vec3(0.24, 0.34, 0.27) + rib_z; rr = 0.52; rm = 0.26; }
		albedo = mix(albedo, rc, flat_roof * 0.92);
		rough = mix(rough, rr, flat_roof);
		metal = mix(metal, rm, flat_roof);
	}
	// Rain wets up-facing surfaces (roofs): darker, lower roughness, sky sheen.
	float roof = smoothstep(0.55, 0.8, v_up) * (1.0 - glass);
	float wet = rain_wetness * roof;
	albedo *= mix(1.0, 0.55, wet);
	rough = mix(rough, mix(0.28, 0.15, hash31(floor(mod(v_wpos, 256.0) / 2.3))), wet);
	ALBEDO = albedo;
	ROUGHNESS = rough;
	METALLIC = metal;
	float wh = hash31(floor(mod(v_wpos, 256.0) / 1.6)); float em = wh < 0.40 ? 0.0 : (wh < 0.75 ? 0.30 : 1.0); em *= 0.55 + 0.45 * step(0.5, fract(v_wpos.y * 1.1)); EMISSION = vec3(1.0, 0.78, 0.48) * glass * night_windows * em * 0.9;
}
