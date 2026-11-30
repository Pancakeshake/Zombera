/* unity-realistic-lots-access.js - Full-depth curb-cut driveway aprons reaching the black
   asphalt gutter, curved-edge terminal projection, single-plane monotonic ramp grading,
   entrance throat planning & residential lot orchestration. */
import {
  clamp, hash01, toW, pushQuad, sampleGridY, nearestRoad,
  pointHitsBuilding, hitsAnyBuilding, findLotParcel,
  emitResidentialLawnAndBeds, tryDrivewayPath, pointInCorridors
} from './unity-realistic-lots-details.js';
import {
  createRoadEdgeSampler, clampParcelToFlatYard, computeFrontageVariant, emitHillsideFrontStairs,
  emitBackyardPatio, emitHillsideRetainingTerraces
} from './unity-realistic-lots-terraces.js';
import {
  buildApronSweptCorridor, isStallBlockedBySweptPaths, computeLotEdgeJoin, isApronGeometryAcceptable,
  emitTaperedCurbSegment, emitApronJoinFillets, projectRoadEdgeFull, detectCurvedMouth, solveApronHeights
} from './unity-realistic-lots-apron-math.js';
import {
  pushUpQuad, clipEdgeByThroats, computeApronSideBridges, emitApronWedgeInfill
} from './unity-realistic-lots-union.js';
import {
  resolveApronCrossColor, emitApronVergeBatter, emitDroppedApronGuideStrips, emitDroppedApronFlareWings, emitDrivewayMouthCurbReturns, emitFlushAsphaltCurbCutThroat, detectAcuteApronCorners, emitAcuteApronCornerReturns
} from './unity-realistic-lots-apron-crossing.js';
import { emitCornerFrontYardBoundary, emitRearYardDressing, emitResidentialRearFences, prepareRearGateWalkway } from './unity-realistic-lots-frontage.js';

export {
  createRoadEdgeSampler, clampParcelToFlatYard, emitHillsideFrontStairs, clipEdgeByThroats,
  pointInCorridors as isWorldPointInCorridors, buildApronSweptCorridor, isStallBlockedBySweptPaths, computeLotEdgeJoin
};

const APRON_BASE_HW = 2.6, APRON_FLARE = 0.0, CURVED_APRON_FLARE = 0.0, THROAT_PAD = 1.8;
const GUTTER_TOE_D = 0.0, FEATHER_TOE_D = -0.04, CURB_TOP_D = 0.0, CURB_BACK_D = 0.24;
const COL_FRACS = [-1, -0.5, 0, 0.5, 1];
const SIDE_CURB_ZERO_OFF = -0.02, SIDE_CURB_TAPER_SPAN = 0.26;
const FIRE_YELLOW = [0.92, 0.74, 0.16];

function resolveRampTopD(roadSampler, rx, rz, rnx, rnz, carHw, hasVerge, walkOutD) {
  if (hasVerge) {
    return roadSampler?.findVergeOuterOffset
      ? roadSampler.findVergeOuterOffset(rx, rz, rnx, rnz, carHw, walkOutD)
      : clamp(1.12, 0.72, Math.max(0.76, walkOutD - 1.05));
  }
  const maxRamp = Math.max(0.64, Math.min(0.84, walkOutD - 1.15));
  return clamp(walkOutD * 0.34, 0.62, maxRamp);
}

function roadEdgeBasis(candEdge, r, roadSampler = null) {
  const rdx = r.bx - r.ax, rdz = r.bz - r.az, rLen = Math.max(1e-4, Math.hypot(rdx, rdz));
  const rtx = rdx / rLen, rtz = rdz / rLen;
  let rnx = -rtz, rnz = rtx;
  if ((candEdge[0] - r.x) * rnx + (candEdge[1] - r.z) * rnz < 0) { rnx = -rnx; rnz = -rnz; }
  const baseHw = Math.max(2.4, r.hw);
  const carHw = roadSampler?.findEdgeOffset ? roadSampler.findEdgeOffset(r.x, r.z, rnx, rnz, rtx, rtz, baseHw) : baseHw;
  const curbCx = r.x + rnx * carHw, curbCz = r.z + rnz * carHw;
  const endCx = r.x + rnx * (carHw + FEATHER_TOE_D), endCz = r.z + rnz * (carHw + FEATHER_TOE_D);
  return { rtx, rtz, rnx, rnz, curbCx, curbCz, endCx, endCz, carHw };
}

function isApronBlocked(s0x, s0z, ux, uz, nx, nz, totalLen, buildings, skipIdx) {
  const probes = clamp(Math.ceil(totalLen / 3.0), 4, 10);
  for (let s = 1; s <= probes; s++) {
    const t = s / probes, px = s0x + ux * (totalLen * t), pz = s0z + uz * (totalLen * t);
    for (const off of [0, -2.15, 2.15]) {
      const wx = px + nx * off, wz = pz + nz * off;
      if (hitsAnyBuilding(buildings, skipIdx, wx, wz, 0.25)) return true;
      if (skipIdx >= 0 && s >= 2 && buildings[skipIdx] && pointHitsBuilding(buildings[skipIdx], wx, wz, 0.05)) return true;
    }
  }
  return false;
}

function scoreEdgeCandidate(wp, r, owx, owz, ox, lz, aisleZs, limZ, strongAisle, hd) {
  const rdx = r.bx - r.ax, rdz = r.bz - r.az, rLen = Math.max(1e-4, Math.hypot(rdx, rdz));
  let rnx = -rdz / rLen, rnz = rdx / rLen;
  if ((wp[0] - r.x) * rnx + (wp[1] - r.z) * rnz < 0) { rnx = -rnx; rnz = -rnz; }
  const align = -(owx * rnx + owz * rnz), alignPen = align < 0.75 ? (0.75 - align) * 14.0 : 0;
  let aisleAdj = 0;
  if (aisleZs.length && ox !== 0) {
    let bestD = Infinity;
    for (let k = 0; k < aisleZs.length; k++) bestD = Math.min(bestD, Math.abs(lz - clamp(aisleZs[k], -limZ, limZ)));
    aisleAdj = -(strongAisle ? 6.5 : 3.5) * clamp(1 - bestD / 1.4, 0, 1);
    if (strongAisle && bestD > 2.0) aisleAdj += (Math.abs(lz) > hd - 6.0 ? 12.0 : 5.5);
  }
  return r.dist + aisleAdj + alignPen;
}

function buildApronCandidates(cx, cz, cY, sY, w, d, nearSegs, avoidNegZ, prev, preferAisle) {
  const maxRoadDist = prev ? 30 : 52, road = nearestRoad(nearSegs, cx, cz, 52);
  const dx = road ? road.x - cx : 0, dz = road ? road.z - cz : 0, rlx = dx * cY - dz * sY, rlz = dx * sY + dz * cY;
  const hw = w * 0.5, hd = d * 0.5, strongAisle = Array.isArray(preferAisle) || typeof preferAisle === 'number';
  const aisleZs = Array.isArray(preferAisle) ? preferAisle.filter(Number.isFinite) : (typeof preferAisle === 'number' && Number.isFinite(preferAisle) ? [preferAisle] : (preferAisle ? [0] : []));
  const limX = Math.max(0, hw - (hw >= 7.5 ? 4.8 : (hw >= 5.5 ? 3.2 : 2.65))), limZ = Math.max(0, hd - (hd >= 7.5 ? 4.8 : (hd >= 5.5 ? 3.2 : 2.65)));
  const xSt = limX > 0.35 ? [clamp(rlx, -limX, limX), 0, -limX * 0.55, limX * 0.55] : [0];
  const zBase = limZ > 0.35 ? [0, clamp(rlz, -limZ, limZ), -limZ * 0.55, limZ * 0.55] : [0];
  const zSt = aisleZs.length ? [...aisleZs.map(z => clamp(z, -limZ, limZ)), ...zBase] : zBase, raw = [], ranked = [];
  for (const sx of xSt) { raw.push([sx, hd, 0, 1]); if (!avoidNegZ) raw.push([sx, -hd, 0, -1]); }
  for (const sz of zSt) { raw.push([hw, sz, 1, 0]); raw.push([-hw, sz, -1, 0]); }
  for (let i = 0; i < raw.length; i++) {
    const [lx, lz, ox, oz] = raw[i], sideKey = ox * 2 + oz;
    if (prev && sideKey === prev.sideKey) continue;
    const wp = toW(cx, cz, cY, sY, lx, lz), r = nearestRoad(nearSegs, wp[0], wp[1], maxRoadDist);
    if (!r) continue;
    const owx = ox * cY + oz * sY, owz = -ox * sY + oz * cY;
    ranked.push({ lx, lz, ox, oz, wp, r, score: scoreEdgeCandidate(wp, r, owx, owz, ox, lz, aisleZs, limZ, strongAisle, hd), sideKey, owx, owz });
  }
  return ranked.sort((a, b) => a.score - b.score);
}

function pickSingleApron(ranked, buildings, skipIdx, prev, roadSampler = null, lotDims = null) {
  const maxGap = prev ? 30 : 38;
  for (const strict of (prev ? [true] : [true, false])) {
    for (let c = 0; c < ranked.length; c++) {
      const it = ranked[c], { wp: edgePt, r, sideKey, owx, owz } = it, basis = roadEdgeBasis(edgePt, r, roadSampler);
      const vx = basis.curbCx - edgePt[0], vz = basis.curbCz - edgePt[1], gap = Math.hypot(vx, vz);
      if (gap < 0.35 || gap > maxGap || (prev && (r.x - prev.rx) ** 2 + (r.z - prev.rz) ** 2 < 64)) continue;
      const ux = vx / gap, uz = vz / gap, nx = -uz, nz = ux, back = 0.45;
      const join = lotDims ? computeLotEdgeJoin(lotDims.cx, lotDims.cz, lotDims.cY, lotDims.sY, lotDims.w, lotDims.d, sideKey, it.lx, it.lz, it.ox, it.oz, ux, uz, nx, nz, APRON_BASE_HW) : null;
      if (!isApronGeometryAcceptable(join, ux, uz, owx, owz, basis.rnx, basis.rnz, strict)) continue;
      const laneOk = roadSampler?.hasDeckMesh ? (roadSampler.hasDeckNear(r.x, r.z, Math.max(3.6, basis.carHw + 1.4)) && (roadSampler.hasDeckNear(basis.endCx, basis.endCz, 3.8) || Number.isFinite(roadSampler.sampleDeckY?.(r.x + basis.rnx * Math.max(0.5, basis.carHw - 0.5), r.z + basis.rnz * Math.max(0.5, basis.carHw - 0.5))))) : true;
      if (!laneOk) continue;
      const s0x = edgePt[0] - ux * back, s0z = edgePt[1] - uz * back, totalLen = gap + back;
      if (isApronBlocked(s0x, s0z, ux, uz, nx, nz, totalLen, buildings, skipIdx)) continue;
      let rtx = basis.rtx, rtz = basis.rtz;
      if (rtx * nx + rtz * nz < 0) { rtx = -rtx; rtz = -rtz; }
      const cosAngle = Math.max(0.62, Math.abs(ux * owx + uz * owz)), projHalfW = APRON_BASE_HW / cosAngle;
      const hasVerge = roadSampler?.hasVergeAt ? roadSampler.hasVergeAt(r.x, r.z, basis.rnx, basis.rnz, basis.carHw) : (basis.carHw <= 3.35);
      const walkOutD = roadSampler?.findWalkOuterOffset ? roadSampler.findWalkOuterOffset(r.x, r.z, basis.rnx, basis.rnz, basis.carHw, hasVerge) : (hasVerge ? 2.45 : 2.20);
      const perpL = join ? (join.lotJoinL[0] - basis.curbCx) * basis.rnx + (join.lotJoinL[1] - basis.curbCz) * basis.rnz : gap;
      const perpR = join ? (join.lotJoinR[0] - basis.curbCx) * basis.rnx + (join.lotJoinR[1] - basis.curbCz) * basis.rnz : gap;
      const joinCurbL = perpL > walkOutD + 0.18, joinCurbR = perpR > walkOutD + 0.18;
      const cdx = lotDims ? basis.curbCx - lotDims.cx : 0, cdz = lotDims ? basis.curbCz - lotDims.cz : 0;
      const curbLx = lotDims ? cdx * lotDims.cY - cdz * lotDims.sY : it.lx, curbLz = lotDims ? cdx * lotDims.sY + cdz * lotDims.cY : it.lz;
      return detectAcuteApronCorners({
        lx: it.lx, lz: it.lz, ox: it.ox, oz: it.oz, sideKey, edgePt, rx: r.x, rz: r.z, road: r,
        s0x, s0z, curbCx: basis.curbCx, curbCz: basis.curbCz, endCx: basis.endCx, endCz: basis.endCz,
        ux, uz, nx, nz, rtx, rtz, rnx: basis.rnx, rnz: basis.rnz, totalLen, gap, cosAngle,
        apronHalfW: APRON_BASE_HW, edgeClipHalfW: projHalfW + 0.65, throatHalfW: projHalfW + THROAT_PAD,
        ...(join || {}), joinCurbL, joinCurbR, hasJoinedCurbs: joinCurbL || joinCurbR, curbLx, curbLz
      }, lotDims);
    }
  }
  return null;
}

export function planEntranceAprons(cx, cz, cY, sY, w, d, nearSegs, buildings, skipIdx, avoidNegZ, maxAprons = 1, preferAisle = false, roadSampler = null) {
  const plans = [], lotDims = { cx, cz, cY, sY, w, d };
  let prev = null;
  for (let pass = 0; pass < maxAprons; pass++) {
    const pick = pickSingleApron(buildApronCandidates(cx, cz, cY, sY, w, d, nearSegs, avoidNegZ, prev, preferAisle), buildings, skipIdx, prev, roadSampler, lotDims);
    if (!pick) break;
    plans.push(pick); prev = pick;
  }
  return plans;
}

export function isStallInThroat(throats, sx, stallW, sz0, sz1, w, d) {
  if (!throats || !throats.length) return false;
  const xA = sx - stallW * 0.5, xB = sx + stallW * 0.5, hw = w * 0.5, hd = d * 0.5;
  for (let i = 0; i < throats.length; i++) {
    const th = throats[i], thW = th.throatHalfW, cw = (th.apronHalfW || 2.6) + 1.2;
    const x0 = Math.min(th.lx - thW, (th.curbLx ?? th.lx) - cw), x1 = Math.max(th.lx + thW, (th.curbLx ?? th.lx) + cw);
    const z0 = Math.min(th.lz - thW, (th.curbLz ?? th.lz) - cw), z1 = Math.max(th.lz + thW, (th.curbLz ?? th.lz) + cw);
    if (th.oz > 0 && xB >= x0 && xA <= x1 && sz1 >= hd - 5.8) return true;
    if (th.oz < 0 && xB >= x0 && xA <= x1 && sz0 <= -hd + 5.8) return true;
    if (th.ox > 0 && xB >= hw - 6.6 && sz1 >= z0 && sz0 <= z1) return true;
    if (th.ox < 0 && xA <= -hw + 6.6 && sz1 >= z0 && sz0 <= z1) return true;
  }
  return false;
}

export function isPointInThroat(throats, lx, lz, pad = 0.8) {
  if (!throats || !throats.length) return false;
  for (let i = 0; i < throats.length; i++) {
    const th = throats[i], r = th.throatHalfW + pad;
    if (Math.abs(lx - th.lx) <= r && Math.abs(lz - th.lz) <= r) return true;
  }
  return false;
}

const flareAtPerp = (perpD, flareStartD, maxFlare) => (maxFlare <= 0 || perpD >= flareStartD ? 0 : maxFlare * Math.pow(clamp((flareStartD - perpD) / Math.max(0.45, flareStartD - GUTTER_TOE_D), 0, 1), 1.35));
const isInsideRect = (wx, wz, cx, cz, cY, sY, hw, hd, pad) => Math.abs((wx - cx) * cY - (wz - cz) * sY) < hw + pad && Math.abs((wx - cx) * sY + (wz - cz) * cY) < hd + pad;

function isInOtherCarPark(otherBounds, selfLotId, wx, wz) {
  for (let i = 0; otherBounds && i < otherBounds.length; i++) {
    const cp = otherBounds[i];
    if (cp.lotId !== selfLotId && isInsideRect(wx, wz, cp.cx, cp.cz, Math.cos(cp.yaw), Math.sin(cp.yaw), cp.halfW, cp.halfD, 0.22)) return true;
  }
  return false;
}

function emitApronSideCurb(buckets, p0, p1, isRight, h0, h1, otherBounds, lotId) {
  if (Math.hypot(p1[0] - p0[0], p1[2] - p0[2]) < 0.04) return;
  if (isInOtherCarPark(otherBounds, lotId, p0[0], p0[2]) || isInOtherCarPark(otherBounds, lotId, (p0[0] + p1[0]) * 0.5, (p0[2] + p1[2]) * 0.5) || isInOtherCarPark(otherBounds, lotId, p1[0], p1[2])) return;
  if (isRight) emitTaperedCurbSegment(buckets, p0, p1, h0, h1, false, false);
  else emitTaperedCurbSegment(buckets, p1, p0, h1, h0, false, false);
}

function emitApronEdgeStripe(buckets, p0, p1, midC) {
  const dx = p1[0] - p0[0], dz = p1[2] - p0[2], len = Math.hypot(dx, dz);
  if (len < 0.08) return;
  let inX = -dz / len, inZ = dx / len;
  if (inX * (midC[0] - (p0[0] + p1[0]) * 0.5) + inZ * (midC[1] - (p0[2] + p1[2]) * 0.5) < 0) { inX = -inX; inZ = -inZ; }
  const a0 = [p0[0] + inX * 0.12, p0[1] + 0.036, p0[2] + inZ * 0.12], a1 = [p1[0] + inX * 0.12, p1[1] + 0.036, p1[2] + inZ * 0.12];
  const b0 = [p0[0] + inX * 0.26, p0[1] + 0.036, p0[2] + inZ * 0.26], b1 = [p1[0] + inX * 0.26, p1[1] + 0.036, p1[2] + inZ * 0.26];
  pushUpQuad(buckets.paint, a0, a1, b1, b0, FIRE_YELLOW[0], FIRE_YELLOW[1], FIRE_YELLOW[2], 0.5);
}

function emitApronApproachEdges(buckets, prev, cur, cfg, brL, brR) {
  const { walkOutD, skirtCol, addCurbs, joinCurbL, joinCurbR, lotEdgeOut, ty, otherBounds, lotId, rnx, rnz, curbCx, curbCz, isCommercialApron, skipWalkCurbL, skipWalkCurbR, roadSampler } = cfg;
  const midC = [(prev.pC[0] + cur.pC[0]) * 0.5, (prev.pC[2] + cur.pC[2]) * 0.5];
  if (!brR) emitApronVergeBatter(buckets, prev.pR, cur.pR, midC, ty, roadSampler, skirtCol);
  if (!brL) emitApronVergeBatter(buckets, cur.pL, prev.pL, midC, ty, roadSampler, skirtCol);
  if (!addCurbs) return;
  const pDist = (p, st) => {
    const raw = curbCx !== undefined ? (p[0] - curbCx) * rnx + (p[2] - curbCz) * rnz : st.perpD;
    return Math.min(raw, st.perpD);
  };
  const zeroD = walkOutD + SIDE_CURB_ZERO_OFF;
  const curbH = (p, st, joined) => {
    const pd = pDist(p, st);
    if (pd <= zeroD + 0.01) return 0;
    const rampOut = clamp((pd - zeroD) / SIDE_CURB_TAPER_SPAN, 0, 1);
    if (st.isLotJoin && joined) return 0.098 * rampOut;
    return 0.095 * Math.min(rampOut, joined ? 1 : clamp(st.distFromLot / 0.70, 0, 1));
  };
  const hR0 = curbH(prev.pR, prev, joinCurbR), hR1 = curbH(cur.pR, cur, joinCurbR);
  const hL0 = curbH(prev.pL, prev, joinCurbL), hL1 = curbH(cur.pL, cur, joinCurbL);
  const doR = !brR && !skipWalkCurbR && Math.max(hR0, hR1) >= 0.012 && Math.min(pDist(prev.pR, prev), pDist(cur.pR, cur)) >= zeroD - 0.12;
  const doL = !brL && !skipWalkCurbL && Math.max(hL0, hL1) >= 0.012 && Math.min(pDist(prev.pL, prev), pDist(cur.pL, cur)) >= zeroD - 0.12;
  if (doR) { emitApronSideCurb(buckets, prev.pR, cur.pR, true, hR0, hR1, otherBounds, lotId); if (isCommercialApron) emitApronEdgeStripe(buckets, prev.pR, cur.pR, midC); }
  if (doL) { emitApronSideCurb(buckets, prev.pL, cur.pL, false, hL0, hL1, otherBounds, lotId); if (isCommercialApron) emitApronEdgeStripe(buckets, prev.pL, cur.pL, midC); }
  const fL = Boolean(joinCurbL && !brL && !skipWalkCurbL && hL0 >= 0.03), fR = Boolean(joinCurbR && !brR && !skipWalkCurbR && hR0 >= 0.03);
  if (prev.isLotJoin && (fL || fR) && lotEdgeOut) emitApronJoinFillets(buckets, prev, cur, lotEdgeOut, fL, fR, (x, z) => isInOtherCarPark(otherBounds, lotId, x, z));
}

function emitApronBandSeg(buckets, prev, cur, cfg) {
  const { walkOutD, rampTopD, approachBucket, approachCol, bridges } = cfg;
  const brL = Boolean(bridges?.left?.active || cfg.acuteCornerL), brR = Boolean(bridges?.right?.active || cfg.acuteCornerR);
  const midPerp = (prev.perpD + cur.perpD) * 0.5, isCross = prev.perpD <= walkOutD + 0.03 && cur.perpD <= walkOutD + 0.03;
  const bucket = isCross ? buckets.concrete : approachBucket;
  const [r, g, b] = isCross ? resolveApronCrossColor(midPerp, rampTopD, walkOutD, cfg) : approachCol;
  const uScale = isCross ? 0.24 : 0.18, pp = prev.pCols, cp = cur.pCols;
  if (pp?.length === 5 && cp?.length === 5) {
    for (let k = 4; k > 0; k--) pushQuad(bucket, pp[k], cp[k], cp[k - 1], pp[k - 1], r, g, b, uScale, false);
  } else {
    pushQuad(bucket, prev.pR, cur.pR, cur.pC, prev.pC, r, g, b, uScale, false);
    pushQuad(bucket, prev.pC, cur.pC, cur.pL, prev.pL, r, g, b, uScale, false);
  }
  if (prev.isTuck || isCross) return;
  emitApronApproachEdges(buckets, prev, cur, cfg, brL, brR);
}

export function buildCrossRoadStations(cfg) {
  const { curbCx, curbCz, rnx, rnz, rtx, rtz, halfW, walkOutD, nearSegs, roadSampler, maxFlare = 0 } = cfg;
  const rampTopD = cfg.rampTopD ?? cfg.vergeOutD ?? 0.72;
  const perps = [walkOutD];
  if (walkOutD > rampTopD + 0.65) perps.push((walkOutD + rampTopD) * 0.5);
  if (rampTopD < walkOutD - 0.14) perps.push(rampTopD);
  else perps.push(walkOutD * 0.55);
  if (rampTopD > 0.52) perps.push(rampTopD * 0.52);
  if (perps[perps.length - 1] > CURB_BACK_D + 0.08) perps.push(CURB_BACK_D);
  perps.push(0.12, 0.032, CURB_TOP_D);
  const flareStart = Math.max(rampTopD, 0.32);
  return perps.map(perpD => {
    const hw = halfW + flareAtPerp(perpD, flareStart, maxFlare), cx = curbCx + rnx * perpD, cz = curbCz + rnz * perpD;
    const pts = COL_FRACS.map(f => projectRoadEdgeFull([cx + rtx * hw * f, cz + rtz * hw * f], nearSegs, rnx, rnz, rtx, rtz, perpD, roadSampler));
    const ptL = pts[0], ptC = pts[2], ptR = pts[4];
    return {
      perpD, distFromLot: 0, bx: ptC.ltx, bz: ptC.ltz, tLx: ptL.ltx, tLz: ptL.ltz, tRx: ptR.ltx, tRz: ptR.ltz,
      cx: ptC.x, cz: ptC.z, lx: ptL.x, lz: ptL.z, rx: ptR.x, rz: ptR.z, cols: pts.map(p => [p.x, p.z])
    };
  });
}

function sampleTaperFractions(span, minSteps) {
  const fs = [], steps = clamp(Math.ceil(span / 2.0), minSteps, 24);
  if (span > SIDE_CURB_ZERO_OFF + 0.15) fs.push(1 - SIDE_CURB_ZERO_OFF / span);
  if (span > SIDE_CURB_ZERO_OFF + SIDE_CURB_TAPER_SPAN + 0.25) fs.push(1 - (SIDE_CURB_ZERO_OFF + SIDE_CURB_TAPER_SPAN) / span);
  for (let k = 1; k < steps; k++) { const f = k / steps; if (fs.every(v => Math.abs(v - f) * span > 0.36)) fs.push(f); }
  return fs.sort((x, y) => x - y);
}
function buildLotJoinedStations(lotJoin, eL, eR, walkOutD, rnx, rnz, curbCx, curbCz) {
  const { lotJoinL: jL, lotJoinR: jR, lotTuckL: tL, lotTuckR: tR, ux, uz } = lotJoin;
  const jCx = (jL[0] + jR[0]) * 0.5, jCz = (jL[1] + jR[1]) * 0.5;
  const mk = (lx, lz, rx, rz, flags) => {
    const cx = (lx + rx) * 0.5, cz = (lz + rz) * 0.5, wdx = rx - lx, wdz = rz - lz, inv = 1 / Math.max(1e-4, Math.hypot(wdx, wdz));
    return { perpD: Math.max(walkOutD + 0.12, (cx - curbCx) * rnx + (cz - curbCz) * rnz), distFromLot: flags.pin ? 0 : Math.hypot(cx - jCx, cz - jCz), bx: wdx * inv, bz: wdz * inv, cx, cz, lx, lz, rx, rz, ...flags };
  };
  const out = [mk(tL[0], tL[1], tR[0], tR[1], { isTuck: true, pin: true }), mk(jL[0], jL[1], jR[0], jR[1], { isLotJoin: true, pin: true })];
  const pL0 = jL[0] * ux + jL[1] * uz, pR0 = jR[0] * ux + jR[1] * uz, pL1 = eL[0] * ux + eL[1] * uz, pR1 = eR[0] * ux + eR[1] * uz;
  if (pL1 - pL0 <= 0.20 || pR1 - pR0 <= 0.20) return out;
  const lenL = Math.hypot(eL[0] - jL[0], eL[1] - jL[1]), lenR = Math.hypot(eR[0] - jR[0], eR[1] - jR[1]), pTrans = Math.max(pL0, pR0) + 1.8, pairs = [];
  if (pTrans < Math.min(pL1, pR1) - 0.35) {
    const aT = clamp((pTrans - pL0) / Math.max(0.25, pL1 - pL0), 0.08, 0.88), bT = clamp((pTrans - pR0) / Math.max(0.25, pR1 - pR0), 0.08, 0.88);
    if (Math.max(aT * lenL, bT * lenR) > 2.4) pairs.push([aT * 0.5, bT * 0.5]);
    pairs.push([aT, bT]);
    for (const f of sampleTaperFractions(Math.max((1 - aT) * lenL, (1 - bT) * lenR), 1)) pairs.push([aT + (1 - aT) * f, bT + (1 - bT) * f]);
  } else for (const f of sampleTaperFractions(Math.max(lenL, lenR), 2)) pairs.push([f, f]);
  for (let i = 0; i < pairs.length; i++) {
    const [a, b] = pairs[i], lx = jL[0] + (eL[0] - jL[0]) * a, lz = jL[1] + (eL[1] - jL[1]) * a, rx = jR[0] + (eR[0] - jR[0]) * b, rz = jR[1] + (eR[1] - jR[1]) * b;
    if (((lx + rx) * 0.5 - curbCx) * rnx + ((lz + rz) * 0.5 - curbCz) * rnz > walkOutD + 0.08) out.push(mk(lx, lz, rx, rz, {}));
  }
  return out;
}

export function buildApproachStations(s0x, s0z, nx, nz, backC, rtx, rtz, halfW, walkOutD, rnx, rnz, curbCx, curbCz, lotExitD = 0, backL = null, backR = null, lotJoin = null) {
  const eL = backL || [backC[0] - rtx * halfW, backC[1] - rtz * halfW], eR = backR || [backC[0] + rtx * halfW, backC[1] + rtz * halfW];
  if (lotJoin?.lotJoinL && lotJoin?.lotJoinR) return buildLotJoinedStations(lotJoin, eL, eR, walkOutD, rnx, rnz, curbCx, curbCz);
  const dx = backC[0] - s0x, dz = backC[1] - s0z, len = Math.hypot(dx, dz);
  if (len < 0.35 || -(dx * rnx + dz * rnz) < 0.20) return [];
  const s0L = [s0x - nx * halfW, s0z - nz * halfW], s0R = [s0x + nx * halfW, s0z + nz * halfW], steps = clamp(Math.ceil(len / 2.0), 2, 24), out = [];
  for (let i = 0; i < steps; i++) {
    const t = i / steps, lx = s0L[0] + (eL[0] - s0L[0]) * t, lz = s0L[1] + (eL[1] - s0L[1]) * t;
    const rx = s0R[0] + (eR[0] - s0R[0]) * t, rz = s0R[1] + (eR[1] - s0R[1]) * t;
    const cx = (lx + rx) * 0.5, cz = (lz + rz) * 0.5, rawPerp = (cx - curbCx) * rnx + (cz - curbCz) * rnz;
    if (i > 0 && rawPerp <= walkOutD + 0.08) continue;
    const wdx = rx - lx, wdz = rz - lz, inv = 1 / Math.max(1e-4, Math.hypot(wdx, wdz));
    out.push({ perpD: Math.max(walkOutD + 0.12, rawPerp), distFromLot: len * t, bx: wdx * inv, bz: wdz * inv, cx, cz, lx, lz, rx, rz });
  }
  return out;
}

export function emitGradedApronStrip(buckets, cfg) {
  const { stations, yLot, yEdge, walkOutD, ty, roadSampler } = cfg;
  const rampTopD = cfg.rampTopD ?? cfg.vergeOutD ?? 0.72;
  const wIdx = solveApronHeights(stations, yLot, yEdge, walkOutD, ty, roadSampler, rampTopD);
  const bridges = computeApronSideBridges(stations, cfg);
  const segCfg = { ...cfg, rampTopD, bridges };
  for (let i = 1; i < stations.length; i++) emitApronBandSeg(buckets, stations[i - 1], stations[i], segCfg);
  emitApronWedgeInfill(buckets, stations, bridges, segCfg);
  if (!cfg.addCurbs) emitDroppedApronGuideStrips(buckets, stations, wIdx, walkOutD, rampTopD);
  emitDroppedApronFlareWings(buckets, stations, wIdx, segCfg); emitDrivewayMouthCurbReturns(buckets, stations, wIdx, segCfg); emitAcuteApronCornerReturns(buckets, stations, wIdx, segCfg);
  emitFlushAsphaltCurbCutThroat(buckets, stations, wIdx, segCfg);
  return wIdx;
}

function sampleToeHeights(crossSt, rnx, rnz, roadSampler) {
  const toe = crossSt[crossSt.length - 1];
  const cols = (toe.cols || [[toe.lx, toe.lz], [(toe.lx + toe.cx) * 0.5, (toe.lz + toe.cz) * 0.5], [toe.cx, toe.cz], [(toe.cx + toe.rx) * 0.5, (toe.cz + toe.rz) * 0.5], [toe.rx, toe.rz]]).map(p => roadSampler(p[0], p[1], -rnx, -rnz));
  return { L: cols[0], C: cols[2], R: cols[4], cols };
}

function mkCrossStation(cols, perpD, ref) {
  const lx = cols[0][0], lz = cols[0][1], cx = cols[2][0], cz = cols[2][1], rx = cols[4][0], rz = cols[4][1];
  const inv = 1 / Math.max(1e-4, Math.hypot(rx - lx, rz - lz));
  return { ...ref, perpD, lx, lz, cx, cz, rx, rz, bx: (rx - lx) * inv, bz: (rz - lz) * inv, cols };
}

function clampCrossStationsToLot(rawCross, jL, jR, jC, outV) {
  const last = rawCross.length - 1, toe = rawCross[last];
  const jCols = [0, 0.25, 0.5, 0.75, 1].map(f => [jL[0] + (jR[0] - jL[0]) * f, jL[1] + (jR[1] - jL[1]) * f]);
  const dotOf = p => (p[0] - jC[0]) * outV[0] + (p[1] - jC[1]) * outV[1];
  const kept = rawCross.filter((st, idx) => idx === last || st.cols.some(p => dotOf(p) >= 0.04));
  if (kept.length >= 3) {
    return kept.map((st, idx) => {
      if (idx === kept.length - 1 || st.cols.every(p => dotOf(p) >= 0.03)) return st;
      const frac = (idx + 1) / (kept.length + 0.5);
      const cols = st.cols.map((p, k) => (dotOf(p) >= 0.03 ? p : [jCols[k][0] + (toe.cols[k][0] - jCols[k][0]) * frac, jCols[k][1] + (toe.cols[k][1] - jCols[k][1]) * frac]));
      return mkCrossStation(cols, st.perpD, st);
    });
  }
  const basePerp = Math.max(0.24, rawCross[0].perpD);
  const synth = [0.33, 0.67].map(t => mkCrossStation(jCols.map((jc, k) => [jc[0] + (toe.cols[k][0] - jc[0]) * t, jc[1] + (toe.cols[k][1] - jc[1]) * t]), basePerp * (1 - t), toe));
  return [...synth, toe];
}

function emitSingleApron(buckets, cx, cz, cY, sY, w, d, g, pick, ty, nearSegs, roadSampler, corridorsOut, otherBounds = null, lotId = '', withLotCurbs = true, unionCtx = null) {
  const basis = roadEdgeBasis(pick.edgePt, pick.road, roadSampler);
  let rtx = basis.rtx, rtz = basis.rtz;
  if (rtx * pick.nx + rtz * pick.nz < 0) { rtx = -rtx; rtz = -rtz; }
  const { rnx, rnz, curbCx, curbCz, endCx, endCz, carHw } = basis;
  const hasVerge = roadSampler?.hasVergeAt ? roadSampler.hasVergeAt(pick.rx, pick.rz, rnx, rnz, carHw) : (carHw <= 3.35);
  const walkOutD = roadSampler?.findWalkOuterOffset ? roadSampler.findWalkOuterOffset(pick.rx, pick.rz, rnx, rnz, carHw, hasVerge) : (hasVerge ? 2.45 : 2.20);
  const rampTopD = resolveRampTopD(roadSampler, pick.rx, pick.rz, rnx, rnz, carHw, hasVerge, walkOutD);
  const isCurved = detectCurvedMouth(curbCx, curbCz, rnx, rnz, rtx, rtz, pick.apronHalfW, nearSegs, roadSampler);
  const maxFlare = isCurved ? CURVED_APRON_FLARE : APRON_FLARE, hwEnd = pick.apronHalfW + maxFlare;
  const rawCross = buildCrossRoadStations({ curbCx, curbCz, rnx, rnz, rtx, rtz, halfW: pick.apronHalfW, rampTopD, walkOutD, nearSegs, roadSampler, maxFlare });
  const yEdge = sampleToeHeights(rawCross, rnx, rnz, roadSampler);
  const sampleLotY = (wx, wz) => sampleGridY(g, w, d, (wx - cx) * cY - (wz - cz) * sY, (wx - cx) * sY + (wz - cz) * cY) + 0.012;
  const join = pick.lotJoinL ? pick : computeLotEdgeJoin(cx, cz, cY, sY, w, d, pick.sideKey, pick.lx, pick.lz, pick.ox, pick.oz, pick.ux, pick.uz, pick.nx, pick.nz, pick.apronHalfW);
  const jL = join.lotJoinL, jR = join.lotJoinR, jC = [(jL[0] + jR[0]) * 0.5, (jL[1] + jR[1]) * 0.5];
  const tL = join.lotTuckL, tR = join.lotTuckR;
  const crossSt = clampCrossStationsToLot(rawCross, jL, jR, jC, join.lotEdgeOut);
  const lerp5 = (a, b) => [0, 0.25, 0.5, 0.75, 1].map(f => sampleLotY(a[0] + (b[0] - a[0]) * f, a[1] + (b[1] - a[1]) * f));
  const jY5 = lerp5(jL, jR), tY5 = lerp5(tL, tR);
  const yLot = { L: jY5[0], C: jY5[2], R: jY5[4], cols: jY5, tuck: { L: tY5[0], C: tY5[2], R: tY5[4], cols: tY5 } };
  const appSt = buildApproachStations(jC[0], jC[1], pick.nx, pick.nz, [crossSt[0].cx, crossSt[0].cz], rtx, rtz, pick.apronHalfW, walkOutD, rnx, rnz, curbCx, curbCz, 0, [crossSt[0].lx, crossSt[0].lz], [crossSt[0].rx, crossSt[0].rz], { ...join, ux: pick.ux, uz: pick.uz });
  const appLen = Math.hypot(crossSt[0].cx - jC[0], crossSt[0].cz - jC[1]);
  for (let i = 0; i < crossSt.length; i++) crossSt[i].distFromLot = appLen + Math.max(0, crossSt[0].perpD - crossSt[i].perpD);
  const j = (hash01(cx + 3.1, cz - 1.7) - 0.5) * 0.02;
  const isComm = Boolean(unionCtx?.isCommercialApron), walkZ = unionCtx?.commWalkEdgeZ;
  const locZOf = p => (p[0] - cx) * sY + (p[1] - cz) * cY;
  const skipWalkCurbL = isComm && Number.isFinite(walkZ) && Math.abs(locZOf(jL) - walkZ) <= 2.65 && locZOf(jL) < locZOf(jR);
  const skipWalkCurbR = isComm && Number.isFinite(walkZ) && Math.abs(locZOf(jR) - walkZ) <= 2.65 && locZOf(jR) < locZOf(jL);
  emitGradedApronStrip(buckets, {
    stations: [...appSt, ...crossSt], yLot, yEdge, rampTopD, vergeOutD: rampTopD, walkOutD, rnx, rnz, rtx, rtz, curbCx, curbCz, rx: pick.rx, rz: pick.rz, carHw, nearSegs, ty, roadSampler,
    approachBucket: buckets.asphalt, approachCol: [0.18 + j, 0.19 + j, 0.22 + j], skirtCol: [0.28, 0.29, 0.31],
    addCurbs: true, approachLen: appLen, joinCurbL: Boolean(withLotCurbs && pick.joinCurbL), joinCurbR: Boolean(withLotCurbs && pick.joinCurbR),
    isCommercialApron: isComm, skipWalkCurbL, skipWalkCurbR, acuteCornerL: pick.acuteCornerL || null, acuteCornerR: pick.acuteCornerR || null, sampleLotY,
    lotEdgeOut: join.lotEdgeOut, halfW: pick.apronHalfW,
    lotBox: { cx, cz, cY, sY, hw: w * 0.5, hd: d * 0.5 }, otherBounds, lotId,
    otherAprons: unionCtx?.allApronStrips || null, buildings: unionCtx?.buildings || null
  });
  if (corridorsOut) corridorsOut.push({ x0: jC[0], z0: jC[1], x1: endCx, z1: endCz, y0: yLot.C, y1: yEdge.C, halfW: hwEnd + 0.45, isApron: true, apronHalfW: pick.apronHalfW, lotId });
  return true;
}

export function emitPlannedAprons(buckets, cx, cz, cY, sY, w, d, g, plans, ty, nearSegs, roadSampler, corridorsOut, otherBounds = null, lotId = '', withLotCurbs = true, unionCtx = null) {
  if (!plans || !plans.length) return 0;
  let emitted = 0;
  for (let i = 0; i < plans.length; i++) if (emitSingleApron(buckets, cx, cz, cY, sY, w, d, g, plans[i], ty, nearSegs, roadSampler, corridorsOut, otherBounds, lotId, withLotCurbs, unionCtx)) emitted++;
  return emitted;
}

export function emitFlushDrivewayStrip(buckets, chosen, halfW, r, g, bl, ty, nearSegs, roadSampler, corridorsOut) {
  const { pts, road, p0, p1 } = chosen, last = pts.length - 1;
  if (last < 1) return;
  const basis = roadEdgeBasis(p1, road, roadSampler), { rnx, rnz, curbCx, curbCz, endCx, endCz, carHw } = basis;
  let rtx = basis.rtx, rtz = basis.rtz;
  const endDx = pts[last][0] - pts[last - 1][0], endDz = pts[last][1] - pts[last - 1][1];
  if (rtx * (-endDz) + rtz * endDx < 0) { rtx = -rtx; rtz = -rtz; }
  const hasVerge = roadSampler?.hasVergeAt ? roadSampler.hasVergeAt(road.x, road.z, rnx, rnz, carHw) : (carHw <= 3.35);
  const walkOutD = roadSampler?.findWalkOuterOffset ? roadSampler.findWalkOuterOffset(road.x, road.z, rnx, rnz, carHw, hasVerge) : (hasVerge ? 2.45 : 2.20);
  const rampTopD = resolveRampTopD(roadSampler, road.x, road.z, rnx, rnz, carHw, hasVerge, walkOutD);
  const isCurved = detectCurvedMouth(curbCx, curbCz, rnx, rnz, rtx, rtz, halfW, nearSegs, roadSampler);
  const maxFlare = isCurved ? CURVED_APRON_FLARE : APRON_FLARE, hwEnd = halfW + maxFlare;
  const crossSt = buildCrossRoadStations({ curbCx, curbCz, rnx, rnz, rtx, rtz, halfW, rampTopD, walkOutD, nearSegs, roadSampler, maxFlare });
  const yEdge = sampleToeHeights(crossSt, rnx, rnz, roadSampler), appSt = [];
  let cumD = 0;
  for (let i = 0; i < pts.length; i++) {
    const p = pts[i], perpD = (p[0] - curbCx) * rnx + (p[1] - curbCz) * rnz;
    if (i > 0) cumD += Math.hypot(p[0] - pts[i - 1][0], p[1] - pts[i - 1][1]);
    if (perpD <= walkOutD + 0.18) continue;
    const nxt = pts[Math.min(i + 1, last)], prv = pts[Math.max(i - 1, 0)];
    const tx = nxt[0] - prv[0], tz = nxt[1] - prv[1], inv = 1 / Math.max(1e-4, Math.hypot(tx, tz)), nx = -tz * inv, nz = tx * inv;
    appSt.push({ perpD, distFromLot: cumD, bx: nx, bz: nz, cx: p[0], cz: p[1], lx: p[0] - nx * halfW, lz: p[1] - nz * halfW, rx: p[0] + nx * halfW, rz: p[1] + nz * halfW });
  }
  if (!appSt.length && Math.hypot(crossSt[0].cx - p0[0], crossSt[0].cz - p0[1]) > 1.5) return;
  const appLen = appSt.length ? appSt[appSt.length - 1].distFromLot + 1.0 : 0;
  for (let i = 0; i < crossSt.length; i++) crossSt[i].distFromLot = appLen + Math.max(0, walkOutD - crossSt[i].perpD);
  const stations = [...appSt, ...crossSt], s0 = stations[0];
  emitGradedApronStrip(buckets, {
    stations, yLot: { L: ty(s0.lx, s0.lz) + 0.14, C: ty(s0.cx, s0.cz) + 0.14, R: ty(s0.rx, s0.rz) + 0.14 },
    yEdge, rampTopD, vergeOutD: rampTopD, walkOutD, rnx, rnz, rtx, rtz, rx: road.x, rz: road.z, carHw, nearSegs, ty, roadSampler,
    approachBucket: buckets.concrete, approachCol: [r, g, bl], skirtCol: [0.48, 0.47, 0.45], addCurbs: false, approachLen: appLen, halfW
  });
  if (corridorsOut) {
    corridorsOut.push({ x0: p0[0], z0: p0[1], x1: p1[0], z1: p1[1], halfW: halfW + 0.45 });
    corridorsOut.push({ x0: p1[0], z0: p1[1], x1: endCx, z1: endCz, halfW: hwEnd + 0.35 });
  }
}

function emitResidentialDriveway(buckets, b, f, road, ty, buildings, selfIdx, nearSegs, roadSampler, corridorsOut) {
  if (!road || road.dist > 44) return null;
  const pref = hash01(b.x - 5, b.z + 11) > 0.5 ? 1 : -1, padM = f.padMargin ?? 0.48;
  const zFront = f.lotD * 0.5 + padM + 0.08, zMid = zFront + clamp(f.roadClear * 0.32, 0.45, 1.6);
  const pickBest = entries => {
    let best = null;
    for (let i = 0; i < entries.length; i++) {
      const cand = tryDrivewayPath(entries[i].p0, entries[i].p1, road, buildings, selfIdx, nearSegs);
      if (cand && (!best || cand.reach < best.cand.reach - 0.25)) best = { cand, box: entries[i].box, p0: entries[i].p0, p1: entries[i].p1, sideSign: entries[i].sideSign || 0 };
    }
    return best;
  };
  const sideEntries = [pref, -pref].map(sgn => {
    const sx = sgn * (f.lotW * 0.5 + 2.25);
    return { p0: toW(b.x, b.z, f.cY, f.sY, sx, -f.lotD * 0.08), p1: toW(b.x, b.z, f.cY, f.sY, sx, f.lotD * 0.5 + padM + 0.25), sideSign: sgn, box: { face: sgn > 0 ? 'right' : 'left', s0: -f.lotD * 0.5 - 2.0, s1: f.lotD * 0.5 + 2.0 } };
  });
  const frontEntries = [pref, -pref].map(sgn => {
    const sx = sgn * Math.max(2.0, f.lotW * 0.34);
    return { p0: toW(b.x, b.z, f.cY, f.sY, sx, zFront), p1: toW(b.x, b.z, f.cY, f.sY, sx, zMid), sideSign: 0, box: { face: 'front', s0: sx - 1.9, s1: sx + 1.9 } };
  });
  const chosen = pickBest(sideEntries) || pickBest(frontEntries);
  if (!chosen) return null;
  emitFlushDrivewayStrip(buckets, chosen.cand, 1.55, 0.68, 0.67, 0.63, ty, nearSegs, roadSampler, corridorsOut);
  return { box: chosen.box, p0: chosen.p0, p1: chosen.p1, sideSign: chosen.sideSign };
}

export function emitResidentialLot(buckets, b, f, padY, road, ty, nearSegs, nearLots, buildings, selfIdx, roadSampler, corridorsOut, stairCorridorsOut = null, frontageMap = null, yardFenceZonesOut = null, emittedSideFences = null) {
  const parcel = clampParcelToFlatYard(findLotParcel(nearLots, b, f, nearSegs), b, f, padY, ty);
  const frontageVariant = computeFrontageVariant(b, buildings, selfIdx, frontageMap);
  const driveInfo = emitResidentialDriveway(buckets, b, f, road, ty, buildings, selfIdx, nearSegs, roadSampler, corridorsOut);
  const stairBox = emitHillsideFrontStairs(buckets, b, f, padY, road, ty, nearSegs, buildings, selfIdx, roadSampler, corridorsOut, driveInfo, stairCorridorsOut, frontageVariant);
  const patioBox = emitBackyardPatio(buckets, b, f, padY, ty, nearSegs, buildings, selfIdx, roadSampler, corridorsOut, driveInfo, stairCorridorsOut, parcel, frontageVariant);
  const rearGate = prepareRearGateWalkway(buckets, b, f, parcel, padY, ty, nearSegs, buildings, selfIdx, patioBox, roadSampler, corridorsOut);
  emitRearYardDressing(buckets, b, f, parcel, padY, ty, nearSegs, buildings, selfIdx, patioBox, driveInfo, corridorsOut, stairCorridorsOut, frontageVariant);
  const terraceInfo = emitHillsideRetainingTerraces(buckets, b, f, padY, ty, nearSegs, buildings, selfIdx, stairBox, patioBox, driveInfo?.box || null, frontageVariant, corridorsOut);
  emitResidentialLawnAndBeds(buckets, b, f, parcel, padY, ty, nearSegs, stairBox, terraceInfo.frontTerraced, corridorsOut, frontageVariant, stairCorridorsOut);
  emitCornerFrontYardBoundary(buckets, b, f, parcel, padY, ty, nearSegs, buildings, selfIdx, stairBox, driveInfo, corridorsOut, stairCorridorsOut);
  const yardFence = emitResidentialRearFences(buckets, b, f, parcel, padY, ty, nearSegs, buildings, selfIdx, corridorsOut, stairCorridorsOut, yardFenceZonesOut, patioBox, roadSampler, emittedSideFences, rearGate) ? 1 : 0;
  return { patio: patioBox ? 1 : 0, yardFence, driveway: driveInfo ? 1 : 0, frontageVariant };
}
