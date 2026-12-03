shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_draw_never;

uniform vec4 core_color : source_color;
uniform vec4 tail_color : source_color;
uniform float half_width_metres : hint_range(0.005, 0.08) = 0.032;
uniform float min_half_width_px : hint_range(0.5, 5.0) = 2.0;
varying flat float energy;

void vertex() {
    vec3 middle = MODELVIEW_MATRIX[3].xyz;
    vec3 half_axis = MODELVIEW_MATRIX[2].xyz * 0.5;
    vec3 a = middle - half_axis;
    vec3 b = middle + half_axis;
    // Clip before perspective division for shots crossing the first-person near plane.
    float near_z = (PROJECTION_MATRIX[3][3] - PROJECTION_MATRIX[3][2]) /
        (PROJECTION_MATRIX[2][2] - PROJECTION_MATRIX[2][3]);
    bool hidden = a.z > near_z && b.z > near_z;
    if (!hidden && (a.z > near_z || b.z > near_z)) {
        vec3 cut = mix(a, b, (near_z - a.z) / (b.z - a.z));
        if (a.z > near_z) { a = cut; } else { b = cut; }
    }
    vec4 c0 = PROJECTION_MATRIX * vec4(a, 1.0);
    vec4 c1 = PROJECTION_MATRIX * vec4(b, 1.0);
    vec2 screen_axis = (c1.xy / max(c1.w, 0.001) - c0.xy / max(c0.w, 0.001)) * VIEWPORT_SIZE * 0.5;
    float length_px = length(screen_axis);
    vec2 along = length_px > 0.001 ? screen_axis / length_px : vec2(1.0, 0.0);
    vec2 across = vec2(-along.y, along.x);
    vec4 clip = mix(c0, c1, UV.x);
    float world_to_pixels = abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y * 0.5 / max(clip.w, 0.001);
    float half_px = clamp(half_width_metres * world_to_pixels, min_half_width_px, 6.0);
    vec2 offset_px = across * (UV.y * 2.0 - 1.0) * half_px;
    offset_px -= along * max(0.0, half_px * 1.8 - length_px) * (1.0 - UV.x);
    clip.xy += offset_px * (2.0 / VIEWPORT_SIZE) * clip.w;
    POSITION = hidden ? vec4(2.0, 2.0, 0.0, 1.0) : clip;
    energy = INSTANCE_CUSTOM.r;
}

void fragment() {
    float u = UV.x;
    float y = abs(UV.y * 2.0 - 1.0);
    float radius = mix(0.32, 0.90, smoothstep(0.0, 0.78, u));
    float cross_section = y / radius;
    float cap = 1.0 - smoothstep(0.87, 1.0, u);
    float wake = smoothstep(0.0, 0.66, u) * cap;
    float filament = exp2(-11.0 * cross_section * cross_section);
    float halo = exp2(-3.6 * cross_section * cross_section);
    vec3 light = tail_color.rgb * halo * 1.45 + core_color.rgb * filament * (1.35 + 2.6 * u);
    ALBEDO = light;
    ALPHA = energy * wake * (1.0 - smoothstep(0.78, 1.0, y));
}
