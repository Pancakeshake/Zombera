// apron_wet.gdshader — per-instance apron/plinth base colour + subtle dry concrete grain + dark rain puddles.
// albedo_tint carries the material AlbedoColor; COLOR.rgb carries the per-instance concrete/driveway/patio/shed/
// loam colour for vertex-coloured MultiMeshes (use_vertex_color = 1). Missing the COLOR.rgb multiply in R41 turned
// every sidewalk/driveway/patio/shed/veg-bed/apron snow-white (01 #2, 02 #4, 06 #10/#11, 07 #12, 08 #13).
// Dry adds faint concrete micro-grain + joint lines. Storm (> 0.1) makes paving DARKER than dry with ZERO emission,
// confining a cool grey-blue specular sky sheen to irregular standing-water puddles only — never snow-white.
shader_type spatial;
render_mode specular_schlick_ggx;

#include "rain_film.gdshaderinc"
#include "terrain_contact_surface.gdshaderinc"

uniform vec4 albedo_tint : source_color = vec4(0.46, 0.44, 0.41, 1.0);
uniform float base_roughness : hint_range(0.0, 1.0) = 0.95;
uniform float base_metallic : hint_range(0.0, 1.0) = 0.0;
uniform float rain_wetness : hint_range(0.0, 1.0) = 0.0;
uniform float use_vertex_color = 1.0; // 1 for VertexColorUseAsAlbedo MultiMeshes, 0 for plain-tint plinths

varying vec3 v_wpos;
varying vec3 v_wnorm;
varying float v_locY;
varying vec2 v_slab_m;
varying float v_form_run_m;

float hash21(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}

// Period-wrapped value noise so mod(v_wpos.xz, 256.0) tiles with no 256 m seam.
float pnoise(vec2 p, float period) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	vec2 i0 = mod(i, period);
	vec2 i1 = mod(i + 1.0, period);
	float a = hash21(vec2(i0.x, i0.y));
	float b = hash21(vec2(i1.x, i0.y));
	float c = hash21(vec2(i0.x, i1.y));
	float d = hash21(vec2(i1.x, i1.y));
	return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

float pfbm(vec2 p, float period) {
	float v = 0.0;
	float a = 0.5;
	float per = period;
	for (int i = 0; i < 4; i++) {
		v += a * pnoise(p, per);
		p *= 2.0;
		per *= 2.0;
		a *= 0.5;
	}
	return v;
}

// Integrate a repeating narrow groove over the footprint of the pixel.
vec2 apron_joint_coverage(vec2 phase, vec2 span, vec2 width) {
	vec2 extent = max(span, width);
	vec2 centre = fract(phase) - 0.5 + 0.5 * width;
	vec2 lo = centre - extent * 0.5, hi = centre + extent * 0.5;
	return clamp(((floor(hi) - floor(lo)) * width + min(fract(hi), width) - min(fract(lo), width)) / extent, 0.0, 1.0);
}

void vertex() {
	v_wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_wnorm = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	v_slab_m = VERTEX.xz * vec2(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[2].xyz));
	vec2 tangent = vec2(v_wnorm.z, -v_wnorm.x);
	vec3 local_offset = mat3(MODEL_MATRIX) * VERTEX;
	v_form_run_m = dot(local_offset.xz, tangent) / max(length(tangent), 0.001);
	// shortcut: object-local height assumes plinth mesh origin sits at its base; upgrade if a base-Y uniform arrives.
	v_locY = VERTEX.y;
}

void fragment() {
	// Per-instance base colour: albedo_tint (material AlbedoColor) * COLOR.rgb (per-instance concrete/loam/etc).
	// use_vertex_color = 0 ignores COLOR so plain-tint plinths keep their exact AlbedoColor.
	vec3 col = albedo_tint.rgb * mix(vec3(1.0), COLOR.rgb, use_vertex_color);
	float rough = base_roughness;
	float spec = 0.5;
	float metal = base_metallic;

	vec2 w = mod(v_wpos.xz, 256.0);
	// S1-PASS3: camera-distance close-up gate for crisp foreground concrete aggregate pits & micro-relief.
	float cdist = distance(CAMERA_POSITION_WORLD, v_wpos);
	float close = 1.0 - smoothstep(4.0, 38.0, cdist);
	float pit = 0.78; // S1-PASS24 default = no effect when LOD-gated out
	if (cdist < 55.0) {
		pit = pnoise(w * 40.0, 10240.0);
	}
	col *= 1.0 - close * smoothstep(0.78, 0.95, pit) * 0.05; // S1-PASS7: gentle foreground pit shading, no static speckle

	// Subtle finished-concrete micro-grain (+/-4% luminance) + faint recessed expansion-joint lines on a 2 m grid,
	// so dry plinths/sidewalks read as architectural concrete, never flat plaster (02 #4); night stays dark (08 #13).
	float grain = pfbm(w * 3.0, 256.0) - 0.5;
	vec2 slab_phase = v_slab_m * 0.5, slab_span = fwidth(slab_phase);
	vec2 form_phase = vec2(v_form_run_m / 1.45, v_wpos.y * 0.5);
	vec2 form_span = fwidth(form_phase);
	float up = smoothstep(0.7, 0.85, v_wnorm.y);
	vec2 groove = apron_joint_coverage(slab_phase, slab_span, vec2(0.008));
	float joint = (groove.x + groove.y - groove.x * groove.y) * up;
	col *= 1.0 + grain * 0.08;
	col *= 1.0 - joint * 0.08; // S1-PASS18: softer slab-joint shadow line
	// S1-PASS10: warm weathered aggregate drift (+/-0.035) + damp moss/soil settled into the expansion-joint grooves.
	float warmAgg = pnoise(w * 6.0 + vec2(13.0, 7.0), 1536.0) - 0.5;
	col *= vec3(1.0 + warmAgg * 0.035, 1.0 + warmAgg * 0.018, 1.0 - warmAgg * 0.02);
	col = mix(col, col * vec3(0.72, 0.80, 0.62), joint * 0.28);
	rough = clamp(base_roughness + grain * 0.045, 0.86, 0.95);
	// Fine broom grooves run along the pour. Fade their contrast when a pixel
	// covers one bristle group, retaining the mean concrete finish at a distance.
	vec2 broom_uv = v_slab_m * vec2(56.0, 2.0);
	float broom_detail = 1.0 - smoothstep(0.28, 0.95, fwidth(broom_uv.x));
	float broom = 0.5;
	if (up * broom_detail > 0.0) {
		float drift = pnoise(v_slab_m * 2.5, 256.0);
		broom = mix(0.5, pnoise(broom_uv + vec2(drift * 1.8,0.0), 256.0), broom_detail);
	}
	col *= 1.0 - up * (0.025 + (broom - 0.5) * 0.08);
	rough = mix(rough, clamp(rough + (broom - 0.5) * 0.10, 0.80, 0.96), up);
	// S1-PASS5: soft bevel micro-shadow flanking each 2 m expansion joint so grooves read recessed, not a flat dark line.
	vec2 bevel = apron_joint_coverage(slab_phase, slab_span, vec2(0.065));
	float jBevel = bevel.x + bevel.y - bevel.x * bevel.y;
	col *= 1.0 - up * (jBevel - joint) * 0.08;
	// S1-PASS13: faint oil/rubber tire-polish wear on up-facing paving — smooth low-freq patches read as
	// trafficked driveway centres. Dry paving stays matte (EMISSION=0 + COLOR.rgb multiply kept above).
	float wear = smoothstep(0.55, 0.78, pnoise(w * 0.9 + vec2(5.0, 19.0), 256.0));
	col *= 1.0 - up * wear * 0.06;
	rough = mix(rough, clamp(rough - 0.06, 0.78, 0.95), up * wear * 0.5);
	// S1-PASS16: sun-bleached sidewalk — broad pour-to-pour aggregate brightness drift + faint weathered patina
	// creeping in from the 2 m slab borders so adjacent sidewalk panels read as distinct aged concrete (COLOR.rgb mult).
	float agg = pnoise(w * 0.4 + vec2(23.0, 31.0), 256.0) - 0.5;
	col *= 1.0 + up * agg * 0.05;
	vec2 dirt_band = apron_joint_coverage(slab_phase, slab_span, vec2(0.14));
	float curbEdge = dirt_band.x + dirt_band.y - dirt_band.x * dirt_band.y;
	col *= 1.0 - up * (curbEdge - joint) * 0.05;
	// S1-PASS30: faint damp shoulder darkening where paving meets the curb/driveway edge, even dry.
	col *= 1.0 - up * curbEdge * 0.03;
	// R43-C3 (02 #4): vertical cast-concrete formwork on plinth side faces (abs(v_wnorm.y) < 0.5) so exposed
	// faces read as architectural concrete, not blank. Grain uses height v_wpos.y to break the flat wall in 2D.
	float faceV = 1.0 - smoothstep(0.42, 0.5, abs(v_wnorm.y));
	if (faceV > 0.001) {
		vec2 form = apron_joint_coverage(form_phase, form_span, vec2(0.012, 0.009));
		float fgrain = pfbm(vec2(v_form_run_m, v_wpos.y) * 6.0, 256.0) - 0.5;
		// Crisp darker damp/weathering line along the bottom 0.18 m where the plinth meets the sidewalk (02 #3).
		float dampBase = 1.0 - smoothstep(0.0, 0.18, v_locY);
		col *= 1.0 + faceV * (fgrain * 0.12 - form.x * 0.18 - form.y * 0.11 - dampBase * 0.16);
		rough = mix(rough, clamp(0.87 + fgrain * 0.14, 0.80, 0.94), faceV);
	}

	// Rain gathers in low patches of upward-facing slabs and along their joints.
	float pixel_m = max(length(dFdx(v_wpos.xz)), length(dFdy(v_wpos.xz)));
	float film = smoothstep(0.1, 0.95, rain_wetness) * up;
	if (film > 0.0) {
		float hollow = pfbm(w * 0.625 + vec2(11.0, 7.0), 160.0);
		float level = smoothstep(0.965, 0.998, normalize(v_wnorm).y);
		float pool = level * smoothstep(0.47, 0.64, hollow + joint * 0.06);
		apply_rain_film(col, rough, spec, film, pool);
		col *= mix(vec3(1.0), vec3(0.92, 0.95, 0.90), curbEdge * film);
		metal *= 1.0 - film * pool;
		vec3 water_normal = mat3(VIEW_MATRIX) * puddle_normal(v_wpos.xz, pixel_m, TIME);
		NORMAL = normalize(mix(NORMAL, water_normal, film * pool));
	}

	// S1-PASS7: silky matte concrete — removed the dFdx/dFdy micro-relief (it ran on high-freq pnoise pits and
	// aliased to black/white static on plinths up close). Gentle albedo grain above carries the tactile read instead.
	if (abs(v_wnorm.y) < 0.75) {
		apply_terrain_contact(v_wpos, v_wnorm, 0.24, rain_wetness, mat3(VIEW_MATRIX), col, rough, metal, NORMAL);
	}
	ALBEDO = col;
	EMISSION = vec3(0.0); // never emit: emission was what made wet paving glow snow-white (07 #12, 08 #13)
	ROUGHNESS = rough;
	SPECULAR = spec;
	METALLIC = metal;
}
