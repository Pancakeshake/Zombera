shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, diffuse_burley, specular_schlick_ggx;
#include "rain_film.gdshaderinc"
#include "water_wave_field.gdshaderinc"
varying flat vec3 phase;
varying flat float bank_sign;
varying vec2 surface_xz;
void vertex() {
    phase = INSTANCE_CUSTOM.rgb;
    // The wake pool writes each port crest immediately before its starboard partner.
    bank_sign = (INSTANCE_ID % 2 == 0) ? -1.0 : 1.0;
    surface_xz = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
    VERTEX.y += (wave_field(surface_xz, TIME).x - 0.9) * mix(WAVE_AMPLITUDE, INLAND_WAVE_AMPLITUDE, INSTANCE_CUSTOM.a);
}
void fragment() {
    vec2 uv = UV * 2.0 - 1.0;
    uv.x *= bank_sign;
    float stipple = wave_noise(surface_xz * 12.0 + phase.x * 7.13).x;
    float broad = wave_noise(surface_xz * 3.1 + phase.x).x;
    float across = uv.x + 0.20 * (broad - 0.5) + sin(uv.y * 2.7 + phase.x * TAU) * 0.11;
    float ridge = exp2(-23.0 * across * across);
    float tail = exp2(-13.0 * (across + 0.43) * (across + 0.43));
    float ends = 1.0 - smoothstep(0.43, 1.0, abs(uv.y));
    float foam = smoothstep(0.24 + 0.24 * phase.y, 0.76, stipple * 0.65 + broad * 0.35);
    ALBEDO = mix(vec3(0.22, 0.36, 0.35), vec3(0.77, 0.84, 0.78), foam * 0.82 + 0.15);
    ROUGHNESS = mix(0.20, 0.57, foam);
    SPECULAR = 0.71;
    NORMAL_MAP = normalize(vec3(across * bank_sign * ridge * 2.1, 0.13 * (broad - 0.5), 1.0)) * 0.5 + 0.5;
    ALPHA = (ridge + 0.34 * tail) * (0.37 + 0.63 * foam) * ends
        * (0.38 + 0.56 * phase.z) * (1.0 - smoothstep(0.16, 1.0, phase.y));
}
