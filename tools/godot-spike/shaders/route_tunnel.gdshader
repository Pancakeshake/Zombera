shader_type spatial;

// xy projects local horizontal coordinates onto the graded centreline; z is its length in metres.
// w is the radius of a circular opening with the same area as the portal.
instance uniform vec4 tunnel_span = vec4(0.0, 1.0, 1.0, 4.0);
instance uniform vec2 tunnel_origin = vec2(0.0);
// Half width, vertical rise per metre of bore, entrance altitude, and measured fixture pitch.
instance uniform vec4 tunnel_section = vec4(5.0,0.0,0.0,14.0);
uniform bool delineator = false;
uniform bool luminaire = false;
uniform bool grid_power = true;
varying vec2 portal_distance;
varying vec2 plate_uv;
varying vec3 bore_xyz;
varying vec2 lamp_uv;

void vertex() {
    vec3 world = (MODEL_MATRIX * vec4(VERTEX,1.0)).xyz;
    vec2 local = world.xz - tunnel_origin;
    float station = dot(local, tunnel_span.xy);
    vec2 axis = normalize(tunnel_span.xy);
    bore_xyz = vec3(dot(local,vec2(axis.y,-axis.x)),world.y-tunnel_section.z-station*tunnel_section.y,station);
    lamp_uv = VERTEX.zy + vec2(0.5);
    plate_uv = VERTEX.xy + vec2(0.5);
    portal_distance = vec2(station, tunnel_span.z - station);
}

// Direct spill from the closest pair of wall-mounted bulkheads. The small background term approximates
// one diffuse bounce off the concrete. Both fall off above the walk and away from the fittings.
vec3 fixture_irradiance() {
    float pitch = max(1.0,tunnel_section.w);
    float station = abs(mod(bore_xyz.z,pitch)-pitch*0.5);
    float side = abs(abs(bore_xyz.x) - (tunnel_section.x-0.065));
    vec3 delta = vec3(side,bore_xyz.y-2.42,station*0.75);
    float spill = 1.24 / (1.0 + dot(delta,delta)*0.15);
    float bounce = 0.10*(1.0-smoothstep(2.5,6.0,bore_xyz.y));
    vec3 source = grid_power ? vec3(1.0,0.85,0.68) : vec3(0.48,0.25,0.095);
    return source * (spill+bounce);
}

float portal_sky() {
    vec2 x = max(portal_distance, vec2(0.0)) / tunnel_span.w;
    // Solid angle subtended by each opening. Both ends contribute in a short underpass.
    vec2 visible = vec2(1.0) - x * inversesqrt(vec2(1.0) + x * x);
    return min(visible.x + visible.y, 1.0);
}

#define COVERED_TUNNEL
#include "route_structure_material.gdshaderinc"

void light() {
    float ndl = max(dot(NORMAL, LIGHT), 0.0);
    float direct = ATTENUATION;
    float bounce = 0.0;
    if (LIGHT_IS_DIRECTIONAL) {
        float depth = max(0.0, min(portal_distance.x, portal_distance.y));
        // Keep the roof's real shadow near the mouth. Beyond the portal's reach the
        // sun cannot relight the barrel even after the last shadow cascade ends.
        direct *= 1.0 - smoothstep(tunnel_span.w, 3.5 * tunnel_span.w, depth);
        bounce = 0.16 * portal_sky() * (1.0 - ndl * direct);
    }
    DIFFUSE_LIGHT += LIGHT_COLOR * ((ndl * direct + bounce) / PI);

    // Rough dielectric concrete, asphalt and paint use the same GGX highlight under
    // headlights and sunlight. Only the directional light is limited by the roof.
    vec3 h = normalize(VIEW + LIGHT);
    float ndh = max(dot(NORMAL, h), 0.0);
    float ndv = max(dot(NORMAL, VIEW), 0.001);
    float alpha = max(0.06, ROUGHNESS * ROUGHNESS);
    float a2 = alpha * alpha;
    float denom = ndh * ndh * (a2 - 1.0) + 1.0;
    float distribution = a2 / (PI * denom * denom);
    float k = 0.5 * alpha;
    float geometry = 0.25 / (mix(ndl, 1.0, k) * mix(ndv, 1.0, k));
    float fresnel = 0.04 + 0.96 * pow(1.0 - max(dot(VIEW, h), 0.0), 5.0);
    SPECULAR_LIGHT += LIGHT_COLOR * (SPECULAR_AMOUNT * fresnel * distribution * geometry * ndl * direct);
}
