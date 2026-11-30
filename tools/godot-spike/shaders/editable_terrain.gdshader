shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform float rain_wetness : hint_range(0.0, 1.0) = 0.0;

varying vec3 v_wpos;
varying vec3 v_wnorm;
varying vec4 v_mask;

float h21(vec2 p) {
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}

float n2(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(h21(i), h21(i + vec2(1.0, 0.0)), f.x),
               mix(h21(i + vec2(0.0, 1.0)), h21(i + vec2(1.0, 1.0)), f.x), f.y);
}

float tri(vec3 p, vec3 n, float s) {
    vec3 w = pow(abs(n), vec3(4.0));
    w /= max(w.x + w.y + w.z, 0.001);
    return n2(p.yz * s) * w.x + n2(p.xz * s) * w.y + n2(p.xy * s) * w.z;
}

void vertex() {
    v_wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_wnorm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
    v_mask = COLOR;
}

void fragment() {
    float macro = n2(v_wpos.xz * 0.035);
    float mid = tri(v_wpos, v_wnorm, 0.45);
    float fine = tri(v_wpos, v_wnorm, 2.8);
    float gravel = tri(v_wpos, v_wnorm, 7.5);

    vec3 grass = mix(vec3(0.19, 0.27, 0.14), vec3(0.27, 0.33, 0.17), macro) * (0.88 + 0.22 * mid);
    vec3 loam = mix(vec3(0.16, 0.11, 0.075), vec3(0.10, 0.07, 0.048), v_mask.a) * (0.82 + 0.34 * fine);
    vec3 berm = mix(vec3(0.32, 0.25, 0.17), vec3(0.42, 0.36, 0.27), smoothstep(0.45, 0.85, gravel)) * (0.86 + 0.26 * mid);

    float strata = sin(v_wpos.y * 10.5 + mid * 3.6) * 0.5 + 0.5;
    vec3 wall_col = mix(vec3(0.33, 0.20, 0.12), vec3(0.24, 0.23, 0.22), smoothstep(0.35, 0.72, strata)) * (0.80 + 0.36 * fine);

    float disturbed = clamp(v_mask.b, 0.0, 1.0);
    float cut_w = clamp(v_mask.r, 0.0, 1.0);
    float berm_w = clamp(v_mask.g, 0.0, 1.0);
    float steep_wall = smoothstep(0.75, 0.52, v_wnorm.y) * max(cut_w, disturbed * 0.75);

    vec3 col = mix(grass, loam * 1.25, disturbed * 0.72);
    col = mix(col, loam, cut_w);
    col = mix(col, berm, berm_w);
    col = mix(col, wall_col, clamp(steep_wall, 0.0, 1.0));

    float damp_pool = clamp(rain_wetness * (0.55 + 0.45 * cut_w + 0.25 * (1.0 - macro)), 0.0, 1.0);
    col *= mix(1.0, 0.54, rain_wetness * (0.55 + 0.35 * cut_w));

    float base_rough = mix(mix(0.90, 0.82, berm_w), 0.76, steep_wall);
    ALBEDO = col;
    ROUGHNESS = mix(base_rough, 0.16, damp_pool);
    SPECULAR = mix(0.22, 0.66, damp_pool);
}
