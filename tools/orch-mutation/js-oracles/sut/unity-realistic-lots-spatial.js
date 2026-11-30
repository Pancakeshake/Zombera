/* unity-realistic-lots-spatial.js - Spatial-grid accelerated road-segment and
   building hit/nearest queries for fast lot streaming rebuilds. */

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
const SEG_CELL = 24;
const segCellKey = (gx, gz) => ((gx + 32768) * 65536) + (gz + 32768);

function getSegGrid(near) {
  if (near._grid && near._gridLen === near.length) return near._grid;
  const map = new Map();
  let maxHw = 4;
  for (let i = 0; i + 4 < near.length; i += 5) {
    const ax = near[i], az = near[i + 1], bx = near[i + 2], bz = near[i + 3], hw = near[i + 4];
    if (hw > maxHw) maxHw = hw;
    const x0 = Math.floor(Math.min(ax, bx) / SEG_CELL), x1 = Math.floor(Math.max(ax, bx) / SEG_CELL);
    const z0 = Math.floor(Math.min(az, bz) / SEG_CELL), z1 = Math.floor(Math.max(az, bz) / SEG_CELL);
    for (let gx = x0; gx <= x1; gx++) for (let gz = z0; gz <= z1; gz++) {
      const k = segCellKey(gx, gz);
      let a = map.get(k);
      if (!a) { a = []; map.set(k, a); }
      a.push(i);
    }
  }
  const grid = { map, maxHw };
  near._grid = grid;
  near._gridLen = near.length;
  return grid;
}

function testSegHit(near, i, x, z, extraPad) {
  const ax = near[i], az = near[i + 1], dx = near[i + 2] - ax, dz = near[i + 3] - az, lenSq = dx * dx + dz * dz;
  const t = lenSq > 1e-4 ? clamp(((x - ax) * dx + (z - az) * dz) / lenSq, 0, 1) : 0;
  const pad = near[i + 4] + extraPad;
  return (ax + dx * t - x) ** 2 + (az + dz * t - z) ** 2 < pad * pad;
}

export function pointHitsRoad(near, x, z, extraPad) {
  if (!near || near.length < 5) return false;
  if (near.length > 200) {
    const { map, maxHw } = getSegGrid(near), reach = maxHw + extraPad;
    const x0 = Math.floor((x - reach) / SEG_CELL), x1 = Math.floor((x + reach) / SEG_CELL);
    const z0 = Math.floor((z - reach) / SEG_CELL), z1 = Math.floor((z + reach) / SEG_CELL);
    for (let gx = x0; gx <= x1; gx++) for (let gz = z0; gz <= z1; gz++) {
      const arr = map.get(segCellKey(gx, gz));
      if (!arr) continue;
      for (let j = 0; j < arr.length; j++) if (testSegHit(near, arr[j], x, z, extraPad)) return true;
    }
    return false;
  }
  for (let i = 0; i + 4 < near.length; i += 5) if (testSegHit(near, i, x, z, extraPad)) return true;
  return false;
}

function checkSegNearest(near, i, x, z, state) {
  const ax = near[i], az = near[i + 1], dx = near[i + 2] - ax, dz = near[i + 3] - az, lenSq = dx * dx + dz * dz;
  const t = lenSq > 1e-4 ? clamp(((x - ax) * dx + (z - az) * dz) / lenSq, 0, 1) : 0;
  const rx = ax + dx * t, rz = az + dz * t, dSq = (rx - x) ** 2 + (rz - z) ** 2;
  if (dSq < state.bestSq) {
    state.bestSq = dSq;
    state.best = { x: rx, z: rz, hw: near[i + 4], dist: Math.sqrt(dSq), ax, az, bx: near[i + 2], bz: near[i + 3] };
  }
}

export function nearestRoad(near, x, z, maxDist) {
  if (!near || near.length < 5) return null;
  const state = { bestSq: maxDist * maxDist, best: null };
  if (near.length > 200) {
    const { map } = getSegGrid(near), cx = Math.floor(x / SEG_CELL), cz = Math.floor(z / SEG_CELL);
    const maxR = Math.ceil(maxDist / SEG_CELL);
    const edgeMin = Math.min(x - cx * SEG_CELL, (cx + 1) * SEG_CELL - x, z - cz * SEG_CELL, (cz + 1) * SEG_CELL - z);
    const scanCell = (gx, gz) => {
      const arr = map.get(segCellKey(gx, gz));
      if (arr) for (let j = 0; j < arr.length; j++) checkSegNearest(near, arr[j], x, z, state);
    };
    for (let r = 0; r <= maxR; r++) {
      if (r === 1 && state.bestSq <= edgeMin * edgeMin) break;
      if (r >= 2 && state.bestSq <= ((r - 1) * SEG_CELL) ** 2) break;
      if (r === 0) { scanCell(cx, cz); continue; }
      for (let gx = cx - r; gx <= cx + r; gx++) { scanCell(gx, cz - r); scanCell(gx, cz + r); }
      for (let gz = cz - r + 1; gz <= cz + r - 1; gz++) { scanCell(cx - r, gz); scanCell(cx + r, gz); }
    }
    return state.best;
  }
  for (let i = 0; i + 4 < near.length; i += 5) checkSegNearest(near, i, x, z, state);
  return state.best;
}

export function pointHitsBuilding(b, wx, wz, pad = 0.5) {
  const dx = wx - b.x, dz = wz - b.z;
  const lim = (b._r ?? (b._r = Math.hypot(b.w, b.d) * 0.5)) + pad;
  if (dx > lim || dx < -lim || dz > lim || dz < -lim) return false;
  const c = b._c ?? (b._c = Math.cos(b.yaw)), s = b._s ?? (b._s = Math.sin(b.yaw));
  const lx = dx * c - dz * s, lz = dx * s + dz * c;
  return Math.abs(lx) < b.w * 0.5 + pad && Math.abs(lz) < b.d * 0.5 + pad;
}

export function hitsAnyBuilding(buildings, skipIdx, wx, wz, pad = 0.5) {
  for (let i = 0; i < buildings.length; i++) if (i !== skipIdx && pointHitsBuilding(buildings[i], wx, wz, pad)) return true;
  return false;
}
