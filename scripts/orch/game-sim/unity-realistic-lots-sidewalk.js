/* unity-realistic-lots-sidewalk.js - Exact roadside sidewalk top-surface lookup
   along road normals and pedestrian approach rays so walkways, crosswalks, and
   commercial pedestrian strips join flat concrete sidewalks flush at top elevation. */
import { clamp, nearestRoad, hitsAnyBuilding } from './unity-realistic-lots-details.js';

const RAIL_CELL = 4;
const railCellKey = (gx, gz) => ((gx + 32768) * 65536) + (gz + 32768);

function hasRailPointNear(railGrid, wx, wz, radius = 1.95) {
  if (!railGrid?.size) return false;
  const gx = Math.floor(wx / RAIL_CELL), gz = Math.floor(wz / RAIL_CELL);
  const rc = Math.max(1, Math.ceil(radius / RAIL_CELL)), r2 = radius * radius;
  for (let dx = -rc; dx <= rc; dx++) for (let dz = -rc; dz <= rc; dz++) {
    const arr = railGrid.get(railCellKey(gx + dx, gz + dz));
    if (!arr) continue;
    for (let i = 0; i + 8 < arr.length; i += 9) {
      const mx = (arr[i] + arr[i + 3] + arr[i + 6]) / 3, mz = (arr[i + 2] + arr[i + 5] + arr[i + 8]) / 3;
      if ((mx - wx) ** 2 + (mz - wz) ** 2 <= r2) return true;
      if ((arr[i] - wx) ** 2 + (arr[i + 2] - wz) ** 2 <= r2 || (arr[i + 3] - wx) ** 2 + (arr[i + 5] - wz) ** 2 <= r2 || (arr[i + 6] - wx) ** 2 + (arr[i + 8] - wz) ** 2 <= r2) return true;
    }
  }
  return false;
}

export function isSidewalkPointGuarded(roadSampler, pt, approachPt = null, radius = 1.95) {
  const railGrid = roadSampler?.railGrid;
  if (!railGrid?.size || !pt) return false;
  if (hasRailPointNear(railGrid, pt[0], pt[1], radius)) return true;
  if (approachPt) {
    const dx = approachPt[0] - pt[0], dz = approachPt[1] - pt[1], len = Math.hypot(dx, dz);
    if (len > 0.35) {
      for (const back of [0.85, 1.65]) {
        const b = Math.min(back, len * 0.65);
        if (hasRailPointNear(railGrid, pt[0] + (dx / len) * b, pt[1] + (dz / len) * b, radius * 0.88)) return true;
      }
    }
  }
  return false;
}

function isSegClearOfBuildings(a, b, buildings, selfIdx) {
  if (!Array.isArray(buildings) || !buildings.length) return true;
  const steps = Math.max(2, Math.ceil(Math.hypot(b[0] - a[0], b[1] - a[1]) / 1.8));
  for (let s = 1; s < steps; s++) {
    const f = s / steps;
    if (hitsAnyBuilding(buildings, selfIdx, a[0] + (b[0] - a[0]) * f, a[1] + (b[1] - a[1]) * f, 0.55)) return false;
  }
  return true;
}

function pickFlatSidewalkPlateau(samples) {
  if (!samples.length) return null;
  let maxY = -Infinity;
  for (let i = 0; i < samples.length; i++) if (samples[i].y > maxY) maxY = samples[i].y;
  let best = null, cur = null;
  for (let i = 0; i < samples.length; i++) {
    const s = samples[i];
    const onTop = s.y >= maxY - 0.25 && (!cur || Math.abs(s.y - cur.lastY) <= 0.14);
    if (onTop) {
      if (!cur) cur = { tIn: s.t, tOut: s.t, sumY: s.y, n: 1, lastY: s.y, maxY: s.y };
      else { cur.tOut = s.t; cur.sumY += s.y; cur.n++; cur.lastY = s.y; if (s.y > cur.maxY) cur.maxY = s.y; }
    } else if (cur) {
      if (!best || cur.n > best.n) best = cur;
      cur = null;
    }
  }
  if (cur && (!best || cur.n > best.n)) best = cur;
  return best;
}

export function findSegSidewalkTop(ax, az, bx, bz, hw, t, refPt, roadSampler) {
  const dx = bx - ax, dz = bz - az, rLen = Math.max(1e-4, Math.hypot(dx, dz));
  const rtx = dx / rLen, rtz = dz / rLen;
  const rx = ax + dx * t, rz = az + dz * t;
  let rnx = -rtz, rnz = rtx;
  if ((refPt[0] - rx) * rnx + (refPt[1] - rz) * rnz < 0) { rnx = -rnx; rnz = -rnz; }
  const baseHw = Math.max(2.4, hw);
  const carHw = roadSampler?.findEdgeOffset
    ? roadSampler.findEdgeOffset(rx, rz, rnx, rnz, rtx, rtz, baseHw)
    : baseHw;
  const hasVerge = roadSampler?.hasVergeAt
    ? roadSampler.hasVergeAt(rx, rz, rnx, rnz, carHw)
    : (carHw <= 3.35);

  if (roadSampler?.sampleSidewalkY) {
    const samples = [];
    const startD = carHw + (hasVerge ? 0.85 : 0.25);
    for (let d = startD; d <= carHw + 4.10; d += 0.14) {
      const y = roadSampler.sampleSidewalkY(rx + rnx * d, rz + rnz * d);
      if (Number.isFinite(y)) samples.push({ t: d, y });
    }
    const plat = pickFlatSidewalkPlateau(samples);
    if (plat && (plat.n >= 2 || plat.tOut >= plat.tIn + 0.10)) {
      const span = plat.tOut - plat.tIn;
      const dPick = clamp(plat.tIn + span * 0.48, plat.tIn + Math.min(0.32, span * 0.35), plat.tOut - Math.min(0.32, span * 0.35));
      const sx = rx + rnx * dPick, sz = rz + rnz * dPick;
      const swTopY = roadSampler.sampleSidewalkY(sx, sz);
      return {
        rnx, rnz, carHw, hasVerge,
        swPt: [sx, sz],
        swTopY: Number.isFinite(swTopY) ? swTopY : plat.maxY,
        onSidewalk: true,
        inwardDir: [-rnx, -rnz]
      };
    }
  }

  const walkOut = roadSampler?.findWalkOuterOffset
    ? roadSampler.findWalkOuterOffset(rx, rz, rnx, rnz, carHw, hasVerge)
    : (hasVerge ? 2.35 : 1.85);
  const swOff = carHw + clamp(walkOut - 0.55, hasVerge ? 1.35 : 0.85, 3.10);
  const sx = rx + rnx * swOff, sz = rz + rnz * swOff;
  const fallbackY = roadSampler?.surfaceBaryY ? roadSampler.surfaceBaryY(sx, sz) : NaN;
  return {
    rnx, rnz, carHw, hasVerge,
    swPt: [sx, sz],
    swTopY: fallbackY,
    onSidewalk: Number.isFinite(fallbackY),
    inwardDir: [-rnx, -rnz]
  };
}

export function findSidewalkTopAlongRay(originPt, dir, nearSegs, roadSampler, maxDist = 16.0) {
  if (roadSampler?.sampleSidewalkY) {
    const samples = [];
    for (let t = 0.25; t <= maxDist; t += 0.18) {
      const px = originPt[0] + dir[0] * t, pz = originPt[1] + dir[1] * t;
      const y = roadSampler.sampleSidewalkY(px, pz);
      if (Number.isFinite(y)) {
        samples.push({ t, y });
      } else if (samples.length && t - samples[samples.length - 1].t > 0.9) {
        break;
      }
    }
    const plat = pickFlatSidewalkPlateau(samples);
    if (plat && plat.n >= 2) {
      const span = Math.max(0, plat.tOut - plat.tIn);
      const tPick = plat.tIn + clamp(span * 0.48, Math.min(0.45, span), Math.max(0.45, span - 0.25));
      const sx = originPt[0] + dir[0] * tPick, sz = originPt[1] + dir[1] * tPick;
      const yPick = roadSampler.sampleSidewalkY(sx, sz);
      return {
        pt: [sx, sz],
        topY: Number.isFinite(yPick) ? yPick : plat.maxY,
        reach: tPick,
        gapToEdge: plat.tIn,
        onSidewalk: true
      };
    }
  }
  const rProbe = [originPt[0] + dir[0] * 4.5, originPt[1] + dir[1] * 4.5];
  const r = nearestRoad(nearSegs, originPt[0], originPt[1], maxDist + 4.0) || nearestRoad(nearSegs, rProbe[0], rProbe[1], maxDist);
  if (!r) return null;
  const rdx = r.bx - r.ax, rdz = r.bz - r.az, rLen = Math.max(1e-4, Math.hypot(rdx, rdz));
  const rtx = rdx / rLen, rtz = rdz / rLen;
  let rnx = -rtz, rnz = rtx;
  if ((originPt[0] - r.x) * rnx + (originPt[1] - r.z) * rnz < 0) { rnx = -rnx; rnz = -rnz; }
  const negDot = -(dir[0] * rnx + dir[1] * rnz);
  if (negDot < 0.35) return null;
  const baseHw = Math.max(2.4, r.hw);
  const carHw = roadSampler?.findEdgeOffset ? roadSampler.findEdgeOffset(r.x, r.z, rnx, rnz, rtx, rtz, baseHw) : baseHw;
  const hasVerge = roadSampler?.hasVergeAt ? roadSampler.hasVergeAt(r.x, r.z, rnx, rnz, carHw) : (carHw <= 3.35);
  const swCenter = carHw + (hasVerge ? 1.50 : 0.95);
  const perpNow = (originPt[0] - r.x) * rnx + (originPt[1] - r.z) * rnz;
  const reach = (perpNow - swCenter) / negDot;
  if (reach < 0.35 || reach > maxDist) return null;
  const sx = originPt[0] + dir[0] * reach, sz = originPt[1] + dir[1] * reach;
  const yPick = roadSampler?.sampleSidewalkY?.(sx, sz) ?? roadSampler?.surfaceBaryY?.(sx, sz) ?? NaN;
  return { pt: [sx, sz], topY: yPick, reach, gapToEdge: Math.max(0, reach - 0.65), onSidewalk: Number.isFinite(yPick) };
}

export function sampleSidewalkJoinY(roadSampler, pt, ty, fallbackLift = 0.12) {
  if (!pt) return 0;
  if (roadSampler?.sampleSidewalkY) {
    const y = roadSampler.sampleSidewalkY(pt[0], pt[1]);
    if (Number.isFinite(y)) return y + 0.022;
    for (const [ox, oz] of [[0.35, 0], [-0.35, 0], [0, 0.35], [0, -0.35]]) {
      const yn = roadSampler.sampleSidewalkY(pt[0] + ox, pt[1] + oz);
      if (Number.isFinite(yn)) return yn + 0.022;
    }
  }
  if (roadSampler?.surfaceBaryY) {
    const sb = roadSampler.surfaceBaryY(pt[0], pt[1]);
    if (Number.isFinite(sb)) return sb + 0.022;
  }
  return ty(pt[0], pt[1]) + fallbackLift;
}

export function findUnguardedSidewalkNear(originPt, dir, nearSegs, roadSampler, buildings, selfIdx, maxDist = 24.0) {
  const straight = findSidewalkTopAlongRay(originPt, dir, nearSegs, roadSampler, maxDist);
  const straightOnMeshSw = straight?.onSidewalk && (!roadSampler?.sampleSidewalkY || Number.isFinite(roadSampler.sampleSidewalkY(straight.pt[0], straight.pt[1])));
  if (straightOnMeshSw && straight.reach <= maxDist && isSegClearOfBuildings(originPt, straight.pt, buildings, selfIdx) && !isSidewalkPointGuarded(roadSampler, straight.pt, originPt, 1.95)) {
    return straight;
  }
  let best = null;
  for (let i = 0; nearSegs && i + 4 < nearSegs.length; i += 5) {
    const ax = nearSegs[i], az = nearSegs[i + 1], bx = nearSegs[i + 2], bz = nearSegs[i + 3], hw = nearSegs[i + 4];
    const dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz, segLen = Math.sqrt(l2);
    if (l2 < 1e-4 || Math.hypot((ax + bx) * 0.5 - originPt[0], (az + bz) * 0.5 - originPt[1]) > maxDist + segLen * 0.5 + hw + 6) continue;
    const t0 = clamp(((originPt[0] - ax) * dx + (originPt[1] - az) * dz) / l2, 0, 1);
    const ts = [t0];
    for (const off of [-4, 4, -8, 8, -12, 12]) {
      const tv = clamp(t0 + off / segLen, 0, 1);
      if (ts.every(v => Math.abs(v - tv) * segLen >= 2.2)) ts.push(tv);
    }
    for (let k = 0; k < ts.length; k++) {
      const proj = findSegSidewalkTop(ax, az, bx, bz, hw, ts[k], originPt, roadSampler);
      if (!proj?.onSidewalk) continue;
      const vx = proj.swPt[0] - originPt[0], vz = proj.swPt[1] - originPt[1], dist = Math.hypot(vx, vz);
      if (dist < 1.0 || dist > maxDist) continue;
      const align = (vx * dir[0] + vz * dir[1]) / dist;
      if (align < 0.25) continue;
      if (isSidewalkPointGuarded(roadSampler, proj.swPt, originPt, 1.95)) continue;
      if (!isSegClearOfBuildings(originPt, proj.swPt, buildings, selfIdx)) continue;
      const score = dist - align * 4.0;
      if (!best || score < best.score) best = { pt: proj.swPt, topY: proj.swTopY, reach: dist, gapToEdge: Math.max(0, dist - 0.65), onSidewalk: true, score };
    }
  }
  return best;
}
