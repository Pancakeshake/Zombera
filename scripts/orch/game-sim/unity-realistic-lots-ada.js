/* unity-realistic-lots-ada.js - Unified ADA accessible bay + striped diagonal-hatched
   transfer aisle planner, flush divider breaks, concrete ramps & marked pedestrian routes. */
import {
  clamp, toW, sampleSafeY, pushQuad, pushLocalBox, sampleGridY,
  pushGridStripe, nearestRoad, pointHitsRoad, hitsAnyBuilding, emitMedianIsland
} from './unity-realistic-lots-details.js';
import { emitCommercialWalkwayMesh } from './unity-realistic-lots-walks.js';
import {
  pushUpQuad, rayObbDistance, pointInAdaCrossings,
  makeLocalObb, makeSegmentObb, obbHitsAny
} from './unity-realistic-lots-union.js';
import { planAdaPerimeterFootpath, emitAdaPerimeterFootpath } from './unity-realistic-lots-ada-path.js';
import { emitWorldZebraBars, emitWalkwayCrosswalk } from './unity-realistic-lots-ada-bars.js';

export { emitWorldZebraBars };
export const ADA_BLUE = [0.16, 0.48, 0.92];
const ADA_HATCH = [0.88, 0.93, 0.99];
const ZEBRA_WHITE = [0.95, 0.95, 0.93];
const TACTILE_YELLOW = [0.92, 0.78, 0.18];
const RAMP_CONCRETE = [0.75, 0.74, 0.71];
const ADA_CROSS_HALF_W = 1.32;

export function planRowAdaLayout(kept, maxAda, preferSide = 0) {
  const empty = { adaSet: new Set(), aisleSet: new Set(), pairs: [] };
  if (!kept || maxAda <= 0 || kept.length < 3) return empty;
  const runs = [];
  let runStart = 0;
  for (let k = 1; k <= kept.length; k++) {
    if (k === kept.length || kept[k].i !== kept[k - 1].i + 1) {
      if (k - runStart >= 2) runs.push(kept.slice(runStart, k));
      runStart = k;
    }
  }
  if (!runs.length) return empty;
  const pickBestRun = minLen => {
    const eligible = runs.filter(r => r.length >= minLen);
    if (!eligible.length) return null;
    if (preferSide === 0) {
      return eligible.reduce((best, r) => (r.length > best.length ? r : best), eligible[0]);
    }
    return eligible.reduce((best, r) => {
      const rx = preferSide > 0 ? r[r.length - 1].sx : r[0].sx;
      const bx = preferSide > 0 ? best[best.length - 1].sx : best[0].sx;
      return (preferSide > 0 ? rx > bx : rx < bx) ? r : best;
    }, eligible[0]);
  };
  if (maxAda >= 2) {
    const big = pickBestRun(7);
    if (big) {
      const c = big.length >> 1;
      const a0 = big[c - 1], aisle = big[c], a1 = big[c + 1];
      return {
        adaSet: new Set([a0.i, a1.i]), aisleSet: new Set([aisle.i]),
        pairs: [{ ada: [a0, a1], aisle }]
      };
    }
  }
  const run = pickBestRun(2);
  if (!run) return empty;
  let adaIdx, aisleIdx;
  if (preferSide > 0) {
    aisleIdx = run.length - 1; adaIdx = run.length - 2;
  } else if (preferSide < 0) {
    aisleIdx = 0; adaIdx = 1;
  } else {
    const mid = run.length >> 1;
    if (mid + 1 < run.length) { adaIdx = mid; aisleIdx = mid + 1; }
    else { adaIdx = mid - 1; aisleIdx = mid; }
  }
  const adaSlot = run[adaIdx], aisleSlot = run[aisleIdx];
  return {
    adaSet: new Set([adaSlot.i]), aisleSet: new Set([aisleSlot.i]),
    pairs: [{ ada: [adaSlot], aisle: aisleSlot }]
  };
}

export function chooseCommercialSideBias(prep, allBounds) {
  if (prep.kind === 'commercial') return 0;
  let scorePos = 0, scoreNeg = 0;
  const { cx, cz, cY, sY, w, d, lotId } = prep;
  const pPos = toW(cx, cz, cY, sY, w * 0.5 + 1.0, -d * 0.25);
  const pNeg = toW(cx, cz, cY, sY, -w * 0.5 - 1.0, -d * 0.25);
  for (let i = 0; allBounds && i < allBounds.length; i++) {
    const b = allBounds[i];
    if (!b || b.lotId === lotId || !String(b.lotId || '').startsWith('comm-')) continue;
    const dPos = Math.hypot(b.cx - pPos[0], b.cz - pPos[1]) - Math.max(b.halfW, b.halfD);
    const dNeg = Math.hypot(b.cx - pNeg[0], b.cz - pNeg[1]) - Math.max(b.halfW, b.halfD);
    if (dPos < 10) scorePos += 1.0 / Math.max(1.0, dPos + 1.5);
    if (dNeg < 10) scoreNeg += 1.0 / Math.max(1.0, dNeg + 1.5);
  }
  if (Math.abs(scorePos - scoreNeg) < 0.08) return 0;
  return scorePos > scoreNeg ? 1 : -1;
}

function isSegmentBlocked(a, b, isLast, parkedStallObbs, buildings, nearSegs, allowRoadAtEnd, aisleExcl = null) {
  const segObb = makeSegmentObb(a, b, 0.72, 0);
  if (segObb) {
    const stallObb = { ...segObb, halfD: Math.max(0.12, segObb.halfD - 0.30) };
    if (obbHitsAny(stallObb, parkedStallObbs, 0.14)) return true;
    if (aisleExcl) {
      const innerHalfD = segObb.halfD - 1.05;
      if (innerHalfD > 0.14 && obbHitsAny({ ...segObb, halfW: 0.45, halfD: innerHalfD }, aisleExcl, 0.0)) return true;
    }
  }
  for (const f of [0.25, 0.5, 0.75]) {
    const px = a[0] + (b[0] - a[0]) * f, pz = a[1] + (b[1] - a[1]) * f;
    if (hitsAnyBuilding(buildings, -1, px, pz, 0.35)) return true;
    if (!(allowRoadAtEnd && isLast) && pointHitsRoad(nearSegs, px, pz, 0.35)) return true;
  }
  return false;
}

function isCrossingPolylineClear(pts, parkedStallObbs, buildings, nearSegs, allowRoadAtEnd, aisleExcl = null) {
  let totalLen = 0;
  for (let i = 1; i < pts.length; i++) totalLen += Math.hypot(pts[i][0] - pts[i - 1][0], pts[i][1] - pts[i - 1][1]);
  if (totalLen < 1.0 || totalLen > 28.0) return Infinity;
  for (let i = 1; i < pts.length; i++) {
    if (isSegmentBlocked(pts[i - 1], pts[i], i === pts.length - 1, parkedStallObbs, buildings, nearSegs, allowRoadAtEnd, aisleExcl)) return Infinity;
  }
  return totalLen;
}

function pickClearCrossingPolyline(pStart, pLead, tPt, prePt, ctx, allowRoadAtEnd, aisleExcl = null) {
  const tries = prePt ? [[pStart, tPt], [pStart, pLead, tPt], [pStart, pLead, prePt, tPt]] : [[pStart, tPt], [pStart, pLead, tPt]];
  let best = null;
  for (let i = 0; i < tries.length; i++) {
    const pts = tries[i], len = isCrossingPolylineClear(pts, ctx.parkedStallObbs, ctx.buildings, ctx.nearSegs, allowRoadAtEnd, aisleExcl);
    if (!Number.isFinite(len)) continue;
    const scoreLen = len + (pts.length - 2) * 0.65;
    if (!best || scoreLen < best.scoreLen) best = { pts, totalLen: len, scoreLen };
  }
  return best;
}

function isStorefrontXInThroat(plans, lx, walkZ) {
  for (let i = 0; plans && i < plans.length; i++) {
    const th = plans[i], pad = (th.apronHalfW || 2.6) + 0.8;
    if (th.oz < 0 && Math.abs(lx - th.lx) < pad) return true;
    if (th.ox !== 0 && Math.abs(walkZ - th.lz) < pad) return true;
  }
  return false;
}

function computeCommLandingSpec(cp, pair) {
  const rp = cp?.commRowPlan;
  if (!rp || pair?.ada?.length !== 1 || !pair.aisle) return null;
  const hw = rp.stallW * 0.5, ax0 = pair.aisle.sx - hw, ax1 = pair.aisle.sx + hw;
  const landDir = pair.aisle.sx >= pair.ada[0].sx ? 1 : -1;
  const halfSpan = Math.min(cp.w * 0.5, cp.spanW * 0.5);
  let landX0, landX1;
  if (landDir > 0) {
    const blocked = rp.kept.some(s => s.i !== pair.aisle.i && s.sx - hw > ax1 - 0.15 && s.sx - hw < ax1 + 1.25);
    const maxX = blocked ? ax1 : Math.min(halfSpan - 0.10, ax1 + 1.05);
    landX0 = ax0 + 0.08; landX1 = Math.max(ax1, maxX);
  } else {
    const blocked = rp.kept.some(s => s.i !== pair.aisle.i && s.sx + hw < ax0 + 0.15 && s.sx + hw > ax0 - 1.25);
    const minX = blocked ? ax0 : Math.max(-halfSpan + 0.10, ax0 - 1.05);
    landX1 = ax1 - 0.08; landX0 = Math.min(ax0, minX);
  }
  if (landX1 - landX0 < 1.85) return null;
  return { landX0, landX1, landCx: (landX0 + landX1) * 0.5, aisleX0: landX0, aisleX1: landX1, landDir, sz0: rp.sz0, sz1: rp.sz1 };
}

function appendCommStorefrontCands(out, cp, pStart) {
  const halfSpan = Math.min(cp.w * 0.5, cp.spanW * 0.5), walkZ = -cp.d * 0.5 + 0.08;
  const aisleZ = cp.commRowPlan?.sz1 ?? (-cp.d * 0.5 + 5.2), rampDir = [-cp.sY, -cp.cY];
  for (const pair of (cp.commRowPlan?.ada?.pairs || [])) {
    const spec = computeCommLandingSpec(cp, pair);
    const sx = spec ? spec.landCx : pair.aisle.sx, zOff = spec ? 0.18 : 0.34;
    out.push({
      tPt: toW(cp.cx, cp.cz, cp.cY, cp.sY, sx, aisleZ + zOff),
      prePt: toW(cp.cx, cp.cz, cp.cY, cp.sY, sx, aisleZ + 1.45),
      bonus: 6.0, landingKind: 'storefront-ada', needsRamp: false, rampDir,
      targetPrep: cp, targetPair: pair, targetLanding: spec, allowRoadAtEnd: false
    });
  }
  const dx = pStart[0] - cp.cx, dz = pStart[1] - cp.cz, projX = clamp(dx * cp.cY - dz * cp.sY, -halfSpan + 0.9, halfSpan - 0.9);
  const xs = [projX];
  for (let lx = -halfSpan + 0.9; lx <= halfSpan - 0.85; lx += 2.2) xs.push(lx);
  for (let k = 0; k < xs.length; k++) {
    if (isStorefrontXInThroat(cp.plans, xs[k], walkZ)) continue;
    out.push({ tPt: toW(cp.cx, cp.cz, cp.cY, cp.sY, xs[k], walkZ), prePt: toW(cp.cx, cp.cz, cp.cY, cp.sY, xs[k], walkZ + 1.4), bonus: 5.5, landingKind: 'storefront-walkway', needsRamp: true, rampDir, targetPrep: cp, allowRoadAtEnd: false });
  }
}

function collectStorefrontCandidates(pStart, commPreps) {
  const out = [];
  for (let i = 0; commPreps && i < commPreps.length; i++) {
    const cp = commPreps[i];
    if (cp && Math.hypot(cp.cx - pStart[0], cp.cz - pStart[1]) <= 28 + Math.max(cp.w, cp.d)) appendCommStorefrontCands(out, cp, pStart);
  }
  return out;
}

function projectBuildingFaceLanding(pStart, b) {
  const cY = Math.cos(b.yaw || 0), sY = Math.sin(b.yaw || 0), hw = b.w * 0.5 + 1.1, hd = b.d * 0.5 + 1.1;
  const dx = pStart[0] - b.x, dz = pStart[1] - b.z, lx = dx * cY - dz * sY, lz = dx * sY + dz * cY;
  const xFace = Math.abs(lx) - hw >= Math.abs(lz) - hd;
  const sgn = (xFace ? lx : lz) >= 0 ? 1 : -1;
  const tx = xFace ? sgn * (hw - 0.05) : clamp(lx, -hw + 1.0, hw - 1.0);
  const tz = xFace ? clamp(lz, -hd + 1.0, hd - 1.0) : sgn * (hd - 0.05);
  const nx = xFace ? sgn * cY : sgn * sY, nz = xFace ? -sgn * sY : sgn * cY, tPt = toW(b.x, b.z, cY, sY, tx, tz);
  return { tPt, prePt: [tPt[0] + nx * 1.35, tPt[1] + nz * 1.35], bonus: 2.5, landingKind: 'building-foundation', needsRamp: true, rampDir: [-nx, -nz], targetPrep: null, allowRoadAtEnd: false };
}

function collectBuildingCandidates(pStart, buildings) {
  const out = [];
  for (let i = 0; buildings && i < buildings.length; i++) {
    const b = buildings[i];
    if (!b || !(b.district >= 1 || b.h >= 12.2 || b.w * b.d >= 340)) continue;
    if (Math.hypot(b.x - pStart[0], b.z - pStart[1]) <= 28 + Math.max(b.w, b.d) * 0.6) out.push(projectBuildingFaceLanding(pStart, b));
  }
  return out;
}

function collectSidewalkCandidate(pStart, nearSegs, roadSampler) {
  const r = nearestRoad(nearSegs, pStart[0], pStart[1], 26);
  if (!r) return [];
  const rdx = r.bx - r.ax, rdz = r.bz - r.az, rLen = Math.max(1e-4, Math.hypot(rdx, rdz)), rtx = rdx / rLen, rtz = rdz / rLen;
  let rnx = -rtz, rnz = rtx;
  if ((pStart[0] - r.x) * rnx + (pStart[1] - r.z) * rnz < 0) { rnx = -rnx; rnz = -rnz; }
  const baseHw = Math.max(2.4, r.hw), carHw = roadSampler?.findEdgeOffset ? roadSampler.findEdgeOffset(r.x, r.z, rnx, rnz, rtx, rtz, baseHw) : baseHw;
  const swOff = carHw + ((roadSampler?.hasVergeAt ? roadSampler.hasVergeAt(r.x, r.z, rnx, rnz, carHw) : (carHw <= 3.35)) ? 1.75 : 1.20);
  return [{ tPt: [r.x + rnx * swOff, r.z + rnz * swOff], prePt: null, bonus: -1.5, landingKind: 'street-sidewalk', needsRamp: false, rampDir: null, targetPrep: null, allowRoadAtEnd: true }];
}

export function findConcreteAdaLanding(prep, aisle, sz0, sz1, backAtZ1, stallW, ctx) {
  const { cx, cz, cY, sY, d, lotId } = prep, ax0 = aisle.sx - stallW * 0.5, ax1 = aisle.sx + stallW * 0.5;
  const headSign = backAtZ1 ? 1 : -1, zBack = backAtZ1 ? sz1 : sz0, zAisle = backAtZ1 ? sz0 : sz1;
  const zAisleExit = zAisle - headSign * 0.28, leadZ = clamp(zAisle - headSign * 2.35, -d * 0.5 + 1.2, d * 0.5 - 1.2);
  const pStart = toW(cx, cz, cY, sY, aisle.sx, zAisleExit), pLead = toW(cx, cz, cY, sY, aisle.sx, leadZ);
  const aisleObb = makeLocalObb(cx, cz, cY, sY, ax0, ax1, sz0, sz1, 0);
  const aisleExcl = [aisleObb, ...(ctx?.adaTransferRects || [])];
  const cands = [
    ...collectStorefrontCandidates(pLead, ctx?.commPreps),
    ...collectBuildingCandidates(pLead, ctx?.buildings),
    ...collectSidewalkCandidate(pLead, ctx?.nearSegs, ctx?.roadSampler)
  ];
  let best = null;
  for (let i = 0; i < cands.length; i++) {
    const c = cands[i], poly = pickClearCrossingPolyline(pStart, pLead, c.tPt, c.prePt, ctx, c.allowRoadAtEnd, aisleExcl);
    if (!poly) continue;
    const score = poly.scoreLen - c.bonus;
    if (!best || score < best.score) best = { ...c, ...poly, score };
  }
  if (!best) return null;
  const crossings = [];
  for (let i = 1; i < best.pts.length; i++) {
    const a = best.pts[i - 1], b = best.pts[i];
    crossings.push({ x0: a[0], z0: a[1], x1: b[0], z1: b[1], halfW: ADA_CROSS_HALF_W, lotId, kind: 'walkway-crosswalk' });
  }
  return {
    kind: 'walkway-crosswalk', ax0, ax1, zBack, zAisle, headSign, pts: best.pts, aisleObb,
    landingKind: best.landingKind, needsRamp: best.needsRamp, rampDir: best.rampDir,
    targetPrep: best.targetPrep, targetPair: best.targetPair || null, targetLanding: best.targetLanding || null,
    bounds: ctx?.allBounds || null, preCorridors: ctx?.allPreCorridors || null, crossing: crossings[0] || null, crossings
  };
}

export function probePerimeterAdaRoute(prep, aisle, sz0, sz1, backAtZ1, stallW, ctx, pair = null) {
  const { cx, cz, cY, sY, d, lotId } = prep;
  const { allBounds, nearSegs, buildings, roadSampler } = ctx;
  const hd = d * 0.5, headSign = backAtZ1 ? 1 : -1, zBack = backAtZ1 ? sz1 : sz0;
  const ax0 = aisle.sx - stallW * 0.5, ax1 = aisle.sx + stallW * 0.5;
  const outDir = [headSign * sY, headSign * cY];
  const edgePt = toW(cx, cz, cY, sY, aisle.sx, headSign * hd);
  const probeIn = toW(cx, cz, cY, sY, aisle.sx, headSign * (hd - 0.85));
  let bestBound = null, bestGap = Infinity;
  for (let i = 0; allBounds && i < allBounds.length; i++) {
    const b = allBounds[i];
    if (!b || b.lotId === lotId) continue;
    const t = rayObbDistance(probeIn[0], probeIn[1], outDir[0], outDir[1], b, 0.05);
    if (t <= 6.85) {
      const gap = t - 0.85;
      if (gap < bestGap) { bestGap = gap; bestBound = b; }
    }
  }
  if (bestBound) {
    const reach = Math.max(1.95, bestGap + 1.55);
    const headIn = toW(cx, cz, cY, sY, aisle.sx, zBack);
    const exitPt = [edgePt[0] + outDir[0] * reach, edgePt[1] + outDir[1] * reach];
    const spanMin = ax0 + 0.16, spanMax = ax1 - 0.16;
    const crossing = {
      x0: headIn[0], z0: headIn[1], x1: exitPt[0], z1: exitPt[1],
      halfW: ADA_CROSS_HALF_W, breakWidth: spanMax - spanMin,
      lotId, sideKey: headSign, spanMin, spanMax, kind: 'lot-divider', targetLotId: bestBound.lotId
    };
    return { kind: 'lot-divider', ax0, ax1, zBack, headSign, edgePt, exitPt, outDir, crossing, crossings: [crossing] };
  }
  const rProbe = [edgePt[0] + outDir[0] * 3.5, edgePt[1] + outDir[1] * 3.5];
  const r = nearestRoad(nearSegs, rProbe[0], rProbe[1], 8.5);
  if (r) {
    const vx = r.x - edgePt[0], vz = r.z - edgePt[1], dist = Math.hypot(vx, vz);
    const dot = dist > 0.2 ? (vx * outDir[0] + vz * outDir[1]) / dist : 0;
    const baseHw = Math.max(2.4, r.hw), carHw = roadSampler?.findEdgeOffset ? roadSampler.findEdgeOffset(r.x, r.z, -outDir[0], -outDir[1], outDir[1], -outDir[0], baseHw) : baseHw;
    const gapToWalk = dist - (carHw + 1.6);
    if (dot >= 0.58 && gapToWalk >= -0.4 && gapToWalk <= 9.0 && !hitsAnyBuilding(buildings, -1, (edgePt[0] + r.x) * 0.5, (edgePt[1] + r.z) * 0.5, 0.4)) {
      const swPt = [edgePt[0] + outDir[0] * Math.max(1.2, gapToWalk + 0.55), edgePt[1] + outDir[1] * Math.max(1.2, gapToWalk + 0.55)];
      const headIn = toW(cx, cz, cY, sY, aisle.sx, zBack);
      const spanMin = ax0 + 0.16, spanMax = ax1 - 0.16;
      const crossing = {
        x0: headIn[0], z0: headIn[1], x1: swPt[0], z1: swPt[1],
        halfW: ADA_CROSS_HALF_W, breakWidth: spanMax - spanMin,
        lotId, sideKey: headSign, spanMin, spanMax, kind: 'sidewalk-spur'
      };
      return { kind: 'sidewalk-spur', ax0, ax1, zBack, headSign, edgePt, exitPt: swPt, outDir, crossing, crossings: [crossing] };
    }
  }
  const route = findConcreteAdaLanding(prep, aisle, sz0, sz1, backAtZ1, stallW, ctx);
  const perimFootpath = planAdaPerimeterFootpath(prep, pair || { ada: [], aisle }, { sz0, sz1, backAtZ1, stallW }, ctx);
  const keepDirectStorefront = route && route.pts?.length === 2
    && (route.landingKind === 'storefront-ada' || route.landingKind === 'storefront-walkway');
  if (perimFootpath && !keepDirectStorefront) {
    return { kind: 'perim-footpath', ax0, ax1, zBack, headSign, perimFootpath, crossing: perimFootpath.curbBreak, crossings: [perimFootpath.curbBreak] };
  }
  if (route) {
    if (perimFootpath) { route.perimFootpath = perimFootpath; route.crossings = [...(route.crossings || []), perimFootpath.curbBreak]; }
    return route;
  }
  return null;
}

export function emitTransferAisleMarkings(buckets, cx, cz, cY, sY, g, w, d, ax0, ax1, sz0, sz1, backAtZ1, openHead) {
  const zBack = backAtZ1 ? sz1 : sz0, zFront = backAtZ1 ? sz0 : sz1;
  pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, ax0, sz0, ax0, sz1, 0.092, 0.040, ADA_BLUE);
  pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, ax1, sz0, ax1, sz1, 0.092, 0.040, ADA_BLUE);
  pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, ax0, zFront, ax1, zFront, 0.078, 0.040, ADA_BLUE);
  if (!openHead) pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, ax0, zBack, ax1, zBack, 0.078, 0.040, ADA_BLUE);
  const bx0 = ax0 + 0.25, bx1 = ax1 - 0.25, bz0 = sz0 + 0.25, bz1 = sz1 - 0.25;
  const spanX = bx1 - bx0, spanZ = bz1 - bz0;
  if (spanX < 0.4 || spanZ < 0.4) return;
  const pitch = 0.68;
  for (let c = -spanZ; c <= spanX + 0.05; c += pitch) {
    const zStart = Math.max(bz0, bz0 - c), zEnd = Math.min(bz1, bz0 + spanX - c);
    if (zEnd - zStart < 0.28) continue;
    const xStart = bx0 + (zStart - bz0) + c, xEnd = bx0 + (zEnd - bz0) + c;
    pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, xStart, zStart, xEnd, zEnd, 0.076, 0.039, ADA_HATCH);
  }
}

function emitStorefrontCrosswalkLanding(buckets, cx, cz, cY, sY, g, w, d, cl) {
  const { landX0, landX1, landDir, sz0, sz1 } = cl, hd = d * 0.5;
  const zBack = -hd - 0.10, zRamp0 = sz1 - 0.78, zFront = sz1 + 0.08;
  const sideX = landDir > 0 ? landX0 : landX1, deckX0 = landDir > 0 ? (landX0 + 0.36) : landX0, deckX1 = landDir > 0 ? landX1 : (landX1 - 0.36);
  const sInX = landDir > 0 ? deckX0 : deckX1, outX = landDir > 0 ? deckX1 : deckX0;
  const mk = (lx, lz, y) => { const p = toW(cx, cz, cY, sY, lx, lz); return [p[0], y, p[1]]; };
  const deckY = (lx, lz) => sampleGridY(g, w, d, lx, lz) + 0.132;
  const asphY = (lx, lz) => sampleGridY(g, w, d, lx, lz) + 0.018;
  // Grid-conforming pale-concrete sidewalk extension from building storefront walkway out to ramp head
  const segs = 3;
  let prev = null;
  for (let i = 0; i <= segs; i++) {
    const lz = zBack + ((zRamp0 - zBack) * i) / segs;
    const pS = mk(sideX, lz, asphY(sideX, lz)), pI = mk(sInX, lz, deckY(sInX, lz)), pO = mk(outX, lz, deckY(outX, lz));
    if (prev) {
      pushUpQuad(buckets.concrete, prev.pI, pI, pO, prev.pO, 0.73, 0.72, 0.69, 0.24);
      pushUpQuad(buckets.concrete, prev.pS, pS, pI, prev.pI, RAMP_CONCRETE[0], RAMP_CONCRETE[1], RAMP_CONCRETE[2], 0.25);
      const b0 = prev.pO[1] - 0.38, b1 = pO[1] - 0.38;
      if (landDir > 0) pushQuad(buckets.concrete, prev.pO, [prev.pO[0], b0, prev.pO[2]], [pO[0], b1, pO[2]], pO, 0.62, 0.61, 0.58, 0.35, true);
      else pushQuad(buckets.concrete, pO, [pO[0], b1, pO[2]], [prev.pO[0], b0, prev.pO[2]], prev.pO, 0.62, 0.61, 0.58, 0.35, true);
    }
    prev = { pS, pI, pO };
  }
  // Flush sloped curb-cut ramp at the zebra crossing throat + yellow tactile warning strip
  const rL0 = mk(landX0, zRamp0, deckY(landX0, zRamp0) - 0.008), rR0 = mk(landX1, zRamp0, deckY(landX1, zRamp0) - 0.008);
  const rL1 = mk(landX0, zFront, asphY(landX0, zFront)), rR1 = mk(landX1, zFront, asphY(landX1, zFront));
  pushUpQuad(buckets.concrete, rL0, rL1, rR1, rR0, RAMP_CONCRETE[0], RAMP_CONCRETE[1], RAMP_CONCRETE[2], 0.25);
  const zTac0 = sz1 - 0.36, zTac1 = sz1 - 0.08, f0 = clamp((zTac0 - zRamp0) / (zFront - zRamp0), 0, 1), f1 = clamp((zTac1 - zRamp0) / (zFront - zRamp0), 0, 1);
  const ty0L = rL0[1] + (rL1[1] - rL0[1]) * f0 + 0.014, ty1L = rL0[1] + (rL1[1] - rL0[1]) * f1 + 0.014;
  const ty0R = rR0[1] + (rR1[1] - rR0[1]) * f0 + 0.014, ty1R = rR0[1] + (rR1[1] - rR0[1]) * f1 + 0.014;
  pushUpQuad(buckets.paint, mk(landX0 + 0.12, zTac0, ty0L), mk(landX0 + 0.12, zTac1, ty1L), mk(landX1 - 0.12, zTac1, ty1R), mk(landX1 - 0.12, zTac0, ty0R), TACTILE_YELLOW[0], TACTILE_YELLOW[1], TACTILE_YELLOW[2], 0.5);
}

export function emitAdaPedestrianRoute(buckets, cx, cz, cY, sY, g, w, d, route, ty, adaTransferRects = null, emittedPaintBarObbs = null) {
  if (!route) return;
  const cl = route.crosswalkLanding || null;
  const ax0 = cl ? cl.aisleX0 : route.ax0, ax1 = cl ? cl.aisleX1 : route.ax1, xm = (ax0 + ax1) * 0.5;
  if (route.kind === 'storefront-ramp') {
    if (cl) { emitStorefrontCrosswalkLanding(buckets, cx, cz, cY, sY, g, w, d, cl); return; }
    const rx0 = ax0 + 0.16, rx1 = ax1 - 0.16, z0 = route.zBack, z1 = route.walkZ;
    const yLot = sampleGridY(g, w, d, xm, z0) + 0.015, yWalk = sampleGridY(g, w, d, xm, -d * 0.5) + 0.125;
    const mk = (lx, lz, y) => { const p = toW(cx, cz, cY, sY, lx, lz); return [p[0], y, p[1]]; };
    pushUpQuad(buckets.concrete, mk(rx0, z0, yLot), mk(rx0, z1, yWalk), mk(rx1, z1, yWalk), mk(rx1, z0, yLot), RAMP_CONCRETE[0], RAMP_CONCRETE[1], RAMP_CONCRETE[2], 0.25);
    const zTac0 = z0 - 0.04, zTac1 = z0 - 0.24, yTac = yLot + (yWalk - yLot) * 0.25 + 0.012;
    pushUpQuad(buckets.paint, mk(rx0 + 0.06, zTac0, yTac), mk(rx0 + 0.06, zTac1, yTac), mk(rx1 - 0.06, zTac1, yTac), mk(rx1 - 0.06, zTac0, yTac), TACTILE_YELLOW[0], TACTILE_YELLOW[1], TACTILE_YELLOW[2], 0.5);
    return;
  }
  const zebraExcl = [...(adaTransferRects || []), ...(emittedPaintBarObbs || [])];
  if (route.kind === 'lot-divider') {
    const pA = toW(cx, cz, cY, sY, xm, route.zBack), pB = route.exitPt;
    const yA = sampleGridY(g, w, d, xm, route.zBack) + 0.018;
    const yB = sampleSafeY(ty, pB[0], pB[1]) + 0.24 + 0.018;
    const dx = pB[0] - pA[0], dz = pB[1] - pA[1], len = Math.hypot(dx, dz);
    if (len < 0.35) return;
    const nx = -dz / len, nz = dx / len, padHw = Math.min(1.24, (ax1 - ax0) * 0.42), steps = 3;
    let prevL = null, prevR = null;
    for (let s = 0; s <= steps; s++) {
      const f = s / steps, px = pA[0] + dx * f, pz = pA[1] + dz * f;
      const py = Math.max(yA + (yB - yA) * f, ty(px, pz) + 0.06);
      const cL = [px - nx * padHw, py, pz - nz * padHw], cR = [px + nx * padHw, py, pz + nz * padHw];
      if (prevL) {
        pushUpQuad(buckets.concrete, prevL, cL, cR, prevR, RAMP_CONCRETE[0], RAMP_CONCRETE[1], RAMP_CONCRETE[2], 0.25);
        const bot0 = Math.min(prevL[1] - 0.35, ty(prevL[0], prevL[2]) - 0.35), bot1 = Math.min(cL[1] - 0.35, ty(cL[0], cL[2]) - 0.35);
        pushQuad(buckets.retaining, prevR, [prevR[0], bot0, prevR[2]], [cR[0], bot1, cR[2]], cR, 0.50, 0.49, 0.47, 0.4, true);
        pushQuad(buckets.retaining, cL, [cL[0], bot1, cL[2]], [prevL[0], bot0, prevL[2]], prevL, 0.50, 0.49, 0.47, 0.4, true);
      }
      prevL = cL; prevR = cR;
    }
    const pZ0 = [pA[0] + (dx / len) * 0.36, pA[1] + (dz / len) * 0.36];
    const pZ1 = [pB[0] - (dx / len) * 0.16, pB[1] - (dz / len) * 0.16];
    emitWorldZebraBars(buckets, pZ0, pZ1, yA + 0.020, yB + 0.020, padHw - 0.08, 5, zebraExcl, emittedPaintBarObbs);
    for (const sgn of [-1, 1]) {
      const eOff = sgn * (padHw - 0.04), ox = nx * (eOff - 0.05), oz = nz * (eOff - 0.05), ix = nx * (eOff + 0.05), iz = nz * (eOff + 0.05);
      pushUpQuad(buckets.paint, [pA[0] + ox, yA + 0.021, pA[1] + oz], [pB[0] + ox, yB + 0.021, pB[1] + oz], [pB[0] + ix, yB + 0.021, pB[1] + iz], [pA[0] + ix, yA + 0.021, pA[1] + iz], ADA_BLUE[0], ADA_BLUE[1], ADA_BLUE[2], 0.5);
    }
    return;
  }
  if (route.kind === 'sidewalk-spur') {
    const pA = toW(cx, cz, cY, sY, xm, route.zBack), pB = route.exitPt;
    const yA = sampleGridY(g, w, d, xm, route.zBack) + 0.016;
    const yB = Number.isFinite(route.swTopY) ? (route.swTopY + 0.022) : (ty(pB[0], pB[1]) + 0.12);
    emitCommercialWalkwayMesh(buckets, pA, pB, yA, yB, ty, 1.15);
    const pZ0 = [pA[0] + route.outDir[0] * 0.36, pA[1] + route.outDir[1] * 0.36];
    emitWorldZebraBars(buckets, pZ0, [route.edgePt[0] + route.outDir[0] * 0.45, route.edgePt[1] + route.outDir[1] * 0.45], yA + 0.022, (yA + yB) * 0.5 + 0.022, 1.05, 4, zebraExcl, emittedPaintBarObbs);
    return;
  }
  if (route.kind === 'walkway-crosswalk') {
    emitWalkwayCrosswalk(buckets, cx, cz, cY, sY, g, w, d, route, ty, adaTransferRects, emittedPaintBarObbs);
    if (route.perimFootpath) emitAdaPerimeterFootpath(buckets, cx, cz, cY, sY, g, w, d, route.perimFootpath, ty);
  } else if (route.kind === 'perim-footpath' && route.perimFootpath) {
    emitAdaPerimeterFootpath(buckets, cx, cz, cY, sY, g, w, d, route.perimFootpath, ty);
  }
}

export function emitMedianIslandWithBreaks(buckets, cx, cz, cY, sY, w, d, g, x0, x1, zc, halfW, poleXs, pedBreaks = null) {
  let runs = [[x0, x1]];
  for (let i = 0; pedBreaks && i < pedBreaks.length; i++) {
    const [b0, b1] = pedBreaks[i], next = [];
    for (let k = 0; k < runs.length; k++) {
      const [a, c] = runs[k];
      if (b1 <= a || b0 >= c) { next.push([a, c]); continue; }
      if (b0 > a + 0.45) next.push([a, b0]);
      if (b1 < c - 0.45) next.push([b1, c]);
    }
    runs = next;
  }
  for (let r = 0; r < runs.length; r++) {
    const [ra, rb] = runs[r];
    if (rb - ra >= 0.65) emitMedianIsland(buckets, cx, cz, cY, sY, w, d, g, ra, rb, zc, halfW, poleXs);
  }
  for (let i = 0; pedBreaks && i < pedBreaks.length; i++) {
    const [b0, b1] = pedBreaks[i], xm = (b0 + b1) * 0.5, gy = sampleGridY(g, w, d, xm, zc);
    pushLocalBox(buckets.concrete, cx, cz, cY, sY, b0, b1, zc - halfW, zc + halfW, gy + 0.020, gy - 0.14, RAMP_CONCRETE[0], RAMP_CONCRETE[1], RAMP_CONCRETE[2]);
    pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, b0 + 0.07, zc - halfW, b0 + 0.07, zc + halfW, 0.055, 0.041, ZEBRA_WHITE);
    pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, b1 - 0.07, zc - halfW, b1 - 0.07, zc + halfW, 0.055, 0.041, ZEBRA_WHITE);
  }
}

export function pruneStallsBlockingAdaCrossings(carParkPreps, adaCrossings) {
  if (!adaCrossings || !adaCrossings.length) return;
  for (let p = 0; p < carParkPreps.length; p++) {
    const prep = carParkPreps[p], { cx, cz, cY, sY, lotId } = prep;
    const otherCross = adaCrossings.filter(c => c.lotId !== lotId);
    if (!otherCross.length) continue;
    for (const rp of prep.carParkPlan.rowPlans) {
      const zm = (rp.sz0 + rp.sz1) * 0.5;
      rp.kept = rp.kept.filter(slot => {
        if (rp.ada.adaSet.has(slot.i) || rp.ada.aisleSet.has(slot.i)) return true;
        const wp = toW(cx, cz, cY, sY, slot.sx, zm);
        return !pointInAdaCrossings(otherCross, wp[0], wp[1], 0.55);
      });
    }
  }
}
