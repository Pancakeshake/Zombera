shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;
uniform sampler2D foliage_albedo : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2D foliage_normal : hint_normal, filter_linear_mipmap, repeat_disable;
uniform sampler2D foliage_mask : filter_linear_mipmap, repeat_disable;

float vein_area(float phase, float width) {
    return floor(phase) * width + min(fract(phase), width);
}

void fragment() {
    vec4 surface = texture(foliage_mask, UV);
    float tissue = dot(texture(foliage_albedo,UV).rgb, vec3(.2126,.7152,.0722));
    float across = UV.x - 0.5;
    float stem_radius = mix(0.016, 0.0025, UV.y);
    float pixel = max(fwidth(across), 0.001);
    float stem = clamp((min(across + 0.5 * pixel, stem_radius)
        - max(across - 0.5 * pixel, -stem_radius)) / pixel, 0.0, 1.0);
    // The pairs curve toward the leaf tip and narrow as they leave the midrib.
    float lateral = abs(across);
    float phase = UV.y * 5.8 - lateral * (1.7 + 3.1 * lateral) + 0.14 * sin(UV.y * 8.0);
    float width = mix(0.080, 0.024, smoothstep(0.0, 0.47, lateral));
    float span = max(fwidth(phase), 0.001);
    float start = phase + 0.5 * (width - span);
    float vein = clamp((vein_area(start + span, width) - vein_area(start, width)) / span, 0.0, 1.0);
    ALBEDO = mix(vec3(1.0), COLOR.rgb, surface.b) * (0.82+tissue*.6+stem*.17+vein*.07);
    // Thin amber tissue transmits direct light when a leaf tumbles in front of the sun.
    float transmission = (0.37 - 0.24 * stem) * (1.0 - 0.42 * vein);
    BACKLIGHT = ALBEDO * vec3(1.0, 0.76, 0.51) * transmission;
    NORMAL_MAP = texture(foliage_normal,UV).rgb;
    NORMAL_MAP_DEPTH = .23;
    METALLIC = surface.r; AO = surface.g; ROUGHNESS=1.0-surface.a;
}
