/* prop-engine.js - Instanced 3D prop placer, FBX mesh loader (via OrchEngine.FBXLoader),
   hover ghost, brush scatter, and 4-mode Auto-Fill (camera, roads, buildings, terrain). */

import { hAt, slopePct, isWaterAt } from './world-loaders.js';

const CATEGORY_COLORS = {
  nature: 0x4ea85c, trees: 0x3e8e4c, foliage: 0x56b064,
  street: 0x94a3b8, urban: 0x8b9bb4, lighting: 0xfacc15,
  vehicles: 0xe06c65, industrial: 0xd99b52, furniture: 0xb88b64,
  props: 0x7aa2f7, bathroom: 0x7dcfff, kitchen: 0xf0a672
};

function hashColor(name, cat) {
  const lc = String(cat || '').toLowerCase();
  for (const [k, hex] of Object.entries(CATEGORY_COLORS)) {
    if (lc.includes(k)) return hex;
  }
  let h = 2166136261;
  const s = String(name || 'prop');
  for (let i = 0; i < s.length; i++) {
    h ^= s.charCodeAt(i);
    h = Math.imul(h, 16777619);
  }
  const palette = [0x60a5fa, 0x4ade80, 0xfbbf24, 0xf472b6, 0xa78bfa, 0x2dd4bf, 0xfb923c];
  return palette[(h >>> 0) % palette.length];
}

function makeFallbackGeo(THREE, sizeM) {
  const sx = Math.max(0.35, Number(sizeM && sizeM[0]) || 1.2);
  const sy = Math.max(0.35, Number(sizeM && sizeM[1]) || 1.6);
  const sz = Math.max(0.35, Number(sizeM && sizeM[2]) || 1.2);
  const geo = new THREE.BoxGeometry(sx, sy, sz);
  geo.translate(0, sy * 0.5, 0);
  return geo;
}

function mergeEngineMeshesToBufferGeo(THREE, obj, targetSizeM) {
  obj.updateMatrixWorld(true);
  const posList = [];
  const normList = [];
  const colList = [];
  let totalVerts = 0;
  let maxVerts = 85000;

  obj.traverse(node => {
    if (!node.isMesh || !node.geometry || totalVerts > maxVerts) return;
    const g = node.geometry;
    const pos = g.attributes && g.attributes.position;
    if (!pos || pos.count === 0) return;

    const norm = g.attributes && g.attributes.normal;
    const idx = g.index;
    const m = node.matrixWorld.elements;
    const mat = Array.isArray(node.material) ? node.material[0] : node.material;
    let cr = 0.76, cg = 0.79, cb = 0.84;
    if (mat && mat.color) {
      cr = Math.min(1, Math.max(0.18, mat.color.r));
      cg = Math.min(1, Math.max(0.18, mat.color.g));
      cb = Math.min(1, Math.max(0.18, mat.color.b));
    }

    const pushVert = vi => {
      const vx = pos.getX(vi), vy = pos.getY(vi), vz = pos.getZ(vi);
      const wx = m[0] * vx + m[4] * vy + m[8] * vz + m[12];
      const wy = m[1] * vx + m[5] * vy + m[9] * vz + m[13];
      const wz = m[2] * vx + m[6] * vy + m[10] * vz + m[14];
      posList.push(wx, wy, wz);
      if (norm) {
        const nx = norm.getX(vi), ny = norm.getY(vi), nz = norm.getZ(vi);
        const wnx = m[0] * nx + m[4] * ny + m[8] * nz;
        const wny = m[1] * nx + m[5] * ny + m[9] * nz;
        const wnz = m[2] * nx + m[6] * ny + m[10] * nz;
        const nl = Math.hypot(wnx, wny, wnz) || 1;
        normList.push(wnx / nl, wny / nl, wnz / nl);
      } else {
        normList.push(0, 1, 0);
      }
      colList.push(cr, cg, cb);
      totalVerts++;
    };

    if (idx) {
      for (let i = 0; i < idx.count && totalVerts <= maxVerts; i++) pushVert(idx.getX(i));
    } else {
      for (let i = 0; i < pos.count && totalVerts <= maxVerts; i++) pushVert(i);
    }
  });

  if (posList.length < 9) return null;
  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.Float32BufferAttribute(posList, 3));
  geo.setAttribute('normal', new THREE.Float32BufferAttribute(normList, 3));
  geo.setAttribute('color', new THREE.Float32BufferAttribute(colList, 3));
  geo.computeBoundingBox();

  const bb = geo.boundingBox;
  const sz = new THREE.Vector3();
  bb.getSize(sz);
  const cx = (bb.min.x + bb.max.x) * 0.5;
  const cz = (bb.min.z + bb.max.z) * 0.5;
  geo.translate(-cx, -bb.min.y, -cz);

  const curMax = Math.max(sz.x, sz.y, sz.z, 1e-4);
  const wantMax = (targetSizeM && targetSizeM.length >= 3)
    ? Math.max(Number(targetSizeM[0]) || 0, Number(targetSizeM[1]) || 0, Number(targetSizeM[2]) || 0)
    : 0;
  if (wantMax > 0.05 && (curMax > wantMax * 4 || curMax < wantMax * 0.25)) {
    const k = wantMax / curMax;
    geo.scale(k, k, k);
  }
  geo.computeBoundingSphere();
  return geo;
}

export function createPropEngine(THREE, worldGroup, onChanged) {
  const propsGroup = new THREE.Group();
  propsGroup.name = 'custom-props';
  worldGroup.add(propsGroup);

  const ghostMat = new THREE.MeshBasicMaterial({
    color: 0x6699ff, wireframe: true, transparent: true, opacity: 0.78
  });
  const ghostMesh = new THREE.Mesh(new THREE.BoxGeometry(1.5, 2, 1.5), ghostMat);
  ghostMesh.visible = false;
  worldGroup.add(ghostMesh);

  const geoCache = new Map(); // propId -> { geo, mat, state: 'proxy'|'loading'|'ready' }
  let items = [];
  const undoStack = [];
  let dirty = false;

  function notify() {
    if (typeof onChanged === 'function') onChanged();
  }

  function snapshotUndo() {
    undoStack.push(items.map(it => ({ ...it })));
    if (undoStack.length > 25) undoStack.shift();
  }

  function ensurePropVisual(propId, assetName, category, sizeM) {
    let entry = geoCache.get(propId);
    if (entry) return entry;

    const fallbackGeo = makeFallbackGeo(THREE, sizeM);
    const mat = new THREE.MeshLambertMaterial({ color: hashColor(assetName, category) });
    entry = { geo: fallbackGeo, mat, state: 'loading', sizeM };
    geoCache.set(propId, entry);

    if (window.OrchEngine && window.OrchEngine.FBXLoader) {
      fetch('/api/props/item/' + encodeURIComponent(propId) + '/fbx')
        .then(r => (r.ok ? r.arrayBuffer() : null))
        .then(buf => {
          if (!buf || buf.byteLength < 64) { entry.state = 'proxy'; return; }
          const loader = new window.OrchEngine.FBXLoader();
          const fbxObj = loader.parse(buf, '/api/props/item/' + encodeURIComponent(propId) + '/');
          const merged = mergeEngineMeshesToBufferGeo(THREE, fbxObj, sizeM);
          if (merged) {
            entry.geo.dispose();
            entry.geo = merged;
            entry.mat.dispose();
            entry.mat = new THREE.MeshLambertMaterial({ vertexColors: true });
            entry.state = 'ready';
            rebuildMeshes();
          } else {
            entry.state = 'proxy';
          }
        })
        .catch(() => { entry.state = 'proxy'; });
    } else {
      entry.state = 'proxy';
    }
    return entry;
  }

  function rebuildMeshes() {
    while (propsGroup.children.length) {
      const ch = propsGroup.children[0];
      propsGroup.remove(ch);
      if (ch.dispose) ch.dispose();
    }
    if (!items.length) return;

    const byProp = new Map();
    for (const it of items) {
      if (!byProp.has(it.propId)) byProp.set(it.propId, []);
      byProp.get(it.propId).push(it);
    }

    const m4 = new THREE.Matrix4();
    const pos = new THREE.Vector3();
    const quat = new THREE.Quaternion();
    const scl = new THREE.Vector3();
    const yUp = new THREE.Vector3(0, 1, 0);

    for (const [propId, list] of byProp) {
      const sample = list[0];
      const vis = ensurePropVisual(propId, sample.assetName, sample.category, sample.sizeM);
      const mesh = new THREE.InstancedMesh(vis.geo, vis.mat, list.length);
      mesh.name = 'prop:' + propId;
      mesh.frustumCulled = false;

      for (let i = 0; i < list.length; i++) {
        const it = list[i];
        pos.set(it.x, it.y, it.z);
        quat.setFromAxisAngle(yUp, (it.yawDeg || 0) * Math.PI / 180);
        const s = it.scale || 1;
        scl.set(s, s, s);
        m4.compose(pos, quat, scl);
        mesh.setMatrixAt(i, m4);
      }
      mesh.instanceMatrix.needsUpdate = true;
      propsGroup.add(mesh);
    }
  }

  function addOne(prop, x, z, opts, worldCtx, skipUndo) {
    if (!prop || !worldCtx || !worldCtx.terrain) return false;
    if (!skipUndo) snapshotUndo();
    const y = hAt(worldCtx.terrain, x, z);
    const yawDeg = opts.randomYaw ? Math.round(Math.random() * 360) : (Number(opts.yawDeg) || 0);
    const scale = Math.max(0.2, Math.min(10, Number(opts.scale) || 1));
    items.push({
      propId: prop.id,
      assetName: prop.assetName || prop.id,
      category: prop.category || '',
      x: Math.round(x * 100) / 100,
      y: Math.round(y * 100) / 100,
      z: Math.round(z * 100) / 100,
      yawDeg,
      scale: Math.round(scale * 100) / 100,
      tris: Number(prop.finalTris || 0),
      sizeM: Array.isArray(prop.sizeM) ? prop.sizeM : null
    });
    dirty = true;
    rebuildMeshes();
    notify();
    return true;
  }

  function removeNear(x, z, radius) {
    const r2 = radius * radius;
    const before = items.length;
    const kept = items.filter(it => ((it.x - x) ** 2 + (it.z - z) ** 2) > r2);
    if (kept.length === before) return 0;
    snapshotUndo();
    items = kept;
    dirty = true;
    rebuildMeshes();
    notify();
    return before - kept.length;
  }

  function removeByPropId(propId) {
    const before = items.length;
    const kept = items.filter(it => it.propId !== propId);
    if (kept.length === before) return 0;
    snapshotUndo();
    items = kept;
    dirty = true;
    rebuildMeshes();
    notify();
    return before - kept.length;
  }

  function pickCandidates(zone, cx, cz, radius, count, worldCtx) {
    const t = worldCtx.terrain;
    const pts = [];
    const r2 = radius * radius;

    if (zone === 'roads' && worldCtx.roadSamples && worldCtx.roadSamples.length >= 4) {
      const rs = worldCtx.roadSamples;
      const nearby = [];
      for (let i = 0; i < rs.length; i += 4) {
        const dx = rs[i] - cx, dz = rs[i + 2] - cz;
        if (dx * dx + dz * dz <= r2) nearby.push(i);
      }
      const pool = nearby.length ? nearby : null;
      const tries = Math.min(count * 8, 4000);
      for (let k = 0; k < tries && pts.length < count * 3; k++) {
        const idx = pool
          ? pool[Math.floor(Math.random() * pool.length)]
          : Math.floor(Math.random() * (rs.length / 4)) * 4;
        const rx = rs[idx], rz = rs[idx + 2], yaw = rs[idx + 3];
        const side = Math.random() < 0.5 ? 1 : -1;
        const offset = 5.5 + Math.random() * 4.0;
        const px = rx + Math.cos(yaw) * offset * side;
        const pz = rz - Math.sin(yaw) * offset * side;
        pts.push({ x: px, z: pz, yawDeg: (yaw * 180 / Math.PI + (side > 0 ? 0 : 180) + 360) % 360 });
      }
      return pts;
    }

    if (zone === 'buildings' && worldCtx.buildingCenters && worldCtx.buildingCenters.length >= 4) {
      const bc = worldCtx.buildingCenters;
      const nearby = [];
      for (let i = 0; i < bc.length; i += 4) {
        const dx = bc[i] - cx, dz = bc[i + 2] - cz;
        if (dx * dx + dz * dz <= r2) nearby.push(i);
      }
      const pool = nearby.length ? nearby : null;
      const tries = Math.min(count * 8, 4000);
      for (let k = 0; k < tries && pts.length < count * 3; k++) {
        const idx = pool
          ? pool[Math.floor(Math.random() * pool.length)]
          : Math.floor(Math.random() * (bc.length / 4)) * 4;
        const bx = bc[idx], bz = bc[idx + 2], br = bc[idx + 3];
        const ang = Math.random() * Math.PI * 2;
        const dist = br + 2.5 + Math.random() * 7.5;
        pts.push({ x: bx + Math.cos(ang) * dist, z: bz + Math.sin(ang) * dist, yawDeg: Math.round(Math.random() * 360) });
      }
      return pts;
    }

    const tries = Math.min(count * 12, 6000);
    for (let k = 0; k < tries && pts.length < count * 4; k++) {
      const a = Math.random() * Math.PI * 2;
      const r = Math.sqrt(Math.random()) * radius;
      const px = cx + Math.cos(a) * r;
      const pz = cz + Math.sin(a) * r;
      if (zone === 'terrain' && slopePct(t, px, pz) > 28) continue;
      pts.push({ x: px, z: pz, yawDeg: Math.round(Math.random() * 360) });
    }
    return pts;
  }

  function autoFill(palette, opts, worldCtx) {
    if (!palette.length || !worldCtx || !worldCtx.terrain) return { added: 0, reason: 'Select at least 1 prop first.' };
    const t = worldCtx.terrain;
    const count = Math.max(1, Math.min(500, Number(opts.count) || 40));
    const radius = Math.max(20, Math.min(1500, Number(opts.radius) || 180));
    const spacing = Math.max(2, Number(opts.spacing) || 10);
    const sp2 = spacing * spacing;
    const minX = t.ox + 10, maxX = t.ox + t.W * t.cell - 10;
    const minZ = t.oz + 10, maxZ = t.oz + t.H * t.cell - 10;

    const candidates = pickCandidates(opts.zone || 'camera', opts.cx, opts.cz, radius, count, worldCtx);
    const placed = [];

    for (const c of candidates) {
      if (placed.length >= count) break;
      if (c.x < minX || c.x > maxX || c.z < minZ || c.z > maxZ) continue;
      if (isWaterAt(t, c.x, c.z)) continue;
      if (slopePct(t, c.x, c.z) > 48) continue;

      let tooClose = false;
      for (let i = 0; i < placed.length; i++) {
        const dx = placed[i].x - c.x, dz = placed[i].z - c.z;
        if (dx * dx + dz * dz < sp2) { tooClose = true; break; }
      }
      if (tooClose) continue;

      const prop = palette[Math.floor(Math.random() * palette.length)];
      const baseScale = Math.max(0.2, Math.min(10, Number(opts.scale) || 1));
      const jitter = opts.scaleJitter ? (0.85 + Math.random() * 0.3) : 1.0;
      const yawDeg = opts.zone === 'roads' && !opts.randomYaw ? c.yawDeg : Math.round(Math.random() * 360);
      const y = hAt(t, c.x, c.z);
      placed.push({
        propId: prop.id,
        assetName: prop.assetName || prop.id,
        category: prop.category || '',
        x: Math.round(c.x * 100) / 100,
        y: Math.round(y * 100) / 100,
        z: Math.round(c.z * 100) / 100,
        yawDeg: Math.round(yawDeg),
        scale: Math.round(baseScale * jitter * 100) / 100,
        tris: Number(prop.finalTris || 0),
        sizeM: Array.isArray(prop.sizeM) ? prop.sizeM : null
      });
    }

    if (!placed.length) return { added: 0, reason: 'No valid terrain spots in radius (check water/slope).' };
    snapshotUndo();
    items = items.concat(placed);
    dirty = true;
    rebuildMeshes();
    notify();
    return { added: placed.length };
  }

  function undo() {
    if (!undoStack.length) return false;
    items = undoStack.pop();
    dirty = true;
    rebuildMeshes();
    notify();
    return true;
  }

  function clear() {
    if (!items.length) return;
    snapshotUndo();
    items = [];
    dirty = true;
    rebuildMeshes();
    notify();
  }

  function loadItems(savedItems) {
    items = Array.isArray(savedItems) ? savedItems.map(it => ({ ...it })) : [];
    undoStack.length = 0;
    dirty = false;
    rebuildMeshes();
    notify();
  }

  function updateGhost(prop, x, y, z, yawDeg, scale, visible) {
    if (!visible || !prop) { ghostMesh.visible = false; return; }
    const vis = ensurePropVisual(prop.id, prop.assetName, prop.category, prop.sizeM);
    if (ghostMesh.geometry !== vis.geo) ghostMesh.geometry = vis.geo;
    ghostMesh.position.set(x, y, z);
    ghostMesh.rotation.set(0, (yawDeg || 0) * Math.PI / 180, 0);
    const s = Math.max(0.2, Number(scale) || 1);
    ghostMesh.scale.set(s, s, s);
    ghostMesh.visible = true;
  }

  function getSummary() {
    const groups = new Map();
    let totalTris = 0;
    for (const it of items) {
      totalTris += Number(it.tris || 0);
      let g = groups.get(it.propId);
      if (!g) {
        g = { propId: it.propId, assetName: it.assetName, count: 0, tris: 0, sampleX: it.x, sampleZ: it.z };
        groups.set(it.propId, g);
      }
      g.count++;
      g.tris += Number(it.tris || 0);
    }
    return {
      totalInstances: items.length,
      totalTris,
      canUndo: undoStack.length > 0,
      dirty,
      groups: Array.from(groups.values()).sort((a, b) => b.count - a.count)
    };
  }

  return {
    propsGroup,
    addOne,
    removeNear,
    removeByPropId,
    autoFill,
    undo,
    clear,
    loadItems,
    updateGhost,
    getSummary,
    getItems: () => items.slice(),
    markClean: () => { dirty = false; notify(); },
    setVisible: v => { propsGroup.visible = Boolean(v); }
  };
}
