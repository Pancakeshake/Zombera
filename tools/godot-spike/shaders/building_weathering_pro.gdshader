// building_weathering_pro.gdshader — Native Godot 4.7.2 Forward+ urban facade weathering shader.
// World-wrapped facade micro-grain, ground-contact moisture/dirt skirt (MicroSplat_TerrainObjectBlend
// inspired), vertical rain streak darkening, roof/ledge snow, and night warm interior window glow.

shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D albedo_tex : source_color, hint_default_white, filter_linear_mipmap, repeat_enable;
uniform bool use_albedo_tex = false;

uniform vec3 facade_tint : source_color = vec3(0.68, 0.64, 0.58);
uniform vec3 grime_color : source_color = vec3(0.18, 0.16, 0.13);
uniform vec3 snow_color : source_color = vec3(0.87, 0.90, 0.94);
uniform vec3 window_glow_color : source_color = vec3(1.0, 0.74, 0.38);

uniform float ground_y = 0.0;
uniform float skirt_height : hint_range(0.2, 4.0) = 1.65;
uniform float window_glow_mask : hint_range(0.0, 1.0) = 0.0;
uniform float wetness : hint_range(0.0, 1.0) = 0.0;
uniform float snow_amount : hint_range(0.0, 1.0) = 0.0;
uniform float night_intensity : hint_range(0.0, 1.0) = 0.0;
uniform vec2 wind_dir = vec2(0.8, 0.6);
uniform float sim_time = 0.0;

varying vec3 v_world_pos;
varying vec3 v_world_norm;
varying vec4 v_vert_col;

float hash21(vec2 p) {
    vec2 q = fract(p * vec2(127.1, 311.7));
    q += dot(q, q + 41.3);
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

float fbm2(vec2 p) {
    return noise2(p) * 0.65 + noise2(p * 2.13 + vec2(9.2, 4.7)) * 0.35;
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_world_norm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
    v_vert_col = COLOR;
}

void fragment() {
    vec3 w_p = mod(v_world_pos, 256.0);
    vec3 wn = abs(v_world_norm);
    vec2 wall_uv = wn.x > wn.z ? w_p.zy : w_p.xy;

    // World-wrapped facade micro-grain & weathered stucco/masonry variation
    float macro_grain = fbm2(wall_uv * 0.22);
    float micro_grain = noise2(wall_uv * 2.8);
    vec3 base_col = facade_tint * v_vert_col.rgb;
    if (use_albedo_tex) {
        base_col *= texture(albedo_tex, UV).rgb;
    }
    vec3 col = base_col * (0.86 + 0.24 * macro_grain) * (0.94 + 0.12 * micro_grain);

    // Ground-contact moisture & dirt splash skirt (MicroSplat_TerrainObjectBlend inspired)
    float h_above_ground = max(0.0, v_world_pos.y - ground_y);
    float skirt = (1.0 - smoothstep(0.0, skirt_height, h_above_ground)) * (1.0 - smoothstep(0.5, 0.9, v_world_norm.y));
    float skirt_noise = fbm2(vec2(wall_uv.x * 0.55, w_p.y * 1.1));
    float grime_mask = clamp(skirt * (0.55 + 0.45 * skirt_noise) * (1.0 + wetness * 0.45), 0.0, 0.85);
    col = mix(col, grime_color * (0.82 + 0.32 * micro_grain), grime_mask);

    // Vertical rain-streak darkening on exterior walls when wet
    float wall_mask = 1.0 - smoothstep(0.35, 0.72, abs(v_world_norm.y));
    float streak_n = fbm2(vec2(wall_uv.x * 1.9, wall_uv.y * 0.22 - sim_time * 0.08 * wetness));
    float rain_streaks = wetness * wall_mask * smoothstep(0.42, 0.78, streak_n);
    col *= mix(1.0, 0.62, wetness * 0.38 + rain_streaks * 0.35);

    // Roof & window-ledge snow accumulation on upward-facing normals
    float roof_mask = smoothstep(0.55, 0.85, v_world_norm.y);
    float snow_mask = clamp(snow_amount * roof_mask * smoothstep(0.25, 0.75, snow_amount + macro_grain * 0.35), 0.0, 1.0);
    col = mix(col, snow_color * (0.94 + 0.08 * micro_grain), snow_mask);

    // Warm night interior window glow (driven by window_glow_mask or vertex alpha channel)
    float win_factor = max(window_glow_mask, 1.0 - v_vert_col.a);
    float flicker = 0.92 + 0.08 * sin(sim_time * 2.2 + hash21(floor(w_p.xz * 0.25)) * 12.0);
    vec3 emission = window_glow_color * (night_intensity * win_factor * 1.45 * flicker);

    ALBEDO = col;
    EMISSION = emission;
    ROUGHNESS = clamp(mix(mix(0.84, 0.32, wetness * 0.65 + rain_streaks * 0.45), 0.45, snow_mask), 0.14, 0.95);
    SPECULAR = mix(0.26, 0.64, wetness * 0.5 + rain_streaks * 0.5);
}
