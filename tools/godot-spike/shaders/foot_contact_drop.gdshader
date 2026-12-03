shader_type spatial;
render_mode blend_mix, depth_draw_never, diffuse_burley, specular_schlick_ggx;

void fragment() {
    // Mostly transmit the background through the centre. The rim reflects the sky.
    float edge = 1.0 - clamp(dot(normalize(NORMAL), VIEW), 0.0, 1.0);
    float rim = edge * edge;
    ALBEDO = mix(vec3(0.095, 0.15, 0.16), COLOR.rgb * 0.72, rim);
    ROUGHNESS = 0.11;
    SPECULAR = 0.78;
    ALPHA = mix(0.19, 0.74, rim);
}
