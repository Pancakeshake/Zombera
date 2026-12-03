// Shared by the fire-cell flame and smoke materials. Animation follows the playing session clock.
uniform sampler2D flipbook_tex : filter_linear, repeat_disable;
uniform sampler2D depth_tex : hint_depth_texture, filter_nearest, repeat_disable;
uniform bool has_source_texture = false;
uniform float sim_time = 0.0;
uniform float fps = 8.0;
uniform int cols = 1;
uniform int rows = 1;
uniform vec4 tint_color : source_color = vec4(1.0);
uniform float emission_boost = 1.0;
uniform float soft_fade_dist = 0.35;
uniform float night_intensity = 0.0;
uniform float wetness = 0.0;

varying flat vec4 particle_color;
varying flat vec2 phase_age;

void vertex() {
	particle_color = COLOR;
	phase_age = INSTANCE_CUSTOM.xy;
	// Keep the emitter's pivot and horizontal wind lean in camera space, including at steep RTS angles.
	vec3 up = MODEL_MATRIX[1].xyz;
	vec3 right = INV_VIEW_MATRIX[0].xyz * length(MODEL_MATRIX[0].xyz);
	vec3 vertical = INV_VIEW_MATRIX[1].xyz * length(up)
		+ INV_VIEW_MATRIX[0].xyz * dot(vec3(up.x, 0.0, up.z), INV_VIEW_MATRIX[0].xyz);
	MODELVIEW_MATRIX = VIEW_MATRIX * mat4(vec4(right, 0.0), vec4(vertical, 0.0),
		INV_VIEW_MATRIX[2], MODEL_MATRIX[3]);
}

float soft_intersection(vec2 screen_uv, mat4 inverse_projection, float view_z) {
	float depth = texture(depth_tex, screen_uv).r;
	vec4 scene = inverse_projection * vec4(screen_uv * 2.0 - 1.0, depth, 1.0);
	return smoothstep(0.0, soft_fade_dist, view_z - scene.z / max(0.00001, scene.w));
}

float fire_hash(vec2 p) {
	vec3 q = fract(p.xyx * vec3(0.1031, 0.1030, 0.0973));
	q += dot(q, q.yzx + 33.33);
	return fract((q.x + q.y) * q.z);
}

float flow_noise(vec2 p) {
	vec2 cell = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(fire_hash(cell), fire_hash(cell + vec2(1, 0)), f.x),
		mix(fire_hash(cell + vec2(0, 1)), fire_hash(cell + vec2(1, 1)), f.x), f.y);
}
