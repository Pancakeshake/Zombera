/* unity-road-traffic-3d.js - Unity Zombera Live Moving Road Traffic (02_World/Traffic):
   ambient civilian sedans/SUVs/pickups and patrol Police Cruisers with 6 Hz alternating
   red/blue emergency lightbars cruising along city road lanes, terrain-snapped,
   braking politely near the player or vehicles ahead, with dusk/night headlights. */

import { computeRightLaneOffset, wrapAngleRad, getRoadLaneIndex, alignVehiclePoseToRoad } from './traffic-lane-align.js';
import { vehicleSpec } from '/world-viewer/app/sim-assets.js';

const CIVILIAN_COUNT = 6, POLICE_COUNT = 2, TOTAL_VEHICLES = CIVILIAN_COUNT + POLICE_COUNT;
const MIN_ROAD_LEN = 22, NEAR_ROAD_DIST = 95, BRAKE_DIST = 8.5, HEADLIGHT_DAY_CUTOFF = 0.45;
const GROUND_OFFSET = 0.06, BRAKE_DECEL = 18.0, ACCEL_RATE = 6.8, SIREN_HZ = 6;
const MODEL_KEYS = ['svp_car1', 'svp_jeep1', 'svp_sportcar1', 'svp_microbus1'];
const CIV_COLORS = [0x2b435c, 0xa8b2bd, 0x7a2b32, 0x3b5240, 0x343a44, 0xd8dee6, 0x8f7e68, 0x4b627a];
const CRUISE_SPEEDS = [6.8, 7.6, 8.5, 9.4, 10.3, 11.2, 8.9, 10.6];

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
const wrapAngle = wrapAngleRad;
const readPlayerPos = vp => { const p = vp?.getPlayerPos?.(); return p && Number.isFinite(p.x) && Number.isFinite(p.z) ? { x: p.x, z: p.z } : null; };
const readWantedStars = extra => { const s = Number(extra?.hudFx?.dialogue?.getStats?.()?.wantedStars); return Number.isFinite(s) ? s : 0; };

function parsePoint(p) {
  if (!p) return null;
  const x = Number(Array.isArray(p) ? p[0] : p.x);
  const z = Number(Array.isArray(p) ? (p.length >= 3 ? p[2] : p[1]) : p.z);
  return Number.isFinite(x) && Number.isFinite(z) ? { x, z } : null;
}

function parseRawRoad(raw) {
  if (!raw) return null;
  if (Array.isArray(raw)) {
    if (raw.length >= 4 && typeof raw[0] === 'number') {
      const pts = [];
      for (let i = 0; i + 1 < raw.length; i += 2) {
        const x = Number(raw[i]), z = Number(raw[i + 1]);
        if (Number.isFinite(x) && Number.isFinite(z)) pts.push({ x, z });
      }
      return pts;
    }
    return raw.map(parsePoint).filter(Boolean);
  }
  const list = Array.isArray(raw.points) ? raw.points : (Array.isArray(raw.path) ? raw.path : null);
  if (list) return list.map(parsePoint).filter(Boolean);
  const a = parsePoint(raw.start || raw.from), b = parsePoint(raw.end || raw.to);
  if (a && b) return [a, b];
  const coords = [raw.x1 ?? raw.ax, raw.z1 ?? raw.az, raw.x2 ?? raw.bx, raw.z2 ?? raw.bz].map(Number);
  return coords.every(Number.isFinite) ? [{ x: coords[0], z: coords[1] }, { x: coords[2], z: coords[3] }] : null;
}

function buildPathData(rawPts, hw = 3.6) {
  if (!rawPts || rawPts.length < 2) return null;
  const pts = [rawPts[0]], cum = [0];
  let totalLen = 0;
  for (let i = 1; i < rawPts.length; i++) {
    const prev = pts[pts.length - 1], cur = rawPts[i], seg = Math.hypot(cur.x - prev.x, cur.z - prev.z);
    if (seg < 0.25) continue;
    totalLen += seg; pts.push(cur); cum.push(totalLen);
  }
  if (pts.length < 2 || totalLen < MIN_ROAD_LEN) return null;
  const closed = pts.length >= 4 && Math.hypot(pts[pts.length - 1].x - pts[0].x, pts[pts.length - 1].z - pts[0].z) < 2.5;
  return { pts, cum, totalLen, closed, hw: clamp(Number(hw) || 3.6, 2.6, 9.0) };
}

function getRoadSegSource(vp) {
  const ud = vp?.world?.roadsGroup?.userData;
  if (ud?.roadSegments && ud.roadSegments.length >= 5) return { segs: ud.roadSegments, stride: Math.max(5, Number(ud.roadSegStride) || 6) };
  const g = typeof window !== 'undefined' ? window.__zomberaRoadSegs : null;
  if (g?.segs && g.segs.length >= 5) return { segs: g.segs, stride: Math.max(5, Number(g.stride) || 6) };
  return null;
}

function chainRoadSegments(segs, stride, cx, cz, maxRad = 220) {
  const list = [], adj = new Map();
  const keyOf = (x, z) => `${Math.round(x * 2)},${Math.round(z * 2)}`;
  const addAdj = (k, idx) => { let a = adj.get(k); if (!a) { a = []; adj.set(k, a); } a.push(idx); };
  for (let i = 0; i + stride - 1 < segs.length; i += stride) {
    const ax = segs[i], az = segs[i + 1], bx = segs[i + 2], bz = segs[i + 3];
    const mx = (ax + bx) * 0.5, mz = (az + bz) * 0.5;
    if (Math.abs(mx - cx) > maxRad || Math.abs(mz - cz) > maxRad) continue;
    const len = Math.hypot(bx - ax, bz - az);
    if (len < 1.2) continue;
    const hw = clamp(Number(segs[i + 4]) || 3.5, 2.5, 9.0);
    const id = list.length;
    list.push({ ax, az, bx, bz, ux: (bx - ax) / len, uz: (bz - az) / len, hw, ka: keyOf(ax, az), kb: keyOf(bx, bz) });
    addAdj(list[id].ka, id); addAdj(list[id].kb, id);
  }
  const used = new Uint8Array(list.length), chains = [];
  const stepEnd = (pts, curKey, dirX, dirZ, prepend) => {
    for (let steps = 0; steps < 64; steps++) {
      const cands = adj.get(curKey);
      if (!cands) break;
      let bestId = -1, bestDot = 0.78, bestFlip = false;
      for (let k = 0; k < cands.length; k++) {
        const j = cands[k];
        if (used[j]) continue;
        const s = list[j], flip = s.kb === curKey && s.ka !== curKey;
        const nx = flip ? -s.ux : s.ux, nz = flip ? -s.uz : s.uz;
        const dot = dirX * nx + dirZ * nz;
        if (dot > bestDot) { bestDot = dot; bestId = j; bestFlip = flip; }
      }
      if (bestId < 0) break;
      used[bestId] = 1;
      const s = list[bestId];
      const nextPt = bestFlip ? { x: s.ax, z: s.az } : { x: s.bx, z: s.bz };
      if (prepend) pts.unshift(nextPt); else pts.push(nextPt);
      dirX = bestFlip ? -s.ux : s.ux; dirZ = bestFlip ? -s.uz : s.uz;
      curKey = bestFlip ? s.ka : s.kb;
    }
  };
  for (let i = 0; i < list.length; i++) {
    if (used[i]) continue;
    used[i] = 1;
    const s = list[i], pts = [{ x: s.ax, z: s.az }, { x: s.bx, z: s.bz }];
    stepEnd(pts, s.kb, s.ux, s.uz, false);
    stepEnd(pts, s.ka, -s.ux, -s.uz, true);
    const p = buildPathData(pts, s.hw);
    if (p) chains.push(p);
  }
  return chains;
}

function extractWorldRoads(vp, cx, cz) {
  const src = getRoadSegSource(vp);
  if (src) return chainRoadSegments(src.segs, src.stride, cx, cz, 220);
  if (vp?.world?.roadsGroup) return [];
  const out = [];
  for (const listSrc of [vp?.world?.roads, vp?.world?.manifest?.roads, vp?.world?.roadPaths]) {
    if (!Array.isArray(listSrc) || !listSrc.length) continue;
    const isSingle = typeof listSrc[0] === 'number' || (listSrc[0] && Number.isFinite(listSrc[0].x) && Number.isFinite(listSrc[0].z));
    for (const item of (isSingle ? [listSrc] : listSrc)) {
      const p = buildPathData(parseRawRoad(item));
      if (p) out.push(p);
    }
  }
  return out;
}

function closestOnPath(path, x, z) {
  let bestSq = Infinity, bestS = 0;
  for (let i = 0; i < path.pts.length - 1; i++) {
    const a = path.pts[i], b = path.pts[i + 1], dx = b.x - a.x, dz = b.z - a.z, lenSq = dx * dx + dz * dz;
    const t = lenSq > 1e-6 ? clamp(((x - a.x) * dx + (z - a.z) * dz) / lenSq, 0, 1) : 0;
    const dSq = (a.x + dx * t - x) ** 2 + (a.z + dz * t - z) ** 2;
    if (dSq < bestSq) { bestSq = dSq; bestS = path.cum[i] + Math.sqrt(lenSq) * t; }
  }
  return { dist: Math.sqrt(bestSq), s: bestS };
}

function pointAtArc(path, s) {
  const len = path.totalLen, dist = path.closed ? (((s % len) + len) % len) : clamp(s, 0, len);
  let i = 0;
  while (i < path.cum.length - 2 && path.cum[i + 1] < dist) i++;
  const a = path.pts[i], b = path.pts[i + 1], segLen = Math.max(1e-4, path.cum[i + 1] - path.cum[i]);
  const t = clamp((dist - path.cum[i]) / segLen, 0, 1);
  return { x: a.x + (b.x - a.x) * t, z: a.z + (b.z - a.z) * t, a, b };
}

function samplePath(path, s, dir, vehWidth = 2.05) {
  const cur = pointAtArc(path, s);
  const pBack = pointAtArc(path, s - 2.2 * dir), pFwd = pointAtArc(path, s + 2.2 * dir);
  let dx = pFwd.x - pBack.x, dz = pFwd.z - pBack.z;
  let dLen = Math.hypot(dx, dz);
  if (dLen < 0.25) { dx = (cur.b.x - cur.a.x) * dir; dz = (cur.b.z - cur.a.z) * dir; dLen = Math.max(1e-4, Math.hypot(dx, dz)); }
  const fx = dx / dLen, fz = dz / dLen;
  const laneOff = computeRightLaneOffset(path.hw || 3.6, vehWidth);
  return { x: cur.x - fz * laneOff, z: cur.z + fx * laneOff, yaw: Math.atan2(fx, fz) };
}

function createBeamTexture(THREE) {
  if (typeof document === 'undefined' || !document.createElement) return null;
  const c = document.createElement('canvas'); c.width = 128; c.height = 256;
  const ctx = c.getContext?.('2d');
  if (!ctx) return null;
  const g = ctx.createRadialGradient(64, 240, 6, 64, 128, 128);
  g.addColorStop(0, 'rgba(255,244,205,0.68)'); g.addColorStop(0.45, 'rgba(255,235,178,0.28)'); g.addColorStop(1, 'rgba(255,228,160,0.0)');
  ctx.fillStyle = g; ctx.fillRect(0, 0, 128, 256);
  return new THREE.CanvasTexture(c);
}

function createSharedAssets(THREE) {
  const beamTex = createBeamTexture(THREE);
  const beamGeo = new THREE.PlaneGeometry(5.6, 14.5); beamGeo.rotateX(-Math.PI * 0.5);
  const wheelGeo = new THREE.CylinderGeometry(0.36, 0.36, 0.26, 10); wheelGeo.rotateZ(Math.PI * 0.5);
  const std = (c, r, m) => new THREE.MeshStandardMaterial({ color: c, roughness: r, metalness: m });
  const addGlow = (c, o) => new THREE.MeshBasicMaterial({ color: c, transparent: true, opacity: o, blending: THREE.AdditiveBlending, depthWrite: false });
  return {
    beamTex, extraMats: [],
    geos: {
      body: new THREE.BoxGeometry(1.82, 0.56, 4.24), cabin: new THREE.BoxGeometry(1.56, 0.52, 1.98),
      glass: new THREE.BoxGeometry(1.60, 0.36, 1.72), bumper: new THREE.BoxGeometry(1.86, 0.22, 0.16),
      doorTrim: new THREE.BoxGeometry(1.84, 0.44, 1.82), wheel: wheelGeo,
      suvBody: new THREE.BoxGeometry(1.94, 0.68, 4.45), suvCab: new THREE.BoxGeometry(1.72, 0.60, 2.55),
      suvGlass: new THREE.BoxGeometry(1.76, 0.40, 2.32), roofRail: new THREE.BoxGeometry(0.08, 0.07, 2.20),
      puFront: new THREE.BoxGeometry(1.92, 0.64, 2.65), puBedFloor: new THREE.BoxGeometry(1.92, 0.30, 1.95),
      puBedWall: new THREE.BoxGeometry(0.16, 0.36, 1.95), puTailgate: new THREE.BoxGeometry(1.92, 0.36, 0.14),
      puCab: new THREE.BoxGeometry(1.70, 0.56, 1.24), puGlass: new THREE.BoxGeometry(1.74, 0.38, 1.04),
      vanNose: new THREE.BoxGeometry(1.96, 0.72, 1.12), vanCabGlass: new THREE.BoxGeometry(1.84, 0.68, 0.78),
      vanBox: new THREE.BoxGeometry(1.98, 1.56, 3.25), vanTrim: new THREE.BoxGeometry(2.02, 0.10, 3.20),
      lens: new THREE.BoxGeometry(0.24, 0.12, 0.05), tail: new THREE.BoxGeometry(0.22, 0.09, 0.04),
      brakeHaloGeo: new THREE.SphereGeometry(0.11, 8, 6),
      beam: beamGeo, barBase: new THREE.BoxGeometry(1.16, 0.08, 0.26), barPost: new THREE.BoxGeometry(0.08, 0.22, 0.16),
      beacon: new THREE.BoxGeometry(0.44, 0.16, 0.24), beaconHalo: new THREE.SphereGeometry(0.30, 8, 6)
    },
    mats: {
      glass: std(0x162230, 0.22, 0.45), bumper: std(0x1d2026, 0.72, 0.28), wheel: std(0x14161a, 0.88, 0.12),
      policeDark: std(0x151b26, 0.46, 0.35), policeWhite: std(0xedf2f7, 0.42, 0.18), barBase: std(0x1b1e24, 0.55, 0.5),
      headBulb: new THREE.MeshBasicMaterial({ color: 0xfff3c4 }), brakeHalo: addGlow(0xff2233, 0.34),
      redHalo: addGlow(0xff2233, 0.58), blueHalo: addGlow(0x2563eb, 0.58),
      beam: new THREE.MeshBasicMaterial({ map: beamTex, color: 0xfff0c2, transparent: true, opacity: beamTex ? 0.86 : 0.22, blending: THREE.AdditiveBlending, depthWrite: false, side: THREE.DoubleSide })
    }
  };
}

function addPart(THREE, parent, geo, mat, x, y, z, shadow = true) {
  const m = new THREE.Mesh(geo, mat);
  m.position.set(x, y, z); m.castShadow = m.receiveShadow = shadow;
  parent.add(m); return m;
}

function buildFallbackBody(THREE, root, g, m, bodyMat, modelKey, isPolice) {
  const key = String(modelKey || '').toLowerCase();
  if (!isPolice && key.includes('van')) {
    addPart(THREE, root, g.vanNose, bodyMat, 0, 0.70, 1.68);
    addPart(THREE, root, g.vanCabGlass, m.glass, 0, 1.38, 1.24);
    addPart(THREE, root, g.vanBox, bodyMat, 0, 1.14, -0.62);
    addPart(THREE, root, g.vanTrim, m.bumper, 0, 0.84, -0.62);
    return { bz: 2.24, wz: 1.44, wx: 0.94 };
  }
  if (!isPolice && key.includes('pickup')) {
    addPart(THREE, root, g.puFront, bodyMat, 0, 0.68, 0.96);
    addPart(THREE, root, g.puBedFloor, m.bumper, 0, 0.52, -1.32);
    addPart(THREE, root, g.puBedWall, bodyMat, -0.88, 0.84, -1.32);
    addPart(THREE, root, g.puBedWall, bodyMat, 0.88, 0.84, -1.32);
    addPart(THREE, root, g.puTailgate, bodyMat, 0, 0.84, -2.24);
    addPart(THREE, root, g.puCab, bodyMat, 0, 1.28, 0.28);
    addPart(THREE, root, g.puGlass, m.glass, 0, 1.28, 0.28);
    return { bz: 2.30, wz: 1.46, wx: 0.92 };
  }
  if (key.includes('jeep')) {
    addPart(THREE, root, g.suvBody, bodyMat, 0, 0.70, 0);
    addPart(THREE, root, g.suvCab, isPolice ? m.policeWhite : bodyMat, 0, 1.34, -0.45);
    addPart(THREE, root, g.suvGlass, m.glass, 0, 1.34, -0.45);
    addPart(THREE, root, g.roofRail, m.bumper, -0.66, 1.68, -0.48);
    addPart(THREE, root, g.roofRail, m.bumper, 0.66, 1.68, -0.48);
    return { bz: 2.24, wz: 1.38, wx: 0.92 };
  }
  addPart(THREE, root, g.body, bodyMat, 0, 0.64, 0);
  addPart(THREE, root, g.cabin, isPolice ? m.policeWhite : bodyMat, 0, 1.18, -0.14);
  addPart(THREE, root, g.glass, m.glass, 0, 1.20, -0.14);
  if (isPolice) addPart(THREE, root, g.doorTrim, m.policeWhite, 0, 0.66, -0.05);
  return { bz: 2.12, wz: 1.30, wx: 0.88 };
}

function buildFallbackCar(THREE, assets, colorHex, isPolice, modelKey) {
  const { geos: g, mats: m } = assets, root = new THREE.Group();
  let bodyMat = m.policeDark;
  if (!isPolice) { bodyMat = new THREE.MeshStandardMaterial({ color: colorHex, roughness: 0.50, metalness: 0.24 }); assets.extraMats.push(bodyMat); }
  const dim = buildFallbackBody(THREE, root, g, m, bodyMat, modelKey, isPolice);
  addPart(THREE, root, g.bumper, m.bumper, 0, 0.44, dim.bz);
  addPart(THREE, root, g.bumper, m.bumper, 0, 0.44, -dim.bz);
  const wheels = [];
  for (const sx of [-dim.wx, dim.wx]) for (const sz of [dim.wz, -dim.wz]) wheels.push(addPart(THREE, root, g.wheel, m.wheel, sx, 0.36, sz));
  return { root, wheels };
}

function lightDimsForModel(modelKey) {
  const k = String(modelKey || '').toLowerCase();
  if (k.includes('sportcar')) return { sx: 0.56, y: 0.52, zFront: 1.88, zRear: -1.90 };
  if (k.includes('jeep')) return { sx: 0.64, y: 0.72, zFront: 1.58, zRear: -1.60 };
  if (k.includes('microbus') || k.includes('van')) return { sx: 0.68, y: 0.76, zFront: 2.38, zRear: -2.40 };
  if (k.includes('specialcar')) return { sx: 0.64, y: 0.64, zFront: 2.10, zRear: -2.12 };
  return { sx: 0.56, y: 0.58, zFront: 2.04, zRear: -2.06 };
}

function attachLightingRig(THREE, root, assets, isPolice, modelKey) {
  const { geos: g, mats: m } = assets, ld = lightDimsForModel(modelKey);
  const headlights = new THREE.Group(); headlights.name = 'traffic-headlights';
  for (const sx of [-ld.sx, ld.sx]) addPart(THREE, headlights, g.lens, m.headBulb, sx, ld.y, ld.zFront, false);
  addPart(THREE, headlights, g.beam, m.beam, 0, 0.16, ld.zFront + 7.2, false).renderOrder = 6;
  headlights.visible = false; root.add(headlights);

  const brakeMat = new THREE.MeshBasicMaterial({ color: 0x6e1218 }); assets.extraMats.push(brakeMat);
  const tailGroup = new THREE.Group(), brakeGlow = new THREE.Group();
  tailGroup.name = 'traffic-brakelights'; brakeGlow.visible = false;
  for (const sx of [-ld.sx, ld.sx]) {
    addPart(THREE, tailGroup, g.tail, brakeMat, sx, ld.y, ld.zRear, false);
    addPart(THREE, brakeGlow, g.brakeHaloGeo, m.brakeHalo, sx, ld.y, ld.zRear - 0.03, false);
  }
  tailGroup.add(brakeGlow); root.add(tailGroup);
  if (!isPolice) return { headlights, brakeMat, brakeGlow, police: null };

  const bar = new THREE.Group(); bar.name = 'police-emergency-lightbar';
  addPart(THREE, bar, g.barBase, m.barBase, 0, 1.72, -0.06, false);
  for (const sx of [-0.46, 0.46]) addPart(THREE, bar, g.barPost, m.barBase, sx, 1.60, -0.06, false);
  const redMat = new THREE.MeshBasicMaterial({ color: 0xff1e2a }), blueMat = new THREE.MeshBasicMaterial({ color: 0x2563eb });
  assets.extraMats.push(redMat, blueMat);
  addPart(THREE, bar, g.beacon, redMat, -0.32, 1.82, -0.06, false);
  addPart(THREE, bar, g.beacon, blueMat, 0.32, 1.82, -0.06, false);
  const redHalo = addPart(THREE, bar, g.beaconHalo, m.redHalo, -0.32, 1.84, -0.06, false);
  const blueHalo = addPart(THREE, bar, g.beaconHalo, m.blueHalo, 0.32, 1.84, -0.06, false);
  const light = new THREE.PointLight(0xff1e2a, 3.2, 16, 1.6); light.position.set(0, 2.08, -0.06);
  bar.add(light); root.add(bar);
  return { headlights, brakeMat, brakeGlow, police: { bar, redMat, blueMat, redHalo, blueHalo, light } };
}

function createVehicleEntry(THREE, vp, assets, idx) {
  const isPolice = idx >= CIVILIAN_COUNT;
  const modelKey = isPolice ? (idx % 2 === 0 ? 'svp_specialcar1' : 'svp_jeep1') : MODEL_KEYS[idx % MODEL_KEYS.length];
  const root = new THREE.Group();
  root.name = isPolice ? ('traffic-police-' + (idx - CIVILIAN_COUNT)) : ('traffic-civilian-' + idx);
  let wheels = [], modelRoot = null;
  try { const vis = vp?.assets?.createDetailedVehicleGroup?.(modelKey); modelRoot = vis?.root || (vis?.isObject3D ? vis : null); } catch { modelRoot = null; }
  if (modelRoot) { modelRoot.traverse?.(n => { if (n.isMesh) { n.castShadow = true; n.receiveShadow = true; } }); root.add(modelRoot); }
  else { const fb = buildFallbackCar(THREE, assets, CIV_COLORS[idx % CIV_COLORS.length], isPolice, modelKey); root.add(fb.root); wheels = fb.wheels; }
  const cruiseSpeed = CRUISE_SPEEDS[idx % CRUISE_SPEEDS.length];
  const vehWidth = vehicleSpec(modelKey)?.wid || 2.05;
  return { id: idx, isPolice, modelKey, vehWidth, root, wheels, rig: attachLightingRig(THREE, root, assets, isPolice, modelKey), path: null, s: 0, dir: 1, cruiseSpeed, speed: cruiseSpeed, x: 0, y: 0, z: 0, yaw: 0, braking: false, phase: idx * 0.47 };
}

function shouldVehicleBrake(v, vehicles, playerPos, simCars) {
  if (playerPos && Math.hypot(playerPos.x - v.x, playerPos.z - v.z) <= BRAKE_DIST) return true;
  const fx = Math.sin(v.yaw), fz = Math.cos(v.yaw);
  for (const o of vehicles) {
    if (o === v) continue;
    const dx = o.x - v.x, dz = o.z - v.z, d = Math.hypot(dx, dz);
    if (d > 0.01 && d <= BRAKE_DIST && fx * dx + fz * dz > 0 && Math.abs(-fz * dx + fx * dz) < 2.2) return true;
  }
  if (simCars) {
    for (const c of simCars.values()) {
      const dx = c.x - v.x, dz = c.z - v.z, d = Math.hypot(dx, dz);
      if (d > 0.01 && d <= BRAKE_DIST && fx * dx + fz * dz > 0 && Math.abs(-fz * dx + fx * dz) < 2.4) return true;
    }
  }
  return false;
}

function updateVehicleLights(v, isDark, pursuit, simTime) {
  v.rig.headlights.visible = isDark;
  v.rig.brakeMat.color.setHex(v.braking ? (isDark ? 0xff1e2a : 0xd92632) : (isDark ? 0x991822 : 0x5c1116));
  v.rig.brakeGlow.visible = Boolean(v.braking && isDark);
  if (!v.rig.police) return;
  const p = v.rig.police, redOn = Math.sin((simTime * SIREN_HZ + v.phase) * Math.PI * 2) >= 0, hs = pursuit ? 1.45 : 1.0;
  p.redMat.color.setHex(redOn ? 0xff1e2a : 0x450b10); p.blueMat.color.setHex(redOn ? 0x0d1f47 : 0x2563eb);
  p.redHalo.visible = redOn; p.blueHalo.visible = !redOn;
  p.redHalo.scale.setScalar(hs); p.blueHalo.scale.setScalar(hs);
  p.light.color.setHex(redOn ? 0xff1e2a : 0x2563eb);
  p.light.intensity = pursuit ? 6.8 : (isDark ? 3.8 : 2.6); p.light.distance = pursuit ? 24 : 15;
}

function stepVehicle(v, vehicles, playerPos, simCars, roadIdx, roadSurfaceY, step, isDark, pursuit, simTime) {
  if (!v.path || !roadIdx) { v.root.visible = false; return; }
  v.braking = shouldVehicleBrake(v, vehicles, playerPos, simCars);
  const target = v.braking ? 0 : (v.isPolice && pursuit ? Math.min(11.5, v.cruiseSpeed * 1.18) : v.cruiseSpeed);
  v.speed = v.speed > target ? Math.max(target, v.speed - BRAKE_DECEL * step) : Math.min(target, v.speed + ACCEL_RATE * step);
  v.s += v.speed * v.dir * step;
  if (v.path.closed) v.s = ((v.s % v.path.totalLen) + v.path.totalLen) % v.path.totalLen;
  else if (v.s >= v.path.totalLen || v.s <= 0) { v.s = clamp(v.s, 0, v.path.totalLen); v.dir = -v.dir; }
  const rawPose = samplePath(v.path, v.s, v.dir, v.vehWidth);
  const pose = alignVehiclePoseToRoad(rawPose.x, rawPose.z, rawPose.yaw, v.vehWidth, 'Running', roadIdx);
  if (!pose.onRoad) { v.root.visible = false; return; }
  v.root.visible = true;
  v.x = pose.x; v.z = pose.z; v.y = roadSurfaceY(v.x, v.z);
  v.yaw = pose.yaw;
  v.root.position.set(v.x, v.y, v.z); v.root.rotation.y = v.yaw;
  for (const w of v.wheels) w.rotation.x += v.speed * step * 2.6;
  updateVehicleLights(v, isDark, pursuit, simTime);
}

export function createUnityRoadTraffic3D(THREE, vp, extra) {
  const rootGroup = new THREE.Group(); rootGroup.name = 'unity-road-traffic-3d';
  const ensureAttached = () => { const s = vp?.scene; if (s && rootGroup.parent !== s) s.add(rootGroup); };
  ensureAttached();
  const assets = createSharedAssets(THREE);
  const terrainY = (x, z) => { const y = extra?.terrainYAt?.(x, z); return Number.isFinite(y) ? y : 0; };
  const roadSurfaceY = (x, z) => {
    const ry = extra?.roadYAt?.(x, z);
    const ty = terrainY(x, z);
    return (Number.isFinite(ry) ? Math.max(ry, ty) : ty) + GROUND_OFFSET;
  };
  const vehicles = Array.from({ length: TOTAL_VEHICLES }, (_, i) => { const v = createVehicleEntry(THREE, vp, assets, i); rootGroup.add(v.root); return v; });
  let enabled = true, pursuit = false, initialized = false, usingRealRoads = false, simTime = 0, lastDay01 = 0.85, activeRoads = [], lastRoadRef = null;
  const isPursuitActive = () => pursuit || readWantedStars(extra) >= 1;

  function assignRoads(roads, fx, fz, realFlag) {
    activeRoads = roads; usingRealRoads = realFlag;
    const roadIdx = getRoadLaneIndex(vp);
    rootGroup.visible = enabled && roads.length > 0 && Boolean(roadIdx);
    if (!roads.length || !roadIdx) { for (const v of vehicles) { v.path = null; v.root.visible = false; } return; }
    const isDark = lastDay01 < HEADLIGHT_DAY_CUTOFF, activePursuit = isPursuitActive();
    vehicles.forEach((v, idx) => {
      const path = roads[idx % roads.length], slot = Math.floor(idx / roads.length), near = closestOnPath(path, fx, fz);
      const stagger = (slot - 0.5) * Math.max(16, Math.min(26, path.totalLen * 0.25));
      v.path = path; v.dir = slot % 2 === 0 ? 1 : -1;
      v.s = path.closed ? (((near.s + stagger) % path.totalLen) + path.totalLen) % path.totalLen : clamp(near.s + stagger, 3, path.totalLen - 3);
      v.speed = v.cruiseSpeed; v.braking = false;
      const rawPose = samplePath(path, v.s, v.dir, v.vehWidth);
      const pose = alignVehiclePoseToRoad(rawPose.x, rawPose.z, rawPose.yaw, v.vehWidth, 'Running', roadIdx);
      if (!pose.onRoad) { v.path = null; v.root.visible = false; return; }
      v.root.visible = true;
      v.x = pose.x; v.z = pose.z; v.y = roadSurfaceY(v.x, v.z); v.yaw = pose.yaw;
      v.root.position.set(v.x, v.y, v.z); v.root.rotation.y = v.yaw;
      updateVehicleLights(v, isDark, activePursuit, simTime);
    });
  }

  function spawnTrafficNear(x, z) {
    ensureAttached();
    const p = readPlayerPos(vp), cx = Number.isFinite(Number(x)) ? Number(x) : (p ? p.x : 0), cz = Number.isFinite(Number(z)) ? Number(z) : (p ? p.z : 0);
    lastRoadRef = getRoadSegSource(vp)?.segs || null;
    const nearReal = extractWorldRoads(vp, cx, cz).map(path => ({ path, dist: closestOnPath(path, cx, cz).dist }))
      .filter(r => r.dist <= NEAR_ROAD_DIST).sort((a, b) => a.dist - b.dist).map(r => r.path);
    initialized = nearReal.length > 0;
    assignRoads(nearReal, cx, cz, nearReal.length > 0);
    return { x: cx, z: cz, vehicles: nearReal.length ? vehicles.length : 0, police: POLICE_COUNT, roads: activeRoads.length, usingRealRoads };
  }

  function setEnabled(flag) { enabled = Boolean(flag); rootGroup.visible = enabled && usingRealRoads; return enabled; }

  function setPolicePursuit(flag) {
    pursuit = Boolean(flag);
    const isDark = lastDay01 < HEADLIGHT_DAY_CUTOFF, activePursuit = isPursuitActive();
    for (const v of vehicles) if (v.isPolice) updateVehicleLights(v, isDark, activePursuit, simTime);
    return pursuit;
  }

  function tick(dt, envState) {
    ensureAttached();
    const roadRef = getRoadSegSource(vp)?.segs || null;
    const p = readPlayerPos(vp);
    if ((!initialized && roadRef) || (roadRef && roadRef !== lastRoadRef)) spawnTrafficNear(p ? p.x : 0, p ? p.z : 0);
    rootGroup.visible = enabled && usingRealRoads;
    if (!rootGroup.visible) return;
    const step = clamp(Number(dt) || 0, 0, 0.25); simTime += step;
    if (envState && Number.isFinite(envState.day01)) lastDay01 = envState.day01;
    const isDark = lastDay01 < HEADLIGHT_DAY_CUTOFF, activePursuit = isPursuitActive(), roadIdx = getRoadLaneIndex(vp);
    for (const v of vehicles) stepVehicle(v, vehicles, p, vp?.carStates, roadIdx, roadSurfaceY, step, isDark, activePursuit, simTime);
  }

  function getStats() {
    let moving = 0, braking = 0;
    for (const v of vehicles) { if (v.speed > 0.3) moving++; if (v.braking) braking++; }
    return {
      enabled, vehicles: vehicles.length, civilians: CIVILIAN_COUNT, police: POLICE_COUNT, moving, braking,
      roads: activeRoads.length, usingRealRoads, headlightsOn: lastDay01 < HEADLIGHT_DAY_CUTOFF,
      policePursuit: isPursuitActive(), wantedStars: readWantedStars(extra), attached: Boolean(vp?.scene && rootGroup.parent === vp.scene)
    };
  }

  function dispose() {
    if (rootGroup.parent) rootGroup.parent.remove(rootGroup);
    vehicles.length = 0;
    for (const g of Object.values(assets.geos)) g.dispose();
    for (const m of [...Object.values(assets.mats), ...assets.extraMats]) m.dispose();
    if (assets.beamTex) assets.beamTex.dispose();
  }

  return { tick, spawnTrafficNear, setEnabled, setPolicePursuit, getStats, dispose };
}
