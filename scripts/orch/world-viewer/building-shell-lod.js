/* building-shell-lod.js - Unity-style Shared Building Library Empty-Shell LOD2 Renderer.
   Builds one ultra-lightweight hollow exterior shell BufferGeometry per shared-library
   archetype (real stepped footprints, pitched/hipped/skillion/parapet roofs, window bands,
   zero interior geometry) and instances ALL distant buildings across the entire 12km world
   in ~35 draw calls so buildings NEVER degrade into featureless proxy cubes at any distance. */

import { createBuildingExteriorMaterial } from './building-exterior-mat.js';
import { RES_WALL_TINTS, towerHeightMod } from './building-kit-matcher.js';

function nameStyleIndex(name) {
  let h = 2166136261;
  const s = String(name || '');
  for (let i = 0; i < s.length; i++) h = Math.imul(h ^ s.charCodeAt(i), 16777619);
  return (h >>> 0) % 4;
}

function createShellBuilder() {
  const pos = [], norm = [], col = [];

  function pushTri(ax, ay, az, bx, by, bz, cx, cy, cz, nx, ny, nz, rgb) {
    pos.push(ax, ay, az, bx, by, bz, cx, cy, cz);
    for (let i = 0; i < 3; i++) {
      norm.push(nx, ny, nz);
      col.push(rgb[0], rgb[1], rgb[2]);
    }
  }

  function pushQuad(ax, ay, az, bx, by, bz, cx, cy, cz, dx, dy, dz, nx, ny, nz, rgb) {
    pushTri(ax, ay, az, bx, by, bz, cx, cy, cz, nx, ny, nz, rgb);
    pushTri(ax, ay, az, cx, cy, cz, dx, dy, dz, nx, ny, nz, rgb);
  }

  function pushBox(w, h, d, cx, cy, cz, rgb) {
    if (w <= 0.02 || h <= 0.02 || d <= 0.02) return;
    const x0 = cx - w * 0.5, x1 = cx + w * 0.5;
    const y0 = cy - h * 0.5, y1 = cy + h * 0.5;
    const z0 = cz - d * 0.5, z1 = cz + d * 0.5;
    pushQuad(x0, y0, z1, x1, y0, z1, x1, y1, z1, x0, y1, z1, 0, 0, 1, rgb);
    pushQuad(x1, y0, z0, x0, y0, z0, x0, y1, z0, x1, y1, z0, 0, 0, -1, rgb);
    pushQuad(x1, y0, z1, x1, y0, z0, x1, y1, z0, x1, y1, z1, 1, 0, 0, rgb);
    pushQuad(x0, y0, z0, x0, y0, z1, x0, y1, z1, x0, y1, z0, -1, 0, 0, rgb);
    pushQuad(x0, y1, z1, x1, y1, z1, x1, y1, z0, x0, y1, z0, 0, 1, 0, rgb);
  }

  return { pos, norm, col, pushTri, pushQuad, pushBox };
}

function signedArea2D(ol) {
  let a = 0;
  const n = ol.length >> 1;
  for (let i = 0; i < n; i++) {
    const j = (i + 1) % n;
    a += ol[i * 2] * ol[j * 2 + 1] - ol[j * 2] * ol[i * 2 + 1];
  }
  return a * 0.5;
}

function buildTierShellWalls(b, tier, wallRgb, winRgb, foundationRgb, isBottom, styleIdx = 0) {
  const ol = tier.outline || [];
  const n = ol.length >> 1;
  if (n < 3) return;
  const cw = signedArea2D(ol) < 0;
  const y0 = isBottom ? Math.min(tier.y0, -0.8) : tier.y0;
  const y1 = tier.y1;
  const storeys = Math.max(1, tier.storeys || 1);
  const sh = (y1 - tier.y0) / storeys;
  const isTall = y1 >= 14.0;
  const winLo = isTall ? [0.28, 0.30, 0.35, 0.40][styleIdx & 3] : 0.34;
  const winHi = isTall ? [0.78, 0.74, 0.72, 0.70][styleIdx & 3] : 0.72;

  for (let i = 0; i < n; i++) {
    const j = (i + 1) % n;
    const ax = ol[i * 2], az = ol[i * 2 + 1];
    const bx = ol[j * 2], bz = ol[j * 2 + 1];
    const dx = bx - ax, dz = bz - az;
    const len = Math.hypot(dx, dz);
    if (len < 0.08) continue;
    // Outward normal in XZ (Three.js +Y up)
    let nx = cw ? (-dz / len) : (dz / len);
    let nz = cw ? (dx / len) : (-dx / len);

    // Ensure outward facing matches cross((b-a), (0,1,0))
    if (cw) {
      b.pushQuad(ax, y0, az, bx, y0, bz, bx, y1, bz, ax, y1, az, nx, 0, nz, wallRgb);
    } else {
      b.pushQuad(bx, y0, bz, ax, y0, az, ax, y1, az, bx, y1, bz, nx, 0, nz, wallRgb);
    }

    // Subtle dark plinth skirt at ground contact
    if (isBottom) {
      const py1 = Math.min(y1, tier.y0 + 0.35);
      const ox = nx * 0.015, oz = nz * 0.015;
      if (cw) b.pushQuad(ax + ox, y0, az + oz, bx + ox, y0, bz + oz, bx + ox, py1, bz + oz, ax + ox, py1, az + oz, nx, 0, nz, foundationRgb);
      else b.pushQuad(bx + ox, y0, bz + oz, ax + ox, y0, az + oz, ax + ox, py1, az + oz, bx + ox, py1, bz + oz, nx, 0, nz, foundationRgb);
    }

    // Crisp exterior window bands per storey with archetype-varied aspect & pier bays
    if (len >= 2.2) {
      const pad = Math.min(0.65, len * 0.14) / len;
      const bays = isTall ? (styleIdx === 1 && len >= 7.5 ? 2 : (styleIdx === 2 && len >= 9.5 ? 3 : 1)) : 1;
      const gap = bays > 1 ? Math.min(0.08, 0.72 / len) : 0;
      const span = Math.max(0.1, 1 - pad * 2 - gap * (bays - 1)), bayW = span / bays;
      const ox = nx * 0.03, oz = nz * 0.03;
      const maxBands = Math.min(storeys, 14), step = storeys / maxBands;
      for (let s = 0; s < maxBands; s++) {
        const fy = tier.y0 + s * step * sh, wy0 = fy + sh * winLo, wy1 = fy + sh * winHi;
        if (wy1 >= y1 - 0.1) continue;
        for (let bi = 0; bi < bays; bi++) {
          const t0 = pad + bi * (bayW + gap), t1 = t0 + bayW;
          const wx0 = ax + dx * t0, wz0 = az + dz * t0, wx1 = ax + dx * t1, wz1 = az + dz * t1;
          if (cw) b.pushQuad(wx0 + ox, wy0, wz0 + oz, wx1 + ox, wy0, wz1 + oz, wx1 + ox, wy1, wz1 + oz, wx0 + ox, wy1, wz0 + oz, nx, 0, nz, winRgb);
          else b.pushQuad(wx1 + ox, wy0, wz1 + oz, wx0 + ox, wy0, wz0 + oz, wx0 + ox, wy1, wz0 + oz, wx1 + ox, wy1, wz1 + oz, nx, 0, nz, winRgb);
        }
      }
    }
  }
}

function buildRoofShell(b, roof, roofRgb, wallRgb, styleIdx = 0) {
  const oh = roof.overhang || 0.25;
  const x0 = roof.minX - oh, x1 = roof.maxX + oh;
  const z0 = roof.minZ - oh, z1 = roof.maxZ + oh;
  const rw = Math.max(0.6, x1 - x0), rd = Math.max(0.6, z1 - z0);
  const rcx = (x0 + x1) * 0.5, rcz = (z0 + z1) * 0.5;
  const y0 = roof.eaveY;
  const ph = roof.pitchHeight || 0;
  const sh = String(roof.shape || 'flat').toLowerCase();

  if ((sh === 'gable' || sh === 'hip') && ph > 0.25) {
    const ridgeY = y0 + ph;
    const alongX = rw >= rd;
    if (alongX) {
      const rx0 = sh === 'hip' ? Math.min(rcx, x0 + rd * 0.42) : x0;
      const rx1 = sh === 'hip' ? Math.max(rcx, x1 - rd * 0.42) : x1;
      const ny = (rd * 0.5) / Math.hypot(rd * 0.5, ph);
      const nz = ph / Math.hypot(rd * 0.5, ph);
      b.pushQuad(x0, y0, z1, x1, y0, z1, rx1, ridgeY, rcz, rx0, ridgeY, rcz, 0, ny, nz, roofRgb);
      b.pushQuad(x1, y0, z0, x0, y0, z0, rx0, ridgeY, rcz, rx1, ridgeY, rcz, 0, ny, -nz, roofRgb);
      if (sh === 'hip') {
        b.pushTri(x0, y0, z0, x0, y0, z1, rx0, ridgeY, rcz, -0.7, 0.7, 0, roofRgb);
        b.pushTri(x1, y0, z1, x1, y0, z0, rx1, ridgeY, rcz, 0.7, 0.7, 0, roofRgb);
      } else {
        b.pushTri(x0, y0, z0, x0, y0, z1, x0, ridgeY, rcz, -1, 0, 0, wallRgb);
        b.pushTri(x1, y0, z1, x1, y0, z0, x1, ridgeY, rcz, 1, 0, 0, wallRgb);
      }
    } else {
      const rz0 = sh === 'hip' ? Math.min(rcz, z0 + rw * 0.42) : z0;
      const rz1 = sh === 'hip' ? Math.max(rcz, z1 - rw * 0.42) : z1;
      const ny = (rw * 0.5) / Math.hypot(rw * 0.5, ph);
      const nx = ph / Math.hypot(rw * 0.5, ph);
      b.pushQuad(x1, y0, z0, x1, y0, z1, rcx, ridgeY, rz1, rcx, ridgeY, rz0, nx, ny, 0, roofRgb);
      b.pushQuad(x0, y0, z1, x0, y0, z0, rcx, ridgeY, rz0, rcx, ridgeY, rz1, -nx, ny, 0, roofRgb);
      if (sh === 'hip') {
        b.pushTri(x0, y0, z0, x1, y0, z0, rcx, ridgeY, rz0, 0, 0.7, -0.7, roofRgb);
        b.pushTri(x1, y0, z1, x0, y0, z1, rcx, ridgeY, rz1, 0, 0.7, 0.7, roofRgb);
      } else {
        b.pushTri(x0, y0, z0, x1, y0, z0, rcx, ridgeY, z0, 0, 0, -1, wallRgb);
        b.pushTri(x1, y0, z1, x0, y0, z1, rcx, ridgeY, z1, 0, 0, 1, wallRgb);
      }
    }
    return;
  }

  if (sh === 'skillion' && ph > 0.2) {
    const hiY = y0 + Math.min(ph, 2.2);
    b.pushQuad(x0, y0, z1, x1, y0, z1, x1, hiY, z0, x0, hiY, z0, 0, 0.96, 0.28, roofRgb);
    b.pushTri(x0, y0, z0, x0, y0, z1, x0, hiY, z0, -1, 0, 0, wallRgb);
    b.pushTri(x1, y0, z1, x1, y0, z0, x1, hiY, z0, 1, 0, 0, wallRgb);
    b.pushQuad(x1, y0, z0, x0, y0, z0, x0, hiY, z0, x1, hiY, z0, 0, 0, -1, wallRgb);
    return;
  }

  // Flat roof slab inset inside crisp non-overlapping parapet rim + distinct rooftop crown on tall towers
  const pw = 0.22, parH = y0 >= 18 && (styleIdx & 1) ? 0.72 : 0.44;
  b.pushBox(Math.max(0.4, rw - pw * 1.6), 0.22, Math.max(0.4, rd - pw * 1.6), rcx, y0 + 0.13, rcz, roofRgb);
  b.pushBox(rw + 0.04, parH, pw, rcx, y0 + parH * 0.5 + 0.02, z0 + pw * 0.5, wallRgb);
  b.pushBox(rw + 0.04, parH, pw, rcx, y0 + parH * 0.5 + 0.02, z1 - pw * 0.5, wallRgb);
  b.pushBox(pw, parH, Math.max(0.2, rd - pw * 2.02), x0 + pw * 0.5, y0 + parH * 0.5 + 0.02, rcz, wallRgb);
  b.pushBox(pw, parH, Math.max(0.2, rd - pw * 2.02), x1 - pw * 0.5, y0 + parH * 0.5 + 0.02, rcz, wallRgb);
  if (y0 >= 18 && rw >= 6 && rd >= 6) {
    const crownRgb = [roofRgb[0] * 1.15, roofRgb[1] * 1.15, roofRgb[2] * 1.15];
    if (styleIdx === 0) b.pushBox(rw * 0.44, 2.5, rd * 0.44, rcx, y0 + 1.45, rcz, wallRgb);
    else if (styleIdx === 1) b.pushBox(rw * 0.36, 3.2, rd * 0.38, rcx + rw * 0.14, y0 + 1.80, rcz - rd * 0.10, crownRgb);
    else if (styleIdx === 2) {
      b.pushBox(rw * 0.28, 1.9, rd * 0.30, rcx - rw * 0.20, y0 + 1.15, rcz, crownRgb);
      b.pushBox(rw * 0.28, 1.9, rd * 0.30, rcx + rw * 0.20, y0 + 1.15, rcz, crownRgb);
    } else {
      b.pushBox(rw * 0.70, 1.9, rd * 0.70, rcx, y0 + 1.15, rcz, wallRgb);
      b.pushBox(rw * 0.36, 1.4, rd * 0.36, rcx, y0 + 2.80, rcz, crownRgb);
    }
  }
}

export function buildEmptyShellGeometry(THREE, shellDto) {
  const b = createShellBuilder();
  const styleIdx = nameStyleIndex(shellDto.name);
  const wallRgb = shellDto.wallRgb || [0.78, 0.74, 0.66];
  const roofRgb = shellDto.roofRgb || [0.36, 0.33, 0.30];
  const winRgb = shellDto.windowRgb || [0.24, 0.36, 0.46];
  const foundRgb = [0.30, 0.32, 0.36];
  const tiers = shellDto.tiers || [];

  for (let i = 0; i < tiers.length; i++) {
    buildTierShellWalls(b, tiers[i], wallRgb, winRgb, foundRgb, i === 0, styleIdx);
  }
  for (const r of (shellDto.roofs || [])) {
    buildRoofShell(b, r, roofRgb, wallRgb, styleIdx);
  }
  if (!b.pos.length) return null;

  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.Float32BufferAttribute(b.pos, 3));
  geo.setAttribute('normal', new THREE.Float32BufferAttribute(b.norm, 3));
  geo.setAttribute('color', new THREE.Float32BufferAttribute(b.col, 3));
  geo.computeBoundingBox();
  geo.computeBoundingSphere();
  return geo;
}

export function createBuildingShellLodLayer(THREE, worldGroup) {
  const shellGroup = new THREE.Group();
  shellGroup.name = 'shared-library-lod2-shells';
  worldGroup.add(shellGroup);

  const extMat = createBuildingExteriorMaterial(THREE, { doubleSide: true, name: 'lod2-shell-ext' });
  const mat = extMat.material;
  const ZERO_M4 = new Float32Array(16);
  ZERO_M4[15] = 1;
  const Y_UP = new THREE.Vector3(0, 1, 0);

  const shellGeoByName = new Map();
  const shellMetaByName = new Map();
  let catalogPromise = null;
  let buckets = new Map(); // name -> { mesh, ids, baseMatrices, tris }
  let buildingSlot = null; // bi -> { bucket, slotIdx }
  let hiddenFlags = null;
  let totalBuildings = 0;
  let visibleShells = 0;
  let totalShellTris = 0;

  function ensureShellCatalog() {
    if (catalogPromise) return catalogPromise;
    catalogPromise = fetch('/api/world/building-kit/shells')
      .then(r => (r.ok ? r.json() : null))
      .then(j => {
        if (!j || !j.ok || !Array.isArray(j.shells)) return 0;
        for (const s of j.shells) {
          if (!s || !s.name) continue;
          shellMetaByName.set(s.name, s);
          const geo = buildEmptyShellGeometry(THREE, s);
          if (geo) shellGeoByName.set(s.name, geo);
        }
        return shellGeoByName.size;
      })
      .catch(() => 0);
    return catalogPromise;
  }

  function clearInstances() {
    for (const b of buckets.values()) {
      shellGroup.remove(b.mesh);
      b.mesh.dispose();
    }
    buckets.clear();
    buildingSlot = null;
    hiddenFlags = null;
    totalBuildings = 0;
    visibleShells = 0;
    totalShellTris = 0;
  }

  async function attachAll(rawData, stride, bCount, assignedName, assignedTint = null) {
    clearInstances();
    if (!rawData || !bCount || !assignedName) return false;
    const loaded = await ensureShellCatalog();
    if (loaded === 0) return false;

    const fallbackName = shellGeoByName.has('house-cottage') ? 'house-cottage' : shellGeoByName.keys().next().value;
    const grouped = new Map();
    for (let i = 0; i < bCount; i++) {
      const nm = (assignedName[i] && shellGeoByName.has(assignedName[i])) ? assignedName[i] : fallbackName;
      let arr = grouped.get(nm);
      if (!arr) { arr = []; grouped.set(nm, arr); }
      arr.push(i);
    }

    buildingSlot = new Array(bCount);
    hiddenFlags = new Uint8Array(bCount);
    totalBuildings = bCount;
    const m4 = new THREE.Matrix4(), pos = new THREE.Vector3(), quat = new THREE.Quaternion(), scl = new THREE.Vector3(), tmpCol = new THREE.Color();

    for (const [nm, ids] of grouped) {
      const geo = shellGeoByName.get(nm);
      const meta = shellMetaByName.get(nm);
      if (!geo || !meta || !ids.length) continue;
      const mesh = new THREE.InstancedMesh(geo, mat, ids.length);
      mesh.name = 'lod2-shell-' + nm;
      mesh.frustumCulled = false;
      mesh.receiveShadow = true;
      mesh.castShadow = false;
      const arr = mesh.instanceMatrix.array;

      for (let k = 0; k < ids.length; k++) {
        const bi = ids[k], o = bi * stride;
        const w = rawData[o + 3], d = rawData[o + 4], rawH = rawData[o + 5];
        const h = rawH * towerHeightMod(rawData[o], rawData[o + 2], rawH);
        const sx = w / Math.max(1, meta.width), sz = d / Math.max(1, meta.depth);
        const avg = (sx + sz) * 0.5;
        const sy = Math.min(Math.max(h / Math.max(2.5, meta.height), avg * 0.65), avg * 1.45);
        pos.set(rawData[o], rawData[o + 1], rawData[o + 2]);
        quat.setFromAxisAngle(Y_UP, rawData[o + 6] + Math.PI);
        scl.set(sx, sy, sz);
        m4.compose(pos, quat, scl);
        m4.toArray(arr, k * 16);
        if (typeof mesh.setColorAt === 'function') {
          const tc = RES_WALL_TINTS[assignedTint ? assignedTint[bi] : 0] || RES_WALL_TINTS[0];
          mesh.setColorAt(k, tmpCol.setRGB(tc[0], tc[1], tc[2]));
        }
      }
      mesh.instanceMatrix.needsUpdate = true;
      if (mesh.instanceColor) mesh.instanceColor.needsUpdate = true;
      const tris = Math.floor(geo.getAttribute('position').count / 3);
      const rec = { name: nm, mesh, ids: Int32Array.from(ids), baseMatrices: arr.slice(), tris, dirty: false };
      mesh.userData.shellLayout = { name: nm, ids: rec.ids };
      for (let k = 0; k < ids.length; k++) buildingSlot[ids[k]] = { bucket: rec, slot: k };
      shellGroup.add(mesh);
      buckets.set(nm, rec);
      totalShellTris += tris * ids.length;
    }
    visibleShells = bCount;
    return buckets.size > 0;
  }

  function syncExcluded(wantHiddenFlags) {
    if (!buildingSlot || !hiddenFlags) return;
    let visCount = 0;
    for (let i = 0; i < totalBuildings; i++) {
      const want = wantHiddenFlags && wantHiddenFlags[i] ? 1 : 0;
      if (!want) visCount++;
      if (want === hiddenFlags[i]) continue;
      const sl = buildingSlot[i];
      if (!sl) continue;
      const dst = sl.bucket.mesh.instanceMatrix.array;
      const off = sl.slot * 16;
      if (want) { for (let k = 0; k < 16; k++) dst[off + k] = ZERO_M4[k]; }
      else { for (let k = 0; k < 16; k++) dst[off + k] = sl.bucket.baseMatrices[off + k]; }
      sl.bucket.dirty = true;
      hiddenFlags[i] = want;
    }
    for (const b of buckets.values()) {
      if (b.dirty) { b.mesh.instanceMatrix.needsUpdate = true; b.dirty = false; }
    }
    visibleShells = visCount;
  }

  function pickAt(raycaster) {
    if (!shellGroup.visible || !buckets.size) return null;
    const meshes = [];
    for (const b of buckets.values()) meshes.push(b.mesh);
    const hits = raycaster.intersectObjects(meshes, false);
    if (!hits.length) return null;
    const h = hits[0], meta = h.object.userData && h.object.userData.shellLayout;
    if (!meta || h.instanceId === undefined) return null;
    return { buildingIdx: meta.ids[h.instanceId], name: meta.name, point: h.point };
  }

  return {
    shellGroup,
    attachAll,
    syncExcluded,
    pickAt,
    disposeSeed: clearInstances,
    setVisible: v => { shellGroup.visible = Boolean(v); },
    setNightFactor: n => extMat.setNightFactor(n),
    hasShells: () => buckets.size > 0,
    getStats: () => ({ visibleShells, totalBuildings, shellArchetypes: buckets.size, shellTris: totalShellTris })
  };
}
