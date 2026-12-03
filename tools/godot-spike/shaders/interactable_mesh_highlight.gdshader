shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_back, unshaded;

uniform vec4 highlight_color : source_color = vec4(1.0, 0.52, 0.18, 1.0);
uniform float pulse = 0.5;

void fragment() {
	float p = clamp(pulse, 0.0, 1.0);
	float ndv = clamp(abs(dot(normalize(NORMAL), normalize(VIEW))), 0.0, 1.0);
	float rim = pow(1.0 - ndv, 2.2);
	float fill_a = mix(0.24, 0.34, p);
	float edge_a = mix(0.76, 0.94, p);
	float alpha = clamp(mix(fill_a, edge_a, rim), 0.0, 0.95);
	ALBEDO = highlight_color.rgb * mix(1.10, 1.65, rim + p * 0.25);
	ALPHA = alpha * highlight_color.a;
}
