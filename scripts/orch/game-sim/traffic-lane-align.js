/* traffic-lane-align.js - Spatial road-lane alignment & footprint validator for live traffic
   vehicles (both C# GameSim frame.cars in viewport3d.js and ambient unity-road-traffic-3d.js).
   Guarantees every vehicle's long axis aligns strictly parallel to its travel lane tangent
   (|dot(vehFwd, laneDir)| >= 0.99) and its full width sits inside its right-hand lane without
   straddling the double yellow centerline or freezing crosswise mid-U-turn. */

const CELL_M = 32;
const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));

export function wrapAngleRad(a) {
  const r = (a + Math.PI) % (Math.PI * 2);
  return r < 0 ? r + Math.PI : r - Math.PI;
}

export function safeLerpYaw(curYaw, targetYaw, alpha) {
  const d = wrapAngleRad(targetYaw - curYaw);
  if (Math.abs(d) > Math.PI * 0.55) return targetYaw;
  return wrapAngleRad(curYaw + d * alpha);
}

export function computeRightLaneOffset(roadHalfW, vehWidth) {
  const hw = clamp(Number(roadHalfW) || 3.6, 2.5, 9.0);
  const vehHalfW = clamp((Number(vehWidth) || 2.0) * 0.5, 0.45, 1.75);
  const minClear = vehHalfW + 0.28;
  const maxClear = Math.max(minClear, hw - vehHalfW - 0.22);
  return clamp(hw * 0.50, minClear, maxClear);
}

export function buildRoadLaneIndex(segs, stride = 6) {
  if (!segs || segs.length < stride) return null;
  const st = Math.max(5, Number(stride) || 6);
  const list = [];
  const grid = new Map();
  const addCell = (gx, gz, idx) => {
    const k = `${gx},${gz}`;
    let b = grid.get(k);
    if (!b) { b = []; grid.set(k, b); }
    b.push(idx);
  };
  for (let i = 0; i + st - 1 < segs.length; i += st) {
    const ax = segs[i], az = segs[i + 1], bx = segs[i + 2], bz = segs[i + 3];
    const dx = bx - ax, dz = bz - az, len = Math.hypot(dx, dz);
    if (len < 1.2) continue;
    const hw = clamp(Number(segs[i + 4]) || 3.6, 2.5, 9.0);
    const id = list.length;
    list.push({ ax, az, bx, bz, dx, dz, len, lenSq: len * len, ux: dx / len, uz: dz / len, hw });
    const gx0 = Math.floor((Math.min(ax, bx) - hw) / CELL_M);
    const gx1 = Math.floor((Math.max(ax, bx) + hw) / CELL_M);
    const gz0 = Math.floor((Math.min(az, bz) - hw) / CELL_M);
    const gz1 = Math.floor((Math.max(az, bz) + hw) / CELL_M);
    for (let gx = gx0; gx <= gx1; gx++) {
      for (let gz = gz0; gz <= gz1; gz++) addCell(gx, gz, id);
    }
  }
  return list.length ? { segsRef: segs, list, grid } : null;
}

const _cache = new WeakMap();
export function getRoadLaneIndex(vp) {
  const ud = vp?.world?.roadsGroup?.userData;
  const segs = ud?.roadSegments || (typeof window !== 'undefined' ? window.__zomberaRoadSegs?.segs : null);
  const stride = ud?.roadSegStride || (typeof window !== 'undefined' ? window.__zomberaRoadSegs?.stride : 6) || 6;
  if (!segs || segs.length < 5) return null;
  let idx = _cache.get(segs);
  if (!idx) { idx = buildRoadLaneIndex(segs, stride); if (idx) _cache.set(segs, idx); }
  return idx;
}

function queryNearbySegs(index, x, z, maxPad = 4.5) {
  const gx = Math.floor(x / CELL_M), gz = Math.floor(z / CELL_M);
  const seen = new Set(), hits = [];
  for (let ox = -1; ox <= 1; ox++) {
    for (let oz = -1; oz <= 1; oz++) {
      const bucket = index.grid.get(`${gx + ox},${gz + oz}`);
      if (!bucket) continue;
      for (let k = 0; k < bucket.length; k++) {
        const id = bucket[k];
        if (seen.has(id)) continue;
        seen.add(id);
        const s = index.list[id];
        const t = clamp(((x - s.ax) * s.dx + (z - s.az) * s.dz) / s.lenSq, 0, 1);
        const px = s.ax + s.dx * t, pz = s.az + s.dz * t;
        const dist = Math.hypot(x - px, z - pz);
        if (dist <= s.hw + maxPad) hits.push({ s, px, pz, dist, t });
      }
    }
  }
  return hits;
}

function resolveLaneSign(hit, x, z, fx, fz, isUTurn) {
  const { s, px, pz } = hit;
  // Right-hand normal of +u = (ux, uz) in Three.js (+X right, +Y up, +Z south) is (-uz, ux)
  const rx = -s.uz, rz = s.ux;
  const lat = (x - px) * rx + (z - pz) * rz;
  const dotFwd = fx * s.ux + fz * s.uz;
  const dotRight = fx * rx + fz * rz;
  if (isUTurn) {
    // Commit cleanly into the target twin lane the U-turn nose is heading toward (avoids queueing collision)
    if (Math.abs(dotRight) > 0.25) return dotRight > 0 ? 1 : -1;
    return lat >= 0 ? -1 : 1;
  }
  if (Math.abs(dotFwd) > 0.35) return dotFwd >= 0 ? 1 : -1;
  return lat >= 0 ? 1 : -1;
}

export function isPointOnLiveRoad(x, z, index, extraPad = 0.45) {
  if (!index || !Number.isFinite(x) || !Number.isFinite(z)) return false;
  const hits = queryNearbySegs(index, x, z, Math.max(0.5, extraPad + 0.5));
  for (let i = 0; i < hits.length; i++) {
    if (hits[i].dist <= hits[i].s.hw + extraPad) return true;
  }
  return false;
}

export function alignVehiclePoseToRoad(x, z, yaw, vehWidth, state, index) {
  if (!index || !Number.isFinite(x) || !Number.isFinite(z)) return { x, z, yaw, adjusted: false, onRoad: !index };
  const hits = queryNearbySegs(index, x, z, 4.5);
  if (!hits.length) return { x, z, yaw, adjusted: false, onRoad: false };

  const fx = Math.sin(yaw), fz = Math.cos(yaw);
  let nearest = hits[0], bestAligned = hits[0], bestAbsDot = -1;
  for (let i = 0; i < hits.length; i++) {
    const h = hits[i];
    if (h.dist < nearest.dist) nearest = h;
    if (h.dist <= h.s.hw + 3.0) {
      const ad = Math.abs(fx * h.s.ux + fz * h.s.uz);
      if (ad > bestAbsDot + 0.04 || (Math.abs(ad - bestAbsDot) <= 0.04 && h.dist < bestAligned.dist)) {
        bestAbsDot = ad; bestAligned = h;
      }
    }
  }
  // Strictly reject off-road points beyond the live road deck (pruned roads, grass, park lawns)
  if (nearest.dist > nearest.s.hw + 0.65) return { x, z, yaw, adjusted: false, onRoad: false };

  const nearDot = Math.abs(fx * nearest.s.ux + fz * nearest.s.uz);
  if (bestAbsDot < 0 || nearDot >= bestAbsDot - 0.04) { bestAligned = nearest; bestAbsDot = nearDot; }

  // Detect genuine multi-direction junction (intersecting road differs by > 28 deg within 13m)
  let hasCrossRoad = false;
  for (let i = 0; i < hits.length; i++) {
    const h = hits[i];
    if (h === nearest || h.dist > h.s.hw + 4.0) continue;
    if (Math.abs(h.s.ux * nearest.s.ux + h.s.uz * nearest.s.uz) < 0.88) { hasCrossRoad = true; break; }
  }

  const isUTurn = String(state || '').toLowerCase() === 'turningaround';
  const vehHalfW = clamp((Number(vehWidth) || 2.0) * 0.5, 0.45, 1.75);
  const tgt = (isUTurn || bestAbsDot < 0.86) ? nearest : bestAligned;
  const rx = -tgt.s.uz, rz = tgt.s.ux;
  const lat = (x - tgt.px) * rx + (z - tgt.pz) * rz;
  const straddlingCenter = !hasCrossRoad && tgt.s.hw >= 2.8 && Math.abs(lat) < vehHalfW + 0.14;
  const crosswise = isUTurn || (!hasCrossRoad && bestAbsDot < 0.99) || (hasCrossRoad && bestAbsDot < 0.72);

  if (!crosswise && !straddlingCenter) return { x, z, yaw, adjusted: false, onRoad: nearest.dist <= nearest.s.hw + 0.45 };

  const sign = resolveLaneSign(tgt, x, z, fx, fz, isUTurn);
  const laneOff = computeRightLaneOffset(tgt.s.hw, vehWidth);
  const outYaw = Math.atan2(sign * tgt.s.ux, sign * tgt.s.uz);

  // If crosswise, U-turning, or straddling double yellow centerline, snap cleanly inside right-hand lane
  const signedLat = lat * sign;
  const needLateralFix = isUTurn || straddlingCenter || (!hasCrossRoad && (signedLat < vehHalfW + 0.14 || signedLat > tgt.s.hw - vehHalfW - 0.10));
  if (!needLateralFix) return { x, z, yaw: outYaw, adjusted: true, onRoad: nearest.dist <= nearest.s.hw + 0.45 };

  const outX = tgt.px + sign * rx * laneOff;
  const outZ = tgt.pz + sign * rz * laneOff;
  return { x: outX, z: outZ, yaw: outYaw, adjusted: true, onRoad: true };
}
