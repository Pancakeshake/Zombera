/* building-kit-matcher.js - Building use -> layout matcher, height-tier selection,
   deterministic neighborhood variety, and GLTF-to-vertex-colored BufferGeometry merger. */

import { mergeGeometries } from 'three/addons/utils/BufferGeometryUtils.js';
import { cleanAndMergeRoofGeometry } from './roof-seam-merger.js';

export const USE_NAMES = [
  'house', 'store', 'warehouse', 'office', 'servo', 'supermarket', 'school', 'pub',
  'church', 'fire station', 'clinic', 'post office', 'pharmacy', 'police', 'substation',
  'hardware', 'town hall', 'library', 'hospital', 'park', 'water tower', 'other'
];

const KIT_BY_USE = {
  house: ['house-*', 'townhouse-*', 'semi-detached-pair'],
  store: ['corner-shop', 'bakery', 'butcher', 'newsagent', 'cafe', 'bottle-shop',
    'clothing-shop', 'gun-store', 'diner', 'takeaway', 'restaurant', 'drive-through-food'],
  warehouse: ['warehouse', 'grain-store', 'cold-store', 'packing-shed', 'recycling-shed',
    'self-storage', 'council-depot', 'factory', 'print-works', 'brewery', 'garage-workshop', 'mechanic'],
  office: ['office', 'office-tower', 'bus-depot-office', 'bank', 'bank-2', 'hotel', 'motel'],
  servo: ['gas-station'],
  supermarket: ['supermarket', 'shopping-mall'],
  school: ['high-school', 'kindergarten'],
  pub: ['pub', 'neighbourhood-bar', 'nightclub'],
  church: ['church'],
  'fire station': ['fire-station'],
  clinic: ['clinic', 'dental-surgery', 'vet-clinic'],
  'post office': ['post-office'],
  pharmacy: ['pharmacy'],
  police: ['police'],
  substation: ['substation-building'],
  hardware: ['hardware-store', 'garden-centre'],
  'town hall': ['town-hall', 'community-hall', 'courthouse'],
  library: ['library'],
  hospital: ['hospital'],
  park: ['garden-shed', 'carport-store', 'house-tiny'],
  'water tower': ['substation-building', 'grain-store', 'water-treatment'],
  other: ['house-cottage', 'corner-shop', 'warehouse']
};

const TALL_RES = ['apartment-tower-24', 'apartment-tower-twenty', 'apartment-tower', 'apartment-stepped', 'apartment-t-block', 'office-tower', 'skyscraper'];
const MID_RES = ['apartment-t-block', 'apartment-stepped', 'apartment-court-seven', 'apartment-l-block', 'apartment-2', 'apartment'];
const TINY_RES = ['garden-shed', 'house-tiny', 'carport-store', 'shed'];
const TALL_OFF = ['skyscraper', 'office-tower', 'apartment-stepped', 'apartment-t-block', 'apartment-tower-24'];
const MID_OFF = ['office-tower', 'apartment-stepped', 'office', 'hotel', 'apartment-court-seven'];

function spatialHash(x, z) {
  let h = (Math.imul(Math.round(x * 2), 374761393) ^ Math.imul(Math.round(z * 2), 668265263)) >>> 0;
  h = Math.imul(h ^ (h >>> 13), 1274126177) >>> 0;
  return (h ^ (h >>> 16)) >>> 0;
}

function expandNames(patterns, byName) {
  const out = [];
  for (const pat of patterns) {
    if (pat.endsWith('*')) {
      const pre = pat.slice(0, -1);
      for (const k of byName.keys()) if (k.startsWith(pre)) out.push(k);
    } else if (byName.has(pat)) {
      out.push(pat);
    }
  }
  return out;
}

export function candidatePoolFor(useName, w, d, h, byName, expandedCache) {
  let key = useName;
  let patterns = KIT_BY_USE[useName];
  if (useName === 'house') {
    if (h >= 40) { key = 'house_tall'; patterns = TALL_RES; }
    else if (h >= 14.5) { key = 'house_mid'; patterns = MID_RES; }
    else if (w * d < 42 && h < 5.5) { key = 'house_tiny'; patterns = TINY_RES; }
  } else if (useName === 'office') {
    if (h >= 50) { key = 'office_tall'; patterns = TALL_OFF; }
    else if (h >= 20) { key = 'office_mid'; patterns = MID_OFF; }
  }
  if (!patterns || !patterns.length) patterns = KIT_BY_USE.other;
  if (!expandedCache.has(key)) {
    let list = expandNames(patterns, byName);
    if (!list.length && useName === 'house') list = expandNames(KIT_BY_USE.house, byName);
    if (!list.length && useName === 'office') list = expandNames(KIT_BY_USE.office, byName);
    if (!list.length) list = expandNames(KIT_BY_USE.other, byName);
    if (!list.length) list = Array.from(byName.keys()).slice(0, 8);
    expandedCache.set(key, list);
  }
  return expandedCache.get(key);
}

function selectFromBand(band, startIdx, avoidNames) {
  if (!avoidNames || avoidNames.size === 0 || band.length <= 1) return band[startIdx].name;
  for (let step = 0; step < band.length; step++) {
    const cand = band[(startIdx + step) % band.length].name;
    if (!avoidNames.has(cand)) return cand;
  }
  if (typeof avoidNames.get === 'function') {
    let bestName = band[startIdx].name;
    let bestDistSq = avoidNames.get(bestName) ?? -1;
    for (let step = 1; step < band.length; step++) {
      const cand = band[(startIdx + step) % band.length].name;
      const dSq = avoidNames.get(cand) ?? -1;
      if (dSq > bestDistSq) { bestDistSq = dSq; bestName = cand; }
    }
    return bestName;
  }
  return band[startIdx].name;
}

// Neighbor-varied subtle linear RGB facade tints:
//   0 = neutral | 1..6 = residential houses | 7..12 = tall commercial/apartment towers.
export const RES_WALL_TINTS = [
  [1.00, 1.00, 1.00], // 0: neutral
  [1.08, 1.01, 0.87], // 1: warm cream / sandstone stucco
  [0.88, 0.93, 1.01], // 2: cool slate-mist siding
  [1.09, 0.92, 0.77], // 3: warm ochre / cedar-tan
  [1.08, 0.97, 0.82], // 4: warm sandstone stucco (pairs with warm terracotta-brown roof)
  [0.90, 0.99, 0.88], // 5: muted coastal sage
  [1.06, 0.90, 0.84], // 6: warm terracotta-blush plaster
  [1.14, 1.07, 0.92], // 7: warm architectural limestone tower
  [0.74, 0.82, 0.94], // 8: cool blue-slate curtainwall tower
  [1.15, 0.87, 0.72], // 9: muted warm brick / terracotta tower
  [1.03, 0.95, 0.85], // 10: architectural warm taupe tower
  [0.68, 0.71, 0.75], // 11: weathered charcoal-stone tower
  [1.10, 1.02, 0.82]  // 12: sandstone travertine tower
];

const TOWER_TINT_BASE = 7;
const TOWER_TINT_COUNT = 6;

export function towerHeightMod(cx, cz, h) {
  if (h < 18) return 1.0;
  const slot = spatialHash(cx * 1.7 + 11.3, cz * 1.3 - 7.9) % 15;
  return 0.86 + (slot / 14) * 0.28;
}

export function pickResidentialTintIndex(cx, cz, useId, h, avoidTints = null) {
  const isTower = h >= 14.5;
  if (!isTower && useId !== 0) return 0;
  const base = isTower ? TOWER_TINT_BASE : 1;
  const count = isTower ? TOWER_TINT_COUNT : (TOWER_TINT_BASE - 1);
  const start = spatialHash(cx + 17.3, cz - 29.1) % count;
  if (!avoidTints || avoidTints.size === 0) return base + start;
  for (let step = 0; step < count; step++) {
    const cand = base + ((start + step) % count);
    if (!avoidTints.has(cand)) return cand;
  }
  return base + start;
}

export function pickLayoutForBuilding(list, byName, cx, cz, w, d, h, avoidNames = null) {
  if (!list.length) return '';
  if (list.length === 1) return list[0];
  const aspect = w / Math.max(d, 0.2);
  const area = Math.max(4, w * d);
  const scored = [];
  let best = Infinity;

  for (let i = 0; i < list.length; i++) {
    const e = byName.get(list[i]);
    if (!e) continue;
    const eAspect = e.width / Math.max(e.depth, 0.2);
    const eArea = Math.max(4, e.width * e.depth);
    const s = Math.abs(Math.log(aspect / eAspect))
      + 0.55 * Math.abs(Math.log(Math.max(2.5, h) / Math.max(2.5, e.height)))
      + 0.22 * Math.abs(Math.log(area / eArea));
    if (s < best) best = s;
    scored.push({ name: e.name, s });
  }
  if (!scored.length) return '';
  scored.sort((a, b) => a.s - b.s);
  let band = scored.filter(it => it.s <= best + 0.38).slice(0, 4);
  if (avoidNames && avoidNames.size > 0 && band.every(it => avoidNames.has(it.name))) {
    band = scored.filter(it => it.s <= best + 0.72).slice(0, 6);
  }
  return selectFromBand(band, spatialHash(cx, cz) % band.length, avoidNames);
}

export function mergeGltfToGeometry(THREE, root) {
  root.updateMatrixWorld(true);
  const parts = [];
  const tmpCol = new THREE.Color();
  root.traverse(mesh => {
    if (!mesh.isMesh || !mesh.geometry) return;
    const mat = Array.isArray(mesh.material) ? mesh.material[0] : mesh.material;
    const matName = String((mat && mat.name) || '').toLowerCase();
    // Closed LOD1 exterior shells never show interior partitions or stairs; stripping them eliminates
    // interior wall-top creases poking through flat roofs and cuts LOD1 vertex count by ~40%.
    if (matName.includes('wall_int') || matName.includes('stair')) return;

    let geo = mesh.geometry.clone();
    const flipWinding = mesh.matrixWorld.determinant() < 0;
    geo.applyMatrix4(mesh.matrixWorld);
    if (geo.index) geo = geo.toNonIndexed();
    let pos = geo.getAttribute('position');
    if (!pos || pos.count === 0) { geo.dispose(); return; }
    if (flipWinding) {
      const pa = pos.array;
      for (let i = 0; i + 2 < pos.count; i += 3) {
        const b = (i + 1) * 3, c = (i + 2) * 3;
        for (let k = 0; k < 3; k++) { const t = pa[b + k]; pa[b + k] = pa[c + k]; pa[c + k] = t; }
      }
      pos.needsUpdate = true;
      geo.computeVertexNormals();
    } else if (!geo.getAttribute('normal')) {
      geo.computeVertexNormals();
    }

    let nrm = geo.getAttribute('normal');
    // Recess interior ceiling slabs (KitSlot_floor above ground) & strip internal roof-panel seam walls
    // + weld roof seams so repeated modular roof tiles render as clean continuous planes without pinpricks.
    const isFloor = matName.includes('floor');
    const isRoof = matName.includes('roof');
    if (isFloor) {
      const pa = pos.array;
      for (let i = 0; i + 2 < pos.count; i += 3) {
        const i0 = i * 3, i1 = (i + 1) * 3, i2 = (i + 2) * 3;
        const avgY = (pa[i0 + 1] + pa[i1 + 1] + pa[i2 + 1]) / 3;
        if (avgY > 0.75) { pa[i0 + 1] -= 0.14; pa[i1 + 1] -= 0.14; pa[i2 + 1] -= 0.14; }
      }
      pos.needsUpdate = true;
    } else if (isRoof) {
      const cleaned = cleanAndMergeRoofGeometry(THREE, pos, nrm);
      pos = cleaned.pos; nrm = cleaned.nrm;
      if (pos.count === 0) { geo.dispose(); return; }
    }

    const mc = mat && mat.color ? mat.color : null;
    tmpCol.setRGB(mc ? mc.r : 0.78, mc ? mc.g : 0.76, mc ? mc.b : 0.72);
    const cols = new Float32Array(pos.count * 3);
    for (let i = 0; i < pos.count; i++) {
      cols[i * 3] = tmpCol.r; cols[i * 3 + 1] = tmpCol.g; cols[i * 3 + 2] = tmpCol.b;
    }
    const p = new THREE.BufferGeometry();
    p.setAttribute('position', pos);
    p.setAttribute('normal', nrm);
    p.setAttribute('color', new THREE.BufferAttribute(cols, 3));
    parts.push(p);
    geo.dispose();
  });
  const merged = parts.length ? mergeGeometries(parts, false) : null;
  for (const p of parts) p.dispose();
  if (merged) {
    merged.computeBoundingBox();
    merged.computeBoundingSphere();
  }
  return merged;
}
