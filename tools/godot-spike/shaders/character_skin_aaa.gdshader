// character_skin_aaa.gdshader — AAA PBR survivor skin: subsurface scattering, warm blood
// transmittance, dual-scale procedural pore roughness/normal, melanin tone so faces never
// read flat chalk-white. Preserves the GLB's painted eyes/brows/lips via albedo_tex and
// discards body skin covered by equipped clothing (body_hide_mask) so no skin clips through.
// Shared by Character Creator preview rigs and live playable rigs.
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform vec4 skin_color : source_color = vec4(0.84, 0.67, 0.56, 1.0);
uniform vec4 sss_transmittance_color : source_color = vec4(0.62, 0.17, 0.14, 1.0);
uniform float sss_strength : hint_range(0.0, 1.0) = 0.42;
uniform float roughness_base : hint_range(0.0, 1.0) = 0.52;
uniform float pore_detail : hint_range(0.0, 2.0) = 0.65;
uniform float rim_strength : hint_range(0.0, 1.0) = 0.30;

// Painted face/skin detail from the source GLB (eyes, irises, brows, lips); white when absent.
uniform sampler2D albedo_tex : source_color, hint_default_white;
uniform bool has_albedo_tex = false;

// Hide body skin under clothing. Bits: 1=Torso/Belly 2=Arms 4=Hands 8=Legs 16=Feet.
// Height/width bands are normalized against the body mesh AABB (set from C#) so they
// self-calibrate to the rig. shortcut: bands assume a T-pose bind mesh; tune if arms hang.
uniform int body_hide_mask = 0;
uniform float body_min_y = 0.0;
uniform float body_height = 1.0;
uniform float body_half_w = 1.0;

varying vec3 v_world_pos;
varying vec3 v_local_pos;
varying vec2 v_uv;

float hash31(vec3 p) {
	p = fract(p * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yxz + 33.33);
	return fract((p.x + p.y) * p.z);
}

void vertex() {
	v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_local_pos = VERTEX;
	v_uv = UV;
}

void fragment() {
	if (body_hide_mask != 0) {
		float hy = clamp((v_local_pos.y - body_min_y) / max(body_height, 0.0001), 0.0, 1.0);
		float ax = abs(v_local_pos.x) / max(body_half_w, 0.0001);
		bool hide = false;
		if ((body_hide_mask & 16) != 0 && hy < 0.07) hide = true;
		if ((body_hide_mask & 8) != 0 && hy >= 0.07 && hy < 0.50 && ax < 0.55) hide = true;
		if ((body_hide_mask & 1) != 0 && hy >= 0.48 && hy < 0.78 && ax < 0.55) hide = true;
		if ((body_hide_mask & 2) != 0 && hy >= 0.45 && hy < 0.82 && ax >= 0.45) hide = true;
		if ((body_hide_mask & 4) != 0 && ax >= 0.78) hide = true;
		if (hide) discard;
	}

	// Wrap world coords to keep float32 procedural noise stable far from the origin.
	vec3 wp = mod(v_world_pos, 256.0);
	float micro = hash31(wp * 420.0);
	float macro = hash31(wp * 46.0);
	// Painted albedo (eyes/brows/lips) tinted by the chosen skin tone; white when untextured.
	vec3 tex_albedo = has_albedo_tex ? texture(albedo_tex, v_uv).rgb : vec3(1.0);
	// Dual-scale melanin variation + subtle eye-socket/cheek shading (downward normals)
	// keep untextured skin from ever reading as a flat chalk-white plastic.
	vec3 albedo = skin_color.rgb * (0.93 + macro * 0.10) * tex_albedo;
	float socket = has_albedo_tex ? 0.0 : clamp(-NORMAL.y, 0.0, 1.0) * 0.14;
	ALBEDO = albedo * (1.0 - socket);
	METALLIC = 0.0;
	SPECULAR = 0.35;
	ROUGHNESS = clamp(roughness_base + (micro - 0.5) * pore_detail * 0.25, 0.22, 0.95);
	NORMAL_MAP = vec3(0.5 + (micro - 0.5) * pore_detail * 0.35,
		0.5 + (macro - 0.5) * pore_detail * 0.35, 1.0);
	NORMAL_MAP_DEPTH = 0.5;
	RIM = rim_strength;
	RIM_TINT = 0.4;
	SSS_STRENGTH = sss_strength;
	SSS_TRANSMITTANCE_COLOR = sss_transmittance_color;
	SSS_TRANSMITTANCE_DEPTH = 0.18;
	SSS_TRANSMITTANCE_BOOST = 0.1;
}
