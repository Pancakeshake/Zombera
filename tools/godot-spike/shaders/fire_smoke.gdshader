shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, diffuse_lambert_wrap, specular_disabled;
#include "res://shaders/fire_billboard.gdshaderinc"

void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float seed = phase_age.x;
	float age = phase_age.y;
	float angle = seed * TAU + (age - 0.5) * mix(-0.85, 0.85, seed);
	vec2 q = mat2(vec2(cos(angle), sin(angle)), vec2(-sin(angle), cos(angle))) * p;
	vec2 flow = q * 2.25 + vec2(seed * 23.0, -sim_time * 0.32);
	float eddy = flow_noise(flow);
	float detail = flow_noise(flow * 2.0 + eddy);
	vec2 drift = vec2(eddy - 0.5, detail - 0.5) * 0.16;
	float density = mix(eddy, detail, 0.35);
	if (has_source_texture) {
		// The author's grayscale sheet stores optical density in RGB, with opaque file alpha.
		density = texture(flipbook_tex, q * 0.47 + 0.5 + drift).r;
	}
	float edge = 1.0 - smoothstep(0.62, 1.0, length(p));
	float optical_depth = smoothstep(0.035 + age * 0.075, 0.80, density) * edge;
	// A rounded normal lets the same puff catch both the sun and the pooled firelight below it.
	NORMAL = normalize(vec3(p.x, -p.y, sqrt(max(0.05, 1.0 - dot(p, p)))));
	ALBEDO = particle_color.rgb * tint_color.rgb * mix(1.22, 0.78, density);
	ROUGHNESS = 1.0;
	ALPHA = optical_depth * particle_color.a * tint_color.a * soft_intersection(SCREEN_UV, INV_PROJECTION_MATRIX, VERTEX.z);
}
