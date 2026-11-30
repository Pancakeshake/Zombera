/* unity-realistic-lots-parallel.js - Off-street parking circulation guard: converts shallow
   road-fronting parking rows (<5.8m reversing aisle to moving lane) into curbside parallel
   bays behind a >=1.25m raised concrete/planted road-separator curb strip with curb cuts. */
import {
  clamp, toW, pushLocalBox, sampleGridY, sampleSafeY, pushGridStripe, nearestRoad, pointHitsRoad, hitsAnyBuilding
} from './unity-realistic-lots-details.js';
import { clipEdgeByThroats } from './unity-realistic-lots-access.js';
import { pointInObb, makeLocalObb } from './unity-realistic-lots-union.js';
import { planRowAdaLayout } from './unity-realistic-lots-ada.js';
import { emitAisleArrows } from './unity-realistic-lots-passages.js';

const normYaw = a => Math.atan2(Math.sin(a), Math.cos(a));

export const MIN_OFFSTREET_AISLE_M = 5.8;
export const ROAD_BUFFER_STRIP_W = 1.25;
export const PARALLEL_BAY_DEPTH = 2.55;
export const MIN_PARALLEL_BAY_LEN = 5.35;
export const MAX_PARALLEL_BAY_LEN = 6.35;

function probeStationRoadHit(prep, lx, zStart, dirZ, nearSegs, allBounds, maxDist, buildings) {
  const { cx, cz, cY, sY, lotId } = prep;
  for (let dist = 0; dist <= maxDist + 0.01; dist += 0.45) {
    const [wx, wz] = toW(cx, cz, cY, sY, lx, zStart + dirZ * dist);
    if (buildings && hitsAnyBuilding(buildings, -1, wx, wz, 0.20)) return null;
    for (let i = 0; allBounds && i < allBounds.length; i++) {
      const b = allBounds[i];
      if (b && b.lotId !== lotId && pointInObb(b, wx, wz, 0.15)) return null;
    }
    if (pointHitsRoad(nearSegs, wx, wz, 0.65)) return dist;
  }
  return null;
}

function probeStationBuildingHit(prep, lx, zStart, dirZ, buildings, maxDist) {
  if (!buildings || !buildings.length) return null;
  const { cx, cz, cY, sY } = prep;
  for (let dist = 0.25; dist <= maxDist + 0.01; dist += 0.50) {
    const [wx, wz] = toW(cx, cz, cY, sY, lx, zStart + dirZ * dist);
    if (hitsAnyBuilding(buildings, -1, wx, wz, 0.25)) return dist;
  }
  return null;
}

export function doesRowBackIntoRoad(prep, sz0, sz1, backAtZ1, nearSegs, allBounds, buildings = null) {
  if (!prep || !nearSegs || !nearSegs.length) return null;
  const hw = prep.w * 0.5, hd = prep.d * 0.5;
  const outZ = backAtZ1 ? -1 : 1;
  const zMouth = backAtZ1 ? sz0 : sz1;
  const zBack = backAtZ1 ? sz1 : sz0;
  const probes = [-hw * 0.72, -hw * 0.36, 0, hw * 0.36, hw * 0.72];
  const internalAisle = Math.max(0, outZ * hd - zMouth * outZ);
  if (internalAisle < MIN_OFFSTREET_AISLE_M) {
    let minDist = Infinity;
    for (let i = 0; i < probes.length; i++) {
      const hit = probeStationRoadHit(prep, probes[i], zMouth, outZ, nearSegs, allBounds, 6.85, buildings);
      if (hit !== null) minDist = Math.min(minDist, hit);
    }
    if (minDist < 6.85) return { backsIntoRoad: true, roadSide: outZ, minDist };
  }
  // Check wall-trapped perimeter rows (building blocks reversing <5.8m while road sits behind row).
  let bldgTrap = false;
  for (let i = 0; buildings && i < probes.length; i++) {
    if (probeStationBuildingHit(prep, probes[i], zMouth, outZ, buildings, MIN_OFFSTREET_AISLE_M) !== null) {
      bldgTrap = true; break;
    }
  }
  if (prep.d < 11.5 || bldgTrap) {
    const altSide = -outZ;
    const altEdge = bldgTrap ? zBack : altSide * hd;
    const maxD = bldgTrap ? 4.8 : 4.5;
    for (let i = 0; i < probes.length; i++) {
      const hit = probeStationRoadHit(prep, probes[i], altEdge, altSide, nearSegs, allBounds, maxD, buildings);
      if (hit !== null) return { backsIntoRoad: true, roadSide: altSide, minDist: hit };
    }
  }
  return null;
}

export function planParallelCurbsideRow(prep, roadSide, allPreCorridors, isCommercial = false, isMultiRowBand = false, buildings = null, nearSegs = null) {
  const { cx, cz, cY, sY, w, d, yaw, plans } = prep;
  const hd = d * 0.5, sepW = ROAD_BUFFER_STRIP_W;
  const sepZ0 = roadSide > 0 ? (hd - sepW) : -hd;
  const sepZ1 = roadSide > 0 ? hd : (-hd + sepW);
  const edgePad = isCommercial ? 0.50 : 0.42;
  const sz0 = isMultiRowBand
    ? (roadSide > 0 ? (sepZ0 - 0.35 - PARALLEL_BAY_DEPTH) : (sepZ1 + 0.35))
    : (roadSide > 0 ? (-hd + edgePad) : (hd - edgePad - PARALLEL_BAY_DEPTH));
  const sz1 = sz0 + PARALLEL_BAY_DEPTH;
  const bypass0 = isMultiRowBand ? (roadSide > 0 ? sz0 - 3.2 : sz1) : (roadSide > 0 ? sz1 : sepZ1);
  const bypass1 = isMultiRowBand ? (roadSide > 0 ? sz0 : sz1 + 3.2) : (roadSide > 0 ? sepZ0 : sz0);
  const aisleZ = (bypass0 + bypass1) * 0.5;
  const usableW = Math.max(0, w - 1.1);
  const nStalls = clamp(Math.floor(usableW / MIN_PARALLEL_BAY_LEN), 1, 10);
  const bayLen = clamp(usableW / nStalls, MIN_PARALLEL_BAY_LEN, MAX_PARALLEL_BAY_LEN);
  const x0 = -nStalls * bayLen * 0.5, zm = (sz0 + sz1) * 0.5;
  const kept = [];
  for (let i = 0; i < nStalls; i++) {
    const sx = x0 + (i + 0.5) * bayLen;
    let blocked = false;
    for (let t = 0; plans && t < plans.length; t++) {
      const th = plans[t];
      if (!th || th.sideKey === roadSide) continue;
      if (th.sideKey === -roadSide && Math.abs(sx - th.lx) < (th.throatHalfW || 2.6) + bayLen * 0.45) { blocked = true; break; }
      if ((th.sideKey === 2 || th.sideKey === -2) && Math.abs(sx - th.lx) < bayLen * 0.5 + 1.2 && Math.abs(zm - th.lz) < (th.throatHalfW || 2.6) + 0.6) { blocked = true; break; }
    }
    if (!blocked && (buildings || nearSegs)) {
      for (const ox of [-bayLen * 0.36, 0, bayLen * 0.36]) {
        const wp = toW(cx, cz, cY, sY, sx + ox, zm);
        if ((buildings && hitsAnyBuilding(buildings, -1, wp[0], wp[1], 0.35)) || (nearSegs && pointHitsRoad(nearSegs, wp[0], wp[1], 0.85))) { blocked = true; break; }
      }
    }
    if (!blocked) kept.push({ i, sx });
  }
  if (kept.length === 0 && nStalls >= 1 && !buildings) {
    for (let i = 0; i < nStalls; i++) kept.push({ i, sx: x0 + (i + 0.5) * bayLen });
  }
  const ada = planRowAdaLayout([], 0, 0);
  const stallYaw = normYaw(yaw + Math.PI * 0.5);
  return {
    isParallel: true, roadSide, sepZ0, sepZ1, aisleZ, isMultiRowBand,
    nStalls, x0, stallW: bayLen, bayLen, bayDepth: PARALLEL_BAY_DEPTH,
    sz0, sz1, backAtZ1: roadSide < 0, rowYaw: stallYaw, stallYaw,
    maxAda: 0, kept, ada
  };
}

function emitSeparatorCurbIsland(buckets, prep, g, x0, x1, z0, z1, nearSegs = null, buildings = null, roadSampler = null) {
  const { cx, cz, cY, sY, w, d } = prep;
  const len = x1 - x0, wid = z1 - z0;
  if (len < 1.1 || wid < 0.7) return;
  const slices = clamp(Math.ceil(len / 2.2), 1, 8);
  const onRoadOrSw = (wx, wz, pad) => (nearSegs && pointHitsRoad(nearSegs, wx, wz, pad)) || (roadSampler && (Number.isFinite(roadSampler.sampleSidewalkY?.(wx, wz)) || Number.isFinite(roadSampler.sampleDeckY?.(wx, wz))));
  for (let i = 0; i < slices; i++) {
    const sx0 = x0 + (len * i) / slices, sx1 = x0 + (len * (i + 1)) / slices;
    const xm = (sx0 + sx1) * 0.5, zm = (z0 + z1) * 0.5;
    const wp = toW(cx, cz, cY, sY, xm, zm);
    if (onRoadOrSw(wp[0], wp[1], 0.05) || (buildings && hitsAnyBuilding(buildings, -1, wp[0], wp[1], 0.20))) continue;
    const gy = sampleGridY(g, w, d, xm, zm);
    const curbTop = gy + 0.16, bot = gy - 0.22;
    pushLocalBox(buckets.concrete, cx, cz, cY, sY, sx0, sx1, z0, z1, curbTop, bot, 0.74, 0.73, 0.70);
    if (len >= 2.2 && wid >= 1.05) {
      const m0 = i === 0 ? sx0 + 0.28 : sx0, m1 = i === slices - 1 ? sx1 - 0.28 : sx1;
      if (m1 > m0 + 0.25) {
        pushLocalBox(buckets.mulch, cx, cz, cY, sY, m0, m1, z0 + 0.24, z1 - 0.24, curbTop + 0.025, curbTop - 0.04, 0.24, 0.18, 0.13);
      }
    }
  }
  if (len >= 2.6 && wid >= 1.05) {
    const nShrub = clamp(Math.floor((len - 1.2) / 2.2), 1, 5);
    const zm = (z0 + z1) * 0.5;
    for (let k = 0; k < nShrub; k++) {
      const sx = x0 + 0.9 + ((len - 1.8) * (nShrub > 1 ? k / (nShrub - 1) : 0.5));
      const wp = toW(cx, cz, cY, sY, sx, zm);
      if (onRoadOrSw(wp[0], wp[1], 0.15) || (buildings && hitsAnyBuilding(buildings, -1, wp[0], wp[1], 0.25))) continue;
      const gy = sampleGridY(g, w, d, sx, zm) + 0.18;
      const r = 0.26;
      pushLocalBox(buckets.lawn, cx, cz, cY, sY, sx - r, sx + r, zm - r * 0.85, zm + r * 0.85, gy + 0.42, gy - 0.04, 0.22, 0.40, 0.18);
      pushLocalBox(buckets.lawn, cx, cz, cY, sY, sx - r * 0.7, sx + r * 0.7, zm - r * 0.6, zm + r * 0.6, gy + 0.56, gy + 0.36, 0.28, 0.48, 0.22);
    }
  }
}

export function emitParallelCurbsideRowAndBuffer(buckets, prep, g, pPlan, reg, extraCorridors = null, unionCtx = null) {
  const { cx, cz, cY, sY, w, d, lotId, plans } = prep;
  const hw = w * 0.5, { x0, bayLen, sz0, sz1, roadSide, sepZ0, sepZ1, aisleZ, kept, stallYaw } = pPlan;
  const W = [0.92, 0.92, 0.90];
  const zOuter = roadSide > 0 ? sz1 : sz0;
  const zInner = roadSide > 0 ? sz0 : sz1;
  const zm = (sz0 + sz1) * 0.5;
  let stallCount = 0;
  for (let k = 0; k < kept.length; k++) {
    const { i, sx } = kept[k];
    const lx0 = x0 + i * bayLen, lx1 = lx0 + bayLen;
    // Parallel bay outer curb line + end T-ticks (leaving clean entry gap along bypass lane).
    pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, lx0 + 0.12, zOuter, lx1 - 0.12, zOuter, 0.072, 0.038, W);
    pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, lx0, zInner, lx0, zOuter, 0.072, 0.038, W);
    pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, lx1, zInner, lx1, zOuter, 0.072, 0.038, W);
    const wp = toW(cx, cz, cY, sY, sx, zm);
    reg.parkingStalls.push({
      x: wp[0], y: sampleGridY(g, w, d, sx, zm), z: wp[1],
      yaw: stallYaw, len: Math.max(4.6, bayLen - 0.55), wid: Math.max(2.25, PARALLEL_BAY_DEPTH - 0.20),
      isAda: false, isParallel: true, lotId
    });
    stallCount++;
  }
  // Emit >=1.25m raised concrete + planted road-separator curb strip along roadSide edge, clipped at curb cuts.
  const zSepMid = (sepZ0 + sepZ1) * 0.5;
  const pA = toW(cx, cz, cY, sY, -hw + 0.12, zSepMid), pC = toW(cx, cz, cY, sY, hw - 0.12, zSepMid);
  const clipped = clipEdgeByThroats(plans, roadSide > 0 ? 1 : -1, -hw + 0.12, hw - 0.12, [pA[0], 0, pA[1]], [pC[0], 0, pC[1]], extraCorridors, lotId, unionCtx);
  const spans = (Array.isArray(clipped) ? clipped : clipped.spans) || [[-hw + 0.12, hw - 0.12]];
  for (let s = 0; s < spans.length; s++) {
    const [sa, sb] = spans[s];
    if (sb - sa < 1.1) continue;
    emitSeparatorCurbIsland(buckets, prep, g, sa, sb, sepZ0, sepZ1, unionCtx?.nearSegs || null, unionCtx?.buildings || null, unionCtx?.roadSampler || null);
    if (reg?.planterObbs) reg.planterObbs.push(makeLocalObb(cx, cz, cY, sY, sa, sb, sepZ0, sepZ1, 0.25));
  }
  // Directional circulation arrow in the off-street bypass lane between parallel bays and separator curb.
  const bypassW = Math.abs((roadSide > 0 ? sepZ0 - sz1 : sz0 - sepZ1));
  if (bypassW >= 2.2) {
    emitAisleArrows(buckets, cx, cz, cY, sY, g, w, d, aisleZ, plans, {
      isCommercial: true,
      minZ: Math.min(sz1, sepZ0) + 0.45,
      maxZ: Math.max(sz0, sepZ1) - 0.45,
      exclusions: unionCtx?.arrowExclusions || null,
      emittedOut: unionCtx?.emittedArrows || null
    });
  }
  return { stalls: stallCount, adaStalls: 0, sepSpans: spans.length };
}

export function sampleRoadClampedLotY(wx, wz, ty, nearSegs = null, roadSampler = null) {
  const rawY = sampleSafeY(ty, wx, wz) + 0.24;
  if (!roadSampler) return rawY;
  const swY = roadSampler.sampleSidewalkY ? roadSampler.sampleSidewalkY(wx, wz) : NaN;
  const dkY = roadSampler.sampleDeckY ? roadSampler.sampleDeckY(wx, wz) : NaN;
  const r = nearSegs?.length ? nearestRoad(nearSegs, wx, wz, 11.5) : null;
  let roadRefY = NaN, dOut = Infinity;
  if (r) {
    const rdx = r.bx - r.ax, rdz = r.bz - r.az, rLen = Math.max(1e-4, Math.hypot(rdx, rdz));
    let rnx = -rdz / rLen, rnz = rdx / rLen;
    if ((wx - r.x) * rnx + (wz - r.z) * rnz < 0) { rnx = -rnx; rnz = -rnz; }
    const carHw = roadSampler.findEdgeOffset
      ? roadSampler.findEdgeOffset(r.x, r.z, rnx, rnz, rdx / rLen, rdz / rLen, Math.max(2.4, r.hw))
      : Math.max(2.4, r.hw);
    dOut = r.dist - carHw;
    const eSw = roadSampler.sampleSidewalkY ? roadSampler.sampleSidewalkY(r.x + rnx * (carHw + 1.25), r.z + rnz * (carHw + 1.25)) : NaN;
    const eDk = roadSampler.sampleDeckY ? roadSampler.sampleDeckY(r.x + rnx * (carHw - 0.35), r.z + rnz * (carHw - 0.35)) : NaN;
    // Guard against sidewalk outer back-skirt triangles sitting below the carriageway deck!
    roadRefY = (Number.isFinite(eSw) && (!Number.isFinite(eDk) || eSw >= eDk - 0.12)) ? eSw : eDk;
  }
  const directSwValid = Number.isFinite(swY) && (!Number.isFinite(dkY) || swY >= dkY - 0.12) && (!Number.isFinite(roadRefY) || swY >= roadRefY - 0.12);
  if (directSwValid || Number.isFinite(dkY)) {
    const surfY = directSwValid ? swY : dkY;
    return Math.max(surfY + 0.015, Math.min(rawY, surfY + 0.04));
  }
  if (dOut > 5.2 || !Number.isFinite(roadRefY)) return rawY;
  const targetY = Math.max(roadRefY + 0.02, Math.min(rawY, roadRefY + 0.05));
  const t = clamp((dOut - 2.45) / 2.75, 0, 1);
  const u = t * t * (3 - 2 * t);
  return targetY + (rawY - targetY) * u;
}

export function trimCarParkBoundsOffRoad(minX, maxX, minZ, maxZ, ox, oz, cY, sY, nearSegs, buildings) {
  let padX0 = 3.1, padX1 = 3.1, padZ0 = 3.1, padZ1 = 3.1;
  const tr = (lx, lz, rPad = 2.05) => {
    const p = toW(ox, oz, cY, sY, lx, lz);
    return pointHitsRoad(nearSegs, p[0], p[1], rPad) || hitsAnyBuilding(buildings, -1, p[0], p[1], 0.35);
  };
  const mx = (minX + maxX) * 0.5, mz = (minZ + maxZ) * 0.5;
  while (padX0 > 0.6 && (tr(minX - padX0, mz) || tr(minX - padX0, minZ - padZ0 * 0.6) || tr(minX - padX0, maxZ + padZ1 * 0.6))) padX0 -= 0.7;
  while (padX1 > 0.6 && (tr(maxX + padX1, mz) || tr(maxX + padX1, minZ - padZ0 * 0.6) || tr(maxX + padX1, maxZ + padZ1 * 0.6))) padX1 -= 0.7;
  while (padZ0 > 0.6 && (tr(mx, minZ - padZ0) || tr(minX - padX0 * 0.6, minZ - padZ0) || tr(maxX + padX1 * 0.6, minZ - padZ0))) padZ0 -= 0.7;
  while (padZ1 > 0.6 && (tr(mx, maxZ + padZ1) || tr(minX - padX0 * 0.6, maxZ + padZ1) || tr(maxX + padX1 * 0.6, maxZ + padZ1))) padZ1 -= 0.7;
  let x0 = minX - padX0, x1 = maxX + padX1, z0 = minZ - padZ0, z1 = maxZ + padZ1;
  // Pull road-facing edges clear of sidewalk/verge (depth Z first down to 4.2m for roadside pull-out bays, then X midpoints).
  const hitRoadEdge = (lx, lz) => { const p = toW(ox, oz, cY, sY, lx, lz); return pointHitsRoad(nearSegs, p[0], p[1], 2.55); };
  for (let s = 0; s < 12 && (z1 - z0) > 4.2 && (hitRoadEdge((x0 + x1) * 0.5, z0) || hitRoadEdge(x0 + 0.5, z0) || hitRoadEdge(x1 - 0.5, z0)); s++) z0 += 0.45;
  for (let s = 0; s < 12 && (z1 - z0) > 4.2 && (hitRoadEdge((x0 + x1) * 0.5, z1) || hitRoadEdge(x0 + 0.5, z1) || hitRoadEdge(x1 - 0.5, z1)); s++) z1 -= 0.45;
  for (let s = 0; s < 6 && (x1 - x0) > 7.6 && hitRoadEdge(x0, (z0 + z1) * 0.5); s++) x0 += 0.45;
  for (let s = 0; s < 6 && (x1 - x0) > 7.6 && hitRoadEdge(x1, (z0 + z1) * 0.5); s++) x1 -= 0.45;
  return { x0, x1, z0, z1 };
}

export function buildClearPoleCandidates(w, d, perimIslands) {
  const hw = w * 0.5, hd = d * 0.5;
  return [
    ...(perimIslands || []),
    [0, hd + 0.58], [0, -hd - 0.58],
    [-hw - 0.58, 0], [hw + 0.58, 0],
    [-hw + 0.85, hd + 0.58], [hw - 0.85, hd + 0.58],
    [-hw + 0.85, -hd - 0.58], [hw - 0.85, -hd - 0.58]
  ];
}

export function emitPoleSetbackPad(buckets, cx, cz, cY, sY, w, d, g, lx, lz) {
  if (Math.abs(lx) <= w * 0.5 - 0.05 && Math.abs(lz) <= d * 0.5 - 0.05) return;
  const gy = sampleGridY(g, w, d, clamp(lx, -w * 0.5, w * 0.5), clamp(lz, -d * 0.5, d * 0.5));
  pushLocalBox(buckets.concrete, cx, cz, cY, sY, lx - 0.48, lx + 0.48, lz - 0.48, lz + 0.48, gy + 0.14, gy - 0.42, 0.68, 0.67, 0.64);
}
