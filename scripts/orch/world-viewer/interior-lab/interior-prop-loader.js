/* interior-prop-loader.js - Real game-ready FBX prop loader for Zombera Interior Lab.
   Streams /api/props/item/{id} detail + /fbx + PBR textures/shared-materials from :8790,
   intercepts embedded FBX relative texture URLs (0 HTTP 404s!), reconstructs native
   ES-module THREE meshes with crisp studio PBR readability, normalizes scale/grounding,
   canonicalizes front +Z orientation, and measures flatTopY, seatY, seatFrontZ & mattressY. */

import { stripIvPoleIdleLoop, measurePosScreenFace } from './interior-prop-dressing.js';

const DEG2RAD = Math.PI / 180;
const TINY_PNG_DATA_URI = 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAAC0lEQVR42mP4DwQACfsD/fteaysAAAAASUVORK5CYII=';

function pickTexUrl(textures, rx, width = 512) {
  const hit = (textures || []).find(t => rx.test(String(t.file || '')));
  if (!hit || !hit.url) return null;
  const sep = hit.url.includes('?') ? '&' : '?';
  return hit.url + sep + 'w=' + width;
}

function loadTex(THREE, loader, url, isColor) {
  if (!url) return Promise.resolve(null);
  return new Promise(resolve => {
    loader.load(url, tex => {
      if (isColor && THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
      tex.wrapS = THREE.RepeatWrapping;
      tex.wrapT = THREE.RepeatWrapping;
      tex.anisotropy = 4;
      tex.needsUpdate = true;
      resolve(tex);
    }, undefined, () => resolve(null));
  });
}

function extractColorFromMat(mat) {
  if (mat && mat.color && Number.isFinite(mat.color.r)) {
    const r = Math.min(1, Math.max(0.18, mat.color.r));
    const g = Math.min(1, Math.max(0.18, mat.color.g));
    const b = Math.min(1, Math.max(0.18, mat.color.b));
    return (Math.round(r * 255) << 16) | (Math.round(g * 255) << 8) | Math.round(b * 255);
  }
  return 0xcbd5e1;
}

function createSilentFbxManager() {
  if (!window.OrchEngine || !window.OrchEngine.LoadingManager) return undefined;
  const mgr = new window.OrchEngine.LoadingManager();
  // Suppress spurious relative texture fetches from FBXLoader; real PBR maps are bound natively below.
  mgr.setURLModifier(url => {
    if (String(url || '').startsWith('data:') || String(url || '').startsWith('blob:')) return url;
    return TINY_PNG_DATA_URI;
  });
  return mgr;
}

function convertOrchFbxToNativeGroup(THREE, fbxObj, pbrMaps, sharedMats, role) {
  fbxObj.updateMatrixWorld(true);
  const group = new THREE.Group();
  let totalTris = 0;
  let meshCount = 0;

  const sharedByName = new Map();
  for (const sm of sharedMats || []) {
    if (sm && sm.source) sharedByName.set(String(sm.source).toLowerCase(), sm);
  }

  const isHardware = role === 'tabletop' || role === 'monitor' || role === 'tv' || role === 'vitals' || role === 'pos';

  fbxObj.traverse(node => {
    if (!node.isMesh || !node.geometry) return;
    const srcGeo = node.geometry;
    const pos = srcGeo.attributes && srcGeo.attributes.position;
    if (!pos || pos.count < 3) return;

    const norm = srcGeo.attributes && srcGeo.attributes.normal;
    const uv = srcGeo.attributes && srcGeo.attributes.uv;
    const idx = srcGeo.index;
    const m = node.matrixWorld.elements;

    const nPos = new Float32Array(pos.count * 3);
    const nNorm = new Float32Array(pos.count * 3);
    const nUv = uv ? new Float32Array(pos.count * 2) : null;

    const m3 = new THREE.Matrix3().set(
      m[0], m[4], m[8],
      m[1], m[5], m[9],
      m[2], m[6], m[10]
    );
    const normMat = new THREE.Matrix3().getNormalMatrix(new THREE.Matrix4().setFromMatrix3(m3));
    const nm = normMat.elements;

    for (let i = 0; i < pos.count; i++) {
      const vx = pos.getX(i), vy = pos.getY(i), vz = pos.getZ(i);
      nPos[i * 3] = m[0] * vx + m[4] * vy + m[8] * vz + m[12];
      nPos[i * 3 + 1] = m[1] * vx + m[5] * vy + m[9] * vz + m[13];
      nPos[i * 3 + 2] = m[2] * vx + m[6] * vy + m[10] * vz + m[14];
      if (norm) {
        const nx = norm.getX(i), ny = norm.getY(i), nz = norm.getZ(i);
        const wnx = nm[0] * nx + nm[3] * ny + nm[6] * nz;
        const wny = nm[1] * nx + nm[4] * ny + nm[7] * nz;
        const wnz = nm[2] * nx + nm[5] * ny + nm[8] * nz;
        const len = Math.hypot(wnx, wny, wnz) || 1;
        nNorm[i * 3] = wnx / len;
        nNorm[i * 3 + 1] = wny / len;
        nNorm[i * 3 + 2] = wnz / len;
      } else {
        nNorm[i * 3 + 1] = 1;
      }
      if (nUv) {
        nUv[i * 2] = uv.getX(i);
        nUv[i * 2 + 1] = uv.getY(i);
      }
    }

    const geo = new THREE.BufferGeometry();
    geo.setAttribute('position', new THREE.BufferAttribute(nPos, 3));
    geo.setAttribute('normal', new THREE.BufferAttribute(nNorm, 3));
    if (nUv) geo.setAttribute('uv', new THREE.BufferAttribute(nUv, 2));
    if (idx) {
      const arr = idx.count > 65535 ? new Uint32Array(idx.count) : new Uint16Array(idx.count);
      for (let i = 0; i < idx.count; i++) arr[i] = idx.getX(i);
      geo.setIndex(new THREE.BufferAttribute(arr, 1));
      totalTris += Math.floor(idx.count / 3);
    } else {
      totalTris += Math.floor(pos.count / 3);
    }
    if (!norm) geo.computeVertexNormals();

    const srcMat = Array.isArray(node.material) ? node.material[0] : node.material;
    const srcName = String(srcMat?.name || '').toLowerCase();
    const smHit = sharedByName.get(srcName);

    const isFabric = role === 'sofa' || role === 'bed' || role === 'rug';
    const isSofa = role === 'sofa';
    const matCfg = {
      color: pbrMaps.baseColor ? 0xffffff : extractColorFromMat(srcMat),
      roughness: isHardware ? 0.50 : (isSofa ? 0.96 : (isFabric ? 0.93 : 0.72)),
      metalness: isHardware ? 0.16 : (isFabric ? 0.0 : 0.08),
      envMapIntensity: isHardware ? 1.25 : (isSofa ? 0.15 : (isFabric ? 0.35 : 0.85))
    };
    if (isHardware) {
      // Subtle lift so charcoal POS housings, bezels, keypads, and stands separate cleanly
      matCfg.emissive = new THREE.Color(0x1b2330);
      matCfg.emissiveIntensity = 0.24;
    }
    if (pbrMaps.baseColor) matCfg.map = pbrMaps.baseColor;
    else if (smHit && Array.isArray(smHit.tintRgb) && smHit.tintRgb.length >= 3) {
      matCfg.color = (smHit.tintRgb[0] << 16) | (smHit.tintRgb[1] << 8) | smHit.tintRgb[2];
    }
    // Strip glossy crease roughnessMap & puckered normalMap on upholstered sofas for soft uniform matte cloth
    if (pbrMaps.normal && !isSofa) matCfg.normalMap = pbrMaps.normal;
    if (pbrMaps.roughness && !isFabric) matCfg.roughnessMap = pbrMaps.roughness;

    const mat = new THREE.MeshStandardMaterial(matCfg);
    const mesh = new THREE.Mesh(geo, mat);
    mesh.castShadow = true;
    mesh.receiveShadow = true;
    group.add(mesh);
    meshCount++;
  });

  return meshCount > 0 ? { group, totalTris, meshCount } : null;
}

function measureGroupBox(THREE, group) {
  group.updateMatrixWorld(true);
  const box = new THREE.Box3().setFromObject(group);
  const size = new THREE.Vector3();
  const center = new THREE.Vector3();
  box.getSize(size);
  box.getCenter(center);
  return { box, size, center };
}

function bakeTransformIntoGeometries(THREE, group, matrix) {
  group.traverse(n => {
    if (!n.isMesh || !n.geometry) return;
    n.geometry.applyMatrix4(matrix);
    n.geometry.computeBoundingBox();
    n.geometry.computeBoundingSphere();
  });
}

function computeHighVertexMeanXZ(group, heightY) {
  let sumX = 0, sumZ = 0, count = 0;
  const threshold = heightY * 0.66;
  group.traverse(n => {
    if (!n.isMesh || !n.geometry?.attributes?.position) return;
    const pos = n.geometry.attributes.position;
    for (let i = 0; i < pos.count; i++) {
      if (pos.getY(i) >= threshold) {
        sumX += pos.getX(i);
        sumZ += pos.getZ(i);
        count++;
      }
    }
  });
  return count > 0 ? { x: sumX / count, z: sumZ / count } : { x: 0, z: 0 };
}

function computeLowerPanelMeanZ(group, heightY) {
  let sumZ = 0, count = 0;
  const lo = heightY * 0.15, hi = heightY * 0.72;
  group.traverse(n => {
    if (!n.isMesh || !n.geometry?.attributes?.position) return;
    const pos = n.geometry.attributes.position;
    for (let i = 0; i < pos.count; i++) {
      const vy = pos.getY(i);
      if (vy >= lo && vy <= hi) { sumZ += pos.getZ(i); count++; }
    }
  });
  return count > 0 ? (sumZ / count) : 0;
}

function quantile(sorted, q) {
  if (!sorted.length) return null;
  const idx = Math.max(0, Math.min(sorted.length - 1, Math.floor(sorted.length * q)));
  return sorted[idx];
}

function measureFunctionalSurfaces(group, size, role, hasOverlay) {
  const flatTopYs = [];
  const seatYs = [];
  const mattressYs = [];
  const hx = size.x * 0.5;
  const hz = size.z * 0.5;
  let seatFrontMaxZ = -Infinity;

  group.traverse(n => {
    if (!n.isMesh || !n.geometry?.attributes?.position) return;
    const pos = n.geometry.attributes.position;
    const norm = n.geometry.attributes.normal;
    for (let i = 0; i < pos.count; i++) {
      const vx = pos.getX(i), vy = pos.getY(i), vz = pos.getZ(i);
      const ny = norm ? norm.getY(i) : 1;

      if ((role === 'sofa' || role === 'chair') &&
          Math.abs(vx) <= hx * 0.55 && vy >= 0.14 && vy <= 0.58 && vz > seatFrontMaxZ) {
        seatFrontMaxZ = vz;
      }
      if (ny < 0.62) continue;
      if (Math.abs(vx) <= hx * 0.65 && Math.abs(vz) <= hz * 0.65 && vy >= size.y * 0.55) {
        flatTopYs.push(vy);
      }
      if ((role === 'sofa' || role === 'chair') &&
          Math.abs(vx) <= hx * 0.55 && vz >= -hz * 0.20 && vz <= hz * 0.72 &&
          vy >= 0.24 && vy <= 0.58) {
        seatYs.push(vy);
      }
      if (role === 'bed' &&
          Math.abs(vx) <= hx * 0.65 && vz >= -hz * 0.25 && vz <= hz * 0.80 &&
          vy >= 0.28 && vy <= 0.78) {
        mattressYs.push(vy);
      }
    }
  });

  flatTopYs.sort((a, b) => a - b);
  seatYs.sort((a, b) => a - b);
  mattressYs.sort((a, b) => a - b);

  const flatTopY = quantile(flatTopYs, 0.72) ?? size.y;
  const seatY = quantile(seatYs, 0.72) ?? Math.min(0.46, Math.max(0.38, size.y * 0.46));
  const mattressY = quantile(mattressYs, 0.78) ?? Math.min(0.62, Math.max(0.44, size.y * 0.54));
  const seatFrontZ = Number.isFinite(seatFrontMaxZ) ? Math.min(hz, Math.max(hz * 0.65, seatFrontMaxZ)) : hz * 0.92;

  // Measure usable XZ bounds at the flatTopY support plane so tabletop props never overhang narrow ledges
  let tMinX = Infinity, tMaxX = -Infinity, tMinZ = Infinity, tMaxZ = -Infinity;
  let sMinX = Infinity, sMaxX = -Infinity, sMinY = Infinity, sMaxY = -Infinity, sMaxZ = -Infinity;
  group.traverse(n => {
    if (!n.isMesh || !n.geometry?.attributes?.position) return;
    const pos = n.geometry.attributes.position;
    for (let i = 0; i < pos.count; i++) {
      const vx = pos.getX(i), vy = pos.getY(i), vz = pos.getZ(i);
      if (Math.abs(vy - flatTopY) <= 0.05) {
        if (vx < tMinX) tMinX = vx; if (vx > tMaxX) tMaxX = vx;
        if (vz < tMinZ) tMinZ = vz; if (vz > tMaxZ) tMaxZ = vz;
      }
      const isMonitorFace = role === 'monitor' && vy >= size.y * 0.28;
      const isTvFace = role === 'tv' && Math.abs(vx) > hx * 0.35 && vy >= size.y * 0.08;
      const isVitalsFace = role === 'vitals' && vy >= size.y * 0.20 && vy <= size.y * 0.88;
      const isCoolerFace = role === 'cooler' && hasOverlay && vy >= size.y * 0.03 && vy <= size.y * 0.97;
      if (isMonitorFace || isTvFace || isVitalsFace || isCoolerFace) {
        if (vx < sMinX) sMinX = vx; if (vx > sMaxX) sMaxX = vx;
        if (vy < sMinY) sMinY = vy; if (vy > sMaxY) sMaxY = vy;
        if (vz > sMaxZ) sMaxZ = vz;
      }
    }
  });
  const flatTopBounds = isFinite(tMinX)
    ? { minX: +tMinX.toFixed(3), maxX: +tMaxX.toFixed(3), minZ: +tMinZ.toFixed(3), maxZ: +tMaxZ.toFixed(3) }
    : { minX: +(-hx).toFixed(3), maxX: +hx.toFixed(3), minZ: +(-hz).toFixed(3), maxZ: +hz.toFixed(3) };
  const wantsScreenFace = role === 'monitor' || role === 'tv' || role === 'vitals' || (role === 'cooler' && hasOverlay);
  const screenFace = role === 'pos'
    ? measurePosScreenFace(group, size)
    : ((wantsScreenFace && isFinite(sMinX))
      ? { w: +(sMaxX - sMinX).toFixed(3), h: +(sMaxY - sMinY).toFixed(3), cx: +((sMinX + sMaxX) * 0.5).toFixed(3), cy: +((sMinY + sMaxY) * 0.5).toFixed(3), frontZ: +sMaxZ.toFixed(3) }
      : null);

  return {
    topY: +size.y.toFixed(3),
    flatTopY: +Math.min(size.y, Math.max(0.25, flatTopY)).toFixed(3),
    flatTopBounds,
    screenFace,
    seatY: +seatY.toFixed(3),
    seatFrontZ: +seatFrontZ.toFixed(3),
    mattressY: +mattressY.toFixed(3)
  };
}

function normalizeAndCanonicalize(THREE, group, detail, spec) {
  let m = measureGroupBox(THREE, group);
  const curMax = Math.max(m.size.x, m.size.y, m.size.z, 1e-4);

  const wantArr = Array.isArray(detail?.sizeM) && detail.sizeM.length >= 3
    ? detail.sizeM.map(Number)
    : (spec?.fallbackSize || []);
  const wantMax = wantArr.length >= 3 ? Math.max(...wantArr) : 0;
  if (wantMax > 0.05 && (curMax > wantMax * 2.8 || curMax < wantMax * 0.35)) {
    const s = wantMax / curMax;
    bakeTransformIntoGeometries(THREE, group, new THREE.Matrix4().makeScale(s, s, s));
    m = measureGroupBox(THREE, group);
  }

  bakeTransformIntoGeometries(
    THREE, group,
    new THREE.Matrix4().makeTranslation(-m.center.x, -m.box.min.y, -m.center.z)
  );
  m = measureGroupBox(THREE, group);

  let autoYawDeg = 0;
  if (spec?.alignMode === 'wideX' && m.size.z > m.size.x * 1.12) autoYawDeg += 90;
  else if (spec?.alignMode === 'longZ' && m.size.x > m.size.z * 1.12) autoYawDeg += 90;
  if (autoYawDeg !== 0) {
    bakeTransformIntoGeometries(THREE, group, new THREE.Matrix4().makeRotationY(autoYawDeg * DEG2RAD));
    m = measureGroupBox(THREE, group);
  }

  if (spec?.backHigh) {
    const high = computeHighVertexMeanXZ(group, m.size.y);
    let backFixDeg = 0;
    if (spec?.role === 'chair' && Math.abs(high.x) > Math.abs(high.z) * 1.35 && Math.abs(high.x) > m.size.x * 0.04) {
      backFixDeg = high.x > 0 ? 90 : -90;
    } else if (high.z > m.size.z * 0.04) {
      backFixDeg = 180;
    }
    if (backFixDeg !== 0) {
      bakeTransformIntoGeometries(THREE, group, new THREE.Matrix4().makeRotationY(backFixDeg * DEG2RAD));
      autoYawDeg = (autoYawDeg + backFixDeg + 360) % 360;
      m = measureGroupBox(THREE, group);
    }
  }
  if (spec?.modestyFront) {
    // Orient solid modesty panel toward +Z (customer side) and open knee/clerk side toward -Z
    const lowZ = computeLowerPanelMeanZ(group, m.size.y);
    if (lowZ < -m.size.z * 0.03) {
      bakeTransformIntoGeometries(THREE, group, new THREE.Matrix4().makeRotationY(Math.PI));
      autoYawDeg = (autoYawDeg + 180) % 360;
      m = measureGroupBox(THREE, group);
    }
  }

  const manualYaw = Number(spec?.yawOffsetDeg || 0);
  if (manualYaw !== 0) {
    bakeTransformIntoGeometries(THREE, group, new THREE.Matrix4().makeRotationY(manualYaw * DEG2RAD));
    m = measureGroupBox(THREE, group);
  }
  const scaleX = Number(spec?.scaleX || 1);
  const scaleY = Number(spec?.scaleY || 1);
  const scaleZ = Number(spec?.scaleZ || 1);
  if ((scaleX > 0.2 && Math.abs(scaleX - 1) > 1e-3) || (scaleY > 0.2 && Math.abs(scaleY - 1) > 1e-3) || (scaleZ > 0.2 && Math.abs(scaleZ - 1) > 1e-3)) {
    bakeTransformIntoGeometries(THREE, group, new THREE.Matrix4().makeScale(scaleX, scaleY, scaleZ));
    m = measureGroupBox(THREE, group);
  }

  bakeTransformIntoGeometries(
    THREE, group,
    new THREE.Matrix4().makeTranslation(-m.center.x, -m.box.min.y, -m.center.z)
  );
  m = measureGroupBox(THREE, group);
  const surfaces = measureFunctionalSurfaces(group, m.size, spec?.role || 'prop', Boolean(spec?.screenUi));
  if (spec?.stripIdleIvLoop) {
    surfaces.ivDripOrigin = stripIvPoleIdleLoop(THREE, group, m.size);
    m = measureGroupBox(THREE, group);
  }
  return {
    size: { x: +m.size.x.toFixed(3), y: +m.size.y.toFixed(3), z: +m.size.z.toFixed(3) },
    surfaces,
    autoYawDeg
  };
}

export function createInteriorPropLoader(THREE) {
  const texLoader = new THREE.TextureLoader();
  const cache = new Map();
  const failedIds = [];
  let loadedCount = 0;

  async function loadTemplate(propKey, spec) {
    const id = spec.id;
    const [detailRes, fbxRes] = await Promise.all([
      fetch('/api/props/item/' + encodeURIComponent(id)),
      fetch('/api/props/item/' + encodeURIComponent(id) + '/fbx')
    ]);
    if (!detailRes.ok || !fbxRes.ok) {
      failedIds.push(`${id} (detail:${detailRes.status}, fbx:${fbxRes.status})`);
      throw new Error(`Prop fetch failed for ${id}`);
    }
    const [detail, fbxBuf] = await Promise.all([detailRes.json(), fbxRes.arrayBuffer()]);
    if (!window.OrchEngine || !window.OrchEngine.FBXLoader) {
      failedIds.push(`${id} (OrchEngine.FBXLoader missing)`);
      throw new Error('window.OrchEngine.FBXLoader is unavailable');
    }

    const baseW = (spec.role === 'shelf' || spec.role === 'bed') ? 1024 : 512;
    const baseTexUrl = pickTexUrl(detail.textures, /basecolor|albedo|diffuse|_1_/i, baseW);
    const normTexUrl = pickTexUrl(detail.textures, /normal|_2_/i, 512);
    const roughTexUrl = pickTexUrl(detail.textures, /roughness|_3_/i, 512);
    const sharedFallbackUrl = !baseTexUrl && detail.sharedMaterials?.[0]?.albedoUrl
      ? detail.sharedMaterials[0].albedoUrl + '?w=512'
      : null;

    const [baseColor, normal, roughness] = await Promise.all([
      loadTex(THREE, texLoader, baseTexUrl || sharedFallbackUrl, true),
      loadTex(THREE, texLoader, normTexUrl, false),
      loadTex(THREE, texLoader, roughTexUrl, false)
    ]);

    const loader = new window.OrchEngine.FBXLoader(createSilentFbxManager());
    const fbxObj = loader.parse(fbxBuf, '');
    const converted = convertOrchFbxToNativeGroup(
      THREE, fbxObj, { baseColor, normal, roughness }, detail.sharedMaterials, spec.role || 'prop'
    );
    if (!converted) {
      failedIds.push(`${id} (0 meshes after FBX parse)`);
      throw new Error(`Empty FBX mesh for ${id}`);
    }

    const meta = normalizeAndCanonicalize(THREE, converted.group, detail, spec);
    loadedCount++;
    return {
      propKey,
      id,
      assetName: detail.assetName || id,
      role: spec.role || 'prop',
      template: converted.group,
      size: meta.size,
      surfaces: meta.surfaces,
      autoYawDeg: meta.autoYawDeg,
      tris: converted.totalTris,
      anchors: spec.anchors || [],
      screenUi: spec.screenUi || null,
      crispHeadboard: Boolean(spec.crispHeadboard),
      hasTexture: Boolean(baseColor)
    };
  }

  function getTemplate(propKey, spec) {
    const key = `${propKey}::${spec.id}`;
    if (!cache.has(key)) cache.set(key, loadTemplate(propKey, spec));
    return cache.get(key);
  }

  function instantiate(tpl) {
    const inst = tpl.template.clone(true);
    inst.name = `prop:${tpl.propKey}:${tpl.id}`;
    return inst;
  }

  async function preloadKeys(propKeys, propCatalog) {
    const uniq = Array.from(new Set(propKeys)).filter(k => propCatalog[k]);
    const results = await Promise.allSettled(uniq.map(k => getTemplate(k, propCatalog[k])));
    const map = new Map();
    for (let i = 0; i < uniq.length; i++) {
      if (results[i].status === 'fulfilled') map.set(uniq[i], results[i].value);
    }
    return map;
  }

  return {
    getTemplate, preloadKeys, instantiate,
    getStats: () => ({ loadedCount, failedIds: [...failedIds] }),
    resetStats: () => { failedIds.length = 0; }
  };
}
