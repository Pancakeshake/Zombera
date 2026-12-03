shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;
#include "res://shaders/meadow_blade.gdshaderinc"

uniform sampler2D blade_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D blade_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D surface_mask : filter_linear_mipmap_anisotropic, repeat_disable;
uniform float normal_strength : hint_range(0.0, 1.0) = 0.64;
uniform float wind_strength : hint_range(0.0, 2.5) = 0.55;
uniform float leaf_transmission : hint_range(0.0, 1.0) = 0.22;
instance uniform bool blend_to_meadow = false;

void vertex() {
    vec3 root = MODEL_MATRIX[3].xyz;
    blade_root_xz = root.xz;
    blade_up_view = normalize(MODELVIEW_MATRIX[1].xyz);
    // Seed heads and cut blades have separate atlas islands. Height is consistent across species and LODs.
    blade_tip = smoothstep(0.025, 0.34, VERTEX.y);
    vec4 rotation;
    VERTEX += blade_bend(root, mat3(MODEL_MATRIX), VERTEX.y, wind_strength, TIME, rotation);
    blade_rotation = vec4(mat3(VIEW_MATRIX) * rotation.xyz, rotation.w);
    if (blend_to_meadow) VERTEX *= sqrt(1.0 - meadow_handoff(root.xz));
}

void fragment() {
    vec4 mask = texture(surface_mask, UV);
    vec3 leaf = texture(blade_albedo, UV).rgb * mix(vec3(1.0), COLOR.rgb, mask.b);
    ALBEDO = blade_pigment(leaf, blade_tip);
    vec2 relief = (texture(blade_normal, UV).rg * 2.0 - 1.0) * normal_strength;
    float nz = sqrt(max(0.0, 1.0 - dot(relief, relief)));
    vec3 leaf_normal = normalize(NORMAL * nz + TANGENT * relief.x + BINORMAL * relief.y);
    NORMAL = blade_lighting_normal(FRONT_FACING ? leaf_normal : -leaf_normal, blade_tip);
    METALLIC = mask.r;
    AO = mask.g * blade_root_occlusion(blade_tip);
    ROUGHNESS = mix(1.0 - mask.a, 0.53, wetness);
    SPECULAR = mix(0.16, 0.35, wetness);
    BACKLIGHT = ALBEDO * leaf_transmission * mix(0.15, 1.0, blade_tip);
}
