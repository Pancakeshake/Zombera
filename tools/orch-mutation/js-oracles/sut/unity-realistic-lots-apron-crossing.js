/* unity-realistic-lots-apron-crossing.js - Dropped-curb brushed-concrete driveway apron
   details (45-deg flared curb-cut wings, flush longitudinal pedestrian guide strips,
   crisp gutter bevel) and exact rendered terrain triangle-diagonal height sampling. */
import { clamp } from './unity-realistic-lots-details.js';
import { pushUpQuad } from './unity-realistic-lots-union.js';
import { projectRoadEdgeFull } from './unity-realistic-lots-apron-math.js';

export const APRON_CONCRETE_COL = [0.56, 0.57, 0.58];
const GUIDE_STRIP_COL = [0.74, 0.73, 0.70];
const WING_UPPER_COL = [0.57, 0.58, 0.58];
const WING_LOWER_COL = [0.54, 0.55, 0.55];
const DEFAULT_ROAD_ASPHALT_COL = [0.118, 0.120, 0.124];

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

function buildWingPoints(stations, wIdx, sideSign, cfg) {
  const { walkOutD, rnx, rnz, rtx, rtz, nearSegs, roadSampler } = cfg;
  const last = stations.length - 1;
  const pts = [];
  for (let i = wIdx; i <= last; i++) {
    const s = stations[i];
    const pIn = sideSign > 0 ? s.pR : s.pL;
    const tx = sideSign > 0 ? (s.tRx ?? rtx) : (s.tLx ?? rtx);
    const tz = sideSign > 0 ? (s.tRz ?? rtz) : (s.tLz ?? rtz);
    const isToe = i === last || s.perpD <= 0.015;
    const uFlare = clamp((walkOutD - s.perpD) / Math.max(0.45, walkOutD), 0, 1);
    const wingW = isToe ? 0.28 : (0.38 + 0.22 * uFlare);
    const rawOut = [pIn[0] + sideSign * tx * wingW, pIn[2] + sideSign * tz * wingW];
    const proj = projectRoadEdgeFull(rawOut, nearSegs, rnx, rnz, rtx, rtz, Math.max(0, s.perpD), roadSampler);
    let yOut;
    if (isToe) {
      const dkOut = roadSampler?.sampleDeckY ? roadSampler.sampleDeckY(proj.x, proj.z) : NaN;
      yOut = Number.isFinite(dkOut) ? dkOut + 0.004 : pIn[1] - 0.003;
    } else {
      const syOut = sampleExactSurfY(roadSampler, proj.x, proj.z);
      yOut = Number.isFinite(syOut) ? Math.min(pIn[1] + 0.002, syOut + 0.002) : pIn[1] - 0.006;
    }
    pts.push({ pIn, pOut: [proj.x, yOut, proj.z], perpD: s.perpD, isToe });
  }
  return pts;
}

export function emitDroppedApronFlareWings(buckets, stations, wIdx, cfg) {
  if (!stations || wIdx < 0 || wIdx >= stations.length - 1) return 0;
  const { rampTopD, bridges } = cfg;
  let wings = 0;
  for (const sideSign of [-1, 1]) {
    if (bridges?.[sideSign > 0 ? 'right' : 'left']?.active) continue;
    const pts = buildWingPoints(stations, wIdx, sideSign, cfg);
    if (pts.length < 2) continue;
    for (let i = 1; i < pts.length; i++) {
      const prev = pts[i - 1], cur = pts[i];
      const midPerp = (prev.perpD + cur.perpD) * 0.5;
      const col = midPerp < rampTopD ? WING_LOWER_COL : WING_UPPER_COL;
      // Shared pIn edge with crossing deck, tapering smoothly to flush sidewalk/gutter pOut with zero vertical riser.
      pushUpQuad(buckets.concrete, prev.pIn, cur.pIn, cur.pOut, prev.pOut, col[0], col[1], col[2], 0.25);
    }
    wings++;
  }
  return wings;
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
