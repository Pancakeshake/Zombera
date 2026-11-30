/* unity-dig-crops-3d.js - Faithful Three.js port of Unity Zombera DiggingSystem.cs
   (1.5s hold-to-dig progress UI, spinning dig ring & dirt puffs) and CropPlotVisual.cs
   (3x3 grid, MaxPlants=9, spacing=0.7m, 5 CropStage visuals). Pure DOM + Three.js. */

export const CropStage = Object.freeze({ Empty: 0, Seeded: 1, Sprout: 2, Growing: 3, HarvestReady: 4 });

const STAGE_NAMES = ['Empty', 'Seeded', 'Sprout', 'Growing', 'HarvestReady'];
const DIG_DURATION = 1.5, DIG_RADIUS = 1.5, PLOT_SIZE = 2.4;
const MAX_PLANTS = 9, PLANTS_PER_ROW = 3, PLANT_SPACING = 0.7;
const BASE_STAGE_SEC = 30, WET_GROWTH_MULT = 2.5;
const DRY_SOIL_HEX = 0x5c422c, WET_SOIL_HEX = 0x2a1d14, STYLE_ID = 'uh-dig-progress-style';
const CROPS = {
  potato: { label: 'Potato', fruit: 0xfef3c7, leaf: 0x3b8c3b, tall: false, glow: 0xfde68a },
  tomato: { label: 'Tomato', fruit: 0xe53935, leaf: 0x2f7d32, tall: false, glow: 0xfca5a5 },
  wheat: { label: 'Wheat', fruit: 0xf5c542, leaf: 0x6b9e38, tall: true, glow: 0xfde047 },
  corn: { label: 'Corn', fruit: 0xfacc15, leaf: 0x458b35, tall: true, glow: 0xfef08a }
};
const DIG_CSS = '.uh-dig-bar{position:fixed;left:50%;bottom:136px;transform:translateX(-50%);width:252px;padding:7px 11px;'
  + 'background:rgba(12,14,18,0.92);border:1px solid rgba(217,155,58,0.72);border-radius:4px;'
  + 'box-shadow:0 4px 16px rgba(0,0,0,0.72);display:flex;flex-direction:column;gap:5px;pointer-events:none;z-index:2600;}'
  + '.uh-dig-bar[hidden]{display:none;}.uh-dig-lbl{font:800 11px/1.2 system-ui,sans-serif;letter-spacing:.08em;'
  + 'color:#f3d796;text-align:center;text-shadow:0 1px 2px #000;}.uh-dig-track{width:100%;height:7px;'
  + 'background:rgba(28,24,20,0.96);border:1px solid rgba(217,155,58,0.38);overflow:hidden;}'
  + '.uh-dig-fill{height:100%;width:0%;background:linear-gradient(90deg,#a16207,#eab308,#fde047);}';

const clamp01 = v => Math.max(0, Math.min(1, Number(v) || 0));
const clampStage = s => Math.max(0, Math.min(CropStage.HarvestReady, Math.floor(Number(s) || 0)));
const normalizeCropId = id => String(id || 'potato').trim().toLowerCase() || 'potato';

function getCropDef(cropId) {
  const key = normalizeCropId(cropId);
  return CROPS[key] || { label: key.charAt(0).toUpperCase() + key.slice(1), fruit: 0xf5c542, leaf: 0x3f8f3d, tall: false, glow: 0xfde68a };
}

const STAGE_MAP = { empty: 0, seeded: 1, planted: 1, sprout: 2, sprouting: 2, growing: 3, harvestready: 4, mature: 4, ready: 4 };
function parseStageValue(raw, readyFlag) {
  if (readyFlag) return CropStage.HarvestReady;
  if (typeof raw === 'number' && Number.isFinite(raw)) return clampStage(raw);
  return STAGE_MAP[String(raw || '').toLowerCase()] ?? CropStage.Empty;
}

function createSharedAssets(THREE) {
  const std = (color, roughness, metalness = 0.04, ex = null) =>
    new THREE.MeshStandardMaterial(ex ? { color, roughness, metalness, ...ex } : { color, roughness, metalness });
  const basic = (color, opacity) =>
    new THREE.MeshBasicMaterial({ color, transparent: true, opacity, side: THREE.DoubleSide, depthWrite: false });
  const g = {
    timberH: new THREE.BoxGeometry(PLOT_SIZE, 0.26, 0.14), timberV: new THREE.BoxGeometry(0.14, 0.26, PLOT_SIZE - 0.28),
    post: new THREE.BoxGeometry(0.17, 0.32, 0.17), soilBed: new THREE.BoxGeometry(PLOT_SIZE - 0.24, 0.20, PLOT_SIZE - 0.24),
    furrow: new THREE.BoxGeometry(PLOT_SIZE - 0.36, 0.07, 0.28), decal: new THREE.CircleGeometry(DIG_RADIUS, 20),
    mound: new THREE.SphereGeometry(0.11, 7, 5), seed: new THREE.SphereGeometry(0.032, 5, 4),
    stem: new THREE.CylinderGeometry(0.018, 0.024, 0.16, 5), sproutLeaf: new THREE.ConeGeometry(0.055, 0.13, 4),
    bush: new THREE.ConeGeometry(0.17, 0.44, 6), tallStalk: new THREE.CylinderGeometry(0.028, 0.04, 0.78, 5),
    ear: new THREE.CylinderGeometry(0.055, 0.042, 0.24, 6), canopy: new THREE.SphereGeometry(0.21, 7, 6),
    fruit: new THREE.SphereGeometry(0.062, 6, 5), glowRing: new THREE.RingGeometry(0.86, 1.18, 24),
    digOuter: new THREE.RingGeometry(DIG_RADIUS - 0.14, DIG_RADIUS, 32), digInner: new THREE.RingGeometry(0.18, DIG_RADIUS - 0.18, 28),
    clod: new THREE.BoxGeometry(0.09, 0.08, 0.09)
  };
  const m = {
    timber: std(0x6f4e32, 0.88), decal: std(0x3f2d1e, 0.98, 0.01), clod: std(0x523925, 0.95, 0.02),
    seed: std(0xd8c38a, 0.72, 0.02), sprout: std(0x68c448, 0.76, 0.03), grow: std(0x3a8d38, 0.78),
    digOuter: basic(0xeab308, 0.85), digInner: basic(0xca8a04, 0.34)
  };
  return { g, m, cropMats: new Map(), extraMats: [], std, basic };
}

function getCropMaterials(assets, cropId) {
  const key = normalizeCropId(cropId);
  if (assets.cropMats.has(key)) return assets.cropMats.get(key);
  const def = getCropDef(key);
  const leaf = assets.std(def.leaf, 0.78, 0.04);
  const fruit = assets.std(def.fruit, 0.48, 0.06, { emissive: def.fruit, emissiveIntensity: 0.22 });
  const glow = assets.basic(def.glow, 0.32);
  const entry = { def, leaf, fruit, glow };
  assets.cropMats.set(key, entry); assets.extraMats.push(leaf, fruit, glow);
  return entry;
}

function addMesh(THREE, parent, geo, mat, x, y, z, rx = 0, ry = 0, rz = 0, cast = false) {
  const mesh = new THREE.Mesh(geo, mat);
  mesh.position.set(x, y, z);
  if (rx || ry || rz) mesh.rotation.set(rx, ry, rz);
  mesh.castShadow = cast; mesh.receiveShadow = true;
  parent.add(mesh);
  return mesh;
}

function buildPlotBed(THREE, assets) {
  const { g, m } = assets;
  const group = new THREE.Group(), soilMat = assets.std(DRY_SOIL_HEX, 0.95, 0.02), h = PLOT_SIZE * 0.5 - 0.07;
  addMesh(THREE, group, g.decal, m.decal, 0, 0.015, 0, -Math.PI * 0.5);
  for (const [geo, x, y, z] of [
    [g.timberH, 0, 0.13, h], [g.timberH, 0, 0.13, -h], [g.timberV, h, 0.13, 0], [g.timberV, -h, 0.13, 0],
    [g.post, -h, 0.16, -h], [g.post, h, 0.16, -h], [g.post, -h, 0.16, h], [g.post, h, 0.16, h]
  ]) addMesh(THREE, group, geo, m.timber, x, y, z, 0, 0, 0, true);
  addMesh(THREE, group, g.soilBed, soilMat, 0, 0.11, 0);
  for (let r = -1; r <= 1; r++) addMesh(THREE, group, g.furrow, soilMat, 0, 0.21, r * PLANT_SPACING);
  const cropsGroup = new THREE.Group(); cropsGroup.position.set(0, 0.24, 0); group.add(cropsGroup);
  return { group, soilMat, cropsGroup };
}

function buildSlotPlant(THREE, assets, plot, idx, cm) {
  const { g, m } = assets;
  const slot = new THREE.Group();
  const put = (geo, mat, x, y, z, rx = 0, ry = 0, rz = 0, cast = false) => addMesh(THREE, slot, geo, mat, x, y, z, rx, ry, rz, cast);
  slot.position.set(((idx % PLANTS_PER_ROW) - 1) * PLANT_SPACING, 0, (Math.floor(idx / PLANTS_PER_ROW) - 1) * PLANT_SPACING);
  slot.rotation.y = (idx * 1.91) % 6.28;
  if (plot.stage === CropStage.Seeded) {
    put(g.mound, plot.soilMat, 0, 0.02, 0).scale.set(1.25, 0.55, 1.25);
    put(g.seed, m.seed, 0.02, 0.075, -0.01);
  } else if (plot.stage === CropStage.Sprout) {
    put(g.stem, m.sprout, 0, 0.08, 0);
    put(g.sproutLeaf, m.sprout, 0.055, 0.15, 0, 0, 0, -0.68);
    put(g.sproutLeaf, m.sprout, -0.055, 0.15, 0, 0, 0, 0.68);
  } else if (plot.stage === CropStage.Growing) {
    put(g.bush, m.grow, 0, 0.22, 0, 0, 0, 0, true);
    put(g.bush, cm.leaf, 0.04, 0.36, -0.03, 0.15, 0.7, -0.1, true).scale.set(0.68, 0.62, 0.68);
  } else if (plot.stage === CropStage.HarvestReady && cm.def.tall) {
    put(g.tallStalk, cm.leaf, 0, 0.39, 0, 0, 0, 0, true);
    put(g.ear, cm.fruit, 0.04, 0.76, 0.02, 0.16, 0.3, -0.12, true);
    put(g.ear, cm.fruit, -0.04, 0.66, -0.03, -0.12, 1.1, 0.14, true);
  } else if (plot.stage === CropStage.HarvestReady) {
    put(g.bush, cm.leaf, 0, 0.24, 0, 0, 0, 0, true);
    put(g.canopy, cm.leaf, 0, 0.42, 0, 0, 0, 0, true);
    for (const [fx, fy, fz] of [[0.13, 0.46, 0.06], [-0.11, 0.38, -0.09], [0.02, 0.56, -0.05]]) put(g.fruit, cm.fruit, fx, fy, fz);
  }
  return slot;
}

function refreshPlotVisual(THREE, assets, plot) {
  if (plot.shownStage === plot.stage && plot.shownCrop === plot.cropId) return;
  while (plot.cropsGroup.children.length > 0) plot.cropsGroup.remove(plot.cropsGroup.children[plot.cropsGroup.children.length - 1]);
  plot.glowMesh = null; plot.shownStage = plot.stage; plot.shownCrop = plot.cropId;
  if (plot.stage === CropStage.Empty) return;
  const cm = getCropMaterials(assets, plot.cropId);
  for (let i = 0; i < MAX_PLANTS; i++) plot.cropsGroup.add(buildSlotPlant(THREE, assets, plot, i, cm));
  if (plot.stage === CropStage.HarvestReady) plot.glowMesh = addMesh(THREE, plot.cropsGroup, assets.g.glowRing, cm.glow, 0, 0.04, 0, -Math.PI * 0.5);
}

function createDigFxRig(THREE, assets) {
  const group = new THREE.Group(); group.visible = false;
  const outer = new THREE.Mesh(assets.g.digOuter, assets.m.digOuter); outer.rotation.x = -Math.PI * 0.5; outer.position.y = 0.06;
  const inner = new THREE.Mesh(assets.g.digInner, assets.m.digInner); inner.rotation.x = -Math.PI * 0.5; inner.position.y = 0.05;
  group.add(outer, inner);
  const puffs = [];
  for (let i = 0; i < 12; i++) {
    const mesh = new THREE.Mesh(assets.g.clod, assets.m.clod), angle = i * 0.5236;
    mesh.visible = false; group.add(mesh);
    puffs.push({ mesh, age: (i / 12) * 0.55, life: 0.55, vx: Math.cos(angle) * 1.15, vy: 1.7, vz: Math.sin(angle) * 1.15, angle });
  }
  return { group, outer, inner, puffs };
}

function createDigProgressDom() {
  if (typeof document === 'undefined' || !document.body) return null;
  if (document.head && !document.getElementById(STYLE_ID)) {
    const st = document.createElement('style'); st.id = STYLE_ID; st.textContent = DIG_CSS; document.head.appendChild(st);
  }
  const mk = (cls, txt) => { const d = document.createElement('div'); d.className = cls; if (txt) d.textContent = txt; return d; };
  const root = mk('uh-dig-bar'), label = mk('uh-dig-lbl', 'DIGGING SOIL PLOT... 0%'), track = mk('uh-dig-track'), fill = mk('uh-dig-fill');
  root.hidden = true; track.appendChild(fill); root.appendChild(label); root.appendChild(track); document.body.appendChild(root);
  return { root, label, fill };
}

export function createUnityDigAndCrops(THREE, vp, extra, audio) {
  const parent = vp && (vp.scene || vp.worldGroup);
  const rootGroup = new THREE.Group(); rootGroup.name = 'unity-dig-crops-layer';
  if (parent) parent.add(rootGroup);
  const ensureAttached = () => { if (parent && rootGroup.parent !== parent) parent.add(rootGroup); };
  const assets = createSharedAssets(THREE), digFx = createDigFxRig(THREE, assets), dom = createDigProgressDom();
  rootGroup.add(digFx.group);

  const plots = new Map();
  const dig = { active: false, x: 0, y: 0, z: 0, cropId: 'potato', elapsed: 0, progress01: 0, sfxAccum: 0 };
  let nextPlotNum = 0, simTime = 0, dugCount = 0, harvestedCount = 0;

  const playSfx = (bank, opts) => { if (audio && typeof audio.playBank === 'function') { try { audio.playBank(bank, opts); } catch {} } };
  const resolveY = (x, y, z, fn) => {
    const sampler = fn || (extra && (extra.terrainYAt || extra.getTerrainY));
    if (typeof sampler === 'function') {
      const ty = Number(sampler(x, z));
      if (Number.isFinite(ty)) return ty + 0.04;
    }
    return (typeof y === 'number' && Number.isFinite(y)) ? y : 0;
  };
  const setSoilWet = (plot, wet) => { plot.watered = Boolean(wet); plot.soilMat.color.setHex(plot.watered ? WET_SOIL_HEX : DRY_SOIL_HEX); plot.soilMat.roughness = plot.watered ? 0.78 : 0.95; };

  function resolvePlot(key) {
    if (key && typeof key === 'object') return plots.get(key.id) || plots.get(key.plotId) || null;
    if (plots.has(key)) return plots.get(key);
    const str = String(key);
    if (plots.has(str)) return plots.get(str);
    for (const p of plots.values()) if (String(p.backendId) === str) return p;
    return null;
  }

  function cancelDig() {
    Object.assign(dig, { active: false, elapsed: 0, progress01: 0, sfxAccum: 0 });
    digFx.group.visible = false;
    for (const pf of digFx.puffs) pf.mesh.visible = false;
    if (dom) dom.root.hidden = true;
  }
  function startDig(x, y, z, cropId = 'potato') {
    ensureAttached();
    const gx = Number(x) || 0, gz = Number(z) || 0, gy = resolveY(gx, y, gz);
    Object.assign(dig, { active: true, x: gx, y: gy, z: gz, cropId: normalizeCropId(cropId), elapsed: 0, progress01: 0, sfxAccum: 0 });
    digFx.group.position.set(gx, gy, gz); digFx.group.visible = true; digFx.inner.scale.set(0.15, 0.15, 1);
    digFx.puffs.forEach((pf, i) => { pf.age = (i / digFx.puffs.length) * pf.life; pf.mesh.visible = true; });
    if (dom) { dom.root.hidden = false; dom.label.textContent = 'DIGGING SOIL PLOT... 0%'; dom.fill.style.width = '0%'; }
    playSfx('footstep.dirt', { volume: 0.45, pitchJitter: 0.12 });
    return true;
  }
  function plantPlot(x, y, z, cropId = 'potato', initialStage = CropStage.Seeded, forcedId = null, backendId = null) {
    ensureAttached();
    const gx = Number(x) || 0, gz = Number(z) || 0, gy = resolveY(gx, y, gz);
    const id = forcedId || ('plot_' + (++nextPlotNum)), bed = buildPlotBed(THREE, assets);
    bed.group.position.set(gx, gy, gz); rootGroup.add(bed.group);
    const plot = {
      id, backendId, x: gx, y: gy, z: gz, cropId: normalizeCropId(cropId), stage: clampStage(initialStage),
      watered: false, growthTimer: 0, seed: (++nextPlotNum) * 1.37, group: bed.group, soilMat: bed.soilMat,
      cropsGroup: bed.cropsGroup, glowMesh: null, shownStage: -1, shownCrop: ''
    };
    refreshPlotVisual(THREE, assets, plot); plots.set(id, plot);
    return { id, plotId: id, x: gx, y: gy, z: gz, cropId: plot.cropId, stage: plot.stage, watered: false };
  }
  function waterPlot(plotId) {
    const plot = resolvePlot(plotId);
    if (!plot) return false;
    setSoilWet(plot, true);
    if (plot.stage > CropStage.Empty && plot.stage < CropStage.HarvestReady) { plot.stage += 1; plot.growthTimer = 0; refreshPlotVisual(THREE, assets, plot); }
    playSfx('ui.confirm', { volume: 0.45, pitchJitter: 0.06 });
    return true;
  }
  function harvestPlot(plotId) {
    const plot = resolvePlot(plotId);
    if (!plot || plot.stage < CropStage.HarvestReady) return false;
    plot.stage = CropStage.Seeded; plot.growthTimer = 0; setSoilWet(plot, false); refreshPlotVisual(THREE, assets, plot);
    harvestedCount += 1;
    if (extra && extra.playtest && typeof extra.playtest.act === 'function') {
      try { Promise.resolve(extra.playtest.act('farm.harvest', plot.backendId != null ? { plotId: plot.backendId } : {})).catch(() => {}); } catch {}
    }
    playSfx('loot.pickup', { volume: 0.72 });
    return true;
  }
  function advanceAllPlots(stages = 1) {
    const delta = Math.max(1, Math.floor(Number(stages) || 1));
    let advanced = 0;
    for (const plot of plots.values()) {
      if (plot.stage === CropStage.Empty || plot.stage >= CropStage.HarvestReady) continue;
      plot.stage = Math.min(CropStage.HarvestReady, plot.stage + delta); plot.growthTimer = 0;
      refreshPlotVisual(THREE, assets, plot); advanced += 1;
    }
    return advanced;
  }
  function stepDig(step) {
    if (!dig.active) return;
    dig.elapsed += step; dig.sfxAccum += step; dig.progress01 = clamp01(dig.elapsed / DIG_DURATION);
    const pct = Math.round(dig.progress01 * 100), sc = 0.15 + dig.progress01 * 0.85;
    if (dom) { dom.label.textContent = 'DIGGING SOIL PLOT... ' + pct + '%'; dom.fill.style.width = pct + '%'; }
    digFx.outer.rotation.z += step * 2.8; digFx.inner.scale.set(sc, sc, 1);
    for (const pf of digFx.puffs) {
      pf.age += step;
      if (pf.age >= pf.life) { pf.age %= pf.life; pf.angle += 1.1; pf.vx = Math.cos(pf.angle) * 1.15; pf.vz = Math.sin(pf.angle) * 1.15; pf.vy = 1.7; }
      pf.mesh.position.set(pf.vx * pf.age, Math.max(0.04, pf.vy * pf.age - 3.6 * pf.age * pf.age), pf.vz * pf.age);
      pf.mesh.rotation.x += step * 5; pf.mesh.rotation.y += step * 4;
    }
    if (dig.sfxAccum >= 0.55) { dig.sfxAccum = 0; playSfx('footstep.dirt', { volume: 0.4, pitchJitter: 0.12 }); }
    if (dig.progress01 < 1) return;
    const { x, y, z, cropId } = dig;
    cancelDig(); dugCount += 1; plantPlot(x, y, z, cropId, CropStage.Seeded);
    playSfx('footstep.dirt', { volume: 0.72, pitchJitter: 0.08 });
  }
  function stepPlot(plot, step, isRaining) {
    if (isRaining && !plot.watered) setSoilWet(plot, true);
    if (plot.stage >= CropStage.Seeded && plot.stage < CropStage.HarvestReady) {
      plot.growthTimer += step * (plot.watered ? WET_GROWTH_MULT : 1);
      while (plot.growthTimer >= BASE_STAGE_SEC && plot.stage < CropStage.HarvestReady) { plot.growthTimer -= BASE_STAGE_SEC; plot.stage += 1; refreshPlotVisual(THREE, assets, plot); }
    }
    if (plot.glowMesh) {
      const pulse = 0.96 + 0.06 * Math.sin(simTime * 3.2 + plot.seed);
      plot.glowMesh.scale.set(pulse, pulse, 1); plot.glowMesh.material.opacity = 0.26 + 0.12 * Math.sin(simTime * 3.2);
    }
    if (plot.stage >= CropStage.Growing) plot.cropsGroup.rotation.z = Math.sin(simTime * 1.8 + plot.seed) * 0.025;
  }
  function tick(dt, envState) {
    const step = Math.min(0.25, Math.max(0, Number(dt) || 0));
    simTime += step; stepDig(step);
    const rain = Number(envState && (envState.rainIntensity ?? envState.rain01) || 0);
    const isRaining = rain > 0.15 || Boolean(envState && envState.isRaining);
    for (const plot of plots.values()) stepPlot(plot, step, isRaining);
  }
  function bindBackendPlot(pl, idx, anchor, terrainYFn, cropId, stage) {
    const bKey = 'backend_' + pl.plotId, existing = plots.get(bKey) || resolvePlot(pl.plotId);
    if (existing) {
      if (typeof pl.x === 'number' && typeof pl.z === 'number' && Math.hypot(existing.x - pl.x, existing.z - pl.z) > 0.25) {
        existing.x = pl.x; existing.z = pl.z; existing.y = resolveY(pl.x, pl.y, pl.z, terrainYFn);
        existing.group.position.set(existing.x, existing.y, existing.z);
      }
      return existing;
    }
    const wx = typeof pl.x === 'number' ? pl.x : (anchor.x - 6 + (idx % 3) * 2.8);
    const wz = typeof pl.z === 'number' ? pl.z : (anchor.z + 4 + Math.floor(idx / 3) * 2.8);
    for (const p of plots.values()) if (Math.hypot(p.x - wx, p.z - wz) <= 1.8) { p.backendId = pl.plotId; return p; }
    plantPlot(wx, resolveY(wx, pl.y, wz, terrainYFn), wz, cropId, stage, bKey, pl.plotId);
    return plots.get(bKey);
  }
  function syncFromBackendPlots(farmPlots, terrainYFn) {
    const list = Array.isArray(farmPlots) ? farmPlots : [], keepIds = new Set();
    const anchor = vp && vp.getPlayerPos ? vp.getPlayerPos() : { x: 0, y: 0, z: 0 };
    for (let i = 0; i < list.length; i++) {
      const pl = list[i];
      if (!pl || pl.plotId === undefined) continue;
      const stage = parseStageValue(pl.stage, pl.ready), cropId = normalizeCropId(pl.cropId || 'potato');
      const target = bindBackendPlot(pl, i, anchor, terrainYFn, cropId, stage);
      keepIds.add(target.id); target.cropId = cropId; target.stage = stage;
      setSoilWet(target, Boolean(pl.watered)); refreshPlotVisual(THREE, assets, target);
    }
    for (const [id, plot] of plots) {
      if (id.startsWith('backend_') && !keepIds.has(id)) { rootGroup.remove(plot.group); plot.soilMat.dispose(); plots.delete(id); }
    }
  }
  function getInteractables() {
    const out = [];
    for (const plot of plots.values()) {
      const name = getCropDef(plot.cropId).label, ready = plot.stage >= CropStage.HarvestReady, empty = plot.stage === CropStage.Empty;
      const label = ready ? ('Harvest Mature ' + name + ' Plot') : (empty ? ('Plant ' + name + ' Plot') : ('Water ' + name + ' Plot'));
      const onInteract = ready ? () => harvestPlot(plot.id)
        : (empty ? () => { plot.stage = CropStage.Seeded; plot.growthTimer = 0; refreshPlotVisual(THREE, assets, plot); playSfx('footstep.dirt', { volume: 0.5 }); } : () => waterPlot(plot.id));
      out.push({ id: plot.id, plotId: plot.backendId ?? plot.id, x: plot.x, y: plot.y + 0.35, z: plot.z, kind: 'farm', label, ready, stage: plot.stage, watered: plot.watered, cropId: plot.cropId, onInteract });
    }
    return out;
  }
  function getStats() {
    const stages = { Empty: 0, Seeded: 0, Sprout: 0, Growing: 0, HarvestReady: 0 };
    let wateredCount = 0;
    for (const p of plots.values()) { stages[STAGE_NAMES[p.stage]] += 1; if (p.watered) wateredCount += 1; }
    return { digging: dig.active, digProgress01: Number(dig.progress01.toFixed(3)), plotCount: plots.size, matureCount: stages.HarvestReady, wateredCount, dugCount, harvestedCount, stages };
  }
  function dispose() {
    cancelDig();
    for (const plot of plots.values()) { rootGroup.remove(plot.group); plot.soilMat.dispose(); }
    plots.clear();
    if (rootGroup.parent) rootGroup.parent.remove(rootGroup);
    for (const r of [...Object.values(assets.g), ...Object.values(assets.m), ...assets.extraMats]) if (r && r.dispose) r.dispose();
    if (dom && dom.root.parentNode) dom.root.parentNode.removeChild(dom.root);
  }
  return {
    tick, startDig, cancelDig, isDigging: () => dig.active, plantPlot, waterPlot, harvestPlot,
    advanceAllPlots, syncFromBackendPlots, getInteractables, getStats, dispose
  };
}
