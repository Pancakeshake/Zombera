/* unity-realistic-lots-comm-entry.js - Commercial building entrance landings flush with
   the door sill, pale-concrete steps/ramps down to bollarded forecourts, and paved
   approaches connecting doorways to adjacent car parks and sidewalks. */
import {
  clamp, toW, sampleSafeY, pushQuad, pushLocalBox, sampleGridY, pointHitsRoad, hitsAnyBuilding
} from './unity-realistic-lots-details.js';
import { makeLocalObb, makeSegmentObb, pushUpQuad, pointInObb, resolveCommercialWalkHit } from './unity-realistic-lots-union.js';
import { findCommercialPavedTarget, emitCommercialWalkwayMesh } from './unity-realistic-lots-walks.js';
import { findSidewalkTopAlongRay, sampleSidewalkJoinY } from './unity-realistic-lots-sidewalk.js';
import { emitSteppedCommercialAccess } from './unity-realistic-lots-comm-stairs.js';

const ENTRY_CORRIDOR_PAD = 0.75;
const COMM_WALK_HALF_W = 1.10;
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

function emitCommercialEntrySteps(buckets, b, f, fc, s0, s1, topY, botY, availD, padM, nearSegs, buildings, selfIdx, stairCorridorsOut = null, dBase = -0.10) {
  const res = emitSteppedCommercialAccess(buckets, b, f, fc, s0, s1, topY, botY, availD, padM, nearSegs, buildings, selfIdx, stairCorridorsOut, dBase);
  if (res.useGentleRamp) {
    const dEnd = emitCommercialApproachRamp(buckets, b, f, fc, s0, s1, topY, botY, dBase, availD, stairCorridorsOut);
    return { emitted: dEnd > dBase, dEnd, footY: botY, exitPt: dEnd > dBase ? toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal((s0 + s1) * 0.5, dEnd + 0.03)) : null, sMin: s0, sMax: s1 };
  }
  return res;
}

function emitCourtSlabStrip(buckets, b, f, fc, s0, s1, dIn, courtY, targetD, ty, nearSegs, buildings, selfIdx, carParkBounds, drivewayCorridors, walkCtx) {
  if (s1 - s0 < 0.12) return { minAvail: Infinity, maxDepth: 0 };
  const slices = clamp(Math.ceil((s1 - s0) / 1.4), 1, 6);
  let minAvail = Infinity, lastDepth = 0, prevIn = null, prevOut = null;
  for (let i = 0; i <= slices; i++) {
    const s = s0 + ((s1 - s0) * i) / slices;
    const pEdge = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s, 0));
    const rawHit = findCommercialPavedTarget(pEdge, fc.dir, carParkBounds, drivewayCorridors, ty, 0.8);
    const hit = resolveCommercialWalkHit(pEdge, rawHit, walkCtx, buildings, selfIdx, nearSegs, ty);
    let outD = hit ? Math.min(targetD, Math.max(0.85, hit.gap + 0.28)) : (rawHit ? Math.min(targetD, Math.max(0.75, rawHit.gap - 0.35)) : targetD);
    while (outD > Math.max(0.75, dIn + 0.25)) {
      const wp = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s, outD));
      if (!pointHitsRoad(nearSegs, wp[0], wp[1], 0.45) && !hitsAnyBuilding(buildings, selfIdx, wp[0], wp[1], 0.45)) break;
      outD -= 0.35;
    }
    outD = pullReachOffDeck(pEdge, fc.dir, outD, walkCtx?.roadSampler);
    if (hit) minAvail = Math.min(minAvail, hit.gap);
    lastDepth = Math.max(lastDepth, outD);
    if (outD <= dIn + 0.08) { prevIn = prevOut = null; continue; }
    const pI = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s, dIn)), pO = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s, outD));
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

function emitCommercialCourtSlab(buckets, b, f, fc, s0, s1, courtY, targetD, ty, nearSegs, buildings, selfIdx, carParkBounds, drivewayCorridors, walkCtx = null, cutSpan = null) {
  if (!cutSpan) return emitCourtSlabStrip(buckets, b, f, fc, s0, s1, -0.14, courtY, targetD, ty, nearSegs, buildings, selfIdx, carParkBounds, drivewayCorridors, walkCtx);
  const c0 = clamp(cutSpan[0], s0, s1), c1 = clamp(cutSpan[1], c0, s1), dCut = Math.max(-0.14, cutSpan[2]);
  const rL = emitCourtSlabStrip(buckets, b, f, fc, s0, c0, -0.14, courtY, targetD, ty, nearSegs, buildings, selfIdx, carParkBounds, drivewayCorridors, walkCtx);
  const rM = emitCourtSlabStrip(buckets, b, f, fc, c0, c1, dCut, courtY, targetD, ty, nearSegs, buildings, selfIdx, carParkBounds, drivewayCorridors, walkCtx);
  const rR = emitCourtSlabStrip(buckets, b, f, fc, c1, s1, -0.14, courtY, targetD, ty, nearSegs, buildings, selfIdx, carParkBounds, drivewayCorridors, walkCtx);
  return { minAvail: Math.min(rL.minAvail, rM.minAvail, rR.minAvail), maxDepth: Math.max(rL.maxDepth, rM.maxDepth, rR.maxDepth) };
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
  const padM = f.padMargin ?? 1.1, targetD = padInfo.depth || 2.75;
  const landS0 = clamp(-1.75, sA + 0.10, sB - 1.30), landS1 = clamp(1.75, landS0 + 1.20, sB - 0.10);
  const footSamples = [landS0, (landS0 + landS1) * 0.5, landS1].map(s => ty(...toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s, Math.min(1.45, targetD * 0.55)))));
  const stepBaseY = Math.min(doorSillY - 0.02, Math.max(courtY, Math.max(...footSamples) + 0.095));
  const availD = hit ? Math.min(targetD, Math.max(0.85, hit.gap + 0.20)) : targetD;
  const landOut = emitDoorSillLanding(buckets, b, f, fc, landS0, landS1, doorSillY, stepBaseY, padM, Math.min(0.28, availD * 0.25), stairCorridorsOut);
  const stepRes = emitCommercialEntrySteps(buckets, b, f, fc, landS0, landS1, doorSillY, stepBaseY, availD, padM, nearSegs, buildings, selfIdx, stairCorridorsOut, landOut - 0.04);
  const cutSpan = [Math.min(landS0 - 0.13, stepRes.sMin ?? (landS0 - 0.13)), Math.max(landS1 + 0.13, stepRes.sMax ?? (landS1 + 0.13)), (stepRes.dEnd > 0 ? stepRes.dEnd : landOut) + 0.03];
  const res = emitCommercialCourtSlab(buckets, b, f, fc, sA, sB, courtY, targetD, ty, nearSegs, buildings, selfIdx, carParkBounds, drivewayCorridors, walkCtx, cutSpan);
  recordFaceEntryObb(stairCorridorsOut, b, f, fc, sA, sB, -0.14, res.maxDepth);
  let added = 1;
  if (hit && hit.gap > res.maxDepth + 0.15 && clearPath(fc.pt, hit.endPt)) {
    const wStart = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(0, Math.max(cutSpan[2], res.maxDepth - 0.25)));
    if (emitCommercialWalkwayMesh(buckets, wStart, hit.endPt, stepBaseY, hit.endY, ty, COMM_WALK_HALF_W)) {
      recordWalkSegObb(stairCorridorsOut, wStart, hit.endPt, COMM_WALK_HALF_W);
      added++;
    }
  }
  return added;
}

function emitTightVergeCheekStrip(buckets, b, f, fc, sA, sB, d0, d1, topY, maxInY, ty, roadSampler, capLeft, capRight) {
  if (sB - sA < 0.12) return;
  const slices = clamp(Math.ceil((sB - sA) / 1.85), 1, 5);
  const sk = (a, c) => {
    const b0 = Math.min(a[1] - 0.55, ty(a[0], a[2]) - 0.50), b1 = Math.min(c[1] - 0.55, ty(c[0], c[2]) - 0.50);
    pushQuad(buckets.retaining, a, [a[0], b0, a[2]], [c[0], b1, c[2]], c, 0.48, 0.47, 0.45, 0.4, true);
  };
  let prevIn = null, prevOut = null;
  for (let i = 0; i <= slices; i++) {
    const s = sA + ((sB - sA) * i) / slices;
    const pIn = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s, d0));
    const pOut = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s, d1));
    const yOut = sampleCheekSidewalkY(roadSampler, pOut, ty, topY);
    const rawIn = Math.min(maxInY, Math.max(yOut, ty(pIn[0], pIn[1]) + 0.045));
    const yIn = Math.min(rawIn, yOut + Math.max(0.06, Math.abs(d1 - d0) * 0.20));
    const cIn = [pIn[0], yIn, pIn[1]], cOut = [pOut[0], yOut, pOut[1]];
    if (prevIn) {
      pushUpQuad(buckets.concrete, prevIn, prevOut, cOut, cIn, 0.67, 0.66, 0.63, 0.24);
      const mx = (prevOut[0] + cOut[0]) * 0.5, mz = (prevOut[2] + cOut[2]) * 0.5;
      const onSw = roadSampler?.sampleSidewalkY && Number.isFinite(roadSampler.sampleSidewalkY(mx, mz));
      if (!onSw) sk(prevOut, cOut);
    }
    if (i === 0 && capLeft) sk(cIn, cOut);
    if (i === slices && capRight) sk(cOut, cIn);
    prevIn = cIn; prevOut = cOut;
  }
}

function emitTightVergeConcreteApron(buckets, b, f, fc, halfW, dEnd, cutHW, hasSteps, topY, doorSillY, ty, roadSampler) {
  const maxInY = Math.max(topY + 0.06, doorSillY - 0.04);
  if (!hasSteps || cutHW <= 0.1) {
    emitTightVergeCheekStrip(buckets, b, f, fc, -halfW, halfW, -0.15, dEnd, topY, maxInY, ty, roadSampler, true, true);
    return;
  }
  emitTightVergeCheekStrip(buckets, b, f, fc, -halfW, -cutHW, -0.15, dEnd, topY, maxInY, ty, roadSampler, true, false);
  emitTightVergeCheekStrip(buckets, b, f, fc, cutHW, halfW, -0.15, dEnd, topY, maxInY, ty, roadSampler, false, true);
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
  const landOut = emitDoorSillLanding(buckets, b, f, fc, -stepHW, stepHW, doorSillY, endY, padM, Math.min(0.24, availD * 0.22), stairCorridorsOut);
  const stepRes = rise > MIN_COMM_RAMP_DROP
    ? emitCommercialEntrySteps(buckets, b, f, fc, -stepHW, stepHW, doorSillY, endY, availD, padM, nearSegs, buildings, selfIdx, stairCorridorsOut, landOut - 0.04)
    : { emitted: false, dEnd: 0, footY: doorSillY, exitPt: null, sMin: -stepHW, sMax: stepHW };
  const stepEnd = stepRes.emitted ? stepRes.dEnd : 0;
  const tightVerge = swHit.gapToEdge <= 2.45;
  const walkHW = tightVerge && stepEnd > 0 ? stepHW + 0.13 : stepHW;
  if (tightVerge) {
    const apronHW = clamp(fc.halfSpan * 0.82, stepHW + 0.45, 5.4);
    const apronD = Math.min(swHit.reach, swHit.gapToEdge + 0.55);
    const cutSpanHW = stepRes.mode === 'parallel' ? Math.max(walkHW, Math.abs(stepRes.sMin || walkHW), Math.abs(stepRes.sMax || walkHW)) : walkHW;
    emitTightVergeConcreteApron(buckets, b, f, fc, apronHW, apronD, Math.min(apronHW, cutSpanHW), stepEnd > 0, endY, doorSillY, ty, roadSampler);
    recordFaceEntryObb(stairCorridorsOut, b, f, fc, -apronHW, apronHW, -0.15, apronD);
  }
  const wStart = stepRes.exitPt || (stepEnd > 0
    ? toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(0, stepEnd + 0.03))
    : [fc.pt[0] - fc.dir[0] * 0.20, fc.pt[1] - fc.dir[1] * 0.20]);
  const wStartY = stepEnd > 0 ? stepRes.footY : doorSillY;
  const swTarget = stepRes.mode === 'parallel'
    ? toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(stepRes.exitS || 0, Math.min(swHit.reach, (stepEnd || 1.2) + 1.2)))
    : swHit.pt;
  if (emitCommercialWalkwayMesh(buckets, wStart, swTarget, wStartY, endY, ty, stepRes.mode === 'parallel' ? 0.95 : walkHW, roadSampler)) {
    recordWalkSegObb(stairCorridorsOut, wStart, swTarget, walkHW);
    return 1;
  }
  return stepEnd > 0 ? 1 : 0;
}

function sampleLotWalkLiftY(pt, commBound, carParkBounds, ty) {
  let y = -Infinity;
  const check = cb => {
    if (!cb || !pointInObb(cb, pt[0], pt[1], 1.25)) return;
    y = Math.max(y, sampleSafeY(ty, pt[0], pt[1]) + 0.24 + 0.132);
  };
  check(commBound);
  for (let i = 0; carParkBounds && i < carParkBounds.length; i++) check(carParkBounds[i]);
  return y;
}

function emitCommercialCornerSidewalkWrap(buckets, b, f, fc, entrySpan, courtY, walkDepth, commBound, carParkBounds, ty, nearSegs, buildings, selfIdx, stairCorridorsOut, roadSampler = null) {
  if (!commBound || !entrySpan) return 0;
  const padM = f.padMargin ?? 1.1, hw = f.lotW * 0.5, hd = f.lotD * 0.5;
  const dx = commBound.cx - b.x, dz = commBound.cz - b.z;
  const clx = dx * f.cY - dz * f.sY, clz = dx * f.sY + dz * f.cY;
  const isFrontBack = fc.key === 'front' || fc.key === 'back';
  const sideSgn = isFrontBack ? (clx < -hw * 0.65 ? -1 : (clx > hw * 0.65 ? 1 : 0)) : (clz < -hd * 0.65 ? -1 : (clz > hd * 0.65 ? 1 : 0));
  if (!sideSgn) return 0;
  // Detect boulevard-facing street corner: clip cleanly to curved sidewalk without overlapping lot boulevard extension!
  const faceSwHit = findSidewalkTopAlongRay(fc.pt, fc.dir, nearSegs, roadSampler, 6.5);
  const isStreetSidewalkFace = Boolean(faceSwHit && faceSwHit.onSidewalk && faceSwHit.reach <= 5.5);
  const sCorner = sideSgn * (fc.halfSpan + padM + (isStreetSidewalkFace ? 0.32 : 2.85));
  const isWideCourt = (entrySpan[1] - entrySpan[0]) > 3.6;
  const sInner = sideSgn < 0
    ? (isWideCourt ? Math.min(entrySpan[0] + 0.04, -1.88) : (entrySpan[0] - 0.13))
    : (isWideCourt ? Math.max(entrySpan[1] - 0.04, 1.88) : (entrySpan[1] + 0.13));
  const s0 = Math.min(sCorner, sInner), s1 = Math.max(sCorner, sInner);
  if (s1 - s0 < 0.85) return 0;
  const outD = clamp(walkDepth || 2.35, 2.05, 2.75), slices = clamp(Math.ceil((s1 - s0) / 1.35), 2, 12);
  let prevIn = null, prevOut = null;
  for (let i = 0; i <= slices; i++) {
    const s = s0 + ((s1 - s0) * i) / slices;
    const pI = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s, -0.22));
    let dUse = outD;
    if (isStreetSidewalkFace) {
      const slOrig = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s, 0));
      const slHit = findSidewalkTopAlongRay(slOrig, fc.dir, nearSegs, roadSampler, 6.5);
      if (slHit && slHit.onSidewalk) dUse = clamp(slHit.reach, 0.95, Math.max(outD, slHit.gapToEdge + 0.55));
      dUse = pullReachOffDeck(slOrig, fc.dir, dUse, roadSampler);
    }
    while (dUse > 1.25) {
      const wp = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s, dUse));
      if (!pointHitsRoad(nearSegs, wp[0], wp[1], 0.45) && !hitsAnyBuilding(buildings, selfIdx, wp[0], wp[1], 0.35)) break;
      dUse -= 0.30;
    }
    const pO = toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(s, dUse));
    const lotLift = isStreetSidewalkFace ? -Infinity : Math.max(sampleLotWalkLiftY(pI, commBound, carParkBounds, ty), sampleLotWalkLiftY(pO, commBound, carParkBounds, ty));
    const swOutY = isStreetSidewalkFace ? sampleCheekSidewalkY(roadSampler, pO, ty, courtY) : NaN;
    let yOut = Number.isFinite(swOutY) ? swOutY : Math.max(courtY, lotLift, ty(pI[0], pI[1]) + 0.13, ty(pO[0], pO[1]) + 0.13);
    let yIn = Number.isFinite(swOutY) ? Math.min(Math.max(swOutY, ty(pI[0], pI[1]) + 0.06), swOutY + 0.18) : yOut;
    if (prevIn) {
      const segStep = Math.max(0.3, Math.hypot(pI[0] - prevIn[0], pI[1] - prevIn[2])) * 0.22;
      yIn = clamp(yIn, prevIn[1] - segStep, prevIn[1] + segStep);
      yOut = clamp(yOut, prevOut[1] - segStep, prevOut[1] + segStep);
    }
    const curIn = [pI[0], yIn, pI[1]], curOut = [pO[0], yOut, pO[1]];
    if (prevIn) {
      pushUpQuad(buckets.concrete, prevIn, prevOut, curOut, curIn, isStreetSidewalkFace ? 0.69 : 0.73, isStreetSidewalkFace ? 0.68 : 0.72, isStreetSidewalkFace ? 0.65 : 0.69, 0.24);
      const mx = (prevOut[0] + curOut[0]) * 0.5, mz = (prevOut[2] + curOut[2]) * 0.5;
      const onSw = isStreetSidewalkFace && roadSampler?.sampleSidewalkY && Number.isFinite(roadSampler.sampleSidewalkY(mx, mz));
      if (!onSw) {
        const b0 = Math.min(prevOut[1] - 0.45, ty(prevOut[0], prevOut[2]) - 0.50), b1 = Math.min(curOut[1] - 0.45, ty(curOut[0], curOut[2]) - 0.50);
        const cy = (curOut[2] - prevIn[2]) * (curIn[0] - prevIn[0]) - (curOut[0] - prevIn[0]) * (curIn[2] - prevIn[2]);
        if (cy >= 0) pushQuad(buckets.retaining, prevOut, [prevOut[0], b0, prevOut[2]], [curOut[0], b1, curOut[2]], curOut, 0.54, 0.53, 0.51, 0.4, true);
        else pushQuad(buckets.retaining, curOut, [curOut[0], b1, curOut[2]], [prevOut[0], b0, prevOut[2]], prevOut, 0.54, 0.53, 0.51, 0.4, true);
      }
    }
    prevIn = curIn; prevOut = curOut;
  }
  recordFaceEntryObb(stairCorridorsOut, b, f, fc, s0, s1, -0.22, outD);
  return 1;
}

export function emitCommercialEntranceWalkways(buckets, b, f, padY, padInfo, ty, nearSegs, buildings, selfIdx, carParkBounds, drivewayCorridors, stairCorridorsOut = null, walkCtx = null) {
  let count = 0;
  const doorSillY = computeCommercialDoorSillY(b, padY), padM = f.padMargin ?? 1.1;
  const selfComm = (carParkBounds || []).find(cb => cb && cb.lotId === 'comm-' + selfIdx) || null;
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
      if (added > 0) {
        if (selfComm) {
          const doorHalf = Math.min(fc.halfSpan - 0.35, Math.max(2.1, fc.halfSpan * 0.42));
          const sA = padInfo.s0 > 0 ? -doorHalf : Math.min(-1.75, padInfo.s1 - 0.25);
          const sB = padInfo.s0 > 0 ? Math.max(1.75, padInfo.s0 + 0.25) : doorHalf;
          const gMid = ty(...toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal((sA + sB) * 0.5, 1.3)));
          const courtY = Math.min(doorSillY - 0.04, Math.max(gMid + 0.12, padInfo.py));
          count += emitCommercialCornerSidewalkWrap(buckets, b, f, fc, [sA, sB], courtY, padInfo.depth || 2.45, selfComm, carParkBounds, ty, nearSegs, buildings, selfIdx, stairCorridorsOut, walkCtx?.roadSampler || null);
        }
        count += added; continue;
      }
    }
    if (!hit || hit.gap < 0.20 || !clearPath(fc.pt, hit.endPt)) {
      const stAdded = tryEmitStreetSidewalkEntry(buckets, b, f, fc, doorSillY, padM, ty, nearSegs, buildings, selfIdx, walkCtx?.roadSampler || null, stairCorridorsOut);
      if (stAdded > 0 && selfComm) {
        const stepHW = clamp(fc.halfSpan * 0.34, 1.25, 1.65);
        const gSt = ty(...toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(0, 1.1)));
        count += emitCommercialCornerSidewalkWrap(buckets, b, f, fc, [-stepHW, stepHW], Math.min(doorSillY - 0.04, gSt + 0.14), 2.35, selfComm, carParkBounds, ty, nearSegs, buildings, selfIdx, stairCorridorsOut, walkCtx?.roadSampler || null);
      }
      count += stAdded;
      continue;
    }
    const gFront = Math.max(
      ty(...toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(-1.45, 1.0))),
      ty(...toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(0, 1.0))),
      ty(...toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(1.45, 1.0)))
    );
    const landY = Math.min(doorSillY - 0.04, Math.max(gFront + 0.10, hit.endY + 0.03));
    const landOut = emitDoorSillLanding(buckets, b, f, fc, -1.45, 1.45, doorSillY, landY, padM, Math.min(0.22, hit.gap * 0.22), stairCorridorsOut);
    const stepRes = emitCommercialEntrySteps(buckets, b, f, fc, -1.45, 1.45, doorSillY, landY, hit.gap, padM, nearSegs, buildings, selfIdx, stairCorridorsOut, landOut - 0.04);
    const stepEnd = stepRes.emitted ? stepRes.dEnd : 0;
    const startPt = stepRes.exitPt || (stepEnd > 0 ? toW(b.x, b.z, f.cY, f.sY, ...fc.toLocal(0, stepEnd + 0.03)) : [fc.pt[0] - fc.dir[0] * 0.25, fc.pt[1] - fc.dir[1] * 0.25]);
    if (emitCommercialWalkwayMesh(buckets, startPt, hit.endPt, stepEnd > 0 ? stepRes.footY : doorSillY, hit.endY, ty, COMM_WALK_HALF_W)) {
      recordWalkSegObb(stairCorridorsOut, startPt, hit.endPt, COMM_WALK_HALF_W);
      if (selfComm) count += emitCommercialCornerSidewalkWrap(buckets, b, f, fc, [-1.45, 1.45], landY, 2.35, selfComm, carParkBounds, ty, nearSegs, buildings, selfIdx, stairCorridorsOut, walkCtx?.roadSampler || null);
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

function pullReachOffDeck(pIn, outDir, reach, roadSampler) {
  if (!roadSampler?.sampleDeckY) return reach;
  const hitsDeck = d => {
    const px = pIn[0] + outDir[0] * d, pz = pIn[1] + outDir[1] * d;
    return Number.isFinite(roadSampler.sampleDeckY(px, pz)) && !(roadSampler.sampleSidewalkY && Number.isFinite(roadSampler.sampleSidewalkY(px, pz)));
  };
  let r = reach;
  while (r > 0.45 && (hitsDeck(r) || hitsDeck(Math.max(0.2, r - 0.35)))) r -= 0.14;
  return r;
}

function emitUnifiedCurvedBoulevardSeam(buckets, prep, g, xDir, zWalkEdge, sideTh, outDir, nearSegs, ty, roadSampler, buildings = null) {
  const { cx, cz, cY, sY, w, d, selfIdx } = prep, hw = w * 0.5, hd = d * 0.5;
  const apronNearZ = sideTh ? (Number.isFinite(sideTh.edgeTMin) ? sideTh.edgeTMin : (sideTh.lz - (sideTh.apronHalfW || 2.6))) : zWalkEdge;
  const zMax = sideTh && apronNearZ >= zWalkEdge - 0.15 && apronNearZ <= zWalkEdge + 2.85 ? (apronNearZ + 0.14) : zWalkEdge;
  const extPt = prep.kind === 'commercial' ? toW(cx, cz, cY, sY, xDir * (hw - 0.22), -hd - 1.18) : null;
  const zMin = (extPt && !hitsAnyBuilding(buildings, selfIdx ?? -1, extPt[0], extPt[1], 0.15)) ? (-hd - 1.24) : (-hd - 0.04);
  const nZ = clamp(Math.ceil((zMax - zMin) / 0.80), 4, 9), nU = 4, rows = [];
  for (let iz = 0; iz <= nZ; iz++) {
    const lz = zMin + ((zMax - zMin) * iz) / nZ, pIn = toW(cx, cz, cY, sY, xDir * (hw - (lz < -hd ? 0.52 : 0.18)), lz);
    const slHit = findSidewalkTopAlongRay(pIn, outDir, nearSegs, roadSampler, 13.5);
    if (!slHit || slHit.reach < 0.35) return null;
    const reach = pullReachOffDeck(pIn, outDir, clamp(slHit.reach, 0.45, slHit.gapToEdge + 0.62), roadSampler);
    const pOut = [pIn[0] + outDir[0] * reach, pIn[1] + outDir[1] * reach];
    const inWalkLift = lz <= zWalkEdge ? 0.115 : (0.115 * clamp(1 - (lz - zWalkEdge) / Math.max(0.25, zMax - zWalkEdge), 0, 1) + 0.018);
    const gInY = sampleGridY(g, w, d, xDir * hw, clamp(lz, -hd, hd)) + inWalkLift;
    const yOut = sampleCheekSidewalkY(roadSampler, pOut, ty, gInY), swInY = Math.min(Math.max(yOut, ty(pIn[0], pIn[1]) + 0.06), yOut + 0.18);
    const yIn = lz < -hd ? (gInY + (swInY - gInY) * clamp((-hd - lz) / 1.15, 0, 1)) : gInY;
    const swBackFrac = clamp((slHit.gapToEdge || reach * 0.70) / Math.max(0.5, reach), 0.32, 0.86), pts = [];
    for (let iu = 0; iu <= nU; iu++) {
      const t = iu / nU, u = t * t * (3 - 2 * t), wx = pIn[0] + (pOut[0] - pIn[0]) * t, wz = pIn[1] + (pOut[1] - pIn[1]) * t;
      pts.push([wx, iu === nU ? yOut : Math.max(yIn + (yOut - yIn) * u, ty(wx, wz) + 0.048), wz]);
    }
    rows.push({ lz, swBackFrac, pts });
  }
  for (let iz = 0; iz < rows.length - 1; iz++) {
    const rA = rows[iz], rB = rows[iz + 1], midZ = (rA.lz + rB.lz) * 0.5, swF = (rA.swBackFrac + rB.swBackFrac) * 0.5;
    for (let iu = 0; iu < nU; iu++) {
      const isCheekAsph = sideTh && midZ > zWalkEdge + 0.12 && (iu + 0.5) / nU < Math.min(0.95, swF + 0.10);
      const col = isCheekAsph ? [0.185, 0.195, 0.225] : [0.69, 0.68, 0.65];
      pushUpQuad(isCheekAsph ? buckets.asphalt : buckets.concrete, rA.pts[iu], rA.pts[iu + 1], rB.pts[iu + 1], rB.pts[iu], col[0], col[1], col[2], isCheekAsph ? 0.18 : 0.24);
    }
  }
  const midRow = rows[rows.length >> 1];
  return [midRow.pts[0], midRow.pts[nU]];
}

export function emitStorefrontBoulevardExtension(buckets, prep, g, zWalkEdge, ty, nearSegs, buildings, roadSampler, reg) {
  const { cx, cz, cY, sY, w, d, plans, selfIdx } = prep;
  const hw = w * 0.5, hd = d * 0.5, stripW = zWalkEdge - (-hd);
  if (stripW < 1.15 || !ty) return [];
  const zMid = (-hd + zWalkEdge) * 0.5, halfW = clamp(stripW * 0.5, 0.68, 0.84), addedObbs = [];
  for (const xDir of [1, -1]) {
    const sideTh = (plans || []).find(th => th && th.sideKey === xDir * 2) || null;
    const pStart = toW(cx, cz, cY, sY, xDir * (hw - 0.18), zMid), outDir = [xDir * cY, -xDir * sY];
    const swHit = findSidewalkTopAlongRay(pStart, outDir, nearSegs, roadSampler, sideTh ? 13.5 : 8.5);
    if (!swHit || swHit.reach < 0.45) continue;
    const endPt = clampWalkEndOntoSidewalk(pStart, outDir, swHit.reach, halfW, roadSampler);
    if (hitsAnyBuilding(buildings, selfIdx ?? -1, (pStart[0] + endPt[0]) * 0.5, (pStart[1] + endPt[1]) * 0.5, 0.45)) continue;
    const curved = sideTh ? emitUnifiedCurvedBoulevardSeam(buckets, prep, g, xDir, zWalkEdge, sideTh, outDir, nearSegs, ty, roadSampler, buildings) : null;
    const ok = Boolean(curved) || emitCommercialWalkwayMesh(buckets, pStart, endPt, sampleGridY(g, w, d, xDir * hw, zMid) + 0.13, Number.isFinite(swHit.topY) ? (swHit.topY + 0.020) : sampleSidewalkJoinY(roadSampler, endPt, ty, 0.12), ty, halfW, roadSampler);
    if (ok) {
      const obb = makeSegmentObb(pStart, endPt, halfW, ENTRY_CORRIDOR_PAD);
      if (obb) { if (reg?.entryStairCorridors) reg.entryStairCorridors.push(obb); addedObbs.push(obb); }
    }
  }
  return addedObbs;
}
