shader_type spatial;
render_mode cull_disabled;

uniform sampler2D albedo_map : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D normal_map : hint_normal, repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D slot_mask : repeat_enable, filter_linear_mipmap_anisotropic;
uniform vec4 finish : source_color = vec4(1.0);
uniform bool wire_fabric = false;
varying vec2 mapped_metres;
varying vec2 panel_metres;
varying vec3 material_u;
varying vec3 material_up;

void vertex() {
    vec3 extent = vec3(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[1].xyz), length(MODEL_MATRIX[2].xyz));
    vec3 p = VERTEX * extent;
    panel_metres = p.zy;
    // Fence prototypes are stretched from centimetres of thickness to metres of run.
    // Choose the projection on the fitted face, then build a frame for its normal map.
    vec3 weight = abs(NORMAL) / max(extent, vec3(0.00001));
    bool top = weight.y >= max(weight.x, weight.z);
    vec3 u = !top && weight.z > weight.x ? vec3(1,0,0) : vec3(0,0,1);
    vec3 v = top ? vec3(1,0,0) : vec3(0,1,0);
    mapped_metres = vec2(dot(p,u), dot(p,v));
    vec3 tangent = cross(v, NORMAL);
    material_u = normalize(mat3(MODELVIEW_MATRIX) * tangent) * sign(dot(tangent, u));
    vec3 normal_view = normalize(MODELVIEW_NORMAL_MATRIX * NORMAL);
    vec3 across = cross(normal_view, material_u);
    material_up = across * sign(dot(across, mat3(MODELVIEW_MATRIX) * -v));
}

void fragment() {
    vec2 uv = mapped_metres * 0.5;
    vec4 mask = texture(slot_mask,uv);
    vec2 relief = texture(normal_map,uv).rg * 2.0 - 1.0;
    float roughness = 1.0 - mask.a;
    if (wire_fabric) {
        // Two woven diagonals bound a 76 by 104 mm diamond. Empty openings neither write depth nor cast a shadow.
        vec2 cell = panel_metres / vec2(0.076, 0.104);
        vec2 bands = vec2(cell.x + cell.y, cell.x - cell.y);
        vec2 offset = fract(bands + 0.5) - 0.5;
        vec2 distance_to_wire = abs(offset);
        vec2 footprint = max(fwidth(bands), vec2(0.001));
        vec2 line = 1.0 - smoothstep(vec2(0.035) - min(footprint*0.5,vec2(0.034)), vec2(0.035) + min(footprint*0.5,vec2(0.10)), distance_to_wire);
        float visible = 1.0 - smoothstep(0.48, 1.45, max(footprint.x,footprint.y));
        ALPHA = max(line.x,line.y) * visible;
        ALPHA_SCISSOR_THRESHOLD = 0.38;
        // Adjacent knots alternate which strand passes in front. Resolve a cylindrical
        // profile only when the wire is wide enough to support a moving highlight.
        bool first = distance_to_wire.x < distance_to_wire.y;
        if (max(distance_to_wire.x,distance_to_wire.y) < 0.035) {
            first = mod(floor(bands.x + 0.5) + floor(bands.y + 0.5),2.0) < 1.0;
        }
        float strand_offset = first ? offset.x : offset.y;
        vec2 across = normalize(vec2(1.0 / 0.076,(first ? -1.0 : 1.0) / 0.104));
        float resolved = 1.0 - smoothstep(0.028,0.12,first ? footprint.x : footprint.y);
        relief = relief * 0.12 + across * clamp(strand_offset / 0.035,-0.9,0.9) * resolved;
        roughness = mix(max(roughness,0.47),roughness,resolved);
    }
    ALBEDO = texture(albedo_map,uv).rgb * mix(vec3(1.0),finish.rgb,mask.b);
    float nz = sqrt(max(0.0, 1.0 - dot(relief,relief)));
    vec3 perturbation = normalize(material_u) * relief.x + normalize(material_up) * relief.y;
    NORMAL = normalize(NORMAL * nz + (FRONT_FACING ? perturbation : -perturbation));
    METALLIC = mask.r;
    ROUGHNESS = roughness;
    AO = mask.g;
}
