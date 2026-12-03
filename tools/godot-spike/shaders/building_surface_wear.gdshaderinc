// Permanent deposits on the shared facade and roof finishes, beneath the rain film.
// Palette pigments are the library's brown, olive_drab and field_green in linear RGB.
// Breakdown of the exposed finish. Keep writing, glass, tiles and interior surfaces clean.
void apply_finish_loss(float layer, float role, float age, vec2 uv, float detail,
		inout vec3 albedo, inout float roughness, inout float metallic) {
	bool boards = role == 1.0 && layer == 12.0;
	bool outside_metal = (role == 1.0 || role == 3.0 || role == 6.0 || role == 7.0) &&
		(layer == 5.0 || layer == 11.0 || layer == 14.0 || layer == 16.0);
	if ((!boards && !outside_metal) || age < 0.27) return;
	vec2 coord = uv + v_bldg_hash * vec2(19.0, 7.0);
	float patch = vnoise2(coord * (boards ? vec2(1.6, 4.2) : vec2(2.1, 1.3)));
	float grain = vnoise2(coord * (boards ? vec2(7.0, 49.0) : vec2(29.0, 8.0)));
	float abrasion = patch * 0.73 + mix(0.5, grain, detail) * 0.27;
	float onset = mix(0.91, 0.52, age);
	float loss = smoothstep(onset, onset + 0.13, abrasion) * smoothstep(0.27, 0.76, age);
	if (boards) {
		// The exposed timber comes from the registered WeatheredWood array layer.
		vec3 timber = texture(house_albedo, vec3(uv, 8.0)).rgb;
		albedo = mix(albedo, timber, loss * 0.90);
	} else {
		vec3 oxide = mix(vec3(0.075, 0.038, 0.025), vec3(0.2623, 0.0908, 0.0423), patch);
		albedo = mix(albedo, oxide, loss * 0.91);
		metallic *= 1.0 - loss;
	}
	roughness = mix(roughness, 0.90, loss);
}

void apply_building_wear(vec3 pos, vec3 normal, float age, bool roof, float occlusion, float wetness,
		inout vec3 albedo, inout float roughness, inout float metallic) {
	vec2 uv = roof ? pos.xz : vec2(pos.x + pos.z, pos.y);
	uv += vec2(31.0, 19.0) * v_bldg_hash;
	float colony = vnoise2(uv * 0.73 + vec2(17.2, 3.7));
	float tufts = vnoise2(uv * 3.4 + vec2(0.9, 8.6));
	float patch = 0.66 * colony + 0.34 * tufts;
	float grit = vnoise2(uv * 14.0 + vec2(5.1, 13.3));
	float fleck = mix(grit, 0.5, smoothstep(0.025, 0.085, max(fwidth(uv.x), fwidth(uv.y))));
	float shade = 0.5 - 0.5 * dot(normal.xz, vec2(0.60, -0.80));
	float cavity = clamp(1.0 - occlusion, 0.0, 1.0);
	float tide_line = 0.20 + (0.25 + age) * (0.42 + 1.35 * colony);
	float splash = 1.0 - smoothstep(tide_line * 0.45, tide_line, pos.y + 0.14 * (0.5 - tufts));
	float runoff = smoothstep(0.50, 0.82, vnoise2(uv * vec2(2.8, 0.20) + vec2(9.1, 4.3)));
	float trap = roof ? 0.42 + 0.28 * shade : splash;
	float deposit = age * (trap * (0.32 + 0.62 * patch) + runoff * (roof ? 0.08 : 0.36) + 0.12 * cavity);
	float growth = patch * 0.58 + fleck * 0.22 + trap * 0.26 + shade * 0.12 + cavity * 0.14;
	float moss = age * smoothstep(0.84 - age * 0.16, 0.99 - age * 0.16, growth);
	moss *= (roof ? 1.0 : splash) * (1.0 - 0.72 * metallic);

	vec3 soil = vec3(0.156, 0.080, 0.038) * (0.45 + 0.48 * fleck);
	vec3 lichen = mix(vec3(0.112, 0.120, 0.031), vec3(0.168, 0.266, 0.162), 0.32 * fleck);
	albedo = mix(albedo, soil, clamp(deposit, 0.0, 0.78));
	float substrate = dot(albedo, vec3(0.21, 0.72, 0.07));
	albedo = mix(albedo, lichen * (0.32 + 0.58 * fleck + 0.52 * substrate), moss * 0.82);
	float coverage = max(moss, deposit);
	roughness = mix(roughness, mix(0.94, 0.65, wetness), coverage);
	metallic *= 1.0 - coverage;
}
