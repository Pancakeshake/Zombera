#include "coast_field.gdshaderinc"
uniform sampler2D coast_field : filter_linear, repeat_disable;
uniform vec4 coast_bounds = vec4(0.0);

// Breaking crests curl along the local depth contours. Headlands receive more surf than lee shores.
vec3 coastal_breaker(vec4 field, vec2 p, float t, float pixel_m, float rain_amount) {
    float inland = coast_inland(field);
    if (inland < -42.0 || inland > 8.0 || pixel_m > 2.1) return vec3(0.0);
    vec2 seaward = field.gb * 2.0 - 1.0;
    float windward = 0.43 + 0.57*smoothstep(-0.30,0.77,dot(seaward,vec2(-0.84,-0.54)));
    float strength = (1.0 - smoothstep(14.0,42.0,-inland)) * mix(0.31,1.0,field.a) * windward;
    vec2 rotated = vec2(dot(p,vec2(0.80,0.60)),dot(p,vec2(-0.60,0.80)));
    float group = wave_noise(rotated*0.098 + vec2(t*0.075,0.0)).x;
    float secondary = wave_noise(p*0.167 - vec2(0.05,t*0.06)).x;
    float phase = coast_phase(p,inland,t) * 6.2831853 + (group-0.5)*2.6 + (secondary-0.5)*0.90;
    float crest = cos(phase);
    float packet = smoothstep(0.34,0.72,group*0.68+secondary*0.32);
    vec2 slope = seaward * sin(phase) * (0.012 + 0.039 * packet) * strength * (1.0-smoothstep(0.24,1.55,pixel_m));
    float crest_edge = smoothstep(0.36,0.91,crest);
    float lace = wave_noise(rotated*0.77 + vec2(secondary,group) - vec2(t*0.21,0.0)).x;
    float form = mix(0.32, smoothstep(0.24,0.76,lace), 1.0 - smoothstep(0.18,0.65,pixel_m));
    float foam = strength * crest_edge * form * packet * (0.30 + 0.29 * rain_amount)
        * (1.0 - smoothstep(0.45,1.8,pixel_m));
    return vec3(slope,foam);
}
