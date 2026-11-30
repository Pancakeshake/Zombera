/* unity-realistic-lots-walks.js - Graded residential walkways (lawn-clearing & driveway/sidewalk
   overlapping), unified commercial door-to-bollard entry plazas with steps, commercial paved-target
   queries, and throat-aligned commercial/car-park aisle arrows. */
import {
  clamp, toW, pushQuad, sampleSafeY, sampleTerrainTop,
  nearestRoad, pointHitsRoad, pointHitsBuilding, hitsAnyBuilding
} from './unity-realistic-lots-details.js';
import { makeSegmentObb } from './unity-realistic-lots-union.js';
import { findSegSidewalkTop, isSidewalkPointGuarded } from './unity-realistic-lots-sidewalk.js';
import { emitSteppedWalkwayStrip, MAX_COMM_WALK_SLOPE } from './unity-realistic-lots-comm-stairs.js';

const FRONT_WALK_HALF_W = 0.675, FRONT_WALK_BEVEL = 0.14, FRONT_WALK_CORRIDOR_HW = 1.25;
const WALK_STEP_OUT = 1.60, WALK_CORNER_PAD = 1.55, ENTRY_CORRIDOR_PAD = 0.75;
const COMM_WALK_HALF_W = 1.10, COMM_WALK_BEVEL = 0.16, COMM_WALK_MAX_GAP = 9.5;

function queryCorridorHit(startPt, outDir, c, halfW, ty) {
  const dx = c.x1 - c.x0, dz = c.z1 - c.z0, len = Math.hypot(dx, dz);
  if (len < 0.25) return null;
  const sx = dx / len, sz = dz / len, hw = c.apronHalfW || Math.max(1.2, (c.halfW || 2.6) - 0.45);
  const det = outDir[1] * dx - outDir[0] * dz;
  const yAt = u => (Number.isFinite(c.y0) && Number.isFinite(c.y1)) ? (c.y0 + (c.y1 - c.y0) * clamp(u, 0, 1)) : NaN;
  if (Math.abs(det) > 1e-4) {
    const rx = c.x0 - startPt[0], rz = c.z0 - startPt[1];
    const t = (rx * (-dz) - rz * (-dx)) / det, u = (outDir[0] * rz - outDir[1] * rx) / det;
    if (u >= -0.05 && u <= 1.05 && t > 0) {
      const sinA = Math.max(0.42, Math.abs(det) / len), cosA = Math.abs(outDir[0] * sx + outDir[1] * sz);
      const gap = t - hw / sinA;
      if (gap >= -0.85 && gap <= COMM_WALK_MAX_GAP) {
        const tEnd = Math.min(t, Math.max(0.25, gap + 0.28 + halfW * (cosA / sinA)));
        const endPt = [startPt[0] + outDir[0] * tEnd, startPt[1] + outDir[1] * tEnd], cy = yAt(u);
        return { gap, endPt, endY: Number.isFinite(cy) ? cy + 0.015 : sampleTerrainTop(ty, endPt[0], endPt[1]) + 0.08, kind: 'corridor' };
      }
    }
  }
  const u = clamp(((startPt[0] - c.x0) * dx + (startPt[1] - c.z0) * dz) / (len * len), 0, 1);
  const vx = c.x0 + dx * u - startPt[0], vz = c.z0 + dz * u - startPt[1], dist = Math.hypot(vx, vz), gap = dist - hw;
  if (dist < 1e-3 || gap < -0.85 || gap > COMM_WALK_MAX_GAP || (vx * outDir[0] + vz * outDir[1]) / dist < 0.30) return null;
  const reach = Math.min(dist, Math.max(0.25, gap + 0.32)), endPt = [startPt[0] + (vx / dist) * reach, startPt[1] + (vz / dist) * reach], cy = yAt(u);
  return { gap, endPt, endY: Number.isFinite(cy) ? cy + 0.015 : sampleTerrainTop(ty, endPt[0], endPt[1]) + 0.08, kind: 'corridor' };
}

function queryCarParkHit(startPt, outDir, cp, ty) {
  const cY = Math.cos(cp.yaw), sY = Math.sin(cp.yaw), dx = startPt[0] - cp.cx, dz = startPt[1] - cp.cz;
  const lx = dx * cY - dz * sY, lz = dx * sY + dz * cY;
  const q = toW(cp.cx, cp.cz, cY, sY, clamp(lx, -cp.halfW, cp.halfW), clamp(lz, -cp.halfD, cp.halfD));
  const vx = q[0] - startPt[0], vz = q[1] - startPt[1], gap = Math.hypot(vx, vz);
  if (gap < 0.05 || gap > COMM_WALK_MAX_GAP || (vx * outDir[0] + vz * outDir[1]) / gap < 0.30) return null;
  const inW = Math.max(0.1, cp.halfW - 0.28), inD = Math.max(0.1, cp.halfD - 0.28);
  const endPt = toW(cp.cx, cp.cz, cY, sY, clamp(lx, -inW, inW), clamp(lz, -inD, inD));
  return { gap, endPt, endY: sampleSafeY(ty, endPt[0], endPt[1]) + 0.245, kind: 'carpark', carPark: cp, lotId: cp.lotId };
}

export function findCommercialPavedTarget(startPt, outDir, carParkBounds, drivewayCorridors, ty, halfW = 1.0) {
  let best = null;
  for (let i = 0; drivewayCorridors && i < drivewayCorridors.length; i++) {
    const c = drivewayCorridors[i];
    if (!c || c.isSwept) continue;
    const hit = queryCorridorHit(startPt, outDir, c, halfW, ty);
    if (hit && (!best || hit.gap < best.gap)) best = hit;
  }
  for (let i = 0; carParkBounds && i < carParkBounds.length; i++) {
    const hit = carParkBounds[i] ? queryCarParkHit(startPt, outDir, carParkBounds[i], ty) : null;
    if (hit && (!best || hit.gap < best.gap)) best = hit;
  }
  return best;
}

function projectSegSidewalkPt(ax, az, bx, bz, hw, t, refPt, roadSampler) {
  return findSegSidewalkTop(ax, az, bx, bz, hw, t, refPt, roadSampler);
}

function resolveSidewalkTarget(landPt, nearSegs, roadSampler) {
  const r = nearestRoad(nearSegs, landPt[0], landPt[1], 30);
  if (!r) return null;
  const dx = r.bx - r.ax, dz = r.bz - r.az, l2 = dx * dx + dz * dz;
  const t = l2 > 1e-4 ? clamp(((landPt[0] - r.ax) * dx + (landPt[1] - r.az) * dz) / l2, 0, 1) : 0;
  const proj = projectSegSidewalkPt(r.ax, r.az, r.bx, r.bz, r.hw, t, landPt, roadSampler);
  if (proj && isSidewalkPointGuarded(roadSampler, proj.swPt, landPt, 1.95)) return null;
  return { r, ...proj };
}

function sampleSegParams(t0, segLen) {
  if (segLen < 5.0) return [t0];
  const out = [t0];
  for (const off of [-4, 4, -8, 8, -12, 12]) {
    const tv = clamp(t0 + off / segLen, 0, 1);
    if (out.every(v => Math.abs(v - tv) * segLen >= 2.4)) out.push(tv);
  }
  return out;
}

function collectReachableSidewalkTargets(frontPt, outDir, nearSegs, roadSampler, maxDist = 26) {
  const pre = [], lim = maxDist + 14;
  for (let i = 0; nearSegs && i + 4 < nearSegs.length; i += 5) {
    const ax = nearSegs[i], az = nearSegs[i + 1], bx = nearSegs[i + 2], bz = nearSegs[i + 3], hw = nearSegs[i + 4];
    const mx = (ax + bx) * 0.5, mz = (az + bz) * 0.5;
    const dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz, segLen = Math.sqrt(l2);
    if (l2 < 1e-4 || Math.abs(mx - frontPt[0]) > lim + segLen * 0.5 || Math.abs(mz - frontPt[1]) > lim + segLen * 0.5) continue;
    const t0 = clamp(((frontPt[0] - ax) * dx + (frontPt[1] - az) * dz) / l2, 0, 1);
    const ts = sampleSegParams(t0, segLen);
    for (let k = 0; k < ts.length; k++) {
      const rx = ax + dx * ts[k], rz = az + dz * ts[k];
      const vx = rx - frontPt[0], vz = rz - frontPt[1], d = Math.hypot(vx, vz);
      if (d > maxDist + hw + 4.5 || d < 0.2) continue;
      const align = (vx * outDir[0] + vz * outDir[1]) / d;
      pre.push({ ax, az, bx, bz, hw, t: ts[k], score: d - hw - align * 6.0 });
    }
  }
  pre.sort((a, b) => a.score - b.score);
  const raw = [], limit = Math.min(pre.length, 28);
  for (let i = 0; i < limit; i++) {
    const p = pre[i];
    const proj = projectSegSidewalkPt(p.ax, p.az, p.bx, p.bz, p.hw, p.t, frontPt, roadSampler);
    const vx = proj.swPt[0] - frontPt[0], vz = proj.swPt[1] - frontPt[1], dist = Math.hypot(vx, vz);
    if (dist <= 0.15 || dist > maxDist || isSidewalkPointGuarded(roadSampler, proj.swPt, frontPt, 1.95)) continue;
    const align = (vx * outDir[0] + vz * outDir[1]) / dist;
    const swBonus = proj.onSidewalk ? 6.5 : 0;
    raw.push({ swPt: proj.swPt, swTopY: proj.swTopY, onSidewalk: proj.onSidewalk, inwardDir: proj.inwardDir, dist, align, score: dist - align * 6.0 - swBonus });
  }
  raw.sort((a, b) => a.score - b.score);
  const out = [];
  for (let i = 0; i < raw.length; i++) {
    const c = raw[i];
    if (out.every(p => (p.swPt[0] - c.swPt[0]) ** 2 + (p.swPt[1] - c.swPt[1]) ** 2 >= 3.24)) out.push(c);
    if (out.length >= 12) break;
  }
  return out;
}

function subdividePolyline(wayPts, stepLen = 1.0) {
  const out = [wayPts[0]];
  for (let i = 1; i < wayPts.length; i++) {
    const a = wayPts[i - 1], c = wayPts[i], segLen = Math.hypot(c[0] - a[0], c[1] - a[1]);
    if (segLen < 0.05) continue;
    const n = clamp(Math.ceil(segLen / stepLen), 1, 24);
    for (let k = 1; k <= n; k++) out.push([a[0] + ((c[0] - a[0]) * k) / n, a[1] + ((c[1] - a[1]) * k) / n]);
  }
  return out;
}

function isWalkwayClear(pts, b, buildings, selfIdx, nearSegs) {
  let sum = 0;
  for (let i = 1; i < pts.length; i++) sum += Math.hypot(pts[i][0] - pts[i - 1][0], pts[i][1] - pts[i - 1][1]);
  if (pts.length < 2 || sum > 44.0) return false;
  const bList = Array.isArray(buildings) ? buildings : [];
  for (let i = 1; i < pts.length; i++) {
    const [wx, wz] = pts[i], isLast = i === pts.length - 1, isPenult = i === pts.length - 2;
    if (hitsAnyBuilding(bList, selfIdx, wx, wz, 0.45) || (b && pointHitsBuilding(b, wx, wz, 0.14))) return false;
    if (!isLast && pointHitsRoad(nearSegs, wx, wz, isPenult ? -0.35 : 0.25)) return false;
  }
  return true;
}

function walkwayCornerNormal(pts, i) {
  const last = pts.length - 1, cur = pts[i];
  const d0x = i > 0 ? cur[0] - pts[i - 1][0] : pts[1][0] - cur[0], d0z = i > 0 ? cur[1] - pts[i - 1][1] : pts[1][1] - cur[1];
  const d1x = i < last ? pts[i + 1][0] - cur[0] : d0x, d1z = i < last ? pts[i + 1][1] - cur[1] : d0z;
  const l0 = Math.max(1e-4, Math.hypot(d0x, d0z)), l1 = Math.max(1e-4, Math.hypot(d1x, d1z));
  const tx = d0x / l0 + d1x / l1, tz = d0z / l0 + d1z / l1, tLen = Math.hypot(tx, tz);
  return tLen < 0.15 ? { nx: -d0z / l0, nz: d0x / l0, sc: 1 } : { nx: -tz / tLen, nz: tx / tLen, sc: clamp(1 / Math.max(0.707, tLen * 0.5), 1.0, 1.415) };
}

function smoothDecay(t) {
  const u = clamp(1 - t, 0, 1);
  return u * u * (3 - 2 * u);
}

function sampleWalkEndSidewalkY(roadSampler, s, endTargetY) {
  const cx = (s.lx + s.rx) * 0.5, cz = (s.lz + s.rz) * 0.5;
  const pick = (x, z) => {
    const sw = roadSampler?.sampleSidewalkY?.(x, z);
    if (Number.isFinite(sw)) return sw;
    const sb = roadSampler?.surfaceBaryY?.(x, z);
    return Number.isFinite(sb) ? sb : NaN;
  };
  const sC = pick(cx, cz), sL = pick(s.lx, s.lz), sR = pick(s.rx, s.rz);
  let ref = Number.isFinite(endTargetY) ? endTargetY : NaN;
  for (const v of [sC, sL, sR]) if (Number.isFinite(v) && (!Number.isFinite(ref) || v > ref)) ref = v;
  if (!Number.isFinite(ref) && roadSampler?.surfaceMaxY) ref = roadSampler.surfaceMaxY(cx, cz, 0.45);
  return {
    yL: Number.isFinite(sL) ? Math.max(sL, ref - 0.04) : ref,
    yR: Number.isFinite(sR) ? Math.max(sR, ref - 0.04) : ref
  };
}

function solveWalkwayStationGrades(raw, footY, roadSampler, toDriveway, endTargetY = NaN) {
  const last = raw.length - 1, totalLen = Math.max(0.5, raw[last].cumD);
  const startLiftL = (Number.isFinite(footY) ? Math.max(0, (footY + 0.052) - raw[0].baseY) : 0);
  const startLiftR = startLiftL;
  let endLiftL = 0, endLiftR = 0;
  if (toDriveway) {
    endLiftL = endLiftR = 0.063;
  } else {
    const endSw = sampleWalkEndSidewalkY(roadSampler, raw[last], endTargetY);
    if (Number.isFinite(endSw.yL)) endLiftL = Math.max(0, (endSw.yL + 0.024) - raw[last].baseY);
    if (Number.isFinite(endSw.yR)) endLiftR = Math.max(0, (endSw.yR + 0.024) - raw[last].baseY);
  }
  const maxEndLift = Math.max(endLiftL, endLiftR);
  const span0 = Math.min(3.5, totalLen * 0.5);
  const span1 = clamp(3.5 + maxEndLift * 6.5, 3.5, Math.min(8.5, totalLen * 0.78));
  for (let i = 0; i <= last; i++) {
    const w0 = smoothDecay(raw[i].cumD / Math.max(0.4, span0));
    const w1 = smoothDecay((totalLen - raw[i].cumD) / Math.max(0.4, span1));
    raw[i].yL = raw[i].baseY + startLiftL * w0 + endLiftL * w1;
    raw[i].yR = raw[i].baseY + startLiftR * w0 + endLiftR * w1;
  }
  if (last >= 2) {
    const yL0 = raw.map(s => s.yL), yR0 = raw.map(s => s.yR);
    for (let i = 1; i < last; i++) {
      raw[i].yL = Math.max(raw[i].maxT + 0.075, (yL0[i - 1] + yL0[i] * 2 + yL0[i + 1]) * 0.25);
      raw[i].yR = Math.max(raw[i].maxT + 0.075, (yR0[i - 1] + yR0[i] * 2 + yR0[i + 1]) * 0.25);
    }
  }
}

function emitGradedWalkwayMesh(buckets, pts, footY, ty, roadSampler, toDriveway = false, endTargetY = NaN) {
  const last = pts.length - 1, raw = [];
  let cumD = 0;
  for (let i = 0; i <= last; i++) {
    const cur = pts[i], { nx, nz, sc } = walkwayCornerNormal(pts, i), hw = FRONT_WALK_HALF_W * sc, bv = FRONT_WALK_BEVEL * sc;
    if (i > 0) cumD += Math.hypot(cur[0] - pts[i - 1][0], cur[1] - pts[i - 1][1]);
    const lx = cur[0] - nx * hw, lz = cur[1] - nz * hw, rx = cur[0] + nx * hw, rz = cur[1] + nz * hw;
    const maxT = Math.max(ty(lx, lz), ty(cur[0], cur[1]), ty(rx, rz));
    raw.push({ lx, lz, rx, rz, nx, nz, bv, maxT, baseY: maxT + 0.085, cumD, yL: 0, yR: 0 });
  }
  solveWalkwayStationGrades(raw, footY, roadSampler, toDriveway, endTargetY);
  let prev = null;
  for (let i = 0; i <= last; i++) {
    const s = raw[i], oxL = s.lx - s.nx * s.bv, ozL = s.lz - s.nz * s.bv, oxR = s.rx + s.nx * s.bv, ozR = s.rz + s.nz * s.bv;
    const st = { pL: [s.lx, s.yL, s.lz], pR: [s.rx, s.yR, s.rz], bL: [oxL, Math.min(s.yL - 0.035, ty(oxL, ozL) - 0.025), ozL], bR: [oxR, Math.min(s.yR - 0.035, ty(oxR, ozR) - 0.025), ozR] };
    if (prev) {
      pushQuad(buckets.concrete, prev.pR, st.pR, st.pL, prev.pL, 0.72, 0.71, 0.68, 0.24, false);
      pushQuad(buckets.concrete, prev.bR, st.bR, st.pR, prev.pR, 0.62, 0.61, 0.58, 0.30, false);
      pushQuad(buckets.concrete, prev.pL, st.pL, st.bL, prev.bL, 0.62, 0.61, 0.58, 0.30, false);
      const dL0 = Math.min(prev.bL[1] - 0.35, ty(prev.bL[0], prev.bL[2]) - 0.35), dL1 = Math.min(st.bL[1] - 0.35, ty(st.bL[0], st.bL[2]) - 0.35);
      const dR0 = Math.min(prev.bR[1] - 0.35, ty(prev.bR[0], prev.bR[2]) - 0.35), dR1 = Math.min(st.bR[1] - 0.35, ty(st.bR[0], st.bR[2]) - 0.35);
      pushQuad(buckets.retaining, prev.bR, [prev.bR[0], dR0, prev.bR[2]], [st.bR[0], dR1, st.bR[2]], st.bR, 0.50, 0.49, 0.46, 0.4, true);
      pushQuad(buckets.retaining, st.bL, [st.bL[0], dL1, st.bL[2]], [prev.bL[0], dL0, prev.bL[2]], prev.bL, 0.50, 0.49, 0.46, 0.4, true);
    }
    prev = st;
  }
}

function drivewayJoinTarget(driveInfo) {
  if (!driveInfo?.p0) return null;
  if (!driveInfo.p1) return driveInfo.p0;
  const dx = driveInfo.p1[0] - driveInfo.p0[0], dz = driveInfo.p1[1] - driveInfo.p0[1], len = Math.hypot(dx, dz);
  if (len < 0.25) return driveInfo.p0;
  const pull = Math.min(0.45, len * 0.45);
  return [driveInfo.p0[0] + (dx / len) * pull, driveInfo.p0[1] + (dz / len) * pull];
}

function pushSideCornerPaths(out, frontPt, sidePt, stepPt, swPt, cStep, cSide, cEnd, nearSegs, roadSampler, allowSide) {
  const tSide = resolveSidewalkTarget(cSide, nearSegs, roadSampler)?.swPt || swPt;
  const tStep = resolveSidewalkTarget(cStep, nearSegs, roadSampler)?.swPt || swPt;
  const tEnd = resolveSidewalkTarget(cEnd, nearSegs, roadSampler)?.swPt || swPt;
  if (allowSide) out.push({ way: [sidePt, cSide, tSide], toDriveway: false }, { way: [sidePt, cSide, cEnd, tEnd], toDriveway: false });
  out.push({ way: [frontPt, stepPt, cStep, tStep], toDriveway: false }, { way: [frontPt, stepPt, cStep, cEnd, tEnd], toDriveway: false });
}

function buildAroundHouseWalkways(b, landPt, outDir, swPt, nearSegs, roadSampler, driveInfo, landing = null) {
  const out = [];
  if (!b) return out;
  const cY = landing ? landing.cY : Math.cos(b.yaw || 0), sY = landing ? landing.sY : Math.sin(b.yaw || 0);
  const hw = (landing ? landing.lotW : (b.w || 8)) * 0.5, hd = (landing ? landing.lotD : (b.d || 8)) * 0.5;
  const toLoc = p => [(p[0] - b.x) * cY - (p[1] - b.z) * sY, (p[0] - b.x) * sY + (p[1] - b.z) * cY];
  const locW = (lx, lz) => toW(b.x, b.z, cY, sY, lx, lz);
  const midX = landing ? (landing.x0 + landing.x1) * 0.5 : toLoc(landPt)[0], midZ = landing ? (landing.z0 + landing.z1) * 0.5 : toLoc(landPt)[1];
  const outZ = landing ? (landing.dirZ > 0 ? landing.z1 : landing.z0) : midZ;
  const tuckIn = landing ? Math.min(0.32, Math.max(0.08, Math.abs(landing.z1 - landing.z0) * 0.28)) : 0.02;
  const frontPt = landing ? locW(midX, outZ - landing.dirZ * tuckIn) : landPt;
  const stepPt = landing ? locW(midX, outZ + landing.dirZ * WALK_STEP_OUT) : [landPt[0] + outDir[0] * WALK_STEP_OUT, landPt[1] + outDir[1] * WALK_STEP_OUT];
  const sidePt = sgn => (landing ? locW(sgn > 0 ? landing.x1 - 0.02 : landing.x0 + 0.02, midZ) : landPt);
  const canSide = sgn => (!landing || !landing.allowSide || landing.allowSide === sgn);
  const [sx0, sz0] = toLoc(stepPt), odx = outDir[0] * cY - outDir[1] * sY, odz = outDir[0] * sY + outDir[1] * cY;
  const exitX = !landing && Math.abs(odx) >= Math.abs(odz);
  const dPt = drivewayJoinTarget(driveInfo);
  if (dPt) {
    const [dx0, dz0] = toLoc(dPt), dSgn = dx0 >= midX ? 1 : -1;
    const d1 = exitX ? locW(midX, dz0) : locW(dx0, midZ), d2 = exitX ? locW(sx0, dz0) : locW(dx0, sz0);
    if (canSide(dSgn)) out.push({ way: [sidePt(dSgn), d1, dPt], toDriveway: true });
    out.push({ way: [frontPt, stepPt, d2, dPt], toDriveway: true });
    if (driveInfo.p1) {
      const [dx1, dz1] = toLoc(driveInfo.p1), tDrv = resolveSidewalkTarget(driveInfo.p1, nearSegs, roadSampler)?.swPt || swPt;
      if (canSide(dSgn)) out.push({ way: [sidePt(dSgn), locW(dx1, midZ), driveInfo.p1, ...(tDrv ? [tDrv] : [])], toDriveway: !tDrv });
    }
  }
  if (!swPt) return out;
  const [swX, swZ] = toLoc(swPt), pref = (exitX ? swZ : (swX - midX)) >= 0 ? 1 : -1;
  for (const sgn of [pref, -pref]) {
    if (exitX) {
      const cz = sgn * (hd + WALK_CORNER_PAD), sx = (odx >= 0 ? 1 : -1) * Math.max(Math.abs(sx0), hw + WALK_CORNER_PAD);
      pushSideCornerPaths(out, frontPt, sidePt(sgn), stepPt, swPt, locW(sx, cz), locW(midX, cz), locW((swX >= 0 ? 1 : -1) * (hw + WALK_CORNER_PAD), cz), nearSegs, roadSampler, true);
    } else {
      const cx = sgn * (hw + WALK_CORNER_PAD), sz = (odz >= 0 ? 1 : -1) * Math.max(Math.abs(sz0), hd + WALK_CORNER_PAD);
      pushSideCornerPaths(out, frontPt, sidePt(sgn), stepPt, swPt, locW(cx, sz), locW(cx, midZ), locW(cx, (swZ >= 0 ? 1 : -1) * (hd + WALK_CORNER_PAD)), nearSegs, roadSampler, canSide(sgn));
    }
  }
  return out;
}

function pushDirectTargetWays(candidates, frontPt, outDir, t, requireFacingRoad) {
  if (requireFacingRoad && (t.dist <= 1.2 || t.align <= 0.25)) return;
  if (!requireFacingRoad && t.align < -0.45) return;
  const exitPt = [frontPt[0] + outDir[0] * 0.52, frontPt[1] + outDir[1] * 0.52];
  const midPt = [frontPt[0] + outDir[0] * 1.15, frontPt[1] + outDir[1] * 1.15];
  const ways = (t.align >= 0.90 || t.dist <= 2.2)
    ? [[frontPt, t.swPt], [frontPt, exitPt, t.swPt]]
    : [[frontPt, exitPt, t.swPt], [frontPt, midPt, t.swPt], [frontPt, t.swPt]];
  for (let i = 0; i < ways.length; i++) candidates.push({ way: ways[i], toDriveway: false, endTargetY: t.swTopY, endInwardDir: t.inwardDir });
}

function overlapSidewalkEnd(way, inwardDir, roadSampler) {
  if (!inwardDir || !roadSampler?.sampleSidewalkY || way.length < 2) return way;
  const last = way[way.length - 1];
  const nudged = [last[0] + inwardDir[0] * 0.28, last[1] + inwardDir[1] * 0.28];
  if (!Number.isFinite(roadSampler.sampleSidewalkY(nudged[0], nudged[1]))) return way;
  const copy = way.slice();
  copy[copy.length - 1] = nudged;
  return copy;
}

export function planLandingWalkway(b, landPt, outDir, nearSegs, buildings, selfIdx, roadSampler, requireFacingRoad = false, driveInfo = null, landing = null) {
  const tuckIn = landing ? Math.min(0.32, Math.max(0.08, Math.abs(landing.z1 - landing.z0) * 0.28)) : 0.02;
  const frontPt = landing ? toW(b.x, b.z, landing.cY, landing.sY, (landing.x0 + landing.x1) * 0.5, (landing.dirZ > 0 ? landing.z1 : landing.z0) - landing.dirZ * tuckIn) : landPt;
  const targets = collectReachableSidewalkTargets(frontPt, outDir, nearSegs, roadSampler, 26);
  const nearestTgt = targets.length ? targets[0] : resolveSidewalkTarget(frontPt, nearSegs, roadSampler);
  if (!nearestTgt && !driveInfo?.p0) return null;
  const candidates = [];
  for (let i = 0; i < targets.length; i++) pushDirectTargetWays(candidates, frontPt, outDir, targets[i], requireFacingRoad);
  if (!requireFacingRoad) candidates.push(...buildAroundHouseWalkways(b, frontPt, outDir, nearestTgt?.swPt || null, nearSegs, roadSampler, driveInfo, landing));
  for (let c = 0; c < candidates.length; c++) {
    const cand = candidates[c];
    const way = cand.toDriveway ? cand.way : overlapSidewalkEnd(cand.way, cand.endInwardDir, roadSampler);
    const pts = subdividePolyline(way, 1.0);
    if (isWalkwayClear(pts, b, buildings, selfIdx, nearSegs)) {
      return { way, pts, toDriveway: cand.toDriveway, endTargetY: Number.isFinite(cand.endTargetY) ? cand.endTargetY : (nearestTgt?.swTopY ?? NaN) };
    }
  }
  return null;
}

export function commitPlannedWalkway(buckets, plan, footY, ty, roadSampler, corridorsOut, stairCorridorsOut = null) {
  emitGradedWalkwayMesh(buckets, plan.pts, footY, ty, roadSampler, Boolean(plan.toDriveway), plan.endTargetY ?? NaN);
  for (let i = 1; i < plan.way.length; i++) {
    const a = plan.way[i - 1], c = plan.way[i], ext = i === plan.way.length - 1 ? 0.65 : 0;
    const dx = c[0] - a[0], dz = c[1] - a[1], inv = 1 / Math.max(1e-4, Math.hypot(dx, dz));
    if (corridorsOut) corridorsOut.push({ x0: a[0], z0: a[1], x1: c[0] + dx * inv * ext, z1: c[1] + dz * inv * ext, halfW: FRONT_WALK_CORRIDOR_HW });
    if (stairCorridorsOut) {
      const obb = makeSegmentObb(a, c, FRONT_WALK_HALF_W, ENTRY_CORRIDOR_PAD);
      if (obb) stairCorridorsOut.push(obb);
    }
  }
}

export function emitLandingWalkwayToSidewalk(buckets, b, landPt, outDir, footY, ty, nearSegs, buildings, selfIdx, roadSampler, corridorsOut, requireFacingRoad = false, driveInfo = null, landing = null, stairCorridorsOut = null) {
  const plan = planLandingWalkway(b, landPt, outDir, nearSegs, buildings, selfIdx, roadSampler, requireFacingRoad, driveInfo, landing);
  if (!plan) return false;
  commitPlannedWalkway(buckets, plan, footY, ty, roadSampler, corridorsOut, stairCorridorsOut);
  return true;
}

function resolveWalkEndSideY(roadSampler, pt, endY, ty) {
  const swY = roadSampler?.sampleSidewalkY ? roadSampler.sampleSidewalkY(pt[0], pt[1]) : NaN;
  if (Number.isFinite(swY)) return Math.max(swY + 0.020, ty(pt[0], pt[1]) + 0.03);
  return Math.max(endY, ty(pt[0], pt[1]) + 0.04);
}

function emitWalkCapSkirt(buckets, pA, pB, ty) {
  const dA = Math.min(pA[1] - 0.55, ty(pA[0], pA[2]) - 0.50);
  const dB = Math.min(pB[1] - 0.55, ty(pB[0], pB[2]) - 0.50);
  pushQuad(buckets.retaining, pA, [pA[0], dA, pA[2]], [pB[0], dB, pB[2]], pB, 0.48, 0.47, 0.44, 0.4, true);
}

export function emitCommercialWalkwayMesh(buckets, startPt, endPt, startY, endY, ty, halfW = COMM_WALK_HALF_W, roadSampler = null) {
  const dx = endPt[0] - startPt[0], dz = endPt[1] - startPt[1], len = Math.hypot(dx, dz);
  if (len < 0.15) return false;
  const inv = 1 / len, nx = -dz * inv, nz = dx * inv, steps = clamp(Math.ceil(len / 1.0), 2, 14);
  const endYL = resolveWalkEndSideY(roadSampler, [endPt[0] - nx * halfW, endPt[1] - nz * halfW], endY, ty);
  const endYR = resolveWalkEndSideY(roadSampler, [endPt[0] + nx * halfW, endPt[1] + nz * halfW], endY, ty);
  const endYAvg = (endYL + endYR) * 0.5, totalDrop = Math.abs(startY - endYAvg);
  const stepLen = len / steps, maxStepDy = stepLen * MAX_COMM_WALK_SLOPE;
  const yLs = new Array(steps + 1), yRs = new Array(steps + 1);
  let maxLocalSlope = totalDrop / Math.max(0.25, len);
  for (let i = 0; i <= steps; i++) {
    const t = i / steps, u = t * t * (3 - 2 * t), cx = startPt[0] + dx * t, cz = startPt[1] + dz * t;
    const lx = cx - nx * halfW, lz = cz - nz * halfW, rx = cx + nx * halfW, rz = cz + nz * halfW;
    const maxT = Math.max(ty(lx, lz), ty(cx, cz), ty(rx, rz));
    yLs[i] = i === steps ? endYL : Math.max(startY + (endYL - startY) * u, maxT + 0.055);
    yRs[i] = i === steps ? endYR : Math.max(startY + (endYR - startY) * u, maxT + 0.055);
    if (i > 0) {
      maxLocalSlope = Math.max(maxLocalSlope, Math.abs(yLs[i] - yLs[i - 1]) / Math.max(0.2, stepLen), Math.abs(yRs[i] - yRs[i - 1]) / Math.max(0.2, stepLen));
    }
  }
  if ((totalDrop > 0.22 || maxLocalSlope > 0.30) && maxLocalSlope > MAX_COMM_WALK_SLOPE) {
    return emitSteppedWalkwayStrip(buckets, startPt, endPt, startY, endYAvg, ty, halfW);
  }
  const curbBev = Math.min(0.055, COMM_WALK_BEVEL);
  let prev = null, first = null;
  for (let i = 0; i <= steps; i++) {
    const t = i / steps, cx = startPt[0] + dx * t, cz = startPt[1] + dz * t;
    const lx = cx - nx * halfW, lz = cz - nz * halfW, rx = cx + nx * halfW, rz = cz + nz * halfW;
    let yL = yLs[i], yR = yRs[i];
    if (prev && i < steps) {
      yL = clamp(yL, prev.pL[1] - maxStepDy, prev.pL[1] + maxStepDy);
      yR = clamp(yR, prev.pR[1] - maxStepDy, prev.pR[1] + maxStepDy);
    }
    const oxL = lx - nx * curbBev, ozL = lz - nz * curbBev, oxR = rx + nx * curbBev, ozR = rz + nz * curbBev;
    const bYL = Math.max(yL - 0.06, Math.min(yL - 0.03, ty(oxL, ozL) - 0.02));
    const bYR = Math.max(yR - 0.06, Math.min(yR - 0.03, ty(oxR, ozR) - 0.02));
    const st = { pL: [lx, yL, lz], pR: [rx, yR, rz], bL: [oxL, bYL, ozL], bR: [oxR, bYR, ozR] };
    if (!first) first = st;
    if (prev) {
      pushQuad(buckets.concrete, prev.pR, st.pR, st.pL, prev.pL, 0.70, 0.69, 0.66, 0.24, false);
      pushQuad(buckets.concrete, prev.bR, st.bR, st.pR, prev.pR, 0.58, 0.57, 0.54, 0.30, false);
      pushQuad(buckets.concrete, prev.pL, st.pL, st.bL, prev.bL, 0.58, 0.57, 0.54, 0.30, false);
      const dL0 = Math.min(prev.bL[1] - 0.55, ty(prev.bL[0], prev.bL[2]) - 0.50), dL1 = Math.min(st.bL[1] - 0.55, ty(st.bL[0], st.bL[2]) - 0.50);
      const dR0 = Math.min(prev.bR[1] - 0.55, ty(prev.bR[0], prev.bR[2]) - 0.50), dR1 = Math.min(st.bR[1] - 0.55, ty(st.bR[0], st.bR[2]) - 0.50);
      pushQuad(buckets.retaining, prev.bR, [prev.bR[0], dR0, prev.bR[2]], [st.bR[0], dR1, st.bR[2]], st.bR, 0.48, 0.47, 0.44, 0.4, true);
      pushQuad(buckets.retaining, st.bL, [st.bL[0], dL1, st.bL[2]], [prev.bL[0], dL0, prev.bL[2]], prev.bL, 0.48, 0.47, 0.44, 0.4, true);
    }
    prev = st;
  }
  if (first) emitWalkCapSkirt(buckets, first.bL, first.bR, ty);
  const endOnSw = roadSampler?.sampleSidewalkY && Number.isFinite(roadSampler.sampleSidewalkY(endPt[0], endPt[1]));
  if (prev && !endOnSw) emitWalkCapSkirt(buckets, prev.bR, prev.bL, ty);
  return true;
}
