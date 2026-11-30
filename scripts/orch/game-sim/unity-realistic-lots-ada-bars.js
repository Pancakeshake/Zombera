/* unity-realistic-lots-ada-bars.js - Non-overlapping ADA crosswalk bar emitter with
   unmarked corner turning landings, gap bridges, landing ramps & OBB bar exclusion. */
import { clamp, sampleSafeY, sampleGridY, pushLocalBox } from './unity-realistic-lots-details.js';
import { emitCommercialWalkwayMesh } from './unity-realistic-lots-walks.js';
import { pushUpQuad, pointInObb, obbHitsAny } from './unity-realistic-lots-union.js';

const ZEBRA_WHITE = [0.95, 0.95, 0.93];
const TACTILE_YELLOW = [0.92, 0.78, 0.18];
const RAMP_CONCRETE = [0.75, 0.74, 0.71];
const REFUGE_DECK = [0.74, 0.73, 0.70];
const REFUGE_CURB = [0.62, 0.61, 0.58];
const BOLLARD_STEEL = [0.22, 0.24, 0.28];
const BAR_HALF_W = 0.78;
const BAR_HALF_T = 0.155;
const CORNER_LANDING_PAD = 0.14;
export const MAX_APRON_ZEBRA_M = 6.2;
const TARGET_AISLE_ZEBRA_M = 5.6;
const REFUGE_HALF_W = 0.95;
const REFUGE_CURB_H = 0.132;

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

function trimBarSpanAgainstExcl(mx, mz, nx, nz, tx, tz, adaExcl) {
  if (!adaExcl || !adaExcl.length) return [-BAR_HALF_W, BAR_HALF_W];
  const fullObb = { cx: mx, cz: mz, cos: tz, sin: tx, halfW: BAR_HALF_W, halfD: BAR_HALF_T };
  if (!obbHitsAny(fullObb, adaExcl, 0.015)) return [-BAR_HALF_W, BAR_HALF_W];
  const hitsAt = u => {
    const px = mx + nx * u, pz = mz + nz * u;
    for (let i = 0; i < adaExcl.length; i++) {
      const o = adaExcl[i];
      if (pointInObb(o, px - tx * BAR_HALF_T, pz - tz * BAR_HALF_T, 0.03) ||
          pointInObb(o, px + tx * BAR_HALF_T, pz + tz * BAR_HALF_T, 0.03)) return true;
    }
    return false;
  };
  let bestLo = 0, bestHi = 0, curLo = null;
  const steps = 26;
  for (let s = 0; s <= steps; s++) {
    const u = -BAR_HALF_W + (2 * BAR_HALF_W * s) / steps, blocked = hitsAt(u);
    if (!blocked && curLo === null) curLo = u;
    if ((blocked || s === steps) && curLo !== null) {
      const hi = blocked ? (-BAR_HALF_W + (2 * BAR_HALF_W * (s - 1)) / steps) : u;
      if (hi - curLo > bestHi - bestLo) { bestLo = curLo; bestHi = hi; }
      curLo = null;
    }
  }
  return bestHi - bestLo >= 0.48 ? [bestLo, bestHi] : null;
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
    const span = trimBarSpanAgainstExcl(mx, mz, nx, nz, tx, tz, adaExcl);
    if (!span) continue;
    const [u0, u1] = span, midU = (u0 + u1) * 0.5, hw = (u1 - u0) * 0.5;
    const bx = mx + nx * midU, bz = mz + nz * midU;
    const barObb = { cx: bx, cz: bz, cos: tz, sin: tx, halfW: hw, halfD: BAR_HALF_T };
    if (activeCorners.length && obbHitsAny(barObb, activeCorners, 0.02)) continue;
    if (emittedOut && obbHitsAny(barObb, emittedOut, 0.08)) continue;
    const yL = sampleFn(mx + nx * u0, mz + nz * u0).y;
    const yR = sampleFn(mx + nx * u1, mz + nz * u1).y;
    pushUpQuad(buckets.paint,
      [mx + nx * u0 - tx * BAR_HALF_T, yL, mz + nz * u0 - tz * BAR_HALF_T],
      [mx + nx * u0 + tx * BAR_HALF_T, yL, mz + nz * u0 + tz * BAR_HALF_T],
      [mx + nx * u1 + tx * BAR_HALF_T, yR, mz + nz * u1 + tz * BAR_HALF_T],
      [mx + nx * u1 - tx * BAR_HALF_T, yR, mz + nz * u1 - tz * BAR_HALF_T],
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

function tightenAdaPaintExcl(route, adaTransferRects) {
  const out = route.aisleObb ? [route.aisleObb] : [];
  for (let i = 0; adaTransferRects && i < adaTransferRects.length; i++) {
    const o = adaTransferRects[i];
    if (o) out.push({ ...o, halfW: Math.max(0.5, o.halfW - 0.04), halfD: Math.max(0.5, o.halfD - 0.14) });
  }
  return out.length ? out : null;
}

function findDrivewayAisleWindow(a, tx, tz, len, preCorridors, startOff, endOff) {
  const winLen = Math.min(TARGET_AISLE_ZEBRA_M, MAX_APRON_ZEBRA_M, len - startOff - endOff);
  const loBound = startOff, hiBound = Math.max(loBound, len - endOff - winLen);
  let bestCenter = null, bestU = Infinity;
  for (let i = 0; preCorridors && i < preCorridors.length; i++) {
    const c = preCorridors[i];
    if (!c || (c.halfW || 0) < 2.0) continue;
    const cdx = c.x0 - c.x1, cdz = c.z0 - c.z1, clen = Math.hypot(cdx, cdz);
    if (clen < 0.5) continue;
    const ux = cdx / clen, uz = cdz / clen;
    const det = tz * ux - tx * uz;
    if (Math.abs(det) < 0.18) continue;
    const rx = c.x0 - a[0], rz = c.z0 - a[1];
    const sHit = (-rx * uz + rz * ux) / det;
    const uHit = (tx * rz - tz * rx) / det;
    if (uHit < -4.0 || uHit > 24.0 || sHit < -1.5 || sHit > len + 1.5) continue;
    const dist = Math.abs(uHit);
    if (dist < bestU) { bestU = dist; bestCenter = sHit; }
  }
  const sCenter = bestCenter !== null ? bestCenter : clamp(startOff + (len - startOff - endOff) * 0.34, loBound + winLen * 0.5, hiBound + winLen * 0.5);
  const w0 = clamp(sCenter - winLen * 0.5, loBound, hiBound);
  return { w0, w1: w0 + winLen, drivewayAligned: bestCenter !== null };
}

function emitRefugeBollard(buckets, wx, wz, yBase) {
  pushLocalBox(buckets.retaining, wx, wz, 1, 0, -0.065, 0.065, -0.065, 0.065, yBase + 0.84, yBase - 0.05, BOLLARD_STEEL[0], BOLLARD_STEEL[1], BOLLARD_STEEL[2]);
  pushLocalBox(buckets.paint, wx, wz, 1, 0, -0.070, 0.070, -0.070, 0.070, yBase + 0.78, yBase + 0.68, TACTILE_YELLOW[0], TACTILE_YELLOW[1], TACTILE_YELLOW[2]);
}

function emitRefugeCurbRamp(buckets, pt, dirX, dirZ, nx, nz, hw, sampleFn) {
  const yAsph = sampleFn(pt[0], pt[1]).y - 0.022, yDeck = yAsph + REFUGE_CURB_H;
  const pOut = [pt[0] - dirX * 0.08, pt[1] - dirZ * 0.08];
  const pIn = [pt[0] + dirX * 0.72, pt[1] + dirZ * 0.72];
  pushUpQuad(buckets.concrete,
    [pOut[0] - nx * hw, yAsph, pOut[1] - nz * hw], [pIn[0] - nx * hw, yDeck, pIn[1] - nz * hw],
    [pIn[0] + nx * hw, yDeck, pIn[1] + nz * hw], [pOut[0] + nx * hw, yAsph, pOut[1] + nz * hw],
    RAMP_CONCRETE[0], RAMP_CONCRETE[1], RAMP_CONCRETE[2], 0.25);
  const t0 = [pt[0] + dirX * 0.10, pt[1] + dirZ * 0.10], t1 = [pt[0] + dirX * 0.36, pt[1] + dirZ * 0.36];
  const yT0 = yAsph + REFUGE_CURB_H * 0.22 + 0.014, yT1 = yAsph + REFUGE_CURB_H * 0.56 + 0.014, tw = hw - 0.10;
  pushUpQuad(buckets.paint,
    [t0[0] - nx * tw, yT0, t0[1] - nz * tw], [t1[0] - nx * tw, yT1, t1[1] - nz * tw],
    [t1[0] + nx * tw, yT1, t1[1] + nz * tw], [t0[0] + nx * tw, yT0, t0[1] + nz * tw],
    TACTILE_YELLOW[0], TACTILE_YELLOW[1], TACTILE_YELLOW[2], 0.5);
}

function emitProtectedRefugeFinger(buckets, a, tx, tz, nx, nz, s0, s1, sampleFn, rampAtStart, rampAtEnd, withPlanter) {
  const span = s1 - s0;
  if (span < 1.35) return;
  const hw = REFUGE_HALF_W, rampLen = 0.72;
  const deckS0 = rampAtStart ? (s0 + rampLen) : s0;
  const deckS1 = rampAtEnd ? (s1 - rampLen) : s1;
  const yaw = Math.atan2(tx, tz), cY = Math.cos(yaw), sY = Math.sin(yaw);
  if (deckS1 > deckS0 + 0.35) {
    const slices = clamp(Math.ceil((deckS1 - deckS0) / 1.8), 1, 10);
    for (let i = 0; i < slices; i++) {
      const sa = deckS0 + ((deckS1 - deckS0) * i) / slices, sb = deckS0 + ((deckS1 - deckS0) * (i + 1)) / slices;
      const sm = (sa + sb) * 0.5, sl = (sb - sa) * 0.5;
      const mx = a[0] + tx * sm, mz = a[1] + tz * sm;
      const gy = sampleFn(mx, mz).y - 0.024, yTop = gy + REFUGE_CURB_H, yBot = gy - 0.20;
      pushLocalBox(buckets.concrete, mx, mz, cY, sY, -hw, hw, -sl - 0.02, sl + 0.02, yTop, yBot, REFUGE_DECK[0], REFUGE_DECK[1], REFUGE_DECK[2]);
      pushLocalBox(buckets.concrete, mx, mz, cY, sY, -hw - 0.08, -hw, -sl - 0.02, sl + 0.02, yTop + 0.015, yBot, REFUGE_CURB[0], REFUGE_CURB[1], REFUGE_CURB[2]);
      pushLocalBox(buckets.concrete, mx, mz, cY, sY, hw, hw + 0.08, -sl - 0.02, sl + 0.02, yTop + 0.015, yBot, REFUGE_CURB[0], REFUGE_CURB[1], REFUGE_CURB[2]);
    }
    if (withPlanter && deckS1 - deckS0 >= 4.2) {
      const pS0 = deckS0 + 0.85, pS1 = deckS1 - 0.85, pm = (pS0 + pS1) * 0.5, pl = (pS1 - pS0) * 0.5;
      const px = a[0] + tx * pm, pz = a[1] + tz * pm, gy = sampleFn(px, pz).y - 0.024 + REFUGE_CURB_H;
      // Sleek recessed planted curb bed on the outer non-driveway border, keeping >=1.45m clear concrete walk.
      pushLocalBox(buckets.mulch, px, pz, cY, sY, hw - 0.42, hw - 0.06, -pl, pl, gy + 0.03, gy - 0.04, 0.24, 0.18, 0.13);
      const nShrub = clamp(Math.floor((pS1 - pS0) / 2.4), 1, 4);
      for (let k = 0; k < nShrub; k++) {
        const ss = pS0 + 0.55 + ((pS1 - pS0 - 1.1) * (nShrub > 1 ? k / (nShrub - 1) : 0.5));
        const sx = a[0] + tx * ss + nx * (hw - 0.24), sz = a[1] + tz * ss + nz * (hw - 0.24);
        const sy = sampleFn(sx, sz).y - 0.024 + REFUGE_CURB_H + 0.03;
        pushLocalBox(buckets.lawn, sx, sz, cY, sY, -0.17, 0.17, -0.22, 0.22, sy + 0.34, sy - 0.02, 0.22, 0.42, 0.18);
      }
    }
    // Protective steel bollards framing zebra-facing nose(s) & spaced along vehicle curb edge.
    const bolS = [];
    if (rampAtStart) bolS.push(deckS0 + 0.18);
    if (rampAtEnd) bolS.push(deckS1 - 0.18);
    const midSpan = deckS1 - deckS0;
    if (midSpan >= 4.5) {
      const nMid = clamp(Math.floor(midSpan / 3.8), 1, 3);
      for (let k = 1; k <= nMid; k++) bolS.push(deckS0 + (midSpan * k) / (nMid + 1));
    }
    for (let k = 0; k < bolS.length; k++) {
      const ss = bolS[k];
      const bx0 = a[0] + tx * ss - nx * (hw - 0.14), bz0 = a[1] + tz * ss - nz * (hw - 0.14);
      emitRefugeBollard(buckets, bx0, bz0, sampleFn(bx0, bz0).y - 0.024 + REFUGE_CURB_H);
      if ((rampAtStart && k === 0) || (rampAtEnd && k === (rampAtStart ? 1 : 0))) {
        const bx1 = a[0] + tx * ss + nx * (hw - 0.14), bz1 = a[1] + tz * ss + nz * (hw - 0.14);
        emitRefugeBollard(buckets, bx1, bz1, sampleFn(bx1, bz1).y - 0.024 + REFUGE_CURB_H);
      }
    }
  }
  if (rampAtStart) emitRefugeCurbRamp(buckets, [a[0] + tx * s0, a[1] + tz * s0], tx, tz, nx, nz, hw, sampleFn);
  if (rampAtEnd) emitRefugeCurbRamp(buckets, [a[0] + tx * s1, a[1] + tz * s1], -tx, -tz, nx, nz, hw, sampleFn);
}

export function emitWalkwayCrosswalk(buckets, cx, cz, cY, sY, g, w, d, route, ty, adaTransferRects = null, emittedBarsOut = null) {
  const rawPts = route.pts;
  if (!rawPts || rawPts.length < 2) return;
  const cornerClear = BAR_HALF_W + BAR_HALF_T + CORNER_LANDING_PAD;
  const pts = collapseShortEndStubs(rawPts, cornerClear + 1.45);
  const sampleFn = (wx, wz) => sampleCrossSurface(wx, wz, cx, cz, cY, sY, g, w, d, route, ty);
  const skipUnpaved = route.landingKind === 'street-sidewalk';
  const adaExcl = tightenAdaPaintExcl(route, adaTransferRects);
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
    const tx = dx / len, tz = dz / len, nx = -tz, nz = tx;
    emitCrosswalkGapBridges(buckets, a, dx, dz, tx, tz, len, sampleFn, ty);
    const needStartCorner = !bridgeCollapsedStub && turns[s - 1] && prevEmitted > 0;
    const startOff = needStartCorner ? cornerClear : 0.20;
    const endOff = turns[s] ? cornerClear : 0.20;
    const usable = len - startOff - endOff;
    if (pts.length >= 3 && usable < 1.35) { prevEmitted = 0; continue; }
    const activeCorners = cornerObbs.filter((c, idx) => c && (idx !== s - 1 || needStartCorner));
    // Long open parking-apron crossings (>6.2m): emit raised concrete protected pedestrian refuge
    // island / sidewalk finger(s), leaving ONLY a concise single-aisle zebra crossing (<=6.2m)!
    if (!skipUnpaved && usable > MAX_APRON_ZEBRA_M) {
      const win = findDrivewayAisleWindow(a, tx, tz, len, route.preCorridors, startOff, endOff);
      const zStart = [a[0] + tx * win.w0, a[1] + tz * win.w0], zLen = win.w1 - win.w0;
      prevEmitted = emitCrosswalkSegmentBars(buckets, zStart, tx, tz, nx, nz, zLen, false, sampleFn, 0.12, 0.12, adaExcl, activeCorners, barTracker);
      if (win.w0 - startOff >= 1.75) {
        emitProtectedRefugeFinger(buckets, a, tx, tz, nx, nz, startOff + 0.10, win.w0 - 0.12, sampleFn, true, true, false);
      }
      if ((len - endOff) - win.w1 >= 1.75) {
        const joinEnd = s === pts.length - 1 ? len : (len - endOff);
        emitProtectedRefugeFinger(buckets, a, tx, tz, nx, nz, win.w1 + 0.12, joinEnd, sampleFn, true, false, true);
      }
      continue;
    }
    prevEmitted = emitCrosswalkSegmentBars(buckets, a, tx, tz, nx, nz, len, skipUnpaved, sampleFn, startOff, endOff, adaExcl, activeCorners, barTracker);
  }
  if (route.needsRamp && route.rampDir) emitCrosswalkLandingRamp(buckets, pts[pts.length - 1], route.rampDir, sampleFn);
}
