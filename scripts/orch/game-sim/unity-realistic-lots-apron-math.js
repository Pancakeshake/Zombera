/* unity-realistic-lots-apron-math.js - Exact swept entrance corridor tests, curved-road
   edge projection & single-ramp apron height solver for Zombera realistic lots. */
import { clamp, toW, nearestRoad, pushQuad } from './unity-realistic-lots-details.js';
export { findCommercialPavedTarget } from './unity-realistic-lots-walks.js';
export { solveApronHeights } from './unity-realistic-lots-apron-solve.js';

export const APRON_INWARD_SWEEP = 8.5;
export const APRON_SWEEP_PAD = 1.4;
const ROAD_CELL = 4;
const ROAD_INDEX_CACHE = new Map();
const MAX_CACHED_ROAD_INDICES = 4;

const roadCellKey = (gx, gz) => ((gx + 32768) * 65536) + (gz + 32768);

function baryTriY(t, i, px, pz) {
  const ax = t[i], ay = t[i + 1], az = t[i + 2], bx = t[i + 3], by = t[i + 4], bz = t[i + 5], cx = t[i + 6], cy = t[i + 7], cz = t[i + 8];
  const v0x = cx - ax, v0z = cz - az, v1x = bx - ax, v1z = bz - az, v2x = px - ax, v2z = pz - az;
  const den = v0x * v1z - v1x * v0z;
  if (Math.abs(den) < 1e-6) return NaN;
  const inv = 1 / den, u = (v2x * v1z - v1x * v2z) * inv, v = (v0x * v2z - v2x * v0z) * inv, w = 1 - u - v;
  return (u >= -0.004 && v >= -0.004 && w >= -0.004) ? w * ay + v * by + u * cy : NaN;
}

function indexRoadTriCoords(grid, ax, ay, az, bx, by, bz, cx, cy, cz) {
  const x0 = Math.floor(Math.min(ax, bx, cx) / ROAD_CELL), x1 = Math.floor(Math.max(ax, bx, cx) / ROAD_CELL);
  const z0 = Math.floor(Math.min(az, bz, cz) / ROAD_CELL), z1 = Math.floor(Math.max(az, bz, cz) / ROAD_CELL);
  for (let gx = x0; gx <= x1; gx++) for (let gz = z0; gz <= z1; gz++) {
    const k = roadCellKey(gx, gz); let a = grid.get(k); if (!a) { a = []; grid.set(k, a); }
    a.push(ax, ay, az, bx, by, bz, cx, cy, cz);
  }
}

function queryClosestTriVert(grid, gx, gz, qx, qz, baseTy, wantMax) {
  let bestY = NaN, bestD2 = wantMax ? 0.7225 : 12.25;
  for (let dx = -1; dx <= 1; dx++) for (let dz = -1; dz <= 1; dz++) {
    const arr = grid.get(roadCellKey(gx + dx, gz + dz)); if (!arr) continue;
    for (let i = 0; i + 2 < arr.length; i += 3) {
      const d2 = (arr[i] - qx) ** 2 + (arr[i + 2] - qz) ** 2, vy = arr[i + 1];
      if (d2 >= bestD2 || Math.abs(vy - baseTy) > 4.5) continue;
      if (wantMax) { if (!Number.isFinite(bestY) || vy > bestY) bestY = vy; }
      else { bestD2 = d2; bestY = vy; }
    }
  }
  return bestY;
}

function queryTriBaryY(grid, qx, qz, baseTy) {
  const cell = grid.get(roadCellKey(Math.floor(qx / ROAD_CELL), Math.floor(qz / ROAD_CELL)));
  if (!cell) return NaN;
  let hitY = NaN;
  for (let i = 0; i + 8 < cell.length; i += 9) {
    const y = baryTriY(cell, i, qx, qz);
    if (Number.isFinite(y) && Math.abs(y - baseTy) <= 12.0 && (!Number.isFinite(hitY) || y > hitY)) hitY = y;
  }
  return hitY;
}

function queryTriGridY(grid, qx, qz, baseTy, wantMax) {
  const hitY = queryTriBaryY(grid, qx, qz, baseTy);
  if (Number.isFinite(hitY)) return hitY;
  return queryClosestTriVert(grid, Math.floor(qx / ROAD_CELL), Math.floor(qz / ROAD_CELL), qx, qz, baseTy, wantMax);
}

function sampleRaisedCurbY(curbWalkGrid, paintGrid, px, pz, bt, refY) {
  const cwY = queryTriBaryY(curbWalkGrid, px, pz, bt);
  if (Number.isFinite(cwY) && (!Number.isFinite(refY) || (cwY - refY >= 0.045 && cwY - refY <= 0.42))) return cwY;
  const pY = paintGrid?.size ? queryTriBaryY(paintGrid, px, pz, bt) : NaN;
  if (Number.isFinite(pY) && Number.isFinite(refY) && pY - refY >= 0.055 && pY - refY <= 0.42) return pY;
  return NaN;
}

function refineCurbEdge(curbWalkGrid, paintGrid, rx, rz, rnx, rnz, a, b, refY, ty) {
  for (let it = 0; it < 4; it++) {
    const m = (a + b) * 0.5, px = rx + rnx * m, pz = rz + rnz * m;
    const cY = sampleRaisedCurbY(curbWalkGrid, paintGrid, px, pz, ty(px, pz), refY);
    if (Number.isFinite(cY)) b = m;
    else a = m;
  }
  return b;
}

function marchCurbJumpOffset(deckGrid, curbWalkGrid, paintGrid, rx, rz, rnx, rnz, baseHw, lo, ty) {
  if (!curbWalkGrid?.size || !ty) return NaN;
  const endD = baseHw + 2.8, startD = Math.max(0.5, baseHw - 1.5);
  let lastDeckD = NaN, lastDeckY = NaN;
  for (let d = startD; d <= endD + 0.01; d += 0.10) {
    const px = rx + rnx * d, pz = rz + rnz * d, bt = ty(px, pz);
    const dkY = queryTriBaryY(deckGrid, px, pz, bt);
    const raisedY = Number.isFinite(lastDeckY) ? sampleRaisedCurbY(curbWalkGrid, paintGrid, px, pz, bt, lastDeckY) : NaN;
    if (Number.isFinite(dkY) && !Number.isFinite(raisedY)) { lastDeckD = d; lastDeckY = dkY; continue; }
    if (Number.isFinite(lastDeckD) && d >= lo && Number.isFinite(raisedY)) {
      return clamp(refineCurbEdge(curbWalkGrid, paintGrid, rx, rz, rnx, rnz, Math.max(lastDeckD, d - 0.10), d, lastDeckY, ty), lo, endD);
    }
    if (Number.isFinite(lastDeckD) && d >= lo && !Number.isFinite(dkY)) {
      const cwY = queryTriBaryY(curbWalkGrid, px, pz, bt);
      if (Number.isFinite(cwY) && Math.abs(cwY - lastDeckY) <= 0.42) return clamp(d, lo, endD);
    }
  }
  return NaN;
}

function marchOuterEdgePaintOffset(deckGrid, paintGrid, rx, rz, rnx, rnz, curbD, ty) {
  if (!paintGrid?.size || !deckGrid?.size || !ty) return NaN;
  const lo = Math.max(1.0, curbD - 0.85), hi = curbD + 0.35;
  let outerPaintD = NaN;
  for (let d = lo; d <= hi + 0.005; d += 0.04) {
    const px = rx + rnx * d, pz = rz + rnz * d, bt = ty(px, pz);
    const pY = queryTriBaryY(paintGrid, px, pz, bt);
    if (!Number.isFinite(pY)) continue;
    const dkY = queryTriBaryY(deckGrid, px, pz, bt);
    if (Number.isFinite(dkY) && Math.abs(pY - dkY) <= 0.045) outerPaintD = d;
  }
  return outerPaintD;
}

function marchWalkOuterOffset(curbWalkGrid, rx, rz, rnx, rnz, carHw, hasVerge, ty) {
  const fallback = hasVerge ? 2.35 : 2.05;
  if (!curbWalkGrid?.size || !ty) return fallback;
  let refY = NaN, lastD = NaN, misses = 0;
  for (let d = carHw + 0.20; d <= carHw + 3.85; d += 0.12) {
    const px = rx + rnx * d, pz = rz + rnz * d, cwY = queryTriBaryY(curbWalkGrid, px, pz, ty(px, pz));
    if (Number.isFinite(cwY) && (!Number.isFinite(refY) || Math.abs(cwY - refY) <= 0.35)) {
      if (!Number.isFinite(refY)) refY = cwY;
      lastD = d; misses = 0;
    } else if (Number.isFinite(lastD) && ++misses >= 2) break;
  }
  return Number.isFinite(lastD) ? clamp(lastD - carHw - 0.05, 1.45, 3.50) : fallback;
}

function marchVergeOuterOffset(vergeGrid, rx, rz, rnx, rnz, carHw, walkOutD, ty) {
  const maxRamp = Math.max(0.76, walkOutD - 1.05);
  if (!vergeGrid?.size || !ty) return clamp(1.12, 0.72, maxRamp);
  let lastD = NaN, misses = 0;
  for (let d = carHw + 0.18; d <= carHw + Math.min(2.2, maxRamp + 0.25); d += 0.10) {
    const px = rx + rnx * d, pz = rz + rnz * d, vY = queryTriBaryY(vergeGrid, px, pz, ty(px, pz));
    if (Number.isFinite(vY)) { lastD = d; misses = 0; }
    else if (Number.isFinite(lastD) && ++misses >= 2) break;
  }
  return Number.isFinite(lastD) ? clamp(lastD - carHw + 0.04, 0.72, maxRamp) : clamp(1.12, 0.72, maxRamp);
}

function findAsphaltEdgeOnGrid(deckGrid, curbWalkGrid, paintGrid, rx, rz, rnx, rnz, rtx, rtz, baseHw, ty) {
  const lo = Math.max(1.5, baseHw - 1.15), hi = baseHw + 1.65;
  let edgeD = marchCurbJumpOffset(deckGrid, curbWalkGrid, paintGrid, rx, rz, rnx, rnz, baseHw, lo, ty);
  if (!Number.isFinite(edgeD)) {
    const qx = rx + rnx * baseHw, qz = rz + rnz * baseHw, gx = Math.floor(qx / ROAD_CELL), gz = Math.floor(qz / ROAD_CELL);
    let bestOut = NaN;
    const testEdge = (px, pz, ex, ez) => {
      const ap = (px - rx) * rtx + (pz - rz) * rtz, aq = (ex - rx) * rtx + (ez - rz) * rtz;
      const op = (px - rx) * rnx + (pz - rz) * rnz, oq = (ex - rx) * rnx + (ez - rz) * rnz;
      if ((ap <= 0 && aq >= 0) || (aq <= 0 && ap >= 0)) {
        const u = Math.abs(aq - ap) > 1e-4 ? -ap / (aq - ap) : 0.5, out = op + (oq - op) * u;
        if (out >= lo && out <= hi && (!Number.isFinite(bestOut) || out > bestOut)) bestOut = out;
      } else if (Math.abs(ap) <= 0.65 && op >= lo && op <= hi && (!Number.isFinite(bestOut) || op > bestOut)) bestOut = op;
    };
    for (let dx = -1; dx <= 1; dx++) for (let dz = -1; dz <= 1; dz++) {
      const arr = deckGrid.get(roadCellKey(gx + dx, gz + dz)); if (!arr) continue;
      for (let i = 0; i + 8 < arr.length; i += 9) { testEdge(arr[i], arr[i + 2], arr[i + 3], arr[i + 5]); testEdge(arr[i + 3], arr[i + 5], arr[i + 6], arr[i + 8]); testEdge(arr[i + 6], arr[i + 8], arr[i], arr[i + 2]); }
    }
    edgeD = Number.isFinite(bestOut) ? bestOut : baseHw;
  }
  const paintOut = marchOuterEdgePaintOffset(deckGrid, paintGrid, rx, rz, rnx, rnz, edgeD, ty);
  if (Number.isFinite(paintOut)) edgeD = Math.max(edgeD, paintOut + 0.06);
  return edgeD;
}

function getOrBuildRoadSpatialIndex(geo) {
  const posAttr = geo?.attributes?.position, pos = posAttr?.array;
  if (!geo || !pos || pos.length < 9) return null;
  const idx = geo.index?.array || null;
  const key = `${geo.uuid || 'no-uuid'}|${pos.length}|${idx ? idx.length : 0}|${posAttr.version ?? 0}`;
  const cached = ROAD_INDEX_CACHE.get(key);
  if (cached) return cached;
  const norm = geo.attributes.normal?.array || null, col = geo.attributes.color?.array || null;
  const deckGrid = new Map(), walkGrid = new Map(), vergeGrid = new Map(), curbWalkGrid = new Map(), paintGrid = new Map(), railGrid = new Map();
  let rSum = 0, gSum = 0, bSum = 0, deckColN = 0;
  const triCount = idx ? Math.floor(idx.length / 3) : Math.floor(pos.length / 9);
  for (let t = 0; t < triCount; t++) {
    const i0 = (idx ? idx[t * 3] : t * 3) * 3, i1 = (idx ? idx[t * 3 + 1] : t * 3 + 1) * 3, i2 = (idx ? idx[t * 3 + 2] : t * 3 + 2) * 3;
    const ax = pos[i0], ay = pos[i0 + 1], az = pos[i0 + 2], bx = pos[i1], by = pos[i1 + 1], bz = pos[i1 + 2], cx = pos[i2], cy = pos[i2 + 1], cz = pos[i2 + 2];
    let r = 0.10, g = 0.10, b = 0.105;
    if (col) {
      r = (col[i0] + col[i1] + col[i2]) / 3; g = (col[i0 + 1] + col[i1 + 1] + col[i2 + 1]) / 3; b = (col[i0 + 2] + col[i1 + 2] + col[i2 + 2]) / 3;
      if ((b - r) >= 0.045 && b > g) { indexRoadTriCoords(railGrid, ax, ay, az, bx, by, bz, cx, cy, cz); continue; }
    }
    let ny = 1;
    if (norm) ny = (norm[i0 + 1] + norm[i1 + 1] + norm[i2 + 1]) / 3;
    else {
      const ux = bx - ax, uy = by - ay, uz = bz - az, vx = cx - ax, vy = cy - ay, vz = cz - az;
      const nx = uy * vz - uz * vy, nyR = uz * vx - ux * vz, nz = ux * vy - uy * vx;
      ny = Math.abs(nyR) / Math.max(1e-5, Math.hypot(nx, nyR, nz));
    }
    if (ny < 0.30) continue;
    let isDeck = ny >= 0.68, isVerge = false, isCurbWalk = false, isPaint = false;
    if (col) {
      isDeck = ny >= 0.68 && (r + g + b) <= 1.05 && g <= r + 0.05;
      isVerge = ny >= 0.68 && g > r + 0.05 && g > b + 0.05 && g >= 0.22;
      isPaint = ny >= 0.68 && ((r > 0.72 && g > 0.72 && b > 0.72) || (r > 0.68 && g > 0.48 && b < 0.30));
      isCurbWalk = ny >= 0.68 && !isDeck && !isVerge && !isPaint && r >= 0.36 && r <= 0.72;
    }
    indexRoadTriCoords(walkGrid, ax, ay, az, bx, by, bz, cx, cy, cz);
    if (isDeck) {
      indexRoadTriCoords(deckGrid, ax, ay, az, bx, by, bz, cx, cy, cz);
      if (col && r > 0.03 && r < 0.34) { rSum += r; gSum += g; bSum += b; deckColN++; }
    }
    if (isVerge) indexRoadTriCoords(vergeGrid, ax, ay, az, bx, by, bz, cx, cy, cz);
    if (isPaint) indexRoadTriCoords(paintGrid, ax, ay, az, bx, by, bz, cx, cy, cz);
    if (isCurbWalk || isVerge) indexRoadTriCoords(curbWalkGrid, ax, ay, az, bx, by, bz, cx, cy, cz);
  }
  const deckColor = deckColN > 0
    ? [clamp((rSum / deckColN) * 1.178, 0.095, 0.24), clamp((gSum / deckColN) * 1.178, 0.095, 0.24), clamp((bSum / deckColN) * 1.178, 0.098, 0.25)]
    : [0.118, 0.120, 0.124];
  const entry = {
    deckGrid, walkGrid, vergeGrid, curbWalkGrid, paintGrid, railGrid, deckColor,
    hasDeck: deckGrid.size > 0, hasWalk: walkGrid.size > 0, hasVerge: vergeGrid.size > 0
  };
  if (ROAD_INDEX_CACHE.size >= MAX_CACHED_ROAD_INDICES) ROAD_INDEX_CACHE.delete(ROAD_INDEX_CACHE.keys().next().value);
  ROAD_INDEX_CACHE.set(key, entry);
  return entry;
}

function measureGutterClearWidth(deckGrid, paintGrid, rx, rz, rnx, rnz, carHw, ty) {
  const paintOut = marchOuterEdgePaintOffset(deckGrid, paintGrid, rx, rz, rnx, rnz, carHw, ty);
  if (!Number.isFinite(paintOut)) return 0.08;
  return Math.max(0, carHw - paintOut);
}

export function createRoadEdgeSampler(vp, ty) {
  const idx = getOrBuildRoadSpatialIndex(vp?.world?.realRoadMesh?.geometry);
  const deckGrid = idx?.deckGrid || new Map(), walkGrid = idx?.walkGrid || new Map();
  const vergeGrid = idx?.vergeGrid || new Map(), curbWalkGrid = idx?.curbWalkGrid || new Map(), paintGrid = idx?.paintGrid || new Map();
  const hasDeck = Boolean(idx?.hasDeck), hasWalk = Boolean(idx?.hasWalk), hasVerge = Boolean(idx?.hasVerge);
  const deckColor = idx?.deckColor || [0.118, 0.120, 0.124];
  function sampleRoadEdgeY(ex, ez, inX = 0, inZ = 0) {
    const baseTy = ty(ex, ez);
    if (hasDeck) { const y = queryTriGridY(deckGrid, ex + inX * 0.35, ez + inZ * 0.35, baseTy, false); if (Number.isFinite(y)) return y; }
    return baseTy + 0.16;
  }
  sampleRoadEdgeY.deckColor = deckColor;
  sampleRoadEdgeY.sampleDeckY = (wx, wz) => (hasDeck ? queryTriGridY(deckGrid, wx, wz, ty(wx, wz), false) : NaN);
  sampleRoadEdgeY.findGutterClearWidth = (rx, rz, rnx, rnz, carHw) => measureGutterClearWidth(deckGrid, paintGrid, rx, rz, rnx, rnz, carHw, ty);
  sampleRoadEdgeY.findEdgeStripeClearOffset = (rx, rz, rnx, rnz, carHw) => -clamp(Math.max(0, measureGutterClearWidth(deckGrid, paintGrid, rx, rz, rnx, rnz, carHw, ty) - 0.07), 0, 0.05);
  sampleRoadEdgeY.surfaceY = (wx, wz) => (hasWalk ? queryTriGridY(walkGrid, wx, wz, ty(wx, wz), true) : NaN);
  sampleRoadEdgeY.surfaceBaryY = (wx, wz) => (hasWalk ? queryTriBaryY(walkGrid, wx, wz, ty(wx, wz)) : NaN);
  sampleRoadEdgeY.sampleSidewalkY = (wx, wz) => {
    const bt = ty(wx, wz);
    if (hasVerge && Number.isFinite(queryTriBaryY(vergeGrid, wx, wz, bt))) return NaN;
    const dk = hasDeck ? queryTriBaryY(deckGrid, wx, wz, bt) : NaN;
    const cw = curbWalkGrid.size ? queryTriBaryY(curbWalkGrid, wx, wz, bt) : NaN;
    if (Number.isFinite(cw) && (!Number.isFinite(dk) || cw > dk + 0.045)) return cw;
    return (hasWalk && !Number.isFinite(dk)) ? queryTriBaryY(walkGrid, wx, wz, bt) : NaN;
  };
  sampleRoadEdgeY.surfaceMaxY = (wx, wz, r = 0.20) => {
    if (!hasWalk) return NaN;
    let best = queryTriGridY(walkGrid, wx, wz, ty(wx, wz), true);
    if (r > 0.01) for (const [ox, oz] of [[r, 0], [-r, 0], [0, r], [0, -r]]) { const y = queryTriGridY(walkGrid, wx + ox, wz + oz, ty(wx + ox, wz + oz), true); if (Number.isFinite(y) && (!Number.isFinite(best) || y > best)) best = y; }
    return best;
  };
  sampleRoadEdgeY.findEdgeOffset = (rx, rz, rnx, rnz, rtx, rtz, baseHw) => (hasDeck ? findAsphaltEdgeOnGrid(deckGrid, curbWalkGrid, paintGrid, rx, rz, rnx, rnz, rtx, rtz, baseHw, ty) : baseHw);
  sampleRoadEdgeY.findWalkOuterOffset = (rx, rz, rnx, rnz, carHw, hasV = false) => marchWalkOuterOffset(curbWalkGrid, rx, rz, rnx, rnz, carHw, hasV, ty);
  sampleRoadEdgeY.findVergeOuterOffset = (rx, rz, rnx, rnz, carHw, walkOutD) => marchVergeOuterOffset(vergeGrid, rx, rz, rnx, rnz, carHw, walkOutD, ty);
  sampleRoadEdgeY.hasDeckMesh = hasDeck;
  sampleRoadEdgeY.railGrid = idx?.railGrid || null;
  sampleRoadEdgeY.hasDeckNear = (wx, wz, maxR = 2.4) => {
    if (!hasDeck) return true;
    const baseTy = ty(wx, wz);
    if (Number.isFinite(queryTriBaryY(deckGrid, wx, wz, baseTy))) return true;
    const gx = Math.floor(wx / ROAD_CELL), gz = Math.floor(wz / ROAD_CELL), r2 = maxR * maxR;
    const rc = Math.max(1, Math.ceil(maxR / ROAD_CELL));
    for (let dx = -rc; dx <= rc; dx++) for (let dz = -rc; dz <= rc; dz++) {
      const arr = deckGrid.get(roadCellKey(gx + dx, gz + dz)); if (!arr) continue;
      for (let i = 0; i + 2 < arr.length; i += 3) if ((arr[i] - wx) ** 2 + (arr[i + 2] - wz) ** 2 <= r2 && Math.abs(arr[i + 1] - baseTy) <= 6.0) return true;
    }
    return false;
  };
  sampleRoadEdgeY.hasVergeAt = (rx, rz, rnx, rnz, carHw) => {
    if (!hasWalk) return carHw <= 3.35;
    if (!hasVerge) return false;
    for (const off of [0.55, 0.75, 0.42]) {
      const px = rx + rnx * (carHw + off), pz = rz + rnz * (carHw + off);
      if (Number.isFinite(queryTriGridY(vergeGrid, px, pz, ty(px, pz), true))) return true;
    }
    return false;
  };
  return sampleRoadEdgeY;
}

function obbOverlap2D(acx, acz, a0x, a0z, ah0, a1x, a1z, ah1, bcx, bcz, b0x, b0z, bh0, b1x, b1z, bh1) {
  const dx = bcx - acx, dz = bcz - acz;
  const axes = [[a0x, a0z], [a1x, a1z], [b0x, b0z], [b1x, b1z]];
  for (let i = 0; i < 4; i++) {
    const ax = axes[i][0], az = axes[i][1];
    const rA = ah0 * Math.abs(a0x * ax + a0z * az) + ah1 * Math.abs(a1x * ax + a1z * az);
    const rB = bh0 * Math.abs(b0x * ax + b0z * az) + bh1 * Math.abs(b1x * ax + b1z * az);
    if (Math.abs(dx * ax + dz * az) > rA + rB) return false;
  }
  return true;
}

export function buildApronSweptCorridor(th, inwardLen = APRON_INWARD_SWEEP, extraHalfW = APRON_SWEEP_PAD) {
  const ex = th.edgePt ? th.edgePt[0] : th.s0x, ez = th.edgePt ? th.edgePt[1] : th.s0z;
  return { x0: ex + th.ux * 0.5, z0: ez + th.uz * 0.5, x1: ex - th.ux * inwardLen, z1: ez - th.uz * inwardLen, halfW: (th.apronHalfW || 2.6) + extraHalfW };
}
export function stallHitsCorridorWorld(cx, cz, cY, sY, sx, stallW, sz0, sz1, cap, extraPad = 0) {
  const zm = (sz0 + sz1) * 0.5, ah0 = stallW * 0.5, ah1 = Math.abs(sz1 - sz0) * 0.5;
  const acx = cx + sx * cY + zm * sY, acz = cz - sx * sY + zm * cY;
  const vx = cap.x1 - cap.x0, vz = cap.z1 - cap.z0, len = Math.hypot(vx, vz), inv = len > 1e-4 ? 1 / len : 0;
  return obbOverlap2D(acx, acz, cY, -sY, ah0, sY, cY, ah1, (cap.x0 + cap.x1) * 0.5, (cap.z0 + cap.z1) * 0.5, len > 1e-4 ? vx * inv : 1, len > 1e-4 ? vz * inv : 0, len * 0.5, len > 1e-4 ? -vz * inv : 0, len > 1e-4 ? vx * inv : 1, (cap.halfW || 2.6) + extraPad);
}
export function isStallBlockedBySweptPaths(throats, extraCorridors, cx, cz, cY, sY, sx, stallW, sz0, sz1) {
  for (let i = 0; throats && i < throats.length; i++) {
    const th = throats[i];
    if (stallHitsCorridorWorld(cx, cz, cY, sY, sx, stallW, sz0, sz1, buildApronSweptCorridor(th))) return true;
    if (stallHitsCorridorWorld(cx, cz, cY, sY, sx, stallW, sz0, sz1, { x0: th.s0x, z0: th.s0z, x1: th.endCx, z1: th.endCz, halfW: (th.apronHalfW || 2.6) + APRON_SWEEP_PAD })) return true;
  }
  for (let i = 0; extraCorridors && i < extraCorridors.length; i++) {
    const c = extraCorridors[i];
    if (!c || !c.isApron) continue;
    const hw = c.isSwept ? (c.halfW || 4.0) : ((c.apronHalfW || 2.6) + APRON_SWEEP_PAD);
    if (stallHitsCorridorWorld(cx, cz, cY, sY, sx, stallW, sz0, sz1, { x0: c.x0, z0: c.z0, x1: c.x1, z1: c.z1, halfW: hw })) return true;
  }
  return false;
}
export const isWorldBoxBlockedBySweptPaths = (throats, extraCorridors, cx, cz, cY, sY, x0, x1, z0, z1) => isStallBlockedBySweptPaths(throats, extraCorridors, cx, cz, cY, sY, (x0 + x1) * 0.5, Math.abs(x1 - x0), z0, z1);
export function collectLotApronCorridors(plans, out, lotId = '') {
  for (let i = 0; plans && i < plans.length; i++) {
    const th = plans[i];
    out.push({ x0: th.s0x, z0: th.s0z, x1: th.endCx, z1: th.endCz, halfW: (th.apronHalfW || 2.6) + 0.55, isApron: true, apronHalfW: th.apronHalfW, lotId });
    out.push({ ...buildApronSweptCorridor(th, APRON_INWARD_SWEEP, APRON_SWEEP_PAD), isApron: true, isSwept: true, apronHalfW: th.apronHalfW, lotId });
  }
}
export function computeLotEdgeJoin(cx, cz, cY, sY, w, d, sideKey, lx, lz, ox, oz, ux, uz, nx, nz, apronHalfW) {
  const hw = w * 0.5, hd = d * 0.5, isZSide = sideKey === 1 || sideKey === -1;
  const sideHalf = isZSide ? hw : hd, lim = Math.max(0.1, sideHalf - (sideHalf < 5.2 ? 0.15 : 0.5));
  const owx = ox * cY + oz * sY, owz = -ox * sY + oz * cY, uDotOut = Math.max(0.28, ux * owx + uz * owz);
  const uLocX = ux * cY - uz * sY, uLocZ = ux * sY + uz * cY, nLocX = nx * cY - nz * sY, nLocZ = nx * sY + nz * cY;
  const intersectRaw = sign => {
    const rOx = lx + sign * nLocX * apronHalfW, rOz = lz + sign * nLocZ * apronHalfW;
    return isZSide ? rOx + ((lz - rOz) / (oz * uDotOut)) * uLocX : rOz + ((lx - rOx) / (ox * uDotOut)) * uLocZ;
  };
  const ptAt = (s, inset) => (isZSide ? toW(cx, cz, cY, sY, s, oz * (hd - inset)) : toW(cx, cz, cY, sY, ox * (hw - inset), s));
  const rawTL = intersectRaw(-1), rawTR = intersectRaw(1), lotJoinTL = clamp(rawTL, -lim, lim), lotJoinTR = clamp(rawTR, -lim, lim);
  return {
    lotJoinTL, lotJoinTR, sideHalf, cornerClear: sideHalf - Math.max(Math.abs(rawTL), Math.abs(rawTR)),
    edgeTMin: Math.min(lotJoinTL, lotJoinTR), edgeTMax: Math.max(lotJoinTL, lotJoinTR),
    lotJoinL: ptAt(lotJoinTL, 0), lotJoinR: ptAt(lotJoinTR, 0), lotTuckL: ptAt(lotJoinTL, 0.50), lotTuckR: ptAt(lotJoinTR, 0.50), lotEdgeOut: [owx, owz]
  };
}
export function isApronGeometryAcceptable(join, ux, uz, owx, owz, rnx, rnz, strict) {
  const lotCos = ux * owx + uz * owz, roadCos = -(ux * rnx + uz * rnz), edgeAlign = -(owx * rnx + owz * rnz);
  if (lotCos < (strict ? 0.70 : 0.62) || roadCos < (strict ? 0.70 : 0.62) || edgeAlign < (strict ? 0.48 : 0.32)) return false;
  if (!join || join.sideHalf < 5.2) return true;
  return join.cornerClear >= (join.sideHalf >= 6.5 ? (strict ? 2.2 : 1.4) : (strict ? 0.85 : 0.35));
}
export function emitCurbCornerFillet(buckets, cornerPt, yBase, curbH, lotIn, aprIn) {
  const mx = lotIn[0] + aprIn[0], mz = lotIn[1] + aprIn[1], mLen = Math.hypot(mx, mz);
  if (mLen < 0.05 || curbH <= 0.02) return;
  const w = 0.28, yTop = yBase + curbH, yBot = yBase - 0.04, pO = [cornerPt[0], yTop, cornerPt[2]];
  const p1 = [cornerPt[0] + lotIn[0] * w, yTop, cornerPt[2] + lotIn[1] * w], pM = [cornerPt[0] + (mx / mLen) * w, yTop, cornerPt[2] + (mz / mLen) * w], p2 = [cornerPt[0] + aprIn[0] * w, yTop, cornerPt[2] + aprIn[1] * w];
  const cy = (p1[2] - pO[2]) * (p2[0] - pO[0]) - (p1[0] - pO[0]) * (p2[2] - pO[2]), a = cy >= 0 ? p1 : p2, b = cy >= 0 ? p2 : p1;
  pushQuad(buckets.concrete, pO, a, pM, b, 0.72, 0.71, 0.68, 0.35, false);
  pushQuad(buckets.concrete, a, [a[0], yBot, a[2]], [pM[0], yBot, pM[2]], pM, 0.63, 0.62, 0.60, 0.4, true);
  pushQuad(buckets.concrete, pM, [pM[0], yBot, pM[2]], [b[0], yBot, b[2]], b, 0.63, 0.62, 0.60, 0.4, true);
}
export function filterSegsWithRoadDeck(segs, roadSampler) {
  if (!roadSampler?.hasDeckMesh || !segs || segs.length < 5) return segs;
  const out = [];
  for (let i = 0; i + 4 < segs.length; i += 5) {
    const ax = segs[i], az = segs[i + 1], bx = segs[i + 2], bz = segs[i + 3], hw = segs[i + 4];
    if (roadSampler.hasDeckNear((ax + bx) * 0.5, (az + bz) * 0.5, Math.max(2.6, hw + 0.9))) out.push(ax, az, bx, bz, hw);
  }
  return out;
}
export function isPointInAnyBound(bounds, wx, wz, pad = 0.5, skipLotId = '') {
  for (let i = 0; bounds && i < bounds.length; i++) {
    const b = bounds[i];
    if (!b || (skipLotId && b.lotId === skipLotId)) continue;
    const c = Math.cos(b.yaw), s = Math.sin(b.yaw), dx = wx - b.cx, dz = wz - b.cz;
    if (Math.abs(dx * c - dz * s) <= b.halfW + pad && Math.abs(dx * s + dz * c) <= b.halfD + pad) return true;
  }
  return false;
}

export function emitTaperedCurbSegment(buckets, a, c, hA, hC, capA = false, capC = false) {
  const tx = c[0] - a[0], tz = c[2] - a[2], len = Math.hypot(tx, tz);
  if (len < 0.03) return;
  const inv = 0.28 / len, ix = tz * inv, iz = -tx * inv;
  const oA = [a[0], a[1] + hA, a[2]], oC = [c[0], c[1] + hC, c[2]];
  const iA = [a[0] + ix, a[1] + hA, a[2] + iz], iC = [c[0] + ix, c[1] + hC, c[2] + iz];
  const dropA = hA <= 0.015 ? 0.03 : 0.12, dropC = hC <= 0.015 ? 0.03 : 0.12;
  pushQuad(buckets.concrete, oA, oC, iC, iA, 0.72, 0.71, 0.68, 0.35, false);
  pushQuad(buckets.concrete, oA, [oA[0], a[1] - dropA, oA[2]], [oC[0], c[1] - dropC, oC[2]], oC, 0.60, 0.59, 0.57, 0.4, true);
  pushQuad(buckets.concrete, iC, [iC[0], c[1] - 0.04, iC[2]], [iA[0], a[1] - 0.04, iA[2]], iA, 0.63, 0.62, 0.60, 0.4, true);
  if (capA && hA > 0.025) pushQuad(buckets.concrete, iA, [iA[0], a[1] - dropA, iA[2]], [oA[0], a[1] - dropA, oA[2]], oA, 0.62, 0.61, 0.59, 0.4, true);
  if (capC && hC > 0.025) pushQuad(buckets.concrete, oC, [oC[0], c[1] - dropC, oC[2]], [iC[0], c[1] - dropC, iC[2]], iC, 0.62, 0.61, 0.59, 0.4, true);
}

export function emitApronJoinFillets(buckets, prev, cur, lotEdgeOut, joinL, joinR, isBlocked) {
  const lotIn = [-lotEdgeOut[0], -lotEdgeOut[1]];
  const rdx = cur.pR[0] - prev.pR[0], rdz = cur.pR[2] - prev.pR[2], rLen = Math.hypot(rdx, rdz);
  if (joinR && rLen > 0.04 && !isBlocked(prev.pR[0], prev.pR[2])) emitCurbCornerFillet(buckets, prev.pR, prev.pR[1] - 0.012, 0.11, lotIn, [rdz / rLen, -rdx / rLen]);
  const ldx = prev.pL[0] - cur.pL[0], ldz = prev.pL[2] - cur.pL[2], lLen = Math.hypot(ldx, ldz);
  if (joinL && lLen > 0.04 && !isBlocked(prev.pL[0], prev.pL[2])) emitCurbCornerFillet(buckets, prev.pL, prev.pL[1] - 0.012, 0.11, lotIn, [ldz / lLen, -ldx / lLen]);
}

function isJoinedCurbEnd(throats, sideKey, sVal) {
  for (let i = 0; throats && i < throats.length; i++) {
    const th = throats[i];
    if (!th || th.sideKey !== sideKey) continue;
    if (th.joinCurbL && Number.isFinite(th.lotJoinTL) && Math.abs(sVal - th.lotJoinTL) < 0.08) return true;
    if (th.joinCurbR && Number.isFinite(th.lotJoinTR) && Math.abs(sVal - th.lotJoinTR) < 0.08) return true;
  }
  return false;
}

export function emitClippedPerimeterSide(buckets, pts, sideKey, s0, s1, withCurbs, throats, extraCorridors, clipFn, lotId = '', unionCtx = null) {
  const clipped = clipFn(throats, sideKey, s0, s1, pts[0], pts[4], extraCorridors, lotId, unionCtx);
  const spans = Array.isArray(clipped) ? clipped : (clipped?.spans || []);
  const breakMarks = Array.isArray(clipped) ? [] : (clipped?.breakMarks || []);
  const lo = Math.min(s0, s1), hi = Math.max(s0, s1), fullSpan = Math.max(1e-4, hi - lo), dir = s1 >= s0 ? 1 : -1;
  const isBreakEnd = sVal => breakMarks.some(m => Math.abs(m - sVal) < 0.14);
  const sampleP = s => {
    const u = clamp((s - s0) / (s1 - s0), 0, 1) * 4, idx = Math.min(3, Math.floor(u)), t = u - idx;
    const p0 = pts[idx], p1 = pts[idx + 1];
    return [p0[0] + (p1[0] - p0[0]) * t, p0[1] + (p1[1] - p0[1]) * t, p0[2] + (p1[2] - p0[2]) * t];
  };
  for (let k = 0; k < spans.length; k++) {
    const [sa, sb] = spans[k];
    const joinA = withCurbs && isJoinedCurbEnd(throats, sideKey, sa), joinC = withCurbs && isJoinedCurbEnd(throats, sideKey, sb);
    const brkA = isBreakEnd(sa), brkC = isBreakEnd(sb);
    const dropA = !joinA && sa > lo + 0.05, dropC = !joinC && sb < hi - 0.05;
    const minKeep = (joinA || joinC) ? 0.18 : ((dropA && dropC) ? 0.85 : 0.65);
    const skipCurb = !withCurbs || ((dropA || dropC || joinA || joinC) && (sb - sa) < minKeep);
    const rampA = brkA ? 0.36 : 0.85, rampC = brkC ? 0.36 : 0.85;
    const cuts = [sa, sb];
    if (!skipCurb && dropA && sa + rampA < sb - 0.04) cuts.push(sa + rampA);
    if (!skipCurb && dropC && sb - rampC > sa + 0.04) cuts.push(sb - rampC);
    for (let g = 1; g < 4; g++) { const gs = lo + fullSpan * (g / 4); if (gs > sa + 0.04 && gs < sb - 0.04) cuts.push(gs); }
    cuts.sort((x, y) => dir * (x - y));
    const hAt = s => 0.014 + 0.096 * Math.min(dropA ? clamp((s - sa) / rampA, 0, 1) : 1, dropC ? clamp((sb - s) / rampC, 0, 1) : 1);
    for (let j = 1; j < cuts.length; j++) {
      if (Math.abs(cuts[j] - cuts[j - 1]) < 0.03) continue;
      const pA = sampleP(cuts[j - 1]), pC = sampleP(cuts[j]), rs = unionCtx?.roadSampler, onSw = (x, z) => rs && (Number.isFinite(rs.sampleSidewalkY?.(x, z)) || Number.isFinite(rs.sampleDeckY?.(x, z)));
      pushQuad(buckets.retaining, pA, [pA[0], pA[1] - 1.15, pA[2]], [pC[0], pC[1] - 1.15, pC[2]], pC, 0.27, 0.28, 0.30, 0.45, true);
      if (!skipCurb && !onSw(pA[0], pA[2]) && !onSw(pC[0], pC[2]) && !onSw((pA[0] + pC[0]) * 0.5, (pA[2] + pC[2]) * 0.5)) emitTaperedCurbSegment(buckets, pA, pC, hAt(cuts[j - 1]), hAt(cuts[j]), false, false);
    }
  }
}

function findAlignedRoadSeg(nearSegs, px, pz, rtx, rtz, maxDist) {
  let best = null, bestD2 = maxDist * maxDist;
  for (let i = 0; nearSegs && i + 4 < nearSegs.length; i += 5) {
    const ax = nearSegs[i], az = nearSegs[i + 1], bx = nearSegs[i + 2], bz = nearSegs[i + 3], hw = nearSegs[i + 4];
    const dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
    if (l2 < 1e-4 || Math.abs((dx * rtx + dz * rtz) / Math.sqrt(l2)) < 0.65) continue;
    const t = clamp(((px - ax) * dx + (pz - az) * dz) / l2, 0, 1);
    const qx = ax + dx * t, qz = az + dz * t, d2 = (px - qx) ** 2 + (pz - qz) ** 2;
    if (d2 < bestD2) { bestD2 = d2; best = { ax, az, bx, bz, hw, x: qx, z: qz, dist: Math.sqrt(d2) }; }
  }
  return best;
}

export function projectRoadEdgeFull(basePt, nearSegs, rnx, rnz, rtx, rtz, perpOff, roadSampler) {
  let r = nearestRoad(nearSegs, basePt[0], basePt[1], 14);
  if (!r) return { x: basePt[0], z: basePt[1], rx: basePt[0], rz: basePt[1], lnx: rnx, lnz: rnz, ltx: rtx, ltz: rtz, carHw: 3.5 };
  let rdx = r.bx - r.ax, rdz = r.bz - r.az, rLen = Math.max(1e-4, Math.hypot(rdx, rdz));
  let ltx = rdx / rLen, ltz = rdz / rLen;
  if (Math.abs(ltx * rtx + ltz * rtz) < 0.68) {
    const aligned = findAlignedRoadSeg(nearSegs, basePt[0], basePt[1], rtx, rtz, 14);
    if (!aligned) {
      let lnxU = -ltz, lnzU = ltx;
      if ((basePt[0] - r.x) * lnxU + (basePt[1] - r.z) * lnzU < 0) { lnxU = -lnxU; lnzU = -lnzU; }
      const baseHw = Math.max(2.4, r.hw);
      const carHw = roadSampler?.findEdgeOffset ? roadSampler.findEdgeOffset(r.x, r.z, lnxU, lnzU, ltx, ltz, baseHw) : baseHw;
      const minD = carHw + Math.max(0, perpOff);
      if (r.dist >= minD || r.dist < 1e-4) return { x: basePt[0], z: basePt[1], rx: r.x, rz: r.z, lnx: lnxU, lnz: lnzU, ltx: rtx, ltz: rtz, carHw };
      const sc = minD / r.dist;
      return { x: r.x + (basePt[0] - r.x) * sc, z: r.z + (basePt[1] - r.z) * sc, rx: r.x, rz: r.z, lnx: lnxU, lnz: lnzU, ltx: rtx, ltz: rtz, carHw };
    }
    r = aligned; rdx = r.bx - r.ax; rdz = r.bz - r.az; rLen = Math.max(1e-4, Math.hypot(rdx, rdz));
    ltx = rdx / rLen; ltz = rdz / rLen;
  }
  if (ltx * rtx + ltz * rtz < 0) { ltx = -ltx; ltz = -ltz; }
  let lnx = -ltz, lnz = ltx;
  if (lnx * rnx + lnz * rnz < 0) { lnx = -lnx; lnz = -lnz; }
  const baseHw = Math.max(2.4, r.hw);
  const carHw = roadSampler?.findEdgeOffset ? roadSampler.findEdgeOffset(r.x, r.z, lnx, lnz, ltx, ltz, baseHw) : baseHw;
  return { x: r.x + lnx * (carHw + perpOff), z: r.z + lnz * (carHw + perpOff), rx: r.x, rz: r.z, lnx, lnz, ltx, ltz, carHw };
}

export function detectCurvedMouth(curbCx, curbCz, rnx, rnz, rtx, rtz, probeHw, nearSegs, roadSampler) {
  const pL = projectRoadEdgeFull([curbCx - rtx * probeHw, curbCz - rtz * probeHw], nearSegs, rnx, rnz, rtx, rtz, 0, roadSampler);
  const pC = projectRoadEdgeFull([curbCx, curbCz], nearSegs, rnx, rnz, rtx, rtz, 0, roadSampler);
  const pR = projectRoadEdgeFull([curbCx + rtx * probeHw, curbCz + rtz * probeHw], nearSegs, rnx, rnz, rtx, rtz, 0, roadSampler);
  const bow = Math.max(Math.abs((pL.x - pC.x) * rnx + (pL.z - pC.z) * rnz), Math.abs((pR.x - pC.x) * rnx + (pR.z - pC.z) * rnz));
  return (1 - (pL.ltx * pR.ltx + pL.ltz * pR.ltz)) > 0.0018 || bow > 0.055;
}
