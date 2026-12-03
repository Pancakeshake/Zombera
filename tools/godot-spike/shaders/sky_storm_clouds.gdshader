// sky_storm_clouds.gdshader — procedural dramatic storm cloud deck for WeatherPreset.Storm.
// EYEDIR-only (unit vector, no world coords) so it passes [SHADER_FLOAT32].
// Two parallax fBM layers tuned for low-horizon views (EYEDIR.y = 0.005..0.22): low heavy
// cumulonimbus thunderhead bellies and high silver-break stratus shafts, with bruised
// charcoal-indigo bases, storm-slate mids and bright silver-cyan break shafts sweeping the
// frame. Rain-curtain virga hangs under the densest thunderheads on one side. horizon_color
// matches StormFog so the horizon join stays slit-free. flash_boost lifts the deck on lightning.
shader_type sky;

uniform vec3 top_color : source_color = vec3(0.14, 0.15, 0.18);
uniform vec3 horizon_color : source_color = vec3(0.36, 0.40, 0.45);
uniform vec3 cloud_base : source_color = vec3(0.08, 0.10, 0.14);
uniform vec3 cloud_mid : source_color = vec3(0.24, 0.28, 0.34);
uniform vec3 cloud_edge : source_color = vec3(0.66, 0.72, 0.78);
uniform float coverage = 0.52;
uniform float flash_boost = 0.0;
// World direction toward the active sun or moon, and the weather clock's night factor.
uniform vec4 sky_light = vec4(0.0, 1.0, 0.0, 0.0);

float hash(vec2 p) {
	p = fract(p * vec2(123.34, 456.21));
	p += dot(p, p + 45.32);
	return fract(p.x * p.y);
}

float noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float a = hash(i);
	float b = hash(i + vec2(1.0, 0.0));
	float c = hash(i + vec2(0.0, 1.0));
	float d = hash(i + vec2(1.0, 1.0));
	return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

float fbm(vec2 p) {
	float v = 0.0;
	float amp = 0.5;
	for (int i = 0; i < 5; i++) {
		v += amp * noise(p);
		p *= 2.03;
		amp *= 0.5;
	}
	return v;
}

void sky() {
	float up = max(EYEDIR.y, 0.0);
	// Two parallax cloud projections: low heavy bellies, high silver-break stratus.
	vec2 uv_low = EYEDIR.xz / (up + 0.14);
	vec2 uv_high = EYEDIR.xz / (up + 0.28);
	float low = fbm(uv_low * 1.7 + vec2(TIME * 0.016, 0.0));
	float high = fbm(uv_high * 2.3 + vec2(TIME * 0.010, 0.0));
	// Broad low-frequency overhead density so the upper frame rolls between slate and pewter, not one flat value.
	float broad = fbm(uv_high * 0.8 + vec2(TIME * 0.006, 4.0));

	// Clouds ramp in smoothly above the ridgeline: up=0.0..0.04 stays horizon_color, zero pale stripe.
	float vis = smoothstep(0.015, 0.055, up);
	// Diagonal storm front: darkens one side, drives silver breaks on the other.
	float front = 0.5 + 0.5 * (EYEDIR.x * 0.7 + EYEDIR.z * 0.3);

	vec3 sun_dir = sky_light.xyz;
	float night = sky_light.w;
	float sun_cos = max(dot(EYEDIR, sun_dir), 0.0);
	// Warm twilight scatter only near the horizon: rises from sun_y=-0.10, fades to 0 below so true
	// midnight navy shows at 22:30 (Probe #14 pink-dusk fix) instead of a bright pink-amber band.
	float golden = (1.0 - smoothstep(0.015, 0.32, sun_dir.y)) * (1.0 - night);
	float mie = pow(sun_cos, 7.0);                     // forward Mie silver lining

	// Heavy thunderhead belly deck, punchy silver break shafts, and broad overhead billows.
	float belly = smoothstep(coverage, coverage + 0.30, low) * (0.5 + 0.5 * front);
	float breaks = smoothstep(0.56, 0.92, high) * front;
	float billow = smoothstep(0.30, 0.80, broad);

	vec3 sky_grad = mix(horizon_color, top_color, smoothstep(0.0, 0.55, up));
	// Bruised indigo-slate base -> storm slate -> bright silver-pewter break.
	vec3 cloud = mix(cloud_base, cloud_mid, smoothstep(0.25, 0.60, low));
	cloud = mix(cloud, cloud_edge, max(breaks, billow * 0.5));

	// Broad billows keep the overhead deck covered; bellies drive the heavy lower thunderheads.
	float deck = max(belly, billow * 0.7) * vis;
	vec3 col = mix(sky_grad, cloud, deck);
	col = mix(col, cloud_edge, breaks * vis * 0.55);

	// Golden-hour warms sunward cloud bases; Mie silvers the sunward edges; Rayleigh deepens the anti-sun zenith to blue.
	col = mix(col, col * vec3(1.35, 1.05, 0.72), golden * deck * (0.4 + 0.6 * sun_cos));
	col += vec3(1.0, 0.92, 0.78) * mie * (breaks + billow * 0.4) * vis * 0.6;
	// S1-PASS15: smoothstep sun-dot silver-lining rim brightens sun-facing cloud edges (sculptural puffy midday cumulus)
	// while belly fronts away from the sun stay shaded and moody — no flat grey washout.
	float rim = smoothstep(0.30, 0.78, sun_cos) * deck * (breaks + billow * 0.5);
	col = mix(col, col * vec3(1.16, 1.12, 1.04) + vec3(0.10, 0.10, 0.09), rim * 0.5);
	// S1-PASS18: the silver sun-dot rim warms to amber as the sun sits low (mie peaks at golden hour), so
	// cloud edges glow warm at dawn/dusk and stay cool-silver at midday. Smooth EYEDIR terms -> zero banding.
	col = mix(col, col * vec3(1.10, 1.02, 0.86), rim * mie * 0.35);
	col = mix(col, col * vec3(0.82, 0.85, 0.92), smoothstep(0.35, 0.0, sun_cos) * belly * vis * 0.28);
	col = mix(col, col * vec3(0.86, 0.94, 1.12), (1.0 - sun_cos) * smoothstep(0.1, 0.6, up) * 0.25 * (1.0 - deck));

	// Rain-curtain virga hanging below the densest thunderheads on the -x side.
	float virga_side = smoothstep(0.0, -0.45, EYEDIR.x);
	float virga = smoothstep(0.06, 0.0, up) * virga_side * smoothstep(0.55, 0.85, low);
	col = mix(col, cloud_base * 0.8, virga * 0.5);

	col += vec3(0.55, 0.57, 0.62) * flash_boost * (0.4 + belly);
	// Bold storm structure across the visible strip: dark bellies vs silver breaks, broken by the low fbm.
	vec3 storm_struct = mix(vec3(0.14, 0.17, 0.22), vec3(0.46, 0.50, 0.55), smoothstep(0.35, 0.78, low));
	col = mix(col, storm_struct, vis * 0.55);
	// Roll the dark slate-indigo thunderheads organically down into horizon_color (matches StormFog)
	// with a noise-modulated falloff: no straight bright stripe, no dark horizon seam. up=0 -> horizon_color.
	float horizon_fall = smoothstep(0.0, 0.22 + 0.12 * low, up);
	col = mix(horizon_color, col, horizon_fall);
	// S1-PASS4: golden-hour -> dusk twilight horizon belt — rich amber-coral band low near the sun travel axis
	// fading smoothly up to a deeper cobalt zenith; plus soft wispy high cirrus in clear weather only.
	// S1-PASS26: crisper horizon belt (tighter up-falloff) with a touch more amber-coral warmth near the sun axis.
	float belt = smoothstep(0.30, 0.0, up) * smoothstep(0.10, 0.70, sun_cos);
	col = mix(col, col + vec3(0.46, 0.21, 0.05), belt * golden * 0.62);
	col = mix(col, col * vec3(0.72, 0.80, 1.08), smoothstep(0.20, 0.75, up) * 0.22);
	// S1-PASS11: warm golden-amber Rayleigh horizon band at sunrise/sunset easing up into deep twilight indigo zenith.
	float rayleigh = smoothstep(0.26, 0.0, up) * smoothstep(0.0, 0.5, sun_cos) * golden;
	col = mix(col, col * vec3(1.38, 1.02, 0.6) + vec3(0.26, 0.11, 0.03), rayleigh * (1.0 - deck) * 0.5);
	col = mix(col, col * vec3(0.68, 0.74, 1.12), smoothstep(0.30, 0.85, up) * golden * 0.25);
	// S1-PASS11: high cirrus veil drifting above the cumulus deck — domain-warped value noise, zero banding.
	vec2 cir_uv = EYEDIR.xz / (up + 0.18) * vec2(1.3, 3.2) + vec2(TIME * 0.008, 4.0);
	cir_uv += vec2(fbm(cir_uv * 0.5), fbm(cir_uv * 0.5 + 7.0)) * 0.6;
	float cirrus = smoothstep(0.52, 0.95, fbm(cir_uv)) * smoothstep(0.10, 0.40, up);
	// S1-PASS26: high cirrus rim warms toward amber at dawn/dusk (golden-gated -> stays neutral by day, zero lift at night).
	col = mix(col, col + vec3(0.14 + golden * 0.12, 0.13 + golden * 0.03, 0.12), cirrus * (1.0 - coverage) * 0.55);

	// Night: deepen the whole storm deck/sky into midnight-navy — storm_struct/billows otherwise hold a
	// daytime mid-grey at 22:30. Done before the moon/star block so the moon glow stays bright on top.
	// S1-PASS29: sink zenith+horizon+storm deck to true midnight-navy (~0.01-0.035 lin), cool steel-blue, zero grey horizon glow.
	col = mix(col, col * vec3(0.045, 0.055, 0.10) + vec3(0.014, 0.028, 0.052), night);
	// Stars and moon brighten after dusk as the scene's directional light becomes moonlight.
	if (night > 0.001) {
		// Equal-area hemisphere projection keeps the number of stars per solid angle stable.
		vec2 grid = EYEDIR.xz * inversesqrt(1.0 + up) * 120.0;
		vec2 cell = floor(grid);
		float brightness = smoothstep(0.93, 1.0, hash(cell));
		vec2 center = 0.22 + 0.56 * vec2(hash(cell + vec2(17.0, 3.0)), hash(cell + vec2(7.0, 31.0)));
		float radius = mix(0.06, 0.12, brightness);
		float pixel = max(length(dFdx(grid)), length(dFdy(grid)));
		float width = max(radius, 0.65 * pixel);
		float disc = 1.0 - smoothstep(0.0, 1.5, length(fract(grid) - center) / width);
		float star = brightness * disc * (radius * radius) / (width * width);
		star *= 1.0 - smoothstep(0.35, 0.75, pixel);

		float transmission = 1.0 - smoothstep(0.15, 0.66, deck);
		// The small-angle chord is in radians. Keep the disc about half a degree across.
		float moon_dist = length(EYEDIR - sun_dir);
		float moon_radius = 0.0046;
		float edge = max(0.0001, 0.5 * max(length(dFdx(EYEDIR)), length(dFdy(EYEDIR))));
		float radius_px = max(moon_radius, edge);
		float moon_disc = 1.0 - smoothstep(radius_px - edge, radius_px + edge, moon_dist);
		moon_disc *= (moon_radius * moon_radius) / (radius_px * radius_px);
		float moon = 1.3 * moon_disc + 0.14 * exp(-28.0 * moon_dist) + 0.035 * exp(-6.0 * moon_dist);
		vec3 celestial = vec3(0.80, 0.86, 1.0) * star * smoothstep(0.04, 0.22, up)
			+ vec3(0.72, 0.76, 0.88) * moon;
		// S1-PASS8: faint cool airglow lifts the low horizon so night reads as atmospheric depth, not flat navy.
		vec3 airglow = vec3(0.04, 0.05, 0.09) * smoothstep(0.35, 0.0, up) * (1.0 - deck);
		col += (celestial * transmission + airglow) * night;
	}
	COLOR = col;
}
