shader_type spatial;
render_mode blend_add, unshaded, depth_draw_never, cull_disabled;
#include "res://shaders/fire_billboard.gdshaderinc"

instance uniform float flash_energy : hint_range(0.0, 1.0) = 1.0;

void fragment() {
	// WarFX stores this sprite's coverage in grayscale. Its PNG alpha is opaque.
	float coverage;
	if (has_source_texture) {
		coverage = texture(flipbook_tex, UV).r;
	} else {
		vec2 d = UV * 2.0 - 1.0;
		coverage = pow(max(0.0, 1.0 - dot(d, d)), 3.0);
	}
	ALBEDO = tint_color.rgb * particle_color.rgb * emission_boost * mix(1.0, 1.35, night_intensity);
	ALPHA = coverage * flash_energy * tint_color.a * particle_color.a
		* soft_intersection(SCREEN_UV, INV_PROJECTION_MATRIX, VERTEX.z);
}
