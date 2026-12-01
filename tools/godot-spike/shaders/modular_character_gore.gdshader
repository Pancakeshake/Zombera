// modular_character_gore.gdshader — Milestone G32/A11 Forward+ spatial shader porting
// Zombera/ModularCharacter: body-hide bitmask (UV3/CUSTOM0 + body_zone_map fallback),
// 5-zone sever discard mask (UV2: Head/LeftArm/RightArm/LeftLeg/RightLeg) with dark arterial
// stump ring, multi-scale wet-crimson blood splatter, necrotic skin/veins, and rain specular sheen.
// All world/object procedural noise coordinates are wrapped via mod(..., 256.0) for float32 safety.
shader_type spatial;
render_mode cull_back, depth_draw_opaque, diffuse_burley, specular_schlick_ggx;

uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform bool has_albedo_tex = false;
uniform vec4 base_color : source_color = vec4(1.0, 1.0, 1.0, 1.0);
uniform float roughness_val : hint_range(0.0, 1.0) = 0.68;
uniform float metallic_val : hint_range(0.0, 1.0) = 0.0;

uniform sampler2D body_zone_map : filter_nearest, repeat_disable;
uniform bool use_body_hide = false;
uniform uint body_hide_mask = 0u;
uniform uint severed_zone_mask = 0u;

// Unity parity aliases: _BloodAmount -> blood_amount, _InfectedProgress -> infected_progress,
// _Wetness -> wetness, _SeveredZoneMask -> severed_zone_mask.
uniform float blood_amount : hint_range(0.0, 1.0) = 0.0;
uniform vec3 blood_color : source_color = vec3(0.24, 0.014, 0.018);
uniform vec3 fresh_arterial_color : source_color = vec3(0.48, 0.022, 0.026);
uniform vec3 dark_stump_color : source_color = vec3(0.14, 0.008, 0.011);
uniform float sever_edge_blood : hint_range(0.0, 1.0) = 0.94;

uniform float infected_progress : hint_range(0.0, 1.0) = 0.0;
uniform vec3 infected_tint : source_color = vec3(0.43, 0.49, 0.39);
uniform vec3 cyanotic_tint : source_color = vec3(0.26, 0.28, 0.32);
uniform vec3 vein_color : source_color = vec3(0.16, 0.06, 0.12);

uniform float wetness : hint_range(0.0, 1.0) = 0.0;

varying float v_sever_discard;
varying float v_sever_edge;
varying float v_body_zone_id;
varying vec3 v_local_pos;
varying vec3 v_world_pos;

float wrapped_hash3(vec3 p) {
	vec3 wp = mod(p, 256.0);
	float h = dot(wp, vec3(127.1, 311.7, 74.7));
	return fract(sin(h) * 43758.5453);
}

float wrapped_splatter_mask(vec3 local_p, vec3 world_p) {
	vec3 lp = mod(local_p, 256.0);
	vec3 wp = mod(world_p, 256.0);
	vec3 q = fract(lp * 3.85 + vec3(0.17, 0.31, 0.53));
	float macro_wave = sin(q.x * 18.8495 + cos(q.z * 12.5663) * 1.45) * cos(q.y * 15.7079 + sin(q.x * 9.4247) * 1.15);
	float fine_speck = wrapped_hash3(floor(mod(lp * 22.0 + wp * 0.25, 256.0)));
	float streaks = smoothstep(0.22, 0.90, 0.5 + 0.5 * sin(q.x * 25.1327 + q.z * 21.9911));
	float gravity_drip = streaks * (1.0 - clamp(lp.y * 0.42, 0.0, 0.78));
	return clamp(0.36 + 0.30 * macro_wave + 0.26 * gravity_drip + 0.16 * smoothstep(0.62, 0.96, fine_speck), 0.0, 1.0);
}

float wrapped_necrotic_veins(vec3 local_p) {
	vec3 lp = mod(local_p, 256.0);
	float vein_a = sin(lp.x * 38.0 + sin(lp.y * 24.0 + lp.z * 26.0) * 1.9);
	float vein_b = cos(lp.z * 34.0 - sin(lp.y * 29.0 + lp.x * 19.0) * 1.55);
	float fine = sin(lp.y * 54.0 + cos(lp.x * 41.0 - lp.z * 37.0) * 1.3);
	return smoothstep(0.80, 0.98, max(max(vein_a, vein_b * 0.92), fine * 0.72));
}

float wrapped_rain_glint(vec3 world_p) {
	vec3 wp = mod(world_p, 256.0);
	float streak = 0.5 + 0.5 * sin(wp.x * 14.0 + wp.z * 14.0 + sin(wp.y * 9.0) * 1.2);
	return smoothstep(0.55, 0.95, streak);
}

void vertex() {
	v_local_pos = VERTEX;
	v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_sever_discard = 0.0;
	v_sever_edge = clamp(UV2.y, 0.0, 1.0);
	// UV3 encoded in CUSTOM0.x when authored on ModularCharacter meshes; falls back to body_zone_map in fragment.
	v_body_zone_id = CUSTOM0.x;

	if (severed_zone_mask != 0u) {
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
	// 1. 5-zone dismemberment clipping (Head=1, LeftArm=2, RightArm=3, LeftLeg=4, RightLeg=5).
	if (severed_zone_mask != 0u && v_sever_discard > 0.5) {
		discard;
	}

	// 2. Garment body-hide bitmasking via UV3 (CUSTOM0.x) or BodyZoneMask texture fallback.
	if (use_body_hide && body_hide_mask != 0u) {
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

	// 3. Necrotic zombie skin shift: desaturated pallor, cyanotic pooling, and subcutaneous veins.
	if (infected_progress > 0.001) {
		float luma = dot(col, vec3(0.299, 0.587, 0.114));
		float height_bruise = 1.0 - clamp(mod(v_local_pos.y, 256.0) * 0.55, 0.0, 0.85);
		vec3 rot_tint = mix(infected_tint, cyanotic_tint, height_bruise * 0.35 * infected_progress);
		vec3 pale_rot = mix(col, vec3(luma) * rot_tint * 1.38, infected_progress * 0.88);
		float vein_mask = wrapped_necrotic_veins(v_local_pos) * infected_progress * 0.48;
		col = mix(pale_rot, vein_color, vein_mask);
	}

	// 4. Wet-crimson blood splatter, coagulated border, and dark arterial severed stump ring.
	float splatter = wrapped_splatter_mask(v_local_pos, v_world_pos);
	float hit_blood = clamp(blood_amount * smoothstep(0.24, 0.82, splatter + blood_amount * 0.50), 0.0, 1.0);
	float coag_rim = clamp(blood_amount * smoothstep(0.14, 0.48, splatter + blood_amount * 0.36) - hit_blood, 0.0, 1.0);
	float stump_ring = severed_zone_mask != 0u ? smoothstep(0.16, 0.90, v_sever_edge) * sever_edge_blood : 0.0;
	float blood_mask = max(hit_blood, stump_ring);

	vec3 fresh_mix = mix(blood_color, fresh_arterial_color, clamp(blood_amount * 0.55 + hit_blood * 0.45, 0.0, 1.0));
	vec3 arterial_tint = mix(fresh_mix, dark_stump_color, clamp(stump_ring * 0.82, 0.0, 1.0));
	col = mix(col, blood_color * 0.72, coag_rim * 0.55);
	col = mix(col, arterial_tint, blood_mask * 0.94);

	// 5. Rain wetness darkening, grazing Fresnel sheen, and glossy wet-blood specular response.
	float rain_glint = wrapped_rain_glint(v_world_pos) * wetness;
	float fresnel = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 3.0);
	col *= mix(1.0, 0.66, wetness);
	col += vec3(0.055, 0.065, 0.080) * fresnel * wetness * (0.6 + 0.4 * rain_glint);

	float wet_rough = mix(roughness_val, 0.11, wetness);
	ROUGHNESS = mix(wet_rough, 0.13, blood_mask * 0.82);
	METALLIC = metallic_val * (1.0 - blood_mask * 0.65);
	SPECULAR = mix(0.45, 0.88, max(wetness, blood_mask * 0.70));
	AO = mix(1.0, 0.52, stump_ring * 0.75);
	ALBEDO = col;
}
