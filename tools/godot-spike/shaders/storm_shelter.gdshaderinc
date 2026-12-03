uniform sampler2D road_bores : filter_nearest, repeat_disable;
uniform sampler2D bore_tiles : filter_nearest, repeat_disable;
uniform vec4 bore_grid = vec4(0.0);

// Use the same graded deck and arch profiles as the terrain cut. A hill above the roof still catches rain.
float rain_at_crossing(vec2 p, inout float ground) {
    if (bore_grid.z < 1.0) return 1.0;
    ivec2 cell = ivec2(floor(p * bore_grid.w) - bore_grid.xy);
    cell.x *= int(bore_grid.z);
    if (any(lessThan(cell, ivec2(0))) || any(greaterThanEqual(cell, textureSize(bore_tiles, 0)))) return 1.0;
    int count = int(texelFetch(bore_tiles, cell, 0).r);
    float exposure = 1.0;
    float terrain_y = ground;
    for (int k = 1; k <= count; k++) {
        int index = int(texelFetch(bore_tiles, cell + ivec2(k,0), 0).r);
        vec4 a = texelFetch(road_bores, ivec2(0,index), 0);
        vec4 b = texelFetch(road_bores, ivec2(1,index), 0);
        vec2 axis = b.xz - a.xz;
        float t = dot(p - a.xz, axis) / max(dot(axis, axis), 0.0001);
        float side = distance(p, a.xz + axis * t) / max(a.w, 0.001);
        if (t < 0.0 || t > 1.0 || side > 1.0) continue;
        float deck = mix(a.y, b.y, t);
        if (b.w < 0.0) {
            ground = deck;
        } else {
            float arch = 3.4 + (b.w - 3.4) * sqrt(max(0.0, 1.0 - side * side));
            if (terrain_y < deck + arch + 0.15) {
                ground = deck;
                float penetration = min(t, 1.0 - t) * length(axis);
                float radius = sqrt(2.0 * a.w * (3.4 + (b.w - 3.4) * PI * 0.25) / PI);
                exposure = min(exposure, 1.0 - smoothstep(0.0, radius * 1.5, penetration));
            }
        }
    }
    return exposure;
}
