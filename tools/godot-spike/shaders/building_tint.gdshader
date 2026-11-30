// building_tint.gdshader — shared material for merged kit buildings. COLOR.rgb = slot albedo, COLOR.a = 1 on
// KitSlot_wall only, UV = (roughness, metallic). Walls take the RES_WALL_TINTS colour from INSTANCE_CUSTOM.rgb
// (MultiMesh) or tint_override (standalone cutaway); roofs, glass and trim keep their colour. clip_y cuts floors.
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

instance uniform vec3 tint_override = vec3(-1.0);
instance uniform float clip_y = 100000.0;
uniform float night_windows : hint_range(0.0, 1.0) = 0.0;

varying vec3 v_tint;
varying float v_world_y;

void vertex() {
	vec3 tint = tint_override.r >= 0.0 ? tint_override : INSTANCE_CUSTOM.rgb;
	// MultiMesh custom data defaults to 0 when unset: treat as neutral.
	if (tint.r + tint.g + tint.b < 0.01) tint = vec3(1.0);
	v_tint = mix(vec3(1.0), tint, COLOR.a);
	v_world_y = (MODEL_MATRIX * vec4(VERTEX, 1.0)).y;
}

void fragment() {
	if (v_world_y > clip_y) discard;
	vec3 albedo = COLOR.rgb * v_tint;
	ALBEDO = albedo;
	ROUGHNESS = UV.x;
	METALLIC = UV.y;
	// Glass (low roughness, dark) glows faintly at night.
	float glass = 1.0 - smoothstep(0.12, 0.3, UV.x);
	EMISSION = vec3(1.0, 0.78, 0.48) * glass * night_windows * 0.6;
}
