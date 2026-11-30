/* fence-termination.js - Graph-based yard fence chain decomposition and dangling-span pruning.
   Ensures surviving fence runs terminate cleanly at parcel corners, building abutments, or paired
   driveway/path openings, trims T-junction overhang spurs flush to the crossing boundary, and
   culls isolated or unanchored loose spans in open lawns. */

import { cullOversizedResidentialFences } from './fence-plot-cap.js';

const GRID_CELL = 8;
const CONT_GAP_SQ = 1.15 * 1.15;
const CORNER_GAP_SQ = 1.45 * 1.45;
const COLLINEAR_DOT = 0.88;
const BLDG_ABUT_PAD = 3.6;
const GATE_MIN_DIST = 1.35;
const GATE_MAX_DIST = 7.8;
const GATE_LAT_MAX = 1.35;
const T_OVERHANG_MAX = 13.5;
const T_OVERHANG_ROAD_MAX = 15.5;
const T_MIN_KEPT = 2.0;
const MIN_TRIM_STUB = 0.55;
const MAX_PRUNE_PASSES = 6;

const gKey = (ix, iz) => (ix + 32768) * 65536 + (iz + 32768);

function buildSegList(polyMeshes) {
  const segs = [];
  for (const rec of polyMeshes) {
    if (!rec.isFence || rec.isCliff || !Array.isArray(rec._activeSlots)) continue;
    for (let ai = 0; ai < rec._activeSlots.length; ai++) {
      const item = rec._activeSlots[ai];
      const s = item.slot;
      const ax = s.x0 ?? s.x, az = s.z0 ?? s.z, bx = s.x1 ?? s.x, bz = s.z1 ?? s.z;
      const dx = bx - ax, dz = bz - az, len = Math.hypot(dx, dz);
      if (len < 0.2) continue;
      segs.push({
        id: segs.length, rec, activeIdx: ai, slotIdx: item.idx, slot: s,
        ax, az, bx, bz, ux: dx / len, uz: dz / len, len, alive: true, trimmed: false
      });
    }
  }
  return segs;
}

function buildSegGrid(segs) {
  const grid = new Map();
  for (let i = 0; i < segs.length; i++) {
    const s = segs[i];
    const x0 = Math.floor((Math.min(s.ax, s.bx) - 1.5) / GRID_CELL);
    const x1 = Math.floor((Math.max(s.ax, s.bx) + 1.5) / GRID_CELL);
    const z0 = Math.floor((Math.min(s.az, s.bz) - 1.5) / GRID_CELL);
    const z1 = Math.floor((Math.max(s.az, s.bz) + 1.5) / GRID_CELL);
    for (let ix = x0; ix <= x1; ix++) {
      for (let iz = z0; iz <= z1; iz++) {
        const k = gKey(ix, iz), arr = grid.get(k);
        if (arr) arr.push(i); else grid.set(k, [i]);
      }
    }
  }
  return grid;
}

function queryNearbySegs(grid, x, z, radius) {
  const rC = Math.max(1, Math.ceil(radius / GRID_CELL));
  const cx = Math.floor(x / GRID_CELL), cz = Math.floor(z / GRID_CELL);
  const seen = new Set(), out = [];
  for (let ix = cx - rC; ix <= cx + rC; ix++) {
    for (let iz = cz - rC; iz <= cz + rC; iz++) {
      const arr = grid.get(gKey(ix, iz));
      if (!arr) continue;
      for (let i = 0; i < arr.length; i++) {
        const id = arr[i];
        if (!seen.has(id)) { seen.add(id); out.push(id); }
      }
    }
  }
  return out;
}

function pointToSegDistSq(px, pz, s) {
  const dx = s.bx - s.ax, dz = s.bz - s.az, l2 = dx * dx + dz * dz;
  const t = l2 > 1e-6 ? Math.max(0, Math.min(1, ((px - s.ax) * dx + (pz - s.az) * dz) / l2)) : 0;
  return (s.ax + dx * t - px) ** 2 + (s.az + dz * t - pz) ** 2;
}

function endpointCoords(s, endIdx) {
  return endIdx === 0
    ? { x: s.ax, z: s.az, ox: -s.ux, oz: -s.uz }
    : { x: s.bx, z: s.bz, ox: s.ux, oz: s.uz };
}

function findContinuation(segs, grid, segId, endIdx) {
  const s = segs[segId], ep = endpointCoords(s, endIdx);
  const near = queryNearbySegs(grid, ep.x, ep.z, 2.0);
  let best = null, bestD2 = CONT_GAP_SQ;
  for (let i = 0; i < near.length; i++) {
    const j = near[i];
    if (j === segId || !segs[j].alive) continue;
    const o = segs[j];
    const da = (o.ax - ep.x) ** 2 + (o.az - ep.z) ** 2;
    const db = (o.bx - ep.x) ** 2 + (o.bz - ep.z) ** 2;
    if (da <= db && da <= bestD2) {
      if (ep.ox * o.ux + ep.oz * o.uz >= COLLINEAR_DOT) { bestD2 = da; best = { id: j, enterEnd: 0, exitEnd: 1 }; }
    } else if (db <= bestD2) {
      if (ep.ox * -o.ux + ep.oz * -o.uz >= COLLINEAR_DOT) { bestD2 = db; best = { id: j, enterEnd: 1, exitEnd: 0 }; }
    }
  }
  return best;
}

function hasCornerAt(segs, grid, segId, x, z, ux, uz, chainSet) {
  const near = queryNearbySegs(grid, x, z, 2.2);
  for (let i = 0; i < near.length; i++) {
    const j = near[i];
    if (j === segId || !segs[j].alive || (chainSet && chainSet.has(j))) continue;
    const o = segs[j];
    if (pointToSegDistSq(x, z, o) > CORNER_GAP_SQ) continue;
    if (Math.abs(ux * o.ux + uz * o.uz) < COLLINEAR_DOT) return true;
  }
  return false;
}

function hasPairedGateAt(segs, grid, segId, ep, chainSet, ctx) {
  const near = queryNearbySegs(grid, ep.x + ep.ox * 4.0, ep.z + ep.oz * 4.0, GATE_MAX_DIST + 1.5);
  for (let i = 0; i < near.length; i++) {
    const j = near[i];
    if (j === segId || !segs[j].alive || (chainSet && chainSet.has(j))) continue;
    const o = segs[j];
    if (Math.abs(ep.ox * o.ux + ep.oz * o.uz) < 0.85) continue;
    for (let e = 0; e < 2; e++) {
      const qx = e === 0 ? o.ax : o.bx, qz = e === 0 ? o.az : o.bz;
      const vx = qx - ep.x, vz = qz - ep.z;
      const along = vx * ep.ox + vz * ep.oz;
      if (along < GATE_MIN_DIST || along > GATE_MAX_DIST) continue;
      const lat = Math.abs(vx * -ep.oz + vz * ep.ox);
      if (lat > GATE_LAT_MAX) continue;
      const mx = (ep.x + qx) * 0.5, mz = (ep.z + qz) * 0.5;
      const validOpening = (ctx.inDriveway && ctx.inDriveway(mx, mz))
        || (ctx.inEntryStair && ctx.inEntryStair(mx, mz))
        || (ctx.isFrontGate && ctx.isFrontGate(mx, mz))
        || (along <= 4.6 && ctx.isInsideBuilding && ctx.isInsideBuilding(mx, mz, 9.5));
      if (validOpening) return true;
    }
  }
  return false;
}

function isEndBuildingAnchored(ep, ctx) {
  if (!ctx.isInsideBuilding) return false;
  return ctx.isInsideBuilding(ep.x, ep.z, BLDG_ABUT_PAD)
    || ctx.isInsideBuilding(ep.x + ep.ox * 1.4, ep.z + ep.oz * 1.4, 2.2);
}

function walkHalfChain(segs, grid, startId, startEnd, visited) {
  const out = [];
  let curId = startId, exitEnd = startEnd;
  for (let guard = 0; guard < 128; guard++) {
    const cur = segs[curId], ep = endpointCoords(cur, exitEnd);
    if (hasCornerAt(segs, grid, curId, ep.x, ep.z, cur.ux, cur.uz, null)) break;
    const next = findContinuation(segs, grid, curId, exitEnd);
    if (!next || visited[next.id]) break;
    visited[next.id] = 1;
    out.push({ id: next.id, enterEnd: next.enterEnd, exitEnd: next.exitEnd });
    curId = next.id;
    exitEnd = next.exitEnd;
  }
  return out;
}

function buildChains(segs, grid) {
  const visited = new Uint8Array(segs.length), chains = [];
  for (let i = 0; i < segs.length; i++) {
    if (!segs[i].alive || visited[i]) continue;
    visited[i] = 1;
    const fwd = walkHalfChain(segs, grid, i, 1, visited);
    const bwd = walkHalfChain(segs, grid, i, 0, visited);
    const ids = [], dirs = [];
    for (let k = bwd.length - 1; k >= 0; k--) {
      ids.push(bwd[k].id);
      dirs.push(bwd[k].exitEnd === 0);
    }
    ids.push(i);
    dirs.push(true);
    for (let k = 0; k < fwd.length; k++) {
      ids.push(fwd[k].id);
      dirs.push(fwd[k].enterEnd === 0);
    }
    const firstId = ids[0], lastId = ids[ids.length - 1];
    const firstEnd = bwd.length ? bwd[bwd.length - 1].exitEnd : 0;
    const lastEnd = fwd.length ? fwd[fwd.length - 1].exitEnd : 1;
    let totalLen = 0;
    for (const id of ids) totalLen += segs[id].len;
    chains.push({ ids, dirs, set: new Set(ids), firstId, firstEnd, lastId, lastEnd, totalLen });
  }
  return chains;
}

function classifyEnd(segs, grid, segId, endIdx, chainSet, ctx) {
  const s = segs[segId], ep = endpointCoords(s, endIdx);
  if (hasCornerAt(segs, grid, segId, ep.x, ep.z, s.ux, s.uz, chainSet)) return 'corner';
  if (isEndBuildingAnchored(ep, ctx)) return 'building';
  if (hasPairedGateAt(segs, grid, segId, ep, chainSet, ctx)) return 'gate';
  return 'loose';
}

function cullChain(segs, chain) {
  for (let i = 0; i < chain.ids.length; i++) segs[chain.ids[i]].alive = false;
}

function isDanglingFrontSpur(segs, chain, aKind, bKind, ctx) {
  const oneCornerLoose = (aKind === 'loose' && bKind === 'corner') || (bKind === 'loose' && aKind === 'corner');
  if (!oneCornerLoose) return false;
  const looseId = aKind === 'loose' ? chain.firstId : chain.lastId;
  const looseEnd = aKind === 'loose' ? chain.firstEnd : chain.lastEnd;
  const ep = endpointCoords(segs[looseId], looseEnd);
  const nearRoadFront = Boolean(ctx.isNearRoad && ctx.isNearRoad(ep.x, ep.z, 13.5));
  if (chain.totalLen <= 11.5) return true;
  return nearRoadFront && chain.totalLen <= 15.5;
}

function isPlanterCutStub(segs, chain, aKind, bKind, ctx) {
  if (!ctx.inPlanter) return false;
  const aLoose = aKind === 'loose', bLoose = bKind === 'loose';
  if (!aLoose && !bLoose) return false;
  const epA = endpointCoords(segs[chain.firstId], chain.firstEnd);
  const epB = endpointCoords(segs[chain.lastId], chain.lastEnd);
  const nearA = aLoose && ctx.inPlanter(epA.x, epA.z);
  const nearB = bLoose && ctx.inPlanter(epB.x, epB.z);
  if (!nearA && !nearB) return false;
  if (aLoose && bLoose) return chain.totalLen <= 26.0;
  return chain.totalLen <= 12.5;
}

function shouldCullChain(segs, chain, aKind, bKind, ctx) {
  if (aKind === 'loose' && bKind === 'loose' && chain.totalLen <= 20.0) return true;
  if ((aKind === 'loose' || bKind === 'loose') && chain.totalLen <= 5.5) return true;
  if (isPlanterCutStub(segs, chain, aKind, bKind, ctx)) return true;
  return isDanglingFrontSpur(segs, chain, aKind, bKind, ctx);
}

function closestPointOnSeg(s, o) {
  const det = s.ux * o.uz - s.uz * o.ux;
  if (Math.abs(det) > 0.12) {
    const rx = o.ax - s.ax, rz = o.az - s.az;
    const ts = (rx * o.uz - rz * o.ux) / det;
    const to = (rx * s.uz - rz * s.ux) / det;
    if (ts >= 0 && ts <= s.len && to >= 0 && to <= o.len) return { ts, distSq: 0 };
  }
  let bestD2 = Infinity, bestT = 0;
  const checkOtherPt = (qx, qz) => {
    const t = Math.max(0, Math.min(s.len, (qx - s.ax) * s.ux + (qz - s.az) * s.uz));
    const d2 = (s.ax + s.ux * t - qx) ** 2 + (s.az + s.uz * t - qz) ** 2;
    if (d2 < bestD2) { bestD2 = d2; bestT = t; }
  };
  const checkSelfEnd = (sx, sz, ts) => {
    const u = Math.max(0, Math.min(o.len, (sx - o.ax) * o.ux + (sz - o.az) * o.uz));
    const d2 = (o.ax + o.ux * u - sx) ** 2 + (o.az + o.uz * u - sz) ** 2;
    if (d2 < bestD2) { bestD2 = d2; bestT = ts; }
  };
  checkOtherPt(o.ax, o.az);
  checkOtherPt(o.bx, o.bz);
  checkSelfEnd(s.ax, s.az, 0);
  checkSelfEnd(s.bx, s.bz, s.len);
  return { ts: bestT, distSq: bestD2 };
}

function updateSegTJunctionBounds(segs, grid, seg, segStart, dirFwd, chainSet, totalLen, bounds) {
  const mx = (seg.ax + seg.bx) * 0.5, mz = (seg.az + seg.bz) * 0.5;
  const near = queryNearbySegs(grid, mx, mz, seg.len * 0.5 + 2.0);
  for (let i = 0; i < near.length; i++) {
    const j = near[i];
    if (j === seg.id || !segs[j].alive || chainSet.has(j)) continue;
    const o = segs[j];
    if (Math.abs(seg.ux * o.ux + seg.uz * o.uz) >= COLLINEAR_DOT) continue;
    const cp = closestPointOnSeg(seg, o);
    if (cp.distSq > CORNER_GAP_SQ) continue;
    const pos = segStart + (dirFwd ? cp.ts : (seg.len - cp.ts));
    if (pos <= MIN_TRIM_STUB || pos >= totalLen - MIN_TRIM_STUB) continue;
    if (pos < bounds.min) bounds.min = pos;
    if (pos > bounds.max) bounds.max = pos;
  }
}

function findChainTJunctionBounds(segs, grid, chain) {
  const bounds = { min: Infinity, max: -Infinity };
  let segStart = 0;
  for (let k = 0; k < chain.ids.length; k++) {
    const seg = segs[chain.ids[k]];
    updateSegTJunctionBounds(segs, grid, seg, segStart, chain.dirs[k], chain.set, chain.totalLen, bounds);
    segStart += seg.len;
  }
  return bounds.min <= bounds.max ? bounds : null;
}

function isOverhangSpur(ep, overhang, ctx) {
  if (overhang <= T_OVERHANG_MAX) return true;
  if (ctx.inPlanter && ctx.inPlanter(ep.x, ep.z) && overhang <= 18.0) return true;
  const nearRoad = Boolean(ctx.isNearRoad && ctx.isNearRoad(ep.x, ep.z, 13.5));
  return nearRoad && overhang <= T_OVERHANG_ROAD_MAX;
}

function trimSegLocalSpan(seg, t0, t1) {
  const newLen = t1 - t0;
  if (newLen < MIN_TRIM_STUB) { seg.alive = false; return { pruned: 1, trimmed: 0 }; }
  if (t0 <= 0.05 && t1 >= seg.len - 0.05) return { pruned: 0, trimmed: 0 };
  const nx0 = seg.ax + seg.ux * t0, nz0 = seg.az + seg.uz * t0;
  const nx1 = seg.ax + seg.ux * t1, nz1 = seg.az + seg.uz * t1;
  const shift = (t0 + t1) * 0.5 - seg.len * 0.5;
  const nx = (nx0 + nx1) * 0.5, nz = (nz0 + nz1) * 0.5;
  const ny = seg.slot.y + shift * Math.tan(seg.slot.pitch || 0);
  seg.ax = nx0; seg.az = nz0; seg.bx = nx1; seg.bz = nz1; seg.len = newLen;
  seg.slot = { ...seg.slot, x: nx, y: ny, z: nz, x0: nx0, z0: nz0, x1: nx1, z1: nz1, step: newLen };
  seg.trimmed = true;
  return { pruned: 0, trimmed: 1 };
}

function applyChainTrim(segs, chain, keepLo, keepHi) {
  let segStart = 0, pruned = 0, trimmed = 0;
  for (let k = 0; k < chain.ids.length; k++) {
    const seg = segs[chain.ids[k]], segEnd = segStart + seg.len;
    const lo = Math.max(segStart, keepLo), hi = Math.min(segEnd, keepHi);
    if (hi - lo < MIN_TRIM_STUB) {
      seg.alive = false;
      pruned++;
    } else if (lo > segStart + 0.05 || hi < segEnd - 0.05) {
      const t0 = chain.dirs[k] ? (lo - segStart) : (segEnd - hi);
      const t1 = chain.dirs[k] ? (hi - segStart) : (segEnd - lo);
      const res = trimSegLocalSpan(seg, t0, t1);
      pruned += res.pruned;
      trimmed += res.trimmed;
    }
    segStart = segEnd;
  }
  return { pruned, trimmed };
}

function trimChainOverhang(segs, grid, chain, aKind, bKind, ctx) {
  if (aKind !== 'loose' && bKind !== 'loose') return { pruned: 0, trimmed: 0 };
  const bounds = findChainTJunctionBounds(segs, grid, chain);
  if (!bounds) return { pruned: 0, trimmed: 0 };
  const epA = endpointCoords(segs[chain.firstId], chain.firstEnd);
  const epB = endpointCoords(segs[chain.lastId], chain.lastEnd);
  const canTrimA = aKind === 'loose' && (chain.totalLen - bounds.min) >= T_MIN_KEPT && isOverhangSpur(epA, bounds.min, ctx);
  const overB = chain.totalLen - bounds.max;
  const canTrimB = bKind === 'loose' && bounds.max >= T_MIN_KEPT && isOverhangSpur(epB, overB, ctx);
  if (!canTrimA && !canTrimB) return { pruned: 0, trimmed: 0 };
  let keepLo = canTrimA ? bounds.min : 0;
  let keepHi = canTrimB ? bounds.max : chain.totalLen;
  if (keepHi - keepLo < T_MIN_KEPT) {
    if (bounds.min <= overB) keepHi = chain.totalLen;
    else keepLo = 0;
  }
  return applyChainTrim(segs, chain, keepLo, keepHi);
}

function segObbHitInterval(seg, obb, pad = 0.15) {
  const dx = seg.ax - obb.cx, dz = seg.az - obb.cz, c = obb.cos, s = obb.sin;
  const ox = dx * c - dz * s, oz = dx * s + dz * c, vx = seg.ux * c - seg.uz * s, vz = seg.ux * s + seg.uz * c;
  let t0 = 0, t1 = seg.len;
  const clip = (p, v, h) => {
    if (Math.abs(v) < 1e-6) return Math.abs(p) <= h;
    const a = (-h - p) / v, b = (h - p) / v;
    t0 = Math.max(t0, Math.min(a, b)); t1 = Math.min(t1, Math.max(a, b));
    return t0 <= t1;
  };
  return (clip(ox, vx, obb.halfW + pad) && clip(oz, vz, obb.halfD + pad) && t1 > t0 + 0.02) ? [t0, t1] : null;
}

function cullYardFenceZoneSegments(segs, zones) {
  if (!Array.isArray(zones) || !zones.length) return { pruned: 0, trimmed: 0 };
  let pruned = 0, trimmed = 0;
  for (let i = 0; i < segs.length; i++) {
    const seg = segs[i];
    if (!seg.alive) continue;
    let keepLo = 0, keepHi = seg.len;
    for (let z = 0; z < zones.length; z++) {
      const hit = zones[z] ? segObbHitInterval(seg, zones[z], 0.15) : null;
      if (!hit) continue;
      if (hit[0] <= keepLo + 0.2 && hit[1] >= keepHi - 0.2) { keepLo = keepHi; break; }
      if (hit[0] - keepLo >= keepHi - hit[1]) keepHi = Math.min(keepHi, hit[0]);
      else keepLo = Math.max(keepLo, hit[1]);
    }
    if (keepHi - keepLo < MIN_TRIM_STUB) { seg.alive = false; pruned++; }
    else if (keepLo > 0.05 || keepHi < seg.len - 0.05) {
      const res = trimSegLocalSpan(seg, keepLo, keepHi);
      pruned += res.pruned; trimmed += res.trimmed;
    }
  }
  return { pruned, trimmed };
}

function findCornerChainIdx(segs, grid, chain, cornerEnd, chainOfSeg) {
  const segId = cornerEnd === 0 ? chain.firstId : chain.lastId;
  const s = segs[segId], ep = endpointCoords(s, cornerEnd === 0 ? chain.firstEnd : chain.lastEnd);
  const near = queryNearbySegs(grid, ep.x, ep.z, 2.2);
  let match = -1;
  for (let i = 0; i < near.length; i++) {
    const j = near[i], o = segs[j];
    if (j === segId || !o.alive || chain.set.has(j) || pointToSegDistSq(ep.x, ep.z, o) > CORNER_GAP_SQ) continue;
    if (Math.abs(s.ux * o.ux + s.uz * o.uz) >= COLLINEAR_DOT) continue;
    const ci = chainOfSeg.get(j);
    if (ci === undefined) continue;
    if (match >= 0 && match !== ci) return -1;
    match = ci;
  }
  return match;
}

function pruneFloatingLStubs(segs, grid, chains, kinds) {
  const chainOfSeg = new Map(), dead = new Uint8Array(chains.length);
  for (let i = 0; i < chains.length; i++) for (const id of chains[i].ids) chainOfSeg.set(id, i);
  const isOneCL = k => (k.a === 'corner' && k.b === 'loose') || (k.b === 'corner' && k.a === 'loose');
  let pruned = 0;
  for (let i = 0; i < chains.length; i++) {
    const a = kinds[i], cA = chains[i];
    if (dead[i] || !isOneCL(a) || cA.totalLen > 20.0) continue;
    const j = findCornerChainIdx(segs, grid, cA, a.a === 'corner' ? 0 : 1, chainOfSeg);
    if (j <= i || dead[j]) continue;
    const b = kinds[j], cB = chains[j];
    if (!isOneCL(b) || cB.totalLen > 20.0 || cA.totalLen + cB.totalLen > 34.0) continue;
    if (findCornerChainIdx(segs, grid, cB, b.a === 'corner' ? 0 : 1, chainOfSeg) !== i) continue;
    dead[i] = dead[j] = 1;
    cullChain(segs, cA); cullChain(segs, cB);
    pruned += cA.ids.length + cB.ids.length;
  }
  return pruned;
}

function runPrunePass(segs, grid, ctx) {
  const chains = buildChains(segs, grid);
  const toCull = [], trimCandidates = [], kinds = new Array(chains.length);
  for (let i = 0; i < chains.length; i++) {
    const c = chains[i];
    const aKind = classifyEnd(segs, grid, c.firstId, c.firstEnd, c.set, ctx);
    const bKind = classifyEnd(segs, grid, c.lastId, c.lastEnd, c.set, ctx);
    kinds[i] = { a: aKind, b: bKind };
    if (shouldCullChain(segs, c, aKind, bKind, ctx)) toCull.push(c);
    else if (aKind === 'loose' || bKind === 'loose') trimCandidates.push({ c, aKind, bKind });
  }
  let pruned = 0, trimmed = 0;
  for (let i = 0; i < toCull.length; i++) {
    cullChain(segs, toCull[i]);
    pruned += toCull[i].ids.length;
  }
  if (pruned === 0) pruned += pruneFloatingLStubs(segs, grid, chains, kinds);
  for (let i = 0; i < trimCandidates.length; i++) {
    const { c, aKind, bKind } = trimCandidates[i];
    const res = trimChainOverhang(segs, grid, c, aKind, bKind, ctx);
    pruned += res.pruned;
    trimmed += res.trimmed;
  }
  return { pruned, trimmed };
}

export function pruneDanglingFenceSlots(polyMeshes, ctx = {}) {
  const segs = buildSegList(polyMeshes);
  if (!segs.length) return { total: 0, pruned: 0, trimmed: 0 };
  const zRes = cullYardFenceZoneSegments(segs, ctx.yardFenceZones);
  const capPruned = cullOversizedResidentialFences(segs, ctx);
  const grid = buildSegGrid(segs);
  let pruned = zRes.pruned + capPruned, trimmed = zRes.trimmed;

  for (let pass = 0; pass < MAX_PRUNE_PASSES; pass++) {
    const res = runPrunePass(segs, grid, ctx);
    pruned += res.pruned;
    trimmed += res.trimmed;
    if (res.pruned === 0 && res.trimmed === 0) break;
  }

  for (const rec of polyMeshes) {
    if (!rec.isFence || rec.isCliff || !Array.isArray(rec._activeSlots)) continue;
    rec._prunedSet = new Set();
  }
  for (let i = 0; i < segs.length; i++) {
    const seg = segs[i];
    if (!seg.alive) seg.rec._prunedSet.add(seg.slotIdx);
    else if (seg.trimmed) seg.rec._activeSlots[seg.activeIdx].slot = seg.slot;
  }
  if (typeof ctx.hideInst === 'function' && typeof ctx.composePoly === 'function') {
    for (const rec of polyMeshes) {
      if (!rec.isFence || rec.isCliff || !rec._activeSlots) continue;
      for (let k = 0; k < rec._activeSlots.length; k++) {
        const { idx, slot } = rec._activeSlots[k];
        if (rec._prunedSet && rec._prunedSet.has(idx)) ctx.hideInst(rec.mesh, idx, slot.x, slot.y, slot.z);
        else ctx.composePoly(rec.mesh, idx, slot, rec);
      }
      rec.mesh.instanceMatrix.needsUpdate = true;
    }
  }
  return { total: segs.length, pruned, trimmed };
}
