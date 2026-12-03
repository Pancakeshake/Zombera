// Instanced meadow and outer understory. The authored close grass shares the same canopy and wind.
shader_type spatial;
render_mode depth_draw_opaque, cull_disabled, diffuse_burley, specular_schlick_ggx;
#include "meadow_blade.gdshaderinc"

uniform float wind_strength : hint_range(0.0, 2.5) = 0.65;
uniform float fade_start : hint_range(10.0, 120.0) = 42.0;
uniform float fade_end : hint_range(15.0, 160.0) = 68.0;

void vertex() {
    vec3 root = MODEL_MATRIX[3].xyz;
    float dist = length(root.xz - focus_pos.xz);
    float fade = sqrt(meadow_handoff(root.xz) * (1.0 - smoothstep(fade_start, fade_end, dist)));
    blade_root_xz = root.xz;
    blade_up_view = normalize(MODELVIEW_MATRIX[1].xyz);
    blade_tip = clamp(UV.y, 0.0, 1.0);
    float height = VERTEX.y;
    vec4 rotation;
    VERTEX = (VERTEX + blade_bend(root, mat3(MODEL_MATRIX), height, wind_strength, TIME, rotation)) * fade;
    blade_rotation = vec4(mat3(VIEW_MATRIX) * rotation.xyz, rotation.w);
}

void fragment() {
    vec3 leaf = FRONT_FACING ? NORMAL : -NORMAL;
    NORMAL = blade_lighting_normal(normalize(leaf), blade_tip);
    ALBEDO = blade_pigment(COLOR.rgb, blade_tip);
    AO = blade_root_occlusion(blade_tip);
    ROUGHNESS = mix(0.85, 0.53, wetness);
    SPECULAR = mix(0.16, 0.35, wetness);
    BACKLIGHT = ALBEDO * (0.17 * blade_tip);
}
