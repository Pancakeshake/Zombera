shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, specular_disabled;

varying vec2 ground_xz;
varying vec4 batch_color;

float hash_cell(vec2 cell) {
    vec3 p = fract(cell.xyx * vec3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yzx + 33.33);
    return fract((p.x + p.y) * p.z);
}

float ground_noise(vec2 point) {
    vec2 cell = floor(point);
    vec2 f = fract(point);
    vec2 u = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash_cell(cell), hash_cell(cell + vec2(1.0, 0.0)), u.x),
               mix(hash_cell(cell + vec2(0.0, 1.0)), hash_cell(cell + vec2(1.0)), u.x), u.y);
}

void vertex() {
    ground_xz = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
    batch_color = COLOR;
}

void fragment() {
    vec2 p = UV * 2.0 - 1.0;
    float clump = ground_noise(ground_xz * 1.3);
    float grain = ground_noise(ground_xz * 5.7 + vec2(13.0, 37.0));
    float radius = length(p * vec2(1.06, 1.0)) + (clump - 0.5) * 0.55 + (grain - 0.5) * 0.19;
    float deposit = 1.0 - smoothstep(0.38, 0.96, radius);
    deposit *= 1.0 - smoothstep(0.85, 1.0, max(abs(p.x), abs(p.y)));

    ROUGHNESS = 1.0;
    ALBEDO = batch_color.rgb * mix(0.75, 2.3, grain);
    ALPHA = deposit * batch_color.a * mix(0.4, 1.0, clump);
    // The smaller copper-colored instance carries the live embers as the ground cools.
    if (batch_color.r > 0.12) {
        float field = ground_noise(ground_xz * vec2(3.8, 5.3) + vec2(clump, grain) * 1.4);
        float aa = max(fwidth(field), 0.001);
        float seam = 1.0 - smoothstep(0.018, 0.018 + aa, abs(field - 0.51));
        seam *= 0.045 / (0.045 + aa);
        // The pool sends remaining core glow in alpha. Cooler fractures retain isolated red pockets.
        float heat = smoothstep(0.05, 0.70, batch_color.a);
        float hot = smoothstep(mix(0.63, 0.36, heat), mix(0.84, 0.74, heat), grain);
        ALBEDO = vec3(0.0);
        vec3 radiance = batch_color.rgb * mix(vec3(0.82, 0.30, 0.12), vec3(1.0), heat);
        EMISSION = radiance * mix(0.8, 2.6, hot);
        ALPHA = deposit * batch_color.a * hot * seam;
    }
}
