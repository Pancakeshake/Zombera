// R encodes signed shore distance over 192 metres. GB points out to sea, A is open-water exposure.
vec4 read_coast(sampler2D field, vec4 bounds, vec2 world) {
    vec2 uv = (world - bounds.xy) * bounds.zw;
    if (bounds.z <= 0.0 || any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) return vec4(0.0,0.5,0.5,0.0);
    return textureLod(field, uv, 0.0);
}

float coast_inland(vec4 field) { return (0.5 - field.r) * 192.0; }

// One advecting phase keeps the breakers in the water and the latest wash on the sand in step.
float coast_phase(vec2 p, float inland, float t) {
    return t * 0.112 - inland * 0.068 + 0.19 * sin(dot(p,vec2(0.034,0.019)) + t*0.05)
        + 0.09 * sin(dot(p,vec2(-0.051,0.087)));
}
