shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never;

#include "storm_shelter.gdshaderinc"

uniform vec4 rain_tint : source_color = vec4(0.45, 0.52, 0.60, 0.27);
varying vec3 world;

void vertex() {
    world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
    float height = world.y;
    ALBEDO = rain_tint.rgb;
    ALPHA = rain_tint.a * rain_at_crossing(world.xz, height);
}
