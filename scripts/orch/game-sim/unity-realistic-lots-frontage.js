/* unity-realistic-lots-frontage.js - Low residential corner/deep front-yard boundary
   hedges & stone-edged planting beds that define private lawns while preserving road-curve
   driver sightlines (<= 0.56m height, >= 3.0m clear of road edge). */
import {
  clamp, hash01, toW, pushQuad, pushWallBox, pushLocalBox,
  nearestRoad, pointHitsRoad, hitsAnyBuilding, sampleSlope, pointInCorridors, emitYardFences
} from './unity-realistic-lots-details.js';
import { makeLocalObb, makeSegmentObb } from './unity-realistic-lots-union.js';
import { emitCommercialWalkwayMesh } from './unity-realistic-lots-walks.js';
import { findUnguardedSidewalkNear, sampleSidewalkJoinY } from './unity-realistic-lots-sidewalk.js';

const ROAD_SIGHTLINE_CLEAR = 3.05;
const MIN_FRONT_WEDGE_DEPTH = 4.6;
const MIN_WIDE_SPAN = 3.8;
const MIN_RUN_LEN = 2.1;
const BED_HALF_W = 0.48;
const CURB_HALF_W = 0.085;
const MAX_HEDGE_H = 0.56;

function measureColumnClearDepth(b, f, padY, ty, nearSegs, buildings, selfIdx, lx, zStart, maxReach) {
  let depth = 0;
  for (let d = 0.5; d <= maxReach; d += 0.5) {
    const [wx, wz] = toW(b.x, b.z, f.cY, f.sY, lx, zStart + d);
    if (pointHitsRoad(nearSegs, wx, wz, ROAD_SIGHTLINE_CLEAR)) break;
    if (hitsAnyBuilding(buildings, selfIdx, wx, wz, 1.85)) break;
    if (sampleSlope(ty, wx, wz) > 0.28 || Math.abs(ty(wx, wz) - padY) > 2.1) break;
    depth = d;
  }
  return depth;
}

function isGardenPointClear(b, f, padY, ty, nearSegs, buildings, selfIdx, corridors, lx, lz) {
  const [wx, wz] = toW(b.x, b.z, f.cY, f.sY, lx, lz);
  if (pointHitsRoad(nearSegs, wx, wz, ROAD_SIGHTLINE_CLEAR)) return false;
  if (hitsAnyBuilding(buildings, selfIdx, wx, wz, 1.85)) return false;
  if (pointInCorridors(corridors, wx, wz, 0.42)) return false;
  if (sampleSlope(ty, wx, wz) > 0.28 || Math.abs(ty(wx, wz) - padY) > 2.1) return false;
  return true;
}

function emitCornerStonePlinth(buckets, b, f, ty, lx, lz) {
  const [wx, wz] = toW(b.x, b.z, f.cY, f.sY, lx, lz);
  const gy = ty(wx, wz);
  pushLocalBox(buckets.retaining, wx, wz, f.cY, f.sY, -0.22, 0.22, -0.22, 0.22, gy + 0.48, gy - 0.36, 0.52, 0.50, 0.46);
  pushLocalBox(buckets.concrete, wx, wz, f.cY, f.sY, -0.25, 0.25, -0.25, 0.25, gy + 0.54, gy + 0.46, 0.74, 0.73, 0.69);
}

function emitLowHedgeBedSegment(buckets, ax, az, bx, bz, ty, seed) {
  const dx = bx - ax, dz = bz - az, len = Math.hypot(dx, dz);
  if (len < 0.45) return;
  const nx = -dz / len, nz = dx / len;
  const segs = clamp(Math.ceil(len / 1.45), 1, 14);
  for (let i = 0; i < segs; i++) {
    const t0 = i / segs, t1 = (i + 1) / segs;
    const p0x = ax + dx * t0, p0z = az + dz * t0;
    const p1x = ax + dx * t1, p1z = az + dz * t1;
    const pmx = (p0x + p1x) * 0.5, pmz = (p0z + p1z) * 0.5;
    const y0 = ty(p0x, p0z), y1 = ty(p1x, p1z), ym = ty(pmx, pmz);
    const bot0 = Math.min(y0, ym) - 0.36, bot1 = Math.min(y1, ym) - 0.36;
    // Rich dark mulch planting bed grounded below terrain.
    pushWallBox(buckets.mulch, p0x, p0z, bot0, y0 + 0.08, p1x, p1z, bot1, y1 + 0.08, BED_HALF_W, 0.26, 0.17, 0.11, 0.32, true);
    // Crisp pale cast-stone garden edging along both sides of the planting bed.
    for (const sgn of [-1, 1]) {
      const eo = sgn * (BED_HALF_W + CURB_HALF_W * 0.85);
      pushWallBox(buckets.concrete, p0x + nx * eo, p0z + nz * eo, bot0, y0 + 0.125, p1x + nx * eo, p1z + nz * eo, bot1, y1 + 0.125, CURB_HALF_W, 0.72, 0.71, 0.67, 0.38, true);
    }
    // Low clipped boxwood hedge strictly <= 0.56m so curve sightlines stay open.
    const hVar = hash01(seed + pmx * 0.37, pmz * 0.41);
    const baseH = 0.41 + hVar * 0.06;
    const crownH = Math.min(MAX_HEDGE_H, baseH + 0.08 + hVar * 0.03);
    pushWallBox(buckets.lawn, p0x, p0z, y0 + 0.03, y0 + baseH, p1x, p1z, y1 + 0.03, y1 + baseH, 0.31, 0.11, 0.26, 0.09, 0.45, true);
    const inF = 0.08;
    const c0x = p0x + (p1x - p0x) * inF, c0z = p0z + (p1z - p0z) * inF;
    const c1x = p1x - (p1x - p0x) * inF, c1z = p1z - (p1z - p0z) * inF;
    pushWallBox(buckets.lawn, c0x, c0z, y0 + baseH - 0.04, y0 + crownH, c1x, c1z, y1 + baseH - 0.04, y1 + crownH, 0.24, 0.14, 0.31, 0.10, 0.45, true);
  }
}

function collectClearIntervals(xLo, xHi, zBed, pred) {
  const step = 0.55, out = [];
  let run0 = null;
  for (let lx = xLo; lx <= xHi + 0.01; lx += step) {
    const ok = pred(lx, zBed) && pred(lx, zBed - 0.55) && pred(lx, zBed + 0.55);
    if (ok && run0 === null) run0 = lx;
    if ((!ok || lx + step > xHi + 0.01) && run0 !== null) {
      const endX = ok ? Math.min(xHi, lx) : Math.max(run0, lx - step);
      if (endX - run0 >= MIN_RUN_LEN) out.push([run0, endX]);
      run0 = null;
    }
  }
  return out;
}

function recordPlanterSegObb(out, pA, pB, halfW = BED_HALF_W + CURB_HALF_W * 2 + 0.25) {
  if (!out) return;
  const obb = makeSegmentObb(pA, pB, halfW, 0.35);
  if (obb) out.push({ ...obb, isPlanter: true });
}

function emitReturnSpur(buckets, b, f, padY, ty, nearSegs, buildings, selfIdx, corridors, lx, zFrom, zTarget, planterObbsOut = null) {
  const step = 0.5, dir = zTarget < zFrom ? -1 : 1;
  let lastGoodZ = zFrom;
  for (let d = step; d <= Math.abs(zTarget - zFrom) + 0.01; d += step) {
    const lz = zFrom + dir * d;
    if (!isGardenPointClear(b, f, padY, ty, nearSegs, buildings, selfIdx, corridors, lx, lz)) break;
    lastGoodZ = lz;
  }
  if (Math.abs(lastGoodZ - zFrom) < 1.35) return false;
  const pA = toW(b.x, b.z, f.cY, f.sY, lx, zFrom), pB = toW(b.x, b.z, f.cY, f.sY, lx, lastGoodZ);
  emitLowHedgeBedSegment(buckets, pA[0], pA[1], pB[0], pB[1], ty, b.x + lx);
  recordPlanterSegObb(planterObbsOut, pA, pB);
  return true;
}

function tryEmitFaceYardBoundary(buckets, b, f, xLo, xHi, zBase, padY, ty, nearSegs, buildings, selfIdx, corridorsOut, minDepth, planterObbsOut = null) {
  if (xHi - xLo < 4.5) return 0;
  const cols = 7;
  let maxDepth = 0, deepCols = 0;
  for (let i = 0; i < cols; i++) {
    const lx = xLo + ((xHi - xLo) * i) / (cols - 1);
    const d = measureColumnClearDepth(b, f, padY, ty, nearSegs, buildings, selfIdx, lx, zBase, 14.0);
    if (d > maxDepth) maxDepth = d;
    if (d >= 3.6) deepCols++;
  }
  const wideSpan = ((xHi - xLo) * Math.max(0, deepCols - 1)) / (cols - 1);
  if (maxDepth < minDepth || wideSpan < MIN_WIDE_SPAN) return 0;
  const targetDepth = clamp(maxDepth * 0.46, 2.2, 5.8);
  const zBed = zBase + targetDepth;
  const pred = (lx, lz) => isGardenPointClear(b, f, padY, ty, nearSegs, buildings, selfIdx, corridorsOut, lx, lz);
  const runs = collectClearIntervals(xLo, xHi, zBed, pred);
  if (!runs.length) return 0;
  const zReturnTarget = Math.max(zBase + 0.25, zBed - clamp(targetDepth * 0.72, 1.8, 3.8));
  let emitted = 0;
  for (let r = 0; r < runs.length; r++) {
    const [rx0, rx1] = runs[r];
    const pA = toW(b.x, b.z, f.cY, f.sY, rx0, zBed), pB = toW(b.x, b.z, f.cY, f.sY, rx1, zBed);
    emitLowHedgeBedSegment(buckets, pA[0], pA[1], pB[0], pB[1], ty, b.x + r * 7.3);
    recordPlanterSegObb(planterObbsOut, pA, pB);
    emitCornerStonePlinth(buckets, b, f, ty, rx0, zBed);
    emitCornerStonePlinth(buckets, b, f, ty, rx1, zBed);
    emitReturnSpur(buckets, b, f, padY, ty, nearSegs, buildings, selfIdx, corridorsOut, rx0, zBed, zReturnTarget, planterObbsOut);
    emitReturnSpur(buckets, b, f, padY, ty, nearSegs, buildings, selfIdx, corridorsOut, rx1, zBed, zReturnTarget, planterObbsOut);
    emitted++;
  }
  return emitted;
}

export function emitCornerFrontYardBoundary(buckets, b, f, parcel, padY, ty, nearSegs, buildings, selfIdx, stairBox, driveInfo, corridorsOut, planterObbsOut = null) {
  const hw = f.lotW * 0.5, hd = f.lotD * 0.5, padM = f.padMargin ?? 0.48;
  const zBase = hd + padM + 1.65;
  const xLo = clamp(Math.min(parcel.xMin + 0.55, -(hw + 2.2)), -(hw + 6.0), -hw * 0.5);
  const xHi = clamp(Math.max(parcel.xMax - 0.55, hw + 2.2), hw * 0.5, hw + 6.0);
  const frontEmitted = tryEmitFaceYardBoundary(buckets, b, f, xLo, xHi, zBase, padY, ty, nearSegs, buildings, selfIdx, corridorsOut, MIN_FRONT_WEDGE_DEPTH, planterObbsOut);
  if (frontEmitted > 0) return frontEmitted;
  // Corner lots whose curving road wraps along a side face: require a road actually facing that side.
  for (const sgn of [-1, 1]) {
    const sideYaw = f.yaw + sgn * Math.PI * 0.5;
    const sf = { yaw: sideYaw, cY: Math.cos(sideYaw), sY: Math.sin(sideYaw), lotW: f.lotD, lotD: f.lotW, padMargin: padM };
    const wallPt = toW(b.x, b.z, sf.cY, sf.sY, 0, sf.lotD * 0.5);
    const probe = toW(b.x, b.z, sf.cY, sf.sY, 0, sf.lotD * 0.5 + 8.0);
    const r = nearestRoad(nearSegs, probe[0], probe[1], 14.0);
    if (!r) continue;
    const vx = r.x - wallPt[0], vz = r.z - wallPt[1], vLen = Math.hypot(vx, vz);
    const facingDot = vLen > 0.2 ? (vx * sf.sY + vz * sf.cY) / vLen : 0;
    const pvx = r.x - probe[0], pvz = r.z - probe[1], pLen = Math.hypot(pvx, pvz);
    const sideRoadAlign = pLen > 0.2 ? Math.abs((pvx * sf.sY + pvz * sf.cY) / pLen) : 1;
    if (facingDot < 0.65 || sideRoadAlign < 0.45) continue;
    const sHw = sf.lotW * 0.5, sBase = sf.lotD * 0.5 + padM + 1.65;
    const sideEmitted = tryEmitFaceYardBoundary(buckets, b, sf, -(sHw + 3.2), sHw + 3.2, sBase, padY, ty, nearSegs, buildings, selfIdx, corridorsOut, 5.2, planterObbsOut);
    if (sideEmitted > 0) return sideEmitted;
  }
  return 0;
}

function isRearPointClear(b, f, padY, ty, nearSegs, buildings, selfIdx, corridors, lx, lz) {
  const [wx, wz] = toW(b.x, b.z, f.cY, f.sY, lx, lz);
  if (pointHitsRoad(nearSegs, wx, wz, 2.55)) return false;
  if (hitsAnyBuilding(buildings, selfIdx, wx, wz, 1.75)) return false;
  if (pointInCorridors(corridors, wx, wz, 0.70)) return false;
  if (sampleSlope(ty, wx, wz) > 0.25 || Math.abs(ty(wx, wz) - padY) > 2.2) return false;
  return true;
}

function isRearBoxClear(b, f, padY, ty, nearSegs, buildings, selfIdx, corridors, x0, x1, z0, z1, xLim0, xLim1, zLimMin) {
  if (x0 < xLim0 || x1 > xLim1 || z0 < zLimMin) return false;
  const xm = (x0 + x1) * 0.5, zm = (z0 + z1) * 0.5;
  for (const [lx, lz] of [[xm, zm], [x0, z0], [x1, z0], [x1, z1], [x0, z1]]) {
    if (!isRearPointClear(b, f, padY, ty, nearSegs, buildings, selfIdx, corridors, lx, lz)) return false;
  }
  return true;
}

function emitPatioPicnicTable(buckets, b, f, tx, tz, topY) {
  const box = (x0, x1, z0, z1, y1, y0, r, g, bl) => pushLocalBox(buckets.wood, b.x, b.z, f.cY, f.sY, tx + x0, tx + x1, tz + z0, tz + z1, topY + y1, topY + y0, r, g, bl);
  // Tabletop + twin support trestles
  box(-0.76, 0.76, -0.38, 0.38, 0.76, 0.69, 0.50, 0.35, 0.22);
  for (const lx of [-0.56, 0.56]) box(lx - 0.05, lx + 0.05, -0.34, 0.34, 0.69, -0.02, 0.40, 0.28, 0.17);
  // Twin benches flanking table
  for (const sgn of [-1, 1]) {
    const bz = sgn * 0.62;
    box(-0.72, 0.72, bz - 0.14, bz + 0.14, 0.45, 0.39, 0.48, 0.34, 0.21);
    for (const lx of [-0.52, 0.52]) box(lx - 0.04, lx + 0.04, bz - 0.11, bz + 0.11, 0.39, -0.02, 0.39, 0.27, 0.16);
  }
}

function emitRaisedGardenBed(buckets, b, f, x0, x1, z0, z1, ty, seed) {
  let maxTy = -Infinity, minTy = Infinity;
  for (const [lx, lz] of [[(x0 + x1) * 0.5, (z0 + z1) * 0.5], [x0, z0], [x1, z0], [x1, z1], [x0, z1]]) {
    const [wx, wz] = toW(b.x, b.z, f.cY, f.sY, lx, lz), y = ty(wx, wz);
    if (y > maxTy) maxTy = y;
    if (y < minTy) minTy = y;
  }
  if (maxTy - minTy > 0.65) return false;
  const topY = maxTy + 0.36, botY = minTy - 0.32, wallT = 0.09;
  // Cedar timber frame
  pushLocalBox(buckets.wood, b.x, b.z, f.cY, f.sY, x0, x1, z0, z0 + wallT, topY, botY, 0.46, 0.31, 0.19);
  pushLocalBox(buckets.wood, b.x, b.z, f.cY, f.sY, x0, x1, z1 - wallT, z1, topY, botY, 0.46, 0.31, 0.19);
  pushLocalBox(buckets.wood, b.x, b.z, f.cY, f.sY, x0, x0 + wallT, z0 + wallT, z1 - wallT, topY, botY, 0.44, 0.30, 0.18);
  pushLocalBox(buckets.wood, b.x, b.z, f.cY, f.sY, x1 - wallT, x1, z0 + wallT, z1 - wallT, topY, botY, 0.44, 0.30, 0.18);
  // Dark organic garden mulch soil
  const ix0 = x0 + wallT, ix1 = x1 - wallT, iz0 = z0 + wallT, iz1 = z1 - wallT;
  pushLocalBox(buckets.mulch, b.x, b.z, f.cY, f.sY, ix0, ix1, iz0, iz1, topY - 0.04, botY + 0.04, 0.24, 0.16, 0.10);
  // Planted vegetable/herb foliage tufts inside the raised bed
  const spanX = ix1 - ix0, spanZ = iz1 - iz0;
  const nx = Math.max(2, Math.round(spanX / 0.65)), nz = Math.max(1, Math.round(spanZ / 0.55));
  for (let iz = 0; iz < nz; iz++) {
    const pz0 = iz0 + (spanZ * iz) / nz + 0.07, pz1 = iz0 + (spanZ * (iz + 1)) / nz - 0.07;
    if (pz1 <= pz0 + 0.08) continue;
    for (let ix = 0; ix < nx; ix++) {
      const px0 = ix0 + (spanX * ix) / nx + 0.07, px1 = ix0 + (spanX * (ix + 1)) / nx - 0.07;
      if (px1 <= px0 + 0.08) continue;
      const h = hash01(seed + ix * 3.7, iz * 5.1 + b.z * 0.3);
      const plantH = 0.22 + h * 0.18, warm = h > 0.65 ? 0.04 : 0;
      pushLocalBox(buckets.lawn, b.x, b.z, f.cY, f.sY, px0, px1, pz0, pz1, topY - 0.02 + plantH, topY - 0.07, 0.13 + warm, 0.29 + h * 0.06, 0.10);
    }
  }
  return true;
}

function emitRearSteppingPath(buckets, b, f, pathX, zStart, zEnd, startY, ty) {
  const len = zStart - zEnd;
  if (len < 1.2) return;
  const halfW = 0.56, segs = clamp(Math.ceil(len / 1.15), 2, 8);
  let prevL = null, prevR = null;
  for (let i = 0; i <= segs; i++) {
    const t = i / segs, lz = zStart - len * t;
    const wL = toW(b.x, b.z, f.cY, f.sY, pathX - halfW, lz);
    const wC = toW(b.x, b.z, f.cY, f.sY, pathX, lz);
    const wR = toW(b.x, b.z, f.cY, f.sY, pathX + halfW, lz);
    const gMax = Math.max(ty(wL[0], wL[1]), ty(wC[0], wC[1]), ty(wR[0], wR[1]));
    const y = i === 0 && Number.isFinite(startY) ? Math.max(startY - 0.015, gMax + 0.075) : (gMax + 0.08);
    const pL = [wL[0], y, wL[1]], pR = [wR[0], y, wR[1]];
    if (prevL) {
      const sh = (i & 1) ? 0.012 : -0.010;
      pushQuad(buckets.concrete, prevL, pL, pR, prevR, 0.69 + sh, 0.67 + sh, 0.63 + sh, 0.26, false);
      const bL0 = prevL[1] - 0.28, bL1 = pL[1] - 0.28, bR0 = prevR[1] - 0.28, bR1 = pR[1] - 0.28;
      pushQuad(buckets.retaining, prevL, [prevL[0], bL0, prevL[2]], [pL[0], bL1, pL[2]], pL, 0.50, 0.49, 0.46, 0.4, true);
      pushQuad(buckets.retaining, pR, [pR[0], bR1, pR[2]], [prevR[0], bR0, prevR[2]], prevR, 0.50, 0.49, 0.46, 0.4, true);
    }
    prevL = pL; prevR = pR;
  }
}

function emitRearGardenPad(buckets, b, f, cx, cz, halfW, halfD, ty) {
  let maxTy = -Infinity, minTy = Infinity;
  for (const [ox, oz] of [[0, 0], [-halfW, -halfD], [halfW, -halfD], [halfW, halfD], [-halfW, halfD]]) {
    const [wx, wz] = toW(b.x, b.z, f.cY, f.sY, cx + ox, cz + oz), y = ty(wx, wz);
    if (y > maxTy) maxTy = y;
    if (y < minTy) minTy = y;
  }
  if (maxTy - minTy > 0.85) return NaN;
  const topY = maxTy + 0.09, botY = minTy - 0.42;
  pushLocalBox(buckets.concrete, b.x, b.z, f.cY, f.sY, cx - halfW, cx + halfW, cz - halfD, cz + halfD, topY, botY, 0.67, 0.65, 0.60);
  return topY;
}

export function emitRearYardDressing(buckets, b, f, parcel, padY, ty, nearSegs, buildings, selfIdx, patioBox, driveInfo, corridorsOut, planterObbsOut = null, frontageVariant = 0) {
  if (!parcel || parcel.steepBack) return 0;
  const hd = f.lotD * 0.5, padM = f.padMargin ?? 0.48, zWall = -(hd + padM);
  const availRear = Math.max(parcel.rearDepth || 0, Math.abs(parcel.zMin) - hd);
  if (availRear < 4.5) return 0;
  let features = 0;
  // 1. Vary rear patio furnishings by neighbor-aware frontageVariant; keep clear of reserved walkway corridors.
  if (patioBox && !patioBox.landing && Number.isFinite(patioBox.topY) && frontageVariant !== 1) {
    const pSpan = patioBox.x1 - patioBox.x0, pDepth = patioBox.z1 - patioBox.z0;
    const pMidX = (patioBox.x0 + patioBox.x1) * 0.5;
    if (pSpan >= 3.8 && pDepth >= 2.8) {
      const prefSgn = frontageVariant === 2 ? 1 : -1;
      const tz = patioBox.z0 + Math.min(pDepth * 0.44, 1.35);
      const tableClear = tx => [[0, 0], [-0.76, -0.68], [0.76, -0.68], [0.76, 0.68], [-0.76, 0.68]].every(([ox, oz]) => {
        const [wx, wz] = toW(b.x, b.z, f.cY, f.sY, tx + ox, tz + oz);
        return !pointInCorridors(corridorsOut, wx, wz, 0.42);
      });
      for (const sideSgn of [prefSgn, -prefSgn]) {
        const offX = patioBox.hasSteps ? sideSgn * Math.min(pSpan * 0.5 - 1.10, 1.45) : sideSgn * Math.min(0.65, pSpan * 0.14);
        if (tableClear(pMidX + offX)) { emitPatioPicnicTable(buckets, b, f, pMidX + offX, tz, patioBox.topY); features++; break; }
      }
    }
  }
  const fenced = clampRearFenceParcel(parcel, b, f, buildings, selfIdx);
  const xLim0 = fenced.xMin + 1.15, xLim1 = fenced.xMax - 1.15;
  const zLimMin = Math.max(zWall - 8.6, fenced.zMin + 1.15);
  const zStart = patioBox ? patioBox.z0 + 0.12 : zWall;
  if (xLim1 - xLim0 < 3.0 || zStart - zLimMin < 2.2) return features;
  // 2. Anchor raised cedar garden beds directly beside the rear patio or rear house wall first.
  let beds = 0;
  const tryBed = (bx0, bx1, bz0, bz1, seedOff) => {
    if (beds >= 3) return false;
    if (!isRearBoxClear(b, f, padY, ty, nearSegs, buildings, selfIdx, corridorsOut, bx0, bx1, bz0, bz1, xLim0, xLim1, zLimMin)) return false;
    if (!emitRaisedGardenBed(buckets, b, f, bx0, bx1, bz0, bz1, ty, b.x + seedOff)) return false;
    if (planterObbsOut) planterObbsOut.push({ ...makeLocalObb(b.x, b.z, f.cY, f.sY, bx0, bx1, bz0, bz1, 0.35), isPlanter: true });
    beds++; features++;
    return true;
  };
  if (patioBox) {
    const pZ0 = Math.max(zLimMin + 0.1, patioBox.z0 + 0.25), pZ1 = Math.min(zWall - 0.15, patioBox.z1 - 0.35);
    if (pZ1 - pZ0 >= 1.45) {
      tryBed(patioBox.x0 - 1.35, patioBox.x0 - 0.20, pZ0, pZ1, 3.1);
      tryBed(patioBox.x1 + 0.20, patioBox.x1 + 1.35, pZ0, pZ1, 7.9);
    }
  }
  // 3. Short patio-anchored concrete rear garden path + compact garden pad + flanking bed(s).
  const pathX = patioBox ? clamp((patioBox.x0 + patioBox.x1) * 0.5, xLim0 + 1.0, xLim1 - 1.0) : clamp((hash01(b.x * 0.19 + 4.3, b.z * 0.23 - 1.7) - 0.5) * 1.2, xLim0 + 1.0, xLim1 - 1.0);
  let clearLen = 0;
  for (let d = 0.7; d <= Math.min(3.6, zStart - zLimMin - 1.4); d += 0.7) {
    if (!isRearPointClear(b, f, padY, ty, nearSegs, buildings, selfIdx, corridorsOut, pathX, zStart - d)) break;
    if (!isRearPointClear(b, f, padY, ty, nearSegs, buildings, selfIdx, corridorsOut, pathX - 0.65, zStart - d)) break;
    if (!isRearPointClear(b, f, padY, ty, nearSegs, buildings, selfIdx, corridorsOut, pathX + 0.65, zStart - d)) break;
    clearLen = d;
  }
  if (clearLen < 1.8) return features;
  const pathEndZ = zStart - clearLen;
  emitRearSteppingPath(buckets, b, f, pathX, zStart, pathEndZ, patioBox?.topY ?? NaN, ty);
  features++;
  const padCz = pathEndZ - 1.05, padHw = 1.35, padHd = 1.10;
  if (isRearBoxClear(b, f, padY, ty, nearSegs, buildings, selfIdx, corridorsOut, pathX - padHw, pathX + padHw, padCz - padHd, padCz + padHd, xLim0, xLim1, zLimMin)) {
    const gTop = emitRearGardenPad(buckets, b, f, pathX, padCz, padHw, padHd, ty);
    if (Number.isFinite(gTop)) {
      if (!patioBox) emitPatioPicnicTable(buckets, b, f, pathX, padCz, gTop);
      features++;
    }
  }
  const bedZMid = (zStart + pathEndZ) * 0.5;
  tryBed(pathX - 2.95, pathX - 0.90, bedZMid - 0.55, bedZMid + 0.55, 13.4);
  tryBed(pathX + 0.90, pathX + 2.95, bedZMid - 0.55, bedZMid + 0.55, 19.2);
  return features;
}

function clampRearFenceParcel(parcel, b, f, buildings, selfIdx) {
  const hw = f.lotW * 0.5, hd = f.lotD * 0.5;
  let xMin = Math.max(parcel.xMin, -(hw + 8.5)), xMax = Math.min(parcel.xMax, hw + 8.5);
  let zMin = Math.max(parcel.zMin, -(hd + 9.2));
  for (let i = 0; buildings && i < buildings.length; i++) {
    if (i === selfIdx) continue;
    const o = buildings[i];
    if (!o) continue;
    const dx = o.x - b.x, dz = o.z - b.z;
    if (dx * dx + dz * dz > 1600) continue;
    const lx = dx * f.cY - dz * f.sY, lz = dx * f.sY + dz * f.cY;
    const oRad = Math.max(o.w, o.d) * 0.5;
    if (lz >= zMin - oRad && lz <= hd + oRad + 3.0) {
      if (lx < -hw) xMin = Math.max(xMin, (lx + oRad - hw) * 0.5 + 0.15);
      else if (lx > hw) xMax = Math.min(xMax, (lx - oRad + hw) * 0.5 - 0.15);
    }
    if (lz < -hd && Math.abs(lx) <= Math.max(Math.abs(xMin), xMax) + oRad) {
      zMin = Math.max(zMin, (lz + oRad - hd) * 0.5 + 0.25);
    }
  }
  return {
    ...parcel,
    xMin: Math.min(xMin, -(hw + 1.8)),
    xMax: Math.max(xMax, hw + 1.8),
    zMin: Math.min(zMin, -(hd + 3.2))
  };
}

function buildYardFenceZoneObb(parcel, fenced, b, f, buildings, selfIdx) {
  const hw = f.lotW * 0.5, hd = f.lotD * 0.5;
  let xMin = Math.min(fenced.xMin, Number.isFinite(parcel.rawMinX) ? parcel.rawMinX : fenced.xMin);
  let xMax = Math.max(fenced.xMax, Number.isFinite(parcel.rawMaxX) ? parcel.rawMaxX : fenced.xMax);
  let zMin = Math.min(fenced.zMin, Number.isFinite(parcel.rawMinZ) ? parcel.rawMinZ : fenced.zMin);
  const zMax = Math.max(fenced.zMax, Math.min(Number.isFinite(parcel.rawMaxZ) ? parcel.rawMaxZ : (hd + 5.5), hd + 11.5));
  for (let i = 0; buildings && i < buildings.length; i++) {
    if (i === selfIdx || !buildings[i]) continue;
    const o = buildings[i], dx = o.x - b.x, dz = o.z - b.z;
    if (dx * dx + dz * dz > 5625) continue;
    const lx = dx * f.cY - dz * f.sY, lz = dx * f.sY + dz * f.cY, oRad = Math.max(o.w, o.d) * 0.5;
    if (lz >= zMin - oRad && lz <= zMax + oRad) {
      if (lx < -hw) xMin = Math.max(xMin, (lx + oRad - hw) * 0.5 - 0.15);
      else if (lx > hw) xMax = Math.min(xMax, (lx - oRad + hw) * 0.5 + 0.15);
    }
    if (lz < -hd && Math.abs(lx) <= Math.max(Math.abs(xMin), xMax) + oRad + 2.0) {
      zMin = Math.max(zMin, lz + oRad + 2.2);
    }
  }
  return makeLocalObb(b.x, b.z, f.cY, f.sY, Math.min(xMin, fenced.xMin), Math.max(xMax, fenced.xMax), Math.min(zMin, fenced.zMin), zMax, 1.15);
}

function isWalkSegClearBuildings(a, c, buildings, selfIdx) {
  const steps = Math.max(2, Math.ceil(Math.hypot(c[0] - a[0], c[1] - a[1]) / 1.8));
  for (let s = 1; s < steps; s++) {
    const f = s / steps;
    if (hitsAnyBuilding(buildings, selfIdx, a[0] + (c[0] - a[0]) * f, a[1] + (c[1] - a[1]) * f, 0.55)) return false;
  }
  return true;
}

function isRearWalkClearOfOtherYards(a, c, buildings, selfIdx) {
  if (!Array.isArray(buildings) || !buildings.length) return true;
  const steps = Math.max(2, Math.ceil(Math.hypot(c[0] - a[0], c[1] - a[1]) / 1.8));
  for (let s = 1; s < steps; s++) {
    const f = s / steps, wx = a[0] + (c[0] - a[0]) * f, wz = a[1] + (c[1] - a[1]) * f;
    for (let i = 0; i < buildings.length; i++) {
      const o = buildings[i];
      if (i === selfIdx || !o || o.district !== 0) continue;
      const r = Math.max(o.w, o.d) * 0.5 + 3.4;
      if ((wx - o.x) ** 2 + (wz - o.z) ** 2 < r * r) return false;
    }
  }
  return true;
}

function findSidewalkFromGate(pGate, dir, nearSegs, roadSampler, buildings, selfIdx) {
  const sw = findUnguardedSidewalkNear(pGate, dir, nearSegs, roadSampler, buildings, selfIdx, 26.0);
  if (!sw?.onSidewalk || (roadSampler?.sampleSidewalkY && !Number.isFinite(roadSampler.sampleSidewalkY(sw.pt[0], sw.pt[1])))) return null;
  return isRearWalkClearOfOtherYards(pGate, sw.pt, buildings, selfIdx) ? sw : null;
}

function planAndEmitRearGateWalkway(buckets, b, f, fenced, patioBox, padY, ty, nearSegs, buildings, selfIdx, roadSampler, corridorsOut) {
  if (!patioBox) return null;
  const fx0 = fenced.xMin + 0.22, fx1 = fenced.xMax - 0.22, fzBack = fenced.zMin + 0.22;
  const fzFront = Math.min(fenced.zMax - 0.35, f.lotD * 0.44);
  if (fx1 - fx0 < 3.0 || fzFront - fzBack < 2.2) return null;
  const pxMid = clamp((patioBox.x0 + patioBox.x1) * 0.5, fx0 + 1.45, fx1 - 1.45);
  const pzMid = clamp((patioBox.z0 + patioBox.z1) * 0.5, fzBack + 1.45, fzFront - 1.45);
  const cands = [];
  if (!fenced.steepBack) cands.push({ side: 'back', pos: pxMid, pFrom: toW(b.x, b.z, f.cY, f.sY, pxMid, patioBox.z0 + 0.14), pGate: toW(b.x, b.z, f.cY, f.sY, pxMid, fzBack), dir: [-f.sY, -f.cY] });
  if (!fenced.steepLeft) cands.push({ side: 'left', pos: pzMid, pFrom: toW(b.x, b.z, f.cY, f.sY, patioBox.x0 + 0.14, pzMid), pGate: toW(b.x, b.z, f.cY, f.sY, fx0, pzMid), dir: [-f.cY, f.sY] });
  if (!fenced.steepRight) cands.push({ side: 'right', pos: pzMid, pFrom: toW(b.x, b.z, f.cY, f.sY, patioBox.x1 - 0.14, pzMid), pGate: toW(b.x, b.z, f.cY, f.sY, fx1, pzMid), dir: [f.cY, -f.sY] });
  let best = null;
  for (const c of cands) {
    if (sampleSlope(ty, c.pGate[0], c.pGate[1]) > 0.30 || Math.abs(ty(c.pGate[0], c.pGate[1]) - padY) > 2.4) continue;
    if (!isWalkSegClearBuildings(c.pFrom, c.pGate, buildings, selfIdx)) continue;
    const sw = findSidewalkFromGate(c.pGate, c.dir, nearSegs, roadSampler, buildings, selfIdx);
    if (!sw) continue;
    const score = sw.reach + (c.side === 'back' ? 0 : 1.0);
    if (!best || score < best.score) best = { ...c, sw, endPt: sw.pt, score };
  }
  if (!best) return null;
  const yStart = Number.isFinite(patioBox.topY) ? patioBox.topY : (ty(best.pFrom[0], best.pFrom[1]) + 0.09);
  const yGate = ty(best.pGate[0], best.pGate[1]) + 0.08;
  const yEnd = best.sw ? (Number.isFinite(best.sw.topY) ? best.sw.topY + 0.020 : sampleSidewalkJoinY(roadSampler, best.endPt, ty, 0.10)) : (ty(best.endPt[0], best.endPt[1]) + 0.075);
  const gdx = best.endPt[0] - best.pGate[0], gdz = best.endPt[1] - best.pGate[1], gLen = Math.hypot(gdx, gdz);
  const align = gLen > 0.2 ? (gdx * best.dir[0] + gdz * best.dir[1]) / gLen : 1;
  if (align >= 0.96 || gLen < 0.45) {
    emitCommercialWalkwayMesh(buckets, best.pFrom, best.endPt, yStart, yEnd, ty, 0.62, best.sw ? roadSampler : null);
  } else {
    const pMidA = [best.pGate[0] + best.dir[0] * 0.22, best.pGate[1] + best.dir[1] * 0.22];
    const pMidB = [best.pGate[0] - (gdx / gLen) * 0.18, best.pGate[1] - (gdz / gLen) * 0.18];
    emitCommercialWalkwayMesh(buckets, best.pFrom, pMidA, yStart, yGate, ty, 0.62, null);
    emitCommercialWalkwayMesh(buckets, pMidB, best.endPt, yGate, yEnd, ty, 0.62, best.sw ? roadSampler : null);
  }
  if (corridorsOut) {
    const pEntry = [best.pFrom[0] - best.dir[0] * 0.85, best.pFrom[1] - best.dir[1] * 0.85];
    corridorsOut.push({ x0: pEntry[0], z0: pEntry[1], x1: best.pGate[0], z1: best.pGate[1], halfW: 1.07 });
    corridorsOut.push({ x0: best.pGate[0], z0: best.pGate[1], x1: best.endPt[0], z1: best.endPt[1], halfW: 1.07 });
  }
  return { side: best.side, pos: best.pos, halfW: 0.72 };
}

export function prepareRearGateWalkway(buckets, b, f, parcel, padY, ty, nearSegs, buildings, selfIdx, patioBox, roadSampler, corridorsOut) {
  if (!parcel || parcel.steepBack || !patioBox) return null;
  const fenced = clampRearFenceParcel(parcel, b, f, buildings, selfIdx);
  const rearDepth = Math.abs(fenced.zMin) - f.lotD * 0.5;
  if (parcel.matched && rearDepth < 3.6) return null;
  return planAndEmitRearGateWalkway(buckets, b, f, fenced, patioBox, padY, ty, nearSegs, buildings, selfIdx, roadSampler, corridorsOut);
}

export function emitResidentialRearFences(buckets, b, f, parcel, padY, ty, nearSegs, buildings, selfIdx, corridorsOut, planterObbsOut = null, yardFenceZonesOut = null, patioBox = null, roadSampler = null, emittedSideFences = null, preGate = undefined) {
  if (!parcel || parcel.steepBack) return false;
  const fenced = clampRearFenceParcel(parcel, b, f, buildings, selfIdx);
  const rearDepth = Math.abs(fenced.zMin) - f.lotD * 0.5;
  if (parcel.matched && rearDepth < 3.6) return false;
  const gateSpec = preGate !== undefined ? preGate : planAndEmitRearGateWalkway(buckets, b, f, fenced, patioBox, padY, ty, nearSegs, buildings, selfIdx, roadSampler, corridorsOut);
  const ok = emitYardFences(buckets, b, f, fenced, padY, ty, nearSegs, buildings, corridorsOut, gateSpec, emittedSideFences);
  if (ok && planterObbsOut) {
    const fx0 = fenced.xMin + 0.22, fx1 = fenced.xMax - 0.22, fzBack = fenced.zMin + 0.22;
    const fzFront = Math.min(fenced.zMax - 0.35, f.lotD * 0.44);
    const pFL = toW(b.x, b.z, f.cY, f.sY, fx0, fzFront), pBL = toW(b.x, b.z, f.cY, f.sY, fx0, fzBack);
    const pBR = toW(b.x, b.z, f.cY, f.sY, fx1, fzBack), pFR = toW(b.x, b.z, f.cY, f.sY, fx1, fzFront);
    if (!fenced.steepLeft) recordPlanterSegObb(planterObbsOut, pFL, pBL, 0.50);
    if (!fenced.steepBack) recordPlanterSegObb(planterObbsOut, pBL, pBR, 0.50);
    if (!fenced.steepRight) recordPlanterSegObb(planterObbsOut, pBR, pFR, 0.50);
  }
  if (ok && yardFenceZonesOut) yardFenceZonesOut.push(buildYardFenceZoneObb(parcel, fenced, b, f, buildings, selfIdx));
  return ok;
}
