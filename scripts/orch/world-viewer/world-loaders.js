/* world-loaders.js - Binary world layer decoders & instanced Three.js builders.
   Decodes ZWT1 terrain, ZWR1 roads, ZWB1 buildings, ZWL1 lots in milliseconds without JSON.parse. */

import { smoothCoastalHeights, buildWaterAlphaTex } from './coastal-shore-sculpt.js';
import { createRoadCutoutUniforms, attachRoadRibbonCutout, resolveRoadCoverage, syncRoadRibbonCutout } from './road-ribbon-cutout.js';

export { smoothCoastalHeights, resolveRoadCoverage, syncRoadRibbonCutout };

export function decodeTerrainBin(buf) {
  const dv = new DataView(buf);
  const magic = String.fromCharCode(dv.getUint8(0), dv.getUint8(1), dv.getUint8(2), dv.getUint8(3));
  if (magic !== 'ZWT1') throw new Error('Invalid terrain binary header: ' + magic);
  const W = dv.getUint32(4, true), H = dv.getUint32(8, true), cell = dv.getFloat32(12, true);
  const ox = dv.getFloat32(16, true), oz = dv.getFloat32(20, true), minY = dv.getFloat32(24, true), maxY = dv.getFloat32(28, true), seaLevel = dv.getFloat32(32, true);
  const hasWater = dv.getUint32(36, true) === 1, heights = new Float32Array(buf, 40, W * H);
  const waterMask = hasWater ? new Uint8Array(buf, 40 + W * H * 4, W * H) : null;
  return { W, H, cell, ox, oz, minY, maxY, seaLevel, heights, waterMask };
}

export function hAt(t, x, z) {
  if (!t) return 0;
  const fx = Math.min(Math.max((x - t.ox) / t.cell - 0.5, 0), t.W - 1.001), fz = Math.min(Math.max((z - t.oz) / t.cell - 0.5, 0), t.H - 1.001);
  const ix = Math.floor(fx), iz = Math.floor(fz), tx = fx - ix, tz = fz - iz, h = t.heights;
  const a = h[iz * t.W + ix], b = h[iz * t.W + ix + 1], c = h[(iz + 1) * t.W + ix], d = h[(iz + 1) * t.W + ix + 1];
  return (a * (1 - tx) + b * tx) * (1 - tz) + (c * (1 - tx) + d * tx) * tz;
}

export function slopePct(t, x, z) {
  if (!t) return 0;
  const d = t.cell;
  const gx = (hAt(t, x + d, z) - hAt(t, x - d, z)) / (2 * d);
  const gz = (hAt(t, x, z + d) - hAt(t, x, z - d)) / (2 * d);
  return Math.hypot(gx, gz) * 100;
}

export function isWaterAt(t, x, z) {
  if (!t || !t.waterMask) return false;
  const ix = Math.max(0, Math.min(t.W - 1, Math.round((x - t.ox) / t.cell - 0.5)));
  const iz = Math.max(0, Math.min(t.H - 1, Math.round((z - t.oz) / t.cell - 0.5)));
  return t.waterMask[iz * t.W + ix] > 0;
}

function elevationRamp(u) {
  const stops = [[0.0, 52, 82, 54], [0.25, 86, 114, 62], [0.52, 126, 128, 92], [0.78, 158, 154, 144], [1.0, 232, 238, 244]];
  const clamped = Math.min(Math.max(u, 0), 1);
  for (let i = 1; i < stops.length; i++) {
    if (clamped <= stops[i][0]) {
      const a = stops[i - 1], b = stops[i], k = (clamped - a[0]) / (b[0] - a[0] || 1);
      return [a[1] + (b[1] - a[1]) * k, a[2] + (b[2] - a[2]) * k, a[3] + (b[3] - a[3]) * k];
    }
  }
  return [232, 238, 244];
}

function paintTerrainColors(t, mode, outColors, sampleH) {
  const { W, H, cell, minY, maxY, seaLevel, waterMask } = t;
  const heights = sampleH || t.heights, ySpan = Math.max(maxY - minY, 1e-4);
  for (let j = 0; j < H; j++) {
    const j0 = Math.max(j - 1, 0), j1 = Math.min(j + 1, H - 1);
    for (let i = 0; i < W; i++) {
      const k = j * W + i, h = heights[k], i0 = Math.max(i - 1, 0), i1 = Math.min(i + 1, W - 1);
      const gx = (heights[j * W + i1] - heights[j * W + i0]) / (2 * cell);
      const gz = (heights[j1 * W + i] - heights[j0 * W + i]) / (2 * cell);
      const slope = Math.hypot(gx, gz);
      let r, g, b;
      if (mode === 'heat') {
        const s = Math.min(1, slope / 0.8);
        r = s < 0.5 ? 40 + s * 420 : 245; g = s < 0.5 ? 195 : Math.max(40, 200 - (s - 0.5) * 320); b = 65;
      } else if (mode === 'topo') {
        const c = elevationRamp((h - minY) / ySpan), contour = Math.abs(((h % 20) + 20) % 20) < 1.3 ? 0.55 : 1.0;
        r = c[0] * contour; g = c[1] * contour; b = c[2] * contour;
      } else {
        const c = elevationRamp((h - minY) / ySpan), rock = Math.min(0.78, slope * 0.65);
        r = c[0] * (1 - rock) + 114 * rock; g = c[1] * (1 - rock) + 106 * rock; b = c[2] * (1 - rock) + 96 * rock;
      }
      if (mode !== 'heat' && (h < seaLevel + 0.6 || (waterMask && waterMask[k] > 0))) {
        const wt = waterMask && waterMask[k] > 0 && h > seaLevel + 0.6 ? 0.65 : Math.min(1, Math.max(0, (seaLevel + 0.6 - h) / 1.4)) * 0.65;
        r = r * (1 - wt) + 24 * wt; g = g * (1 - wt) + 78 * wt; b = b * (1 - wt) + 122 * wt;
      }
      outColors[k * 3] = r / 255; outColors[k * 3 + 1] = g / 255; outColors[k * 3 + 2] = b / 255;
    }
  }
}

export function buildTerrainMesh(THREE, t) {
  const { W, H, cell, ox, oz, seaLevel, heights, waterMask } = t;
  const meshY = smoothCoastalHeights(heights, W, H, seaLevel, waterMask, 3, ox, oz, cell);
  const pos = new Float32Array(W * H * 3), col = new Float32Array(W * H * 3);
  for (let j = 0; j < H; j++) {
    const z = oz + (j + 0.5) * cell;
    for (let i = 0; i < W; i++) {
      const k = j * W + i;
      pos[k * 3] = ox + (i + 0.5) * cell; pos[k * 3 + 1] = meshY[k]; pos[k * 3 + 2] = z;
    }
  }
  paintTerrainColors(t, 'painted', col, meshY);

  const idx = new Uint32Array((W - 1) * (H - 1) * 6);
  let n = 0;
  for (let j = 0; j < H - 1; j++) {
    for (let i = 0; i < W - 1; i++) {
      const a = j * W + i, b = a + 1, c = a + W, d = c + 1;
      const hA = meshY[a], hB = meshY[b], hC = meshY[c], hD = meshY[d];
      if (Math.min(hA, hB, hC, hD) <= seaLevel + 2.5 && Math.max(hA, hB, hC, hD) >= seaLevel - 2.5 && Math.abs(hA - hD) < Math.abs(hB - hC)) {
        idx[n++] = a; idx[n++] = c; idx[n++] = d; idx[n++] = a; idx[n++] = d; idx[n++] = b;
      } else {
        idx[n++] = a; idx[n++] = c; idx[n++] = b; idx[n++] = b; idx[n++] = c; idx[n++] = d;
      }
    }
  }

  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.BufferAttribute(pos, 3));
  const uv = new Float32Array(W * H * 2);
  for (let k = 0; k < W * H; k++) { uv[k * 2] = ((k % W) + 0.5) / W; uv[k * 2 + 1] = (Math.floor(k / W) + 0.5) / H; }
  geo.setAttribute('uv', new THREE.BufferAttribute(uv, 2));
  const colorAttr = new THREE.BufferAttribute(col, 3);
  geo.setAttribute('color', colorAttr);
  geo.setIndex(new THREE.BufferAttribute(idx, 1));
  geo.computeVertexNormals();

  const mat = new THREE.MeshLambertMaterial({ vertexColors: true, wireframe: false });
  const mesh = new THREE.Mesh(geo, mat);
  mesh.name = 'terrain';

  const spanX = W * cell, spanZ = H * cell;
  const waterGeo = new THREE.PlaneGeometry(spanX, spanZ, 1, 1);
  waterGeo.rotateX(-Math.PI * 0.5);
  const alphaMap = buildWaterAlphaTex(THREE, meshY, W, H, seaLevel);
  const waterMat = new THREE.MeshLambertMaterial({
    color: 0x1d5f8f, transparent: true, opacity: alphaMap ? 0.82 : 0.72, depthWrite: false,
    alphaMap: alphaMap || null, polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1
  });
  const waterMesh = new THREE.Mesh(waterGeo, waterMat);
  waterMesh.position.set(ox + spanX * 0.5, seaLevel + 0.05, oz + spanZ * 0.5);
  waterMesh.name = 'water';

  let currentMode = 'painted', paintedTex = null;
  const applyTextureUrl = url => {
    if (!url) return;
    new THREE.TextureLoader().load(url, tex => {
      tex.colorSpace = THREE.SRGBColorSpace; tex.anisotropy = 8; paintedTex = tex;
      if (currentMode === 'painted') { mat.map = tex; mat.vertexColors = false; mat.color.setHex(0xffffff); mat.needsUpdate = true; }
    });
  };
  const setMode = mode => {
    if (mode === currentMode) return;
    currentMode = mode; mat.wireframe = (mode === 'wire');
    if (mode === 'painted' && paintedTex) {
      mat.map = paintedTex; mat.vertexColors = false; mat.color.setHex(0xffffff); mat.needsUpdate = true;
    } else if (mode !== 'wire') {
      mat.map = null; mat.vertexColors = true; mat.needsUpdate = true;
      paintTerrainColors(t, mode, colorAttr.array, meshY);
      colorAttr.needsUpdate = true;
    }
  };
  return { mesh, waterMesh, setMode, applyTextureUrl, tris: (W - 1) * (H - 1) * 2 };
}

export function buildRoadRibbonsGroup(THREE, buf) {
  const dv = new DataView(buf);
  const magic = String.fromCharCode(dv.getUint8(0), dv.getUint8(1), dv.getUint8(2), dv.getUint8(3));
  if (magic !== 'ZWR2') return buildRoadsGroup(THREE, buf);
  const count = dv.getUint32(4, true);
  const stride = dv.getUint32(8, true) || 8;
  const data = new Float32Array(buf, 12, count * stride);
  const group = new THREE.Group();
  group.name = 'roads-ribbons';

  const posByCls = [[], [], [], []];
  const edgeByCls = [[], [], [], []];
  const stripeVerts = [[], []]; // 0=highway yellow, 1=arterial white
  const roadSegs = [];
  const liftByCls = [0.24, 0.20, 0.17, 0.14];
  const colByCls = [0x242931, 0x2c333e, 0x353d48, 0x3e4652];
  const cutoutUniforms = createRoadCutoutUniforms(THREE);

  for (let i = 0; i < count; i++) {
    const o = i * stride;
    const x0 = data[o], y0 = data[o + 1], z0 = data[o + 2];
    const x1 = data[o + 3], y1 = data[o + 4], z1 = data[o + 5];
    const w = Math.max(2.5, data[o + 6] || 6);
    const cls = Math.min(3, Math.max(0, Math.round(data[o + 7])));
    const dx = x1 - x0, dz = z1 - z0;
    const len = Math.hypot(dx, dz);
    if (len < 0.05) continue;
    roadSegs.push(x0, z0, x1, z1, w * 0.5, cls);
    const visHalfW = w * 0.5 + 0.85;
    const nx = (-dz / len) * visHalfW, nz = (dx / len) * visHalfW;
    const l = liftByCls[cls];
    const ay = y0 + l, by = y1 + l;
    const dst = posByCls[cls], ed = edgeByCls[cls];
    dst.push(
      x0 - nx, ay, z0 - nz, x0 + nx, ay, z0 + nz, x1 + nx, by, z1 + nz,
      x0 - nx, ay, z0 - nz, x1 + nx, by, z1 + nz, x1 - nx, by, z1 - nz
    );
    ed.push(0, 1, 1, 0, 1, 0);
    if (cls <= 1) {
      stripeVerts[cls].push(x0, ay + 0.06, z0, x1, by + 0.06, z1);
    }
  }

  for (let c = 0; c < 4; c++) {
    if (!posByCls[c].length) continue;
    const geo = new THREE.BufferGeometry();
    geo.setAttribute('position', new THREE.Float32BufferAttribute(posByCls[c], 3));
    geo.setAttribute('aRoadEdge', new THREE.Float32BufferAttribute(edgeByCls[c], 1));
    geo.computeVertexNormals();
    const mat = attachRoadRibbonCutout(new THREE.MeshLambertMaterial({
      color: colByCls[c], side: THREE.DoubleSide,
      polygonOffset: true, polygonOffsetFactor: -(c + 2), polygonOffsetUnits: -(c + 2)
    }), cutoutUniforms, false);
    const mesh = new THREE.Mesh(geo, mat);
    mesh.renderOrder = 1;
    group.add(mesh);
  }
  const stripeCols = [0xd8b154, 0xc2cad6];
  for (let c = 0; c < 2; c++) {
    if (!stripeVerts[c].length) continue;
    const sGeo = new THREE.BufferGeometry();
    sGeo.setAttribute('position', new THREE.Float32BufferAttribute(stripeVerts[c], 3));
    const sMat = attachRoadRibbonCutout(new THREE.LineBasicMaterial({ color: stripeCols[c] }), cutoutUniforms, true);
    const lines = new THREE.LineSegments(sGeo, sMat);
    lines.renderOrder = 1;
    group.add(lines);
  }
  group.userData.roadCutoutUniforms = cutoutUniforms;
  group.userData.roadSegments = new Float32Array(roadSegs);
  group.userData.roadSegStride = 6;
  return { group, segTotal: count };
}

export function buildRoadsGroup(THREE, buf) {
  const dv = new DataView(buf);
  const magic = String.fromCharCode(dv.getUint8(0), dv.getUint8(1), dv.getUint8(2), dv.getUint8(3));
  if (magic !== 'ZWR1') throw new Error('Invalid roads binary header: ' + magic);
  const counts = [
    dv.getUint32(4, true),
    dv.getUint32(8, true),
    dv.getUint32(12, true),
    dv.getUint32(16, true)
  ];
  const colors = [0xe4ab42, 0xd4773e, 0xa2aab5, 0x768191];
  const names = ['Highway', 'Arterial', 'Collector', 'Local'];
  const group = new THREE.Group();
  group.name = 'roads';

  const sampleList = [];
  let byteOffset = 24;
  for (let c = 0; c < 4; c++) {
    const segCount = counts[c];
    if (segCount === 0) continue;
    const floats = new Float32Array(buf, byteOffset, segCount * 6);
    byteOffset += segCount * 6 * 4;

    const geo = new THREE.BufferGeometry();
    geo.setAttribute('position', new THREE.BufferAttribute(floats, 3));
    const mat = new THREE.LineBasicMaterial({ color: colors[c] });
    const lines = new THREE.LineSegments(geo, mat);
    lines.name = 'roads-' + names[c];
    group.add(lines);

    const strideSeg = c <= 1 ? 2 : 5;
    for (let s = 0; s < segCount; s += strideSeg) {
      const i = s * 6;
      const x0 = floats[i], y0 = floats[i + 1], z0 = floats[i + 2];
      const x1 = floats[i + 3], z1 = floats[i + 5];
      const yaw = Math.atan2(x1 - x0, z1 - z0);
      sampleList.push(x0, y0, z0, yaw);
    }
  }
  return { group, roadSamples: new Float32Array(sampleList), segTotal: counts[0] + counts[1] + counts[2] + counts[3] };
}

export function buildBuildingsMesh(THREE, buf) {
  const dv = new DataView(buf);
  const magic = String.fromCharCode(dv.getUint8(0), dv.getUint8(1), dv.getUint8(2), dv.getUint8(3));
  if (magic !== 'ZWB1' && magic !== 'ZWB2') throw new Error('Invalid buildings binary header: ' + magic);
  const count = dv.getUint32(4, true);
  const stride = Math.max(8, dv.getUint32(8, true) || (magic === 'ZWB2' ? 10 : 8));
  if (count === 0) {
    return { mesh: null, plinthMesh: null, rawData: new Float32Array(0), stride, centers: new Float32Array(0), count: 0, tris: 0 };
  }

  const data = new Float32Array(buf, 12, count * stride);
  const box = new THREE.BoxGeometry(1, 1, 1);
  const mat = new THREE.MeshLambertMaterial({ color: 0xffffff });
  const mesh = new THREE.InstancedMesh(box, mat, count);
  mesh.name = 'buildings';
  mesh.frustumCulled = false;

  const palette = [0xc2ac91, 0xd2a46c, 0x909ea8, 0xb693d6, 0x8bb6d0].map(c => new THREE.Color(c));
  const m4 = new THREE.Matrix4(), pos = new THREE.Vector3(), quat = new THREE.Quaternion(), scl = new THREE.Vector3(), yUp = new THREE.Vector3(0, 1, 0);
  const centers = new Float32Array(count * 4), plinthIdx = [];
  for (let i = 0; i < count; i++) {
    const o = i * stride, cx = data[o], y = data[o + 1], cz = data[o + 2], w = data[o + 3], d = data[o + 4], h = data[o + 5], yaw = data[o + 6];
    const dist = Math.abs(Math.round(data[o + 7])) % palette.length, plinth = stride >= 10 ? data[o + 9] : 0;
    pos.set(cx, y + h * 0.5, cz); quat.setFromAxisAngle(yUp, yaw); scl.set(w, h, d);
    mesh.setMatrixAt(i, m4.compose(pos, quat, scl)); mesh.setColorAt(i, palette[dist]);
    centers[i * 4] = cx; centers[i * 4 + 1] = y; centers[i * 4 + 2] = cz; centers[i * 4 + 3] = Math.max(w, d) * 0.5;
    if (plinth > 0.08) plinthIdx.push(i);
  }
  mesh.instanceMatrix.needsUpdate = true;
  if (mesh.instanceColor) mesh.instanceColor.needsUpdate = true;
  let plinthMesh = null;
  if (plinthIdx.length > 0) {
    plinthMesh = new THREE.InstancedMesh(box, new THREE.MeshLambertMaterial({ color: 0x6f7680 }), plinthIdx.length);
    plinthMesh.name = 'building-plinths'; plinthMesh.frustumCulled = false;
    for (let k = 0; k < plinthIdx.length; k++) {
      const o = plinthIdx[k] * stride, cx = data[o], y = data[o + 1], cz = data[o + 2], w = data[o + 3], d = data[o + 4], yaw = data[o + 6], pl = data[o + 9];
      pos.set(cx, y - pl * 0.5, cz); quat.setFromAxisAngle(yUp, yaw); scl.set(w, pl, d);
      plinthMesh.setMatrixAt(k, m4.compose(pos, quat, scl));
    }
    plinthMesh.instanceMatrix.needsUpdate = true;
    plinthMesh.userData.plinthIndices = plinthIdx;
  }
  return { mesh, plinthMesh, rawData: data, stride, centers, count, tris: (count + plinthIdx.length) * 12 };
}

export function buildLotsMesh(THREE, buf) {
  const dv = new DataView(buf);
  const magic = String.fromCharCode(dv.getUint8(0), dv.getUint8(1), dv.getUint8(2), dv.getUint8(3));
  if (magic !== 'ZWL1') throw new Error('Invalid lots binary header: ' + magic);
  const count = dv.getUint32(4, true);
  if (count === 0) return null;

  const data = new Float32Array(buf, 12, count * 5);
  const geo = new THREE.PlaneGeometry(1, 1);
  geo.rotateX(-Math.PI * 0.5);
  const mat = new THREE.MeshBasicMaterial({ color: 0xe6c86e, transparent: true, opacity: 0.28, depthWrite: false });
  const mesh = new THREE.InstancedMesh(geo, mat, count);
  mesh.name = 'lots';
  mesh.frustumCulled = false;

  const m4 = new THREE.Matrix4();
  const pos = new THREE.Vector3();
  const quat = new THREE.Quaternion();
  const scl = new THREE.Vector3();
  for (let i = 0; i < count; i++) {
    const o = i * 5;
    pos.set(data[o], data[o + 1] + 0.18, data[o + 2]);
    scl.set(data[o + 3], 1, data[o + 4]);
    m4.compose(pos, quat, scl);
    mesh.setMatrixAt(i, m4);
  }
  mesh.instanceMatrix.needsUpdate = true;
  mesh.userData.rawLots = data; mesh.userData.lotCount = count;
  return mesh;
}

function addPolySegments(THREE, parent, polylines, color, lift, t, is2d) {
  const verts = [];
  for (const item of polylines || []) {
    const pts = item.points || [];
    const fixedY = Number.isFinite(item.surfaceY) ? item.surfaceY : null;
    for (let i = 1; i < pts.length; i++) {
      const a = pts[i - 1], b = pts[i];
      if (!a || !b) continue;
      if (is2d) {
        const ax = +a[0], az = +a[1], bx = +b[0], bz = +b[1];
        const ay = (fixedY !== null ? fixedY : hAt(t, ax, az)) + lift;
        const by = (fixedY !== null ? fixedY : hAt(t, bx, bz)) + lift;
        verts.push(ax, ay, az, bx, by, bz);
      } else {
        verts.push(+a[0], (+a[1] || hAt(t, +a[0], +a[2])) + lift, +a[2],
          +b[0], (+b[1] || hAt(t, +b[0], +b[2])) + lift, +b[2]);
      }
    }
  }
  if (!verts.length) return;
  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.Float32BufferAttribute(verts, 3));
  parent.add(new THREE.LineSegments(geo, new THREE.LineBasicMaterial({ color })));
}

export function buildOverlaysGroup(THREE, overlays, t) {
  const waterways = new THREE.Group();
  waterways.name = 'waterways';
  addPolySegments(THREE, waterways, overlays.rivers, 0x2ec4e8, 0.8, t, true);
  addPolySegments(THREE, waterways, overlays.lakes, 0x38bdf8, 0.9, t, true);

  const infra = new THREE.Group();
  infra.name = 'infra';
  addPolySegments(THREE, infra, overlays.rail, 0xc084fc, 1.0, t, false);
  addPolySegments(THREE, infra, overlays.viaducts, 0xfbbf24, 1.2, t, false);

  const bridgeVerts = [];
  for (const br of overlays.bridges || []) {
    if (!br.a || !br.b) continue;
    const ax = +br.a[0], az = +br.a[2], bx = +br.b[0], bz = +br.b[2];
    const ay = Number.isFinite(br.a[1]) ? +br.a[1] : hAt(t, ax, az);
    const by = Number.isFinite(br.b[1]) ? +br.b[1] : hAt(t, bx, bz);
    bridgeVerts.push(ax, ay + 1.4, az, bx, by + 1.4, bz);
  }
  if (bridgeVerts.length) {
    const bGeo = new THREE.BufferGeometry();
    bGeo.setAttribute('position', new THREE.Float32BufferAttribute(bridgeVerts, 3));
    infra.add(new THREE.LineSegments(bGeo, new THREE.LineBasicMaterial({ color: 0xf8fafc })));
  }

  const sitesGroup = new THREE.Group();
  sitesGroup.name = 'sites';
  const sites = overlays.sites || [];
  if (sites.length) {
    const cone = new THREE.ConeGeometry(5.5, 18, 6);
    const mat = new THREE.MeshBasicMaterial({ color: 0xfbbf24, transparent: true, opacity: 0.42, depthWrite: false });
    const inst = new THREE.InstancedMesh(cone, mat, sites.length);
    const m4 = new THREE.Matrix4();
    const pos = new THREE.Vector3();
    const quat = new THREE.Quaternion();
    const scl = new THREE.Vector3(1, 1, 1);
    sites.forEach((s, i) => {
      const y = Number.isFinite(s.y) ? s.y : hAt(t, s.x, s.z);
      pos.set(s.x, y + 65, s.z);
      m4.compose(pos, quat, scl);
      inst.setMatrixAt(i, m4);
    });
    inst.instanceMatrix.needsUpdate = true;
    sitesGroup.add(inst);
  }

  return { waterways, infra, sitesGroup };
}
