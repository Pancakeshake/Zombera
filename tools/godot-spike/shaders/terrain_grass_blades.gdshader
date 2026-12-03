// terrain_grass_blades.gdshader — Forward+ GPU-instanced 3D terrain grass with rolling wind gusts,
// player/K9/vehicle interactive parting, root-to-tip biome shading, and smooth horizon shrink-fade.
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform float wind_strength : hint_range(0.0, 2.5) = 0.65;
uniform float wind_speed : hint_range(0.0, 4.0) = 1.45;
uniform vec2 wind_dir = vec2(0.84, 0.54);
uniform float wetness : hint_range(0.0, 1.0) = 0.0;
uniform float fade_start : hint_range(10.0, 120.0) = 42.0;
uniform float fade_end : hint_range(15.0, 160.0) = 68.0;
uniform vec3 focus_pos = vec3(0.0);
uniform vec3 player_pos = vec3(0.0, -999.0, 0.0);
uniform vec3 k9_pos = vec3(0.0, -999.0, 0.0);
uniform vec3 vehicle_pos = vec3(0.0, -999.0, 0.0);

varying float v_tip;

vec2 compute_parting(vec3 inst_world, vec3 actor, float radius, float push_mag) {
	vec2 d = inst_world.xz - actor.xz;
	float dist_sq = dot(d, d);
	float y_ok = 1.0 - smoothstep(1.2, 2.8, abs(inst_world.y - actor.y));
	float r_sq = radius * radius;
	float w = (1.0 - clamp(dist_sq / max(r_sq, 0.01), 0.0, 1.0)) * y_ok;
	vec2 dir = dist_sq > 0.0004 ? d * inversesqrt(dist_sq) : vec2(1.0, 0.0);
	return dir * (w * w * push_mag);
}

void vertex() {
	float tip = clamp(UV.y, 0.0, 1.0);
	v_tip = tip;

	vec3 inst_world = (MODEL_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xyz;
	float dist = length(inst_world.xz - focus_pos.xz);
	float dist_scale = 1.0 - smoothstep(fade_start, fade_end, dist);
	VERTEX *= dist_scale;

	float bend_w = tip * tip * dist_scale;
	float phase = dot(inst_world.xz, wind_dir) * 0.22 + TIME * wind_speed;
	float gust = 0.55 + 0.45 * sin(dot(inst_world.xz, vec2(-wind_dir.y, wind_dir.x)) * 0.07 + TIME * (wind_speed * 0.48));
	float sway = (sin(phase) * 0.65 + sin(phase * 2.13 + inst_world.x * 0.37) * 0.35) * wind_strength * gust * 0.16;

	vec2 world_disp = wind_dir * sway;
	world_disp += compute_parting(inst_world, player_pos, 1.15, 0.34);
	world_disp += compute_parting(inst_world, k9_pos, 0.72, 0.22);
	world_disp += compute_parting(inst_world, vehicle_pos, 2.35, 0.42);

	vec3 world_offset = vec3(world_disp.x * bend_w, -length(world_disp) * 0.28 * bend_w, world_disp.y * bend_w);
	mat3 m = mat3(MODEL_MATRIX);
	vec3 local_offset = vec3(
		dot(m[0], world_offset) / max(dot(m[0], m[0]), 0.0001),
		dot(m[1], world_offset) / max(dot(m[1], m[1]), 0.0001),
		dot(m[2], world_offset) / max(dot(m[2], m[2]), 0.0001)
	);
	VERTEX += local_offset;
	NORMAL = normalize(mix(vec3(0.0, 1.0, 0.0), NORMAL, 0.42));
}

void fragment() {
	float tip = clamp(v_tip, 0.0, 1.0);
	vec3 root_col = COLOR.rgb * 0.52;
	vec3 tip_col = COLOR.rgb * 1.24;
	vec3 blade = mix(root_col, tip_col, smoothstep(0.0, 0.92, tip));
	blade *= mix(1.0, 0.80, wetness * 0.65);

	ALBEDO = blade;
	ROUGHNESS = mix(0.84, 0.46, wetness * 0.75);
	METALLIC = 0.0;
	SPECULAR = mix(0.18, 0.42, wetness * 0.6);
	BACKLIGHT = blade * (0.28 * tip);
}
