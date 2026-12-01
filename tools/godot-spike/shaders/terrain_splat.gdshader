shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform vec3 grass_color_a : source_color = vec3(0.19, 0.27, 0.14);
uniform vec3 grass_color_b : source_color = vec3(0.27, 0.33, 0.17);
uniform vec3 dirt_color : source_color = vec3(0.32, 0.26, 0.19);
uniform vec3 rock_color : source_color = vec3(0.34, 0.34, 0.36);
uniform vec3 sand_color : source_color = vec3(0.46, 0.42, 0.31);
uniform float wetness : hint_range(0.0, 1.0) = 0.0;
uniform vec4 editable_chunk_rects[8];
uniform int editable_chunk_count = 0;

varying vec3 v_world_pos;
varying vec3 v_world_norm;

float hash21(vec2 p) {
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}

float noise2(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = hash21(i);
    float b = hash21(i + vec2(1.0, 0.0));
    float c = hash21(i + vec2(0.0, 1.0));
    float d = hash21(i + vec2(1.0, 1.0));
    return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

float fbm(vec2 p) {
    float v = 0.0;
    float amp = 0.5;
    for (int i = 0; i < 4; i++) {
        v += amp * noise2(p);
        p *= 2.03;
        amp *= 0.5;
    }
    return v;
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_world_norm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
}

void fragment() {
    for (int i = 0; i < editable_chunk_count; i++) {
        vec4 r = editable_chunk_rects[i];
        if (v_world_pos.x >= r.x && v_world_pos.x <= r.z && v_world_pos.z >= r.y && v_world_pos.z <= r.w) {
            discard;
        }
    }

    float macro = fbm(mod(v_world_pos.xz, 256.0) * 0.018);
    float mid = fbm(mod(v_world_pos.xz, 256.0) * 0.11);
    float micro = noise2(mod(v_world_pos.xz, 256.0) * 1.4);

    float slope = 1.0 - clamp(v_world_norm.y, 0.0, 1.0);
    float rock_mask = smoothstep(0.14, 0.36, slope + (mid - 0.5) * 0.08);
    float dirt_mask = smoothstep(0.05, 0.18, slope) * (1.0 - rock_mask * 0.7);
    float low_mask = 1.0 - smoothstep(-1.5, 2.5, v_world_pos.y);

    vec3 grass = mix(grass_color_a, grass_color_b, macro);
    grass *= 0.88 + 0.24 * mid;

    vec3 col = mix(grass, dirt_color * (0.85 + 0.3 * mid), dirt_mask * 0.72);
    col = mix(col, rock_color * (0.78 + 0.35 * mid), rock_mask);
    col = mix(col, sand_color * (0.9 + 0.2 * micro), low_mask * 0.55);
    col *= 0.92 + 0.16 * micro;

    // Wetness darkening & specular sheen during rain/storm
    float wet_puddle = wetness * smoothstep(0.35, 0.75, macro) * (1.0 - rock_mask);
    col *= mix(1.0, 0.62, wetness * 0.65);

    ALBEDO = col;
    ROUGHNESS = mix(mix(0.88, 0.72, rock_mask), 0.14, wet_puddle);
    SPECULAR = mix(0.25, 0.65, wet_puddle);
}
