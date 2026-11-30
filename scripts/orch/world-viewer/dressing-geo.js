/* dressing-geo.js - Upgraded multi-part procedural geometries for world-dressing fallback
   prefabs (organic layered trees, slatted fences, overhead street lamps, parked cars, shrubs)
   so non-kit props match Unity's visual silhouettes and cast realistic sun shadows. */

import { wireSpanClearsBuildings, inEntryStairCorridor } from './dressing-clip.js';
import { makeReserveGeo } from './reserve-geo.js';
import { makeResidentialTreeGeo } from './residential-tree-scale.js';

function paintGeo(THREE, geo, hex) {
  const g = geo.index ? geo.toNonIndexed() : geo.clone(); if (!g.getAttribute('normal')) g.computeVertexNormals();
  const cnt = g.getAttribute('position').count, col = new THREE.Color(hex), arr = new Float32Array(cnt * 3);
  for (let i = 0; i < cnt; i++) { arr[i * 3] = col.r; arr[i * 3 + 1] = col.g; arr[i * 3 + 2] = col.b; }
  g.setAttribute('color', new THREE.BufferAttribute(arr, 3)); geo.dispose(); return g;
}
function mergePainted(THREE, parts) {
  let totalVerts = 0, off = 0; for (const p of parts) totalVerts += p.getAttribute('position').count;
  const pos = new Float32Array(totalVerts * 3), norm = new Float32Array(totalVerts * 3), col = new Float32Array(totalVerts * 3);
  for (const p of parts) {
    const pa = p.getAttribute('position').array;
    pos.set(pa, off); norm.set(p.getAttribute('normal').array, off); col.set(p.getAttribute('color').array, off); off += pa.length; p.dispose();
  }
  const out = new THREE.BufferGeometry();
  out.setAttribute('position', new THREE.BufferAttribute(pos, 3)); out.setAttribute('normal', new THREE.BufferAttribute(norm, 3));
  out.setAttribute('color', new THREE.BufferAttribute(col, 3)); out.computeBoundingBox(); out.computeBoundingSphere(); return out;
}
function boxPart(THREE, w, h, d, x, y, z, hex) { const g = new THREE.BoxGeometry(w, h, d); g.translate(x, y, z); return paintGeo(THREE, g, hex); }
function makeOrganicTree(THREE, isPine) {
  const trunk = new THREE.CylinderGeometry(0.16, 0.28, 2.8, 6); trunk.translate(0, 1.4, 0);
  const parts = [paintGeo(THREE, trunk, 0x5c432d)];
  if (isPine) {
    for (const [r, h, y, hex] of [[1.85, 2.5, 2.9, 0x2f5a2c], [1.45, 2.2, 4.3, 0x396a35], [0.95, 1.9, 5.5, 0x44783e]]) {
      const c = new THREE.ConeGeometry(r, h, 7); c.translate(0, y, 0); parts.push(paintGeo(THREE, c, hex));
    }
    return mergePainted(THREE, parts);
  }
  for (const [r, x, y, z, hex] of [[1.65, 0, 3.6, 0, 0x3a6933], [1.25, 0.95, 3.15, 0.45, 0x45783c], [1.2, -0.88, 3.25, -0.52, 0x335d2e], [1.15, 0.22, 4.55, -0.25, 0x4f8444], [1.05, -0.45, 3.55, 0.85, 0x3f7137]]) {
    const s = new THREE.DodecahedronGeometry(r, 1); s.scale(1.08, 0.86, 1.04); s.translate(x, y, z); parts.push(paintGeo(THREE, s, hex));
  }
  return mergePainted(THREE, parts);
}
function makeShrub(THREE) {
  const parts = [];
  for (const [r, x, y, z, hex] of [[0.58, 0, 0.48, 0, 0x3f6f36], [0.44, 0.36, 0.36, 0.22, 0x4c7e41], [0.42, -0.34, 0.38, -0.18, 0x355f2e]]) {
    const s = new THREE.DodecahedronGeometry(r, 0); s.scale(1.15, 0.85, 1.1); s.translate(x, y, z); parts.push(paintGeo(THREE, s, hex));
  }
  return mergePainted(THREE, parts);
}

function makeFenceSection(THREE, p) {
  const isMetal = p.includes('chainlink') || p.includes('sheet'), postCol = isMetal ? 0x5c6670 : 0x6b4f35, railCol = isMetal ? 0x707b86 : 0x866546;
  const panelCol = p.includes('sheet') ? 0x5a6570 : (p.includes('chainlink') ? 0x7a8996 : 0x7e5f41), h = p.includes('chainlink') ? 1.85 : 1.7;
  const skirt = 0.22, postH = h + 0.08 + skirt, panelH = h * 0.94 + skirt;
  return mergePainted(THREE, [
    boxPart(THREE, 0.11, postH, 0.11, 0, postH * 0.5 - skirt, -0.46, postCol), boxPart(THREE, 0.11, postH, 0.11, 0, postH * 0.5 - skirt, 0.46, postCol),
    boxPart(THREE, 0.07, 0.09, 0.96, 0, h * 0.84, 0, railCol), boxPart(THREE, 0.07, 0.09, 0.96, 0, h * 0.24, 0, railCol),
    boxPart(THREE, 0.05, panelH, 0.96, 0, panelH * 0.5 - skirt, 0, panelCol)
  ]);
}
function makeStreetLamp(THREE, isPole) {
  const mast = new THREE.CylinderGeometry(0.11, 0.17, 8.2, 6); mast.translate(0, 4.1, 0);
  const parts = [paintGeo(THREE, mast, isPole ? 0x6b5642 : 0x606b76)];
  if (isPole) parts.push(boxPart(THREE, 1.8, 0.14, 0.14, 0, 7.6, 0, 0x5b4836), boxPart(THREE, 1.4, 0.12, 0.12, 0, 6.9, 0, 0x5b4836));
  else parts.push(boxPart(THREE, 0.12, 0.12, 1.85, 0, 8.05, 0.85, 0x525d68), boxPart(THREE, 0.34, 0.16, 0.62, 0, 7.95, 1.68, 0xdbe6f2));
  return mergePainted(THREE, parts);
}

export const PARKED_CAR_PROFILES = ['sedan', 'hatchback', 'suv', 'pickup', 'van'];
export const VEHICLE_BODY_WIDTHS = { sedan: 1.72, hatchback: 1.66, suv: 1.80, pickup: 1.82, van: 1.84 };
export const CAR_PAINT_PALETTE = [0xe2e7ed, 0xaab4c0, 0x363d47, 0x243b55, 0x4c6b8a, 0x7a2832, 0x2f523a, 0xb59e7d];

function addCarWheelsAndLights(THREE, parts, w, len, wheelR, wheelZ, lightY) {
  const wx = w * 0.5 - 0.105, hlX = w * 0.34, bz = len * 0.5;
  for (const sx of [-1, 1]) {
    for (const sz of [-1, 1]) {
      const wh = new THREE.CylinderGeometry(wheelR, wheelR, 0.20, 8); wh.rotateZ(Math.PI * 0.5); wh.translate(sx * wx, wheelR, sz * wheelZ);
      parts.push(paintGeo(THREE, wh, 0x16191f));
    }
    parts.push(boxPart(THREE, 0.28, 0.14, 0.06, sx * hlX, lightY, bz + 0.02, 0xfef3c7), boxPart(THREE, 0.30, 0.13, 0.06, sx * hlX, lightY, -bz - 0.02, 0xd92626));
  }
  parts.push(boxPart(THREE, w, 0.18, 0.14, 0, wheelR + 0.08, bz + 0.01, 0x232830), boxPart(THREE, w, 0.18, 0.14, 0, wheelR + 0.08, -bz - 0.01, 0x232830), boxPart(THREE, w * 0.42, 0.18, 0.05, 0, lightY - 0.04, bz + 0.02, 0x1c2028));
}
function makeTaperedCabin(THREE, wBot, wTop, yBot, yTop, zFBot, zRBot, zFTop, zRTop, hex) {
  const verts = [], cols = [], col = new THREE.Color(hex), bx0 = -wBot * 0.5, bx1 = wBot * 0.5, tx0 = -wTop * 0.5, tx1 = wTop * 0.5;
  const bFL = [bx0, yBot, zFBot], bFR = [bx1, yBot, zFBot], bRL = [bx0, yBot, zRBot], bRR = [bx1, yBot, zRBot];
  const tFL = [tx0, yTop, zFTop], tFR = [tx1, yTop, zFTop], tRL = [tx0, yTop, zRTop], tRR = [tx1, yTop, zRTop];
  pushBikeQuad(verts, cols, tRL, tFL, tFR, tRR, col); pushBikeQuad(verts, cols, bFL, bFR, tFR, tFL, col);
  pushBikeQuad(verts, cols, bRR, bRL, tRL, tRR, col); pushBikeQuad(verts, cols, bRL, bFL, tFL, tRL, col); pushBikeQuad(verts, cols, bFR, bRR, tRR, tFR, col);
  const g = new THREE.BufferGeometry(); g.setAttribute('position', new THREE.BufferAttribute(new Float32Array(verts), 3));
  g.setAttribute('color', new THREE.BufferAttribute(new Float32Array(cols), 3)); g.computeVertexNormals(); return g;
}
export function makeSedan(THREE, bodyHex = 0x4c6b8a) {
  const parts = [boxPart(THREE, 1.72, 0.52, 4.55, 0, 0.56, 0, bodyHex), makeTaperedCabin(THREE, 1.52, 1.28, 0.82, 1.30, 0.92, -1.24, 0.46, -0.84, 0x1e2936), boxPart(THREE, 1.30, 0.08, 1.32, 0, 1.34, -0.19, bodyHex)];
  addCarWheelsAndLights(THREE, parts, 1.72, 4.55, 0.32, 1.38, 0.64); return mergePainted(THREE, parts);
}
export function makeHatchback(THREE, bodyHex = 0xaab4c0) {
  const parts = [boxPart(THREE, 1.66, 0.56, 3.90, 0, 0.58, 0, bodyHex), makeTaperedCabin(THREE, 1.48, 1.28, 0.86, 1.36, 0.78, -1.78, 0.36, -1.48, 0x1e2936), boxPart(THREE, 1.30, 0.08, 1.86, 0, 1.40, -0.56, bodyHex), boxPart(THREE, 1.24, 0.06, 0.16, 0, 1.42, -1.52, 0x262c34)];
  addCarWheelsAndLights(THREE, parts, 1.66, 3.90, 0.30, 1.20, 0.64); return mergePainted(THREE, parts);
}
export function makeSuv(THREE, bodyHex = 0x363d47) {
  const parts = [boxPart(THREE, 1.80, 0.68, 4.65, 0, 0.72, 0, bodyHex), makeTaperedCabin(THREE, 1.64, 1.44, 1.06, 1.64, 0.94, -2.08, 0.60, -1.88, 0x1d2733), boxPart(THREE, 1.46, 0.10, 2.50, 0, 1.69, -0.64, bodyHex), boxPart(THREE, 0.08, 0.07, 2.24, -0.62, 1.76, -0.64, 0x2d343e), boxPart(THREE, 0.08, 0.07, 2.24, 0.62, 1.76, -0.64, 0x2d343e)];
  const spare = new THREE.CylinderGeometry(0.36, 0.36, 0.22, 8); spare.rotateX(Math.PI * 0.5); spare.translate(0, 0.98, -2.38); parts.push(paintGeo(THREE, spare, 0x1a1e25));
  addCarWheelsAndLights(THREE, parts, 1.80, 4.65, 0.38, 1.44, 0.84); return mergePainted(THREE, parts);
}
export function makePickupTruck(THREE, bodyHex = 0x2f523a) {
  const parts = [boxPart(THREE, 1.82, 0.66, 2.86, 0, 0.71, 1.04, bodyHex), boxPart(THREE, 1.82, 0.32, 2.12, 0, 0.54, -1.41, 0x22262d), boxPart(THREE, 0.15, 0.38, 2.12, -0.835, 0.87, -1.41, bodyHex), boxPart(THREE, 0.15, 0.38, 2.12, 0.835, 0.87, -1.41, bodyHex), boxPart(THREE, 1.82, 0.38, 0.14, 0, 0.87, -2.40, bodyHex), makeTaperedCabin(THREE, 1.64, 1.42, 1.04, 1.58, 1.08, -0.34, 0.72, -0.26, 0x1e2835), boxPart(THREE, 1.44, 0.10, 1.02, 0, 1.63, 0.23, bodyHex)];
  addCarWheelsAndLights(THREE, parts, 1.82, 4.95, 0.37, 1.56, 0.84); return mergePainted(THREE, parts);
}
export function makeDeliveryVan(THREE, bodyHex = 0xe2e7ed) {
  const parts = [boxPart(THREE, 1.84, 0.74, 1.18, 0, 0.71, 1.83, bodyHex), makeTaperedCabin(THREE, 1.74, 1.58, 1.08, 1.88, 1.82, 0.92, 1.24, 0.92, 0x1e2936), boxPart(THREE, 1.60, 0.10, 0.42, 0, 1.93, 1.08, bodyHex), boxPart(THREE, 1.82, 1.60, 3.40, 0, 1.16, -0.72, bodyHex), boxPart(THREE, 1.84, 0.11, 3.36, 0, 0.84, -0.72, 0x2c333d), boxPart(THREE, 0.06, 1.44, 0.06, 0, 1.16, -2.42, 0x2a303a)];
  addCarWheelsAndLights(THREE, parts, 1.84, 4.85, 0.35, 1.50, 0.78); return mergePainted(THREE, parts);
}
export function makeParkedVehicleGeo(THREE, profile, paintHex) {
  if (profile === 'hatchback') return makeHatchback(THREE, paintHex);
  if (profile === 'suv') return makeSuv(THREE, paintHex);
  if (profile === 'pickup') return makePickupTruck(THREE, paintHex);
  if (profile === 'van') return makeDeliveryVan(THREE, paintHex);
  return makeSedan(THREE, paintHex);
}
function pushBikeTri(verts, cols, a, b, c, col) { verts.push(a[0], a[1], a[2], b[0], b[1], b[2], c[0], c[1], c[2]); cols.push(col.r, col.g, col.b, col.r, col.g, col.b, col.r, col.g, col.b); }
function pushBikeQuad(verts, cols, a, b, c, d, col) { pushBikeTri(verts, cols, a, b, c, col); pushBikeTri(verts, cols, a, c, d, col); }
function pushBikeWheel(verts, cols, cz, rad, hw, col) {
  const cy = rad * 0.809, step = (Math.PI * 2) / 5, a0 = -Math.PI * 0.5 + Math.PI / 5, L = [], R = [];
  for (let i = 0; i < 5; i++) { const a = a0 + i * step, y = cy + Math.sin(a) * rad, z = cz + Math.cos(a) * rad; L.push([-hw, y, z]); R.push([hw, y, z]); }
  for (let i = 1; i < 4; i++) { pushBikeTri(verts, cols, R[0], R[i + 1], R[i], col); pushBikeTri(verts, cols, L[0], L[i], L[i + 1], col); }
  for (let i = 0; i < 4; i++) pushBikeQuad(verts, cols, L[i], R[i], R[i + 1], L[i + 1], col);
}
function pushOpenHull(verts, cols, x0, x1, y0, y1, z0, z1, col, f) {
  const p = [[x0, y0, z0], [x1, y0, z0], [x1, y1, z0], [x0, y1, z0], [x0, y0, z1], [x1, y0, z1], [x1, y1, z1], [x0, y1, z1]];
  if (f.top) pushBikeQuad(verts, cols, p[3], p[7], p[6], p[2], col); if (f.left) pushBikeQuad(verts, cols, p[0], p[4], p[7], p[3], col);
  if (f.right) pushBikeQuad(verts, cols, p[5], p[1], p[2], p[6], col); if (f.front) pushBikeQuad(verts, cols, p[4], p[5], p[6], p[7], col);
  if (f.back) pushBikeQuad(verts, cols, p[1], p[0], p[3], p[2], col);
}
function makeMotorcycle(THREE) {
  const verts = [], cols = [], tire = new THREE.Color(0x181c22), engine = new THREE.Color(0x2a313b), tank = new THREE.Color(0x8e1e26), seat = new THREE.Color(0x1c2028), fork = new THREE.Color(0x5c6673), bar = new THREE.Color(0x232830);
  pushBikeWheel(verts, cols, -0.68, 0.30, 0.095, tire); pushBikeWheel(verts, cols, 0.72, 0.30, 0.075, tire);
  pushOpenHull(verts, cols, -0.19, 0.19, 0.20, 0.54, -0.34, 0.34, engine, { left: 1, right: 1, front: 1 });
  pushOpenHull(verts, cols, -0.17, 0.17, 0.54, 0.80, -0.02, 0.44, tank, { top: 1, left: 1, right: 1, front: 1 });
  pushOpenHull(verts, cols, -0.15, 0.15, 0.52, 0.66, -0.68, -0.02, seat, { top: 1, left: 1, right: 1, back: 1 });
  const ft = [[-0.09, 0.92, 0.46], [0.09, 0.92, 0.46], [0, 0.90, 0.36]], fb = [[-0.08, 0.25, 0.74], [0.08, 0.25, 0.74], [0, 0.25, 0.64]];
  pushBikeQuad(verts, cols, fb[0], fb[1], ft[1], ft[0], fork); pushBikeQuad(verts, cols, fb[2], fb[0], ft[0], ft[2], fork); pushBikeQuad(verts, cols, fb[1], fb[2], ft[2], ft[1], fork);
  const hbL = [-0.40, 0.95, 0.37], hbR = [0.40, 0.95, 0.37], hbTF = [-0.40, 0.99, 0.41], hbTRF = [0.40, 0.99, 0.41];
  pushBikeQuad(verts, cols, hbL, hbR, hbTRF, hbTF, bar); pushBikeQuad(verts, cols, [0.40, 0.94, 0.33], [-0.40, 0.94, 0.33], hbTF, hbTRF, bar);
  const out = new THREE.BufferGeometry(); out.setAttribute('position', new THREE.BufferAttribute(new Float32Array(verts), 3));
  out.setAttribute('color', new THREE.BufferAttribute(new Float32Array(cols), 3)); out.computeVertexNormals(); out.computeBoundingBox(); out.computeBoundingSphere(); return out;
}

export function makeDressingGeo(THREE, prefab) {
  const p = String(prefab || '').toLowerCase();
  const rg = makeReserveGeo(THREE, p); if (rg) return rg;
  const rt = makeResidentialTreeGeo(THREE, p); if (rt) return rt;
  if (p.startsWith('car__')) {
    const seg = p.split('__');
    const colHex = CAR_PAINT_PALETTE[Math.abs(parseInt(seg[2], 10) || 0) % CAR_PAINT_PALETTE.length];
    return makeParkedVehicleGeo(THREE, seg[1], colHex);
  }
  if (p.includes('chainlink') || p.includes('paling') || p.includes('sheet') || p.includes('fence')) return makeFenceSection(THREE, p);
  if (p.includes('harley') || p.includes('moto')) return makeMotorcycle(THREE);
  if (p.includes('black_jeep') || p.includes('suv')) return makeSuv(THREE, 0x363d47);
  if (p.includes('white_jeep')) return makeSuv(THREE, 0xe2e7ed);
  if (p.includes('white_ute') || p.includes('pickup') || p.includes('truck')) return makePickupTruck(THREE, 0xd4dce6);
  if (p.includes('van')) return makeDeliveryVan(THREE, 0xe2e7ed);
  if (p.includes('hatch')) return makeHatchback(THREE, 0xaab4c0);
  if (p.includes('sedan') || p.includes('car')) return makeSedan(THREE, 0x4c6b8a);
  if (p.includes('traffic_signal') || p.includes('traffic')) return makeStreetLamp(THREE, false);
  if (p.includes('street_sign') || p.includes('sign')) return mergePainted(THREE, [boxPart(THREE, 0.09, 2.6, 0.09, 0, 1.3, 0, 0x6a7480), boxPart(THREE, 0.56, 0.56, 0.06, 0, 2.45, 0, 0xd98216)]);
  if (p.includes('hydrant'))   return boxPart(THREE, 0.30, 0.85, 0.30, 0, 0.43, 0, 0xcc2929);
  if (p.includes('bench')) return mergePainted(THREE, [boxPart(THREE, 1.8, 0.12, 0.55, 0, 0.48, 0, 0x7c5a3c), boxPart(THREE, 1.8, 0.42, 0.10, 0, 0.72, -0.24, 0x6d4e33), boxPart(THREE, 0.12, 0.48, 0.52, -0.78, 0.24, 0, 0x2d343c), boxPart(THREE, 0.12, 0.48, 0.52, 0.78, 0.24, 0, 0x2d343c)]);
  if (p.includes('dustbin') || p.includes('bin')) return boxPart(THREE, 0.55, 1.0, 0.55, 0, 0.5, 0, 0x3b5c1a);
  if (p.includes('mailbox'))   return boxPart(THREE, 0.32, 1.15, 0.38, 0, 0.58, 0, 0x8795a6);
  if (p.includes('tree'))      return makeOrganicTree(THREE, p.includes('pine') || p.includes('conifer') || p.includes('spruce'));
  if (p.includes('shrub') || p.includes('hedge') || p.includes('bush')) return makeShrub(THREE);
  if (p.includes('pole'))      return makeStreetLamp(THREE, true);
  if (p.includes('lamp'))      return makeStreetLamp(THREE, false);
  return boxPart(THREE, 0.85, 0.95, 0.85, 0, 0.48, 0, 0x8490a0);
}

const clampVal = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
export function isOverWater(terrain, hAt, x, z, minClear = 1.5) {
  if (!terrain || typeof hAt !== 'function') return false;
  const sea = Number.isFinite(terrain.seaLevel) ? terrain.seaLevel : 0;
  if (hAt(terrain, x, z) <= sea + minClear) return true;
  if (terrain.waterMask && terrain.W > 0 && terrain.H > 0 && terrain.cell > 0) {
    const ix = clampVal(Math.floor((x - terrain.ox) / terrain.cell), 0, terrain.W - 1), iz = clampVal(Math.floor((z - terrain.oz) / terrain.cell), 0, terrain.H - 1);
    if (terrain.waterMask[iz * terrain.W + ix] > 0) return true;
  }
  return false;
}
export const TREE_ROAD_PAD = 2.95, FENCE_ROAD_PAD = 2.85, POLE_ROAD_PAD = 3.0, POLE_CORRIDOR_PAD = 3.5, POLE_FENCE_PAD = 1.35, FENCE_MIN_STUB = 0.9;
function findViolatingRoad(roadGrid, cellKey, cellSize, x, z, pad) {
  const list = roadGrid?.size ? roadGrid.get(cellKey(Math.floor(x / cellSize), Math.floor(z / cellSize))) : null; if (!list) return null;
  let worst = null, worstClear = Infinity;
  for (let i = 0; i < list.length; i++) {
    const s = list[i], t = clampVal(((x - s.ax) * s.dx + (z - s.az) * s.dz) * s.invLenSq, 0, 1);
    const rx = s.ax + s.dx * t, rz = s.az + s.dz * t, dist = Math.hypot(x - rx, z - rz), clear = dist - (s.hw + pad);
    if (clear < 0 && clear < worstClear) { worstClear = clear; worst = { s, rx, rz, dist }; }
  }
  return worst;
}
function findNearestRoadSeg(roadGrid, cellKey, cellSize, x, z, maxDist) {
  if (!roadGrid?.size) return null;
  const ix = Math.floor(x / cellSize), iz = Math.floor(z / cellSize); let best = null, bestD = maxDist;
  for (let k = 0; k < 9; k++) {
    const list = roadGrid.get(cellKey(ix + (k % 3) - 1, iz + ((k / 3) | 0) - 1)); if (!list) continue;
    for (let i = 0; i < list.length; i++) {
      const s = list[i], t = clampVal(((x - s.ax) * s.dx + (z - s.az) * s.dz) * s.invLenSq, 0, 1);
      const rx = s.ax + s.dx * t, rz = s.az + s.dz * t, dist = Math.hypot(x - rx, z - rz);
      if (dist < bestD) { bestD = dist; best = { s, rx, rz, dist }; }
    }
  }
  return best;
}
export function inDrivewayCorridor(corridors, x, z, extraPad = 0) {
  if (!Array.isArray(corridors) || !corridors.length) return false;
  for (let i = 0; i < corridors.length; i++) {
    const c = corridors[i]; if (!c) continue;
    const dx = c.x1 - c.x0, dz = c.z1 - c.z0, len = Math.hypot(dx, dz), isWalk = c.kind === 'walkway' || c.isWalkway;
    const basePad = isWalk ? 1.2 : 3.5, pad = isWalk ? Math.max(basePad, extraPad) : basePad + extraPad;
    const r = (Number(c.halfW) || (isWalk ? 0.9 : 2.5)) + pad, endPad = 2.5 + Math.max(0, extraPad);
    if (len > 1e-4) {
      const ux = dx / len, uz = dz / len, proj = clampVal((x - c.x0) * ux + (z - c.z0) * uz, -endPad, len + endPad);
      if ((c.x0 + ux * proj - x) ** 2 + (c.z0 + uz * proj - z) ** 2 <= r * r) return true;
    } else if ((x - c.x0) ** 2 + (z - c.z0) ** 2 <= (r + endPad) ** 2) return true;
  }
  return false;
}
export function clipSegmentFromRoad(ax, ay, az, bx, by, bz, roadGrid, roadPad, isNearRoad) {
  if (!roadGrid?.size || !(roadPad > 0)) return [[ax, ay, az, bx, by, bz]];
  const bad = (x, z) => isNearRoad(roadGrid, x, z, roadPad), lerp = t => [ax + (bx - ax) * t, ay + (by - ay) * t, az + (bz - az) * t];
  const clipToward = (okT, badT) => { for (let k = 0; k < 12; k++) { const m = (okT + badT) * 0.5; if (bad(ax + (bx - ax) * m, az + (bz - az) * m)) badT = m; else okT = m; } return okT; };
  const pushSpan = (out, t0, t1) => { const p0 = lerp(t0), p1 = lerp(t1); if (Math.hypot(p1[0] - p0[0], p1[2] - p0[2]) >= 0.35) out.push([p0[0], p0[1], p0[2], p1[0], p1[1], p1[2]]); };
  const aBad = bad(ax, az), bBad = bad(bx, bz), out = [];
  if (aBad && bBad) return out;
  if (!aBad && bBad) { pushSpan(out, 0, clipToward(0, 1)); return out; }
  if (aBad && !bBad) { pushSpan(out, clipToward(1, 0), 1); return out; }
  const badProbe = [0.5, 0.25, 0.75].find(t => bad(ax + (bx - ax) * t, az + (bz - az) * t));
  if (badProbe === undefined) return [[ax, ay, az, bx, by, bz]];
  pushSpan(out, 0, clipToward(0, badProbe)); pushSpan(out, clipToward(1, badProbe), 1); return out;
}
export function findCarParkBound(bounds, x, z, pad = 0) {
  if (!Array.isArray(bounds) || !bounds.length) return null;
  let best = null, bestD2 = Infinity;
  for (let i = 0; i < bounds.length; i++) {
    const b = bounds[i]; if (!b) continue;
    const dx = x - b.cx, dz = z - b.cz, cs = Math.cos(b.yaw || 0), sn = Math.sin(b.yaw || 0);
    if (Math.abs(dx * cs - dz * sn) <= (Number(b.halfW) || 0) + pad && Math.abs(dx * sn + dz * cs) <= (Number(b.halfD) || 0) + pad) {
      const d2 = dx * dx + dz * dz; if (d2 < bestD2) { bestD2 = d2; best = b; }
    }
  }
  return best;
}
function expandCarCluster(cars, vis, seedIdx) {
  const seed = cars[seedIdx], cl = [seed]; vis[seedIdx] = 1;
  for (let h = 0; h < cl.length; h++) for (let j = 0; j < cars.length; j++) {
    const o = cars[j];
    if (!vis[j] && (o.x - cl[h].x) ** 2 + (o.z - cl[h].z) ** 2 <= 400 && (o.x - seed.x) ** 2 + (o.z - seed.z) ** 2 <= 1296) { vis[j] = 1; cl.push(o); }
  }
  return cl;
}
export function buildCarParkBoxes(cars) {
  const boxes = [], vis = new Uint8Array(cars.length);
  for (let i = 0; i < cars.length; i++) {
    if (vis[i]) continue;
    const cl = expandCarCluster(cars, vis, i); if (cl.length < 3) continue;
    let sx = 0, sz = 0, minX = Infinity, maxX = -Infinity, minZ = Infinity, maxZ = -Infinity;
    for (let k = 0; k < cl.length; k++) { const a = (cl[k].yaw || 0) * 2; sx += Math.cos(a); sz += Math.sin(a); }
    const yaw = (sx * sx + sz * sz > 1e-6) ? Math.atan2(sz, sx) * 0.5 : 0, c = Math.cos(yaw), s = Math.sin(yaw), ox = cl[0].x, oz = cl[0].z;
    for (let k = 0; k < cl.length; k++) {
      const dx = cl[k].x - ox, dz = cl[k].z - oz, lx = dx * c - dz * s, lz = dx * s + dz * c;
      if (lx < minX) minX = lx; if (lx > maxX) maxX = lx; if (lz < minZ) minZ = lz; if (lz > maxZ) maxZ = lz;
    }
    const mx = (minX + maxX) * 0.5, mz = (minZ + maxZ) * 0.5;
    boxes.push({ cx: ox + mx * c + mz * s, cz: oz - mx * s + mz * c, c, s, hw: (maxX - minX) * 0.5 + 3.0, hd: (maxZ - minZ) * 0.5 + 3.0 });
  }
  return boxes;
}
export function isInsideCarPark(boxes, x, z) {
  for (let i = 0; i < boxes.length; i++) {
    const b = boxes[i], dx = x - b.cx, dz = z - b.cz;
    if (Math.abs(dx * b.c - dz * b.s) <= b.hw && Math.abs(dx * b.s + dz * b.c) <= b.hd) return true;
  }
  return false;
}
function isSpotBlocked(cx, cz, ctx, roadPad, corrPad = POLE_CORRIDOR_PAD) {
  if ((roadPad > 0 && ctx.isNearRoad(ctx.roadGrid, cx, cz, roadPad)) || ctx.isInsideBuilding(ctx.bldgGrid, cx, cz, 0.35)) return true;
  if (inDrivewayCorridor(ctx.corridors, cx, cz, corrPad) || findCarParkBound(ctx.cpBounds, cx, cz, 0.45) || inEntryStairCorridor(ctx.entryStairs, cx, cz, corrPad >= 0.4 ? 0.85 : 0.35)) return true;
  return isInsideCarPark(ctx.carParks, cx, cz) || ctx.isNearParkedCar(ctx.parkedCars, cx, cz, 3.0) || isOverWater(ctx.terrain, ctx.hAt, cx, cz, 1.5);
}
function tryPoleAlongRoad(ref, prefSide, latDists, ctx) {
  const s = ref.s, len = Math.hypot(s.dx, s.dz); if (len < 1e-4) return null;
  const tx = s.dx / len, tz = s.dz / len, nx = -tz, nz = tx, shifts = [0, 3.5, -3.5, 6.5, -6.5, 9, -9, 14, -14, 20, -20];
  for (const sgn of [prefSide, -prefSide]) for (const pushD of latDists) for (const sh of shifts) {
    const cx = ref.rx + nx * sgn * pushD + tx * sh, cz = ref.rz + nz * sgn * pushD + tz * sh;
    if (!isSpotBlocked(cx, cz, ctx, POLE_ROAD_PAD, POLE_CORRIDOR_PAD)) return { x: cx, z: cz, relocated: true };
  }
  return null;
}
export function resolvePolePlacement(x, z, ctx) {
  if (isOverWater(ctx.terrain, ctx.hAt, x, z, 1.5)) return null;
  const hit = findViolatingRoad(ctx.roadGrid, ctx.cellKey, ctx.cellSize, x, z, POLE_ROAD_PAD);
  if (!hit && !isSpotBlocked(x, z, ctx, POLE_ROAD_PAD, POLE_CORRIDOR_PAD)) return { x, z, relocated: false };
  const ref = hit || findNearestRoadSeg(ctx.roadGrid, ctx.cellKey, ctx.cellSize, x, z, 22);
  if (ref) {
    const len = Math.hypot(ref.s.dx, ref.s.dz) || 1, nx = -ref.s.dz / len, nz = ref.s.dx / len;
    const prefSide = ((x - ref.rx) * nx + (z - ref.rz) * nz) >= 0 ? 1 : -1;
    return tryPoleAlongRoad(ref, prefSide, hit ? [ref.s.hw + 3.8, ref.s.hw + 5.0] : [Math.max(ref.s.hw + 3.6, ref.dist), ref.s.hw + 4.8], ctx);
  }
  const c = (ctx.corridors || []).find(cr => cr && inDrivewayCorridor([cr], x, z, POLE_CORRIDOR_PAD)); if (!c) return null;
  const cl = Math.hypot(c.x1 - c.x0, c.z1 - c.z0) || 1, tx = -(c.z1 - c.z0) / cl, tz = (c.x1 - c.x0) / cl;
  for (const sh of [9, -9, 14, -14, 20, -20]) {
    const cx = x + tx * sh, cz = z + tz * sh;
    if (!isSpotBlocked(cx, cz, ctx, POLE_ROAD_PAD, POLE_CORRIDOR_PAD)) return { x: cx, z: cz, relocated: true };
  }
  return null;
}
export function resolveVegPlacement(x, z, ctx) {
  const hit = findViolatingRoad(ctx.roadGrid, ctx.cellKey, ctx.cellSize, x, z, TREE_ROAD_PAD); if (!hit) return { x, z, relocated: false };
  const s = hit.s, len = Math.hypot(s.dx, s.dz); if (len < 1e-4) return null;
  const nx = -s.dz / len, nz = s.dx / len, sgn = ((x - hit.rx) * nx + (z - hit.rz) * nz) >= 0 ? 1 : -1;
  for (const pushD of [s.hw + 3.4, s.hw + 4.1]) {
    const cx = hit.rx + nx * sgn * pushD, cz = hit.rz + nz * sgn * pushD;
    if (!isSpotBlocked(cx, cz, ctx, TREE_ROAD_PAD, 0.25)) return { x: cx, z: cz, relocated: true };
  }
  return null;
}
export function buildPoleGrid(poles, cellKey) {
  const grid = new Map();
  const addAt = (p, x, z) => { const k = cellKey(Math.floor(x / 16), Math.floor(z / 16)), list = grid.get(k); if (list) { if (!list.includes(p)) list.push(p); } else grid.set(k, [p]); };
  for (let i = 0; i < poles.length; i++) { const p = poles[i]; addAt(p, p.x, p.z); if (p.ox !== p.x || p.oz !== p.z) addAt(p, p.ox, p.oz); }
  return grid;
}
function findNearestPole(poleGrid, cellKey, x, z, maxDist) {
  if (!poleGrid?.size) return null;
  const ix = Math.floor(x / 16), iz = Math.floor(z / 16); let best = null, bestD2 = maxDist * maxDist;
  for (let k = 0; k < 9; k++) {
    const list = poleGrid.get(cellKey(ix + (k % 3) - 1, iz + ((k / 3) | 0) - 1)); if (!list) continue;
    for (let i = 0; i < list.length; i++) { const p = list[i], d2 = Math.min((p.x - x) ** 2 + (p.z - z) ** 2, (p.ox - x) ** 2 + (p.oz - z) ** 2); if (d2 <= bestD2) { bestD2 = d2; best = p; } }
  }
  return best;
}
function spanCrossesWater(pA, pB, terrain, hAt) {
  if (!terrain) return false;
  for (let k = 0; k <= 4; k++) if (isOverWater(terrain, hAt, pA.x + (pB.x - pA.x) * (k * 0.25), pA.z + (pB.z - pA.z) * (k * 0.25), 1.5)) return true;
  return false;
}
export function appendWireVerts(wireVerts, pts, terrain, hAt, poleGrid, cellKey, seenSpans, bldgGrid = null, bldgCell = 32) {
  if (!poleGrid?.size || !pts || pts.length < 6) return;
  const POLE_SNAP_M = 6.5, MAX_SPAN_M = 70.0, POLE_TOP_H = 6.4, SUBS = 8, SAG_M = 0.35;
  for (let i = 3; i < pts.length; i += 3) {
    const pA = findNearestPole(poleGrid, cellKey, pts[i - 3], pts[i - 1], POLE_SNAP_M), pB = findNearestPole(poleGrid, cellKey, pts[i], pts[i + 2], POLE_SNAP_M);
    if (!pA || !pB || pA === pB) continue;
    const span = Math.hypot(pB.x - pA.x, pB.z - pA.z); if (span < 1.0 || span > MAX_SPAN_M || spanCrossesWater(pA, pB, terrain, hAt)) continue;
    const key = pA.id < pB.id ? pA.id + ':' + pB.id : pB.id + ':' + pA.id;
    if (seenSpans) { if (seenSpans.has(key)) continue; seenSpans.add(key); }
    const clear = wireSpanClearsBuildings(pA, pB, bldgGrid, cellKey, bldgCell, { terrain, hAt, poleTopH: POLE_TOP_H, sagM: SAG_M });
    if (!clear.ok) continue;
    const ay = pA.y + POLE_TOP_H + clear.liftY, by = pB.y + POLE_TOP_H + clear.liftY; let px = pA.x, py = ay, pz = pA.z;
    for (let k = 1; k <= SUBS; k++) {
      const t = k / SUBS, nx = pA.x + (pB.x - pA.x) * t, nz = pA.z + (pB.z - pA.z) * t;
      let ny = ay + (by - ay) * t - SAG_M * 4 * t * (1 - t);
      if (terrain && k < SUBS) ny = Math.max(ny, hAt(terrain, nx, nz) + 2.5);
      wireVerts.push(px, py, pz, nx, ny, nz); px = nx; py = ny; pz = nz;
    }
  }
}

export function buildPoleClearanceGrid(poles, cellKey, cellSize = 16) {
  const grid = new Map();
  for (let i = 0; i < (poles?.length || 0); i++) {
    const p = poles[i]; if (!p || !Number.isFinite(p.x) || !Number.isFinite(p.z)) continue;
    const k = cellKey(Math.floor(p.x / cellSize), Math.floor(p.z / cellSize)), list = grid.get(k);
    if (list) list.push(p); else grid.set(k, [p]);
  }
  return grid;
}
export function hitsPole(poleGrid, cellKey, x, z, pad = POLE_FENCE_PAD, cellSize = 16) {
  if (!poleGrid?.size || !(pad > 0)) return false;
  const ix = Math.floor(x / cellSize), iz = Math.floor(z / cellSize), r2 = pad * pad;
  for (let k = 0; k < 9; k++) {
    const list = poleGrid.get(cellKey(ix + (k % 3) - 1, iz + ((k / 3) | 0) - 1)); if (!list) continue;
    for (let i = 0; i < list.length; i++) if ((list[i].x - x) ** 2 + (list[i].z - z) ** 2 < r2) return true;
  }
  return false;
}
function collectSpanPoles(poleGrid, cellKey, ax, az, bx, bz, pad, cellSize = 16) {
  const x0 = Math.floor((Math.min(ax, bx) - pad) / cellSize), x1 = Math.floor((Math.max(ax, bx) + pad) / cellSize);
  const z0 = Math.floor((Math.min(az, bz) - pad) / cellSize), z1 = Math.floor((Math.max(az, bz) + pad) / cellSize);
  const out = [];
  for (let ix = x0; ix <= x1; ix++) for (let iz = z0; iz <= z1; iz++) {
    const list = poleGrid.get(cellKey(ix, iz));
    if (list) for (let i = 0; i < list.length; i++) out.push(list[i]);
  }
  return out;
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
export function clipSegmentFromPoles(ax, ay, az, bx, by, bz, poleGrid, cellKey, pad = POLE_FENCE_PAD, minStub = FENCE_MIN_STUB, cellSize = 16) {
  if (!poleGrid?.size || !(pad > 0)) return [[ax, ay, az, bx, by, bz]];
  const dx = bx - ax, dy = by - ay, dz = bz - az, len = Math.hypot(dx, dz); if (len < 0.05) return [];
  const poles = collectSpanPoles(poleGrid, cellKey, ax, az, bx, bz, pad + 0.05, cellSize);
  if (!poles.length) return [[ax, ay, az, bx, by, bz]];
  const ux = dx / len, uz = dz / len, r = pad + 0.01, r2 = r * r;
  let segs = [[0, len]], clipped = false;
  for (let i = 0; i < poles.length && segs.length; i++) {
    const p = poles[i], px = p.x - ax, pz = p.z - az, proj = px * ux + pz * uz;
    const perp2 = (px - ux * proj) ** 2 + (pz - uz * proj) ** 2;
    if (perp2 >= r2) continue;
    const hc = Math.sqrt(r2 - perp2), c0 = proj - hc, c1 = proj + hc;
    if (c1 <= 0 || c0 >= len) continue;
    clipped = true; segs = subtractInterval(segs, c0, c1);
  }
  if (!clipped) return [[ax, ay, az, bx, by, bz]];
  const out = [];
  for (let i = 0; i < segs.length; i++) {
    const [s0, s1] = segs[i]; if (s1 - s0 < minStub) continue;
    const t0 = s0 / len, t1 = s1 / len;
    out.push([ax + dx * t0, ay + dy * t0, az + dz * t0, ax + dx * t1, ay + dy * t1, az + dz * t1]);
  }
  return out;
}
export function trimFenceSlotFromPoles(s, poleGrid, cellKey, terrain, hAt, embed = 0.14, pad = POLE_FENCE_PAD, minStub = FENCE_MIN_STUB) {
  if (!poleGrid?.size) return s;
  const x0 = s.x0 ?? s.x, z0 = s.z0 ?? s.z, x1 = s.x1 ?? s.x, z1 = s.z1 ?? s.z;
  const spans = clipSegmentFromPoles(x0, s.y, z0, x1, s.y, z1, poleGrid, cellKey, pad, minStub);
  if (!spans.length) return null;
  if (spans.length === 1 && Math.abs(spans[0][0] - x0) < 1e-3 && Math.abs(spans[0][2] - z0) < 1e-3 && Math.abs(spans[0][3] - x1) < 1e-3 && Math.abs(spans[0][5] - z1) < 1e-3) return s;
  let best = spans[0], bestL = Math.hypot(best[3] - best[0], best[5] - best[2]);
  for (let i = 1; i < spans.length; i++) { const l = Math.hypot(spans[i][3] - spans[i][0], spans[i][5] - spans[i][2]); if (l > bestL) { best = spans[i]; bestL = l; } }
  if (bestL < minStub) return null;
  const nx0 = best[0], nz0 = best[2], nx1 = best[3], nz1 = best[5], mx = (nx0 + nx1) * 0.5, mz = (nz0 + nz1) * 0.5;
  if (!terrain || typeof hAt !== 'function') return { ...s, x: mx, z: mz, x0: nx0, z0: nz0, x1: nx1, z1: nz1, step: bestL };
  const ev = evalFenceSlot(nx0, nz0, mx, mz, nx1, nz1, bestL, (nx1 - nx0) / bestL, (nz1 - nz0) / bestL, terrain, hAt, embed);
  return ev ? { ...s, x: mx, y: ev.y, z: mz, x0: nx0, z0: nz0, x1: nx1, z1: nz1, pitch: ev.pitch, step: bestL } : null;
}
export const FENCE_MAX_SLOPE = 0.34, FENCE_MAX_DY = 1.15;
export function evalFenceSlot(x0, z0, sx, sz, x1, z1, step, ux, uz, terrain, hAt, embed = 0.14) {
  const h0 = hAt(terrain, x0, z0), h1 = hAt(terrain, x1, z1), hMid = hAt(terrain, sx, sz), dySpan = h1 - h0, panelLen = Math.max(0.5, step);
  const hq1 = hAt(terrain, x0 + (x1 - x0) * 0.25, z0 + (z1 - z0) * 0.25), hq3 = hAt(terrain, x0 + (x1 - x0) * 0.75, z0 + (z1 - z0) * 0.75);
  const slope = Math.abs(dySpan) / panelLen, avgEnd = 0.5 * (h0 + h1), sag = hMid - avgEnd;
  const dip1 = (h0 + 0.25 * dySpan) - hq1, dipM = avgEnd - hMid, dip3 = (h0 + 0.75 * dySpan) - hq3;
  const maxDip = Math.max(0, dip1, dipM, dip3);
  const halfSlope = Math.max(Math.abs(hMid - h0), Math.abs(h1 - hMid)) / Math.max(0.25, panelLen * 0.5);
  const crossSlope = Math.abs(hAt(terrain, sx - uz, sz + ux) - hAt(terrain, sx + uz, sz - ux)) * 0.5;
  if (slope > FENCE_MAX_SLOPE || Math.abs(dySpan) > FENCE_MAX_DY || halfSlope > 0.42 || Math.abs(sag) > 0.45 || crossSlope > 0.48) return null;
  const seatY = avgEnd - Math.max(embed, maxDip + 0.08);
  return { y: seatY, pitch: Math.atan2(dySpan, panelLen), slope, sag, maxDip, h0, h1, hMid };
}
export function filterSteepFenceIslands(outSlots, spanEntries, steepMask, n) {
  if (!steepMask || n <= 1) { for (const e of spanEntries) outSlots.push(e.slot); return; }
  const kept = new Uint8Array(n); for (const e of spanEntries) kept[e.k] = 1;
  for (const e of spanEntries) {
    const k = e.k, hasAdjKept = (k > 0 && kept[k - 1]) || (k + 1 < n && kept[k + 1]), adjSteep = (k > 0 && steepMask[k - 1]) || (k + 1 < n && steepMask[k + 1]);
    if (!hasAdjKept && adjSteep) continue;
    outSlots.push(e.slot);
  }
}
export const isWideVehiclePrefab = p => /__(suv|pickup|van)__|suv|jeep|ute|pickup|truck|van/i.test(String(p || ''));
function adjacentStallPenalty(stalls, used, st, lotId, isWide) {
  let adjAny = false, adjWide = false;
  for (let j = 0; j < stalls.length; j++) {
    const u = used[j], o = stalls[j];
    if (!u || !o || (lotId != null && o.lotId != null && o.lotId !== lotId) || (o.x - st.x) ** 2 + (o.z - st.z) ** 2 > 14.5) continue;
    adjAny = true; if (u === 2) { adjWide = true; break; }
  }
  return isWide ? (adjWide ? 225 : (adjAny ? 64 : 0)) : (adjWide ? 24 : (adjAny ? 9 : 0));
}
export function pickSpacedStall(stalls, used, x, z, lotId, maxDistSq, isWide = false, adaHash = 0.5, allowAda = true) {
  let bestReg = -1, bestRegScore = Infinity, bestAda = -1, bestAdaScore = Infinity;
  for (let i = 0; i < stalls.length; i++) {
    if (used && used[i]) continue;
    const st = stalls[i]; if (!st || (lotId != null && st.lotId != null && st.lotId !== lotId)) continue;
    const d2 = (st.x - x) ** 2 + (st.z - z) ** 2; if (d2 > maxDistSq) continue;
    const score = d2 + (used ? adjacentStallPenalty(stalls, used, st, lotId, isWide) : 0);
    if (!st.isAda) { if (score < bestRegScore) { bestRegScore = score; bestReg = i; } }
    else if (allowAda && score < bestAdaScore) { bestAdaScore = score; bestAda = i; }
  }
  return bestReg >= 0 ? bestReg : (allowAda && bestAda >= 0 && adaHash < 0.25 ? bestAda : -1);
}

