shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;
void fragment() {
    // Vane angles diverge from the central shaft. Suppress subpixel barbs at gameplay distance.
    float phase = UV.y * 24.0 - abs(UV.x - 0.5) * 6.0;
    float barbs = cos(phase * TAU) * (1.0 - smoothstep(0.12, 0.48, fwidth(phase)));
    float shaft = 1.0 - smoothstep(0.008, 0.039 + fwidth(UV.x), abs(UV.x - 0.5));
    ALBEDO = COLOR.rgb * (0.90 + 0.035*barbs + 0.11*shaft);
    ROUGHNESS = mix(0.84, 0.53, shaft);
    SPECULAR = 0.26;
    BACKLIGHT = COLOR.rgb * 0.17;
}
