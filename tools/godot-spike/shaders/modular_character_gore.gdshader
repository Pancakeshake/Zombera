// modular_character_gore.gdshader — Milestone G32/L13 Forward+ spatial shader porting
// Zombera/ModularCharacter: mesh_to_actor upright space, sacred intact head protection,
// body-hide bitmask (UV3/CUSTOM0 + body_zone_map), 5-zone sever discard mask (UV2 + optional
// upright spatial fallback: Head/LeftArm/RightArm/LeftLeg/RightLeg) with closed arterial
// stump ring, progressive blood splatter, staged infection pallor/fever/veining, and rain sheen.
// Hard rules: no processor returns, no screen-space derivatives, no tangent normal maps, <= 24 heavy ops,
// all procedural noise coordinates wrapped via mod(..., 256.0) for float32 world stability.
shader_type spatial;
render_mode cull_back, depth_draw_opaque, diffuse_burley, specular_schlick_ggx;

uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform bool has_albedo_tex = false;
uniform vec4 base_color : source_color = vec4(1.0, 1.0, 1.0, 1.0);
uniform float roughness_val : hint_range(0.0, 1.0) = 0.68;
uniform float metallic_val : hint_range(0.0, 1.0) = 0.0;

// Upright actor space transform for rotated/scaled UMA Skeleton3D meshes (matches character_skin_aaa).
uniform mat4 mesh_to_actor = mat4(1.0);
uniform float body_min_y = 0.0;
uniform float body_height = 1.75;
uniform float body_half_w = 0.45;
uniform bool use_spatial_sever_fallback = false;

uniform sampler2D body_zone_map : filter_nearest, repeat_disable;
uniform bool use_body_hide = false;
uniform uint body_hide_mask = 0u;
uniform uint severed_zone_mask = 0u;

// Unity parity aliases: _BloodAmount -> blood_amount, _InfectedProgress -> infected_progress,
// _Wetness -> wetness, _SeveredZoneMask -> severed_zone_mask.
uniform float blood_amount : hint_range(0.0, 1.0) = 0.0;
uniform vec3 blood_color : source_color = vec3(0.24, 0.014, 0.018);
uniform vec3 fresh_arterial_color : source_color = vec3(0.50, 0.022, 0.026);
uniform vec3 dark_stump_color : source_color = vec3(0.13, 0.008, 0.011);
uniform float sever_edge_blood : hint_range(0.0, 1.0) = 0.94;

uniform float infected_progress : hint_range(0.0, 1.0) = 0.0;
uniform vec3 fever_tint : source_color = vec3(0.68, 0.44, 0.36);
uniform vec3 infected_tint : source_color = vec3(0.43, 0.49, 0.39);
uniform vec3 cyanotic_tint : source_color = vec3(0.25, 0.27, 0.32);
uniform vec3 vein_color : source_color = vec3(0.15, 0.055, 0.115);

uniform vec3 sss_transmittance_color : source_color = vec3(0.60, 0.16, 0.13);
uniform float sss_strength : hint_range(0.0, 1.0) = 0.28;
uniform float wetness : hint_range(0.0, 1.0) = 0.0;

varying float v_sever_discard;
varying float v_sever_edge;
varying float v_has_uv2_sever;
varying float v_body_zone_id;
varying vec3 v_local_pos;
varying vec3 v_world_pos;

float wrapped_hash3(vec3 p) {
	vec3 wp = mod(p, 256.0);
	float h = dot(wp, vec3(127.1, 311.7, 74.7));
	return fract(sin(h) * 43758.5453);
}

float wrapped_splatter_mask(vec3 actor_p, vec3 world_p) {
	vec3 lp = mod(actor_p, 256.0);
	vec3 wp = mod(world_p, 256.0);
	vec3 q = fract(lp * 3.85 + vec3(0.17, 0.31, 0.53));
	float macro_wave = sin(q.x * 18.8495 + cos(q.z * 12.5663) * 1.45) * cos(q.y * 15.7079 + sin(q.x * 9.4247) * 1.15);
	float fine_speck = wrapped_hash3(floor(mod(lp * 22.0 + wp * 0.25, 256.0)));
	float streaks = smoothstep(0.22, 0.90, 0.5 + 0.5 * sin(q.x * 25.1327 + q.z * 21.9911));
	float gravity_drip = streaks * (1.0 - clamp(lp.y * 0.42, 0.0, 0.78));
	return clamp(0.35 + 0.30 * macro_wave + 0.27 * gravity_drip + 0.16 * smoothstep(0.62, 0.96, fine_speck), 0.0, 1.0);
}

float wrapped_necrotic_veins(vec3 actor_p) {
	vec3 lp = mod(actor_p, 256.0);
	float vein_a = sin(lp.x * 38.0 + sin(lp.y * 24.0 + lp.z * 26.0) * 1.9);
	float vein_b = cos(lp.z * 34.0 - sin(lp.y * 29.0 + lp.x * 19.0) * 1.55);
	float fine = sin(lp.y * 54.0 + cos(lp.x * 41.0 - lp.z * 37.0) * 1.3);
	return smoothstep(0.79, 0.98, max(max(vein_a, vein_b * 0.92), fine * 0.74));
}

float wrapped_rain_glint(vec3 world_p) {
	vec3 wp = mod(world_p, 256.0);
	float streak = 0.5 + 0.5 * sin(wp.x * 14.0 + wp.z * 14.0 + sin(wp.y * 9.0) * 1.2);
	return smoothstep(0.55, 0.95, streak);
}

vec2 eval_spatial_sever(uint mask, float hy, float sx) {
	float cut = 0.0;
	float edge = 0.0;
	// Head (bit 0 = 1u): ONLY severed when explicitly flagged in severed_zone_mask.
	if ((mask & 1u) != 0u) {
		if (hy >= 0.80) { cut = 1.0; }
		edge = max(edge, smoothstep(0.74, 0.80, hy) * step(hy, 0.80));
	}
	// LeftArm (bit 1 = 2u): lateral left below sacred head band.
	if ((mask & 2u) != 0u && hy >= 0.42 && hy < 0.79) {
		if (sx <= -0.34) { cut = 1.0; }
		edge = max(edge, (1.0 - smoothstep(-0.34, -0.24, sx)) * step(-0.34, sx));
	}
	// RightArm (bit 2 = 4u): lateral right below sacred head band.
	if ((mask & 4u) != 0u && hy >= 0.42 && hy < 0.79) {
		if (sx >= 0.34) { cut = 1.0; }
		edge = max(edge, smoothstep(0.24, 0.34, sx) * step(sx, 0.34));
	}
	// LeftLeg (bit 3 = 8u): lower-left below hip plane.
	if ((mask & 8u) != 0u && sx < 0.02) {
		if (hy < 0.46) { cut = 1.0; }
		edge = max(edge, (1.0 - smoothstep(0.46, 0.53, hy)) * step(0.46, hy));
	}
	// RightLeg (bit 4 = 16u): lower-right below hip plane.
	if ((mask & 16u) != 0u && sx > -0.02) {
		if (hy < 0.46) { cut = 1.0; }
		edge = max(edge, (1.0 - smoothstep(0.46, 0.53, hy)) * step(0.46, hy));
	}
	return vec2(cut, edge);
}

void vertex() {
	// Transform post-skinning vertices into upright actor meters so sever/blood/hide match upright anatomy.
	v_local_pos = (mesh_to_actor * vec4(VERTEX, 1.0)).xyz;
	v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_sever_discard = 0.0;
	v_sever_edge = clamp(UV2.y, 0.0, 1.0);
	v_has_uv2_sever = UV2.x > 0.001 ? 1.0 : 0.0;
	// UV3 encoded in CUSTOM0.x when authored on ModularCharacter meshes; falls back to body_zone_map in fragment.
	v_body_zone_id = CUSTOM0.x;

	if (severed_zone_mask != 0u && v_has_uv2_sever > 0.5) {
		uint sever_id = uint(round(UV2.x * 255.0));
		if (sever_id >= 1u && sever_id <= 5u) {
			uint sever_bit = 1u << (sever_id - 1u);
			if ((severed_zone_mask & sever_bit) != 0u) {
				v_sever_discard = 1.0;
			}
		}
	}
}

void fragment() {
	// Upright normalized actor height/lateral coords for sacred head protection & optional spatial fallback.
	float hy = clamp((v_local_pos.y - body_min_y) / max(body_height, 0.0001), 0.0, 1.0);
	float sx = v_local_pos.x / max(body_half_w, 0.0001);
	float ax = abs(sx);
	bool head_explicitly_severed = (severed_zone_mask & 1u) != 0u;
	bool sacred_head = (hy >= 0.79 && ax < 0.34);

	// 1. 5-zone dismemberment clipping (Head=1, LeftArm=2, RightArm=3, LeftLeg=4, RightLeg=5).
	float eff_sever_discard = v_sever_discard;
	float eff_sever_edge = v_sever_edge;
	if (severed_zone_mask != 0u && use_spatial_sever_fallback && v_has_uv2_sever < 0.5) {
		vec2 spatial_res = eval_spatial_sever(severed_zone_mask, hy, sx);
		eff_sever_discard = max(eff_sever_discard, spatial_res.x);
		eff_sever_edge = max(eff_sever_edge, spatial_res.y);
	}
	// Sacred head invariant: head/face/upper neck NEVER clipped unless Head bit (1u) is explicitly set.
	if (sacred_head && !head_explicitly_severed) {
		eff_sever_discard = 0.0;
	}
	if (severed_zone_mask != 0u && eff_sever_discard > 0.5) {
		discard;
	}

	// 2. Garment body-hide bitmasking via UV3 (CUSTOM0.x) or BodyZoneMask texture fallback.
	// Head, face, ears, and upper neck (sacred_head) are NEVER discarded under any garment hide mask.
	if (use_body_hide && body_hide_mask != 0u && !sacred_head) {
		float zone_norm = v_body_zone_id > 0.001 ? v_body_zone_id : texture(body_zone_map, UV).r;
		uint zone_id = uint(round(zone_norm * 255.0));
		if (zone_id >= 1u && zone_id <= 18u) {
			if ((body_hide_mask & (1u << (zone_id - 1u))) != 0u) {
				discard;
			}
		}
	}

	vec3 tex_rgb = has_albedo_tex ? texture(albedo_tex, UV).rgb : vec3(1.0);
	vec3 col = tex_rgb * base_color.rgb * COLOR.rgb;

	// 3. Staged infection shift: Bitten fever flush -> Feverish pallor -> Collapse/Reanimate necrotic veining.
	float inf = clamp(infected_progress, 0.0, 1.0);
	if (inf > 0.001) {
		float luma = dot(col, vec3(0.299, 0.587, 0.114));
		float fever_peak = sin(inf * 3.14159265) * (1.0 - smoothstep(0.55, 0.92, inf));
		float lower_lividity = 1.0 - clamp(hy * 1.15, 0.0, 0.88);
		vec3 rot_tint = mix(infected_tint, cyanotic_tint, lower_lividity * 0.42 * inf);
		vec3 flushed = mix(col, mix(col, fever_tint * (0.75 + luma * 0.55), 0.36), fever_peak * 0.72);
		vec3 pale_rot = mix(flushed, vec3(luma) * rot_tint * 1.36, smoothstep(0.10, 0.95, inf) * 0.88);
		float vein_stage = smoothstep(0.18, 0.88, inf);
		float vein_mask = wrapped_necrotic_veins(v_local_pos) * vein_stage * 0.52;
		float socket_hollow = clamp(-NORMAL.y, 0.0, 1.0) * smoothstep(0.35, 1.0, inf) * 0.16;
		col = mix(pale_rot, vein_color, vein_mask) * (1.0 - socket_hollow);
	}

	// 4. Progressive wet-crimson blood splatter, coagulated rim, and dark arterial severed stump ring.
	float bld = clamp(blood_amount, 0.0, 1.0);
	float splatter = wrapped_splatter_mask(v_local_pos, mod(v_world_pos, 256.0));
	float hit_blood = clamp(bld * smoothstep(0.24, 0.82, splatter + bld * 0.52), 0.0, 1.0);
	float coag_rim = clamp(bld * smoothstep(0.13, 0.48, splatter + bld * 0.38) - hit_blood, 0.0, 1.0);
	float stump_ring = severed_zone_mask != 0u ? smoothstep(0.14, 0.90, eff_sever_edge) * sever_edge_blood : 0.0;
	float stump_inner_rim = severed_zone_mask != 0u ? smoothstep(0.58, 0.95, eff_sever_edge) * sever_edge_blood : 0.0;
	float blood_mask = max(hit_blood, stump_ring);

	vec3 fresh_mix = mix(blood_color, fresh_arterial_color, clamp(bld * 0.55 + hit_blood * 0.45, 0.0, 1.0));
	vec3 arterial_tint = mix(fresh_mix, dark_stump_color, clamp(stump_ring * 0.80, 0.0, 1.0));
	arterial_tint = mix(arterial_tint, fresh_arterial_color * 0.72, stump_inner_rim * 0.32);
	col = mix(col, blood_color * 0.70, coag_rim * 0.58);
	col = mix(col, arterial_tint, blood_mask * 0.94);

	// 5. Rain wetness darkening, clammy fever sweat sheen, grazing Fresnel, and analytical BACKLIGHT.
	float wet = clamp(wetness, 0.0, 1.0);
	float clammy = smoothstep(0.25, 0.85, inf) * 0.24;
	float eff_wet = clamp(max(wet, clammy), 0.0, 1.0);
	float rain_glint = wrapped_rain_glint(mod(v_world_pos, 256.0)) * wet;
	float fresnel = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 3.0);
	col *= mix(1.0, 0.66, wet);
	col += vec3(0.055, 0.065, 0.080) * fresnel * eff_wet * (0.55 + 0.45 * rain_glint);

	float wet_rough = mix(roughness_val, 0.12, eff_wet);
	ROUGHNESS = mix(wet_rough, 0.12, blood_mask * 0.84);
	METALLIC = metallic_val * (1.0 - blood_mask * 0.68);
	SPECULAR = mix(0.42, 0.90, max(eff_wet, blood_mask * 0.72));
	AO = mix(1.0, 0.48, stump_ring * 0.80);
	BACKLIGHT = sss_transmittance_color * (sss_strength * (1.0 - inf * 0.75) * (1.0 - blood_mask * 0.85) * 0.35);
	ALBEDO = col;
}
