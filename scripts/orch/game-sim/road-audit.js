/* road-audit.js - Decodes Unity RoadMeshBuilder ZRM1 binary road+junction geometry
   and renders 3D road fault pins/rings and traffic jam hotspots in the Game Sim viewport. */

const FAULT_COLORS = {
  buried: 0xef4444,
  floating: 0xf97316,
  grade: 0xfacc15,
  orphan: 0xe879f9,
  stranded: 0xa855f7,
  overlap: 0x22d3ee
};

let cachedAsphaltTex = null;
function getAsphaltGrainTexture(THREE) {
  if (cachedAsphaltTex || typeof document === 'undefined') return cachedAsphaltTex;
  const sz = 512, cv = document.createElement('canvas');
  cv.width = sz; cv.height = sz;
  const ctx = cv.getContext('2d');
  ctx.fillStyle = '#e6e6e6';
  ctx.fillRect(0, 0, sz, sz);
  const img = ctx.getImageData(0, 0, sz, sz), d = img.data;
  let s = 1337;
  const rnd = () => { s = (s * 16807) % 2147483647; return (s - 1) / 2147483646; };
  for (let y = 0; y < sz; y++) {
    for (let x = 0; x < sz; x++) {
      const patch = Math.sin(x * 0.035) * Math.cos(y * 0.035) * 10;
      const speckle = 206 + patch + Math.round((rnd() - 0.5) * 58);
      const fine = rnd() > 0.93 ? 252 : (rnd() < 0.07 ? 148 : Math.max(120, Math.min(255, speckle)));
      const o = (y * sz + x) * 4;
      d[o] = fine; d[o + 1] = fine; d[o + 2] = fine; d[o + 3] = 255;
    }
  }
  ctx.putImageData(img, 0, 0);
  // Subtle weathered tar seam patches & fine alligator micro-cracks
  ctx.strokeStyle = 'rgba(55,58,66,0.20)';
  ctx.lineWidth = 1.4;
  for (let c = 0; c < 26; c++) {
    ctx.beginPath();
    let x = rnd() * sz, y = rnd() * sz;
    ctx.moveTo(x, y);
    for (let k = 0; k < 6; k++) { x += (rnd() - 0.5) * 46; y += (rnd() - 0.5) * 46; ctx.lineTo(x, y); }
    ctx.stroke();
  }
  const tex = new THREE.CanvasTexture(cv);
  tex.wrapS = THREE.RepeatWrapping;
  tex.wrapT = THREE.RepeatWrapping;
  tex.anisotropy = 8;
  cachedAsphaltTex = tex;
  return tex;
}

const UPWARD_NY_MIN = 0.72;
const CREASE_DOT_MIN = 0.85;
const CREASE_COHERENCE_MIN = 0.9617; // cos(acos(0.85)/2): preserves >31.8 deg creases
const POS_QUANT_SCALE = 200; // 5mm spatial quantization
const KEY_Y_BIAS = 1073741824; // non-zero bias so 0 marks empty Int32 slots

function copyVert(src, s, d, u, pos, norm, col, uv) {
  const x = src[s], z = src[s + 2];
  pos[d] = x; pos[d + 1] = src[s + 1]; pos[d + 2] = z;
  norm[d] = src[s + 3]; norm[d + 1] = src[s + 4]; norm[d + 2] = src[s + 5];
  col[d] = src[s + 6]; col[d + 1] = src[s + 7]; col[d + 2] = src[s + 8];
  uv[u] = x * 0.18; uv[u + 1] = z * 0.18;
}

function unpackAndAlignZrm1(src, triCount, pos, norm, col, uv, triAreas) {
  let upVertCount = 0;
  for (let t = 0; t < triCount; t++) {
    const s0 = t * 27, s1 = s0 + 9, s2 = s0 + 18;
    const ux = src[s1] - src[s0], uy = src[s1 + 1] - src[s0 + 1], uz = src[s1 + 2] - src[s0 + 2];
    const vx = src[s2] - src[s0], vy = src[s2 + 1] - src[s0 + 1], vz = src[s2 + 2] - src[s0 + 2];
    const gx = uy * vz - uz * vy, gy = uz * vx - ux * vz, gz = ux * vy - uy * vx;
    const gLen = Math.sqrt(gx * gx + gy * gy + gz * gz);
    triAreas[t] = gLen > 1e-6 ? gLen * 0.5 : 1e-5;

    const snx = src[s0 + 3] + src[s1 + 3] + src[s2 + 3];
    const sny = src[s0 + 4] + src[s1 + 4] + src[s2 + 4];
    const snz = src[s0 + 5] + src[s1 + 5] + src[s2 + 5];
    const flip = (gx * snx + gy * sny + gz * snz) < 0;
    const d0 = t * 9, u0 = t * 6;
    copyVert(src, s0, d0, u0, pos, norm, col, uv);
    copyVert(src, flip ? s2 : s1, d0 + 3, u0 + 2, pos, norm, col, uv);
    copyVert(src, flip ? s1 : s2, d0 + 6, u0 + 4, pos, norm, col, uv);
    if (norm[d0 + 1] > UPWARD_NY_MIN) upVertCount++;
    if (norm[d0 + 4] > UPWARD_NY_MIN) upVertCount++;
    if (norm[d0 + 7] > UPWARD_NY_MIN) upVertCount++;
  }
  return upVertCount;
}

// Single interleaved ArrayBuffer (7 x 4B = 28B/slot) keeps key + normal sum in one cache line.
function allocNormalTable(cap) {
  const buf = new ArrayBuffer(cap * 28);
  return { cap, mask: cap - 1, used: 0, maxUsed: (cap * 0.72) | 0, i32: new Int32Array(buf), f32: new Float32Array(buf) };
}

function hashQuantKey(qx, qyB, qz, mask) {
  const h = Math.imul(qx, 73856093) ^ Math.imul(qyB, 19349663) ^ Math.imul(qz, 83492791);
  return (h ^ (h >>> 16)) & mask;
}

function rehashNormalTable(tbl) {
  const next = allocNormalTable(tbl.cap << 1);
  const { cap, i32, f32 } = tbl, ni = next.i32, nf = next.f32, nMask = next.mask;
  for (let s = 0; s < cap; s++) {
    const o = s * 7, qyB = i32[o + 1];
    if (qyB === 0) continue;
    const qx = i32[o], qz = i32[o + 2];
    let dst = hashQuantKey(qx, qyB, qz, nMask);
    while (ni[dst * 7 + 1] !== 0) dst = (dst + 1) & nMask;
    const d = dst * 7;
    ni[d] = qx; ni[d + 1] = qyB; ni[d + 2] = qz;
    nf[d + 3] = f32[o + 3]; nf[d + 4] = f32[o + 4]; nf[d + 5] = f32[o + 5]; nf[d + 6] = f32[o + 6];
    next.used++;
  }
  return next;
}

function fallbackTriArea(pos, t) {
  const d0 = t * 9, d1 = d0 + 3, d2 = d0 + 6;
  const ux = pos[d1] - pos[d0], uy = pos[d1 + 1] - pos[d0 + 1], uz = pos[d1 + 2] - pos[d0 + 2];
  const vx = pos[d2] - pos[d0], vy = pos[d2 + 1] - pos[d0 + 1], vz = pos[d2 + 2] - pos[d0 + 2];
  const gx = uy * vz - uz * vy, gy = uz * vx - ux * vz, gz = ux * vy - uy * vx;
  const len = Math.sqrt(gx * gx + gy * gy + gz * gz);
  return len > 1e-6 ? len * 0.5 : 1e-5;
}

function accumulateUpwardSlots(pos, norm, vertCount, triAreas, tbl, vertSlot) {
  let didRehash = false, { mask, i32, f32 } = tbl;
  const triCount = (vertCount / 3) | 0;
  for (let t = 0; t < triCount; t++) {
    const dTri = t * 9;
    if (norm[dTri + 1] <= UPWARD_NY_MIN && norm[dTri + 4] <= UPWARD_NY_MIN && norm[dTri + 7] <= UPWARD_NY_MIN) continue;
    const w = triAreas ? triAreas[t] : fallbackTriArea(pos, t);
    const base = t * 3;
    for (let k = 0; k < 3; k++) {
      const vi = base + k, d = vi * 3, ny = norm[d + 1];
      if (ny <= UPWARD_NY_MIN) continue;
      if (tbl.used >= tbl.maxUsed) { tbl = rehashNormalTable(tbl); didRehash = true; ({ mask, i32, f32 } = tbl); }
      const qx = (pos[d] * POS_QUANT_SCALE + (pos[d] >= 0 ? 0.5 : -0.5)) | 0;
      const qyB = ((pos[d + 1] * POS_QUANT_SCALE + (pos[d + 1] >= 0 ? 0.5 : -0.5)) | 0) + KEY_Y_BIAS;
      const qz = (pos[d + 2] * POS_QUANT_SCALE + (pos[d + 2] >= 0 ? 0.5 : -0.5)) | 0;
      let slot = hashQuantKey(qx, qyB, qz, mask), o = slot * 7;
      while (i32[o + 1] !== 0 && (i32[o] !== qx || i32[o + 1] !== qyB || i32[o + 2] !== qz)) {
        slot = (slot + 1) & mask; o = slot * 7;
      }
      if (i32[o + 1] === 0) { i32[o] = qx; i32[o + 1] = qyB; i32[o + 2] = qz; tbl.used++; }
      f32[o + 3] += norm[d] * w; f32[o + 4] += ny * w; f32[o + 5] += norm[d + 2] * w; f32[o + 6] += w;
      vertSlot[vi] = slot + 1;
    }
  }
  return { tbl, didRehash };
}

function writebackByLookup(pos, norm, vertCount, tbl) {
  const { mask, i32, f32 } = tbl;
  for (let i = 0; i < vertCount; i++) {
    const d = i * 3, ny = norm[d + 1];
    if (ny <= UPWARD_NY_MIN) continue;
    const qx = (pos[d] * POS_QUANT_SCALE + (pos[d] >= 0 ? 0.5 : -0.5)) | 0;
    const qyB = ((pos[d + 1] * POS_QUANT_SCALE + (pos[d + 1] >= 0 ? 0.5 : -0.5)) | 0) + KEY_Y_BIAS;
    const qz = (pos[d + 2] * POS_QUANT_SCALE + (pos[d + 2] >= 0 ? 0.5 : -0.5)) | 0;
    let slot = hashQuantKey(qx, qyB, qz, mask), o = slot * 7;
    while (i32[o + 1] !== 0 && (i32[o] !== qx || i32[o + 1] !== qyB || i32[o + 2] !== qz)) {
      slot = (slot + 1) & mask; o = slot * 7;
    }
    if (f32[o + 6] > 0 && (norm[d] * f32[o + 3] + ny * f32[o + 4] + norm[d + 2] * f32[o + 5]) > CREASE_DOT_MIN) {
      norm[d] = f32[o + 3]; norm[d + 1] = f32[o + 4]; norm[d + 2] = f32[o + 5];
    }
  }
}

export function smoothUpwardRoadNormals(pos, norm, vertCount, triAreas = null, upVertHint = -1) {
  let upCount = upVertHint;
  if (upCount < 0) {
    upCount = 0;
    for (let i = 0; i < vertCount; i++) if (norm[i * 3 + 1] > UPWARD_NY_MIN) upCount++;
  }
  if (upCount < 2) return;

  let cap = 1024;
  const target = Math.max(1024, Math.ceil(upCount * 0.55));
  while (cap < target) cap <<= 1;
  const vertSlot = new Int32Array(vertCount);
  const { tbl, didRehash } = accumulateUpwardSlots(pos, norm, vertCount, triAreas, allocNormalTable(cap), vertSlot);
  const { i32, f32 } = tbl;
  for (let s = 0; s < tbl.cap; s++) {
    const o = s * 7;
    if (i32[o + 1] === 0) continue;
    const sx = f32[o + 3], sy = f32[o + 4], sz = f32[o + 5], sw = f32[o + 6];
    const len = Math.sqrt(sx * sx + sy * sy + sz * sz);
    if (len > 1e-6 && len >= sw * CREASE_COHERENCE_MIN) {
      const inv = 1 / len;
      f32[o + 3] = sx * inv; f32[o + 4] = sy * inv; f32[o + 5] = sz * inv; f32[o + 6] = 1;
    } else {
      f32[o + 6] = 0;
    }
  }
  if (didRehash) { writebackByLookup(pos, norm, vertCount, tbl); return; }
  for (let i = 0; i < vertCount; i++) {
    const s1 = vertSlot[i];
    if (s1 === 0) continue;
    const o = (s1 - 1) * 7;
    if (f32[o + 6] === 0) continue;
    const d = i * 3;
    if ((norm[d] * f32[o + 3] + norm[d + 1] * f32[o + 4] + norm[d + 2] * f32[o + 5]) > CREASE_DOT_MIN) {
      norm[d] = f32[o + 3]; norm[d + 1] = f32[o + 4]; norm[d + 2] = f32[o + 5];
    }
  }
}

export function decodeRoadMeshZrm1(THREE, buf) {
  if (!buf || buf.byteLength < 16) return null;
  const dv = new DataView(buf);
  const magic = String.fromCharCode(dv.getUint8(0), dv.getUint8(1), dv.getUint8(2), dv.getUint8(3));
  if (magic !== 'ZRM1') return null;

  const triCount = dv.getUint32(4, true);
  const junctionCount = dv.getUint32(8, true);
  const roadCount = dv.getUint32(12, true);
  if (triCount === 0) return { mesh: null, triCount: 0, junctionCount, roadCount };

  const vertCount = triCount * 3;
  const src = new Float32Array(buf, 16, vertCount * 9);
  const pos = new Float32Array(vertCount * 3);
  const norm = new Float32Array(vertCount * 3);
  const col = new Float32Array(vertCount * 3);
  const uv = new Float32Array(vertCount * 2);
  const triAreas = new Float32Array(triCount);

  const upVertCount = unpackAndAlignZrm1(src, triCount, pos, norm, col, uv, triAreas);
  smoothUpwardRoadNormals(pos, norm, vertCount, triAreas, upVertCount);

  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.BufferAttribute(pos, 3));
  geo.setAttribute('normal', new THREE.BufferAttribute(norm, 3));
  geo.setAttribute('color', new THREE.BufferAttribute(col, 3));
  geo.setAttribute('uv', new THREE.BufferAttribute(uv, 2));
  geo.computeBoundingSphere();

  const grain = getAsphaltGrainTexture(THREE);
  const mat = new THREE.MeshStandardMaterial({
    vertexColors: true,
    map: grain || null,
    bumpMap: grain || null,
    bumpScale: 0.035,
    roughness: 0.90,
    metalness: 0.04,
    side: THREE.DoubleSide,
    polygonOffset: true,
    polygonOffsetFactor: -1,
    polygonOffsetUnits: -1
  });
  const mesh = new THREE.Mesh(geo, mat);
  mesh.name = 'gs-unity-road-mesh';
  mesh.receiveShadow = true;
  mesh.castShadow = false;
  mesh.renderOrder = 2;
  return { mesh, triCount, junctionCount, roadCount };
}

export function createRoadAuditOverlay(THREE, worldGroup) {
  const MAX_FAULTS = 120;
  const MAX_JAMS = 32;

  const group = new THREE.Group();
  group.name = 'gs-road-audit-overlay';
  worldGroup.add(group);

  const pinGeo = new THREE.ConeGeometry(1.5, 6.2, 8);
  pinGeo.rotateX(Math.PI);
  pinGeo.translate(0, 3.6, 0);
  const pinMat = new THREE.MeshBasicMaterial({ color: 0xffffff });
  const pinInst = new THREE.InstancedMesh(pinGeo, pinMat, MAX_FAULTS);
  pinInst.count = 0;
  pinInst.frustumCulled = false;

  const ringGeo = new THREE.RingGeometry(2.2, 3.6, 20);
  ringGeo.rotateX(-Math.PI * 0.5);
  const ringMat = new THREE.MeshBasicMaterial({
    color: 0xffffff, side: THREE.DoubleSide, transparent: true, opacity: 0.85, depthWrite: false
  });
  const ringInst = new THREE.InstancedMesh(ringGeo, ringMat, MAX_FAULTS);
  ringInst.count = 0;
  ringInst.frustumCulled = false;

  const jamGeo = new THREE.CylinderGeometry(0.45, 1.35, 7.2, 10);
  jamGeo.translate(0, 3.8, 0);
  const jamMat = new THREE.MeshBasicMaterial({ color: 0xfb7185, transparent: true, opacity: 0.82 });
  const jamInst = new THREE.InstancedMesh(jamGeo, jamMat, MAX_JAMS);
  jamInst.count = 0;
  jamInst.frustumCulled = false;

  const focusHaloGeo = new THREE.RingGeometry(3.6, 5.1, 28);
  focusHaloGeo.rotateX(-Math.PI * 0.5);
  const focusHalo = new THREE.Mesh(
    focusHaloGeo,
    new THREE.MeshBasicMaterial({ color: 0xffffff, side: THREE.DoubleSide, transparent: true, opacity: 0.92, depthWrite: false })
  );
  focusHalo.visible = false;

  group.add(pinInst, ringInst, jamInst, focusHalo);

  const m4 = new THREE.Matrix4();
  const pos = new THREE.Vector3();
  const quat = new THREE.Quaternion();
  const scl = new THREE.Vector3();
  const col = new THREE.Color();

  let currentFaults = [];

  function setAudit(report, kindFilter) {
    currentFaults = (report && Array.isArray(report.faults)) ? report.faults : [];
    const list = kindFilter && kindFilter !== 'all'
      ? currentFaults.filter(f => f.kind === kindFilter)
      : currentFaults;
    const count = Math.min(MAX_FAULTS, list.length);
    for (let i = 0; i < count; i++) {
      const f = list[i];
      const hex = FAULT_COLORS[f.kind] || 0xf87171;
      const sevScale = f.severity === 'critical' ? 1.25 : 0.9;
      col.setHex(hex);

      pos.set(f.x, f.y + 0.35, f.z);
      quat.identity();
      scl.set(sevScale, sevScale, sevScale);
      m4.compose(pos, quat, scl);
      pinInst.setMatrixAt(i, m4);
      pinInst.setColorAt(i, col);

      pos.set(f.x, f.y + 0.28, f.z);
      scl.set(sevScale, 1, sevScale);
      m4.compose(pos, quat, scl);
      ringInst.setMatrixAt(i, m4);
      ringInst.setColorAt(i, col);
    }
    pinInst.count = count;
    ringInst.count = count;
    pinInst.instanceMatrix.needsUpdate = true;
    ringInst.instanceMatrix.needsUpdate = true;
    if (pinInst.instanceColor) pinInst.instanceColor.needsUpdate = true;
    if (ringInst.instanceColor) ringInst.instanceColor.needsUpdate = true;
  }

  function setHotspots(hotspots) {
    const list = Array.isArray(hotspots) ? hotspots : [];
    const count = Math.min(MAX_JAMS, list.length);
    for (let i = 0; i < count; i++) {
      const h = list[i];
      const s = Math.min(2.0, 0.85 + (h.stuckEvents || 1) * 0.18);
      pos.set(h.x, h.y + 0.3, h.z);
      quat.identity();
      scl.set(s, s, s);
      m4.compose(pos, quat, scl);
      jamInst.setMatrixAt(i, m4);
    }
    jamInst.count = count;
    jamInst.instanceMatrix.needsUpdate = true;
  }

  function setHighlightedFault(f) {
    if (!f) { focusHalo.visible = false; return; }
    focusHalo.position.set(f.x, f.y + 0.42, f.z);
    focusHalo.material.color.setHex(FAULT_COLORS[f.kind] || 0xffffff);
    focusHalo.visible = true;
  }

  function setVisible(v) {
    group.visible = Boolean(v);
  }

  function clear() {
    pinInst.count = 0;
    ringInst.count = 0;
    jamInst.count = 0;
    focusHalo.visible = false;
  }

  return { group, setAudit, setHotspots, setHighlightedFault, setVisible, clear };
}

export async function fetchRoadMeshZrm1(THREE, seedId, x, z, radius) {
  const qs = `x=${Math.round(x)}&z=${Math.round(z)}&r=${Math.round(radius || 850)}&t=${Date.now()}`;
  const res = await fetch('/api/game-sim/' + encodeURIComponent(seedId) + '/road-mesh.bin?' + qs, { cache: 'no-store' });
  if (!res.ok) return null;
  return decodeRoadMeshZrm1(THREE, await res.arrayBuffer());
}

export function createRoadQaClient(st, vp, panels, getCsrf, stepNow) {
  let pollTimer = null;
  let lastStamp = null;
  let lastAudit = null;
  let lastProbe = null;
  let activeFilter = 'all';
  let lastMeshCenter = null;

  async function refreshRoadMesh(radius, cx, cz) {
    const t = vp.controls.target;
    const mx = Number.isFinite(cx) ? cx : t.x;
    const mz = Number.isFinite(cz) ? cz : t.z;
    const r = radius || 850;
    const stats = await vp.loadRealRoadMesh(st.seedId, mx, mz, r);
    lastMeshCenter = { x: mx, z: mz, r };
    panels.renderRoadAudit(lastAudit, stats);
    return stats;
  }

  async function ensureRoadMeshNear(x, z, radius) {
    const r = radius || 850;
    if (lastMeshCenter && Math.hypot(x - lastMeshCenter.x, z - lastMeshCenter.z) < lastMeshCenter.r * 0.55) return;
    await refreshRoadMesh(r, x, z);
  }

  async function runRoadAudit(radius) {
    const t = vp.controls.target;
    const qs = `x=${t.x.toFixed(1)}&z=${t.z.toFixed(1)}&r=${Math.round(radius || 900)}`;
    const r = await fetch('/api/game-sim/' + encodeURIComponent(st.seedId) + '/road-audit?' + qs, { cache: 'no-store' });
    if (!r.ok) return null;
    lastAudit = await r.json();
    vp.setRoadAudit(lastAudit, activeFilter);
    panels.renderRoadAudit(lastAudit, vp.getRoadMeshStats());
    return lastAudit;
  }

  async function runRoadProbe(ticks, radius) {
    panels.setRoadStampStatus('Probing...', 'warn');
    const tok = await getCsrf();
    const t = vp.controls.target;
    const r = await fetch('/api/game-sim/' + encodeURIComponent(st.seedId) + '/road-probe', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'X-Orch-Token': tok },
      body: JSON.stringify({ focusX: t.x, focusZ: t.z, radiusM: radius || 680, ticks: ticks || 2400 })
    });
    if (!r.ok) { panels.setRoadStampStatus('Probe err', 'err'); return null; }
    lastProbe = await r.json();
    vp.setRoadHotspots(lastProbe.hotspots || []);
    panels.renderRoadProbe(lastProbe);
    panels.setRoadStampStatus('Live', 'ok');
    return lastProbe;
  }

  async function fetchStamp() {
    const r = await fetch('/api/game-sim/' + encodeURIComponent(st.seedId) + '/stamp', { cache: 'no-store' });
    if (!r.ok) return null;
    const j = await r.json();
    return j && j.ok ? j.stamp : null;
  }

  async function reloadSeedNow() {
    panels.setRoadStampStatus('Reloading...', 'warn');
    const tok = await getCsrf();
    const r = await fetch('/api/game-sim/' + encodeURIComponent(st.seedId) + '/reload', {
      method: 'POST', headers: { 'X-Orch-Token': tok }
    });
    if (r.ok) {
      const j = await r.json();
      if (j && j.stamp) lastStamp = j.stamp;
    }
    await vp.reloadSeedPreservingCamera(st.seedId);
    await Promise.all([refreshRoadMesh(850), runRoadAudit(900)]);
    panels.setRoadStampStatus('Reloaded', 'ok');
    stepNow(1);
    return { stamp: lastStamp, audit: lastAudit };
  }

  function setAutoReload(enabled) {
    if (pollTimer) { clearInterval(pollTimer); pollTimer = null; }
    if (!enabled) { panels.setRoadStampStatus('Live', 'ok'); return; }
    panels.setRoadStampStatus('Watching', 'ok');
    fetchStamp().then(s => { if (s) lastStamp = s; });
    pollTimer = setInterval(async () => {
      try {
        const s = await fetchStamp();
        if (s && lastStamp && s !== lastStamp) { lastStamp = s; await reloadSeedNow(); }
        else if (s && !lastStamp) lastStamp = s;
      } catch { }
    }, 2500);
  }

  function setFaultFilter(kind) {
    activeFilter = kind || 'all';
    if (lastAudit) vp.setRoadAudit(lastAudit, activeFilter);
  }

  return {
    refreshRoadMesh, ensureRoadMeshNear, runRoadAudit, runRoadProbe, reloadSeedNow, setAutoReload, setFaultFilter,
    initSeed: async () => {
      lastStamp = await fetchStamp();
      await Promise.all([refreshRoadMesh(850), runRoadAudit(900)]);
    },
    getReports: () => ({ audit: lastAudit, probe: lastProbe, mesh: vp.getRoadMeshStats() })
  };
}

