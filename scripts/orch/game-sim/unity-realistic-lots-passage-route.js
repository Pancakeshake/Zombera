/* unity-realistic-lots-passage-route.js - Connected car-park central passage routing:
   marches through adjacent merged car parks to real perimeter sidewalks/storefronts,
   prunes blocking stalls/medians, and never terminates on isolated in-aisle pads. */
import {
  clamp, toW, nearestRoad, pointHitsRoad, hitsAnyBuilding
} from './unity-realistic-lots-details.js';
import {
  rayObbDistance, pointInObb, pointInAdaCrossings
} from './unity-realistic-lots-union.js';
import { findSidewalkTopAlongRay } from './unity-realistic-lots-sidewalk.js';

const MAX_THROUGH_DIST = 34.0;
const SEAM_BRIDGE_TOL = 1.65;

export function isStorefrontBoundHit(b, wx, wz) {
  if (!b || !String(b.lotId || '').startsWith('comm-')) return false;
  const cY = Math.cos(b.yaw || 0), sY = Math.sin(b.yaw || 0);
  const dx = wx - b.cx, dz = wz - b.cz;
  const lx = dx * cY - dz * sY, lz = dx * sY + dz * cY;
  return Math.abs(lx) <= b.halfW + 0.45 && lz <= -b.halfD + 1.35;
}

export function rowHasAdaNearX(rp, px, tol) {
  if (!rp?.ada || !rp.kept) return false;
  for (let k = 0; k < rp.kept.length; k++) {
    const s = rp.kept[k];
    if ((rp.ada.adaSet?.has(s.i) || rp.ada.aisleSet?.has(s.i)) && Math.abs(s.sx - px) < tol) return true;
  }
  return false;
}

export function isPointNearThroat(plans, lx, lz, pad = 1.1) {
  for (let i = 0; plans && i < plans.length; i++) {
    const th = plans[i], r = (th.throatHalfW || 4.4) + pad;
    if (Math.abs(lx - th.lx) <= r && Math.abs(lz - th.lz) <= r) return true;
  }
  return false;
}

export function probeBuildingSpur(edgePt, outDir, buildings, nearSegs, maxDist = 13.0) {
  let best = null, bestD = maxDist;
  for (let i = 0; buildings && i < buildings.length; i++) {
    const b = buildings[i];
    if (!b || !(b.district >= 1 || b.h >= 12.2 || b.w * b.d >= 340)) continue;
    const obb = { cx: b.x, cz: b.z, yaw: b.yaw || 0, halfW: b.w * 0.5 + 1.05, halfD: b.d * 0.5 + 1.05 };
    const t = rayObbDistance(edgePt[0], edgePt[1], outDir[0], outDir[1], obb, 0.05);
    if (t <= 0.35 || t >= bestD) continue;
    const mid = [edgePt[0] + outDir[0] * (t * 0.5), edgePt[1] + outDir[1] * (t * 0.5)];
    if (pointHitsRoad(nearSegs, mid[0], mid[1], 0.35)) continue;
    bestD = t;
    best = { exitPt: [edgePt[0] + outDir[0] * (t + 0.35), edgePt[1] + outDir[1] * (t + 0.35)], dist: t };
  }
  return best;
}

function probeRoadSidewalkSpur(edgePt, outDir, nearSegs, buildings, roadSampler, maxDist = 15.0) {
  const hit = findSidewalkTopAlongRay(edgePt, outDir, nearSegs, roadSampler, maxDist);
  if (!hit || hit.reach > maxDist) return null;
  const mx = (edgePt[0] + hit.pt[0]) * 0.5, mz = (edgePt[1] + hit.pt[1]) * 0.5;
  if (hitsAnyBuilding(buildings, -1, mx, mz, 0.45)) return null;
  // Never cross an intervening road carriageway to reach a far-side sidewalk: anchor at the near road edge instead.
  let exitPt = hit.pt, swTopY = hit.topY;
  const steps = Math.max(2, Math.ceil(hit.reach / 0.85));
  for (let s = 1; s < steps; s++) {
    const t = (hit.reach * s) / steps;
    const px = edgePt[0] + outDir[0] * t, pz = edgePt[1] + outDir[1] * t;
    if (pointHitsRoad(nearSegs, px, pz, 0.15)) {
      const stopT = Math.max(1.2, t - 0.35);
      exitPt = [edgePt[0] + outDir[0] * stopT, edgePt[1] + outDir[1] * stopT];
      swTopY = roadSampler?.sampleSidewalkY?.(exitPt[0], exitPt[1]) ?? NaN;
      break;
    }
  }
  return {
    kind: 'sidewalk-spur',
    exitPt,
    swTopY,
    score: Math.max(0, hit.gapToEdge)
  };
}

export function isWalkPolylineClear(pts, buildings, nearSegs) {
  for (let i = 1; i < pts.length; i++) {
    const a = pts[i - 1], b = pts[i], isLast = i === pts.length - 1;
    const steps = clamp(Math.ceil(Math.hypot(b[0] - a[0], b[1] - a[1]) / 1.8), 2, 14);
    for (let s = 1; s <= steps; s++) {
      const f = s / steps, px = a[0] + (b[0] - a[0]) * f, pz = a[1] + (b[1] - a[1]) * f;
      if (hitsAnyBuilding(buildings, -1, px, pz, 0.35)) return false;
      if (!(isLast && s === steps) && pointHitsRoad(nearSegs, px, pz, 0.22)) return false;
    }
  }
  return true;
}

function pointInsideOtherBound(wx, wz, allBounds, skipIds, pad = 0.08) {
  for (let i = 0; allBounds && i < allBounds.length; i++) {
    const b = allBounds[i];
    if (!b || skipIds.has(b.lotId)) continue;
    if (pointInObb(b, wx, wz, pad)) return b;
  }
  return null;
}

function probeTangentRoadHit(px, pz, tDir, dRun, nearSegs, roadSampler) {
  const rayHit = findSidewalkTopAlongRay([px - tDir[0] * 1.15, pz - tDir[1] * 1.15], tDir, nearSegs, roadSampler, 3.6);
  if (rayHit && rayHit.onSidewalk) return { targetPt: rayHit.pt, swTopY: rayHit.topY, runLen: dRun };
  const r = nearestRoad(nearSegs, px, pz, 5.5);
  if (!r) return null;
  const baseHw = Math.max(2.4, r.hw);
  const carHw = roadSampler?.findEdgeOffset
    ? roadSampler.findEdgeOffset(r.x, r.z, -tDir[0], -tDir[1], tDir[1], -tDir[0], baseHw)
    : baseHw;
  if (r.dist > carHw + 1.85) return null;
  const vx = px - r.x, vz = pz - r.z, vLen = Math.max(1e-4, Math.hypot(vx, vz));
  const pt = [r.x + (vx / vLen) * (carHw + 1.15), r.z + (vz / vLen) * (carHw + 1.15)];
  return { targetPt: pt, swTopY: roadSampler?.sampleSidewalkY?.(pt[0], pt[1]) ?? NaN, runLen: dRun };
}

function marchAlongTangentToDestination(startPt, tDir, minRun, maxRun, allBounds, selfIds, nearSegs, buildings, roadSampler) {
  for (let dRun = 1.0; dRun <= maxRun; dRun += 1.15) {
    const px = startPt[0] + tDir[0] * dRun, pz = startPt[1] + tDir[1] * dRun;
    if (hitsAnyBuilding(buildings, -1, px, pz, 0.35)) {
      const bSpur = probeBuildingSpur([px - tDir[0] * 1.15, pz - tDir[1] * 1.15], tDir, buildings, nearSegs);
      return bSpur ? { targetPt: bSpur.exitPt, runLen: dRun } : null;
    }
    const rHit = probeTangentRoadHit(px, pz, tDir, dRun, nearSegs, roadSampler);
    if (rHit) return rHit;
    if (dRun < minRun) continue;
    const hitB = pointInsideOtherBound(px, pz, allBounds, selfIds, 0.20);
    if (hitB) return isStorefrontBoundHit(hitB, px, pz) ? { targetPt: [px + tDir[0] * 0.45, pz + tDir[1] * 0.45], runLen: dRun } : null;
  }
  return null;
}

function probeFarEdgeSidewalkRunner(farEdgePt, outDir, traversedIds, allBounds, nearSegs, buildings, roadSampler) {
  const elbowPt = [farEdgePt[0] + outDir[0] * 0.92, farEdgePt[1] + outDir[1] * 0.92];
  if (hitsAnyBuilding(buildings, -1, elbowPt[0], elbowPt[1], 0.35) || pointHitsRoad(nearSegs, elbowPt[0], elbowPt[1], 0.20)) return null;
  if (pointInsideOtherBound(elbowPt[0], elbowPt[1], allBounds, new Set(), 0.05)) return null;
  const tx = -outDir[1], tz = outDir[0];
  let best = null;
  for (const sgn of [-1, 1]) {
    const hit = marchAlongTangentToDestination(elbowPt, [sgn * tx, sgn * tz], 1.5, 22.0, allBounds, traversedIds, nearSegs, buildings, roadSampler);
    if (!hit) continue;
    const walkwayPts = [farEdgePt, elbowPt, hit.targetPt];
    if (!isWalkPolylineClear(walkwayPts, buildings, nearSegs)) continue;
    const score = hit.runLen + 3.0;
    if (!best || score < best.score) best = { kind: 'perim-walkway', exitPt: hit.targetPt, walkwayPts, score };
  }
  return best;
}

function marchThroughAdjacentLots(edgePt, outDir, selfLotId, allBounds, nearSegs, buildings) {
  const traversed = new Set([selfLotId]), selfOnly = new Set([selfLotId]);
  let lastInsideD = 0, lastBound = null, gapRun = 0;
  for (let dist = 0.5; dist <= MAX_THROUGH_DIST; dist += 0.5) {
    const px = edgePt[0] + outDir[0] * dist, pz = edgePt[1] + outDir[1] * dist;
    if (hitsAnyBuilding(buildings, -1, px, pz, 0.35)) {
      return { hitBuildingAt: dist, farEdgePt: [px, pz], traversed, lastBound, throughDist: lastInsideD };
    }
    if (pointHitsRoad(nearSegs, px, pz, 0.25)) break;
    const hitB = pointInsideOtherBound(px, pz, allBounds, selfOnly, 0.10);
    if (hitB) { traversed.add(hitB.lotId); lastInsideD = dist; lastBound = hitB; gapRun = 0; continue; }
    gapRun = lastInsideD > 0 ? gapRun + 0.5 : 0;
    if (gapRun > SEAM_BRIDGE_TOL || (lastInsideD === 0 && dist > 7.8)) break;
  }
  if (!lastBound || lastInsideD < 1.0) return null;
  return { hitBuildingAt: 0, farEdgePt: [edgePt[0] + outDir[0] * lastInsideD, edgePt[1] + outDir[1] * lastInsideD], traversed, lastBound, throughDist: lastInsideD };
}

function resolveThroughLotLanding(prep, edgePt, outDir, sideSign, allBounds, nearSegs, buildings, roadSampler) {
  const march = marchThroughAdjacentLots(edgePt, outDir, prep.lotId, allBounds, nearSegs, buildings);
  if (!march || march.throughDist < 1.0) return null;
  const { farEdgePt, traversed, throughDist, hitBuildingAt } = march;
  let far = null;
  if (hitBuildingAt > 0) {
    const bSpur = probeBuildingSpur(farEdgePt, outDir, buildings, nearSegs, 6.0);
    if (bSpur) far = { kind: 'building-spur', exitPt: bSpur.exitPt, score: bSpur.dist + 0.5 };
  } else {
    far = probeRoadSidewalkSpur(farEdgePt, outDir, nearSegs, buildings, roadSampler, 16.5)
      || (() => {
        const bs = probeBuildingSpur(farEdgePt, outDir, buildings, nearSegs, 13.0);
        return bs ? { kind: 'building-spur', exitPt: bs.exitPt, score: bs.dist + 0.5 } : null;
      })()
      || probeFarEdgeSidewalkRunner(farEdgePt, outDir, traversed, allBounds, nearSegs, buildings, roadSampler);
  }
  if (!far) return null;
  return {
    kind: 'through-lot-crossing',
    sideSign, edgePt, farEdgePt,
    exitPt: far.exitPt,
    swTopY: far.swTopY ?? NaN,
    farKind: far.kind,
    walkwayPts: far.walkwayPts || null,
    outDir,
    traversedLotIds: [...traversed].filter(id => id !== prep.lotId),
    throughDist,
    score: throughDist * 0.35 + far.score
  };
}

function findNearestAdjacentBound(probeIn, outDir, lotId, allBounds) {
  let bestBound = null, bestGap = Infinity;
  for (let i = 0; allBounds && i < allBounds.length; i++) {
    const b = allBounds[i];
    if (!b || b.lotId === lotId) continue;
    const t = rayObbDistance(probeIn[0], probeIn[1], outDir[0], outDir[1], b, 0.05);
    if (t <= 7.8 && t - 0.85 < bestGap) { bestGap = t - 0.85; bestBound = b; }
  }
  return bestBound ? { bestBound, bestGap } : null;
}

export function probePassagePerimeterTarget(prep, passX, sideSign, rowPlan, allBounds, nearSegs, buildings, roadSampler) {
  if (rowHasAdaNearX(rowPlan, passX, 2.8)) return null;
  const { cx, cz, cY, sY, d, lotId, plans } = prep, hd = d * 0.5;
  if (isPointNearThroat(plans, passX, sideSign * (hd - 2.6), 0.7)) return null;
  const outDir = [sideSign * sY, sideSign * cY];
  const edgePt = toW(cx, cz, cY, sY, passX, sideSign * hd);
  const adj = findNearestAdjacentBound(toW(cx, cz, cY, sY, passX, sideSign * (hd - 0.85)), outDir, lotId, allBounds);
  if (adj) {
    const hitD = Math.max(0.25, adj.bestGap + 0.35);
    if (isStorefrontBoundHit(adj.bestBound, edgePt[0] + outDir[0] * hitD, edgePt[1] + outDir[1] * hitD)) {
      const reach = Math.max(1.25, adj.bestGap + 0.85);
      return { kind: 'storefront-join', sideSign, edgePt, exitPt: [edgePt[0] + outDir[0] * reach, edgePt[1] + outDir[1] * reach], outDir, score: adj.bestGap - 1.5 };
    }
    return resolveThroughLotLanding(prep, edgePt, outDir, sideSign, allBounds, nearSegs, buildings, roadSampler);
  }
  const roadSpur = probeRoadSidewalkSpur(edgePt, outDir, nearSegs, buildings, roadSampler, 14.5);
  if (roadSpur) return { ...roadSpur, sideSign, edgePt, outDir };
  const bSpur = probeBuildingSpur(edgePt, outDir, buildings, nearSegs, 13.0);
  return bSpur ? { kind: 'building-spur', sideSign, edgePt, exitPt: bSpur.exitPt, outDir, score: bSpur.dist + 0.5 } : null;
}

export function probePerimeterSidewalkRunner(prep, passX, sideSign, rowPlan, allBounds, nearSegs, buildings, roadSampler) {
  if (rowHasAdaNearX(rowPlan, passX, 2.8)) return null;
  const { cx, cz, cY, sY, w, d, lotId, plans } = prep, hw = w * 0.5, hd = d * 0.5;
  if (isPointNearThroat(plans, passX, sideSign * (hd - 2.6), 0.7)) return null;
  const edgePt = toW(cx, cz, cY, sY, passX, sideSign * hd);
  const elbowPt = toW(cx, cz, cY, sY, passX, sideSign * (hd + 0.92));
  if (hitsAnyBuilding(buildings, -1, elbowPt[0], elbowPt[1], 0.35) || pointHitsRoad(nearSegs, elbowPt[0], elbowPt[1], 0.20)) return null;
  if (pointInsideOtherBound(elbowPt[0], elbowPt[1], allBounds, new Set([lotId]), 0.12)) return null;
  const selfIds = new Set([lotId]);
  let best = null;
  for (const xDir of [-1, 1]) {
    const tDir = [xDir * cY, -xDir * sY];
    const minRun = Math.max(0.5, hw - xDir * passX);
    const hit = marchAlongTangentToDestination(elbowPt, tDir, minRun, minRun + 14.5, allBounds, selfIds, nearSegs, buildings, roadSampler);
    if (!hit) continue;
    const walkwayPts = [edgePt, elbowPt, hit.targetPt];
    if (!isWalkPolylineClear(walkwayPts, buildings, nearSegs)) continue;
    const score = hit.runLen + 3.5;
    if (!best || score < best.score) best = { kind: 'perim-walkway', sideSign, edgePt, exitPt: hit.targetPt, walkwayPts, score };
  }
  return best;
}

function pruneLotRowsForCrossing(op, rows, crossList) {
  const { cx, cz, cY, sY } = op;
  for (let r = 0; r < rows.length; r++) {
    const rp = rows[r], zm = (rp.sz0 + rp.sz1) * 0.5;
    rp.kept = rp.kept.filter(slot => {
      if (rp.ada?.adaSet?.has(slot.i) || rp.ada?.aisleSet?.has(slot.i)) return true;
      const wp = toW(cx, cz, cY, sY, slot.sx, zm);
      return !pointInAdaCrossings(crossList, wp[0], wp[1], 0.65);
    });
  }
}

function addMedianBreaksForCrossing(op, plan, throughCross) {
  const bays = plan.interior?.bays;
  if (!bays || !bays.length) return;
  const { cx, cz, cY, sY } = op, dx = throughCross.x1 - throughCross.x0, dz = throughCross.z1 - throughCross.z0;
  const n = clamp(Math.ceil(Math.hypot(dx, dz) / 0.5), 4, 48), halfBand = plan.interior.islandW * 0.5 + 1.35;
  for (let bi = 0; bi < bays.length; bi++) {
    let minLx = Infinity, maxLx = -Infinity;
    for (let k = 0; k <= n; k++) {
      const wx = throughCross.x0 + (dx * k) / n, wz = throughCross.z0 + (dz * k) / n;
      const lx = (wx - cx) * cY - (wz - cz) * sY, lz = (wx - cx) * sY + (wz - cz) * cY;
      if (Math.abs(lz - bays[bi]) <= halfBand) { minLx = Math.min(minLx, lx - 1.30); maxLx = Math.max(maxLx, lx + 1.30); }
    }
    if (minLx < maxLx) {
      const list = plan.medianBreaks.get(bi) || [];
      list.push([minLx, maxLx]);
      plan.medianBreaks.set(bi, list);
    }
  }
}

export function pruneOtherLotFeaturesForThroughCrossing(carParkPreps, selfLotId, throughCross) {
  if (!carParkPreps || !throughCross) return;
  const crossList = [throughCross];
  for (let p = 0; p < carParkPreps.length; p++) {
    const op = carParkPreps[p], plan = op?.carParkPlan;
    if (!plan || op.lotId === selfLotId) continue;
    pruneLotRowsForCrossing(op, [...(plan.rowPlans || []), ...(plan.interiorRows || [])], crossList);
    addMedianBreaksForCrossing(op, plan, throughCross);
  }
}
