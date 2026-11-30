// road_asphalt.gdshader — procedural asphalt over the vertex-coloured road ribbon:
// pedestrian aggregate grain + tyre-path wear + tar-repair patches (kills flat #4 & dark banding #13),
// plus storm wetness + broken sky-reflecting puddles (kills dry-in-rain #10). Lane paint/curbs read
// from COLOR stay crisp; surface normal is forced world-up (R7's proven flat-road fix).
shader_type spatial;
render_mode cull_disabled, specular_schlick_ggx;

uniform float rain_wetness : hint_range(0.0, 1.0) = 0.0;

varying vec3 v_wpos;
varying vec4 v_col;

float hash21(vec2 p) { p = fract(p * vec2(123.34, 456.21)); p += dot(p, p + 45.32); return fract(p.x * p.y); }
float noise2(vec2 p) {
    vec2 i = floor(p); vec2 f = fract(p); f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash21(i), hash21(i + vec2(1, 0)), f.x),
               mix(hash21(i + vec2(0, 1)), hash21(i + vec2(1, 1)), f.x), f.y);
}
float fbm(vec2 p) { float v = 0.0; float a = 0.5; for (int i = 0; i < 4; i++) { v += a * noise2(p); p *= 2.03; a *= 0.5; } return v; }
vec3 srgb2lin(vec3 c) { return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(0.04045, c)); }

void vertex() { v_wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; v_col = COLOR; }

void fragment() {
    vec3 base = srgb2lin(v_col.rgb);
    float lum = dot(base, vec3(0.299, 0.587, 0.114));
    float mx = max(base.r, max(base.g, base.b)); float mn = min(base.r, min(base.g, base.b));
    float sat = mx <= 0.0 ? 0.0 : (mx - mn) / mx;
    // asphalt = low saturation + mid/dark luminance; paint, crosswalks, arrows and curbs pass through untouched
    float isAsphalt = (1.0 - smoothstep(0.50, 0.56, lum)) * (1.0 - smoothstep(0.12, 0.22, sat));
    vec3 col = base; float rough = 0.86; float spec = 0.5;
    if (isAsphalt > 0.001) {
        vec2 w = v_wpos.xz;
        float grain = fbm(w * 1.9);                          // pedestrian-scale aggregate speckle
        float wear  = fbm(w * vec2(0.09, 0.5));              // tyre-path wear along the lane
        float patch = smoothstep(0.62, 0.75, fbm(w * 0.12)); // darker tar-repair patches
        float micro = noise2(w * 7.0);                       // micro-dither breaks 8-bit banding
        vec3 asph = base * (0.82 + 0.30 * grain);
        asph *= 1.0 - 0.14 * smoothstep(0.35, 0.65, wear);
        asph = mix(asph, asph * 0.78, patch);
        asph += (micro - 0.5) * 0.012;
        float r = 0.86; float s = 0.5;
        if (rain_wetness > 0.1) {
            asph *= mix(1.0, 0.58, rain_wetness);
            float puddle = smoothstep(0.45, 0.72, fbm(w * 0.28 + vec2(11.0, 7.0))) * rain_wetness;
            r = mix(0.86, mix(0.36, 0.10, puddle), rain_wetness);
            s = mix(0.5, 0.85, rain_wetness);
            asph = mix(asph, asph * 0.5, puddle);            // puddles darker, mirror the storm sky
        }
        col   = mix(base, asph, isAsphalt);
        rough = mix(0.86, r, isAsphalt);
        spec  = mix(0.5, s, isAsphalt);
    }
    ALBEDO = col; ROUGHNESS = rough; SPECULAR = spec;
    NORMAL = normalize((VIEW_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xyz); // flat road -> world-up in view space
}
