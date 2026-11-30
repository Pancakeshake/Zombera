/* unity-realistic-lots-apron-solve.js - Shared-edge apron height solver that holds
   a flush, level pedestrian sidewalk band across driveway mouths while tapering the
   vehicle ramp smoothly to the road gutter with zero underlying curb poke-through. */
import { clamp } from './unity-realistic-lots-details.js';

const sampleSurf = (rs, x, z) => {
  if (!rs) return NaN;
  const by = rs.surfaceBaryY ? rs.surfaceBaryY(x, z) : NaN;
  return Number.isFinite(by) ? by : (rs.surfaceY ? rs.surfaceY(x, z) : NaN);
};
const sampleDeck = (rs, x, z, fallback) => {
  const dk = rs?.sampleDeckY ? rs.sampleDeckY(x, z) : NaN;
  return Number.isFinite(dk) ? dk : fallback;
};
const smoothRampU = t => 0.25 * t + 0.75 * t * t * (3 - 2 * t);
const expand5 = o => (Array.isArray(o?.cols) && o.cols.length === 5
  ? o.cols : [o.L, (o.L + o.C) * 0.5, o.C, (o.C + o.R) * 0.5, o.R]);
const stationCols = s => (Array.isArray(s.cols) && s.cols.length === 5
  ? s.cols
  : [[s.lx, s.lz], [(s.lx + s.cx) * 0.5, (s.lz + s.cz) * 0.5], [s.cx, s.cz], [(s.cx + s.rx) * 0.5, (s.cz + s.rz) * 0.5], [s.rx, s.rz]]);

const SW_CLEAR = 0.009;
const RAMP_CLEAR = 0.008;
const MID_CLEAR = 0.008;
const TOE_ASPHALT_BIAS = 0.007;
const APP_TERRAIN_CLEAR = 0.075;
const RAMP_TERRAIN_CLEAR = 0.045;

function solveSidewalkStation5(s, yEdge5, ty, roadSampler, yLot5, isBackEdge, appDist, isFirst) {
  const cols = stationCols(s);
  s.cols = cols;
  const y5 = new Array(5);
  for (let k = 0; k < 5; k++) {
    const [wx, wz] = cols[k];
    const sy = sampleSurf(roadSampler, wx, wz);
    const groundY = ty(wx, wz);
    let y;
    if (Number.isFinite(sy)) {
      y = sy + SW_CLEAR;
      if (Number.isFinite(groundY) && groundY + 0.025 > y) y = groundY + 0.032;
    } else {
      y = Math.max(yEdge5[k] + 0.12 + SW_CLEAR, Number.isFinite(groundY) ? groundY + 0.055 : -Infinity);
    }
    if (!isFirst && appDist < 0.75) {
      const capRise = Math.max(0, (yLot5[k] - y) - appDist * 0.28);
      y += capRise * (isBackEdge ? 1.0 : 0.45);
    }
    y5[k] = y;
  }
  s.yCols = y5;
}

function solveRampStation5(s, uRamp, yRampTop5, yToe5, ty, roadSampler) {
  const cols = stationCols(s), y5 = new Array(5);
  const checkSurf = s.perpD >= 0.025;
  for (let k = 0; k < 5; k++) {
    const [wx, wz] = cols[k];
    const ramp = yRampTop5[k] + (yToe5[k] - yRampTop5[k]) * uRamp;
    const sy = checkSurf ? sampleSurf(roadSampler, wx, wz) : NaN;
    const cY = Number.isFinite(sy) ? sy + RAMP_CLEAR : -Infinity;
    const tY = s.perpD > 0.08 ? ty(wx, wz) + RAMP_TERRAIN_CLEAR : -Infinity;
    y5[k] = Math.max(ramp, cY, tY);
  }
  s.cols = cols; s.yCols = y5;
}

function liftCellCenters(prev, cur, roadSampler, ty, walkOutD) {
  if (cur.isToe || cur.perpD <= 0.02) return;
  const midPerp = (prev.perpD + cur.perpD) * 0.5;
  const checkTy = Boolean(ty) && !prev.isTuck && midPerp > 0.10;
  const tyPad = midPerp > walkOutD + 0.04 ? APP_TERRAIN_CLEAR : RAMP_TERRAIN_CLEAR;
  for (let k = 0; k < 4; k++) {
    const mx = (prev.cols[k][0] + prev.cols[k + 1][0] + cur.cols[k][0] + cur.cols[k + 1][0]) * 0.25;
    const mz = (prev.cols[k][1] + prev.cols[k + 1][1] + cur.cols[k][1] + cur.cols[k + 1][1]) * 0.25;
    const sy = sampleSurf(roadSampler, mx, mz);
    let targetY = Number.isFinite(sy) ? sy + MID_CLEAR : -Infinity;
    if (checkTy) {
      const groundY = ty(mx, mz);
      if (Number.isFinite(groundY) && (!Number.isFinite(sy) || groundY + 0.025 > targetY)) targetY = Math.max(targetY, groundY + tyPad);
    }
    if (!Number.isFinite(targetY)) continue;
    const avg = (prev.yCols[k] + prev.yCols[k + 1] + cur.yCols[k] + cur.yCols[k + 1]) * 0.25;
    const def = targetY - avg;
    if (def <= 0.002) continue;
    if (!prev.isLotJoin) { prev.yCols[k] += def; prev.yCols[k + 1] += def; }
    cur.yCols[k] += def; cur.yCols[k + 1] += def;
  }
}

function liftSegMidpoints(prev, cur, roadSampler, ty, walkOutD) {
  if (cur.isToe || cur.perpD <= 0.02) return;
  const checkTy = Boolean(ty) && !prev.isTuck;
  for (let k = 0; k < 5; k++) {
    for (const t of [0.25, 0.50, 0.75]) {
      const perp = prev.perpD * (1 - t) + cur.perpD * t;
      const mx = prev.cols[k][0] + (cur.cols[k][0] - prev.cols[k][0]) * t;
      const mz = prev.cols[k][1] + (cur.cols[k][1] - prev.cols[k][1]) * t;
      const sy = sampleSurf(roadSampler, mx, mz);
      let targetY = Number.isFinite(sy) ? sy + MID_CLEAR : -Infinity;
      if (checkTy && perp > 0.10) {
        const groundY = ty(mx, mz);
        const tyPad = perp > walkOutD + 0.04 ? APP_TERRAIN_CLEAR : RAMP_TERRAIN_CLEAR;
        if (Number.isFinite(groundY) && (!Number.isFinite(sy) || groundY + 0.025 > targetY)) targetY = Math.max(targetY, groundY + tyPad);
      }
      if (!Number.isFinite(targetY)) continue;
      const def = targetY - (prev.yCols[k] * (1 - t) + cur.yCols[k] * t);
      if (def <= 0.002) continue;
      if (prev.isTuck) { prev.yCols[k] += def; cur.yCols[k] += def; continue; }
      if (!prev.isLotJoin || t <= 0.50) prev.yCols[k] += def;
      cur.yCols[k] += def;
    }
  }
  liftCellCenters(prev, cur, roadSampler, ty, walkOutD);
}

function liftMidpointPokes(stations, roadSampler, ty, walkOutD) {
  for (let pass = 0; pass < 2; pass++) {
    for (let i = 1; i < stations.length; i++) liftSegMidpoints(stations[i - 1], stations[i], roadSampler, ty, walkOutD);
  }
}

function solveApproachStation5(s, isFirst, u, yLot5, yTuck5, yWalk5, appDist, ty, roadSampler) {
  const cols = stationCols(s), y5 = new Array(5), base5 = s.isTuck ? yTuck5 : yLot5;
  const closeJoin = s.isLotJoin && appDist < 1.25;
  for (let k = 0; k < 5; k++) {
    const [wx, wz] = cols[k];
    const sy = sampleSurf(roadSampler, wx, wz);
    const cY = Number.isFinite(sy) ? sy + SW_CLEAR : -Infinity;
    const bY = yLot5[k] + (yWalk5[k] - yLot5[k]) * u;
    if (s.isTuck) y5[k] = Math.max(base5[k], cY);
    else if (isFirst || s.isLotJoin) {
      y5[k] = Math.max(base5[k], closeJoin && yWalk5[k] > base5[k] + 0.05 ? (base5[k] + yWalk5[k]) * 0.5 : -Infinity, cY);
    } else {
      y5[k] = Math.max(bY, ty(wx, wz) + APP_TERRAIN_CLEAR, cY);
    }
  }
  s.cols = cols; s.yCols = y5;
}

function findRampTopIdx(stations, wIdx, last, rampTopD) {
  let rIdx = wIdx;
  for (let i = wIdx; i < last; i++) {
    if (stations[i].perpD >= rampTopD - 0.03) rIdx = i;
  }
  return Math.min(rIdx, Math.max(wIdx, last - 1));
}

function enforceMonotonicApproach(stations, wIdx, yWalk5, yLot5) {
  if ((yWalk5[0] + yWalk5[2] + yWalk5[4]) <= (yLot5[0] + yLot5[2] + yLot5[4]) + 0.12) return;
  for (let i = 1; i <= wIdx; i++) {
    for (let k = 0; k < 5; k++) stations[i].yCols[k] = Math.max(stations[i].yCols[k], stations[i - 1].yCols[k]);
  }
}

function finalizeStationPoints(stations) {
  for (let i = 0; i < stations.length; i++) {
    const s = stations[i], yc = s.yCols;
    s.pCols = s.cols.map((pt, k) => [pt[0], yc[k], pt[1]]);
    s.yL = yc[0]; s.yC = yc[2]; s.yR = yc[4]; s.pL = s.pCols[0]; s.pC = s.pCols[2]; s.pR = s.pCols[4];
  }
}

export function solveApronHeights(stations, yLot, yEdge, walkOutD, ty, roadSampler, rampTopD = 0.72) {
  const n = stations.length, last = n - 1;
  const wIdx = Math.max(0, stations.findIndex(s => s.perpD <= walkOutD + 0.02));
  const rIdx = findRampTopIdx(stations, wIdx, last, rampTopD);
  const yLot5 = expand5(yLot), yTuck5 = yLot.tuck ? expand5(yLot.tuck) : yLot5, yEdge5 = expand5(yEdge);
  const toeCols = stationCols(stations[last]);
  // Roadward toe strictly matches sampled road-edge asphalt height (+0.007m <= +0.008m z-bias).
  const yToe5 = yEdge5.map((ye, k) => sampleDeck(roadSampler, toeCols[k][0], toeCols[k][1], ye) + TOE_ASPHALT_BIAS);
  const appDist = Math.max(0.25, wIdx > 0 ? stations[wIdx].distFromLot : 1.0);
  for (let i = wIdx; i <= rIdx; i++) {
    solveSidewalkStation5(stations[i], yEdge5, ty, roadSampler, yLot5, i === wIdx, appDist, wIdx === 0);
  }
  const yRampTop5 = stations[rIdx].yCols.slice(), rampStartPerp = Math.max(0.20, stations[rIdx].perpD);
  for (let i = rIdx + 1; i < last; i++) {
    const s = stations[i], uRamp = clamp((rampStartPerp - s.perpD) / rampStartPerp, 0, 1);
    solveRampStation5(s, uRamp, yRampTop5, yToe5, ty, roadSampler);
  }
  stations[last].cols = toeCols;
  stations[last].yCols = yToe5.slice();
  stations[last].isToe = true;
  const yWalk5 = stations[wIdx].yCols;
  for (let i = 0; i < wIdx; i++) {
    solveApproachStation5(stations[i], i === 0, smoothRampU(clamp(stations[i].distFromLot / appDist, 0, 1)), yLot5, yTuck5, yWalk5, appDist, ty, roadSampler);
  }
  enforceMonotonicApproach(stations, wIdx, yWalk5, yLot5);
  liftMidpointPokes(stations, roadSampler, ty, walkOutD);
  finalizeStationPoints(stations);
  return wIdx;
}
