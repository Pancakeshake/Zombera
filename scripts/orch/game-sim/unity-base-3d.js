/* unity-base-3d.js - 3D base-building structure meshes, live power grid props,
   and growing farm plots for the Game Sim Unity parity viewport. */
import { createGardenWorkPadLayer, pointHitsPocketPark, isCampClusterClear, findSafeCampFallback, campEntriesHitPark } from './unity-base-garden-pad.js';

const TIER_PALETTE = [
  { base: 0x9a754c, trim: 0x6b4d2e, rough: 0.84, metal: 0.06 },
  { base: 0x9a754c, trim: 0x6b4d2e, rough: 0.84, metal: 0.06 },
  { base: 0x7c8691, trim: 0x525c66, rough: 0.68, metal: 0.28 },
  { base: 0x68737f, trim: 0x4b5561, rough: 0.88, metal: 0.10 },
  { base: 0x435263, trim: 0x26313d, rough: 0.42, metal: 0.70 }
];

const STRUCTURE_RULES = [
  [/doorway|door/, 'doorway'], [/window/, 'window'], [/gate|fence/, 'gate'],
  [/sandbag|barricade/, 'sandbag'], [/turret|trap/, 'turret'], [/claim|flag/, 'claim'],
  [/floor|foundation|deck|roof/, 'floor'], [/half_?wall|wall/, 'wall']
];

function makeMat(THREE, color, rough = 0.78, metal = 0.12, extra = null) {
  return new THREE.MeshStandardMaterial(extra ? { color, roughness: rough, metalness: metal, ...extra } : { color, roughness: rough, metalness: metal });
}

function addPart(THREE, grp, geo, mat, x, y, z, rx = 0, ry = 0, rz = 0) {
  const m = new THREE.Mesh(geo, mat);
  m.position.set(x, y, z);
  if (rx) m.rotation.x = rx;
  if (ry) m.rotation.y = ry;
  if (rz) m.rotation.z = rz;
  m.castShadow = true;
  m.receiveShadow = true;
  grp.add(m);
  return m;
}

function addBox(THREE, grp, w, h, d, mat, x, y, z, rx = 0, ry = 0, rz = 0) {
  return addPart(THREE, grp, new THREE.BoxGeometry(w, h, d), mat, x, y, z, rx, ry, rz);
}
function addBoxes(THREE, grp, mat, specs) {
  for (const s of specs) addBox(THREE, grp, s[0], s[1], s[2], mat, s[3], s[4], s[5], s[6] || 0, s[7] || 0, s[8] || 0);
}
function addCyl(THREE, grp, rt, rb, h, seg, mat, x, y, z, rx = 0, ry = 0, rz = 0) {
  return addPart(THREE, grp, new THREE.CylinderGeometry(rt, rb, h, seg), mat, x, y, z, rx, ry, rz);
}
function buildTripod(THREE, g, mat, legH, midY, rMid, rBot) {
  const legGeo = new THREE.CylinderGeometry(0.036, 0.048, legH, 6);
  for (let i = 0; i < 3; i++) {
    const a = (i * Math.PI * 2) / 3;
    const leg = addPart(THREE, g, legGeo, mat, Math.sin(a) * rMid, midY, Math.cos(a) * rMid);
    leg.lookAt(Math.sin(a) * rBot, 0, Math.cos(a) * rBot); leg.rotateX(Math.PI * 0.5);
  }
}
function classifyStructureKind(piece) {
  const s = (String(piece.pieceId || '') + ' ' + String(piece.category || '')).toLowerCase();
  for (const [re, kind] of STRUCTURE_RULES) if (re.test(s)) return kind;
  return 'fallback';
}

function buildWall(THREE, g, w, h, d, mat, trim) {
  const pw = Math.min(0.18, w * 0.12), bh = Math.min(0.16, h * 0.12);
  const sw = Math.max(0.2, w - pw * 2), sh = Math.max(0.2, h - bh * 2);
  addBox(THREE, g, Math.max(0.1, w - pw), Math.max(0.1, h - bh), d * 0.72, mat, 0, h * 0.5, 0);
  addBoxes(THREE, g, trim, [
    [pw, h, d, -(w * 0.5 - pw * 0.5), h * 0.5, 0], [pw, h, d, w * 0.5 - pw * 0.5, h * 0.5, 0],
    [w, bh, d * 1.06, 0, h - bh * 0.5, 0], [w, bh, d * 1.06, 0, bh * 0.5, 0],
    [Math.max(0.1, w - pw), bh * 0.72, d * 0.96, 0, h * 0.5, 0],
    [Math.hypot(sw, sh), bh * 0.65, d * 0.88, 0, h * 0.5, 0, 0, 0, Math.atan2(sh, sw)]
  ]);
}

function buildDoorway(THREE, g, w, h, d, mat, trim, tier) {
  const pw = w * 0.27, lh = h * 0.22, ow = Math.max(0.4, w - pw * 2), oh = Math.max(0.6, h - lh), dz = -d * 0.12;
  addBoxes(THREE, g, mat, [[pw, h, d, -(w * 0.5 - pw * 0.5), h * 0.5, 0], [pw, h, d, w * 0.5 - pw * 0.5, h * 0.5, 0], [w, lh, d, 0, h - lh * 0.5, 0]]);
  addBoxes(THREE, g, trim, [[0.08, oh, d * 1.08, -(ow * 0.5 + 0.02), oh * 0.5, 0], [0.08, oh, d * 1.08, ow * 0.5 + 0.02, oh * 0.5, 0], [ow + 0.14, 0.1, d * 1.08, 0, oh + 0.03, 0]]);
  const doorMat = makeMat(THREE, tier >= 3 ? 0x3b4754 : 0x6b4b32, tier >= 3 ? 0.48 : 0.78, tier >= 3 ? 0.58 : 0.08);
  addBox(THREE, g, ow - 0.08, oh - 0.04, d * 0.34, doorMat, 0, oh * 0.5, dz);
  addBoxes(THREE, g, makeMat(THREE, 0x252b33, 0.45, 0.7), [[0.22, 0.07, d * 0.42, -ow * 0.36, oh * 0.76, dz], [0.22, 0.07, d * 0.42, -ow * 0.36, oh * 0.24, dz]]);
  addBox(THREE, g, 0.14, 0.05, d * 0.58, makeMat(THREE, 0xd4a843, 0.25, 0.85), ow * 0.34, oh * 0.48, dz);
}

function buildWindow(THREE, g, w, h, d, mat, trim) {
  const sh = h * 0.36, hh = h * 0.22, mh = Math.max(0.3, h - sh - hh), jw = w * 0.22, ww = Math.max(0.3, w - jw * 2), midY = sh + mh * 0.5;
  addBoxes(THREE, g, mat, [[w, sh, d, 0, sh * 0.5, 0], [w, hh, d, 0, h - hh * 0.5, 0], [jw, mh, d, -(w * 0.5 - jw * 0.5), midY, 0], [jw, mh, d, w * 0.5 - jw * 0.5, midY, 0]]);
  addBoxes(THREE, g, trim, [[ww + 0.18, 0.09, d * 1.24, 0, sh, 0], [0.06, mh, 0.12, 0, midY, 0], [ww, 0.06, 0.12, 0, midY, 0]]);
  addBox(THREE, g, ww, mh, 0.05, makeMat(THREE, 0x1b3042, 0.14, 0.62, { transparent: true, opacity: 0.46 }), 0, midY, 0);
}

function buildGate(THREE, g, w, h, d, mat, trim) {
  const pd = Math.max(d, 0.24), px = w * 0.5 - 0.1;
  addBoxes(THREE, g, trim, [[0.2, h, pd, -px, h * 0.5, 0], [0.2, h, pd, px, h * 0.5, 0], [w - 0.14, 0.1, 0.11, 0, h * 0.85, 0], [w - 0.14, 0.1, 0.11, 0, h * 0.5, 0], [w - 0.14, 0.1, 0.11, 0, h * 0.18, 0]]);
  addBoxes(THREE, g, mat, [[0.26, 0.08, pd + 0.05, -px, h + 0.04, 0], [0.26, 0.08, pd + 0.05, px, h + 0.04, 0]]);
  const count = Math.max(4, Math.min(9, Math.round(w * 2.5))), span = Math.max(0.4, w - 0.52);
  for (let i = 0; i < count; i++) addBox(THREE, g, 0.08, h * 0.86, 0.06, mat, -span * 0.5 + (i / (count - 1)) * span, h * 0.48, 0);
}

function buildSandbag(THREE, g, w, h, d) {
  const matA = makeMat(THREE, 0xa89878, 0.92, 0.02), matB = makeMat(THREE, 0x9b8a6b, 0.92, 0.02);
  const r0 = Math.min(0.18, Math.max(0.13, d * 0.34)), cols = Math.max(2, Math.min(6, Math.round(w / 0.56)));
  const stepX = w / cols, len = Math.max(0.14, stepX - r0 * 2.05);
  const geo = typeof THREE.CapsuleGeometry === 'function' ? new THREE.CapsuleGeometry(r0, len, 4, 8) : new THREE.CylinderGeometry(r0, r0, len + r0 * 2, 8);
  const rows = Math.max(3, Math.min(5, Math.round(Math.min(h, 1.45) / (r0 * 1.45))));
  for (let r = 0; r < rows; r++) {
    const cnt = r % 2 === 1 ? Math.max(1, cols - 1) : cols, x0 = -((cnt - 1) * stepX) * 0.5;
    for (let c = 0; c < cnt; c++) {
      const m = addPart(THREE, g, geo, (r + c) % 2 === 0 ? matA : matB, x0 + c * stepX, r0 * 0.68 + r * r0 * 1.32, r % 2 === 0 ? 0.03 : -0.03, 0, 0, Math.PI * 0.5);
      m.scale.set(0.66, 1, 1.18);
    }
  }
}

function buildTurret(THREE, g, w, h) {
  const steel = makeMat(THREE, 0x3b4550, 0.44, 0.72), gun = makeMat(THREE, 0x222830, 0.36, 0.82);
  const hubY = Math.max(0.85, Math.min(h * 0.52, 1.45)), headY = hubY + 0.28;
  buildTripod(THREE, g, steel, hubY * 1.2, hubY * 0.5, 0.28, 0.62);
  addCyl(THREE, g, 0.18, 0.22, 0.22, 8, steel, 0, hubY, 0);
  addBox(THREE, g, 0.46, 0.34, 0.56, steel, 0, headY, 0);
  const bGeo = new THREE.CylinderGeometry(0.038, 0.044, 0.86, 8);
  addPart(THREE, g, bGeo, gun, -0.11, headY + 0.02, 0.62, Math.PI * 0.5);
  addPart(THREE, g, bGeo, gun, 0.11, headY + 0.02, 0.62, Math.PI * 0.5);
  addBox(THREE, g, 0.24, 0.28, 0.36, makeMat(THREE, 0x4d5d3b, 0.76, 0.16), 0.35, headY - 0.04, -0.02);
  addPart(THREE, g, new THREE.SphereGeometry(0.055, 6, 6), new THREE.MeshBasicMaterial({ color: 0xef4444 }), 0, headY + 0.2, 0.22);
}

function buildClaim(THREE, g, w, h) {
  const bw = Math.min(Math.max(w * 0.45, 0.8), 1.2), poleH = Math.max(h, 3.2), flagY = 0.42 + poleH - 0.46;
  const poleMat = makeMat(THREE, 0x94a3b8, 0.35, 0.8), gold = makeMat(THREE, 0xeab308, 0.52, 0.25);
  addBox(THREE, g, bw, 0.42, bw, makeMat(THREE, 0x68737f, 0.88, 0.08), 0, 0.21, 0);
  addCyl(THREE, g, 0.14, 0.18, 0.18, 8, poleMat, 0, 0.5, 0);
  addCyl(THREE, g, 0.045, 0.06, poleH, 8, poleMat, 0, 0.42 + poleH * 0.5, 0);
  addPart(THREE, g, new THREE.SphereGeometry(0.09, 8, 8), gold, 0, 0.44 + poleH, 0);
  addBox(THREE, g, 0.72, 0.68, 0.04, gold, 0.38, flagY, 0, 0, 0.08);
  addBox(THREE, g, 0.58, 0.64, 0.04, makeMat(THREE, 0xd97706, 0.58, 0.18), 0.98, flagY - 0.02, -0.06, 0, -0.14);
}

function buildFloor(THREE, g, w, h, d, mat, trim) {
  const sh = Math.min(h, 0.34), sd = d < 1.0 ? w : d, e = 0.14;
  addBox(THREE, g, Math.max(0.2, w - e), sh * 0.84, Math.max(0.2, sd - e), mat, 0, sh * 0.42, 0);
  addBoxes(THREE, g, trim, [[w, sh, e, 0, sh * 0.5, sd * 0.5 - e * 0.5], [w, sh, e, 0, sh * 0.5, -(sd * 0.5 - e * 0.5)], [e, sh, sd, w * 0.5 - e * 0.5, sh * 0.5, 0], [e, sh, sd, -(w * 0.5 - e * 0.5), sh * 0.5, 0]]);
}

function buildFallback(THREE, g, w, h, d, mat, trim) {
  const p = 0.14;
  addBox(THREE, g, Math.max(0.1, w - 0.1), Math.max(0.1, h - 0.1), Math.max(0.1, d - 0.04), mat, 0, h * 0.5, 0);
  addBoxes(THREE, g, trim, [[p, h, d, -(w * 0.5 - p * 0.5), h * 0.5, 0], [p, h, d, w * 0.5 - p * 0.5, h * 0.5, 0], [w, p, d * 1.04, 0, h - p * 0.5, 0], [w, p, d * 1.04, 0, p * 0.5, 0]]);
}

const STRUCTURE_BUILDERS = { wall: buildWall, doorway: buildDoorway, window: buildWindow, gate: buildGate, sandbag: buildSandbag, turret: buildTurret, claim: buildClaim, floor: buildFloor, fallback: buildFallback };

export function buildStructureMesh(THREE, piece) {
  const p = piece || {}, w = Math.max(0.3, Number(p.width) || 2.4), h = Math.max(0.2, Number(p.height) || 2.6), d = Math.max(0.15, Number(p.depth) || 0.45);
  const tier = Math.max(1, Math.min(4, Math.round(Number(p.tier) || 1))), pal = TIER_PALETTE[tier];
  const mat = makeMat(THREE, pal.base, pal.rough, pal.metal);
  const trim = makeMat(THREE, pal.trim, Math.min(0.92, pal.rough + 0.06), Math.min(0.85, pal.metal + 0.12));
  const kind = classifyStructureKind(p), g = new THREE.Group();
  g.name = 'unity-struct-' + kind;
  (STRUCTURE_BUILDERS[kind] || buildFallback)(THREE, g, w, h, d, mat, trim, tier);
  return g;
}

function makeLightPoolTexture(THREE) {
  if (typeof document === 'undefined') return null;
  const c = document.createElement('canvas'); c.width = 128; c.height = 128;
  const ctx = c.getContext('2d');
  if (!ctx) return null;
  const grad = ctx.createRadialGradient(64, 64, 4, 64, 64, 62);
  grad.addColorStop(0, 'rgba(255,244,205,0.95)'); grad.addColorStop(0.45, 'rgba(255,210,120,0.45)'); grad.addColorStop(1, 'rgba(255,180,80,0)');
  ctx.fillStyle = grad; ctx.fillRect(0, 0, 128, 128);
  const tex = new THREE.CanvasTexture(c); tex.needsUpdate = true;
  return tex;
}

function buildGeneratorProp(THREE, isLarge) {
  const g = new THREE.Group(), cage = makeMat(THREE, 0x1c2026, 0.52, 0.62);
  addBox(THREE, g, 1.08, 0.52, 0.64, makeMat(THREE, 0x4d5d3b, 0.72, 0.26), 0, 0.4, 0);
  addBox(THREE, g, 0.92, 0.24, 0.58, makeMat(THREE, 0xd4a017, 0.56, 0.34), -0.05, 0.78, 0);
  addBoxes(THREE, g, cage, [
    [1.35, 0.14, 0.88, 0, 0.07, 0], [1.3, 0.06, 0.06, 0, 1.0, 0.38], [1.3, 0.06, 0.06, 0, 1.0, -0.38],
    [0.06, 0.96, 0.06, -0.62, 0.55, -0.38], [0.06, 0.96, 0.06, 0.62, 0.55, -0.38],
    [0.06, 0.96, 0.06, -0.62, 0.55, 0.38], [0.06, 0.96, 0.06, 0.62, 0.55, 0.38]
  ]);
  addCyl(THREE, g, 0.05, 0.06, 0.65, 8, cage, 0.42, 1.12, -0.18);
  const ledMat = new THREE.MeshBasicMaterial({ color: 0x22c55e });
  addPart(THREE, g, new THREE.SphereGeometry(0.07, 8, 8), ledMat, -0.58, 0.72, 0.34);
  if (isLarge) g.scale.setScalar(1.22);
  return { group: g, ledMat, kind: 'generator' };
}

function buildWaterPumpProp(THREE) {
  const g = new THREE.Group(), steel = makeMat(THREE, 0x8b98a8, 0.4, 0.72), motor = makeMat(THREE, 0x374151, 0.55, 0.5);
  addBoxes(THREE, g, motor, [[1.25, 0.1, 0.85, 0, 0.05, 0], [0.44, 0.36, 0.4, 0.36, 0.28, 0]]);
  addCyl(THREE, g, 0.38, 0.38, 1.28, 12, makeMat(THREE, 0x2b6cb0, 0.46, 0.45), -0.18, 0.74, 0);
  addCyl(THREE, g, 0.41, 0.41, 0.08, 12, steel, -0.18, 0.32, 0);
  addCyl(THREE, g, 0.41, 0.41, 0.08, 12, steel, -0.18, 1.15, 0);
  addCyl(THREE, g, 0.05, 0.05, 0.88, 8, steel, 0.38, 0.88, 0);
  addCyl(THREE, g, 0.05, 0.05, 0.48, 8, steel, 0.16, 1.32, 0, 0, 0, Math.PI * 0.5);
  const ledMat = new THREE.MeshBasicMaterial({ color: 0x22c55e });
  addPart(THREE, g, new THREE.SphereGeometry(0.065, 8, 8), ledMat, 0.58, 0.42, 0.16);
  return { group: g, ledMat, kind: 'water_pump' };
}

function buildFloodlightProp(THREE, poolTex) {
  const g = new THREE.Group(), metal = makeMat(THREE, 0x475569, 0.42, 0.72), bulbMat = new THREE.MeshBasicMaterial({ color: 0x475569 });
  buildTripod(THREE, g, metal, 1.15, 0.46, 0.28, 0.65);
  addCyl(THREE, g, 0.038, 0.05, 3.2, 8, metal, 0, 1.65, 0);
  addBox(THREE, g, 0.92, 0.07, 0.07, metal, 0, 3.26, 0);
  addBoxes(THREE, g, makeMat(THREE, 0x1e293b, 0.5, 0.58), [[0.32, 0.22, 0.18, -0.28, 3.36, 0.04, 0.35], [0.32, 0.22, 0.18, 0.28, 3.36, 0.04, 0.35]]);
  addBoxes(THREE, g, bulbMat, [[0.26, 0.16, 0.04, -0.28, 3.34, 0.13, 0.35], [0.26, 0.16, 0.04, 0.28, 3.34, 0.13, 0.35]]);
  const light = new THREE.PointLight(0xffe0a3, 0, 22, 1.4); light.position.set(0, 3.1, 0.25); light.visible = false; g.add(light);
  const pool = new THREE.Mesh(new THREE.PlaneGeometry(13, 13), new THREE.MeshBasicMaterial({ color: 0xffd98a, map: poolTex, transparent: true, opacity: 0.55, blending: THREE.AdditiveBlending, depthWrite: false }));
  pool.rotation.x = -Math.PI * 0.5; pool.position.y = 0.07; pool.visible = false; g.add(pool);
  return { group: g, bulbMat, light, pool, kind: 'floodlight' };
}

function buildFarmPlotProp(THREE) {
  const g = new THREE.Group(), soilMat = makeMat(THREE, 0x6e563f, 0.95, 0.02);
  addBoxes(THREE, g, makeMat(THREE, 0x7c5838, 0.86, 0.05), [[2.0, 0.28, 0.12, 0, 0.14, 0.94], [2.0, 0.28, 0.12, 0, 0.14, -0.94], [0.12, 0.28, 1.76, 0.94, 0.14, 0], [0.12, 0.28, 1.76, -0.94, 0.14, 0]]);
  addBox(THREE, g, 1.78, 0.22, 1.78, soilMat, 0, 0.13, 0);
  const cropsGroup = new THREE.Group(), produceGroup = new THREE.Group(); cropsGroup.position.y = 0.24;
  const leafA = makeMat(THREE, 0x3e8c3c, 0.8, 0.04), leafB = makeMat(THREE, 0x52a648, 0.8, 0.04);
  const gold = makeMat(THREE, 0xfacc15, 0.45, 0.08), red = makeMat(THREE, 0xef4444, 0.42, 0.06);
  const stalkGeo = new THREE.ConeGeometry(0.14, 0.68, 5), fruitGeo = new THREE.SphereGeometry(0.085, 6, 6);
  for (let r = 0; r < 3; r++) {
    const rz = (r - 1) * 0.52;
    for (let c = 0; c < 4; c++) {
      const cx = (c - 1.5) * 0.42;
      addPart(THREE, cropsGroup, stalkGeo, (r + c) % 2 === 0 ? leafA : leafB, cx, 0.34, rz, 0, (r + c) * 0.7);
      if (c < 3) addPart(THREE, produceGroup, fruitGeo, (r + c) % 2 === 0 ? gold : red, cx + 0.16, 0.56, rz + 0.05);
    }
  }
  cropsGroup.add(produceGroup); g.add(cropsGroup);
  return { group: g, soilMat, cropsGroup, produceGroup };
}

const prettyPowerLabel = kind => { const k = String(kind || 'generator').toLowerCase(); return k.includes('pump') ? 'Water Pump' : ((k.includes('flood') || k.includes('lamp')) ? 'Floodlight' : 'Generator'); };

function updateFloodlightState(entry, n, day01) {
  const isDark = day01 === undefined || day01 < 0.65, lit = Boolean(n.powered && n.online && isDark);
  const nightK = day01 === undefined ? 1 : Math.min(1, Math.max(0.35, (0.65 - day01) / 0.35));
  entry.bulbMat.color.setHex(n.powered && n.online ? 0xfff4c2 : 0x475569);
  entry.light.visible = lit; entry.light.intensity = lit ? 4.2 * nightK : 0;
  entry.pool.visible = lit; entry.pool.material.opacity = 0.58 * nightK;
}

function buildFarmInteractable(e) {
  const pl = e.data; if (!pl) return null;
  if (pl.ready) return { id: 'farm_' + pl.plotId, kind: 'farm_harvest', label: 'Harvest Plot #' + pl.plotId + (pl.cropId ? ' (' + pl.cropId + ')' : ''), action: 'farm.harvest', args: { plotId: pl.plotId }, x: e.x, y: e.y + 0.5, z: e.z };
  if (!pl.cropId || pl.stage === 'Empty') return { id: 'farm_' + pl.plotId, kind: 'farm_plant', label: 'Plant Plot #' + pl.plotId, action: 'farm.plant', args: { plotId: pl.plotId }, x: e.x, y: e.y + 0.5, z: e.z };
  return pl.watered ? null : { id: 'farm_' + pl.plotId, kind: 'farm_water', label: 'Water Plot #' + pl.plotId, action: 'farm.water', args: { plotId: pl.plotId }, x: e.x, y: e.y + 0.5, z: e.z };
}

function findRoadSource(scene, cache) {
  if (typeof window !== 'undefined' && window.__zomberaRoadSegs?.segs?.length >= 5) return window.__zomberaRoadSegs;
  if (cache.group?.parent && cache.group.userData?.roadSegments?.length >= 5) {
    return { segs: cache.group.userData.roadSegments, stride: Math.max(5, Number(cache.group.userData.roadSegStride) || 6), version: cache.ver };
  }
  let root = scene; while (root && root.parent) root = root.parent;
  if (!root || typeof root.traverse !== 'function') return null;
  let found = null;
  root.traverse(n => { if (!found && n?.userData?.roadSegments?.length >= 5) found = n; });
  if (!found) return null;
  cache.group = found; cache.ver = (cache.ver || 0) + 1;
  return { segs: found.userData.roadSegments, stride: Math.max(5, Number(found.userData.roadSegStride) || 6), version: cache.ver };
}

function pointHitsLotOrBldg(x, z, pad) {
  if (typeof window === 'undefined') return false;
  if (typeof window.__zomberaHitsBldg === 'function' && window.__zomberaHitsBldg(x, z, pad)) return true;
  const reg = window.__zomberaLotRegistry; if (!reg) return false;
  for (const c of (reg.drivewayCorridors || [])) {
    if (!c) continue;
    const dx = c.x1 - c.x0, dz = c.z1 - c.z0, len = Math.hypot(dx, dz), r = (Number(c.halfW) || 2.5) + 3.5 + pad;
    if (len > 1e-4) {
      const ux = dx / len, uz = dz / len, p = Math.max(-2.5, Math.min(len + 2.5, (x - c.x0) * ux + (z - c.z0) * uz));
      if ((c.x0 + ux * p - x) ** 2 + (c.z0 + uz * p - z) ** 2 <= r * r) return true;
    } else if ((x - c.x0) ** 2 + (z - c.z0) ** 2 <= (r + 2.5) ** 2) return true;
  }
  for (const b of (reg.carParkBounds || [])) {
    if (!b) continue;
    const dx = x - b.cx, dz = z - b.cz, cs = Math.cos(b.yaw || 0), sn = Math.sin(b.yaw || 0);
    if (Math.abs(dx * cs - dz * sn) <= (Number(b.halfW) || 0) + pad && Math.abs(dx * sn + dz * cs) <= (Number(b.halfD) || 0) + pad) return true;
  }
  return false;
}

function nearestRoadSegment(roadSrc, x, z, maxDist = 90) {
  const segs = roadSrc?.segs, st = roadSrc?.stride || 6;
  if (!segs || segs.length < st) return null;
  let bestSq = maxDist * maxDist, best = null;
  for (let i = 0; i + st - 1 < segs.length; i += st) {
    const ax = segs[i], az = segs[i + 1], bx = segs[i + 2], bz = segs[i + 3];
    if (Math.abs((ax + bx) * 0.5 - x) > maxDist + 30 || Math.abs((az + bz) * 0.5 - z) > maxDist + 30) continue;
    const dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz; if (l2 < 1e-4) continue;
    const t = Math.max(0, Math.min(1, ((x - ax) * dx + (z - az) * dz) / l2));
    const rx = ax + dx * t, rz = az + dz * t, dSq = (rx - x) ** 2 + (rz - z) ** 2;
    if (dSq < bestSq) { const len = Math.sqrt(l2), ux = dx / len, uz = dz / len; bestSq = dSq; best = { hw: Number(segs[i + 4]) || 3.5, rx, rz, ux, uz, nx: -uz, nz: ux }; }
  }
  return best;
}

function hitsRoadOrLot(roadSrc, x, z, propHalfExt) {
  if (pointHitsLotOrBldg(x, z, propHalfExt) || pointHitsPocketPark(x, z, propHalfExt + 0.55)) return true;
  const segs = roadSrc?.segs, st = roadSrc?.stride || 6;
  if (!segs || segs.length < st) return false;
  for (let i = 0; i + st - 1 < segs.length; i += st) {
    const ax = segs[i], az = segs[i + 1], bx = segs[i + 2], bz = segs[i + 3], pad = (Number(segs[i + 4]) || 3.5) + 1.8 + propHalfExt;
    if (Math.abs((ax + bx) * 0.5 - x) > pad + 40 || Math.abs((az + bz) * 0.5 - z) > pad + 40) continue;
    const dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
    const t = l2 > 1e-4 ? Math.max(0, Math.min(1, ((x - ax) * dx + (z - az) * dz) / l2)) : 0;
    if ((ax + dx * t - x) ** 2 + (az + dz * t - z) ** 2 < pad * pad) return true;
  }
  return false;
}

function relocateOffRoad(roadSrc, x, z, propHalfExt, hintNx, hintNz) {
  if (!hitsRoadOrLot(roadSrc, x, z, propHalfExt)) return { x, z };
  const nr = nearestRoadSegment(roadSrc, x, z, 60); if (!nr) return { x, z };
  const dot = (x - nr.rx) * nr.nx + (z - nr.rz) * nr.nz;
  const pref = Math.abs(dot) > 0.25 ? (dot >= 0 ? 1 : -1) : ((hintNx * nr.nx + hintNz * nr.nz) >= 0 ? 1 : -1);
  for (const extra of [0.8, 3.0, 6.0, 10.0, 14.0]) for (const along of [0, 5, -5, 10, -10]) for (const side of [pref, -pref]) {
    const dist = nr.hw + 1.8 + propHalfExt + extra, cx = nr.rx + nr.nx * side * dist + nr.ux * along, cz = nr.rz + nr.nz * side * dist + nr.uz * along;
    if (!hitsRoadOrLot(roadSrc, cx, cz, propHalfExt)) return { x: cx, z: cz };
  }
  return { x: nr.rx - nr.nx * pref * (nr.hw + 4.5 + propHalfExt), z: nr.rz - nr.nz * pref * (nr.hw + 4.5 + propHalfExt) };
}

function computeSafeCampAnchor(anchor, roadSrc, sampleY) {
  const hitsFn = (px, pz, r) => hitsRoadOrLot(roadSrc, px, pz, r);
  const checks = [[0, 0], [6, 2], [8, -3], [-6, 4], [-3.4, 4], [-0.4, 4], [-6, 6.6], [-3.4, 6.6]];
  if (checks.every(([ox, oz]) => !hitsFn(anchor.x + ox, anchor.z + oz, 1.4))) {
    return { x: anchor.x, z: anchor.z, shifted: false, ux: 0, uz: 1, nx: 1, nz: 0 };
  }
  const nr = nearestRoadSegment(roadSrc, anchor.x, anchor.z, 90);
  if (!nr) return { x: anchor.x, z: anchor.z, shifted: false, ux: 0, uz: 1, nx: 1, nz: 0 };
  const y0 = sampleY(anchor.x, anchor.z), prefSide = ((8 * nr.nx - 3 * nr.nz) >= 0) ? 1 : -1;
  let best = null, bestScore = Infinity;
  for (const off of [5.5, 8.0, 11.0, 14.5, 18.5, 23.0]) for (const along of [0, 4, -4, 8, -8, 13, -13, 18, -18]) for (const side of [prefSide, -prefSide]) {
    const d = nr.hw + off, cx = nr.rx + nr.nx * side * d + nr.ux * along, cz = nr.rz + nr.nz * side * d + nr.uz * along;
    if (!isCampClusterClear(cx, cz, nr.ux, nr.uz, nr.nx * side, nr.nz * side, hitsFn)) continue;
    const sc = Math.hypot(cx - anchor.x, cz - anchor.z) + Math.abs(sampleY(cx, cz) - y0) * 3.0 + (side === prefSide ? 0 : 2.0);
    if (sc < bestScore) { bestScore = sc; best = { x: cx, z: cz, shifted: true, ux: nr.ux, uz: nr.uz, nx: nr.nx * side, nz: nr.nz * side }; }
  }
  return best || findSafeCampFallback(anchor, nr, prefSide, sampleY, hitsFn);
}

function syncDigCropsOffRoad(scene, targets, sampleY, roadSrc) {
  if (!targets.length) return;
  let root = scene; while (root && root.parent) root = root.parent;
  const digLayer = root?.getObjectByName?.('unity-dig-crops-layer');
  if (!digLayer || !digLayer.children || digLayer.children.length < 2) return;
  for (let i = 1, ti = 0; i < digLayer.children.length && ti < targets.length; i++) {
    const ch = digLayer.children[i];
    if (ch?.position && hitsRoadOrLot(roadSrc, ch.position.x, ch.position.z, 1.4)) {
      const tgt = targets[ti++]; ch.position.set(tgt.x, sampleY(tgt.x, tgt.z) + 0.04, tgt.z);
    }
  }
}

export function createBaseWorldPropsLayer(THREE, scene) {
  const group = new THREE.Group(); group.name = 'unity-base-world-props'; scene.add(group);
  const gardenPad = createGardenWorkPadLayer(THREE), powerGroup = new THREE.Group(), farmGroup = new THREE.Group();
  group.add(gardenPad.group, powerGroup, farmGroup);
  const poolTex = makeLightPoolTexture(THREE), powerEntries = new Map(), farmEntries = new Map(), roadCache = { group: null, ver: 0 };
  let baseAnchor = null, safeAnchor = null, lastRoadVer = -1, lastLotVer = -1, lastParkVer = -1, lastObsSig = '', lastSampleY = null, lastSyncArgs = null;
  if (typeof window !== 'undefined') {
    const reg = (k, fn) => {
      const list = (window[k] = Array.isArray(window[k]) ? window[k] : []);
      for (let i = list.length - 1; i >= 0; i--) if (list[i]?._zomberaOwner === 'unity-base-3d') list.splice(i, 1);
      fn._zomberaOwner = 'unity-base-3d'; list.push(fn);
    };
    const resetSafe = () => { safeAnchor = null; if (lastSyncArgs) sync(...lastSyncArgs); };
    reg('__zomberaLotListeners', () => { safeAnchor = null; });
    reg('__zomberaParkListeners', resetSafe);
  }

  function buildPowerEntry(kind) {
    const k = String(kind || '').toLowerCase();
    if (k.includes('generator')) return buildGeneratorProp(THREE, k.includes('large'));
    if (k.includes('pump')) return buildWaterPumpProp(THREE);
    return buildFloodlightProp(THREE, poolTex);
  }

  function resolvePowerPos(n, anchor, safe, roadSrc) {
    if (n._worldPlaced && Number.isFinite(n._safeX) && Number.isFinite(n._safeZ) && !hitsRoadOrLot(roadSrc, n._safeX, n._safeZ, 1.1)) {
      return { x: n._safeX, z: n._safeZ };
    }
    const ox = Number.isFinite(n._origX) ? n._origX : (Number(n.x) || 0);
    const oz = Number.isFinite(n._origZ) ? n._origZ : (Number(n.z) || 0);
    n._origX = ox; n._origZ = oz;
    const isOff = Math.hypot(ox, oz) < 40;
    let wx = isOff ? anchor.x + ox : ox, wz = isOff ? anchor.z + oz : oz;
    if (isOff && safe.shifted) {
      const k = String(n.kind || '').toLowerCase();
      if (k.includes('generator')) { wx = safe.x; wz = safe.z; }
      else if (k.includes('pump')) { wx = safe.x + safe.ux * 3.6 + safe.nx * 0.8; wz = safe.z + safe.uz * 3.6 + safe.nz * 0.8; }
      else if (k.includes('flood') || k.includes('lamp')) { wx = safe.x - safe.ux * 3.4 + safe.nx * 0.8; wz = safe.z - safe.uz * 3.4 + safe.nz * 0.8; }
      else { wx = safe.x + ox * 0.4; wz = safe.z + oz * 0.4; }
    }
    return relocateOffRoad(roadSrc, wx, wz, 1.15, safe.nx, safe.nz);
  }

  function syncPowerNodes(list, anchor, safe, roadSrc, sampleY, day01) {
    const keep = new Set();
    for (const n of (list || [])) {
      if (!n || !n.id) continue;
      keep.add(n.id);
      let entry = powerEntries.get(n.id);
      if (!entry) { entry = buildPowerEntry(n.kind); powerGroup.add(entry.group); powerEntries.set(n.id, entry); }
      const p = resolvePowerPos(n, anchor, safe, roadSrc), wy = sampleY(p.x, p.z);
      n.x = p.x; n.z = p.z; n._safeX = p.x; n._safeZ = p.z; n._worldPlaced = true; n.hasProp = true;
      entry.group.position.set(p.x, wy, p.z);
      entry.x = p.x; entry.y = wy; entry.z = p.z; entry.data = n;
      if (entry.ledMat) entry.ledMat.color.setHex(n.online ? 0x22c55e : 0xef4444);
      if (entry.light) updateFloodlightState(entry, n, day01);
    }
    for (const [id, entry] of powerEntries) if (!keep.has(id)) { powerGroup.remove(entry.group); powerEntries.delete(id); }
  }

  function syncFarmPlots(list, anchor, safe, roadSrc, sampleY) {
    const keep = new Set(), plots = list || [], targets = [];
    for (let i = 0; i < plots.length; i++) {
      const pl = plots[i];
      if (!pl || pl.plotId === undefined) continue;
      const id = String(pl.plotId); keep.add(id);
      let entry = farmEntries.get(id);
      if (!entry) { entry = buildFarmPlotProp(THREE); farmGroup.add(entry.group); farmEntries.set(id, entry); }
      const col = i % 2, row = Math.floor(i / 2);
      const rawX = safe.shifted ? (safe.x + safe.nx * (3.0 + row * 2.9) + safe.ux * (-1.5 + col * 2.9)) : (anchor.x - 6 + col * 2.8);
      const rawZ = safe.shifted ? (safe.z + safe.nz * (3.0 + row * 2.9) + safe.uz * (-1.5 + col * 2.9)) : (anchor.z + 4 + row * 2.8);
      const p = relocateOffRoad(roadSrc, rawX, rawZ, 1.6, safe.nx, safe.nz), wy = sampleY(p.x, p.z);
      pl.x = p.x; pl.z = p.z; targets.push(p);
      entry.group.position.set(p.x, wy, p.z);
      entry.x = p.x; entry.y = wy; entry.z = p.z; entry.data = pl;
      entry.soilMat.color.setHex(pl.watered ? 0x4a3525 : 0x6e563f);
      const hasCrop = Boolean(pl.cropId) && pl.stage !== 'Empty';
      const s = 0.15 + Math.max(0, Math.min(1, Number(pl.progress01) || 0)) * 0.85;
      entry.cropsGroup.visible = hasCrop; entry.cropsGroup.scale.set(0.5 + s * 0.5, s, 0.5 + s * 0.5);
      entry.produceGroup.visible = Boolean(hasCrop && pl.ready);
    }
    for (const [id, entry] of farmEntries) if (!keep.has(id)) { farmGroup.remove(entry.group); farmEntries.delete(id); }
    syncDigCropsOffRoad(scene, targets, sampleY, roadSrc);
  }

  function publishBaseObstacles() {
    if (typeof window === 'undefined') return;
    const obs = [];
    for (const e of farmEntries.values()) if (Number.isFinite(e.x) && Number.isFinite(e.z)) obs.push({ x: e.x, z: e.z, r: 2.8, kind: 'farm' });
    for (const e of powerEntries.values()) if (Number.isFinite(e.x) && Number.isFinite(e.z)) obs.push({ x: e.x, z: e.z, r: 2.2, kind: String(e.data?.kind || 'power') });
    for (const o of gardenPad.getObstacles()) obs.push(o);
    const sig = obs.map(o => `${o.x.toFixed(1)},${o.z.toFixed(1)},${o.r}`).join('|');
    if (sig === lastObsSig) return;
    lastObsSig = sig;
    const ver = (window.__zomberaBaseObstaclesVer || 0) + 1;
    obs.version = ver; window.__zomberaBaseObstacles = obs; window.__zomberaBaseObstaclesVer = ver;
    const list = Array.isArray(window.__zomberaBaseListeners) ? window.__zomberaBaseListeners.slice() : [];
    for (const fn of list) { try { if (typeof fn === 'function') fn(obs, ver); } catch { } }
  }

  function sync(overlay, anchorPos, terrainYAt, day01) {
    if (!overlay) return;
    lastSyncArgs = [overlay, anchorPos, terrainYAt, day01];
    const ax = Number(anchorPos?.x) || 0, az = Number(anchorPos?.z) || 0;
    if ((Math.abs(ax) > 0.01 || Math.abs(az) > 0.01) && (!baseAnchor || Math.hypot(ax - baseAnchor.x, az - baseAnchor.z) > 120)) {
      baseAnchor = { x: ax, z: az }; safeAnchor = null;
    }
    const anchor = baseAnchor || { x: ax, z: az };
    const sampleY = (x, z) => typeof terrainYAt === 'function' ? (Number(terrainYAt(x, z)) || 0) : (Number(anchorPos?.y) || 0);
    lastSampleY = sampleY;
    const roadSrc = findRoadSource(scene, roadCache);
    const rVer = roadSrc?.version || 0, lVer = (typeof window !== 'undefined' && window.__zomberaLotRegistry?.version) || 0;
    const pVer = (typeof window !== 'undefined' && window.__zomberaPocketParksVer) || 0;
    const parkOverlap = campEntriesHitPark(farmEntries, powerEntries, safeAnchor);
    if (!safeAnchor || rVer !== lastRoadVer || lVer !== lastLotVer || pVer !== lastParkVer || parkOverlap) {
      safeAnchor = computeSafeCampAnchor(anchor, roadSrc, sampleY);
      lastRoadVer = rVer; lastLotVer = lVer; lastParkVer = pVer;
      for (const n of (overlay.powerNodes || [])) if (n) n._worldPlaced = false;
      if (typeof window !== 'undefined') window.__zomberaBaseAnchor = safeAnchor;
    }
    syncPowerNodes(overlay.powerNodes, anchor, safeAnchor, roadSrc, sampleY, day01);
    syncFarmPlots(overlay.farmPlots, anchor, safeAnchor, roadSrc, sampleY);
    gardenPad.sync(farmEntries, powerEntries, safeAnchor, roadSrc, sampleY);
    publishBaseObstacles();
  }

  function getInteractables() {
    const out = [];
    for (const e of powerEntries.values()) {
      const n = e.data;
      if (n) out.push({ id: 'power_' + n.id, kind: n.kind || e.kind, label: (n.online ? 'Turn Off ' : 'Turn On ') + prettyPowerLabel(n.kind), action: 'power.toggle', args: { nodeId: n.id }, x: e.x, y: e.y + 1.0, z: e.z });
    }
    for (const e of farmEntries.values()) { const item = buildFarmInteractable(e); if (item) out.push(item); }
    return out;
  }

  return { group, sync, getInteractables };
}
