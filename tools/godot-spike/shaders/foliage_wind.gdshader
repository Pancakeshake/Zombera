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
varying vec3 v_wpos;       // wrapped world position for close-up organic leaf/bark dapple
varying float v_cam_dist;  // camera->fragment distance, gates fine close-up leaf/bark detail (S1-PASS22)

float hash12(vec2 p) {
	return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453);
}

// Continuous 3D leaf field from summed sines — no floor, no hash, no derivatives, no blocky lattice.
float dapple(vec3 p) {
	float v = sin(p.x * 1.7 + sin(p.y * 1.3)) * cos(p.z * 1.5 + sin(p.x * 0.9));
	v += 0.6 * sin(p.y * 2.3 + p.z * 1.1 + sin(p.x * 1.9));
	return clamp(v * 0.4 + 0.5, 0.0, 1.0);
}

void vertex() {
	vec3 origin = MODEL_MATRIX[3].xyz;
	vec2 owrap = mod(origin.xz, 256.0); // wrap to keep the per-tree hash stable in float32 far from world origin
	float phase = dot(owrap, vec2(0.071, 0.113));
	vec3 wpos_raw = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_wpos = mod(wpos_raw, 256.0);
	v_cam_dist = length(CAMERA_POSITION_WORLD - wpos_raw);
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
	vec3 wp = v_wpos;
	// S1-PASS9: smooth continuous organic dapple — ~0.65 m leaf clumps over ~0.22 m fine blades (no floor/hash/dFdx).
	float clump = dapple(wp * 1.5);
	// S1-PASS22: gate fine blade dapple + bark furrow behind a near-camera LOD; smoothstep fades them into the
	// coarse clump so distant canopies skip the high-freq math with zero pop-in. Declared outside the if for parse.
	float blade = 0.5;
	float furrow = 0.5;
	float near = smoothstep(65.0, 42.0, v_cam_dist);
	if (v_cam_dist < 65.0) {
		blade = dapple(wp * 4.5);
		furrow = sin(wp.x * 18.0 + wp.z * 14.0) * 0.5 + 0.5;
	}
	blade = mix(clump, blade, near);
	furrow = mix(0.5, furrow, near);
	float dap = clamp(clump * 0.65 + blade * 0.35, 0.0, 1.0);
	// Blend the woodland palette by a stand-coherent macro field, broken up per-tree so no grove repeats.
	float m = clamp(0.65 * v_stand + 0.35 * v_var, 0.0, 1.0);
	vec3 tint = mix(crown_cedar, crown_pine, smoothstep(0.0, 0.35, m));
	tint = mix(tint, crown_euc, smoothstep(0.3, 0.65, m));
	tint = mix(tint, crown_gum, smoothstep(0.6, 1.0, m));
	// Dappled canopy: dark inner leaf cavities deepen, sunlit leaf tips lift, so crowns read layered not plastic.
	vec3 leaf_c = tint * mix(0.52, 1.18, dap);
	// Bark: vertical fibrous furrowing + smooth grain; mossy damp darkening near the ground base (v_ao < 0.25).
	float bark_grain = mix(furrow, blade, 0.5);
	vec3 bark = albedo.rgb * 0.55 * mix(0.7, 1.08, bark_grain); // exposed trunks stay warm and dark, never chalk-white
	// S1-PASS30: trunk base reads mossy-green-dark, not just dim, for a richer bark-to-moss gradient at the ground.
	bark = mix(bark * vec3(0.50, 0.60, 0.42), bark, smoothstep(0.0, 0.22, v_ao));
	vec3 c = mix(bark, leaf_c, leaf);
	c *= mix(0.72, 1.06, v_ao); // deepen crown undersides so canopies read as volume, not a flat silhouette
	c = mix(c, c * vec3(1.14, 1.08, 0.86), v_ao * leaf * 0.35); // warm sunlit upper crown vs cooler shaded underside
	// S1-PASS26: cool woodland-shadow sky-fill on down-facing shaded undersides (low v_ao) — deep blue-green, never pale mint.
	c = mix(c, c * vec3(0.80, 0.90, 0.96), (1.0 - v_ao) * leaf * 0.35);
	// S1-PASS13: golden-olive sunlit leaf tips (high dapple) vs cool deep forest-shadow leaf core (low dapple).
	c = mix(c * vec3(0.86, 0.94, 1.04), c * vec3(1.12, 1.07, 0.80), smoothstep(0.35, 0.85, dap) * leaf);
	// S1-PASS3: subtle view-angle rim scatter so eye-level canopies read lush and sculpted, never flat.
	float rv = 1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0);
	float rim = rv * rv * rv;
	// S1-PASS30: sunlit leaf rim warms to golden-olive (dap-gated) so lit crown edges glow, never pale mint.
	c += tint * mix(vec3(0.90, 0.95, 1.0), vec3(1.18, 1.06, 0.70), dap) * rim * leaf * 0.12;
	ALBEDO = clamp(c, vec3(0.0), vec3(0.92));
	// Leaf roughness breakup 0.68..0.92; coarser fibrous bark 0.86..0.96.
	ROUGHNESS = mix(mix(0.86, 0.96, bark_grain), mix(0.68, 0.92, dap), leaf);
	// S1-PASS13: gentle grazing-angle waxy/dew sheen on eucalyptus leaves — smooth roughness dip at glancing edges.
	ROUGHNESS = clamp(mix(ROUGHNESS, ROUGHNESS - 0.18, rim * leaf * 0.6), 0.04, 0.98);
	// S1-PASS22: thin-leaf transmission — warmer amber-olive glow through the sunlit upper crown (high v_ao) vs a
	// cooler deeper tint in the shaded understory, scaled by dapple so only lit tips scatter; stays deep, never mint.
	vec3 trans = mix(vec3(0.30, 0.42, 0.16), vec3(0.50, 0.52, 0.14), v_ao);
	BACKLIGHT = mix(ALBEDO, trans, 0.45) * (0.07 + 0.11 * dap) * sway;
}
