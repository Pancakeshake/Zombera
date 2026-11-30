/* unity-fire-water-3d.js - Port of Unity Zombera FireDirector/FireDef (campfires, burn barrels,
   molotovs with flickering lights, embers, smoke & rain dousing) and WaterBodyRuntime/WaterOceanRingMeshBuilder. */

const FIRE_PRESETS = {
  campfire: { key: 'campfire', tier: 'Small', lightRadius: 11, lightIntensity: 1.8, zoneRadius: 2.2, warmRadius: 5.8, damagePerSecond: 6, timedSeconds: 0, rainCanDouse: true, rainDimFactor: 0.5, douseSec: 28, color: 0xff7b29, flameY: 0.22, smokeHex: 0x6b7280 },
  burnBarrel: { key: 'burnBarrel', tier: 'Small', lightRadius: 10, lightIntensity: 1.6, zoneRadius: 1.8, warmRadius: 5.2, damagePerSecond: 8, timedSeconds: 0, rainCanDouse: false, rainDimFactor: 0.65, douseSec: 0, color: 0xff6b1a, flameY: 0.90, smokeHex: 0x525864 },
  molotov: { key: 'molotov', tier: 'Medium', lightRadius: 13, lightIntensity: 2.2, zoneRadius: 3.4, warmRadius: 6.8, damagePerSecond: 18, timedSeconds: 22, rainCanDouse: true, rainDimFactor: 0.45, douseSec: 12, color: 0xff4d1a, flameY: 0.08, smokeHex: 0x262930 }
};

const PROP_FIRE_RE = /campfire|fire|barrel|torch|brazier/i;
const RING_PAD = 6000, EMBER_COUNT = 96, SMOKE_COUNT = 64;
const WATER_VERT = `varying vec3 vWorldPos; void main(){ vec4 wp = modelMatrix * vec4(position, 1.0); vWorldPos = wp.xyz; gl_Position = projectionMatrix * viewMatrix * wp; }`;
const WATER_FRAG = `uniform float uTime, uDay01, uRain01, uFogDensity;
uniform vec3 uSunDir, uFogColor; uniform vec4 uBounds; varying vec3 vWorldPos;
void main(){
  vec2 p = vWorldPos.xz; float t = uTime, chop = 1.0 + uRain01 * 0.85;
  float nx = cos(p.x * 0.21 + t * 1.15) * 0.21 + cos((p.x + p.y) * 0.34 - t * 1.4) * 0.16 + cos(p.x * 0.62 - t * 2.1 + p.y * 0.18) * 0.12 * chop;
  float nz = cos(p.y * 0.25 - t * 0.95) * 0.25 + sin((p.x - p.y) * 0.31 + t * 1.2) * 0.14 + sin(p.y * 0.58 + t * 1.9 - p.x * 0.15) * 0.12 * chop;
  vec3 N = normalize(vec3(-nx * 0.36, 1.0, -nz * 0.36)), V = normalize(cameraPosition - vWorldPos);
  float deepT = clamp(length(max(max(uBounds.xy - p, p - uBounds.zw), vec2(0.0))) / 220.0, 0.0, 1.0);
  vec3 baseCol = mix(vec3(0.118, 0.420, 0.482), vec3(0.055, 0.227, 0.322), deepT);
  float dayLuma = 0.22 + 0.78 * uDay01;
  vec3 skyRefl = mix(vec3(0.06, 0.10, 0.17), mix(vec3(0.42, 0.64, 0.84), vec3(0.36, 0.41, 0.47), uRain01 * 0.8), uDay01);
  float fresnel = clamp(0.06 + 0.88 * pow(1.0 - max(dot(N, V), 0.0), 4.0), 0.0, 0.94);
  vec3 col = mix(baseCol * dayLuma * (1.0 - uRain01 * 0.22), skyRefl, fresnel);
  vec3 L = normalize(uSunDir), H = normalize(L + V), mDir = normalize(vec3(-L.x, max(0.22, -L.y), -L.z));
  float spec = (pow(max(dot(N, H), 0.0), 112.0) * 1.35 + pow(max(dot(N, H), 0.0), 22.0) * 0.18) * smoothstep(-0.04, 0.18, L.y) * (1.0 - uRain01 * 0.72);
  col += mix(vec3(1.0, 0.78, 0.54), vec3(1.0, 0.96, 0.86), uDay01) * spec + vec3(0.68, 0.80, 0.98) * pow(max(dot(N, normalize(mDir + V)), 0.0), 72.0) * 0.38 * (1.0 - uDay01) * (1.0 - uRain01 * 0.6);
  col += vec3(smoothstep(0.55, 0.95, sin(p.x * 0.4 + p.y * 0.35 + t * 1.6)) * (1.0 - deepT) * 0.09 * dayLuma);
  float fogF = clamp(1.0 - exp(-pow(length(cameraPosition - vWorldPos) * uFogDensity, 2.0)), 0.0, 0.96);
  gl_FragColor = vec4(mix(col, uFogColor, fogF), mix(0.88, 0.97, deepT));
}`;

const clamp01 = v => Math.max(0, Math.min(1, v));
function resolvePreset(key) {
  const k = String(key || 'campfire').toLowerCase();
  if (k.includes('barrel')) return FIRE_PRESETS.burnBarrel;
  if (k.includes('molotov') || k.includes('oil') || k.includes('hazard')) return FIRE_PRESETS.molotov;
  return FIRE_PRESETS.campfire;
}

function makeSoftDotTexture(THREE) {
  if (typeof document === 'undefined') return null;
  const c = document.createElement('canvas'); c.width = c.height = 32;
  const ctx = c.getContext('2d');
  if (!ctx) return null;
  const g = ctx.createRadialGradient(16, 16, 1, 16, 16, 15);
  g.addColorStop(0, 'rgba(255,255,255,1)'); g.addColorStop(0.45, 'rgba(255,255,255,0.65)'); g.addColorStop(1, 'rgba(255,255,255,0)');
  ctx.fillStyle = g; ctx.fillRect(0, 0, 32, 32);
  const tex = new THREE.CanvasTexture(c); tex.needsUpdate = true; return tex;
}

function analyzeTerrainSea(terrain, manifest) {
  const ox = Number.isFinite(terrain?.ox) ? terrain.ox : 0, oz = Number.isFinite(terrain?.oz) ? terrain.oz : 0;
  const spanX = (terrain?.W && terrain?.cell) ? terrain.W * terrain.cell : (Number(manifest?.worldSize) || 2048);
  const spanZ = (terrain?.H && terrain?.cell) ? terrain.H * terrain.cell : spanX;
  let minH = Number.isFinite(terrain?.minH) ? terrain.minH : (Number.isFinite(terrain?.minY) ? terrain.minY : (Number(manifest?.minHeight) || 0));
  const heights = terrain?.heights;
  if (!heights || !heights.length) return { ox, oz, spanX, spanZ, seaY: minH + 0.15, includeInterior: false };
  const stride = Math.max(1, Math.floor(heights.length / 4096)), samples = [];
  minH = Infinity;
  for (let i = 0; i < heights.length; i += stride) { const h = heights[i]; if (Number.isFinite(h)) { if (h < minH) minH = h; samples.push(h); } }
  if (!samples.length) return { ox, oz, spanX, spanZ, seaY: 0.15, includeInterior: false };
  const targetY = minH + 0.15;
  let below = 0;
  for (let i = 0; i < samples.length; i++) if (samples[i] <= targetY) below++;
  if (below / samples.length <= 0.05) return { ox, oz, spanX, spanZ, seaY: targetY, includeInterior: true };
  samples.sort((a, b) => a - b);
  const p03 = samples[Math.floor(samples.length * 0.03)];
  return p03 > minH + 0.02
    ? { ox, oz, spanX, spanZ, seaY: Math.min(targetY, p03), includeInterior: true }
    : { ox, oz, spanX, spanZ, seaY: minH + 0.15, includeInterior: false };
}

function buildWaterGeometry(THREE, spec) {
  const { ox, oz, spanX, spanZ, seaY, includeInterior } = spec;
  const x0 = ox, x1 = ox + spanX, z0 = oz, z1 = oz + spanZ;
  const X0 = x0 - RING_PAD, X1 = x1 + RING_PAD, Z0 = z0 - RING_PAD, Z1 = z1 + RING_PAD;
  const quads = [[X0, Z0, X1, z0], [X0, z1, X1, Z1], [X0, z0, x0, z1], [x1, z0, X1, z1]];
  if (includeInterior) quads.push([x0, z0, x1, z1]);
  const pos = new Float32Array(quads.length * 12), nrm = new Float32Array(quads.length * 12), idx = [];
  for (let i = 0; i < quads.length; i++) {
    const [ax, az, bx, bz] = quads[i], v = i * 4, o = v * 3;
    pos.set([ax, seaY, az, ax, seaY, bz, bx, seaY, bz, bx, seaY, az], o);
    nrm[o + 1] = nrm[o + 4] = nrm[o + 7] = nrm[o + 10] = 1;
    idx.push(v, v + 1, v + 2, v, v + 2, v + 3);
  }
  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.BufferAttribute(pos, 3)); geo.setAttribute('normal', new THREE.BufferAttribute(nrm, 3));
  geo.setIndex(idx); geo.computeBoundingSphere(); return geo;
}

function createSharedFireAssets(THREE) {
  const mkGlow = (color, opacity) => new THREE.MeshBasicMaterial({ color, transparent: true, opacity, depthWrite: false, blending: THREE.AdditiveBlending });
  const flameOuter = new THREE.ConeGeometry(0.28, 0.92, 7).translate(0, 0.44, 0);
  const flameMid = new THREE.ConeGeometry(0.19, 0.68, 7).translate(0, 0.32, 0);
  const flameCore = new THREE.ConeGeometry(0.11, 0.44, 6).translate(0, 0.20, 0);
  return {
    stoneGeo: new THREE.DodecahedronGeometry(0.16, 0), logGeo: new THREE.CylinderGeometry(0.065, 0.08, 0.95, 6),
    ashGeo: new THREE.CircleGeometry(0.64, 12), drumGeo: new THREE.CylinderGeometry(0.31, 0.31, 0.90, 14, 1, true),
    drumBaseGeo: new THREE.CircleGeometry(0.30, 12), hoopGeo: new THREE.TorusGeometry(0.315, 0.018, 6, 16),
    scorchGeo: new THREE.CircleGeometry(2.05, 16), fuelGeo: new THREE.CircleGeometry(1.18, 12), flameOuter, flameMid, flameCore,
    stoneMat: new THREE.MeshStandardMaterial({ color: 0x5c6066, roughness: 0.92, metalness: 0.05 }),
    logMat: new THREE.MeshStandardMaterial({ color: 0x2a1d15, roughness: 0.95, metalness: 0.02 }),
    ashMat: new THREE.MeshStandardMaterial({ color: 0x1b1a19, roughness: 1.0, metalness: 0 }),
    emberBedMat: new THREE.MeshBasicMaterial({ color: 0xd9480f }),
    rustMat: new THREE.MeshStandardMaterial({ color: 0x5c3322, roughness: 0.80, metalness: 0.52, side: THREE.DoubleSide }),
    hoopMat: new THREE.MeshStandardMaterial({ color: 0x3b261d, roughness: 0.68, metalness: 0.64 }),
    scorchMat: new THREE.MeshBasicMaterial({ color: 0x141211, transparent: true, opacity: 0.72, depthWrite: false }),
    fuelMat: mkGlow(0xe8590c, 0.52), outerMat: mkGlow(0xff5500, 0.78), midMat: mkGlow(0xff9914, 0.86), coreMat: mkGlow(0xfff1a8, 0.94)
  };
}

function addDisc(THREE, g, geo, mat, y) { const m = new THREE.Mesh(geo, mat); m.rotation.x = -Math.PI * 0.5; m.position.y = y; g.add(m); }
function addFlameCluster(THREE, parent, a, x, y, z, scale) {
  const h = new THREE.Group(); h.position.set(x, y, z); h.scale.setScalar(scale); h.userData.baseScale = scale;
  h.add(new THREE.Mesh(a.flameOuter, a.outerMat), new THREE.Mesh(a.flameMid, a.midMat), new THREE.Mesh(a.flameCore, a.coreMat));
  parent.add(h); return h;
}

function populateCampfire(THREE, g, a, flames) {
  addDisc(THREE, g, a.ashGeo, a.ashMat, 0.03);
  for (let i = 0; i < 9; i++) {
    const ang = (i / 9) * Math.PI * 2, st = new THREE.Mesh(a.stoneGeo, a.stoneMat);
    st.position.set(Math.cos(ang) * 0.66, 0.09, Math.sin(ang) * 0.66); st.scale.set(1.1 + (i % 3) * 0.14, 0.68, 0.92 + (i % 2) * 0.2); st.rotation.y = ang; g.add(st);
  }
  for (let i = 0; i < 4; i++) {
    const ang = (i / 4) * Math.PI + 0.3, log = new THREE.Mesh(a.logGeo, a.logMat);
    log.position.set(Math.cos(ang) * 0.12, 0.14, Math.sin(ang) * 0.12); log.rotation.set(0.35, ang, Math.PI * 0.42); g.add(log);
  }
  for (const [x, y, z, s] of [[0, 0.18, 0, 1.05], [0.14, 0.16, -0.1, 0.66], [-0.13, 0.16, 0.11, 0.62]]) flames.push(addFlameCluster(THREE, g, a, x, y, z, s));
}

function populateBurnBarrel(THREE, g, a, flames) {
  const drum = new THREE.Mesh(a.drumGeo, a.rustMat); drum.position.y = 0.45; drum.castShadow = drum.receiveShadow = true; g.add(drum);
  addDisc(THREE, g, a.drumBaseGeo, a.emberBedMat, 0.82);
  for (const hy of [0.28, 0.64, 0.89]) { const hp = new THREE.Mesh(a.hoopGeo, a.hoopMat); hp.rotation.x = Math.PI * 0.5; hp.position.y = hy; g.add(hp); }
  flames.push(addFlameCluster(THREE, g, a, 0, 0.84, 0, 0.95), addFlameCluster(THREE, g, a, 0.09, 0.84, 0.08, 0.58));
}

function populateMolotov(THREE, g, a, flames) {
  addDisc(THREE, g, a.scorchGeo, a.scorchMat, 0.03); addDisc(THREE, g, a.fuelGeo, a.fuelMat, 0.04);
  for (const [ox, oz, s] of [[0, 0, 1.25], [0.85, 0.45, 0.88], [-0.9, 0.35, 0.82], [0.35, -0.95, 0.84], [-0.55, -0.75, 0.76]]) flames.push(addFlameCluster(THREE, g, a, ox, 0.05, oz, s));
}

function buildFireVisual(THREE, preset, assets) {
  const g = new THREE.Group(), flames = [];
  if (preset.key === 'campfire') populateCampfire(THREE, g, assets, flames);
  else if (preset.key === 'burnBarrel') populateBurnBarrel(THREE, g, assets, flames);
  else populateMolotov(THREE, g, assets, flames);
  const light = new THREE.PointLight(preset.color, preset.lightIntensity, preset.lightRadius, 1.5);
  light.position.y = preset.flameY + 0.9; g.add(light);
  return { group: g, flames, light };
}

function createParticlePool(THREE, count, size, additive, dotTex) {
  const pos = new Float32Array(count * 3), col = new Float32Array(count * 3);
  for (let i = 0; i < count; i++) pos[i * 3 + 1] = -9999;
  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.BufferAttribute(pos, 3)); geo.setAttribute('color', new THREE.BufferAttribute(col, 3));
  const mat = new THREE.PointsMaterial({ size, map: dotTex, vertexColors: true, transparent: true, opacity: additive ? 0.95 : 0.42, depthWrite: false, sizeAttenuation: true, blending: additive ? THREE.AdditiveBlending : THREE.NormalBlending });
  const pts = new THREE.Points(geo, mat); pts.frustumCulled = false; pts.visible = false;
  const slots = Array.from({ length: count }, (_, i) => ({ age: (i / count) * 1.4, life: 1.0 + (i % 7) * 0.14, vx: 0, vy: 1, vz: 0 }));
  return { pts, geo, mat, pos, col, slots };
}

function stepParticlePool(pool, list, dt, simTime, isEmber, tmpCol) {
  pool.pts.visible = list.length > 0;
  if (!list.length) return;
  const { pos, col, slots } = pool;
  for (let i = 0; i < slots.length; i++) {
    const s = slots[i], k = i * 3; s.age += dt;
    if (s.age >= s.life) {
      const f = list[i % list.length], sp = f.preset.key === 'molotov' ? 1.25 : 0.26;
      s.age = 0; s.life = isEmber ? (0.85 + Math.random() * 0.95) : (1.6 + Math.random() * 1.4);
      s.vx = (Math.random() - 0.5) * (isEmber ? 0.55 : 0.35); s.vy = isEmber ? (1.1 + Math.random() * 1.25) : (0.65 + Math.random() * 0.55); s.vz = (Math.random() - 0.5) * (isEmber ? 0.55 : 0.35);
      pos[k] = f.x + (Math.random() - 0.5) * sp; pos[k + 1] = f.y + f.preset.flameY + (isEmber ? 0.25 : 0.55); pos[k + 2] = f.z + (Math.random() - 0.5) * sp;
      tmpCol.setHex(isEmber ? (Math.random() < 0.45 ? 0xffe066 : 0xff6b1a) : f.preset.smokeHex);
      col[k] = tmpCol.r; col[k + 1] = tmpCol.g; col[k + 2] = tmpCol.b; continue;
    }
    const sw = Math.sin(simTime * 3.2 + i) * 0.14;
    pos[k] += (s.vx + sw) * dt; pos[k + 1] += s.vy * dt; pos[k + 2] += (s.vz - sw) * dt;
    if (isEmber) { col[k] *= 0.992; col[k + 1] *= 0.978; col[k + 2] *= 0.95; }
    else if (1 - s.age / s.life < 0.25) { col[k] *= 0.96; col[k + 1] *= 0.96; col[k + 2] *= 0.96; }
  }
  pool.geo.attributes.position.needsUpdate = true; pool.geo.attributes.color.needsUpdate = true;
}

export function createUnityFireAndWater(THREE, vp, audio) {
  const fireParent = vp && (vp.scene || vp.worldGroup), fireGroup = new THREE.Group();
  fireGroup.name = 'unity-fire-layer'; if (fireParent) fireParent.add(fireGroup);
  const assets = createSharedFireAssets(THREE), dotTex = makeSoftDotTexture(THREE);
  const embers = createParticlePool(THREE, EMBER_COUNT, 0.16, true, dotTex);
  const smoke = createParticlePool(THREE, SMOKE_COUNT, 0.72, false, dotTex);
  fireGroup.add(embers.pts, smoke.pts);

  const fires = new Map(), propBindings = new Map(), tmpCol = new THREE.Color();
  let nextId = 0, simTime = 0, seaY = 0, rainDimmed = false;
  let waterMesh = null, waterMat = null, builtTerrain = null, hiddenLegacyWater = null;
  let lastPlayerHazard = { nearFire: false, warm: false, burning: false, dps: 0, preset: null, dist: Infinity };
  const waterUniforms = {
    uTime: { value: 0 }, uSunDir: { value: new THREE.Vector3(-0.4, 0.75, 0.4).normalize() },
    uDay01: { value: 0.8 }, uRain01: { value: 0 }, uFogColor: { value: new THREE.Color(0x9ab4cf) },
    uFogDensity: { value: 0.0008 }, uBounds: { value: new THREE.Vector4(0, 0, 2048, 2048) }
  };

  function syncWaterLayer() {
    const parent = vp && (vp.worldGroup || vp.scene), terrain = vp?.world?.terrain, manifest = vp?.world?.manifest;
    if (!parent || (!terrain && !manifest)) return;
    if (waterMesh && waterMesh.parent === parent && builtTerrain === terrain) return;
    if (waterMesh && waterMesh.parent === parent) { parent.remove(waterMesh); waterMesh.geometry.dispose(); if (waterMat) waterMat.dispose(); }
    const spec = analyzeTerrainSea(terrain, manifest); seaY = spec.seaY;
    waterUniforms.uBounds.value.set(spec.ox, spec.oz, spec.ox + spec.spanX, spec.oz + spec.spanZ);
    waterMat = new THREE.ShaderMaterial({ uniforms: waterUniforms, vertexShader: WATER_VERT, fragmentShader: WATER_FRAG, transparent: true, depthWrite: false, side: THREE.DoubleSide });
    waterMesh = new THREE.Mesh(buildWaterGeometry(THREE, spec), waterMat);
    waterMesh.name = 'water-ocean-layer'; waterMesh.renderOrder = 2; parent.add(waterMesh); builtTerrain = terrain;
    const legacy = vp?.world?.terrainApi?.waterMesh;
    if (legacy && spec.includeInterior) { legacy.visible = false; hiddenLegacyWater = legacy; }
  }

  function removeFireById(id) {
    const entry = fires.get(id); if (!entry) return false;
    fireGroup.remove(entry.group); fires.delete(id);
    for (const [pk, fid] of propBindings) if (fid === id) propBindings.delete(pk);
    return true;
  }

  function spawnFire(x, y, z, presetKey = 'campfire') {
    const preset = resolvePreset(presetKey), id = 'fire_' + (++nextId);
    const fx = Number(x) || 0, fy = Number(y) || 0, fz = Number(z) || 0, vis = buildFireVisual(THREE, preset, assets);
    vis.group.position.set(fx, fy, fz); fireGroup.add(vis.group);
    const handle = { id, preset: preset.key, x: fx, y: fy, z: fz, extinguish: () => removeFireById(id) };
    fires.set(id, { id, preset, x: fx, y: fy, z: fz, group: vis.group, flames: vis.flames, light: vis.light, age: 0, wetAccum: 0, seed: nextId * 1.618, handle });
    if (audio && typeof audio.playBank === 'function') { try { audio.playBank(preset.key === 'molotov' ? 'fire.ignite' : 'ui.click', { volume: 0.25 }); } catch {} }
    return handle;
  }

  function extinguishNearest(x, z, maxDist = 5) {
    let bestId = null, bestD = maxDist;
    for (const f of fires.values()) { const d = Math.hypot(f.x - x, f.z - z); if (d <= bestD) { bestD = d; bestId = f.id; } }
    return bestId ? removeFireById(bestId) : false;
  }

  function syncFromBaseProps(baseStructures, terrainYFn) {
    const list = Array.isArray(baseStructures) ? baseStructures : (baseStructures?.pieces || baseStructures?.structures || []), seen = new Set();
    for (const p of list) {
      if (!p) continue;
      const tag = String(p.pieceId || p.defId || p.name || p.kind || p.category || p.type || '');
      if (!PROP_FIRE_RE.test(tag)) continue;
      const key = String(p.id !== undefined ? p.id : `${tag}_${Math.round(p.x || 0)}_${Math.round(p.z || 0)}`); seen.add(key);
      const px = Number(p.x) || 0, pz = Number(p.z) || 0, py = typeof terrainYFn === 'function' ? (Number(terrainYFn(px, pz)) || 0) : (Number(p.y) || 0);
      const existing = fires.get(propBindings.get(key));
      if (existing) { existing.x = px; existing.y = py; existing.z = pz; existing.group.position.set(px, py, pz); continue; }
      propBindings.set(key, spawnFire(px, py, pz, /barrel/i.test(tag) ? 'burnBarrel' : (/molotov/i.test(tag) ? 'molotov' : 'campfire')).id);
    }
    for (const [k, fid] of propBindings) if (!seen.has(k)) removeFireById(fid);
  }

  function ensureCampfireNear(x, z, terrainYFn) {
    const px = Number(x) || 0, pz = Number(z) || 0;
    for (const f of fires.values()) if (Math.hypot(f.x - px, f.z - pz) <= 14) return f.handle;
    const fx = px + 3.2, fz = pz + 2.4;
    return spawnFire(fx, typeof terrainYFn === 'function' ? (Number(terrainYFn(fx, fz)) || 0) : 0, fz, 'campfire');
  }

  function updateWaterUniforms(envState, rain, day01) {
    waterUniforms.uTime.value = simTime; waterUniforms.uDay01.value = day01; waterUniforms.uRain01.value = rain;
    if (envState?.sunDir && Number.isFinite(envState.sunDir.x)) waterUniforms.uSunDir.value.set(envState.sunDir.x, envState.sunDir.y, envState.sunDir.z).normalize();
    if (envState?.fogColor) waterUniforms.uFogColor.value.copy(envState.fogColor);
    else if (vp?.scene?.fog?.color) waterUniforms.uFogColor.value.copy(vp.scene.fog.color);
    waterUniforms.uFogDensity.value = Number(envState?.fogDensity ?? vp?.scene?.fog?.density ?? 0.0008) || 0.0008;
  }

  function tickSingleFire(f, step, rain, rainT, nightBoost, playerPos) {
    f.age += step;
    if (f.preset.timedSeconds > 0 && f.age >= f.preset.timedSeconds) return true;
    if (f.preset.rainCanDouse && rain > 0.55) { f.wetAccum += step * (rain - 0.45); if (f.preset.douseSec > 0 && f.wetAccum >= f.preset.douseSec) return true; }
    else f.wetAccum = Math.max(0, f.wetAccum - step * 4);
    const lifeFade = f.preset.timedSeconds > 0 ? clamp01((f.preset.timedSeconds - f.age) / 2.5) : 1;
    const wetFade = f.preset.douseSec > 0 ? clamp01(1 - (f.wetAccum / f.preset.douseSec) * 0.65) : 1;
    const rainMult = 1 - rainT * (1 - f.preset.rainDimFactor);
    const flick = 0.84 + 0.11 * Math.sin(simTime * 11.7 + f.seed) + 0.05 * Math.sin(simTime * 24.3 + f.seed * 1.9);
    const scaleK = Math.max(0.25, rainMult * lifeFade * wetFade);
    for (let i = 0; i < f.flames.length; i++) {
      const fl = f.flames[i], bs = fl.userData.baseScale || 1, ph = simTime * (9 + i * 2.1) + f.seed + i;
      fl.scale.y = bs * scaleK * (0.88 + 0.24 * Math.sin(ph)); fl.scale.x = fl.scale.z = bs * scaleK * (0.92 + 0.12 * Math.cos(ph * 1.3)); fl.rotation.y = ph * 0.35;
    }
    f.light.visible = !(playerPos && Math.hypot(f.x - playerPos.x, f.z - playerPos.z) > 95);
    f.light.intensity = f.preset.lightIntensity * flick * rainMult * nightBoost * lifeFade * wetFade;
    f.light.distance = f.preset.lightRadius * (0.94 + 0.06 * flick);
    return false;
  }

  function getFireHazardAt(x, z) {
    if (x === undefined || z === undefined) return lastPlayerHazard;
    let best = null, bestD = Infinity;
    for (const f of fires.values()) { const d = Math.hypot(f.x - x, f.z - z); if (d < bestD) { bestD = d; best = f; } }
    if (!best) return { nearFire: false, warm: false, burning: false, dps: 0, preset: null, dist: Infinity };
    const burning = bestD <= best.preset.zoneRadius;
    return { nearFire: bestD <= best.preset.lightRadius, warm: bestD <= best.preset.warmRadius, burning, dps: burning ? best.preset.damagePerSecond : 0, preset: best.preset.key, dist: bestD };
  }

  function tick(dt, envState, playerPos) {
    const step = Math.min(0.1, Math.max(0, Number(dt) || 0)); simTime += step; syncWaterLayer();
    const rain = clamp01(Number(envState?.rainIntensity ?? envState?.rain01 ?? 0) || 0);
    const day01 = typeof envState?.day01 === 'number' ? clamp01(envState.day01) : 0.78;
    rainDimmed = rain > 0.15; updateWaterUniforms(envState, rain, day01);
    const nightBoost = 1.0 + (1.0 - day01) * 0.55, rainT = rain > 0.15 ? clamp01((rain - 0.15) / 0.85) : 0, expired = [];
    for (const f of fires.values()) if (tickSingleFire(f, step, rain, rainT, nightBoost, playerPos)) expired.push(f.id);
    for (const id of expired) removeFireById(id);
    const activeList = Array.from(fires.values());
    stepParticlePool(embers, activeList, step, simTime, true, tmpCol); stepParticlePool(smoke, activeList, step, simTime, false, tmpCol);
    if (playerPos && Number.isFinite(playerPos.x)) lastPlayerHazard = getFireHazardAt(playerPos.x, playerPos.z);
  }

  function getStats() { return { activeFires: fires.size, waterActive: Boolean(waterMesh && waterMesh.parent), seaY, rainDimmed }; }

  function dispose() {
    for (const id of Array.from(fires.keys())) removeFireById(id);
    if (fireGroup.parent) fireGroup.parent.remove(fireGroup);
    if (waterMesh && waterMesh.parent) waterMesh.parent.remove(waterMesh);
    if (waterMesh?.geometry) waterMesh.geometry.dispose();
    if (waterMat) waterMat.dispose();
    if (hiddenLegacyWater) hiddenLegacyWater.visible = true;
    embers.geo.dispose(); embers.mat.dispose(); smoke.geo.dispose(); smoke.mat.dispose();
    if (dotTex) dotTex.dispose();
    for (const v of Object.values(assets)) if (v && typeof v.dispose === 'function') v.dispose();
  }

  syncWaterLayer();
  return { spawnFire, extinguishNearest, syncFromBaseProps, ensureCampfireNear, tick, getFireHazardAt, getStats, dispose };
}
