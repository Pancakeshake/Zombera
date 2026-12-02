// foliage_wind.gdshader — flat-colour edge-kit vegetation with wind sway. Bend grows with height above the
// instance base; each instance gets its own phase from its world origin, so MultiMesh trees do not move in sync.
// Crown colour comes from a fixed dark-woodland palette (not the pale GLB albedo), blended by a stand-coherent
// macro field so hillside patches shift organically between dark pine stands and warm olive gum groves.
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_disabled, diffuse_burley, specular_schlick_ggx;
uniform vec4 albedo : source_color = vec4(0.14, 0.2, 0.09, 1.0);
uniform float roughness : hint_range(0.0, 1.0) = 0.85;
uniform float sway = 1.0;  // 1 leaves, ~0 trunks
uniform float wind = 0.35; // 0 calm .. 1 storm (set by the dresser from the weather)
// Natural woodland crown tones in Godot 4 Forward+ linear space: dark cedar, evergreen conifer, forest
// eucalyptus and warm olive-bronze gum. Deliberately deep so crowns never read as chalky pale mint.
uniform vec3 crown_cedar : source_color = vec3(0.06, 0.14, 0.08);
uniform vec3 crown_pine : source_color = vec3(0.08, 0.19, 0.09);
uniform vec3 crown_euc : source_color = vec3(0.13, 0.25, 0.10);
uniform vec3 crown_gum : source_color = vec3(0.22, 0.26, 0.11);
varying float v_var;       // per-instance 0..1, breaks up repeated canopy colour
varying float v_ao;        // 0 at crown base .. 1 at crown top, subtle vertical ambient occlusion
varying float v_stand;     // 0..1 stand-coherent macro field, shifts woodland patches by grove

float hash12(vec2 p) {
	return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453);
}

void vertex() {
	vec3 origin = MODEL_MATRIX[3].xyz;
	vec2 owrap = mod(origin.xz, 256.0); // wrap to keep the per-tree hash stable in float32 far from world origin
	float phase = dot(owrap, vec2(0.071, 0.113));
	v_var = hash12(owrap);
	v_stand = hash12(floor(owrap / 36.0)); // ~36 m stands share a tone, so groves cohere
	float h = max(VERTEX.y, 0.0);
	v_ao = clamp(h * 0.22, 0.0, 1.0);
	float bend = h * h * 0.004 * sway * (0.25 + wind * 1.6);
	// Dual-harmonic sway + a fast low-amplitude leaf flutter (sway ~1 leaves only, ~0 trunks stay stiff).
	float gust = sin(TIME * (1.1 + wind * 1.4) + phase) + 0.35 * sin(TIME * 3.7 + phase * 2.3) + 0.18 * sway * sin(TIME * 6.3 + phase * 4.1);
	VERTEX.x += gust * bend;
	VERTEX.z += 0.6 * cos(TIME * 1.3 + phase) * bend;
}

void fragment() {
	float leaf = step(0.5, sway);
	// Blend the woodland palette by a stand-coherent macro field, broken up per-tree so no grove repeats.
	float m = clamp(0.65 * v_stand + 0.35 * v_var, 0.0, 1.0);
	vec3 tint = mix(crown_cedar, crown_pine, smoothstep(0.0, 0.35, m));
	tint = mix(tint, crown_euc, smoothstep(0.3, 0.65, m));
	tint = mix(tint, crown_gum, smoothstep(0.6, 1.0, m));
	vec3 bark = albedo.rgb * 0.55; // exposed trunks stay warm and dark, never chalk-white
	vec3 c = mix(bark, tint, leaf);
	c *= mix(0.72, 1.06, v_ao); // deepen crown undersides so canopies read as volume, not a flat silhouette
	c = mix(c, c * vec3(1.14, 1.08, 0.86), v_ao * leaf * 0.35); // warm sunlit upper crown vs cooler shaded underside
	// S1-PASS3: subtle view-angle rim scatter so eye-level canopies read lush and sculpted, never flat.
	float rim = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 3.0);
	c += tint * rim * leaf * 0.12;
	ALBEDO = c;
	ROUGHNESS = roughness;
	// Thin leaf volumes: warm golden-green transmission keeps backlit crowns lush and volumetric, never pale mint.
	BACKLIGHT = mix(ALBEDO, vec3(0.45, 0.50, 0.14), 0.45) * 0.12 * sway;
}
