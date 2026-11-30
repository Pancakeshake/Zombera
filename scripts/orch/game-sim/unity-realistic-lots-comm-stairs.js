/* unity-realistic-lots-comm-stairs.js - Stepped concrete storefront stairs (perpendicular
   or parallel along tight/steep facades) + stepped walkway strip fallback so no commercial
   entrance ever emits a near-vertical (>1:4) smooth concrete wedge. */
import {
  clamp, toW, pushQuad, pushLocalBox, pointHitsRoad, hitsAnyBuilding
} from './unity-realistic-lots-details.js';
import { makeLocalObb, pushUpQuad } from './unity-realistic-lots-union.js';

export const MAX_STAIR_RISER_M = 0.175;
export const MIN_STAIR_TREAD_M = 0.28;
export const MAX_COMM_RAMP_SLOPE = 0.125;
export const MAX_COMM_WALK_SLOPE = 0.24;

const ENTRY_CORRIDOR_PAD = 0.75;
const RAIL_COL = [0.24, 0.26, 0.29];

function pushFaceLocalBox(bucket, b, f, fc, s0, s1, d0, d1, yTop, yBot, r, g, bl) {
  const a = fc.toLocal(s0, d0), c = fc.toLocal(s1, d1);
  pushLocalBox(
    bucket, b.x, b.z, f.cY, f.sY,
    Math.min(a[0], c[0]), Math.max(a[0], c[0]),
    Math.min(a[1], c[1]), Math.max(a[1], c[1]),
    yTop, yBot, r, g, bl
  );
}

function recordObb(out, b, f, fc, s0, s1, d0, d1) {
  if (!out) return;
  const a = fc.toLocal(s0, d0), c = fc.toLocal(s1, d1);
  out.push(makeLocalObb(b.x, b.z, f.cY, f.sY, a[0], c[0], a[1], c[1], ENTRY_CORRIDOR_PAD));
}

function measureParallelClearSpan(b, f, fc, sStart, dirS, dMid, maxReach, nearSegs, buildings, selfIdx) {
  let clear = 0;
  for (let dist = 0.35; dist <= maxReach + 0.01; dist += 0.35) {
    const wp = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(sStart + dirS * dist, dMid));
    if (pointHitsRoad(nearSegs, wp[0], wp[1], 0.35) || hitsAnyBuilding(buildings, selfIdx, wp[0], wp[1], 0.35)) break;
    clear = dist;
  }
  return clear;
}

function emitParallelHandrail(buckets, b, f, fc, sA, sB, dRail, yA, yB) {
  const wA = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(sA, dRail));
  const wB = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(sB, dRail));
  const dx = wB[0] - wA[0], dz = wB[1] - wA[1], len = Math.hypot(dx, dz);
  if (len < 0.3) return;
  const nx = (-dz / len) * 0.035, nz = (dx / len) * 0.035;
  const h = 0.90;
  pushUpQuad(
    buckets.retaining,
    [wA[0] - nx, yA + h, wA[1] - nz], [wB[0] - nx, yB + h, wB[1] - nz],
    [wB[0] + nx, yB + h, wB[1] + nz], [wA[0] + nx, yA + h, wA[1] + nz],
    RAIL_COL[0], RAIL_COL[1], RAIL_COL[2], 0.4
  );
  const posts = clamp(Math.ceil(len / 1.45), 2, 7);
  for (let i = 0; i <= posts; i++) {
    const t = i / posts, sp = sA + (sB - sA) * t, yp = yA + (yB - yA) * t;
    pushFaceLocalBox(buckets.retaining, b, f, fc, sp - 0.035, sp + 0.035, dRail - 0.035, dRail + 0.035, yp + h, yp - 0.04, RAIL_COL[0], RAIL_COL[1], RAIL_COL[2]);
  }
}

export function emitParallelFrontageStairs(buckets, b, f, fc, s0, s1, topY, botY, dBase, availD, padM, nearSegs, buildings, selfIdx, stairCorridorsOut = null) {
  const rise = topY - botY;
  if (rise <= 0.04) return null;
  const nSteps = clamp(Math.ceil(rise / MAX_STAIR_RISER_M), 2, 24);
  const riserH = rise / nSteps;
  const landD0 = Math.min(-0.12, dBase - 0.06);
  const flightW = clamp(availD - dBase - 0.14, 1.05, 1.48);
  const landD1 = dBase + flightW;
  const dMid = (dBase + landD1) * 0.5;
  const needRun = nSteps * MIN_STAIR_TREAD_M + 1.05;
  const maxFaceReach = Math.max(needRun + 0.8, fc.halfSpan + 2.2);
  const clearPos = measureParallelClearSpan(b, f, fc, s1, 1, dMid, maxFaceReach, nearSegs, buildings, selfIdx);
  const clearNeg = measureParallelClearSpan(b, f, fc, s0, -1, dMid, maxFaceReach, nearSegs, buildings, selfIdx);
  const dirS = clearPos >= clearNeg ? 1 : -1;
  const bestClear = Math.max(clearPos, clearNeg);
  const sDoorA = clamp(s0, -fc.halfSpan + 0.15, fc.halfSpan - 1.25);
  const sDoorB = clamp(s1, sDoorA + 1.15, fc.halfSpan - 0.15);
  // Shift flight start back slightly if facade clear run is shorter than full run.
  let sRunStart = dirS > 0 ? sDoorB : sDoorA;
  const usableClear = Math.max(bestClear, needRun * 0.85);
  const availForTreads = Math.max(nSteps * MIN_STAIR_TREAD_M, Math.min(usableClear - 0.95, nSteps * 0.32));
  const treadD = clamp(availForTreads / nSteps, MIN_STAIR_TREAD_M, 0.34);
  const bot = botY - 0.58;
  // Level top door landing platform + outer cheek curb.
  pushFaceLocalBox(buckets.concrete, b, f, fc, sDoorA, sDoorB, landD0, landD1, topY, bot, 0.72, 0.71, 0.68);
  pushFaceLocalBox(buckets.concrete, b, f, fc, sDoorA - 0.10, sDoorB + 0.10, landD1, landD1 + 0.12, topY + 0.12, bot, 0.62, 0.61, 0.58);
  for (let i = 0; i < nSteps; i++) {
    const y = topY - (i + 1) * riserH;
    const sa = sRunStart + dirS * (i * treadD);
    const sb = sRunStart + dirS * ((i + 1) * treadD + 0.03);
    const lo = Math.min(sa, sb), hi = Math.max(sa, sb);
    const col = (i & 1) ? 0.73 : 0.70;
    pushFaceLocalBox(buckets.concrete, b, f, fc, lo, hi, dBase, landD1, y, bot, col, col - 0.01, col - 0.04);
    pushFaceLocalBox(buckets.concrete, b, f, fc, lo, hi, landD1, landD1 + 0.12, y + 0.11, bot, 0.62, 0.61, 0.58);
    pushFaceLocalBox(buckets.retaining, b, f, fc, lo, hi, landD0, dBase + 0.04, topY - 0.02, bot, 0.48, 0.47, 0.45);
  }
  const sRunEnd = sRunStart + dirS * (nSteps * treadD);
  const sBotEnd = sRunEnd + dirS * 1.15;
  const botLo = Math.min(sRunEnd, sBotEnd), botHi = Math.max(sRunEnd, sBotEnd);
  pushFaceLocalBox(buckets.concrete, b, f, fc, botLo, botHi, dBase, landD1 + 0.12, botY + 0.02, bot, 0.71, 0.70, 0.67);
  emitParallelHandrail(buckets, b, f, fc, sRunStart, sRunEnd, landD1 + 0.06, topY, botY);
  const allSMin = Math.min(sDoorA - 0.10, botLo), allSMax = Math.max(sDoorB + 0.10, botHi);
  recordObb(stairCorridorsOut, b, f, fc, allSMin, allSMax, landD0, landD1 + 0.14);
  const sExit = (sRunEnd + sBotEnd) * 0.5;
  const exitPt = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(sExit, landD1 + 0.10));
  return { emitted: true, mode: 'parallel', dEnd: landD1 + 0.12, footY: botY, exitPt, exitS: sExit, sMin: allSMin, sMax: allSMax, nSteps, riserH, treadD };
}

export function emitSteppedCommercialAccess(buckets, b, f, fc, s0, s1, topY, botY, availD, padM, nearSegs, buildings, selfIdx, stairCorridorsOut = null, dBase = -0.10) {
  const rise = topY - botY;
  if (rise <= 0.035 || s1 - s0 < 1.1) return { emitted: false, useGentleRamp: false, dEnd: 0, footY: topY, exitPt: null, sMin: s0, sMax: s1 };
  const usableD = availD - dBase;
  if (rise <= 0.16 && usableD >= Math.max(0.65, rise / MAX_COMM_RAMP_SLOPE)) {
    return { emitted: false, useGentleRamp: true, dEnd: 0, footY: botY, exitPt: null, sMin: s0, sMax: s1 };
  }
  // Prefer clean perpendicular steps when rise fits within <=8 risers (<=0.195m) and >=0.24m treads.
  const maxPerpSteps = usableD >= 0.58 ? Math.max(1, Math.floor((usableD - 0.12) / 0.24)) : 0;
  const nPerp = maxPerpSteps > 0 ? clamp(Math.round(rise / 0.16), 1, Math.min(8, maxPerpSteps)) : 0;
  const perpRiserH = nPerp > 0 ? rise / (nPerp + 1) : Infinity;
  if (nPerp > 0 && rise <= 1.45 && perpRiserH <= 0.195) {
    const treadD = clamp((usableD - 0.14) / nPerp, 0.24, 0.32), bot = botY - 0.58;
    let emittedSteps = 0;
    for (let i = 0; i < nPerp; i++) {
      const y = topY - (i + 1) * perpRiserH;
      if (y <= botY + 0.032) break;
      const d0 = dBase + i * treadD, d1 = d0 + treadD + 0.04, col = (i & 1) ? 0.73 : 0.70;
      pushFaceLocalBox(buckets.concrete, b, f, fc, s0, s1, d0, d1, y, bot, col, col - 0.01, col - 0.04);
      pushFaceLocalBox(buckets.concrete, b, f, fc, s0 - 0.12, s0, d0, d1, y + 0.08, bot, 0.63, 0.62, 0.59);
      pushFaceLocalBox(buckets.concrete, b, f, fc, s1, s1 + 0.12, d0, d1, y + 0.08, bot, 0.63, 0.62, 0.59);
      emittedSteps++;
    }
    if (emittedSteps > 0) {
      const runEnd = dBase + emittedSteps * treadD;
      recordObb(stairCorridorsOut, b, f, fc, s0 - 0.12, s1 + 0.12, dBase, runEnd + 0.04);
      const exitPt = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal((s0 + s1) * 0.5, runEnd + 0.03));
      return { emitted: true, mode: 'perp', dEnd: runEnd, footY: botY, exitPt, exitS: (s0 + s1) * 0.5, sMin: s0 - 0.12, sMax: s1 + 0.12, nSteps: emittedSteps, riserH: perpRiserH, treadD };
    }
  }
  const par = emitParallelFrontageStairs(buckets, b, f, fc, s0, s1, topY, botY, dBase, availD, padM, nearSegs, buildings, selfIdx, stairCorridorsOut);
  return par || { emitted: false, useGentleRamp: false, dEnd: 0, footY: topY, exitPt: null, sMin: s0, sMax: s1 };
}

export function emitSteppedWalkwayStrip(buckets, startPt, endPt, startY, endY, ty, halfW = 1.10) {
  const dx = endPt[0] - startPt[0], dz = endPt[1] - startPt[1], len = Math.hypot(dx, dz);
  if (len < 0.25) return false;
  const rise = Math.abs(startY - endY);
  const maxStepsByLen = Math.max(2, Math.floor(len / MIN_STAIR_TREAD_M));
  const nSteps = clamp(Math.ceil(rise / MAX_STAIR_RISER_M), 2, Math.min(20, maxStepsByLen));
  const inv = 1 / len, tx = dx * inv, tz = dz * inv, nx = -tz, nz = tx;
  const yaw = Math.atan2(tx, tz), cY = Math.cos(yaw), sY = Math.sin(yaw);
  const cx = (startPt[0] + endPt[0]) * 0.5, cz = (startPt[1] + endPt[1]) * 0.5;
  const tread = len / nSteps, minY = Math.min(startY, endY) - 0.55;
  for (let i = 0; i < nSteps; i++) {
    const t = (i + 0.5) / nSteps;
    const stepY = startY + (endY - startY) * t;
    const z0 = -len * 0.5 + i * tread, z1 = z0 + tread + 0.025;
    const col = (i & 1) ? 0.73 : 0.70;
    const px = startPt[0] + dx * t, pz = startPt[1] + dz * t;
    const yUse = Math.max(stepY, ty(px, pz) + 0.045);
    const bot = Math.min(minY, ty(px, pz) - 0.50);
    pushLocalBox(buckets.concrete, cx, cz, cY, sY, -halfW, halfW, z0, z1, yUse, bot, col, col - 0.01, col - 0.04);
    pushLocalBox(buckets.concrete, cx, cz, cY, sY, -halfW - 0.10, -halfW, z0, z1, yUse + 0.08, bot, 0.62, 0.61, 0.58);
    pushLocalBox(buckets.concrete, cx, cz, cY, sY, halfW, halfW + 0.10, z0, z1, yUse + 0.08, bot, 0.62, 0.61, 0.58);
  }
  // End retaining skirt caps cleanly into terrain
  const eL = [endPt[0] - nx * halfW, endY, endPt[1] - nz * halfW];
  const eR = [endPt[0] + nx * halfW, endY, endPt[1] + nz * halfW];
  const dL = Math.min(endY - 0.45, ty(eL[0], eL[2]) - 0.45), dR = Math.min(endY - 0.45, ty(eR[0], eR[2]) - 0.45);
  pushQuad(buckets.retaining, eR, [eR[0], dR, eR[2]], [eL[0], dL, eL[2]], eL, 0.48, 0.47, 0.44, 0.4, true);
  return true;
}
