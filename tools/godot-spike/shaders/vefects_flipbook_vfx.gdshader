// vefects_flipbook_vfx.gdshader — Native Godot 4.7.2 Forward+ GPU flipbook sprite-sheet VFX shader.
// Drives real licensed Assets/Vefects (Fire, Explosions, Zap) & KriptoFX sprite sheets with smooth
// dual-frame crossfade, camera-facing billboarding, HDR emission boost, and soft depth fade.

shader_type spatial;
render_mode blend_add, depth_draw_never, cull_disabled, unshaded;

uniform sampler2D flipbook_tex : source_color, hint_default_white, filter_linear_mipmap, repeat_disable;
uniform sampler2D depth_tex : hint_depth_texture, filter_linear_mipmap;

uniform int cols : hint_range(1, 16) = 4;
uniform int rows : hint_range(1, 16) = 4;
uniform float fps : hint_range(1.0, 60.0) = 24.0;
uniform float frame_offset : hint_range(0.0, 256.0) = 0.0;
uniform vec4 tint_color : source_color = vec4(1.0, 0.56, 0.18, 1.0);
uniform float emission_boost : hint_range(0.0, 12.0) = 2.8;
uniform float soft_fade_dist : hint_range(0.05, 4.0) = 0.65;
uniform float sim_time = 0.0;
uniform float wetness : hint_range(0.0, 1.0) = 0.0;
uniform float night_intensity : hint_range(0.0, 1.0) = 0.0;

varying vec4 v_vert_col;

vec2 compute_frame_uv(vec2 base_uv, float frame_idx, float f_cols, float f_rows) {
    float idx = mod(floor(frame_idx), f_cols * f_rows);
    float col = mod(idx, f_cols);
    float row = floor(idx / f_cols);
    return (base_uv + vec2(col, row)) / vec2(f_cols, f_rows);
}

void vertex() {
    v_vert_col = COLOR;
    // Camera-facing billboard matrix preserving uniform node scale
    vec3 sx = vec3(length(MODEL_MATRIX[0].xyz), 0.0, 0.0);
    vec3 sy = vec3(0.0, length(MODEL_MATRIX[1].xyz), 0.0);
    vec3 sz = vec3(0.0, 0.0, length(MODEL_MATRIX[2].xyz));
    MODELVIEW_MATRIX = VIEW_MATRIX * mat4(
        vec4(INV_VIEW_MATRIX[0].xyz * sx.x, 0.0),
        vec4(INV_VIEW_MATRIX[1].xyz * sy.y, 0.0),
        vec4(INV_VIEW_MATRIX[2].xyz * sz.z, 0.0),
        MODEL_MATRIX[3]
    );
}

void fragment() {
    float f_cols = max(1.0, float(cols));
    float f_rows = max(1.0, float(rows));
    float total_frames = f_cols * f_rows;

    float raw_frame = mod(sim_time * fps + frame_offset, total_frames);
    float blend_t = fract(raw_frame);
    vec2 uv_a = compute_frame_uv(UV, raw_frame, f_cols, f_rows);
    vec2 uv_b = compute_frame_uv(UV, raw_frame + 1.0, f_cols, f_rows);

    vec4 samp_a = texture(flipbook_tex, uv_a);
    vec4 samp_b = texture(flipbook_tex, uv_b);
    vec4 tex = mix(samp_a, samp_b, blend_t);

    // Support both alpha-masked and black-backed additive Vefects TGA flipbooks
    float lum = dot(tex.rgb, vec3(0.299, 0.587, 0.114));
    float mask = max(tex.a, smoothstep(0.04, 0.45, lum));

    // Soft depth-buffer intersection fade so fire/explosions never hard-clip geometry
    float raw_depth = texture(depth_tex, SCREEN_UV).r;
    vec4 ndc = vec4(SCREEN_UV * 2.0 - 1.0, raw_depth, 1.0);
    vec4 view_scene = INV_PROJECTION_MATRIX * ndc;
    float scene_z = -view_scene.z / max(abs(view_scene.w), 0.0001);
    float frag_z = -VERTEX.z;
    float depth_fade = clamp((scene_z - frag_z) / max(0.05, soft_fade_dist), 0.0, 1.0);

    float night_pop = mix(1.0, 1.35, night_intensity);
    vec3 final_col = tex.rgb * tint_color.rgb * v_vert_col.rgb * emission_boost * night_pop;
    ALBEDO = final_col;
    ALPHA = clamp(mask * tint_color.a * v_vert_col.a * depth_fade, 0.0, 1.0);
}
