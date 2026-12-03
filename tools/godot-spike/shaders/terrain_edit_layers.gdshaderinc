instance uniform bool landscaped_chunk = false;
uniform sampler2D edited_cells : filter_nearest, repeat_disable;
uniform bool has_edits = false;
uniform float edit_chunk_metres = 63.0;
uniform vec4 hole_rects[4];
uniform int hole_count = 0;

bool is_edited_cell(vec2 world_xz) {
    ivec2 cell = ivec2(floor(world_xz / edit_chunk_metres));
    if (any(lessThan(cell, ivec2(0))) || any(greaterThanEqual(cell, textureSize(edited_cells, 0)))) return false;
    return texelFetch(edited_cells, cell, 0).r > 0.5;
}

void edited_soil_plane(TerrainTurfUV uv, vec3 axis_u, vec3 axis_v, float bank, float resolved,
        float weight, inout vec3 pigment, inout vec4 mask, inout vec3 detail) {
    vec3 loam = terrain_turf_color(soil_albedo, uv);
    vec4 data = terrain_layer_mask(soil_mask, uv);
    vec2 slope = terrain_resolved_detail(soil_normal, uv, resolved);
    if (bank > 0.0) {
        loam = mix(loam, terrain_turf_color(gravel_albedo, uv), bank);
        data = mix(data, terrain_layer_mask(gravel_mask, uv), bank);
        slope = mix(slope, terrain_resolved_detail(gravel_normal, uv, resolved), bank);
    }
    pigment += loam * weight;
    mask += data * weight;
    detail += (axis_u * slope.x + axis_v * slope.y) * weight;
}

// Vertex masks carry cut, fill, disturbed and depth from the actual landscaping brush.
void apply_edited_soil(TerrainTurfUV uv, vec3 position, vec3 normal, vec4 edit, vec3 dx, vec3 dy,
        mat3 to_view, inout vec3 color, inout float rough, inout float spec,
        inout float ao, inout float metallic, inout vec3 surface_normal) {
    float clods = noise2_tile(position.xz * 1.6, vec2(4096.0));
    float margin = edit.b * (1.0 - edit.b);
    float disturbed = smoothstep(0.0, 0.96, edit.b + (clods - 0.5) * margin);
    // Coarser spoil rolls off a raised crown and gathers on its sloping shoulders.
    float flank = smoothstep(0.04, 0.30, 1.0 - normal.y);
    float bank = smoothstep(0.04, 0.74, edit.g) * mix(0.12 + 0.30 * clods, 0.56 + 0.36 * clods, flank);
    float resolved = 1.0 - smoothstep(0.10, 0.60, max(length(dx), length(dy)));
    vec3 weights = normal * normal;
    weights = max(weights * weights - vec3(0.045), vec3(0.0));
    weights /= dot(weights, vec3(1.0));
    vec3 pigment = vec3(0.0), detail = vec3(0.0);
    vec4 mask = vec4(0.0);
    if (weights.y > 0.0) {
        edited_soil_plane(uv, vec3(1,0,0), vec3(0,0,1), bank, resolved, weights.y, pigment, mask, detail);
    }
    // Turn the tile up each bank. Its normal map follows the same signed axes as its colour.
    if (weights.x > 0.0) {
        vec2 orient = vec2(-sign(normal.x), -1.0);
        TerrainTurfUV side = terrain_turf_projection(position.zy * orient, dx.zy * orient, dy.zy * orient);
        edited_soil_plane(side, vec3(0,0,orient.x), vec3(0,-1,0), bank, resolved, weights.x, pigment, mask, detail);
    }
    if (weights.z > 0.0) {
        vec2 orient = vec2(sign(normal.z), -1.0);
        TerrainTurfUV side = terrain_turf_projection(position.xy * orient, dx.xy * orient, dy.xy * orient);
        edited_soil_plane(side, vec3(orient.x,0,0), vec3(0,-1,0), bank, resolved, weights.z, pigment, mask, detail);
    }
    // Alpha on an edited vertex is excavation depth divided by two metres.
    // Follow the original ground profile so a cut across a hillside keeps its topsoil cap.
    if (edit.r > 0.0) {
        float depth_m = edit.a * 2.0;
        float bedding = noise2_tile(vec2(dot(position.xz, vec2(0.14, 0.18)), depth_m * 1.25), vec2(4096.0));
        float horizon = 0.38 + (bedding - 0.5) * 0.36;
        float mineral = smoothstep(horizon - 0.12, horizon + 0.28, depth_m);
        float grain = dot(pigment, vec3(0.2126, 0.7152, 0.0722));
        vec3 subsoil = mix(pigment, grain * vec3(1.55, 1.18, 0.79), 0.67);
        pigment = mix(pigment, mix(0.86 * pigment, subsoil * mix(0.94, 1.10, bedding), mineral), edit.r);
    }
    float damp = wetness * mix(0.82, 0.48, bank) * mix(0.74, 1.0, normal.y);
    color = mix(color, pigment * mix(1.0, 0.65, damp), disturbed);
    float authored_roughness = 1.0 - mask.a;
    float dry_finish = mix(authored_roughness, 0.84, 0.72 * (1.0 - bank));
    float wet_finish = mix(clamp(authored_roughness, 0.32, 0.58), max(0.53, 0.84 * authored_roughness), bank);
    rough = mix(rough, mix(dry_finish, wet_finish, damp), disturbed);
    spec = mix(spec, mix(0.32, 0.50, damp), disturbed);
    ao = mix(ao, mask.g, disturbed);
    metallic = mix(metallic, mask.r, disturbed);
    detail -= normal * dot(normal, detail);
    vec3 soil_normal_world = normalize(normal + detail * (0.65 * resolved));
    surface_normal = normalize(mix(surface_normal, to_view * soil_normal_world, disturbed));
}
