/* dressing-clip.js - 3D powerline roof-volume clearance and exact segment-vs-OBB / corridor
   clipping for fences against entrance stairs, landings, car parks, and driveway corridors. */

const WIRE_B_HPAD = 1.25;
const WIRE_RIDGE_CLEAR = 1.4;
const WIRE_MAX_LIFT = 1.15;
const WIRE_SAMPLES = 16;
const STAIR_CLIP_PAD = 0.22;
const CARPARK_CLIP_PAD = 0.55;

function obbFrame(obb) {
  const c = Number.isFinite(obb.cos) ? obb.cos : Math.cos(obb.yaw || 0);
  const s = Number.isFinite(obb.sin) ? obb.sin : Math.sin(obb.yaw || 0);
  return { c, s };
}

function pointInObb(obb, x, z, extraPad = 0) {
  if (!obb || !Number.isFinite(obb.cx) || !Number.isFinite(obb.cz)) return false;
  const { c, s } = obbFrame(obb);
  const dx = x - obb.cx, dz = z - obb.cz;
  const hw = (Number(obb.halfW) || 0) + extraPad;
  const hd = (Number(obb.halfD) || 0) + extraPad;
  return Math.abs(dx * c - dz * s) <= hw && Math.abs(dx * s + dz * c) <= hd;
}

export function inEntryStairCorridor(stairs, x, z, extraPad = 0) {
  if (!Array.isArray(stairs) || !stairs.length) return false;
  for (let i = 0; i < stairs.length; i++) {
    if (pointInObb(stairs[i], x, z, extraPad)) return true;
  }
  return false;
}

function obbCorners(obb, pad = 0) {
  const { c, s } = obbFrame(obb);
  const hw = (Number(obb.halfW) || 0) + pad, hd = (Number(obb.halfD) || 0) + pad;
  return [
    [obb.cx + hw * c + hd * s, obb.cz - hw * s + hd * c],
    [obb.cx - hw * c + hd * s, obb.cz + hw * s + hd * c],
    [obb.cx + hw * c - hd * s, obb.cz - hw * s - hd * c],
    [obb.cx - hw * c - hd * s, obb.cz + hw * s - hd * c]
  ];
}

export function vehicleFootprintHitsObbs(cx, cz, yaw, halfW, halfL, obbs, pad = 0.25) {
  if (!Array.isArray(obbs) || !obbs.length) return false;
  const cv = Math.cos(yaw || 0), sv = Math.sin(yaw || 0);
  const vehObb = { cx, cz, cos: cv, sin: sv, halfW: halfW + pad, halfD: halfL + pad };
  const pts = [
    [cx, cz],
    [cx + halfW * cv + halfL * sv, cz - halfW * sv + halfL * cv],
    [cx - halfW * cv + halfL * sv, cz + halfW * sv + halfL * cv],
    [cx + halfW * cv - halfL * sv, cz - halfW * sv - halfL * cv],
    [cx - halfW * cv - halfL * sv, cz + halfW * sv - halfL * cv],
    [cx + halfW * cv, cz - halfW * sv], [cx - halfW * cv, cz + halfW * sv],
    [cx + halfL * sv, cz + halfL * cv], [cx - halfL * sv, cz - halfL * cv]
  ];
  for (let i = 0; i < obbs.length; i++) {
    const obb = obbs[i];
    if (!obb || !Number.isFinite(obb.cx) || !Number.isFinite(obb.cz)) continue;
    for (let k = 0; k < pts.length; k++) {
      if (pointInObb(obb, pts[k][0], pts[k][1], pad)) return true;
    }
    const oc = obbCorners(obb, 0);
    for (let k = 0; k < oc.length; k++) {
      if (pointInObb(vehObb, oc[k][0], oc[k][1], 0)) return true;
    }
  }
  return false;
}

export function extractAdaTransferExclusions(reg) {
  const raw = Array.isArray(reg?.adaTransferRects) ? reg.adaTransferRects : [];
  const aisles = [], all = [];
  for (let i = 0; i < raw.length; i++) {
    const r = raw[i];
    if (!r || !Number.isFinite(r.cx) || !Number.isFinite(r.cz)) continue;
    all.push(r);
    if (r.isAisle === true || !r.isAda) aisles.push(r);
  }
  return { aisles, all };
}

export function pushFenceOrSplit(spanEntries, k, x0, z0, sx, sz, x1, z1, step, ux, uz, yaw, terrain, hAt, evalFenceSlot, embed) {
  const ev = evalFenceSlot(x0, z0, sx, sz, x1, z1, step, ux, uz, terrain, hAt, embed);
  if (!ev) return false;
  if (step > 1.75 && (ev.maxDip > 0.06 || Math.abs(ev.sag) > 0.08)) {
    const hs = step * 0.5;
    const eA = evalFenceSlot(x0, z0, (x0 + sx) * 0.5, (z0 + sz) * 0.5, sx, sz, hs, ux, uz, terrain, hAt, embed);
    const eB = evalFenceSlot(sx, sz, (sx + x1) * 0.5, (sz + z1) * 0.5, x1, z1, hs, ux, uz, terrain, hAt, embed);
    if (eA) spanEntries.push({ k, slot: { x: (x0 + sx) * 0.5, y: eA.y, z: (z0 + sz) * 0.5, x0, z0, x1: sx, z1: sz, yaw, pitch: eA.pitch, step: hs } });
    if (eB) spanEntries.push({ k, slot: { x: (sx + x1) * 0.5, y: eB.y, z: (sz + z1) * 0.5, x0: sx, z0: sz, x1, z1, yaw, pitch: eB.pitch, step: hs } });
    return Boolean(eA || eB);
  }
  spanEntries.push({ k, slot: { x: sx, y: ev.y, z: sz, x0, z0, x1, z1, yaw, pitch: ev.pitch, step } });
  return true;
}

function collectSpanBuildings(bldgGrid, cellKey, cellSize, ax, az, bx, bz, pad) {
  const x0 = Math.floor((Math.min(ax, bx) - pad) / cellSize);
  const x1 = Math.floor((Math.max(ax, bx) + pad) / cellSize);
  const z0 = Math.floor((Math.min(az, bz) - pad) / cellSize);
  const z1 = Math.floor((Math.max(az, bz) + pad) / cellSize);
  const seen = new Set(), out = [];
  for (let ix = x0; ix <= x1; ix++) {
    for (let iz = z0; iz <= z1; iz++) {
      const list = bldgGrid.get(cellKey(ix, iz));
      if (!list) continue;
      for (let i = 0; i < list.length; i++) {
        const b = list[i];
        if (!seen.has(b)) { seen.add(b); out.push(b); }
      }
    }
  }
  return out;
}

function buildingRoofClearY(b, fallbackY) {
  const baseY = Number.isFinite(b.y) ? b.y : fallbackY;
  const nominalH = Math.max(Number(b.h) || 0, 3.6);
  const pitchedExtra = nominalH < 14 ? 3.5 : 1.8;
  return baseY + nominalH + pitchedExtra + WIRE_RIDGE_CLEAR;
}

function pointMaxDeficit(bldgs, px, py, pz, fallbackY) {
  let worst = -Infinity, hitAny = false;
  for (let i = 0; i < bldgs.length; i++) {
    const b = bldgs[i];
    const dx = px - b.cx, dz = pz - b.cz;
    const hw = (Number(b.hw) || 0) + WIRE_B_HPAD;
    const hd = (Number(b.hd) || 0) + WIRE_B_HPAD;
    if (Math.abs(dx * b.c - dz * b.s) > hw || Math.abs(dx * b.s + dz * b.c) > hd) continue;
    hitAny = true;
    const def = buildingRoofClearY(b, fallbackY) - py;
    if (def > worst) worst = def;
  }
  return { hitAny, worst };
}

export function wireSpanClearsBuildings(pA, pB, bldgGrid, cellKey, cellSize = 32, opts = {}) {
  if (!bldgGrid?.size) return { ok: true, liftY: 0 };
  const bldgs = collectSpanBuildings(bldgGrid, cellKey, cellSize, pA.x, pA.z, pB.x, pB.z, WIRE_B_HPAD + 12);
  if (!bldgs.length) return { ok: true, liftY: 0 };
  const poleTopH = Number.isFinite(opts.poleTopH) ? opts.poleTopH : 6.4;
  const sagM = Number.isFinite(opts.sagM) ? opts.sagM : 0.35;
  const terrain = opts.terrain || null, hAt = opts.hAt || null;
  const ay = pA.y + poleTopH, by = pB.y + poleTopH;
  const fallbackY = Math.min(pA.y, pB.y);
  let maxDeficit = -Infinity, crossedAny = false;

  for (let k = 0; k <= WIRE_SAMPLES; k++) {
    const t = k / WIRE_SAMPLES;
    const px = pA.x + (pB.x - pA.x) * t, pz = pA.z + (pB.z - pA.z) * t;
    let py = ay + (by - ay) * t - sagM * 4 * t * (1 - t);
    if (terrain && typeof hAt === 'function' && k > 0 && k < WIRE_SAMPLES) {
      py = Math.max(py, hAt(terrain, px, pz) + 2.5);
    }
    const { hitAny, worst } = pointMaxDeficit(bldgs, px, py, pz, fallbackY);
    if (hitAny) {
      crossedAny = true;
      if (worst > maxDeficit) maxDeficit = worst;
    }
  }
  if (!crossedAny || maxDeficit <= 0) return { ok: true, liftY: 0 };
  if (maxDeficit <= WIRE_MAX_LIFT) return { ok: true, liftY: maxDeficit };
  return { ok: false, liftY: 0 };
}

function slabRange1D(o, d, half, tMin, tMax) {
  if (Math.abs(d) < 1e-7) return Math.abs(o) <= half ? [tMin, tMax] : null;
  const inv = 1 / d;
  let a = (-half - o) * inv, b = (half - o) * inv;
  if (a > b) { const tmp = a; a = b; b = tmp; }
  const lo = Math.max(tMin, a), hi = Math.min(tMax, b);
  return lo <= hi ? [lo, hi] : null;
}

function obbClipInterval(ax, az, ux, uz, len, obb, extraPad) {
  if (!obb || !Number.isFinite(obb.cx) || !Number.isFinite(obb.cz)) return null;
  const { c, s } = obbFrame(obb);
  const ox = (ax - obb.cx) * c - (az - obb.cz) * s;
  const oz = (ax - obb.cx) * s + (az - obb.cz) * c;
  const dx = ux * c - uz * s, dz = ux * s + uz * c;
  const hw = (Number(obb.halfW) || 0) + extraPad;
  const hd = (Number(obb.halfD) || 0) + extraPad;
  const rx = slabRange1D(ox, dx, hw, 0, len);
  if (!rx) return null;
  return slabRange1D(oz, dz, hd, rx[0], rx[1]);
}

function corridorClipInterval(ax, az, ux, uz, len, corr, extraPad) {
  if (!corr || !Number.isFinite(corr.x0) || !Number.isFinite(corr.z0)) return null;
  const cdx = (corr.x1 ?? corr.x0) - corr.x0, cdz = (corr.z1 ?? corr.z0) - corr.z0;
  const cLen = Math.hypot(cdx, cdz);
  const isWalk = corr.kind === 'walkway' || corr.isWalkway;
  const basePad = isWalk ? 1.2 : 3.5;
  const pad = isWalk ? Math.max(basePad, extraPad) : basePad + extraPad;
  const halfW = (Number(corr.halfW) || (isWalk ? 0.9 : 2.5)) + pad;
  const endPad = 2.5 + Math.max(0, extraPad);
  const obb = cLen > 1e-4
    ? { cx: (corr.x0 + corr.x1) * 0.5, cz: (corr.z0 + corr.z1) * 0.5, cos: cdz / cLen, sin: cdx / cLen, halfW, halfD: cLen * 0.5 + endPad }
    : { cx: corr.x0, cz: corr.z0, cos: 1, sin: 0, halfW: halfW + endPad, halfD: halfW + endPad };
  return obbClipInterval(ax, az, ux, uz, len, obb, 0);
}

function subtractInterval(segs, c0, c1) {
  const next = [];
  for (let i = 0; i < segs.length; i++) {
    const [s0, s1] = segs[i];
    if (c1 <= s0 || c0 >= s1) { next.push(segs[i]); continue; }
    if (c0 > s0) next.push([s0, c0]);
    if (c1 < s1) next.push([c1, s1]);
  }
  return next;
}

function applyObbListClip(segs, list, ax, az, ux, uz, len, extraPad) {
  if (!Array.isArray(list) || !list.length || !segs.length) return { segs, clipped: false };
  let cur = segs, clipped = false;
  for (let i = 0; i < list.length && cur.length; i++) {
    const hit = obbClipInterval(ax, az, ux, uz, len, list[i], extraPad);
    if (!hit || hit[1] <= hit[0] + 1e-4) continue;
    clipped = true;
    cur = subtractInterval(cur, hit[0], hit[1]);
  }
  return { segs: cur, clipped };
}

function applyCorridorListClip(segs, list, ax, az, ux, uz, len, extraPad) {
  if (!Array.isArray(list) || !list.length || !segs.length) return { segs, clipped: false };
  let cur = segs, clipped = false;
  for (let i = 0; i < list.length && cur.length; i++) {
    const hit = corridorClipInterval(ax, az, ux, uz, len, list[i], extraPad);
    if (!hit || hit[1] <= hit[0] + 1e-4) continue;
    clipped = true;
    cur = subtractInterval(cur, hit[0], hit[1]);
  }
  return { segs: cur, clipped };
}

export function clipSegmentByLotExclusions(ax, ay, az, bx, by, bz, excl, minStub = 0.9) {
  if (!excl) return [[ax, ay, az, bx, by, bz]];
  const dx = bx - ax, dy = by - ay, dz = bz - az, len = Math.hypot(dx, dz);
  if (len < 0.05) return [];
  const ux = dx / len, uz = dz / len;
  let segs = [[0, len]], clipped = false;

  const r1 = applyObbListClip(segs, excl.entryStairs, ax, az, ux, uz, len, STAIR_CLIP_PAD);
  segs = r1.segs; clipped = clipped || r1.clipped;
  const r2 = applyObbListClip(segs, excl.bounds, ax, az, ux, uz, len, CARPARK_CLIP_PAD);
  segs = r2.segs; clipped = clipped || r2.clipped;
  const r3 = applyCorridorListClip(segs, excl.corridors, ax, az, ux, uz, len, 0);
  segs = r3.segs; clipped = clipped || r3.clipped;

  if (!clipped) return [[ax, ay, az, bx, by, bz]];
  const out = [];
  for (let i = 0; i < segs.length; i++) {
    const [s0, s1] = segs[i];
    if (s1 - s0 < minStub) continue;
    const t0 = s0 / len, t1 = s1 / len;
    out.push([ax + dx * t0, ay + dy * t0, az + dz * t0, ax + dx * t1, ay + dy * t1, az + dz * t1]);
  }
  return out;
}

export function trimFenceSlotByLotExclusions(s, excl, terrain, hAt, evalFenceSlot, embed = 0.14, minStub = 0.9) {
  if (!excl) return s;
  const x0 = s.x0 ?? s.x, z0 = s.z0 ?? s.z, x1 = s.x1 ?? s.x, z1 = s.z1 ?? s.z;
  const spans = clipSegmentByLotExclusions(x0, s.y, z0, x1, s.y, z1, excl, minStub);
  if (!spans.length) return null;
  if (spans.length === 1 && Math.abs(spans[0][0] - x0) < 1e-3 && Math.abs(spans[0][2] - z0) < 1e-3
      && Math.abs(spans[0][3] - x1) < 1e-3 && Math.abs(spans[0][5] - z1) < 1e-3) return s;
  let best = spans[0], bestL = Math.hypot(best[3] - best[0], best[5] - best[2]);
  for (let i = 1; i < spans.length; i++) {
    const l = Math.hypot(spans[i][3] - spans[i][0], spans[i][5] - spans[i][2]);
    if (l > bestL) { best = spans[i]; bestL = l; }
  }
  if (bestL < minStub) return null;
  const nx0 = best[0], nz0 = best[2], nx1 = best[3], nz1 = best[5];
  const mx = (nx0 + nx1) * 0.5, mz = (nz0 + nz1) * 0.5;
  if (!terrain || typeof hAt !== 'function' || typeof evalFenceSlot !== 'function') {
    return { ...s, x: mx, z: mz, x0: nx0, z0: nz0, x1: nx1, z1: nz1, step: bestL };
  }
  const ev = evalFenceSlot(nx0, nz0, mx, mz, nx1, nz1, bestL, (nx1 - nx0) / bestL, (nz1 - nz0) / bestL, terrain, hAt, embed);
  return ev ? { ...s, x: mx, y: ev.y, z: mz, x0: nx0, z0: nz0, x1: nx1, z1: nz1, pitch: ev.pitch, step: bestL } : null;
}

export function extractLotExclusions(reg) {
  const corridors = Array.isArray(reg?.drivewayCorridors) ? reg.drivewayCorridors : [];
  const bounds = Array.isArray(reg?.carParkBounds) ? reg.carParkBounds : [];
  const entryStairs = Array.isArray(reg?.entryStairCorridors) ? reg.entryStairCorridors : [];
  const active = (corridors.length || bounds.length || entryStairs.length) ? { corridors, bounds, entryStairs } : null;
  return { corridors, bounds, entryStairs, active };
}

function slotHitsRoad(roadGrid, isNearRoad, s, pad) {
  if (!roadGrid?.size || !(pad > 0)) return false;
  return isNearRoad(roadGrid, s.x, s.z, pad)
    || isNearRoad(roadGrid, s.x0 ?? s.x, s.z0 ?? s.z, pad)
    || isNearRoad(roadGrid, s.x1 ?? s.x, s.z1 ?? s.z, pad);
}

export function applyPolyLotSlots(polyMeshes, ctx) {
  const { roadGrid, isNearRoad, lotExcl, corridors, bounds, entryStairs, poleClearGrid, cellKey, terrain, hAt, evalFenceSlot, trimFenceSlotFromPoles, inDrivewayCorridor, findCarParkBound, hideInst, composePoly, embed, polePad } = ctx;
  for (let m = 0; m < polyMeshes.length; m++) {
    const rec = polyMeshes[m];
    if (rec.isCliff) continue;
    rec._activeSlots = rec.isFence ? [] : null;
    for (let i = 0; i < rec.slots.length; i++) {
      const s = rec.slots[i];
      if (slotHitsRoad(roadGrid, isNearRoad, s, rec.roadPad)) { hideInst(rec.mesh, i, s.x, s.y, s.z); continue; }
      let slot = s;
      if (rec.isFence) {
        if (lotExcl) slot = trimFenceSlotByLotExclusions(slot, lotExcl, terrain, hAt, evalFenceSlot, embed);
        if (slot && poleClearGrid?.size) slot = trimFenceSlotFromPoles(slot, poleClearGrid, cellKey, terrain, hAt, embed, polePad);
      } else if (inDrivewayCorridor(corridors, s.x, s.z, 0) || findCarParkBound(bounds, s.x, s.z, 0.5) || inEntryStairCorridor(entryStairs, s.x, s.z, 0.25)) {
        slot = null;
      }
      if (!slot) hideInst(rec.mesh, i, s.x, s.y, s.z);
      else if (rec.isFence) rec._activeSlots.push({ idx: i, slot });
      else composePoly(rec.mesh, i, slot, rec);
    }
    if (!rec.isFence) rec.mesh.instanceMatrix.needsUpdate = true;
  }
}
