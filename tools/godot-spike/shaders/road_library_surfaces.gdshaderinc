// Packed surfaces use linear metallic, AO, tint weight and smoothness in RGBA.
#include "terrain_noise.gdshaderinc"
#include "terrain_turf_sampling.gdshaderinc"
uniform sampler2D asphalt_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D asphalt_mask : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D asphalt_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D mud_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D mud_mask : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D mud_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D gravel_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D gravel_mask : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D gravel_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D verge_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D verge_mask : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D verge_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D walk_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D walk_mask : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D walk_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;

// UVs run along world X/Z. Project the sampled micro-normal onto the graded deck.
vec3 road_detail_normal(vec3 face, mat3 view, vec2 slope, float weight) {
    vec3 detail = view * vec3(slope.x, 0.0, slope.y);
    return normalize(face + (detail - face * dot(face, detail)) * weight);
}
