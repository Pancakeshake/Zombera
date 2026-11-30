/* sim-interior-layout.js - True-to-layout multi-floor 3D cutaway building generator from
   real Zombera Shared Building Library JSONs. Features exact grid room-boundary topology
   (zero fake walls inside L/T rooms), merged static geometry per material for ultra-low
   draw calls, gap-free stacked floors (upperBand vs cutCap), lazy floor materialization for
   tall towers, concrete foundation skirts, exterior porches/balconies/canopies, open
   stairwell holes, and interactive hinged doors (single & double). */

import { mergeGeometries } from 'three/addons/utils/BufferGeometryUtils.js';
import { getInteriorMaterials, pickFloorMaterial } from './sim-interior-textures.js';
import { populateRoomFurniture } from './sim-interior-furniture.js';

const FLOOR_UV_METERS = 2.2;
const WALL_UV_METERS = 2.4;
const CAP_HEIGHT = 0.05;
const DOOR_LEAF_BASE_HEX = 0x8b623f;
const BRASS_CACHE = new WeakMap();
const GLASS_CACHE = new WeakMap();

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));

function measureLayoutBounds(layout) {
  let minX = Infinity, maxX = -Infinity, minZ = Infinity, maxZ = -Infinity;
  const expand = (x, z) => {
    if (x < minX) minX = x; if (x > maxX) maxX = x;
    if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
  };
  for (const lvl of (Array.isArray(layout.levels) ? layout.levels : [])) {
    for (const pt of (lvl.outline || [])) expand(Number(pt[0] || 0), Number(pt[1] || 0));
    for (const rm of (lvl.rooms || [])) {
      for (const rc of (rm.rects || [])) {
        if (!Array.isArray(rc) || rc.length < 4) continue;
        expand(Number(rc[0] || 0), Number(rc[1] || 0));
        expand(Number(rc[2] || 0), Number(rc[3] || 0));
      }
    }
  }
  return isFinite(minX) ? { minX, maxX, minZ, maxZ } : { minX: 0, maxX: 10, minZ: 0, maxZ: 10 };
}

function getCachedMat(cache, T, cfg) {
  let mat = cache.get(T);
  if (mat) return mat;
  mat = new T.MeshStandardMaterial(cfg);
  mat.dispose = () => {};
  cache.set(T, mat);
  return mat;
}
const getBrassHandleMat = T => getCachedMat(BRASS_CACHE, T, { color: 0xd4af37, roughness: 0.28, metalness: 0.78, emissive: 0x6b5314, emissiveIntensity: 0.12 });
const getGlassMat = T => getCachedMat(GLASS_CACHE, T, { color: 0x8fd3f4, roughness: 0.15, metalness: 0.2, transparent: true, opacity: 0.34, depthWrite: false });

function scaleBoxUVs(geo, w, h, d, tileMeters) {
  const uv = geo.attributes.uv, nrm = geo.attributes.normal;
  if (!uv || !nrm) return;
  for (let i = 0; i < uv.count; i++) {
    const nx = Math.abs(nrm.getX(i)), ny = Math.abs(nrm.getY(i));
    uv.setXY(i, uv.getX(i) * ((nx > 0.5 ? d : w) / tileMeters), uv.getY(i) * ((ny > 0.5 ? d : h) / tileMeters));
  }
  uv.needsUpdate = true;
}

function createBoxBatcher(T) {
  const buckets = new Map();
  const pushGeo = (mat, geo) => {
    let list = buckets.get(mat);
    if (!list) { list = []; buckets.set(mat, list); }
    list.push(geo);
  };
  const add = (w, h, d, cx, cy, cz, mat, tileMeters = 0) => {
    if (w <= 0.015 || h <= 0.015 || d <= 0.015 || !mat) return;
    const geo = new T.BoxGeometry(w, h, d);
    if (tileMeters > 0) scaleBoxUVs(geo, w, h, d, tileMeters);
    geo.translate(cx, cy, cz);
    pushGeo(mat, geo);
  };
  const addMatrixBox = (w, h, d, m4, mat) => {
    if (w <= 0.015 || h <= 0.015 || d <= 0.015 || !mat) return;
    const geo = new T.BoxGeometry(w, h, d);
    geo.applyMatrix4(m4);
    pushGeo(mat, geo);
  };
  const flush = parent => {
    for (const [mat, list] of buckets) {
      if (!list.length) continue;
      const merged = list.length === 1 ? list[0] : mergeGeometries(list, false);
      if (list.length > 1) for (const g of list) g.dispose();
      if (!merged) continue;
      const mesh = new T.Mesh(merged, mat);
      mesh.castShadow = mesh.receiveShadow = true;
      parent.add(mesh);
    }
    buckets.clear();
  };
  return { add, addMatrixBox, flush };
}

function placeSegBox(put, seg, a, b, y0, y1, thick, mat, toLocal, tileMeters = 0) {
  if (b - a <= 0.03 || y1 - y0 <= 0.02) return;
  if (seg.axis === 'x') {
    const p0 = toLocal(a, y0, seg.line), p1 = toLocal(b, y0, seg.line);
    put(Math.abs(p1.x - p0.x), y1 - y0, thick, (p0.x + p1.x) * 0.5, (y0 + y1) * 0.5, p0.z, mat, tileMeters);
  } else {
    const p0 = toLocal(seg.line, y0, a), p1 = toLocal(seg.line, y0, b);
    put(thick, y1 - y0, Math.abs(p1.z - p0.z), p0.x, (y0 + y1) * 0.5, (p0.z + p1.z) * 0.5, mat, tileMeters);
  }
}

/* ── Exact Grid Room-Boundary Topology Solver (Zero fake walls inside L/T rooms!) ── */
function scanGridEdges(nLine, nSpan, originLine, originSpan, step, axis, samplePair, extEdges, intEdges) {
  for (let iL = 0; iL <= nLine; iL++) {
    const line = originLine + iL * step;
    let runStart = -1, runExt = false;
    const flush = endI => {
      if (runStart < 0) return;
      (runExt ? extEdges : intEdges).push({ axis, line, s0: originSpan + runStart * step, s1: originSpan + endI * step });
      runStart = -1;
    };
    for (let iS = 0; iS < nSpan; iS++) {
      const [a, b] = samplePair(iL, iS);
      if (a === b) { flush(iS); continue; }
      const isExt = a < 0 || b < 0;
      if (runStart >= 0 && runExt === isExt) continue;
      flush(iS); runStart = iS; runExt = isExt;
    }
    flush(nSpan);
  }
}

function buildLevelTopology(lvl, gridStep) {
  let step = clamp(Number(gridStep) || 0.5, 0.25, 0.5);
  let minX = Infinity, maxX = -Infinity, minZ = Infinity, maxZ = -Infinity;
  const rects = [];
  for (let ri = 0; ri < (lvl.rooms || []).length; ri++) {
    for (const rc of (lvl.rooms[ri].rects || [])) {
      if (!Array.isArray(rc) || rc.length < 4) continue;
      const x0 = Math.min(Number(rc[0]), Number(rc[2])), x1 = Math.max(Number(rc[0]), Number(rc[2]));
      const z0 = Math.min(Number(rc[1]), Number(rc[3])), z1 = Math.max(Number(rc[1]), Number(rc[3]));
      if (x1 - x0 < 0.1 || z1 - z0 < 0.1) continue;
      if (step > 0.25 && [x0, x1, z0, z1].some(v => Math.abs(v * 2 - Math.round(v * 2)) > 0.05)) step = 0.25;
      minX = Math.min(minX, x0); maxX = Math.max(maxX, x1); minZ = Math.min(minZ, z0); maxZ = Math.max(maxZ, z1);
      rects.push({ ri, x0, x1, z0, z1 });
    }
  }
  if (!rects.length) return { extEdges: [], intEdges: [] };
  const nx = Math.max(1, Math.round((maxX - minX) / step)), nz = Math.max(1, Math.round((maxZ - minZ) / step));
  const grid = new Int16Array(nx * nz).fill(-1);
  for (const r of rects) {
    const ix0 = clamp(Math.round((r.x0 - minX) / step), 0, nx), ix1 = clamp(Math.round((r.x1 - minX) / step), 0, nx);
    const iz0 = clamp(Math.round((r.z0 - minZ) / step), 0, nz), iz1 = clamp(Math.round((r.z1 - minZ) / step), 0, nz);
    for (let ix = ix0; ix < ix1; ix++) for (let iz = iz0; iz < iz1; iz++) grid[ix * nz + iz] = r.ri;
  }
  const at = (ix, iz) => (ix < 0 || ix >= nx || iz < 0 || iz >= nz) ? -1 : grid[ix * nz + iz];
  const extEdges = [], intEdges = [];
  scanGridEdges(nz, nx, minZ, minX, step, 'x', (iz, ix) => [at(ix, iz - 1), at(ix, iz)], extEdges, intEdges);
  scanGridEdges(nx, nz, minX, minZ, step, 'z', (ix, iz) => [at(ix - 1, iz), at(ix, iz)], extEdges, intEdges);
  return { extEdges, intEdges };
}

function openingsOnSeg(openings, seg) {
  const hits = [];
  for (const op of openings || []) {
    if (String(op.axis || 'x').toLowerCase() !== seg.axis || Math.abs(Number(op.line || 0) - seg.line) > 0.28) continue;
    const a = Number(op.start || 0), b = a + Math.max(0.45, Number(op.width || 0.95));
    const ca = Math.max(seg.s0, a), cb = Math.min(seg.s1, b);
    if (cb - ca > 0.14) hits.push({ start: ca, end: cb, kind: String(op.kind || 'door').toLowerCase(), sill: op.sill !== undefined ? Number(op.sill) : null, head: op.head !== undefined ? Number(op.head) : null });
  }
  return hits.sort((u, v) => u.start - v.start);
}

function addWindowOrStorefrontCut(T, bPut, cPut, seg, c, floorY, wallH, thick, wallMat, mats, toLocal, capOff) {
  const isStore = c.kind.includes('store') || c.kind.includes('shop');
  const sillOff = c.sill !== null && isFinite(c.sill) ? c.sill : (isStore ? 0.22 : Math.min(wallH * 0.42, 0.88));
  const headOff = c.head !== null && isFinite(c.head) ? c.head : (isStore ? Math.min(wallH - 0.08, 2.12) : Math.min(wallH - 0.1, sillOff + 1.08));
  const sillY = floorY + clamp(sillOff, 0.15, wallH * 0.6);
  const topY = floorY + clamp(headOff, sillOff + 0.45, wallH - 0.06);
  const jamb = Math.min(0.06, (c.end - c.start) * 0.15);

  placeSegBox(bPut, seg, c.start, c.end, floorY, sillY, thick, wallMat, toLocal, WALL_UV_METERS);
  if (topY < floorY + wallH - 0.03) {
    placeSegBox(bPut, seg, c.start, c.end, topY, floorY + wallH, thick, wallMat, toLocal, WALL_UV_METERS);
    placeSegBox(cPut, seg, c.start, c.end, floorY + wallH, floorY + wallH + CAP_HEIGHT - capOff, thick + 0.01, mats.wallCap, toLocal);
  }
  const fMat = isStore ? mats.applianceDark : mats.windowFrame;
  placeSegBox(bPut, seg, c.start, c.end, sillY - 0.02, sillY + 0.05, thick + 0.05, fMat, toLocal);
  placeSegBox(bPut, seg, c.start, c.end, topY - 0.05, topY + 0.01, thick + 0.03, fMat, toLocal);
  placeSegBox(bPut, seg, c.start, c.start + jamb, sillY, topY, thick + 0.03, fMat, toLocal);
  placeSegBox(bPut, seg, c.end - jamb, c.end, sillY, topY, thick + 0.03, fMat, toLocal);
  placeSegBox(bPut, seg, c.start + jamb, c.end - jamb, sillY + 0.05, topY - 0.05, 0.03, getGlassMat(T), toLocal);
  const span = c.end - c.start;
  const divs = isStore ? Math.max(1, Math.floor(span / 1.25)) : (span >= 0.8 ? 1 : 0);
  for (let i = 1; i <= divs; i++) {
    const mid = c.start + (span * i) / (divs + 1);
    placeSegBox(bPut, seg, mid - 0.022, mid + 0.022, sillY + 0.04, topY - 0.04, thick * 0.55, fMat, toLocal);
  }
}

function addSingleHingedLeaf(T, parent, px, pz, leafW, leafH, isX, flipSign, floorY, mats) {
  const pivot = new T.Group();
  pivot.position.set(px, floorY, pz);
  const leafMat = mats.doorWood.clone();
  leafMat.color.setHex(DOOR_LEAF_BASE_HEX);
  if (leafMat.emissive) leafMat.emissive.setHex(DOOR_LEAF_BASE_HEX);
  const [lw, ld, ox, oz] = isX ? [leafW, 0.06, flipSign * leafW * 0.5, 0] : [0.06, leafW, 0, flipSign * leafW * 0.5];
  const leaf = new T.Mesh(new T.BoxGeometry(lw, leafH, ld), leafMat);
  leaf.position.set(ox, leafH * 0.5, oz);
  leaf.castShadow = true; leaf.receiveShadow = true;
  leaf.userData.interactiveDoor = { pivot, leaf, baseHex: DOOR_LEAF_BASE_HEX, open: false, targetAngle: 0, currentAngle: 0 };
  const brass = getBrassHandleMat(T);
  const hY = Math.min(0.95, leafH * 0.52) - leafH * 0.5;
  const hOff = flipSign * (leafW * 0.5 - Math.min(0.11, leafW * 0.18));
  for (const s of [-1, 1]) {
    const [hw, hd, hx, hz] = isX ? [0.11, 0.045, hOff, s * 0.048] : [0.045, 0.11, s * 0.048, hOff];
    const hMesh = new T.Mesh(new T.BoxGeometry(hw, 0.032, hd), brass);
    hMesh.position.set(hx, hY, hz);
    leaf.add(hMesh);
  }
  pivot.add(leaf);
  parent.add(pivot);
}

function addDoorOpening(T, fGrp, bPut, cPut, seg, c, floorY, wallH, thick, wallMat, mats, toLocal, capOff, placedDoors) {
  const topY = floorY + clamp(c.head || 2.0, 1.5, wallH - 0.08);
  const jamb = Math.min(0.06, (c.end - c.start) * 0.15);
  if (topY < floorY + wallH - 0.03) {
    placeSegBox(bPut, seg, c.start, c.end, topY, floorY + wallH, thick, wallMat, toLocal, WALL_UV_METERS);
    placeSegBox(cPut, seg, c.start, c.end, floorY + wallH, floorY + wallH + CAP_HEIGHT - capOff, thick + 0.01, mats.wallCap, toLocal);
  }
  placeSegBox(bPut, seg, c.start, c.start + jamb, floorY, topY, thick + 0.04, mats.doorWood, toLocal);
  placeSegBox(bPut, seg, c.end - jamb, c.end, floorY, topY, thick + 0.04, mats.doorWood, toLocal);
  placeSegBox(bPut, seg, c.start, c.end, topY - 0.06, topY + 0.01, thick + 0.05, mats.doorWood, toLocal);

  const key = seg.axis + ':' + Math.round(seg.line * 4) + ':' + Math.round((c.start + c.end) * 2);
  if (placedDoors.has(key)) return;
  const a = c.start + jamb, b = c.end - jamb, leafH = topY - 0.06 - floorY;
  if (b - a <= 0.12 || leafH <= 0.4) return;
  const isX = seg.axis === 'x';
  const p0 = isX ? toLocal(a, floorY, seg.line) : toLocal(seg.line, floorY, a);
  const p1 = isX ? toLocal(b, floorY, seg.line) : toLocal(seg.line, floorY, b);
  const totalW = isX ? Math.abs(p1.x - p0.x) : Math.abs(p1.z - p0.z);
  if (totalW <= 0.12) return;
  placedDoors.add(key);

  const loX = Math.min(p0.x, p1.x), hiX = Math.max(p0.x, p1.x);
  const loZ = Math.min(p0.z, p1.z), hiZ = Math.max(p0.z, p1.z);
  if (c.kind.includes('double') && totalW >= 1.15) {
    const hw = totalW * 0.485;
    addSingleHingedLeaf(T, fGrp, loX, loZ, hw, leafH, isX, 1, floorY, mats);
    addSingleHingedLeaf(T, fGrp, isX ? hiX : loX, isX ? loZ : hiZ, hw, leafH, isX, -1, floorY, mats);
  } else {
    addSingleHingedLeaf(T, fGrp, loX, loZ, totalW, leafH, isX, 1, floorY, mats);
  }
}

function buildWallWithCuts(T, fGrp, bPut, cPut, uPut, seg, openings, floorY, cutH, storeyH, thick, mat, mats, toLocal, isInt, placedDoors) {
  const cuts = openingsOnSeg(openings, seg);
  const capOff = isInt ? 0.004 : 0;
  let cur = seg.s0;
  const placeFull = (a, b) => {
    placeSegBox(bPut, seg, a, b, floorY, floorY + cutH, thick, mat, toLocal, WALL_UV_METERS);
    placeSegBox(cPut, seg, a, b, floorY + cutH, floorY + cutH + CAP_HEIGHT - capOff, thick + 0.01, mats.wallCap, toLocal);
  };
  for (const c of cuts) {
    if (c.start > cur + 0.04) placeFull(cur, c.start);
    if (c.kind.includes('win') || c.kind.includes('store') || c.kind.includes('shop')) {
      addWindowOrStorefrontCut(T, bPut, cPut, seg, c, floorY, cutH, thick, mat, mats, toLocal, capOff);
    } else if (c.kind.includes('arch')) {
      const topY = floorY + clamp(c.head || 2.05, 1.5, cutH - 0.06);
      if (topY < floorY + cutH - 0.03) {
        placeSegBox(bPut, seg, c.start, c.end, topY, floorY + cutH, thick, mat, toLocal, WALL_UV_METERS);
        placeSegBox(cPut, seg, c.start, c.end, floorY + cutH, floorY + cutH + CAP_HEIGHT - capOff, thick + 0.01, mats.wallCap, toLocal);
      }
    } else {
      addDoorOpening(T, fGrp, bPut, cPut, seg, c, floorY, cutH, thick, mat, mats, toLocal, capOff, placedDoors);
    }
    cur = Math.max(cur, c.end);
  }
  if (seg.s1 > cur + 0.04) placeFull(cur, seg.s1);
  // Seamless upper wall band [cutH .. storeyH] shown whenever a higher floor is visible above this floor
  if (uPut && storeyH > cutH + 0.04) {
    placeSegBox(uPut, seg, seg.s0, seg.s1, floorY + cutH, floorY + storeyH, thick, mat, toLocal, WALL_UV_METERS);
  }
}

function buildRealStairs(T, bBatch, uBatch, stairs, floorY, cutH, storeyH, toLocal, sx, sz, mats) {
  const m4 = new T.Matrix4(), pos = new T.Vector3(), tgt = new T.Vector3(), upV = new T.Vector3(0, 1, 0);
  for (const st of stairs || []) {
    if (!st || !Array.isArray(st.rect) || st.rect.length < 4) continue;
    const x0 = Math.min(Number(st.rect[0]), Number(st.rect[2])), x1 = Math.max(Number(st.rect[0]), Number(st.rect[2]));
    const z0 = Math.min(Number(st.rect[1]), Number(st.rect[3])), z1 = Math.max(Number(st.rect[1]), Number(st.rect[3]));
    const rise = Math.max(1.8, Number(st.rise || storeyH));
    const steps = clamp(Math.round(rise / 0.19), 10, 18);
    const up = String(st.up || 'N').toUpperCase();
    const lw = Math.max(0.6, x1 - x0), ld = Math.max(0.6, z1 - z0), stepH = rise / steps;
    const cutY = floorY + cutH - 0.12;
    for (let i = 0; i < steps; i++) {
      const t = (i + 0.5) / steps, ly = floorY + (i + 0.5) * stepH;
      const batch = (uBatch && ly > cutY) ? uBatch : bBatch;
      if (up === 'N' || up === 'S') {
        const p = toLocal((x0 + x1) * 0.5, ly, up === 'N' ? z0 + t * ld : z1 - t * ld);
        batch.add(Math.max(0.4, lw * sx - 0.1), stepH, Math.max(0.14, (ld / steps) * sz), p.x, p.y, p.z, mats.stairTread, FLOOR_UV_METERS);
      } else {
        const p = toLocal(up === 'E' ? x0 + t * lw : x1 - t * lw, ly, (z0 + z1) * 0.5);
        batch.add(Math.max(0.14, (lw / steps) * sx), stepH, Math.max(0.4, ld * sz - 0.1), p.x, p.y, p.z, mats.stairTread, FLOOR_UV_METERS);
      }
    }
    const ns = up === 'N' || up === 'S';
    const frac = clamp((cutH - 0.35) / rise, 0.4, 1);
    const addRailSpan = (batch, t0, t1) => {
      if (!batch || t1 - t0 < 0.05) return;
      for (const side of [-0.46, 0.46]) {
        const pt = t => ns
          ? toLocal((x0 + x1) * 0.5 + side * lw, floorY + 0.48 + t * rise, up === 'N' ? z0 + t * ld : z1 - t * ld)
          : toLocal(up === 'E' ? x0 + t * lw : x1 - t * lw, floorY + 0.48 + t * rise, (z0 + z1) * 0.5 + side * ld);
        const pA = pt(t0), pB = pt(t1);
        const len = Math.hypot(pB.x - pA.x, pB.y - pA.y, pB.z - pA.z);
        if (len < 0.05) continue;
        pos.set((pA.x + pB.x) * 0.5, (pA.y + pB.y) * 0.5, (pA.z + pB.z) * 0.5);
        tgt.set(pB.x, pB.y, pB.z);
        m4.lookAt(pos, tgt, upV);
        m4.setPosition(pos);
        batch.addMatrixBox(0.07, 0.1, len, m4, mats.stairRail);
      }
    };
    addRailSpan(bBatch, 0, uBatch ? frac : 1);
    if (uBatch && frac < 0.98) addRailSpan(uBatch, frac, 1);
  }
}

function collectFloorHoleRects(lvl, prevLvl) {
  const holes = [];
  for (const h of (lvl.holes || [])) {
    if (Array.isArray(h) && h.length >= 4 && typeof h[0] === 'number') holes.push([Math.min(h[0], h[2]), Math.min(h[1], h[3]), Math.max(h[0], h[2]), Math.max(h[1], h[3])]);
    else if (Array.isArray(h) && h.length >= 3 && Array.isArray(h[0])) {
      let x0 = Infinity, z0 = Infinity, x1 = -Infinity, z1 = -Infinity;
      for (const pt of h) { x0 = Math.min(x0, pt[0]); x1 = Math.max(x1, pt[0]); z0 = Math.min(z0, pt[1]); z1 = Math.max(z1, pt[1]); }
      if (isFinite(x0)) holes.push([x0, z0, x1, z1]);
    }
  }
  for (const st of ((prevLvl && prevLvl.stairs) || [])) {
    if (st && Array.isArray(st.rect) && st.rect.length >= 4) holes.push([Math.min(st.rect[0], st.rect[2]), Math.min(st.rect[1], st.rect[3]), Math.max(st.rect[0], st.rect[2]), Math.max(st.rect[1], st.rect[3])]);
  }
  return holes;
}

function subtractHoleFromRect(rc, hole) {
  const [x0, z0, x1, z1] = rc, [hx0, hz0, hx1, hz1] = hole;
  const ix0 = Math.max(x0, hx0), ix1 = Math.min(x1, hx1), iz0 = Math.max(z0, hz0), iz1 = Math.min(z1, hz1);
  if (ix1 - ix0 < 0.1 || iz1 - iz0 < 0.1) return [rc];
  const out = [];
  if (ix0 > x0 + 0.05) out.push([x0, z0, ix0, z1]);
  if (x1 > ix1 + 0.05) out.push([ix1, z0, x1, z1]);
  if (iz0 > z0 + 0.05) out.push([ix0, z0, ix1, iz0]);
  if (z1 > iz1 + 0.05) out.push([ix0, iz1, ix1, z1]);
  return out;
}

function buildFloorRooms(bPut, lvl, prevLvl, li, floorY, sx, sz, toLocal, mats) {
  const mappedRooms = [];
  const holes = li > 0 ? collectFloorHoleRects(lvl, prevLvl) : [];
  for (const rm of lvl.rooms || []) {
    const slabMat = pickFloorMaterial(mats, rm.type, rm.label);
    let bestArea = -1, bestRect = null;
    for (const raw of rm.rects || []) {
      if (!Array.isArray(raw) || raw.length < 4) continue;
      const rx0 = Math.min(raw[0], raw[2]), rz0 = Math.min(raw[1], raw[3]);
      const rx1 = Math.max(raw[0], raw[2]), rz1 = Math.max(raw[1], raw[3]);
      if (li === 0) {
        const fw = Math.max(0.25, (rx1 - rx0) * sx + 0.14), fd = Math.max(0.25, (rz1 - rz0) * sz + 0.14);
        const fp = toLocal((rx0 + rx1) * 0.5, floorY - 1.35, (rz0 + rz1) * 0.5);
        bPut(fw, 2.7, fd, fp.x, fp.y, fp.z, mats.concreteFloor, FLOOR_UV_METERS);
      }
      let pieces = [[rx0, rz0, rx1, rz1]];
      for (const h of holes) {
        const next = [];
        for (const pc of pieces) next.push(...subtractHoleFromRect(pc, h));
        pieces = next;
      }
      for (const [x0, z0, x1, z1] of pieces) {
        const w = Math.max(0.25, (x1 - x0) * sx - 0.015), d = Math.max(0.25, (z1 - z0) * sz - 0.015);
        const p = toLocal((x0 + x1) * 0.5, floorY + 0.06, (z0 + z1) * 0.5);
        bPut(w, 0.12, d, p.x, p.y, p.z, slabMat, FLOOR_UV_METERS);
        const area = w * d;
        if (area > bestArea) { bestArea = area; bestRect = { x: p.x, z: p.z, w, d }; }
      }
    }
    if (bestRect) {
      populateRoomFurniture(bPut, rm, bestRect.x, floorY, bestRect.z, bestRect.w, bestRect.d, mats);
      mappedRooms.push({ id: rm.id || '', type: rm.type || '', label: rm.label || rm.type || 'Room', floor: li, floorY, ...bestRect });
    }
  }
  return mappedRooms;
}

function buildExteriorFeatures(bPut, exterior, li, floorY, cutH, sx, sz, toLocal, mats) {
  if (!exterior || typeof exterior !== 'object') return;
  const addDeck = (rc, y, mat, skirt) => {
    if (!Array.isArray(rc) || rc.length < 4) return;
    const x0 = Math.min(rc[0], rc[2]), x1 = Math.max(rc[0], rc[2]);
    const z0 = Math.min(rc[1], rc[3]), z1 = Math.max(rc[1], rc[3]);
    const w = Math.max(0.4, (x1 - x0) * sx), d = Math.max(0.4, (z1 - z0) * sz);
    const p = toLocal((x0 + x1) * 0.5, y + 0.05, (z0 + z1) * 0.5);
    bPut(w, 0.1, d, p.x, p.y, p.z, mat, FLOOR_UV_METERS);
    if (skirt) bPut(w, 1.8, d, p.x, y - 0.9, p.z, mats.concreteFloor, FLOOR_UV_METERS);
  };
  if (li === 0) {
    for (const pr of (Array.isArray(exterior.porches) ? exterior.porches : [])) {
      addDeck(pr.rect, floorY, mats.woodFloor, true);
      for (const pp of (Array.isArray(pr.postPositions) ? pr.postPositions : [])) {
        if (!Array.isArray(pp) || pp.length < 3) continue;
        const ph = Math.min(cutH, Number(pr.postHeight || cutH));
        const loc = toLocal(Number(pp[0]), floorY + ph * 0.5, Number(pp[2]));
        bPut(0.14, ph, 0.14, loc.x, loc.y, loc.z, mats.darkWood);
      }
    }
    for (const cn of (Array.isArray(exterior.canopies) ? exterior.canopies : [])) {
      addDeck(cn.rect, floorY + Math.min(cutH - 0.1, Number(cn.y || cutH - 0.2)), mats.applianceDark, false);
    }
  }
  for (const bl of (Array.isArray(exterior.balconies) ? exterior.balconies : [])) {
    if (Math.abs(Number(bl.floorY || 0) - floorY) < 0.8) addDeck(bl.rect, floorY, mats.concreteFloor, false);
  }
}

export function buildMultiFloorLayoutShell(THREE, shellGroup, bMeta, layout, initialFocusFloor = null) {
  const levels = Array.isArray(layout.levels) ? layout.levels : [];
  if (!levels.length) return { floorGroups: [], roomsByFloor: [], storeys: 1, storeyHeight: 3.0, ensureFloor: () => {} };

  const mats = getInteriorMaterials(THREE);
  const bnd = measureLayoutBounds(layout);
  const lw = Math.max(1, bnd.maxX - bnd.minX), ld = Math.max(1, bnd.maxZ - bnd.minZ);
  const cx = (bnd.minX + bnd.maxX) * 0.5, cz = (bnd.minZ + bnd.maxZ) * 0.5;
  const sx = Math.max(1, bMeta.width || lw) / lw, sz = Math.max(1, bMeta.depth || ld) / ld;
  const storeyH = Math.max(2.4, Number(layout.storeyHeight || 3.0));
  const cutH = Math.min(2.22, Math.max(1.85, storeyH - 0.55));
  const toLocal = (lx, ly, lz) => ({ x: (lx - cx) * sx, y: ly, z: -(lz - cz) * sz });

  const floorGroups = [], roomsByFloor = [];
  const buildSingleFloor = li => {
    const lvl = levels[li];
    const floorY = Number.isFinite(Number(lvl.floorY)) ? Number(lvl.floorY) : li * storeyH;
    const fGrp = new THREE.Group();
    fGrp.name = 'floor-' + li;
    const cutCap = new THREE.Group(); cutCap.name = 'cut-cap-' + li;
    const upperBand = new THREE.Group(); upperBand.name = 'upper-band-' + li;
    fGrp.add(cutCap, upperBand);
    fGrp.userData = { floor: li, floorY, cutCap, upperBand };
    shellGroup.add(fGrp);

    const bBatch = createBoxBatcher(THREE), cBatch = createBoxBatcher(THREE);
    const hasUpper = li < levels.length - 1;
    const uBatch = hasUpper ? createBoxBatcher(THREE) : null;
    const placedDoors = new Set();
    const topo = buildLevelTopology(lvl, layout.grid);
    for (const seg of topo.extEdges) buildWallWithCuts(THREE, fGrp, bBatch.add, cBatch.add, uBatch ? uBatch.add : null, seg, lvl.openings, floorY, cutH, storeyH, 0.18, mats.extWall, mats, toLocal, false, placedDoors);
    for (const seg of topo.intEdges) buildWallWithCuts(THREE, fGrp, bBatch.add, cBatch.add, uBatch ? uBatch.add : null, seg, lvl.openings, floorY, cutH, storeyH, 0.12, mats.intWall, mats, toLocal, true, placedDoors);

    const mapped = buildFloorRooms(bBatch.add, lvl, li > 0 ? levels[li - 1] : null, li, floorY, sx, sz, toLocal, mats);
    buildRealStairs(THREE, bBatch, uBatch, lvl.stairs, floorY, cutH, storeyH, toLocal, sx, sz, mats);
    buildExteriorFeatures(bBatch.add, layout.exterior, li, floorY, cutH, sx, sz, toLocal, mats);
    bBatch.flush(fGrp); cBatch.flush(cutCap); if (uBatch) uBatch.flush(upperBand);
    floorGroups[li] = fGrp;
    roomsByFloor[li] = mapped;
  };

  const ensureFloor = targetIdx => {
    const wantMax = clamp(targetIdx === null || targetIdx === undefined ? Math.min(levels.length - 1, 2) : Number(targetIdx), 0, levels.length - 1);
    for (let li = floorGroups.length; li <= wantMax; li++) buildSingleFloor(li);
  };

  const initMax = initialFocusFloor !== null && initialFocusFloor !== undefined
    ? Math.min(levels.length - 1, Math.max(0, Number(initialFocusFloor)))
    : Math.min(levels.length - 1, levels.length <= 4 ? levels.length - 1 : 2);
  ensureFloor(initMax);
  return { floorGroups, roomsByFloor, storeys: levels.length, storeyHeight: storeyH, ensureFloor };
}

export function applyFloorSliceVisibility(floorGroups, focusFloor) {
  if (!floorGroups || !floorGroups.length) return;
  const topVis = (focusFloor === null || focusFloor === undefined)
    ? floorGroups.length - 1
    : clamp(Number(focusFloor), 0, floorGroups.length - 1);
  for (let i = 0; i < floorGroups.length; i++) {
    const fg = floorGroups[i];
    if (!fg) continue;
    fg.visible = i <= topVis;
    if (fg.userData.cutCap) fg.userData.cutCap.visible = (i === topVis);
    if (fg.userData.upperBand) fg.userData.upperBand.visible = (i < topVis);
  }
}
