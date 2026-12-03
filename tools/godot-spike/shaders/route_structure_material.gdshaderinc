// Common material response for crossings and their covered surfaces.
uniform sampler2D surface_color : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D surface_normal : hint_normal, repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D surface_mask : repeat_enable, filter_linear_mipmap_anisotropic;
uniform bool carriageway = false;
global uniform float contact_ground_wetness;
#include "rain_film.gdshaderinc"

// Fraction of a pixel interval covered by a stripe, including subpixel road paint.
float stripe_coverage(float offset, float half_width, float footprint) {
    float half_pixel = 0.5 * footprint;
    return clamp((min(offset + half_pixel, half_width) - max(offset - half_pixel, -half_width)) / footprint, 0.0, 1.0);
}

// Integrated painted length of the repeating 3 m dash and 6 m gap.
float dash_length(float station) {
    return floor(station / 9.0) * 3.0 + min(mod(station, 9.0), 3.0);
}

void fragment() {
    vec4 mask = texture(surface_mask, UV);
    vec3 albedo = texture(surface_color, UV).rgb;
    float roughness = 1.0 - mask.a;
    float specular = 0.5;
    if (carriageway) {
        albedo *= vec3(0.47,0.47,0.55);
        // UV2.x measures signed metres from the center; UV2.y measures metres from the edge.
        float across = max(fwidth(UV2.x), 0.001);
        float edge = stripe_coverage(UV2.y - 0.38, 0.05, max(fwidth(UV2.y), 0.001));
        float center = stripe_coverage(UV2.x, 0.065, across);
        float along = max(fwidth(UV.y * 4.0), 0.001);
        float station = mod(UV.y * 4.0, 9.0);
        float dash = clamp((dash_length(station + 0.5 * along) - dash_length(station - 0.5 * along)) / along, 0.0, 1.0);
        float twin = stripe_coverage(UV2.x - 0.13, 0.055, across) + stripe_coverage(UV2.x + 0.13, 0.055, across);
        albedo = mix(albedo, vec3(0.64, 0.63, 0.56), max(edge, center * dash * (1.0-COLOR.r)) * 0.88);
        albedo = mix(albedo, vec3(0.78, 0.55, 0.075), twin * COLOR.r * 0.88);
        float film = clamp(contact_ground_wetness, 0.0, 1.0);
#ifdef COVERED_TUNNEL
        // Driving rain reaches the mouths. Its reach scales with the opening size.
        float depth = max(0.0, min(portal_distance.x, portal_distance.y));
        film *= 1.0 - smoothstep(0.0, 1.5 * tunnel_span.w, depth);
#endif
        apply_rain_film(albedo, roughness, specular, film, 0.0);
    }
    ALBEDO = albedo;
    NORMAL_MAP = texture(surface_normal, UV).rgb;
    METALLIC = mask.r;
    AO = mask.g;
    ROUGHNESS = roughness;
    SPECULAR = specular;
#ifdef COVERED_TUNNEL
    // The sky still contributes indirect light, even where direct sunlight cannot reach.
    AO *= mix(0.24, 1.0, portal_sky());
    RADIANCE = vec4(vec3(0.0), 0.85 * (1.0 - portal_sky()));
    if (delineator) {
        float band = fract(plate_uv.y * 3.0 + plate_uv.x * 0.72);
        float aa = min(0.15, max(fwidth(band), 0.01));
        float stripe = smoothstep(0.18-aa,0.18+aa,band)*(1.0-smoothstep(0.67-aa,0.67+aa,band));
        float inset = min(min(plate_uv.x, 1.0-plate_uv.x), min(plate_uv.y, 1.0-plate_uv.y));
        float paint = stripe * smoothstep(0.025,0.05,inset);
        ALBEDO = mix(vec3(0.035), vec3(0.85,0.55,0.12), paint) * mix(vec3(0.85), albedo, 0.17);
        ROUGHNESS = mix(0.65,0.23, paint);
        METALLIC *= 1.0 - paint;
    }
    EMISSION = ALBEDO * fixture_irradiance();
    if (luminaire) {
        float bezel = min(min(lamp_uv.x,1.0-lamp_uv.x)*2.0,min(lamp_uv.y,1.0-lamp_uv.y));
        float lens = smoothstep(0.060,0.105,bezel);
        ALBEDO = mix(vec3(0.08),vec3(0.80,0.77,0.65),lens);
        EMISSION = lens * (grid_power ? vec3(2.50,2.15,1.76) : vec3(1.10,0.55,0.18));
        METALLIC *= 1.0-lens;
    }
#endif
}

