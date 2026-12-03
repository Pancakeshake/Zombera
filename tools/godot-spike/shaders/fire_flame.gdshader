shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, unshaded;
#include "res://shaders/fire_billboard.gdshaderinc"

float flame_frame(vec2 uv, float frame) {
	vec2 grid = vec2(float(cols), float(rows));
	float index = mod(frame, grid.x * grid.y);
	vec2 inset = 0.5 * grid / vec2(textureSize(flipbook_tex, 0));
	vec2 tile_uv = clamp(uv, inset, 1.0 - inset);
	return texture(flipbook_tex, (vec2(mod(index, grid.x), floor(index / grid.x)) + tile_uv) / grid).a;
}

void fragment() {
	float height = 1.0 - UV.y;
	float seed = phase_age.x * 19.7;
	vec2 flow = vec2(UV.x * 4.3 + seed, height * 2.8 - sim_time * 2.25);
	float eddy = flow_noise(flow);
	float detail = flow_noise(flow * vec2(2.8, 1.9) + vec2(eddy * 1.8, sim_time * 0.35));
	float center = 0.5 + (eddy - 0.5) * (0.12 + 0.54 * height);
	float width = mix(0.46, 0.075, smoothstep(0.06, 1.0, height));
	float shell = 1.0 - abs(UV.x - center) / width - height * 0.82;
	float curls = detail;
	if (has_source_texture) {
		float frame = sim_time * fps + seed;
		vec2 uv = UV + vec2((eddy - 0.5) * 0.12, (detail - 0.5) * 0.09);
		curls = mix(flame_frame(uv, floor(frame)), flame_frame(uv, floor(frame) + 1.0), fract(frame));
	}
	float fuel = shell + (eddy - 0.5) * 0.86 + (detail - 0.5) * 1.08 + (curls - 0.24) * 1.32;
	// Break the lower silhouette into separate roots. A horizontal fade exposes the billboard on dark roads.
	float side = (UV.x - center) * 2.0;
	float root = 0.014 + side * side * 0.23 + (1.0 - detail) * 0.11;
	float foot = smoothstep(max(0.0, root - 0.065), root + 0.11, height);
	float border = smoothstep(0.0, 0.075, min(UV.x, 1.0 - UV.x));
	float cover = smoothstep(-0.18, 0.52, fuel) * foot * border * (1.0 - smoothstep(0.83, 1.0, height));
	float heat = clamp(fuel * 0.55 + (1.0 - height) * 0.19 + curls * 0.26, 0.0, 1.0);
	vec3 radiance = mix(vec3(0.55, 0.036, 0.002), vec3(1.35, 0.32, 0.016), smoothstep(0.11, 0.65, heat));
	radiance = mix(radiance, vec3(1.90, 1.28, 0.49), smoothstep(0.62, 1.0, heat));
	ALBEDO = radiance * mix(vec3(1.0), particle_color.rgb * tint_color.rgb, 0.26) * emission_boost;
	ALPHA = cover * particle_color.a * tint_color.a * soft_intersection(SCREEN_UV, INV_PROJECTION_MATRIX, VERTEX.z);
}
