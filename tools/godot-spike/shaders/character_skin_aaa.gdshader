// character_skin_aaa.gdshader — AAA PBR survivor skin: warm analytical subsurface wrap
// (BACKLIGHT), dual-scale procedural pore roughness, sculpted facial landmark modeling
// (brow arches, orbital sockets, alive iris/lash crease, nose bridge/nostrils, lips & cheek planes),
// and exact 10-zone anatomical meter-space body_hide_mask (sacred hy >= 0.79 head/neck guard).
// Deliberately omits NORMAL_MAP (UMA GLBs export POSITION+NORMAL with zero TANGENT/UV0).
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform vec4 skin_color : source_color = vec4(0.84, 0.67, 0.56, 1.0);
uniform vec4 sss_transmittance_color : source_color = vec4(0.62, 0.17, 0.14, 1.0);
uniform float sss_strength : hint_range(0.0, 1.0) = 0.42;
uniform float roughness_base : hint_range(0.0, 1.0) = 0.58;
uniform float pore_detail : hint_range(0.0, 2.0) = 0.65;
uniform float rim_strength : hint_range(0.0, 1.0) = 0.22;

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

// Animation-invariant Head-bone local space (meters) pushed by Creator/Studio; falls back cleanly to actor-space.
uniform bool use_head_space = false;
uniform mat4 head_inv_xform = mat4(1.0);
uniform float head_eye_x = 0.031;
uniform float head_eye_y = 0.104;
uniform float head_lip_y = 0.036;

varying vec3 v_world_pos;
varying vec3 v_local_pos;
varying vec3 v_actor_normal;
varying vec3 v_head_pos;
varying vec3 v_head_normal;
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
	v_head_pos = (head_inv_xform * vec4(VERTEX, 1.0)).xyz;
	vec3 n_head = (head_inv_xform * vec4(NORMAL, 0.0)).xyz;
	float nh_len = length(n_head);
	v_head_normal = nh_len > 0.0001 ? (n_head / nh_len) : vec3(0.0, 0.0, -1.0);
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
		if ((body_hide_mask & 1) != 0 && hy >= 0.63 && hy < 0.715 && ax < 0.21 && is_front) { hide = true; }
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
	// Warm skin saturation & subtle melanin variation so faces never wash out to flat pale cream.
	float skin_luma = dot(skin_color.rgb, vec3(0.299, 0.587, 0.114));
	vec3 rich_skin = mix(vec3(skin_luma), skin_color.rgb, 1.16) * vec3(0.95, 0.91, 0.88);
	vec3 albedo = rich_skin * (0.94 + macro * 0.09) * tex_albedo;

	// Unified frontal face coordinates: fx=1.0 at eye center, fy=0.0 at lip line, fy=1.0 at eye center.
	vec3 an = normalize(v_actor_normal);
	vec3 hn = normalize(v_head_normal);
	float fx_head = abs(v_head_pos.x) / max(head_eye_x, 0.01);
	float fy_head = (v_head_pos.y - head_lip_y) / max(head_eye_y - head_lip_y, 0.01);
	float ff_head = smoothstep(0.048, 0.076, -v_head_pos.z) * smoothstep(0.10, 0.45, -hn.z);
	float fx_act = ax / 0.031;
	float fy_act = (hy - 0.845) / 0.041;
	float ff_act = smoothstep(0.025, 0.065, az) * smoothstep(0.12, 0.48, an.z) * smoothstep(0.81, 0.835, hy) * (1.0 - smoothstep(0.955, 0.985, hy));
	float fx = use_head_space ? fx_head : fx_act;
	float fy = use_head_space ? fy_head : fy_act;
	vec3 fn = use_head_space ? vec3(hn.x, hn.y, -hn.z) : an;
	float face_mask = (use_head_space ? ff_head : ff_act) * (1.0 - smoothstep(2.15, 2.75, fx)) * smoothstep(-0.85, -0.52, fy) * (1.0 - smoothstep(1.52, 1.85, fy));
	float proc_face = (has_albedo_tex ? 0.0 : 1.0) * face_mask;

	// 1. Defined arched eyebrows + natural orbital eye socket depth (never harsh black raccoons).
	float brow_arch_y = 1.24 + 0.055 * smoothstep(0.48, 1.12, fx) - 0.085 * smoothstep(1.16, 1.66, fx);
	float brow_mask = proc_face * (1.0 - smoothstep(0.038, 0.088, abs(fy - brow_arch_y))) * smoothstep(0.36, 0.56, fx) * (1.0 - smoothstep(1.42, 1.72, fx));
	float orb_r = length(vec2((fx - 1.0) * 0.84, (fy - 1.0) * 1.42));
	float orbit_ao = proc_face * (1.0 - smoothstep(0.20, 0.56, orb_r)) * (0.58 + 0.42 * smoothstep(0.94, 1.16, fy));

	// 2. Alive eye aperture: soft off-white sclera, dark iris/pupil, and crisp upper lash crease.
	float eye_r = length(vec2((fx - 1.0) / 0.31, (fy - 0.995) / 0.075));
	float sclera_mask = proc_face * (1.0 - smoothstep(0.68, 1.02, eye_r));
	float iris_r = length(vec2((fx - 1.0) / 0.145, (fy - 1.00) / 0.068));
	float iris_mask = sclera_mask * (1.0 - smoothstep(0.62, 1.02, iris_r));
	float pupil_mask = sclera_mask * (1.0 - smoothstep(0.28, 0.52, iris_r));
	float lash_y = 1.055 - 0.28 * (fx - 1.0) * (fx - 1.0);
	float lash_mask = proc_face * (1.0 - smoothstep(0.016, 0.046, abs(fy - lash_y))) * smoothstep(0.60, 0.76, fx) * (1.0 - smoothstep(1.24, 1.40, fx));

	// 3. Sculpted nose bridge highlight, nose side planes, under-nose tip & nostril shadows.
	float nose_bridge = proc_face * (1.0 - smoothstep(0.10, 0.27, fx)) * smoothstep(0.42, 0.56, fy) * (1.0 - smoothstep(1.06, 1.24, fy)) * smoothstep(0.40, 0.85, fn.z);
	float nose_side = proc_face * smoothstep(0.22, 0.36, fx) * (1.0 - smoothstep(0.42, 0.58, fx)) * smoothstep(0.42, 0.56, fy) * (1.0 - smoothstep(0.98, 1.16, fy)) * smoothstep(0.18, 0.55, abs(fn.x));
	float under_nose = proc_face * (1.0 - smoothstep(0.26, 0.48, fx)) * smoothstep(0.24, 0.34, fy) * (1.0 - smoothstep(0.38, 0.47, fy));
	float nostril = proc_face * (1.0 - smoothstep(0.06, 0.14, length(vec2((fx - 0.24) * 0.9, (fy - 0.37) * 1.6))));

	// 4. Warm natural lips, mouth parting crease, philtrum/chin hollow & cheek/jaw plane sculpting.
	float lip_w = 1.0 - smoothstep(0.46, 0.80, fx);
	float up_lip = smoothstep(-0.01, 0.032, fy) * (1.0 - smoothstep(0.075, 0.145 - 0.045 * fx, fy));
	float lo_lip = smoothstep(-0.155 + 0.05 * fx, -0.088, fy) * (1.0 - smoothstep(-0.012, 0.018, fy));
	float lip_mask = proc_face * lip_w * clamp(up_lip + lo_lip, 0.0, 1.0);
	float mouth_line = proc_face * (1.0 - smoothstep(0.52, 0.80, fx)) * (1.0 - smoothstep(0.012, 0.038, abs(fy - 0.005)));
	float chin_hollow = proc_face * (1.0 - smoothstep(0.32, 0.68, fx)) * smoothstep(-0.34, -0.22, fy) * (1.0 - smoothstep(-0.16, -0.09, fy));
	float cheek_blush = proc_face * smoothstep(0.75, 1.15, fx) * (1.0 - smoothstep(1.55, 2.05, fx)) * smoothstep(0.45, 0.68, fy) * (1.0 - smoothstep(0.82, 0.98, fy));
	float jaw_contour = proc_face * smoothstep(0.25, 0.72, abs(fn.x)) * (1.0 - smoothstep(0.55, 1.10, fy));

	// Composite tonal palette harmonized to skin_color so all 5 skin tones look natural.
	vec3 col = albedo;
	col = mix(col, col * vec3(1.04, 0.92, 0.90), cheek_blush * 0.32);
	col *= 1.0 + nose_bridge * 0.09;
	vec3 lip_tone = mix(rich_skin * vec3(0.84, 0.54, 0.52), vec3(0.44, 0.19, 0.19), 0.36);
	col = mix(col, lip_tone, lip_mask * 0.62);
	vec3 brow_tone = mix(rich_skin * 0.24, vec3(0.08, 0.058, 0.044), 0.58);
	col = mix(col, brow_tone, brow_mask * 0.68);
	col = mix(col, vec3(0.74, 0.70, 0.67), sclera_mask * 0.58);
	col = mix(col, vec3(0.11, 0.082, 0.062), iris_mask * 0.90);
	col = mix(col, vec3(0.022, 0.020, 0.020), pupil_mask * 0.92);

	float down_ao = (has_albedo_tex ? 0.05 : 0.13) * clamp(-NORMAL.y, 0.0, 1.0) + 0.11 * proc_face * clamp(-fn.y, 0.0, 1.0);
	float landmark_ao = 0.20 * orbit_ao + 0.56 * lash_mask + 0.10 * nose_side + 0.22 * under_nose + 0.26 * nostril + 0.32 * mouth_line + 0.16 * chin_hollow + 0.12 * jaw_contour;
	float total_ao = clamp(down_ao + landmark_ao, 0.0, 0.62);
	ALBEDO = col * (1.0 - total_ao * (1.0 - iris_mask * 0.65));

	METALLIC = 0.0;
	SPECULAR = mix(0.24, 0.52, iris_mask);
	float face_sheen = face_mask * smoothstep(0.15, 0.65, fn.y) * 0.06 + nose_bridge * 0.08;
	float base_rough = clamp(roughness_base - face_sheen - lip_mask * 0.12 + (micro - 0.5) * pore_detail * 0.20, 0.28, 0.92);
	ROUGHNESS = mix(base_rough, 0.14, iris_mask);
	RIM = rim_strength;
	RIM_TINT = 0.35;
	BACKLIGHT = sss_transmittance_color.rgb * (sss_strength * 0.38);
}
