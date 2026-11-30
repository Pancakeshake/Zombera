/* sim-assets.js - Multi-LOD visual assets for World 3D Viewer simulation:
   - Far/mid placeholder InstancedMeshes for cars & pedestrians (1 draw call each)
   - Close-range real Zombera vehicle LOD2 FBX meshes (with instant detailed procedural fallback)
   - Close-range real Zombera UMA human body mesh (UMA_Human_Male_Body.glb)
   - Ground LOD distance rings + focus beacon for visual distance testing. */

import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';

export const OUTFIT_COLORS = [
  0x5b8def, 0xd97757, 0x52b788, 0xc084fc, 0xe9c46a, 0xec6b86,
  0x4ea8de, 0x95d5b2, 0xf4a261, 0x90a4ae, 0x818cf8, 0xe07a5f
];

const VEHICLE_SPECS = {
  sedan:      { len: 4.5, wid: 1.85, h: 1.48, color: 0x445d78 },
  white_ute:  { len: 4.9, wid: 1.95, h: 1.78, color: 0xdce2e8 },
  black_jeep: { len: 4.5, wid: 1.98, h: 1.88, color: 0x333c48 },
  white_jeep: { len: 4.5, wid: 1.98, h: 1.88, color: 0xe2e7ed },
  police:     { len: 4.7, wid: 1.92, h: 1.56, color: 0x263850 },
  harley:     { len: 2.3, wid: 0.85, h: 1.22, color: 0x7a2832 }
};

const DYNAMIC_SPECS = new Map();
const CATEGORY_COLORS = {
  car: 0x3c5875, sedan: 0x9aa5b2, sportcar: 0x7a2832, jeep: 0x364f3d,
  microbus: 0xcbd3dc, specialcar: 0x2a3f5a, truck: 0x4b5563,
  mil_car: 0x6b7c59, mil_truck: 0x556b45, mil_armored: 0x4b5c43,
  mil_firesupport: 0x44533c, mil_tank: 0x3f4d36
};

export function vehicleSpec(kind) {
  const k = String(kind || 'svp_car1').toLowerCase();
  if (DYNAMIC_SPECS.has(k)) return DYNAMIC_SPECS.get(k);
  if (VEHICLE_SPECS[k]) return VEHICLE_SPECS[k];
  if (k.startsWith('mil_tank')) return { len: 6.4, wid: 2.9, h: 2.5, color: 0x3f4d36 };
  if (k.startsWith('mil_')) return { len: 5.4, wid: 2.35, h: 2.35, color: 0x556b45 };
  if (k.startsWith('svp_truck')) return { len: 5.6, wid: 2.35, h: 2.65, color: 0x4b5563 };
  if (k.startsWith('svp_microbus')) return { len: 4.85, wid: 2.05, h: 2.15, color: 0xcbd3dc };
  if (k.startsWith('svp_specialcar')) return { len: 4.75, wid: 2.0, h: 1.75, color: 0x2a3f5a };
  if (k.startsWith('svp_sportcar')) return { len: 4.35, wid: 1.95, h: 1.25, color: 0x7a2832 };
  if (k.startsWith('svp_jeep')) return { len: 4.3, wid: 2.0, h: 1.75, color: 0x364f3d };
  return VEHICLE_SPECS.sedan;
}

const LEGACY_GLB_ALIAS = { sedan: 'svp_sedan1', white_ute: 'svp_truck1', pickup: 'svp_jeep4', truck: 'svp_truck1', van: 'svp_microbus1', black_jeep: 'svp_jeep1', white_jeep: 'svp_jeep2', police: 'svp_specialcar1' };
function normalizeVehicleClone(THREE, clone) {
  clone.updateMatrixWorld(true);
  const box = new THREE.Box3().setFromObject(clone), sz = box.getSize(new THREE.Vector3());
  if (sz.x > sz.z * 1.02) { clone.rotation.y += Math.PI * 0.5; clone.updateMatrixWorld(true); box.setFromObject(clone); }
  const ctr = box.getCenter(new THREE.Vector3());
  clone.position.set(clone.position.x - ctr.x, clone.position.y - box.min.y, clone.position.z - ctr.z);
  clone.traverse(n => { if (n.isMesh) { n.castShadow = true; n.receiveShadow = true; } });
  return clone;
}
export function createSimAssetBank(THREE) {
  const gltfLoader = new GLTFLoader();
  const texLoader = new THREE.TextureLoader();

  let umaGeo = null;
  let umaState = 'idle';
  const umaListeners = [];
  const vehicleCache = new Map();

  // Populate exact dimensions for all 56 Stylized + Military GLBs from catalog.json
  fetch('/api/game-sim/vehicles/catalog.json')
    .then(r => (r.ok ? r.json() : null))
    .then(j => {
      for (const v of (j && j.vehicles) || []) {
        DYNAMIC_SPECS.set(String(v.id).toLowerCase(), {
          len: Number(v.length || 4.5),
          wid: Number(v.width || 1.9),
          h: Number(v.height || 1.6),
          color: CATEGORY_COLORS[v.category] || 0x94a3b8
        });
      }
    })
    .catch(() => {});

  function loadUmaBody(onReady) {
    if (umaGeo) { if (onReady) onReady(umaGeo); return; }
    if (onReady) umaListeners.push(onReady);
    if (umaState === 'loading') return;
    umaState = 'loading';
    gltfLoader.load('/api/buildings/uma-civilian/male', gltf => {
      const merged = extractNormalizedGeometry(THREE, gltf.scene, 1.74, true);
      if (merged) {
        umaGeo = merged;
        umaState = 'ready';
        while (umaListeners.length) {
          const fn = umaListeners.shift();
          try { fn(umaGeo); } catch { }
        }
      } else {
        umaState = 'fallback';
      }
    }, undefined, () => { umaState = 'fallback'; });
  }

  function requestVehicleMesh(kind, onReady) {
    const raw = String(kind || 'svp_car1').toLowerCase(), k = LEGACY_GLB_ALIAS[raw] || raw;
    const existing = vehicleCache.get(k);
    if (existing && existing.state === 'ready') { if (onReady) onReady(existing); return; }
    if (existing && existing.state === 'loading') { if (onReady) existing.waiters.push(onReady); return; }
    const rec = { state: 'loading', scene: null, geo: null, map: null, waiters: onReady ? [onReady] : [] };
    vehicleCache.set(k, rec);
    if (k.startsWith('svp_') || k.startsWith('mil_')) {
      gltfLoader.load('/api/game-sim/vehicles/' + encodeURIComponent(k) + '.glb', gltf => {
        rec.scene = gltf.scene; rec.state = 'ready';
        while (rec.waiters.length) { try { rec.waiters.shift()(rec); } catch { } }
      }, undefined, () => { rec.state = 'fallback'; });
      return;
    }

    if (!window.OrchEngine || !window.OrchEngine.FBXLoader) { rec.state = 'fallback'; return; }

    fetch('/api/world/sim/vehicle/' + encodeURIComponent(k) + '/fbx')
      .then(r => (r.ok ? r.arrayBuffer() : null))
      .then(buf => {
        if (!buf) { rec.state = 'fallback'; return; }
        const loader = new window.OrchEngine.FBXLoader();
        const fbxObj = loader.parse(buf, '/api/world/sim/vehicle/' + encodeURIComponent(k) + '/');
        const spec = vehicleSpec(k);
        const geo = normalizeFbxToVehicleGeo(THREE, fbxObj, spec);
        if (!geo) { rec.state = 'fallback'; return; }
        rec.geo = geo;
        rec.map = texLoader.load('/api/world/sim/vehicle/' + encodeURIComponent(k) + '/texture');
        rec.map.colorSpace = THREE.SRGBColorSpace;
        rec.state = 'ready';
        while (rec.waiters.length) {
          const fn = rec.waiters.shift();
          try { fn(rec); } catch { }
        }
      })
      .catch(() => { rec.state = 'fallback'; });
  }

  function createDetailedVehicleGroup(kind) {
    const spec = vehicleSpec(kind);
    const root = new THREE.Group();
    const modelHost = new THREE.Group();
    root.add(modelHost);

    // Instant detailed procedural vehicle (swaps cleanly to real Stylized/Military GLB as soon as loaded)
    const proc = buildProceduralCar(THREE, kind, spec);
    modelHost.add(proc.group);

    // Subtle brake-light bar tucked flush inside rear fascia
    const brakeMat = new THREE.MeshBasicMaterial({ color: 0xcc2222, transparent: true, opacity: 0.14 });
    const brakeBar = new THREE.Mesh(new THREE.BoxGeometry(spec.wid * 0.62, 0.08, 0.04), brakeMat);
    brakeBar.position.set(0, Math.min(0.68, spec.h * 0.42), -spec.len * 0.485);
    root.add(brakeBar);

    let meshAttached = false;
    requestVehicleMesh(kind, rec => {
      if (meshAttached) return;
      if (rec.scene) {
        meshAttached = true;
        while (modelHost.children.length) modelHost.remove(modelHost.children[0]);
        modelHost.add(normalizeVehicleClone(THREE, rec.scene.clone(true)));
        return;
      }
      if (!rec.geo) return;
      meshAttached = true;
      while (modelHost.children.length) modelHost.remove(modelHost.children[0]);
      modelHost.add(new THREE.Mesh(rec.geo, new THREE.MeshLambertMaterial({ color: rec.map ? 0xffffff : spec.color, map: rec.map || null })));
    });

    return { root, brakeMat, isRealFbx: () => meshAttached };
  }

  function createRealHumanGroup(bodyIdx, showLabel) {
    const color = OUTFIT_COLORS[Math.abs(bodyIdx || 0) % OUTFIT_COLORS.length];
    const root = new THREE.Group();
    const bodyPivot = new THREE.Group();
    root.add(bodyPivot);

    const mat = new THREE.MeshLambertMaterial({ color });
    let mesh = buildFallbackHuman(THREE, mat);
    bodyPivot.add(mesh);

    const applyUma = geo => {
      while (bodyPivot.children.length) bodyPivot.remove(bodyPivot.children[0]);
      const m = new THREE.Mesh(geo, mat);
      bodyPivot.add(m);
    };
    if (umaGeo) applyUma(umaGeo);
    else loadUmaBody(applyUma);

    let labelObj = null;
    if (showLabel) {
      labelObj = makeTextSprite(THREE);
      labelObj.sprite.position.y = 2.15;
      root.add(labelObj.sprite);
    }

    return { root, bodyPivot, mat, labelObj };
  }

  function createProxyPools(maxCars, maxPeds) {
    // Recognizable merged low-poly multi-part vehicle silhouette for distant LOD (1 draw call)
    const carGeo = buildProxyVehicleGeometry(THREE);
    const carMat = new THREE.MeshLambertMaterial({ color: 0xffffff, vertexColors: true });
    const carProxy = new THREE.InstancedMesh(carGeo, carMat, maxCars);
    carProxy.name = 'sim-cars-proxy';
    carProxy.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
    carProxy.frustumCulled = false;
    carProxy.count = 0;

    // Clean vertical capsule/cylinder placeholder for high-view pedestrians (1 draw call)
    const pedGeo = new THREE.CylinderGeometry(0.32, 0.28, 1.72, 6);
    pedGeo.translate(0, 0.86, 0);
    const pedMat = new THREE.MeshLambertMaterial({ color: 0xffffff });
    const pedProxy = new THREE.InstancedMesh(pedGeo, pedMat, maxPeds);
    pedProxy.name = 'sim-peds-proxy';
    pedProxy.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
    pedProxy.frustumCulled = false;
    pedProxy.count = 0;

    return { carProxy, pedProxy };
  }

  function createLodRings() {
    const grp = new THREE.Group();
    grp.name = 'sim-lod-rings';
    const pedRing = makeRingLine(THREE, 1, 0x3ddc84, 0.75);
    const carRing = makeRingLine(THREE, 1, 0x6699ff, 0.7);
    const simRing = makeRingLine(THREE, 1, 0xf0b238, 0.45);
    const pin = new THREE.Mesh(
      new THREE.ConeGeometry(2.4, 7.5, 6),
      new THREE.MeshBasicMaterial({ color: 0xc084fc })
    );
    pin.rotation.x = Math.PI;
    pin.position.y = 5.5;
    pin.visible = false;
    grp.add(pedRing, carRing, simRing, pin);
    return {
      group: grp,
      update(fx, fy, fz, pedDist, carDist, outerDist, pinned) {
        grp.position.set(fx, fy + 0.65, fz);
        pedRing.scale.set(pedDist, 1, pedDist);
        carRing.scale.set(carDist, 1, carDist);
        simRing.scale.set(outerDist, 1, outerDist);
        pin.visible = Boolean(pinned);
      }
    };
  }

  return {
    loadUmaBody, requestVehicleMesh, createDetailedVehicleGroup,
    createRealHumanGroup, createProxyPools, createLodRings,
    isUmaReady: () => Boolean(umaGeo)
  };
}

export function makeTextSprite(THREE) {
  const canvas = document.createElement('canvas');
  canvas.width = 320;
  canvas.height = 68;
  const ctx = canvas.getContext('2d');
  const tex = new THREE.CanvasTexture(canvas);
  tex.colorSpace = THREE.SRGBColorSpace;
  const mat = new THREE.SpriteMaterial({ map: tex, transparent: true, depthTest: false });
  const sprite = new THREE.Sprite(mat);
  sprite.scale.set(3.8, 0.82, 1);
  sprite.renderOrder = 10;
  let lastKey = '';

  function draw(line1, line2, accent) {
    const key = line1 + '|' + line2 + '|' + accent;
    if (key === lastKey) return;
    lastKey = key;
    ctx.clearRect(0, 0, canvas.width, canvas.height);
    ctx.fillStyle = 'rgba(13, 17, 24, 0.86)';
    ctx.strokeStyle = accent || '#6699ff';
    ctx.lineWidth = 3;
    ctx.beginPath();
    ctx.roundRect(6, 6, canvas.width - 12, canvas.height - 12, 12);
    ctx.fill();
    ctx.stroke();
    ctx.fillStyle = '#f1f5f9';
    ctx.font = 'bold 20px Segoe UI, sans-serif';
    ctx.textAlign = 'center';
    ctx.fillText(String(line1 || '').slice(0, 26), canvas.width / 2, 30);
    ctx.fillStyle = accent || '#93c5fd';
    ctx.font = '600 17px Segoe UI, sans-serif';
    ctx.fillText(String(line2 || '').slice(0, 30), canvas.width / 2, 53);
    tex.needsUpdate = true;
  }

  return { sprite, draw, dispose() { tex.dispose(); mat.dispose(); } };
}

function makeRingLine(THREE, radius, color, opacity) {
  const segs = 72;
  const pts = [];
  for (let i = 0; i <= segs; i++) {
    const a = (i / segs) * Math.PI * 2;
    pts.push(Math.cos(a) * radius, 0, Math.sin(a) * radius);
  }
  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.Float32BufferAttribute(pts, 3));
  return new THREE.Line(geo, new THREE.LineBasicMaterial({ color, transparent: true, opacity }));
}

function pushColoredPart(parts, geo, r, g, b) {
  const nonIdx = geo.index ? geo.toNonIndexed() : geo.clone();
  if (!nonIdx.getAttribute('normal')) nonIdx.computeVertexNormals();
  const cnt = nonIdx.getAttribute('position').count, col = new Float32Array(cnt * 3);
  for (let i = 0; i < cnt; i++) { col[i * 3] = r; col[i * 3 + 1] = g; col[i * 3 + 2] = b; }
  nonIdx.setAttribute('color', new geo.attributes.position.constructor(col, 3));
  geo.dispose();
  parts.push(nonIdx);
}

function buildProxyVehicleGeometry(THREE) {
  const parts = [];
  const addBox = (w, h, d, x, y, z, r, g, b) => { const bx = new THREE.BoxGeometry(w, h, d); bx.translate(x, y, z); pushColoredPart(parts, bx, r, g, b); };
  // Unit [-0.5..0.5] vehicle (+Z forward): lower chassis + tapered dark-glass cabin + roof cap + bumpers + lights + 4 wheels
  addBox(0.96, 0.40, 0.98, 0, -0.14, 0, 1.0, 1.0, 1.0);
  addBox(0.84, 0.24, 0.54, 0, 0.18, -0.05, 0.18, 0.24, 0.32);
  addBox(0.76, 0.18, 0.44, 0, 0.36, -0.06, 0.18, 0.24, 0.32);
  addBox(0.74, 0.08, 0.42, 0, 0.46, -0.06, 0.96, 0.96, 0.96);
  addBox(0.98, 0.14, 0.06, 0, -0.26, 0.49, 0.20, 0.22, 0.26);
  addBox(0.98, 0.14, 0.06, 0, -0.26, -0.49, 0.20, 0.22, 0.26);
  for (const sx of [-1, 1]) {
    addBox(0.18, 0.10, 0.04, sx * 0.32, -0.08, 0.495, 1.6, 1.55, 1.35);
    addBox(0.20, 0.09, 0.04, sx * 0.32, -0.08, -0.495, 1.9, 0.18, 0.16);
    for (const sz of [-1, 1]) {
      const wh = new THREE.CylinderGeometry(0.17, 0.17, 0.14, 8);
      wh.rotateZ(Math.PI * 0.5); wh.translate(sx * 0.46, -0.33, sz * 0.31);
      pushColoredPart(parts, wh, 0.11, 0.12, 0.14);
    }
  }
  let total = 0;
  for (const p of parts) total += p.getAttribute('position').count;
  const pos = new Float32Array(total * 3), norm = new Float32Array(total * 3), col = new Float32Array(total * 3);
  let off = 0;
  for (const p of parts) {
    const pa = p.getAttribute('position').array;
    pos.set(pa, off); norm.set(p.getAttribute('normal').array, off); col.set(p.getAttribute('color').array, off);
    off += pa.length; p.dispose();
  }
  const out = new THREE.BufferGeometry();
  out.setAttribute('position', new THREE.BufferAttribute(pos, 3));
  out.setAttribute('normal', new THREE.BufferAttribute(norm, 3));
  out.setAttribute('color', new THREE.BufferAttribute(col, 3));
  out.computeBoundingSphere();
  return out;
}

function buildProceduralCar(THREE, kind, spec) {
  const g = new THREE.Group(), k = String(kind || '').toLowerCase();
  const len = Math.max(spec.len || 4.5, (spec.wid || 1.9) * 1.35), wid = Math.min(spec.wid || 1.9, len * 0.72);
  const bodyMat = new THREE.MeshLambertMaterial({ color: spec.color });
  const glassMat = new THREE.MeshLambertMaterial({ color: 0x1e293b });
  const trimMat = new THREE.MeshLambertMaterial({ color: 0x22262e });
  const wheelMat = new THREE.MeshLambertMaterial({ color: 0x111827 });
  const headMat = new THREE.MeshBasicMaterial({ color: 0xfef3c7 });
  const tailMat = new THREE.MeshBasicMaterial({ color: 0xd92626 });
  const bodyH = spec.h * 0.48, bodyY = 0.34 + bodyH * 0.5;
  const addB = (w, h, d, x, y, z, m) => { const mesh = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), m); mesh.position.set(x, y, z); g.add(mesh); };
  addB(wid, bodyH, len, 0, bodyY, 0, bodyMat);
  addB(wid * 1.02, 0.16, 0.12, 0, 0.42, len * 0.5, trimMat);
  addB(wid * 1.02, 0.16, 0.12, 0, 0.42, -len * 0.5, trimMat);
  if (k !== 'harley') {
    const isTruck = k.includes('truck') || k.includes('ute') || k.includes('pickup');
    const cabLen = isTruck ? len * 0.34 : len * 0.52, cabZ = isTruck ? len * 0.12 : -len * 0.05;
    addB(wid * 0.84, spec.h * 0.38, cabLen, 0, 0.34 + bodyH + spec.h * 0.18, cabZ, glassMat);
    addB(wid * 0.80, 0.09, cabLen * 0.94, 0, 0.34 + bodyH + spec.h * 0.39, cabZ, bodyMat);
  }
  if (k === 'police') addB(wid * 0.55, 0.14, 0.28, 0, spec.h + 0.06, -len * 0.05, new THREE.MeshBasicMaterial({ color: 0x38bdf8 }));
  const lx = wid * 0.34, ly = bodyY + bodyH * 0.12, lz = len * 0.505;
  for (const sx of [-1, 1]) { addB(0.28, 0.13, 0.06, sx * lx, ly, lz, headMat); addB(0.30, 0.12, 0.06, sx * lx, ly, -lz, tailMat); }
  const wGeo = new THREE.CylinderGeometry(0.34, 0.34, 0.24, 10); wGeo.rotateZ(Math.PI * 0.5);
  const wx = wid * 0.46, wz = len * 0.31;
  for (const [x, z] of [[-wx, wz], [wx, wz], [-wx, -wz], [wx, -wz]]) { const w = new THREE.Mesh(wGeo, wheelMat); w.position.set(x, 0.34, z); g.add(w); }
  return { group: g };
}

function buildFallbackHuman(THREE, mat) {
  const g = new THREE.Group();
  const torso = new THREE.Mesh(new THREE.CylinderGeometry(0.22, 0.18, 0.95, 8), mat);
  torso.position.y = 1.05;
  const head = new THREE.Mesh(new THREE.SphereGeometry(0.16, 8, 8), new THREE.MeshLambertMaterial({ color: 0xf1c7a5 }));
  head.position.y = 1.66;
  const legs = new THREE.Mesh(new THREE.CylinderGeometry(0.16, 0.14, 0.62, 8), new THREE.MeshLambertMaterial({ color: 0x1e293b }));
  legs.position.y = 0.31;
  g.add(legs, torso, head);
  return g;
}

function extractNormalizedGeometry(THREE, rootObj, targetHeight, isGltf) {
  rootObj.updateMatrixWorld(true);
  const posList = [], normList = [];
  const tmpV = new THREE.Vector3(), tmpN = new THREE.Vector3(), nMat = new THREE.Matrix3();
  const box = new THREE.Box3();
  let count = 0;

  rootObj.traverse(n => {
    if (!n.isMesh || !n.geometry) return;
    const g = n.geometry;
    const p = g.attributes && g.attributes.position;
    if (!p) return;
    const nm = g.attributes.normal;
    const idx = g.index;
    nMat.getNormalMatrix(n.matrixWorld);
    const emit = vi => {
      tmpV.fromBufferAttribute(p, vi).applyMatrix4(n.matrixWorld);
      posList.push(tmpV.x, tmpV.y, tmpV.z);
      box.expandByPoint(tmpV);
      if (nm) tmpN.fromBufferAttribute(nm, vi).applyMatrix3(nMat).normalize();
      else tmpN.set(0, 1, 0);
      normList.push(tmpN.x, tmpN.y, tmpN.z);
      count++;
    };
    if (idx) { for (let i = 0; i < idx.count; i++) emit(idx.getX(i)); }
    else { for (let i = 0; i < p.count; i++) emit(i); }
  });
  if (count === 0 || box.isEmpty()) return null;

  const size = new THREE.Vector3(); box.getSize(size);
  const center = new THREE.Vector3(); box.getCenter(center);
  const s = size.y > 0.01 ? (targetHeight / size.y) : 1;
  const pos = new Float32Array(posList.length);
  for (let i = 0; i < posList.length; i += 3) {
    pos[i] = (posList[i] - center.x) * s;
    pos[i + 1] = (posList[i + 1] - box.min.y) * s;
    pos[i + 2] = (posList[i + 2] - center.z) * s;
  }
  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.BufferAttribute(pos, 3));
  geo.setAttribute('normal', new THREE.BufferAttribute(new Float32Array(normList), 3));
  if (isGltf) geo.computeBoundingSphere();
  return geo;
}

function normalizeFbxToVehicleGeo(THREE, fbxObj, spec) {
  fbxObj.updateMatrixWorld(true);
  const posList = [], normList = [], uvList = [];
  let minX = Infinity, minY = Infinity, minZ = Infinity;
  let maxX = -Infinity, maxY = -Infinity, maxZ = -Infinity;

  fbxObj.traverse(n => {
    if (!n.isMesh || !n.geometry) return;
    const p = n.geometry.attributes && n.geometry.attributes.position;
    if (!p) return;
    const nm = n.geometry.attributes.normal;
    const uv = n.geometry.attributes.uv;
    const idx = n.geometry.index;
    const e = n.matrixWorld.elements;
    const emit = vi => {
      const ix = p.getX(vi), iy = p.getY(vi), iz = p.getZ(vi);
      const x = e[0] * ix + e[4] * iy + e[8] * iz + e[12];
      const y = e[1] * ix + e[5] * iy + e[9] * iz + e[13];
      const z = e[2] * ix + e[6] * iy + e[10] * iz + e[14];
      posList.push(x, y, z);
      if (x < minX) minX = x; if (x > maxX) maxX = x;
      if (y < minY) minY = y; if (y > maxY) maxY = y;
      if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
      if (nm) {
        const nx = nm.getX(vi), ny = nm.getY(vi), nz = nm.getZ(vi);
        normList.push(e[0] * nx + e[4] * ny + e[8] * nz, e[1] * nx + e[5] * ny + e[9] * nz, e[2] * nx + e[6] * ny + e[10] * nz);
      } else normList.push(0, 1, 0);
      if (uv) uvList.push(uv.getX(vi), uv.getY(vi));
      else uvList.push(0, 0);
    };
    if (idx) { for (let i = 0; i < idx.count; i++) emit(idx.getX(i)); }
    else { for (let i = 0; i < p.count; i++) emit(i); }
  });
  if (!posList.length || !isFinite(minX)) return null;

  const dx = Math.max(0.01, maxX - minX), dy = Math.max(0.01, maxY - minY), dz = Math.max(0.01, maxZ - minZ);
  const cx = (minX + maxX) * 0.5, cz = (minZ + maxZ) * 0.5;
  const swapXZ = dx > dz * 1.15;
  const srcLen = swapXZ ? dx : dz;
  const scale = spec.len / srcLen;
  const pos = new Float32Array(posList.length);
  for (let i = 0; i < posList.length; i += 3) {
    const lx = (posList[i] - cx) * scale;
    const ly = (posList[i + 1] - minY) * scale;
    const lz = (posList[i + 2] - cz) * scale;
    pos[i] = swapXZ ? lz : lx;
    pos[i + 1] = ly;
    pos[i + 2] = swapXZ ? -lx : lz;
  }
  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.BufferAttribute(pos, 3));
  geo.setAttribute('normal', new THREE.BufferAttribute(new Float32Array(normList), 3));
  geo.setAttribute('uv', new THREE.BufferAttribute(new Float32Array(uvList), 2));
  geo.computeVertexNormals();
  return geo;
}
