// modular_character.gdshader — Zombera Forward+ spatial shader replicating Zombera/ModularCharacter:
// body-hide zone bitmasking, 5-zone limb dismemberment clipping + cut-edge blood, zombie infection rot,
// blood splatter, and dynamic rain wetness.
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
uniform vec3 blood_color : source_color = vec3(0.34, 0.02, 0.02);
uniform float sever_edge_blood : hint_range(0.0, 1.0) = 0.85;
uniform float infected_progress : hint_range(0.0, 1.0) = 0.0;
uniform vec3 infected_tint : source_color = vec3(0.46, 0.50, 0.42);
uniform vec3 vein_color : source_color = vec3(0.20, 0.08, 0.14);
uniform float wetness : hint_range(0.0, 1.0) = 0.0;

varying float v_sever_flag;
varying float v_sever_edge;
varying vec2 v_uv2;
varying vec3 v_local_pos;

void vertex() {
	v_local_pos = VERTEX;
	v_uv2 = UV2;
	v_sever_flag = 0.0;
	v_sever_edge = UV2.y;
	if (severed_zone_mask != 0u) {
		uint sever_zone = uint(round(UV2.x * 255.0));
		if (sever_zone > 0u && ((severed_zone_mask & (1u << (sever_zone - 1u))) != 0u)) {
			v_sever_flag = 1.0;
		}
	}
}

void fragment() {
	if (severed_zone_mask != 0u && v_sever_flag > 0.5) {
		discard;
	}

	if (use_body_hide && body_hide_mask != 0u) {
		float zone_sample = v_uv2.x > 0.001 ? v_uv2.x : texture(body_zone_map, UV).r;
		uint zone_id = uint(round(zone_sample * 255.0));
		if (zone_id > 0u && ((body_hide_mask & (1u << (zone_id - 1u))) != 0u)) {
			discard;
		}
	}

	vec3 tex_col = has_albedo_tex ? texture(albedo_tex, UV).rgb : vec3(1.0);
	vec3 col = tex_col * base_color.rgb * COLOR.rgb;

	// Zombie infection rot: desaturated pallor + necrotic vein pattern.
	if (infected_progress > 0.001) {
		float luma = dot(col, vec3(0.299, 0.587, 0.114));
		vec3 rot_base = mix(col, vec3(luma) * infected_tint * 1.45, infected_progress * 0.85);
		float vein_wave = sin(v_local_pos.x * 36.0 + sin(v_local_pos.y * 22.0 + v_local_pos.z * 28.0) * 1.8);
		float vein_mask = smoothstep(0.84, 0.98, vein_wave) * infected_progress * 0.42;
		col = mix(rot_base, vein_color, vein_mask);
	}

	// Blood splatter + severed stump edge saturation.
	float splatter = 0.5 + 0.5 * sin(v_local_pos.y * 19.0 + v_local_pos.x * 27.0) * cos(v_local_pos.z * 23.0);
	float blood_mask = clamp(blood_amount * smoothstep(0.28, 0.82, splatter + blood_amount * 0.45), 0.0, 1.0);
	if (severed_zone_mask != 0u) {
		blood_mask = max(blood_mask, clamp(v_sever_edge * sever_edge_blood, 0.0, 1.0));
	}
	col = mix(col, blood_color, blood_mask * 0.88);

	// Dynamic wetness darkening and glossy specular response.
	col *= mix(1.0, 0.72, wetness);
	float wet_rough = mix(roughness_val, 0.16, wetness);
	ROUGHNESS = mix(wet_rough, 0.24, blood_mask * 0.65);
	METALLIC = metallic_val * (1.0 - blood_mask * 0.5);
	SPECULAR = mix(0.45, 0.78, max(wetness, blood_mask * 0.5));
	ALBEDO = col;
}
