#include "terrain_noise.gdshaderinc"
#include "terrain_turf_sampling.gdshaderinc"

uniform sampler2D meadow_turf : source_color, filter_linear_mipmap, repeat_enable;
uniform bool use_meadow_turf = false;
uniform float wind_speed : hint_range(0.0, 4.0) = 1.45;
uniform vec2 wind_dir = vec2(0.84, 0.54);
uniform float wetness : hint_range(0.0, 1.0) = 0.0;
uniform vec3 focus_pos = vec3(0.0);
uniform vec2 understory_range = vec2(15.0, 20.5);
uniform vec3 player_pos = vec3(0.0, -999.0, 0.0);
uniform vec3 k9_pos = vec3(0.0, -999.0, 0.0);
uniform vec3 vehicle_pos = vec3(0.0, -999.0, 0.0);

varying flat vec2 blade_root_xz;
varying flat vec3 blade_up_view;
varying vec4 blade_rotation;
varying float blade_tip;

float meadow_handoff(vec2 root) {
    return smoothstep(understory_range.x, understory_range.y, length(root - focus_pos.xz));
}

vec2 part_blades(vec3 root, vec3 actor, float radius, float reach) {
    vec2 delta = root.xz - actor.xz;
    float d2 = dot(delta, delta);
    float falloff = max(0.0, 1.0 - d2 / (radius * radius));
    falloff *= 1.0 - smoothstep(1.2, 2.8, abs(root.y - actor.y));
    vec2 dir = d2 > 0.0004 ? delta * inversesqrt(d2) : vec2(1.0, 0.0);
    return dir * (reach * falloff * falloff);
}

// Bend in world metres. Rooted vertices and freshly cut stubble lie below the flexible section.
vec3 blade_bend(vec3 root, mat3 basis, float local_height, float wind, float time, out vec4 rotation) {
    rotation = vec4(0.0, 0.0, 0.0, 1.0);
    float stem = max(local_height - 0.065, 0.0) * length(basis[1]);
    if (stem <= 0.0) return vec3(0.0);
    float flex = smoothstep(0.0, 0.30, stem);
    float phase = dot(root.xz, wind_dir) * 0.22 + time * wind_speed;
    float gust = 0.62 + 0.38 * sin(dot(root.xz, vec2(-wind_dir.y, wind_dir.x)) * 0.07 + time * wind_speed * 0.48);
    float sway = sin(phase) * 0.74 + 0.26 * sin(phase * 2.13 + root.x * 0.37);
    vec2 offset = wind_dir * (wind * gust * sway * stem * 0.38);
    offset += part_blades(root, player_pos, 1.15, 0.34) * flex;
    offset += part_blades(root, k9_pos, 0.72, 0.22) * flex;
    offset += part_blades(root, vehicle_pos, 2.35, 0.42) * flex;
    // Deflect the flexible stem about its base. Keep its reach even where
    // the offsets from a passing actor and the wind add together.
    vec3 stem_axis = normalize(basis[1]);
    vec3 lateral = vec3(offset.x, 0.0, offset.y);
    lateral -= stem_axis * dot(stem_axis, lateral);
    vec3 bent_axis = normalize(stem_axis * stem + lateral);
    // The shortest rotation between these two unit vectors. The bend stays in the upper hemisphere.
    rotation = normalize(vec4(cross(stem_axis, bent_axis), 1.0 + dot(stem_axis, bent_axis)));
    vec3 bend = (bent_axis - stem_axis) * stem;
    // The instance transform is rotation plus independent axis scale.
    return vec3(dot(basis[0], bend), dot(basis[1], bend), dot(basis[2], bend)) /
        max(vec3(dot(basis[0], basis[0]), dot(basis[1], basis[1]), dot(basis[2], basis[2])), vec3(0.0001));
}

vec3 blade_pigment(vec3 leaf, float tip) {
    vec3 pigment = leaf;
    if (use_meadow_turf) {
        // A quarter-metre patch supplies the root colour without imprinting individual ground texels on a leaf.
        TerrainTurfUV uv = terrain_turf_projection(blade_root_xz, vec2(0.0), vec2(0.0));
        vec3 a = textureLod(meadow_turf, uv.primary, 6.0).rgb;
        vec3 b = textureLod(meadow_turf, uv.secondary, 6.0).rgb;
        vec3 turf = mix(a, b, uv.blend);
        pigment = mix(turf, leaf, mix(0.12, 0.86, tip));
    }
    return pigment * mix(0.76, 1.0, smoothstep(0.0, 0.52, tip)) * mix(1.0, 0.74, wetness);
}

vec3 blade_lighting_normal(vec3 leaf, float tip) {
    // A grass canopy receives light from above on either side of its thin leaves.
    // Preserve the leaf tilt toward the tip and follow the ground at its roots.
    leaf -= blade_up_view * min(dot(blade_up_view, leaf), 0.0);
    vec3 upright = normalize(mix(blade_up_view, leaf, mix(0.17, 0.62, tip)));
    vec4 q = normalize(blade_rotation);
    return upright + 2.0 * cross(q.xyz, cross(q.xyz, upright) + q.w * upright);
}

float blade_root_occlusion(float tip) {
    return mix(0.64, 1.0, smoothstep(0.0, 0.52, tip));
}
