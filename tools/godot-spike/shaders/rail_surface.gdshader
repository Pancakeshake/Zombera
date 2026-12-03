shader_type spatial;

uniform sampler2D albedo_map : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_map : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D slot_mask : filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec4 tint : source_color = vec4(1.0);
uniform float tile_metres = 2.0;
uniform bool box_uv = false;
varying vec2 metric_uv;

void vertex() {
    metric_uv = UV;
    if (box_uv) {
        // The registered timber fibres run down V. The sleeper's long axis is local X.
        vec3 u = vec3(0.0, 0.0, 1.0);
        vec3 v = vec3(1.0, 0.0, 0.0);
        if (abs(NORMAL.x) > 0.5) v = vec3(0.0, 1.0, 0.0);
        else if (abs(NORMAL.y) <= 0.5) u = vec3(0.0, 1.0, 0.0);
        metric_uv = vec2(dot(VERTEX, u), dot(VERTEX, v));
        metric_uv.x += mod(MODEL_MATRIX[3].x * 0.13 + MODEL_MATRIX[3].z * 0.29, 13.0);
        // Rebuild the atlas tangent frame for this projection, including angled debris faces.
        vec3 along_u = normalize(cross(v, NORMAL));
        TANGENT = along_u * sign(dot(along_u, u));
        vec3 across_u = cross(NORMAL, TANGENT);
        BINORMAL = across_u * sign(dot(across_u, -v));
    }
}

void fragment() {
    vec2 uv = metric_uv / tile_metres;
    vec4 mask = texture(slot_mask, uv);
    ALBEDO = texture(albedo_map, uv).rgb * mix(vec3(1.0), tint.rgb, mask.b);
    NORMAL_MAP = texture(normal_map, uv).rgb;
    METALLIC = mask.r;
    AO = mask.g;
    ROUGHNESS = 1.0 - mask.a;
}
