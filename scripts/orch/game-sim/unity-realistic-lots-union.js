/* unity-realistic-lots-union.js - Footprint union, internal perimeter curb removal across
   overlapping lots, ADA flush curb-break clipping, and apron-to-lot/apron grass-wedge bridging. */
import { clamp, toW, sampleSafeY, pushQuad, pointHitsRoad, hitsAnyBuilding } from './unity-realistic-lots-details.js';

const APRON_CROSS_COL = [0.56, 0.57, 0.58];
const MAX_WEDGE_BRIDGE_DIST = 5.6;
const MAX_WEDGE_PINCH_DIST = 3.6;
const BRIDGE_OVERLAP = 0.65;

export function pushUpQuad(bucket, a, b, c, d, r, g, bl, uS = 0.22) {
  const cy = (b[2] - a[2]) * (c[0] - a[0]) - (b[0] - a[0]) * (c[2] - a[2]);
  if (cy >= 0) pushQuad(bucket, a, b, c, d, r, g, bl, uS, false);
  else pushQuad(bucket, a, d, c, b, r, g, bl, uS, false);
}

function subtractSpanLocal(spans, g0, g1) {
  const next = [];
  for (let k = 0; k < spans.length; k++) {
    const [a, b] = spans[k];
    if (g1 <= a || g0 >= b) { next.push([a, b]); continue; }
    if (g0 > a + 0.10) next.push([a, g0]);
    if (g1 < b - 0.10) next.push([g1, b]);
  }
  return next;
}

export function rayObbDistance(ox, oz, dx, dz, b, pad = 0) {
  if (!b) return Infinity;
  const cY = Math.cos(b.yaw || 0), sY = Math.sin(b.yaw || 0);
  const rx = ox - b.cx, rz = oz - b.cz;
  const lx = rx * cY - rz * sY, lz = rx * sY + rz * cY;
  const ldx = dx * cY - dz * sY, ldz = dx * sY + dz * cY;
  const hx = (b.halfW || 0) + pad, hz = (b.halfD || 0) + pad;
  if (Math.abs(lx) <= hx && Math.abs(lz) <= hz) return 0;
  let tMin = -Infinity, tMax = Infinity;
  if (Math.abs(ldx) < 1e-6) { if (Math.abs(lx) > hx) return Infinity; }
  else {
    const t1 = (-hx - lx) / ldx, t2 = (hx - lx) / ldx;
    tMin = Math.max(tMin, Math.min(t1, t2)); tMax = Math.min(tMax, Math.max(t1, t2));
  }
  if (Math.abs(ldz) < 1e-6) { if (Math.abs(lz) > hz) return Infinity; }
  else {
    const t1 = (-hz - lz) / ldz, t2 = (hz - lz) / ldz;
    tMin = Math.max(tMin, Math.min(t1, t2)); tMax = Math.min(tMax, Math.max(t1, t2));
  }
  return (tMax >= Math.max(0, tMin)) ? Math.max(0, tMin) : Infinity;
}

export function rayCorridorDistance(ox, oz, dx, dz, c, extraPad = 0) {
  if (!c) return Infinity;
  const vx = c.x1 - c.x0, vz = c.z1 - c.z0, len = Math.hypot(vx, vz);
  if (len < 0.05) return Infinity;
  const ux = vx / len, uz = vz / len;
  const cx = (c.x0 + c.x1) * 0.5, cz = (c.z0 + c.z1) * 0.5;
  const rx = ox - cx, rz = oz - cz;
  const lx = rx * ux + rz * uz, lz = -rx * uz + rz * ux;
  const ldx = dx * ux + dz * uz, ldz = -dx * uz + dz * ux;
  const hx = len * 0.5 + 1.25, hz = (c.halfW || c.apronHalfW || 2.6) + extraPad;
  if (Math.abs(lx) <= hx && Math.abs(lz) <= hz) return 0;
  let tMin = -Infinity, tMax = Infinity;
  if (Math.abs(ldx) < 1e-6) { if (Math.abs(lx) > hx) return Infinity; }
  else {
    const t1 = (-hx - lx) / ldx, t2 = (hx - lx) / ldx;
    tMin = Math.max(tMin, Math.min(t1, t2)); tMax = Math.min(tMax, Math.max(t1, t2));
  }
  if (Math.abs(ldz) < 1e-6) { if (Math.abs(lz) > hz) return Infinity; }
  else {
    const t1 = (-hz - lz) / ldz, t2 = (hz - lz) / ldz;
    tMin = Math.max(tMin, Math.min(t1, t2)); tMax = Math.min(tMax, Math.max(t1, t2));
  }
  return (tMax >= Math.max(0, tMin)) ? Math.max(0, tMin) : Infinity;
}

export function pointInObb(b, wx, wz, pad = 0) {
  if (!b) return false;
  const cY = Math.cos(b.yaw || 0), sY = Math.sin(b.yaw || 0);
  const dx = wx - b.cx, dz = wz - b.cz;
  return Math.abs(dx * cY - dz * sY) <= (b.halfW || 0) + pad && Math.abs(dx * sY + dz * cY) <= (b.halfD || 0) + pad;
}

export function pointInAdaCrossings(adaCrossings, wx, wz, pad = 0.35) {
  if (!adaCrossings || !adaCrossings.length) return false;
  for (let i = 0; i < adaCrossings.length; i++) {
    const c = adaCrossings[i];
    if (!c) continue;
    const dx = c.x1 - c.x0, dz = c.z1 - c.z0, l2 = dx * dx + dz * dz;
    const t = l2 > 1e-4 ? clamp(((wx - c.x0) * dx + (wz - c.z0) * dz) / l2, 0, 1) : 0;
    const r = (c.halfW || 1.32) + pad;
    if ((c.x0 + dx * t - wx) ** 2 + (c.z0 + dz * t - wz) ** 2 <= r * r) return true;
  }
  return false;
}

function clipEdgeByPred(spans, edgeA, edgeC, s0, s1, pred) {
  const ex = edgeC[0] - edgeA[0], ez = edgeC[2] - edgeA[2], eLen = Math.hypot(ex, ez);
  if (eLen < 0.05 || !spans.length) return spans;
  const n = clamp(Math.ceil(eLen / 0.22), 6, 48);
  let run0 = -1;
  for (let i = 0; i <= n; i++) {
    const t = i / n, px = edgeA[0] + ex * t, pz = edgeA[2] + ez * t;
    const hit = pred(px, pz);
    if (hit && run0 < 0) run0 = i;
    if ((!hit || i === n) && run0 >= 0) {
      const sa = s0 + (s1 - s0) * Math.max(0, (run0 - 0.5) / n);
      const sb = s0 + (s1 - s0) * Math.min(1, ((hit ? i : i - 1) + 0.5) / n);
      spans = subtractSpanLocal(spans, Math.min(sa, sb), Math.max(sa, sb));
      run0 = -1;
    }
  }
  return spans;
}

function subtractCapsuleOnEdgeLocal(spans, edgeA, edgeC, s0, s1, cap) {
  const ex = edgeC[0] - edgeA[0], ez = edgeC[2] - edgeA[2], eLen = Math.hypot(ex, ez);
  if (eLen < 0.05) return spans;
  const dx = cap.x1 - cap.x0, dz = cap.z1 - cap.z0, l2 = dx * dx + dz * dz, r2 = cap.halfW * cap.halfW;
  const n = clamp(Math.ceil(eLen / 0.25), 4, 36);
  let run0 = -1;
  for (let i = 0; i <= n; i++) {
    const t = i / n, px = edgeA[0] + ex * t, pz = edgeA[2] + ez * t;
    const u = l2 > 1e-4 ? clamp(((px - cap.x0) * dx + (pz - cap.z0) * dz) / l2, 0, 1) : 0;
    const hit = (cap.x0 + dx * u - px) ** 2 + (cap.z0 + dz * u - pz) ** 2 <= r2;
    if (hit && run0 < 0) run0 = i;
    if ((!hit || i === n) && run0 >= 0) {
      const sa = s0 + (s1 - s0) * Math.max(0, (run0 - 0.5) / n), sb = s0 + (s1 - s0) * Math.min(1, ((hit ? i : i - 1) + 0.5) / n);
      spans = subtractSpanLocal(spans, Math.min(sa, sb), Math.max(sa, sb));
      run0 = -1;
    }
  }
  return spans;
}

export function clipEdgeByThroats(throats, sideKey, s0, s1, edgeA = null, edgeC = null, extraCorridors = null, lotId = '', unionCtx = null) {
  let spans = [[Math.min(s0, s1), Math.max(s0, s1)]];
  for (let i = 0; throats && i < throats.length; i++) {
    const th = throats[i];
    if (th.sideKey === sideKey) {
      if (Number.isFinite(th.edgeTMin) && Number.isFinite(th.edgeTMax)) { spans = subtractSpanLocal(spans, th.edgeTMin, th.edgeTMax); continue; }
      const c = (sideKey === 1 || sideKey === -1) ? th.lx : th.lz;
      const hw = th.edgeClipHalfW ?? (th.apronHalfW / Math.max(0.45, Math.abs(th.cosAngle || 1)) + 0.65);
      spans = subtractSpanLocal(spans, c - hw, c + hw);
      if (edgeA && edgeC && spans.length) spans = subtractCapsuleOnEdgeLocal(spans, edgeA, edgeC, s0, s1, { x0: th.s0x, z0: th.s0z, x1: th.endCx, z1: th.endCz, halfW: th.apronHalfW + 0.55 });
    }
  }
  for (let i = 0; edgeA && edgeC && extraCorridors && i < extraCorridors.length && spans.length; i++) {
    const ec = extraCorridors[i];
    if (!ec || ec.isSwept || (lotId && ec.lotId === lotId)) continue;
    spans = subtractCapsuleOnEdgeLocal(spans, edgeA, edgeC, s0, s1, ec);
  }
  const bClips = unionCtx?.bridgeClips;
  for (let i = 0; edgeA && edgeC && bClips && i < bClips.length && spans.length; i++) {
    spans = subtractCapsuleOnEdgeLocal(spans, edgeA, edgeC, s0, s1, bClips[i]);
  }
  if (unionCtx?.otherBounds && edgeA && edgeC && spans.length) {
    spans = clipSpansByBounds(spans, edgeA, edgeC, s0, s1, unionCtx.otherBounds, lotId, 0.10);
  }
  if (unionCtx?.adaCrossings && spans.length) {
    return clipSpansByAdaBreaks(spans, edgeA, edgeC, s0, s1, unionCtx.adaCrossings, sideKey, lotId);
  }
  return unionCtx ? { spans, breakMarks: [] } : spans;
}

export function clipSpansByBounds(spans, edgeA, edgeC, s0, s1, otherBounds, selfLotId, pad = 0.10) {
  if (!spans.length || !edgeA || !edgeC || !otherBounds || !otherBounds.length) return spans;
  for (let i = 0; i < otherBounds.length && spans.length; i++) {
    const b = otherBounds[i];
    if (!b || (selfLotId && b.lotId === selfLotId)) continue;
    spans = clipEdgeByPred(spans, edgeA, edgeC, s0, s1, (px, pz) => pointInObb(b, px, pz, pad));
  }
  return spans;
}

export function clipSpansByAdaBreaks(spans, edgeA, edgeC, s0, s1, adaCrossings, sideKey, selfLotId) {
  if (!spans.length || !adaCrossings || !adaCrossings.length) return { spans, breakMarks: [] };
  const breakMarks = [];
  for (let i = 0; i < adaCrossings.length && spans.length; i++) {
    const cr = adaCrossings[i];
    if (!cr) continue;
    if (selfLotId && cr.lotId === selfLotId && cr.sideKey === sideKey && Number.isFinite(cr.spanMin) && Number.isFinite(cr.spanMax)) {
      spans = subtractSpanLocal(spans, cr.spanMin, cr.spanMax);
      breakMarks.push(cr.spanMin, cr.spanMax);
      continue;
    }
    if (!edgeA || !edgeC) continue;
    const before = spans.length;
    const ex = edgeC[0] - edgeA[0], ez = edgeC[2] - edgeA[2], eLen = Math.hypot(ex, ez);
    if (eLen < 0.05) continue;
    const dx = cr.x1 - cr.x0, dz = cr.z1 - cr.z0, l2 = dx * dx + dz * dz, r2 = (cr.halfW || 1.32) ** 2;
    const n = clamp(Math.ceil(eLen / 0.22), 6, 48);
    let run0 = -1;
    for (let k = 0; k <= n; k++) {
      const t = k / n, px = edgeA[0] + ex * t, pz = edgeA[2] + ez * t;
      const u = l2 > 1e-4 ? clamp(((px - cr.x0) * dx + (pz - cr.z0) * dz) / l2, 0, 1) : 0;
      const hit = (cr.x0 + dx * u - px) ** 2 + (cr.z0 + dz * u - pz) ** 2 <= r2;
      if (hit && run0 < 0) run0 = k;
      if ((!hit || k === n) && run0 >= 0) {
        const sa = s0 + (s1 - s0) * Math.max(0, (run0 - 0.5) / n);
        const sb = s0 + (s1 - s0) * Math.min(1, ((hit ? k : k - 1) + 0.5) / n);
        const g0 = Math.min(sa, sb), g1 = Math.max(sa, sb);
        spans = subtractSpanLocal(spans, g0, g1);
        breakMarks.push(g0, g1);
        run0 = -1;
      }
    }
    if (spans.length !== before) continue;
  }
  return { spans, breakMarks };
}

function queryLateralHit(ox, oz, dx, dz, selfLotId, otherBounds, otherAprons, buildings, maxDist) {
  let bestT = maxDist + 1, best = null;
  for (let i = 0; otherBounds && i < otherBounds.length; i++) {
    const b = otherBounds[i];
    if (!b || b.lotId === selfLotId) continue;
    const t = rayObbDistance(ox, oz, dx, dz, b, 0.04);
    if (t <= maxDist && t < bestT) { bestT = t; best = { t, kind: 'lot', lotId: b.lotId || '', bound: b }; }
  }
  for (let i = 0; otherAprons && i < otherAprons.length; i++) {
    const ap = otherAprons[i];
    if (!ap || ap.lotId === selfLotId) continue;
    const t = rayCorridorDistance(ox, oz, dx, dz, ap, 0.12);
    if (t <= maxDist && t < bestT) { bestT = t; best = { t, kind: 'apron', lotId: ap.lotId || '', apron: ap }; }
  }
  if (!best) return null;
  if (buildings && best.t > 0.15) {
    const mx = ox + dx * (best.t * 0.5), mz = oz + dz * (best.t * 0.5);
    if (hitsAnyBuilding(buildings, -1, mx, mz, 0.35)) return null;
  }
  return best;
}

export function precomputeApronBridgeClips(allApronStrips, allBounds, buildings) {
  const clips = [];
  if (!allApronStrips || !allApronStrips.length) return clips;
  for (let i = 0; i < allApronStrips.length; i++) {
    const ap = allApronStrips[i];
    if (!ap || !ap.lotJoinL || !ap.lotJoinR || (ap.gap ?? 0) > 11.5) continue;
    const jdx = ap.lotJoinR[0] - ap.lotJoinL[0], jdz = ap.lotJoinR[1] - ap.lotJoinL[1];
    const jLen = Math.hypot(jdx, jdz);
    if (jLen < 0.5) continue;
    const bx = jdx / jLen, bz = jdz / jLen;
    for (const sgn of [-1, 1]) {
      const pt = sgn > 0 ? ap.lotJoinR : ap.lotJoinL;
      const dx = sgn * bx, dz = sgn * bz;
      const hitJoin = queryLateralHit(pt[0], pt[1], dx, dz, ap.lotId, allBounds, allApronStrips, buildings, MAX_WEDGE_BRIDGE_DIST);
      const midPt = [pt[0] + (ap.ux || 0) * Math.min(2.2, (ap.gap || 2.0) * 0.5), pt[1] + (ap.uz || 0) * Math.min(2.2, (ap.gap || 2.0) * 0.5)];
      const hitMid = queryLateralHit(midPt[0], midPt[1], dx, dz, ap.lotId, allBounds, allApronStrips, buildings, MAX_WEDGE_BRIDGE_DIST);
      const minT = Math.min(hitJoin ? hitJoin.t : Infinity, hitMid ? hitMid.t : Infinity);
      if (!hitJoin || minT > MAX_WEDGE_PINCH_DIST) continue;
      const ext = hitJoin.t + 0.55;
      clips.push({
        x0: pt[0] - dx * 0.20, z0: pt[1] - dz * 0.20,
        x1: pt[0] + dx * ext, z1: pt[1] + dz * ext,
        halfW: 0.92, lotId: ap.lotId, isBridgeClip: true
      });
    }
  }
  return clips;
}

function computeOneSideBridge(stations, sideSign, cfg) {
  if ((cfg?.approachLen ?? 0) > 11.5) return { active: false, hits: null };
  const { lotId = '', otherBounds = null, otherAprons = null, buildings = null } = cfg;
  const n = stations.length, hits = new Array(n).fill(null);
  let hitCount = 0, minT = Infinity;
  for (let i = 0; i < n; i++) {
    const s = stations[i];
    const ox = sideSign > 0 ? s.rx : s.lx, oz = sideSign > 0 ? s.rz : s.lz;
    const dx = sideSign * s.bx, dz = sideSign * s.bz;
    const hit = queryLateralHit(ox, oz, dx, dz, lotId, otherBounds, otherAprons, buildings, MAX_WEDGE_BRIDGE_DIST);
    if (hit) { hits[i] = hit; hitCount++; if (hit.t < minT) minT = hit.t; }
  }
  if (hitCount < 2 || minT > MAX_WEDGE_PINCH_DIST) return { active: false, hits: null };
  for (let i = 1; i < n; i++) {
    if (!hits[i] && hits[i - 1]) hits[i] = { ...hits[i - 1], extrapolated: true };
  }
  for (let i = n - 2; i >= 0; i--) {
    if (!hits[i] && hits[i + 1]) hits[i] = { ...hits[i + 1], extrapolated: true };
  }
  if (n >= 2 && stations[0].isTuck && hits[1] && (!hits[0] || hits[0].t > hits[1].t + 0.8)) {
    hits[0] = { ...hits[1] };
  }
  return { active: true, hits };
}

export function computeApronSideBridges(stations, cfg) {
  if (!cfg?.otherBounds && !cfg?.otherAprons) return { left: { active: false, hits: null }, right: { active: false, hits: null } };
  return {
    left: computeOneSideBridge(stations, -1, cfg),
    right: computeOneSideBridge(stations, 1, cfg)
  };
}

function bridgeTargetPoint(s, sideSign, hit, isCross, ty, roadSampler, zBias = 0) {
  const pSide = sideSign > 0 ? s.pR : s.pL;
  const dx = sideSign * s.bx, dz = sideSign * s.bz;
  const ext = hit.t + BRIDGE_OVERLAP;
  const qx = pSide[0] + dx * ext, qz = pSide[2] + dz * ext;
  let qy = pSide[1];
  if (!isCross) {
    if (hit.kind === 'lot') {
      const lotY = sampleSafeY(ty, qx, qz) + 0.24;
      qy = clamp(Math.max(lotY + 0.008, ty(qx, qz) + 0.06), lotY + 0.005, lotY + 0.022);
    } else {
      qy = Math.max(pSide[1], ty(qx, qz) + 0.06);
    }
  } else {
    const sb = roadSampler?.surfaceBaryY ? roadSampler.surfaceBaryY(qx, qz) : NaN;
    const minT = s.perpD > 0.08 ? ty(qx, qz) + 0.055 : ty(qx, qz) + 0.015;
    qy = Math.max(pSide[1], Number.isFinite(sb) ? Math.min(sb + 0.014, pSide[1] + 0.08) : -Infinity, minT);
  }
  return [qx, qy + zBias, qz];
}

function shouldEmitBridgeSeg(hitA, hitB, lotId, isCross) {
  const best = hitA || hitB;
  if (!best) return { emit: false, zBias: 0 };
  if (hitA?.kind === 'lot' || hitB?.kind === 'lot') return { emit: true, zBias: 0 };
  const primary = !best.lotId || String(lotId || '') <= String(best.lotId);
  if (primary) return { emit: true, zBias: 0 };
  if (isCross || Math.min(hitA.t, hitB.t) <= 3.0) return { emit: true, zBias: -0.004 };
  return { emit: false, zBias: 0 };
}

function emitBridgeQuadCleared(bucket, a0, a1, q1, q0, col, uS, ty, minClear) {
  const N = 3, grid = [];
  for (let iu = 0; iu <= N; iu++) {
    const u = iu / N, row = [];
    for (let iv = 0; iv <= N; iv++) {
      const v = iv / N;
      const lx0 = a0[0] + (a1[0] - a0[0]) * v, lz0 = a0[2] + (a1[2] - a0[2]) * v, ly0 = a0[1] + (a1[1] - a0[1]) * v;
      const rx0 = q0[0] + (q1[0] - q0[0]) * v, rz0 = q0[2] + (q1[2] - q0[2]) * v, ry0 = q0[1] + (q1[1] - q0[1]) * v;
      const wx = lx0 + (rx0 - lx0) * u, wz = lz0 + (rz0 - lz0) * u;
      const wy = Math.max(ly0 + (ry0 - ly0) * u, ty(wx, wz) + minClear);
      row.push([wx, wy, wz]);
    }
    grid.push(row);
  }
  for (let iu = 0; iu < N; iu++) for (let iv = 0; iv < N; iv++) {
    pushUpQuad(bucket, grid[iu][iv], grid[iu][iv + 1], grid[iu + 1][iv + 1], grid[iu + 1][iv], col[0], col[1], col[2], uS);
  }
}

export function emitApronWedgeInfill(buckets, stations, bridges, cfg) {
  const { walkOutD, approachBucket, approachCol, ty, roadSampler, lotId = '' } = cfg;
  for (const sideSign of [-1, 1]) {
    const br = sideSign > 0 ? bridges.right : bridges.left;
    if (!br?.active || !br.hits) continue;
    for (let i = 1; i < stations.length; i++) {
      const hPrev = br.hits[i - 1], hCur = br.hits[i];
      if (!hPrev || !hCur || Math.max(hPrev.t, hCur.t) <= 0.015) continue;
      const prev = stations[i - 1], cur = stations[i];
      const midPerp = (prev.perpD + cur.perpD) * 0.5;
      const isCross = prev.perpD <= walkOutD + 0.03 && cur.perpD <= walkOutD + 0.03;
      const dec = shouldEmitBridgeSeg(hPrev, hCur, lotId, isCross);
      if (!dec.emit) continue;
      const p0 = sideSign > 0 ? prev.pR : prev.pL, p1 = sideSign > 0 ? cur.pR : cur.pL;
      const bucket = isCross ? buckets.concrete : approachBucket;
      const fade = isCross ? clamp((walkOutD - midPerp) / Math.max(0.5, walkOutD), 0, 1) * 0.045 : 0;
      const baseCol = isCross ? [APRON_CROSS_COL[0] - fade, APRON_CROSS_COL[1] - fade, APRON_CROSS_COL[2] - fade] : approachCol;
      const q0 = bridgeTargetPoint(prev, sideSign, hPrev, isCross, ty, roadSampler, dec.zBias);
      const q1 = bridgeTargetPoint(cur, sideSign, hCur, isCross, ty, roadSampler, dec.zBias);
      const a0 = [p0[0] - sideSign * prev.bx * 0.22, p0[1] + dec.zBias, p0[2] - sideSign * prev.bz * 0.22];
      const a1 = [p1[0] - sideSign * cur.bx * 0.22, p1[1] + dec.zBias, p1[2] - sideSign * cur.bz * 0.22];
      const minClear = cur.perpD > 0.06 ? 0.060 : 0.022;
      emitBridgeQuadCleared(bucket, a0, a1, q1, q0, baseCol, isCross ? 0.24 : 0.18, ty, minClear);
    }
  }
}

export function makeLocalObb(ox, oz, cY, sY, x0, x1, z0, z1, pad = 0) {
  const lxMin = Math.min(x0, x1), lxMax = Math.max(x0, x1);
  const lzMin = Math.min(z0, z1), lzMax = Math.max(z0, z1);
  const [cx, cz] = toW(ox, oz, cY, sY, (lxMin + lxMax) * 0.5, (lzMin + lzMax) * 0.5);
  return { cx, cz, cos: cY, sin: sY, halfW: (lxMax - lxMin) * 0.5 + pad, halfD: (lzMax - lzMin) * 0.5 + pad };
}

export function makeSegmentObb(a, b, halfW, pad = 0) {
  if (!a || !b) return null;
  const dx = b[0] - a[0], dz = b[1] - a[1], len = Math.hypot(dx, dz);
  if (len < 0.05) return null;
  return { cx: (a[0] + b[0]) * 0.5, cz: (a[1] + b[1]) * 0.5, cos: dz / len, sin: dx / len, halfW: halfW + pad, halfD: len * 0.5 + pad };
}

function obbAxes(o) {
  const c = Number.isFinite(o.cos) ? o.cos : Math.cos(o.yaw || 0);
  const s = Number.isFinite(o.sin) ? o.sin : Math.sin(o.yaw || 0);
  return { ax: c, az: -s, bx: s, bz: c };
}

function axisSeparates(dx, dz, ux, uz, a, b, aW, aD, bW, bD) {
  const dist = Math.abs(dx * ux + dz * uz);
  const rA = aW * Math.abs(a.ax * ux + a.az * uz) + aD * Math.abs(a.bx * ux + a.bz * uz);
  const rB = bW * Math.abs(b.ax * ux + b.az * uz) + bD * Math.abs(b.bx * ux + b.bz * uz);
  return dist > rA + rB;
}

export function obbsOverlap(a, b, pad = 0) {
  if (!a || !b) return false;
  const dx = b.cx - a.cx, dz = b.cz - a.cz;
  const aW = (a.halfW || 0) + pad, aD = (a.halfD || 0) + pad, bW = b.halfW || 0, bD = b.halfD || 0;
  const maxR = Math.hypot(aW, aD) + Math.hypot(bW, bD);
  if (dx * dx + dz * dz > maxR * maxR) return false;
  const ax = obbAxes(a), bx = obbAxes(b);
  if (axisSeparates(dx, dz, ax.ax, ax.az, ax, bx, aW, aD, bW, bD)) return false;
  if (axisSeparates(dx, dz, ax.bx, ax.bz, ax, bx, aW, aD, bW, bD)) return false;
  if (axisSeparates(dx, dz, bx.ax, bx.az, ax, bx, aW, aD, bW, bD)) return false;
  if (axisSeparates(dx, dz, bx.bx, bx.bz, ax, bx, aW, aD, bW, bD)) return false;
  return true;
}

export function obbHitsAny(obb, list, pad = 0) {
  if (!obb || !list || !list.length) return false;
  for (let i = 0; i < list.length; i++) if (obbsOverlap(obb, list[i], pad)) return true;
  return false;
}

export function isPointNearParkingStall(stalls, wx, wz, pad = 0.65) {
  for (let i = 0; stalls && i < stalls.length; i++) {
    const st = stalls[i];
    if (!st) continue;
    const c = Math.cos(st.yaw || 0), s = Math.sin(st.yaw || 0), dx = wx - st.x, dz = wz - st.z;
    if (Math.abs(dx * c - dz * s) <= (st.wid || 2.8) * 0.5 + pad && Math.abs(dx * s + dz * c) <= (st.len || 5.0) * 0.5 + pad) return true;
  }
  return false;
}

function isStorefrontWalkLanding(cp, pt) {
  if (!cp || !String(cp.lotId || '').startsWith('comm-')) return false;
  const cY = Math.cos(cp.yaw || 0), sY = Math.sin(cp.yaw || 0), dx = pt[0] - cp.cx, dz = pt[1] - cp.cz;
  const lx = dx * cY - dz * sY, lz = dx * sY + dz * cY;
  return Math.abs(lx) <= cp.halfW + 0.35 && lz <= -cp.halfD + 0.65;
}

function isJoinPathClear(a, b, cp, walkCtx, buildings, selfIdx, nearSegs) {
  for (const f of [0.25, 0.5, 0.75]) {
    const px = a[0] + (b[0] - a[0]) * f, pz = a[1] + (b[1] - a[1]) * f;
    if (hitsAnyBuilding(buildings, selfIdx, px, pz, 0.38) || pointHitsRoad(nearSegs, px, pz, 0.28)) return false;
    if (cp && pointInObb(cp, px, pz, 0.12)) return false;
    if (isPointNearParkingStall(walkCtx?.parkingStalls, px, pz, 0.50)) return false;
  }
  return true;
}

function bestSampleOnCrossing(cr, startPt, cp, walkCtx, buildings, selfIdx, nearSegs, maxDist) {
  const dx = cr.x1 - cr.x0, dz = cr.z1 - cr.z0;
  let best = null, bestDist = maxDist;
  for (let k = 0; k <= 8; k++) {
    const t = k / 8, q = [cr.x0 + dx * t, cr.z0 + dz * t];
    if ((cp && pointInObb(cp, q[0], q[1], 0.65)) || isPointNearParkingStall(walkCtx.parkingStalls, q[0], q[1], 0.65)) continue;
    const dStart = Math.hypot(q[0] - startPt[0], q[1] - startPt[1]);
    if (dStart >= bestDist) continue;
    if (dStart > 1.35 && !isJoinPathClear(startPt, q, cp, walkCtx, buildings, selfIdx, nearSegs)) continue;
    bestDist = dStart; best = q;
  }
  return best ? { pt: best, dist: bestDist } : null;
}

function findAdaCrossingJoinTarget(startPt, hitEndPt, cp, walkCtx, buildings, selfIdx, nearSegs, ty) {
  const crossings = walkCtx?.adaCrossings;
  if (!crossings || !crossings.length) return null;
  let best = null, bestDist = 14.0;
  for (let i = 0; i < crossings.length; i++) {
    const cr = crossings[i];
    if (!cr) continue;
    const dx = cr.x1 - cr.x0, dz = cr.z1 - cr.z0, l2 = dx * dx + dz * dz;
    const uRef = l2 > 1e-4 ? clamp(((hitEndPt[0] - cr.x0) * dx + (hitEndPt[1] - cr.z0) * dz) / l2, 0, 1) : 0;
    if (Math.hypot(cr.x0 + dx * uRef - hitEndPt[0], cr.z0 + dz * uRef - hitEndPt[1]) > 12.5) continue;
    const hit = bestSampleOnCrossing(cr, startPt, cp, walkCtx, buildings, selfIdx, nearSegs, bestDist);
    if (hit) { best = hit.pt; bestDist = hit.dist; }
  }
  if (!best) return null;
  if (bestDist <= 1.35) return { action: 'already-connected' };
  return { action: 'join', gap: bestDist, endPt: best, endY: Math.max(ty(best[0], best[1]) + 0.14, sampleSafeY(ty, best[0], best[1]) + 0.12), kind: 'ada-join' };
}

export function resolveCommercialWalkHit(startPt, hit, walkCtx, buildings, selfIdx, nearSegs, ty) {
  if (!hit) return null;
  const stalls = walkCtx?.parkingStalls || null;
  if (hit.kind !== 'carpark') {
    return isPointNearParkingStall(stalls, hit.endPt[0], hit.endPt[1], 0.65) ? null : hit;
  }
  const cp = hit.carPark;
  if (isStorefrontWalkLanding(cp, hit.endPt) && !isPointNearParkingStall(stalls, hit.endPt[0], hit.endPt[1], 0.55)) return hit;
  const joined = findAdaCrossingJoinTarget(startPt, hit.endPt, cp, walkCtx, buildings, selfIdx, nearSegs, ty);
  if (joined) return joined.action === 'join' ? joined : null;
  if (pointInAdaCrossings(walkCtx?.adaCrossings, hit.endPt[0], hit.endPt[1], 0.25) && !isPointNearParkingStall(stalls, hit.endPt[0], hit.endPt[1], 0.90)) return hit;
  return null;
}
