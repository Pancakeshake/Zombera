/* unity-realistic-lots-passages.js - Central parking-island pedestrian cut-throughs,
   crosswalk-clipped commercial fire-lane markings & throat-cleared aisle arrows. */
import {
  clamp, toW, sampleSafeY, pushQuad, sampleGridY,
  pushGridStripe, pointInCorridors
} from './unity-realistic-lots-details.js';
import {
  pushUpQuad, clipEdgeByThroats, pointInObb, makeSegmentObb, obbHitsAny
} from './unity-realistic-lots-union.js';
import { emitCommercialWalkwayMesh } from './unity-realistic-lots-walks.js';
import { sampleSidewalkJoinY } from './unity-realistic-lots-sidewalk.js';
import { emitPassageRoadFrontageWalk } from './unity-realistic-lots-frontage-walk.js';
import {
  probePassagePerimeterTarget, probePerimeterSidewalkRunner,
  isPointNearThroat, pruneOtherLotFeaturesForThroughCrossing
} from './unity-realistic-lots-passage-route.js';

const YELLOW_FIRE = [0.92, 0.74, 0.16];
const PASS_WHITE = [0.95, 0.95, 0.93];
const PASS_CONCRETE = [0.76, 0.75, 0.72];
const CROSS_BAR_DEPTH = 0.38;
const CROSS_BAR_PITCH = 0.78;
const CROSS_BAR_HALF_W = 1.04;
const ARROW_HALF_LEN = 1.025, ARROW_HALF_W = 0.46, ARROW_PAD_LEN = 0.90, ARROW_PAD_W = 0.85;

function boundToObb(b) {
  return { cx: b.cx, cz: b.cz, cos: Math.cos(b.yaw), sin: Math.sin(b.yaw), halfW: b.halfW, halfD: b.halfD };
}

function pointBlockedByObbs(wx, wz, obbs, pad) {
  for (let i = 0; obbs && i < obbs.length; i++) {
    if (obbs[i] && pointInObb(obbs[i], wx, wz, pad)) return true;
  }
  return false;
}

function subtractObbsAlongLocalX(spans, cx, cz, cY, sY, zVal, obbs, pad, step = 0.22) {
  if (!spans.length || !obbs || !obbs.length) return spans;
  const out = [];
  for (let i = 0; i < spans.length; i++) {
    const [a, b] = spans[i];
    if (b - a < 0.20) continue;
    const n = Math.max(2, Math.ceil((b - a) / step));
    let openStart = null;
    for (let k = 0; k <= n; k++) {
      const lx = a + ((b - a) * k) / n;
      const [wx, wz] = toW(cx, cz, cY, sY, lx, zVal);
      const blocked = pointBlockedByObbs(wx, wz, obbs, pad);
      if (!blocked && openStart === null) openStart = lx;
      if ((blocked || k === n) && openStart !== null) {
        const endX = blocked ? a + ((b - a) * Math.max(0, k - 1)) / n : lx;
        if (endX - openStart >= 0.35) out.push([openStart, endX]);
        openStart = null;
      }
    }
  }
  return out;
}

function isTickClear(cx, cz, cY, sY, hx, hz0, hz1, spans, plans, extraCorridors, crossObbs, adaObbs, otherObbs) {
  const x0 = hx - 0.04, x1 = hx + 0.32, z0 = hz0, z1 = hz1 - 0.16;
  const insideSpan = spans.some(([a, b]) => x0 >= a + 0.24 && x1 <= b - 0.24);
  if (!insideSpan) return false;
  const probes = [[x0, z0], [(x0 + x1) * 0.5, (z0 + z1) * 0.5], [x1, z1]];
  for (let i = 0; i < probes.length; i++) {
    const [lx, lz] = probes[i];
    for (let t = 0; plans && t < plans.length; t++) {
      const th = plans[t], r = th.throatHalfW + 0.55;
      if (Math.abs(lx - th.lx) <= r && Math.abs(lz - th.lz) <= r) return false;
    }
    const [wx, wz] = toW(cx, cz, cY, sY, lx, lz);
    if (pointInCorridors(extraCorridors, wx, wz, 0.45)) return false;
    if (pointBlockedByObbs(wx, wz, crossObbs, 0.65)) return false;
    if (pointBlockedByObbs(wx, wz, adaObbs, 0.45)) return false;
    if (pointBlockedByObbs(wx, wz, otherObbs, -0.15)) return false;
  }
  return true;
}

export function emitCommercialFireLaneMarkings(buckets, cx, cz, cY, sY, g, w, d, plans, lotId, unionCtx) {
  const hw = w * 0.5, hd = d * 0.5, hz0 = hd - 0.88, hz1 = hd - 0.12, zLine = hz1 - 0.07;
  const yMinX = -hw + 0.18, yMaxX = hw - 0.18;
  if (yMaxX <= yMinX + 0.5) return 0;
  const extraCorridors = unionCtx?.allPreCorridors || null;
  const pA = toW(cx, cz, cY, sY, yMinX, zLine), pC = toW(cx, cz, cY, sY, yMaxX, zLine);
  const clipped = clipEdgeByThroats(plans, 1, yMinX, yMaxX, [pA[0], 0, pA[1]], [pC[0], 0, pC[1]], extraCorridors, lotId, unionCtx);
  let spans = Array.isArray(clipped) ? clipped : clipped.spans;
  const crossObbs = unionCtx?.crosswalkObbs || null;
  const adaObbs = unionCtx?.adaFeatureObbs || unionCtx?.adaTransferRects || null;
  const otherObbs = (unionCtx?.otherBounds || []).filter(b => b && b.lotId !== lotId).map(boundToObb);
  spans = subtractObbsAlongLocalX(spans, cx, cz, cY, sY, zLine, crossObbs, 0.65);
  spans = subtractObbsAlongLocalX(spans, cx, cz, cY, sY, zLine, adaObbs, 0.45);
  spans = subtractObbsAlongLocalX(spans, cx, cz, cY, sY, zLine, otherObbs, -0.15);
  spans = spans.filter(([a, b]) => b - a >= 2.6);
  let emitted = 0;
  for (let k = 0; k < spans.length; k++) {
    pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, spans[k][0], zLine, spans[k][1], zLine, 0.07, 0.038, YELLOW_FIRE);
    emitted++;
  }
  for (let i = -2; i <= 2; i++) {
    const hx = i * 1.15;
    if (isTickClear(cx, cz, cY, sY, hx, hz0, hz1, spans, plans, extraCorridors, crossObbs, adaObbs, otherObbs)) {
      pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, hx - 0.04, hz0, hx + 0.32, hz1 - 0.16, 0.11, 0.038, YELLOW_FIRE);
    }
  }
  return emitted;
}

function resolvePassageSideLanding(prep, plan, passX, sideSign, allBounds, nearSegs, buildings, roadSampler) {
  const rp = plan.rowPlans[sideSign < 0 ? 0 : 1];
  if (!rp) return null;
  return probePassagePerimeterTarget(prep, passX, sideSign, rp, allBounds, nearSegs, buildings, roadSampler)
    || probePerimeterSidewalkRunner(prep, passX, sideSign, rp, allBounds, nearSegs, buildings, roadSampler);
}

function pickUnifiedPassageSpec(prep, plan, allBounds, nearSegs, buildings, roadSampler) {
  const interior = plan.interior;
  if (!interior || interior.nStalls < 5 || plan.rowPlans.length < 2) return null;
  const mid = Math.floor(interior.nStalls / 2);
  const cands = [mid, mid - 1, mid + 1, mid - 2, mid + 2].filter(i => i >= 1 && i <= interior.nStalls - 2);
  let best = null;
  for (let i = 0; i < cands.length; i++) {
    const idx = cands[i], passX = interior.bayX0 + (idx + 0.5) * interior.stallW;
    if (interior.bays.some(zc => isPointNearThroat(prep.plans, passX, zc, 1.1))) continue;
    const landNeg = resolvePassageSideLanding(prep, plan, passX, -1, allBounds, nearSegs, buildings, roadSampler);
    const landPos = resolvePassageSideLanding(prep, plan, passX, 1, allBounds, nearSegs, buildings, roadSampler);
    if (!landNeg || !landPos) continue;
    const score = landNeg.score + landPos.score + Math.abs(idx - mid) * 1.4;
    if (!best || score < best.score) best = { idx, passX, landNeg, landPos, score };
  }
  return best;
}

function commitSideLanding(prep, rp, passX, interior, land, adaCrossings, crosswalkObbs, carParkPreps) {
  const { cx, cz, cY, sY, d, lotId } = prep, hd = d * 0.5;
  const isAdaSlot = i => Boolean(rp.ada?.adaSet?.has(i) || rp.ada?.aisleSet?.has(i));
  const clearHalf = rp.kept.length >= 6 ? Math.max(interior.stallW * 1.18, 3.55) : interior.stallW * 0.65;
  rp.kept = rp.kept.filter(s => isAdaSlot(s.i) || Math.abs(s.sx - passX) >= clearHalf);
  land.hasAdjStalls = rp.kept.some(s => Math.abs(s.sx - passX) <= interior.stallW * 2.25);
  land.rowHasStalls = rp.kept.length > 0;
  const pBay = toW(cx, cz, cY, sY, passX, land.sideSign * (hd - 5.75));
  const pEdge = toW(cx, cz, cY, sY, passX, land.sideSign * hd);
  const mouthObb = makeSegmentObb(pBay, pEdge, Math.min(clearHalf - 0.55, 2.55), 0.35);
  if (mouthObb && crosswalkObbs) crosswalkObbs.push({ ...mouthObb, lotId, kind: 'passage-mouth' });
  if (land.kind === 'through-lot-crossing' && land.farEdgePt) {
    const throughCross = {
      x0: pBay[0], z0: pBay[1], x1: land.farEdgePt[0], z1: land.farEdgePt[1],
      halfW: 1.38, lotId, kind: 'through-lot-crossing'
    };
    const farIn = [land.farEdgePt[0] - land.outDir[0] * 0.75, land.farEdgePt[1] - land.outDir[1] * 0.75];
    const farCurbCross = {
      x0: farIn[0], z0: farIn[1], x1: land.exitPt[0], z1: land.exitPt[1],
      halfW: 1.32, lotId, kind: land.farKind || 'sidewalk-spur'
    };
    adaCrossings.push(throughCross, farCurbCross);
    const obb = makeSegmentObb(pBay, land.farEdgePt, 1.38, 0);
    if (obb && crosswalkObbs) crosswalkObbs.push({ ...obb, lotId, kind: 'through-lot-crossing' });
    pruneOtherLotFeaturesForThroughCrossing(carParkPreps, lotId, throughCross);
    return;
  }
  const spanMin = passX - 1.38, spanMax = passX + 1.38;
  adaCrossings.push({
    x0: pBay[0], z0: pBay[1], x1: land.exitPt[0], z1: land.exitPt[1],
    halfW: 1.38, breakWidth: spanMax - spanMin, lotId, sideKey: land.sideSign, spanMin, spanMax, kind: land.kind
  });
}

export function planInteriorCentralPassages(carParkPreps, allBounds, nearSegs, buildings, roadSampler, adaCrossings, crosswalkObbs) {
  for (let p = 0; carParkPreps && p < carParkPreps.length; p++) {
    const prep = carParkPreps[p], plan = prep.carParkPlan, interior = plan?.interior;
    plan.centralPassages = [];
    if (!interior || interior.nStalls < 5 || !interior.bays.length || plan.rowPlans.length < 2) continue;
    const spec = pickUnifiedPassageSpec(prep, plan, allBounds, nearSegs, buildings, roadSampler);
    if (!spec) continue;
    const { idx, passX, landNeg, landPos } = spec;
    const passHalfW = Math.min(1.42, interior.stallW * 0.46), hi = interior.islandW * 0.5;
    const baySpans = [];
    for (let bi = 0; bi < interior.bays.length; bi++) {
      const zc = interior.bays[bi], rA = plan.interiorRows[bi * 2], rB = plan.interiorRows[bi * 2 + 1];
      if (!rA || !rB) continue;
      rA.kept = rA.kept.filter(s => s.i !== idx);
      rB.kept = rB.kept.filter(s => s.i !== idx);
      const list = plan.medianBreaks.get(bi) || [];
      list.push([passX - passHalfW, passX + passHalfW]);
      plan.medianBreaks.set(bi, list);
      baySpans.push({ bi, zc, hi, zA: zc - hi - interior.stallLen, zB: zc + hi + interior.stallLen });
    }
    if (!baySpans.length) continue;
    commitSideLanding(prep, plan.rowPlans[0], passX, interior, landNeg, adaCrossings, crosswalkObbs, carParkPreps);
    commitSideLanding(prep, plan.rowPlans[1], passX, interior, landPos, adaCrossings, crosswalkObbs, carParkPreps);
    const { cx, cz, cY, sY, d, lotId } = prep, hd = d * 0.5;
    const fullObb = makeSegmentObb(toW(cx, cz, cY, sY, passX, -hd), toW(cx, cz, cY, sY, passX, hd), 1.32, 0);
    if (fullObb) crosswalkObbs.push({ ...fullObb, lotId, kind: 'central-passage' });
    plan.centralPassages.push({ passX, passHalfW, baySpans, landNeg, landPos });
  }
}

function emitGridFlushPad(buckets, cx, cz, cY, sY, g, w, d, x0, x1, z0, z1, lift, col) {
  const zLo = Math.min(z0, z1), zHi = Math.max(z0, z1);
  if (zHi - zLo < 0.25) return;
  const segs = clamp(Math.ceil((zHi - zLo) / 1.5), 2, 10);
  const mk = (lx, lz) => { const p = toW(cx, cz, cY, sY, lx, lz); return [p[0], sampleGridY(g, w, d, lx, lz) + lift, p[1]]; };
  for (let s = 0; s < segs; s++) {
    const za = zLo + ((zHi - zLo) * s) / segs, zb = zLo + ((zHi - zLo) * (s + 1)) / segs;
    pushUpQuad(buckets.concrete, mk(x0, za), mk(x0, zb), mk(x1, zb), mk(x1, za), col[0], col[1], col[2], 0.25);
  }
  pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, x0 + 0.04, zLo, x0 + 0.04, zHi, 0.065, lift + 0.020, PASS_WHITE);
  pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, x1 - 0.04, zLo, x1 - 0.04, zHi, 0.065, lift + 0.020, PASS_WHITE);
}

export function emitGridContinentalCrosswalk(buckets, cx, cz, cY, sY, g, w, d, passX, z0, z1, halfW = CROSS_BAR_HALF_W, barExcl = null, emittedOut = null) {
  const zLo = Math.min(z0, z1) + 0.26, zHi = Math.max(z0, z1) - 0.26, usable = zHi - zLo;
  if (usable < 0.45) return 0;
  const nBars = Math.max(2, Math.floor(usable / CROSS_BAR_PITCH) + 1);
  const halfT = CROSS_BAR_DEPTH * 0.5, xL = passX - halfW, xR = passX + halfW;
  const mk = (lx, lz) => { const p = toW(cx, cz, cY, sY, lx, lz); return [p[0], sampleGridY(g, w, d, lx, lz) + 0.046, p[1]]; };
  let count = 0;
  for (let k = 0; k < nBars; k++) {
    const zm = nBars > 1 ? zLo + (usable * k) / (nBars - 1) : (zLo + zHi) * 0.5;
    const wp = toW(cx, cz, cY, sY, passX, zm);
    const barObb = { cx: wp[0], cz: wp[1], cos: cY, sin: sY, halfW, halfD: halfT };
    if (barExcl && obbHitsAny(barObb, barExcl, 0.14)) continue;
    pushUpQuad(buckets.paint, mk(xL, zm - halfT), mk(xL, zm + halfT), mk(xR, zm + halfT), mk(xR, zm - halfT), PASS_WHITE[0], PASS_WHITE[1], PASS_WHITE[2], 0.5);
    if (emittedOut) emittedOut.push(barObb);
    count++;
  }
  return count;
}

function samplePrepsAsphaltY(wx, wz, prep, g, allPreps, ty) {
  let y = -Infinity;
  const check = (p, gr) => {
    if (!p || !gr) return;
    const dx = wx - p.cx, dz = wz - p.cz, lx = dx * p.cY - dz * p.sY, lz = dx * p.sY + dz * p.cY;
    if (Math.abs(lx) <= p.w * 0.5 + 0.15 && Math.abs(lz) <= p.d * 0.5 + 0.15) {
      y = Math.max(y, sampleGridY(gr, p.w, p.d, lx, lz));
    }
  };
  check(prep, g);
  for (let i = 0; allPreps && i < allPreps.length; i++) check(allPreps[i], allPreps[i]?.grid);
  return Number.isFinite(y) ? y : (ty ? sampleSafeY(ty, wx, wz) + 0.24 : 0.24);
}

function emitWorldContinentalCrosswalk(buckets, pStart, pEnd, sampleYFn, halfW = CROSS_BAR_HALF_W, barExcl = null, emittedOut = null) {
  const dx = pEnd[0] - pStart[0], dz = pEnd[1] - pStart[1], len = Math.hypot(dx, dz);
  const usable = len - 0.52;
  if (usable < 0.45) return 0;
  const tx = dx / len, tz = dz / len, nx = -tz, nz = tx;
  const nBars = Math.max(2, Math.floor(usable / CROSS_BAR_PITCH) + 1), halfT = CROSS_BAR_DEPTH * 0.5;
  let count = 0;
  for (let k = 0; k < nBars; k++) {
    const d = 0.26 + (nBars > 1 ? (usable * k) / (nBars - 1) : usable * 0.5);
    const mx = pStart[0] + tx * d, mz = pStart[1] + tz * d;
    const barObb = { cx: mx, cz: mz, cos: tz, sin: tx, halfW, halfD: halfT };
    if (barExcl && obbHitsAny(barObb, barExcl, 0.14)) continue;
    const yL = sampleYFn(mx - nx * halfW, mz - nz * halfW) + 0.046;
    const yR = sampleYFn(mx + nx * halfW, mz + nz * halfW) + 0.046;
    pushUpQuad(buckets.paint,
      [mx - nx * halfW - tx * halfT, yL, mz - nz * halfW - tz * halfT],
      [mx - nx * halfW + tx * halfT, yL, mz - nz * halfW + tz * halfT],
      [mx + nx * halfW + tx * halfT, yR, mz + nz * halfW + tz * halfT],
      [mx + nx * halfW - tx * halfT, yR, mz + nz * halfW - tz * halfT],
      PASS_WHITE[0], PASS_WHITE[1], PASS_WHITE[2], 0.5);
    if (emittedOut) emittedOut.push(barObb);
    count++;
  }
  return count;
}

function emitPassageExteriorLanding(buckets, prep, g, ty, passX, land, allPreps = null, roadSampler = null, unionCtx = null) {
  if (!land || !ty) return;
  const { cx, cz, cY, sY, w, d } = prep, zEdge = land.sideSign * d * 0.5;
  const isThrough = land.kind === 'through-lot-crossing' && land.farEdgePt;
  const anchorPt = isThrough ? land.farEdgePt : land.edgePt;
  const yEdge = isThrough
    ? samplePrepsAsphaltY(anchorPt[0], anchorPt[1], prep, g, allPreps, ty) + 0.018
    : sampleGridY(g, w, d, passX, zEdge) + 0.018;
  const useWalkPts = (land.kind === 'perim-walkway' || land.farKind === 'perim-walkway') && Array.isArray(land.walkwayPts) && land.walkwayPts.length >= 2;
  if (useWalkPts) {
    const pts = land.walkwayPts;
    for (let i = 1; i < pts.length; i++) {
      const a = pts[i - 1], b = pts[i], isLast = i === pts.length - 1;
      const ya = i === 1 ? yEdge : Math.max(ty(a[0], a[1]) + 0.14, sampleSafeY(ty, a[0], a[1]) + 0.10);
      const swB = isLast ? sampleSidewalkJoinY(roadSampler, b, ty, 0.14) : NaN;
      const yb = (isLast && Number.isFinite(swB)) ? swB : Math.max(ty(b[0], b[1]) + 0.14, sampleSafeY(ty, b[0], b[1]) + 0.10);
      emitCommercialWalkwayMesh(buckets, a, b, ya, yb, ty, i === 1 ? 1.05 : 0.80);
    }
    return;
  }
  if (!land.exitPt || !anchorPt) return;
  const startPt = land.outDir
    ? [anchorPt[0] - land.outDir[0] * 0.30, anchorPt[1] - land.outDir[1] * 0.30]
    : anchorPt;
  const isSidewalkSpur = land.kind === 'sidewalk-spur' || land.farKind === 'sidewalk-spur';
  if (isSidewalkSpur) {
    emitPassageRoadFrontageWalk(buckets, prep, g, anchorPt, land.exitPt, land.outDir, allPreps, ty, roadSampler, unionCtx);
    return;
  }
  const yEnd = land.kind === 'storefront-join'
    ? sampleSafeY(ty, land.exitPt[0], land.exitPt[1]) + 0.24 + 0.016
    : Math.max(ty(land.exitPt[0], land.exitPt[1]) + 0.12, sampleSafeY(ty, land.exitPt[0], land.exitPt[1]) + 0.08);
  emitCommercialWalkwayMesh(buckets, startPt, land.exitPt, yEdge, yEnd, ty, 1.12);
}

function emitWorldFlushWalkway(buckets, p0, p1, sampleYFn, padHw = 1.08) {
  const dx = p1[0] - p0[0], dz = p1[1] - p0[1], len = Math.hypot(dx, dz);
  if (len < 0.25) return;
  const tx = dx / len, tz = dz / len, nx = -tz, nz = tx, segs = clamp(Math.ceil(len / 1.5), 2, 12);
  const mk = (d, lat, lift) => { const wx = p0[0] + tx * d + nx * lat, wz = p0[1] + tz * d + nz * lat; return [wx, sampleYFn(wx, wz) + lift, wz]; };
  for (let s = 0; s < segs; s++) {
    const da = (len * s) / segs, db = (len * (s + 1)) / segs;
    pushUpQuad(buckets.concrete, mk(da, -padHw, 0.022), mk(db, -padHw, 0.022), mk(db, padHw, 0.022), mk(da, padHw, 0.022), PASS_CONCRETE[0], PASS_CONCRETE[1], PASS_CONCRETE[2], 0.25);
    for (const sgn of [-1, 1]) {
      const c = sgn * (padHw - 0.04);
      pushUpQuad(buckets.paint, mk(da, c - 0.065, 0.042), mk(db, c - 0.065, 0.042), mk(db, c + 0.065, 0.042), mk(da, c + 0.065, 0.042), PASS_WHITE[0], PASS_WHITE[1], PASS_WHITE[2], 0.5);
    }
  }
}

function isPointInLotStallBand(wx, wz, allPreps, skipLotId) {
  for (let i = 0; allPreps && i < allPreps.length; i++) {
    const p = allPreps[i];
    if (!p || p.lotId === skipLotId) continue;
    const dx = wx - p.cx, dz = wz - p.cz, lx = dx * p.cY - dz * p.sY, lz = dx * p.sY + dz * p.cY;
    if (Math.abs(lx) > p.w * 0.5 + 0.20 || Math.abs(lz) > p.d * 0.5 + 0.20) continue;
    if (p.kind === 'commercial') return lz <= -p.d * 0.5 + 5.45;
    const plan = p.carParkPlan;
    if (!plan) continue;
    if (Math.abs(lz) >= p.d * 0.5 - 5.85) return true;
    for (const zc of (plan.interior?.bays || [])) {
      if (Math.abs(lz - zc) <= (plan.interior.islandW * 0.5) + plan.interior.stallLen + 0.15) return true;
    }
  }
  return false;
}

function emitSegmentedThroughCrossing(buckets, pEdge, farEdgePt, sampleY, allPreps, selfLotId, padHw, barExcl, emittedOut) {
  const dx = farEdgePt[0] - pEdge[0], dz = farEdgePt[1] - pEdge[1], len = Math.hypot(dx, dz);
  if (len < 0.35) return;
  const n = clamp(Math.ceil(len / 0.45), 2, 64), tx = dx / len, tz = dz / len;
  let runStart = 0, runInStall = isPointInLotStallBand(pEdge[0] + tx * 0.2, pEdge[1] + tz * 0.2, allPreps, selfLotId);
  const flush = (d0, d1, inStall) => {
    const a = [pEdge[0] + tx * d0, pEdge[1] + tz * d0], b = [pEdge[0] + tx * d1, pEdge[1] + tz * d1];
    if (inStall) emitWorldFlushWalkway(buckets, a, b, sampleY, padHw);
    else emitWorldContinentalCrosswalk(buckets, a, b, sampleY, CROSS_BAR_HALF_W, barExcl, emittedOut);
  };
  for (let k = 1; k <= n; k++) {
    const d = (len * k) / n;
    const inStall = k < n ? isPointInLotStallBand(pEdge[0] + tx * d, pEdge[1] + tz * d, allPreps, selfLotId) : !runInStall;
    if (inStall !== runInStall) {
      if (d - runStart >= 0.35) flush(runStart, d, runInStall);
      runStart = d; runInStall = inStall;
    }
  }
}

function emitPassageSideSpan(buckets, prep, g, ty, passX, padHw, bayZ, zPerim, zEdge, land, allPreps, roadSampler, barExcl = null, emittedOut = null, unionCtx = null) {
  const { cx, cz, cY, sY, w, d } = prep;
  const hasStallRow = land?.hasAdjStalls !== false || Boolean(land?.rowHasStalls);
  if (land?.kind === 'through-lot-crossing' && land.farEdgePt) {
    const sampleY = (wx, wz) => samplePrepsAsphaltY(wx, wz, prep, g, allPreps, ty);
    if (hasStallRow) {
      emitGridContinentalCrosswalk(buckets, cx, cz, cY, sY, g, w, d, passX, bayZ, zPerim, CROSS_BAR_HALF_W, barExcl, emittedOut);
      emitGridFlushPad(buckets, cx, cz, cY, sY, g, w, d, passX - padHw, passX + padHw, zPerim, zEdge, 0.022, PASS_CONCRETE);
      emitSegmentedThroughCrossing(buckets, toW(cx, cz, cY, sY, passX, zEdge), land.farEdgePt, sampleY, allPreps, prep.lotId, padHw, barExcl, emittedOut);
    } else {
      emitSegmentedThroughCrossing(buckets, toW(cx, cz, cY, sY, passX, bayZ), land.farEdgePt, sampleY, allPreps, prep.lotId, padHw, barExcl, emittedOut);
    }
    emitPassageExteriorLanding(buckets, prep, g, ty, passX, land, allPreps, roadSampler, unionCtx);
    return;
  }
  if (hasStallRow) {
    emitGridFlushPad(buckets, cx, cz, cY, sY, g, w, d, passX - padHw, passX + padHw, zPerim, zEdge, 0.022, PASS_CONCRETE);
    emitGridContinentalCrosswalk(buckets, cx, cz, cY, sY, g, w, d, passX, bayZ, zPerim, CROSS_BAR_HALF_W, barExcl, emittedOut);
  } else {
    emitGridContinentalCrosswalk(buckets, cx, cz, cY, sY, g, w, d, passX, bayZ, zEdge, CROSS_BAR_HALF_W, barExcl, emittedOut);
  }
  emitPassageExteriorLanding(buckets, prep, g, ty, passX, land, allPreps, roadSampler, unionCtx);
}

export function emitInteriorCentralPassages(buckets, prep, g, ty, allPreps = null, roadSampler = null, unionCtx = null) {
  const passages = prep.carParkPlan?.centralPassages;
  if (!passages || !passages.length || !g) return 0;
  const { cx, cz, cY, sY, w, d } = prep, hd = d * 0.5;
  const zPerimNeg = -hd + 5.75, zPerimPos = hd - 5.75, padHw = 1.08;
  const emittedOut = unionCtx?.emittedPaintBarObbs || null;
  const barExcl = unionCtx ? [...(unionCtx.adaTransferRects || []), ...(emittedOut || [])] : null;
  for (let i = 0; i < passages.length; i++) {
    const ps = passages[i], { passX, baySpans, landNeg, landPos } = ps;
    emitPassageSideSpan(buckets, prep, g, ty, passX, padHw, baySpans[0].zA, zPerimNeg, -hd, landNeg, allPreps, roadSampler, barExcl, emittedOut, unionCtx);
    for (let b = 0; b < baySpans.length; b++) {
      const bs = baySpans[b];
      if (b > 0) emitGridContinentalCrosswalk(buckets, cx, cz, cY, sY, g, w, d, passX, baySpans[b - 1].zB, bs.zA, CROSS_BAR_HALF_W, barExcl, emittedOut);
      emitGridFlushPad(buckets, cx, cz, cY, sY, g, w, d, passX - padHw, passX + padHw, bs.zA, bs.zB, 0.022, PASS_CONCRETE);
    }
    const lastBay = baySpans[baySpans.length - 1];
    emitPassageSideSpan(buckets, prep, g, ty, passX, padHw, lastBay.zB, zPerimPos, hd, landPos, allPreps, roadSampler, barExcl, emittedOut, unionCtx);
  }
  return passages.length;
}

export function makeArrowObb(cx, cz, cY, sY, ax, az, dx, dz, padLen = ARROW_PAD_LEN, padW = ARROW_PAD_W) {
  const len = Math.max(1e-4, Math.hypot(dx, dz)), ux = dx / len, uz = dz / len;
  const [wx, wz] = toW(cx, cz, cY, sY, ax + ux * 0.075, az + uz * 0.075);
  const wdx = ux * cY + uz * sY, wdz = -ux * sY + uz * cY;
  return { cx: wx, cz: wz, cos: wdz, sin: wdx, halfW: ARROW_HALF_W + padW, halfD: ARROW_HALF_LEN + padLen };
}

function emitOrientedArrow(buckets, cx, cz, cY, sY, g, w, d, ax, az, dx, dz) {
  const W = [0.92, 0.92, 0.90], px = -dz, pz = dx;
  const mk = (lx, lz) => { const p = toW(cx, cz, cY, sY, lx, lz); return [p[0], sampleGridY(g, w, d, lx, lz) + 0.039, p[1]]; };
  pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, ax - dx * 0.95, az - dz * 0.95, ax + dx * 0.28, az + dz * 0.28, 0.14, 0.039, W);
  const tip = mk(ax + dx * 1.10, az + dz * 1.10), mid = mk(ax + dx * 0.08, az + dz * 0.08);
  const bR = mk(ax + dx * 0.24 + px * 0.46, az + dz * 0.24 + pz * 0.46);
  const bL = mk(ax + dx * 0.24 - px * 0.46, az + dz * 0.24 - pz * 0.46);
  pushQuad(buckets.paint, mid, bR, tip, bL, W[0], W[1], W[2], 0.5, false);
}

function throatLocalCenter(th, cx, cz, cY, sY) {
  if (th.lotJoinL && th.lotJoinR) {
    const mx = (th.lotJoinL[0] + th.lotJoinR[0]) * 0.5, mz = (th.lotJoinL[1] + th.lotJoinR[1]) * 0.5;
    return [(mx - cx) * cY - (mz - cz) * sY, (mx - cx) * sY + (mz - cz) * cY];
  }
  return [th.lx, th.lz];
}

function arrowInsideLot(ax, az, dx, dz, w, d) {
  const hw = w * 0.5 - 0.55, hd = d * 0.5 - 0.55, px = -dz * 0.48, pz = dx * 0.48;
  const pts = [[ax + dx * 1.12, az + dz * 1.12], [ax - dx * 0.98, az - dz * 0.98], [ax + px, az + pz], [ax - px, az - pz]];
  return pts.every(([lx, lz]) => Math.abs(lx) <= hw && Math.abs(lz) <= hd);
}

function tryPlaceClearedArrow(buckets, cx, cz, cY, sY, g, w, d, cands, exclusions, placedObbs, emittedOut) {
  for (let i = 0; i < cands.length; i++) {
    const [ax, az, dx, dz] = cands[i];
    if (!arrowInsideLot(ax, az, dx, dz, w, d)) continue;
    const padObb = makeArrowObb(cx, cz, cY, sY, ax, az, dx, dz, ARROW_PAD_LEN, ARROW_PAD_W);
    if (obbHitsAny(padObb, exclusions, 0) || obbHitsAny(padObb, placedObbs, 0)) continue;
    emitOrientedArrow(buckets, cx, cz, cY, sY, g, w, d, ax, az, dx, dz);
    const exactObb = makeArrowObb(cx, cz, cY, sY, ax, az, dx, dz, 0, 0);
    placedObbs.push(exactObb);
    if (emittedOut) emittedOut.push({ ax, az, dx, dz, obb: exactObb });
    return true;
  }
  return false;
}

function buildThroatArrowCandidates(th, cx, cz, cY, sY, w, az, opts) {
  const hw = w * 0.5, [tx, tz] = throatLocalCenter(th, cx, cz, cY, sY);
  const minZ = opts?.minZ ?? (az - 0.35), maxZ = opts?.maxZ ?? (az + 0.35);
  const baseZ = clamp(th.ox !== 0 ? tz : az, minZ, maxZ);
  const baseX = th.ox !== 0 ? clamp(tx - th.ox * Math.min(4.2, w * 0.32), -hw + 2.0, hw - 2.0) : clamp(tx, -hw + 1.8, hw - 1.8);
  const zTries = minZ <= maxZ ? [baseZ, maxZ, (minZ + maxZ) * 0.5] : [baseZ];
  const xShifts = [0, -1.4, 1.4, -2.8, 2.8, -4.2, 4.2], cands = [];
  for (const zc of zTries) for (const sx of xShifts) {
    const ax = clamp(baseX + sx, -hw + 1.6, hw - 1.6), vx = tx - ax, vz = tz - zc, vLen = Math.hypot(vx, vz);
    const dx = vLen > 0.35 ? vx / vLen : (th.ox || 0), dz = vLen > 0.35 ? vz / vLen : (th.oz || 1);
    cands.push([ax, zc, dx, dz]);
  }
  return cands;
}

function buildAisleArrowCandidates(x0, az, dir) {
  const cands = [], xShifts = [0, -1.6, 1.6, -3.2, 3.2, -4.8, 4.8], zShifts = [0, 0.45, -0.45];
  for (const dz of zShifts) for (const sx of xShifts) cands.push([x0 + sx, az + dz, dir, 0]);
  return cands;
}

export function emitAisleArrows(buckets, cx, cz, cY, sY, g, w, d, az, throats = null, opts = null) {
  const exclusions = opts?.exclusions || null, emittedOut = opts?.emittedOut || null, placedObbs = [];
  const hasThroats = Boolean(throats && throats.length);
  if (opts?.isCommercial || (w < 16 && hasThroats)) {
    if (!hasThroats) return 0;
    const cands = buildThroatArrowCandidates(throats[0], cx, cz, cY, sY, w, az, opts);
    return Number(tryPlaceClearedArrow(buckets, cx, cz, cY, sY, g, w, d, cands, exclusions, placedObbs, emittedOut));
  }
  const xs = w >= 16 ? [-w * 0.22, w * 0.22] : [0], dirs = [1, -1];
  let placed = 0;
  for (let i = 0; i < xs.length; i++) {
    const cands = buildAisleArrowCandidates(xs[i], az, dirs[i & 1]);
    placed += Number(tryPlaceClearedArrow(buckets, cx, cz, cY, sY, g, w, d, cands, exclusions, placedObbs, emittedOut));
  }
  return placed;
}
