shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_draw_never;
uniform float envelope = 1.0;
varying flat float luminosity;
void vertex() {
    vec3 midpoint = MODELVIEW_MATRIX[3].xyz;
    vec3 axis = MODELVIEW_MATRIX[2].xyz;
    vec3 point = midpoint + (UV.x - 0.5) * axis;
    vec3 side = cross(normalize(axis), normalize(-midpoint));
    side /= max(0.001, length(side));
    float pixel = 2.0 * max(0.1, -point.z) / max(1.0, abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y);
    float radius = max(0.48, pixel * 2.7) * INSTANCE_CUSTOM.r;
    point += side * (2.0 * UV.y - 1.0) * radius;
    // Overlap neighboring segment ends so the brightest filament survives sharp corners.
    point += normalize(axis) * (UV.x - 0.5) * radius * 0.55;
    POSITION = PROJECTION_MATRIX * vec4(point, 1.0);
    luminosity = INSTANCE_CUSTOM.g;
}
void fragment() {
    float x = abs(UV.y * 2.0 - 1.0);
    float core = exp2(-52.0 * x * x);
    float glow = exp2(-5.6 * x * x) * (1.0 - smoothstep(0.72, 1.0, x));
    ALBEDO = (vec3(3.7, 3.9, 4.25) * core + vec3(0.51, 0.63, 1.18) * glow) * luminosity;
    ALPHA = envelope;
}
