uniform sampler2D bedrock_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D bedrock_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D bedrock_mask : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;

struct BedrockSurface {
    vec3 color;
    vec3 detail;
    vec4 mask;
};

// Use a right-handed tangent frame on either side of each axis. In these
// OpenGL maps +green is up the image, opposite the direction of increasing V.
void bedrock_plane(vec2 uv, vec2 dx, vec2 dy, vec3 tangent, vec3 bitangent,
        float weight, bool read_detail, inout BedrockSurface stone) {
    stone.color += weight * textureGrad(bedrock_albedo, uv, dx, dy).rgb;
    stone.mask += weight * textureGrad(bedrock_mask, uv, dx, dy);
    if (!read_detail) return;
    vec2 xy = textureGrad(bedrock_normal, uv, dx, dy).rg * 2.0 - 1.0;
    float inv_z = inversesqrt(max(0.16, 1.0 - dot(xy, xy)));
    stone.detail += (xy.x * tangent + xy.y * bitangent) * (weight * inv_z);
}

BedrockSurface terrain_bedrock(vec3 p, vec3 dx, vec3 dy, vec3 n, bool read_detail) {
    vec3 weights = n * n;
    weights = max(weights * weights - vec3(0.015), vec3(0.0));
    weights /= dot(weights, vec3(1.0));
    // Deflect fracture runs by up to a metre over several tiles. Transform the
    // texture gradients and sampled slopes with the same deformation as the colour.
    const mat3 frequency = mat3(vec3(0.24, -0.12, 0.16), vec3(0.13, 0.21, -0.17), vec3(-0.14, 0.20, 0.18));
    vec3 phase = frequency * p;
    vec3 warp_slope = 1.10 * cos(phase);
    p += 1.10 * sin(phase);
    dx += warp_slope * (frequency * dx);
    dy += warp_slope * (frequency * dy);
    p *= 0.25;
    dx *= 0.25;
    dy *= 0.25;
    BedrockSurface stone = BedrockSurface(vec3(0.0), vec3(0.0), vec4(0.0));
    if (weights.x > 0.0) {
        vec2 orient = vec2(-sign(n.x), -1.0);
        bedrock_plane(p.zy * orient, dx.zy * orient, dy.zy * orient,
            vec3(0, 0, orient.x), vec3(0, 1, 0), weights.x, read_detail, stone);
    }
    if (weights.y > 0.0) {
        vec2 orient = vec2(sign(n.y), 1.0);
        bedrock_plane(p.xz * orient, dx.xz * orient, dy.xz * orient,
            vec3(orient.x, 0, 0), vec3(0, 0, -1), weights.y, read_detail, stone);
    }
    if (weights.z > 0.0) {
        vec2 orient = vec2(sign(n.z), -1.0);
        bedrock_plane(p.xy * orient, dx.xy * orient, dy.xy * orient,
            vec3(orient.x, 0, 0), vec3(0, 1, 0), weights.z, read_detail, stone);
    }
    stone.detail += transpose(frequency) * (warp_slope * stone.detail);
    return stone;
}
