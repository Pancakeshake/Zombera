/* world-dressing.js - Streams baseline world placements (trees, gardens, wilderness nature,
   fences, power poles & wires, street lamps, traffic lights, street signs, street furniture,
   parked cars, cliffs, boulders) with driveway/road exclusion & painted-stall car snapping. */
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { mergeGltfToGeometry } from './building-kit-matcher.js';
import {
  makeDressingGeo, resolvePolePlacement, resolveVegPlacement, clipSegmentFromRoad, clipSegmentFromPoles,
  buildPoleGrid, buildPoleClearanceGrid, hitsPole, trimFenceSlotFromPoles, appendWireVerts, inDrivewayCorridor,
  findCarParkBound, buildCarParkBoxes, isInsideCarPark, evalFenceSlot, filterSteepFenceIslands,
  TREE_ROAD_PAD, FENCE_ROAD_PAD, POLE_ROAD_PAD, POLE_CORRIDOR_PAD, POLE_FENCE_PAD, PARKED_CAR_PROFILES, CAR_PAINT_PALETTE
} from './dressing-geo.js';
import { inEntryStairCorridor, clipSegmentByLotExclusions, extractLotExclusions, applyPolyLotSlots, pushFenceOrSplit } from './dressing-clip.js';
import { applyParkedCarSnapping, isInitialParkedCarClear } from './parked-car-clearance.js';
import { hAt } from './world-loaders.js';
import { pruneDanglingFenceSlots } from './fence-termination.js';
import { resolveTreePrefabAndScale } from './residential-tree-scale.js';
import { gradeResidentialBuildingsInPlace } from './residential-lot-grading.js';

const FETCH_MOVE_M = 85, CHECK_MS = 350, MAX_CONCURRENT = 6, BLDG_CELL = 32, BLDG_MARGIN = 0.45, ROAD_MARGIN = FENCE_ROAD_PAD, SNAP_EPS = 0.35, FENCE_EMBED = 0.14;
const CATEGORY_MAP = { trees: 'trees', gardens: 'trees', wilderness: 'trees', fences: 'fences', power: 'fences', street: 'street', parked: 'street', streetEdge: 'street', cliffs: 'cliffs' };
const ALWAYS_SEAT_CATS = new Set(['trees', 'gardens', 'wilderness', 'parked']), REJECT_ITEM_CATS = new Set(['trees', 'gardens', 'wilderness', 'parked', 'fences']);
const VEG_CATS = new Set(['trees', 'gardens', 'wilderness']), ROAD_REJECT_CATS = new Set(['trees', 'gardens', 'wilderness', 'fences']);
const PARKED_CAR_CATS = new Set(['parked', 'cars', 'vehicles', 'parked_cars']), CAR_PARK_REJECT_CATS = new Set(['trees', 'gardens', 'wilderness', 'fences', 'power']);
const REJECT_ITEM_RE = /fence|hedge|tree|palm|shrub|bush|car|jeep|ute|sedan|harley/, VEG_RE = /tree|palm|shrub|bush|hedge|garden|pine|conifer|spruce|oak|birch|maple/i;
const ROAD_REJECT_RE = /tree|palm|shrub|bush|hedge|garden|bollard|fence|paling|chainlink/i, FURNITURE_ROAD_RE = /bench|table|seat|bin|dustbin|mailbox|hydrant|crate|pallet|shelter/i;
const PARKED_CAR_RE = /car|sedan|suv|truck|van|pickup|jeep|ute|taxi|police|vehicle|harley|moto|bike/i, ALWAYS_SEAT_RE = /lamp|pole|tree|car|jeep|ute|sedan|harley/;
const FENCE_HEDGE_RE = /fence|hedge|paling|chainlink|sheet/, CAR_PARK_REJECT_RE = /shrub|bush|hedge|tree|palm|garden|fence|paling|chainlink|pole|transformer|bench|bin|crate|pallet/i;
const STREET_LAMP_RE = /lamp|streetlight|lightpost/i, POLE_LAMP_RE = /pole|lamp|streetlight|lightpost|sign|traffic|power/i;
const UTILITY_POLE_RE = /power_?pole|utility_?pole|wood_?pole|telegraph|pole/i;
const NON_UTILITY_POLE_RE = /lamp|streetlight|lightpost|sign|traffic|flag|bollard/i;
const MOTO_RE = /harley|moto|bike/i;
const isFencePoly = (cat, prefab, isCliff) => !isCliff && (cat === 'fences' || FENCE_HEDGE_RE.test(String(prefab || '').toLowerCase()));
const cellKey = (ix, iz) => (ix + 32768) * 65536 + (iz + 32768);
const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
const detHash = (x, z) => { const s = Math.sin(x * 12.9898 + z * 78.233) * 43758.5453; return s - Math.floor(s); };
function mixHash(x, z, salt = 0) {
  let h = (Math.round(x * 10) * 374761393 + Math.round(z * 10) * 668265263 + salt * 2147483647) | 0;
  h = Math.imul(h ^ (h >>> 13), 1274126177);
  return ((h ^ (h >>> 16)) >>> 0) / 4294967296;
}
function pickParkedCarPrefab(it) {
  if (MOTO_RE.test(String(it.p || ''))) return it.p;
  const pIdx = Math.floor(mixHash(it.x, it.z, 11) * PARKED_CAR_PROFILES.length);
  const cIdx = Math.floor(mixHash(it.x, it.z, 29) * CAR_PAINT_PALETTE.length);
  return 'car__' + PARKED_CAR_PROFILES[pIdx] + '__' + cIdx;
}
const shouldRejectItem = it => REJECT_ITEM_CATS.has(it.c) || REJECT_ITEM_RE.test(String(it.p || '').toLowerCase());
const isParkedCar = (it, cat) => PARKED_CAR_CATS.has(it.c) || (cat === 'street' && PARKED_CAR_RE.test(String(it.p || '')));
const isPoleOrLamp = it => it.c === 'power' || POLE_LAMP_RE.test(String(it.p || ''));
const isVegItem = it => VEG_CATS.has(it.c) || VEG_RE.test(String(it.p || ''));
const isUtilityPole = it => !NON_UTILITY_POLE_RE.test(String(it.p || '')) && (it.c === 'power' || UTILITY_POLE_RE.test(String(it.p || '')));
const isNearParkedCar = (cars, x, z, d2) => cars.some(c => (x - c.x) ** 2 + (z - c.z) ** 2 <= d2);
const shouldCheckBldgPoly = (cat, prefab, isCliff) => !isCliff && (cat === 'fences' || cat === 'trees' || FENCE_HEDGE_RE.test(String(prefab || '').toLowerCase()));
const shouldCheckRoadPoly = (cat, prefab, isCliff) => !isCliff && (cat === 'fences' || cat === 'trees' || cat === 'street' || FENCE_HEDGE_RE.test(String(prefab || '').toLowerCase()));

function insertCells(grid, item, minX, maxX, minZ, maxZ) {
  for (let ix = Math.floor(minX / BLDG_CELL), x1 = Math.floor(maxX / BLDG_CELL); ix <= x1; ix++)
    for (let iz = Math.floor(minZ / BLDG_CELL), z1 = Math.floor(maxZ / BLDG_CELL); iz <= z1; iz++) {
      const k = cellKey(ix, iz), list = grid.get(k);
      if (list) list.push(item); else grid.set(k, [item]);
    }
}
function buildFootprintGrid(raw, stride) {
  const grid = new Map(); if (!raw || !raw.length || stride < 8) return grid;
  for (let i = 0, cnt = Math.floor(raw.length / stride); i < cnt; i++) {
    const o = i * stride, cx = raw[o], y = raw[o + 1], cz = raw[o + 2], w = raw[o + 3], d = raw[o + 4], h = raw[o + 5], yaw = raw[o + 6];
    if (w <= 0.1 || d <= 0.1) continue;
    const hw = w * 0.5 + BLDG_MARGIN, hd = d * 0.5 + BLDG_MARGIN, isRes = h < 12.2 && (Math.abs(Math.round(raw[o + 7] || 0)) % 5) === 0;
    const c = Math.cos(yaw), s = Math.sin(yaw), ex = Math.abs(c) * hw + Math.abs(s) * hd, ez = Math.abs(s) * hw + Math.abs(c) * hd;
    insertCells(grid, { cx, y, cz, c, s, hw, hd, h, isRes }, cx - ex, cx + ex, cz - ez, cz + ez);
  }
  return grid;
}
function extractRoadSegs(group) {
  const rs = group?.userData?.roadSegments, stride = Math.max(5, Number(group?.userData?.roadSegStride) || 6);
  if (rs && rs.length >= stride) {
    const n = Math.floor(rs.length / stride), exact = new Float32Array(n * 5);
    for (let i = 0, j = 0; i < n; i++, j += 5) { const o = i * stride; exact[j] = rs[o]; exact[j + 1] = rs[o + 1]; exact[j + 2] = rs[o + 2]; exact[j + 3] = rs[o + 3]; exact[j + 4] = rs[o + 4]; }
    return exact;
  }
  const out = []; let hasMesh = false;
  for (const ch of (group?.children || [])) {
    const pos = ch?.geometry?.attributes?.position?.array; if (!pos || pos.length < 6) continue;
    if (ch.isMesh && pos.length >= 18) {
      hasMesh = true;
      for (let k = 0; k + 17 < pos.length; k += 18) {
        const ax = (pos[k] + pos[k + 3]) * 0.5, az = (pos[k + 2] + pos[k + 5]) * 0.5, bx = (pos[k + 6] + pos[k + 15]) * 0.5, bz = (pos[k + 8] + pos[k + 17]) * 0.5;
        const hw = Math.hypot(pos[k + 3] - pos[k], pos[k + 5] - pos[k + 2]) * 0.5;
        if (hw >= 1 && hw <= 20 && Math.hypot(bx - ax, bz - az) >= 0.3) out.push(ax, az, bx, bz, hw);
      }
    } else if (ch.isLineSegments && !hasMesh) for (let k = 0; k + 5 < pos.length; k += 6) out.push(pos[k], pos[k + 2], pos[k + 3], pos[k + 5], 3.5);
  }
  return new Float32Array(out);
}
function buildRoadGrid(segs, stride = 5, skipPublish = false, seedTag = '') {
  const grid = new Map(), st = Math.max(5, Number(stride) || 5); if (!segs || segs.length < st) return grid;
  if (!skipPublish && typeof window !== 'undefined') {
    const prev = window.__zomberaRoadSegs, cnt = Math.floor(segs.length / st), prevCnt = prev?.segs ? Math.floor(prev.segs.length / Math.max(5, Number(prev.stride) || 5)) : 0;
    if (!prev || (seedTag && prev.seedId && prev.seedId !== seedTag) || cnt >= prevCnt) window.__zomberaRoadSegs = { segs, stride: st, seedId: seedTag || '', version: (prev?.version || 0) + 1 };
  }
  for (let i = 0; i + st - 1 < segs.length; i += st) {
    const ax = segs[i], az = segs[i + 1], dx = segs[i + 2] - ax, dz = segs[i + 3] - az, lenSq = dx * dx + dz * dz; if (lenSq < 1e-4) continue;
    const hw = Number(segs[i + 4]) || 3.5, maxR = hw + 8.0;
    insertCells(grid, { ax, az, dx, dz, invLenSq: 1 / lenSq, hw }, Math.min(ax, ax + dx) - maxR, Math.max(ax, ax + dx) + maxR, Math.min(az, az + dz) - maxR, Math.max(az, az + dz) + maxR);
  }
  return grid;
}
function isNearRoad(grid, x, z, extraPad = ROAD_MARGIN) {
  const list = grid?.size ? grid.get(cellKey(Math.floor(x / BLDG_CELL), Math.floor(z / BLDG_CELL))) : null; if (!list) return false;
  for (let i = 0; i < list.length; i++) {
    const s = list[i], t = clamp(((x - s.ax) * s.dx + (z - s.az) * s.dz) * s.invLenSq, 0, 1);
    const px = s.ax + s.dx * t - x, pz = s.az + s.dz * t - z, r = s.hw + extraPad;
    if (px * px + pz * pz <= r * r) return true;
  }
  return false;
}
function isInsideBuilding(grid, x, z, pad = 0) {
  const list = grid?.size ? grid.get(cellKey(Math.floor(x / BLDG_CELL), Math.floor(z / BLDG_CELL))) : null; if (!list) return false;
  for (let i = 0; i < list.length; i++) { const b = list[i], dx = x - b.cx, dz = z - b.cz; if (Math.abs(dx * b.c - dz * b.s) <= b.hw + pad && Math.abs(dx * b.s + dz * b.c) <= b.hd + pad) return true; }
  return false;
}
function nearestRoadPt(grid, x, z) {
  const ix = Math.floor(x / BLDG_CELL), iz = Math.floor(z / BLDG_CELL); let best = null, bestD2 = 1600;
  for (let k = 0; k < 9; k++) {
    const list = grid.get(cellKey(ix + (k % 3) - 1, iz + ((k / 3) | 0) - 1));
    if (list) for (let i = 0; i < list.length; i++) {
      const s = list[i], t = clamp(((x - s.ax) * s.dx + (z - s.az) * s.dz) * s.invLenSq, 0, 1), rx = s.ax + s.dx * t, rz = s.az + s.dz * t, d2 = (rx - x) ** 2 + (rz - z) ** 2;
      if (d2 < bestD2) { bestD2 = d2; best = { x: rx, z: rz, d2 }; }
    }
  }
  return best;
}
function hitFrontGate(b, roadGrid, sx, sz) {
  const fx = sx - b.cx, fz = sz - b.cz, d2 = fx * fx + fz * fz, maxR = Math.max(13.5, Math.max(b.hw, b.hd) + 7.5);
  if (!b.isRes || d2 < 2.25 || d2 > maxR * maxR) return false;
  if (b._rg !== roadGrid) { b._rg = roadGrid; b._rp = nearestRoadPt(roadGrid, b.cx, b.cz); }
  const rp = b._rp; if (!rp || rp.d2 < 4 || (sx - rp.x) ** 2 + (sz - rp.z) ** 2 >= rp.d2) return false;
  const rDist = Math.sqrt(rp.d2), ux = (rp.x - b.cx) / rDist, uz = (rp.z - b.cz) / rDist, along = fx * ux + fz * uz;
  return along >= 1.5 && along <= Math.min(rDist, maxR) && Math.abs(fx * uz - fz * ux) <= 2.75;
}
function isFrontYardGate(bldgGrid, roadGrid, sx, sz) {
  if (!bldgGrid?.size || !roadGrid?.size) return false;
  for (let k = 0, ix = Math.floor(sx / BLDG_CELL), iz = Math.floor(sz / BLDG_CELL); k < 9; k++) {
    const list = bldgGrid.get(cellKey(ix + (k % 3) - 1, iz + ((k / 3) | 0) - 1));
    if (list) for (let i = 0; i < list.length; i++) if (hitFrontGate(list[i], roadGrid, sx, sz)) return true;
  }
  return false;
}
function roadPadForItem(it) {
  const p = String(it.p || '');
  return isVegItem(it) ? TREE_ROAD_PAD : (it.c === 'fences' || FENCE_HEDGE_RE.test(p.toLowerCase())) ? FENCE_ROAD_PAD : FURNITURE_ROAD_RE.test(p) ? 2.65 : ((ROAD_REJECT_CATS.has(it.c) || ROAD_REJECT_RE.test(p)) ? ROAD_MARGIN : 0.7);
}
function carYawOffset(geo) { if (!geo) return 0; if (!geo.boundingBox) geo.computeBoundingBox(); const bb = geo.boundingBox; return bb && (bb.max.x - bb.min.x) > (bb.max.z - bb.min.z) * 1.15 ? Math.PI * 0.5 : 0; }
function shouldRejectCarParkItem(it, carParks, parkedCars) {
  if (!parkedCars.length) return false; const pref = String(it.p || '');
  if (STREET_LAMP_RE.test(pref)) return isNearParkedCar(parkedCars, it.x, it.z, 4.0);
  return (CAR_PARK_REJECT_CATS.has(it.c) || CAR_PARK_REJECT_RE.test(pref)) && (isInsideCarPark(carParks, it.x, it.z) || isNearParkedCar(parkedCars, it.x, it.z, 6.76));
}
function resolveItemY(terrain, it) {
  if (!terrain) return it.y; const ty = hAt(terrain, it.x, it.z);
  if (ALWAYS_SEAT_CATS.has(it.c) || ALWAYS_SEAT_RE.test(String(it.p || '').toLowerCase())) return ty;
  return (!Number.isFinite(it.y) || Math.abs(it.y - ty) > SNAP_EPS) ? ty : it.y;
}
function emitSingleSpan(slots, span, piece, isCliff, checkBldg, terrain, bldgGrid, roadGrid, roadPad, carParks, parkedCars, poleClearGrid) {
  const [ax, ay, az, bx, by, bz] = span, dx = bx - ax, dy = by - ay, dz = bz - az, len = Math.hypot(dx, dz); if (len < 0.35) return;
  const n = clamp(Math.round(len / piece), 1, 64), yaw = Math.atan2(dx, dz), step = len / n, ux = dx / len, uz = dz / len;
  const spanEntries = [], steepMask = !isCliff && terrain ? new Uint8Array(n) : null; let hadSteep = false;
  for (let k = 0; k < n; k++) {
    const t0 = k / n, t1 = (k + 1) / n, t = (k + 0.5) / n, x0 = ax + dx * t0, z0 = az + dz * t0, sx = ax + dx * t, sz = az + dz * t, x1 = ax + dx * t1, z1 = az + dz * t1;
    if ((checkBldg && isInsideBuilding(bldgGrid, sx, sz)) || (roadGrid && (isNearRoad(roadGrid, sx, sz, roadPad) || isNearRoad(roadGrid, x0, z0, roadPad) || isNearRoad(roadGrid, x1, z1, roadPad)))) continue;
    if (poleClearGrid?.size && (hitsPole(poleClearGrid, cellKey, sx, sz, POLE_FENCE_PAD) || hitsPole(poleClearGrid, cellKey, x0, z0, POLE_FENCE_PAD) || hitsPole(poleClearGrid, cellKey, x1, z1, POLE_FENCE_PAD))) continue;
    if (!isCliff && checkBldg && roadGrid && isFrontYardGate(bldgGrid, roadGrid, sx, sz)) continue;
    if (carParks && (isInsideCarPark(carParks, sx, sz) || isNearParkedCar(parkedCars, sx, sz, 5.76))) continue;
    if (!isCliff && terrain) {
      if (!pushFenceOrSplit(spanEntries, k, x0, z0, sx, sz, x1, z1, step, ux, uz, yaw, terrain, hAt, evalFenceSlot, FENCE_EMBED)) { steepMask[k] = 1; hadSteep = true; }
    } else spanEntries.push({ k, slot: { x: sx, y: ay + dy * t, z: sz, x0, z0, x1, z1, yaw, pitch: 0, step } });
  }
  filterSteepFenceIslands(slots, spanEntries, hadSteep ? steepMask : null, n);
}
function emitSpanSlots(slots, span, piece, isCliff, checkBldg, terrain, bldgGrid, roadGrid, roadPad, carParks, parkedCars, poleClearGrid, lotExcl) {
  const pSubs = poleClearGrid?.size ? clipSegmentFromPoles(span[0], span[1], span[2], span[3], span[4], span[5], poleClearGrid, cellKey, POLE_FENCE_PAD) : [span];
  for (let i = 0; i < pSubs.length; i++) {
    const p = pSubs[i], lSubs = lotExcl ? clipSegmentByLotExclusions(p[0], p[1], p[2], p[3], p[4], p[5], lotExcl) : [p];
    for (let j = 0; j < lSubs.length; j++) emitSingleSpan(slots, lSubs[j], piece, isCliff, checkBldg, terrain, bldgGrid, roadGrid, roadPad, carParks, parkedCars, poleClearGrid);
  }
}
function collectBucketSlots(runs, isCliff, checkBldg, terrain, bldgGrid, roadGrid, roadPad, carParks, parkedCars, poleClearGrid, lotExcl) {
  const slots = [];
  for (const run of runs) {
    const pts = run.pts, piece = Math.max(0.8, Number(run.piece) || 3.0);
    for (let i = 3; i < pts.length; i += 3) {
      const ax = pts[i - 3], ay = pts[i - 2], az = pts[i - 1], bx = pts[i], by = pts[i + 1], bz = pts[i + 2];
      if (Math.hypot(bx - ax, bz - az) < 0.25) continue;
      const spans = roadGrid ? clipSegmentFromRoad(ax, ay, az, bx, by, bz, roadGrid, roadPad, isNearRoad) : [[ax, ay, az, bx, by, bz]];
      for (let s = 0; s < spans.length; s++) emitSpanSlots(slots, spans[s], piece, isCliff, checkBldg, terrain, bldgGrid, roadGrid, roadPad, carParks, parkedCars, poleClearGrid, lotExcl);
    }
  }
  return slots;
}
function bucketItems(items, bldgGrid, roadGrid, parkedCars, terrain, lotReg) {
  for (const it of (items || [])) {
    if (!Number.isFinite(it.x) || !Number.isFinite(it.z)) continue;
    if (!isParkedCar(it, CATEGORY_MAP[it.c] || 'street') || (shouldRejectItem(it) && isInsideBuilding(bldgGrid, it.x, it.z))) continue;
    parkedCars.push({ x: it.x, z: it.z, yaw: (Number(it.yaw) || 0) * Math.PI / 180 });
  }
  const carParks = buildCarParkBoxes(parkedCars), buckets = new Map();
  const { corridors, bounds: cpBounds, entryStairs } = extractLotExclusions(lotReg);
  const poleCtx = { roadGrid, bldgGrid, carParks, parkedCars, corridors, cpBounds, entryStairs, terrain, hAt, cellKey, cellSize: BLDG_CELL, isNearRoad, isInsideBuilding, isNearParkedCar };
  for (const it of (items || [])) {
    if (!Number.isFinite(it.x) || !Number.isFinite(it.z) || (shouldRejectItem(it) && isInsideBuilding(bldgGrid, it.x, it.z))) continue;
    const cat = CATEGORY_MAP[it.c] || 'street', isCar = isParkedCar(it, cat), isPole = !isCar && isPoleOrLamp(it), isVeg = !isCar && !isPole && isVegItem(it);
    let entry = it;
    if (isPole) {
      const placed = resolvePolePlacement(it.x, it.z, poleCtx); if (!placed) continue;
      entry = { ...it, x: placed.x, z: placed.z, ox: it.x, oz: it.z, isPole: true, isUtilPole: isUtilityPole(it), isVeg: false, roadPad: POLE_ROAD_PAD };
    } else if (isVeg) {
      const placed = resolveVegPlacement(it.x, it.z, poleCtx); if (!placed) continue;
      if (shouldRejectCarParkItem({ ...it, x: placed.x, z: placed.z }, carParks, parkedCars)) continue;
      entry = { ...it, x: placed.x, z: placed.z, ox: it.x, oz: it.z, isPole: false, isVeg: true, roadPad: TREE_ROAD_PAD };
      const tr = resolveTreePrefabAndScale(entry, bldgGrid, cellKey, BLDG_CELL); if (tr) entry = { ...entry, ...tr };
    } else if (!isCar && (isNearRoad(roadGrid, it.x, it.z, roadPadForItem(it)) || shouldRejectCarParkItem(it, carParks, parkedCars) || inEntryStairCorridor(entryStairs, it.x, it.z, 0.25))) continue;
    else if (!isCar) entry = { ...it, ox: it.x, oz: it.z, isPole: false, isVeg: false, roadPad: roadPadForItem(it) };
    const pref = isCar ? pickParkedCarPrefab(it) : entry.p, key = cat + '|' + pref + (isCar ? '|car' : '');
    let list = buckets.get(key);
    if (!list) { list = { cat, prefab: pref, isCar, entries: [] }; buckets.set(key, list); }
    list.entries.push(entry);
  }
  return { buckets, carParks };
}
function bucketPolylines(polylines) {
  const buckets = new Map(), powerlineRuns = [];
  for (const pl of (polylines || [])) {
    const pts = pl.pts || []; if (pts.length < 6) continue;
    const plPref = String(pl.p || '').toLowerCase();
    if (plPref === 'powerline' || (pl.c === 'power' && /wire|line|cable/.test(plPref))) { powerlineRuns.push(pts); continue; }
    const cat = CATEGORY_MAP[pl.c] || 'fences', key = cat + '|' + pl.p;
    let list = buckets.get(key);
    if (!list) { list = { cat, prefab: pl.p, runs: [] }; buckets.set(key, list); }
    list.runs.push(pl);
  }
  return { buckets, powerlineRuns };
}

export function createWorldDressingManager(THREE, worldGroup, camera, controls) {
  const rootGroup = new THREE.Group(); rootGroup.name = 'baseline-world-dressing'; worldGroup.add(rootGroup);
  const catGroups = { trees: new THREE.Group(), street: new THREE.Group(), fences: new THREE.Group(), cliffs: new THREE.Group() };
  for (const [k, g] of Object.entries(catGroups)) { g.name = 'dress-' + k; rootGroup.add(g); }
  const sharedMat = new THREE.MeshLambertMaterial({ vertexColors: true });
  const wireMat = new THREE.LineBasicMaterial({ color: 0x22262e, transparent: true, opacity: 0.72 });
  const gltfLoader = new GLTFLoader(), edgeCatalog = new Map(), geoCache = new Map(), pendingLoad = [];
  let inFlightGlb = 0, catalogPromise = null, seedId = '', loadGen = 0, fetchSeq = 0, lastFetchX = 1e9, lastFetchZ = 1e9, pendingFetchX = 1e9, pendingFetchZ = 1e9, lastCheckMs = 0, fetching = false, lastPayload = null, inRebuild = false;
  let groundTerrain = null, bldgGrid = new Map(), roadGrid = new Map(), roadSegCount = 0, hasGroupRoads = false, lastRoadVer = 0, lastLotRebuildVer = 0, parkedCars = [], itemMeshes = [], polyMeshes = [], rawCarParks = [], powerlineRuns = [], wireLine = null;
  const activeStats = { items: 0, polylines: 0, edgeKits: 0 }, layerVis = { trees: true, street: true, fences: true, cliffs: true };
  const m4 = new THREE.Matrix4(), posV = new THREE.Vector3(), quat = new THREE.Quaternion(), sclV = new THREE.Vector3(), euler = new THREE.Euler(0, 0, 0, 'YXZ'), Y_UP = new THREE.Vector3(0, 1, 0);

  function syncWindowRoads() {
    const src = typeof window !== 'undefined' ? window.__zomberaRoadSegs : null;
    if (!src?.segs?.length) return false;
    const st = Math.max(5, Number(src.stride) || 5), cnt = Math.floor(src.segs.length / st), ver = Number(src.version) || 1;
    if (cnt <= 0 || (src.seedId && seedId && src.seedId !== seedId)) return false;
    if (roadGrid.size && (ver === lastRoadVer || cnt < roadSegCount || (hasGroupRoads && cnt <= roadSegCount))) return false;
    roadGrid = buildRoadGrid(src.segs, st, true); roadSegCount = cnt; lastRoadVer = ver;
    return roadGrid.size > 0;
  }
  function ensureEdgeCatalog() {
    if (catalogPromise) return catalogPromise;
    catalogPromise = fetch('/api/world/edge-kit/index').then(r => (r.ok ? r.json() : null)).then(j => {
      edgeCatalog.clear(); if (j?.ok && Array.isArray(j.models)) for (const m of j.models) if (m?.name && m.url) edgeCatalog.set(m.name, m);
      return edgeCatalog.size;
    }).catch(() => 0);
    return catalogPromise;
  }
  function clearRendered() {
    for (const g of Object.values(catGroups)) while (g.children.length) {
      const ch = g.children[0]; g.remove(ch);
      if (ch.isInstancedMesh && ch.dispose) ch.dispose(); else if (ch.geometry && ch.isLineSegments) ch.geometry.dispose();
    }
    activeStats.items = 0; activeStats.polylines = 0; parkedCars = []; itemMeshes = []; polyMeshes = []; rawCarParks = []; powerlineRuns = []; wireLine = null;
  }
  const clearSeedState = () => { loadGen++; fetchSeq++; seedId = ''; lastFetchX = 1e9; lastFetchZ = 1e9; pendingFetchX = 1e9; pendingFetchZ = 1e9; fetching = false; lastPayload = null; lastLotRebuildVer = 0; clearRendered(); };
  const disposeSeed = () => { clearSeedState(); groundTerrain = null; bldgGrid = new Map(); roadGrid = new Map(); roadSegCount = 0; hasGroupRoads = false; lastRoadVer = 0; if (typeof window !== 'undefined') window.__zomberaRoadSegs = null; };
  function setGroundContext(terrain, buildingsRaw, buildingStride, roadSegs) {
    groundTerrain = terrain || null; const bSt = Number(buildingStride) || 0, rCnt = roadSegs !== undefined ? Math.floor((roadSegs?.length || 0) / 5) : 0;
    if (rCnt > 0 && (!hasGroupRoads || rCnt >= roadSegCount)) { roadGrid = buildRoadGrid(roadSegs, 5, false, seedId); roadSegCount = rCnt; lastRoadVer = (typeof window !== 'undefined' && window.__zomberaRoadSegs?.version) || lastRoadVer; }
    if (buildingsRaw && groundTerrain && roadGrid.size && bSt >= 8) gradeResidentialBuildingsInPlace(buildingsRaw, bSt, Math.floor(buildingsRaw.length / bSt), groundTerrain, hAt, roadGrid, cellKey, BLDG_CELL);
    bldgGrid = buildFootprintGrid(buildingsRaw, bSt); if (typeof window !== 'undefined') window.__zomberaHitsBldg = (x, z, pad = 0.8) => isInsideBuilding(bldgGrid, x, z, pad);
    if (lastPayload) rebuildFromPayload(lastPayload);
  }
  const setRoadGroup = roadsGroup => { const segs = extractRoadSegs(roadsGroup), cnt = Math.floor(segs.length / 5); if (!cnt) return; roadGrid = buildRoadGrid(segs, 5, false, seedId); roadSegCount = cnt; hasGroupRoads = true; lastRoadVer = (typeof window !== 'undefined' && window.__zomberaRoadSegs?.version) || lastRoadVer; if (lastPayload) rebuildFromPayload(lastPayload); };
  const attachSeed = newSeedId => { clearSeedState(); seedId = newSeedId || 'seed-1'; if (typeof window !== 'undefined' && window.__zomberaRoadSegs && !window.__zomberaRoadSegs.seedId) window.__zomberaRoadSegs.seedId = seedId; ensureEdgeCatalog().then(() => update(performance.now(), true)); };
  function requestEdgeGeo(prefab) {
    if (geoCache.has(prefab)) return geoCache.get(prefab);
    const meta = edgeCatalog.get(prefab), geo = makeDressingGeo(THREE, prefab);
    if (!meta) { const rec = { state: 'ready', geo, placeScale: 1, isCliff: false, zSpan: 1 }; geoCache.set(prefab, rec); return rec; }
    const rec = { state: 'loading', geo, placeScale: Number(meta.placeScale) || 1, isCliff: meta.kit === 'cliff', zSpan: 1, zMin: -0.5 };
    geoCache.set(prefab, rec); pendingLoad.push({ prefab, meta, rec }); pumpGlbQueue(); return rec;
  }
  const disposeGltfScene = scene => scene.traverse(n => { if (!n.isMesh) return; n.geometry?.dispose?.(); if (n.material) (Array.isArray(n.material) ? n.material : [n.material]).forEach(m => m?.dispose?.()); });
  function pumpGlbQueue() {
    while (inFlightGlb < MAX_CONCURRENT && pendingLoad.length) {
      const job = pendingLoad.shift(); inFlightGlb++;
      gltfLoader.loadAsync(job.meta.url).then(gltf => {
        const merged = mergeGltfToGeometry(THREE, gltf.scene); disposeGltfScene(gltf.scene); if (!merged) return;
        job.rec.geo?.dispose?.(); merged.computeBoundingBox(); const bb = merged.boundingBox;
        job.rec.geo = merged; job.rec.zMin = bb ? bb.min.z : -0.5; job.rec.zSpan = bb ? Math.max(0.2, bb.max.z - bb.min.z) : 1;
        job.rec.state = 'ready'; activeStats.edgeKits++;
      }).catch(() => { job.rec.state = 'ready'; }).finally(() => { inFlightGlb--; pumpGlbQueue(); if (pendingLoad.length === 0 && inFlightGlb === 0 && lastPayload) rebuildFromPayload(lastPayload); });
    }
  }
  const composeItem = (mesh, idx, x, y, z, yawRad, sx, sy, sz) => { posV.set(x, y, z); quat.setFromAxisAngle(Y_UP, yawRad); sclV.set(sx, sy, sz); mesh.setMatrixAt(idx, m4.compose(posV, quat, sclV)); };
  const hideInst = (mesh, idx, x, y, z) => { posV.set(x, y, z); quat.identity(); sclV.set(0, 0, 0); mesh.setMatrixAt(idx, m4.compose(posV, quat, sclV)); };
  function composePoly(mesh, idx, s, rec) {
    posV.set(s.x, s.y, s.z);
    if (rec.isCliff) { quat.setFromAxisAngle(Y_UP, s.yaw + Math.PI * 0.5); sclV.set(rec.ps, rec.ps, rec.ps); }
    else { euler.set(-s.pitch, s.yaw, 0, 'YXZ'); quat.setFromEuler(euler); sclV.set(rec.ps, rec.ps, rec.ps * Math.max(0.2, (s.step / Math.cos(s.pitch)) / Math.max(0.4, rec.zSpan * rec.ps))); }
    mesh.setMatrixAt(idx, m4.compose(posV, quat, sclV));
  }
  function buildSurvivingPoleGrid() {
    const poles = [];
    for (const rec of itemMeshes) {
      if (rec.isCar) continue;
      for (let i = 0; i < rec.items.length; i++) { const it = rec.items[i]; if (it.isPole && !it.hidden) poles.push({ x: it.x, z: it.z }); }
    }
    return buildPoleClearanceGrid(poles, cellKey);
  }

  function applyCarSnapping(corridors, stalls, bounds, reg) {
    applyParkedCarSnapping({ itemMeshes, corridors, stalls, bounds, reg, roadGrid, bldgGrid, isNearRoad, isInsideBuilding, detHash, mixHash, hideInst, composeItem });
  }

  function rebuildWires(corridors, bounds) {
    if (wireLine) { catGroups.fences.remove(wireLine); wireLine.geometry?.dispose?.(); wireLine = null; }
    if (!powerlineRuns.length) return;
    const poles = [];
    for (const rec of itemMeshes) {
      if (rec.isCar) continue;
      for (let i = 0; i < rec.items.length; i++) {
        const it = rec.items[i];
        if (!it.isUtilPole || it.hidden || inDrivewayCorridor(corridors, it.x, it.z, POLE_CORRIDOR_PAD) || findCarParkBound(bounds, it.x, it.z, 0.35) || (roadGrid.size && isNearRoad(roadGrid, it.x, it.z, POLE_ROAD_PAD))) continue;
        poles.push({ id: poles.length, x: it.x, y: it.y, z: it.z, ox: it.ox, oz: it.oz });
      }
    }
    if (poles.length < 2) return;
    const poleGrid = buildPoleGrid(poles, cellKey), wireVerts = [], seenSpans = new Set();
    for (let i = 0; i < powerlineRuns.length; i++) appendWireVerts(wireVerts, powerlineRuns[i], groundTerrain, hAt, poleGrid, cellKey, seenSpans, bldgGrid, BLDG_CELL);
    if (wireVerts.length < 6) return;
    const geo = new THREE.BufferGeometry(); geo.setAttribute('position', new THREE.Float32BufferAttribute(wireVerts, 3));
    wireLine = new THREE.LineSegments(geo, wireMat); catGroups.fences.add(wireLine);
  }

  function applyItemLotRule(rec, i, it, corridors, bounds, poleCtx) {
    if (it.isPole) {
      const placed = resolvePolePlacement(it.ox, it.oz, poleCtx);
      if (!placed || (roadGrid.size && isNearRoad(roadGrid, placed.x, placed.z, POLE_ROAD_PAD))) { it.hidden = true; hideInst(rec.mesh, i, it.x, it.y, it.z); return; }
      it.x = placed.x; it.z = placed.z; it.y = resolveItemY(groundTerrain, it); it.hidden = false;
      composeItem(rec.mesh, i, it.x, it.y, it.z, it.yawRad, it.sx * rec.ps, it.sy * rec.ps, it.sz * rec.ps);
      return;
    }
    if (it.isVeg && roadGrid.size && isNearRoad(roadGrid, it.x, it.z, TREE_ROAD_PAD)) {
      const placed = resolveVegPlacement(it.ox, it.oz, poleCtx);
      if (!placed) { it.hidden = true; hideInst(rec.mesh, i, it.x, it.y, it.z); return; }
      it.x = placed.x; it.z = placed.z; it.y = resolveItemY(groundTerrain, it);
    }
    const blocked = inDrivewayCorridor(corridors, it.x, it.z, 0) || findCarParkBound(bounds, it.x, it.z, 0.35) || inEntryStairCorridor(poleCtx.entryStairs, it.x, it.z, 0.25) || (roadGrid.size && isNearRoad(roadGrid, it.x, it.z, it.roadPad));
    it.hidden = Boolean(blocked);
    if (blocked) hideInst(rec.mesh, i, it.x, it.y, it.z);
    else composeItem(rec.mesh, i, it.x, it.y, it.z, it.yawRad, it.sx * rec.ps, it.sy * rec.ps, it.sz * rec.ps);
  }

  const getFocusXZ = () => (controls?.target && camera?.position) ? { fx: controls.target.x * 0.78 + camera.position.x * 0.22, fz: controls.target.z * 0.78 + camera.position.z * 0.22 } : null;
  function triggerFetch(fx, fz) {
    if (!seedId) return;
    const myGen = loadGen, mySeq = ++fetchSeq;
    fetching = true; lastFetchX = fx; lastFetchZ = fz; pendingFetchX = fx; pendingFetchZ = fz;
    fetch('/api/world/viewer/' + encodeURIComponent(seedId) + '/dressing?cx=' + fx.toFixed(1) + '&cz=' + fz.toFixed(1) + '&r=480')
      .then(r => (r.ok ? r.json() : null)).then(data => { if (myGen === loadGen && mySeq === fetchSeq && data && data.ok) { lastPayload = data; rebuildFromPayload(data); } })
      .catch(() => { }).finally(() => { if (mySeq === fetchSeq) fetching = false; });
  }
  function applyLotRegistry(regArg) {
    const foc = getFocusXZ();
    if (!inRebuild && seedId && foc && Math.hypot(foc.fx - lastFetchX, foc.fz - lastFetchZ) >= FETCH_MOVE_M) { triggerFetch(foc.fx, foc.fz); return; }
    if (syncWindowRoads() && lastPayload && !inRebuild) { rebuildFromPayload(lastPayload); return; }
    const reg = regArg || (typeof window !== 'undefined' ? window.__zomberaLotRegistry : null);
    const { corridors, bounds, entryStairs, active: lotExcl } = extractLotExclusions(reg), stalls = Array.isArray(reg?.parkingStalls) ? reg.parkingStalls : [];
    if (!inRebuild && lastPayload && reg?.version && reg.version !== lastLotRebuildVer && lotExcl) { lastLotRebuildVer = reg.version; rebuildFromPayload(lastPayload); return; }
    const poleCtx = { roadGrid, bldgGrid, carParks: rawCarParks, parkedCars, corridors, cpBounds: bounds, entryStairs, terrain: groundTerrain, hAt, cellKey, cellSize: BLDG_CELL, isNearRoad, isInsideBuilding, isNearParkedCar };
    for (const rec of itemMeshes) {
      if (rec.isCar) continue;
      for (let i = 0; i < rec.items.length; i++) applyItemLotRule(rec, i, rec.items[i], corridors, bounds, poleCtx);
      rec.mesh.instanceMatrix.needsUpdate = true;
    }
    const poleClearGrid = buildSurvivingPoleGrid();
    applyPolyLotSlots(polyMeshes, { roadGrid, isNearRoad, lotExcl, corridors, bounds, entryStairs, poleClearGrid, cellKey, terrain: groundTerrain, hAt, evalFenceSlot, trimFenceSlotFromPoles, inDrivewayCorridor, findCarParkBound, hideInst, composePoly, embed: FENCE_EMBED, polePad: POLE_FENCE_PAD });
    const nonPlanterStairs = entryStairs.filter(e => !e?.isPlanter), planterStairs = entryStairs.filter(e => e?.isPlanter);
    pruneDanglingFenceSlots(polyMeshes, { isInsideBuilding: (x, z, p) => isInsideBuilding(bldgGrid, x, z, p), isNearRoad: (x, z, p) => roadGrid.size > 0 && isNearRoad(roadGrid, x, z, p), inDriveway: (x, z) => inDrivewayCorridor(corridors, x, z, 0.8), inEntryStair: (x, z) => inEntryStairCorridor(nonPlanterStairs, x, z, 0.35), inPlanter: (x, z) => inEntryStairCorridor(planterStairs, x, z, 0.75), isFrontGate: (x, z) => isFrontYardGate(bldgGrid, roadGrid, x, z), yardFenceZones: reg?.yardFenceZones, hideInst, composePoly });
    rebuildWires(corridors, bounds);
    if (reg) applyCarSnapping(corridors, stalls, bounds, reg);
  }
  function buildItemGroup(itemBuckets) {
    let totItems = 0;
    for (const b of itemBuckets.values()) {
      const rec = requestEdgeGeo(b.prefab), ps = rec.placeScale || 1, yawOff = b.isCar ? carYawOffset(rec.geo) : 0;
      const mesh = new THREE.InstancedMesh(rec.geo, sharedMat, b.entries.length);
      mesh.frustumCulled = false; mesh.castShadow = true; mesh.receiveShadow = true;
      const items = new Array(b.entries.length);
      for (let i = 0; i < b.entries.length; i++) {
        const it = b.entries[i], y = resolveItemY(groundTerrain, it), yawRad = (it.yaw || 0) * Math.PI / 180;
        const sx = it.sx || 1, sy = it.sy || 1, sz = it.sz || 1;
        items[i] = { x: it.x, y, z: it.z, ox: it.ox ?? it.x, oz: it.oz ?? it.z, c: it.c, p: it.p, isPole: Boolean(it.isPole), isUtilPole: Boolean(it.isUtilPole), isVeg: Boolean(it.isVeg), roadPad: it.roadPad ?? 0.7, hidden: false, yawRad, sx, sy, sz };
        if (b.isCar && !isInitialParkedCarClear(it, MOTO_RE.test(String(b.prefab || '')), rawCarParks, roadGrid, bldgGrid, isInsideCarPark, isNearRoad, isInsideBuilding)) hideInst(mesh, i, it.x, y, it.z);
        else composeItem(mesh, i, it.x, y, it.z, yawRad, sx * ps, sy * ps, sz * ps);
      }
      mesh.instanceMatrix.needsUpdate = true; catGroups[b.cat].add(mesh);
      itemMeshes.push({ mesh, cat: b.cat, prefab: b.prefab, isCar: b.isCar, ps, yawOff, items });
      totItems += b.entries.length;
    }
    return totItems;
  }
  function buildPolyGroup(polyBuckets, carParks, poleClearGrid, lotExcl) {
    let totSegs = 0;
    for (const b of polyBuckets.values()) {
      const rec = requestEdgeGeo(b.prefab), isCliff = rec.isCliff || b.cat === 'cliffs', isFence = isFencePoly(b.cat, b.prefab, isCliff);
      const checkRoad = shouldCheckRoadPoly(b.cat, b.prefab, isCliff), pStr = String(b.prefab || '');
      const roadPad = POLE_LAMP_RE.test(pStr) ? 3.2 : (b.cat === 'trees' || VEG_RE.test(pStr) ? TREE_ROAD_PAD : FENCE_ROAD_PAD);
      const slots = collectBucketSlots(b.runs, isCliff, shouldCheckBldgPoly(b.cat, b.prefab, isCliff), groundTerrain, bldgGrid, checkRoad ? roadGrid : null, roadPad, checkRoad ? carParks : null, parkedCars, isFence ? poleClearGrid : null, isFence ? lotExcl : null);
      if (!slots.length) continue;
      const mesh = new THREE.InstancedMesh(rec.geo, sharedMat, slots.length);
      mesh.frustumCulled = false; mesh.castShadow = true; mesh.receiveShadow = true;
      const polyRec = { mesh, prefab: b.prefab, isCliff, isFence, ps: rec.placeScale || 1, zSpan: rec.zSpan, roadPad: checkRoad ? roadPad : 0, slots };
      for (let i = 0; i < slots.length; i++) composePoly(mesh, i, slots[i], polyRec);
      mesh.instanceMatrix.needsUpdate = true; catGroups[b.cat].add(mesh); polyMeshes.push(polyRec); totSegs += slots.length;
    }
    return totSegs;
  }
  function rebuildFromPayload(data) {
    clearRendered(); if (!data) return;
    inRebuild = true;
    try {
      syncWindowRoads(); const lotReg = typeof window !== 'undefined' ? window.__zomberaLotRegistry : null;
      if (lotReg?.version) lastLotRebuildVer = lotReg.version;
      const { buckets: itemBuckets, carParks } = bucketItems(data.items, bldgGrid, roadGrid, parkedCars, groundTerrain, lotReg);
      rawCarParks = carParks; const { buckets: polyBuckets, powerlineRuns: runs } = bucketPolylines(data.polylines);
      powerlineRuns = runs; activeStats.items = buildItemGroup(itemBuckets);
      activeStats.polylines = buildPolyGroup(polyBuckets, carParks, buildSurvivingPoleGrid(), extractLotExclusions(lotReg).active);
      applyLotRegistry(lotReg);
    } finally { inRebuild = false; }
  }
  if (typeof window !== 'undefined') {
    const list = (window.__zomberaLotListeners = Array.isArray(window.__zomberaLotListeners) ? window.__zomberaLotListeners : []);
    for (let i = list.length - 1; i >= 0; i--) if (list[i]?._zomberaOwner === 'world-dressing') list.splice(i, 1);
    const onLots = reg => applyLotRegistry(reg); onLots._zomberaOwner = 'world-dressing'; list.push(onLots);
  }
  function update(now, force) {
    if (syncWindowRoads() && lastPayload) rebuildFromPayload(lastPayload);
    const foc = seedId ? getFocusXZ() : null; if (!foc) return;
    const moved = Math.hypot(foc.fx - lastFetchX, foc.fz - lastFetchZ);
    if (!force && moved < FETCH_MOVE_M && now - lastCheckMs < CHECK_MS) return;
    lastCheckMs = now;
    if ((!force && moved < FETCH_MOVE_M) || (fetching && Math.hypot(foc.fx - pendingFetchX, foc.fz - pendingFetchZ) < FETCH_MOVE_M)) return;
    triggerFetch(foc.fx, foc.fz);
  }
  const setCategoryVisible = (cat, vis) => { if (!catGroups[cat]) return; layerVis[cat] = Boolean(vis); catGroups[cat].visible = layerVis[cat]; };
  return { rootGroup, attachSeed, disposeSeed, setGroundContext, setRoadGroup, update, setCategoryVisible, getParkedCars: () => parkedCars, getStats: () => ({ ...activeStats }) };
}
