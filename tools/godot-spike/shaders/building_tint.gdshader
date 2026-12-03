// building_tint.gdshader — shared material for merged kit buildings. COLOR.rgb = slot albedo, COLOR.a = 1 on
// KitSlot_wall only, UV = (roughness, metallic). Walls take RES/COMMERCIAL wall tint from INSTANCE_CUSTOM.rgb
// (MultiMesh) or tint_override (standalone cutaway); INSTANCE_CUSTOM.a in (0.02, 0.97) encodes 6 linear-PBR
// commercial flat-roof finishes; clip_y < 9000 applies crisp architectural cutaway rim & interior wall lift.
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

instance uniform vec3 tint_override = vec3(-1.0);
instance uniform float clip_y = 100000.0;
uniform float night_windows : hint_range(0.0, 1.0) = 0.0;
uniform float rain_wetness : hint_range(0.0, 1.0) = 0.0;
uniform vec3 player_world_pos = vec3(0.0, -10000.0, 0.0);

varying vec3 v_tint;
varying float v_roof_style;
varying float v_world_y;
varying float v_up;
varying vec3 v_wpos;
varying float v_localY; // object-local height; wall base sits near 0 for merged kit meshes
varying vec3 v_wnorm;
varying float v_bldg_hash;

float hash31(vec3 p) { p = fract(p * 0.3183099 + 0.1); p *= 17.0; return fract(p.x * p.y * p.z * (p.x + p.y + p.z)); }
// Smooth bilinear value noise (smoothstep interp) — continuous, zero voxel blocks, no derivatives.
float vnoise2(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float a = hash31(vec3(i, 0.0));
	float b = hash31(vec3(i + vec2(1.0, 0.0), 0.0));
	float c = hash31(vec3(i + vec2(0.0, 1.0), 0.0));
	float d = hash31(vec3(i + vec2(1.0, 1.0), 0.0));
	return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

void vertex() {
	vec3 tint = tint_override.r >= 0.0 ? tint_override : INSTANCE_CUSTOM.rgb;
	// MultiMesh custom data defaults to 0 when unset: treat as neutral.
	if (tint.r + tint.g + tint.b < 0.01) tint = vec3(1.0);
	v_tint = mix(vec3(1.0), tint, COLOR.a);
	float rs = INSTANCE_CUSTOM.a;
	v_roof_style = (tint_override.r >= 0.0 || rs < 0.02 || rs > 0.97) ? 0.0 : rs;
	v_wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz; v_world_y = v_wpos.y;
	v_wnorm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
	v_up = v_wnorm.y;
	v_localY = VERTEX.y;
	vec3 bmod = mod(MODEL_MATRIX[3].xyz, 256.0);
	v_bldg_hash = hash31(floor(bmod * 0.25) + vec3(1.3, 2.7, 4.1));
}

void fragment() {
	if (v_world_y > clip_y) discard;
	vec3 wmod = mod(v_wpos, 256.0); // one float32-safe world wrap reused by glass, walls and roofs
	float cam_dist = distance(CAMERA_POSITION_WORLD, v_wpos);
	float player_dist = distance(player_world_pos, v_wpos);
	float view_dist = min(cam_dist, player_dist);
	vec3 albedo = COLOR.rgb * v_tint;
	float rough = UV.x;
	float metal = UV.y;
	// Glass panes = transparent look-in windows with true 3D interior-mapped parallax rooms + Fresnel glass glint.
	// Detect roughness-coded panes (UV.x) AND vertical blue-glazed kit window surfaces (never blue roofs).
	float is_vert = 1.0 - smoothstep(0.45, 0.65, abs(v_up));
	float blue_glass = is_vert * (1.0 - step(0.5, COLOR.a)) * smoothstep(0.05, 0.14, COLOR.b - max(COLOR.r, COLOR.g * 0.90)) * smoothstep(0.08, 0.16, COLOR.b);
	float glass = max(1.0 - smoothstep(0.12, 0.30, UV.x), blue_glass);
	float frame = smoothstep(0.35, 0.65, UV.x) * (1.0 - glass);
	albedo *= mix(1.0, 0.45, frame);
	// Shared window-cell grid (cheap; reused by the wall rain-drip band below).
	vec2 g_cell = fract(vec2(wmod.x / 1.55, v_wpos.y / 1.25));
	float g_mull = 0.0;
	vec3 glass_em = vec3(0.0);
	// Look-in 3D parallax interior mapping + real cutaway pane opening: only glass panes pay for it.
	if (glass > 0.001) {
		float ground_floor = 1.0 - smoothstep(2.95, 3.45, v_localY);
		float peek_near = (1.0 - smoothstep(10.0, 18.0, view_dist)) * ground_floor;
		float room_vis = max(peek_near, (1.0 - smoothstep(18.0, 38.0, cam_dist)) * 0.72);
		vec3 w_n = normalize(vec3(v_wnorm.x, 0.0, v_wnorm.z) + vec3(0.0001, 0.0, 0.0));
		vec3 w_right = normalize(vec3(-w_n.z, 0.0, w_n.x));
		float along = dot(wmod, w_right);
		vec2 pane_uv = fract(vec2(along / 1.18, (mod(max(0.0, v_localY - 0.48), 3.0) - 1.0) / 1.04));
		float edge_mull = max(smoothstep(0.455, 0.495, abs(pane_uv.x - 0.5)), smoothstep(0.445, 0.495, abs(pane_uv.y - 0.5)));
		float mid_bar = 1.0 - smoothstep(0.015, 0.042, abs(pane_uv.y - 0.52));
		g_mull = max(edge_mull, mid_bar * 0.85);
		// When this building's real 3D furnished interior is streamed (cutaway active), open the inner glass pane cleanly.
		if (clip_y < 9000.0 && ground_floor > 0.5 && g_mull < 0.35) discard;

		// True 3D ray-box interior mapping (0 extra hash/pow taps): oak floor, back wall + doorway, ceiling lamp, mid table.
		vec3 ray_w = normalize(v_wpos - CAMERA_POSITION_WORLD);
		vec3 r_loc = vec3(dot(ray_w, w_right), ray_w.y * 1.19, max(0.08, dot(ray_w, -w_n)));
		float storey_idx = floor(max(0.0, v_localY - 0.45) / 3.0);
		float room_seed = fract(v_bldg_hash + storey_idx * 0.37);
		vec2 room_uv = fract(vec2(along / 3.4 + v_bldg_hash * 0.73, mod(max(0.0, v_localY - 0.48), 3.0) / 2.90));
		vec3 p0 = vec3(room_uv.x, clamp(room_uv.y, 0.02, 0.98), 0.0);
		float room_d = 0.88;
		float tx = ((r_loc.x >= 0.0 ? 1.0 : 0.0) - p0.x) / (r_loc.x + (r_loc.x >= 0.0 ? 0.0001 : -0.0001));
		float ty = ((r_loc.y >= 0.0 ? 1.0 : 0.0) - p0.y) / (r_loc.y + (r_loc.y >= 0.0 ? 0.0001 : -0.0001));
		float tz = room_d / r_loc.z;
		float t_hit = min(tz, min(tx, ty));
		vec3 hit = p0 + r_loc * t_hit;

		float hit_vert = step(ty, min(tx, tz));
		float is_floor = hit_vert * step(r_loc.y, 0.0);
		float is_ceil = hit_vert * (1.0 - step(r_loc.y, 0.0));
		float is_back = (1.0 - hit_vert) * step(tz, tx);
		float is_side = (1.0 - hit_vert) * (1.0 - is_back);

		float plank = 0.90 + 0.10 * sin(hit.x * 42.0 + hit.z * 6.0);
		float rug = (1.0 - smoothstep(0.27, 0.32, abs(hit.x - 0.5))) * (1.0 - smoothstep(0.24, 0.30, abs(hit.z - 0.46)));
		vec3 floor_col = mix(vec3(0.31, 0.21, 0.13) * plank, vec3(0.35, 0.22, 0.18), rug * 0.65);

		float lamp_disc = 1.0 - smoothstep(0.05, 0.17, length(vec2(hit.x - 0.5, hit.z - 0.42)));
		vec3 ceil_col = mix(vec3(0.56, 0.53, 0.48), vec3(1.0, 0.88, 0.64), lamp_disc);

		vec3 wall_base = mix(vec3(0.50, 0.45, 0.38), vec3(0.41, 0.46, 0.44), step(0.52, room_seed));
		float baseboard = 1.0 - smoothstep(0.06, 0.09, hit.y);
		vec3 back_col = mix(wall_base, vec3(0.24, 0.18, 0.13), baseboard);
		float door_x = mix(0.27, 0.73, room_seed);
		float in_door = (1.0 - smoothstep(0.11, 0.14, abs(hit.x - door_x))) * (1.0 - smoothstep(0.72, 0.76, hit.y));
		float door_frame = (1.0 - smoothstep(0.14, 0.17, abs(hit.x - door_x))) * (1.0 - smoothstep(0.76, 0.80, hit.y)) * (1.0 - in_door);
		back_col = mix(back_col, vec3(0.22, 0.17, 0.12), door_frame * 0.85);
		back_col = mix(back_col, vec3(0.07, 0.06, 0.05), in_door);
		float in_art = (1.0 - smoothstep(0.12, 0.14, abs(hit.x - (1.0 - door_x)))) * (1.0 - smoothstep(0.13, 0.15, abs(hit.y - 0.56)));
		back_col = mix(back_col, vec3(0.26, 0.20, 0.14), in_art * 0.75);

		float side_shade = 0.70 + 0.20 * (1.0 - hit.z / room_d);
		vec3 side_col = mix(wall_base * side_shade, vec3(0.20, 0.16, 0.12), baseboard);

		float depth_ao = mix(1.0, 0.60, clamp(hit.z / room_d, 0.0, 1.0));
		float lamp_pool = mix(0.52, 1.22, 1.0 - smoothstep(0.14, 0.95, length(vec3(hit.x - 0.5, (hit.y - 0.88) * 1.1, hit.z - 0.42))));
		vec3 room_col = (floor_col * is_floor + ceil_col * is_ceil + back_col * is_back + side_col * is_side) * depth_ao * lamp_pool;

		// Mid-room 3D furniture layer (table/counter silhouette at z = 0.38 shifting cleanly against the back wall).
		float t_mid = 0.38 / r_loc.z;
		vec2 mid_p = p0.xy + r_loc.xy * t_mid;
		float mid_ok = step(t_mid, t_hit) * step(0.0, mid_p.x) * step(mid_p.x, 1.0) * step(0.0, mid_p.y) * step(mid_p.y, 1.0);
		float tbl_x = mix(0.32, 0.68, fract(room_seed * 2.71));
		float in_table = mid_ok * (1.0 - smoothstep(0.19, 0.22, abs(mid_p.x - tbl_x))) * (1.0 - smoothstep(0.31, 0.34, mid_p.y));
		vec3 furn_col = mix(vec3(0.18, 0.12, 0.08), vec3(0.33, 0.22, 0.14), smoothstep(0.26, 0.30, mid_p.y));
		room_col = mix(room_col, furn_col, in_table * 0.92);

		// Distant fallback glazing blends smoothly into clear look-in 3D room at <= 38 m.
		float g_graze = 1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0);
		float g2 = g_graze * g_graze; float g_fres = g2 * g2;
		float g_refl = 0.5 + 0.5 * sin(wmod.x * 0.30 + wmod.z * 0.21 + v_wpos.y * 0.08);
		vec3 g_sky = mix(vec3(0.10, 0.12, 0.16), vec3(0.55, 0.62, 0.74), g_refl);
		g_sky += vec3(0.09, 0.045, -0.02) * (1.0 - g_refl);
		float g_day = 1.0 - night_windows;
		float far_room_shade = mix(0.14, 0.28, room_seed);
		vec3 far_interior = albedo * far_room_shade;
		vec3 g_interior = mix(far_interior, room_col * mix(0.58, 1.05, peek_near), room_vis);

		// Subtle corner glass sheen stays faint when peeking close so the window reads clearly transparent.
		float refl_strength = mix(0.42 * clamp(cam_dist / 36.0, 0.18, 1.0), 0.14, peek_near);
		vec3 g_albedo = g_interior + g_sky * g_fres * refl_strength * (0.30 + 0.70 * g_day);
		// Faint translucent glass tint & thin curtains only at extreme edges when standing back.
		float curtain = ((1.0 - smoothstep(0.0, 0.12, pane_uv.x)) + smoothstep(0.88, 1.0, pane_uv.x)) * (1.0 - peek_near * 0.75);
		g_albedo = mix(g_albedo, vec3(0.46, 0.43, 0.38), curtain * 0.35);
		g_albedo = mix(g_albedo, vec3(0.12, 0.12, 0.13), g_mull * 0.82);

		albedo = mix(albedo, g_albedo, glass);
		rough = mix(rough, mix(0.045, 0.52, g_mull), glass);
		metal = mix(metal, mix(0.16, 0.04, g_mull), glass);

		// Coherent per-house/storey warm room lighting illuminates the 3D interior (never a flat opaque beige block!).
		float lit_roll = fract(v_bldg_hash * 1.73 + storey_idx * 0.41);
		float night_lit = lit_roll < 0.36 ? 0.14 : (lit_roll < 0.70 ? 0.58 : 1.0);
		float close_ambient = peek_near * mix(0.24, 0.46, night_windows);
		float lamp_glow = max(night_windows * night_lit * 0.62, close_ambient);
		vec3 warm_room_em = room_col * mix(vec3(0.86, 0.90, 0.96), vec3(1.0, 0.78, 0.50), max(night_windows, 0.45));
		warm_room_em += vec3(1.0, 0.84, 0.56) * lamp_disc * is_ceil * max(night_windows * night_lit, peek_near * 0.65) * 0.55;
		glass_em = warm_room_em * glass * (1.0 - g_mull * 0.92) * lamp_glow;
	}
	// Opaque wall craft (walls carry COLOR.a==1): multi-scale plaster/brick/siding micro-roughness grain, capillary
	// ground-contact damp/dirt darkening at the base, and faint eave rain-streak weathering near the top.
	float wall = step(0.5, COLOR.a) * (1.0 - glass);
	if (wall > 0.5) {
		// S1-PASS9: smooth bilinear value noise (continuous, zero voxel blocks) + crisp staggered lap courses so
		// close-up walls read as painted timber clapboard / plaster / weathered brick instead of pixel squares.
		float brick = vnoise2(wmod.xz * vec2(2.6, 1.3));
		float fine = vnoise2(wmod.xz * 9.0);
		float siding = sin(wmod.y * 11.0 + brick * 2.0) * 0.5 + 0.5; // horizontal courses, staggered by macro
		float micro = brick * 0.5 + fine * 0.3 + siding * 0.2;
		albedo *= 0.94 + 0.12 * micro;
		rough = clamp(rough + (micro - 0.5) * 0.18, 0.2, 1.0);
		float damp = 1.0 - smoothstep(0.0, 1.4, v_localY); // capillary rise from the ground contact line
		albedo *= 1.0 - damp * 0.22;
		albedo *= 1.0 - damp * damp * 0.11; // S1-PASS31: deeper smooth foundation splash darkening right at grade (zero new taps)
		rough = mix(rough, min(rough + 0.08, 1.0), damp);
		// S1-PASS16: lower stone-plinth masonry — smooth horizontal block-course mortar shading on the foundation
		// base (v_localY<0.75, continuous sin/smoothstep, zero hash) so close-up house bases read as dressed stone.
		if (cam_dist < 85.0) { // close-range plinth masonry courses; distant bases skip the sin/smoothstep ALU
			float plinth = 1.0 - smoothstep(0.55, 0.75, v_localY);
			float plinthCourse = 0.5 + 0.5 * sin(wmod.y * 24.0);
			float plinthMortar = smoothstep(0.12, 0.0, abs(plinthCourse - 0.5)); // recessed mortar line between courses
			albedo *= 1.0 - plinth * plinthMortar * 0.14;
			rough = mix(rough, clamp(0.88 + (plinthCourse - 0.5) * 0.12, 0.82, 0.94), plinth);
		}
		float streak = smoothstep(0.55, 1.0, hash31(vec3(floor(wmod.xz * 6.0), 2.0)));
		albedo *= 1.0 - smoothstep(2.6, 4.2, v_localY) * streak * 0.10; // eave weathering streaks
		albedo *= 1.0 - smoothstep(3.0, 4.6, v_localY) * 0.15; // S1-PASS31: deeper, smoother eave-shadow AO under the roof overhang
		// S1-PASS14: soft rain-drip shadow hanging directly beneath each window band (per-cell g_cell.y just under the
		// sill), patchy along a smooth wrapped horizontal wave so facades read handcrafted & grounded (subtle +/-4%).
		float dripBand = smoothstep(0.30, 0.20, g_cell.y) * smoothstep(0.02, 0.14, g_cell.y);
		float dripWave = 0.5 + 0.5 * sin(wmod.x * 7.0 + wmod.z * 3.0);
		albedo *= 1.0 - dripBand * smoothstep(0.45, 0.85, dripWave) * 0.04;
		// S1-PASS5: rain-wet darkening on exposed upper walls when wet (upper storey catches the rain, base stays sheltered).
		float wetWall = rain_wetness * smoothstep(1.5, 3.2, v_localY);
		albedo *= 1.0 - wetWall * 0.25;
		rough = mix(rough, max(rough - 0.12, 0.2), wetWall);
		// S1-PASS7: close-range (<32 m) clapboard/course shading as gentle CONTINUOUS albedo+roughness micro-modulation.
		// The old S1-PASS3 dFdx/dFdy relief ran on hash-based `micro` and produced ±extreme normal spikes = black/white
		// TV-static zebra on walls & plinths. Replaced with a smooth sin clapboard (no hash, no derivatives, ±0.035 max).
		if (cam_dist < 45.0) {
			float closeW = smoothstep(32.0, 4.0, cam_dist);
			float course = sin(wmod.y * 14.0); // smooth continuous timber/stucco clapboard band
			rough = clamp(rough + closeW * course * 0.035, 0.2, 1.0);
			albedo *= 1.0 + closeW * course * 0.035;
		}
		// S1-PASS11: facade sun-aspect micro-warmth -- sunlit aspects warmer ivory/ochre, shaded/north walls cooler slate (+/-3%, palette-safe).
		vec3 aspV = normalize(vec3(v_wnorm.x, 0.0, v_wnorm.z) + vec3(0.0001, 0.0, 0.0));
		float aspect = dot(aspV, vec3(0.6, 0.0, -0.8)) * 0.5 + 0.5;
		vec3 aspTint = mix(vec3(0.97, 0.985, 1.02), vec3(1.03, 1.01, 0.97), aspect);
		albedo *= mix(vec3(1.0), aspTint, mix(0.7, 1.0, smoothstep(1.0, 3.5, v_localY))); // S1-PASS25: upper facade catches more warm sun / shaded side cooler; base stays neutral
		// S1-PASS31: crisp warm sunlit cornice band just under the eave AO — contrast reuses the already-computed aspect (zero taps).
		float cornice = smoothstep(3.6, 4.2, v_localY) * smoothstep(4.8, 4.2, v_localY);
		albedo = mix(albedo, albedo * vec3(1.05, 1.03, 0.98), cornice * aspect * 0.5); // sunlit aspect warms, shaded side stays matte
		// S1-PASS11: fascia/gutter contact weathering -- thin grimy drip band right along the roofline eave transition.
		float fascia = smoothstep(4.4, 5.0, v_localY) * (0.65 + 0.35 * hash31(vec3(floor(wmod.x * 3.0), 7.0, 0.0)));
		albedo *= 1.0 - fascia * 0.10;
	}
	// Calibrated linear-PBR commercial flat-roof finishes (float32-safe mod 256 m coordinates).
	float flat_roof = smoothstep(0.70, 0.90, v_up) * (1.0 - glass) * (1.0 - COLOR.a) * step(0.02, v_roof_style);
	if (flat_roof > 0.01) {
		vec2 fmod = wmod.xz;
		float grain = hash31(vec3(floor(fmod * 4.0), 1.7)) * 0.026 - 0.013;
		float rib_x = sin(fmod.x * 14.0) * 0.012;
		float rib_z = sin(fmod.y * 12.0) * 0.012;
		int ridx = int(floor(v_roof_style * 6.0));
		vec3 rc = vec3(0.055, 0.058, 0.065) + grain;
		float rr = 0.88;
		float rm = 0.04;
		if (ridx == 1) { rc = vec3(0.22, 0.24, 0.27) + rib_x; rr = 0.46; rm = 0.36; }
		else if (ridx == 2) { rc = vec3(0.22, 0.075, 0.052) + rib_z; rr = 0.58; rm = 0.16; }
		else if (ridx == 3) { rc = vec3(0.075, 0.125, 0.175) + rib_x; rr = 0.48; rm = 0.30; }
		else if (ridx == 4) { rc = vec3(0.21, 0.185, 0.145) + grain; rr = 0.90; rm = 0.04; }
		else if (ridx >= 5) { rc = vec3(0.065, 0.125, 0.080) + rib_z; rr = 0.54; rm = 0.24; }
		albedo = mix(albedo, max(rc, vec3(0.02)), flat_roof * 0.92);
		rough = mix(rough, rr, flat_roof);
		metal = mix(metal, rm, flat_roof);
	}
	// Standing-seam / corrugated rib micro-relief on sloped & low roofs (non-glass, non-wall); gentle ridge-cap weathering.
	float sloped_roof = smoothstep(0.55, 0.80, v_up) * (1.0 - glass) * (1.0 - COLOR.a);
	if (sloped_roof > 0.01) {
		vec2 rmod = wmod.xz;
		float rib = abs(fract(rmod.x * 1.4) - 0.5) * 2.0; // triangular corrugation profile across the slope
		rough = mix(rough, clamp(rough + (rib - 0.5) * 0.22, 0.2, 1.0), sloped_roof);
		albedo *= 1.0 + (rib - 0.5) * 0.08 * sloped_roof; // seam highlight/shadow
		// S1-PASS12: smooth overlapping horizontal shingle/standing-seam courses down the slope (continuous fract+smoothstep
		// profile, zero hash blocks) — each lap edge casts a soft tonal step so roofs read as crisp tiled rows from above.
		if (cam_dist < 85.0) { // close-range shingle courses + ridge-cap weathering; distant roofs skip the fract/hash ALU
			float course = fract(wmod.y * 3.2 + rmod.x * 0.015);
			float courseStep = smoothstep(0.0, 0.12, course) * smoothstep(1.0, 0.82, course); // lit course body, shaded lap edge
			albedo *= 1.0 + (courseStep - 0.6) * 0.07 * sloped_roof;
			rough = mix(rough, clamp(rough + (0.6 - courseStep) * 0.18, 0.38, 0.68), sloped_roof * 0.6);
			// S1-PASS12: faint lichen/weathering warmth creeping up from the lower eaves (+/-0.05 albedo, warmer & rougher).
			float eave = smoothstep(5.0, 3.6, v_localY) * sloped_roof;
			albedo = mix(albedo, albedo * vec3(1.05, 1.03, 0.93), eave * 0.5);
			rough = mix(rough, min(rough + 0.12, 0.68), eave * 0.6);
			float ridge = smoothstep(0.86, 1.0, v_up);        // S1-PASS17: wider band softens ridge-cap -> shingle-slope transition
			float weather = hash31(vec3(floor(rmod * 2.0), 5.0));
			albedo *= 1.0 - ridge * weather * 0.10 * sloped_roof;
		}
	}
	// Architectural cutaway polish: crisp pale-plaster cut rim + lift shadowed dark interior partition walls.
	vec3 cut_em = vec3(0.0);
	if (clip_y < 9000.0) {
		float cut_wall = (1.0 - glass) * (1.0 - smoothstep(0.65, 0.85, v_up));
		albedo = mix(albedo, max(albedo, vec3(0.29, 0.275, 0.255)), cut_wall * 0.90);
		float cut_rim = smoothstep(clip_y - 0.08, clip_y - 0.01, v_world_y) * (1.0 - glass);
		albedo = mix(albedo, vec3(0.76, 0.73, 0.68), cut_rim);
		rough = mix(rough, 0.78, cut_rim);
		cut_em = vec3(0.16, 0.155, 0.145) * cut_rim + vec3(0.052, 0.049, 0.046) * cut_wall;
	}
	// Rain wets up-facing surfaces (roofs): darker, lower roughness, sky sheen.
	float roof = smoothstep(0.55, 0.8, v_up) * (1.0 - glass);
	float wet = rain_wetness * roof;
	albedo *= mix(1.0, 0.55, wet);
	rough = mix(rough, mix(0.28, 0.15, hash31(floor(wmod / 2.3))), wet);
	ALBEDO = clamp(albedo, vec3(0.0), vec3(0.92));
	ROUGHNESS = rough;
	METALLIC = metal;
	SPECULAR = mix(0.5, 0.96, glass); // S1-PASS27: sharper pane glint contrast
	EMISSION = glass_em + cut_em;
}
