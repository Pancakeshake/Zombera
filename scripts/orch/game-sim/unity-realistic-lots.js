/* unity-realistic-lots.js - Batched realistic urban & suburban building lots for Game Sim.
   Matches Unity CityPrefabResidentialLotBuilder & CityCommercialBlockLayoutPlanner with
   graded pads, flush tapered aprons, throat-cleared parking courts & shared lot registry. */
import {
  clamp, hash01, toW, pushQuad, pushSkirt, nearestRoad, filterNearLots,
  createLotMaterials, emitUtilityPad, hitsAnyBuilding
} from './unity-realistic-lots-details.js';
import {
  createRoadEdgeSampler, isWorldPointInCorridors, emitResidentialLot
} from './unity-realistic-lots-access.js';
import {
  filterSegsWithRoadDeck, isPointInAnyBound, collectLotApronCorridors, findCommercialPavedTarget
} from './unity-realistic-lots-apron-math.js';
import { createRenderedTerrainSampler } from './unity-realistic-lots-apron-crossing.js';
import { emitCommercialEntranceWalkways } from './unity-realistic-lots-comm-entry.js';
import { precomputeApronBridgeClips, resolveCommercialWalkHit } from './unity-realistic-lots-union.js';
import {
  prepareCommercialLot, prepareCarPark, planAllLotAdaAndCrossings,
  emitCommercialLotFromPrep, emitCarParkFromPrep
} from './unity-realistic-lots-carparks.js';
import { emitInteriorCentralPassages } from './unity-realistic-lots-passages.js';
import {
  getParkEntryCuts, registerParkCutListener, applyParkEntryCutsToCarparks,
  emitParkEntryCurbCutAprons, collectAdaCrossingAnchors
} from './unity-realistic-lots-park-entry.js';
import { computeGradedSingleStoreyFloorY, lookupGradedBuilding } from '/world-viewer/app/residential-lot-grading.js';

const STREAM_RADIUS = 340, REBUILD_MOVE_DIST = 70, ROAD_SEARCH_DIST = 52;
const DIST_HEX = [0xc2ac91, 0xd2a46c, 0x909ea8, 0xb693d6, 0x8bb6d0];
const BUCKET_KEYS = ['concrete', 'retaining', 'asphalt', 'paint', 'lawn', 'mulch', 'wood'];
const normYaw = a => Math.atan2(Math.sin(a), Math.cos(a));
const mkBldg = (x, y, z, w, d, h, yaw, dist) => (Number.isFinite(x) && Number.isFinite(z) && w >= 1.5 && d >= 1.5 && h >= 1.2
  ? { x, y: Number(y) || 0, z, w: clamp(w, 2, 90), d: clamp(d, 2, 90), h, yaw: Number(yaw) || 0, district: Math.max(0, Math.round(Number(dist) || 0)) } : null);
function newBuckets() { const b = {}; for (const k of BUCKET_KEYS) b[k] = { pos: [], uv: [], col: [] }; return b; }

function classifyDistrict(palette, r, g, b) {
  let best = 0, bestD = Infinity;
  for (let i = 0; i < palette.length; i++) { const c = palette[i], d = (c.r - r) ** 2 + (c.g - g) ** 2 + (c.b - b) ** 2; if (d < bestD) { bestD = d; best = i; } }
  return best;
}
function parseRawBuildings(raw, strideHint) {
  const arr = raw instanceof Float32Array ? raw : raw?.rawData; if (!arr || !arr.length) return [];
  const stride = Math.max(8, Number(raw?.stride || strideHint) || 10), count = Math.min(Math.floor(arr.length / stride), Number(raw?.count) || Math.floor(arr.length / stride)), out = [];
  for (let i = 0; i < count; i++) { const o = i * stride, it = mkBldg(arr[o], arr[o + 1], arr[o + 2], arr[o + 3], arr[o + 4], arr[o + 5], arr[o + 6], Math.abs(Math.round(arr[o + 7] || 0)) % 5); if (it) out.push(it); }
  return out;
}
function parseInstancedBuildings(mesh, palette, cache) {
  const arr = mesh?.instanceMatrix?.array, col = mesh?.instanceColor?.array, count = mesh?.count || 0;
  if (!arr || !count) return [];
  const list = cache && cache.mesh === mesh && cache.items.length === count ? cache.items : new Array(count), out = [];
  for (let i = 0; i < count; i++) {
    const o = i * 16, w = Math.hypot(arr[o], arr[o + 1], arr[o + 2]), h = Math.hypot(arr[o + 4], arr[o + 5], arr[o + 6]), d = Math.hypot(arr[o + 8], arr[o + 9], arr[o + 10]);
    const dist = col ? classifyDistrict(palette, col[i * 3], col[i * 3 + 1], col[i * 3 + 2]) : 0;
    const it = mkBldg(arr[o + 12], arr[o + 13] - h * 0.5, arr[o + 14], w, d, h, Math.atan2(arr[o + 8], arr[o + 10]), dist);
    if (it) list[i] = it;
    if (list[i]) out.push(list[i]);
  }
  if (cache) { cache.mesh = mesh; cache.items = list; }
  return out;
}
function normalizeMetaList(src) {
  const out = [];
  for (let i = 0; i < src.length; i++) {
    const b = src[i]; if (!b) continue;
    const it = mkBldg(b.x, b.y, b.z, Number(b.w ?? b.width) || 8, Number(b.d ?? b.depth) || 8, Number(b.h ?? b.height) || 4.5, b.yaw, b.district ?? b.districtId);
    if (it) out.push(it);
  }
  return out;
}
function extractBuildings(vp, extra, palette, meshCache, rawCache) {
  const w = vp?.world;
  if (Array.isArray(w?.buildingMeta) && w.buildingMeta.length) return normalizeMetaList(w.buildingMeta);
  if (w?.buildingsRaw) {
    if (rawCache && rawCache.ref === w.buildingsRaw && rawCache.items.length) return rawCache.items;
    const r = parseRawBuildings(w.buildingsRaw, w.buildingsStride);
    if (rawCache) { rawCache.ref = w.buildingsRaw; rawCache.items = r; }
    if (r.length) return r;
  }
  if (w?.buildingsMesh) { const r = parseInstancedBuildings(w.buildingsMesh, palette, meshCache); if (r.length) return r; }
  const near = extra?.st?.lastFrame?.nearbyBuildings || w?.nearbyBuildings;
  return Array.isArray(near) && near.length ? normalizeMetaList(near) : [];
}

function appendRoadChild(ch, out) {
  const pos = ch?.geometry?.attributes?.position?.array;
  if (!pos || pos.length < 6) return;
  if (ch.isMesh && pos.length >= 18) {
    for (let k = 0; k + 17 < pos.length; k += 18) {
      const ax = (pos[k] + pos[k + 3]) * 0.5, az = (pos[k + 2] + pos[k + 5]) * 0.5, bx = (pos[k + 6] + pos[k + 15]) * 0.5, bz = (pos[k + 8] + pos[k + 17]) * 0.5;
      const hw = Math.hypot(pos[k + 3] - pos[k], pos[k + 5] - pos[k + 2]) * 0.5;
      if (Math.hypot(bx - ax, bz - az) >= 0.3 && hw >= 1 && hw <= 20) out.push(ax, az, bx, bz, hw);
    }
    return;
  }
  if (!ch.isLineSegments || out.length) return;
  for (let k = 0; k + 5 < pos.length; k += 6) out.push(pos[k], pos[k + 2], pos[k + 3], pos[k + 5], 3.5);
}
function extractRoadSegments(vp) {
  const ud = vp?.world?.roadsGroup?.userData, raw = ud?.roadSegments;
  const stride = Math.max(5, Number(ud?.roadSegStride) || 6);
  if (raw && raw.length >= stride) {
    const n = Math.floor(raw.length / stride), exact = new Float32Array(n * 5);
    for (let i = 0, j = 0; i < n; i++, j += 5) {
      const o = i * stride;
      exact[j] = raw[o]; exact[j + 1] = raw[o + 1]; exact[j + 2] = raw[o + 2]; exact[j + 3] = raw[o + 3]; exact[j + 4] = raw[o + 4];
    }
    return exact;
  }
  const out = [], children = vp?.world?.roadsGroup?.children;
  if (children) for (let i = 0; i < children.length; i++) appendRoadChild(children[i], out);
  const rs = vp?.world?.roadSamples;
  if (!out.length && rs && rs.length >= 4) {
    for (let k = 0; k + 3 < rs.length; k += 4) { const x = rs[k], z = rs[k + 2], s = Math.sin(rs[k + 3]) * 2, c = Math.cos(rs[k + 3]) * 2; out.push(x - s, z - c, x + s, z + c, 3.5); }
  }
  return new Float32Array(out);
}
const ROAD_COARSE_CELL = 128;
const roadCoarseKey = (gx, gz) => ((gx + 32768) * 65536) + (gz + 32768);
function buildRoadCoarseIndex(segs) {
  const map = new Map();
  for (let i = 0; i + 4 < segs.length; i += 5) {
    const gx = Math.floor(((segs[i] + segs[i + 2]) * 0.5) / ROAD_COARSE_CELL);
    const gz = Math.floor(((segs[i + 1] + segs[i + 3]) * 0.5) / ROAD_COARSE_CELL);
    const k = roadCoarseKey(gx, gz); let a = map.get(k); if (!a) { a = []; map.set(k, a); } a.push(i);
  }
  return map;
}
function filterNearRoads(segs, roadIndex, fx, fz, rad) {
  const out = [];
  if (roadIndex && roadIndex.size > 0) {
    const x0 = Math.floor((fx - rad) / ROAD_COARSE_CELL), x1 = Math.floor((fx + rad) / ROAD_COARSE_CELL);
    const z0 = Math.floor((fz - rad) / ROAD_COARSE_CELL), z1 = Math.floor((fz + rad) / ROAD_COARSE_CELL);
    for (let gx = x0; gx <= x1; gx++) for (let gz = z0; gz <= z1; gz++) {
      const arr = roadIndex.get(roadCoarseKey(gx, gz)); if (!arr) continue;
      for (let j = 0; j < arr.length; j++) {
        const i = arr[j];
        if (Math.abs((segs[i] + segs[i + 2]) * 0.5 - fx) <= rad && Math.abs((segs[i + 1] + segs[i + 3]) * 0.5 - fz) <= rad)
          out.push(segs[i], segs[i + 1], segs[i + 2], segs[i + 3], segs[i + 4]);
      }
    }
    return out;
  }
  for (let i = 0; i + 4 < segs.length; i += 5) {
    if (Math.abs((segs[i] + segs[i + 2]) * 0.5 - fx) <= rad && Math.abs((segs[i + 1] + segs[i + 3]) * 0.5 - fz) <= rad) out.push(segs[i], segs[i + 1], segs[i + 2], segs[i + 3], segs[i + 4]);
  }
  return out;
}
function filterNearBuildings(allBuildings, fx, fz, rad) {
  const out = [];
  for (let i = 0; i < allBuildings.length; i++) {
    const b = allBuildings[i];
    if (Math.abs(b.x - fx) <= rad && Math.abs(b.z - fz) <= rad) out.push(b);
  }
  return out;
}
function orientToStreet(b, road) {
  let k = 0, fwdDist = 18;
  if (road) {
    const cY = Math.cos(b.yaw), sY = Math.sin(b.yaw), dx = road.x - b.x, dz = road.z - b.z, px = dx * cY - dz * sY, pz = dx * sY + dz * cY;
    if (Math.abs(px) - b.w * 0.5 > Math.abs(pz) - b.d * 0.5) { k = px >= 0 ? 1 : 3; fwdDist = Math.abs(px); }
    else { k = pz >= 0 ? 0 : 2; fwdDist = Math.abs(pz); }
  }
  const yaw = b.yaw + k * Math.PI * 0.5, swap = (k & 1) === 1, lotW = swap ? b.d : b.w, lotD = swap ? b.w : b.d;
  return { yaw, cY: Math.cos(yaw), sY: Math.sin(yaw), lotW, lotD, roadClear: road ? Math.max(0, fwdDist - lotD * 0.5 - road.hw - 0.5) : 14 };
}

function emitFoundation(buckets, b, f, ty, isCommercial, road = null) {
  const sw = f.lotW * 0.5, sd = f.lotD * 0.5;
  const sc = [toW(b.x, b.z, f.cY, f.sY, -sw, -sd), toW(b.x, b.z, f.cY, f.sY, -sw, sd), toW(b.x, b.z, f.cY, f.sY, sw, sd), toW(b.x, b.z, f.cY, f.sY, sw, -sd)];
  const baseHs = [ty(sc[0][0], sc[0][1]), ty(sc[1][0], sc[1][1]), ty(sc[2][0], sc[2][1]), ty(sc[3][0], sc[3][1]), ty(b.x, b.z)];
  const graded = !isCommercial ? (lookupGradedBuilding(b) || computeGradedSingleStoreyFloorY(b, ty, road)) : null;
  if (graded) {
    b.y = Math.min(b.y, graded.gradedY);
    f.uphillCutMode = graded.uphillCut > 0.25;
    f.gradedFloorY = graded.gradedY;
    f.uphillCutDepth = graded.uphillCut;
  }
  const steepRes = !isCommercial && (Math.max(...baseHs) - Math.min(...baseHs)) > 1.05;
  const padM = isCommercial ? 1.1 : ((steepRes || f.uphillCutMode) ? 0.20 : 0.48);
  f.padMargin = padM;
  const hw = sw + padM, hd = sd + padM;
  const c = [toW(b.x, b.z, f.cY, f.sY, -hw, -hd), toW(b.x, b.z, f.cY, f.sY, -hw, hd), toW(b.x, b.z, f.cY, f.sY, hw, hd), toW(b.x, b.z, f.cY, f.sY, hw, -hd)];
  const hs = isCommercial ? [ty(c[0][0], c[0][1]), ty(c[1][0], c[1][1]), ty(c[2][0], c[2][1]), ty(c[3][0], c[3][1]), ty(b.x, b.z)] : baseHs;
  const padY = graded ? (graded.gradedY + 0.04) : (Math.max(...hs) + 0.06);
  const top = c.map(p => [p[0], padY, p[1]]), v = (hash01(b.x, b.z) - 0.5) * 0.04;
  if (isCommercial) {
    pushQuad(buckets.concrete, top[0], top[1], top[2], top[3], 0.60 + v, 0.59 + v, 0.56 + v, 0.22, false);
    pushSkirt(buckets.retaining, top, Math.min(...hs) - 2.6, 0.34, 0.34, 0.35);
  } else {
    pushQuad(buckets.concrete, top[0], top[1], top[2], top[3], 0.64 + v, 0.61 + v, 0.56 + v, 0.22, false);
    pushSkirt(buckets.retaining, top, Math.min(...hs) - 2.6, 0.50 + v * 0.5, 0.46 + v * 0.5, 0.41 + v * 0.5);
  }
  return padY;
}
function segmentCrossesBuilding(buildings, a, b) {
  if (!buildings || !buildings.length) return false;
  for (let k = 1; k <= 4; k++) {
    const t = k * 0.2;
    if (hitsAnyBuilding(buildings, -1, a.x + (b.x - a.x) * t, a.z + (b.z - a.z) * t, 0.35)) return true;
  }
  return false;
}
function expandCluster(cars, vis, seedIdx, buildings) {
  const seed = cars[seedIdx], cl = [seed]; vis[seedIdx] = 1;
  for (let head = 0; head < cl.length; head++) {
    const cur = cl[head];
    for (let j = 0; j < cars.length; j++) {
      if (vis[j]) continue;
      const o = cars[j], d2 = (o.x - cur.x) ** 2 + (o.z - cur.z) ** 2, sd2 = (o.x - seed.x) ** 2 + (o.z - seed.z) ** 2;
      if (d2 <= 400 && sd2 <= 1296 && !cl.some(p => segmentCrossesBuilding(buildings, p, o))) { vis[j] = 1; cl.push(o); }
    }
  }
  return cl;
}
function clusterParkedCars(rawCars, fx, fz, r2, buildings) {
  const near = [], clusters = [];
  for (let i = 0; i < rawCars.length; i++) { const c = rawCars[i]; if (c && Number.isFinite(c.x) && Number.isFinite(c.z) && (c.x - fx) ** 2 + (c.z - fz) ** 2 <= r2) near.push(c); }
  const vis = new Uint8Array(near.length);
  for (let i = 0; i < near.length; i++) { if (vis[i]) continue; const cl = expandCluster(near, vis, i, buildings); if (cl.length >= 3) clusters.push(cl); }
  return clusters;
}

function collectApronStrips(preps, out) {
  for (let i = 0; i < preps.length; i++) {
    const p = preps[i];
    for (let k = 0; p.plans && k < p.plans.length; k++) {
      const th = p.plans[k], jL = th.lotJoinL, jR = th.lotJoinR;
      const x0 = (jL && jR) ? (jL[0] + jR[0]) * 0.5 : th.s0x;
      const z0 = (jL && jR) ? (jL[1] + jR[1]) * 0.5 : th.s0z;
      out.push({
        x0, z0, x1: th.endCx, z1: th.endCz, halfW: (th.apronHalfW || 2.6) + 0.65,
        apronHalfW: th.apronHalfW || 2.6, lotId: p.lotId,
        lotJoinL: jL, lotJoinR: jR, ux: th.ux, uz: th.uz, gap: th.gap
      });
    }
  }
}

function publishLotRegistry(rootGroup, reg) {
  const registry = {
    version: Date.now(),
    drivewayCorridors: reg.drivewayCorridors,
    parkingStalls: reg.parkingStalls,
    carParkBounds: reg.carParkBounds,
    entryStairCorridors: reg.entryStairCorridors,
    adaTransferRects: reg.adaTransferRects,
    adaCrossingAnchors: reg.adaCrossingAnchors || [],
    yardFenceZones: reg.yardFenceZones,
    planterObbs: reg.planterObbs
  };
  Object.assign(rootGroup.userData, {
    drivewayCorridors: registry.drivewayCorridors,
    parkingStalls: registry.parkingStalls,
    carParkBounds: registry.carParkBounds,
    entryStairCorridors: registry.entryStairCorridors,
    adaTransferRects: registry.adaTransferRects,
    yardFenceZones: registry.yardFenceZones,
    planterObbs: registry.planterObbs,
    lotRegistry: registry
  });
  if (typeof window !== 'undefined') {
    window.__zomberaLotRegistry = registry;
    for (const fn of (Array.isArray(window.__zomberaLotListeners) ? window.__zomberaLotListeners : [])) { try { fn(registry); } catch {} }
  }
  return registry;
}
function commitBuckets(THREE, rootGroup, buckets, mats) {
  while (rootGroup.children.length) { const ch = rootGroup.children.pop(); if (ch.geometry) ch.geometry.dispose(); }
  let drawCalls = 0, tris = 0;
  for (const key of BUCKET_KEYS) {
    const b = buckets[key]; if (!b.pos.length) continue;
    const geo = new THREE.BufferGeometry();
    geo.setAttribute('position', new THREE.Float32BufferAttribute(b.pos, 3));
    geo.setAttribute('uv', new THREE.Float32BufferAttribute(b.uv, 2));
    geo.setAttribute('color', new THREE.Float32BufferAttribute(b.col, 3));
    geo.computeVertexNormals();
    const mesh = new THREE.Mesh(geo, mats[key]); mesh.name = 'unity-lots-' + key; mesh.receiveShadow = true; mesh.frustumCulled = false;
    rootGroup.add(mesh); drawCalls++; tris += Math.floor(b.pos.length / 9);
  }
  return { drawCalls, tris };
}
function readFocus(vp) {
  const tgt = vp?.controls?.target, ps = vp?.playerState, c = vp?.camera?.position || vp?.getPlayerPos?.();
  if (tgt && Number.isFinite(tgt.x) && Number.isFinite(tgt.z)) return { x: tgt.x, z: tgt.z };
  if (ps && ps.active && Number.isFinite(ps.x) && Number.isFinite(ps.z)) return { x: ps.x, z: ps.z };
  return c && Number.isFinite(c.x) && Number.isFinite(c.z) ? { x: c.x, z: c.z } : { x: 0, z: 0 };
}

export function createUnityRealisticLots(THREE, vp, extra) {
  const rootGroup = new THREE.Group();
  rootGroup.name = 'unity-realistic-lots-3d';
  const ensureAttached = () => { const s = vp?.scene; if (s && rootGroup.parent !== s) s.add(rootGroup); };
  ensureAttached();
  const { mats, textures } = createLotMaterials(THREE), palette = DIST_HEX.map(h => new THREE.Color(h));
  const ty = (x, z) => { const y = extra?.terrainYAt?.(x, z); return Number.isFinite(y) ? y : 0; };
  const meshCache = { mesh: null, items: [] }, rawCache = { ref: null, items: [] };
  let roadCacheRef = null, roadSegs = new Float32Array(0), roadIndex = null, visible = true, builtOnce = false, lastRegistry = null, inRebuild = false;
  let lastFx = NaN, lastFz = NaN, lastGen = -1, lastMeshRef = null, lastMetaRef = null, lastRawRef = null, lastCount = 0;
  let lastCarsRef = null, lastCarCount = 0, lastLotsRef = null, lastLotsCount = 0, lastRealRoadRef = null;
  let stats = { lotCount: 0, residentialLots: 0, commercialLots: 0, driveways: 0, parkingStalls: 0, carParks: 0, entranceAprons: 0, adaStalls: 0, patios: 0, yardFences: 0, planterIslands: 0, lightPoles: 0, drawCalls: 0, tris: 0 };

  function rebuildNow(fxIn, fzIn) {
    if (inRebuild) return getStats();
    inRebuild = true;
    try {
      ensureAttached();
      const foc = readFocus(vp), fx = Number.isFinite(Number(fxIn)) ? Number(fxIn) : foc.x, fz = Number.isFinite(Number(fzIn)) ? Number(fzIn) : foc.z;
      const ref = vp?.world?.roadsGroup?.userData?.roadSegments || vp?.world?.roadsGroup || vp?.world?.roadSamples || null;
      if (ref !== roadCacheRef) { roadCacheRef = ref; roadSegs = extractRoadSegments(vp); roadIndex = buildRoadCoarseIndex(roadSegs); }
      const surfTy = createRenderedTerrainSampler(vp, ty);
      const roadSampler = createRoadEdgeSampler(vp, surfTy, fx, fz, STREAM_RADIUS);
      const allBuildings = extractBuildings(vp, extra, palette, meshCache, rawCache);
      const buildings = filterNearBuildings(allBuildings, fx, fz, STREAM_RADIUS + 95);
      const nearSegs = filterSegsWithRoadDeck(filterNearRoads(roadSegs, roadIndex, fx, fz, STREAM_RADIUS + 48), roadSampler);
      const lotsMesh = vp?.world?.lotsMesh || null, nearLots = filterNearLots(lotsMesh?.userData?.rawLots, fx, fz, STREAM_RADIUS + 40);
      const buckets = newBuckets(), r2 = STREAM_RADIUS * STREAM_RADIUS;
      const reg = { drivewayCorridors: [], parkingStalls: [], carParkBounds: [], entryStairCorridors: [], adaTransferRects: [], yardFenceZones: [], planterObbs: [] };
      let lotCount = 0, residentialLots = 0, commercialLots = 0, driveways = 0, parkingStalls = 0, carParks = 0;
      let entranceAprons = 0, adaStalls = 0, patios = 0, yardFences = 0, planterIslands = 0, lightPoles = 0;
      const rawCars = vp?.getParkedCars?.() || [], clusters = clusterParkedCars(rawCars, fx, fz, r2, buildings);
      const carParkPreps = clusters.map((cl, i) => prepareCarPark(cl, i, nearSegs, buildings, roadSampler));
      const commPreps = [], pendingUtilityPads = [], frontageMap = new Map(), emittedSideFences = [];
      for (let i = 0; i < buildings.length; i++) {
        const b = buildings[i];
        if ((b.x - fx) ** 2 + (b.z - fz) ** 2 > r2) continue;
        const road = nearestRoad(nearSegs, b.x, b.z, ROAD_SEARCH_DIST), frame = orientToStreet(b, road);
        const isCommercial = b.district >= 1 || b.h >= 12.2 || (b.w * b.d >= 340);
        const padY = emitFoundation(buckets, b, frame, surfTy, isCommercial, road); lotCount++;
        if (isCommercial) {
          commercialLots++;
          pendingUtilityPads.push({ b, frame, padY, idx: i });
          const cp = prepareCommercialLot(b, frame, nearSegs, buildings, i, roadSampler);
          if (cp) commPreps.push(cp);
        } else {
          residentialLots++;
          const r = emitResidentialLot(buckets, b, frame, padY, road, surfTy, nearSegs, nearLots, buildings, i, roadSampler, reg.drivewayCorridors, reg.entryStairCorridors, frontageMap, reg.yardFenceZones, emittedSideFences);
          driveways += r.driveway; patios += r.patio; yardFences += r.yardFence;
        }
      }
      const allPreps = [...commPreps, ...carParkPreps];
      const allBounds = allPreps.map(p => ({ cx: p.cx, cz: p.cz, halfW: p.w * 0.5, halfD: p.d * 0.5, yaw: normYaw(p.yaw), lotId: p.lotId }));
      const preCorridors = [], allApronStrips = [];
      for (const p of allPreps) collectLotApronCorridors(p.plans, preCorridors, p.lotId);
      collectApronStrips(allPreps, allApronStrips);
      const bridgeClips = precomputeApronBridgeClips(allApronStrips, allBounds, buildings);
      const { adaCrossings, adaTransferRects, adaFeatureObbs, allStallObbs, crosswalkObbs, arrowExclusions } = planAllLotAdaAndCrossings(commPreps, carParkPreps, allBounds, preCorridors, nearSegs, buildings, roadSampler);
      reg.adaCrossingAnchors = collectAdaCrossingAnchors(carParkPreps);
      applyParkEntryCutsToCarparks(carParkPreps, commPreps, getParkEntryCuts(), adaCrossings, crosswalkObbs);
      for (let i = 0; i < crosswalkObbs.length; i++) {
        const ob = crosswalkObbs[i];
        if (ob && Number.isFinite(ob.cx) && Number.isFinite(ob.cz)) reg.adaTransferRects.push({ ...ob, isAisle: true });
      }
      const unionCtx = { otherBounds: allBounds, allApronStrips, allPreCorridors: preCorridors, bridgeClips, adaCrossings, adaTransferRects, adaFeatureObbs, allStallObbs, crosswalkObbs, arrowExclusions, emittedPaintBarObbs: [], emittedFeatures: [], buildings, nearSegs, roadSampler, allPreps, deferPassages: true };
      for (let i = 0; i < commPreps.length; i++) {
        const r = emitCommercialLotFromPrep(buckets, commPreps[i], surfTy, nearSegs, roadSampler, reg, unionCtx);
        emitParkEntryCurbCutAprons(buckets, commPreps[i], commPreps[i].grid, surfTy, reg);
        parkingStalls += r.stalls; adaStalls += r.adaStalls; entranceAprons += r.entranceApron;
      }
      for (let i = 0; i < carParkPreps.length; i++) {
        carParks++;
        const r = emitCarParkFromPrep(buckets, carParkPreps[i], surfTy, nearSegs, buildings, roadSampler, reg, unionCtx);
        emitParkEntryCurbCutAprons(buckets, carParkPreps[i], carParkPreps[i].grid, surfTy, reg);
        parkingStalls += r.stalls; adaStalls += r.adaStalls; entranceAprons += r.entranceApron; planterIslands += r.planterIslands; lightPoles += r.lightPoles;
      }
      for (let i = 0; i < unionCtx.emittedFeatures.length; i++) {
        const ft = unionCtx.emittedFeatures[i];
        if (ft && ft.kind === 'planter' && ft.obb) reg.planterObbs.push(ft.obb);
      }
      for (let i = 0; i < carParkPreps.length; i++) {
        emitInteriorCentralPassages(buckets, carParkPreps[i], carParkPreps[i].grid, surfTy, allPreps, roadSampler, unionCtx);
      }
      const fullBounds = reg.carParkBounds.length ? reg.carParkBounds : allBounds;
      const allCorridors = [...reg.drivewayCorridors, ...preCorridors];
      const walkCorridors = reg.drivewayCorridors.length ? reg.drivewayCorridors : allCorridors;
      const walkCtx = { adaCrossings, crosswalkObbs, parkingStalls: reg.parkingStalls, roadSampler };
      const padBlocked = (wx, wz) => isPointInAnyBound(fullBounds, wx, wz, 0.70) || isWorldPointInCorridors(allCorridors, wx, wz, 1.45) || isWorldPointInCorridors(reg.drivewayCorridors, wx, wz, 1.45);
      for (let i = 0; i < pendingUtilityPads.length; i++) {
        const u = pendingUtilityPads[i];
        const findPaved = (pt, dir) => resolveCommercialWalkHit(pt, findCommercialPavedTarget(pt, dir, fullBounds, walkCorridors, surfTy), walkCtx, buildings, u.idx, nearSegs, surfTy);
        const padInfo = emitUtilityPad(buckets, u.b, u.frame, surfTy, nearSegs, buildings, u.idx, padBlocked, u.padY, findPaved);
        emitCommercialEntranceWalkways(buckets, u.b, u.frame, u.padY, padInfo, surfTy, nearSegs, buildings, u.idx, fullBounds, walkCorridors, reg.entryStairCorridors, walkCtx);
      }
      const { drawCalls, tris } = commitBuckets(THREE, rootGroup, buckets, mats);
      lastRegistry = publishLotRegistry(rootGroup, reg);
      lastFx = fx; lastFz = fz; builtOnce = true; lastCount = allBuildings.length; lastCarsRef = rawCars; lastCarCount = rawCars.length;
      lastGen = vp?.world?.loadGen ?? 0; lastMeshRef = vp?.world?.buildingsMesh || null; lastRealRoadRef = vp?.world?.realRoadMesh || null;
      lastMetaRef = vp?.world?.buildingMeta || null; lastRawRef = vp?.world?.buildingsRaw || null;
      lastLotsRef = lotsMesh; lastLotsCount = lotsMesh?.userData?.lotCount || 0;
      stats = { lotCount, residentialLots, commercialLots, driveways, parkingStalls, carParks, entranceAprons, adaStalls, patios, yardFences, planterIslands, lightPoles, drawCalls, tris };
      return getStats();
    } finally { inRebuild = false; }
  }
  const unsubParkCuts = registerParkCutListener(rootGroup, () => { if (builtOnce && !inRebuild) rebuildNow(lastFx, lastFz); });

  function tick() {
    ensureAttached();
    rootGroup.visible = visible && (vp?.layers?.buildings !== false);
    if (!rootGroup.visible) return;
    const w = vp?.world, gen = w?.loadGen ?? 0, mRef = w?.buildingsMesh || null, metaRef = w?.buildingMeta || null, rawRef = w?.buildingsRaw || null;
    const lotsMesh = w?.lotsMesh || null, lotsCnt = lotsMesh?.userData?.lotCount || 0, rrRef = w?.realRoadMesh || null;
    const curCount = (Array.isArray(metaRef) ? metaRef.length : 0) || mRef?.count || rawRef?.count || 0;
    const carsRef = vp?.getParkedCars?.() || null, carsCnt = carsRef ? carsRef.length : 0;
    const worldChanged = gen !== lastGen || mRef !== lastMeshRef || metaRef !== lastMetaRef || rawRef !== lastRawRef ||
      lotsMesh !== lastLotsRef || lotsCnt !== lastLotsCount || rrRef !== lastRealRoadRef || (curCount > 0 && lastCount === 0);
    const carsChanged = carsCnt !== lastCarCount || (carsCnt > 0 && carsRef !== lastCarsRef);
    const foc = readFocus(vp);
    if (worldChanged || carsChanged || !builtOnce || Math.hypot(foc.x - lastFx, foc.z - lastFz) > REBUILD_MOVE_DIST) rebuildNow(foc.x, foc.z);
  }

  function setVisible(flag) { visible = Boolean(flag); rootGroup.visible = visible; return visible; }
  function getStats() { return { attached: Boolean(vp?.scene && rootGroup.parent === vp.scene), ...stats }; }
  function getRegistry() { return lastRegistry; }
  function dispose() {
    unsubParkCuts();
    while (rootGroup.children.length) { const ch = rootGroup.children.pop(); if (ch.geometry) ch.geometry.dispose(); }
    if (rootGroup.parent) rootGroup.parent.remove(rootGroup);
    for (const m of Object.values(mats)) m.dispose();
    for (const t of textures) t.dispose();
  }
  return { rootGroup, tick, rebuildNow, setVisible, getStats, getRegistry, dispose };
}
