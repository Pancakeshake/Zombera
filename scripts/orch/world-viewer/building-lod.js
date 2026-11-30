/* building-lod.js - Zoom-in Real Building LOD streamer for the inbuilt 3D World Viewer.
   Zero startup cost: fetches only lightweight kit metadata upfront, buckets buildings in a 128m
   spatial grid, and lazily streams real building layouts (kit GLBs + custom layout JSONs) only
   for buildings near the camera when zoomed in closer, swapping seamlessly with proxy cubes. */

import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { buildLayoutMergedGeometry } from './building-layout-geo.js';
import { USE_NAMES, RES_WALL_TINTS, candidatePoolFor, pickLayoutForBuilding, pickResidentialTintIndex, towerHeightMod, mergeGltfToGeometry } from './building-kit-matcher.js';
import { createBuildingShellLodLayer } from './building-shell-lod.js';
import { createBuildingExteriorMaterial } from './building-exterior-mat.js';
import { syncBuildingMeshesToRawData } from './residential-lot-grading.js';

const CELL_SIZE = 128;
const NEIGHBOR_AVOID_M = 28;
const TOWER_AVOID_M = 64;
const CHECK_MS = 180;
const MAX_CONCURRENT = 4;
const MAX_ACTIVE_REAL = 560;

function copy16(dst, dOff, src, sOff) {
  for (let i = 0; i < 16; i++) dst[dOff + i] = src[sOff + i];
}

function collectNearbyAssigned(nearGrid, rawData, stride, assignedName, assignedTint, cx, cz, h, outMap, outTints) {
  outMap.clear(); outTints.clear();
  const isTower = h >= 14.5, avoidR = isTower ? TOWER_AVOID_M : NEIGHBOR_AVOID_M, avoidSq = avoidR * avoidR;
  const span = isTower ? 2 : 1, gx = Math.floor(cx / NEIGHBOR_AVOID_M), gz = Math.floor(cz / NEIGHBOR_AVOID_M);
  for (let dx = -span; dx <= span; dx++) {
    for (let dz = -span; dz <= span; dz++) {
      const bucket = nearGrid.get((gx + dx) + ',' + (gz + dz));
      if (!bucket) continue;
      for (let k = 0; k < bucket.length; k++) {
        const ni = bucket[k], no = ni * stride;
        const ddx = rawData[no] - cx, ddz = rawData[no + 2] - cz;
        const d2 = ddx * ddx + ddz * ddz;
        if (d2 > avoidSq) continue;
        const name = assignedName[ni];
        if (name) { const prev = outMap.get(name); if (prev === undefined || d2 < prev) outMap.set(name, d2); }
        if (assignedTint && assignedTint[ni] > 0) outTints.add(assignedTint[ni]);
      }
    }
  }
}

function insertNeighborGrid(nearGrid, cx, cz, idx) {
  const nk = Math.floor(cx / NEIGHBOR_AVOID_M) + ',' + Math.floor(cz / NEIGHBOR_AVOID_M);
  let bucket = nearGrid.get(nk);
  if (!bucket) { bucket = []; nearGrid.set(nk, bucket); }
  bucket.push(idx);
}

export function createBuildingLodManager(THREE, worldGroup, camera, controls, onStats) {
  const realGroup = new THREE.Group();
  realGroup.name = 'real-buildings-lod';
  worldGroup.add(realGroup);
  const shellLod = createBuildingShellLodLayer(THREE, worldGroup);

  const extMat = createBuildingExteriorMaterial(THREE, { doubleSide: false, name: 'lod1-kit-ext' });
  const sharedMat = extMat.material;
  const setNightFactor = n => { extMat.setNightFactor(n); shellLod.setNightFactor(n); };
  worldGroup.userData.setBuildingNightFactor = setNightFactor;
  const gltfLoader = new GLTFLoader();
  const Y_UP = new THREE.Vector3(0, 1, 0);
  const ZERO_M4 = new Float32Array(16);
  ZERO_M4[15] = 1;

  const catalogByName = new Map();
  const modelCache = new Map();
  const pendingQueue = new Map();
  const activeMeshes = new Map();
  const spatialGrid = new Map();

  let catalogPromise = null;
  let enabled = true, buildingsVisible = true, shellsReady = false, lodRadius = 460, loadGen = 0;
  let buildingsMesh = null, rawData = null, stride = 10, bCount = 0;
  let cubeMatrices = null, assignedName = null, assignedTint = null, shownFlag = null;
  let requestedHidden = new Set(), hiddenBuildings = new Set();
  let activeReal = 0, activeTris = 0, inFlight = 0, lastCheckMs = 0;
  let lastCamKey = '', lastZoomedIn = false, lastCamDist = 9999;

  function ensureCatalog() {
    if (catalogPromise) return catalogPromise;
    catalogPromise = fetch('/api/world/building-kit/index')
      .then(r => (r.ok ? r.json() : null))
      .then(j => {
        catalogByName.clear();
        if (j && j.ok && Array.isArray(j.models)) {
          for (const m of j.models) {
            if (m && m.name && m.width > 0 && m.depth > 0 && m.height > 0) catalogByName.set(m.name, m);
          }
        }
        return catalogByName.size;
      })
      .catch(() => 0);
    return catalogPromise;
  }

  function clearMeshes() {
    for (const rec of activeMeshes.values()) {
      realGroup.remove(rec.mesh);
      rec.mesh.dispose();
    }
    activeMeshes.clear();
    pendingQueue.clear();
    activeReal = 0;
    activeTris = 0;
  }

  function syncLayerVis() {
    const useShells = enabled && shellsReady;
    realGroup.visible = enabled && buildingsVisible;
    shellLod.setVisible(useShells && buildingsVisible);
    if (buildingsMesh) buildingsMesh.visible = buildingsVisible && !useShells;
  }

  function restoreAllCubes() {
    for (const rec of activeMeshes.values()) { rec.count = 0; rec.mesh.count = 0; rec.mesh.visible = false; }
    activeReal = 0;
    activeTris = 0;
    if (shellsReady && enabled) {
      const cutFlags = new Uint8Array(bCount);
      for (const bi of hiddenBuildings) if (bi >= 0 && bi < bCount) cutFlags[bi] = 1;
      shellLod.syncExcluded(cutFlags);
      syncLayerVis();
      return;
    }
    if (!buildingsMesh || !cubeMatrices || !shownFlag) return;
    const arr = buildingsMesh.instanceMatrix.array;
    let changed = false;
    for (let i = 0; i < bCount; i++) {
      if (shownFlag[i]) { copy16(arr, i * 16, cubeMatrices, i * 16); shownFlag[i] = 0; changed = true; }
    }
    if (changed) buildingsMesh.instanceMatrix.needsUpdate = true;
    syncLayerVis();
  }

  function disposeSeed() {
    loadGen++;
    clearMeshes();
    shellLod.disposeSeed();
    shellsReady = false;
    buildingsMesh = null; rawData = null; cubeMatrices = null;
    assignedName = null; assignedTint = null; shownFlag = null; bCount = 0;
    requestedHidden.clear(); hiddenBuildings.clear();
    spatialGrid.clear();
    lastCamKey = '';
    emitStats();
  }

  async function attachBuildings(bResult) {
    disposeSeed();
    if (!bResult || !bResult.mesh || !bResult.rawData || !bResult.count) return;
    const myGen = loadGen;
    const kitCount = await ensureCatalog();
    if (myGen !== loadGen) return;
    syncBuildingMeshesToRawData(THREE, bResult);
    if (kitCount === 0) return;

    buildingsMesh = bResult.mesh;
    rawData = bResult.rawData;
    stride = bResult.stride || 8;
    bCount = bResult.count;
    cubeMatrices = buildingsMesh.instanceMatrix.array.slice();
    shownFlag = new Uint8Array(bCount);
    assignedName = new Array(bCount); assignedTint = new Int8Array(bCount);

    const expandedCache = new Map(), nearGrid = new Map(), avoidMap = new Map(), avoidTints = new Set();
    for (let i = 0; i < bCount; i++) {
      const o = i * stride;
      const cx = rawData[o], cz = rawData[o + 2];
      const w = rawData[o + 3], d = rawData[o + 4], h = rawData[o + 5];
      const useId = stride >= 10 ? Math.round(rawData[o + 8]) : 0;
      const pool = candidatePoolFor(USE_NAMES[useId] || 'house', w, d, h, catalogByName, expandedCache);
      collectNearbyAssigned(nearGrid, rawData, stride, assignedName, assignedTint, cx, cz, h, avoidMap, avoidTints);
      const picked = pickLayoutForBuilding(pool, catalogByName, cx, cz, w, d, h, avoidMap);
      assignedName[i] = picked;
      assignedTint[i] = pickResidentialTintIndex(cx, cz, useId, h, avoidTints);
      if (!picked) continue;
      insertNeighborGrid(nearGrid, cx, cz, i);
      const gk = Math.floor(cx / CELL_SIZE) + ',' + Math.floor(cz / CELL_SIZE);
      let cell = spatialGrid.get(gk);
      if (!cell) { cell = []; spatialGrid.set(gk, cell); }
      cell.push(i);
    }

    lastCamKey = '';
    shellLod.attachAll(rawData, stride, bCount, assignedName, assignedTint).then(ok => {
      if (!ok || myGen !== loadGen) return;
      shellsReady = true;
      syncLayerVis();
      lastCamKey = '';
      update(performance.now(), true);
    });
    update(performance.now(), true);
  }

  function scheduleModelLoad(name, priority) {
    if (modelCache.has(name)) return;
    if (priority > (pendingQueue.get(name) || 0)) pendingQueue.set(name, priority);
    pumpLoadQueue();
  }

  function pumpLoadQueue() {
    while (inFlight < MAX_CONCURRENT && pendingQueue.size > 0) {
      let bestName = '', bestPri = -1;
      for (const [k, p] of pendingQueue) if (p > bestPri) { bestPri = p; bestName = k; }
      if (!bestName) break;
      pendingQueue.delete(bestName);
      if (modelCache.has(bestName)) continue;
      const entry = catalogByName.get(bestName);
      if (!entry) continue;
      modelCache.set(bestName, { state: 'loading', geometry: null, tris: 0, width: entry.width, depth: entry.depth, height: entry.height });
      inFlight++;
      loadSingleModel(entry).finally(() => {
        inFlight--;
        pumpLoadQueue();
        lastCamKey = '';
        update(performance.now(), true);
      });
    }
  }

  async function loadSingleModel(entry) {
    try {
      let geometry = null, w = entry.width, d = entry.depth, h = entry.height;
      if (entry.source === 'glb') {
        try {
          const glbUrl = entry.url + (entry.url.includes('?') ? '&' : '?') + 'v=clean2';
          const gltf = await gltfLoader.loadAsync(glbUrl);
          geometry = mergeGltfToGeometry(THREE, gltf.scene);
          gltf.scene.traverse(n => {
            if (!n.isMesh) return;
            if (n.geometry) n.geometry.dispose();
            if (n.material) (Array.isArray(n.material) ? n.material : [n.material]).forEach(m => m && m.dispose && m.dispose());
          });
        } catch { geometry = null; }
      }
      if (!geometry) {
        const layUrl = entry.source === 'layout' ? entry.url : ('/api/buildings/' + encodeURIComponent(entry.name) + '/layout');
        const r = await fetch(layUrl);
        if (r.ok) {
          const j = await r.json();
          const built = buildLayoutMergedGeometry(THREE, j && j.layout ? j.layout : j);
          if (built) { geometry = built.geometry; w = built.width; d = built.depth; h = built.height; }
        }
      }
      if (geometry) {
        const pos = geometry.getAttribute('position');
        const tris = geometry.index ? Math.floor(geometry.index.count / 3) : (pos ? Math.floor(pos.count / 3) : 0);
        modelCache.set(entry.name, { state: 'ready', geometry, tris, width: w, depth: d, height: h });
      } else {
        modelCache.set(entry.name, { state: 'error', geometry: null, tris: 0, width: w, depth: d, height: h });
      }
    } catch {
      modelCache.set(entry.name, { state: 'error', geometry: null, tris: 0, width: entry.width, depth: entry.depth, height: entry.height });
    }
  }

  function getOrCreateMesh(name, modelRec, neededCount) {
    let rec = activeMeshes.get(name);
    if (rec && rec.cap >= neededCount) return rec;
    const cap = Math.min(MAX_ACTIVE_REAL, Math.max(neededCount + 16, rec ? rec.cap * 2 : 32));
    if (rec) { realGroup.remove(rec.mesh); rec.mesh.dispose(); }
    const mesh = new THREE.InstancedMesh(modelRec.geometry, sharedMat, cap);
    mesh.name = 'real-bldg-' + name;
    mesh.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
    mesh.frustumCulled = false;
    mesh.castShadow = true;
    mesh.receiveShadow = true;
    mesh.count = 0; mesh.visible = false;
    const ids = new Int32Array(cap);
    mesh.userData.realLayout = { name, ids };
    realGroup.add(mesh);
    rec = { mesh, cap, activeIds: ids, count: 0, tris: modelRec.tris };
    activeMeshes.set(name, rec);
    return rec;
  }

  function queryNearby(fx, fz) {
    const r2 = lodRadius * lodRadius;
    const minGx = Math.floor((fx - lodRadius) / CELL_SIZE), maxGx = Math.floor((fx + lodRadius) / CELL_SIZE);
    const minGz = Math.floor((fz - lodRadius) / CELL_SIZE), maxGz = Math.floor((fz + lodRadius) / CELL_SIZE);
    const out = [];
    for (let gx = minGx; gx <= maxGx; gx++) {
      for (let gz = minGz; gz <= maxGz; gz++) {
        const bucket = spatialGrid.get(gx + ',' + gz);
        if (!bucket) continue;
        for (let k = 0; k < bucket.length; k++) {
          const bi = bucket[k], o = bi * stride;
          const dx = rawData[o] - fx, dz = rawData[o + 2] - fz;
          const d2 = dx * dx + dz * dz;
          if (d2 <= r2) out.push({ bi, d2, name: assignedName[bi] });
        }
      }
    }
    if (out.length > MAX_ACTIVE_REAL) { out.sort((a, b) => a.d2 - b.d2); out.length = MAX_ACTIVE_REAL; }
    return out;
  }

  const tmpM4 = new THREE.Matrix4(), tmpPos = new THREE.Vector3(), tmpCol = new THREE.Color();
  const tmpQuat = new THREE.Quaternion(), tmpScl = new THREE.Vector3();

  function syncInstanceMeshes(byModel) {
    let totalReal = 0, totalTris = 0;
    for (const [name, rec] of activeMeshes) {
      if (!byModel.has(name)) { rec.count = 0; rec.mesh.count = 0; rec.mesh.visible = false; }
    }
    for (const [name, list] of byModel) {
      if (name.startsWith('__need_')) continue;
      const modelRec = modelCache.get(name);
      if (!modelRec || modelRec.state !== 'ready') continue;
      const mRec = getOrCreateMesh(name, modelRec, list.length);
      const dst = mRec.mesh.instanceMatrix.array;
      for (let k = 0; k < list.length; k++) {
        const bi = list[k], o = bi * stride;
        const w = rawData[o + 3], d = rawData[o + 4], h = rawData[o + 5] * towerHeightMod(rawData[o], rawData[o + 2], rawData[o + 5]);
        const sx = w / modelRec.width, sz = d / modelRec.depth, avg = (sx + sz) * 0.5;
        const sy = Math.min(Math.max(h / modelRec.height, avg * 0.65), avg * 1.45);
        tmpPos.set(rawData[o], rawData[o + 1], rawData[o + 2]);
        tmpQuat.setFromAxisAngle(Y_UP, rawData[o + 6] + Math.PI);
        tmpScl.set(sx, sy, sz);
        tmpM4.compose(tmpPos, tmpQuat, tmpScl);
        tmpM4.toArray(dst, k * 16);
        const tc = RES_WALL_TINTS[assignedTint ? assignedTint[bi] : 0] || RES_WALL_TINTS[0];
        mRec.mesh.setColorAt(k, tmpCol.setRGB(tc[0], tc[1], tc[2]));
        mRec.activeIds[k] = bi;
      }
      mRec.count = list.length; mRec.mesh.count = list.length;
      mRec.mesh.visible = list.length > 0; mRec.mesh.instanceMatrix.needsUpdate = true;
      if (mRec.mesh.instanceColor) mRec.mesh.instanceColor.needsUpdate = true;
      totalReal += list.length; totalTris += list.length * modelRec.tris;
    }
    activeReal = totalReal; activeTris = totalTris;
  }

  function findBuildingIdxAt(x, z) {
    for (const bi of requestedHidden) {
      if (bi < 0 || bi >= bCount) continue;
      const o = bi * stride;
      if (Math.abs(rawData[o] - x) <= 1.2 && Math.abs(rawData[o + 2] - z) <= 1.2) return bi;
    }
    const gx = Math.floor(x / CELL_SIZE), gz = Math.floor(z / CELL_SIZE);
    for (let dx = -1; dx <= 1; dx++) {
      for (let dz = -1; dz <= 1; dz++) {
        const bucket = spatialGrid.get((gx + dx) + ',' + (gz + dz));
        if (!bucket) continue;
        for (let k = 0; k < bucket.length; k++) {
          const bi = bucket[k], o = bi * stride;
          if (Math.abs(rawData[o] - x) <= 1.2 && Math.abs(rawData[o + 2] - z) <= 1.2) return bi;
        }
      }
    }
    return -1;
  }

  function sanitizeHiddenAndInteriors() {
    if (!rawData || !bCount) { hiddenBuildings = new Set(requestedHidden); return; }
    const intGrp = worldGroup && worldGroup.getObjectByName ? worldGroup.getObjectByName('sim-interiors-live') : null;
    const drifted = new Set();
    if (intGrp && intGrp.children && intGrp.children.length) {
      for (let i = 0; i < intGrp.children.length; i++) {
        const ch = intGrp.children[i];
        const bi = findBuildingIdxAt(ch.position.x, ch.position.z);
        if (bi < 0) continue;
        const trueY = rawData[bi * stride + 1];
        if (Number.isFinite(trueY) && Math.abs(ch.position.y - trueY) > 2.5) {
          ch.visible = false;
          if (ch.userData) ch.userData._lodFloatSuppressed = true;
          drifted.add(bi);
        } else if (ch.userData && ch.userData._lodFloatSuppressed) {
          ch.visible = true;
          ch.userData._lodFloatSuppressed = false;
        }
      }
    }
    const next = new Set();
    for (const bi of requestedHidden) if (!drifted.has(bi)) next.add(bi);
    if (next.size !== hiddenBuildings.size || Array.from(next).some(v => !hiddenBuildings.has(v))) {
      hiddenBuildings = next;
      lastCamKey = '';
    }
  }

  function update(now, force) {
    if (!buildingsMesh || !bCount) return;
    sanitizeHiddenAndInteriors();
    syncLayerVis();
    const active = enabled && buildingsVisible;
    if (!active) { if (activeReal > 0) { restoreAllCubes(); emitStats(); } return; }
    if (!force && now - lastCheckMs < CHECK_MS) return;
    lastCheckMs = now;

    const cam = camera.position, tgt = controls.target;
    const camDist = cam.distanceTo(tgt);
    const camKey = Math.round(cam.x / 6) + ',' + Math.round(cam.y / 6) + ',' + Math.round(cam.z / 6) + '|'
      + Math.round(tgt.x / 6) + ',' + Math.round(tgt.z / 6) + '|' + lodRadius;
    if (!force && camKey === lastCamKey) return;
    lastCamKey = camKey; lastCamDist = camDist;

    lastZoomedIn = (camDist <= lodRadius * 1.9) || (Math.abs(cam.y - tgt.y) <= lodRadius * 1.0);
    if (!lastZoomedIn) { restoreAllCubes(); emitStats(); return; }

    const nearby = queryNearby(tgt.x * 0.75 + cam.x * 0.25, tgt.z * 0.75 + cam.z * 0.25);
    const byModel = new Map();
    const wantSet = new Uint8Array(bCount);
    for (let k = 0; k < nearby.length; k++) {
      const it = nearby[k], rec = modelCache.get(it.name);
      if (hiddenBuildings.has(it.bi)) { wantSet[it.bi] = 1; continue; }
      if (!rec) { byModel.set('__need_' + it.name, (byModel.get('__need_' + it.name) || 0) + 1); continue; }
      if (rec.state !== 'ready') continue;
      wantSet[it.bi] = 1;
      let list = byModel.get(it.name);
      if (!list) { list = []; byModel.set(it.name, list); }
      list.push(it.bi);
    }
    for (const bi of hiddenBuildings) if (bi >= 0 && bi < bCount) wantSet[bi] = 1;
    for (const [k, cnt] of byModel) if (k.startsWith('__need_')) scheduleModelLoad(k.slice(7), cnt);

    if (shellsReady) {
      shellLod.syncExcluded(wantSet);
    } else {
      const cubeArr = buildingsMesh.instanceMatrix.array;
      let cubeDirty = false;
      for (let i = 0; i < bCount; i++) {
        if (wantSet[i] === shownFlag[i]) continue;
        if (wantSet[i]) copy16(cubeArr, i * 16, ZERO_M4, 0);
        else copy16(cubeArr, i * 16, cubeMatrices, i * 16);
        shownFlag[i] = wantSet[i]; cubeDirty = true;
      }
      if (cubeDirty) buildingsMesh.instanceMatrix.needsUpdate = true;
    }

    syncInstanceMeshes(byModel);
    emitStats();
  }

  function pickAt(raycaster) {
    if (!enabled || !buildingsVisible) return null;
    if (activeReal > 0) {
      const meshes = [];
      for (const rec of activeMeshes.values()) if (rec.mesh.visible && rec.count > 0) meshes.push(rec.mesh);
      if (meshes.length) {
        const hits = raycaster.intersectObjects(meshes, false);
        if (hits.length) {
          const h = hits[0], meta = h.object.userData && h.object.userData.realLayout;
          if (meta && h.instanceId !== undefined) {
            const bi = meta.ids[h.instanceId], o = bi * stride;
            const useId = stride >= 10 ? Math.round(rawData[o + 8]) : 0;
            const entry = catalogByName.get(meta.name);
            return {
              buildingIdx: bi, name: meta.name, useName: USE_NAMES[useId] || 'house',
              width: rawData[o + 3], depth: rawData[o + 4], height: rawData[o + 5],
              source: entry ? entry.source : 'glb', lod: 'LOD1', point: h.point
            };
          }
        }
      }
    }
    if (shellsReady) {
      const sh = shellLod.pickAt(raycaster);
      if (sh) {
        const bi = sh.buildingIdx, o = bi * stride;
        const useId = stride >= 10 ? Math.round(rawData[o + 8]) : 0;
        return {
          buildingIdx: bi, name: sh.name, useName: USE_NAMES[useId] || 'house',
          width: rawData[o + 3], depth: rawData[o + 4], height: rawData[o + 5],
          source: 'shared-library-shell', lod: 'LOD2', point: sh.point
        };
      }
    }
    return null;
  }

  function getStats() {
    let loadedKits = 0;
    for (const v of modelCache.values()) if (v.state === 'ready') loadedKits++;
    const sh = shellLod.getStats();
    return {
      activeReal, activeShells: shellsReady ? sh.visibleShells : 0,
      shellArchetypes: sh.shellArchetypes, cubesVisible: (shellsReady && enabled) ? 0 : bCount,
      cutawayCount: hiddenBuildings.size,
      activeTris, shellTris: sh.shellTris, loadedKits, loadingKits: inFlight + pendingQueue.size,
      totalKits: catalogByName.size, zoomedIn: lastZoomedIn, lodRadius, camDist: Math.round(lastCamDist)
    };
  }

  function emitStats() { if (typeof onStats === 'function') onStats(getStats()); }

  return {
    realGroup, shellGroup: shellLod.shellGroup, attachBuildings, disposeSeed, update, pickAt, getStats, setNightFactor,
    getBuildingLayoutName(bi) { return assignedName && bi >= 0 && bi < bCount ? assignedName[bi] : null; },
    getBuildingGroundY(bi) { return rawData && bi >= 0 && bi < bCount ? rawData[bi * stride + 1] : null; },
    setHiddenBuildings(set) { requestedHidden = set ? new Set(set) : new Set(); sanitizeHiddenAndInteriors(); lastCamKey = ''; update(performance.now(), true); },
    setEnabled(v) { enabled = Boolean(v); syncLayerVis(); lastCamKey = ''; update(performance.now(), true); },
    setBuildingsVisible(v) { buildingsVisible = Boolean(v); syncLayerVis(); lastCamKey = ''; update(performance.now(), true); },
    setLodRadius(r) { lodRadius = Math.min(900, Math.max(150, Number(r) || 460)); lastCamKey = ''; update(performance.now(), true); },
    getLodRadius() { return lodRadius; }
  };
}
