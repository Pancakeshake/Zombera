/* unity-realistic-lots-details.js - Batched geometry primitives, surveyed ZWL1 parcel lookup,
   ADA stall decals, storefront walkways, utility pads, patios, lawn beds & cedar fences. */
import { pointHitsRoad, nearestRoad, pointHitsBuilding, hitsAnyBuilding } from './unity-realistic-lots-spatial.js';
export { pointHitsRoad, nearestRoad, pointHitsBuilding, hitsAnyBuilding };

export const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
export const hash01 = (x, z) => { const s = Math.sin(x * 12.9898 + z * 78.233) * 43758.5453; return s - Math.floor(s); };
export const toW = (cx, cz, cY, sY, lx, lz) => [cx + lx * cY + lz * sY, cz - lx * sY + lz * cY];
export const sampleSafeY = (ty, x, z) => ty(x, z) * 0.25 + Math.max(ty(x, z), ty(x - 2.5, z), ty(x + 2.5, z), ty(x, z - 2.5), ty(x, z + 2.5)) * 0.75;
export const sampleTerrainTop = (ty, x, z) => Math.max(ty(x, z), ty(x - 1.8, z), ty(x + 1.8, z), ty(x, z - 1.8), ty(x, z + 1.8));
export const sampleSlope = (ty, x, z) => Math.hypot((ty(x + 1.5, z) - ty(x - 1.5, z)) / 3, (ty(x, z + 1.5) - ty(x, z - 1.5)) / 3);
export const isSteepForYard = (ty, x, z, padY) => sampleSlope(ty, x, z) > 0.32 || Math.abs(ty(x, z) - padY) > 2.4;

export function pushQuad(b, p0, p1, p2, p3, r, g, bl, uS, wall) {
  const len = wall ? Math.hypot(p3[0] - p0[0], p3[2] - p0[2]) : 0;
  const br = wall ? r * 0.72 : r, bg = wall ? g * 0.72 : g, bb = wall ? bl * 0.74 : bl;
  const u0 = wall ? 0 : p0[0] * uS, v0 = (wall ? p0[1] : p0[2]) * uS;
  const u1 = wall ? 0 : p1[0] * uS, v1 = (wall ? p1[1] : p1[2]) * uS;
  const u2 = wall ? len * uS : p2[0] * uS, v2 = (wall ? p2[1] : p2[2]) * uS;
  const u3 = wall ? len * uS : p3[0] * uS, v3 = (wall ? p3[1] : p3[2]) * uS;
  b.pos.push(p0[0], p0[1], p0[2], p1[0], p1[1], p1[2], p2[0], p2[1], p2[2], p0[0], p0[1], p0[2], p2[0], p2[1], p2[2], p3[0], p3[1], p3[2]);
  b.uv.push(u0, v0, u1, v1, u2, v2, u0, v0, u2, v2, u3, v3);
  b.col.push(r, g, bl, br, bg, bb, br, bg, bb, r, g, bl, br, bg, bb, r, g, bl);
}

export function pushSkirt(b, top, botY, r, g, bl) {
  for (let i = 0; i < 4; i++) {
    const a = top[i], c = top[(i + 1) & 3];
    pushQuad(b, a, [a[0], botY, a[2]], [c[0], botY, c[2]], c, r, g, bl, 0.45, true);
  }
}

export function pushLocalBox(b, cx, cz, cY, sY, x0, x1, z0, z1, yTop, yBot, r, g, bl) {
  const top = [
    toW(cx, cz, cY, sY, x0, z0), toW(cx, cz, cY, sY, x0, z1),
    toW(cx, cz, cY, sY, x1, z1), toW(cx, cz, cY, sY, x1, z0)
  ].map(p => [p[0], yTop, p[1]]);
  pushQuad(b, top[0], top[1], top[2], top[3], r, g, bl, 0.25, false);
  pushSkirt(b, top, yBot, r * 0.86, g * 0.86, bl * 0.86);
}

export function pushWallBox(b, ax, az, yaBot, yaTop, bx, bz, ybBot, ybTop, halfThick, r, g, bl, uS = 0.42, capEnds = false) {
  const dx = bx - ax, dz = bz - az, len = Math.hypot(dx, dz);
  if (len < 0.02) return;
  const nx = (-dz / len) * halfThick, nz = (dx / len) * halfThick;
  const aRt = [ax + nx, yaTop, az + nz], aRb = [ax + nx, yaBot, az + nz];
  const bRt = [bx + nx, ybTop, bz + nz], bRb = [bx + nx, ybBot, bz + nz];
  const bLt = [bx - nx, ybTop, bz - nz], bLb = [bx - nx, ybBot, bz - nz];
  const aLt = [ax - nx, yaTop, az - nz], aLb = [ax - nx, yaBot, az - nz];
  pushQuad(b, aRt, bRt, bLt, aLt, r * 0.94, g * 0.94, bl * 0.94, uS, false);
  pushQuad(b, aRt, aRb, bRb, bRt, r, g, bl, uS, true);
  pushQuad(b, bLt, bLb, aLb, aLt, r * 0.95, g * 0.95, bl * 0.95, uS, true);
  if (capEnds) {
    pushQuad(b, bRt, bRb, bLb, bLt, r * 0.88, g * 0.88, bl * 0.88, uS, true);
    pushQuad(b, aLt, aLb, aRb, aRt, r * 0.88, g * 0.88, bl * 0.88, uS, true);
  }
}

export function sampleGridY(g, w, d, lx, lz) {
  const gx = clamp((lx / w + 0.5) * 4, 0, 3.9999), gz = clamp((lz / d + 0.5) * 4, 0, 3.9999);
  const ix = Math.floor(gx), iz = Math.floor(gz), fu = gx - ix, fv = gz - iz;
  const y0 = g[iz][ix][1], y1 = g[iz + 1][ix][1], y2 = g[iz + 1][ix + 1][1], y3 = g[iz][ix + 1][1];
  return fu <= fv ? y0 + (y1 - y0) * fv + (y2 - y1) * fu : y0 + (y3 - y0) * fu + (y2 - y3) * fv;
}

export function pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, x0, z0, x1, z1, hw, lift, col) {
  const dx = x1 - x0, dz = z1 - z0, len = Math.hypot(dx, dz);
  if (len < 0.04) return;
  const nx = (-dz / len) * hw, nz = (dx / len) * hw, steps = clamp(Math.ceil(len / 2.2), 1, 8);
  const mk = (lx, lz) => { const p = toW(cx, cz, cY, sY, lx, lz); return [p[0], sampleGridY(g, w, d, lx, lz) + lift, p[1]]; };
  for (let s = 0; s < steps; s++) {
    const t0 = s / steps, t1 = (s + 1) / steps;
    const ax = x0 + dx * t0, az = z0 + dz * t0, bx = x0 + dx * t1, bz = z0 + dz * t1;
    pushQuad(buckets.paint, mk(ax + nx, az + nz), mk(bx + nx, bz + nz), mk(bx - nx, bz - nz), mk(ax - nx, az - nz), col[0], col[1], col[2], 0.5, false);
  }
}

export function emitStrip(buckets, pts, halfW, liftStart, r, g, bl, ty, flareEnd = 0, bevelDepth = 0.40, liftEnd = 0.08) {
  let prevL = null, prevR = null, prevD = bevelDepth;
  const last = Math.max(1, pts.length - 1);
  for (let i = 0; i < pts.length; i++) {
    const cur = pts[i], nxt = pts[Math.min(i + 1, last)], prv = pts[Math.max(i - 1, 0)];
    const tx = nxt[0] - prv[0], tz = nxt[1] - prv[1], inv = 1 / Math.max(1e-4, Math.hypot(tx, tz));
    const t = i / last, hw = halfW + Math.pow(t, 2.2) * (flareEnd * 0.5);
    const lift = liftStart + (liftEnd - liftStart) * (t * t * (3 - 2 * t));
    const depth = bevelDepth * Math.max(0, 1 - Math.pow(t, 2.2));
    const nx = -tz * inv * hw, nz = tx * inv * hw;
    const lx = cur[0] - nx, lz = cur[1] - nz, rx = cur[0] + nx, rz = cur[1] + nz;
    const pL = [lx, ty(lx, lz) + lift, lz], pR = [rx, ty(rx, rz) + lift, rz];
    if (prevL) {
      pushQuad(buckets.concrete, prevR, pR, pL, prevL, r, g, bl, 0.24, false);
      if (prevD > 0.015 || depth > 0.015) {
        pushQuad(buckets.retaining, prevR, [prevR[0], prevR[1] - prevD, prevR[2]], [pR[0], pR[1] - depth, pR[2]], pR, 0.48, 0.47, 0.45, 0.4, true);
        pushQuad(buckets.retaining, pL, [pL[0], pL[1] - depth, pL[2]], [prevL[0], prevL[1] - prevD, prevL[2]], prevL, 0.48, 0.47, 0.45, 0.4, true);
      }
    }
    prevL = pL; prevR = pR; prevD = depth;
  }
}

export function filterNearLots(rawLots, fx, fz, rad) {
  const out = [];
  if (!rawLots || rawLots.length < 5) return out;
  for (let i = 0; i + 4 < rawLots.length; i += 5) {
    const cx = rawLots[i], cz = rawLots[i + 2], w = rawLots[i + 3], d = rawLots[i + 4];
    if (Number.isFinite(cx) && Number.isFinite(cz) && Number.isFinite(w) && Number.isFinite(d) && w >= 2 && d >= 2 &&
        Math.abs(cx - fx) <= rad + w * 0.5 && Math.abs(cz - fz) <= rad + d * 0.5) out.push(cx, cz, w, d);
  }
  return out;
}

function rayToAabb(ox, oz, dx, dz, minX, maxX, minZ, maxZ) {
  const tx = dx > 1e-4 ? (maxX - ox) / dx : dx < -1e-4 ? (minX - ox) / dx : Infinity;
  const tz = dz > 1e-4 ? (maxZ - oz) / dz : dz < -1e-4 ? (minZ - oz) / dz : Infinity;
  return Math.max(0, Math.min(tx, tz));
}

export function findLotParcel(nearLots, b, f, nearSegs) {
  let best = null, bestArea = Infinity, bestDist2 = Infinity;
  for (let i = 0; i + 3 < nearLots.length; i += 4) {
    const cx = nearLots[i], cz = nearLots[i + 1], w = nearLots[i + 2], d = nearLots[i + 3];
    if (Math.abs(b.x - cx) <= w * 0.5 + 1.0 && Math.abs(b.z - cz) <= d * 0.5 + 1.0) {
      const area = w * d, d2 = (b.x - cx) ** 2 + (b.z - cz) ** 2;
      if (area < bestArea * 0.88 || (area <= bestArea * 1.12 && d2 < bestDist2)) { bestArea = area; bestDist2 = d2; best = { cx, cz, w, d }; }
    }
  }
  const hw = f.lotW * 0.5, hd = f.lotD * 0.5;
  let xMin = -(hw + 4.25), xMax = hw + 4.25, zMin = -(hd + 4.8), zMax = hd + 4.25, rawBackDist = hd + 4.8;
  let rawMinX = xMin, rawMaxX = xMax, rawMinZ = zMin, rawMaxZ = zMax;
  if (best) {
    const minX = best.cx - best.w * 0.5, maxX = best.cx + best.w * 0.5;
    const minZ = best.cz - best.d * 0.5, maxZ = best.cz + best.d * 0.5;
    const ox = clamp(b.x, minX, maxX), oz = clamp(b.z, minZ, maxZ);
    const lDist = rayToAabb(ox, oz, -f.cY, f.sY, minX, maxX, minZ, maxZ);
    const rDist = rayToAabb(ox, oz, f.cY, -f.sY, minX, maxX, minZ, maxZ);
    const fDist = rayToAabb(ox, oz, f.sY, f.cY, minX, maxX, minZ, maxZ);
    rawBackDist = rayToAabb(ox, oz, -f.sY, -f.cY, minX, maxX, minZ, maxZ);
    rawMinX = -Math.max(hw + 2.4, Math.min(lDist, hw + 14.0));
    rawMaxX = Math.max(hw + 2.4, Math.min(rDist, hw + 14.0));
    rawMinZ = -Math.max(hd + 2.6, Math.min(rawBackDist, hd + 58.0));
    rawMaxZ = Math.max(hd + 2.2, Math.min(fDist, hd + 12.0));
    xMin = -clamp(lDist, hw + 2.4, hw + 9.0);
    xMax = clamp(rDist, hw + 2.4, hw + 9.0);
    zMin = -clamp(rawBackDist, hd + 2.6, hd + 9.0);
    zMax = clamp(fDist, hd + 2.2, hd + 9.0);
  }
  const edgeHits = (lx, lz) => pointHitsRoad(nearSegs, ...toW(b.x, b.z, f.cY, f.sY, lx, lz), 0.9);
  while (zMax > hd + 1.3 && (edgeHits(0, zMax) || edgeHits(xMin * 0.6, zMax) || edgeHits(xMax * 0.6, zMax))) zMax -= 0.75;
  while (zMin < -(hd + 1.3) && (edgeHits(0, zMin) || edgeHits(xMin * 0.6, zMin) || edgeHits(xMax * 0.6, zMin))) zMin += 0.75;
  while (xMin < -(hw + 1.3) && (edgeHits(xMin, 0) || edgeHits(xMin, zMin * 0.6) || edgeHits(xMin, zMax * 0.6))) xMin += 0.75;
  while (xMax > hw + 1.3 && (edgeHits(xMax, 0) || edgeHits(xMax, zMin * 0.6) || edgeHits(xMax, zMax * 0.6))) xMax -= 0.75;
  return { xMin, xMax, zMin, zMax, rawMinX, rawMaxX, rawMinZ, rawMaxZ, matched: Boolean(best), rearDepth: Math.max(0, rawBackDist - hd), yardDepth: best ? Math.max(best.w, best.d) : (zMax - zMin) };
}

export function emitAdaStall(buckets, cx, cz, cY, sY, g, w, d, sx, sz0, sz1, addStop, stopAtZ1 = false) {
  const BLUE = [0.14, 0.38, 0.78], WHITE = [0.95, 0.95, 0.94], zm = (sz0 + sz1) * 0.5;
  const mk = (lx, lz, lift) => { const p = toW(cx, cz, cY, sY, lx, lz); return [p[0], sampleGridY(g, w, d, lx, lz) + lift, p[1]]; };
  const bx = 0.84, bz = Math.min(0.92, Math.abs(sz1 - sz0) * 0.24);
  pushQuad(buckets.paint, mk(sx - bx, zm - bz, 0.033), mk(sx - bx, zm + bz, 0.033), mk(sx + bx, zm + bz, 0.033), mk(sx + bx, zm - bz, 0.033), BLUE[0], BLUE[1], BLUE[2], 0.5, false);
  const fx = bx - 0.14, fz = bz - 0.14;
  pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, sx - fx, zm - fz, sx + fx, zm - fz, 0.055, 0.041, WHITE);
  pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, sx - fx, zm + fz, sx + fx, zm + fz, 0.055, 0.041, WHITE);
  pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, sx - fx, zm - fz, sx - fx, zm + fz, 0.055, 0.041, WHITE);
  pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, sx + fx, zm - fz, sx + fx, zm + fz, 0.055, 0.041, WHITE);
  pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, sx - 0.22, zm - 0.34, sx - 0.22, zm + 0.18, 0.07, 0.042, WHITE);
  pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, sx - 0.22, zm + 0.02, sx + 0.24, zm + 0.02, 0.07, 0.042, WHITE);
  pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, sx + 0.20, zm + 0.02, sx + 0.32, zm + 0.36, 0.065, 0.042, WHITE);
  if (addStop) {
    const zStop = stopAtZ1 ? sz1 - 0.72 : sz0 + 0.72;
    const wy = sampleGridY(g, w, d, sx, zStop);
    pushLocalBox(buckets.concrete, cx, cz, cY, sY, sx - 0.84, sx + 0.84, zStop - 0.09, zStop + 0.09, wy + 0.13, wy - 0.18, 0.73, 0.72, 0.69);
  }
}

export function emitStorefrontWalkway(buckets, cx, cz, cY, sY, g, w, d, spanW, isSegBlocked = null, zFrontEdge = null) {
  const halfSpan = Math.min(w * 0.5, spanW * 0.5), hd = d * 0.5;
  const zA = -hd - 2.10, zB = Number.isFinite(zFrontEdge) ? zFrontEdge : (-hd + 0.10), segs = 4;
  for (let i = 0; i < segs; i++) {
    const x0 = -halfSpan + (2 * halfSpan * i) / segs, x1 = -halfSpan + (2 * halfSpan * (i + 1)) / segs;
    if (isSegBlocked && isSegBlocked(x0, x1, zA, zB)) continue;
    const xm = (x0 + x1) * 0.5, wy = sampleGridY(g, w, d, xm, Math.max(-hd, zB)) + 0.13;
    pushLocalBox(buckets.concrete, cx, cz, cY, sY, x0, x1, zA, zB, wy, wy - 0.65, 0.72, 0.71, 0.68);
  }
}

export function emitUtilityPad(buckets, b, f, ty, nearSegs, buildings, selfIdx, isExtraBlocked = null, padY = NaN, findPavedTarget = null) {
  const hw = f.lotW * 0.5, hd = f.lotD * 0.5;
  const cands = [[hw - 1.9, -(hd + 2.40), 1.8, 1.4, 0], [-(hw - 1.9), -(hd + 2.40), 1.8, 1.4, 0], [hw + 2.40, -hd + 1.8, 1.4, 1.8, 1], [-(hw + 2.40), -hd + 1.8, 1.4, 1.8, -1]];
  for (let k = 0; k < cands.length; k++) {
    const [lx, lz, hx, hz, side] = cands[k];
    const probes = [[0, 0], [-hx, -hz], [-hx, hz], [hx, hz], [hx, -hz], [0, -hz], [0, hz], [-hx, 0], [hx, 0]];
    if (probes.some(p => { const wp = toW(b.x, b.z, f.cY, f.sY, lx + p[0], lz + p[1]); return pointHitsRoad(nearSegs, wp[0], wp[1], 1.75) || hitsAnyBuilding(buildings, selfIdx, wp[0], wp[1], 0.55) || (isExtraBlocked && isExtraBlocked(wp[0], wp[1])); })) continue;
    const c = toW(b.x, b.z, f.cY, f.sY, lx, lz), gY = sampleSafeY(ty, c[0], c[1]);
    if (Number.isFinite(padY) && Math.abs(gY - padY) > 1.8) continue;
    const py = gY + 0.14;
    const outDir = !side ? [-f.sY, -f.cY] : [side * f.cY, -side * f.sY];
    const startPt = !side ? toW(b.x, b.z, f.cY, f.sY, lx, lz - hz) : toW(b.x, b.z, f.cY, f.sY, lx + side * hx, lz);
    const target = findPavedTarget ? findPavedTarget(startPt, outDir) : null;
    pushLocalBox(buckets.concrete, b.x, b.z, f.cY, f.sY, lx - hx, lx + hx, lz - hz, lz + hz, py, py - 0.80, 0.68, 0.67, 0.64);
    if (!side) {
      if (!target) pushLocalBox(buckets.retaining, b.x, b.z, f.cY, f.sY, lx - 1.75, lx + 1.75, lz - 1.38, lz - 1.12, py + 0.36, py - 0.05, 0.44, 0.44, 0.45);
      const bz0 = target ? lz - 1.24 : lz + 1.05;
      for (const bx of [-1.55, 1.55]) pushLocalBox(buckets.paint, b.x, b.z, f.cY, f.sY, lx + bx - 0.10, lx + bx + 0.10, bz0, bz0 + 0.20, py + 1.05, py - 0.04, 0.95, 0.76, 0.12);
    } else {
      const rx0 = side > 0 ? lx + 1.12 : lx - 1.38, bx0 = target ? (side > 0 ? lx + 1.04 : lx - 1.24) : (side > 0 ? lx - 1.25 : lx + 1.05);
      if (!target) pushLocalBox(buckets.retaining, b.x, b.z, f.cY, f.sY, rx0, rx0 + 0.26, lz - 1.75, lz + 1.75, py + 0.36, py - 0.05, 0.44, 0.44, 0.45);
      for (const bz of [-1.55, 1.55]) pushLocalBox(buckets.paint, b.x, b.z, f.cY, f.sY, bx0, bx0 + 0.20, lz + bz - 0.10, lz + bz + 0.10, py + 1.05, py - 0.04, 0.95, 0.76, 0.12);
    }
    return {
      lx, lz, hx, hz, side, py, startPt, outDir, target,
      faceKey: !side ? 'back' : (side > 0 ? 'right' : 'left'),
      s0: !side ? lx - hx : lz - hz, s1: !side ? lx + hx : lz + hz, depth: (!side ? hz : hx) * 2
    };
  }
  return null;
}

export function pointInCorridors(corridors, x, z, extraPad = 0.15) {
  if (!corridors || !corridors.length) return false;
  for (let i = 0; i < corridors.length; i++) {
    const c = corridors[i], dx = c.x1 - c.x0, dz = c.z1 - c.z0, l2 = dx * dx + dz * dz;
    const t = l2 > 1e-4 ? clamp(((x - c.x0) * dx + (z - c.z0) * dz) / l2, 0, 1) : 0;
    const hw = (c.halfW || 1.25) + extraPad;
    if ((c.x0 + dx * t - x) ** 2 + (c.z0 + dz * t - z) ** 2 <= hw * hw) return true;
  }
  return false;
}

function isFenceSegBlocked(pa, pm, pb, b, padY, ty, nearSegs, buildings, corridors) {
  if (pointHitsRoad(nearSegs, pa[0], pa[1], 2.4) || pointHitsRoad(nearSegs, pm[0], pm[1], 2.4) || pointHitsRoad(nearSegs, pb[0], pb[1], 2.4)) return true;
  if (pointInCorridors(corridors, pa[0], pa[1]) || pointInCorridors(corridors, pm[0], pm[1]) || pointInCorridors(corridors, pb[0], pb[1])) return true;
  if (hitsAnyBuilding(buildings, -1, pa[0], pa[1], 0.45) || hitsAnyBuilding(buildings, -1, pm[0], pm[1], 0.45) || hitsAnyBuilding(buildings, -1, pb[0], pb[1], 0.45)) return true;
  if (isSteepForYard(ty, pa[0], pa[1], padY) || isSteepForYard(ty, pm[0], pm[1], padY) || isSteepForYard(ty, pb[0], pb[1], padY)) return true;
  const inX = (pm[0] + b.x) * 0.5, inZ = (pm[1] + b.z) * 0.5;
  if (isSteepForYard(ty, inX, inZ, padY)) return true;
  const segLen = Math.max(0.5, Math.hypot(pb[0] - pa[0], pb[1] - pa[1]));
  return Math.abs(ty(pb[0], pb[1]) - ty(pa[0], pa[1])) / segLen > 0.32;
}

function emitGatePost(buckets, wx, wz, f, y) {
  pushLocalBox(buckets.wood, wx, wz, f.cY, f.sY, -0.095, 0.095, -0.095, 0.095, y + 1.74, y - 0.26, 0.36, 0.24, 0.15);
  pushLocalBox(buckets.wood, wx, wz, f.cY, f.sY, -0.115, 0.115, -0.115, 0.115, y + 1.79, y + 1.73, 0.44, 0.31, 0.20);
}

function splitRunForGate(side, a, c, gateSpec) {
  if (!gateSpec || gateSpec.side !== side) return [[a, c]];
  const isX = side === 'back', v0 = isX ? a[0] : a[1], v1 = isX ? c[0] : c[1];
  const lo = Math.min(v0, v1), hi = Math.max(v0, v1), g0 = gateSpec.pos - gateSpec.halfW, g1 = gateSpec.pos + gateSpec.halfW;
  if (g1 <= lo + 0.4 || g0 >= hi - 0.4) return [[a, c]];
  const mk = v => (isX ? [v, a[1]] : [a[0], v]), out = [];
  if (v0 < v1) {
    if (g0 > v0 + 0.55) out.push([a, mk(g0)]);
    if (g1 < v1 - 0.55) out.push([mk(g1), c]);
  } else {
    if (g1 < v0 - 0.55) out.push([a, mk(g1)]);
    if (g0 > v1 + 0.55) out.push([mk(g0), c]);
  }
  return out;
}

function findParallelNeighborSideFence(b, f, a, c, list) {
  if (!list || !list.length) return null;
  const pa = toW(b.x, b.z, f.cY, f.sY, a[0], a[1]), pb = toW(b.x, b.z, f.cY, f.sY, c[0], c[1]);
  const dx = pb[0] - pa[0], dz = pb[1] - pa[1], len = Math.hypot(dx, dz);
  if (len < 1.2) return null;
  const ux = dx / len, uz = dz / len;
  for (let i = 0; i < list.length; i++) {
    const o = list[i];
    if (Math.abs(ux * o.ux + uz * o.uz) < 0.88 || Math.abs((pa[0] - o.ax) * -o.uz + (pa[1] - o.az) * o.ux) > 2.65) continue;
    const t0 = (pa[0] - o.ax) * o.ux + (pa[1] - o.az) * o.uz, t1 = (pb[0] - o.ax) * o.ux + (pb[1] - o.az) * o.uz;
    if (Math.min(Math.max(t0, t1), o.len) - Math.max(Math.min(t0, t1), 0) < 1.5) continue;
    return ((o.ax + o.bx) * 0.5 - b.x) * f.cY - ((o.az + o.bz) * 0.5 - b.z) * f.sY;
  }
  return null;
}

export function emitYardFences(buckets, b, f, parcel, padY, ty, nearSegs, buildings, corridors = null, gateSpec = null, emittedSideFences = null) {
  let fx0 = parcel.xMin + 0.22, fx1 = parcel.xMax - 0.22;
  const fzBack = parcel.zMin + 0.22, fzFront = Math.min(parcel.zMax - 0.35, f.lotD * 0.44);
  if (fx1 - fx0 < 3.0 || fzFront - fzBack < 2.2) return false;
  const snapL = !parcel.steepLeft && gateSpec?.side !== 'left' ? findParallelNeighborSideFence(b, f, [fx0, fzFront], [fx0, fzBack], emittedSideFences) : null;
  const snapR = !parcel.steepRight && gateSpec?.side !== 'right' ? findParallelNeighborSideFence(b, f, [fx1, fzBack], [fx1, fzFront], emittedSideFences) : null;
  if (snapL !== null && Math.abs(snapL - fx0) <= 2.8) fx0 = snapL;
  if (snapR !== null && Math.abs(snapR - fx1) <= 2.8) fx1 = snapR;
  const rawRuns = [];
  if (!parcel.steepLeft && snapL === null) rawRuns.push(['left', [fx0, fzFront], [fx0, fzBack]]);
  if (!parcel.steepBack) rawRuns.push(['back', [fx0, fzBack], [fx1, fzBack]]);
  if (!parcel.steepRight && snapR === null) rawRuns.push(['right', [fx1, fzBack], [fx1, fzFront]]);
  const runs = [];
  for (const [side, a, c] of rawRuns) for (const sub of splitRunForGate(side, a, c, gateSpec)) runs.push([side, sub[0], sub[1]]);
  const jBase = (hash01(b.x * 0.71, b.z * 1.13) - 0.5) * 0.04, gateEnds = [];
  let emitted = 0;
  for (let r = 0; r < runs.length; r++) {
    const [side, a, c] = runs[r], runLen = Math.hypot(c[0] - a[0], c[1] - a[1]);
    if (runLen < 0.75) continue;
    const segs = Math.max(1, Math.ceil(runLen / 2.6));
    let lastEndPosted = false, runEmitted = 0;
    for (let s = 0; s < segs; s++) {
      const t0 = s / segs, t1 = (s + 1) / segs, pa = toW(b.x, b.z, f.cY, f.sY, a[0] + (c[0] - a[0]) * t0, a[1] + (c[1] - a[1]) * t0);
      const pb = toW(b.x, b.z, f.cY, f.sY, a[0] + (c[0] - a[0]) * t1, a[1] + (c[1] - a[1]) * t1), pm = [(pa[0] + pb[0]) * 0.5, (pa[1] + pb[1]) * 0.5];
      if (isFenceSegBlocked(pa, pm, pb, b, padY, ty, nearSegs, buildings, corridors)) { lastEndPosted = false; continue; }
      const ya = ty(pa[0], pa[1]), yb = ty(pb[0], pb[1]), ym = ty(pm[0], pm[1]), j = jBase + ((s & 1) ? 0.014 : -0.014);
      pushWallBox(buckets.wood, pa[0], pa[1], Math.min(ya, ym) - 0.26, ya + 1.55, pb[0], pb[1], Math.min(yb, ym) - 0.26, yb + 1.55, 0.045, 0.48 + j, 0.33 + j * 0.7, 0.21 + j * 0.5, 0.55, true);
      if (!lastEndPosted) pushLocalBox(buckets.wood, pa[0], pa[1], f.cY, f.sY, -0.075, 0.075, -0.075, 0.075, ya + 1.63, ya - 0.22, 0.39, 0.27, 0.17);
      pushLocalBox(buckets.wood, pb[0], pb[1], f.cY, f.sY, -0.075, 0.075, -0.075, 0.075, yb + 1.63, yb - 0.22, 0.39, 0.27, 0.17);
      if (gateSpec && side === gateSpec.side) gateEnds.push(pa, pb);
      lastEndPosted = true; emitted++; runEmitted++;
    }
    if (runEmitted > 0 && emittedSideFences && (side === 'left' || side === 'right')) {
      const wa = toW(b.x, b.z, f.cY, f.sY, a[0], a[1]), wb = toW(b.x, b.z, f.cY, f.sY, c[0], c[1]), dx = wb[0] - wa[0], dz = wb[1] - wa[1], wl = Math.hypot(dx, dz);
      if (wl >= 1.2) emittedSideFences.push({ ax: wa[0], az: wa[1], bx: wb[0], bz: wb[1], ux: dx / wl, uz: dz / wl, len: wl });
    }
  }
  if (emitted > 0 && gateSpec && gateEnds.length) {
    const isX = gateSpec.side === 'back', fix = gateSpec.side === 'back' ? fzBack : (gateSpec.side === 'left' ? fx0 : fx1);
    for (const sgn of [-1, 1]) {
      const gp = toW(b.x, b.z, f.cY, f.sY, isX ? gateSpec.pos + sgn * gateSpec.halfW : fix, isX ? fix : gateSpec.pos + sgn * gateSpec.halfW);
      if (!pointInCorridors(corridors, gp[0], gp[1], 0.18) && gateEnds.some(e => (e[0] - gp[0]) ** 2 + (e[1] - gp[1]) ** 2 <= 0.18)) {
        emitGatePost(buckets, gp[0], gp[1], f, ty(gp[0], gp[1]));
      }
    }
  }
  return emitted > 0;
}

export function makeSurfaceTexture(THREE, kind) {
  if (typeof document === 'undefined' || !document.createElement) return null;
  const c = document.createElement('canvas'); c.width = 128; c.height = 128;
  const ctx = c.getContext?.('2d'); if (!ctx) return null;
  const isA = kind === 'asphalt', isS = kind === 'stone', isW = kind === 'wood';
  ctx.fillStyle = isW ? '#d8d2c8' : '#dcdcdc'; ctx.fillRect(0, 0, 128, 128);
  let seed = isA ? 191 : (isS ? 373 : (isW ? 521 : 97));
  const rnd = () => { seed = (seed * 1664525 + 1013904223) >>> 0; return seed / 4294967296; };
  if (isW) {
    for (let i = 0; i < 420; i++) {
      const s = 182 + Math.floor(rnd() * 58);
      ctx.fillStyle = `rgb(${s},${s - 4},${s - 10})`; ctx.fillRect(Math.floor(rnd() * 128), Math.floor(rnd() * 128), 2, 14 + Math.floor(rnd() * 18));
    }
    ctx.strokeStyle = 'rgba(72,58,44,0.42)'; ctx.lineWidth = 1.5;
    for (let x = 0; x < 128; x += 16) { ctx.beginPath(); ctx.moveTo(x, 0); ctx.lineTo(x, 128); ctx.stroke(); }
    ctx.fillStyle = 'rgba(78,64,50,0.18)'; ctx.fillRect(0, 26, 128, 6); ctx.fillRect(0, 96, 128, 6);
  } else {
    const step = isS ? 22 : 32;
    for (let i = 0; i < 850; i++) {
      const s = (isA ? 170 : 196) + Math.floor(rnd() * (isA ? 75 : 52));
      ctx.fillStyle = `rgb(${s},${s},${s})`; ctx.fillRect(Math.floor(rnd() * 128), Math.floor(rnd() * 128), isA ? 2 : 3, 2);
    }
    ctx.strokeStyle = isS ? 'rgba(65,65,70,0.42)' : 'rgba(95,95,95,0.16)'; ctx.lineWidth = isS ? 2 : 1;
    for (let y = 0; y < 128; y += step) {
      ctx.beginPath(); ctx.moveTo(0, y); ctx.lineTo(128, y); ctx.stroke();
      for (let x = (Math.floor(y / step) % 2) * (step >> 1); x < 128; x += step * 2) { ctx.beginPath(); ctx.moveTo(x, y); ctx.lineTo(x, y + step); ctx.stroke(); }
    }
  }
  const tex = new THREE.CanvasTexture(c); tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
  if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
  return tex;
}

export function createLotMaterials(THREE) {
  const cTex = makeSurfaceTexture(THREE, 'concrete'), aTex = makeSurfaceTexture(THREE, 'asphalt');
  const sTex = makeSurfaceTexture(THREE, 'stone'), wTex = makeSurfaceTexture(THREE, 'wood');
  const mk = (map, r, off) => new THREE.MeshStandardMaterial({ color: 0xffffff, map: map || null, vertexColors: true, roughness: r, metalness: 0.03, polygonOffset: off !== 0, polygonOffsetFactor: off, polygonOffsetUnits: off });
  return {
    mats: { concrete: mk(cTex, 0.90, -3), retaining: mk(sTex, 0.95, 0), asphalt: mk(aTex, 0.92, -3), paint: mk(null, 0.78, -5), lawn: mk(cTex, 0.96, -2), mulch: mk(aTex, 0.98, -2), wood: mk(wTex, 0.92, 0) },
    textures: [cTex, aTex, sTex, wTex].filter(Boolean)
  };
}

export function emitPlanterIsland(buckets, cx, cz, cY, sY, w, d, g, ix, zm) {
  const gy = sampleGridY(g, w, d, ix, zm), hx = 0.80, hz = 2.10, cw = 0.16;
  const curb = (a, b, c, e) => pushLocalBox(buckets.concrete, cx, cz, cY, sY, a, b, c, e, gy + 0.18, gy - 0.18, 0.72, 0.71, 0.68);
  curb(ix - hx, ix - hx + cw, zm - hz, zm + hz); curb(ix + hx - cw, ix + hx, zm - hz, zm + hz);
  curb(ix - hx + cw, ix + hx - cw, zm - hz, zm - hz + cw); curb(ix - hx + cw, ix + hx - cw, zm + hz - cw, zm + hz);
  pushLocalBox(buckets.mulch, cx, cz, cY, sY, ix - hx + cw, ix + hx - cw, zm - hz + cw, zm + hz - cw, gy + 0.13, gy - 0.15, 0.25, 0.16, 0.10);
  pushLocalBox(buckets.lawn, cx, cz, cY, sY, ix - 0.44, ix + 0.44, zm - 1.56, zm + 1.56, gy + 0.66, gy + 0.09, 0.13, 0.28, 0.11);
  pushLocalBox(buckets.lawn, cx, cz, cY, sY, ix - 0.34, ix + 0.34, zm - 1.40, zm + 1.40, gy + 0.78, gy + 0.63, 0.15, 0.31, 0.12);
}

export function planInteriorCarParkBays(w, d) {
  const innerSpan = d - 11.5;
  if (innerSpan < 19.5 || w < 17.0) return null;
  const nBays = innerSpan >= 44.8 ? Math.floor((innerSpan - 7.2) / 18.8) : 1;
  const islandW = innerSpan >= 21.5 ? 1.6 : 1.5;
  const stallLen = innerSpan >= 22.0 ? 5.0 : clamp((innerSpan - islandW - 9.0) * 0.5, 4.5, 5.0);
  const bayD = islandW + stallLen * 2, aisleD = (innerSpan - nBays * bayD) / (nBays + 1);
  const endAisle = w >= 22.0 ? 7.2 : clamp((w - 6.0) * 0.5, 4.8, 7.2);
  const stallW = 3.05, nStalls = Math.floor((w - endAisle * 2 - 0.4) / stallW);
  if (nStalls < 2) return null;
  const bayHalfW = nStalls * stallW * 0.5, bays = [], aisles = [];
  let cursor = -d * 0.5 + 5.75;
  for (let i = 0; i < nBays; i++) {
    aisles.push(cursor + aisleD * 0.5);
    cursor += aisleD;
    bays.push(cursor + bayD * 0.5);
    cursor += bayD;
  }
  aisles.push(cursor + aisleD * 0.5);
  return { bays, aisles, islandW, stallLen, stallW, nStalls, bayX0: -bayHalfW, bayX1: bayHalfW, aisleD, endAisle };
}

export function emitMedianIsland(buckets, cx, cz, cY, sY, w, d, g, x0, x1, zc, halfW, poleXs) {
  const span = x1 - x0, cw = 0.18, segs = clamp(Math.ceil(span / 4.2), 2, 10);
  for (let i = 0; i < segs; i++) {
    const a = x0 + (span * i) / segs, b = x0 + (span * (i + 1)) / segs, xm = (a + b) * 0.5;
    const gy = sampleGridY(g, w, d, xm, zc);
    pushLocalBox(buckets.concrete, cx, cz, cY, sY, a, b, zc - halfW, zc - halfW + cw, gy + 0.18, gy - 0.18, 0.66, 0.65, 0.62);
    pushLocalBox(buckets.concrete, cx, cz, cY, sY, a, b, zc + halfW - cw, zc + halfW, gy + 0.18, gy - 0.18, 0.66, 0.65, 0.62);
    if (i === 0) pushLocalBox(buckets.concrete, cx, cz, cY, sY, a, a + cw, zc - halfW + cw, zc + halfW - cw, gy + 0.18, gy - 0.18, 0.66, 0.65, 0.62);
    if (i === segs - 1) pushLocalBox(buckets.concrete, cx, cz, cY, sY, b - cw, b, zc - halfW + cw, zc + halfW - cw, gy + 0.18, gy - 0.18, 0.66, 0.65, 0.62);
    const ix0 = i === 0 ? a + cw : a, ix1 = i === segs - 1 ? b - cw : b;
    pushLocalBox(buckets.mulch, cx, cz, cY, sY, ix0, ix1, zc - halfW + cw, zc + halfW - cw, gy + 0.13, gy - 0.14, 0.24, 0.16, 0.10);
    pushLocalBox(buckets.lawn, cx, cz, cY, sY, ix0, ix1, zc - halfW + cw + 0.06, zc + halfW - cw - 0.06, gy + 0.15, gy + 0.11, 0.15, 0.25, 0.10);
    const nearPole = poleXs && poleXs.some(px => Math.abs(px - xm) < 1.15);
    if (!nearPole && ix1 - ix0 >= 1.2) {
      const pad = 0.28, sh = 0.54 + hash01(cx + xm, cz + zc) * 0.18;
      pushLocalBox(buckets.lawn, cx, cz, cY, sY, ix0 + pad, ix1 - pad, zc - 0.40, zc + 0.40, gy + sh, gy + 0.12, 0.12, 0.25, 0.09);
      pushLocalBox(buckets.lawn, cx, cz, cY, sY, ix0 + pad + 0.12, ix1 - pad - 0.12, zc - 0.28, zc + 0.28, gy + sh + 0.13, gy + sh - 0.04, 0.14, 0.28, 0.10);
    }
  }
}

export function emitCarParkLightPole(buckets, cx, cz, cY, sY, w, d, g, px, pz) {
  const gy = sampleGridY(g, w, d, px, pz);
  const bx = (bkt, x0, x1, z0, z1, y1, y0, r, gr, bl) => pushLocalBox(bkt, cx, cz, cY, sY, x0, x1, z0, z1, gy + y1, gy + y0, r, gr, bl);
  bx(buckets.concrete, px - 0.28, px + 0.28, pz - 0.28, pz + 0.28, 0.85, -0.15, 0.70, 0.69, 0.66);
  bx(buckets.concrete, px - 0.24, px + 0.24, pz - 0.24, pz + 0.24, 0.92, 0.84, 0.74, 0.73, 0.70);
  bx(buckets.retaining, px - 0.09, px + 0.09, pz - 0.09, pz + 0.09, 6.40, 0.85, 0.16, 0.18, 0.20);
  bx(buckets.retaining, px - 0.07, px + 0.07, pz - 1.35, pz + 1.35, 6.32, 6.18, 0.15, 0.17, 0.19);
  for (const sgn of [-1, 1]) {
    const lz = pz + sgn * 1.15;
    bx(buckets.retaining, px - 0.24, px + 0.24, lz - 0.34, lz + 0.34, 6.27, 6.13, 0.14, 0.16, 0.18);
    bx(buckets.paint, px - 0.20, px + 0.20, lz - 0.30, lz + 0.30, 6.13, 6.09, 1.0, 0.95, 0.80);
    const bot = [toW(cx, cz, cY, sY, px - 0.20, lz - 0.30), toW(cx, cz, cY, sY, px - 0.20, lz + 0.30), toW(cx, cz, cY, sY, px + 0.20, lz + 0.30), toW(cx, cz, cY, sY, px + 0.20, lz - 0.30)].map(p => [p[0], gy + 6.088, p[1]]);
    pushQuad(buckets.paint, bot[0], bot[3], bot[2], bot[1], 1.0, 0.97, 0.84, 0.5, false);
  }
}

function emitFrontShrubBeds(buckets, b, f, ty, nearSegs, stairBox, frontageVariant = 0, planterObbsOut = null, corridors = null) {
  const padM = f.padMargin ?? 0.48, bedZ0 = f.lotD * 0.5 + padM + 0.08, bedZ1 = bedZ0 + 1.35, bedOut = Math.max(2.1, f.lotW * 0.42);
  const sides = frontageVariant === 1 ? [1] : (frontageVariant === 2 ? [-1] : [-1, 1]);
  for (const sgn of sides) {
    let bx0 = sgn < 0 ? -bedOut : 1.25, bx1 = sgn < 0 ? -1.25 : bedOut;
    if (stairBox && bedZ0 < stairBox.z1 + 0.25 && bedZ1 > stairBox.z0 - 0.25) {
      if (sgn < 0) bx1 = Math.min(bx1, stairBox.x0 - 0.22);
      else bx0 = Math.max(bx0, stairBox.x1 + 0.22);
    }
    if (frontageVariant === 1 && bx1 - bx0 > 1.7) bx0 = bx1 - 1.55;
    if (bx1 <= bx0 + 0.55) continue;
    const zMid = (bedZ0 + bedZ1) * 0.5, mc = toW(b.x, b.z, f.cY, f.sY, (bx0 + bx1) * 0.5, zMid), by = ty(mc[0], mc[1]);
    if (pointHitsRoad(nearSegs, mc[0], mc[1], 1.5)) continue;
    if (corridors && [bx0, (bx0 + bx1) * 0.5, bx1].some(lx => { const w = toW(b.x, b.z, f.cY, f.sY, lx, zMid); return pointInCorridors(corridors, w[0], w[1], 0.50); })) continue;
    if (planterObbsOut) {
      const zEnd = frontageVariant === 2 ? (bedZ0 + 0.46) : bedZ1;
      const pc = toW(b.x, b.z, f.cY, f.sY, (bx0 + bx1) * 0.5, (bedZ0 + zEnd) * 0.5);
      planterObbsOut.push({ cx: pc[0], cz: pc[1], cos: f.cY, sin: f.sY, halfW: (bx1 - bx0) * 0.5 + 0.35, halfD: (zEnd - bedZ0) * 0.5 + 0.35, isPlanter: true });
    }
    if (frontageVariant === 2) {
      pushLocalBox(buckets.retaining, b.x, b.z, f.cY, f.sY, bx0, bx1, bedZ0, bedZ0 + 0.42, by + 0.22, by - 0.45, 0.54, 0.31, 0.23);
      pushLocalBox(buckets.concrete, b.x, b.z, f.cY, f.sY, bx0 - 0.04, bx1 + 0.04, bedZ0 - 0.04, bedZ0 + 0.46, by + 0.28, by + 0.20, 0.74, 0.67, 0.57);
      continue;
    }
    pushLocalBox(buckets.mulch, b.x, b.z, f.cY, f.sY, bx0, bx1, bedZ0, bedZ1, by + 0.12, by - 0.55, 0.28, 0.18, 0.11);
    const pad = (bx1 - bx0) >= 0.7 ? 0.15 : 0.08, hx0 = bx0 + pad, hx1 = bx1 - pad, hz0 = bedZ0 + 0.22, hz1 = bedZ1 - 0.22;
    const span = hx1 - hx0, nShrub = span >= 2.2 ? 3 : (span >= 1.3 ? 2 : 1), mTop = by + 0.12;
    const baseH = 0.55 + hash01(b.x + sgn * 3.7, b.z - 2.3) * 0.12;
    pushLocalBox(buckets.lawn, b.x, b.z, f.cY, f.sY, hx0, hx1, hz0, hz1, mTop + baseH * 0.68, mTop - 0.04, 0.12, 0.27, 0.10);
    for (let k = 0; k < nShrub; k++) {
      const sx0 = hx0 + (span * k) / nShrub + 0.07, sx1 = hx0 + (span * (k + 1)) / nShrub - 0.07;
      const sh = clamp(0.55 + hash01(b.x + k * 5.3 + sgn * 2.1, b.z + k * 3.1) * 0.23, 0.55, 0.78);
      if (sx1 > sx0 + 0.12) pushLocalBox(buckets.lawn, b.x, b.z, f.cY, f.sY, sx0, sx1, hz0 + 0.11, hz1 - 0.11, mTop + sh, mTop + baseH * 0.62, 0.14, 0.30, 0.11);
    }
  }
}

export function emitResidentialLawnAndBeds(buckets, b, f, parcel, padY, ty, nearSegs, stairBox, skipFrontBeds = false, corridors = null, frontageVariant = 0, planterObbsOut = null) {
  if (!skipFrontBeds) emitFrontShrubBeds(buckets, b, f, ty, nearSegs, stairBox, frontageVariant, planterObbsOut, corridors);
}

export function tryDrivewayPath(p0, p1, road, buildings, selfIdx, nearSegs) {
  const r = (nearSegs && nearestRoad(nearSegs, p1[0], p1[1], 36)) || road;
  if (!r) return null;
  const rdx = r.bx - r.ax, rdz = r.bz - r.az, rLenSq = rdx * rdx + rdz * rdz;
  const rt = rLenSq > 1e-4 ? clamp(((p1[0] - r.ax) * rdx + (p1[1] - r.az) * rdz) / rLenSq, 0, 1) : 0;
  const rcx = r.ax + rdx * rt, rcz = r.az + rdz * rt;
  const vx = rcx - p1[0], vz = rcz - p1[1], d = Math.hypot(vx, vz), reach = d - (Math.max(2.4, r.hw) + 0.05);
  if (d < 1e-3 || reach < 0.6 || reach > 30.0) return null;
  const p2 = [p1[0] + (vx / d) * reach, p1[1] + (vz / d) * reach];
  const totalLen = Math.hypot(p1[0] - p0[0], p1[1] - p0[1]) + reach;
  const steps = clamp(Math.ceil(totalLen / 1.8), 6, 16), dPts = [];
  for (let i = 0; i <= steps; i++) {
    const t = i / steps, u = 1 - t;
    const wx = u * u * p0[0] + 2 * u * t * p1[0] + t * t * p2[0];
    const wz = u * u * p0[1] + 2 * u * t * p1[1] + t * t * p2[1];
    if (hitsAnyBuilding(buildings, selfIdx, wx, wz, 0.70)) return null;
    if (i >= 1 && selfIdx >= 0 && buildings[selfIdx] && pointHitsBuilding(buildings[selfIdx], wx, wz, 0.20)) return null;
    dPts.push([wx, wz]);
  }
  return { pts: dPts, reach, road: r, p0, p1, p2 };
}
