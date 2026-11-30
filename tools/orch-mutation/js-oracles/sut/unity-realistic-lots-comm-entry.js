/* unity-realistic-lots-comm-entry.js - Commercial building entrance landings flush with
   the door sill, pale-concrete steps/ramps down to bollarded forecourts, and paved
   approaches connecting doorways to adjacent car parks and sidewalks. */
import {
  clamp, toW, pushQuad, pushLocalBox, sampleGridY, pointHitsRoad, hitsAnyBuilding
} from './unity-realistic-lots-details.js';
import { makeLocalObb, makeSegmentObb, pushUpQuad, resolveCommercialWalkHit } from './unity-realistic-lots-union.js';
import { findCommercialPavedTarget, emitCommercialWalkwayMesh } from './unity-realistic-lots-walks.js';
import { findSidewalkTopAlongRay, sampleSidewalkJoinY } from './unity-realistic-lots-sidewalk.js';

const ENTRY_CORRIDOR_PAD = 0.75;
const COMM_WALK_HALF_W = 1.10;
const MIN_COMM_STEP_DROP = 0.16;
const MIN_COMM_RAMP_DROP = 0.035;
const TOWER_PORTAL_MIN_H = 12.2;

function pushFaceLocalBox(bucket, b, f, fc, s0, s1, d0, d1, yTop, yBot, r, g, bl) {
  const a = fc.toLocal(s0, d0), c = fc.toLocal(s1, d1);
  pushLocalBox(bucket, b.x, b.z, f.cY, f.sY, Math.min(a[0], c[0]), Math.max(a[0], c[0]), Math.min(a[1], c[1]), Math.max(a[1], c[1]), yTop, yBot, r, g, bl);
}

function emitTowerLobbyEntrancePortal(buckets, b, f, fc, s0, s1, sillY, padM) {
  if (!b || b.district !== 0 || b.h < TOWER_PORTAL_MIN_H || s1 - s0 < 1.5) return;
  const sMid = (s0 + s1) * 0.5;
  const doorHalf = clamp((s1 - s0) * 0.39, 0.95, 1.32);
  const dWall = -padM, dBack = dWall - 0.16;
  const yDoorTop = sillY + 2.20, yTransTop = sillY + 2.66, yFrameTop = sillY + 2.94;
  // Dark anodized aluminum surround jambs, header, transom bar, center mullion & threshold
  const fr = [0.22, 0.23, 0.26];
  pushFaceLocalBox(buckets.retaining, b, f, fc, sMid - doorHalf - 0.22, sMid - doorHalf, dBack, dWall + 0.24, yFrameTop, sillY - 0.04, fr[0], fr[1], fr[2]);
  pushFaceLocalBox(buckets.retaining, b, f, fc, sMid + doorHalf, sMid + doorHalf + 0.22, dBack, dWall + 0.24, yFrameTop, sillY - 0.04, fr[0], fr[1], fr[2]);
  pushFaceLocalBox(buckets.retaining, b, f, fc, sMid - doorHalf - 0.26, sMid + doorHalf + 0.26, dBack, dWall + 0.28, yFrameTop, yTransTop, fr[0], fr[1], fr[2]);
  pushFaceLocalBox(buckets.retaining, b, f, fc, sMid - 0.045, sMid + 0.045, dWall + 0.05, dWall + 0.20, yTransTop, sillY, fr[0], fr[1], fr[2]);
  pushFaceLocalBox(buckets.retaining, b, f, fc, sMid - doorHalf, sMid + doorHalf, dWall + 0.05, dWall + 0.20, yDoorTop + 0.09, yDoorTop, fr[0], fr[1], fr[2]);
  pushFaceLocalBox(buckets.retaining, b, f, fc, sMid - doorHalf, sMid + doorHalf, dWall + 0.05, dWall + 0.20, sillY + 0.14, sillY, 0.30, 0.31, 0.34);
  // Recessed blue-slate architectural lobby glass leaves & transom pane
  pushFaceLocalBox(buckets.paint, b, f, fc, sMid - doorHalf, sMid - 0.045, dBack, dWall + 0.12, yDoorTop, sillY + 0.14, 0.16, 0.27, 0.38);
  pushFaceLocalBox(buckets.paint, b, f, fc, sMid + 0.045, sMid + doorHalf, dBack, dWall + 0.12, yDoorTop, sillY + 0.14, 0.16, 0.27, 0.38);
  pushFaceLocalBox(buckets.paint, b, f, fc, sMid - doorHalf, sMid + doorHalf, dBack, dWall + 0.12, yTransTop, yDoorTop + 0.09, 0.22, 0.34, 0.46);
  // Brushed aluminum vertical pull handles
  pushFaceLocalBox(buckets.concrete, b, f, fc, sMid - 0.21, sMid - 0.14, dWall + 0.14, dWall + 0.26, sillY + 1.48, sillY + 0.88, 0.84, 0.86, 0.88);
  pushFaceLocalBox(buckets.concrete, b, f, fc, sMid + 0.14, sMid + 0.21, dWall + 0.14, dWall + 0.26, sillY + 1.48, sillY + 0.88, 0.84, 0.86, 0.88);
  // Cantilevered architectural entrance canopy with bright fascia edge
  const canHalf = doorHalf + 0.48;
  pushFaceLocalBox(buckets.retaining, b, f, fc, sMid - canHalf, sMid + canHalf, dBack, dWall + 0.94, yFrameTop + 0.14, yFrameTop - 0.04, 0.26, 0.27, 0.30);
  pushFaceLocalBox(buckets.concrete, b, f, fc, sMid - canHalf - 0.02, sMid + canHalf + 0.02, dWall + 0.90, dWall + 1.00, yFrameTop + 0.16, yFrameTop - 0.04, 0.70, 0.71, 0.73);
}

function recordFaceEntryObb(out, b, f, fc, s0, s1, d0, d1) {
  if (!out) return;
  const a = fc.toLocal(s0, d0), c = fc.toLocal(s1, d1);
  out.push(makeLocalObb(b.x, b.z, f.cY, f.sY, a[0], c[0], a[1], c[1], ENTRY_CORRIDOR_PAD));
}

function recordWalkSegObb(out, a, c, halfW) {
  if (!out) return;
  const obb = makeSegmentObb(a, c, halfW, ENTRY_CORRIDOR_PAD);
  if (obb) out.push(obb);
}

function computeCommercialDoorSillY(b, padY) {
  const baseY = Number.isFinite(b?.y) ? b.y : padY;
  const sy = clamp((b?.h || 6.0) / 6.2, 0.95, 1.35);
  const estSill = baseY + 0.35 * sy;
  return clamp(Math.max(padY + 0.02, estSill), padY + 0.02, padY + 0.56);
}

function emitDoorSillLanding(buckets, b, f, fc, s0, s1, sillY, botY, padM, dOut = 0.24, stairCorridorsOut = null) {
  if (s1 - s0 < 1.1) return 0;
  const dIn = -Math.max(0.15, padM - 0.04);
  pushFaceLocalBox(buckets.concrete, b, f, fc, s0, s1, dIn, dOut, sillY, botY - 0.45, 0.72, 0.71, 0.68);
  emitTowerLobbyEntrancePortal(buckets, b, f, fc, s0, s1, sillY, padM);
  recordFaceEntryObb(stairCorridorsOut, b, f, fc, s0, s1, dIn, dOut);
  return dOut;
}

function emitCommercialApproachRamp(buckets, b, f, fc, s0, s1, topY, botY, dStart, availD, stairCorridorsOut = null) {
  const runD = clamp(availD - dStart - 0.10, 0.65, 1.35);
  if (runD < 0.50 || s1 - s0 < 1.1) return dStart;
  const dEnd = dStart + runD;
  const wA0 = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s0, dStart));
  const wA1 = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s1, dStart));
  const wB0 = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s0, dEnd));
  const wB1 = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s1, dEnd));
  const p0 = [wA0[0], topY, wA0[1]], p1 = [wB0[0], botY + 0.012, wB0[1]];
  const p2 = [wB1[0], botY + 0.012, wB1[1]], p3 = [wA1[0], topY, wA1[1]];
  const cy = (p1[2] - p0[2]) * (p3[0] - p0[0]) - (p1[0] - p0[0]) * (p3[2] - p0[2]);
  if (cy >= 0) pushQuad(buckets.concrete, p0, p1, p2, p3, 0.71, 0.70, 0.67, 0.24, false);
  else pushQuad(buckets.concrete, p0, p3, p2, p1, 0.71, 0.70, 0.67, 0.24, false);
  const bot = botY - 0.40;
  pushQuad(buckets.concrete, p0, [p0[0], bot, p0[2]], [p1[0], bot, p1[2]], p1, 0.62, 0.61, 0.58, 0.35, true);
  pushQuad(buckets.concrete, p2, [p2[0], bot, p2[2]], [p3[0], bot, p3[2]], p3, 0.62, 0.61, 0.58, 0.35, true);
  recordFaceEntryObb(stairCorridorsOut, b, f, fc, s0, s1, dStart, dEnd);
  return dEnd;
}

function emitCommercialEntrySteps(buckets, b, f, fc, s0, s1, topY, botY, availD, stairCorridorsOut = null, dBase = -0.10) {
  const rise = topY - botY;
  if (rise <= MIN_COMM_RAMP_DROP || rise > 2.4 || s1 - s0 < 1.1) return 0;
  const usableD = availD - dBase;
  if (usableD < 0.58) return 0;
  if (rise <= MIN_COMM_STEP_DROP) {
    return emitCommercialApproachRamp(buckets, b, f, fc, s0, s1, topY, botY, dBase, availD, stairCorridorsOut);
  }
  const maxSteps = Math.max(1, Math.floor((usableD - 0.12) / 0.24));
  const nSteps = clamp(Math.round(rise / 0.16), 1, Math.min(6, maxSteps));
  const treadD = clamp((usableD - 0.14) / nSteps, 0.24, 0.32), riserH = rise / (nSteps + 1), bot = botY - 0.55;
  for (let i = 0; i < nSteps; i++) {
    const d0 = dBase + i * treadD, d1 = d0 + treadD + 0.04, y = topY - (i + 1) * riserH, col = (i & 1) ? 0.73 : 0.70;
    pushFaceLocalBox(buckets.concrete, b, f, fc, s0, s1, d0, d1, y, bot, col, col - 0.01, col - 0.04);
    pushFaceLocalBox(buckets.concrete, b, f, fc, s0 - 0.12, s0, d0, d1, y + 0.08, bot, 0.63, 0.62, 0.59);
    pushFaceLocalBox(buckets.concrete, b, f, fc, s1, s1 + 0.12, d0, d1, y + 0.08, bot, 0.63, 0.62, 0.59);
  }
  const runEnd = dBase + nSteps * treadD;
  recordFaceEntryObb(stairCorridorsOut, b, f, fc, s0 - 0.12, s1 + 0.12, dBase, runEnd + 0.04);
  return runEnd;
}

function emitCommercialCourtSlab(buckets, b, f, fc, s0, s1, courtY, targetD, ty, nearSegs, buildings, selfIdx, carParkBounds, drivewayCorridors, walkCtx = null) {
  const slices = clamp(Math.ceil((s1 - s0) / 1.4), 2, 6);
  let minAvail = Infinity, lastDepth = 0, prevIn = null, prevOut = null;
  for (let i = 0; i <= slices; i++) {
    const s = s0 + ((s1 - s0) * i) / slices;
    const pEdge = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s, 0));
    const rawHit = findCommercialPavedTarget(pEdge, fc.dir, carParkBounds, drivewayCorridors, ty, 0.8);
    const hit = resolveCommercialWalkHit(pEdge, rawHit, walkCtx, buildings, selfIdx, nearSegs, ty);
    let outD = hit ? Math.min(targetD, Math.max(0.85, hit.gap + 0.28)) : (rawHit ? Math.min(targetD, Math.max(0.75, rawHit.gap - 0.35)) : targetD);
    while (outD > 0.75) {
      const wp = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s, outD));
      if (!pointHitsRoad(nearSegs, wp[0], wp[1], 0.45) && !hitsAnyBuilding(buildings, selfIdx, wp[0], wp[1], 0.45)) break;
      outD -= 0.35;
    }
    if (hit) minAvail = Math.min(minAvail, hit.gap);
    lastDepth = Math.max(lastDepth, outD);
    const pI = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s, -0.14)), pO = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s, outD));
    const yI = Math.max(courtY, ty(pI[0], pI[1]) + 0.08);
    const yO = (hit && hit.gap <= targetD + 0.15) ? Math.max(hit.endY, ty(pO[0], pO[1]) + 0.05) : Math.max(courtY, ty(pO[0], pO[1]) + 0.08);
    const curIn = [pI[0], yI, pI[1]], curOut = [pO[0], yO, pO[1]];
    if (prevIn) {
      const cy = (curOut[2] - prevIn[2]) * (curIn[0] - prevIn[0]) - (curOut[0] - prevIn[0]) * (curIn[2] - prevIn[2]);
      const b0 = Math.min(prevOut[1] - 0.45, ty(prevOut[0], prevOut[2]) - 0.55), b1 = Math.min(curOut[1] - 0.45, ty(curOut[0], curOut[2]) - 0.55);
      if (cy >= 0) {
        pushQuad(buckets.concrete, prevIn, prevOut, curOut, curIn, 0.69, 0.68, 0.65, 0.24, false);
        pushQuad(buckets.retaining, prevOut, [prevOut[0], b0, prevOut[2]], [curOut[0], b1, curOut[2]], curOut, 0.46, 0.45, 0.43, 0.4, true);
      } else {
        pushQuad(buckets.concrete, prevIn, curIn, curOut, prevOut, 0.69, 0.68, 0.65, 0.24, false);
        pushQuad(buckets.retaining, curOut, [curOut[0], b1, curOut[2]], [prevOut[0], b0, prevOut[2]], prevOut, 0.46, 0.45, 0.43, 0.4, true);
      }
    }
    prevIn = curIn; prevOut = curOut;
  }
  return { minAvail, maxDepth: lastDepth };
}

function makeCommercialFaces(b, f) {
  const padM = f.padMargin ?? 1.1, hw = f.lotW * 0.5 + padM, hd = f.lotD * 0.5 + padM;
  return [
    { key: 'front', pt: toW(b.x, b.z, f.cY, f.sY, 0, hd), dir: [f.sY, f.cY], halfSpan: f.lotW * 0.5, toLocal: (s, d) => [s, hd + d] },
    { key: 'back', pt: toW(b.x, b.z, f.cY, f.sY, 0, -hd), dir: [-f.sY, -f.cY], halfSpan: f.lotW * 0.5, toLocal: (s, d) => [s, -(hd + d)] },
    { key: 'right', pt: toW(b.x, b.z, f.cY, f.sY, hw, 0), dir: [f.cY, -f.sY], halfSpan: f.lotD * 0.5, toLocal: (s, d) => [hw + d, s] },
    { key: 'left', pt: toW(b.x, b.z, f.cY, f.sY, -hw, 0), dir: [-f.cY, f.sY], halfSpan: f.lotD * 0.5, toLocal: (s, d) => [-(hw + d), s] }
  ];
}

function emitFaceUnifiedCourt(buckets, b, f, fc, padY, doorSillY, padInfo, hit, clearPath, ty, nearSegs, buildings, selfIdx, carParkBounds, drivewayCorridors, stairCorridorsOut = null, walkCtx = null) {
  const doorHalf = Math.min(fc.halfSpan - 0.35, Math.max(2.1, fc.halfSpan * 0.42));
  const sA = padInfo.s0 > 0 ? -doorHalf : Math.min(-1.75, padInfo.s1 - 0.25);
  const sB = padInfo.s0 > 0 ? Math.max(1.75, padInfo.s0 + 0.25) : doorHalf;
  if (sB - sA < 1.2) return 0;
  const sMid = (sA + sB) * 0.5, gMid = ty(...toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(sMid, 1.3)));
  const courtY = Math.min(doorSillY - 0.04, Math.max(gMid + 0.12, padInfo.py));
  const res = emitCommercialCourtSlab(buckets, b, f, fc, sA, sB, courtY, padInfo.depth || 2.75, ty, nearSegs, buildings, selfIdx, carParkBounds, drivewayCorridors, walkCtx);
  recordFaceEntryObb(stairCorridorsOut, b, f, fc, sA, sB, -0.14, res.maxDepth);
  const padM = f.padMargin ?? 1.1;
  const landS0 = clamp(-1.75, sA + 0.10, sB - 1.30), landS1 = clamp(1.75, landS0 + 1.20, sB - 0.10);
  const availD = Math.min(res.minAvail, res.maxDepth);
  const landOut = emitDoorSillLanding(buckets, b, f, fc, landS0, landS1, doorSillY, courtY, padM, Math.min(0.28, availD * 0.25), stairCorridorsOut);
  emitCommercialEntrySteps(buckets, b, f, fc, landS0, landS1, doorSillY, courtY, availD, stairCorridorsOut, landOut - 0.04);
  let added = 1;
  if (hit && hit.gap > res.maxDepth + 0.15 && clearPath(fc.pt, hit.endPt)) {
    const wStart = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(0, Math.max(0.2, res.maxDepth - 0.25)));
    if (emitCommercialWalkwayMesh(buckets, wStart, hit.endPt, courtY, hit.endY, ty, COMM_WALK_HALF_W)) {
      recordWalkSegObb(stairCorridorsOut, wStart, hit.endPt, COMM_WALK_HALF_W);
      added++;
    }
  }
  return added;
}

function emitTightVergeConcreteApron(buckets, b, f, fc, halfW, dEnd, topY, ty) {
  const s0 = -halfW, s1 = halfW, d0 = -0.15, d1 = dEnd;
  const pA0 = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s0, d0)), pA1 = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s1, d0));
  const pB0 = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s0, d1)), pB1 = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s1, d1));
  const y00 = Math.max(topY, ty(pA0[0], pA0[1]) + 0.04), y01 = Math.max(topY, ty(pA1[0], pA1[1]) + 0.04);
  const y10 = Math.max(topY, ty(pB0[0], pB0[1]) + 0.04), y11 = Math.max(topY, ty(pB1[0], pB1[1]) + 0.04);
  const c0 = [pA0[0], y00, pA0[1]], c1 = [pB0[0], y10, pB0[1]], c2 = [pB1[0], y11, pB1[1]], c3 = [pA1[0], y01, pA1[1]];
  pushUpQuad(buckets.concrete, c0, c1, c2, c3, 0.67, 0.66, 0.63, 0.24);
  const sk = (a, c) => {
    const b0 = Math.min(a[1] - 0.55, ty(a[0], a[2]) - 0.50), b1 = Math.min(c[1] - 0.55, ty(c[0], c[2]) - 0.50);
    pushQuad(buckets.retaining, a, [a[0], b0, a[2]], [c[0], b1, c[2]], c, 0.48, 0.47, 0.45, 0.4, true);
  };
  sk(c0, c1); sk(c1, c2); sk(c2, c3);
}

function tryEmitStreetSidewalkEntry(buckets, b, f, fc, doorSillY, padM, ty, nearSegs, buildings, selfIdx, roadSampler, stairCorridorsOut) {
  const swHit = findSidewalkTopAlongRay(fc.pt, fc.dir, nearSegs, roadSampler, 10.5);
  if (!swHit || !swHit.onSidewalk || swHit.reach < 0.45 || swHit.reach > 10.0) return 0;
  const mid = [fc.pt[0] + fc.dir[0] * (swHit.reach * 0.45), fc.pt[1] + fc.dir[1] * (swHit.reach * 0.45)];
  if (hitsAnyBuilding(buildings, selfIdx, mid[0], mid[1], 0.40)) return 0;
  const endY = Number.isFinite(swHit.topY) ? (swHit.topY + 0.020) : sampleSidewalkJoinY(roadSampler, swHit.pt, ty, 0.12);
  const rise = doorSillY - endY;
  const availD = Math.max(0.75, swHit.reach - 0.12);
  const stepHW = clamp(fc.halfSpan * 0.34, 1.25, 1.65);
  if (swHit.gapToEdge <= 2.45) {
    const apronHW = clamp(fc.halfSpan * 0.82, stepHW + 0.45, 5.4);
    emitTightVergeConcreteApron(buckets, b, f, fc, apronHW, Math.min(swHit.reach + 0.12, swHit.gapToEdge + 0.55), endY, ty);
  }
  const landOut = emitDoorSillLanding(buckets, b, f, fc, -stepHW, stepHW, doorSillY, endY, padM, Math.min(0.24, availD * 0.22), stairCorridorsOut);
  const stepEnd = rise > MIN_COMM_RAMP_DROP
    ? emitCommercialEntrySteps(buckets, b, f, fc, -stepHW, stepHW, doorSillY, endY, availD, stairCorridorsOut, landOut - 0.04)
    : 0;
  const wStart = stepEnd > 0
    ? toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(0, Math.max(0.08, stepEnd - 0.15)))
    : [fc.pt[0] - fc.dir[0] * 0.20, fc.pt[1] - fc.dir[1] * 0.20];
  if (emitCommercialWalkwayMesh(buckets, wStart, swHit.pt, stepEnd > 0 ? endY : doorSillY, endY, ty, stepHW, roadSampler)) {
    recordWalkSegObb(stairCorridorsOut, wStart, swHit.pt, stepHW);
    return 1;
  }
  return stepEnd > 0 ? 1 : 0;
}

export function emitCommercialEntranceWalkways(buckets, b, f, padY, padInfo, ty, nearSegs, buildings, selfIdx, carParkBounds, drivewayCorridors, stairCorridorsOut = null, walkCtx = null) {
  let count = 0;
  const doorSillY = computeCommercialDoorSillY(b, padY), padM = f.padMargin ?? 1.1;
  const clearPath = (a, c) => { const mx = (a[0] + c[0]) * 0.5, mz = (a[1] + c[1]) * 0.5; return !hitsAnyBuilding(buildings, selfIdx, mx, mz, 0.45) && !pointHitsRoad(nearSegs, mx, mz, 0.35); };
  const padTarget = padInfo?.target ? resolveCommercialWalkHit(padInfo.startPt, padInfo.target, walkCtx, buildings, selfIdx, nearSegs, ty) : null;
  if (padTarget && clearPath(padInfo.startPt, padTarget.endPt)) {
    const tuckStart = [padInfo.startPt[0] - padInfo.outDir[0] * 0.22, padInfo.startPt[1] - padInfo.outDir[1] * 0.22];
    if (emitCommercialWalkwayMesh(buckets, tuckStart, padTarget.endPt, padInfo.py, padTarget.endY, ty, COMM_WALK_HALF_W)) {
      if (stairCorridorsOut) stairCorridorsOut.push(makeLocalObb(b.x, b.z, f.cY, f.sY, padInfo.lx - padInfo.hx, padInfo.lx + padInfo.hx, padInfo.lz - padInfo.hz, padInfo.lz + padInfo.hz, ENTRY_CORRIDOR_PAD));
      recordWalkSegObb(stairCorridorsOut, tuckStart, padTarget.endPt, COMM_WALK_HALF_W);
      count++;
    }
  }
  const faces = makeCommercialFaces(b, f);
  for (let i = 0; i < faces.length; i++) {
    const fc = faces[i], hasPad = Boolean(padInfo && padInfo.faceKey === fc.key && Number.isFinite(padInfo.s0) && Number.isFinite(padInfo.s1));
    const rawHit = findCommercialPavedTarget(fc.pt, fc.dir, carParkBounds, drivewayCorridors, ty, COMM_WALK_HALF_W);
    const hit = resolveCommercialWalkHit(fc.pt, rawHit, walkCtx, buildings, selfIdx, nearSegs, ty);
    if (hasPad) {
      const added = emitFaceUnifiedCourt(buckets, b, f, fc, padY, doorSillY, padInfo, hit, clearPath, ty, nearSegs, buildings, selfIdx, carParkBounds, drivewayCorridors, stairCorridorsOut, walkCtx);
      if (added > 0) { count += added; continue; }
    }
    if (!hit || hit.gap < 0.20 || !clearPath(fc.pt, hit.endPt)) {
      count += tryEmitStreetSidewalkEntry(buckets, b, f, fc, doorSillY, padM, ty, nearSegs, buildings, selfIdx, walkCtx?.roadSampler || null, stairCorridorsOut);
      continue;
    }
    const gFront = ty(...toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(0, 1.0)));
    const landY = Math.min(doorSillY - 0.04, Math.max(gFront + 0.10, hit.endY + 0.03));
    const landOut = emitDoorSillLanding(buckets, b, f, fc, -1.45, 1.45, doorSillY, landY, padM, Math.min(0.22, hit.gap * 0.22), stairCorridorsOut);
    const stepEnd = emitCommercialEntrySteps(buckets, b, f, fc, -1.45, 1.45, doorSillY, landY, hit.gap, stairCorridorsOut, landOut - 0.04);
    const startPt = stepEnd > 0 ? toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(0, Math.max(0.1, stepEnd - 0.15))) : [fc.pt[0] - fc.dir[0] * 0.25, fc.pt[1] - fc.dir[1] * 0.25];
    if (emitCommercialWalkwayMesh(buckets, startPt, hit.endPt, stepEnd > 0 ? landY : doorSillY, hit.endY, ty, COMM_WALK_HALF_W)) {
      recordWalkSegObb(stairCorridorsOut, startPt, hit.endPt, COMM_WALK_HALF_W);
      count++;
    }
  }
  return count;
}

function clampWalkEndOntoSidewalk(pStart, outDir, reach, halfW, roadSampler) {
  if (!roadSampler?.sampleSidewalkY) return [pStart[0] + outDir[0] * reach, pStart[1] + outDir[1] * reach];
  const nx = -outDir[1], nz = outDir[0];
  for (let r = reach; r >= Math.max(0.45, reach - 1.4); r -= 0.14) {
    const cx = pStart[0] + outDir[0] * r, cz = pStart[1] + outDir[1] * r;
    const yC = roadSampler.sampleSidewalkY(cx, cz);
    const yL = roadSampler.sampleSidewalkY(cx - nx * halfW, cz - nz * halfW);
    const yR = roadSampler.sampleSidewalkY(cx + nx * halfW, cz + nz * halfW);
    if (Number.isFinite(yC) && Number.isFinite(yL) && Number.isFinite(yR)) return [cx, cz];
  }
  return [pStart[0] + outDir[0] * reach, pStart[1] + outDir[1] * reach];
}

function sampleCheekSidewalkY(roadSampler, pt, ty, fallbackY) {
  const swY = roadSampler?.sampleSidewalkY ? roadSampler.sampleSidewalkY(pt[0], pt[1]) : NaN;
  if (Number.isFinite(swY)) return Math.max(swY + 0.016, ty(pt[0], pt[1]) + 0.03);
  const sbY = roadSampler?.surfaceBaryY ? roadSampler.surfaceBaryY(pt[0], pt[1]) : NaN;
  if (Number.isFinite(sbY)) return Math.max(sbY + 0.016, ty(pt[0], pt[1]) + 0.03);
  return Math.max(fallbackY, ty(pt[0], pt[1]) + 0.05);
}

function emitWalkwayApronCheekInfill(buckets, prep, g, xDir, zWalkEdge, swHit, endPt, outDir, ty, roadSampler) {
  const { cx, cz, cY, sY, w, d, plans } = prep;
  const hw = w * 0.5, sideTh = (plans || []).find(th => th && th.sideKey === xDir * 2);
  if (!sideTh) return;
  const apronNearZ = Number.isFinite(sideTh.edgeTMin) ? sideTh.edgeTMin : (sideTh.lz - (sideTh.apronHalfW || 2.6));
  const gapZ = apronNearZ - zWalkEdge;
  if (gapZ < -0.15 || gapZ > 2.65) return;
  const zW = zWalkEdge - 0.08, zA = apronNearZ + 0.22;
  const pW0 = toW(cx, cz, cY, sY, xDir * (hw - 0.22), zW);
  const pA0 = toW(cx, cz, cY, sY, xDir * (hw - 0.22), zA);
  const pStartZMid = toW(cx, cz, cY, sY, xDir * (hw - 0.18), (-d * 0.5 + zWalkEdge) * 0.5);
  const swReach = Math.max(0.55, (endPt[0] - pStartZMid[0]) * outDir[0] + (endPt[1] - pStartZMid[1]) * outDir[1]);
  const swBackFrac = clamp((swHit.gapToEdge || (swReach * 0.72)) / Math.max(0.6, swReach), 0.35, 0.85);
  const pW1 = [pW0[0] + outDir[0] * swReach, pW0[1] + outDir[1] * swReach];
  const pA1 = [pA0[0] + outDir[0] * swReach, pA0[1] + outDir[1] * swReach];
  const yW0 = sampleGridY(g, w, d, xDir * hw, zWalkEdge) + 0.016;
  const yA0 = sampleGridY(g, w, d, xDir * hw, clamp(zA, -d * 0.5, d * 0.5)) + 0.016;
  const yW1 = sampleCheekSidewalkY(roadSampler, pW1, ty, yW0);
  const yA1 = sampleCheekSidewalkY(roadSampler, pA1, ty, yA0);
  const steps = 4;
  let prevW = null, prevA = null;
  for (let i = 0; i <= steps; i++) {
    const t = i / steps, u = t * t * (3 - 2 * t);
    const wx = pW0[0] + (pW1[0] - pW0[0]) * t, wz = pW0[1] + (pW1[1] - pW0[1]) * t;
    const ax = pA0[0] + (pA1[0] - pA0[0]) * t, az = pA0[1] + (pA1[1] - pA0[1]) * t;
    const wy = i === steps ? yW1 : Math.max(yW0 + (yW1 - yW0) * u, ty(wx, wz) + 0.055);
    const ay = i === steps ? yA1 : Math.max(yA0 + (yA1 - yA0) * u, ty(ax, az) + 0.055);
    const curW = [wx, wy, wz], curA = [ax, ay, az];
    if (prevW) {
      const midT = (i - 0.5) / steps, isSw = midT >= swBackFrac - 0.05;
      const bucket = isSw ? buckets.concrete : buckets.asphalt;
      const col = isSw ? [0.64, 0.63, 0.60] : [0.185, 0.195, 0.225];
      pushUpQuad(bucket, prevW, curW, curA, prevA, col[0], col[1], col[2], isSw ? 0.24 : 0.18);
    }
    prevW = curW; prevA = curA;
  }
}

export function emitStorefrontBoulevardExtension(buckets, prep, g, zWalkEdge, ty, nearSegs, buildings, roadSampler, reg) {
  const { cx, cz, cY, sY, w, d, plans, selfIdx } = prep;
  const hw = w * 0.5, hd = d * 0.5, stripW = zWalkEdge - (-hd);
  if (stripW < 1.15 || !ty) return [];
  const zMid = (-hd + zWalkEdge) * 0.5, halfW = clamp(stripW * 0.5, 0.68, 0.84), addedObbs = [];
  for (const xDir of [1, -1]) {
    const hasSidePlan = (plans || []).some(th => th && th.sideKey === xDir * 2);
    const pStart = toW(cx, cz, cY, sY, xDir * (hw - 0.18), zMid);
    const outDir = [xDir * cY, -xDir * sY];
    const swHit = findSidewalkTopAlongRay(pStart, outDir, nearSegs, roadSampler, hasSidePlan ? 13.5 : 8.5);
    if (!swHit || swHit.reach < 0.45) continue;
    const endPt = clampWalkEndOntoSidewalk(pStart, outDir, swHit.reach, halfW, roadSampler);
    const mx = (pStart[0] + endPt[0]) * 0.5, mz = (pStart[1] + endPt[1]) * 0.5;
    if (hitsAnyBuilding(buildings, selfIdx ?? -1, mx, mz, 0.45)) continue;
    const yStart = sampleGridY(g, w, d, xDir * hw, zMid) + 0.13;
    const yEnd = Number.isFinite(swHit.topY) ? (swHit.topY + 0.020) : sampleSidewalkJoinY(roadSampler, endPt, ty, 0.12);
    if (emitCommercialWalkwayMesh(buckets, pStart, endPt, yStart, yEnd, ty, halfW, roadSampler)) {
      if (hasSidePlan) emitWalkwayApronCheekInfill(buckets, prep, g, xDir, zWalkEdge, swHit, endPt, outDir, ty, roadSampler);
      const obb = makeSegmentObb(pStart, endPt, halfW, ENTRY_CORRIDOR_PAD);
      if (obb) {
        if (reg?.entryStairCorridors) reg.entryStairCorridors.push(obb);
        addedObbs.push(obb);
      }
    }
  }
  return addedObbs;
}
