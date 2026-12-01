// microsplat_terrain_pro.gdshader — Native Godot 4.7.2 Forward+ MicroSplat-grade terrain shader.
// Features: dual-octave stochastic anti-tiling, sharp height-blend splatting (grass/soil/sand/rock/gravel),
// steep-cliff triplanar projection, dynamic rain puddles/wetness, winter snow accumulation, and G8 cutouts.
// All world XZ coords are wrapped via mod(..., 256.0) for zero float32 precision drift at 12+ km worlds.

shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D albedo_tex : source_color, hint_default_white, filter_linear_mipmap, repeat_enable;
uniform bool use_albedo_tex = false;

uniform vec3 grass_color_a : source_color = vec3(0.18, 0.27, 0.13);
uniform vec3 grass_color_b : source_color = vec3(0.28, 0.34, 0.16);
uniform vec3 soil_color : source_color = vec3(0.29, 0.22, 0.15);
uniform vec3 sand_color : source_color = vec3(0.49, 0.44, 0.32);
uniform vec3 rock_color : source_color = vec3(0.33, 0.33, 0.36);
uniform vec3 gravel_color : source_color = vec3(0.38, 0.35, 0.30);
uniform vec3 snow_color : source_color = vec3(0.86, 0.90, 0.94);

uniform float wetness : hint_range(0.0, 1.0) = 0.0;
uniform float snow_amount : hint_range(0.0, 1.0) = 0.0;
uniform float night_intensity : hint_range(0.0, 1.0) = 0.0;
uniform vec2 wind_dir = vec2(0.8, 0.6);
uniform float sim_time = 0.0;

uniform vec4 editable_chunk_rects[8];
uniform int editable_chunk_count = 0;

varying vec3 v_world_pos;
varying vec3 v_world_norm;

float hash21(vec2 p) {
    vec2 q = fract(p * vec2(123.34, 456.21));
    q += dot(q, q + 45.32);
    return fract(q.x * q.y);
}

vec2 hash22(vec2 p) {
    float n = hash21(p);
    return vec2(n, hash21(p + vec2(17.13, 31.71)));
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
        p = p * 2.03 + vec2(7.1, 13.7);
        amp *= 0.5;
    }
    return v;
}

// MicroSplat-style dual-octave stochastic anti-tiling using rotated Voronoi cell offsets.
float stochastic_detail(vec2 uv) {
    vec2 cell = floor(uv);
    vec2 local = fract(uv);
    float acc = 0.0;
    float wsum = 0.0;
    for (int oy = 0; oy <= 1; oy++) {
        for (int ox = 0; ox <= 1; ox++) {
            vec2 nb = cell + vec2(float(ox), float(oy));
            vec2 rnd = hash22(nb);
            float ang = rnd.x * 6.2831853;
            float ca = cos(ang);
            float sa = sin(ang);
            vec2 d = local - vec2(float(ox), float(oy));
            vec2 rot_uv = vec2(d.x * ca - d.y * sa, d.x * sa + d.y * ca) + rnd * 3.7;
            float w = max(0.0, 1.0 - length(d));
            w = w * w;
            acc += w * (0.62 * noise2(rot_uv * 2.8) + 0.38 * noise2(rot_uv * 7.4));
            wsum += w;
        }
    }
    return acc / max(wsum, 0.0001);
}

// Steep-cliff triplanar projection (eliminates vertical stretch on escarpments).
float triplanar_rock(vec3 wp_wrapped, vec3 wn) {
    vec3 w = pow(abs(wn), vec3(4.0));
    w /= max(w.x + w.y + w.z, 0.001);
    float sx = fbm3(wp_wrapped.yz * 0.28) * 0.65 + noise2(wp_wrapped.yz * 1.45) * 0.35;
    float sy = fbm3(wp_wrapped.xz * 0.28) * 0.65 + noise2(wp_wrapped.xz * 1.45) * 0.35;
    float sz = fbm3(wp_wrapped.xy * 0.28) * 0.65 + noise2(wp_wrapped.xy * 1.45) * 0.35;
    return sx * w.x + sy * w.y + sz * w.z;
}

// MicroSplat sharp crevice height-blend across 4 material weights + per-layer height fields.
vec4 height_blend4(vec4 weights, vec4 heights, float contrast) {
    vec4 h = heights + weights;
    float max_h = max(max(h.x, h.y), max(h.z, h.w)) - contrast;
    vec4 b = max(h - vec4(max_h), vec4(0.0));
    return b / max(b.x + b.y + b.z + b.w, 0.0001);
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_world_norm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
    for (int i = 0; i < editable_chunk_count; i++) {
        vec4 r = editable_chunk_rects[i];
        if (v_world_pos.x >= r.x && v_world_pos.x <= r.z && v_world_pos.z >= r.y && v_world_pos.z <= r.w) {
            discard;
        }
    }

    vec2 w_xz = mod(v_world_pos.xz, 256.0);
    vec3 w_p = mod(v_world_pos, 256.0);

    float macro = fbm3(w_xz * 0.022);
    float mid = fbm3(w_xz * 0.12);
    float stoch = stochastic_detail(w_xz * 0.35);
    float rock_tri = triplanar_rock(w_p, v_world_norm);

    float slope = 1.0 - clamp(v_world_norm.y, 0.0, 1.0);
    float rock_w = smoothstep(0.16, 0.38, slope + (mid - 0.5) * 0.10);
    float soil_w = smoothstep(0.04, 0.20, slope) * (1.0 - rock_w * 0.8);
    float sand_w = (1.0 - smoothstep(-1.0, 2.8, v_world_pos.y)) * (1.0 - rock_w * 0.85);
    float grass_w = max(0.05, 1.0 - clamp(rock_w + soil_w * 0.7 + sand_w * 0.85, 0.0, 0.95));

    vec4 heights = vec4(
        0.45 + 0.45 * stoch,
        0.35 + 0.50 * mid,
        0.30 + 0.40 * stoch,
        0.52 + 0.48 * rock_tri
    );
    vec4 splat = height_blend4(vec4(grass_w, soil_w, sand_w, rock_w), heights, 0.14);

    vec3 grass_col = mix(grass_color_a, grass_color_b, macro) * (0.84 + 0.32 * stoch);
    vec3 soil_col = mix(soil_color, gravel_color, smoothstep(0.55, 0.85, stoch)) * (0.85 + 0.30 * mid);
    vec3 sand_col = sand_color * (0.88 + 0.24 * stoch);
    vec3 rock_col = rock_color * (0.74 + 0.46 * rock_tri);

    vec3 col = grass_col * splat.x + soil_col * splat.y + sand_col * splat.z + rock_col * splat.w;
    if (use_albedo_tex) {
        vec3 tex_col = texture(albedo_tex, fract(w_xz * 0.125)).rgb;
        col = mix(col, col * tex_col * 1.45, 0.42);
    }

    // Dynamic rain wetness darkening & flat-terrain puddle mirrors with micro-ripple shimmer
    float flat_mask = smoothstep(0.28, 0.04, slope);
    float puddle_noise = fbm3(w_xz * 0.075 + vec2(3.1, 9.4));
    float puddle = wetness * flat_mask * smoothstep(0.42, 0.72, puddle_noise + (1.0 - heights.x) * 0.25);
    float rain_ripple = sin(sim_time * 9.0 + stoch * 18.0) * 0.015 * puddle;
    col *= mix(1.0, 0.56, wetness * (0.55 + 0.35 * puddle));

    // Winter snow accumulation settling into upward crevices, shedding off sheer rock
    float up_mask = smoothstep(0.58, 0.88, v_world_norm.y);
    float snow_mask = clamp(snow_amount * up_mask * smoothstep(0.25, 0.78, snow_amount + (1.0 - stoch) * 0.38), 0.0, 1.0);
    col = mix(col, snow_color * (0.94 + 0.10 * stoch), snow_mask);
    col *= mix(1.0, 0.92, night_intensity * 0.25);

    float base_rough = mix(mix(0.88, 0.70, splat.w), 0.44, snow_mask);
    ALBEDO = col;
    ROUGHNESS = clamp(mix(base_rough, 0.08, puddle * (1.0 - snow_mask)) + rain_ripple, 0.05, 0.96);
    SPECULAR = mix(mix(0.24, 0.38, snow_mask), 0.78, puddle * (1.0 - snow_mask));
}
