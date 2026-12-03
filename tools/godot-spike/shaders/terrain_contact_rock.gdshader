// Project the terrain's bedrock over the cliff kit at the same world scale.
shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;
#include "terrain_contact_surface.gdshaderinc"

#include "terrain_bedrock.gdshaderinc"
#include "rocky_surf.gdshaderinc"
varying vec3 world_pos;
varying flat vec3 rock_contact;

void vertex() {
    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    rock_contact = abs(INSTANCE_CUSTOM.a - 0.625) < 0.01 ? INSTANCE_CUSTOM.rgb : vec3(0.0);
}

void fragment() {
    vec3 n = normalize(mat3(INV_VIEW_MATRIX) * NORMAL);
    vec3 dx = dFdx(world_pos), dy = dFdy(world_pos);
    float pixel_m = max(length(dx), length(dy));
    float detail = 1.0 - smoothstep(0.09, 0.65, pixel_m);
    BedrockSurface stone = terrain_bedrock(world_pos, dx, dy, n, detail > 0.0);
    vec3 slope = stone.detail - n * dot(n, stone.detail);
    NORMAL = mat3(VIEW_MATRIX) * normalize(n + slope * detail * 0.68);
    float waterline = rock_contact.x + 0.07 * sin(world_pos.x * 1.8 + world_pos.z * 1.2);
    float damp = rock_contact.y * (1.0 - smoothstep(0.05, 0.38, world_pos.y - waterline));
    vec2 wash = vec2(0.0);
    if (world_pos.y < 86.0) {
        vec4 field = read_coast(contact_shore_map,contact_shore_bounds,world_pos.xz);
        float coastal = 1.0 - smoothstep(27.0,86.0,coast_inland(field));
        if (coastal > 0.0) {
            stone.color *= mix(vec3(1.0),coastal_bedding(world_pos,pixel_m),coastal);
            damp = max(damp,coast_rock_wet(world_pos,n,field,TIME));
            wash = surf_face(world_pos,n,field,TIME,pixel_m);
        }
    }
    damp = max(max(damp,wash.y), 0.65 * contact_ground_wetness);
    vec3 pigment = stone.color * mix(1.0, 0.61, damp);
    float rough = mix(1.0 - stone.mask.a, 0.27, damp);
    float metal = stone.mask.r;
    float width = rock_contact.z > 0.0 ? rock_contact.z : 0.25;
    apply_terrain_contact(world_pos, n, width, contact_ground_wetness, mat3(VIEW_MATRIX), pigment, rough, metal, NORMAL);
    ALBEDO = mix(pigment,vec3(0.76,0.83,0.81),wash.x);
    AO = stone.mask.g;
    ROUGHNESS = mix(rough,0.64,wash.x);
    METALLIC = metal;
}
