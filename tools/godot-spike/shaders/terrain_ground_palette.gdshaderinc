// Shared material palette and world fields used by terrain tiles and their contacts.
uniform vec3 grass_color_a : source_color = vec3(0.19, 0.27, 0.14);
uniform vec3 grass_color_b : source_color = vec3(0.27, 0.33, 0.17);
uniform vec3 grass_dry : source_color = vec3(0.42, 0.40, 0.19);
uniform vec3 grass_lush : source_color = vec3(0.13, 0.25, 0.10);
uniform vec3 dirt_color : source_color = vec3(0.32, 0.26, 0.19);
uniform vec3 rock_color : source_color = vec3(0.34, 0.34, 0.36);
uniform vec3 alpine_treeline : source_color = vec3(0.16, 0.22, 0.14);
uniform vec3 far_forest : source_color = vec3(0.17, 0.24, 0.14);
uniform vec3 weathered_stone : source_color = vec3(0.54, 0.52, 0.47);
uniform vec3 sand_color : source_color = vec3(0.46, 0.42, 0.31);

#include "terrain_noise.gdshaderinc"
float fbm_tile(vec2 p, vec2 period) { float v = 0.0; float amp = 0.5; for (int i = 0; i < 4; i++) { v += amp * noise2_tile(p, period); p *= 2.0; period *= 2.0; amp *= 0.5; } return v; }

float terrain_macro(vec2 u) {
	return 0.6 * fbm_tile(u * 5.0 + 3.0, vec2(5.0)) + 0.4 * fbm_tile(vec2(u.y, -u.x) * 7.0 + 1.0, vec2(7.0));
}

// Sand cover and saturation on the ocean strand. Heights are metres above the sea surface at Y=0.
#include "coast_field.gdshaderinc"
float coast_rock_wet(vec3 world, vec3 normal, vec4 field, float t) {
    float inland = coast_inland(field);
    if (inland > 27.0 || world.y > 3.6) return 0.0;
    float facing = clamp(dot(normal.xz, field.gb * 2.0 - 1.0), 0.0, 1.0);
    float wash = sin(coast_phase(world.xz,inland,t) * 6.2831853);
    float spray = 0.54 + field.a * (0.42 + 1.18 * facing) + wash * 0.14;
    float edge = noise2_tile(world.xz * 0.85 + vec2(world.y*0.23), vec2(4096.0));
    return (1.0 - smoothstep(spray-0.30, spray+0.23+edge*0.45, world.y)) * (1.0 - smoothstep(8.0,27.0,inland));
}

vec3 coastal_bedding(vec3 world, float pixel_m) {
    // A shallow regional dip lets beds continue from the headland through its broken-off rocks.
    float bed = world.y + dot(world.xz,vec2(0.031,-0.057)) + 0.68 * sin(dot(world.xz,vec2(0.019,0.027)));
    float seam = smoothstep(0.66,0.97,cos(bed*2.16 + 0.73*sin(bed*0.65)));
    float beds = smoothstep(-0.72,0.79,sin(bed*0.71 + 0.92*sin(bed*0.38)));
    vec3 mineral = mix(vec3(0.80,0.84,0.86),vec3(1.02,0.94,0.82),beds);
    return mix(vec3(0.91,0.89,0.84),mineral * (1.0 - 0.17 * seam),1.0-smoothstep(0.42,1.9,pixel_m));
}

// Sand cover, wetness, shingle fraction and exposed coastal bedrock.
vec4 terrain_beach(vec3 world, vec3 normal, vec4 field, float t) {
    float inland = coast_inland(field);
    if (inland > 92.0 || world.y >= 86.0) return vec4(0.0);
    float slope = 1.0-clamp(normal.y,0.0,1.0);
    float drift = noise2_tile(world.xz / 21.0 + vec2(3.1, 9.7), vec2(4096.0));
    float facing = smoothstep(-0.08,0.40,dot(normal.xz, field.gb*2.0-1.0));
    float bluff = smoothstep(0.048, 0.19, slope) * (0.51 + 0.49 * field.a) * facing;
    float shelf = bluff * (1.0 - smoothstep(43.0,86.0,world.y)) * (1.0 - smoothstep(32.0,92.0,inland));
    // Soil persists in sheltered folds above the surf. The steepest faces stay bare.
    float upper_slope = smoothstep(6.0,22.0,world.y) * (1.0-smoothstep(0.18,0.40,slope));
    shelf *= mix(1.0,0.28+0.72*smoothstep(0.24,0.73,drift),upper_slope);
    float upper = mix(2.4, 5.5, drift) * (1.0 - 0.48 * bluff);
    float backshore = mix(25.0, 62.0, drift);
    float sand = (1.0 - smoothstep(upper * 0.57, upper, world.y)) * (1.0 - smoothstep(backshore * 0.56, backshore, inland));
    sand *= (1.0 - smoothstep(0.08, 0.26, slope)) * (1.0 - shelf);
    float runup = sin(coast_phase(world.xz, inland, t) * 6.2831853) * 0.13 * field.a;
    float wet = (1.0 - smoothstep(0.05 + runup, 0.50 + 0.47 * drift + runup, world.y)) * (1.0 - smoothstep(4.0, 16.0, inland));
    float shingle = smoothstep(0.23, 0.73, drift * 0.4 + field.a * smoothstep(0.003, 0.085, slope))
        * (1.0 - smoothstep(0.95, 2.9, world.y));
    return vec4(sand, max(shelf * coast_rock_wet(world,normal,field,t),sand * wet), shingle, shelf);
}

float terrain_damp_albedo(float wet, float margin) {
    return mix(1.0, 0.62, wet) * mix(1.0, 0.88, margin);
}

vec3 terrain_meadow(vec2 u, float macro, float biome, float shore) {
	vec3 grass = mix(grass_color_a, grass_color_b, macro);
	float patch = fbm_tile(u * 3.0 + 11.0, vec2(3.0));
	grass = mix(grass, grass_lush * 1.08, smoothstep(0.58, 0.90, patch) * 0.35);
	grass = mix(grass, dirt_color, (1.0 - smoothstep(0.10, 0.42, patch)) * 0.12);
	grass = mix(grass, grass_lush, smoothstep(0.55, 0.86, biome) * 0.85);
	grass = mix(grass, grass_lush, smoothstep(0.12, 0.6, shore) * 0.25);
	return mix(grass, grass_dry, (1.0 - smoothstep(0.16, 0.52, biome)) * 0.70);
}

vec3 terrain_turf_pigment(vec3 biome_color, vec3 turf, float regional_tone) {
    return mix(biome_color, turf * mix(0.80, 1.22, regional_tone), 0.75);
}
