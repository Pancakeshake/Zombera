// Contact data uses the same cell diagonal as both the streamed and editable terrain meshes.
global uniform sampler2D contact_ground_map : filter_nearest, repeat_disable;
global uniform vec4 contact_ground_bounds;
global uniform float contact_ground_wetness;
global uniform sampler2D contact_shore_map : filter_linear, repeat_disable;
global uniform vec4 contact_shore_bounds;

float contact_ground_coverage(vec2 world_xz) {
    vec2 local = world_xz - contact_ground_bounds.xy;
    vec2 edge = min(local, vec2(contact_ground_bounds.w - 1.0) - local);
    return smoothstep(0.0, 12.0, min(edge.x, edge.y));
}

bool sample_contact_ground(vec2 world_xz, out float height, out vec3 normal, out float edited) {
    vec2 p = world_xz - contact_ground_bounds.xy;
    float last = contact_ground_bounds.w - 1.0;
    height = 0.0;
    normal = vec3(0.0, 1.0, 0.0);
    edited = 0.0;
    if (min(p.x, p.y) < 0.0 || max(p.x, p.y) >= last) return false;

    ivec2 cell = ivec2(floor(p));
    vec2 f = fract(p);
    bool lower = f.x + f.y <= 1.0;
    vec4 anchor = texelFetch(contact_ground_map, cell + (lower ? ivec2(0) : ivec2(1)), 0);
    vec4 right = texelFetch(contact_ground_map, cell + ivec2(1, 0), 0);
    vec4 below = texelFetch(contact_ground_map, cell + ivec2(0, 1), 0);
    if (min(anchor.a, min(right.a, below.a)) < 0.0) return false;
    vec2 weight = lower ? f : vec2(1.0) - f.yx;
    vec4 data = anchor + weight.x * (right - anchor) + weight.y * (below - anchor);
    height = data.r;
    normal = vec3(data.g, sqrt(max(0.0, 1.0 - dot(data.gb, data.gb))), data.b);
    edited = data.a;
    return true;
}
