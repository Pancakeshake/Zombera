/* unity-realistic-lots-terraces.js - Residential entry staircases, patios, parcel clamping
   & hillside retaining terraces; re-exports walkway & commercial entrance helpers. */
import {
  clamp, hash01, toW, pushQuad, pushLocalBox, pointHitsRoad, hitsAnyBuilding,
  sampleSlope, isSteepForYard, pointInCorridors
} from './unity-realistic-lots-details.js';
import { createRoadEdgeSampler, findCommercialPavedTarget } from './unity-realistic-lots-apron-math.js';
import { makeLocalObb } from './unity-realistic-lots-union.js';
import {
  planLandingWalkway, commitPlannedWalkway, emitLandingWalkwayToSidewalk,
  emitCommercialWalkwayMesh
} from './unity-realistic-lots-walks.js';
import { emitCommercialEntranceWalkways } from './unity-realistic-lots-comm-entry.js';

export {
  createRoadEdgeSampler, findCommercialPavedTarget,
  planLandingWalkway, emitLandingWalkwayToSidewalk,
  emitCommercialWalkwayMesh, emitCommercialEntranceWalkways
};

const STEP_TREAD = 0.32, STEP_HALF_W = 0.80, LAND_HALF_W = 0.95, LAND_DEPTH = 1.10;
const CHEEK_W = 0.15, MIN_STEP_DROP = 0.14, FRONT_WALK_HALF_W = 0.675, ENTRY_STAIR_PAD = 0.75;

export function computeFrontageVariant(b, buildings = null, selfIdx = -1, frontageMap = null) {
  const base = (((Math.floor(b.x / 12) + Math.floor(b.z / 12)) % 3) + 3) % 3;
  if (!buildings || selfIdx < 0 || !frontageMap) return base;
  const used = new Set();
  for (let i = 0; i < buildings.length; i++) {
    if (i === selfIdx || !frontageMap.has(i)) continue;
    const o = buildings[i];
    if (!o) continue;
    const dx = o.x - b.x, dz = o.z - b.z;
    if (dx * dx + dz * dz <= 676) used.add(frontageMap.get(i));
  }
  let v = base;
  if (used.has(v)) {
    for (let k = 1; k <= 2; k++) {
      const cand = (base + k) % 3;
      if (!used.has(cand)) { v = cand; break; }
    }
  }
  frontageMap.set(selfIdx, v);
  return v;
}

function resolveFrontStairCenterX(f, variant, driveInfo, b = null, padY = NaN, ty = null) {
  const maxOff = Math.max(0, f.lotW * 0.5 - LAND_HALF_W - 0.35);
  const hitsFrontDrv = cx => driveInfo?.box?.face === 'front' && cx + LAND_HALF_W + 0.30 > driveInfo.box.s0 && cx - LAND_HALF_W - 0.30 < driveInfo.box.s1;
  let cx = (maxOff < 0.45 || variant === 0) ? 0 : clamp((variant === 1 ? -0.24 : 0.24) * f.lotW, -maxOff, maxOff);
  if (hitsFrontDrv(cx)) cx = hitsFrontDrv(-cx) ? 0 : -cx;
  if (!b || !ty || !Number.isFinite(padY)) return cx;
  const zProbe = f.lotD * 0.5 + (f.padMargin ?? 0.48) + 0.35;
  const exposed = x => padY - ty(...toW(b.x, b.z, f.cY, f.sY, x, zProbe));
  if (exposed(cx) >= 0.08) return cx;
  const cands = [0, -cx, -clamp(0.22 * f.lotW, 0, maxOff), clamp(0.22 * f.lotW, 0, maxOff)];
  let best = cx, bestEx = exposed(cx);
  for (const c of cands) {
    if (hitsFrontDrv(c)) continue;
    const ex = exposed(c);
    if (ex >= 0.10) return c;
    if (ex > bestEx) { bestEx = ex; best = c; }
  }
  return best;
}

function recordEntryStairObb(out, b, f, x0, x1, z0, z1) {
  if (!out) return;
  out.push(makeLocalObb(b.x, b.z, f.cY, f.sY, x0, x1, z0, z1, ENTRY_STAIR_PAD));
}

export function resolveDoorY(b, padY) {
  return (Number.isFinite(b.y) && b.y > padY - 0.5 && b.y < padY + 4.5) ? Math.max(padY, b.y) : padY;
}
export function clampParcelToFlatYard(parcel, b, f, padY, ty) {
  const hw = f.lotW * 0.5, hd = f.lotD * 0.5, bad = (lx, lz) => isSteepForYard(ty, ...toW(b.x, b.z, f.cY, f.sY, lx, lz), padY);
  let { xMin, xMax, zMin, zMax } = parcel;
  while (zMin < -(hd + 1.35) && (bad(0, zMin) || bad(xMin * 0.65, zMin) || bad(xMax * 0.65, zMin) || bad(0, (zMin - hd) * 0.5))) zMin += 0.75;
  while (zMax > hd + 1.35 && (bad(0, zMax) || bad(xMin * 0.65, zMax) || bad(xMax * 0.65, zMax))) zMax -= 0.75;
  while (xMin < -(hw + 1.35) && (bad(xMin, 0) || bad(xMin, zMin * 0.65) || bad(xMin, zMax * 0.65))) xMin += 0.75;
  while (xMax > hw + 1.35 && (bad(xMax, 0) || bad(xMax, zMin * 0.65) || bad(xMax, zMax * 0.65))) xMax -= 0.75;
  return { ...parcel, xMin, xMax, zMin, zMax, steepBack: bad(0, zMin) || bad(xMin * 0.5, zMin) || bad(xMax * 0.5, zMin), steepLeft: bad(xMin, 0) || bad(xMin, zMin * 0.5), steepRight: bad(xMax, 0) || bad(xMax, zMin * 0.5) };
}
function measureFrontSetback(b, f, zPlinth, nearSegs, stairCx = 0) {
  let depth = 0;
  for (let d = 0.25; d <= 12.0; d += 0.25) { if (pointHitsRoad(nearSegs, ...toW(b.x, b.z, f.cY, f.sY, stairCx, zPlinth + d), 0.45)) break; depth = d; }
  return depth;
}

function sampleRectMaxTy(b, f, ty, x0, x1, z0, z1) {
  let maxY = -Infinity;
  for (let iz = 0; iz <= 2; iz++) {
    const lz = z0 + (z1 - z0) * (iz * 0.5);
    for (let ix = 0; ix <= 2; ix++) {
      const wp = toW(b.x, b.z, f.cY, f.sY, x0 + (x1 - x0) * (ix * 0.5), lz);
      const y = ty(wp[0], wp[1]);
      if (Number.isFinite(y) && y > maxY) maxY = y;
    }
  }
  return maxY;
}

function emitOrientedSteps(buckets, b, f, zWall, dirZ, doorY, footY, landD, treadD, nSteps, footPadD = FRONT_WALK_HALF_W * 2, centerX = 0) {
  const landTopY = footY + 0.05;
  const landY = Math.max(doorY - 0.04, landTopY + 0.08);
  const rise = Math.max(0.08, landY - landTopY), riserH = rise / (nSteps + 1), botY = footY - 0.55;
  const zBack = zWall - dirZ * 0.14, zLandEnd = zWall + dirZ * (landD - 0.12);
  pushLocalBox(buckets.concrete, b.x, b.z, f.cY, f.sY, centerX - LAND_HALF_W, centerX + LAND_HALF_W, Math.min(zBack, zLandEnd), Math.max(zBack, zLandEnd), landY, botY, 0.69, 0.68, 0.64);
  for (let i = 0; i < nSteps; i++) {
    const za = zLandEnd + dirZ * (i * treadD), zb = za + dirZ * treadD, z0 = Math.min(za, zb), z1 = Math.max(za, zb);
    const topY = landY - (i + 1) * riserH, c = (i & 1) ? 0.71 : 0.68;
    pushLocalBox(buckets.concrete, b.x, b.z, f.cY, f.sY, centerX - STEP_HALF_W, centerX + STEP_HALF_W, z0, z1, topY, botY, c, c - 0.01, c - 0.04);
    pushLocalBox(buckets.retaining, b.x, b.z, f.cY, f.sY, centerX - LAND_HALF_W, centerX - STEP_HALF_W, z0, z1, topY + 0.17, botY, 0.56, 0.54, 0.50);
    pushLocalBox(buckets.retaining, b.x, b.z, f.cY, f.sY, centerX + STEP_HALF_W, centerX + LAND_HALF_W, z0, z1, topY + 0.17, botY, 0.56, 0.54, 0.50);
  }
  const footZ = zLandEnd + dirZ * (nSteps * treadD), padEnd = footZ + dirZ * footPadD;
  const z0 = Math.min(footZ, padEnd), z1 = Math.max(footZ, padEnd);
  pushLocalBox(buckets.concrete, b.x, b.z, f.cY, f.sY, centerX - STEP_HALF_W, centerX + STEP_HALF_W, z0, z1, landTopY, botY, 0.70, 0.69, 0.65);
  return { footZ, padEnd, landTopY, landing: { x0: centerX - STEP_HALF_W, x1: centerX + STEP_HALF_W, z0, z1, dirZ, cY: f.cY, sY: f.sY, lotW: f.lotW, lotD: f.lotD, allowSide: 0 } };
}

function emitParallelStairs(buckets, b, f, zPlinth, doorY, deltaY, availD, ty, nearSegs, buildings, selfIdx, roadSampler, corridorsOut, driveInfo, stairCorridorsOut = null, variant = 0) {
  const depth = clamp(availD - 0.30, 0.85, 1.55), hw = f.lotW * 0.5;
  const yL = ty(...toW(b.x, b.z, f.cY, f.sY, -hw * 0.65, zPlinth + depth)), yR = ty(...toW(b.x, b.z, f.cY, f.sY, hw * 0.65, zPlinth + depth));
  const naturalDir = yR <= yL ? 1 : -1;
  const dir = Math.abs(yR - yL) < 0.45 && variant !== 0 ? (variant === 1 ? -1 : 1) : naturalDir;
  const nSteps = clamp(Math.round(deltaY / 0.20), 2, 20), landW = 1.85, landY = doorY - 0.04;
  const maxSpan = Math.max(2.6, f.lotW + 0.5 - landW), treadD = clamp(maxSpan / nSteps, 0.24, 0.34);
  const runLen = nSteps * treadD, shiftBias = variant === 0 ? 0.22 : (variant === 1 ? 0.42 : 0.48);
  const startX = clamp(-dir * runLen * shiftBias, -hw + landW * 0.5, hw - landW * 0.5);
  const padW = FRONT_WALK_HALF_W * 2;
  const estLastX = startX + dir * (landW * 0.5 + runLen);
  const landMaxTy = sampleRectMaxTy(b, f, ty, Math.min(estLastX, estLastX + dir * padW), Math.max(estLastX, estLastX + dir * padW), zPlinth, zPlinth + depth + 0.35);
  const footTopY = Math.max(landMaxTy + 0.085, Math.min(landY - 0.16, landMaxTy + 0.085));
  const footY = footTopY - 0.05;
  const effSteps = footTopY >= landY - 0.14 ? 1 : nSteps;
  const riserH = Math.max(0.04, (landY - footTopY) / (effSteps + 1)), botY = footY - 0.65;
  const lx0 = startX - landW * 0.5, lx1 = startX + landW * 0.5;
  pushLocalBox(buckets.concrete, b.x, b.z, f.cY, f.sY, lx0, lx1, zPlinth - 0.14, zPlinth + depth, landY, botY, 0.69, 0.68, 0.64);
  pushLocalBox(buckets.retaining, b.x, b.z, f.cY, f.sY, lx0, lx1, zPlinth + depth - CHEEK_W, zPlinth + depth + 0.02, landY + 0.20, botY, 0.56, 0.54, 0.50);
  let lastX = startX + dir * landW * 0.5;
  for (let i = 0; i < effSteps; i++) {
    const a = lastX, c = a + dir * treadD, x0 = Math.min(a, c), x1 = Math.max(a, c);
    const probe = toW(b.x, b.z, f.cY, f.sY, (x0 + x1) * 0.5, zPlinth + depth);
    if (pointHitsRoad(nearSegs, probe[0], probe[1], 0.28)) break;
    const topY = Math.max(footTopY + 0.02, landY - (i + 1) * riserH), col = (i & 1) ? 0.71 : 0.68;
    pushLocalBox(buckets.concrete, b.x, b.z, f.cY, f.sY, x0, x1, zPlinth - 0.06, zPlinth + depth - CHEEK_W, topY, botY, col, col - 0.01, col - 0.04);
    pushLocalBox(buckets.retaining, b.x, b.z, f.cY, f.sY, x0, x1, zPlinth + depth - CHEEK_W, zPlinth + depth + 0.02, topY + 0.18, botY, 0.56, 0.54, 0.50);
    lastX = c;
  }
  const f0 = Math.min(lastX, lastX + dir * padW), f1 = Math.max(lastX, lastX + dir * padW);
  const actualMaxTy = sampleRectMaxTy(b, f, ty, f0, f1, zPlinth, zPlinth + depth + 0.35);
  const footMid = toW(b.x, b.z, f.cY, f.sY, (f0 + f1) * 0.5, zPlinth + depth);
  const swFootY = roadSampler?.sampleSidewalkY ? roadSampler.sampleSidewalkY(footMid[0], footMid[1]) : NaN;
  const finalTopY = Math.max(footTopY, actualMaxTy + 0.085, Number.isFinite(swFootY) ? swFootY + 0.025 : -Infinity);
  const landing = { x0: f0, x1: f1, z0: zPlinth, z1: zPlinth + depth, dirZ: 1, cY: f.cY, sY: f.sY, lotW: f.lotW, lotD: f.lotD, allowSide: dir };
  pushLocalBox(buckets.concrete, b.x, b.z, f.cY, f.sY, f0, f1, zPlinth, zPlinth + depth, finalTopY, botY, 0.70, 0.69, 0.65);
  // Step a low planted retaining bench along the tall front of the parallel landing so no monolithic 2m wall faces the street.
  const landOutPt = toW(b.x, b.z, f.cY, f.sY, startX, zPlinth + depth + 0.55);
  const landFootY = ty(landOutPt[0], landOutPt[1]);
  if (landY - landFootY > 0.95 && !pointHitsRoad(nearSegs, landOutPt[0], landOutPt[1], 0.35)) {
    const bTop = Math.min(landY - 0.55, landFootY + 0.72), bZ0 = zPlinth + depth - 0.04, bZ1 = zPlinth + depth + 0.62;
    pushLocalBox(buckets.retaining, b.x, b.z, f.cY, f.sY, lx0, lx1, bZ0, bZ1, bTop, landFootY - 0.65, 0.44, 0.41, 0.37);
    pushLocalBox(buckets.concrete, b.x, b.z, f.cY, f.sY, lx0 - 0.03, lx1 + 0.03, bZ1 - 0.24, bZ1 + 0.04, bTop + 0.08, bTop - 0.02, 0.73, 0.72, 0.69);
    pushLocalBox(buckets.mulch, b.x, b.z, f.cY, f.sY, lx0 + 0.06, lx1 - 0.06, bZ0 + 0.04, bZ1 - 0.20, bTop + 0.04, bTop - 0.14, 0.25, 0.16, 0.10);
    pushLocalBox(buckets.lawn, b.x, b.z, f.cY, f.sY, lx0 + 0.12, lx1 - 0.12, bZ0 + 0.10, bZ1 - 0.24, bTop + 0.46, bTop - 0.02, 0.14, 0.29, 0.10);
  }
  recordEntryStairObb(stairCorridorsOut, b, f, Math.min(lx0, f0), Math.max(lx1, f1), zPlinth - 0.14, zPlinth + depth + 0.02);
  emitLandingWalkwayToSidewalk(buckets, b, toW(b.x, b.z, f.cY, f.sY, (f0 + f1) * 0.5, zPlinth + depth - 0.02), [f.sY, f.cY], finalTopY - 0.05, ty, nearSegs, buildings, selfIdx, roadSampler, corridorsOut, false, driveInfo, landing, stairCorridorsOut);
  return { x0: Math.min(lx0, f0), x1: Math.max(lx1, f1), z0: zPlinth, z1: zPlinth + depth + 0.15, centerX: startX, variant };
}

export function emitHillsideFrontStairs(buckets, b, f, padY, road, ty, nearSegs, buildings = [], selfIdx = -1, roadSampler = null, corridorsOut = null, driveInfo = null, stairCorridorsOut = null, frontageVariant = 0) {
  const padM = f.padMargin ?? 0.48, zPlinth = f.lotD * 0.5 + padM;
  const stairCx = resolveFrontStairCenterX(f, frontageVariant, driveInfo, b, padY, ty);
  const availD = measureFrontSetback(b, f, zPlinth, nearSegs, stairCx);
  if (availD < 0.55) return null;
  const doorY = resolveDoorY(b, padY), fwdDir = [f.sY, f.cY];
  const nearPt = toW(b.x, b.z, f.cY, f.sY, stairCx, zPlinth + Math.min(availD, 0.65));
  const outPt = toW(b.x, b.z, f.cY, f.sY, stairCx, zPlinth + Math.min(availD, 2.4));
  const walkStartY = ty(nearPt[0], nearPt[1]) + 0.08, deltaY = doorY - Math.min(walkStartY, ty(outPt[0], outPt[1]) + 0.08);
  if (deltaY > MIN_STEP_DROP && deltaY <= 4.8) {
    let nSteps = clamp(Math.round(deltaY / 0.19), 1, 22);
    const landD = availD >= LAND_DEPTH + nSteps * STEP_TREAD + 0.55 ? LAND_DEPTH : 0.90;
    const treadD = availD >= landD + nSteps * STEP_TREAD + 0.50 ? STEP_TREAD : 0.28;
    if (availD >= landD + nSteps * treadD + 0.45) {
      // Sample terrain across the ENTIRE landing footprint + walkway join so rising hillside terrain never buries the foot of the steps.
      const estFootZ = zPlinth + (landD - 0.12) + nSteps * treadD;
      const estPadD = clamp(availD - (landD + nSteps * treadD), 0.65, FRONT_WALK_HALF_W * 2);
      let landMaxTy = sampleRectMaxTy(b, f, ty, stairCx - STEP_HALF_W, stairCx + STEP_HALF_W, estFootZ, estFootZ + estPadD + 0.35);
      let landTopY = landMaxTy + 0.085;
      if (doorY - landTopY > MIN_STEP_DROP) {
        nSteps = clamp(Math.round((doorY - landTopY) / 0.19), 1, nSteps);
        const footZ2 = zPlinth + (landD - 0.12) + nSteps * treadD;
        const footPadD = clamp(availD - (landD + nSteps * treadD), 0.65, FRONT_WALK_HALF_W * 2);
        landMaxTy = sampleRectMaxTy(b, f, ty, stairCx - STEP_HALF_W, stairCx + STEP_HALF_W, footZ2, footZ2 + footPadD + 0.35);
        landTopY = landMaxTy + 0.085;
        const footY = landTopY - 0.05;
        const { padEnd, landing } = emitOrientedSteps(buckets, b, f, zPlinth, 1, doorY, footY, landD, treadD, nSteps, footPadD, stairCx);
        recordEntryStairObb(stairCorridorsOut, b, f, stairCx - LAND_HALF_W, stairCx + LAND_HALF_W, zPlinth - 0.14, padEnd);
        emitLandingWalkwayToSidewalk(buckets, b, toW(b.x, b.z, f.cY, f.sY, stairCx, padEnd - 0.02), fwdDir, footY, ty, nearSegs, buildings, selfIdx, roadSampler, corridorsOut, false, driveInfo, landing, stairCorridorsOut);
        return { x0: stairCx - LAND_HALF_W - 0.06, x1: stairCx + LAND_HALF_W + 0.06, z0: zPlinth, z1: padEnd + 0.08, hasSteps: true, landing, centerX: stairCx, variant: frontageVariant };
      }
    } else {
      return { ...emitParallelStairs(buckets, b, f, zPlinth, doorY, deltaY, availD, ty, nearSegs, buildings, selfIdx, roadSampler, corridorsOut, driveInfo, stairCorridorsOut, frontageVariant), hasSteps: true };
    }
  }
  const padD = clamp(availD - 0.15, 0.85, FRONT_WALK_HALF_W * 2);
  const flatMaxTy = sampleRectMaxTy(b, f, ty, stairCx - STEP_HALF_W, stairCx + STEP_HALF_W, zPlinth, zPlinth + padD + 0.35);
  const flatTopY = Math.min(doorY + 0.02, Math.max(Math.min(doorY - 0.02, walkStartY + 0.05), flatMaxTy + 0.085));
  const landing = { x0: stairCx - STEP_HALF_W, x1: stairCx + STEP_HALF_W, z0: zPlinth - 0.32, z1: zPlinth + padD, dirZ: 1, cY: f.cY, sY: f.sY, lotW: f.lotW, lotD: f.lotD, allowSide: 0 };
  pushLocalBox(buckets.concrete, b.x, b.z, f.cY, f.sY, stairCx - STEP_HALF_W, stairCx + STEP_HALF_W, zPlinth - 0.32, zPlinth + padD, flatTopY, flatTopY - 0.55, 0.69, 0.68, 0.64);
  recordEntryStairObb(stairCorridorsOut, b, f, stairCx - STEP_HALF_W, stairCx + STEP_HALF_W, zPlinth - 0.10, zPlinth + padD);
  if (road || driveInfo) emitLandingWalkwayToSidewalk(buckets, b, toW(b.x, b.z, f.cY, f.sY, stairCx, zPlinth + padD - 0.02), fwdDir, flatTopY - 0.05, ty, nearSegs, buildings, selfIdx, roadSampler, corridorsOut, false, driveInfo, landing, stairCorridorsOut);
  return { x0: stairCx - STEP_HALF_W - 0.06, x1: stairCx + STEP_HALF_W + 0.06, z0: zPlinth, z1: zPlinth + padD + 0.05, hasSteps: false, landing, centerX: stairCx, variant: frontageVariant };
}

function probesClearForYardSlab(b, f, padY, ty, nearSegs, buildings, selfIdx, x0, x1, z0, z1) {
  for (const pr of [[0, (z0 + z1) * 0.5], [x0, z0], [x0, z1], [x1, z1], [x1, z0]]) {
    const wp = toW(b.x, b.z, f.cY, f.sY, pr[0], pr[1]);
    if (pointHitsRoad(nearSegs, wp[0], wp[1], 1.75) || hitsAnyBuilding(buildings, selfIdx, wp[0], wp[1], 0.55)) return false;
    if (sampleSlope(ty, wp[0], wp[1]) > 0.28 || Math.abs(ty(wp[0], wp[1]) - padY) > 2.2) return false;
  }
  return true;
}

function emitPatioDeckSlab(buckets, b, f, x0, x1, z0, z1, ty, frontageVariant = 0) {
  let maxTy = -Infinity, minTy = Infinity;
  for (let iz = 0; iz <= 2; iz++) {
    const lz = z0 + (z1 - z0) * (iz * 0.5);
    for (let ix = 0; ix <= 2; ix++) {
      const wp = toW(b.x, b.z, f.cY, f.sY, x0 + (x1 - x0) * (ix * 0.5), lz), hy = ty(wp[0], wp[1]);
      if (hy > maxTy) maxTy = hy;
      if (hy < minTy) minTy = hy;
    }
  }
  if (maxTy - minTy > 1.25) return NaN;
  const patioTopY = maxTy + 0.10, plinthBotY = minTy - 0.55;
  const c = [
    toW(b.x, b.z, f.cY, f.sY, x0, z0), toW(b.x, b.z, f.cY, f.sY, x0, z1),
    toW(b.x, b.z, f.cY, f.sY, x1, z1), toW(b.x, b.z, f.cY, f.sY, x1, z0)
  ].map(p => [p[0], patioTopY, p[1]]);
  const deckBucket = frontageVariant === 1 ? buckets.wood : buckets.concrete;
  const col = frontageVariant === 1 ? [0.50, 0.36, 0.24] : (frontageVariant === 2 ? [0.73, 0.67, 0.56] : [0.68, 0.65, 0.60]);
  pushQuad(deckBucket, c[0], c[1], c[2], c[3], col[0], col[1], col[2], 0.26, false);
  for (let i = 0; i < 4; i++) {
    const a = c[i], e = c[(i + 1) & 3];
    pushQuad(buckets.retaining, a, [a[0], plinthBotY, a[2]], [e[0], plinthBotY, e[2]], e, 0.50, 0.48, 0.45, 0.4, true);
  }
  return patioTopY;
}

function resolveRearPatioCenterX(f, variant) {
  const maxOff = Math.max(0, f.lotW * 0.5 - 2.45);
  if (maxOff < 0.75 || variant === 0) return 0;
  return clamp((variant === 1 ? -0.18 : 0.18) * f.lotW, -maxOff, maxOff);
}

export function emitBackyardPatio(buckets, b, f, padY, ty, nearSegs, buildings, selfIdx, roadSampler = null, corridorsOut = null, driveInfo = null, stairCorridorsOut = null, parcel = null, frontageVariant = 0) {
  const padM = f.padMargin ?? 0.48, z1 = -(f.lotD * 0.5 + padM), doorY = resolveDoorY(b, padY);
  const wantCx = resolveRearPatioCenterX(f, frontageVariant);
  const attPt = toW(b.x, b.z, f.cY, f.sY, wantCx, z1 - 0.65), drop = doorY - (ty(attPt[0], attPt[1]) + 0.11);
  const needSteps = drop > MIN_STEP_DROP && drop <= 3.6, nSteps = needSteps ? clamp(Math.round(drop / 0.19), 1, 16) : 0;
  const largeRear = Boolean(parcel && !parcel.steepBack && (parcel.rearDepth >= 5.5 || Math.abs(parcel.zMin) - f.lotD * 0.5 >= 5.5));
  if (needSteps && !largeRear) {
    const footPadD = FRONT_WALK_HALF_W * 2, footZ = z1 - (LAND_DEPTH - 0.12) - nSteps * STEP_TREAD, padEnd = footZ - footPadD;
    const sCx = probesClearForYardSlab(b, f, padY, ty, nearSegs, buildings, selfIdx, wantCx - LAND_HALF_W, wantCx + LAND_HALF_W, padEnd, z1) ? wantCx : 0;
    if (probesClearForYardSlab(b, f, padY, ty, nearSegs, buildings, selfIdx, sCx - LAND_HALF_W, sCx + LAND_HALF_W, padEnd, z1)) {
      const landing = { x0: sCx - STEP_HALF_W, x1: sCx + STEP_HALF_W, z0: padEnd, z1: footZ, dirZ: -1, cY: f.cY, sY: f.sY, lotW: f.lotW, lotD: f.lotD, allowSide: 0 };
      const walkPlan = planLandingWalkway(b, toW(b.x, b.z, f.cY, f.sY, sCx, padEnd + 0.02), [-f.sY, -f.cY], nearSegs, buildings, selfIdx, roadSampler, false, driveInfo, landing);
      if (walkPlan) {
        const landMaxTy = sampleRectMaxTy(b, f, ty, sCx - STEP_HALF_W, sCx + STEP_HALF_W, padEnd - 0.35, footZ);
        const footTopY = landMaxTy + 0.085;
        const footY = footTopY - 0.05;
        const bSteps = Math.max(1, clamp(Math.round((doorY - footTopY) / 0.19), 1, nSteps));
        emitOrientedSteps(buckets, b, f, z1, -1, doorY, footY, LAND_DEPTH, STEP_TREAD, bSteps, footPadD, sCx);
        recordEntryStairObb(stairCorridorsOut, b, f, sCx - LAND_HALF_W, sCx + LAND_HALF_W, padEnd, z1 + 0.14);
        commitPlannedWalkway(buckets, walkPlan, footY, ty, roadSampler, corridorsOut, stairCorridorsOut);
        return { x0: sCx - LAND_HALF_W - 0.06, x1: sCx + LAND_HALF_W + 0.06, z0: padEnd - 0.08, z1, topY: footTopY, hasSteps: true, landing, centerX: sCx, variant: frontageVariant };
      }
    }
  }
  const stairRun = needSteps ? LAND_DEPTH + nSteps * STEP_TREAD + 0.45 : 0;
  const dims = largeRear
    ? [[2.85, Math.max(3.6, stairRun + 1.95)], [2.2, Math.max(3.2, stairRun + 1.85)], [2.2, 3.2]]
    : [[2.2, Math.max(3.2, stairRun + 1.85)], [2.2, 3.2]];
  const cxCands = wantCx !== 0 ? [wantCx, 0] : [0];
  let x0 = -2.2, x1 = 2.2, z0 = z1 - 3.2, patioCx = 0, picked = false;
  for (let ci = 0; ci < cxCands.length && !picked; ci++) {
    const cx = cxCands[ci];
    for (let i = 0; i < dims.length; i++) {
      const hw = dims[i][0], depth = dims[i][1];
      if (probesClearForYardSlab(b, f, padY, ty, nearSegs, buildings, selfIdx, cx - hw, cx + hw, z1 - depth, z1)) {
        x0 = cx - hw; x1 = cx + hw; z0 = z1 - depth; patioCx = cx; picked = true; break;
      }
    }
  }
  if (!picked) return null;
  const patioTopY = emitPatioDeckSlab(buckets, b, f, x0, x1, z0, z1, ty, frontageVariant);
  if (!Number.isFinite(patioTopY)) return null;
  const patioDrop = doorY - patioTopY, hasSteps = patioDrop > MIN_STEP_DROP && patioDrop <= 3.6;
  if (hasSteps) {
    const pSteps = clamp(Math.round(patioDrop / 0.19), 1, 16);
    emitOrientedSteps(buckets, b, f, z1, -1, doorY, patioTopY - 0.05, LAND_DEPTH, STEP_TREAD, pSteps, 0.55, patioCx);
    recordEntryStairObb(stairCorridorsOut, b, f, patioCx - LAND_HALF_W, patioCx + LAND_HALF_W, z1 - (LAND_DEPTH + pSteps * STEP_TREAD + 0.45), z1 + 0.14);
  }
  return { x0, x1, z0, z1, topY: patioTopY, hasSteps, centerX: patioCx, variant: frontageVariant };
}

function makeHouseFaces(f) {
  const padM = f.padMargin ?? 0.48, hw = f.lotW * 0.5 + padM, hd = f.lotD * 0.5 + padM;
  return [
    { name: 'front', minDrop: 1.05, spanHalf: hw, toLocal: (s, d) => [s, hd + d] },
    { name: 'left', minDrop: 1.15, spanHalf: hd, toLocal: (s, d) => [-(hw + d), s] },
    { name: 'right', minDrop: 1.15, spanHalf: hd, toLocal: (s, d) => [hw + d, -s] },
    { name: 'back', minDrop: 1.15, spanHalf: hw, toLocal: (s, d) => [-s, -(hd + d)] }
  ];
}
function subtractSpan(spans, cut0, cut1) {
  const lo = Math.min(cut0, cut1), hi = Math.max(cut0, cut1), out = [];
  for (let i = 0; i < spans.length; i++) {
    const [a, b] = spans[i];
    if (hi <= a || lo >= b) { out.push([a, b]); continue; }
    if (lo > a + 0.15) out.push([a, lo]);
    if (hi < b - 0.15) out.push([hi, b]);
  }
  return out;
}
function pushFaceBox(bucket, b, f, face, s0, s1, d0, d1, yTop, yBot, r, g, bl) {
  const pts = [face.toLocal(s0, d0), face.toLocal(s0, d1), face.toLocal(s1, d1), face.toLocal(s1, d0)]
    .map(p => { const w = toW(b.x, b.z, f.cY, f.sY, p[0], p[1]); return [w[0], yTop, w[1]]; });
  pushQuad(bucket, pts[0], pts[1], pts[2], pts[3], r, g, bl, 0.28, false);
  for (let i = 0; i < 4; i++) { const a = pts[i], c = pts[(i + 1) & 3]; pushQuad(bucket, a, [a[0], yBot, a[2]], [c[0], yBot, c[2]], c, r * 0.88, g * 0.88, bl * 0.88, 0.42, true); }
}

function emitTerraceShrubRow(buckets, b, f, face, s0, s1, bedD0, bedD1, shelfY) {
  const span = s1 - s0, nShrub = clamp(Math.floor(span / 1.05), 1, 14), pad = Math.min(0.18, span * 0.08);
  const a = s0 + pad, e = s1 - pad, usable = e - a;
  if (usable < 0.45) return;
  const midD = (bedD0 + bedD1) * 0.5, baseH = 0.52 + hash01(b.x + s0, b.z + s1) * 0.14;
  pushFaceBox(buckets.lawn, b, f, face, a, e, bedD0 + 0.06, bedD1 - 0.06, shelfY + baseH, shelfY - 0.05, 0.11, 0.25, 0.09);
  for (let k = 0; k < nShrub; k++) {
    const sa = a + (usable * k) / nShrub + 0.06, sb = a + (usable * (k + 1)) / nShrub - 0.06;
    if (sb - sa < 0.24) continue;
    const hVal = hash01(b.x + k * 4.7 + s0 * 1.9, b.z - k * 3.1 + s1), crownH = clamp(0.76 + hVal * 0.36, 0.74, 1.14), warm = hVal > 0.68 ? 0.035 : 0;
    pushFaceBox(buckets.lawn, b, f, face, sa, sb, midD - 0.34, midD + 0.34, shelfY + crownH, shelfY + baseH * 0.72, 0.13 + warm, 0.29 + hVal * 0.05, 0.10 + warm * 0.4);
    if (sb - sa > 0.55) pushFaceBox(buckets.lawn, b, f, face, sa + 0.10, sb - 0.10, midD - 0.22, midD + 0.22, shelfY + crownH + 0.14, shelfY + crownH - 0.05, 0.15 + warm, 0.33 + hVal * 0.04, 0.11);
  }
}

function pickTerraceClearDepth(b, f, face, s0, s1, nearSegs, buildings, selfIdx, corridors = null) {
  const sm = (s0 + s1) * 0.5;
  for (const [cand, roadPad] of [[1.95, 0.85], [1.65, 0.80], [1.35, 0.72], [1.12, 0.58], [0.88, 0.42], [0.66, 0.26]]) {
    let blocked = false;
    for (const ps of [s0 + 0.2, sm, s1 - 0.2]) {
      const wp = toW(b.x, b.z, f.cY, f.sY, ...face.toLocal(ps, cand + 0.12));
      if (pointHitsRoad(nearSegs, wp[0], wp[1], roadPad) || hitsAnyBuilding(buildings, selfIdx, wp[0], wp[1], 0.45) || pointInCorridors(corridors, wp[0], wp[1], 0.45)) { blocked = true; break; }
    }
    if (!blocked) return cand;
  }
  return 0;
}

function emitSteppedRetainingTier(buckets, b, f, face, s0, s1, d0, d1, topY, botY, v, brickMode, withShrubs) {
  const wallInD = Math.max(d0 + 0.22, d1 - 0.26), shelfY = topY - 0.04;
  if (brickMode) pushFaceBox(buckets.retaining, b, f, face, s0, s1, d0, d1, topY, botY, 0.54, 0.31, 0.23);
  else pushFaceBox(buckets.retaining, b, f, face, s0, s1, d0, d1, topY, botY, 0.42 + v, 0.39 + v, 0.35 + v);
  pushFaceBox(buckets.concrete, b, f, face, s0 - 0.04, s1 + 0.04, wallInD - 0.05, d1 + 0.05, topY + 0.09, topY - 0.02, 0.74, 0.72, 0.68);
  if (wallInD > d0 + 0.14) {
    pushFaceBox(buckets.mulch, b, f, face, s0 + 0.06, s1 - 0.06, d0 + 0.02, wallInD, shelfY + 0.05, shelfY - 0.16, 0.25, 0.16, 0.10);
    if (withShrubs && wallInD - d0 >= 0.42) emitTerraceShrubRow(buckets, b, f, face, s0 + 0.06, s1 - 0.06, d0 + 0.06, wallInD - 0.04, shelfY + 0.04);
    else pushFaceBox(buckets.lawn, b, f, face, s0 + 0.08, s1 - 0.08, d0 + 0.06, wallInD - 0.04, shelfY + 0.28, shelfY - 0.02, 0.14, 0.28, 0.10);
  }
}

function emitFrontPorchTerrace(buckets, b, f, face, s0, s1, depth, wallTopY, wallBotY) {
  const span = s1 - s0, deckY = wallTopY + 0.10, wallInD = depth - 0.24;
  pushFaceBox(buckets.retaining, b, f, face, s0, s1, -0.05, depth, wallTopY, wallBotY, 0.52, 0.49, 0.43);
  pushFaceBox(buckets.concrete, b, f, face, s0 - 0.04, s1 + 0.04, -0.04, depth + 0.05, deckY, wallTopY - 0.02, 0.72, 0.70, 0.65);
  pushFaceBox(buckets.wood, b, f, face, s0 + 0.06, s1 - 0.06, wallInD, depth + 0.02, deckY + 0.16, deckY - 0.02, 0.48, 0.34, 0.22);
  if (span >= 2.2) {
    const bedW = Math.min(1.45, span * 0.32), bx0 = s1 - bedW - 0.10, bx1 = s1 - 0.10;
    pushFaceBox(buckets.mulch, b, f, face, bx0, bx1, 0.12, wallInD - 0.06, deckY + 0.06, deckY - 0.06, 0.26, 0.17, 0.11);
    pushFaceBox(buckets.lawn, b, f, face, bx0 + 0.14, bx1 - 0.14, 0.22, wallInD - 0.16, deckY + 0.62, deckY + 0.02, 0.14, 0.30, 0.11);
  }
}

function emitFrontBrickSlopeTerrace(buckets, b, f, face, s0, s1, depth, wallTopY, wallBotY) {
  const span = s1 - s0, lowY = wallTopY - 0.12, wallInD = depth - 0.26;
  pushFaceBox(buckets.retaining, b, f, face, s0, s1, -0.05, depth, lowY, wallBotY, 0.54, 0.31, 0.23);
  pushFaceBox(buckets.concrete, b, f, face, s0 - 0.04, s1 + 0.04, wallInD - 0.05, depth + 0.06, lowY + 0.09, lowY - 0.02, 0.75, 0.67, 0.56);
  pushFaceBox(buckets.lawn, b, f, face, s0 + 0.04, s1 - 0.04, -0.02, wallInD, lowY + 0.06, lowY - 0.12, 0.16, 0.28, 0.10);
  const nSteppers = clamp(Math.floor(span / 1.4), 1, 4);
  for (let k = 0; k < nSteppers; k++) {
    const sx = s0 + ((k + 0.5) * span) / nSteppers;
    pushFaceBox(buckets.concrete, b, f, face, sx - 0.26, sx + 0.26, 0.18, Math.min(wallInD - 0.12, 0.74), lowY + 0.10, lowY, 0.72, 0.69, 0.62);
  }
}

function emitTerraceSegment(buckets, b, f, face, s0, s1, doorY, ty, nearSegs, buildings, selfIdx, frontageVariant = 0, corridors = null) {
  if (s1 - s0 < 1.25) return false;
  const depth = pickTerraceClearDepth(b, f, face, s0, s1, nearSegs, buildings, selfIdx, corridors);
  if (depth <= 0) return false;
  const sm = (s0 + s1) * 0.5;
  const gPts = [s0 + 0.2, sm, s1 - 0.2].map(s => ty(...toW(b.x, b.z, f.cY, f.sY, ...face.toLocal(s, depth))));
  const footY = Math.min(...gPts), avgFootY = (gPts[0] + gPts[1] + gPts[2]) / 3, drop = doorY - avgFootY;
  if (drop <= face.minDrop || drop > 6.0) return false;
  const v = (hash01(b.x + s0, b.z + s1) - 0.5) * 0.03, wallBotY = footY - 0.90;
  // Cap any single exposed retaining tier at <= 0.78 m by stepping steep drops (>= 1.20 m) into 2 landscaped tiers.
  if (drop >= 1.20 && depth >= 0.85) {
    const midD = clamp(depth * 0.50, 0.42, 0.98);
    const lowTopY = clamp(avgFootY + Math.min(0.72, drop * 0.36), footY + 0.40, footY + 0.76);
    const hiTopY = clamp(lowTopY + Math.min(0.72, (doorY - lowTopY) * 0.52), lowTopY + 0.36, Math.min(doorY - 0.36, lowTopY + 0.76));
    const isBrick = (face.name === 'front' || face.name === 'back') && frontageVariant === 2;
    emitSteppedRetainingTier(buckets, b, f, face, s0, s1, midD - 0.06, depth, lowTopY, wallBotY, v, isBrick, false);
    emitSteppedRetainingTier(buckets, b, f, face, s0, s1, -0.05, midD + 0.06, hiTopY, lowTopY - 0.25, v, isBrick, true);
    return true;
  }
  const wallTopY = clamp(avgFootY + drop * 0.48, footY + 0.42, Math.min(doorY - 0.48, footY + 0.78));
  const isPrimaryFace = face.name === 'front' || face.name === 'back';
  if (isPrimaryFace && frontageVariant === 1 && depth >= 1.05) {
    if (s1 - s0 >= 2.0) emitFrontPorchTerrace(buckets, b, f, face, s0, s1, depth, wallTopY, wallBotY);
    else pushFaceBox(buckets.retaining, b, f, face, s0, s1, -0.05, depth * 0.68, wallTopY - 0.10, wallBotY, 0.52, 0.49, 0.43);
    return true;
  }
  if (isPrimaryFace && frontageVariant === 2 && depth >= 1.05) {
    emitFrontBrickSlopeTerrace(buckets, b, f, face, s0, s1, depth, wallTopY, wallBotY);
    return true;
  }
  emitSteppedRetainingTier(buckets, b, f, face, s0, s1, -0.05, depth, wallTopY, wallBotY, v, false, true);
  return true;
}

function collectFaceSpans(face, stairBox, patioBox, driveBox) {
  let spans = [[-face.spanHalf, face.spanHalf]];
  if (face.name === 'front' && stairBox) spans = subtractSpan(spans, stairBox.x0 - 0.25, stairBox.x1 + 0.25);
  if (face.name === 'back' && patioBox) spans = subtractSpan(spans, -patioBox.x1 - 0.25, -patioBox.x0 + 0.25);
  if (driveBox && driveBox.face === face.name) spans = subtractSpan(spans, driveBox.s0 - 0.35, driveBox.s1 + 0.35);
  return spans;
}

function emitUphillCutRetainingWall(buckets, b, f, face, s0, s1, floorY, ty, nearSegs, buildings, selfIdx, corridors) {
  if (s1 - s0 < 1.35 || face.name === 'front') return false;
  // On side faces, clip the uphill cut retaining wall strictly to the uphill sub-span where terrain > floorY + 0.30m!
  if (face.name === 'left' || face.name === 'right') {
    // Keep the front half of both side walls flush with the front yard; step uphill cut behind midpoint.
    if (face.name === 'left') s1 = Math.min(s1, 0.4);
    else s0 = Math.max(s0, -0.4);
    if (s1 - s0 < 1.35) return false;
    const nSteps = 6, ds = (s1 - s0) / nSteps;
    let u0 = Infinity, u1 = -Infinity;
    for (let k = 0; k <= nSteps; k++) {
      const s = s0 + ds * k;
      const gy = ty(...toW(b.x, b.z, f.cY, f.sY, ...face.toLocal(s, 0.85)));
      if (gy > floorY + 0.34) { u0 = Math.min(u0, s); u1 = Math.max(u1, s); }
    }
    if (!Number.isFinite(u0) || u1 - u0 < 1.35) return false;
    s0 = u0; s1 = u1;
  }
  const depth = pickTerraceClearDepth(b, f, face, s0, s1, nearSegs, buildings, selfIdx, corridors);
  if (depth < 0.72) return false;
  const sm = (s0 + s1) * 0.5;
  const hiPts = [s0 + 0.2, sm, s1 - 0.2].map(s => ty(...toW(b.x, b.z, f.cY, f.sY, ...face.toLocal(s, Math.min(depth, 1.35)))));
  const avgHi = (hiPts[0] + hiPts[1] + hiPts[2]) / 3, minHi = Math.min(...hiPts), maxHi = Math.max(...hiPts), cutH = avgHi - floorY;
  if (cutH < 0.32 || cutH > 2.6) return false;
  const v = (hash01(b.x + s0, b.z + s1) - 0.5) * 0.03, swaleD = Math.min(0.55, depth * 0.35);
  pushFaceBox(buckets.concrete, b, f, face, s0, s1, -0.04, swaleD + 0.05, floorY + 0.03, floorY - 0.35, 0.66 + v, 0.64 + v, 0.60 + v);
  if (cutH >= 0.85 && depth >= 1.30) {
    const midY = floorY + clamp(cutH * 0.52, 0.44, 0.74), topY = Math.min(maxHi + 0.10, midY + 0.74);
    emitSteppedRetainingTier(buckets, b, f, face, s0, s1, swaleD, swaleD + 0.42, midY, floorY - 0.40, v, false, false);
    emitSteppedRetainingTier(buckets, b, f, face, s0, s1, swaleD + 0.42, Math.min(depth, swaleD + 1.10), topY, midY - 0.25, v, false, true);
  } else {
    emitSteppedRetainingTier(buckets, b, f, face, s0, s1, swaleD, Math.min(depth, swaleD + 0.65), Math.min(minHi + 0.14, floorY + 0.78), floorY - 0.40, v, false, true);
  }
  return true;
}

export function emitHillsideRetainingTerraces(buckets, b, f, padY, ty, nearSegs, buildings, selfIdx, stairBox, patioBox, driveBox, frontageVariant = 0, corridors = null) {
  const doorY = resolveDoorY(b, padY), faces = makeHouseFaces(f);
  let count = 0, frontTerraced = false;
  for (let i = 0; i < faces.length; i++) {
    const face = faces[i], spans = collectFaceSpans(face, stairBox, patioBox, driveBox);
    for (let k = 0; k < spans.length; k++) {
      if (f.uphillCutMode && emitUphillCutRetainingWall(buckets, b, f, face, spans[k][0], spans[k][1], doorY, ty, nearSegs, buildings, selfIdx, corridors)) {
        count++;
        continue;
      }
      if (emitTerraceSegment(buckets, b, f, face, spans[k][0], spans[k][1], doorY, ty, nearSegs, buildings, selfIdx, frontageVariant, corridors)) {
        count++;
        if (face.name === 'front') frontTerraced = true;
      }
    }
  }
  return { count, frontTerraced };
}
