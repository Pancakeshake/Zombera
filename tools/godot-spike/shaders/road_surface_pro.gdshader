// road_surface_pro.gdshader — Native Godot 4.7.2 Forward+ port of Unity Zombera/RoadSurface.shader.
// Weathered anti-tiled asphalt aggregate, dual wheel-track wear & polish, kerbside dirt/moss blend,
// rain-wet mirror sheen & rutted puddle reflections, and winter snow dust. All world XZ wrapped via mod().

shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform vec3 asphalt_color : source_color = vec3(0.18, 0.19, 0.21);
uniform vec3 asphalt_dark : source_color = vec3(0.11, 0.12, 0.13);
uniform vec3 kerb_dirt_color : source_color = vec3(0.27, 0.24, 0.18);
uniform vec3 kerb_moss_color : source_color = vec3(0.18, 0.24, 0.15);
uniform vec3 snow_color : source_color = vec3(0.85, 0.89, 0.93);

uniform float track_strength : hint_range(0.0, 1.0) = 0.85;
uniform float edge_dirt_strength : hint_range(0.0, 1.0) = 0.58;
uniform float wetness : hint_range(0.0, 1.0) = 0.0;
uniform float snow_amount : hint_range(0.0, 1.0) = 0.0;
uniform float night_intensity : hint_range(0.0, 1.0) = 0.0;
uniform vec2 wind_dir = vec2(0.8, 0.6);
uniform float sim_time = 0.0;

varying vec3 v_world_pos;
varying vec3 v_world_norm;

float hash21(vec2 p) {
    vec2 q = fract(p * vec2(127.1, 311.7));
    q += dot(q, q + 34.5);
    return fract(q.x * q.y);
}

float noise2(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = hash21(i);
    float b = hash21(i + vec2(1.0, 0.0));
    float c = hash21(i + vec2(0.0, 1.0));
    float d = hash21(i + vec2(1.0, 1.0));
    return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

float fbm3(vec2 p) {
    float v = 0.0;
    float amp = 0.5;
    for (int i = 0; i < 3; i++) {
        v += amp * noise2(p);
        p = p * 2.04 + vec2(5.3, 11.1);
        amp *= 0.5;
    }
    return v;
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_world_norm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
    vec2 w_xz = mod(v_world_pos.xz, 256.0);

    // Dual-angle anti-tiled asphalt aggregate + weathered tar patches
    vec2 rot_xz = vec2(w_xz.x * 0.891 - w_xz.y * 0.454, w_xz.x * 0.454 + w_xz.y * 0.891);
    float macro = fbm3(w_xz * 0.045);
    float agg_a = noise2(w_xz * 3.8);
    float agg_b = noise2(rot_xz * 6.4);
    float aggregate = mix(agg_a, agg_b, 0.48);
    float patch_cell = hash21(floor(w_xz / 14.0));
    float tar_patch = smoothstep(0.68, 0.82, patch_cell) * smoothstep(0.35, 0.65, macro);

    vec3 col = mix(asphalt_color, asphalt_dark, tar_patch * 0.42 + (1.0 - macro) * 0.22);
    col *= 0.86 + 0.28 * aggregate;

    // Twin wheel-track wear & subtle tire polish along UV.x across carriageway
    float across = abs(UV.x - 0.5) * 2.0;
    float track_inner = exp(-pow((across - 0.28) / 0.14, 2.0));
    float track_outer = exp(-pow((across - 0.64) / 0.14, 2.0));
    float wheel_track = clamp((track_inner + track_outer) * track_strength, 0.0, 1.0);
    col *= mix(1.0, 0.72, wheel_track * 0.45);

    // Kerbside dirt & moss ingress along road edges
    float edge_band = smoothstep(0.68, 0.98, across);
    float edge_noise = fbm3(w_xz * 0.24);
    float edge_mask = edge_band * edge_dirt_strength * smoothstep(0.28, 0.78, edge_noise);
    vec3 kerb_col = mix(kerb_dirt_color, kerb_moss_color, smoothstep(0.45, 0.78, macro));
    col = mix(col, kerb_col * (0.85 + 0.30 * aggregate), edge_mask);

    // Rain-wet darkening, rutted puddles & animated raindrop sheen
    float puddle_noise = fbm3(w_xz * 0.09 + vec2(4.2, 8.7));
    float puddle = wetness * smoothstep(0.36, 0.72, puddle_noise + wheel_track * 0.28);
    float rain_shimmer = sin(sim_time * 11.0 + aggregate * 22.0) * 0.018 * puddle;
    col *= mix(1.0, 0.48, wetness * (0.55 + 0.35 * puddle));

    // Winter snow dust (accumulates along kerbs/center, partially cleared in wheel ruts)
    float snow_mask = clamp(snow_amount * (0.45 + 0.55 * edge_band) * (1.0 - wheel_track * 0.55) * smoothstep(0.22, 0.75, snow_amount + edge_noise * 0.35), 0.0, 1.0);
    col = mix(col, snow_color * (0.94 + 0.08 * aggregate), snow_mask);
    col *= mix(1.0, 0.90, night_intensity * 0.25);

    float dry_rough = mix(0.84, 0.56, wheel_track * 0.65);
    float wet_rough = mix(0.28, 0.06, puddle);
    ALBEDO = col;
    ROUGHNESS = clamp(mix(mix(dry_rough, wet_rough, wetness), 0.46, snow_mask) + rain_shimmer, 0.05, 0.96);
    SPECULAR = mix(mix(0.32, 0.86, puddle), 0.36, snow_mask);
}
