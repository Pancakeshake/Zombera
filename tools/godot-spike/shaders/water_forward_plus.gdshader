// water_forward_plus.gdshader — Crest-grade forward+ water for rivers, lakes and sea.
// Multi-octave wave normals + slow coastal swell, Beer-Lambert 3-stop depth absorption,
// subsurface wave-crest scattering, Schlick Fresnel sky reflection, crisp sun sparkle,
// animated shoreline/crest foam and flow-aligned rain ripples. World XZ wrapped mod 256.
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, diffuse_burley, specular_schlick_ggx;
uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
uniform vec3 shallow_color : source_color = vec3(0.16, 0.34, 0.33);
uniform vec3 mid_color : source_color = vec3(0.07, 0.22, 0.26);
uniform vec3 deep_color : source_color = vec3(0.03, 0.08, 0.14);
uniform vec3 foam_color : source_color = vec3(0.86, 0.90, 0.90);
uniform vec3 sky_color : source_color = vec3(0.42, 0.56, 0.70);
uniform float foam_width = 1.4;
uniform float depth_fade = 5.0;
uniform float fresnel_power : hint_range(1.0, 8.0) = 5.0;
uniform float rain : hint_range(0.0, 1.0) = 0.0;
uniform bool far_water = false;
uniform sampler2D near_cells : filter_nearest;
uniform vec4 near_bounds = vec4(0.0, 0.0, 1.0, 1.0);
varying vec3 v_world;
float hash21(vec2 p) { p = fract(p * vec2(123.34, 456.21)); p += dot(p, p + 45.32); return fract(p.x * p.y); }

// Smooth circular concentric rain-drop ripples: one jittered drop per cell, an expanding ring that
// decays with radius. Returns the outward radial slope so foreground water shows round rings, not a lattice.
vec2 rain_ripple(vec2 p, float t) {
	vec2 cell = floor(p);
	vec2 f = fract(p) - 0.5;
	float ph = hash21(cell);
	vec2 c = 0.3 * vec2(sin(ph * 6.2832), cos(ph * 11.3));
	vec2 d = f - c;
	float rr = length(d);
	float wave = cos(rr * 34.0 - (t + ph * 6.2832) * 7.0) * exp(-rr * 7.0) * smoothstep(0.5, 0.0, rr);
	return d / (rr + 0.001) * wave;
}
float noise2(vec2 p) {
	vec2 i = floor(p); vec2 f = fract(p); f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash21(i), hash21(i + vec2(1, 0)), f.x), mix(hash21(i + vec2(0, 1)), hash21(i + vec2(1, 1)), f.x), f.y);
}
// Dual-scroll wave height: two chop octaves + a slow coastal swell.
float waves(vec2 p, float t) {
	float w = noise2(p * 0.35 + vec2(t * 0.11, t * 0.07)) * 0.9;
	w += noise2(p * 0.9 - vec2(t * 0.17, -t * 0.05)) * 0.45;
	w += noise2(p * 2.3 + vec2(-t * 0.31, t * 0.23)) * 0.18;
	// Three non-orthogonal cross-waves (0, 53, 117 deg) at varied freqs break up parallel band crests.
	w += sin(dot(p, vec2(1.0, 0.0)) * 0.14 + t * 0.55) * 0.16;
	w += sin(dot(p, vec2(0.602, 0.799)) * 0.09 + t * 0.73) * 0.20;
	w += sin(dot(p, vec2(-0.454, 0.891)) * 0.19 + t * 0.41) * 0.12;
	return w;
}
void vertex() {
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec2 wp = mod(v_world.xz, 256.0);
	VERTEX.y += (waves(wp, TIME) - 0.9) * 0.12;
}
void fragment() {
	if (far_water && texture(near_cells, (v_world.xz - near_bounds.xy) * near_bounds.zw).r > 0.5) discard;
	float t = TIME;
	// Fade fine crest normal/foam/sparkle with camera distance so distant coastal water reads as deep sea.
	float distFade = 1.0 - smoothstep(120.0, 380.0, length(VERTEX));
	vec2 wp = mod(v_world.xz, 256.0);
	float e = 0.35;
	float h = waves(wp, t);
	float hx = waves(wp + vec2(e, 0.0), t);
	float hz = waves(wp + vec2(0.0, e), t);
	// Smooth circular rain-drop ripples perturb the crest normal — only on near foreground water (< 45 m).
	// S1-PASS29: boost ring normal contrast under 36 m so individual expanding rain drops read crisply on dark storm water.
	vec2 rip = smoothstep(0.05, 0.25, rain) * rain_ripple(wp * 3.0, t) * (0.055 + 0.055 * smoothstep(36.0, 12.0, length(VERTEX))) * smoothstep(45.0, 28.0, length(VERTEX));
	vec3 n_world = normalize(vec3((-(hx - h) * 1.6 + rip.x) * distFade, 1.0, (-(hz - h) * 1.6 + rip.y) * distFade));
	// S1-PASS22: gate the two fine capillary noise octaves behind a near-camera LOD so distant bay/ocean water
	// skips the micro-chop ALU; smoothstep fades them to 0 before the cutoff (zero pop-in). Declared outside the if.
	float camDist = length(VERTEX);
	vec2 cap = vec2(0.0);
	if (camDist < 85.0) {
		cap = vec2(noise2(wp * 9.0 + vec2(t * 1.1, 0.0)) - 0.5, noise2(wp * 11.0 + vec2(0.0, -t * 0.9)) - 0.5);
		cap *= smoothstep(85.0, 8.0, camDist);
	}
	n_world.xz += cap * 0.12 * distFade;
	// S1-PASS11: analytic dual-directional Gerstner slope — exact d/dx,d/dz of the cross-wave sins for razor-sharp, speckle-free sun/moon sparkle (never dFdx/dFdy).
	vec2 gslope = vec2(1.0, 0.0) * cos(dot(wp, vec2(1.0, 0.0)) * 0.14 + t * 0.55) * (0.16 * 0.14);
	gslope += vec2(0.602, 0.799) * cos(dot(wp, vec2(0.602, 0.799)) * 0.09 + t * 0.73) * (0.20 * 0.09);
	gslope += vec2(-0.454, 0.891) * cos(dot(wp, vec2(-0.454, 0.891)) * 0.19 + t * 0.41) * (0.12 * 0.19);
	n_world.xz -= gslope * distFade;
	n_world = normalize(n_world);
	NORMAL = normalize((VIEW_MATRIX * vec4(n_world, 0.0)).xyz);
	// Screen-depth thickness drives shoreline foam and absorption falloff.
	float depth_raw = texture(depth_tex, SCREEN_UV).r;
	vec4 upos = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, depth_raw, 1.0);
	vec3 scene_view = upos.xyz / upos.w;
	float thickness = max(0.0, VERTEX.z - scene_view.z);
	// Beer-Lambert: shallow turquoise -> mid teal -> deep ocean navy.
	float deep = clamp(thickness / depth_fade, 0.0, 1.0);
	vec3 col = mix(shallow_color, mid_color, smoothstep(0.0, 0.35, deep));
	col = mix(col, deep_color, smoothstep(0.35, 1.0, deep));
	// Optical clarity gradient: sandy-teal bank shelf -> slate-emerald deep column.
	col = mix(vec3(0.34, 0.46, 0.40), col, smoothstep(0.0, 0.10, deep));
	col = mix(col, col * vec3(0.90, 1.06, 1.0), deep * 0.30);
	// S1-PASS11: grazing-angle absorption — low view angles traverse a longer water column, deepening toward moody Atlantic slate-blue.
	float graze = 1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0);
	col = mix(col, deep_color * vec3(0.85, 1.0, 1.18), smoothstep(0.5, 1.0, graze) * deep * 0.35);
	// Subsurface scattering: wave crests glow back the shallow tint.
	float crest = smoothstep(0.55, 1.1, h);
	col += shallow_color * crest * 0.35;
	// Schlick Fresnel sky reflection.
	float ndotv = clamp(dot(NORMAL, VIEW), 0.0, 1.0);
	float fres = pow(1.0 - ndotv, fresnel_power);
	// S1-PASS27: grade Fresnel sky glint shallow->deep so the coastal shelf reads softer than the mirror-bright deep column.
	// S1-PASS29: collapse the grazing sky reflection under overcast/storm rain so the ocean never flashes milky white.
	float stormAtten = 1.0 - rain * 0.85;
	// S1-PASS33: a bright overcast storm sky (high luminance + rain) reflects as dark slate-steel, never a white sheet.
	float overcast = smoothstep(0.25, 0.6, dot(sky_color, vec3(0.333))) * smoothstep(0.2, 0.5, rain);
	vec3 refl_sky = mix(sky_color, sky_color * 0.3 + vec3(0.04, 0.05, 0.06), overcast);
	col = mix(col, refl_sky, fres * mix(0.30, 0.44, deep) * stormAtten);
	// S1-PASS15: warm sky (r>b at dusk/dawn) adds a gentle golden-amber Fresnel horizon sheen; night (dark sky) deepens
	// the grazing reflection into twilight navy so the coastal column stays cohesive across the 6.5h->22.5h sweep.
	float nightSky = smoothstep(0.34, 0.12, dot(sky_color, vec3(0.333)));
	float dusk = clamp((sky_color.r - sky_color.b) * 3.0, 0.0, 1.0) * (1.0 - nightSky);
	col = mix(col, col + vec3(0.30, 0.16, 0.04), fres * dusk * 0.5 * (1.0 - overcast));
	col = mix(col, mix(col, deep_color * vec3(0.55, 0.60, 0.70), fres * 0.45), nightSky);
	// Night storm sea settles into deep midnight-navy slate; moon glint is still added later via SPECULAR.
	col = mix(col, deep_color * 0.6 + vec3(0.008, 0.012, 0.022), nightSky * 0.8);
	// Crisp sun sparkle off near-vertical crest facets.
	// S1-PASS29: storm/overcast rain crushes the sun sparkle so the surface can't blow out to white.
	float sparkle = pow(max(0.0, n_world.y), 40.0) * smoothstep(0.6, 1.0, h) * stormAtten;
	// S1-PASS34: rain scatters crisp mirror glints into soft wet sheen — strongly damp the near-foreground white sparkle carpet on storm/night water.
	sparkle *= 1.0 - 0.75 * smoothstep(0.25, 0.55, rain) * smoothstep(42.0, 18.0, length(VERTEX));
	// S1-PASS22: crisper sunlit crest sparkle up close (reuses the capillary cam distance), easing off with range.
	col += vec3(1.0, 0.97, 0.9) * sparkle * (0.22 + 0.10 * smoothstep(70.0, 20.0, camDist)) * distFade;
	// Animated foam: shoreline band + wave-crest lace + rain stipple.
	float foam_n = noise2(wp * 1.7 + vec2(t * 0.4, -t * 0.3));
	// S1-PASS27: square the waterline falloff so breaking foam softens into a wispy lace edge instead of a hard band.
	float shoreFall = 1.0 - smoothstep(0.0, foam_width, thickness);
	float shore_foam = step(0.001, thickness) * shoreFall * shoreFall * (0.6 + 0.4 * foam_n);
	// Elevated mountain streams render deep blue-teal, not solid white foam.
	float coastal = 1.0 - smoothstep(1.5, 4.0, v_world.y);
	shore_foam *= mix(0.18, 1.0, coastal);
	// S1-PASS4: gentle animated wave-interference caustic shimmer on shallow coastal shelves only (deep < 0.25),
	// fading cleanly into deep water and off elevated creeks (coastal) so mountain streams stay clean, non-foamy.
	float shelf = (1.0 - smoothstep(0.0, 0.25, deep)) * coastal;
	float ca = sin(wp.x * 2.3 + t * 1.3) * sin(wp.y * 2.1 - t * 1.1) + noise2(wp * 3.0 + t * 0.6);
	float cb = max(0.0, ca * 0.5 + 0.5);
	float caustic = cb * cb * cb;
	col += shallow_color * caustic * shelf * 0.40 * distFade;
	// S1-PASS17: softer wider smoothstep + foam_n^2 breakup = wispy natural crest lace, never hard white blobs.
	float crest_foam = smoothstep(0.74, 1.08, h) * foam_n * foam_n * 0.30 * distFade;
	float foam = clamp(shore_foam + crest_foam + rain * 0.25, 0.0, 1.0);
	col = mix(col, foam_color, foam);
	// S1-PASS29: hard-cap albedo below pure white; storm rain lowers the ceiling so the ocean never blows out to milky white.
	ALBEDO = clamp(col, vec3(0.0), vec3(0.92 - rain * 0.34));
	// S1-PASS5: broad drifting wind-gust patches ruffle calm vs breeze-ruffled bands (slow low-freq scroll, wrapped mod 256).
	float gust = noise2(wp * 0.012 + vec2(t * 0.013, -t * 0.009)) * 0.6
			   + noise2(wp * 0.045 + vec2(-t * 0.021, t * 0.017)) * 0.4;
	// S1-PASS13: smooth 0.04..0.14 roughness band — calm glassy slicks break up into breezy wind-rippled patches.
	float gustRough = (0.04 + smoothstep(0.35, 0.75, gust) * 0.10) * distFade;
	ROUGHNESS = clamp(mix(0.14, 0.4, rain) + gustRough - fres * 0.1 - sparkle * 0.6 * distFade, 0.02, 0.9);
	METALLIC = 0.0;
	// S1-PASS8: moonlit silver glade on night water. Night inferred from a darkened sky_color; near-vertical crest facets (sparkle) catch the zenith moon's directional specular for a cool silver glade path.
	float night = smoothstep(0.34, 0.12, dot(sky_color, vec3(0.333)));
	SPECULAR = clamp(0.3 * (1.0 - overcast * 0.5) + fres * 0.5 * stormAtten + sparkle * 0.7 * distFade + sparkle * night * 0.6, 0.0, 1.0);
	// S1-PASS5: feather alpha to 0 at ultra-shallow shoreline so water dissolves into beaches/banks with no hard clip seam.
	float shoreEdge = smoothstep(0.0, 0.045, deep);
	ALPHA = clamp((mix(0.5, 0.95, deep) + foam * 0.4 + fres * 0.2) * shoreEdge, 0.0, 1.0);
}
