shader_type spatial;
render_mode cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2DArray house_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray house_normal : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray house_mask : filter_linear_mipmap_anisotropic, repeat_enable;
uniform float floor_bounce = 0.0;
instance uniform vec4 finish_override = vec4(0.0);

varying flat float layer;
varying vec2 finish_uv;
varying vec3 finish_tangent;
varying vec3 finish_bitangent;

void vertex() {
    vec4 data = finish_override.r > 0.0 ? finish_override : INSTANCE_CUSTOM;
    layer = data.r - 1.0;
    // Reconstruct building-local metres from the dimensions and local centre of each instanced box.
    mat3 basis = mat3(MODEL_MATRIX);
    vec3 size_m = vec3(length(basis[0]), length(basis[1]), length(basis[2]));
    mat3 rotation = mat3(basis[0] / size_m.x, basis[1] / size_m.y, basis[2] / size_m.z);
    vec3 pos = VERTEX * size_m + data.gba;
    vec3 t = abs(NORMAL.y) > 0.99 ? vec3(1.0, 0.0, 0.0) : normalize(cross(vec3(0.0, 1.0, 0.0), NORMAL));
    vec3 b = normalize(cross(NORMAL, t));
    finish_uv = vec2(dot(pos, t), -dot(pos, b)) * 0.5; // All selected architectural tile sizes are 2 m.
    finish_tangent = mat3(VIEW_MATRIX) * rotation * t;
    finish_bitangent = mat3(VIEW_MATRIX) * rotation * b;
}

void fragment() {
    ALBEDO = COLOR.rgb;
    ROUGHNESS = 0.9;
    if (layer >= 0.0) {
        vec3 uv = vec3(finish_uv, layer);
        vec4 mask = texture(house_mask, uv);
        vec3 base = texture(house_albedo, uv).rgb;
        ALBEDO = mix(base, base * COLOR.rgb / 0.523, mask.b);
        METALLIC = mask.r;
        ROUGHNESS = 1.0 - mask.a;
        AO = mask.g;
        vec2 relief = texture(house_normal, uv).rg * 2.0 - 1.0;
        float nz = sqrt(max(1.0 - dot(relief, relief), 0.0));
        NORMAL = normalize(normalize(finish_tangent) * relief.x + normalize(finish_bitangent) * relief.y + NORMAL * nz);
    }
    EMISSION = vec3(0.0116, 0.0108, 0.0093) * floor_bounce;
}
