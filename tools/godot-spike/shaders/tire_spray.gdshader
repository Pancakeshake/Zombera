shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, diffuse_lambert_wrap, specular_disabled;

uniform sampler2D spray_scene_depth : hint_depth_texture, repeat_disable, filter_nearest;
varying flat vec3 drop;

float noise_at(vec2 cell) {
    vec3 q = fract(cell.xyx * vec3(0.1031, 0.1137, 0.0973));
    q += dot(q, q.yzx + 33.33);
    return fract((q.x + q.y) * q.z);
}

float soft_noise(vec2 point) {
    vec2 base = floor(point);
    vec2 f = fract(point);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(noise_at(base), noise_at(base + vec2(1,0)), f.x),
        mix(noise_at(base + vec2(0,1)), noise_at(base + vec2(1)), f.x), f.y);
}

void vertex() {
    drop = INSTANCE_CUSTOM.rgb;
    vec3 center = MODELVIEW_MATRIX[3].xyz;
    vec3 axis = MODELVIEW_MATRIX[1].xyz;
    float width = length(MODEL_MATRIX[0].xyz);
    float height = length(axis);
    vec2 up = vec2(0,1);
    if (drop.z < 0.5) {
        // Project the velocity-stretched ellipsoid. A drop moving into view presents its round end.
        if (dot(axis.xy, axis.xy) > 0.00000001) up = normalize(axis.xy);
        height = length(vec2(length(axis.xy), width * axis.z / max(height, 0.0001)));
    }
    vec2 right = vec2(up.y, -up.x) * width;
    up *= height;
    MODELVIEW_MATRIX = mat4(vec4(right,0,0), vec4(up,0,0), vec4(0,0,1,0), vec4(center,1));
}

void fragment() {
    vec2 p = UV * 2.0 - 1.0;
    float t = drop.y;
    if (drop.z > 0.5) {
        vec2 flow = p * 2.5 + vec2(drop.x * 35.7, t * 0.6);
        float n = soft_noise(flow) * 0.68 + 0.32 * soft_noise(flow * 2.9);
        float veil = 1.0 - smoothstep(0.05, 1.02, length(p) + 0.34 * (n - 0.5));
        ALBEDO = mix(vec3(0.24,0.32,0.33), vec3(0.61,0.68,0.68), n);
        ALPHA = veil * (0.10 + 0.32 * n) * smoothstep(0.0, 0.14, t) * (1.0 - smoothstep(0.18, 1.0, t));
        // The mist thins through a wheel arch, kerb or road surface over the first 16 cm.
        float raw = textureLod(spray_scene_depth, SCREEN_UV, 0.0).r;
        vec4 scene = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, raw, 1.0);
        ALPHA *= smoothstep(0.0, 0.16, VERTEX.z - scene.z / max(scene.w, 0.00001));
    } else {
        float r = length(p);
        float glint = exp(-7.0 * dot(p + vec2(0.24,0.28), p + vec2(0.24,0.28)));
        ALBEDO = mix(vec3(0.23,0.34,0.37), vec3(0.91,0.95,0.96), glint + 0.18 * smoothstep(0.45,0.88,r));
        ALPHA = (1.0 - smoothstep(0.60,1.0,r)) * (0.50 + 0.36 * glint) * (1.0 - smoothstep(0.82, 1.0,t));
    }
    NORMAL = normalize(vec3(p.x * 0.29, -p.y * 0.29, 1.0));
    ROUGHNESS = 0.9;
}
