#include "terrain_contact_sample.gdshaderinc"
#include "terrain_ground_palette.gdshaderinc"
#include "terrain_turf_sampling.gdshaderinc"

global uniform sampler2D contact_meadow_turf : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2D contact_soil_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2D contact_sand_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
global uniform sampler2D contact_gravel_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;

// Natural contact pigment uses the same meadow fields and surface colours as the streamed ground.
vec4 contact_surface(vec3 ground, vec3 normal, float edited, float grain, float wetness, TerrainTurfUV uv) {
    vec2 u = mod(ground.xz, 256.0) / 256.0;
    vec4 field = read_coast(contact_shore_map, contact_shore_bounds, ground.xz);
    float shore = field.r;
    float slope = 1.0 - normal.y;
    vec4 coast = terrain_beach(ground, normal, field, TIME);
    float beach = coast.x;
    float sand_weight = beach * (1.0 - edited);
    float terrain_weight = (1.0 - beach) * (1.0 - edited);
    float rock_weight = max(coast.w,smoothstep(0.30, 0.52, slope)) * terrain_weight;
    float soil_weight = smoothstep(0.05, 0.18, slope) * (terrain_weight - rock_weight);
    float grass_weight = terrain_weight - rock_weight - soil_weight;
    vec3 pigment = rock_color * rock_weight;
    if (grass_weight > 0.0) {
        float macro = terrain_macro(u);
        float biome = fbm_tile(u * 2.0, vec2(2.0));
        vec3 turf = terrain_turf_color(contact_meadow_turf, uv);
        pigment += terrain_turf_pigment(terrain_meadow(u, macro, biome, shore), turf, macro) * grass_weight;
    }
    if (soil_weight + edited > 0.0) {
        vec3 loam = terrain_turf_color(contact_soil_albedo, uv);
        pigment += soil_weight * mix(dirt_color, loam, 0.88) + edited * loam;
    }
    if (sand_weight > 0.0) {
        vec3 sediment = mix(sand_color, terrain_turf_color(contact_sand_albedo, uv), 0.87);
        if (coast.z > 0.01) sediment = mix(sediment,terrain_turf_color(contact_gravel_albedo,uv),coast.z);
        pigment += sand_weight * sediment;
    }
    float tide = coast.y * (1.0 - edited);
    float damp = max(wetness * 0.65, tide);
    pigment *= (0.90 + 0.20 * grain) * terrain_damp_albedo(damp, tide);
    float dry_roughness = mix(0.80, 0.76, grass_weight) - 0.05 * rock_weight;
    return vec4(pigment, mix(mix(dry_roughness, 0.44, wetness), 0.28, tide));
}

void apply_terrain_contact(vec3 position, vec3 face_normal, float width_m, float wetness, mat3 to_view,
        inout vec3 albedo, inout float roughness, inout float metallic, inout vec3 normal_view) {
    vec3 dx = dFdx(position), dy = dFdy(position);
    float pixel_m = max(length(dx), length(dy));
    float coverage = contact_ground_coverage(position.xz);
    if (coverage <= 0.0) return;
    float ground_y;
    vec3 ground_normal;
    float edited;
    if (!sample_contact_ground(position.xz, ground_y, ground_normal, edited)) return;
    float gap = position.y - ground_y;
    if (gap > width_m || gap < -width_m) return;

    // Break up the soil line in world metres so separate meshes meet on the same slope.
    vec2 u = mod(position.xz, 256.0) / 256.0;
    float clumps = noise2_tile(u * 512.0 + vec2(5.0, 3.0), vec2(512.0));
    // Include height in the fine projection so vertical faces pick up individual grains.
    vec2 fine_uv = u * 4608.0 + vec2(11.0, -7.0) * position.y;
    float grain = mix(noise2_tile(fine_uv, vec2(4608.0)), 0.5, smoothstep(0.018, 0.065, pixel_m));
    float reach = width_m * (0.08 + 0.56 * clumps + 0.36 * grain);
    float feather = max(0.23 * width_m, min(pixel_m, 0.35 * width_m));
    float weight = coverage * (1.0 - smoothstep(max(0.0, reach - feather), min(width_m, reach + feather), max(gap, 0.0)));
    if (weight <= 0.0) return;
    // Unfold the face onto the sampled ground about their intersection. Its direction varies with wall azimuth.
    // Limit the bisector near downward-facing overhangs, where opposite normals have no unique fold axis.
    vec3 face = normalize(face_normal);
    vec2 fold = -(face.xz + ground_normal.xz) / max(0.25, 1.0 + dot(face, ground_normal));
    vec2 surface_xz = position.xz + fold * (max(gap, 0.0) * ground_normal.y);
    vec2 dx_m = gap > 0.0 ? dx.xz + fold * dot(dx, ground_normal) : dx.xz;
    vec2 dy_m = gap > 0.0 ? dy.xz + fold * dot(dy, ground_normal) : dy.xz;
    TerrainTurfUV uv = terrain_turf_projection(surface_xz, dx_m, dy_m);
    vec4 surface = contact_surface(vec3(position.x, ground_y, position.z), ground_normal, edited, grain, wetness, uv);
    albedo = mix(albedo, surface.rgb, weight);
    roughness = mix(roughness, surface.a, weight);
    metallic *= 1.0 - weight;
    normal_view = normalize(mix(normal_view, to_view * ground_normal, weight * 0.88));
}
