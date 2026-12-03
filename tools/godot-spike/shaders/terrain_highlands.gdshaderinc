// The same dipping beds cross streamed mesh boundaries and continue onto the distant massif.
vec4 highland_surface(vec3 position, vec3 normal, float regional, float footprint,
        out float exposed_talus, out float exposed_bedrock, out float ledge_height, out float stone_tone) {
    vec2 relief = textureLod(landform_map, position.xz * landform_uv_scale, 0.0).rg;
    float slope = 1.0 - clamp(normal.y, 0.0, 1.0);
    float ridge = smoothstep(0.52, 0.83, relief.r);
    float hollow = 1.0 - smoothstep(0.22, 0.50, relief.r);
    float elevation = position.y + (regional - 0.5) * 85.0 + ridge * 52.0 - hollow * 46.0;
    float alpine = smoothstep(170.0, 380.0, elevation);
    float face = smoothstep(0.12, 0.42, slope + ridge * 0.07);
    float talus = smoothstep(0.22, 0.68, relief.g) * (0.27 + 0.73 * hollow)
        * smoothstep(0.02, 0.14, slope) * (1.0 - smoothstep(0.23, 0.43, slope));

    vec2 strike = vec2(dot(position.xz, vec2(0.84, 0.54)), dot(position.xz, vec2(-0.54, 0.84)));
    float joint_field = noise2_tile(strike / vec2(53.0, 128.0) + regional * 1.8, vec2(1024.0));
    float dip = position.y + 0.29 * strike.y - 0.13 * strike.x + joint_field * 46.0;
    float layer = noise2_tile(vec2(strike.x / 71.0, dip / 16.0), vec2(1024.0));
    float outcrop = smoothstep(0.34, 0.77, 0.50 * regional + 0.30 * layer + 0.20 * joint_field);
    exposed_bedrock = max(face, alpine * smoothstep(0.22, 0.77, outcrop + ridge * 0.32 - hollow * 0.16));
    exposed_talus = (1.0 - exposed_bedrock) * max(talus, alpine * mix(0.18, 0.74, hollow) * (0.5 + 0.5 * regional));

    // Beds vary in thickness along their strike. Oblique fractures cut them off before
    // they can wrap around a convex hill as a stack of continuous contour lines.
    float fracture = noise2_tile(vec2((strike.x + 0.42 * strike.y) / 18.0, (dip - 0.51 * strike.x) / 38.0), vec2(1024.0));
    vec2 bedding = vec2(strike.x / 39.0, dip / 11.0) + vec2(0.65, 1.22) * fracture;
    float course = noise2_tile(bedding, vec2(1024.0));
    float shelf = min(course, 0.12 + 0.94 * fracture);
    float joint = 1.0 - smoothstep(0.018, 0.14, abs(joint_field - 0.5));
    float continuity = (0.24 + 0.76 * outcrop) * (1.0 - 0.80 * joint);
    float resolved = 1.0 - smoothstep(1.0, 5.0, footprint);
    ledge_height = resolved * exposed_bedrock * (1.0 - exposed_talus) * continuity * (shelf - 0.45) * 1.55;
    stone_tone = 1.0 + 0.40 * (layer - 0.5) + resolved * continuity * 0.30 * (shelf - 0.45) - 0.10 * joint;

    vec3 turf = mix(alpine_treeline, mix(grass_dry, dirt_color, 0.4), 0.18 + 0.62 * regional);
    vec3 debris = mix(dirt_color, weathered_stone, 0.42 + 0.28 * regional);
    vec3 cover = mix(turf, debris, max(talus, alpine * (0.15 + 0.45 * ridge)));
    vec3 stone = mix(rock_color, weathered_stone, 0.12 + 0.55 * outcrop + 0.16 * ridge);
    return vec4(mix(cover, stone * stone_tone, exposed_bedrock),
        max(alpine, face * smoothstep(65.0, 175.0, position.y)));
}

// Recover a world-space surface gradient from a relief height measured in metres.
vec3 terrain_relief_gradient(vec3 dx, vec3 dy, vec3 n, float dhx, float dhy) {
    vec3 tx = cross(dy, n);
    float det = dot(dx, tx);
    return abs(det) > 1e-6 ? (dhx * tx + dhy * cross(n, dx)) / det : vec3(0.0);
}
