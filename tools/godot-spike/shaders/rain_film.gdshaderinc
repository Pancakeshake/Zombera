float surface_cell_hash(vec2 cell) {
	// Wrap only integer lattice keys. Interpolating continuous world coordinates avoids a seam across each 256 m boundary.
	vec2 p = fract(mod(cell, 256.0) * vec2(123.34, 456.21));
	p += dot(p, p + 45.32);
	return fract(p.x * p.y);
}

vec2 rain_ripple(vec2 p, float t) {
	float seed = surface_cell_hash(floor(p));
	vec2 centre = 0.15 * vec2(sin(seed * TAU), cos(seed * 11.3));
	vec2 offset = fract(p) - 0.5 - centre;
	float radius = length(offset);
	float age = fract(t * 1.6 + seed);
	float ring = radius - age * 0.27;
	float envelope = (1.0 - smoothstep(0.0, 0.085, abs(ring))) * (1.0 - age);
	return offset / max(radius, 0.001) * sin(ring * 63.0) * envelope;
}

// Rain rings contribute only while their diameter spans several screen pixels.
vec3 puddle_normal(vec2 world_xz, float pixel_m, float t) {
	float visibility = 1.0 - smoothstep(0.026, 0.085, pixel_m);
	vec2 slope = vec2(0.0);
	if (visibility > 0.0) {
		slope = rain_ripple(world_xz * 3.0, t) * (0.065 * visibility);
	}
	return normalize(vec3(-slope.x, 1.0, -slope.y));
}

// Pool depth controls the finish. Forward+ supplies the reflection colour and Fresnel response.
void apply_rain_film(inout vec3 albedo, inout float roughness, inout float specular, float film, float pool) {
	albedo *= mix(1.0, mix(0.67, 0.45, pool), film);
	roughness = mix(roughness, mix(0.48, 0.12, pool), film);
	specular = mix(specular, mix(0.42, 0.35, pool), film);
}
