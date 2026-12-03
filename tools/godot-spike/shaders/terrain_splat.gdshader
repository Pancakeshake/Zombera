// terrain_splat.gdshader — procedural terrain splat: multi-octave biome grass (dry pasture / lush meadow / verge
// soil), crisper triplanar rock strata on slopes, high-altitude alpine crags/treeline, wet sand + rain puddle glints.
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;
#include "terrain_ground_palette.gdshaderinc"
#include "terrain_turf_sampling.gdshaderinc"
#include "terrain_bedrock.gdshaderinc"
#include "rain_film.gdshaderinc"
#include "rocky_surf.gdshaderinc"
uniform float wetness : hint_range(0.0, 1.0) = 0.0;
uniform vec4 editable_chunk_rects[8];
uniform int editable_chunk_count = 0;
uniform sampler2D landform_map : filter_linear, repeat_disable;
uniform sampler2D meadow_turf : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D meadow_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D meadow_mask : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D soil_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D soil_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D soil_mask : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D gravel_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D gravel_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D gravel_mask : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D sand_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D sand_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D sand_mask : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec2 landform_uv_scale;
uniform sampler2D shore_mask : filter_linear, repeat_disable;
uniform vec4 shore_bounds;
uniform bool far_ground = false;
uniform sampler2D road_bores : filter_nearest, repeat_disable;
uniform sampler2D bore_tiles : filter_nearest, repeat_disable;
uniform vec4 bore_grid;
instance uniform bool has_road_bores = false;
uniform sampler2D near_cells : filter_nearest, repeat_disable;
uniform vec4 near_bounds;
#include "terrain_edit_layers.gdshaderinc"
#include "terrain_inland_banks.gdshaderinc"
varying vec3 v_world_pos;
varying vec3 v_world_norm;

// Triplanar strata noise, periodic per projection (integer cycles over the 256 m tile) so cliff faces tile seamlessly.
float triplanar_rock(vec3 pw, vec3 n) {
	vec3 an = abs(n); vec3 w = an * an; w *= w; w /= (w.x + w.y + w.z);
	vec3 u = mod(pw, 256.0) / 256.0;
	vec2 pv = vec2(90.0, 282.0); vec2 ph = vec2(90.0);
	float x = noise2_tile(u.zy * pv, pv);
	float y = noise2_tile(u.xz * ph, ph);
	float z = noise2_tile(u.xy * pv, pv);
	return x * w.x + y * w.y + z * w.z;
}

// MicroSplat-style height blend: sharpens a linear weight `t` (0..1 toward B) by each layer's heightfield
// (reusing the already-computed mid/micro/strata/macro noise — zero extra octaves) so the taller surface
// punches crisply through the seam: grass tufts poke through dirt/sand, rock strata ledges through grass.
float height_blend(float t, float hA, float hB, float contrast) {
	float a = hA + (1.0 - t);
	float b = hB + t;
	float m = max(a, b) - contrast;
	float wa = max(a - m, 0.0) * (1.0 - t);
	float wb = max(b - m, 0.0) * t;
	return wb / max(wa + wb, 1e-5);
}

#include "terrain_highlands.gdshaderinc"

void vertex() { v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; v_world_norm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz); }

void fragment() {
    if (has_road_bores) {
        ivec2 tile = ivec2(floor(v_world_pos.xz * bore_grid.w) - bore_grid.xy);
        tile.x *= int(bore_grid.z);
        bool in_grid = all(greaterThanEqual(tile, ivec2(0))) && all(lessThan(tile, textureSize(bore_tiles,0)));
        int count = in_grid ? int(texelFetch(bore_tiles,tile,0).r) : 0;
        for (int k = 1; k <= count; k++) {
            int i = int(texelFetch(bore_tiles,tile + ivec2(k,0),0).r);
            vec4 a = texelFetch(road_bores, ivec2(0,i),0);
            vec4 b = texelFetch(road_bores, ivec2(1,i),0);
            vec2 axis = b.xz - a.xz;
            float t = dot(v_world_pos.xz-a.xz,axis)/dot(axis,axis);
            float lateral = length(v_world_pos.xz - (a.xz + t*axis));
            float h = v_world_pos.y - mix(a.y,b.y,t);
            if (t >= 0.0 && t <= 1.0 && lateral <= a.w && h > -0.35) {
                // An open cutting is excavated to daylight. Its edge lies inside the concrete coping.
                if (b.w < 0.0) discard;
                float arch = 3.4 + (b.w - 3.4)*sqrt(max(0.0, 1.0 - pow(lateral/a.w,2.0)));
                if (h <= arch + 0.15) discard;
            }
        }
    }
    if (landscaped_chunk) {
        for (int i = 0; i < hole_count; i++) {
            vec4 r = hole_rects[i];
            if (all(greaterThanEqual(v_world_pos.xz, r.xy)) && all(lessThanEqual(v_world_pos.xz, r.zw))) discard;
        }
    } else if (has_edits && is_edited_cell(v_world_pos.xz)) {
        discard;
    }
	for (int i = 0; i < editable_chunk_count; i++) {
		vec4 r = editable_chunk_rects[i];
		if (v_world_pos.x >= r.x && v_world_pos.x <= r.z && v_world_pos.z >= r.y && v_world_pos.z <= r.w) { discard; }
	}
    if (far_ground) {
        // Overlap the near meshes by one far grid cell to close the LOD boundary.
        vec2 nuv = (v_world_pos.xz - near_bounds.xy) * near_bounds.zw;
        vec2 pad = 16.0 * near_bounds.zw;
        float covered = min(
            min(textureLod(near_cells, nuv + vec2(pad.x, 0.0), 0.0).r, textureLod(near_cells, nuv - vec2(pad.x, 0.0), 0.0).r),
            min(textureLod(near_cells, nuv + vec2(0.0, pad.y), 0.0).r, textureLod(near_cells, nuv - vec2(0.0, pad.y), 0.0).r));
        if (covered > 0.5) discard;
    }
    vec3 ground_normal = normalize(v_world_norm);
    // World coordinates keep regional colour continuous over the entire mountain chain.
    float regional = 0.66 * noise2_tile(v_world_pos.xz / 244.0, vec2(1024.0))
        + 0.34 * noise2_tile(v_world_pos.xz / 87.0 + 17.0, vec2(1024.0));
    vec3 dpx = dFdx(v_world_pos);
    vec3 dpy = dFdy(v_world_pos);
    float footprint_m = max(length(dpx), length(dpy));
    float resolved = 1.0 - smoothstep(0.10, 0.60, footprint_m);
    vec4 highland = vec4(0.0);
    float talus = 0.0, bedrock = 0.0, ledge_height = 0.0, stone_tone = 1.0;
    if (v_world_pos.y > 65.0) {
        highland = highland_surface(v_world_pos, ground_normal, regional, footprint_m, talus, bedrock, ledge_height, stone_tone);
    }
    float alpine = highland.a;
    vec4 bank = inland_bank(v_world_pos, ground_normal, regional);
    float slope = 1.0 - clamp(ground_normal.y, 0.0, 1.0);
    vec4 coast_field = alpine < 1.0 ? read_coast(shore_mask, shore_bounds, v_world_pos.xz) : vec4(0.0);
    float shore = coast_field.r;
    vec4 coast = terrain_beach(v_world_pos, ground_normal, coast_field, TIME) * (1.0 - bank.w);
    float outcrop = clamp(UV2.x, 0.0, 1.0);
    if (outcrop > 0.0) {
        coast.x *= 1.0 - outcrop;
        coast.w = max(coast.w,outcrop);
        coast.y = max(coast.y,outcrop * coast_rock_wet(v_world_pos,ground_normal,coast_field,TIME));
    }
    float beach = coast.x;
    float margin = max(coast.y, bank.y);
    float wet = max(wetness * 0.65, max(coast.y, bank.y * 0.55));
    float damp_shade = terrain_damp_albedo(wet, margin);
    float relief_height = ledge_height * alpine;
    vec3 ledge_gradient = terrain_relief_gradient(dpx, dpy, ground_normal, dFdx(relief_height), dFdy(relief_height));
    vec3 macro_normal = normalize(ground_normal - clamp(ledge_gradient, vec3(-0.38), vec3(0.38)));
    TerrainTurfUV ground_uv = terrain_turf_projection(v_world_pos.xz, dpx.xz, dpy.xz);
    float cdist = distance(CAMERA_POSITION_WORLD, v_world_pos);
    float detail_fade = far_ground ? 1.0 : smoothstep(200.0, 420.0, cdist);
    vec3 turf = vec3(0.073);
    if (alpine < 1.0 || (detail_fade < 1.0 && bedrock < 1.0)) turf = terrain_turf_color(meadow_turf, ground_uv);
    vec3 landscape = highland.rgb;
    float far_roughness = mix(0.92, 0.56, wetness);
    float far_specular = 0.20;
    if (detail_fade > 0.0) {
        if (alpine < 1.0) {
            vec3 meadow = mix(far_forest, mix(grass_color_b, grass_dry, 0.40), regional);
            meadow = terrain_turf_pigment(meadow, turf, regional);
            if (coast.w > 0.0) {
                vec3 rock = textureLod(bedrock_albedo,vec2(0.5),16.0).rgb;
                meadow = mix(meadow,rock * coastal_bedding(v_world_pos, footprint_m),coast.w);
                far_roughness = mix(far_roughness,mix(0.84,0.31,coast.y),coast.w);
            }
            if (beach > 0.0) {
                // The coarsest authored mip keeps the sand's average colour through the detail fade.
                vec3 sand = mix(sand_color, textureLod(sand_albedo, vec2(0.5), 16.0).rgb, 0.87);
                sand = mix(sand, textureLod(gravel_albedo, vec2(0.5), 16.0).rgb, coast.z);
                meadow = mix(meadow, sand, beach);
                far_roughness = mix(far_roughness, mix(mix(0.76, 0.48, wetness), 0.28, coast.y), beach);
                far_specular = mix(far_specular, mix(0.18, 0.50, wet), beach);
            }
            landscape = mix(meadow, highland.rgb, alpine);
        }
        landscape = mix(landscape, mix(dirt_color, weathered_stone, 0.68 * bank.z), bank.x);
        landscape *= mix(mix(1.0, 0.72, max(wetness, bank.y)), damp_shade, max(beach,coast.w));
    }
    if (detail_fade >= 1.0) {
        ALBEDO = landscape;
        NORMAL = normalize(mat3(VIEW_MATRIX) * macro_normal);
        ROUGHNESS = far_roughness;
        SPECULAR = far_specular;
        AO = 1.0;
        METALLIC = 0.0;
	} else {
		vec2 u = mod(v_world_pos.xz, 256.0) / 256.0;
		float macro = regional;
		float mid = 0.5;
		if (alpine < 1.0) mid = mix(fbm_tile(u * 28.0, vec2(28.0)), mid, alpine);
		float micro = mix(noise2_tile(u * 320.0, vec2(320.0)), 0.5, smoothstep(0.22, 0.82, footprint_m));
		float rock_mask = max(coast.w, smoothstep(0.30, 0.52, slope + (mid - 0.5) * 0.08));
		float dirt_mask = smoothstep(0.05, 0.18, slope) * (1.0 - rock_mask * 0.7);
		float strata = 0.5, bare_rock = 0.0;
		vec3 col = vec3(0.0);
		vec4 material_mask = vec4(0.0, 1.0, 0.0, 0.12);
		vec2 detail_xy = vec2(0.0);
		if (alpine * bedrock < 1.0 && beach < 1.0) {
			detail_xy = terrain_resolved_detail(meadow_normal, ground_uv, resolved);
			material_mask = terrain_layer_mask(meadow_mask, ground_uv);
		}
		float dry_roughness = 1.0 - material_mask.a;
		// Fully alpine pixels have no contribution from the lowland colour layers.
		if (alpine < 1.0 && beach < 1.0) {
			macro = terrain_macro(u);
			float biome = fbm_tile(u * 2.0, vec2(2.0));
			vec3 grass = terrain_meadow(u, macro, biome, shore);
			// S1-PASS16: coastal marram-dune belt — pale dry dune grass just above the wet sand, easing into lush lawn by
			// ~4.2 m (continuous smoothstep, zero hash) so the shoreline reads as one dune gradient, not a hard contour ring.
			float dune = smoothstep(1.6, 2.6, v_world_pos.y) * (1.0 - smoothstep(3.2, 4.2, v_world_pos.y)) * (1.0 - rock_mask) * (1.0 - beach) * smoothstep(0.01, 0.18, shore);
			grass = mix(grass, grass_dry, dune * 0.45);
			grass *= 0.86 + 0.26 * mid + 0.06 * micro;
			grass = terrain_turf_pigment(grass, turf, macro);
			grass = mix(grass, dirt_color * (0.9 + 0.2 * macro), smoothstep(0.04, 0.14, slope) * 0.40);
			float soil_weight = height_blend(dirt_mask * 0.72, mid, macro, 0.25);
			col = grass;
			if (soil_weight > 0.0) {
				vec3 loam = terrain_turf_color(soil_albedo, ground_uv);
				col = mix(col, mix(dirt_color, loam, 0.88) * (0.88 + 0.24 * mid), soil_weight);
				vec4 soil = terrain_layer_mask(soil_mask, ground_uv);
				material_mask = mix(material_mask, soil, soil_weight);
				// The mud slot depicts saturated earth. Dry soil has a rougher surface.
				dry_roughness = mix(dry_roughness, mix(1.0 - soil.a, 0.83, 0.73), soil_weight);
				detail_xy = mix(detail_xy, terrain_resolved_detail(soil_normal, ground_uv, resolved), soil_weight);
			}
			// Broad rock strata only matter where the grassy weathering layer breaks down.
			if (slope > 0.23) {
				strata = triplanar_rock(v_world_pos, ground_normal);
			}
			vec3 rock = rock_color * (0.66 + 0.57 * strata);
			bare_rock = height_blend(rock_mask, mid, strata, 0.22);
			col = mix(col, rock, bare_rock);
			// S1-PASS10/14: steep cliff strata math — flat inland grass (slope<=0.25) skips the sin/fbm taps entirely.
			float cliffFace = 0.0;
			if (slope > 0.25) {
				cliffFace = smoothstep(0.45, 0.62, slope);
				float strataBand = 0.5 + 0.5 * sin(v_world_pos.y * 2.3 + strata * 4.0);
				col = mix(col, col * mix(vec3(0.80, 0.76, 0.70), vec3(1.06, 1.03, 0.98), smoothstep(0.42, 0.58, strataBand)), cliffFace * 0.5);
				float seamTone = smoothstep(0.38, 0.62, fbm_tile(u * 16.0 + 9.0, vec2(16.0)) + (strata - 0.5) * 0.30);
				col = mix(col, col * mix(vec3(1.10, 1.00, 0.80), vec3(0.72, 0.70, 0.68), seamTone), cliffFace * 0.32);
			}
			// S1-PASS5: cool moss/olive lichen pockets tucked into shaded upward-angled rock shelves (not sheer faces).
			float moss = rock_mask * smoothstep(0.2, 0.65, v_world_norm.y) * smoothstep(0.45, 0.75, fbm_tile(u * 9.0 + 4.0, vec2(9.0)));
			col = mix(col, vec3(0.16, 0.22, 0.12), moss * 0.45);
		}
		strata = mix(strata, 0.5, alpine);
		// Crisp scree/talus gravel apron on the grass->cliff transition (slope 0.34..0.68).
		float scree = smoothstep(0.34, 0.50, slope) * (1.0 - smoothstep(0.58, 0.68, slope)) * (1.0 - rock_mask * 0.5);
        float turf_grain = clamp(sqrt(dot(turf, vec3(0.213, 0.715, 0.072)) / 0.073), 0.64, 1.40);
        vec3 highland_detail = highland.rgb * turf_grain * (0.90 + 0.13 * mid + 0.12 * strata);
        col = mix(col, highland_detail, alpine);
		float stone_cover = max(outcrop,mix(bare_rock, bedrock, alpine));
		vec3 rock_detail = vec3(0.0);
		detail_xy *= 1.0 - stone_cover;
		if (stone_cover > 0.0 && beach < 1.0) {
			// Slowly shifting beds break the four-metre repeat without bending individual cracks.
			vec3 offset = vec3(regional * 11.0, mix(macro, regional, alpine) * 3.0, regional * -7.0);
			BedrockSurface stone = terrain_bedrock(v_world_pos + offset, dpx, dpy, ground_normal, resolved > 0.0);
			if (coast.w > 0.0) stone.color *= mix(vec3(1.0),coastal_bedding(v_world_pos,footprint_m),coast.w);
			col = mix(col, stone.color * (0.84 + 0.19 * regional + 0.13 * strata) * mix(1.0, stone_tone, alpine), stone_cover);
			dry_roughness = mix(dry_roughness, 1.0 - stone.mask.a, stone_cover);
			material_mask = mix(material_mask, stone.mask, stone_cover);
			rock_detail = stone.detail * stone_cover;
		}
		float loose_stone = mix(scree * 0.72, talus, alpine) * (1.0-outcrop);
		if (loose_stone > 0.0 && beach < 1.0) {
			vec3 gravel = terrain_turf_color(gravel_albedo, ground_uv);
			col = mix(col, gravel * (0.86 + 0.24 * mid), loose_stone);
			vec4 grain_mask = terrain_layer_mask(gravel_mask, ground_uv);
			material_mask = mix(material_mask, grain_mask, loose_stone);
			dry_roughness = mix(dry_roughness, 1.0 - grain_mask.a, loose_stone);
			detail_xy = mix(detail_xy, terrain_resolved_detail(gravel_normal, ground_uv, resolved), loose_stone);
		}
		if (beach > 0.0) {
			vec3 sand = terrain_turf_color(sand_albedo, ground_uv);
			vec4 sand_data = terrain_layer_mask(sand_mask, ground_uv);
			vec2 grains = terrain_resolved_detail(sand_normal, ground_uv, resolved);
			sand = mix(sand_color, sand, 0.87);
			if (coast.z > 0.01) {
				sand = mix(sand, terrain_turf_color(gravel_albedo,ground_uv), coast.z);
				sand_data = mix(sand_data, terrain_layer_mask(gravel_mask,ground_uv), coast.z);
				grains = mix(grains, terrain_resolved_detail(gravel_normal,ground_uv,resolved), coast.z);
			}
			// Low submerged sand ridges align with the swash and disappear below pixel resolution.
			float rippled = coast.y * (1.0 - coast.z) * (1.0 - smoothstep(0.035,0.15,footprint_m));
			if (rippled > 0.01) {
				float shift = noise2_tile(v_world_pos.xz / 1.65, vec2(4096.0));
				float crest = sin(coast_inland(coast_field) * 19.0 + 7.0 * shift);
				grains += (coast_field.gb * 2.0 - 1.0) * crest * rippled * 0.19;
			}
			col = mix(col, sand * (0.92 + 0.16 * mid), beach);
			dry_roughness = mix(dry_roughness, 1.0 - sand_data.a, beach);
			detail_xy = mix(detail_xy, grains, beach);
			material_mask = mix(material_mask, sand_data, beach);
		}
		if (bank.x > 0.0) {
			deposit_bank(bank, ground_uv, resolved, col, detail_xy, material_mask, dry_roughness);
			rock_detail *= 1.0 - bank.x;
		}
		col *= 0.92 + 0.16 * micro;
		// Crevices attenuate indirect light. Sun, moon and local lights retain their own directions.
		float crevice = smoothstep(0.34, 0.62, slope) * (1.0 - smoothstep(0.34, 0.52, strata));
		float cavity = material_mask.g * (1.0 - crevice * 0.42);
		// A shallow film gathers in flat hollows. Short grass protrudes through its edge.
		float puddle = 0.0;
		// Standing water drains on grades between about 3 and 8 percent.
		float grade_sq = dot(ground_normal.xz, ground_normal.xz);
		if (wetness > 0.35 && grade_sq < 0.0064) {
			float basin = fbm_tile(u * 12.0 + 7.0, vec2(12.0));
			float crest = mix(0.77, 0.58, wetness) + (micro - 0.5) * 0.06;
			puddle = smoothstep(crest - 0.06, crest + 0.02, basin)
				* smoothstep(0.35, 0.72, wetness) * (1.0 - smoothstep(0.0009, 0.0064, grade_sq));
		}
		col *= damp_shade * mix(1.0, 0.67, puddle);
		ALBEDO = mix(clamp(col, vec3(0.0), vec3(0.92)), landscape, detail_fade);
		float damp_roughness = mix(clamp(1.0 - material_mask.a, 0.23, 0.54), 0.44, stone_cover);
		// Dry fibres and mineral grains scatter the highlight beyond the relief
		// captured in a texel. Water fills those gaps and restores the film response.
		float grain_scatter = mix(0.42, 0.28, stone_cover);
		float dry_finish = sqrt(mix(dry_roughness * dry_roughness, 1.0, grain_scatter));
		ROUGHNESS = mix(dry_finish, damp_roughness, wetness);
		ROUGHNESS = mix(ROUGHNESS, 0.39, bank.y);
		ROUGHNESS = mix(ROUGHNESS, 0.28, coast.y);
		ROUGHNESS = mix(ROUGHNESS, 0.10, puddle);
		SPECULAR = mix(mix(0.18, 0.25, stone_cover), 0.50, max(wet, puddle));
		AO = mix(cavity, 1.0, max(puddle, detail_fade));
		METALLIC = material_mask.r * (1.0 - max(puddle, detail_fade));

		float hgt = mid * 0.40 + strata * smoothstep(0.25, 0.45, slope) * 0.21;
		vec3 surfGrad = clamp(terrain_relief_gradient(dpx, dpy, ground_normal, dFdx(hgt), dFdy(hgt)), vec3(-0.08), vec3(0.08));
		float bumpAmt = mix(0.6, 1.5, max(rock_mask, alpine * 0.6)) * (1.0 - puddle);
		// Project the library relief onto the terrain tangent plane; the mesh needs no UV tangents.
		vec3 detail = vec3(detail_xy.x, 0.0, detail_xy.y) * (1.0 - 0.55 * coast.y) + rock_detail * (1.0 - loose_stone) * (1.0 - beach);
		detail -= ground_normal * dot(ground_normal, detail);
		vec3 pn = normalize(macro_normal - bumpAmt * surfGrad + detail * (0.65 * resolved * (1.0 - puddle)));
		if (puddle > 0.0) {
			vec3 film_normal = puddle_normal(v_world_pos.xz, footprint_m, TIME);
			pn = normalize(mix(pn, film_normal, puddle * 0.9));
		}
		NORMAL = normalize((VIEW_MATRIX * vec4(mix(pn, macro_normal, detail_fade), 0.0)).xyz);
        ROUGHNESS = mix(ROUGHNESS, far_roughness, detail_fade);
        SPECULAR = mix(SPECULAR, far_specular, detail_fade);
	}
    if (landscaped_chunk && COLOR.b > 0.0) {
        apply_edited_soil(ground_uv, v_world_pos, ground_normal, COLOR, dpx, dpy, mat3(VIEW_MATRIX),
            ALBEDO, ROUGHNESS, SPECULAR, AO, METALLIC, NORMAL);
    }
    if (outcrop > 0.0 && v_world_pos.y < 2.65) {
        vec2 wash = surf_face(v_world_pos,ground_normal,coast_field,TIME,footprint_m)*outcrop;
        ALBEDO = mix(ALBEDO*(1.0-0.16*wash.y),vec3(0.76,0.83,0.81),wash.x);
        ROUGHNESS = mix(mix(ROUGHNESS,min(ROUGHNESS,0.27),wash.y),0.64,wash.x);
    }
}
