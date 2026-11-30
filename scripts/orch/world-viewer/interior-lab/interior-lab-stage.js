/* interior-lab-stage.js - Procedural studio IBL environment map, powered-on clinical/office
   workstation screen textures, and contact-sheet stitcher for Zombera Interior Lab. */

function loadImg(src) {
  return new Promise(res => {
    const img = new Image();
    img.onload = () => res(img);
    img.onerror = () => res(img);
    img.src = src;
  });
}

export async function stitchSheetDataUrl(tiles, sheetTitle, gridMode = '2x2') {
  const is4x2 = gridMode === '4x2';
  const cols = is4x2 ? 4 : 2, rows = 2;
  const tw = is4x2 ? 480 : 960, th = is4x2 ? 360 : 540;
  const hdr = 30, titleH = 42;
  const canvas = document.createElement('canvas');
  canvas.width = cols * tw;
  canvas.height = titleH + rows * (th + hdr);
  const ctx = canvas.getContext('2d');
  ctx.fillStyle = '#0d1118';
  ctx.fillRect(0, 0, canvas.width, canvas.height);
  ctx.fillStyle = '#182131';
  ctx.fillRect(0, 0, canvas.width, titleH);
  ctx.fillStyle = '#f8fafc';
  ctx.font = 'bold 18px "Segoe UI", sans-serif';
  ctx.fillText(sheetTitle || 'Interior Layout QA Sheet', 16, 27);

  for (let i = 0; i < Math.min(cols * rows, tiles.length); i++) {
    const tile = tiles[i];
    const c = i % cols, r = Math.floor(i / cols);
    const x = c * tw, y = titleH + r * (th + hdr);
    ctx.fillStyle = '#111827';
    ctx.fillRect(x, y, tw, hdr);
    ctx.fillStyle = '#93c5fd';
    ctx.font = 'bold 13px Consolas, monospace';
    ctx.fillText(tile.label || `T${i}`, x + 10, y + 20, tw - 20);
    const img = await loadImg(tile.dataUrl);
    ctx.drawImage(img, x, y + hdr, tw, th);
    ctx.strokeStyle = '#334155';
    ctx.lineWidth = 2;
    ctx.strokeRect(x + 1, y + 1, tw - 2, th + hdr - 2);
  }
  return canvas.toDataURL('image/png');
}

export function buildStudioEnvironment(THREE, renderer) {
  const pmrem = new THREE.PMREMGenerator(renderer);
  const envScene = new THREE.Scene();
  envScene.background = new THREE.Color(0x2c3648);
  const panel = (w, h, color, pos, rot) => {
    const m = new THREE.Mesh(
      new THREE.PlaneGeometry(w, h),
      new THREE.MeshBasicMaterial({ color, side: THREE.DoubleSide })
    );
    m.position.set(...pos);
    m.rotation.set(...rot);
    envScene.add(m);
  };
  panel(18, 18, 0xffffff, [0, 9, 0], [Math.PI * 0.5, 0, 0]);
  panel(16, 8, 0xfff3dc, [9, 3.5, 6], [0, -Math.PI * 0.5, 0]);
  panel(16, 8, 0xdbeafe, [-9, 3.5, -6], [0, Math.PI * 0.5, 0]);
  panel(16, 8, 0xe2e8f0, [0, 3.5, 9], [0, Math.PI, 0]);
  const rt = pmrem.fromScene(envScene, 0.04);
  pmrem.dispose();
  return rt.texture;
}

export { createMonitorScreenMesh, createSurfaceOverlayMesh } from './interior-screen-overlays.js';
export { addDistinctBedroomFloors, addClinicArchitectureDetails, createExteriorStreetBackdrop } from './interior-scene-upgrades.js';

export function createCommercialFloorMaterial(THREE, variant = 'retail_tile') {
  if (typeof document === 'undefined') return null;
  const c = document.createElement('canvas');
  c.width = 512; c.height = 512;
  const ctx = c.getContext('2d');
  const isRetail = variant === 'retail_tile';

  if (isRetail) {
    // Crisp matte warm-slate commercial retail floor tiles (~55 cm beveled tiles, fine micro-grain)
    ctx.fillStyle = '#4e5560';
    ctx.fillRect(0, 0, 512, 512);
    const step = 128;
    const shades = ['#6a727e', '#656d79', '#6e7682', '#626a76'];
    for (let r = 0; r < 4; r++) {
      for (let col = 0; col < 4; col++) {
        const x = col * step, y = r * step;
        ctx.fillStyle = shades[(r * 3 + col) % shades.length];
        ctx.fillRect(x + 2, y + 2, step - 4, step - 4);
        ctx.fillStyle = 'rgba(255,255,255,0.05)';
        ctx.fillRect(x + 3, y + 3, step - 6, 4);
        ctx.fillRect(x + 3, y + 3, 4, step - 6);
      }
    }
    for (let i = 0; i < 1600; i++) {
      const px = (i * 97) % 512, py = (i * 193) % 512;
      ctx.fillStyle = i % 2 === 0 ? 'rgba(255,255,255,0.035)' : 'rgba(15,23,42,0.04)';
      ctx.fillRect(px, py, 2, 2);
    }
  } else {
    // Refined fine-weave charcoal-slate commercial office carpet tiles
    ctx.fillStyle = '#3c434f';
    ctx.fillRect(0, 0, 512, 512);
    const step = 128;
    for (let r = 0; r < 4; r++) {
      for (let col = 0; col < 4; col++) {
        const x = col * step, y = r * step;
        const alt = (r + col) % 2 === 0;
        ctx.fillStyle = alt ? '#474f5c' : '#434b58';
        ctx.fillRect(x + 1, y + 1, step - 2, step - 2);
        ctx.fillStyle = 'rgba(255,255,255,0.04)';
        for (let k = 4; k < step - 2; k += 4) {
          if (alt) ctx.fillRect(x + 2, y + k, step - 4, 1);
          else ctx.fillRect(x + k, y + 2, 1, step - 4);
        }
      }
    }
  }

  const tex = new THREE.CanvasTexture(c);
  tex.wrapS = THREE.RepeatWrapping;
  tex.wrapT = THREE.RepeatWrapping;
  if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = 8;
  tex.needsUpdate = true;

  return new THREE.MeshStandardMaterial({
    map: tex,
    roughness: isRetail ? 0.74 : 0.92,
    metalness: isRetail ? 0.04 : 0.0,
    envMapIntensity: isRetail ? 0.42 : 0.18
  });
}

export function createArchitecturalGlassMaterial(THREE, isClinic = false) {
  if (typeof document === 'undefined') return null;
  const c = document.createElement('canvas');
  c.width = 512; c.height = 512;
  const ctx = c.getContext('2d');

  if (isClinic) {
    // Clinic architectural glass: restrained sky tint top + frosted lower privacy glazing band
    const sky = ctx.createLinearGradient(0, 0, 0, 512);
    sky.addColorStop(0.00, '#86a9c8');
    sky.addColorStop(0.55, '#bdd1e1');
    sky.addColorStop(1.00, '#c6d4df');
    ctx.fillStyle = sky;
    ctx.fillRect(0, 0, 512, 512);
    const frostY = 296;
    const frost = ctx.createLinearGradient(0, frostY, 0, 512);
    frost.addColorStop(0, 'rgba(226, 236, 244, 0.90)');
    frost.addColorStop(1, 'rgba(210, 224, 235, 0.95)');
    ctx.fillStyle = frost;
    ctx.fillRect(0, frostY, 512, 512 - frostY);
    for (let i = 0; i < 1200; i++) {
      const px = (i * 89) % 512, py = frostY + ((i * 173) % (512 - frostY));
      ctx.fillStyle = i % 2 === 0 ? 'rgba(255,255,255,0.14)' : 'rgba(100,116,139,0.07)';
      ctx.fillRect(px, py, 2, 2);
    }
    ctx.fillStyle = 'rgba(255, 255, 255, 0.65)';
    ctx.fillRect(0, frostY, 512, 3);
  } else {
    // Restrained translucent retail/residential glazing: subtle soft top sheen only (NO diagonal stripes!)
    const sheen = ctx.createLinearGradient(0, 0, 0, 512);
    sheen.addColorStop(0.00, 'rgba(228, 240, 250, 0.52)');
    sheen.addColorStop(0.45, 'rgba(215, 230, 244, 0.28)');
    sheen.addColorStop(1.00, 'rgba(195, 212, 228, 0.36)');
    ctx.fillStyle = sheen;
    ctx.fillRect(0, 0, 512, 512);
  }
  ctx.strokeStyle = 'rgba(22, 32, 46, 0.24)';
  ctx.lineWidth = 10;
  ctx.strokeRect(5, 5, 502, 502);

  const tex = new THREE.CanvasTexture(c);
  if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = 4;
  tex.needsUpdate = true;

  return new THREE.MeshStandardMaterial({
    map: tex,
    emissiveMap: isClinic ? tex : null,
    emissive: isClinic ? 0xffffff : 0x000000,
    emissiveIntensity: isClinic ? 0.34 : 0.0,
    roughness: isClinic ? 0.22 : 0.08,
    metalness: isClinic ? 0.08 : 0.20,
    transparent: true,
    opacity: isClinic ? 0.90 : 0.30,
    depthWrite: isClinic,
    envMapIntensity: isClinic ? 0.85 : 0.55
  });
}

export function createInteriorCeilingCap(THREE, lw, ld, cutH = 2.22, ceilingH = 2.76) {
  const grp = new THREE.Group();
  grp.name = 'interior-closeup-ceiling';
  const ceilMat = new THREE.MeshStandardMaterial({
    color: 0xe6ebf0, emissive: 0xd2dae4, emissiveIntensity: 0.78,
    roughness: 0.94, metalness: 0.0, envMapIntensity: 0.14
  });
  const friezeMat = new THREE.MeshStandardMaterial({
    color: 0xdbe2ea, roughness: 0.92, metalness: 0.0, envMapIntensity: 0.14
  });

  // Top matte ceiling facing downward (-Y) above tall props (2.38 m coolers) and close-up cameras
  const ceiling = new THREE.Mesh(new THREE.PlaneGeometry(lw + 0.30, ld + 0.30), ceilMat);
  ceiling.rotation.x = Math.PI * 0.5;
  ceiling.position.y = ceilingH;
  ceiling.castShadow = false;
  ceiling.receiveShadow = false;
  grp.add(ceiling);

  // Inward-facing upper-wall plaster frieze [cutH..ceilingH] seals exterior cutaway tops above windows
  const fH = (ceilingH - cutH) + 0.04;
  const fY = cutH - 0.01 + fH * 0.5;
  const hx = lw * 0.5 - 0.095;
  const hz = ld * 0.5 - 0.095;
  const addWall = (w, x, z, ry) => {
    const m = new THREE.Mesh(new THREE.PlaneGeometry(w, fH), friezeMat);
    m.position.set(x, fY, z);
    m.rotation.y = ry;
    m.castShadow = false;
    m.receiveShadow = false;
    grp.add(m);
  };
  addWall(lw, 0, -hz, 0);              // North exterior wall inner face (+Z inward)
  addWall(lw, 0, hz, Math.PI);         // South exterior wall inner face (-Z inward)
  addWall(ld, -hx, 0, Math.PI * 0.5);  // West exterior wall inner face (+X inward)
  addWall(ld, hx, 0, -Math.PI * 0.5);  // East exterior wall inner face (-X inward)
  grp.visible = false;
  return grp;
}

export function createFineOakFloorMaterial(THREE) {
  if (typeof document === 'undefined') return null;
  const c = document.createElement('canvas');
  c.width = 512; c.height = 512;
  const ctx = c.getContext('2d');
  // 12 cohesive long staggered honey-oak planks per 2.2 m tile with soft hairline seams & subtle grain
  ctx.fillStyle = '#9b7750';
  ctx.fillRect(0, 0, 512, 512);
  const rows = 12, rh = 512 / rows;
  const tones = ['#b89166', '#b58d62', '#bc956a', '#b38b60', '#ba9368'];
  for (let r = 0; r < rows; r++) {
    const y = Math.round(r * rh), h = Math.round(rh) - 1;
    const off = (r * 197) % 512;
    for (let k = -1; k <= 1; k++) {
      const x = off + k * 512;
      ctx.fillStyle = tones[(r * 3 + k + 5) % tones.length];
      ctx.fillRect(x + 1, y + 1, 510, h);
      ctx.fillStyle = 'rgba(84, 54, 26, 0.07)';
      for (let g = 5; g < h - 2; g += 6) ctx.fillRect(x + 2, y + g, 508, 1.5);
      ctx.fillStyle = 'rgba(255, 244, 224, 0.05)';
      ctx.fillRect(x + 2, y + 2, 508, 2.5);
    }
  }
  const tex = new THREE.CanvasTexture(c);
  tex.wrapS = THREE.RepeatWrapping;
  tex.wrapT = THREE.RepeatWrapping;
  if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = 8;
  tex.needsUpdate = true;
  return new THREE.MeshStandardMaterial({ map: tex, roughness: 0.70, metalness: 0.03, envMapIntensity: 0.34 });
}

export function measureFloorCameraBounds(lvl, fullBnd, isolateFloor) {
  let minX = fullBnd.minX, maxX = fullBnd.maxX, minZ = fullBnd.minZ, maxZ = fullBnd.maxZ;
  if (isolateFloor && lvl?.rooms?.length) {
    let fx0 = Infinity, fx1 = -Infinity, fz0 = Infinity, fz1 = -Infinity;
    for (const rm of lvl.rooms) {
      for (const rc of (rm.rects || [])) {
        fx0 = Math.min(fx0, rc[0], rc[2]); fx1 = Math.max(fx1, rc[0], rc[2]);
        fz0 = Math.min(fz0, rc[1], rc[3]); fz1 = Math.max(fz1, rc[1], rc[3]);
      }
    }
    if (isFinite(fx0)) { minX = fx0; maxX = fx1; minZ = fz0; maxZ = fz1; }
  }
  const fullCx = (fullBnd.minX + fullBnd.maxX) * 0.5, fullCz = (fullBnd.minZ + fullBnd.maxZ) * 0.5;
  return {
    lw: Math.max(4, maxX - minX), ld: Math.max(4, maxZ - minZ),
    cxOff: ((minX + maxX) * 0.5) - fullCx, czOff: -(((minZ + maxZ) * 0.5) - fullCz)
  };
}

export function computeOverviewCameraPose(THREE, lw, ld, floorY, fovDeg, aspect, cxOff = 0, czOff = 0, isUpperFloor = false) {
  // Upper-floor cutaway uses steep ~59 deg elevation so walled bedrooms stay wide open; shop uses dramatic 3/4 SW
  const isWide = (lw / ld) >= 1.25;
  const dir = isUpperFloor
    ? new THREE.Vector3(0.28, 1.05, 0.56)
    : (isWide ? new THREE.Vector3(0.20, 0.98, 0.56)
      : (lw > ld ? new THREE.Vector3(0.16, 0.60, 0.56) : new THREE.Vector3(-0.62, 0.48, 0.60)));
  dir.normalize();
  const right = new THREE.Vector3(dir.z, 0, -dir.x).normalize();
  const upV = new THREE.Vector3().crossVectors(dir, right).normalize();
  const tY = Math.tan((fovDeg * Math.PI / 180) * 0.5);
  const tX = tY * (aspect || (16 / 9));
  const targetFill = isWide ? 1.14 : (isUpperFloor ? 0.88 : (lw > ld ? 0.90 : 0.87));
  const pad = isWide ? 0.15 : (isUpperFloor ? 0.16 : (lw > ld ? 0.12 : 0.18));
  const corners = [];
  for (const x of [-lw * 0.5 - pad, lw * 0.5 + pad]) {
    for (const y of [0, 2.85]) {
      for (const z of [-ld * 0.5 - pad, ld * 0.5 + pad]) corners.push(new THREE.Vector3(x + cxOff, y, z + czOff));
    }
  }
  let dist = Math.max(lw, ld) * 1.1;
  const target = new THREE.Vector3(cxOff, floorY + 0.80, czOff);
  for (let it = 0; it < 24; it++) {
    let wMin = 9, wMax = -9, hMin = 9, hMax = -9;
    const camP = target.clone().addScaledVector(dir, dist);
    for (const c of corners) {
      const cw = new THREE.Vector3(c.x, floorY + c.y, c.z);
      const v = cw.sub(camP);
      const depth = Math.max(1, -v.dot(dir));
      const nx = v.dot(right) / (depth * tX);
      const ny = v.dot(upV) / (depth * tY);
      if (nx < wMin) wMin = nx; if (nx > wMax) wMax = nx;
      if (ny < hMin) hMin = ny; if (ny > hMax) hMax = ny;
    }
    const shW = (wMin + wMax) * 0.5 * dist * tX * 0.6;
    const shH = (hMin + hMax) * 0.5 * dist * tY * 0.6;
    target.addScaledVector(right, shW).addScaledVector(upV, shH);
    const halfSpan = Math.max((wMax - wMin) * 0.5, (hMax - hMin) * 0.5);
    dist *= halfSpan / targetFill;
  }
  // Recenter L-shaped wide clinic cutaway vertically so top exam bays & bottom reception fill ~83%W x 80%H symmetrically
  if (isWide) target.addScaledVector(upV, 0.25 * dist * tY);
  const pos = target.clone().addScaledVector(dir, dist);
  return { pos, target };
}

export function computeTopdownCameraPose(THREE, lw, ld, floorY, fovDeg, aspect, cxOff = 0, czOff = 0) {
  const tY = Math.tan((fovDeg * Math.PI / 180) * 0.5);
  const tX = tY * (aspect || (16 / 9));
  const rot90 = ld > lw;
  const spanW = rot90 ? ld : lw;
  const spanH = rot90 ? lw : ld;
  const dist = Math.max((spanH * 0.5) / (tY * 0.94), (spanW * 0.5) / (tX * 0.94)) + 1.85;
  const target = new THREE.Vector3(cxOff, floorY + 0.5, czOff);
  const pos = rot90
    ? new THREE.Vector3(cxOff + 0.01, floorY + dist, czOff)
    : new THREE.Vector3(cxOff, floorY + dist, czOff + 0.01);
  return { pos, target, up: rot90 ? new THREE.Vector3(1, 0, 0) : new THREE.Vector3(0, 1, 0) };
}

export function addClinicVinylFloors(THREE, layout, dressed, buildingId, shellGroup) {
  if (buildingId !== 'clinic' || typeof document === 'undefined' || !layout || !dressed || !shellGroup) return;
  const c = document.createElement('canvas');
  c.width = 512; c.height = 512;
  const ctx = c.getContext('2d');
  ctx.fillStyle = '#8695a4';
  ctx.fillRect(0, 0, 512, 512);
  const step = 128;
  const shades = ['#a9b7c4', '#a4b2bf', '#aebcc8', '#a0aebc'];
  for (let r = 0; r < 4; r++) {
    for (let col = 0; col < 4; col++) {
      ctx.fillStyle = shades[(r * 3 + col) % shades.length];
      ctx.fillRect(col * step + 2, r * step + 2, step - 4, step - 4);
    }
  }
  for (let i = 0; i < 1800; i++) {
    const px = (i * 73) % 512, py = (i * 157) % 512;
    ctx.fillStyle = i % 3 === 0 ? 'rgba(255,255,255,0.22)' : 'rgba(71,85,105,0.10)';
    ctx.fillRect(px, py, 2, 2);
  }
  const baseTex = new THREE.CanvasTexture(c);
  baseTex.wrapS = THREE.RepeatWrapping;
  baseTex.wrapT = THREE.RepeatWrapping;
  if (THREE.SRGBColorSpace) baseTex.colorSpace = THREE.SRGBColorSpace;
  baseTex.anisotropy = 8;

  const clinicalRe = /^l0_(consult_|treatment|pathology|cleaner|store|accessible_wc|patient_wc|staff_wc)/;
  const grp = new THREE.Group();
  grp.name = 'clinic-vinyl-floors';
  const lvl = (layout.levels || [])[0];
  const floorY = Number.isFinite(Number(lvl?.floorY)) ? Number(lvl.floorY) : 0;
  for (const rm of (lvl?.rooms || [])) {
    if (!clinicalRe.test(String(rm.id || ''))) continue;
    for (const rc of (rm.rects || [])) {
      const x0 = Math.min(rc[0], rc[2]), x1 = Math.max(rc[0], rc[2]);
      const z0 = Math.min(rc[1], rc[3]), z1 = Math.max(rc[1], rc[3]);
      const rw = x1 - x0 - 0.08, rd = z1 - z0 - 0.08;
      if (rw < 0.3 || rd < 0.3) continue;
      const w0 = dressed.toWorld(x0 + 0.04, floorY + 0.124, z0 + 0.04);
      const w1 = dressed.toWorld(x1 - 0.04, floorY + 0.124, z1 - 0.04);
      const t = baseTex.clone();
      t.repeat.set(Math.max(1, rw / 2.2), Math.max(1, rd / 2.2));
      t.needsUpdate = true;
      const mat = new THREE.MeshStandardMaterial({
        map: t, roughness: 0.62, metalness: 0.03, envMapIntensity: 0.36,
        polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1
      });
      const m = new THREE.Mesh(new THREE.PlaneGeometry(rw, rd), mat);
      m.rotation.x = -Math.PI * 0.5;
      m.position.set((w0.x + w1.x) * 0.5, floorY + 0.124, (w0.z + w1.z) * 0.5);
      m.receiveShadow = true;
      m.castShadow = false;
      grp.add(m);
    }
  }
  shellGroup.add(grp);
}

export function deoverlapNpcBadges(THREE, npcRecords, camera) {
  if (!camera || !Array.isArray(npcRecords) || !npcRecords.length) return;
  camera.updateMatrixWorld(true);
  const camRight = new THREE.Vector3().setFromMatrixColumn(camera.matrixWorld, 0).normalize();
  const camUp = new THREE.Vector3().setFromMatrixColumn(camera.matrixWorld, 1).normalize();
  const tY = Math.tan((camera.fov * Math.PI / 180) * 0.5);
  const tX = tY * (camera.aspect || (16 / 9));

  const items = [];
  for (const r of npcRecords) {
    const sp = r.badge?.sprite;
    if (!sp || !sp.visible || !r.root) continue;
    if (!sp.userData.baseLocalPos) sp.userData.baseLocalPos = sp.position.clone();
    sp.position.copy(sp.userData.baseLocalPos);
    r.root.updateMatrixWorld(true);
    const wp = sp.getWorldPosition(new THREE.Vector3());
    const ndc = wp.clone().project(camera);
    if (ndc.z < -1 || ndc.z > 1) continue;
    const dist = Math.max(0.5, camera.position.distanceTo(wp));
    const hw = (sp.scale.x * 0.5) / (dist * tX);
    const hh = (sp.scale.y * 0.5) / (dist * tY);
    items.push({ r, sp, wp, ndc, dist, hw, hh });
  }
  items.sort((a, b) => a.ndc.x - b.ndc.x);
  for (let i = 0; i < items.length; i++) {
    for (let j = i + 1; j < items.length; j++) {
      const a = items[i], b = items[j];
      const ox = (a.hw + b.hw + 0.03) - Math.abs(b.ndc.x - a.ndc.x);
      const oy = (a.hh + b.hh + 0.02) - Math.abs(b.ndc.y - a.ndc.y);
      if (ox > 0 && oy > 0) {
        b.wp.addScaledVector(camRight, ox * b.dist * tX).addScaledVector(camUp, Math.min(0.18, oy * 0.35 * b.dist * tY));
        b.ndc.x += ox;
      }
    }
  }
  // Clamp every visible badge cleanly inside top/left/right viewport safe margins (never touch tile caption header!)
  for (const it of items) {
    const overTop = (it.ndc.y + it.hh) - 0.92;
    if (overTop > 0) it.wp.addScaledVector(camUp, -overTop * it.dist * tY);
    const overL = (-0.95) - (it.ndc.x - it.hw);
    if (overL > 0) it.wp.addScaledVector(camRight, overL * it.dist * tX);
    const overR = (it.ndc.x + it.hw) - 0.95;
    if (overR > 0) it.wp.addScaledVector(camRight, -overR * it.dist * tX);
    it.sp.position.copy(it.r.root.worldToLocal(it.wp.clone()));
  }
}

export function attachShopClerkApron(THREE, rig, root) {
  let spine = null;
  rig.traverse(n => { if (!spine && n.isBone && (n.name === 'Spine2' || n.name === 'Spine1')) spine = n; });
  if (!spine || !root) return null;
  rig.updateMatrixWorld(true); root.updateMatrixWorld(true);
  const spL = root.worldToLocal(spine.getWorldPosition(new THREE.Vector3()));
  const grp = new THREE.Group();
  grp.name = 'shop-clerk-apron';
  // Crisp dark-forest retail apron bib, matching forest trim, stitched pocket & white/gold CLERK name badge
  const apronMat = new THREE.MeshStandardMaterial({ color: 0x154132, roughness: 0.82, metalness: 0.02 });
  const trimMat = new THREE.MeshStandardMaterial({ color: 0x103326, roughness: 0.80 });
  const pocketMat = new THREE.MeshStandardMaterial({ color: 0x0f3125, roughness: 0.86 });
  let tagMat = new THREE.MeshStandardMaterial({ color: 0xf8fafc, roughness: 0.35 });
  if (typeof document !== 'undefined') {
    const c = document.createElement('canvas'); c.width = 160; c.height = 72;
    const ctx = c.getContext('2d');
    ctx.fillStyle = '#f8fafc'; ctx.fillRect(0, 0, 160, 72);
    ctx.strokeStyle = '#d4af37'; ctx.lineWidth = 8; ctx.strokeRect(4, 4, 152, 64);
    ctx.fillStyle = '#154132'; ctx.font = 'bold 28px "Segoe UI", sans-serif'; ctx.fillText('CLERK', 32, 46);
    const tex = new THREE.CanvasTexture(c); if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
    tagMat = new THREE.MeshStandardMaterial({ map: tex, roughness: 0.34, metalness: 0.08 });
  }
  const bib = new THREE.Mesh(new THREE.BoxGeometry(0.24, 0.38, 0.024), apronMat);
  bib.position.set(0, -0.08, 0.102); bib.rotation.x = 0.05;
  const strapL = new THREE.Mesh(new THREE.BoxGeometry(0.024, 0.14, 0.014), trimMat);
  strapL.position.set(-0.085, 0.13, 0.095);
  const strapR = strapL.clone(); strapR.position.x = 0.085;
  const waist = new THREE.Mesh(new THREE.BoxGeometry(0.255, 0.022, 0.175), trimMat);
  waist.position.set(0, -0.25, 0.012);
  const pocket = new THREE.Mesh(new THREE.BoxGeometry(0.16, 0.10, 0.014), pocketMat);
  pocket.position.set(0, -0.17, 0.115);
  const tag = new THREE.Mesh(new THREE.BoxGeometry(0.082, 0.036, 0.010), tagMat);
  tag.position.set(0.056, 0.04, 0.116);
  grp.add(bib, strapL, strapR, waist, pocket, tag);
  grp.position.set(spL.x, spL.y + 0.02, spL.z);
  root.add(grp);
  return { group: grp, dispose() { grp.traverse(m => { if (m.geometry) m.geometry.dispose(); if (m.material) m.material.dispose(); }); } };
}
