shader_type spatial;
render_mode cull_back, diffuse_burley, specular_schlick_ggx;
uniform sampler2DArray swatch_albedo : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2DArray swatch_normal : repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2DArray swatch_mask : repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D printed_labels : source_color, repeat_disable, filter_linear_mipmap_anisotropic;
varying flat float swatch;
varying flat float style;
varying flat float variant;

void vertex() {
    swatch = round(UV2.x);
    style = round(UV2.y);
    vec2 position = floor(MODEL_MATRIX[3].xz * 1.31);
    variant = INSTANCE_CUSTOM.r > .5 ? round(INSTANCE_CUSTOM.r) - 1.0 : mod(position.x * 17.0 + position.y * 13.0, 5.0);
}

// Registered palette tints, converted from sRGB to shader-linear space.
vec3 accent(float k) {
    if (k < .5) return vec3(.16827,.26636,.16203); // field green
    if (k < 1.5) return vec3(.0319,.0482,.0999); // navy
    if (k < 2.5) return vec3(.2623,.0908,.0423); // rust
    if (k < 3.5) return vec3(.0252,.1878,.1878); // teal
    return vec3(.2462,.28315,.16827); // sage
}
float woven_coverage(float x, float duty) {
    return floor(x) * duty + min(fract(x), duty);
}

float stripe(float coord, float width) {
    // Integrate the dyed portion of the thread over the screen pixel, including complete repeats.
    float footprint = max(fwidth(coord), 0.004);
    float start = fract(coord + width) - 0.5 * footprint;
    float duty = 2.0 * width;
    return clamp((woven_coverage(start + footprint, duty) - woven_coverage(start, duty)) / footprint, 0.0, 1.0);
}
void fragment() {
    // Mesh UVs are metres except on the normalized label cards.
    float scale = style >= 10.0 ? 2.0 : (swatch == 0.0 ? 5.0 : 0.5);
    vec3 uv = vec3(UV * scale, swatch);
    vec3 base = texture(swatch_albedo, uv).rgb;
    vec4 packed = texture(swatch_mask, uv);
    vec3 tint = COLOR.rgb;
    if (style > .5 && style < 5.9) {
        vec3 accent_color = accent(variant);
        if (style == 1.) {
            // Duvet covers use quiet dobby stripes and intermittent paired woven lines.
            tint = mix(COLOR.rgb,accent_color,.69);
            float line = stripe(UV.x*7.2,.032) + .53 * stripe(UV.x*7.2+.115,.02);
            tint=mix(tint,vec3(.78,.74,.62),clamp(line*.48,0.,.53));
        } else if (style == 3.) {
            vec2 grid=UV*5.4;
            float band=.28*stripe(grid.x,.18)+.28*stripe(grid.y,.16);
            float twill=.36*stripe(grid.x+.25,.034)+.34*stripe(grid.y+.26,.035);
            tint=mix(accent(mod(variant+2.,5.)),vec3(.72,.65,.49),clamp(band+twill,0.,.75));
        } else {
            tint=mix(vec3(.46,.42,.34),accent_color,.47);
        }
    }
    if (style==6.) tint=mix(tint,accent(variant),.47);
    ALBEDO=base*mix(vec3(1.),tint,packed.b);
    if (style>=10.) {
        int id=int(style)-10;
        ivec2 grid=textureSize(printed_labels,0)/256;
        vec2 cell=vec2(ivec2(id % grid.x,id / grid.x));
        vec2 card=(cell+mix(vec2(.004),vec2(.996),clamp(UV,vec2(0.),vec2(1.))))/vec2(grid);
        ALBEDO=texture(printed_labels,card).rgb*(.91+.09*base);
    }
    METALLIC=packed.r;
    AO=packed.g;
    ROUGHNESS=clamp(1.-packed.a,.12,.98);
    NORMAL_MAP=texture(swatch_normal,uv).rgb;
    NORMAL_MAP_DEPTH=swatch==0.? .43:.52;
}
