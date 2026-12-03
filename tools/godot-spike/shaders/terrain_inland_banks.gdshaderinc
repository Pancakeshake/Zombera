uniform sampler2D inland_bank_map : filter_linear, repeat_disable;
uniform vec2 inland_bank_levels = vec2(0.0);
uniform vec4 inland_bank_bounds = vec4(0.0);

// x is deposited sediment, y is the damp margin, z is its gravel fraction, w is the freshwater footprint.
vec4 inland_bank(vec3 world, vec3 normal, float regional) {
    if (inland_bank_bounds.z <= 0.0) return vec4(0.0);
    vec2 uv = (world.xz - inland_bank_bounds.xy) * inland_bank_bounds.zw;
    if (any(lessThan(uv, vec2(0))) || any(greaterThan(uv, vec2(1)))) return vec4(0.0);
    vec4 field = textureLod(inland_bank_map, uv, 0.0);
    if (field.b < 0.015) return vec4(0.0);
    float local_level = inland_bank_levels.x + inland_bank_levels.y * dot(field.rg, vec2(256.0, 1.0)) / (257.0 * field.b);
    float above = world.y - local_level;
    float river = clamp(field.a / field.b, 0.0, 1.0);
    float settling = smoothstep(0.59, 0.94, normal.y);
    float patch = noise2_tile(world.xz / 6.7, vec2(4096.0));
    float margin = smoothstep(0.20 + 0.16 * patch, 0.91, field.b);
    float deposit = (1.0 - smoothstep(0.02, 0.42 + 0.50 * patch, above)) * settling;
    float damp = 1.0 - smoothstep(-0.05, 0.25 + 0.35 * patch, above);
    float gravel = smoothstep(0.12, 0.88, 0.06 + 0.50 * river + 0.46 * patch + 0.15 * regional);
    return vec4(deposit * margin, damp * margin, gravel, field.b);
}

void deposit_bank(vec4 bank, TerrainTurfUV uv, float resolved, inout vec3 col, inout vec2 detail,
        inout vec4 mask, inout float roughness) {
    vec3 earth = terrain_turf_color(soil_albedo, uv);
    vec3 gravel = terrain_turf_color(gravel_albedo, uv);
    // Washed gravel retains its grain and value variation with less of the dry ochre matrix.
    float grain = dot(gravel, vec3(0.2126, 0.7152, 0.0722));
    gravel = mix(gravel, grain * vec3(0.98, 1.00, 1.02), 0.73);
    vec4 layer = mix(terrain_layer_mask(soil_mask, uv), terrain_layer_mask(gravel_mask, uv), bank.z);
    vec2 relief = mix(terrain_resolved_detail(soil_normal, uv, resolved),
        terrain_resolved_detail(gravel_normal, uv, resolved), bank.z);
    col = mix(col, mix(earth, gravel, bank.z), bank.x);
    mask = mix(mask, layer, bank.x);
    detail = mix(detail, relief, bank.x);
    roughness = mix(roughness, mix(0.82, 1.0 - layer.a, bank.z), bank.x);
}
