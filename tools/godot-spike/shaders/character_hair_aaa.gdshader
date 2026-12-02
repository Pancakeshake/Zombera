// character_hair_aaa.gdshader — AAA matte strand hair: gentle Kajiya-Kay dual specular sheen,
// vertex-color + root-to-tip depth gradient, procedural strand breakup, double-sided (cull_disabled).
// Shared by Character Creator preview rigs and live playable rigs. Zero NORMAL_MAP / dFdx / return;.
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform vec4 hair_color : source_color = vec4(0.14, 0.10, 0.08, 1.0);
uniform vec4 tip_color : source_color = vec4(0.28, 0.20, 0.14, 1.0);
uniform vec4 spec_color : source_color = vec4(0.14, 0.12, 0.10, 1.0);
uniform float primary_shift : hint_range(-1.0, 1.0) = 0.06;
uniform float secondary_shift : hint_range(-1.0, 1.0) = -0.12;
uniform float primary_exp : hint_range(1.0, 256.0) = 64.0;
uniform float secondary_exp : hint_range(1.0, 256.0) = 16.0;
uniform float strand_breakup : hint_range(0.0, 2.0) = 0.65;
uniform float hair_y_min = -26.0;
uniform float hair_y_max = 6.0;

varying vec3 v_world_pos;
varying float v_root_tip;
varying vec3 v_hair_vc;

float hash11(float p) {
	p = fract(p * 0.1031);
	p *= p + 33.33;
	p *= p + p;
	return fract(p);
}

void vertex() {
	v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	// Crown (hair_y_max) -> lower tips (hair_y_min) drives natural root-to-tip shade gradient.
	v_root_tip = clamp((hair_y_max - VERTEX.y) / max(hair_y_max - hair_y_min, 0.01), 0.0, 1.0);
	v_hair_vc = COLOR.rgb;
}

void fragment() {
	// Wrap world coords to keep float32 procedural strand noise stable far from the origin.
	vec3 wp = mod(v_world_pos, 256.0);
	float strand = hash11(floor(wp.x * 180.0) + floor(wp.z * 180.0) * 7.0);
	vec3 base_albedo = mix(hair_color.rgb, tip_color.rgb, v_root_tip * 0.65);
	ALBEDO = base_albedo * v_hair_vc * (0.88 + strand * strand_breakup * 0.24);
	METALLIC = 0.0;
	SPECULAR = 0.24;
	ROUGHNESS = clamp(0.80 + (strand - 0.5) * strand_breakup * 0.18, 0.58, 0.94);
}

void light() {
	// Subtle matte Kajiya-Kay anisotropic strand highlight (prevents glossy plastic cap look).
	vec3 tang = normalize(cross(NORMAL, vec3(0.0, 1.0, 0.0)) + vec3(0.0001));
	vec3 half_v = normalize(VIEW + LIGHT);
	vec3 t1 = normalize(tang + NORMAL * primary_shift);
	vec3 t2 = normalize(tang + NORMAL * secondary_shift);
	float d1 = dot(t1, half_v);
	float d2 = dot(t2, half_v);
	float s1 = pow(sqrt(max(0.0, 1.0 - d1 * d1)), primary_exp);
	float s2 = pow(sqrt(max(0.0, 1.0 - d2 * d2)), secondary_exp);
	float ndl = clamp(dot(NORMAL, LIGHT), 0.0, 1.0);
	DIFFUSE_LIGHT += ALBEDO * LIGHT_COLOR * ATTENUATION * ndl;
	SPECULAR_LIGHT += spec_color.rgb * LIGHT_COLOR * ATTENUATION * (s1 * 0.45 + s2 * 0.25) * ndl;
}
