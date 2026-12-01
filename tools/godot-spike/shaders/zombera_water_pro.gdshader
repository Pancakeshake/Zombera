// zombera_water_pro.gdshader — Native Godot 4.7.2 Forward+ port of Unity ZomberaWater.shader.
// Dual-scroll animated wave normals, Schlick Fresnel sky reflection, shallow-to-deep turquoise/abyssal
// absorption, animated shoreline foam, and expanding raindrop & boat wake ripples. Wrapped world XZ.

shader_type spatial;
render_mode blend_mix, depth_draw_always, cull_back, specular_schlick_ggx;

uniform vec3 shallow_color : source_color = vec3(0.16, 0.85, 0.70);
uniform vec3 deep_color : source_color = vec3(0.01, 0.13, 0.30);
uniform vec3 foam_color : source_color = vec3(0.92, 0.96, 0.98);
uniform vec3 sky_reflect_color : source_color = vec3(0.42, 0.56, 0.70);

uniform float depth_fade_m : hint_range(1.0, 120.0) = 28.0;
uniform float fresnel_power : hint_range(1.0, 8.0) = 5.0;
uniform float foam_strength : hint_range(0.0, 2.0) = 0.48;
uniform float wave_strength : hint_range(0.0, 2.0) = 0.65;
uniform float shore_depth_m : hint_range(0.0, 40.0) = 6.0;

uniform float wetness : hint_range(0.0, 1.0) = 0.0;
uniform float snow_amount : hint_range(0.0, 1.0) = 0.0;
uniform float night_intensity : hint_range(0.0, 1.0) = 0.0;
uniform vec2 wind_dir = vec2(0.8, 0.6);
uniform float sim_time = 0.0;

uniform vec3 ripple_center = vec3(0.0, 0.0, 0.0);
uniform float ripple_age = 99.0;

varying vec3 v_world_pos;

float hash21(vec2 p) {
    vec2 q = fract(p * vec2(127.1, 311.7));
    q += dot(q, q + 37.2);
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

float wave_height(vec2 xz, vec2 wdir, float t) {
    vec2 d1 = normalize(wdir + vec2(0.001, 0.0));
    vec2 d2 = vec2(-d1.y, d1.x);
    float w1 = noise2(xz * 0.22 + d1 * t * 0.75);
    float w2 = noise2(xz * 0.41 - d2 * t * 0.55 + vec2(11.3, 4.7));
    float w3 = noise2(xz * 0.92 + (d1 + d2) * t * 0.95);
    return (w1 * 0.52 + w2 * 0.33 + w3 * 0.15) - 0.5;
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    vec2 w_xz = mod(v_world_pos.xz, 256.0);
    float disp = wave_height(w_xz, wind_dir, sim_time) * 0.18 * wave_strength;
    VERTEX.y += disp;
}

void fragment() {
    vec2 w_xz = mod(v_world_pos.xz, 256.0);

    // Analytic dual-scroll wave normal perturbation
    float eps = 0.22;
    float h0 = wave_height(w_xz, wind_dir, sim_time);
    float hx = wave_height(w_xz + vec2(eps, 0.0), wind_dir, sim_time);
    float hz = wave_height(w_xz + vec2(0.0, eps), wind_dir, sim_time);

    // Expanding raindrop micro-ripples (when wetness > 0) + boat/player expanding wake ring
    float rain_ring = 0.0;
    if (wetness > 0.02) {
        vec2 cell = floor(w_xz * 1.4);
        vec2 lf = fract(w_xz * 1.4) - 0.5;
        float phase = fract(sim_time * 1.8 + hash21(cell));
        float dist = length(lf);
        rain_ring = sin((dist - phase * 0.48) * 38.0) * exp(-dist * 7.5) * (1.0 - phase) * wetness * 0.35;
    }

    float boat_ring = 0.0;
    if (ripple_age < 4.5) {
        float rd = length(v_world_pos.xz - ripple_center.xz);
        float radius = 0.8 + ripple_age * 3.4;
        boat_ring = sin((rd - radius) * 5.2) * exp(-abs(rd - radius) * 1.1) * max(0.0, 1.0 - ripple_age / 4.5);
    }

    vec3 wave_n = normalize(vec3((h0 - hx) * wave_strength * 2.2 + rain_ring + boat_ring * 0.45, 1.0, (h0 - hz) * wave_strength * 2.2 + rain_ring + boat_ring * 0.45));
    NORMAL = normalize(mix(NORMAL, (VIEW_MATRIX * vec4(wave_n, 0.0)).xyz, 0.72));

    // Shallow-to-deep exponential absorption + Schlick Fresnel sky reflection
    float depth_t = 1.0 - exp(-max(0.2, shore_depth_m + h0 * 2.5) / max(1.0, depth_fade_m));
    vec3 water_col = mix(shallow_color, deep_color, clamp(depth_t, 0.0, 1.0));
    float ndotv = clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0);
    float fresnel = pow(1.0 - ndotv, fresnel_power);
    vec3 sky_col = sky_reflect_color * mix(1.0, 0.24, night_intensity);
    vec3 col = mix(water_col, sky_col, clamp(fresnel * 0.72, 0.0, 0.85));

    // Animated shoreline & crest foam + wake foam highlights
    float shore_mask = 1.0 - smoothstep(0.0, 3.2, shore_depth_m);
    float foam_pat = smoothstep(0.18, 0.52, h0 + 0.5 + sin(sim_time * 2.4 + shore_depth_m * 1.6) * 0.14);
    float crest_foam = smoothstep(0.28, 0.46, h0) * 0.35 + abs(boat_ring) * 0.45;
    float foam = clamp((shore_mask * foam_pat + crest_foam) * foam_strength, 0.0, 1.0);
    col = mix(col, foam_color * mix(1.0, 0.45, night_intensity), foam);

    // Rain dulls water mirror roughness (matching Unity _RainRoughness)
    ALBEDO = col;
    ALPHA = clamp(mix(0.76, 0.96, depth_t) + foam * 0.25 + fresnel * 0.18, 0.65, 0.98);
    ROUGHNESS = clamp(mix(0.06, 0.34, wetness) + foam * 0.42 + snow_amount * 0.08, 0.05, 0.85);
    SPECULAR = mix(0.88, 0.48, wetness * 0.5 + foam * 0.5);
}
