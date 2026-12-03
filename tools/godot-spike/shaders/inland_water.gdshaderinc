// Freshwater waves use world metres. Two overlapping phases keep moving detail
// attached to curved channels without accumulating distortion over time.
uniform sampler2D reflected_scene : hint_screen_texture, filter_linear, repeat_disable;

vec2 channel_ripples(vec2 p, vec2 flow, float t, float pixel_m) {
	vec2 across = vec2(-flow.y, flow.x);
	vec2 phase = fract(vec2(t * 0.19, t * 0.19 + 0.5));
	vec2 a = p - 5.0 * phase.x * flow;
	vec2 b = p - 5.0 * phase.y * flow;
	float blend = abs(2.0 * phase.x - 1.0);
	vec2 gradient = mix(wave_noise(a * 0.82).yz, wave_noise(b * 0.82).yz, blend);
	return (flow * dot(gradient, flow) * 0.13 + across * dot(gradient, across) * 0.047)
		* (1.0 - smoothstep(0.16, 0.75, pixel_m));
}

vec2 lake_ripples(vec2 p, float t, float pixel_m, float gust) {
	// Elongated packets have a finite crest length and overlap from two bearings.
	// World-space drift moves each packet at wind speed without synchronising the whole lake.
	const vec2 wind = vec2(0.8575, 0.5145);
	const vec2 across = vec2(-0.5145, 0.8575);
	const vec2 crossing = vec2(0.49, 0.872);
	vec2 uv = vec2(dot(p, wind), dot(p, across));
	float bend = wave_noise(p * 0.20 - wind * t * 0.09).x;
	vec3 train = wave_noise(uv * vec2(2.25, 0.58) + vec2(1.7 * bend - t * 0.89, t * 0.045));
	vec3 cross_train = wave_noise(vec2(dot(p, crossing) * 2.9 - t * 1.17,
		dot(p, vec2(-crossing.y, crossing.x)) * 0.91 + 1.9 * bend));
	vec2 gradient = wind * train.y + across * 0.25 * train.z + crossing * 0.56 * cross_train.y;
	return gradient * mix(0.025, 0.095, gust) * (1.0 - smoothstep(0.09, 0.48, pixel_m));
}

// Sample the lit bed through the disturbed surface. The depth check excludes
// exposed rocks or plants that would otherwise bleed into the water silhouette.
vec3 refracted_bed(vec2 uv, vec2 view_slope, vec3 view_pos, float depth_m, mat4 proj) {
	vec2 shift = view_slope * vec2(proj[0][0], proj[1][1])
		* (0.23 * min(depth_m, 2.4) / max(0.4, -view_pos.z));
	vec2 displaced = uv - shift;
	if (any(lessThan(displaced, vec2(0.0))) || any(greaterThan(displaced, vec2(1.0)))) displaced = uv;
	float depth = textureLod(depth_tex, displaced, 0.0).r;
	vec4 water = proj * vec4(view_pos, 1.0);
	if (depth <= 0.0 || depth >= water.z / water.w) displaced = uv;
	return textureLod(reflected_scene, displaced, 0.0).rgb;
}

// Reject off-screen rays, the riverbed, and discontinuities at foreground silhouettes.
// A miss falls through to the ordinary sky reflection.
vec4 reflected_bank(vec3 origin, vec3 dir, mat4 proj, mat4 inv_proj, mat4 to_world, float level) {
	float near_t = 0.0;
	float far_t = 0.75;
	for (int i = 0; i < 9; i++) {
		vec3 probe = origin + dir * far_t;
		vec4 clip = proj * vec4(probe, 1.0);
		if (clip.w <= 0.001) break;
		vec2 uv = clip.xy / clip.w * 0.5 + 0.5;
		if (any(lessThanEqual(uv, vec2(0.0))) || any(greaterThanEqual(uv, vec2(1.0)))) break;
		float raw = textureLod(depth_tex, uv, 0.0).r;
		if (raw > 0.0 && raw > clip.z / clip.w) {
			// Refine against the depth buffer before reading the reflected colour.
			for (int j = 0; j < 4; j++) {
				float mid = (near_t + far_t) * 0.5;
				vec4 c = proj * vec4(origin + dir * mid, 1.0);
				float d = textureLod(depth_tex, c.xy / c.w * 0.5 + 0.5, 0.0).r;
				if (d > c.z / c.w) far_t = mid;
				else near_t = mid;
			}
			probe = origin + dir * far_t;
			clip = proj * vec4(probe, 1.0);
			uv = clip.xy / clip.w * 0.5 + 0.5;
			raw = textureLod(depth_tex, uv, 0.0).r;
			vec4 h = inv_proj * vec4(uv * 2.0 - 1.0, raw, 1.0);
			vec3 hit = h.xyz / max(h.w, 0.00001);
			if ((to_world * vec4(hit, 1.0)).y < level - 0.08) break;
			float error = abs(hit.z - probe.z);
			vec2 edge = min(uv, 1.0 - uv);
			float confidence = smoothstep(0.0, 0.045, min(edge.x, edge.y))
				* (1.0 - smoothstep(0.22, 0.65 + far_t * 0.028, error));
			return vec4(textureLod(reflected_scene, uv, 0.0).rgb, confidence);
		}
		near_t = far_t;
		far_t = far_t * 1.85 + 0.40;
	}
	return vec4(0.0);
}
