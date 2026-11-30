// water_forward_plus.gdshader — Forward+ water for rivers, lakes and sea: depth-based colour and alpha,
// shoreline foam from the scene depth buffer, fresnel, scrolling procedural normals and rain ripples.
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
uniform vec3 shallow_color : source_color = vec3(0.16, 0.34, 0.33);
uniform vec3 deep_color : source_color = vec3(0.03, 0.11, 0.16);
uniform vec3 foam_color : source_color = vec3(0.86, 0.90, 0.90);
uniform float foam_width = 1.4;
uniform float depth_fade = 5.0;
uniform float rain : hint_range(0.0, 1.0) = 0.0;
uniform bool far_water = false;
uniform sampler2D near_cells : filter_nearest;
uniform vec4 near_bounds = vec4(0.0, 0.0, 1.0, 1.0);

varying vec3 v_world;

float hash21(vec2 p) { p = fract(p * vec2(123.34, 456.21)); p += dot(p, p + 45.32); return fract(p.x * p.y); }
float noise2(vec2 p) {
	vec2 i = floor(p); vec2 f = fract(p); f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash21(i), hash21(i + vec2(1, 0)), f.x), mix(hash21(i + vec2(0, 1)), hash21(i + vec2(1, 1)), f.x), f.y);
}
float waves(vec2 p, float t) {
	return noise2(p * 0.35 + vec2(t * 0.11, t * 0.07)) * 0.6 + noise2(p * 0.9 - vec2(t * 0.17, -t * 0.05)) * 0.3
		+ noise2(p * 2.3 + vec2(-t * 0.31, t * 0.23)) * 0.1;
}

void vertex() {
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	if (far_water && texture(near_cells, (v_world.xz - near_bounds.xy) * near_bounds.zw).r > 0.5) discard;
	float t = TIME;
	vec2 p = v_world.xz;
	float e = 0.25;
	float h = waves(p, t);
	float hx = waves(p + vec2(e, 0.0), t) - h;
	float hz = waves(p + vec2(0.0, e), t) - h;
	// Rain: dense small ripples while it rains.
	float r = rain * (noise2(p * 6.0 + t * 3.0) - 0.5) * 0.35;
	vec3 n_world = normalize(vec3(-(hx + r) * 1.6, 1.0, -(hz + r) * 1.6));
	NORMAL = normalize((VIEW_MATRIX * vec4(n_world, 0.0)).xyz);

	float depth_raw = texture(depth_tex, SCREEN_UV).r;
	vec4 upos = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, depth_raw, 1.0);
	vec3 scene_view = upos.xyz / upos.w;
	float thickness = max(0.0, VERTEX.z - scene_view.z);

	float deep = clamp(thickness / depth_fade, 0.0, 1.0);
	float foam_noise = noise2(p * 1.7 + vec2(t * 0.4, -t * 0.3));
	float foam = (1.0 - smoothstep(0.0, foam_width * (0.6 + 0.8 * foam_noise), thickness)) * smoothstep(0.0, 0.15, thickness);
	float fres = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 5.0);

	vec3 col = mix(shallow_color, deep_color, deep);
	col = mix(col, foam_color, foam * 0.10);
	ALBEDO = col;
	ROUGHNESS = clamp(mix(0.20, 0.38, rain) + fres * 0.55, 0.20, 0.92);
	METALLIC = 0.0;
	SPECULAR = 0.22 * (1.0 - fres * 0.75);
	ALPHA = clamp(mix(0.45, 0.94, deep) + fres * 0.3, 0.0, 1.0) * smoothstep(0.0, 0.65, deep);
}
