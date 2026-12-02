// apron_wet.gdshader — per-instance apron/plinth base colour + subtle dry concrete grain + dark rain puddles.
// albedo_tint carries the material AlbedoColor; COLOR.rgb carries the per-instance concrete/driveway/patio/shed/
// loam colour for vertex-coloured MultiMeshes (use_vertex_color = 1). Missing the COLOR.rgb multiply in R41 turned
// every sidewalk/driveway/patio/shed/veg-bed/apron snow-white (01 #2, 02 #4, 06 #10/#11, 07 #12, 08 #13).
// Dry adds faint concrete micro-grain + joint lines. Storm (> 0.1) makes paving DARKER than dry with ZERO emission,
// confining a cool grey-blue specular sky sheen to irregular standing-water puddles only — never snow-white.
shader_type spatial;
render_mode specular_schlick_ggx;

uniform vec4 albedo_tint : source_color = vec4(0.46, 0.44, 0.41, 1.0);
uniform float base_roughness : hint_range(0.0, 1.0) = 0.95;
uniform float base_metallic : hint_range(0.0, 1.0) = 0.0;
uniform float rain_wetness : hint_range(0.0, 1.0) = 0.0;
uniform float use_vertex_color = 1.0; // 1 for VertexColorUseAsAlbedo MultiMeshes, 0 for plain-tint plinths

varying vec3 v_wpos;
varying vec3 v_wnorm;
varying float v_locY;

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

void vertex() {
	v_wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_wnorm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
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
	float close = smoothstep(38.0, 4.0, cdist);
	float pit = 0.78; // S1-PASS24 default = no effect when LOD-gated out
	if (cdist < 55.0) {
		pit = pnoise(w * 40.0, 10240.0);
	}
	col *= 1.0 - close * smoothstep(0.78, 0.95, pit) * 0.05; // S1-PASS7: gentle foreground pit shading, no static speckle

	// Subtle finished-concrete micro-grain (+/-4% luminance) + faint recessed expansion-joint lines on a 2 m grid,
	// so dry plinths/sidewalks read as architectural concrete, never flat plaster (02 #4); night stays dark (08 #13).
	float grain = pfbm(w * 3.0, 256.0) - 0.5;
	float joint = max(smoothstep(0.02, 0.0, abs(fract(w.x * 0.5) - 0.5)),
					  smoothstep(0.02, 0.0, abs(fract(w.y * 0.5) - 0.5)));
	col *= 1.0 + grain * 0.08;
	col *= 1.0 - joint * 0.08; // S1-PASS18: softer slab-joint shadow line
	// S1-PASS10: warm weathered aggregate drift (+/-0.035) + damp moss/soil settled into the expansion-joint grooves.
	float warmAgg = pnoise(w * 6.0 + vec2(13.0, 7.0), 1536.0) - 0.5;
	col *= vec3(1.0 + warmAgg * 0.035, 1.0 + warmAgg * 0.018, 1.0 - warmAgg * 0.02);
	col = mix(col, col * vec3(0.72, 0.80, 0.62), joint * 0.28);
	rough = clamp(base_roughness + grain * 0.045, 0.86, 0.95);
	// Brushed-concrete broom finish: fine anisotropic striations across up-facing paving (period stays integer -> seamless).
	float up = smoothstep(0.7, 0.85, v_wnorm.y);
	float broom = pnoise(vec2(w.x, w.y * 0.12) * 8.0, 2048.0);
	col *= 1.0 - up * broom * 0.05;
	rough = mix(rough, clamp(rough + (broom - 0.5) * 0.06, 0.80, 0.96), up);
	// S1-PASS5: soft bevel micro-shadow flanking each 2 m expansion joint so grooves read recessed, not a flat dark line.
	float jBevel = max(smoothstep(0.1, 0.0, abs(fract(w.x * 0.5) - 0.5)),
					   smoothstep(0.1, 0.0, abs(fract(w.y * 0.5) - 0.5)));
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
	float curbEdge = max(smoothstep(0.14, 0.03, abs(fract(w.x * 0.5) - 0.5)), smoothstep(0.14, 0.03, abs(fract(w.y * 0.5) - 0.5)));
	col *= 1.0 - up * (curbEdge - joint) * 0.05;
	// S1-PASS30: faint damp shoulder darkening where paving meets the curb/driveway edge, even dry.
	col *= 1.0 - up * curbEdge * 0.03;
	// R43-C3 (02 #4): vertical cast-concrete formwork on plinth side faces (abs(v_wnorm.y) < 0.5) so exposed
	// faces read as architectural concrete, not blank. Grain uses height v_wpos.y to break the flat wall in 2D.
	float faceV = 1.0 - smoothstep(0.42, 0.5, abs(v_wnorm.y));
	if (faceV > 0.001) {
		float hpos = w.x + w.y; // horizontal run along world X+Z (already wrapped mod 256.0)
		float vJoint = smoothstep(0.055, 0.0, abs(fract(hpos / 1.45) - 0.5)); // crisper formwork joints every 1.45 m (02 #3)
		// shortcut: lift bands repeat every 2 m of height, not keyed to the plinth top (shader can't know top Y);
		// upgrade if plinth height reaches the shader as a uniform.
		float lift = smoothstep(0.03, 0.0, abs(fract(v_wpos.y * 0.5) - 0.5));
		float fgrain = pfbm(vec2(hpos, v_wpos.y) * 6.0, 256.0) - 0.5; // fine aggregate grain, varies with height
		// Crisp darker damp/weathering line along the bottom 0.18 m where the plinth meets the sidewalk (02 #3).
		float dampBase = 1.0 - smoothstep(0.0, 0.18, v_locY);
		col *= 1.0 + faceV * (fgrain * 0.12 - vJoint * 0.18 - lift * 0.11 - dampBase * 0.16);
		rough = mix(rough, clamp(0.87 + fgrain * 0.14, 0.80, 0.94), faceV);
	}

	// Upward-facing exposed paving only; mask is 0 unless rain_wetness > 0.1 so dry shots keep the dry look above.
	float storm = step(0.1, rain_wetness) * smoothstep(0.7, 0.85, v_wnorm.y);
	if (storm > 0.0) {
		float field = pfbm(w * 0.6 + vec2(11.0, 7.0), 64.0);
		float puddle = smoothstep(0.56, 0.63, field); // irregular standing-water patches, crisp edges (~25-35% of paving)
		// S1-PASS13: low-roughness mirror puddles only form once rain is solid (> 0.35); lighter wetting below.
		float pud = puddle * smoothstep(0.35, 0.6, rain_wetness);
		float damp = clamp(rain_wetness, 0.0, 1.0);
		float fb = 1.0 - max(dot(NORMAL, VIEW), 0.0);
		float fres = fb * fb * fb;
		// S1-PASS18: gentle low-freq variation so storm puddles don't read as one uniform grey sky-sheen film.
		float sheenVar = pnoise(w * 0.25 + vec2(7.0, 13.0), 256.0);

		// Wet paving is DARKER than dry, never brighter (07 #12). A cool grey-blue sky sheen sits only in puddles.
		vec3 wetCol = col * mix(0.68, 0.44, damp);
		vec3 puddleCol = mix(wetCol, vec3(0.24, 0.28, 0.33), puddle * fres * (0.35 + 0.20 * sheenVar));
		col = mix(col, puddleCol, storm);
		// S1-PASS24: damp moss/stain creeps along curb-edge joints as plinths meet wet roads.
		col = mix(col, col * vec3(0.72, 0.80, 0.70), curbEdge * damp * 0.25);
		// S1-PASS30: damp non-puddle paving reads rougher as rain deepens, sharpening the puddle/dry-shoulder contrast.
		rough = mix(rough, mix(mix(0.74, 0.60, damp), 0.05, pud), storm); // near-mirror only inside deep standing water
		spec = mix(spec, mix(0.5, 0.85, pud), storm);
	}

	// S1-PASS7: silky matte concrete — removed the dFdx/dFdy micro-relief (it ran on high-freq pnoise pits and
	// aliased to black/white static on plinths up close). Gentle albedo grain above carries the tactile read instead.
	ALBEDO = col;
	EMISSION = vec3(0.0); // never emit: emission was what made wet paving glow snow-white (07 #12, 08 #13)
	ROUGHNESS = rough;
	SPECULAR = spec;
	METALLIC = metal;
}
