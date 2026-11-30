/* unity-realistic-lots-frontage-walk.js - Raised pale-concrete landing plaza + continuous
   road-frontage sidewalk continuation carrying car-park central pedestrian spines smoothly
   along the lot's road edge to the nearest street corner / junction crosswalk. */
import {
  clamp, toW, sampleSafeY, pushQuad, sampleGridY, nearestRoad, pointHitsRoad, hitsAnyBuilding, pointInCorridors
} from './unity-realistic-lots-details.js';
import { pushUpQuad } from './unity-realistic-lots-union.js';
import { sampleSidewalkJoinY } from './unity-realistic-lots-sidewalk.js';

const FRONT_WALK_COL = [0.73, 0.72, 0.69];
const FRONT_CURB_COL = [0.58, 0.57, 0.54];
const TACTILE_YELLOW = [0.92, 0.78, 0.18];
const FRONT_WALK_HW = 0.86;
const MAX_FRONTAGE_RUN = 52.0;

function samplePrepsTopY(wx, wz, prep, g, allPreps, ty) {
  let y = -Infinity;
  const check = (p, gr) => {
    if (!p || !gr) return;
    const dx = wx - p.cx, dz = wz - p.cz, lx = dx * p.cY - dz * p.sY, lz = dx * p.sY + dz * p.cY;
    if (Math.abs(lx) <= p.w * 0.5 + 1.15 && Math.abs(lz) <= p.d * 0.5 + 1.15) {
      y = Math.max(y, sampleGridY(gr, p.w, p.d, clamp(lx, -p.w * 0.5, p.w * 0.5), clamp(lz, -p.d * 0.5, p.d * 0.5)));
    }
  };
  check(prep, g);
  for (let i = 0; allPreps && i < allPreps.length; i++) check(allPreps[i], allPreps[i]?.grid);
  return Number.isFinite(y) ? y : (ty ? sampleSafeY(ty, wx, wz) + 0.12 : 0.12);
}

function sampleFrontageSurfY(wx, wz, prep, g, allPreps, ty, roadSampler) {
  const lotY = samplePrepsTopY(wx, wz, prep, g, allPreps, ty) + 0.125;
  const swY = roadSampler?.sampleSidewalkY ? roadSampler.sampleSidewalkY(wx, wz) : NaN;
  const groundY = ty ? ty(wx, wz) + 0.13 : 0.13;
  return Math.max(lotY, groundY, Number.isFinite(swY) ? swY + 0.024 : -Infinity);
}

function emitLandingPlazaAndRamp(buckets, anchorPt, exitPt, outDir, prep, g, allPreps, ty, roadSampler) {
  const dx = exitPt[0] - anchorPt[0], dz = exitPt[1] - anchorPt[1], rawLen = Math.hypot(dx, dz);
  const tx = outDir ? outDir[0] : (rawLen > 0.1 ? dx / rawLen : 1);
  const tz = outDir ? outDir[1] : (rawLen > 0.1 ? dz / rawLen : 0);
  const nx = -tz, nz = tx;
  const deckLen = clamp(rawLen, 1.4, 12.0);
  const pBack = [anchorPt[0] - tx * 0.18, anchorPt[1] - tz * 0.18];
  const pRampTop = [anchorPt[0] + tx * 0.80, anchorPt[1] + tz * 0.80];
  const pFront = [anchorPt[0] + tx * deckLen, anchorPt[1] + tz * deckLen];
  const hw = 1.45;
  const yAsph = samplePrepsTopY(pBack[0], pBack[1], prep, g, allPreps, ty) + 0.022;
  const yMid = sampleFrontageSurfY(pRampTop[0], pRampTop[1], prep, g, allPreps, ty, roadSampler);
  const yFront = Math.max(yMid, sampleSidewalkJoinY(roadSampler, pFront, ty, 0.13));
  const pt3 = (p, lat, y) => [p[0] + nx * lat, y, p[1] + nz * lat];
  // Sloped curb-cut ramp facing the zebra spine + tactile warning bar
  pushUpQuad(buckets.concrete, pt3(pBack, -hw, yAsph), pt3(pRampTop, -hw, yMid), pt3(pRampTop, hw, yMid), pt3(pBack, hw, yAsph), 0.75, 0.74, 0.71, 0.25);
  const t0 = [anchorPt[0] + tx * 0.08, anchorPt[1] + tz * 0.08], t1 = [anchorPt[0] + tx * 0.44, anchorPt[1] + tz * 0.44];
  const yT0 = yAsph + (yMid - yAsph) * 0.28 + 0.015, yT1 = yAsph + (yMid - yAsph) * 0.66 + 0.015;
  pushUpQuad(buckets.paint, pt3(t0, -(hw - 0.14), yT0), pt3(t1, -(hw - 0.14), yT1), pt3(t1, hw - 0.14, yT1), pt3(t0, hw - 0.14, yT0), TACTILE_YELLOW[0], TACTILE_YELLOW[1], TACTILE_YELLOW[2], 0.5);
  // Segmented raised pale-concrete landing deck connecting smoothly out to road frontage
  const segs = clamp(Math.ceil((deckLen - 0.80) / 1.8), 1, 8);
  let prevL = pt3(pRampTop, -hw, yMid), prevR = pt3(pRampTop, hw, yMid);
  for (let s = 1; s <= segs; s++) {
    const f = s / segs, px = pRampTop[0] + (pFront[0] - pRampTop[0]) * f, pz = pRampTop[1] + (pFront[1] - pRampTop[1]) * f;
    const py = Math.max(yMid + (yFront - yMid) * f, sampleFrontageSurfY(px, pz, prep, g, allPreps, ty, roadSampler));
    const curL = pt3([px, pz], -hw, py), curR = pt3([px, pz], hw, py);
    pushUpQuad(buckets.concrete, prevL, curL, curR, prevR, FRONT_WALK_COL[0], FRONT_WALK_COL[1], FRONT_WALK_COL[2], 0.24);
    const bL0 = Math.min(prevL[1] - 0.45, ty(prevL[0], prevL[2]) - 0.45), bL1 = Math.min(curL[1] - 0.45, ty(curL[0], curL[2]) - 0.45);
    const bR0 = Math.min(prevR[1] - 0.45, ty(prevR[0], prevR[2]) - 0.45), bR1 = Math.min(curR[1] - 0.45, ty(curR[0], curR[2]) - 0.45);
    pushQuad(buckets.retaining, prevR, [prevR[0], bR0, prevR[2]], [curR[0], bR1, curR[2]], curR, FRONT_CURB_COL[0], FRONT_CURB_COL[1], FRONT_CURB_COL[2], 0.4, true);
    pushQuad(buckets.retaining, curL, [curL[0], bL1, curL[2]], [prevL[0], bL0, prevL[2]], prevL, FRONT_CURB_COL[0], FRONT_CURB_COL[1], FRONT_CURB_COL[2], 0.4, true);
    prevL = curL; prevR = curR;
  }
  return { hubPt: [pFront[0] - tx * 0.45, pFront[1] - tz * 0.45], nx, nz };
}

function traceRoadFrontageRun(startPt, dirSign, tx, tz, nearSegs, buildings, roadSampler, corridors) {
  const pts = [startPt];
  let cx = startPt[0], cz = startPt[1], ux = tx * dirSign, uz = tz * dirSign;
  let total = 0, hitJunction = false;
  const step = 2.0;
  for (let s = 0; s < Math.floor(MAX_FRONTAGE_RUN / step); s++) {
    const nx = cx + ux * step, nz = cz + uz * step;
    const r = nearestRoad(nearSegs, nx, nz, 14.5);
    if (!r) break;
    const rdx = r.bx - r.ax, rdz = r.bz - r.az, rLen = Math.max(1e-4, Math.hypot(rdx, rdz));
    let rtx = rdx / rLen, rtz = rdz / rLen;
    if (rtx * ux + rtz * uz < 0) { rtx = -rtx; rtz = -rtz; }
    let rnx = -rtz, rnz = rtx;
    if ((nx - r.x) * rnx + (nz - r.z) * rnz < 0) { rnx = -rnx; rnz = -rnz; }
    const baseHw = Math.max(2.4, r.hw);
    const carHw = roadSampler?.findEdgeOffset ? roadSampler.findEdgeOffset(r.x, r.z, rnx, rnz, rtx, rtz, baseHw) : baseHw;
    const targetD = carHw + 1.32;
    const px = r.x + rnx * targetD, pz = r.z + rnz * targetD;
    const segLen = Math.hypot(px - cx, pz - cz);
    if (segLen < 0.35 || segLen > 5.5) break;
    if (hitsAnyBuilding(buildings, -1, px, pz, 0.55) || pointHitsRoad(nearSegs, px, pz, 0.18)) break;
    if (corridors && pointInCorridors(corridors, px, pz, 0.25)) break;
    pts.push([px, pz]);
    total += segLen;
    // Smoothly align tangent with road; stop neatly if road turns sharply into a junction crossing
    const turnDot = ux * rtx + uz * rtz;
    ux = rtx; uz = rtz; cx = px; cz = pz;
    if (total >= 8.0 && turnDot < 0.86) { hitJunction = true; break; }
  }
  return { pts, total, hitJunction };
}

function emitFrontageRibbon(buckets, pts, prep, g, allPreps, ty, roadSampler) {
  if (!pts || pts.length < 2) return 0;
  let prevL = null, prevR = null, quads = 0;
  for (let i = 0; i < pts.length; i++) {
    const p = pts[i], a = pts[Math.max(0, i - 1)], b = pts[Math.min(pts.length - 1, i + 1)];
    const dx = b[0] - a[0], dz = b[1] - a[1], len = Math.max(1e-4, Math.hypot(dx, dz));
    const nx = -dz / len, nz = dx / len;
    const pL = [p[0] - nx * FRONT_WALK_HW, p[1] - nz * FRONT_WALK_HW];
    const pR = [p[0] + nx * FRONT_WALK_HW, p[1] + nz * FRONT_WALK_HW];
    const yL = sampleFrontageSurfY(pL[0], pL[1], prep, g, allPreps, ty, roadSampler);
    const yR = sampleFrontageSurfY(pR[0], pR[1], prep, g, allPreps, ty, roadSampler);
    const yTop = Math.max(yL, yR);
    const cL = [pL[0], yTop, pL[1]], cR = [pR[0], yTop, pR[1]];
    if (prevL) {
      pushUpQuad(buckets.concrete, prevL, cL, cR, prevR, FRONT_WALK_COL[0], FRONT_WALK_COL[1], FRONT_WALK_COL[2], 0.24);
      const bL0 = Math.min(prevL[1] - 0.42, ty(prevL[0], prevL[2]) - 0.42), bL1 = Math.min(cL[1] - 0.42, ty(cL[0], cL[2]) - 0.42);
      const bR0 = Math.min(prevR[1] - 0.42, ty(prevR[0], prevR[2]) - 0.42), bR1 = Math.min(cR[1] - 0.42, ty(cR[0], cR[2]) - 0.42);
      pushQuad(buckets.retaining, prevR, [prevR[0], bR0, prevR[2]], [cR[0], bR1, cR[2]], cR, FRONT_CURB_COL[0], FRONT_CURB_COL[1], FRONT_CURB_COL[2], 0.4, true);
      pushQuad(buckets.retaining, cL, [cL[0], bL1, cL[2]], [prevL[0], bL0, prevL[2]], prevL, FRONT_CURB_COL[0], FRONT_CURB_COL[1], FRONT_CURB_COL[2], 0.4, true);
      quads++;
    }
    prevL = cL; prevR = cR;
  }
  return quads;
}

export function emitPassageRoadFrontageWalk(buckets, prep, g, anchorPt, exitPt, outDir, allPreps, ty, roadSampler, unionCtx = null) {
  if (!anchorPt || !exitPt || !ty) return 0;
  const nearSegs = unionCtx?.nearSegs || null;
  const buildings = unionCtx?.buildings || null;
  const corridors = unionCtx?.allApronStrips || unionCtx?.allPreCorridors || null;
  const { hubPt, nx, nz } = emitLandingPlazaAndRamp(buckets, anchorPt, exitPt, outDir, prep, g, allPreps, ty, roadSampler);
  if (!nearSegs || !nearSegs.length) return 1;
  // Carry continuous frontage sidewalk in both directions along the road edge (prioritizing the junction side)
  let emitted = 1;
  for (const sgn of [-1, 1]) {
    const run = traceRoadFrontageRun(hubPt, sgn, nx, nz, nearSegs, buildings, roadSampler, corridors);
    if (run.pts.length >= 2 && run.total >= 2.0) {
      emitted += emitFrontageRibbon(buckets, run.pts, prep, g, allPreps, ty, roadSampler);
    }
  }
  return emitted;
}
