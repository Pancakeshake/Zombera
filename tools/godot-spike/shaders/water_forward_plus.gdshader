// Transparent water for streamed rivers, lakes and sea in the Forward+ renderer.
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, diffuse_burley, specular_schlick_ggx;

#include "rain_film.gdshaderinc"

uniform sampler2D depth_tex : hint_depth_texture, filter_nearest, repeat_disable;
uniform vec3 shallow_color : source_color = vec3(0.16, 0.34, 0.33);
uniform vec3 mid_color : source_color = vec3(0.07, 0.22, 0.26);
uniform vec3 deep_color : source_color = vec3(0.03, 0.08, 0.14);
uniform vec3 foam_color : source_color = vec3(0.86, 0.90, 0.90);
uniform vec3 sky_color : source_color = vec3(0.42, 0.56, 0.70);
uniform float foam_width = 1.4;
uniform float depth_fade = 5.0;
uniform float fresnel_power : hint_range(1.0, 8.0) = 5.0;
uniform float rain : hint_range(0.0, 1.0) = 0.0;
uniform bool far_water = false;
uniform sampler2D near_cells : filter_nearest, repeat_disable;
uniform vec4 near_bounds = vec4(0.0, 0.0, 1.0, 1.0);
instance uniform vec4 water_tile_bounds = vec4(0.0);

#include "water_wave_field.gdshaderinc"
#include "inland_water.gdshaderinc"
#include "coastal_breakers.gdshaderinc"
#include "rocky_surf.gdshaderinc"

varying vec3 v_world;

// Concentrated light on the sea floor. The two strongest wave trains meet along a bright seam.
float seabed_caustic(vec2 bed, float t) {
	vec2 warp = vec2(sin(dot(bed, vec2(0.93, 0.61)) + t * 0.42),
		sin(dot(bed, vec2(-0.51, 1.23)) - t * 0.36));
	vec2 q = bed + 0.31 * warp;
	vec3 phase = vec3(dot(q, vec2(3.8, 0.9)), dot(q, vec2(-2.2, 3.4)),
		dot(q, vec2(1.3, -3.0))) + t * vec3(0.63, -0.45, 0.32);
	vec3 trains = cos(phase + 0.82 * sin(phase.yzx * 0.87 - phase.zxy * 0.26));
	float strongest = max(trains.x, max(trains.y, trains.z));
	float second = max(min(trains.x, trains.y), min(max(trains.x, trains.y), trains.z));
	return 1.0 - smoothstep(0.018, 0.19, strongest - second);
}

float shore_foam(vec2 p, float t, float depth_ratio, float patch_noise, float foam_noise, float footprint, float rain_amount) {
	if (depth_ratio >= 1.0) return 0.0;

	// Deeper water reaches each crest phase first. Alongshore variation breaks up the front.
	float phase = fract(t * 0.16 + depth_ratio * 0.82 + patch_noise * 0.85);
	float front = smoothstep(0.06, 0.17, phase) * (1.0 - smoothstep(0.19, 0.36, phase));
	float wash = smoothstep(0.14, 0.26, phase) * (1.0 - smoothstep(0.26, 0.65, phase));
	float resolved = 1.0 - smoothstep(0.10, 0.32, footprint);
	float strands = 0.38;
	if (resolved > 0.0) {
		float cells = wave_noise(p * 3.8 + vec2(foam_noise, -foam_noise) + vec2(0.13, 0.08) * t).x;
		strands = mix(strands, 1.0 - smoothstep(0.04, 0.16, abs(cells - 0.5)), resolved);
	}
	float coverage = mix(0.50, foam_noise, 1.0 - smoothstep(0.23, 0.65, footprint));
	float gaps = smoothstep(0.23, 0.68, coverage);
	float shoal = 1.0 - smoothstep(0.45, 1.0, depth_ratio);
	return (front * (0.26 + 0.68 * strands) + wash * strands * 0.44) * gaps * shoal * mix(0.82, 1.0, rain_amount);
}

void vertex() {
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float inland = clamp(UV2.x + UV2.y, 0.0, 1.0);
	VERTEX.y += (wave_field(v_world.xz, TIME).x - 0.9) * mix(WAVE_AMPLITUDE, INLAND_WAVE_AMPLITUDE, inland);
	if (UV.x > 0.0 && inland < 0.01 && abs(v_world.y) < 0.01) {
		float close = 1.0-smoothstep(180.0,370.0,distance(CAMERA_POSITION_WORLD,v_world));
		if (close > 0.0) {
			vec4 coast = read_coast(coast_field,coast_bounds,v_world.xz);
			vec4 contact = surf_contact(v_world.xz);
			VERTEX.y += surf_lift(surf_wave(v_world.xz,coast,contact,TIME),contact)*UV.x*close;
		}
	}
}

void fragment() {
	vec2 p = v_world.xz;
	float footprint = max(length(dFdx(p)), length(dFdy(p)));
	// Adjacent streamed meshes carry the same water cell where the two grids cross.
	// Give its fragments one owner while keeping the wave triangle continuous across the seam.
	if (water_tile_bounds.z > water_tile_bounds.x &&
			(any(lessThan(p, water_tile_bounds.xy)) || any(greaterThanEqual(p, water_tile_bounds.zw)))) discard;
	if (far_water && texture(near_cells, (p - near_bounds.xy) * near_bounds.zw).r > 0.5) discard;

	float t = TIME;
	float distance_m = length(VERTEX);
	float detail = 1.0 - smoothstep(120.0, 380.0, distance_m);
	float river = clamp(UV2.x, 0.0, 1.0);
	float lake = clamp(UV2.y, 0.0, 1.0);
	float inland = clamp(lake + river, 0.0, 1.0);
	bool ocean = inland < 0.01 && abs(v_world.y) < 0.01;
	vec4 coast = ocean ? read_coast(coast_field,coast_bounds,p) : vec4(0.0);
	vec3 breaker = ocean ? coastal_breaker(coast,p,t,footprint,rain) : vec3(0.0);
	vec2 flow = UV / max(length(UV), 0.0001);
	float gust = wave_noise(p * 0.045 + vec2(-0.021, 0.017) * t).x;
	vec3 wave = vec3(0.0);
	if (detail > 0.0) wave = wave_field(p, t);
	vec2 slope = wave.yz * mix(WAVE_AMPLITUDE, 0.026, inland) * detail + breaker.xy;
	float rocky_foam = 0.0;
	float breaking = ocean ? UV.x*(1.0-smoothstep(180.0,370.0,distance_m)) : 0.0;
	if (breaking > 0.0) {
		vec4 contact = surf_contact(p);
		SurfWave swell = surf_wave(p,coast,contact,t);
		vec2 crest = surf_crest(swell.phase);
		slope += breaking*swell.strength*(swell.front*crest.y*(0.54+0.18*swell.near_rock)
			-contact.yz*swell.near_rock*exp(-0.88*max(contact.x,0.0))*surf_impact(swell.hit)*0.46);
		rocky_foam = surf_surface_foam(p,swell,contact,t,footprint);
	}
	if (lake > 0.0) slope += lake_ripples(p, t, footprint, gust) * lake;
	if (river > 0.0) slope += channel_ripples(p, flow, t, footprint) * river;
	// Unresolved fine ripples broaden the highlight through roughness.
	float capillary = (1.0 - smoothstep(0.026, 0.085, footprint)) * (1.0 - smoothstep(8.0, 85.0, distance_m));
	if (capillary > 0.0) {
		vec2 chop = vec2(wave_noise(p * 9.0 + vec2(t * 1.1, 0.0)).x, wave_noise(p * 11.0 - vec2(0.0, t * 0.9)).x) - 0.5;
		slope += chop * mix(0.12, 0.043, inland) * capillary;
		if (rain > 0.0) slope += rain_ripple(p * 3.0, t) * rain * 0.12 * capillary;
	}
	vec3 wave_normal = normalize(vec3(-slope.x, 1.0, -slope.y));
	NORMAL = mat3(VIEW_MATRIX) * (FRONT_FACING ? wave_normal : -wave_normal);

	// Reversed-Z clear depth means sky. For opaque hits measure the optical ray and the vertical shoreline depth separately.
	float depth_raw = texture(depth_tex, SCREEN_UV).r;
	float fade_m = max(depth_fade * (1.0 + lake * 0.34 - river * 0.23), 0.001);
	float foam_m = max(foam_width, 0.001);
	float ray_depth = 12.0 * fade_m;
	float bank_depth = max(foam_m, 1.0);
	vec2 bed_xz = p;
	if (depth_raw > 0.0) {
		vec4 hit = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, depth_raw, 1.0);
		vec3 separation = VERTEX - hit.xyz / max(hit.w, 0.000001);
		ray_depth = separation.z > 0.0 ? length(separation) : 0.0;
		vec3 world_separation = mat3(INV_VIEW_MATRIX) * separation;
		bank_depth = min(ray_depth, abs(world_separation.y));
		bed_xz -= world_separation.xz;
	}
	float bed_pixel = max(length(dFdx(bed_xz)), length(dFdy(bed_xz)));
	// At depth_fade metres, approximately 90% of the background is attenuated.
	float deep = 1.0 - exp(-2.302585 * ray_depth / fade_m);
	vec3 body = mix(shallow_color, mid_color, smoothstep(0.0, 0.62, deep));
	body = mix(body, deep_color, smoothstep(0.50, 1.0, deep));
	body *= mix(vec3(1.0), vec3(1.18, 1.31, 0.82), inland);

	float coastal = (1.0 - inland) * (1.0 - smoothstep(1.5, 4.0, v_world.y));
	float foam_noise = detail > 0.0 || bank_depth < foam_m ? wave_noise(p * 1.7 + vec2(0.4, -0.3) * t).x : 0.5;
	float lace = smoothstep(0.25, 0.78, foam_noise);
	float bank_foam = shore_foam(p, t, bank_depth / foam_m, gust, foam_noise, footprint, rain)
		* mix(mix(0.14, 0.025 + 0.10 * rain, lake), 1.0, coastal);
	float crest_foam = smoothstep(0.85, 1.20, wave.x) * lace * mix(0.10, 0.32, rain) * detail * (1.0 - inland);
	if (ocean) {
		bank_foam *= mix(0.10,0.38,coast.a) * (1.0-smoothstep(0.75,2.8,footprint));
		bank_foam += breaker.z * (1.0-smoothstep(0.65,4.6,bank_depth));
		bank_foam = mix(bank_foam,max(bank_foam*0.42,rocky_foam),breaking);
		crest_foam *= mix(0.12,0.82,rain) * smoothstep(0.48,0.82,gust);
	}
	if (river > 0.0 && bank_depth < 1.6) {
		float shoal = smoothstep(0.07, 0.24, bank_depth) * (1.0 - smoothstep(0.34, 1.6, bank_depth));
		float riffle = smoothstep(0.064, 0.16, dot(slope, flow));
		crest_foam += river * shoal * riffle * smoothstep(0.46, 0.76, gust) * 0.50;
	}
	float foam = clamp(bank_foam + crest_foam, 0.0, 1.0);
	ALBEDO = mix(body, foam_color, foam);

	float surface_roughness = mix(0.10, 0.30, rain) + 0.07 * gust + 0.04 * (1.0 - capillary);
	ROUGHNESS = mix(surface_roughness, 0.68, foam);
	SPECULAR = 0.35;
	METALLIC = 0.0;
	// The weather system supplies a sky tint. Keep sky reflections and local lights in Forward+'s specular response.
	RADIANCE = vec4(sky_color, 0.20 * (1.0 - foam));
	float fresnel = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), fresnel_power);
	// A low view across open water picks up the sky hue. As a lit colour this follows dusk and night.
	ALBEDO = mix(ALBEDO, mix(mid_color, sky_color, 0.70), (inland * 0.52 + (ocean ? 0.21 : 0.0)) * (1.0 - foam) * sqrt(fresnel));
	if (inland > 0.0 && fresnel > 0.012 && distance_m < 330.0 && FRONT_FACING) {
		vec4 bank = reflected_bank(VERTEX + NORMAL * 0.06, reflect(-VIEW, NORMAL),
			PROJECTION_MATRIX, INV_PROJECTION_MATRIX, INV_VIEW_MATRIX, v_world.y);
		float mirror = bank.a * inland * (1.0 - foam) * (1.0 - smoothstep(200.0, 330.0, distance_m));
		RADIANCE = vec4(mix(sky_color, bank.rgb, mirror), mix(0.20, 1.0, mirror));
	}
	// In deep sea the light from a submerged wall or the bright background is fully absorbed.
	float opacity = mix(0.24, ocean ? 1.0 : 0.96, deep);
	opacity = mix(opacity, 1.0, max(foam, fresnel));
	float clear_water = inland + (ocean ? 1.0 - smoothstep(1.8,4.5,bank_depth) : 0.0);
	float transmission = clear_water * (1.0 - opacity) * (1.0 - smoothstep(40.0, 110.0, distance_m));
	if (transmission > 0.005 && depth_raw > 0.0 && FRONT_FACING) {
		vec2 view_slope = NORMAL.xy - (mat3(VIEW_MATRIX) * vec3(0.0, 1.0, 0.0)).xy;
		vec3 bed = refracted_bed(SCREEN_UV, view_slope, VERTEX, ray_depth, PROJECTION_MATRIX);
		if (ocean && bed_pixel < 0.24 && bank_depth < 3.2 && rain < 1.0) {
			float clarity = (1.0 - smoothstep(0.6, 3.2, bank_depth)) * (1.0 - rain)
				* (1.0 - smoothstep(0.035, 0.24, bed_pixel));
			bed *= 1.0 + (seabed_caustic(bed_xz, t) - 0.16) * 0.48 * clarity;
		}
		// Move this share of transparency into the displaced screen sample without lighting the bed twice.
		float combined = opacity + transmission;
		ALBEDO *= opacity / combined;
		EMISSION = bed * (transmission / combined);
		opacity = combined;
	}
	// A low camera still looks through appreciable water over a shallow bed.
	// Fade the intersection along the sightline so the grazing reflection reaches the shore.
	ALPHA = opacity * smoothstep(0.0, 0.14, ray_depth);
}
