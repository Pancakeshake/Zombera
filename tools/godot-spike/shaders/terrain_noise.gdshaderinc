float terrain_lattice(vec2 p) { p = fract(p * vec2(123.34, 456.21)); p += dot(p, p + 45.32); return fract(p.x * p.y); }
// Seamless periodic value noise: cell corners wrap on `period`, so sampling mod(world, 256) never jumps at the tile seam.
float noise2_tile(vec2 p, vec2 period) {
	vec2 i = floor(p); vec2 f = fract(p); f = f * f * (3.0 - 2.0 * f);
	float a = terrain_lattice(mod(i, period));
	float b = terrain_lattice(mod(i + vec2(1.0, 0.0), period));
	float c = terrain_lattice(mod(i + vec2(0.0, 1.0), period));
	float d = terrain_lattice(mod(i + vec2(1.0, 1.0), period));
	return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}
