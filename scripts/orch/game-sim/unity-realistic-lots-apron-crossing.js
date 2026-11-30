/* unity-realistic-lots-apron-crossing.js - Dropped-curb brushed-concrete driveway apron
   details (45-deg flared curb-cut wings, flush longitudinal pedestrian guide strips,
   crisp gutter bevel) and exact rendered terrain triangle-diagonal height sampling. */
import { clamp, toW, pushQuad } from './unity-realistic-lots-details.js';
import { pushUpQuad } from './unity-realistic-lots-union.js';
import { projectRoadEdgeFull, emitTaperedCurbSegment } from './unity-realistic-lots-apron-math.js';

export const APRON_CONCRETE_COL = [0.56, 0.57, 0.58];
export const VEH_APRON_CONCRETE_COL = [0.64, 0.64, 0.61];
export const SIDEWALK_CROSS_COL = [0.74, 0.74, 0.71];
const GUIDE_STRIP_COL = [0.74, 0.73, 0.70];
const WING_UPPER_COL = [0.74, 0.74, 0.71];
const WING_LOWER_COL = [0.61, 0.61, 0.59];
const VEH_WING_UPPER_COL = [0.74, 0.74, 0.71];
const VEH_WING_LOWER_COL = [0.62, 0.62, 0.60];
const DEFAULT_ROAD_ASPHALT_COL = [0.118, 0.120, 0.124];

export function resolveApronCrossColor(midPerp, rampTopD, walkOutD, cfg) {
  // Continue a level pale-concrete pedestrian sidewalk strip across the sidewalk band [rampTopD..walkOutD],
  // then grade smoothly across the brushed-concrete dropped-curb apron down to the street gutter.
  if (midPerp >= rampTopD - 0.04) return SIDEWALK_CROSS_COL;
  const fade = clamp((rampTopD - midPerp) / Math.max(0.35, rampTopD), 0, 1) * 0.055;
  const base = cfg?.addCurbs ? VEH_APRON_CONCRETE_COL : APRON_CONCRETE_COL;
  return [base[0] - fade, base[1] - fade, base[2] - fade];
}

export function emitApronVergeBatter(buckets, a, b, midC, ty, roadSampler, skirtCol) {
  const dx = b[0] - a[0], dz = b[2] - a[2], len = Math.hypot(dx, dz);
  if (len < 0.04 || !ty) return;
  let ox = -dz / len, oz = dx / len;
  const mx = (a[0] + b[0]) * 0.5, mz = (a[2] + b[2]) * 0.5;
  if (midC && ox * (midC[0] - mx) + oz * (midC[1] - mz) > 0) { ox = -ox; oz = -oz; }
  const onRoad = (x, z) => roadSampler && (Number.isFinite(roadSampler.sampleSidewalkY?.(x, z)) || Number.isFinite(roadSampler.sampleDeckY?.(x, z)));
  if (onRoad(a[0], a[2]) && onRoad(b[0], b[2])) return;
  const wA = onRoad(a[0] + ox * 0.42, a[2] + oz * 0.42) ? 0.14 : 0.42;
  const wB = onRoad(b[0] + ox * 0.42, b[2] + oz * 0.42) ? 0.14 : 0.42;
  const ax = a[0] + ox * wA, az = a[2] + oz * wA, bx = b[0] + ox * wB, bz = b[2] + oz * wB;
  const ay = Math.min(a[1] - 0.03, ty(ax, az) - 0.06), by = Math.min(b[1] - 0.03, ty(bx, bz) - 0.06);
  // Sloped turf-blended verge stitch eliminates exposed vertical edge drops along driveway flanks & wings.
  pushUpQuad(buckets.lawn || buckets.concrete, a, b, [bx, by, bz], [ax, ay, az], 0.24, 0.34, 0.15, 0.35);
  if (skirtCol) {
    const da = Math.min(ay - 0.40, ty(ax, az) - 0.50), db = Math.min(by - 0.40, ty(bx, bz) - 0.50);
    pushQuad(buckets.retaining, [ax, ay, az], [ax, da, az], [bx, db, bz], [bx, by, bz], skirtCol[0], skirtCol[1], skirtCol[2], 0.4, true);
  }
}

function sampleCellTriY(hA, hB, hC, hD, tx, tz, alt) {
  if (alt) return tz >= tx ? hA + (hC - hA) * tz + (hD - hC) * tx : hA + (hB - hA) * tx + (hD - hB) * tz;
  return tx + tz <= 1 ? hA + (hB - hA) * tx + (hC - hA) * tz : hD + (hC - hD) * (1 - tx) + (hB - hD) * (1 - tz);
}

export function createRenderedTerrainSampler(vp, fallbackTy) {
  const t = vp?.world?.terrain;
  const pos = vp?.world?.terrainApi?.mesh?.geometry?.attributes?.position?.array;
  const hArr = t?.heights, W = t?.W | 0, H = t?.H | 0, cell = Number(t?.cell) || 0;
  const usePos = Boolean(pos && pos.length >= W * H * 3);
  if (!t || W < 2 || H < 2 || cell <= 0 || (!usePos && (!hArr || hArr.length < W * H))) return fallbackTy;
  const ox = Number(t.ox) || 0, oz = Number(t.oz) || 0;
  const sea = Number.isFinite(t.seaLevel) ? t.seaLevel : -1e5;
  const vy = k => (usePos ? pos[k * 3 + 1] : hArr[k]);
  return (x, z) => {
    const fb = fallbackTy ? fallbackTy(x, z) : NaN;
    const fx = clamp((x - ox) / cell - 0.5, 0, W - 1.001);
    const fz = clamp((z - oz) / cell - 0.5, 0, H - 1.001);
    const ix = Math.floor(fx), iz = Math.floor(fz), a = iz * W + ix;
    const hA = vy(a), hB = vy(a + 1), hC = vy(a + W), hD = vy(a + W + 1);
    const alt = Math.min(hA, hB, hC, hD) <= sea + 2.5 && Math.max(hA, hB, hC, hD) >= sea - 2.5 && Math.abs(hA - hD) < Math.abs(hB - hC);
    const triY = sampleCellTriY(hA, hB, hC, hD, fx - ix, fz - iz, alt);
    return Number.isFinite(fb) ? Math.max(fb, triY) : triY;
  };
}

function interpRowAtPerp(stations, wIdx, dTarget) {
  const last = stations.length - 1;
  for (let i = wIdx; i < last; i++) {
    const a = stations[i], b = stations[i + 1];
    if (!a?.pCols || !b?.pCols) continue;
    if (dTarget <= a.perpD + 0.005 && dTarget >= b.perpD - 0.005) {
      const span = Math.max(1e-4, a.perpD - b.perpD);
      const t = clamp((a.perpD - dTarget) / span, 0, 1);
      return a.pCols.map((pa, k) => {
        const pb = b.pCols[k];
        return [pa[0] + (pb[0] - pa[0]) * t, pa[1] + (pb[1] - pa[1]) * t, pa[2] + (pb[2] - pa[2]) * t];
      });
    }
  }
  return null;
}

export function emitDroppedApronGuideStrips(buckets, stations, wIdx, walkOutD, rampTopD) {
  if (!stations || wIdx < 0 || wIdx >= stations.length - 1) return 0;
  const dInner = Math.max(rampTopD + 0.24, walkOutD - 0.14);
  const dOuter = Math.min(dInner - 0.42, Math.max(rampTopD + 0.10, walkOutD * 0.42));
  const halfStrip = 0.08;
  const targets = dInner - dOuter >= 0.40 ? [dInner, dOuter] : [dInner];
  let emitted = 0;
  for (let s = 0; s < targets.length; s++) {
    const dc = targets[s];
    const rA = interpRowAtPerp(stations, wIdx, clamp(dc + halfStrip, 0.08, walkOutD));
    const rB = interpRowAtPerp(stations, wIdx, clamp(dc - halfStrip, 0.06, walkOutD));
    if (!rA || !rB) continue;
    for (let k = 0; k < 4; k++) {
      const a0 = [rA[k][0], rA[k][1] + 0.004, rA[k][2]];
      const a1 = [rA[k + 1][0], rA[k + 1][1] + 0.004, rA[k + 1][2]];
      const b1 = [rB[k + 1][0], rB[k + 1][1] + 0.004, rB[k + 1][2]];
      const b0 = [rB[k][0], rB[k][1] + 0.004, rB[k][2]];
      pushUpQuad(buckets.concrete, a0, b0, b1, a1, GUIDE_STRIP_COL[0], GUIDE_STRIP_COL[1], GUIDE_STRIP_COL[2], 0.26);
    }
    emitted++;
  }
  return emitted;
}

function sampleExactSurfY(roadSampler, x, z) {
  if (!roadSampler) return NaN;
  const by = roadSampler.surfaceBaryY ? roadSampler.surfaceBaryY(x, z) : NaN;
  return Number.isFinite(by) ? by : (roadSampler.surfaceY ? roadSampler.surfaceY(x, z) : NaN);
}

function interpSideAtPerp(stations, wIdx, sideSign, dTarget) {
  const last = stations.length - 1;
  for (let i = wIdx; i < last; i++) {
    const a = stations[i], b = stations[i + 1];
    if (dTarget <= a.perpD + 0.005 && dTarget >= b.perpD - 0.005) {
      const pa = sideSign > 0 ? a.pR : a.pL, pb = sideSign > 0 ? b.pR : b.pL;
      const t = clamp((a.perpD - dTarget) / Math.max(1e-4, a.perpD - b.perpD), 0, 1);
      return [pa[0] + (pb[0] - pa[0]) * t, pa[1] + (pb[1] - pa[1]) * t, pa[2] + (pb[2] - pa[2]) * t];
    }
  }
  const s = dTarget >= stations[wIdx].perpD ? stations[wIdx] : stations[last];
  return sideSign > 0 ? s.pR : s.pL;
}

function buildMouthFlareArc(stations, wIdx, sideSign, cfg, curbInset = 0) {
  const { walkOutD, rnx, rnz, rtx, rtz, nearSegs, roadSampler } = cfg;
  const sBack = stations[wIdx], sToe = stations[stations.length - 1];
  const pBack = sideSign > 0 ? sBack.pR : sBack.pL, pToe = sideSign > 0 ? sToe.pR : sToe.pL;
  const spanX = sBack.pR[0] - sBack.pL[0], spanZ = sBack.pR[2] - sBack.pL[2];
  const spanLen = Math.max(1e-4, Math.hypot(spanX, spanZ));
  const outX = sideSign * (spanX / spanLen), outZ = sideSign * (spanZ / spanLen);
  const flareR = clamp(walkOutD * 0.48, 0.72, 1.05), effSpan = Math.max(0.35, walkOutD - curbInset), steps = 7, pts = [];
  for (let k = 0; k <= steps; k++) {
    const f = k / steps, ang = f * (Math.PI * 0.5), isToe = curbInset <= 0 && k === steps;
    const fRoad = Math.sin(ang), perpD = Math.max(curbInset, walkOutD - effSpan * fRoad);
    const roadFrac = clamp((walkOutD - perpD) / Math.max(0.25, walkOutD), 0, 1);
    const outLat = (1 - Math.cos(ang)) * flareR;
    const pIn = interpSideAtPerp(stations, wIdx, sideSign, perpD);
    const rawOut = [pBack[0] + (pToe[0] - pBack[0]) * roadFrac + outX * outLat, pBack[2] + (pToe[2] - pBack[2]) * roadFrac + outZ * outLat];
    const proj = projectRoadEdgeFull(rawOut, nearSegs, rnx, rnz, rtx, rtz, perpD, roadSampler);
    const yLin = pBack[1] + (pToe[1] - pBack[1]) * roadFrac;
    const sy = sampleExactSurfY(roadSampler, proj.x, proj.z);
    let yOut;
    if (isToe) {
      const dk = roadSampler?.sampleDeckY ? roadSampler.sampleDeckY(proj.x, proj.z) : NaN;
      yOut = Number.isFinite(dk) ? dk + 0.008 : pIn[1] - 0.003;
    } else if (curbInset > 0) {
      yOut = Number.isFinite(sy) ? Math.max(sy + 0.012, yLin) : yLin;
    } else {
      yOut = Number.isFinite(sy) ? Math.max(sy + 0.022, yLin) : yLin;
    }
    const tuck = k > 0 ? 0.04 : 0;
    pts.push({
      pIn, perpD, f,
      pArc: [proj.x, yOut, proj.z],
      pWingOut: [proj.x + outX * tuck, yOut, proj.z + outZ * tuck]
    });
  }
  return pts;
}

function buildWingPoints(stations, wIdx, sideSign, cfg) {
  const { walkOutD, rnx, rnz, rtx, rtz, nearSegs, roadSampler } = cfg;
  const last = stations.length - 1, pts = [];
  for (let i = wIdx; i <= last; i++) {
    const s = stations[i], pIn = sideSign > 0 ? s.pR : s.pL;
    const tx = sideSign > 0 ? (s.tRx ?? rtx) : (s.tLx ?? rtx), tz = sideSign > 0 ? (s.tRz ?? rtz) : (s.tLz ?? rtz);
    const isToe = i === last || s.perpD <= 0.015;
    const uFlare = clamp((walkOutD - s.perpD) / Math.max(0.45, walkOutD), 0, 1);
    const wingW = isToe ? 0.28 : (0.38 + 0.22 * uFlare);
    const rawOut = [pIn[0] + sideSign * tx * wingW, pIn[2] + sideSign * tz * wingW];
    const proj = projectRoadEdgeFull(rawOut, nearSegs, rnx, rnz, rtx, rtz, Math.max(0, s.perpD), roadSampler);
    let yOut;
    if (isToe) {
      const dkOut = roadSampler?.sampleDeckY ? roadSampler.sampleDeckY(proj.x, proj.z) : NaN;
      yOut = Number.isFinite(dkOut) ? dkOut + 0.008 : pIn[1] - 0.003;
    } else {
      const syOut = sampleExactSurfY(roadSampler, proj.x, proj.z);
      yOut = Number.isFinite(syOut) ? Math.max(syOut + 0.004, Math.min(pIn[1] + 0.004, syOut + 0.004)) : pIn[1] - 0.004;
    }
    pts.push({ pIn, pWingOut: [proj.x, yOut, proj.z], perpD: s.perpD });
  }
  return pts;
}

export function emitDroppedApronFlareWings(buckets, stations, wIdx, cfg) {
  if (!stations || wIdx < 0 || wIdx >= stations.length - 1) return 0;
  const { rampTopD, bridges, addCurbs } = cfg;
  const hiCol = addCurbs ? VEH_WING_UPPER_COL : WING_UPPER_COL;
  const loCol = addCurbs ? VEH_WING_LOWER_COL : WING_LOWER_COL;
  let wings = 0;
  for (const sideSign of [-1, 1]) {
    if (bridges?.[sideSign > 0 ? 'right' : 'left']?.active) continue;
    const pts = addCurbs ? buildMouthFlareArc(stations, wIdx, sideSign, cfg) : buildWingPoints(stations, wIdx, sideSign, cfg);
    if (pts.length < 2) continue;
    for (let i = 1; i < pts.length; i++) {
      const prev = pts[i - 1], cur = pts[i];
      const col = (prev.perpD + cur.perpD) * 0.5 < rampTopD ? loCol : hiCol;
      pushUpQuad(buckets.concrete, prev.pIn, cur.pIn, cur.pWingOut, prev.pWingOut, col[0], col[1], col[2], 0.25);
      const midIn = [(prev.pIn[0] + cur.pIn[0]) * 0.5, (prev.pIn[2] + cur.pIn[2]) * 0.5];
      emitApronVergeBatter(buckets, prev.pWingOut, cur.pWingOut, midIn, cfg.ty, cfg.roadSampler, null);
    }
    wings++;
  }
  return wings;
}

function emitSingleMouthCurbReturn(buckets, stations, wIdx, sideSign, cfg) {
  // Inset inner edge by 0.30m (> 0.28m curb width) so outer face aligns flush with street curb line.
  const pts = buildMouthFlareArc(stations, wIdx, sideSign, cfg, 0.30);
  if (pts.length < 2) return false;
  const sBack = stations[wIdx], sToe = stations[stations.length - 1];
  const mouthCx = (sBack.pC[0] + sToe.pC[0]) * 0.5, mouthCz = (sBack.pC[2] + sToe.pC[2]) * 0.5;
  const hAt = f => (f >= 0.96 ? 0.008 : (0.042 + 0.074 * Math.sin(Math.PI * f)) * Math.pow(1 - f, 0.55));
  for (let k = 1; k < pts.length; k++) {
    const a = pts[k - 1].pArc, b = pts[k].pArc;
    const h0 = hAt(pts[k - 1].f), h1 = hAt(pts[k].f);
    const dx = b[0] - a[0], dz = b[2] - a[2], mx = (a[0] + b[0]) * 0.5, mz = (a[2] + b[2]) * 0.5;
    // Ensure emitTaperedCurbSegment's right-normal (dz, -dx) points OUTWARD away from driveway center.
    const outRight = dz * (mx - mouthCx) - dx * (mz - mouthCz) >= 0;
    if (outRight) emitTaperedCurbSegment(buckets, a, b, h0, h1, k === 1, false);
    else emitTaperedCurbSegment(buckets, b, a, h1, h0, false, k === 1);
  }
  return true;
}

export function emitDrivewayMouthCurbReturns(buckets, stations, wIdx, cfg) {
  if (!cfg?.addCurbs || !stations || wIdx < 0 || wIdx >= stations.length - 1) return 0;
  const { bridges } = cfg;
  let emitted = 0;
  for (const sideSign of [-1, 1]) {
    if (bridges?.[sideSign > 0 ? 'right' : 'left']?.active) continue;
    if ((sideSign < 0 && cfg.skipWalkCurbL) || (sideSign > 0 && cfg.skipWalkCurbR)) continue;
    if (emitSingleMouthCurbReturn(buckets, stations, wIdx, sideSign, cfg)) emitted++;
  }
  return emitted;
}

function sampleRoadDeckOrEdgeY(pt, yEdgeK, roadSampler, inX, inZ) {
  const dk = roadSampler?.sampleDeckY ? roadSampler.sampleDeckY(pt.x, pt.z) : NaN;
  if (Number.isFinite(dk)) return dk;
  const ry = roadSampler ? roadSampler(pt.x, pt.z, inX, inZ) : NaN;
  return Number.isFinite(ry) ? ry : yEdgeK;
}

export function emitFlushAsphaltCurbCutThroat(buckets, stations, wIdx, cfg) {
  if (!stations || wIdx < 0 || stations.length < 2) return null;
  const toe = stations[stations.length - 1];
  const rCurb = toe.pCols;
  if (!rCurb || rCurb.length !== 5) return null;
  const toeCols = toe.cols || rCurb.map(p => [p[0], p[2]]);
  const yEdge5 = cfg.yEdge?.cols || [cfg.yEdge?.L ?? 0, ((cfg.yEdge?.L ?? 0) + (cfg.yEdge?.C ?? 0)) * 0.5, cfg.yEdge?.C ?? 0, ((cfg.yEdge?.C ?? 0) + (cfg.yEdge?.R ?? 0)) * 0.5, cfg.yEdge?.R ?? 0];
  const { roadSampler, rnx, rnz, rtx, rtz, nearSegs } = cfg;
  const asphCol = roadSampler?.deckColor || DEFAULT_ROAD_ASPHALT_COL;
  // Strictly clipped micro-feather at the gutter joint: NEVER enters the white road-edge stripe (>= 0.07m clearance).
  const featherRow = [];
  let maxLipIn = 0;
  for (let k = 0; k < 5; k++) {
    const pBase = projectRoadEdgeFull(toeCols[k], nearSegs, rnx, rnz, rtx, rtz, 0, roadSampler);
    const gutterClear = roadSampler?.findGutterClearWidth
      ? roadSampler.findGutterClearWidth(pBase.rx, pBase.rz, pBase.lnx, pBase.lnz, pBase.carHw)
      : 0.08;
    const lipIn = clamp(gutterClear - 0.07, 0, 0.045);
    if (lipIn > maxLipIn) maxLipIn = lipIn;
    const fx = pBase.x - pBase.lnx * lipIn, fz = pBase.z - pBase.lnz * lipIn;
    const yDeck = sampleRoadDeckOrEdgeY({ x: fx, z: fz }, yEdge5[k], roadSampler, -pBase.lnx, -pBase.lnz);
    featherRow.push([fx, Math.min(rCurb[k][1], yDeck + 0.002), fz]);
  }
  if (maxLipIn >= 0.01) {
    for (let k = 0; k < 4; k++) {
      pushUpQuad(buckets.asphalt, rCurb[k], featherRow[k], featherRow[k + 1], rCurb[k + 1], asphCol[0], asphCol[1], asphCol[2], 0.18);
    }
  }
  return { throatInD: -maxLipIn, asphCol, endRow: featherRow };
}

export function emitDroppedApronGutterChannel() {
  // Replaced by emitFlushAsphaltCurbCutThroat so no dark curb shadow crosses the driveway mouth.
}

export function detectAcuteApronCorners(pick, lotDims) {
  if (!pick || !lotDims || !pick.lotJoinL || !pick.lotJoinR || !Number.isFinite(pick.sideHalf)) return pick;
  if ((pick.gap ?? 0) > 11.5) return pick;
  const { cx, cz, cY, sY, w, d } = lotDims, hw = w * 0.5, hd = d * 0.5;
  const isZSide = pick.sideKey === 1 || pick.sideKey === -1;
  const ptAt = s => (isZSide ? toW(cx, cz, cY, sY, s, pick.oz * hd) : toW(cx, cz, cY, sY, pick.ox * hw, s));
  const checkSide = (joinT, otherT, joinPt, joined) => {
    if (!joined || !Number.isFinite(joinT) || !Number.isFinite(otherT)) return null;
    const sDir = joinT >= otherT ? 1 : -1, cornerS = sDir * pick.sideHalf, stubLen = Math.abs(cornerS - joinT);
    if (stubLen < 0.25 || stubLen > 7.5) return null;
    const cornerPt = ptAt(cornerS), ex = cornerPt[0] - joinPt[0], ez = cornerPt[1] - joinPt[1], eLen = Math.hypot(ex, ez);
    if (eLen < 0.25) return null;
    const dot = (pick.ux * ex + pick.uz * ez) / eLen;
    return dot > 0.30 ? { cornerPt, cornerS, sDir, stubLen } : null;
  };
  const acL = checkSide(pick.lotJoinTL, pick.lotJoinTR, pick.lotJoinL, pick.joinCurbL);
  const acR = checkSide(pick.lotJoinTR, pick.lotJoinTL, pick.lotJoinR, pick.joinCurbR);
  if (acL) {
    pick.acuteCornerL = acL;
    if (acL.sDir > 0) pick.edgeTMax = Math.max(pick.edgeTMax ?? acL.cornerS, pick.sideHalf + 0.05);
    else pick.edgeTMin = Math.min(pick.edgeTMin ?? acL.cornerS, -(pick.sideHalf + 0.05));
  }
  if (acR) {
    pick.acuteCornerR = acR;
    if (acR.sDir > 0) pick.edgeTMax = Math.max(pick.edgeTMax ?? acR.cornerS, pick.sideHalf + 0.05);
    else pick.edgeTMin = Math.min(pick.edgeTMin ?? acR.cornerS, -(pick.sideHalf + 0.05));
  }
  return pick;
}

function samplePolylinePt(pts, u) {
  const n = pts.length - 1;
  if (n <= 0) return pts[0];
  const s = clamp(u, 0, 1) * n, i = Math.min(n - 1, Math.floor(s)), f = s - i;
  const a = pts[i], b = pts[i + 1];
  return [a[0] + (b[0] - a[0]) * f, a[1] + (b[1] - a[1]) * f, a[2] + (b[2] - a[2]) * f];
}

function emitSingleAcuteCornerReturn(buckets, appPts, cornerPt, cfg) {
  const jPt = appPts[0], swPt = appPts[appPts.length - 1], ty = cfg.ty;
  const yCorner = cfg.sampleLotY ? cfg.sampleLotY(cornerPt[0], cornerPt[1]) : jPt[1];
  const cPt = [cornerPt[0], yCorner, cornerPt[1]];
  const col = cfg.approachCol || [0.18, 0.19, 0.22], sk = cfg.skirtCol || [0.28, 0.29, 0.31];
  const mx = (cPt[0] + swPt[0]) * 0.5, mz = (cPt[2] + swPt[2]) * 0.5;
  const vx = jPt[0] - mx, vz = jPt[2] - mz, vLen = Math.max(1e-4, Math.hypot(vx, vz));
  const pull = Math.min(0.22, vLen * 0.12);
  const ctrl = [mx + (vx / vLen) * pull, (cPt[1] + swPt[1]) * 0.5, mz + (vz / vLen) * pull];
  const N = 5, pApp = [], pArc = [], pMid = [];
  for (let k = 0; k <= N; k++) {
    const t = k / N, omt = 1 - t;
    const ap = samplePolylinePt(appPts, t);
    const ax = omt * omt * cPt[0] + 2 * omt * t * ctrl[0] + t * t * swPt[0];
    const az = omt * omt * cPt[2] + 2 * omt * t * ctrl[2] + t * t * swPt[2];
    const ayBase = omt * omt * cPt[1] + 2 * omt * t * ctrl[1] + t * t * swPt[1];
    const ay = k === 0 ? cPt[1] : (k === N ? swPt[1] : Math.max(ayBase, ty(ax, az) + 0.055));
    const ar = [ax, ay, az];
    const midX = (ap[0] + ax) * 0.5, midZ = (ap[2] + az) * 0.5;
    const midY = k === N ? swPt[1] : Math.max((ap[1] + ay) * 0.5, ty(midX, midZ) + 0.055);
    pApp.push(ap); pArc.push(ar); pMid.push([midX, midY, midZ]);
  }
  for (let k = 0; k < N; k++) {
    pushUpQuad(buckets.asphalt, pApp[k], pApp[k + 1], pMid[k + 1], pMid[k], col[0], col[1], col[2], 0.18);
    pushUpQuad(buckets.asphalt, pMid[k], pMid[k + 1], pArc[k + 1], pArc[k], col[0], col[1], col[2], 0.18);
    const a = pArc[k], b = pArc[k + 1], h0 = 0.105 * Math.pow(1 - k / N, 0.72), h1 = 0.105 * Math.pow(1 - (k + 1) / N, 0.72);
    const dx = b[0] - a[0], dz = b[2] - a[2], mX = (a[0] + b[0]) * 0.5, mZ = (a[2] + b[2]) * 0.5;
    const rightIn = (jPt[0] - mX) * dz + (jPt[2] - mZ) * (-dx) >= 0;
    const bot0 = Math.min(a[1] - 0.50, ty(a[0], a[2]) - 0.55), bot1 = Math.min(b[1] - 0.50, ty(b[0], b[2]) - 0.55);
    if (rightIn) {
      pushQuad(buckets.retaining, b, [b[0], bot1, b[2]], [a[0], bot0, a[2]], a, sk[0], sk[1], sk[2], 0.4, true);
      if (cfg.addCurbs && Math.max(h0, h1) >= 0.012) emitTaperedCurbSegment(buckets, a, b, h0, h1, false, false);
    } else {
      pushQuad(buckets.retaining, a, [a[0], bot0, a[2]], [b[0], bot1, b[2]], b, sk[0], sk[1], sk[2], 0.4, true);
      if (cfg.addCurbs && Math.max(h0, h1) >= 0.012) emitTaperedCurbSegment(buckets, b, a, h1, h0, false, false);
    }
  }
}

export function emitAcuteApronCornerReturns(buckets, stations, wIdx, cfg) {
  if (!stations || wIdx <= 0 || (!cfg?.acuteCornerL && !cfg?.acuteCornerR)) return;
  let jIdx = stations.findIndex(st => st.isLotJoin);
  if (jIdx < 0) jIdx = 0;
  if (jIdx >= wIdx) return;
  if (cfg.acuteCornerL) emitSingleAcuteCornerReturn(buckets, stations.slice(jIdx, wIdx + 1).map(st => st.pL), cfg.acuteCornerL.cornerPt, cfg);
  if (cfg.acuteCornerR) emitSingleAcuteCornerReturn(buckets, stations.slice(jIdx, wIdx + 1).map(st => st.pR), cfg.acuteCornerR.cornerPt, cfg);
}
