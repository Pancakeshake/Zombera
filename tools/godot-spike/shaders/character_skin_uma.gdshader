// UMA rig skin with fitted garment masks and Head-bone facial landmarks.
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform vec4 skin_color : source_color = vec4(0.84, 0.67, 0.56, 1.0);
uniform vec4 sss_transmittance_color : source_color = vec4(0.62, 0.17, 0.14, 1.0);
uniform float sss_strength : hint_range(0.0, 1.0) = 0.42;
uniform float roughness_base : hint_range(0.0, 1.0) = 0.58;
uniform float pore_detail : hint_range(0.0, 2.0) = 0.65;
uniform float rim_strength : hint_range(0.0, 1.0) = 0.22;
uniform sampler2D albedo_tex : source_color, hint_default_white;
uniform bool has_albedo_tex = false;
uniform int body_hide_mask = 0;
uniform float body_min_y = 0.0;
uniform float body_height = 1.76;
uniform float body_half_w = 0.69;
uniform float torso_center_z = -0.02;
uniform float thigh_min_hy = 0.25;
uniform float boot_hide_y = 0.085;
uniform mat4 mesh_to_actor = mat4(1.0);
uniform bool use_head_space = false;
uniform mat4 head_inv_xform = mat4(1.0);
uniform float head_eye_x = 0.031;
uniform float head_eye_y = 0.104;
uniform float head_lip_y = 0.036;

varying vec3 v_local_pos;
varying vec3 v_actor_normal;
varying vec3 v_head_pos;
varying vec3 v_head_normal;
varying vec2 v_uv;

#include "res://shaders/character_skin_detail.gdshaderinc"

void vertex() {
	v_local_pos = (mesh_to_actor * vec4(VERTEX, 1.0)).xyz;
	v_uv = UV;
	vec3 na = (mesh_to_actor * vec4(NORMAL, 0.0)).xyz;
	v_actor_normal = length(na) > 0.0001 ? normalize(na) : vec3(0.0, 0.0, 1.0);
	v_head_pos = (head_inv_xform * vec4(VERTEX, 1.0)).xyz;
	vec3 nh = (head_inv_xform * vec4(NORMAL, 0.0)).xyz;
	v_head_normal = length(nh) > 0.0001 ? normalize(nh) : vec3(0.0, 0.0, -1.0);
}

void fragment() {
	vec2 detail = filtered_skin_detail(v_local_pos);
	if (body_hide_mask < 0) { discard; }
	float hy = clamp((v_local_pos.y - body_min_y) / max(body_height, 0.0001), 0.0, 1.0);
	float ax = abs(v_local_pos.x);
	float az = v_local_pos.z;
	if (body_hide_mask != 0 && hy < 0.79) {
		bool f = (az >= torso_center_z);
		bool h = false;
		if ((body_hide_mask & 1) != 0 && hy >= 0.63 && hy < 0.69 && ax < 0.21 && f) { h = true; }
		if ((body_hide_mask & 2) != 0 && !f && hy >= 0.54 && ax < 0.21 && (ax < 0.14 ? hy < 0.69 : hy < 0.76)) { h = true; }
		if ((body_hide_mask & 4) != 0 && hy >= 0.50 && hy < 0.64 && ax < 0.20) { h = true; }
		if ((body_hide_mask & 8) != 0 && hy >= 0.60 && hy < 0.775 && ax >= 0.17 && ax < 0.36) { h = true; }
		if ((body_hide_mask & 16) != 0 && ((hy >= 0.45 && hy < 0.64 && ax >= 0.24 && ax < 0.55) || (hy >= 0.56 && hy < 0.76 && ax >= 0.36 && ax < 0.55))) { h = true; }
		if ((body_hide_mask & 32) != 0 && ((hy >= 0.36 && hy < 0.49 && ax >= 0.22) || (hy >= 0.50 && hy < 0.73 && ax >= 0.55))) { h = true; }
		if ((body_hide_mask & 64) != 0 && hy >= 0.43 && hy < 0.525 && ax < 0.22) { h = true; }
		if ((body_hide_mask & 128) != 0 && hy >= thigh_min_hy && hy < 0.45 && ax < 0.22) { h = true; }
		if ((body_hide_mask & 256) != 0 && hy >= 0.052 && hy < 0.285 && ax < 0.30) { h = true; }
		if ((body_hide_mask & 512) != 0 && hy < boot_hide_y) { h = true; }
		if (h) { discard; }
	}

	vec3 tex_albedo = has_albedo_tex ? texture(albedo_tex, v_uv).rgb : vec3(1.0);
	float luma = dot(skin_color.rgb, vec3(0.299, 0.587, 0.114));
	vec3 rich = mix(vec3(luma), skin_color.rgb, 1.18) * vec3(0.95, 0.90, 0.87);
	vec3 col = rich * (0.94 + detail.y * 0.09) * tex_albedo;
	vec3 an = normalize(v_actor_normal);
	vec3 hn = normalize(v_head_normal);
	float fx = use_head_space ? (abs(v_head_pos.x) / max(head_eye_x, 0.01)) : (ax / 0.031);
	float fy = use_head_space ? ((v_head_pos.y - head_lip_y) / max(head_eye_y - head_lip_y, 0.01)) : ((hy - 0.845) / 0.041);
	vec3 fn = use_head_space ? vec3(hn.x, hn.y, -hn.z) : an;
	float ff = use_head_space ? (smoothstep(0.046, 0.074, -v_head_pos.z) * smoothstep(0.08, 0.42, -hn.z)) : (smoothstep(0.025, 0.065, az) * smoothstep(0.12, 0.46, an.z) * smoothstep(0.81, 0.835, hy) * (1.0 - smoothstep(0.955, 0.985, hy)));
	float face = ff * (1.0 - smoothstep(2.15, 2.75, fx)) * smoothstep(-0.85, -0.52, fy) * (1.0 - smoothstep(1.52, 1.85, fy));
	float pf = (has_albedo_tex ? 0.0 : 1.0) * face;
	float brow = pf * (1.0 - smoothstep(0.048, 0.105, abs(fy - (1.245 + 0.060 * smoothstep(0.42, 1.08, fx) - 0.095 * smoothstep(1.12, 1.68, fx))))) * smoothstep(0.32, 0.52, fx) * (1.0 - smoothstep(1.42, 1.74, fx));
	float orb_ao = pf * (1.0 - smoothstep(0.22, 0.60, length(vec2((fx - 1.0) * 0.82, (fy - 1.0) * 1.38)))) * (0.58 + 0.42 * smoothstep(0.94, 1.16, fy));
	float sclera = pf * (1.0 - smoothstep(0.68, 1.02, length(vec2((fx - 1.0) / 0.37, (fy - 0.995) / 0.095))));
	float iris_r = length(vec2((fx - 1.0) / 0.165, (fy - 0.995) / 0.088));
	float iris = sclera * (1.0 - smoothstep(0.76, 1.02, iris_r));
	float limbal = iris * smoothstep(0.62, 0.88, iris_r);
	float pupil = sclera * (1.0 - smoothstep(0.30, 0.46, iris_r));
	float glint = sclera * (1.0 - smoothstep(0.42, 0.92, length(vec2((fx - 0.945) / 0.050, (fy - 1.030) / 0.030))));
	float lash = pf * (1.0 - smoothstep(0.024, 0.056, abs(fy - (1.078 - 0.26 * (fx - 1.0) * (fx - 1.0))))) * smoothstep(0.56, 0.72, fx) * (1.0 - smoothstep(1.26, 1.44, fx));
	float lo_lid = pf * (1.0 - smoothstep(0.014, 0.036, abs(fy - (0.908 + 0.12 * (fx - 1.0) * (fx - 1.0))))) * smoothstep(0.62, 0.78, fx) * (1.0 - smoothstep(1.22, 1.38, fx));
	float n_br = pf * (1.0 - smoothstep(0.11, 0.29, fx)) * smoothstep(0.42, 0.56, fy) * (1.0 - smoothstep(1.06, 1.24, fy)) * smoothstep(0.38, 0.82, fn.z);
	float n_side = pf * smoothstep(0.22, 0.36, fx) * (1.0 - smoothstep(0.42, 0.60, fx)) * smoothstep(0.42, 0.56, fy) * (1.0 - smoothstep(0.98, 1.16, fy)) * smoothstep(0.16, 0.52, abs(fn.x));
	float u_nose = pf * (1.0 - smoothstep(0.26, 0.48, fx)) * smoothstep(0.24, 0.34, fy) * (1.0 - smoothstep(0.38, 0.47, fy));
	float nostril = pf * (1.0 - smoothstep(0.065, 0.145, length(vec2((fx - 0.24) * 0.9, (fy - 0.37) * 1.6))));
	float up_lip = smoothstep(-0.008, 0.032, fy) * (1.0 - smoothstep(0.082, 0.155 - 0.045 * fx, fy));
	float lo_lip = smoothstep(-0.165 + 0.05 * fx, -0.090, fy) * (1.0 - smoothstep(-0.010, 0.018, fy));
	float lip = pf * (1.0 - smoothstep(0.48, 0.84, fx)) * clamp(up_lip + lo_lip, 0.0, 1.0);
	float m_line = pf * (1.0 - smoothstep(0.54, 0.84, fx)) * (1.0 - smoothstep(0.014, 0.042, abs(fy - 0.002)));
	float chin_h = pf * (1.0 - smoothstep(0.32, 0.68, fx)) * smoothstep(-0.34, -0.22, fy) * (1.0 - smoothstep(-0.16, -0.09, fy));
	float cheek = pf * smoothstep(0.74, 1.14, fx) * (1.0 - smoothstep(1.55, 2.05, fx)) * smoothstep(0.45, 0.68, fy) * (1.0 - smoothstep(0.82, 0.98, fy));
	float jaw = pf * smoothstep(0.25, 0.72, abs(fn.x)) * (1.0 - smoothstep(0.55, 1.10, fy));
	col = mix(col, col * vec3(1.05, 0.91, 0.89), cheek * 0.38) * (1.0 + n_br * 0.13);
	col = mix(col, mix(rich * vec3(0.84, 0.48, 0.46), vec3(0.48, 0.17, 0.16), 0.44) * mix(0.86, 1.07, clamp(lo_lip, 0.0, 1.0)), lip * 0.78);
	col = mix(col, mix(rich * 0.16, vec3(0.055, 0.038, 0.028), 0.72), brow * 0.94);
	col = mix(col, vec3(0.92, 0.89, 0.86) * (1.0 - 0.18 * smoothstep(1.01, 1.08, fy)), sclera * 0.90);
	col = mix(col, mix(vec3(0.30, 0.20, 0.10), vec3(0.06, 0.04, 0.03), limbal), iris * 0.95);
	col = mix(col, vec3(0.015, 0.014, 0.016), pupil * 0.96);
	col = mix(col, vec3(0.98, 0.96, 0.92), glint * 0.95);
	float ao = (has_albedo_tex ? 0.05 : 0.13) * clamp(-an.y, 0.0, 1.0) + 0.11 * pf * clamp(-fn.y, 0.0, 1.0) + 0.24 * orb_ao * (1.0 - sclera * 0.88) + 0.98 * lash + 0.24 * lo_lid + 0.16 * n_side + 0.28 * u_nose + 0.44 * nostril + 0.50 * m_line + 0.22 * chin_h + 0.16 * jaw;
	ALBEDO = col * (1.0 - clamp(ao, 0.0, 0.78) * (1.0 - max(iris, glint) * 0.82));
	EMISSION = vec3(0.22, 0.21, 0.19) * glint;
	METALLIC = 0.0;
	SPECULAR = mix(0.24, 0.56, max(iris, glint));
	ROUGHNESS = mix(clamp(roughness_base - (face * smoothstep(0.15, 0.65, fn.y) * 0.06 + n_br * 0.09) - lip * 0.14 + (detail.x - 0.5) * pore_detail * 0.20, 0.26, 0.92), 0.12, max(iris, glint));
	RIM = rim_strength;
	RIM_TINT = 0.35;
	BACKLIGHT = sss_transmittance_color.rgb * (sss_strength * 0.38);
}
