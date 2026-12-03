shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_back;

uniform sampler2D albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D normal_tex : hint_normal, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D surface_mask : filter_linear_mipmap_anisotropic, repeat_disable;
varying vec2 splat_uv;
varying flat vec4 stain_color;
varying flat float mirror_sign;

void vertex() {
	vec2 origin = MODEL_MATRIX[3].xz;
	mirror_sign = fract(dot(origin, vec2(0.573, 0.417))) < 0.5 ? -1.0 : 1.0;
	splat_uv = VERTEX.xz * vec2(mirror_sign, 1.0) + 0.5;
	stain_color = COLOR;
}

void fragment() {
	vec4 pigment = texture(albedo_tex, splat_uv);
	vec4 surface = texture(surface_mask, splat_uv);
	float wet = smoothstep(0.018, 0.11, stain_color.r);
	float film = smoothstep(0.18, 0.94, pigment.a);
	vec3 aging = mix(vec3(0.16, 0.22, 0.09), vec3(0.32, 0.11, 0.15), wet);
	ALBEDO = pigment.rgb * mix(vec3(1.0), aging, surface.b) * mix(1.10, 0.78, film);
	METALLIC = surface.r;
	AO = surface.g;
	ROUGHNESS = mix(0.76, max(0.30, 1.0 - surface.a), wet);
	SPECULAR = mix(0.15, 0.36, wet);
	vec3 normal = texture(normal_tex, splat_uv).rgb;
	normal.x = 0.5 + (normal.x - 0.5) * mirror_sign;
	NORMAL_MAP = normal;
	NORMAL_MAP_DEPTH = 0.34 * film;
	ALPHA = pigment.a * stain_color.a;
}
