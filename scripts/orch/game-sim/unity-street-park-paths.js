/* unity-street-park-paths.js - Pocket-park walkway extension onto actual curved
   roadside sidewalks (realRoadMesh ZRM1 sidewalk sampling) and flush-graded stone paths. */

function probeSidewalkTop(roadSampler, x, z, ty) {
  const y = roadSampler?.sampleSidewalkY ? roadSampler.sampleSidewalkY(x, z) : NaN;
  if (!Number.isFinite(y)) return NaN;
  if (typeof ty === 'function' && y < ty(x, z) - 0.35) return NaN;
  return y;
}

function isTrueAsphalt(roadSampler, x, z) {
  const sw = roadSampler?.sampleSidewalkY ? roadSampler.sampleSidewalkY(x, z) : NaN;
  if (Number.isFinite(sw)) return false;
  const sf = roadSampler?.surfaceBaryY ? roadSampler.surfaceBaryY(x, z) : NaN;
  return Number.isFinite(sf);
}

export function extendParkPathToSidewalk(px, pz, ux, uz, len, hitsRoad, roadSampler = null, pathHalf = 1.15, ty = null) {
  const nx = -uz * pathHalf, nz = ux * pathHalf;
  if (roadSampler?.sampleSidewalkY) {
    let best = null, bestHits = 0, firstSwD = NaN, firstFullD = NaN;
    const dMin = Math.max(6.0, len - 5.5), dMax = len + 6.5;
    for (let d = dMin; d <= dMax; d += 0.20) {
      const ex = px + ux * d, ez = pz + uz * d;
      if (isTrueAsphalt(roadSampler, ex, ez)
        || isTrueAsphalt(roadSampler, ex - nx * 0.92, ez - nz * 0.92)
        || isTrueAsphalt(roadSampler, ex + nx * 0.92, ez + nz * 0.92)) break;
      const swC = probeSidewalkTop(roadSampler, ex, ez, ty);
      const swL = probeSidewalkTop(roadSampler, ex - nx, ez - nz, ty);
      const swR = probeSidewalkTop(roadSampler, ex + nx, ez + nz, ty);
      const hits = (Number.isFinite(swC) ? 1 : 0) + (Number.isFinite(swL) ? 1 : 0) + (Number.isFinite(swR) ? 1 : 0);
      if (hits === 0) continue;
      if (!Number.isFinite(firstSwD)) firstSwD = d;
      if (hits === 3 && !Number.isFinite(firstFullD)) firstFullD = d;
      const refY = Number.isFinite(swC) ? swC : (Number.isFinite(swL) ? swL : swR);
      if (hits >= bestHits) {
        bestHits = hits;
        best = {
          len: d, onSidewalk: true, swY: refY,
          swYL: Number.isFinite(swL) ? swL : refY,
          swYR: Number.isFinite(swR) ? swR : refY
        };
      }
      if (hits === 3 && Number.isFinite(firstFullD) && d - firstFullD >= 0.45) break;
      if (bestHits >= 2 && d - firstSwD >= 1.25) break;
    }
    if (best && bestHits >= 2) return best;
    if (roadSampler.hasDeckMesh) return null;
  }
  let el = len;
  for (let s = 0; s < 12; s++) {
    const nl = el + 0.20, ex = px + ux * nl, ez = pz + uz * nl;
    if (hitsRoad(ex, ez, 0.35) || hitsRoad(ex - nx, ez - nz, 0.08) || hitsRoad(ex + nx, ez + nz, 0.08)) break;
    el = nl;
  }
  return { len: el, onSidewalk: false, swY: NaN, swYL: NaN, swYR: NaN };
}

export function emitParkWalkway(st, px, pz, path, startD, pathHalf, ty, pushQuad) {
  const { ux, uz, len, onSidewalk, swY, swYL, swYR } = path;
  const endD = Math.max(startD + 1.0, len), steps = Math.max(4, Math.ceil((endD - startD) / 1.15));
  const nx = -uz * pathHalf, nz = ux * pathHalf, lift = 0.12;
  const xs = new Float64Array(steps + 1), zs = new Float64Array(steps + 1);
  const yL = new Float64Array(steps + 1), yR = new Float64Array(steps + 1);
  for (let k = 0; k <= steps; k++) {
    const d = startD + ((endD - startD) * k) / steps, cx = px + ux * d, cz = pz + uz * d;
    xs[k] = cx; zs[k] = cz;
    const gL = ty(cx - nx, cz - nz), gC = ty(cx, cz), gR = ty(cx + nx, cz + nz);
    const l0 = Math.max(gL, gC - 0.03) + lift, r0 = Math.max(gR, gC - 0.03) + lift;
    const need = Math.max(0, gC + lift - (l0 + r0) * 0.5);
    yL[k] = l0 + need; yR[k] = r0 + need;
  }
  for (let k = 0; k < steps; k++) {
    const mx = (xs[k] + xs[k + 1]) * 0.5, mz = (zs[k] + zs[k + 1]) * 0.5;
    const dL = Math.max(0, ty(mx - nx, mz - nz) + lift - (yL[k] + yL[k + 1]) * 0.5);
    const dR = Math.max(0, ty(mx + nx, mz + nz) + lift - (yR[k] + yR[k + 1]) * 0.5);
    yL[k] += dL; yL[k + 1] += dL; yR[k] += dR; yR[k + 1] += dR;
    const dC = Math.max(0, ty(mx, mz) + lift - Math.min((yR[k] + yL[k + 1]) * 0.5, (yL[k] + yR[k + 1]) * 0.5));
    yL[k] += dC; yR[k] += dC; yL[k + 1] += dC; yR[k + 1] += dC;
  }
  for (let k = 1; k < steps; k++) {
    yL[k] = Math.max(yL[k], (yL[k - 1] + 2 * yL[k] + yL[k + 1]) * 0.25);
    yR[k] = Math.max(yR[k], (yR[k - 1] + 2 * yR[k] + yR[k + 1]) * 0.25);
  }
  if (onSidewalk && Number.isFinite(swY)) {
    const tgtL = (Number.isFinite(swYL) ? swYL : swY) + 0.015;
    const tgtR = (Number.isFinite(swYR) ? swYR : swY) + 0.015;
    for (let k = 1; k <= steps; k++) {
      const distEnd = endD - (startD + ((endD - startD) * k) / steps);
      if (distEnd > 2.6) continue;
      const t = 1 - distEnd / 2.6, u = t * t * (3 - 2 * t);
      if (k === steps) { yL[k] = tgtL; yR[k] = tgtR; }
      else {
        yL[k] = Math.max(yL[k] + (tgtL - yL[k]) * u, ty(xs[k] - nx, zs[k] - nz) + 0.04);
        yR[k] = Math.max(yR[k] + (tgtR - yR[k]) * u, ty(xs[k] + nx, zs[k] + nz) + 0.04);
      }
    }
  }
  const skirt = (a, b) => pushQuad(st, a, [a[0], a[1] - 0.45, a[2]], [b[0], b[1] - 0.45, b[2]], b, 0.45, 0.44, 0.41, 0.4, 0.88);
  let prevL = [xs[0] - nx, yL[0], zs[0] - nz], prevR = [xs[0] + nx, yR[0], zs[0] + nz];
  skirt(prevL, prevR);
  for (let k = 1; k <= steps; k++) {
    const pL = [xs[k] - nx, yL[k], zs[k] - nz], pR = [xs[k] + nx, yR[k], zs[k] + nz];
    pushQuad(st, prevR, pR, pL, prevL, 0.65, 0.62, 0.55, 0.28, 1);
    skirt(prevR, pR); skirt(pL, prevL);
    prevL = pL; prevR = pR;
  }
  if (!onSidewalk) skirt(prevR, prevL);
}

function clampVal(v, lo, hi) { return Math.max(lo, Math.min(hi, v)); }

function nearestCarParkEdgePoint(cp, px, pz) {
  const cY = Math.cos(cp.yaw), sY = Math.sin(cp.yaw);
  const dx = px - cp.cx, dz = pz - cp.cz;
  const lx = dx * cY - dz * sY, lz = dx * sY + dz * cY;
  const hw = Math.max(1.5, cp.halfW), hd = Math.max(1.5, cp.halfD);
  const cx = clampVal(lx, -hw, hw), cz = clampVal(lz, -hd, hd);
  let ex = cx, ez = cz;
  if (Math.abs(lx) < hw && Math.abs(lz) < hd) {
    if (hw - Math.abs(lx) < hd - Math.abs(lz)) ex = lx >= 0 ? hw : -hw;
    else ez = lz >= 0 ? hd : -hd;
  }
  const wx = cp.cx + ex * cY + ez * sY, wz = cp.cz - ex * sY + ez * cY;
  return { x: wx, z: wz, dist: Math.hypot(wx - px, wz - pz) };
}

function hitsAnyObb(obbs, x, z, pad = 0) {
  if (!Array.isArray(obbs) || !obbs.length) return false;
  for (let i = 0; i < obbs.length; i++) {
    const o = obbs[i]; if (!o) continue;
    const dx = x - o.cx, dz = z - o.cz;
    const c = Number.isFinite(o.cos) ? o.cos : Math.cos(o.yaw || 0);
    const s = Number.isFinite(o.sin) ? o.sin : Math.sin(o.yaw || 0);
    if (Math.abs(dx * c - dz * s) <= (o.halfW || 0) + pad && Math.abs(dx * s + dz * c) <= (o.halfD || 0) + pad) return true;
  }
  return false;
}

function collectCarParkEdgeCandidates(cp, px, pz) {
  const cY = Math.cos(cp.yaw), sY = Math.sin(cp.yaw), dx = px - cp.cx, dz = pz - cp.cz;
  const lx = dx * cY - dz * sY, lz = dx * sY + dz * cY;
  const hw = Math.max(1.5, cp.halfW), hd = Math.max(1.5, cp.halfD);
  const out = [nearestCarParkEdgePoint(cp, px, pz)];
  const pushLocal = (ex, ez) => {
    const wx = cp.cx + ex * cY + ez * sY, wz = cp.cz - ex * sY + ez * cY;
    out.push({ x: wx, z: wz, dist: Math.hypot(wx - px, wz - pz) });
  };
  const sampleZEdge = ez => {
    const m = Math.min(2.0, hw * 0.25), n = Math.max(2, Math.ceil((hw * 2 - m * 2) / 2.2));
    for (let k = 0; k <= n; k++) pushLocal(-hw + m + ((hw * 2 - m * 2) * k) / n, ez);
  };
  const sampleXEdge = ex => {
    const m = Math.min(2.0, hd * 0.25), n = Math.max(2, Math.ceil((hd * 2 - m * 2) / 2.2));
    for (let k = 0; k <= n; k++) pushLocal(ex, -hd + m + ((hd * 2 - m * 2) * k) / n);
  };
  const zFacing = Math.abs(lz) - hd >= Math.abs(lx) - hw;
  if (zFacing) sampleZEdge(lz >= 0 ? hd : -hd); else sampleXEdge(lx >= 0 ? hw : -hw);
  if (Math.abs(lx) > hw * 0.60 && Math.abs(lz) > hd * 0.60) {
    if (zFacing) sampleXEdge(lx >= 0 ? hw : -hw); else sampleZEdge(lz >= 0 ? hd : -hd);
  }
  return out.sort((a, b) => a.dist - b.dist);
}

function isCarParkEntryClear(edge, ux, uz, planterObbs, cars) {
  const { x, z } = edge;
  if (hitsAnyObb(planterObbs, x, z, 2.65)) return false;
  if (hitsAnyObb(planterObbs, x + ux * 1.8, z + uz * 1.8, 1.85)) return false;
  if (hitsAnyObb(planterObbs, x - ux * 1.4, z - uz * 1.4, 2.05)) return false;
  if (!edge.isCrossingAnchor && (cars?.nearParkedCar?.(x, z, 2.65) || cars?.nearParkedCar?.(x + ux * 1.6, z + uz * 1.6, 2.20))) return false;
  return true;
}

function isLawnClearToCarPark(px, pz, ux, uz, len, sp, corridors, ty, sea, planterObbs = null) {
  let prevY = ty(px + ux * 5.2, pz + uz * 5.2);
  for (let d = 6.2; d <= len - 1.2; d += 1.2) {
    const wx = px + ux * d, wz = pz + uz * d, wy = ty(wx, wz);
    if (Math.abs(wy - prevY) > 0.28 || wy <= sea + 0.4) return false;
    prevY = wy;
    if (sp.hitsBldg(wx, wz, 2.2) || sp.hitsRoad(wx, wz, 1.35) || hitsAnyObb(planterObbs, wx, wz, 1.95)) return false;
    if (corridors && corridors.some(c => {
      if (!c) return false;
      const sx = c.x1 - c.x0, sz = c.z1 - c.z0, l2 = sx * sx + sz * sz;
      const t = l2 > 1e-4 ? clampVal(((wx - c.x0) * sx + (wz - c.z0) * sz) / l2, 0, 1) : 0;
      const mx = c.x0 + sx * t, mz = c.z0 + sz * t;
      return (wx - mx) ** 2 + (wz - mz) ** 2 < ((c.halfW || 2.5) + 0.65) ** 2;
    })) return false;
  }
  return true;
}

export function traceParkToCarParkPath(px, pz, cpBounds, sp, corridors, ty, sea, existingPaths, planterObbs = null, cars = null, crossingAnchors = null) {
  if (!Array.isArray(cpBounds) || !cpBounds.length) return null;
  const anchors = Array.isArray(crossingAnchors)
    ? crossingAnchors
    : (typeof window !== 'undefined' && Array.isArray(window.__zomberaLotRegistry?.adaCrossingAnchors) ? window.__zomberaLotRegistry.adaCrossingAnchors : null);
  let best = null;
  for (let i = 0; i < cpBounds.length; i++) {
    const cp = cpBounds[i];
    if (!cp || !Number.isFinite(cp.cx) || !Number.isFinite(cp.cz)) continue;
    const baseCands = collectCarParkEdgeCandidates(cp, px, pz);
    const nearDist = baseCands.length ? baseCands[0].dist : Infinity;
    const anchorCands = [];
    if (anchors && cp.lotId) {
      for (let ai = 0; ai < anchors.length; ai++) {
        const a = anchors[ai];
        if (!a || a.lotId !== cp.lotId) continue;
        const d = Math.hypot(a.x - px, a.z - pz);
        if (d <= nearDist + 9.0 && d <= 48.0) anchorCands.push({ x: a.x, z: a.z, dist: d, isCrossingAnchor: true });
      }
      anchorCands.sort((a, b) => a.dist - b.dist);
    }
    const cands = anchorCands.length ? [...anchorCands, ...baseCands] : baseCands;
    for (let k = 0; k < cands.length; k++) {
      const edge = cands[k];
      const effDist = edge.isCrossingAnchor ? (edge.dist - 8.5) : edge.dist;
      const bestEff = best ? (best.edge.isCrossingAnchor ? (best.dist - 8.5) : best.dist) : Infinity;
      if (edge.dist < 8.5 || edge.dist > 48.0 || effDist >= bestEff) continue;
      const ux = (edge.x - px) / edge.dist, uz = (edge.z - pz) / edge.dist;
      if (existingPaths?.some(p => p.ux * ux + p.uz * uz > 0.78)) continue;
      if (!isCarParkEntryClear(edge, ux, uz, planterObbs, cars)) continue;
      if (!isLawnClearToCarPark(px, pz, ux, uz, edge.dist, sp, corridors, ty, sea, planterObbs)) continue;
      best = { cp, edge, ux, uz, dist: edge.dist };
      break;
    }
  }
  if (!best) return null;
  const rawY = ty(best.edge.x, best.edge.z) + 0.18;
  const targetY = Number.isFinite(best.cp.minY) && Number.isFinite(best.cp.maxY)
    ? clampVal(rawY, best.cp.minY + 0.04, best.cp.maxY + 0.10)
    : rawY;
  return {
    ux: best.ux, uz: best.uz, len: best.dist + 0.45,
    onSidewalk: true, swY: targetY, swYL: targetY, swYR: targetY, isLotLink: true,
    targetLotId: best.cp.lotId || '', endX: best.edge.x, endZ: best.edge.z
  };
}
