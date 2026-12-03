shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, diffuse_burley, specular_schlick_ggx;

#include "terrain_contact_sample.gdshaderinc"
#include "storm_shelter.gdshaderinc"
varying flat float vitality;
varying flat float side_sign;

void vertex() {
    // GPUParticles stores the random particle scale in its instance basis.
    vec3 world = MODEL_MATRIX[3].xyz;
    float scale = length(MODEL_MATRIX[0].xyz);
    float age = clamp(INSTANCE_CUSTOM.y, 0.0, 1.0);
    side_sign = (INSTANCE_ID % 2 == 0) ? 1.0 : -1.0;
    float ground;
    vec3 ground_normal;
    float edited;
    bool sampled = sample_contact_ground(world.xz, ground, ground_normal, edited);
    if (!sampled) ground = world.y;
    float base = ground;
    float exposure = rain_at_crossing(world.xz, ground);
    // Keep the short ballistic hop attached to the impact, even when the camera races uphill.
    if (sampled || ground != base) {
        float apex = mix(0.036, 0.13, smoothstep(0.6, 1.2, scale));
        world.y = ground + 0.012 + 4.0 * apex * age * (1.0 - age);
    }
    vec3 center = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
    vitality = exposure * smoothstep(0.0, 0.09, age) * (1.0 - smoothstep(0.40, 1.0, age));
    scale *= mix(0.67, 1.0, vitality);
    MODELVIEW_MATRIX = mat4(vec4(scale, 0, 0, 0), vec4(0, scale, 0, 0),
        vec4(0, 0, scale, 0), vec4(center, 1));
}

void fragment() {
    vec2 uv = (UV * 2.0 - 1.0) * vec2(side_sign, 1.0);
    vec2 drop = (uv - vec2(-0.20, 0.11)) * vec2(3.40, 2.75);
    vec2 spray = (uv - vec2(0.39, -0.37)) * vec2(5.50, 4.65);
    if (dot(spray, spray) < dot(drop, drop)) drop = spray;
    float radius = length(drop);
    float feather = clamp(fwidth(radius), 0.08, 0.55);
    float silhouette = 1.0 - smoothstep(1.0 - feather, 1.0, radius);
    // A transparent centre and a curved reflecting rim keep spray legible in daylight and in headlights.
    float z = sqrt(max(0.0, 1.0 - dot(drop, drop)));
    NORMAL = normalize(vec3(drop.x, -drop.y, max(z, 0.06)));
    float rim = 1.0 - z;
    ALBEDO = mix(vec3(0.45, 0.52, 0.60), vec3(0.72, 0.79, 0.88), rim);
    BACKLIGHT = vec3(0.24, 0.29, 0.34) * (0.65 + 0.35 * rim);
    ROUGHNESS = 0.20;
    SPECULAR = 0.42;
    ALPHA = silhouette * mix(0.18, 0.64, rim) * vitality;
}
