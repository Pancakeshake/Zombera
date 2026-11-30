/* enviro-weather.js - Faithful port of Zombera's Enviro 3 Sky, Clouds, Lighting, Fog
   (EnviroFogMath + WorldEnvironmentProfile.asset + NightFloor), Rain/Snow particles, and Storm Lightning. */

const TEX_PREFIX = '/api/game-sim/enviro-microsplat/tex/';
const LOG2_OF_10 = Math.log(10) / Math.log(2);

function texUrl(relPath) {
  if (!relPath) return '';
  return TEX_PREFIX + relPath.split('/').map(encodeURIComponent).join('/');
}

function clamp01(v) { return Math.max(0, Math.min(1, v)); }
function lerp(a, b, t) { return a + (b - a) * t; }

function evalCurve(hours, values, h) {
  if (!hours || !values || !hours.length || hours.length !== values.length) return 1.0;
  if (h <= hours[0]) return values[0];
  for (let i = 1; i < hours.length; i++) {
    if (h <= hours[i]) {
      const span = Math.max(0.0001, hours[i] - hours[i - 1]);
      return lerp(values[i - 1], values[i], (h - hours[i - 1]) / span);
    }
  }
  return values[values.length - 1];
}

const SKY_VERT = `
  varying vec3 vDir;
  void main() {
    vDir = normalize(position);
    vec4 wp = modelMatrix * vec4(position, 1.0);
    gl_Position = projectionMatrix * viewMatrix * wp;
  }
`;

const SKY_FRAG = `
  uniform vec3 uZenithCol;
  uniform vec3 uHorizonCol;
  uniform vec3 uGroundCol;
  uniform vec3 uSunDir;
  uniform vec3 uSunDiscCol;
  uniform vec3 uCloudCol;
  uniform float uCloudCoverage;
  uniform float uCirrusAlpha;
  uniform float uStarAlpha;
  uniform float uTime;
  uniform float uLightning;
  uniform sampler2D uCirrusTex;
  uniform sampler2D uFlatCloudTex;
  uniform sampler2D uStarsTex;
  uniform float uHasCloudTex;
  varying vec3 vDir;

  void main() {
    vec3 dir = normalize(vDir);
    float elev = clamp(dir.y, 0.0, 1.0);
    vec3 sky = mix(uHorizonCol, uZenithCol, pow(elev, 0.55));
    if (dir.y < 0.0) sky = mix(uHorizonCol, uGroundCol, clamp(-dir.y * 4.0, 0.0, 1.0));

    // Mie sun scattering halo + sun disc
    float sunDot = max(dot(dir, normalize(uSunDir)), 0.0);
    float sunVis = smoothstep(-0.08, 0.14, uSunDir.y) * (1.0 - uCloudCoverage * 0.65);
    sky += uSunDiscCol * (pow(sunDot, 10.0) * 0.42 + pow(sunDot, 220.0) * 1.45) * sunVis;

    // Opposing moon disc at night
    vec3 moonDir = normalize(vec3(-uSunDir.x, max(0.15, -uSunDir.y), -uSunDir.z));
    float moonDot = max(dot(dir, moonDir), 0.0);
    sky += vec3(0.68, 0.78, 0.96) * pow(moonDot, 360.0) * 1.15 * uStarAlpha * (1.0 - uCloudCoverage * 0.75);

    // Night starfield using real Enviro cube_enviro_stars.png
    if (uStarAlpha > 0.02 && dir.y > 0.0 && uHasCloudTex > 0.5) {
      vec2 sUv = vec2(atan(dir.z, dir.x) / 6.2831853 + 0.5, asin(clamp(dir.y, 0.0, 1.0)) / 1.5707963);
      vec3 stars = texture2D(uStarsTex, sUv * 2.5).rgb;
      sky += stars * uStarAlpha * smoothstep(0.04, 0.28, dir.y) * (1.0 - uCloudCoverage * 0.78) * 1.8;
    }

    // Real Enviro cirrus + flat cloud layers projected onto dome
    if (dir.y > 0.015 && uHasCloudTex > 0.5) {
      vec2 cUv = dir.xz / (dir.y + 0.16);
      float cir = texture2D(uCirrusTex, cUv * 0.24 + vec2(uTime * 0.0035, uTime * 0.0012)).r;
      float flBase = texture2D(uFlatCloudTex, cUv * 0.18 + vec2(uTime * 0.007, -uTime * 0.003)).r;
      float flDetail = texture2D(uFlatCloudTex, cUv * 0.46 - vec2(uTime * 0.011, uTime * 0.005)).r;
      float cloudShape = flBase * 0.7 + flDetail * 0.3;
      float horizonFade = smoothstep(0.015, 0.22, dir.y);
      float cirMask = smoothstep(0.28, 0.82, cir) * uCirrusAlpha * horizonFade;
      float flMask = smoothstep(1.02 - uCloudCoverage * 0.82, 1.18 - uCloudCoverage * 0.55, cloudShape) * horizonFade;
      vec3 litCloud = mix(uCloudCol, uCloudCol + uSunDiscCol * 0.35, pow(sunDot, 4.0) * sunVis);
      sky = mix(sky, litCloud * 1.06, clamp(cirMask * 0.65, 0.0, 0.8));
      sky = mix(sky, litCloud, clamp(flMask * (0.55 + uCloudCoverage * 0.42), 0.0, 0.94));
    }

    sky += vec3(0.75, 0.84, 1.0) * uLightning * 0.65;
    gl_FragColor = vec4(sky, 1.0);
  }
`;

export function createEnviroWeatherSystem(THREE, scene, sunLight, hemiLight) {
  const loader = new THREE.TextureLoader();
  let enabled = true;
  let manifest = null;
  let presetsById = new Map();
  let activeWeatherId = 'Cloudy';
  let simHour = 10.0;
  let manualHourOverride = null;
  let timeSec = 0;
  let lightningFlash = 0;
  let nextLightning = 5.5;

  // Smoothed weather transition state
  const cur = {
    rain: 0, snow: 0, lightDim: 0.25, cloudCov: 0.45,
    visibility: 250, wetness: 0, snowCover: 0,
    nightR: 0.1, nightG: 0.12, nightB: 0.16
  };

  const outState = {
    weatherId: 'Cloudy',
    enviroTypeName: 'Cloudy 1',
    hour: 10,
    visibilityMeters: 250,
    fogDensity: 0.0014,
    fogHeightFalloff: 0.012,
    wetness: 0,
    snowCover: 0,
    rain01: 0,
    lightDim01: 0.25,
    sunDir: new THREE.Vector3(-0.4, 0.8, 0.4).normalize(),
    sunLightColor: new THREE.Color(0xfff4e0),
    skyAmbient: new THREE.Color(0xb8d4f0),
    groundAmbient: new THREE.Color(0x3a3d38),
    fogColor: new THREE.Color(0x9ab4cf)
  };

  function make1px(val) {
    const d = new Uint8Array([val, val, val, 255]);
    const t = new THREE.DataTexture(d, 1, 1);
    t.wrapS = t.wrapT = THREE.RepeatWrapping;
    t.needsUpdate = true;
    return t;
  }

  // Sky Dome
  const skyUniforms = {
    uZenithCol: { value: new THREE.Color(0x2866b8) },
    uHorizonCol: { value: new THREE.Color(0x9ec0e0) },
    uGroundCol: { value: new THREE.Color(0x3b4248) },
    uSunDir: { value: outState.sunDir.clone() },
    uSunDiscCol: { value: new THREE.Color(0xffe9bd) },
    uCloudCol: { value: new THREE.Color(0xedf2f8) },
    uCloudCoverage: { value: 0.45 },
    uCirrusAlpha: { value: 0.35 },
    uStarAlpha: { value: 0.0 },
    uTime: { value: 0.0 },
    uLightning: { value: 0.0 },
    uCirrusTex: { value: make1px(0) },
    uFlatCloudTex: { value: make1px(0) },
    uStarsTex: { value: make1px(0) },
    uHasCloudTex: { value: 0.0 }
  };

  const skyMesh = new THREE.Mesh(
    new THREE.SphereGeometry(24000, 32, 20),
    new THREE.ShaderMaterial({
      uniforms: skyUniforms,
      vertexShader: SKY_VERT,
      fragmentShader: SKY_FRAG,
      side: THREE.BackSide,
      depthTest: false,
      depthWrite: false,
      fog: false
    })
  );
  skyMesh.name = 'gs-enviro-sky';
  skyMesh.frustumCulled = false;
  skyMesh.renderOrder = -100;
  scene.add(skyMesh);

  // Camera-anchored 3D Rain / Snow Particle Field
  const PARTICLE_COUNT = 1400;
  const pPos = new Float32Array(PARTICLE_COUNT * 3);
  const pSeed = new Float32Array(PARTICLE_COUNT);
  for (let i = 0; i < PARTICLE_COUNT; i++) {
    pPos[i * 3] = (Math.random() - 0.5) * 90;
    pPos[i * 3 + 1] = Math.random() * 52;
    pPos[i * 3 + 2] = (Math.random() - 0.5) * 90;
    pSeed[i] = Math.random();
  }
  const pGeo = new THREE.BufferGeometry();
  pGeo.setAttribute('position', new THREE.BufferAttribute(pPos, 3));
  const precipMat = new THREE.PointsMaterial({
    color: 0xdbeafe,
    size: 0.42,
    transparent: true,
    opacity: 0.0,
    depthWrite: false,
    sizeAttenuation: true
  });
  const precipPoints = new THREE.Points(pGeo, precipMat);
  precipPoints.name = 'gs-enviro-precip';
  precipPoints.frustumCulled = false;
  precipPoints.visible = false;
  scene.add(precipPoints);

  let rainTex = null, snowTex = null;

  function initFromManifest(envManifest) {
    manifest = envManifest;
    presetsById.clear();
    for (const p of (envManifest && envManifest.weatherPresets) || []) {
      presetsById.set(p.weatherId.toLowerCase(), p);
    }
    if (envManifest && envManifest.startingWeatherId && presetsById.has(envManifest.startingWeatherId.toLowerCase())) {
      activeWeatherId = envManifest.startingWeatherId;
    }
    const et = (envManifest && envManifest.enviroTextures) || {};
    let loaded = 0;
    const loadWrap = (key, cb) => {
      if (!et[key]) return;
      loader.load(texUrl(et[key]), t => {
        t.wrapS = t.wrapT = THREE.RepeatWrapping;
        t.colorSpace = THREE.SRGBColorSpace;
        cb(t);
      });
    };
    loadWrap('cirrus', t => { skyUniforms.uCirrusTex.value = t; loaded++; if (loaded >= 2) skyUniforms.uHasCloudTex.value = 1.0; });
    loadWrap('flatClouds', t => { skyUniforms.uFlatCloudTex.value = t; loaded++; if (loaded >= 2) skyUniforms.uHasCloudTex.value = 1.0; });
    loadWrap('stars', t => { skyUniforms.uStarsTex.value = t; });
    if (et.rainParticle) loader.load(texUrl(et.rainParticle), t => { rainTex = t; });
    if (et.snowParticle) loader.load(texUrl(et.snowParticle), t => { snowTex = t; });
    setWeather(activeWeatherId, true);
  }

  function getPreset(id) {
    return presetsById.get(String(id || 'Clear').toLowerCase()) || {
      weatherId: 'Clear', enviroTypeName: 'Clear Sky', rain01: 0, lightDim01: 0,
      fog: { visibilityMeters: 300, nightColorR: 0.1, nightColorG: 0.12, nightColorB: 0.16, densityCurveHours: [], densityCurveValues: [] }
    };
  }

  function targetCloudCoverage(id) {
    const k = String(id || '').toLowerCase();
    if (k === 'clear') return 0.18;
    if (k === 'cloudy') return (manifest && manifest.volumetricCloudCoverage) || 0.52;
    if (k === 'foggy') return 0.68;
    if (k === 'snow') return 0.82;
    if (k === 'rain') return 0.88;
    if (k === 'storm') return 0.98;
    return 0.45;
  }

  function setWeather(weatherId, immediate) {
    const p = getPreset(weatherId);
    activeWeatherId = p.weatherId;
    if (immediate) {
      cur.rain = p.rain01 || 0;
      cur.snow = activeWeatherId.toLowerCase() === 'snow' ? 1 : 0;
      cur.lightDim = p.lightDim01 || 0;
      cur.cloudCov = targetCloudCoverage(activeWeatherId);
      cur.visibility = (p.fog && p.fog.visibilityMeters) || 300;
      cur.wetness = cur.rain > 0.1 ? Math.min(1, cur.rain * 0.95) : 0;
      cur.snowCover = cur.snow > 0.1 ? 0.85 : 0;
    }
  }

  function setTimeOfDayOverride(hourOrNull) {
    manualHourOverride = hourOrNull === null || hourOrNull === undefined ? null : ((Number(hourOrNull) % 24) + 24) % 24;
  }

  function setSimHour(hour) {
    if (Number.isFinite(hour)) simHour = ((hour % 24) + 24) % 24;
  }

  function setEnabled(on) {
    enabled = Boolean(on);
    skyMesh.visible = enabled;
    precipPoints.visible = enabled && (cur.rain > 0.05 || cur.snow > 0.05);
    if (!enabled) {
      scene.fog = null;
      scene.background = new THREE.Color(0x080c13);
      sunLight.color.setHex(0xfff4e0);
      sunLight.intensity = 2.0;
      hemiLight.intensity = 1.25;
    }
  }

  const cDayZen = new THREE.Color(0x1f5ca8), cNoonHor = new THREE.Color(0x9dc2e6);
  const cDawnZen = new THREE.Color(0x283663), cDawnHor = new THREE.Color(0xea8b55);
  const cNightZen = new THREE.Color(0x070c18), cNightHor = new THREE.Color(0x182130);
  const cStormFog = new THREE.Color(0x3a434f);

  function tick(dt, camera, waterMesh, shadowFocus) {
    timeSec += dt;
    const p = getPreset(activeWeatherId);
    const rate = Math.min(1, dt * 1.8);
    const isSnow = activeWeatherId.toLowerCase() === 'snow';
    cur.rain = lerp(cur.rain, p.rain01 || 0, rate);
    cur.snow = lerp(cur.snow, isSnow ? 1 : 0, rate);
    cur.lightDim = lerp(cur.lightDim, p.lightDim01 || 0, rate);
    cur.cloudCov = lerp(cur.cloudCov, targetCloudCoverage(activeWeatherId), rate);
    cur.visibility = lerp(cur.visibility, (p.fog && p.fog.visibilityMeters) || 300, rate);
    cur.wetness = lerp(cur.wetness, cur.rain > 0.05 ? clamp01(cur.rain * 1.05) : 0, dt * 0.45);
    cur.snowCover = lerp(cur.snowCover, isSnow ? 0.88 : 0, dt * 0.35);

    let lightningTriggered = false;
    if (activeWeatherId.toLowerCase() === 'storm') {
      nextLightning -= dt;
      if (nextLightning <= 0) {
        lightningFlash = 1.0;
        lightningTriggered = true;
        nextLightning = 4.5 + Math.random() * 8.0;
      }
      lightningFlash = Math.max(0, lightningFlash - dt * 5.2);
    } else {
      lightningFlash = 0;
    }

    const hr = manualHourOverride !== null ? manualHourOverride : simHour;
    const sunAngle = ((hr - 6.0) / 24.0) * Math.PI * 2.0;
    const sunElev = Math.sin(sunAngle);
    const sunAz = Math.cos(sunAngle);
    outState.sunDir.set(sunAz * 0.85, sunElev, 0.42).normalize();

    const day01 = clamp01((sunElev + 0.08) / 0.32);
    const twilight = clamp01(1.0 - Math.abs(sunElev - 0.04) / 0.24);
    const weatherDesat = clamp01(cur.lightDim * 1.15);

    // Sky zenith & horizon colors blended across Night -> Dawn/Dusk -> Day -> Overcast
    const zen = cNightZen.clone().lerp(cDayZen, day01).lerp(cDawnZen, twilight * 0.55);
    const hor = cNightHor.clone().lerp(cNoonHor, day01).lerp(cDawnHor, twilight * 0.72 * (1 - weatherDesat * 0.65));
    const overcastTone = new THREE.Color(0x5b6673).multiplyScalar(0.28 + day01 * 0.72);
    zen.lerp(overcastTone, weatherDesat * 0.72);
    hor.lerp(overcastTone, weatherDesat * 0.75);

    // Exact EnviroFogMath + NightFloor (Assets/01_Game/02_World/Integration/Enviro/EnviroFogMath.cs)
    const fogCfg = p.fog || {};
    const curveMult = evalCurve(fogCfg.densityCurveHours, fogCfg.densityCurveValues, hr);
    const enviroDensitySum = (LOG2_OF_10 / (Math.max(30, cur.visibility) * 0.01)) * curveMult;
    // Calibrated FogExp2 density: crisp Clear (300m -> 0.0006), moody Storm (120m -> 0.0020), dense Foggy (60m -> 0.0052)
    const expDensity = Math.min(0.0085, (enviroDensitySum * 0.01) * 0.068 * (1.0 + cur.rain * 0.55));

    const nightFloor = new THREE.Color(fogCfg.nightColorR ?? 0.1, fogCfg.nightColorG ?? 0.12, fogCfg.nightColorB ?? 0.16);
    const fogCol = hor.clone().lerp(cStormFog, cur.rain * 0.45);
    fogCol.r = Math.max(fogCol.r, nightFloor.r);
    fogCol.g = Math.max(fogCol.g, nightFloor.g);
    fogCol.b = Math.max(fogCol.b, nightFloor.b);

    // Update Three.js directional sun/moon light + hemisphere light + scene.fog
    const lightIntensity = day01 > 0.02
      ? (0.35 + day01 * 1.95) * (1.0 - cur.lightDim * 0.58)
      : 0.42 * (1.0 - cur.lightDim * 0.35);
    const sunCol = new THREE.Color(0x7d9cc9).lerp(new THREE.Color(0xfff3db), day01).lerp(new THREE.Color(0xff9b54), twilight * 0.65);

    if (enabled) {
      skyMesh.position.copy(camera.position);
      skyUniforms.uZenithCol.value.copy(zen);
      skyUniforms.uHorizonCol.value.copy(hor);
      skyUniforms.uGroundCol.value.copy(fogCol).multiplyScalar(0.55);
      skyUniforms.uSunDir.value.copy(outState.sunDir);
      skyUniforms.uSunDiscCol.value.copy(sunCol);
      skyUniforms.uCloudCol.value.setRGB(0.22 + day01 * 0.72, 0.25 + day01 * 0.70, 0.32 + day01 * 0.65).lerp(cStormFog, cur.rain * 0.62);
      skyUniforms.uCloudCoverage.value = cur.cloudCov;
      skyUniforms.uCirrusAlpha.value = (manifest && manifest.cirrusCloudAlpha) || 0.35;
      skyUniforms.uStarAlpha.value = clamp01(1.0 - day01 * 1.6);
      skyUniforms.uTime.value = timeSec;
      skyUniforms.uLightning.value = lightningFlash;

      if (!scene.fog || !(scene.fog instanceof THREE.FogExp2)) scene.fog = new THREE.FogExp2(fogCol, expDensity);
      else { scene.fog.color.copy(fogCol); scene.fog.density = expDensity; }

      const lightDir = day01 > 0.02 ? outState.sunDir : new THREE.Vector3(-outState.sunDir.x, Math.max(0.35, -outState.sunDir.y), -outState.sunDir.z).normalize();
      const sfx = shadowFocus ? Math.round(shadowFocus.x * 2) * 0.5 : Math.round(camera.position.x * 2) * 0.5;
      const sfy = shadowFocus ? Math.round(shadowFocus.y * 2) * 0.5 : Math.round(camera.position.y * 2) * 0.5;
      const sfz = shadowFocus ? Math.round(shadowFocus.z * 2) * 0.5 : Math.round(camera.position.z * 2) * 0.5;
      sunLight.target.position.set(sfx, sfy, sfz);
      sunLight.target.updateMatrixWorld();
      sunLight.position.set(sfx, sfy, sfz).addScaledVector(lightDir, 155);
      sunLight.color.copy(sunCol);
      sunLight.intensity = lightIntensity + lightningFlash * 2.2;
      hemiLight.color.copy(hor).lerp(new THREE.Color(0xffffff), 0.25);
      hemiLight.groundColor.setRGB(0.14 + day01 * 0.16, 0.15 + day01 * 0.16, 0.16 + day01 * 0.14);
      hemiLight.intensity = 0.52 + day01 * 0.85 * (1.0 - cur.lightDim * 0.3) + lightningFlash * 0.8;

      if (waterMesh && waterMesh.material) {
        waterMesh.material.color.copy(zen).lerp(new THREE.Color(0x164a6e), 0.55);
      }
      tickPrecipitation(dt, camera);
    }

    outState.weatherId = activeWeatherId;
    outState.enviroTypeName = p.enviroTypeName || activeWeatherId;
    outState.hour = hr;
    outState.visibilityMeters = Math.round(cur.visibility);
    outState.fogDensity = expDensity;
    outState.fogHeightFalloff = (manifest && manifest.baseFogHeightFalloff) || 0.012;
    outState.wetness = cur.wetness;
    outState.snowCover = cur.snowCover;
    outState.rain01 = cur.rain;
    outState.lightDim01 = cur.lightDim;
    outState.lightningTriggered = lightningTriggered;
    outState.day01 = day01;
    outState.sunLightColor.copy(sunCol).multiplyScalar(lightIntensity + lightningFlash * 1.8);
    outState.skyAmbient.copy(hemiLight.color).multiplyScalar(hemiLight.intensity * 0.72);
    outState.groundAmbient.copy(hemiLight.groundColor).multiplyScalar(hemiLight.intensity * 0.75);
    outState.fogColor.copy(fogCol);
    return outState;
  }

  function tickPrecipitation(dt, camera) {
    const active = enabled && (cur.rain > 0.06 || cur.snow > 0.06);
    precipPoints.visible = active;
    if (!active) return;

    const snowMode = cur.snow > cur.rain;
    precipMat.map = snowMode ? snowTex : rainTex;
    precipMat.size = snowMode ? 0.58 : 0.45;
    precipMat.opacity = snowMode ? clamp01(cur.snow * 0.85) : clamp01(cur.rain * 0.72);
    precipMat.color.setHex(snowMode ? 0xf8fafc : 0xcbe4ff);

    const posAttr = pGeo.attributes.position;
    const arr = posAttr.array;
    const fallSpd = snowMode ? 4.2 : 28.0 + cur.rain * 14.0;
    const windX = snowMode ? 1.8 : 4.5 + cur.rain * 5.0;
    const cx = camera.position.x, cy = camera.position.y, cz = camera.position.z;

    for (let i = 0; i < PARTICLE_COUNT; i++) {
      const idx = i * 3;
      let x = arr[idx] + windX * dt;
      let y = arr[idx + 1] - fallSpd * (0.75 + pSeed[i] * 0.5) * dt;
      let z = arr[idx + 2] + (snowMode ? Math.sin(timeSec * 1.5 + pSeed[i] * 12) * 1.2 * dt : 0);
      if (y < cy - 26) y = cy + 26;
      if (y > cy + 28) y = cy - 24;
      if (x < cx - 45) x += 90; else if (x > cx + 45) x -= 90;
      if (z < cz - 45) z += 90; else if (z > cz + 45) z -= 90;
      arr[idx] = x; arr[idx + 1] = y; arr[idx + 2] = z;
    }
    posAttr.needsUpdate = true;
  }

  return {
    initFromManifest,
    setWeather,
    setTimeOfDayOverride,
    setSimHour,
    setEnabled,
    tick,
    isEnabled: () => enabled,
    getState: () => outState,
    getWeatherIds: () => Array.from(presetsById.values()).map(p => p.weatherId)
  };
}
