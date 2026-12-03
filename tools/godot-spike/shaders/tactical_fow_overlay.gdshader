// tactical_fow_overlay.gdshader — Single-observer 360-degree raycasted tactical line-of-sight &
// indoor/outdoor fog-of-war overlay. Darkens areas behind solid walls, closed doors, and tall fences
// while letting the active observer peer cleanly through windows and open doorways.
shader_type spatial;
render_mode blend_mix, depth_test_disabled, depth_draw_never, unshaded, cull_disabled;

uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
uniform sampler2D polar_vis : filter_linear, repeat_enable;
uniform vec3 observer_pos = vec3(0.0);
uniform float max_range = 58.0;
uniform float indoor_factor : hint_range(0.0, 1.0) = 0.0;
uniform float fow_strength : hint_range(0.0, 1.0) = 1.0;

void vertex() {
	POSITION = vec4(VERTEX.xy, 1.0, 1.0);
}

void fragment() {
	float raw_depth = texture(depth_tex, SCREEN_UV).r;
	float has_geo = step(0.00001, raw_depth);

	vec4 ndc = vec4(SCREEN_UV * 2.0 - 1.0, raw_depth, 1.0);
	vec4 view_p = INV_PROJECTION_MATRIX * ndc;
	view_p.xyz /= max(view_p.w, 0.00001);
	vec3 world_pos = (INV_VIEW_MATRIX * vec4(view_p.xyz, 1.0)).xyz;

	vec2 rel = world_pos.xz - observer_pos.xz;
	float dist = length(rel);
	float ang = fract((atan(rel.y, rel.x) + 3.14159265) * 0.15915494);

	float step_u = 1.0 / 360.0;
	float d_c = texture(polar_vis, vec2(ang, 0.5)).r;
	float d_l = texture(polar_vis, vec2(ang - step_u, 0.5)).r;
	float d_r = texture(polar_vis, vec2(ang + step_u, 0.5)).r;
	float vis_dist = max(d_c, max(d_l, d_r) * 0.96) * max_range;

	float b_in = mix(1.10, 0.28, indoor_factor);
	float b_out = mix(1.65, 0.46, indoor_factor);
	float outside_bubble = smoothstep(b_in, b_out, dist);
	float edge_lo = mix(0.15, 0.04, indoor_factor);
	float edge_hi = mix(1.15, 0.38, indoor_factor);
	float occluded = smoothstep(vis_dist + edge_lo, vis_dist + edge_hi, dist) * outside_bubble;
	float far_fade = smoothstep(max_range - 10.0, max_range, dist);
	float mask = max(occluded, far_fade * mix(0.35, 1.0, indoor_factor));

	float max_alpha = mix(0.50, 1.0, indoor_factor);
	ALBEDO = mix(vec3(0.025, 0.032, 0.048), vec3(0.008, 0.010, 0.015), indoor_factor);
	ALPHA = clamp(mask * max_alpha * fow_strength * has_geo, 0.0, 1.0);
}
