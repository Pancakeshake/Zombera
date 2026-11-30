shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform vec3 grass_a : source_color = vec3(0.19, 0.27, 0.14);
uniform vec3 grass_b : source_color = vec3(0.27, 0.33, 0.17);
uniform vec3 loam_top : source_color = vec3(0.21, 0.15, 0.10);
uniform vec3 loam_deep : source_color = vec3(0.12, 0.085, 0.055);
uniform vec3 subsoil_clay : source_color = vec3(0.28, 0.19, 0.12);
uniform vec3 pebble_rock : source_color = vec3(0.25, 0.24, 0.22);
uniform vec3 berm_earth : source_color = vec3(0.29, 0.23, 0.16);
uniform vec3 berm_gravel : source_color = vec3(0.37, 0.32, 0.25);
uniform float rain_wetness : hint_range(0.0, 1.0) = 0.0;
uniform vec4 hole_rects[4];
uniform int hole_count = 0;

varying vec3 v_wpos;
varying vec3 v_wnorm;
varying vec4 v_mask;

float h21(vec2 p) { p = fract(p * vec2(123.34, 456.21)); p += dot(p, p + 45.32); return fract(p.x * p.y); }

float n2(vec2 p) {
    vec2 i = floor(p); vec2 f = fract(p); f = f * f * (3.0 - 2.0 * f);
    return mix(mix(h21(i), h21(i + vec2(1.0, 0.0)), f.x),
               mix(h21(i + vec2(0.0, 1.0)), h21(i + vec2(1.0, 1.0)), f.x), f.y);
}

float tri(vec3 p, vec3 n, float s) {
    vec3 w = pow(abs(n), vec3(4.0)); w /= max(w.x + w.y + w.z, 0.001);
    return n2(p.yz * s) * w.x + n2(p.xz * s) * w.y + n2(p.xy * s) * w.z;
}

float tri_fbm(vec3 p, vec3 n) { return tri(p, n, 0.48) * 0.52 + tri(p, n, 1.45) * 0.30 + tri(p, n, 4.2) * 0.18; }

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
    float soil_fbm = tri_fbm(v_wpos, v_wnorm);
    float fine = tri(v_wpos, v_wnorm, 3.6);
    float pebbles = tri(v_wpos, v_wnorm, 9.2);
    float root_speck = smoothstep(0.76, 0.94, tri(v_wpos, v_wnorm, 6.4));

    // Organic low-contrast soil horizon (<= 11% modulation, noise-broken, zero periodic stripes).
    float strata_mod = 0.94 + 0.11 * n2(vec2(v_wpos.y * 1.1 + soil_fbm * 1.8, dot(v_wpos.xz, vec2(0.17, 0.13))));

    vec3 grass = mix(grass_a, grass_b, macro) * (0.88 + 0.22 * soil_fbm);
    vec3 loam = mix(loam_top, loam_deep, v_mask.a) * (0.84 + 0.28 * fine) * strata_mod;
    vec3 berm = mix(berm_earth, berm_gravel, smoothstep(0.45, 0.84, pebbles)) * (0.85 + 0.26 * soil_fbm);
    vec3 cut_wall = mix(mix(subsoil_clay, pebble_rock, smoothstep(0.46, 0.82, pebbles) * 0.65), loam_deep, root_speck * 0.45);
    cut_wall *= (0.86 + 0.24 * soil_fbm) * strata_mod;

    float disturbed = clamp(v_mask.b, 0.0, 1.0);
    float cut_w = clamp(v_mask.r, 0.0, 1.0);
    float berm_w = clamp(v_mask.g, 0.0, 1.0);
    float steep_wall = smoothstep(0.84, 0.56, v_wnorm.y) * max(cut_w, disturbed * 0.72);

    vec3 col = mix(grass, loam_top * (0.88 + 0.24 * fine), disturbed * 0.76);
    col = mix(col, loam, cut_w);
    col = mix(col, berm, berm_w);
    col = mix(col, cut_wall, clamp(steep_wall, 0.0, 1.0));

    float damp = clamp(rain_wetness * (0.55 + 0.45 * cut_w + 0.25 * (1.0 - macro)), 0.0, 1.0);
    col *= mix(1.0, 0.56, rain_wetness * (0.55 + 0.35 * cut_w));
    ALBEDO = col;
    ROUGHNESS = mix(mix(mix(0.91, 0.84, berm_w), 0.78, steep_wall), 0.16, damp);
    SPECULAR = mix(0.20, 0.64, damp);
}
