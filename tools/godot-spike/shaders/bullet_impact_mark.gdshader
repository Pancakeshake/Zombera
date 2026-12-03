shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled;

uniform sampler2D stamp_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D stamp_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2D stamp_mask : filter_linear_mipmap_anisotropic, repeat_disable;
varying flat vec2 cell;

void vertex() {
    float index = floor(INSTANCE_CUSTOM.r * 16.0);
    cell = vec2(mod(index, 4.0), floor(index / 4.0));
}

void fragment() {
    vec2 atlas_uv = (cell + mix(vec2(0.012), vec2(0.988), UV)) * 0.25;
    vec4 paint = texture(stamp_albedo, atlas_uv);
    vec4 surface = texture(stamp_mask, atlas_uv);
    ALBEDO = paint.rgb;
    NORMAL_MAP = texture(stamp_normal, atlas_uv).rgb;
    METALLIC = surface.r;
    AO = surface.g;
    ROUGHNESS = 1.0 - surface.a;
    ALPHA = paint.a;
}
