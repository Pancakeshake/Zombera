// building_tint.gdshader — shared material for merged kit buildings. COLOR.rgb = slot albedo, COLOR.a = 1 on
// KitSlot_wall only, UV = (roughness, metallic). Walls take RES/COMMERCIAL wall tint from INSTANCE_CUSTOM.rgb
// (MultiMesh) or tint_override (standalone cutaway); INSTANCE_CUSTOM.a in (0.02, 0.97) encodes 6 linear-PBR
// commercial flat-roof finishes; clip_y < 9000 applies crisp architectural cutaway rim & interior wall lift.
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
	// Glass panes = reflective architectural glazing: Fresnel sky sheen over recessed interior.
	// Detect roughness-coded panes (UV.x) AND vertical blue-glazed kit window surfaces (never blue roofs).
	float is_vert = 1.0 - smoothstep(0.45, 0.65, abs(v_up));
	float blue_glass = is_vert * (1.0 - step(0.5, COLOR.a)) * smoothstep(0.05, 0.14, COLOR.b - max(COLOR.r, COLOR.g * 0.90)) * smoothstep(0.08, 0.16, COLOR.b);
	float glass = max(1.0 - smoothstep(0.12, 0.30, UV.x), blue_glass);
	float frame = smoothstep(0.35, 0.65, UV.x) * (1.0 - glass);
	albedo *= mix(1.0, 0.45, frame);
	// Dark recessed per-bay interior (float32-safe wrapped world hash), cool-sky Fresnel, continuous reflected sky-cloud band.
	float bayHash = hash31(vec3(floor(mod(v_wpos.xz, 256.0) / 3.1), 3.7));
	float g_vgrad = fract(v_wpos.y * 1.1);
	// Horizontal blind/shelf band in the upper third, per-bay strength so adjacent panes differ.
	float g_band = smoothstep(0.66, 0.70, g_vgrad) * mix(0.5, 1.0, hash31(vec3(floor(mod(v_wpos.xz, 256.0) / 3.1), 9.1)));
	vec3 g_interior = albedo * mix(0.14, 0.48, bayHash) * (1.0 - 0.35 * g_band);
	float g_fres = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 4.0);
	vec2 g_wp = mod(v_wpos.xz, 256.0);
	float g_cloud = 0.5 + 0.5 * sin(g_wp.x * 0.055 + g_wp.y * 0.045 + v_wpos.y * 0.12);
	g_cloud = mix(g_cloud, 0.5 + 0.5 * sin(g_wp.x * 0.11 + g_wp.y * 0.09 - v_wpos.y * 0.07 + 2.3), 0.4);
	float g_glint = g_cloud * mix(0.6, 1.0, bayHash) * smoothstep(0.1, 0.9, g_vgrad);
	float g_day = 1.0 - night_windows;
	// Sky-to-ground reflection gradient inside each pane: pale cool sky in the upper ~40%, darkening into ground/interior shadow below.
	float g_skygrad = smoothstep(0.15, 0.80, g_vgrad);
	vec3 g_sky = mix(vec3(0.20, 0.23, 0.29), vec3(0.80, 0.86, 0.96), g_skygrad);
	vec3 g_albedo = mix(g_interior, g_sky, g_skygrad * 0.55 * g_day) + (g_sky * (g_fres * 0.6 + 0.12) + vec3(1.0, 0.98, 0.90) * g_glint * 0.22) * g_day;
	albedo = mix(albedo, g_albedo, glass);
	rough = mix(rough, 0.06, glass);
	metal = mix(metal, 0.18, glass);
	// Calibrated linear-PBR commercial flat-roof finishes (float32-safe mod 256 m coordinates).
	float flat_roof = smoothstep(0.70, 0.90, v_up) * (1.0 - glass) * (1.0 - COLOR.a) * step(0.02, v_roof_style);
	if (flat_roof > 0.01) {
		vec2 wmod = mod(v_wpos.xz, 256.0);
		float grain = hash31(vec3(floor(wmod * 4.0), 1.7)) * 0.026 - 0.013;
		float rib_x = sin(wmod.x * 14.0) * 0.012;
		float rib_z = sin(wmod.y * 12.0) * 0.012;
		int ridx = int(floor(v_roof_style * 6.0));
		vec3 rc = vec3(0.055, 0.058, 0.065) + grain;
		float rr = 0.88;
		float rm = 0.04;
		if (ridx == 1) { rc = vec3(0.22, 0.24, 0.27) + rib_x; rr = 0.46; rm = 0.36; }
		else if (ridx == 2) { rc = vec3(0.22, 0.075, 0.052) + rib_z; rr = 0.58; rm = 0.16; }
		else if (ridx == 3) { rc = vec3(0.075, 0.125, 0.175) + rib_x; rr = 0.48; rm = 0.30; }
		else if (ridx == 4) { rc = vec3(0.21, 0.185, 0.145) + grain; rr = 0.90; rm = 0.04; }
		else if (ridx >= 5) { rc = vec3(0.065, 0.125, 0.080) + rib_z; rr = 0.54; rm = 0.24; }
		albedo = mix(albedo, max(rc, vec3(0.02)), flat_roof * 0.92);
		rough = mix(rough, rr, flat_roof);
		metal = mix(metal, rm, flat_roof);
	}
	// Architectural cutaway polish: crisp pale-plaster cut rim + lift shadowed dark interior partition walls.
	vec3 cut_em = vec3(0.0);
	if (clip_y < 9000.0) {
		float cut_wall = (1.0 - glass) * (1.0 - smoothstep(0.65, 0.85, v_up));
		albedo = mix(albedo, max(albedo, vec3(0.29, 0.275, 0.255)), cut_wall * 0.90);
		float cut_rim = smoothstep(clip_y - 0.08, clip_y - 0.01, v_world_y) * (1.0 - glass);
		albedo = mix(albedo, vec3(0.76, 0.73, 0.68), cut_rim);
		rough = mix(rough, 0.78, cut_rim);
		cut_em = vec3(0.16, 0.155, 0.145) * cut_rim + vec3(0.052, 0.049, 0.046) * cut_wall;
	}
	// Rain wets up-facing surfaces (roofs): darker, lower roughness, sky sheen.
	float roof = smoothstep(0.55, 0.8, v_up) * (1.0 - glass);
	float wet = rain_wetness * roof;
	albedo *= mix(1.0, 0.55, wet);
	rough = mix(rough, mix(0.28, 0.15, hash31(floor(mod(v_wpos, 256.0) / 2.3))), wet);
	ALBEDO = albedo;
	ROUGHNESS = rough;
	METALLIC = metal;
	SPECULAR = mix(0.5, 0.92, glass);
	float wh = hash31(floor(mod(v_wpos, 256.0) / 1.6)); float em = wh < 0.40 ? 0.0 : (wh < 0.75 ? 0.30 : 1.0); em *= 0.55 + 0.45 * step(0.5, fract(v_wpos.y * 1.1)); EMISSION = vec3(1.0, 0.78, 0.48) * glass * night_windows * em * 0.9 + cut_em;
}
