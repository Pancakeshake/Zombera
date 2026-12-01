// modular_character_gore.gdshader — Milestone G32 Forward+ spatial shader porting
// Zombera/ModularCharacter: body-hide bitmask (UV3/CUSTOM0 + body_zone_map fallback),
// 5-zone sever discard mask (UV2: Head/LeftArm/RightArm/LeftLeg/RightLeg) + coagulated
// cut-edge blood ring, dynamic blood splatter/drip, necrotic infection veins, and rain wetness.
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

uniform float blood_amount : hint_range(0.0, 1.0) = 0.0;
uniform vec3 blood_color : source_color = vec3(0.30, 0.018, 0.022);
uniform vec3 fresh_arterial_color : source_color = vec3(0.46, 0.025, 0.028);
uniform float sever_edge_blood : hint_range(0.0, 1.0) = 0.90;

uniform float infected_progress : hint_range(0.0, 1.0) = 0.0;
uniform vec3 infected_tint : source_color = vec3(0.46, 0.51, 0.42);
uniform vec3 vein_color : source_color = vec3(0.18, 0.07, 0.13);

uniform float wetness : hint_range(0.0, 1.0) = 0.0;

varying float v_sever_discard;
varying float v_sever_edge;
varying float v_body_zone_id;
varying vec3 v_local_pos;

float local_splatter_pattern(vec3 p) {
	vec3 q = fract(p * 3.75 + vec3(0.17, 0.31, 0.53));
	float wave_a = sin(q.x * 18.8495 + cos(q.z * 12.5663) * 1.4);
	float wave_b = cos(q.y * 15.7079 + sin(q.x * 12.5663 + q.z * 9.4247) * 1.1);
	float drip = smoothstep(0.15, 0.92, 0.5 + 0.5 * sin(q.x * 25.1327 + q.z * 21.9911)) * (1.0 - clamp(p.y * 0.45, 0.0, 0.75));
	return clamp(0.42 + 0.32 * wave_a * wave_b + 0.28 * drip, 0.0, 1.0);
}

void vertex() {
	v_local_pos = VERTEX;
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

	// 3. Necrotic zombie infection pallor + branching subcutaneous veins.
	if (infected_progress > 0.001) {
		float luma = dot(col, vec3(0.299, 0.587, 0.114));
		vec3 pale_rot = mix(col, vec3(luma) * infected_tint * 1.42, infected_progress * 0.86);
		float vein_a = sin(v_local_pos.x * 38.0 + sin(v_local_pos.y * 24.0 + v_local_pos.z * 26.0) * 1.9);
		float vein_b = cos(v_local_pos.z * 34.0 - sin(v_local_pos.y * 29.0 + v_local_pos.x * 19.0) * 1.5);
		float vein_mask = smoothstep(0.82, 0.98, max(vein_a, vein_b * 0.92)) * infected_progress * 0.45;
		col = mix(pale_rot, vein_color, vein_mask);
	}

	// 4. Dynamic arterial blood splatter, vertical drip streaks, and severed stump edge blood.
	float pattern = local_splatter_pattern(v_local_pos);
	float hit_blood = clamp(blood_amount * smoothstep(0.26, 0.84, pattern + blood_amount * 0.48), 0.0, 1.0);
	float stump_blood = severed_zone_mask != 0u ? clamp(v_sever_edge * sever_edge_blood, 0.0, 1.0) : 0.0;
	float blood_mask = max(hit_blood, stump_blood);
	vec3 arterial_tint = mix(blood_color, fresh_arterial_color, clamp(stump_blood + blood_amount * 0.35, 0.0, 1.0));
	col = mix(col, arterial_tint, blood_mask * 0.90);

	// 5. Dynamic rain wetness darkening, roughness drop, and glossy wet-blood response.
	col *= mix(1.0, 0.70, wetness);
	float wet_rough = mix(roughness_val, 0.14, wetness);
	ROUGHNESS = mix(wet_rough, 0.20, blood_mask * 0.72);
	METALLIC = metallic_val * (1.0 - blood_mask * 0.55);
	SPECULAR = mix(0.45, 0.82, max(wetness, blood_mask * 0.55));
	ALBEDO = col;
}
