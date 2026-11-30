// foliage_wind.gdshader — flat-colour edge-kit vegetation with wind sway. Bend grows with height above the
// instance base; each instance gets its own phase from its world origin, so MultiMesh trees do not move in sync.
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform vec4 albedo : source_color = vec4(0.2, 0.3, 0.12, 1.0);
uniform float roughness : hint_range(0.0, 1.0) = 0.85;
uniform float sway = 1.0;   // 1 leaves, ~0 trunks
varying float v_var; // per-instance 0..1, breaks up repeated canopy colour
uniform float wind = 0.35;  // 0 calm .. 1 storm (set by the dresser from the weather)

void vertex() {
	vec3 origin = MODEL_MATRIX[3].xyz;
	float phase = dot(origin.xz, vec2(0.071, 0.113));
	v_var = fract(sin(dot(origin.xz, vec2(12.9898, 78.233))) * 43758.5453);
	float h = max(VERTEX.y, 0.0);
	float bend = h * h * 0.004 * sway * (0.25 + wind * 1.6);
	float gust = sin(TIME * (1.1 + wind * 1.4) + phase) + 0.35 * sin(TIME * 3.7 + phase * 2.3);
	VERTEX.x += gust * bend;
	VERTEX.z += 0.6 * cos(TIME * 1.3 + phase) * bend;
}

void fragment() {
	// Leaves: GLB greens read pale under sky light; darken 15-40% and drift some crowns toward olive.
	float leaf = step(0.5, sway);
	vec3 c = albedo.rgb * mix(1.0, mix(0.6, 0.85, v_var), leaf);
	ALBEDO = mix(c, c * vec3(1.06, 0.96, 0.7), leaf * v_var * 0.6);
	ROUGHNESS = roughness;
	// Thin leaf volumes: a little back light keeps crowns from going black against the sky.
	BACKLIGHT = ALBEDO * 0.25 * sway;
}
