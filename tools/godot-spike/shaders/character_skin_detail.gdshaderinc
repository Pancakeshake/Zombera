// Hash four lattice corners together. Discard the low bits before conversion to float.
vec4 skin_corner_values(uvec4 seeds) {
	uvec4 h = (seeds ^ (seeds >> 16u)) * 0x7feb352du;
	h = (h ^ (h >> 15u)) * 0x846ca68bu;
	return vec4((h ^ (h >> 16u)) >> 8u) / 16777216.0;
}

float filtered_skin_band(vec3 point, float footprint) {
	float weight = 1.0 - smoothstep(0.22, 0.72, footprint);
	if (weight == 0.0) {
		return 0.5;
	}
	uvec3 cell = uvec3(ivec3(floor(point)));
	uint seed = cell.x + 157u * cell.y + 311u * cell.z;
	uvec4 corners = seed + uvec4(0u, 1u, 157u, 158u);
	vec3 f = fract(point);
	f = f * f * (3.0 - 2.0 * f);
	vec4 plane = mix(skin_corner_values(corners), skin_corner_values(corners + 311u), f.z);
	vec2 rows = mix(plane.xz, plane.yw, f.x);
	return mix(0.5, mix(rows.x, rows.y, f.y), weight);
}

// Use one pixel footprint in actor metres for the pore and pigment bands.
vec2 filtered_skin_detail(vec3 position_m) {
	float pixel_m = length(fwidth(position_m));
	return vec2(filtered_skin_band(position_m * 420.0, pixel_m * 420.0),
	            filtered_skin_band(position_m * 46.0, pixel_m * 46.0));
}
