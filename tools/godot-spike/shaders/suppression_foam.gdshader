shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, diffuse_burley, specular_schlick_ggx;
#include "rain_film.gdshaderinc"
#include "water_wave_field.gdshaderinc"
varying flat vec2 seed_age;
void vertex() { seed_age = INSTANCE_CUSTOM.rg; }
void fragment() {
    vec2 p = UV * 2.0 - 1.0;
    float age = seed_age.y;
    float charge = smoothstep(-0.015, 0.085, age);
    p *= mix(1.7, 1.0, charge);
    p.x *= 1.05 + p.y * 0.18;
    vec2 q = p + vec2(4.13, 9.71) * seed_age.x;
    float swash = wave_noise(q * 4.2).x;
    float clumps = wave_noise(q * 12.5 + swash).x;
    float detail = wave_noise(q * 47.0).x;
    float margin = 0.72 - length(p * vec2(1.03, 0.92)) + (swash - 0.5) * 0.64 + (clumps - 0.5) * 0.21;
    float bubbly = margin + (detail - 0.5) * 0.11 - 0.23 * smoothstep(0.42, 1.0, age);
    float foam = smoothstep(-0.025, 0.080, bubbly);
    float bubbles = smoothstep(0.24, 0.69, clumps * 0.61 + detail * 0.39);
    float holes = 1.0 - smoothstep(0.18, 0.43, clumps * 0.75 + detail * 0.25);
    float rim = smoothstep(-0.14, -0.048, bubbly) * (1.0 - smoothstep(-0.044, 0.065, bubbly));
    float interior = foam * (1.0 - 0.90 * holes);
    vec3 aerated = mix(vec3(0.145, 0.145, 0.128), vec3(0.385, 0.369, 0.331), bubbles);
    ALBEDO = mix(aerated, vec3(0.108, 0.115, 0.104), rim);
    ROUGHNESS = mix(0.73 + 0.15 * bubbles, 0.36, rim);
    SPECULAR = mix(0.24, 0.42, rim);
    // Differentiate the deposited foam height in metres so light follows each clump and its thin wet rim.
    float pixel = max(fwidth(q.x), fwidth(q.y));
    float resolved = 1.0 - smoothstep(0.009, 0.034, pixel);
    float height = (0.018 * clumps + 0.003 * detail * resolved) * interior + 0.0015 * rim;
    vec3 dx = dFdx(VERTEX), dy = dFdy(VERTEX);
    vec3 along_x = cross(dy, NORMAL), along_y = cross(NORMAL, dx);
    float area = dot(dx, along_x);
    vec3 grad = (dFdx(height) * along_x + dFdy(height) * along_y) * sign(area);
    NORMAL = normalize(max(abs(area), 0.00000001) * NORMAL - grad);
    ALPHA = min(0.84, interior * (0.38 + 0.43 * bubbles) + rim * 0.24) * (1.0 - smoothstep(0.58, 1.0, age));
}
