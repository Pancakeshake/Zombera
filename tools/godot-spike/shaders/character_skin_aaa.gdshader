// character_skin_aaa.gdshader — AAA PBR survivor skin: warm analytical subsurface wrap
// (BACKLIGHT), dual-scale procedural pore roughness, subtle analytic brow/socket/lip shading,
// and exact 10-zone anatomical meter-space body_hide_mask (with sacred hy >= 0.79 head/neck guard).
// Deliberately omits NORMAL_MAP (UMA GLBs export POSITION+NORMAL with zero TANGENT/UV0).
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform vec4 skin_color : source_color = vec4(0.84, 0.67, 0.56, 1.0);
uniform vec4 sss_transmittance_color : source_color = vec4(0.62, 0.17, 0.14, 1.0);
uniform float sss_strength : hint_range(0.0, 1.0) = 0.42;
uniform float roughness_base : hint_range(0.0, 1.0) = 0.54;
uniform float pore_detail : hint_range(0.0, 2.0) = 0.65;
uniform float rim_strength : hint_range(0.0, 1.0) = 0.24;

// Painted face/skin detail from source GLB when present; white when untextured.
uniform sampler2D albedo_tex : source_color, hint_default_white;
uniform bool has_albedo_tex = false;

// 10-zone anatomical bitmask in upright actor-local meter space (<0 hides whole surface):
// Bit 0 (1):FrontChest  Bit 1 (2):UpperBack  Bit 2 (4):Midriff   Bit 3 (8):UpperArms
// Bit 4 (16):Forearms   Bit 5 (32):Hands     Bit 6 (64):Pelvis   Bit 7 (128):Thighs
// Bit 8 (256):Calves    Bit 9 (512):Feet/Ankles. Head/neck (hy >= 0.79) is SACRED.
uniform int body_hide_mask = 0;
uniform float body_min_y = 0.0;
uniform float body_height = 1.76;
uniform float body_half_w = 0.69;
uniform float torso_center_z = -0.02;
uniform float thigh_min_hy = 0.25;
uniform float boot_hide_y = 0.085;
uniform mat4 mesh_to_actor = mat4(1.0);

varying vec3 v_world_pos;
varying vec3 v_local_pos;
varying vec3 v_actor_normal;
varying vec2 v_uv;

float hash31(vec3 p) {
	p = fract(p * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yxz + 33.33);
	return fract((p.x + p.y) * p.z);
}

void vertex() {
	v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_local_pos = (mesh_to_actor * vec4(VERTEX, 1.0)).xyz;
	vec3 n_actor = (mesh_to_actor * vec4(NORMAL, 0.0)).xyz;
	float n_len = length(n_actor);
	v_actor_normal = n_len > 0.0001 ? (n_actor / n_len) : vec3(0.0, 0.0, 1.0);
	v_uv = UV;
}

void fragment() {
	if (body_hide_mask < 0) {
		discard;
	}
	float hy = clamp((v_local_pos.y - body_min_y) / max(body_height, 0.0001), 0.0, 1.0);
	float ax = abs(v_local_pos.x);
	float az = v_local_pos.z;

	// Head, face, ears, and neck (hy >= 0.79) are NEVER discarded under any clothing mask.
	if (body_hide_mask != 0 && hy < 0.79) {
		bool is_front = (az >= torso_center_z);
		bool hide = false;
		if ((body_hide_mask & 1) != 0 && hy >= 0.63 && hy < 0.785 && ax < 0.21 && is_front) { hide = true; }
		if ((body_hide_mask & 2) != 0 && hy >= 0.54 && hy < 0.785 && ax < 0.21 && !is_front) { hide = true; }
		if ((body_hide_mask & 4) != 0 && hy >= 0.50 && hy < 0.64 && ax < 0.20) { hide = true; }
		if ((body_hide_mask & 8) != 0 && hy >= 0.60 && hy < 0.775 && ax >= 0.17 && ax < 0.36) { hide = true; }
		if ((body_hide_mask & 16) != 0 && ((hy >= 0.45 && hy < 0.64 && ax >= 0.24 && ax < 0.55) || (hy >= 0.56 && hy < 0.76 && ax >= 0.36 && ax < 0.55))) { hide = true; }
		if ((body_hide_mask & 32) != 0 && ((hy >= 0.36 && hy < 0.49 && ax >= 0.22) || (hy >= 0.50 && hy < 0.73 && ax >= 0.55))) { hide = true; }
		if ((body_hide_mask & 64) != 0 && hy >= 0.43 && hy < 0.525 && ax < 0.22) { hide = true; }
		if ((body_hide_mask & 128) != 0 && hy >= thigh_min_hy && hy < 0.45 && ax < 0.22) { hide = true; }
		if ((body_hide_mask & 256) != 0 && hy >= 0.07 && hy < 0.27 && ax < 0.20) { hide = true; }
		if ((body_hide_mask & 512) != 0 && hy < boot_hide_y) { hide = true; }
		if (hide) {
			discard;
		}
	}

	// Wrap world coords to keep float32 procedural noise stable far from origin.
	vec3 wp = mod(v_world_pos, 256.0);
	float micro = hash31(wp * 420.0);
	float macro = hash31(wp * 46.0);
	vec3 tex_albedo = has_albedo_tex ? texture(albedo_tex, v_uv).rgb : vec3(1.0);
	vec3 albedo = skin_color.rgb * (0.94 + macro * 0.09) * tex_albedo;

	// Subtle analytic brow, eye-socket, under-chin, and lip sculpting in actor space (zero NORMAL_MAP/dFdx).
	vec3 an = normalize(v_actor_normal);
	float face_zone = smoothstep(0.84, 0.87, hy) * smoothstep(0.10, 0.45, an.z);
	float eye_band = smoothstep(0.915, 0.935, hy) * (1.0 - smoothstep(0.946, 0.962, hy));
	float eye_lat = smoothstep(0.012, 0.026, ax) * (1.0 - smoothstep(0.044, 0.060, ax));
	float brow_cavity = face_zone * eye_band * eye_lat * (0.45 + 0.55 * clamp(-an.y, 0.0, 1.0));
	float lip_band = smoothstep(0.892, 0.901, hy) * (1.0 - smoothstep(0.910, 0.920, hy));
	float lip_lat = 1.0 - smoothstep(0.018, 0.034, ax);
	float lip_mask = (has_albedo_tex ? 0.0 : 1.0) * face_zone * lip_band * lip_lat * smoothstep(0.45, 0.78, an.z);
	float down_ao = (has_albedo_tex ? 0.05 : 0.13) * clamp(-NORMAL.y, 0.0, 1.0) + 0.09 * face_zone * clamp(-an.y, 0.0, 1.0);
	float total_cavity = clamp(down_ao + (has_albedo_tex ? 0.04 : 0.14) * brow_cavity, 0.0, 0.30);
	vec3 lip_tone = mix(skin_color.rgb * vec3(0.92, 0.64, 0.62), vec3(0.54, 0.24, 0.23), 0.32);
	vec3 shaded_albedo = mix(albedo, lip_tone, lip_mask * 0.38);

	ALBEDO = shaded_albedo * (1.0 - total_cavity);
	METALLIC = 0.0;
	SPECULAR = 0.32;
	float face_sheen = face_zone * smoothstep(0.15, 0.65, an.y) * 0.07;
	ROUGHNESS = clamp(roughness_base - face_sheen - lip_mask * 0.10 + (micro - 0.5) * pore_detail * 0.20, 0.26, 0.92);
	RIM = rim_strength;
	RIM_TINT = 0.35;
	BACKLIGHT = sss_transmittance_color.rgb * (sss_strength * 0.40);
}
