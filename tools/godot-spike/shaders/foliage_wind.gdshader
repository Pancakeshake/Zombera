// foliage_wind.gdshader — flat-colour edge-kit vegetation with wind sway. Bend grows with height above the
// instance base; each instance gets its own phase from its world origin, so MultiMesh trees do not move in sync.
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_disabled, diffuse_burley, specular_schlick_ggx;
uniform vec4 albedo : source_color = vec4(0.2, 0.3, 0.12, 1.0);
uniform float roughness : hint_range(0.0, 1.0) = 0.85;
uniform float sway = 1.0;  // 1 leaves, ~0 trunks
varying float v_var;       // per-instance 0..1, breaks up repeated canopy colour
varying float v_ao;        // 0 at crown base .. 1 at crown top, subtle vertical ambient occlusion
uniform float wind = 0.35; // 0 calm .. 1 storm (set by the dresser from the weather)

void vertex() {
	vec3 origin = MODEL_MATRIX[3].xyz;
	vec2 owrap = mod(origin.xz, 256.0); // wrap to keep the per-tree hash stable in float32 far from world origin
	float phase = dot(owrap, vec2(0.071, 0.113));
	v_var = fract(sin(dot(owrap, vec2(12.9898, 78.233))) * 43758.5453);
	float h = max(VERTEX.y, 0.0);
	v_ao = clamp(h * 0.22, 0.0, 1.0);
	float bend = h * h * 0.004 * sway * (0.25 + wind * 1.6);
	float gust = sin(TIME * (1.1 + wind * 1.4) + phase) + 0.35 * sin(TIME * 3.7 + phase * 2.3);
	VERTEX.x += gust * bend;
	VERTEX.z += 0.6 * cos(TIME * 1.3 + phase) * bend;
}

void fragment() {
	float leaf = step(0.5, sway);
	// Per-instance canopy tint spread across deep conifer -> forest -> olive gum -> warm sunlit sage.
	vec3 tint = mix(vec3(0.07, 0.15, 0.09), vec3(0.10, 0.22, 0.10), smoothstep(0.0, 0.4, v_var));
	tint = mix(tint, vec3(0.24, 0.26, 0.12), smoothstep(0.35, 0.7, v_var));
	tint = mix(tint, vec3(0.30, 0.34, 0.20), smoothstep(0.65, 1.0, v_var));
	vec3 c = mix(albedo.rgb * 0.85, tint, leaf * 0.55);
	c *= mix(0.68, 1.0, v_ao); // darken under the canopy so crowns read as volume, not a flat silhouette
	ALBEDO = c;
	ROUGHNESS = roughness;
	// Thin leaf volumes: a little back light keeps crowns from going black against the sky.
	BACKLIGHT = ALBEDO * 0.25 * sway;
}
