/* unity-realistic-lots-sidewalk.js - Exact roadside sidewalk top-surface lookup
   along road normals and pedestrian approach rays so walkways, crosswalks, and
   commercial pedestrian strips join flat concrete sidewalks flush at top elevation. */
import { clamp, nearestRoad } from './unity-realistic-lots-details.js';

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
