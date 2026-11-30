/* unity-realistic-lots-ada-path.js - Continuous level pale-concrete perimeter footpath,
   flush ADA curb-cut ramp & yellow tactile strip backing grass-edge accessible bays. */
import {
  clamp, toW, pushQuad, sampleGridY, nearestRoad, pointHitsRoad, hitsAnyBuilding, pointInCorridors
} from './unity-realistic-lots-details.js';
import { pushUpQuad, pointInObb } from './unity-realistic-lots-union.js';
import { emitCommercialWalkwayMesh } from './unity-realistic-lots-walks.js';
import { findSidewalkTopAlongRay, sampleSidewalkJoinY } from './unity-realistic-lots-sidewalk.js';

const FOOTPATH_WIDTH = 1.65;
const FOOTPATH_HALF_W = FOOTPATH_WIDTH * 0.5;
const FOOTPATH_COL = [0.72, 0.71, 0.68];
const FOOTPATH_BEVEL_COL = [0.61, 0.60, 0.57];
const RAMP_COL = [0.75, 0.74, 0.71];
const TACTILE_YELLOW = [0.92, 0.78, 0.18];

function hitsOtherLot(wx, wz, allBounds, selfLotId, pad = 0.08) {
  for (let i = 0; allBounds && i < allBounds.length; i++) {
    const b = allBounds[i];
    if (b && b.lotId !== selfLotId && pointInObb(b, wx, wz, pad)) return b;
  }
  return null;
}

function isOuterPointClear(wx, wz, ctx, selfLotId, allowRoadAtEnd = false) {
  if (hitsAnyBuilding(ctx?.buildings, -1, wx, wz, 0.38)) return false;
  if (!allowRoadAtEnd && pointHitsRoad(ctx?.nearSegs, wx, wz, 0.25)) return false;
  if (hitsOtherLot(wx, wz, ctx?.allBounds, selfLotId, 0.06)) return false;
  return true;
}

function isSegmentClearOuter(a, b, ctx, selfLotId, allowRoadAtEnd = false, allowLotAtEnd = false) {
  const len = Math.hypot(b[0] - a[0], b[1] - a[1]);
  const steps = clamp(Math.ceil(len / 1.4), 2, 16);
  for (let s = 1; s <= steps; s++) {
    const f = s / steps, px = a[0] + (b[0] - a[0]) * f, pz = a[1] + (b[1] - a[1]) * f, isLast = s === steps;
    if (hitsAnyBuilding(ctx?.buildings, -1, px, pz, 0.38)) return false;
    if (!(allowRoadAtEnd && isLast) && pointHitsRoad(ctx?.nearSegs, px, pz, 0.25)) return false;
    if (!(allowLotAtEnd && isLast) && hitsOtherLot(px, pz, ctx?.allBounds, selfLotId, 0.06)) return false;
  }
  return true;
}

function computeApronFlankWalkway(elbowPt, th, flankSign, ctx, selfLotId) {
  const { roadSampler } = ctx || {};
  const r = th.road;
  const baseHw = Math.max(2.4, r?.hw || 3.5);
  const carHw = roadSampler?.findEdgeOffset
    ? roadSampler.findEdgeOffset(th.rx, th.rz, th.rnx, th.rnz, th.rtx, th.rtz, baseHw)
    : baseHw;
  const hasVerge = roadSampler?.hasVergeAt
    ? roadSampler.hasVergeAt(th.rx, th.rz, th.rnx, th.rnz, carHw)
    : (carHw <= 3.35);
  const walkOutD = roadSampler?.findWalkOuterOffset
    ? roadSampler.findWalkOuterOffset(th.rx, th.rz, th.rnx, th.rnz, carHw, hasVerge)
    : (hasVerge ? 2.45 : 2.20);
  const swOff = Math.max(0.85, walkOutD - 0.55);
  const latOff = (th.apronHalfW || 2.6) + FOOTPATH_HALF_W + 0.14;
  const swPt = [
    th.curbCx + th.rnx * swOff + th.rtx * (flankSign * latOff),
    th.curbCz + th.rnz * swOff + th.rtz * (flankSign * latOff)
  ];
  if (Math.hypot(swPt[0] - elbowPt[0], swPt[1] - elbowPt[1]) > 24.0) return null;
  if (!isSegmentClearOuter(elbowPt, swPt, ctx, selfLotId, true)) return null;
  return [elbowPt, swPt];
}

function findSameSideApronTarget(prep, aisleX, headSign, xDir, ctx) {
  const { cx, cz, cY, sY, w, d, lotId, plans } = prep;
  const hw = w * 0.5, hd = d * 0.5, zOut = headSign * (hd + FOOTPATH_HALF_W);
  let best = null;
  for (let i = 0; plans && i < plans.length; i++) {
    const th = plans[i];
    if (!th || th.sideKey !== headSign) continue;
    const tMin = Number.isFinite(th.edgeTMin) ? th.edgeTMin : (th.lx - (th.apronHalfW || 2.6));
    const tMax = Number.isFinite(th.edgeTMax) ? th.edgeTMax : (th.lx + (th.apronHalfW || 2.6));
    const nearEdgeX = xDir > 0 ? tMin : tMax;
    if (xDir * (nearEdgeX - aisleX) < 0.8) continue;
    const xElbow = clamp(nearEdgeX - xDir * (FOOTPATH_HALF_W + 0.14), -hw + 0.35, hw - 0.35);
    const pA = toW(cx, cz, cY, sY, aisleX, zOut), pB = toW(cx, cz, cY, sY, xElbow, zOut);
    if (!isSegmentClearOuter(pA, pB, ctx, lotId, false)) continue;
    const flankVec = [pB[0] - th.edgePt[0], pB[1] - th.edgePt[1]];
    const flankSign = (flankVec[0] * th.rtx + flankVec[1] * th.rtz) >= 0 ? 1 : -1;
    const flankPts = computeApronFlankWalkway(pB, th, flankSign, ctx, lotId);
    const xCurbEnd = flankPts ? xElbow : clamp(nearEdgeX + xDir * 0.28, -hw, hw);
    const dist = Math.abs(xCurbEnd - aisleX) + (flankPts ? Math.hypot(flankPts[1][0] - pB[0], flankPts[1][1] - pB[1]) * 0.4 : 2.5);
    if (!best || dist < best.score) {
      best = { xCurbEnd, connectorPts: flankPts, targetKind: flankPts ? 'apron-sidewalk' : 'apron-edge', score: dist };
    }
  }
  return best;
}

function findCorridorApronHit(px, pz, ctx) {
  const list = ctx?.allPreCorridors;
  if (!list || !list.length) return null;
  for (let i = 0; i < list.length; i++) {
    const c = list[i];
    if (!c || !c.isApron || c.isSwept) continue;
    if (pointInCorridors([c], px, pz, 0.45)) return c;
  }
  return null;
}

function resolveRoadSidewalkHit(px, pz, aisleX, xDir, dRun, minCornerRun, xOutDir, prep, zOut, ctx) {
  const { cx, cz, cY, sY, w } = prep, hw = w * 0.5;
  const rayHit = findSidewalkTopAlongRay([px - xOutDir[0] * 1.0, pz - xOutDir[1] * 1.0], xOutDir, ctx?.nearSegs, ctx?.roadSampler, 3.8);
  if (rayHit && rayHit.onSidewalk) {
    const xCurbEnd = clamp(aisleX + xDir * Math.min(dRun, minCornerRun), -hw, hw);
    const elbow = toW(cx, cz, cY, sY, xCurbEnd, zOut);
    const conn = Math.hypot(rayHit.pt[0] - elbow[0], rayHit.pt[1] - elbow[1]) >= 0.45 ? [elbow, rayHit.pt] : null;
    return { xCurbEnd, connectorPts: conn, swTopY: rayHit.topY, targetKind: 'street-sidewalk', score: dRun + 0.8 };
  }
  const r = nearestRoad(ctx?.nearSegs, px, pz, 6.0);
  if (!r) return null;
  const baseHw = Math.max(2.4, r.hw);
  const carHw = ctx?.roadSampler?.findEdgeOffset
    ? ctx.roadSampler.findEdgeOffset(r.x, r.z, -xOutDir[0], -xOutDir[1], xOutDir[1], -xOutDir[0], baseHw)
    : baseHw;
  if (r.dist > carHw + 1.85) return null;
  const vx = px - r.x, vz = pz - r.z, vLen = Math.max(1e-4, Math.hypot(vx, vz));
  const swPt = [r.x + (vx / vLen) * (carHw + 1.15), r.z + (vz / vLen) * (carHw + 1.15)];
  const xCurbEnd = clamp(aisleX + xDir * Math.min(dRun, minCornerRun), -hw, hw);
  const elbow = toW(cx, cz, cY, sY, xCurbEnd, zOut);
  const conn = Math.hypot(swPt[0] - elbow[0], swPt[1] - elbow[1]) >= 0.45 ? [elbow, swPt] : null;
  return { xCurbEnd, connectorPts: conn, swTopY: ctx?.roadSampler?.sampleSidewalkY?.(swPt[0], swPt[1]) ?? NaN, targetKind: 'street-sidewalk', score: dRun + 1.0 };
}

function marchOuterEdgeToTarget(prep, aisleX, headSign, xDir, ctx) {
  const { cx, cz, cY, sY, w, d, lotId } = prep;
  const hw = w * 0.5, hd = d * 0.5, zOut = headSign * (hd + FOOTPATH_HALF_W);
  const startPt = toW(cx, cz, cY, sY, aisleX, zOut);
  const xOutDir = [xDir * cY, -xDir * sY];
  const minCornerRun = Math.max(0.5, hw - xDir * aisleX), maxRun = minCornerRun + 14.0;
  for (let dRun = 1.2; dRun <= maxRun; dRun += 1.0) {
    const px = startPt[0] + xOutDir[0] * dRun, pz = startPt[1] + xOutDir[1] * dRun;
    if (hitsAnyBuilding(ctx?.buildings, -1, px, pz, 0.35)) return null;
    if (findCorridorApronHit(px, pz, ctx)) {
      const xCurbEnd = clamp(aisleX + xDir * Math.min(dRun, minCornerRun), -hw, hw);
      const elbow = toW(cx, cz, cY, sY, xCurbEnd, zOut), endPt = [px + xOutDir[0] * 0.35, pz + xOutDir[1] * 0.35];
      return { xCurbEnd, connectorPts: Math.hypot(endPt[0] - elbow[0], endPt[1] - elbow[1]) >= 0.45 ? [elbow, endPt] : null, targetKind: 'adjacent-apron', score: dRun + 0.5 };
    }
    const roadHit = resolveRoadSidewalkHit(px, pz, aisleX, xDir, dRun, minCornerRun, xOutDir, prep, zOut, ctx);
    if (roadHit) return roadHit;
    const hitB = hitsOtherLot(px, pz, ctx?.allBounds, lotId, 0.16);
    if (hitB) {
      if (!String(hitB.lotId || '').startsWith('comm-')) return null;
      const xCurbEnd = clamp(aisleX + xDir * Math.min(dRun, minCornerRun), -hw, hw);
      return { xCurbEnd, connectorPts: [toW(cx, cz, cY, sY, xCurbEnd, zOut), [px + xOutDir[0] * 0.45, pz + xOutDir[1] * 0.45]], targetKind: 'adjacent-storefront', score: dRun + 1.5 };
    }
  }
  return null;
}

function tryTrimBackingSpan(prep, xMinRaw, xMaxRaw, ax0, ax1, xCurbEnd, zOut, ctx, allowLotAtEnd) {
  const { cx, cz, cY, sY, w, lotId } = prep, hw = w * 0.5;
  const pMin = toW(cx, cz, cY, sY, xMinRaw, zOut), pMax = toW(cx, cz, cY, sY, xMaxRaw, zOut);
  if (isSegmentClearOuter(pMin, pMax, ctx, lotId, false, allowLotAtEnd)) return [xMinRaw, xMaxRaw];
  const xMinAlt = clamp(Math.min(ax0, xCurbEnd), -hw, hw), xMaxAlt = clamp(Math.max(ax1, xCurbEnd), -hw, hw);
  const qMin = toW(cx, cz, cY, sY, xMinAlt, zOut), qMax = toW(cx, cz, cY, sY, xMaxAlt, zOut);
  if (isSegmentClearOuter(qMin, qMax, ctx, lotId, false, allowLotAtEnd)) return [xMinAlt, xMaxAlt];
  return null;
}

export function planAdaPerimeterFootpath(prep, pair, rp, ctx) {
  if (!prep || !pair?.aisle || !rp) return null;
  const { cx, cz, cY, sY, w, d, lotId } = prep;
  const hw = w * 0.5, hd = d * 0.5, headSign = rp.backAtZ1 ? 1 : -1;
  const zBack = rp.backAtZ1 ? rp.sz1 : rp.sz0;
  if (Math.abs(zBack - headSign * hd) > 1.25) return null;
  const stallHw = rp.stallW * 0.5;
  const ax0 = pair.aisle.sx - stallHw, ax1 = pair.aisle.sx + stallHw;
  const zOut = headSign * (hd + FOOTPATH_HALF_W);
  const headOut = toW(cx, cz, cY, sY, pair.aisle.sx, zOut);
  if (!isOuterPointClear(headOut[0], headOut[1], ctx, lotId, false)) return null;
  let adaLo = ax0, adaHi = ax1;
  for (const s of (pair.ada || [])) {
    adaLo = Math.min(adaLo, s.sx - stallHw);
    adaHi = Math.max(adaHi, s.sx + stallHw);
  }
  let best = null;
  for (const xDir of [1, -1]) {
    const cand = findSameSideApronTarget(prep, pair.aisle.sx, headSign, xDir, ctx)
      || marchOuterEdgeToTarget(prep, pair.aisle.sx, headSign, xDir, ctx);
    if (cand && (!best || cand.score < best.score)) best = { ...cand, xDir };
  }
  if (!best) return null;
  const xMinRaw = clamp(Math.min(adaLo - 0.25, best.xCurbEnd), -hw, hw);
  const xMaxRaw = clamp(Math.max(adaHi + 0.25, best.xCurbEnd), -hw, hw);
  const allowLotEnd = best.targetKind === 'adjacent-storefront' || best.targetKind === 'adjacent-apron';
  const span = tryTrimBackingSpan(prep, xMinRaw, xMaxRaw, ax0, ax1, best.xCurbEnd, zOut, ctx, allowLotEnd);
  if (!span || span[1] - span[0] < 2.0) return null;
  const [xMin, xMax] = span;
  const headIn = toW(cx, cz, cY, sY, pair.aisle.sx, zBack);
  const spanMin = ax0 + 0.14, spanMax = ax1 - 0.14;
  const curbBreak = {
    x0: headIn[0], z0: headIn[1], x1: headOut[0], z1: headOut[1],
    halfW: 1.18, breakWidth: spanMax - spanMin,
    lotId, sideKey: headSign, spanMin, spanMax,
    kind: 'ada-perim-ramp', isCurbBreakOnly: true
  };
  return {
    headSign, xDir: best.xDir, ax0, ax1, zBack, xMin, xMax,
    zInner: headSign * hd, zOuter: headSign * (hd + FOOTPATH_WIDTH),
    connectorPts: best.connectorPts || null,
    swTopY: best.swTopY ?? NaN,
    roadSampler: ctx?.roadSampler || null,
    targetKind: best.targetKind,
    curbBreak,
    joinedMin: best.xDir < 0,
    joinedMax: best.xDir > 0
  };
}

function tryExtendAlongCurb(host, targetPt, nearSegs, buildings) {
  const { prep, pf, freeSide } = host;
  const dx = targetPt[0] - prep.cx, dz = targetPt[1] - prep.cz;
  const lx = dx * prep.cY - dz * prep.sY, lz = dx * prep.sY + dz * prep.cY;
  const hw = prep.w * 0.5, zMid = pf.headSign * (prep.d * 0.5 + FOOTPATH_HALF_W);
  if (Math.abs(lz - zMid) > 1.9 || lx < -hw - 0.65 || lx > hw + 0.65) return false;
  const newX = clamp(lx, -hw, hw);
  if (freeSide === 'min' && newX >= pf.xMin - 0.25) return false;
  if (freeSide === 'max' && newX <= pf.xMax + 0.25) return false;
  const fromPt = toW(prep.cx, prep.cz, prep.cY, prep.sY, freeSide === 'min' ? pf.xMin : pf.xMax, zMid);
  const toPt = toW(prep.cx, prep.cz, prep.cY, prep.sY, newX, zMid);
  if (!isSegmentClearOuter(fromPt, toPt, { nearSegs, buildings, allBounds: null }, prep.lotId, false, true)) return false;
  if (freeSide === 'min') { pf.xMin = newX; pf.joinedMin = true; }
  else { pf.xMax = newX; pf.joinedMax = true; }
  return true;
}

export function linkAdjacentAdaFootpaths(carParkPreps, nearSegs, buildings) {
  const entries = [];
  for (let p = 0; carParkPreps && p < carParkPreps.length; p++) {
    const prep = carParkPreps[p], rows = prep.carParkPlan?.rowPlans || [];
    for (let r = 0; r < rows.length; r++) {
      for (const pair of (rows[r].ada?.pairs || [])) {
        const pf = pair.route?.perimFootpath;
        if (!pf) continue;
        const zMid = pf.headSign * (prep.d * 0.5 + FOOTPATH_HALF_W);
        const freeSide = pf.xDir > 0 ? 'min' : 'max';
        const freeX = freeSide === 'min' ? pf.xMin : pf.xMax;
        entries.push({ prep, pf, freeSide, freePt: toW(prep.cx, prep.cz, prep.cY, prep.sY, freeX, zMid) });
      }
    }
  }
  for (let i = 0; i < entries.length; i++) {
    const a = entries[i];
    if ((a.freeSide === 'min' && a.pf.joinedMin) || (a.freeSide === 'max' && a.pf.joinedMax)) continue;
    let best = null, bestD = 9.5;
    for (let j = 0; j < entries.length; j++) {
      if (i === j || entries[j].prep.lotId === a.prep.lotId) continue;
      const b = entries[j], d = Math.hypot(b.freePt[0] - a.freePt[0], b.freePt[1] - a.freePt[1]);
      if (d < bestD) { bestD = d; best = b; }
    }
    if (!best) continue;
    const extB = tryExtendAlongCurb(best, a.freePt, nearSegs, buildings);
    const extA = !extB && tryExtendAlongCurb(a, best.freePt, nearSegs, buildings);
    if (extB || extA) {
      if (a.freeSide === 'min') { a.pf.joinedMin = true; a.pf.joinPartnerMin = best.prep; }
      else { a.pf.joinedMax = true; a.pf.joinPartnerMax = best.prep; }
      if (best.freeSide === 'min') { best.pf.joinedMin = true; best.pf.joinPartnerMin = a.prep; }
      else { best.pf.joinedMax = true; best.pf.joinPartnerMax = a.prep; }
    } else if (isSegmentClearOuter(a.freePt, best.freePt, { nearSegs, buildings, allBounds: null }, a.prep.lotId, false, true)) {
      a.pf.crossBridge = [a.freePt, best.freePt];
      if (a.freeSide === 'min') a.pf.joinedMin = true; else a.pf.joinedMax = true;
      if (best.freeSide === 'min') best.pf.joinedMin = true; else best.pf.joinedMax = true;
    }
  }
}

function resolvePreferredWalkDir(pf) {
  if (!pf) return 0;
  if (pf.joinPartnerMin && !pf.joinPartnerMax) return -1;
  if (pf.joinPartnerMax && !pf.joinPartnerMin) return 1;
  return pf.xDir || 0;
}

export function alignAdaPairsToWalkways(carParkPreps) {
  for (let p = 0; carParkPreps && p < carParkPreps.length; p++) {
    const prep = carParkPreps[p], rows = prep.carParkPlan?.rowPlans || [];
    for (let r = 0; r < rows.length; r++) {
      const rp = rows[r], hw = rp.stallW * 0.5;
      for (const pair of (rp.ada?.pairs || [])) {
        const pf = pair.route?.perimFootpath;
        if (!pf || pair.ada?.length !== 1 || !pair.aisle || pair.route?.kind === 'walkway-crosswalk') continue;
        const walkDir = resolvePreferredWalkDir(pf);
        if (!walkDir || (pair.aisle.sx - pair.ada[0].sx) * walkDir >= 0) continue;
        const oldAda = pair.ada[0], oldAisle = pair.aisle;
        rp.ada.adaSet.delete(oldAda.i); rp.ada.adaSet.add(oldAisle.i);
        rp.ada.aisleSet.delete(oldAisle.i); rp.ada.aisleSet.add(oldAda.i);
        pair.ada = [oldAisle]; pair.aisle = oldAda;
        const ax0 = oldAda.sx - hw, ax1 = oldAda.sx + hw;
        pf.ax0 = ax0; pf.ax1 = ax1;
        pair.route.ax0 = ax0; pair.route.ax1 = ax1;
        if (pf.curbBreak) {
          const zOut = pf.headSign * (prep.d * 0.5 + FOOTPATH_HALF_W);
          const hIn = toW(prep.cx, prep.cz, prep.cY, prep.sY, oldAda.sx, pf.zBack);
          const hOut = toW(prep.cx, prep.cz, prep.cY, prep.sY, oldAda.sx, zOut);
          pf.curbBreak.x0 = hIn[0]; pf.curbBreak.z0 = hIn[1];
          pf.curbBreak.x1 = hOut[0]; pf.curbBreak.z1 = hOut[1];
          pf.curbBreak.spanMin = ax0 + 0.14; pf.curbBreak.spanMax = ax1 - 0.14;
        }
      }
    }
  }
}

function samplePartnerTopY(partnerPrep, wx, wz, ty) {
  if (!partnerPrep?.grid) return NaN;
  const dx = wx - partnerPrep.cx, dz = wz - partnerPrep.cz;
  const lx = clamp(dx * partnerPrep.cY - dz * partnerPrep.sY, -partnerPrep.w * 0.5, partnerPrep.w * 0.5);
  const lz = clamp(dx * partnerPrep.sY + dz * partnerPrep.cY, -partnerPrep.d * 0.5, partnerPrep.d * 0.5);
  return Math.max(sampleGridY(partnerPrep.grid, partnerPrep.w, partnerPrep.d, lx, lz) + 0.106, ty(wx, wz) + 0.09);
}

function emitFreeEndTaper(buckets, cx, cz, cY, sY, st, lx, endDir, zInner, zOuter, headSign, ty) {
  const xTip = lx + endDir * 0.34;
  const pTi = toW(cx, cz, cY, sY, xTip, zInner - headSign * 0.04);
  const pTo = toW(cx, cz, cY, sY, xTip, zOuter);
  const yTi = Math.min(st.inP[1] - 0.03, ty(pTi[0], pTi[1]) - 0.015);
  const yTo = Math.min(st.outP[1] - 0.03, ty(pTo[0], pTo[1]) - 0.015);
  pushUpQuad(buckets.concrete, st.inP, st.outP, [pTo[0], yTo, pTo[1]], [pTi[0], yTi, pTi[1]], FOOTPATH_BEVEL_COL[0], FOOTPATH_BEVEL_COL[1], FOOTPATH_BEVEL_COL[2], 0.28);
}

function emitLevelFootpathStrip(buckets, cx, cz, cY, sY, g, w, d, plan, ty) {
  const { xMin, xMax, zInner, zOuter, headSign } = plan;
  const zEdge = headSign * d * 0.5, zBevel = zOuter + headSign * 0.16;
  const segs = clamp(Math.ceil((xMax - xMin) / 2.2), 2, 22);
  let prev = null, firstSt = null;
  for (let i = 0; i <= segs; i++) {
    const lx = xMin + ((xMax - xMin) * i) / segs;
    const pIn = toW(cx, cz, cY, sY, lx, zInner - headSign * 0.04);
    const pOut = toW(cx, cz, cY, sY, lx, zOuter);
    const pBev = toW(cx, cz, cY, sY, lx, zBevel);
    const gy = sampleGridY(g, w, d, lx, zEdge);
    let topY = Math.max(gy + 0.106, ty(pIn[0], pIn[1]) + 0.09, ty(pOut[0], pOut[1]) + 0.09);
    if (plan.joinPartnerMin && lx - xMin <= 2.4) {
      const py = samplePartnerTopY(plan.joinPartnerMin, (pIn[0] + pOut[0]) * 0.5, (pIn[1] + pOut[1]) * 0.5, ty);
      if (Number.isFinite(py)) topY += (Math.max(topY, py) - topY) * clamp(1 - (lx - xMin) / 2.4, 0, 1);
    }
    if (plan.joinPartnerMax && xMax - lx <= 2.4) {
      const py = samplePartnerTopY(plan.joinPartnerMax, (pIn[0] + pOut[0]) * 0.5, (pIn[1] + pOut[1]) * 0.5, ty);
      if (Number.isFinite(py)) topY += (Math.max(topY, py) - topY) * clamp(1 - (xMax - lx) / 2.4, 0, 1);
    }
    const bevY = Math.min(topY - 0.035, ty(pBev[0], pBev[1]) - 0.02);
    const st = {
      inP: [pIn[0], topY, pIn[1]],
      outP: [pOut[0], topY, pOut[1]],
      bevP: [pBev[0], bevY, pBev[1]],
      botY: Math.min(bevY - 0.42, ty(pBev[0], pBev[1]) - 0.42)
    };
    if (!firstSt) firstSt = st;
    if (prev) {
      pushUpQuad(buckets.concrete, prev.inP, prev.outP, st.outP, st.inP, FOOTPATH_COL[0], FOOTPATH_COL[1], FOOTPATH_COL[2], 0.24);
      pushUpQuad(buckets.concrete, prev.outP, prev.bevP, st.bevP, st.outP, FOOTPATH_BEVEL_COL[0], FOOTPATH_BEVEL_COL[1], FOOTPATH_BEVEL_COL[2], 0.30);
      if (headSign > 0) {
        pushQuad(buckets.retaining, prev.bevP, [prev.bevP[0], prev.botY, prev.bevP[2]], [st.bevP[0], st.botY, st.bevP[2]], st.bevP, 0.48, 0.47, 0.45, 0.4, true);
      } else {
        pushQuad(buckets.retaining, st.bevP, [st.bevP[0], st.botY, st.bevP[2]], [prev.bevP[0], prev.botY, prev.bevP[2]], prev.bevP, 0.48, 0.47, 0.45, 0.4, true);
      }
    }
    prev = st;
  }
  if (firstSt && !plan.joinedMin) emitFreeEndTaper(buckets, cx, cz, cY, sY, firstSt, xMin, -1, zInner, zOuter, headSign, ty);
  if (prev && !plan.joinedMax) emitFreeEndTaper(buckets, cx, cz, cY, sY, prev, xMax, 1, zInner, zOuter, headSign, ty);
}

function emitHeadCurbCutRamp(buckets, cx, cz, cY, sY, g, w, d, plan, ty) {
  const { ax0, ax1, zBack, zInner, headSign } = plan;
  const rx0 = ax0 + 0.16, rx1 = ax1 - 0.16, xm = (rx0 + rx1) * 0.5;
  const zTop = zInner + headSign * 0.24;
  const yLot = sampleGridY(g, w, d, xm, zBack) + 0.018;
  const pTop = toW(cx, cz, cY, sY, xm, zTop);
  const yTop = Math.max(sampleGridY(g, w, d, xm, zInner) + 0.108, ty(pTop[0], pTop[1]) + 0.095);
  const mk = (lx, lz, y) => { const p = toW(cx, cz, cY, sY, lx, lz); return [p[0], y, p[1]]; };
  pushUpQuad(buckets.concrete, mk(rx0, zBack, yLot), mk(rx0, zTop, yTop), mk(rx1, zTop, yTop), mk(rx1, zBack, yLot), RAMP_COL[0], RAMP_COL[1], RAMP_COL[2], 0.25);
  const zTac0 = zBack + headSign * 0.04, zTac1 = zBack + headSign * 0.34;
  const tFrac = clamp((0.19) / Math.max(0.35, Math.abs(zTop - zBack)), 0, 1);
  const yTac = yLot + (yTop - yLot) * tFrac + 0.015;
  pushUpQuad(buckets.paint, mk(rx0 + 0.08, zTac0, yTac), mk(rx0 + 0.08, zTac1, yTac), mk(rx1 - 0.08, zTac1, yTac), mk(rx1 - 0.08, zTac0, yTac), TACTILE_YELLOW[0], TACTILE_YELLOW[1], TACTILE_YELLOW[2], 0.5);
}

export function emitAdaPerimeterFootpath(buckets, cx, cz, cY, sY, g, w, d, plan, ty) {
  if (!plan || !ty) return false;
  emitLevelFootpathStrip(buckets, cx, cz, cY, sY, g, w, d, plan, ty);
  emitHeadCurbCutRamp(buckets, cx, cz, cY, sY, g, w, d, plan, ty);
  const zEdge = plan.headSign * d * 0.5;
  if (Array.isArray(plan.connectorPts) && plan.connectorPts.length >= 2) {
    for (let i = 1; i < plan.connectorPts.length; i++) {
      const a = plan.connectorPts[i - 1], b = plan.connectorPts[i], isLast = i === plan.connectorPts.length - 1;
      const ya = i === 1
        ? Math.max(sampleGridY(g, w, d, clamp((a[0] - cx) * cY - (a[1] - cz) * sY, -w * 0.5, w * 0.5), zEdge) + 0.106, ty(a[0], a[1]) + 0.09)
        : ty(a[0], a[1]) + 0.10;
      const yb = (isLast && plan.targetKind === 'street-sidewalk')
        ? (Number.isFinite(plan.swTopY) ? (plan.swTopY + 0.022) : sampleSidewalkJoinY(plan.roadSampler, b, ty, 0.10))
        : ty(b[0], b[1]) + 0.10;
      emitCommercialWalkwayMesh(buckets, a, b, ya, yb, ty, FOOTPATH_HALF_W);
    }
  }
  if (Array.isArray(plan.crossBridge) && plan.crossBridge.length === 2) {
    const [a, b] = plan.crossBridge;
    const ya = Math.max(sampleGridY(g, w, d, clamp((a[0] - cx) * cY - (a[1] - cz) * sY, -w * 0.5, w * 0.5), zEdge) + 0.106, ty(a[0], a[1]) + 0.09);
    const yb = Math.max(ya, ty(b[0], b[1]) + 0.10);
    emitCommercialWalkwayMesh(buckets, a, b, ya, yb, ty, FOOTPATH_HALF_W);
  }
  return true;
}
