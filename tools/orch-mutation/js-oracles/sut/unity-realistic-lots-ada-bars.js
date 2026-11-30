/* unity-realistic-lots-ada-bars.js - Non-overlapping ADA crosswalk bar emitter with
   unmarked corner turning landings, gap bridges, landing ramps & OBB bar exclusion. */
import { clamp, sampleSafeY, sampleGridY } from './unity-realistic-lots-details.js';
import { emitCommercialWalkwayMesh } from './unity-realistic-lots-walks.js';
import { pushUpQuad, pointInObb, obbHitsAny } from './unity-realistic-lots-union.js';

const ZEBRA_WHITE = [0.95, 0.95, 0.93];
const TACTILE_YELLOW = [0.92, 0.78, 0.18];
const RAMP_CONCRETE = [0.75, 0.74, 0.71];
const BAR_HALF_W = 0.78;
const BAR_HALF_T = 0.155;
const CORNER_LANDING_PAD = 0.14;

export function emitWorldZebraBars(buckets, pStart, pEnd, yStart, yEnd, halfW, nBars = 5, barExcl = null, emittedOut = null) {
  const dx = pEnd[0] - pStart[0], dz = pEnd[1] - pStart[1], len = Math.hypot(dx, dz);
  if (len < 0.35) return;
  const tx = dx / len, tz = dz / len, nx = -tz, nz = tx, barHalf = 0.13;
  for (let b = 0; b < nBars; b++) {
    const f = nBars > 1 ? -1 + (2 * b) / (nBars - 1) : 0;
    const off = f * (halfW - 0.24);
    const mx = (pStart[0] + pEnd[0]) * 0.5 + nx * off, mz = (pStart[1] + pEnd[1]) * 0.5 + nz * off;
    const barObb = { cx: mx, cz: mz, cos: tz, sin: tx, halfW: barHalf, halfD: len * 0.5 };
    if (barExcl && obbHitsAny(barObb, barExcl, 0.10)) continue;
    const aL = [pStart[0] + nx * (off - barHalf), yStart, pStart[1] + nz * (off - barHalf)];
    const aR = [pStart[0] + nx * (off + barHalf), yStart, pStart[1] + nz * (off + barHalf)];
    const bR = [pEnd[0] + nx * (off + barHalf), yEnd, pEnd[1] + nz * (off + barHalf)];
    const bL = [pEnd[0] + nx * (off - barHalf), yEnd, pEnd[1] + nz * (off - barHalf)];
    pushUpQuad(buckets.paint, aL, bL, bR, aR, ZEBRA_WHITE[0], ZEBRA_WHITE[1], ZEBRA_WHITE[2], 0.5);
    if (emittedOut) emittedOut.push(barObb);
  }
}

function sampleCrossSurface(wx, wz, cx, cz, cY, sY, g, w, d, route, ty) {
  let yPaved = -Infinity, paved = false;
  const dx = wx - cx, dz = wz - cz, lx = dx * cY - dz * sY, lz = dx * sY + dz * cY;
  if (Math.abs(lx) <= w * 0.5 + 0.08 && Math.abs(lz) <= d * 0.5 + 0.08) {
    yPaved = Math.max(yPaved, sampleGridY(g, w, d, lx, lz));
    paved = true;
  }
  const tp = route.targetPrep;
  if (tp?.grid) {
    const tdx = wx - tp.cx, tdz = wz - tp.cz, tlx = tdx * tp.cY - tdz * tp.sY, tlz = tdx * tp.sY + tdz * tp.cY;
    if (Math.abs(tlx) <= tp.w * 0.5 + 0.08 && Math.abs(tlz) <= tp.d * 0.5 + 0.08) {
      yPaved = Math.max(yPaved, sampleGridY(tp.grid, tp.w, tp.d, tlx, tlz));
      paved = true;
    }
  }
  if (!paved && route.bounds) {
    for (let i = 0; i < route.bounds.length; i++) {
      if (pointInObb(route.bounds[i], wx, wz, 0.08)) {
        yPaved = Math.max(yPaved, sampleSafeY(ty, wx, wz) + 0.24);
        paved = true;
        break;
      }
    }
  }
  return paved ? { y: yPaved + 0.044, paved: true } : { y: Math.max(ty(wx, wz) + 0.14, sampleSafeY(ty, wx, wz) + 0.12), paved: false };
}

function emitCrosswalkGapBridges(buckets, a, dx, dz, tx, tz, len, sampleFn, ty) {
  let gapStart = null;
  const n = clamp(Math.ceil(len / 0.55), 2, 48);
  for (let i = 0; i <= n; i++) {
    const f = i / n, px = a[0] + dx * f, pz = a[1] + dz * f, surf = sampleFn(px, pz);
    if (!surf.paved && !gapStart) gapStart = [px - tx * 0.25, pz - tz * 0.25, surf.y];
    if ((surf.paved || i === n) && gapStart) {
      emitCommercialWalkwayMesh(buckets, [gapStart[0], gapStart[1]], [px + tx * 0.25, pz + tz * 0.25], gapStart[2], surf.y, ty, 1.05);
      gapStart = null;
    }
  }
}

function emitCrosswalkLandingRamp(buckets, endPt, rampDir, sampleFn) {
  const [rx, rz] = rampDir, nx = -rz, nz = rx, yLo = sampleFn(endPt[0], endPt[1]).y - 0.025, yHi = yLo + 0.115, hw = 0.85;
  const p0 = [endPt[0] - rx * 0.55, endPt[1] - rz * 0.55], p1 = [endPt[0] + rx * 0.25, endPt[1] + rz * 0.25];
  pushUpQuad(buckets.concrete, [p0[0] - nx * hw, yLo, p0[1] - nz * hw], [p1[0] - nx * hw, yHi, p1[1] - nz * hw], [p1[0] + nx * hw, yHi, p1[1] + nz * hw], [p0[0] + nx * hw, yLo, p0[1] + nz * hw], RAMP_CONCRETE[0], RAMP_CONCRETE[1], RAMP_CONCRETE[2], 0.25);
  const t0 = [endPt[0] - rx * 0.36, endPt[1] - rz * 0.36], t1 = [endPt[0] - rx * 0.14, endPt[1] - rz * 0.14], yT = yLo + 0.048, tw = hw - 0.08;
  pushUpQuad(buckets.paint, [t0[0] - nx * tw, yT, t0[1] - nz * tw], [t1[0] - nx * tw, yT, t1[1] - nz * tw], [t1[0] + nx * tw, yT, t1[1] + nz * tw], [t0[0] + nx * tw, yT, t0[1] + nz * tw], TACTILE_YELLOW[0], TACTILE_YELLOW[1], TACTILE_YELLOW[2], 0.5);
}

function buildPolylineTurnInfo(pts) {
  const turns = new Array(pts.length).fill(false), cornerObbs = new Array(pts.length).fill(null);
  for (let i = 1; i < pts.length - 1; i++) {
    const ax = pts[i][0] - pts[i - 1][0], az = pts[i][1] - pts[i - 1][1], la = Math.hypot(ax, az);
    const bx = pts[i + 1][0] - pts[i][0], bz = pts[i + 1][1] - pts[i][1], lb = Math.hypot(bx, bz);
    if (la < 0.2 || lb < 0.2) continue;
    const dot = (ax * bx + az * bz) / (la * lb);
    if (dot < 0.92) {
      turns[i] = true;
      const r = BAR_HALF_W + 0.08;
      cornerObbs[i] = { cx: pts[i][0], cz: pts[i][1], cos: az / la, sin: ax / la, halfW: r, halfD: r };
    }
  }
  return { turns, cornerObbs };
}

function emitCrosswalkSegmentBars(buckets, a, tx, tz, nx, nz, len, skipUnpaved, sampleFn, startOff, endOff, adaExcl, activeCorners, emittedOut) {
  const usable = len - startOff - endOff;
  if (usable < 0.08) return 0;
  const nBars = usable < 0.55 ? 1 : Math.max(2, Math.round(usable / 0.68) + 1);
  let emitted = 0;
  for (let k = 0; k < nBars; k++) {
    const dist = startOff + (nBars > 1 ? (usable * k) / (nBars - 1) : usable * 0.5);
    const mx = a[0] + tx * dist, mz = a[1] + tz * dist;
    if (skipUnpaved && !sampleFn(mx, mz).paved) continue;
    const barObb = { cx: mx, cz: mz, cos: tz, sin: tx, halfW: BAR_HALF_W, halfD: BAR_HALF_T };
    if (adaExcl && obbHitsAny(barObb, adaExcl, 0.02)) continue;
    if (activeCorners.length && obbHitsAny(barObb, activeCorners, 0.02)) continue;
    if (emittedOut && obbHitsAny(barObb, emittedOut, 0.08)) continue;
    const yL = sampleFn(mx - nx * BAR_HALF_W, mz - nz * BAR_HALF_W).y;
    const yR = sampleFn(mx + nx * BAR_HALF_W, mz + nz * BAR_HALF_W).y;
    pushUpQuad(buckets.paint,
      [mx - nx * BAR_HALF_W - tx * BAR_HALF_T, yL, mz - nz * BAR_HALF_W - tz * BAR_HALF_T],
      [mx - nx * BAR_HALF_W + tx * BAR_HALF_T, yL, mz - nz * BAR_HALF_W + tz * BAR_HALF_T],
      [mx + nx * BAR_HALF_W + tx * BAR_HALF_T, yR, mz + nz * BAR_HALF_W + tz * BAR_HALF_T],
      [mx + nx * BAR_HALF_W - tx * BAR_HALF_T, yR, mz + nz * BAR_HALF_W - tz * BAR_HALF_T],
      ZEBRA_WHITE[0], ZEBRA_WHITE[1], ZEBRA_WHITE[2], 0.5);
    if (emittedOut) emittedOut.push(barObb);
    emitted++;
  }
  return emitted;
}

function collapseShortEndStubs(pts, minStubLen) {
  const out = pts.slice();
  const segLen = (p, q) => Math.hypot(q[0] - p[0], q[1] - p[1]);
  while (out.length >= 3 && segLen(out[0], out[1]) < minStubLen) out.splice(1, 1);
  while (out.length >= 3 && segLen(out[out.length - 2], out[out.length - 1]) < minStubLen) out.splice(out.length - 2, 1);
  return out;
}

export function emitWalkwayCrosswalk(buckets, cx, cz, cY, sY, g, w, d, route, ty, adaTransferRects = null, emittedBarsOut = null) {
  const rawPts = route.pts;
  if (!rawPts || rawPts.length < 2) return;
  const cornerClear = BAR_HALF_W + BAR_HALF_T + CORNER_LANDING_PAD;
  const pts = collapseShortEndStubs(rawPts, cornerClear + 0.48);
  const sampleFn = (wx, wz) => sampleCrossSurface(wx, wz, cx, cz, cY, sY, g, w, d, route, ty);
  const skipUnpaved = route.landingKind === 'street-sidewalk';
  const adaExcl = route.aisleObb ? [route.aisleObb, ...(adaTransferRects || [])] : (adaTransferRects || null);
  const { turns, cornerObbs } = buildPolylineTurnInfo(pts);
  const barTracker = emittedBarsOut || [];
  let prevEmitted = 0;
  for (let s = 1; s < pts.length; s++) {
    let a = pts[s - 1];
    const b = pts[s];
    const bridgeCollapsedStub = s === 2 && prevEmitted === 0 && turns[1];
    if (bridgeCollapsedStub) a = pts[0];
    const dx = b[0] - a[0], dz = b[1] - a[1], len = Math.hypot(dx, dz);
    if (len < 0.35) { prevEmitted = 0; continue; }
    const tx = dx / len, tz = dz / len;
    emitCrosswalkGapBridges(buckets, a, dx, dz, tx, tz, len, sampleFn, ty);
    const needStartCorner = !bridgeCollapsedStub && turns[s - 1] && prevEmitted > 0;
    const startOff = needStartCorner ? cornerClear : (s === 1 || bridgeCollapsedStub ? 0.32 : 0.22);
    const endOff = turns[s] ? cornerClear : 0.22;
    const activeCorners = cornerObbs.filter((c, idx) => c && (idx !== s - 1 || needStartCorner));
    prevEmitted = emitCrosswalkSegmentBars(buckets, a, tx, tz, -tz, tx, len, skipUnpaved, sampleFn, startOff, endOff, adaExcl, activeCorners, barTracker);
  }
  if (route.needsRamp && route.rampDir) emitCrosswalkLandingRamp(buckets, pts[pts.length - 1], route.rampDir, sampleFn);
}
