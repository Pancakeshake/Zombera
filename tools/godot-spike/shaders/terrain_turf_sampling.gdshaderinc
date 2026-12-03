// Both projections use the registered four-metre tile size. Patch boundaries are
// in world space so a streamed tile, a raised berm and a foundation agree.
const mat2 TERRAIN_UV_TURN = mat2(vec2(0.819152, 0.573576), vec2(-0.573576, 0.819152));

struct TerrainTurfUV {
    vec2 primary;
    vec2 secondary;
    vec2 dx;
    vec2 dy;
    float blend;
};

TerrainTurfUV terrain_turf_projection(vec2 world_xz, vec2 dx_m, vec2 dy_m) {
    vec2 uv = world_xz * 0.25;
    float patches = noise2_tile(world_xz / 11.0 + vec2(8.3, 1.7), vec2(4096.0));
    return TerrainTurfUV(uv, TERRAIN_UV_TURN * uv + vec2(0.37, 0.71),
        dx_m * 0.25, dy_m * 0.25, smoothstep(0.30, 0.70, patches));
}

TerrainTurfUV terrain_turf_uv(vec2 world_xz) {
    return terrain_turf_projection(world_xz, dFdx(world_xz), dFdy(world_xz));
}

vec4 terrain_layer_mask(sampler2D layer, TerrainTurfUV uv) {
    if (uv.blend >= 1.0) {
        return textureGrad(layer, uv.secondary, TERRAIN_UV_TURN * uv.dx, TERRAIN_UV_TURN * uv.dy);
    }
    vec4 primary = textureGrad(layer, uv.primary, uv.dx, uv.dy);
    if (uv.blend <= 0.0) return primary;
    vec4 secondary = textureGrad(layer, uv.secondary, TERRAIN_UV_TURN * uv.dx, TERRAIN_UV_TURN * uv.dy);
    return mix(primary, secondary, uv.blend);
}

vec3 terrain_turf_color(sampler2D color_map, TerrainTurfUV uv) {
    return terrain_layer_mask(color_map, uv).rgb;
}

// The library uses OpenGL normals. The texture rows run toward +world Z,
// so green points toward -Z. Undo the second projection's rotation before blending.
vec2 terrain_normal_slope(vec2 packed) {
    vec2 xy = (packed * 2.0 - 1.0) * vec2(1.0, -1.0);
    return xy * inversesqrt(max(0.16, 1.0 - dot(xy, xy)));
}

vec2 terrain_detail_xy(sampler2D normal_map, TerrainTurfUV uv) {
    vec2 a = vec2(0.0);
    if (uv.blend < 1.0) a = terrain_normal_slope(textureGrad(normal_map, uv.primary, uv.dx, uv.dy).rg);
    if (uv.blend <= 0.0) return a;
    vec2 b = textureGrad(normal_map, uv.secondary, TERRAIN_UV_TURN * uv.dx, TERRAIN_UV_TURN * uv.dy).rg;
    return mix(a, transpose(TERRAIN_UV_TURN) * terrain_normal_slope(b), uv.blend);
}

vec2 terrain_resolved_detail(sampler2D normal_map, TerrainTurfUV uv, float resolved) {
    if (resolved <= 0.0) return vec2(0.0);
    return terrain_detail_xy(normal_map, uv);
}
