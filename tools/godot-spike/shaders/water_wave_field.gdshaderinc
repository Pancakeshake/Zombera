// Shared surface displacement for streamed water and foot-contact crests.
const float WAVE_AMPLITUDE = 0.12;
const float INLAND_WAVE_AMPLITUDE = 0.018;

// Cubic value noise and its two analytic partial derivatives.
vec3 wave_noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	vec2 u = f * f * (3.0 - 2.0 * f);
	float a = surface_cell_hash(i);
	float b = surface_cell_hash(i + vec2(1.0, 0.0));
	float c = surface_cell_hash(i + vec2(0.0, 1.0));
	float d = surface_cell_hash(i + vec2(1.0, 1.0));
	float value = mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
	vec2 gradient = 6.0 * f * (1.0 - f) * vec2(mix(b - a, d - c, u.y), mix(c - a, d - b, u.x));
	return vec3(value, gradient);
}

// x is height, yz are world X/Z slopes in metres per metre.
vec3 wave_field(vec2 p, float t) {
	vec3 swell = wave_noise(p * 0.35 + vec2(0.11, 0.07) * t) * 0.9;
	vec3 chop = wave_noise(p * 0.90 + vec2(-0.17, 0.05) * t) * 0.45;
	vec3 fine = wave_noise(p * 2.30 + vec2(-0.31, 0.23) * t) * 0.18;
	vec2 k1 = vec2(0.14, 0.0);
	vec2 k2 = vec2(0.602, 0.799) * 0.09;
	vec2 k3 = vec2(-0.454, 0.891) * 0.19;
	vec3 phase = vec3(dot(p, k1), dot(p, k2), dot(p, k3)) + vec3(0.55, 0.73, 0.41) * t;
	vec3 weight = vec3(0.16, 0.20, 0.12);
	vec3 rate = weight * cos(phase);
	float height = swell.x + chop.x + fine.x + dot(weight, sin(phase));
	vec2 slope = swell.yz * 0.35 + chop.yz * 0.90 + fine.yz * 2.30 + k1 * rate.x + k2 * rate.y + k3 * rate.z;
	return vec3(height, slope);
}
