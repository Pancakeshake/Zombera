shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform vec3 grass_a : source_color = vec3(0.19, 0.27, 0.14);
uniform vec3 grass_b : source_color = vec3(0.27, 0.33, 0.17);
uniform vec3 loam_top : source_color = vec3(0.20, 0.14, 0.09);
uniform vec3 loam_deep : source_color = vec3(0.11, 0.075, 0.05);
uniform vec3 clay_band : source_color = vec3(0.39, 0.23, 0.13);
uniform vec3 rock_band : source_color = vec3(0.24, 0.23, 0.22);
uniform vec3 berm_earth : source_color = vec3(0.31, 0.24, 0.16);
uniform vec3 berm_gravel : source_color = vec3(0.42, 0.37, 0.29);
uniform float rain_wetness : hint_range(0.0, 1.0) = 0.0;
uniform vec4 hole_rects[4];
uniform int hole_count = 0;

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
    for (int i = 0; i < hole_count; i++) {
        vec4 hr = hole_rects[i];
        if (v_wpos.x >= hr.x && v_wpos.x <= hr.z && v_wpos.z >= hr.y && v_wpos.z <= hr.w) discard;
    }

    float macro = n2(v_wpos.xz * 0.018);
    float mid = tri(v_wpos, v_wnorm, 0.55);
    float fine = tri(v_wpos, v_wnorm, 3.2);
    float gravel = tri(v_wpos, v_wnorm, 8.5);

    vec3 grass = mix(grass_a, grass_b, macro) * (0.88 + 0.24 * mid);
    vec3 loam = mix(loam_top, loam_deep, v_mask.a) * (0.76 + 0.42 * fine);
    vec3 berm = mix(berm_earth, berm_gravel, smoothstep(0.42, 0.82, gravel)) * (0.82 + 0.30 * mid);
    float strata = sin(v_wpos.y * 12.0 + mid * 4.0) * 0.5 + 0.5;
    vec3 wall = mix(clay_band, rock_band, smoothstep(0.32, 0.72, strata)) * (0.76 + 0.40 * fine);

    float disturbed = clamp(v_mask.b, 0.0, 1.0);
    float cut_w = clamp(v_mask.r, 0.0, 1.0);
    float berm_w = clamp(v_mask.g, 0.0, 1.0);
    float steep_wall = smoothstep(0.84, 0.58, v_wnorm.y) * max(cut_w, disturbed * 0.8);

    vec3 col = mix(grass, loam_top * (0.85 + 0.3 * fine), disturbed * 0.78);
    col = mix(col, loam, cut_w);
    col = mix(col, berm, berm_w);
    col = mix(col, wall, clamp(steep_wall, 0.0, 1.0));

    float damp = clamp(rain_wetness * (0.55 + 0.45 * cut_w + 0.25 * (1.0 - macro)), 0.0, 1.0);
    col *= mix(1.0, 0.54, rain_wetness * (0.55 + 0.35 * cut_w));
    ALBEDO = col;
    ROUGHNESS = mix(mix(mix(0.90, 0.82, berm_w), 0.74, steep_wall), 0.16, damp);
    SPECULAR = mix(0.22, 0.66, damp);
}
