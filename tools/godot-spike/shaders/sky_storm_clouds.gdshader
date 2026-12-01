// sky_storm_clouds.gdshader — procedural dramatic storm cloud deck for WeatherPreset.Storm.
// EYEDIR-only (unit vector, no world coords) so it passes [SHADER_FLOAT32].
// Two parallax fBM layers tuned for low-horizon views (EYEDIR.y = 0.005..0.22): low heavy
// cumulonimbus thunderhead bellies and high silver-break stratus shafts, with bruised
// charcoal-indigo bases, storm-slate mids and bright silver-cyan break shafts sweeping the
// frame. Rain-curtain virga hangs under the densest thunderheads on one side. horizon_color
// matches StormFog so the horizon join stays slit-free. flash_boost lifts the deck on lightning.
shader_type sky;

uniform vec3 top_color : source_color = vec3(0.14, 0.15, 0.18);
uniform vec3 horizon_color : source_color = vec3(0.36, 0.40, 0.45);
uniform vec3 cloud_base : source_color = vec3(0.08, 0.10, 0.14);
uniform vec3 cloud_mid : source_color = vec3(0.24, 0.28, 0.34);
uniform vec3 cloud_edge : source_color = vec3(0.66, 0.72, 0.78);
uniform float coverage = 0.52;
uniform float flash_boost = 0.0;

float hash(vec2 p) {
	p = fract(p * vec2(123.34, 456.21));
	p += dot(p, p + 45.32);
	return fract(p.x * p.y);
}

float noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float a = hash(i);
	float b = hash(i + vec2(1.0, 0.0));
	float c = hash(i + vec2(0.0, 1.0));
	float d = hash(i + vec2(1.0, 1.0));
	return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

float fbm(vec2 p) {
	float v = 0.0;
	float amp = 0.5;
	for (int i = 0; i < 5; i++) {
		v += amp * noise(p);
		p *= 2.03;
		amp *= 0.5;
	}
	return v;
}

void sky() {
	float up = max(EYEDIR.y, 0.0);
	// Two parallax cloud projections: low heavy bellies, high silver-break stratus.
	vec2 uv_low = EYEDIR.xz / (up + 0.14);
	vec2 uv_high = EYEDIR.xz / (up + 0.28);
	float low = fbm(uv_low * 1.7 + vec2(TIME * 0.016, 0.0));
	float high = fbm(uv_high * 2.3 + vec2(TIME * 0.010, 0.0));

	// Clouds read immediately above the horizon.
	float vis = smoothstep(0.003, 0.045, up);
	// Diagonal storm front: darkens one side, drives silver breaks on the other.
	float front = 0.5 + 0.5 * (EYEDIR.x * 0.7 + EYEDIR.z * 0.3);

	// Heavy thunderhead belly deck and punchy silver break shafts.
	float belly = smoothstep(coverage, coverage + 0.30, low) * (0.5 + 0.5 * front);
	float breaks = smoothstep(0.56, 0.92, high) * front;

	vec3 sky_grad = mix(horizon_color, top_color, smoothstep(0.0, 0.55, up));
	// Bruised base -> storm slate -> silver break.
	vec3 cloud = mix(cloud_base, cloud_mid, smoothstep(0.25, 0.60, low));
	cloud = mix(cloud, cloud_edge, breaks);

	vec3 col = mix(sky_grad, cloud, belly * vis);
	col = mix(col, cloud_edge, breaks * vis * 0.55);

	// Rain-curtain virga hanging below the densest thunderheads on the -x side.
	float virga_side = smoothstep(0.0, -0.45, EYEDIR.x);
	float virga = smoothstep(0.06, 0.0, up) * virga_side * smoothstep(0.55, 0.85, low);
	col = mix(col, cloud_base * 0.8, virga * 0.5);

	col += vec3(0.55, 0.57, 0.62) * flash_boost * (0.4 + belly);
	// Silver-pewter glow band (y=0.005..0.055) so the far ridge reads against a brighter horizon strip; zero at y<=0.005 keeps the seamless join.
	float ridge_glow = smoothstep(0.005, 0.030, EYEDIR.y) * (1.0 - smoothstep(0.030, 0.055, EYEDIR.y));
	col = mix(col, vec3(0.70, 0.73, 0.78), ridge_glow * 0.35);
	// Seamless horizon: match horizon_color below EYEDIR.y = 0.02 so no dark slit shows.
	col = mix(horizon_color, col, smoothstep(-0.02, 0.02, EYEDIR.y));
	COLOR = col;
}
