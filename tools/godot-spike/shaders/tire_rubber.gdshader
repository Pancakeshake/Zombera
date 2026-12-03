shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, diffuse_burley, specular_disabled;
#include "rain_film.gdshaderinc"
varying flat vec2 age_pressure;
varying vec2 ground_xz;
void vertex() {
    age_pressure = INSTANCE_CUSTOM.yz;
    ground_xz = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
}
void fragment() {
    float across = abs(UV.x * 2.0 - 1.0);
    float footprint = max(fwidth(ground_xz.x), fwidth(ground_xz.y));
    float fleck = mix(surface_cell_hash(floor(ground_xz * 116.0)), 0.5, smoothstep(0.006, 0.025, footprint));
    float edge = 1.0 - smoothstep(0.65, 0.99, across + (fleck - 0.5) * 0.17);
    float rib = smoothstep(0.04, 0.18, abs(fract(UV.x * 4.0 - 0.14) - 0.5));
    ALBEDO = vec3(0.018, 0.019, 0.020);
    ROUGHNESS = 0.92;
    ALPHA = edge * mix(0.42, 1.0, rib) * mix(0.62, 1.0, fleck)
        * age_pressure.y * (1.0 - smoothstep(0.25, 1.0, age_pressure.x));
}
