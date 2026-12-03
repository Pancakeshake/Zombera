shader_type spatial;

uniform sampler2D ground_color : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D ground_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D ground_mask : filter_linear_mipmap_anisotropic, repeat_enable;
varying vec2 ground_uv;

void vertex() {
	ground_uv = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz * 0.85;
}

void fragment() {
	vec4 mask = texture(ground_mask, ground_uv);
	ALBEDO = texture(ground_color, ground_uv).rgb;
	NORMAL_MAP = texture(ground_normal, ground_uv).rgb;
	METALLIC = mask.r;
	AO = mask.g;
	ROUGHNESS = 1.0 - mask.a;
}
