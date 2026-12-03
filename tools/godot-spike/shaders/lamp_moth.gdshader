shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_disabled;

varying float outer_wing;
varying flat float fleck;
void vertex() {
    float fold = mix(-0.28, 1.12, INSTANCE_CUSTOM.r);
    outer_wing = abs(VERTEX.x) * 2.0;
    fleck = INSTANCE_CUSTOM.g;
    VERTEX.y += abs(VERTEX.x) * sin(fold);
    VERTEX.x *= cos(fold);
}

uniform vec3 wing_color : source_color = vec3(0.88, 0.82, 0.67);
uniform vec3 wing_tip : source_color = vec3(0.58, 0.46, 0.35);
void fragment() {
    // The two wing meshes have mirrored winding. Light the visible face of
    // the folded plane on either side of the hinge, including its centre vertices.
    vec3 plane = normalize(cross(dFdx(VERTEX), dFdy(VERTEX)));
    NORMAL = dot(plane, VIEW) >= 0.0 ? plane : -plane;
    ALBEDO = mix(wing_color, wing_tip, smoothstep(0.50 + fleck * 0.22, 0.95, outer_wing));
    ROUGHNESS = 1.0;
    BACKLIGHT = ALBEDO * 0.45;
}
