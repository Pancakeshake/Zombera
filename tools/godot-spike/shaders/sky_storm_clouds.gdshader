// sky_storm_clouds.gdshader — procedural storm cloud deck for WeatherPreset.Storm.
// EYEDIR-only (unit vector, no world coords) so it passes [SHADER_FLOAT32].
// Multi-octave fBM over a planar cloud projection: dark bruised slate bases, silver-pewter
// break edges, a soft directional storm front, and a seamless blend to horizon_color below
// the horizon so no dark slit/seam ever appears. flash_boost lifts the deck on lightning.
shader_type sky;

uniform vec3 top_color : source_color = vec3(0.14, 0.15, 0.18);
uniform vec3 horizon_color : source_color = vec3(0.46, 0.48, 0.50);
uniform vec3 cloud_base : source_color = vec3(0.10, 0.11, 0.13);
uniform vec3 cloud_edge : source_color = vec3(0.66, 0.69, 0.73);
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
	// Planar projection of the upper hemisphere; fade the deck out toward the horizon.
	float up = max(EYEDIR.y, 0.0);
	vec2 uv = EYEDIR.xz / (up + 0.18);
	float clouds = fbm(uv * 2.4 + vec2(0.0, TIME * 0.012));
	// Directional storm front darkens one side of the sky.
	float front = 0.5 + 0.5 * EYEDIR.x;
	float deck = smoothstep(coverage, coverage + 0.34, clouds) * (0.55 + 0.45 * front);
	vec3 sky = mix(horizon_color, top_color, smoothstep(0.0, 0.55, up));
	vec3 cloud = mix(cloud_base, cloud_edge, smoothstep(0.35, 0.95, clouds));
	vec3 col = mix(sky, cloud, deck * smoothstep(0.02, 0.22, up));
	col += vec3(0.55, 0.57, 0.62) * flash_boost * (0.4 + deck);
	// Seamless horizon: force horizon_color under EYEDIR.y <= 0.02 so no dark slit shows.
	col = mix(horizon_color, col, smoothstep(-0.02, 0.02, EYEDIR.y));
	COLOR = col;
}
