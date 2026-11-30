/* unity-realistic-lots-park-entry.js - Pedestrian curb-cut openings linking pocket-park
   walkways straight into carpark interiors: omits blocking bays/motorcycles, breaks the
   raised perimeter curb cleanly, and emits a flush concrete apron + painted walk link. */
import {
  clamp, toW, pushLocalBox, sampleGridY, pushGridStripe
} from './unity-realistic-lots-details.js';
import { makeSegmentObb } from './unity-realistic-lots-union.js';

export const PARK_CUT_HALF_W = 1.15;
const DECK_COL = [0.74, 0.73, 0.70];
const CHEEK_COL = [0.62, 0.61, 0.58];
const TACTILE_YELLOW = [0.92, 0.78, 0.18];
const WALK_WHITE = [0.95, 0.95, 0.93];

let lastCutSig = '';

function buildCutSignature(cuts) {
  if (!Array.isArray(cuts) || !cuts.length) return '';
  return cuts
    .map(c => `${c.lotId || ''}:${Math.round(c.x * 2)},${Math.round(c.z * 2)}`)
    .sort()
    .join('|');
}

export function getParkEntryCuts() {
  if (typeof window === 'undefined') return [];
  return Array.isArray(window.__zomberaParkEntryCuts) ? window.__zomberaParkEntryCuts : [];
}

export function registerParkCutListener(owner, fn) {
  if (typeof window === 'undefined' || typeof fn !== 'function') return () => {};
  const list = (window.__zomberaParkCutListeners = Array.isArray(window.__zomberaParkCutListeners) ? window.__zomberaParkCutListeners : []);
  for (let i = list.length - 1; i >= 0; i--) if (list[i]?._owner === owner) list.splice(i, 1);
  fn._owner = owner;
  list.push(fn);
  return () => { const idx = list.indexOf(fn); if (idx >= 0) list.splice(idx, 1); };
}

export function publishParkEntryCutsFromParks(parksList) {
  if (typeof window === 'undefined') return [];
  const cuts = [];
  for (let i = 0; Array.isArray(parksList) && i < parksList.length; i++) {
    const pk = parksList[i];
    if (!pk || !Array.isArray(pk.paths)) continue;
    for (let k = 0; k < pk.paths.length; k++) {
      const p = pk.paths[k];
      if (!p || !p.isLotLink) continue;
      const ex = Number.isFinite(p.endX) ? p.endX : (pk.px + p.ux * p.len);
      const ez = Number.isFinite(p.endZ) ? p.endZ : (pk.pz + p.uz * p.len);
      cuts.push({ x: ex, z: ez, ux: p.ux, uz: p.uz, lotId: p.targetLotId || '', halfW: PARK_CUT_HALF_W });
    }
  }
  const sig = buildCutSignature(cuts);
  window.__zomberaParkEntryCuts = cuts;
  if (sig !== lastCutSig) {
    lastCutSig = sig;
    const listeners = Array.isArray(window.__zomberaParkCutListeners) ? window.__zomberaParkCutListeners : [];
    for (let i = 0; i < listeners.length; i++) { try { listeners[i](cuts); } catch {} }
  }
  return cuts;
}

function projectCutOntoPrep(prep, cut) {
  const { cx, cz, cY, sY, w, d } = prep;
  const hw = w * 0.5, hd = d * 0.5;
  const dx = cut.x - cx, dz = cut.z - cz;
  const lx = dx * cY - dz * sY, lz = dx * sY + dz * cY;
  const outX = Math.max(0, Math.abs(lx) - hw), outZ = Math.max(0, Math.abs(lz) - hd);
  if (Math.hypot(outX, outZ) > 3.6) return null;
  const distToZ = Math.abs(Math.abs(lz) - hd), distToX = Math.abs(Math.abs(lx) - hw);
  let sideKey, sCenter, edgeLx, edgeLz, inLx, inLz;
  if (distToZ <= distToX) {
    sideKey = lz >= 0 ? 1 : -1;
    sCenter = clamp(lx, -hw + 1.25, hw - 1.25);
    edgeLx = sCenter; edgeLz = sideKey * hd;
    inLx = 0; inLz = -sideKey;
  } else {
    sideKey = lx >= 0 ? 2 : -2;
    sCenter = clamp(lz, -hd + 1.25, hd - 1.25);
    edgeLx = (sideKey > 0 ? 1 : -1) * hw; edgeLz = sCenter;
    inLx = sideKey > 0 ? -1 : 1; inLz = 0;
  }
  const hwCut = cut.halfW || PARK_CUT_HALF_W;
  const edgeW = toW(cx, cz, cY, sY, edgeLx, edgeLz);
  const outW = toW(cx, cz, cY, sY, edgeLx - inLx * 1.15, edgeLz - inLz * 1.15);
  const inDepth = Math.min(5.6, Math.max(3.2, (distToZ <= distToX ? d : w) * 0.28));
  const inW = toW(cx, cz, cY, sY, edgeLx + inLx * inDepth, edgeLz + inLz * inDepth);
  return {
    lotId: prep.lotId, sideKey, sCenter, spanMin: sCenter - hwCut, spanMax: sCenter + hwCut,
    halfW: hwCut, edgeLx, edgeLz, inLx, inLz, inDepth, edgeW, outW, inW
  };
}

function pruneRowAgainstParkCut(rowPlan, prep, proj) {
  if (!rowPlan || !Array.isArray(rowPlan.kept) || !rowPlan.kept.length) return;
  const minX = Math.min(proj.edgeLx, proj.edgeLx + proj.inLx * proj.inDepth) - (proj.inLx === 0 ? proj.halfW + 1.35 : 0.8);
  const maxX = Math.max(proj.edgeLx, proj.edgeLx + proj.inLx * proj.inDepth) + (proj.inLx === 0 ? proj.halfW + 1.35 : 0.8);
  const minZ = Math.min(proj.edgeLz, proj.edgeLz + proj.inLz * proj.inDepth) - (proj.inLz === 0 ? proj.halfW + 1.35 : 0.8);
  const maxZ = Math.max(proj.edgeLz, proj.edgeLz + proj.inLz * proj.inDepth) + (proj.inLz === 0 ? proj.halfW + 1.35 : 0.8);
  const stallHW = (rowPlan.stallW || 3.05) * 0.45;
  rowPlan.kept = rowPlan.kept.filter(slot => {
    const hitsX = (slot.sx + stallHW >= minX) && (slot.sx - stallHW <= maxX);
    const hitsZ = (rowPlan.sz1 >= minZ) && (rowPlan.sz0 <= maxZ);
    if (hitsX && hitsZ) {
      if (rowPlan.ada?.adaSet) rowPlan.ada.adaSet.delete(slot.i);
      if (rowPlan.ada?.aisleSet) rowPlan.ada.aisleSet.delete(slot.i);
      return false;
    }
    return true;
  });
  if (rowPlan.ada?.pairs) {
    rowPlan.ada.pairs = rowPlan.ada.pairs.filter(pr => rowPlan.kept.some(k => k.i === pr.aisle?.i));
  }
}

export function collectAdaCrossingAnchors(carParkPreps) {
  const out = [];
  for (let i = 0; carParkPreps && i < carParkPreps.length; i++) {
    const prep = carParkPreps[i], rps = prep?.carParkPlan?.rowPlans;
    if (!prep || !Array.isArray(rps)) continue;
    const { cx, cz, cY, sY, d, lotId } = prep, hd = d * 0.5;
    for (let r = 0; r < rps.length; r++) {
      const rp = rps[r];
      if (!rp?.ada?.pairs?.length || rp.isParallel) continue;
      const sideKey = rp.backAtZ1 ? 1 : -1, edgeLz = sideKey * hd;
      for (const pair of rp.ada.pairs) {
        if (!pair?.aisle || !pair.route) continue;
        const hasCross = Boolean(pair.route.crossing || pair.route.crossings?.length || pair.route.pts?.length);
        if (!hasCross) continue;
        const sx = pair.aisle.sx;
        const wp = toW(cx, cz, cY, sY, sx, edgeLz);
        out.push({ x: wp[0], z: wp[1], lotId, sideKey, sCenter: sx, halfW: PARK_CUT_HALF_W });
      }
    }
  }
  return out;
}

function findMatchingAdaAisleForCut(prep, proj) {
  const rps = prep?.carParkPlan?.rowPlans;
  if (!Array.isArray(rps) || (proj.sideKey !== 1 && proj.sideKey !== -1)) return null;
  let best = null, bestDx = 2.4;
  for (let r = 0; r < rps.length; r++) {
    const rp = rps[r];
    if (!rp?.ada?.pairs?.length || rp.isParallel) continue;
    const rowSide = rp.backAtZ1 ? 1 : -1;
    if (rowSide !== proj.sideKey) continue;
    for (const pair of rp.ada.pairs) {
      if (!pair?.aisle) continue;
      const d = Math.abs(pair.aisle.sx - proj.sCenter);
      if (d <= bestDx) { bestDx = d; best = pair.aisle; }
    }
  }
  return best;
}

export function applyParkEntryCutsToCarparks(carParkPreps, commPreps, cuts, adaCrossings, crosswalkObbs) {
  if (!Array.isArray(cuts) || !cuts.length) return 0;
  const allPreps = [...(carParkPreps || []), ...(commPreps || [])];
  let applied = 0;
  for (let ci = 0; ci < cuts.length; ci++) {
    const cut = cuts[ci];
    if (!cut || !Number.isFinite(cut.x) || !Number.isFinite(cut.z)) continue;
    let bestPrep = null, bestProj = null, bestD = Infinity;
    for (let pi = 0; pi < allPreps.length; pi++) {
      const p = allPreps[pi];
      if (!p) continue;
      if (cut.lotId && p.lotId === cut.lotId) {
        const pr = projectCutOntoPrep(p, cut);
        if (pr) { bestPrep = p; bestProj = pr; break; }
      }
      const pr = projectCutOntoPrep(p, cut);
      if (!pr) continue;
      const d = Math.hypot(pr.edgeW[0] - cut.x, pr.edgeW[1] - cut.z);
      if (d < bestD) { bestD = d; bestPrep = p; bestProj = pr; }
    }
    if (!bestPrep || !bestProj) continue;
    const matchedAda = findMatchingAdaAisleForCut(bestPrep, bestProj);
    if (matchedAda) {
      const hw = bestPrep.w * 0.5, s = clamp(matchedAda.sx, -hw + 1.25, hw - 1.25);
      bestProj.sCenter = s; bestProj.spanMin = s - bestProj.halfW; bestProj.spanMax = s + bestProj.halfW;
      bestProj.edgeLx = s;
      bestProj.edgeW = toW(bestPrep.cx, bestPrep.cz, bestPrep.cY, bestPrep.sY, s, bestProj.edgeLz);
      bestProj.outW = toW(bestPrep.cx, bestPrep.cz, bestPrep.cY, bestPrep.sY, s, bestProj.edgeLz - bestProj.inLz * 1.15);
      bestProj.inW = toW(bestPrep.cx, bestPrep.cz, bestPrep.cY, bestPrep.sY, s, bestProj.edgeLz + bestProj.inLz * bestProj.inDepth);
      bestProj.alignedToAda = true;
    }
    if (!bestPrep.parkEntryCuts) bestPrep.parkEntryCuts = [];
    bestPrep.parkEntryCuts.push(bestProj);
    const crossing = {
      x0: bestProj.outW[0], z0: bestProj.outW[1], x1: bestProj.inW[0], z1: bestProj.inW[1],
      halfW: bestProj.halfW, breakWidth: bestProj.halfW * 2,
      lotId: bestPrep.lotId, sideKey: bestProj.sideKey,
      spanMin: bestProj.spanMin, spanMax: bestProj.spanMax, kind: 'park-walk-entry'
    };
    if (adaCrossings) adaCrossings.push(crossing);
    const obb = makeSegmentObb(bestProj.outW, bestProj.inW, bestProj.halfW + 0.35, 0.25);
    if (obb && crosswalkObbs) crosswalkObbs.push({ ...obb, lotId: bestPrep.lotId, kind: 'park-walk-entry' });
    if (!bestProj.alignedToAda) {
      if (bestPrep.commRowPlan) pruneRowAgainstParkCut(bestPrep.commRowPlan, bestPrep, bestProj);
      if (bestPrep.carParkPlan?.rowPlans) {
        for (const rp of bestPrep.carParkPlan.rowPlans) pruneRowAgainstParkCut(rp, bestPrep, bestProj);
      }
    }
    applied++;
  }
  return applied;
}

export function emitParkEntryCurbCutAprons(buckets, prep, g, ty, reg) {
  if (!prep?.parkEntryCuts?.length || !g) return 0;
  const { cx, cz, cY, sY, w, d, lotId } = prep;
  let emitted = 0;
  for (let i = 0; i < prep.parkEntryCuts.length; i++) {
    const c = prep.parkEntryCuts[i], hw = c.halfW;
    const isZ = c.sideKey === 1 || c.sideKey === -1;
    const a0 = isZ ? c.sCenter - hw : c.edgeLx - c.inLx * 0.85;
    const a1 = isZ ? c.sCenter + hw : c.edgeLx + c.inLx * 1.35;
    const b0 = isZ ? c.edgeLz - c.inLz * 0.85 : c.sCenter - hw;
    const b1 = isZ ? c.edgeLz + c.inLz * 1.35 : c.sCenter + hw;
    const x0 = Math.min(a0, a1), x1 = Math.max(a0, a1), z0 = Math.min(b0, b1), z1 = Math.max(b0, b1);
    const gy = sampleGridY(g, w, d, clamp(c.edgeLx, -w * 0.5, w * 0.5), clamp(c.edgeLz, -d * 0.5, d * 0.5));
    // Flush pale-concrete curb-cut apron smoothly bridging park path onto carpark asphalt.
    pushLocalBox(buckets.concrete, cx, cz, cY, sY, x0, x1, z0, z1, gy + 0.032, gy - 0.28, DECK_COL[0], DECK_COL[1], DECK_COL[2]);
    // Low concrete cheek curbs framing the 2.3m opening on both flanks.
    if (isZ) {
      pushLocalBox(buckets.concrete, cx, cz, cY, sY, x0 - 0.14, x0, z0, z1, gy + 0.11, gy - 0.25, CHEEK_COL[0], CHEEK_COL[1], CHEEK_COL[2]);
      pushLocalBox(buckets.concrete, cx, cz, cY, sY, x1, x1 + 0.14, z0, z1, gy + 0.11, gy - 0.25, CHEEK_COL[0], CHEEK_COL[1], CHEEK_COL[2]);
      const zTac = c.edgeLz + c.inLz * 1.05;
      pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, x0 + 0.10, zTac, x1 - 0.10, zTac, 0.22, 0.044, TACTILE_YELLOW);
      // When aligned directly into an existing blue-hatched ADA transfer aisle, keep its blue hatch clean.
      if (!c.alignedToAda) {
        const zInEnd = clamp(c.edgeLz + c.inLz * c.inDepth, -d * 0.5 + 0.3, d * 0.5 - 0.3);
        pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, x0 + 0.06, c.edgeLz + c.inLz * 1.35, x0 + 0.06, zInEnd, 0.075, 0.040, WALK_WHITE);
        pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, x1 - 0.06, c.edgeLz + c.inLz * 1.35, x1 - 0.06, zInEnd, 0.075, 0.040, WALK_WHITE);
        for (let k = 1; k <= 4; k++) {
          const zBar = c.edgeLz + c.inLz * (1.55 + k * 0.82);
          if (Math.abs(zBar) > d * 0.5 - 0.3) break;
          pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, x0 + 0.22, zBar, x1 - 0.22, zBar, 0.24, 0.041, WALK_WHITE);
        }
      }
    } else {
      pushLocalBox(buckets.concrete, cx, cz, cY, sY, x0, x1, z0 - 0.14, z0, gy + 0.11, gy - 0.25, CHEEK_COL[0], CHEEK_COL[1], CHEEK_COL[2]);
      pushLocalBox(buckets.concrete, cx, cz, cY, sY, x0, x1, z1, z1 + 0.14, gy + 0.11, gy - 0.25, CHEEK_COL[0], CHEEK_COL[1], CHEEK_COL[2]);
      const xTac = c.edgeLx + c.inLx * 1.05;
      pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, xTac, z0 + 0.10, xTac, z1 - 0.10, 0.22, 0.044, TACTILE_YELLOW);
      const xInEnd = clamp(c.edgeLx + c.inLx * c.inDepth, -w * 0.5 + 0.3, w * 0.5 - 0.3);
      pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, c.edgeLx + c.inLx * 1.35, z0 + 0.06, xInEnd, z0 + 0.06, 0.075, 0.040, WALK_WHITE);
      pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, c.edgeLx + c.inLx * 1.35, z1 - 0.06, xInEnd, z1 - 0.06, 0.075, 0.040, WALK_WHITE);
      for (let k = 1; k <= 4; k++) {
        const xBar = c.edgeLx + c.inLx * (1.55 + k * 0.82);
        if (Math.abs(xBar) > w * 0.5 - 0.3) break;
        pushGridStripe(buckets, cx, cz, cY, sY, g, w, d, xBar, z0 + 0.22, xBar, z1 - 0.22, 0.24, 0.041, WALK_WHITE);
      }
    }
    const corrObb = makeSegmentObb(c.outW, c.inW, hw + 0.35, 0.25);
    if (corrObb && reg?.entryStairCorridors) reg.entryStairCorridors.push({ ...corrObb, lotId, kind: 'park-walk-entry' });
    if (corrObb && reg?.adaTransferRects) reg.adaTransferRects.push({ ...corrObb, lotId, kind: 'park-walk-entry' });
    emitted++;
  }
  return emitted;
}
