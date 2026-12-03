shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, diffuse_burley, specular_schlick_ggx;

#include "rain_film.gdshaderinc"
#include "water_wave_field.gdshaderinc"

varying flat vec3 phase;
uniform vec3 crest_color : source_color = vec3(0.69, 0.78, 0.75);
uniform vec3 trough_color : source_color = vec3(0.18, 0.31, 0.33);

float front_radius(float age) {
    return 0.18 + 0.73 * (1.0 - pow(1.0 - age, 1.5));
}

float lobes(vec2 p, float seed) {
    float a = atan(p.y, p.x + 0.00001) + seed * TAU;
    return sin(a * 5.0 + seed * 1.9) * 0.54 + sin(a * 9.0) * 0.30 + cos(a * 3.0) * 0.16;
}

void vertex() {
    phase = INSTANCE_CUSTOM.rgb;
    vec2 p = UV * 2.0 - 1.0;
    vec2 world_xz = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
    float wave = (wave_field(world_xz, TIME).x - 0.9) * mix(WAVE_AMPLITUDE, INLAND_WAVE_AMPLITUDE, INSTANCE_CUSTOM.a);
    float lobe = lobes(p, phase.x);
    float edge = length(p) - front_radius(phase.y) - lobe * 0.035;
    float lift = exp2(-145.0 * edge * edge) * (0.025 + 0.044 * phase.z);
    VERTEX.y += wave + lift * max(lobe + 0.42, 0.0) * (1.0 - smoothstep(0.0, 0.38, phase.y));
}

void fragment() {
    vec2 p = UV * 2.0 - 1.0;
    float age = phase.y;
    float lobe = lobes(p, phase.x);
    float radius = length(p);
    float d = radius - front_radius(age) - lobe * mix(0.042, 0.016, age);
    float width = max(mix(0.074, 0.030, age), min(fwidth(radius) * 0.8, 0.095));
    vec3 bands = vec3(d, d + 0.16, d + 0.065) / width;
    vec3 profile = exp2(-vec3(2.2, 2.0, 1.6) * bands * bands);
    float ridge = profile.x;
    float back = profile.y * smoothstep(0.07, 0.24, age);
    float trough = profile.z;
    float broken = mix(0.08, 1.0, smoothstep(-0.58, 0.65, lobe + age * 0.18));
    float glint = (ridge + back * 0.48) * broken;
    float glancing = 0.35 + 0.65 * sqrt(1.0 - clamp(abs(dot(NORMAL, VIEW)), 0.0, 1.0));
    vec2 axis = p / max(radius, 0.001);
    vec2 slope = axis * (ridge - trough + back * 0.35) * 0.48;
    NORMAL_MAP = normalize(vec3(-slope.x, slope.y, 1.0)) * 0.5 + 0.5;
    ALBEDO = mix(trough_color, crest_color, clamp(glint * 1.3 + 0.13, 0.0, 1.0));
    ROUGHNESS = mix(0.15, 0.34, glint);
    SPECULAR = 0.86;
    ALPHA = clamp(glint * (0.31 + glancing * 0.26) + trough * 0.26, 0.0, 0.80)
        * (0.56 + 0.44 * phase.z) * (1.0 - smoothstep(0.38, 1.0, age));
}
