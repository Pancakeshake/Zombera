/* residential-tree-scale.js - Residential-zone tree height control (4.5-8.2m proportional
   to adjoining houses) and varied low-crown residential species archetypes (oak, maple,
   birch, cedar) replacing repeated towering bare-trunk eucalypts/palms in suburban yards. */

const TREE_RE = /tree|pine|oak|birch|maple|palm|gum|eucalypt|cedar|spruce|cypress|willow|poplar|ash/i;
const SHRUB_RE = /shrub|bush|hedge|fern|grass|weed|flower/i;
const TALL_BARE_RE = /sm_tree_gum|gum|eucalypt|palm/i;

export const RES_TREE_VARIANTS = ['res_tree__oak', 'res_tree__maple', 'res_tree__birch', 'res_tree__cedar'];
export const RES_TREE_MIN_H = 4.5;
export const RES_TREE_MAX_H = 8.2;
export const RES_ZONE_RADIUS = 30.0;
export const OPEN_ZONE_MAX_H = 13.5;

const MODEL_BASE_H = {
  sm_tree_gum: 13.66,
  sm_tree_palm: 9.38,
  sm_tree_street: 7.02,
  res_tree__oak: 6.20,
  res_tree__maple: 5.80,
  res_tree__birch: 6.40,
  res_tree__cedar: 6.60
};

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
const hash2d = (x, z) => {
  const s = Math.sin(x * 12.9898 + z * 78.233) * 43758.5453;
  return s - Math.floor(s);
};

export function isTreePrefabName(prefab) {
  const p = String(prefab || '').toLowerCase();
  return TREE_RE.test(p) && !SHRUB_RE.test(p);
}

export function getTreeModelBaseHeight(prefab) {
  const p = String(prefab || '').toLowerCase();
  if (MODEL_BASE_H[p]) return MODEL_BASE_H[p];
  if (p.includes('gum') || p.includes('eucalypt')) return 13.66;
  if (p.includes('palm')) return 9.38;
  if (p.includes('street')) return 7.02;
  if (p.includes('pine') || p.includes('conifer') || p.includes('spruce')) return 6.45;
  return 6.0;
}

export function findNearestResidentialHouse(bldgGrid, cellKey, cellSize, x, z, maxDist = RES_ZONE_RADIUS) {
  if (!bldgGrid || !bldgGrid.size) return null;
  const rCells = Math.ceil(maxDist / cellSize) + 1;
  const cx = Math.floor(x / cellSize), cz = Math.floor(z / cellSize);
  let best = null, bestD2 = maxDist * maxDist;
  for (let dz = -rCells; dz <= rCells; dz++) {
    for (let dx = -rCells; dx <= rCells; dx++) {
      const list = bldgGrid.get(cellKey(cx + dx, cz + dz));
      if (!list) continue;
      for (let i = 0; i < list.length; i++) {
        const b = list[i];
        if (!b || !b.isRes) continue;
        const d2 = (b.cx - x) ** 2 + (b.cz - z) ** 2;
        if (d2 < bestD2) { bestD2 = d2; best = { b, dist: Math.sqrt(d2), h: b.h || 5.2 }; }
      }
    }
  }
  return best;
}

export function resolveTreePrefabAndScale(entry, bldgGrid, cellKey, cellSize) {
  const rawP = String(entry?.p || '');
  if (!isTreePrefabName(rawP)) return null;
  const x = entry.x, z = entry.z;
  const h0 = hash2d(x, z), h1 = hash2d(x * 1.73 + 19.1, z * 0.87 - 11.4), h2 = hash2d(x * 0.61 - 7.3, z * 1.41 + 5.9);
  const nearRes = findNearestResidentialHouse(bldgGrid, cellKey, cellSize, x, z, RES_ZONE_RADIUS);
  const rawSy = Number(entry.sy) || 1, rawSx = Number(entry.sx) || rawSy, rawSz = Number(entry.sz) || rawSy;
  if (nearRes) {
    const isTallBare = TALL_BARE_RE.test(rawP);
    let outP = rawP;
    if (isTallBare) {
      // Replace >=90% of towering bare-trunk gum/palm trees in residential yards with low-crown yard species.
      const keepSparseAccent = h0 >= 0.92 && nearRes.dist >= 16.5;
      if (!keepSparseAccent) outP = RES_TREE_VARIANTS[Math.floor(h1 * RES_TREE_VARIANTS.length) % RES_TREE_VARIANTS.length];
    } else if (h0 < 0.42) {
      outP = RES_TREE_VARIANTS[Math.floor(h2 * RES_TREE_VARIANTS.length) % RES_TREE_VARIANTS.length];
    }
    const houseH = clamp(nearRes.h || 5.2, 3.8, 7.2);
    const targetH = clamp(houseH * (0.96 + h2 * 0.34), RES_TREE_MIN_H + 0.15, RES_TREE_MAX_H - 0.15);
    const baseH = getTreeModelBaseHeight(outP);
    const sy = targetH / baseH;
    const crownSpread = 0.90 + h1 * 0.20;
    return { p: outP, sx: sy * crownSpread, sy, sz: sy * (0.90 + h0 * 0.20) };
  }
  // Outside residential zones: cap mega-specimens cleanly at <=13.5m so distant hills stay proportional.
  const baseH = getTreeModelBaseHeight(rawP);
  const worldH = baseH * rawSy;
  if (worldH > OPEN_ZONE_MAX_H) {
    const k = OPEN_ZONE_MAX_H / worldH;
    return { p: rawP, sx: rawSx * k, sy: rawSy * k, sz: rawSz * k };
  }
  return null;
}

function paintPart(THREE, geo, hex) {
  const g = geo.index ? geo.toNonIndexed() : geo.clone();
  if (!g.getAttribute('normal')) g.computeVertexNormals();
  const cnt = g.getAttribute('position').count, col = new THREE.Color(hex), arr = new Float32Array(cnt * 3);
  for (let i = 0; i < cnt; i++) { arr[i * 3] = col.r; arr[i * 3 + 1] = col.g; arr[i * 3 + 2] = col.b; }
  g.setAttribute('color', new THREE.BufferAttribute(arr, 3));
  geo.dispose();
  return g;
}

function mergeParts(THREE, parts) {
  let total = 0, off = 0;
  for (const p of parts) total += p.getAttribute('position').count;
  const pos = new Float32Array(total * 3), norm = new Float32Array(total * 3), col = new Float32Array(total * 3);
  for (const p of parts) {
    const pa = p.getAttribute('position').array;
    pos.set(pa, off); norm.set(p.getAttribute('normal').array, off); col.set(p.getAttribute('color').array, off);
    off += pa.length; p.dispose();
  }
  const out = new THREE.BufferGeometry();
  out.setAttribute('position', new THREE.BufferAttribute(pos, 3));
  out.setAttribute('normal', new THREE.BufferAttribute(norm, 3));
  out.setAttribute('color', new THREE.BufferAttribute(col, 3));
  out.computeBoundingBox(); out.computeBoundingSphere();
  return out;
}

function pushBlobs(THREE, parts, blobs, sy = 0.84) {
  for (const [r, x, y, z, hex] of blobs) {
    const s = new THREE.DodecahedronGeometry(r, 1);
    s.scale(1.06, sy, 1.04);
    s.translate(x, y, z);
    parts.push(paintPart(THREE, s, hex));
  }
}

export function makeResidentialTreeGeo(THREE, prefab) {
  const p = String(prefab || '').toLowerCase();
  if (!p.startsWith('res_tree__')) return null;
  if (p === 'res_tree__cedar') {
    const trunk = new THREE.CylinderGeometry(0.14, 0.26, 2.4, 6); trunk.translate(0, 1.2, 0);
    const parts = [paintPart(THREE, trunk, 0x563f2c)];
    for (const [r, h, y, hex] of [
      [1.82, 2.35, 2.85, 0x2c572f], [1.50, 2.15, 4.05, 0x356638],
      [1.12, 1.85, 5.10, 0x3f7342], [0.70, 1.35, 5.92, 0x487f4a]
    ]) {
      const c = new THREE.ConeGeometry(r, h, 7); c.translate(0, y, 0); parts.push(paintPart(THREE, c, hex));
    }
    return mergeParts(THREE, parts);
  }
  if (p === 'res_tree__birch') {
    const trunk = new THREE.CylinderGeometry(0.12, 0.21, 2.8, 6); trunk.translate(0, 1.4, 0);
    const parts = [paintPart(THREE, trunk, 0xc7c0b2)];
    pushBlobs(THREE, parts, [
      [1.45, 0.0, 3.25, 0.0, 0x57863e], [1.22, 0.85, 3.05, 0.42, 0x679648],
      [1.18, -0.82, 3.35, -0.45, 0x4c7936], [1.26, 0.18, 4.55, -0.22, 0x6f9e4f],
      [1.05, -0.35, 5.45, 0.28, 0x7aa857], [0.95, 0.55, 4.15, 0.72, 0x5f8e44]
    ], 0.90);
    return mergeParts(THREE, parts);
  }
  if (p === 'res_tree__maple') {
    const trunk = new THREE.CylinderGeometry(0.17, 0.29, 2.3, 6); trunk.translate(0, 1.15, 0);
    const parts = [paintPart(THREE, trunk, 0x5b4432)];
    pushBlobs(THREE, parts, [
      [1.72, 0.0, 3.15, 0.0, 0x568036], [1.34, 1.05, 2.85, 0.35, 0x6b8f3c],
      [1.30, -1.02, 2.95, -0.42, 0x4b722f], [1.28, 0.22, 4.35, 0.24, 0x7c9740],
      [1.12, -0.42, 3.95, 0.88, 0x608739], [1.02, 0.15, 4.88, -0.35, 0x879c44]
    ], 0.82);
    return mergeParts(THREE, parts);
  }
  // Default: res_tree__oak (broad low-crown suburban shade oak, crown starts ~30% height).
  const trunk = new THREE.CylinderGeometry(0.19, 0.33, 2.4, 6); trunk.translate(0, 1.2, 0);
  const parts = [paintPart(THREE, trunk, 0x533c29)];
  pushBlobs(THREE, parts, [
    [1.82, 0.0, 3.45, 0.0, 0x39672f], [1.42, 1.12, 3.10, 0.48, 0x457638],
    [1.38, -1.08, 3.18, -0.52, 0x315b29], [1.35, 0.28, 4.65, -0.26, 0x4f8240],
    [1.24, -0.52, 3.55, 0.98, 0x3f6f34], [1.15, 0.68, 4.15, -0.82, 0x497b3c]
  ], 0.82);
  return mergeParts(THREE, parts);
}
