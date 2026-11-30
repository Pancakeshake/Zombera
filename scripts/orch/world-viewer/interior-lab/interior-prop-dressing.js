/* interior-prop-dressing.js - Prop-level geometric dressing & cleanup passes for
   Zombera Interior Lab:
     1. stripIvPoleIdleLoop: removes the dangling parked tubing loop from occupied bedside
        IV stands while preserving the pole, casters, hooks, saline bag & drip chamber,
        and returns the exact drip-chamber outlet point (ivDripOrigin).
     2. dressOfficeBookcaseCubbies: measures real horizontal shelf Y planes from the
        bookcase FBX geometry and populates ~55% of cubbies across all 4 tiers with
        grounded clinical binders, labelled records boxes, chart folders & supply trays. */

import { addShoppedShelfFacings } from './interior-cooler-stock.js';

function makeLabelTexture(THREE, title, subtitle, bg, accent) {
  if (typeof document === 'undefined') return null;
  const c = document.createElement('canvas');
  c.width = 256; c.height = 128;
  const ctx = c.getContext('2d');
  ctx.fillStyle = bg || '#f1f5f9';
  ctx.fillRect(0, 0, 256, 128);
  ctx.fillStyle = accent || '#1e3a5f';
  ctx.fillRect(0, 0, 256, 26);
  ctx.strokeStyle = '#64748b';
  ctx.lineWidth = 4;
  ctx.strokeRect(4, 4, 248, 120);
  ctx.fillStyle = '#0f172a';
  ctx.font = 'bold 26px "Segoe UI", sans-serif';
  ctx.fillText(title || 'RECORDS', 18, 68, 220);
  ctx.fillStyle = '#475569';
  ctx.font = 'bold 17px Consolas, monospace';
  ctx.fillText(subtitle || 'CLINIC ARCHIVE', 18, 102, 220);
  const tex = new THREE.CanvasTexture(c);
  if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
  return tex;
}

export function stripIvPoleIdleLoop(THREE, group, size) {
  // 1. Locate the dense saline-bag cluster in the upper band (y in 0.72..0.92 * H, r > 0.05)
  const h = size.y || 1.66;
  const sideBins = [
    { name: 'px', sumX: 0, sumZ: 0, minY: Infinity, count: 0 },
    { name: 'nx', sumX: 0, sumZ: 0, minY: Infinity, count: 0 },
    { name: 'pz', sumX: 0, sumZ: 0, minY: Infinity, count: 0 },
    { name: 'nz', sumX: 0, sumZ: 0, minY: Infinity, count: 0 }
  ];
  group.traverse(n => {
    if (!n.isMesh || !n.geometry?.attributes?.position) return;
    const pos = n.geometry.attributes.position;
    for (let i = 0; i < pos.count; i++) {
      const x = pos.getX(i), y = pos.getY(i), z = pos.getZ(i);
      if (y < h * 0.72 || y > h * 0.92) continue;
      const r = Math.hypot(x, z);
      if (r < 0.055) continue;
      const b = Math.abs(x) >= Math.abs(z)
        ? (x >= 0 ? sideBins[0] : sideBins[1])
        : (z >= 0 ? sideBins[2] : sideBins[3]);
      b.sumX += x; b.sumZ += z; b.count++;
      if (y < b.minY) b.minY = y;
    }
  });
  sideBins.sort((a, b) => b.count - a.count);
  const bag = sideBins[0];
  if (!bag || bag.count < 20) {
    return { x: 0.14, y: +(h * 0.69).toFixed(3), z: 0 };
  }
  const bagX = bag.sumX / bag.count, bagZ = bag.sumZ / bag.count;
  // Measure exact lowest 3.5 cm bottom-port centroid of the saline bag & strip 100% of the dangling FBX stub below it (gapM === 0.000!)
  let portSumX = 0, portSumZ = 0, portN = 0;
  group.traverse(n => {
    if (!n.isMesh || !n.geometry?.attributes?.position) return;
    const pos = n.geometry.attributes.position;
    for (let i = 0; i < pos.count; i++) {
      const x = pos.getX(i), y = pos.getY(i), z = pos.getZ(i);
      if (y < bag.minY - 0.002 || y > bag.minY + 0.035) continue;
      if (Math.hypot(x - bagX, z - bagZ) <= 0.105) { portSumX += x; portSumZ += z; portN++; }
    }
  });
  const portX = portN >= 3 ? portSumX / portN : bagX, portZ = portN >= 3 ? portSumZ / portN : bagZ;
  const dripCutY = Math.max(h * 0.68, bag.minY - 0.006);

  const isKeepVertex = (x, y, z) => {
    if (y <= h * 0.165 || y >= h * 0.905) return true; // caster base + top crossbar/hooks
    if (Math.hypot(x, z) <= 0.044) return true; // vertical stainless pole + clamp knob
    if (y >= dripCutY && Math.hypot(x - bagX, z - bagZ) <= 0.105) return true; // saline bag body only (zero hanging stub!)
    return false;
  };

  // 2. Filter out triangles belonging to the dangling parked loop & thin below-bag stub
  group.traverse(n => {
    if (!n.isMesh || !n.geometry?.attributes?.position) return;
    const geo = n.geometry, pos = geo.attributes.position, idx = geo.index;
    const total = idx ? idx.count : pos.count, kept = [];
    for (let i = 0; i + 2 < total; i += 3) {
      const a = idx ? idx.getX(i) : i, b = idx ? idx.getX(i + 1) : i + 1, c = idx ? idx.getX(i + 2) : i + 2;
      if (isKeepVertex(pos.getX(a), pos.getY(a), pos.getZ(a)) &&
          isKeepVertex(pos.getX(b), pos.getY(b), pos.getZ(b)) &&
          isKeepVertex(pos.getX(c), pos.getY(c), pos.getZ(c))) kept.push(a, b, c);
    }
    if (kept.length > 0 && kept.length < total) {
      geo.setIndex(new THREE.BufferAttribute(pos.count > 65535 ? new Uint32Array(kept) : new Uint16Array(kept), 1));
      geo.computeBoundingBox(); geo.computeBoundingSphere();
    }
  });

  return { x: +portX.toFixed(3), y: +(bag.minY + 0.004).toFixed(3), z: +portZ.toFixed(3) };
}

function detectBookcaseShelfLevels(group, size) {
  const bins = new Map();
  const hx = size.x * 0.5;
  group.traverse(n => {
    if (!n.isMesh || !n.geometry?.attributes?.position) return;
    const pos = n.geometry.attributes.position;
    const norm = n.geometry.attributes.normal;
    for (let i = 0; i < pos.count; i++) {
      const vx = pos.getX(i), vy = pos.getY(i);
      const ny = norm ? norm.getY(i) : 1;
      if (ny < 0.80 || Math.abs(vx) > hx * 0.90 || vy > size.y - 0.14) continue;
      const b = Math.round(vy * 50); // 2 cm buckets
      bins.set(b, (bins.get(b) || 0) + 1);
    }
  });
  const peaks = Array.from(bins.entries())
    .sort((a, b) => b[1] - a[1])
    .map(([b]) => b / 50);
  const chosen = [];
  for (const y of peaks) {
    if (chosen.every(cy => Math.abs(cy - y) > 0.24)) chosen.push(y);
    if (chosen.length >= 4) break;
  }
  chosen.sort((a, b) => a - b);
  if (chosen.length < 4) {
    return [0.04, 0.44, 0.84, 1.24].map(f => +(f * (size.y / 1.64)).toFixed(3));
  }
  return chosen.map(v => +v.toFixed(3));
}

export function dressOfficeBookcaseCubbies(THREE, bookcaseObj, tpl) {
  if (!bookcaseObj || !tpl) return;
  const size = tpl.size || { x: 1.56, y: 1.64, z: 0.30 };
  const shelfYs = detectBookcaseShelfLevels(bookcaseObj, size);
  const colSpan = (size.x - 0.10) / 4;
  const colXs = [0, 1, 2, 3].map(c => -size.x * 0.5 + 0.05 + colSpan * (c + 0.5));
  const shelfDepth = Math.min(0.24, Math.max(0.18, size.z - 0.06));

  const grp = new THREE.Group();
  grp.name = 'bookcase-office-dressing';

  const makeMat = (color, roughness = 0.72, map = null) => new THREE.MeshStandardMaterial({
    color, roughness, metalness: 0.05, ...(map ? { map } : {})
  });
  const labelMat = makeMat(0xffffff, 0.65);
  const metalRingMat = makeMat(0x94a3b8, 0.32);

  const addBinderRow = (cx, sy, colors, count, leanLast = false) => {
    const bw = 0.042, bh = 0.285, bd = shelfDepth * 0.88;
    const startX = cx - (count * (bw + 0.005)) * 0.5 + bw * 0.5;
    for (let i = 0; i < count; i++) {
      const hVar = bh - (i % 3) * 0.012;
      const body = new THREE.Mesh(new THREE.BoxGeometry(bw, hVar, bd), makeMat(colors[i % colors.length], 0.68));
      body.castShadow = body.receiveShadow = true;
      const holder = new THREE.Group();
      holder.position.set(startX + i * (bw + 0.005), sy + hVar * 0.5, 0.018);
      if (leanLast && i === count - 1) { holder.position.x += 0.022; holder.rotation.z = -0.18; }
      const lbl = new THREE.Mesh(new THREE.BoxGeometry(bw * 0.66, 0.068, bd + 0.004), labelMat);
      lbl.position.y = hVar * 0.18;
      const ring = new THREE.Mesh(new THREE.BoxGeometry(0.016, 0.016, bd + 0.005), metalRingMat);
      ring.position.y = -hVar * 0.24;
      holder.add(body, lbl, ring);
      grp.add(holder);
    }
  };

  const addArchiveBox = (cx, sy, title, sub, accent, boxColor = 0xe2e8f0) => {
    const w = Math.min(0.29, colSpan * 0.80), h = 0.22, d = shelfDepth * 0.90;
    const box = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), makeMat(boxColor, 0.78));
    box.position.set(cx, sy + h * 0.5, 0.018);
    box.castShadow = true; box.receiveShadow = true;
    const lid = new THREE.Mesh(new THREE.BoxGeometry(w + 0.012, 0.032, d + 0.010), makeMat(0xcbd5e1, 0.72));
    lid.position.set(cx, sy + h + 0.008, 0.018);
    grp.add(box, lid);
    const tex = makeLabelTexture(THREE, title, sub, '#f8fafc', accent);
    if (tex) {
      const card = new THREE.Mesh(
        new THREE.PlaneGeometry(w * 0.70, h * 0.46),
        new THREE.MeshBasicMaterial({ map: tex, side: THREE.DoubleSide })
      );
      card.position.set(cx, sy + h * 0.52, d * 0.5 + 0.021);
      grp.add(card);
    }
  };

  const addSupplyTrayAndFolders = (cx, sy) => {
    const w = Math.min(0.29, colSpan * 0.78), d = shelfDepth * 0.88;
    const tray = new THREE.Mesh(new THREE.BoxGeometry(w, 0.055, d), makeMat(0x334155, 0.55));
    tray.position.set(cx, sy + 0.0275, 0.015);
    tray.castShadow = true; tray.receiveShadow = true;
    const stackA = new THREE.Mesh(new THREE.BoxGeometry(w * 0.86, 0.024, d * 0.84), makeMat(0xd6c3a1, 0.82));
    stackA.position.set(cx - 0.005, sy + 0.068, 0.019);
    const stackB = new THREE.Mesh(new THREE.BoxGeometry(w * 0.82, 0.022, d * 0.80), makeMat(0xe2e8f0, 0.78));
    stackB.position.set(cx + 0.008, sy + 0.090, 0.011);
    const medBox = new THREE.Mesh(new THREE.BoxGeometry(0.12, 0.095, 0.12), makeMat(0xf1f5f9, 0.65));
    medBox.position.set(cx + 0.05, sy + 0.146, 0.022);
    const cross = new THREE.Mesh(new THREE.BoxGeometry(0.044, 0.016, 0.124), makeMat(0x0d9488, 0.5));
    cross.position.copy(medBox.position);
    grp.add(tray, stackA, stackB, medBox, cross);
  };

  const addBookStack = (cx, sy, colors) => {
    const d = shelfDepth * 0.84;
    let y = sy;
    colors.forEach((col, i) => {
      const w = 0.25 - i * 0.022, h = 0.032 + (i % 2) * 0.008;
      const b = new THREE.Mesh(new THREE.BoxGeometry(w, h, d - i * 0.014), makeMat(col, 0.76));
      b.position.set(cx + (i % 2 ? 0.012 : -0.010), y + h * 0.5, 0.016);
      b.rotation.y = (i % 2 ? 0.06 : -0.04);
      b.castShadow = true; b.receiveShadow = true;
      grp.add(b); y += h;
    });
  };

  // Varied non-repeating cubbies: unique binder counts (2..5), distinct color palettes, stacks, boxes & breathing space
  addArchiveBox(colXs[0], shelfYs[0], 'PATIENT', 'ARCHIVE 2025', '#1e3a5f');
  addArchiveBox(colXs[1], shelfYs[0], 'LAB LOGS', 'CLINIC Q1-Q4', '#0f766e', 0xd6c3a1);
  addBookStack(colXs[2], shelfYs[0], [0x334155, 0x8c5a3c, 0xcbd5e1, 0x1e3a5f]);
  addBinderRow(colXs[0], shelfYs[1], [0x6b2c35, 0x334155, 0x9c8265], 3, true);
  addBookStack(colXs[1], shelfYs[1], [0x1f4e3d, 0xd6c3a1, 0x475569]);
  addSupplyTrayAndFolders(colXs[2], shelfYs[1]);
  addBinderRow(colXs[3], shelfYs[1], [0x264653, 0x3d5a58, 0x8d6e63, 0x475569, 0x1e3a5f], 5, false);
  addBinderRow(colXs[0], shelfYs[2], [0x475569, 0xa87c4f, 0x1e3a5f, 0x5d737e], 4, false);
  addArchiveBox(colXs[1], shelfYs[2], 'CHARTS', 'TRIAGE A-M', '#7f1d1d');
  addBinderRow(colXs[2] - 0.04, shelfYs[2], [0x0f766e, 0xd6c3a1], 2, true); // Partially open cubby for visual variety
  addSupplyTrayAndFolders(colXs[3], shelfYs[2]);
  addBinderRow(colXs[1] + 0.03, shelfYs[3], [0x334e68, 0x7a2e3a, 0x526558], 3, true);
  addBookStack(colXs[2], shelfYs[3], [0x475569, 0xe2e8f0]);
  addArchiveBox(colXs[3], shelfYs[3], 'ROSTERS', 'CLINIC OPS', '#1e3a5f');

  bookcaseObj.add(grp);
}

function makeCartonMaterials(THREE, cfg) {
  if (typeof document === 'undefined') {
    const m = new THREE.MeshStandardMaterial({ color: cfg.base, roughness: 0.50 });
    return [m, m, m, m, m, m];
  }
  const drawPanel = isSide => {
    const c = document.createElement('canvas');
    c.width = isSide ? 96 : 160; c.height = 240;
    const ctx = c.getContext('2d');
    ctx.fillStyle = cfg.base; ctx.fillRect(0, 0, c.width, 240);
    ctx.fillStyle = cfg.accent; ctx.fillRect(0, 0, c.width, 54);
    ctx.fillStyle = cfg.stripe; ctx.fillRect(0, 54, c.width, 10);
    if (!isSide) {
      ctx.fillStyle = '#0f172a'; ctx.font = 'bold 21px "Segoe UI", sans-serif';
      ctx.fillText(cfg.brand, 10, 36, 140);
      ctx.fillStyle = cfg.badge; ctx.beginPath(); ctx.arc(80, 126, 40, 0, Math.PI * 2); ctx.fill();
      ctx.fillStyle = cfg.accent; ctx.beginPath(); ctx.arc(80, 126, 26, 0, Math.PI * 2); ctx.fill();
      ctx.fillStyle = '#ffffff'; ctx.font = 'bold 14px "Segoe UI", sans-serif';
      ctx.fillText(cfg.sub, 14, 198, 132);
      ctx.fillStyle = 'rgba(255,255,255,0.75)'; ctx.font = 'bold 12px Consolas, monospace';
      ctx.fillText(cfg.wt, 14, 222, 132);
    } else {
      ctx.fillStyle = '#f8fafc'; ctx.fillRect(10, 78, 76, 98);
      ctx.fillStyle = '#334155';
      for (let y = 90; y < 168; y += 10) ctx.fillRect(16, y, 64, 3);
      ctx.fillStyle = '#ffffff'; ctx.fillRect(16, 190, 64, 32);
      ctx.fillStyle = '#0f172a';
      for (let x = 20; x < 74; x += 5) ctx.fillRect(x, 194, (x % 3 === 0 ? 3 : 1.5), 24);
    }
    ctx.strokeStyle = 'rgba(15,23,42,0.28)'; ctx.lineWidth = 4; ctx.strokeRect(2, 2, c.width - 4, 236);
    const tex = new THREE.CanvasTexture(c);
    if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
    tex.anisotropy = 4;
    return new THREE.MeshStandardMaterial({ map: tex, roughness: 0.50, metalness: 0.04 });
  };
  const front = drawPanel(false), side = drawPanel(true);
  const cap = new THREE.MeshStandardMaterial({ color: cfg.top, roughness: 0.58 });
  return [side, side, cap, cap, front, front];
}

export function addRetailShelfBrowseCues(THREE, shelfObj, tpl) {
  if (!shelfObj || !tpl) return;
  const size = tpl.size || { x: 1.20, y: 2.10, z: 0.45 };
  const hz = size.z * 0.5;
  const grp = new THREE.Group();
  grp.name = 'retail-shelf-browse-cues';

  const safeLip = hz - 0.052;
  // Two bright yellow/red retail shelf-edge "SPECIAL" talker tags clipped flush to metal shelf lip + seated blue tin (0.000 m overhang!)
  const tagTex = makeLabelTexture(THREE, 'SPECIAL', '$2.50 EA', '#fef08a', '#dc2626');
  const tagMat = tagTex
    ? new THREE.MeshBasicMaterial({ map: tagTex, side: THREE.DoubleSide })
    : new THREE.MeshBasicMaterial({ color: 0xfef08a });
  for (const [tx, ty] of [[-0.28, 1.04], [0.34, 1.40]]) {
    const tag = new THREE.Mesh(new THREE.PlaneGeometry(0.14, 0.065), tagMat);
    tag.position.set(tx, ty, safeLip + 0.006);
    grp.add(tag);
  }
  const tinMat = new THREE.MeshStandardMaterial({ color: 0x0284c7, roughness: 0.42, metalness: 0.25 });
  const lidMat = new THREE.MeshStandardMaterial({ color: 0xe2e8f0, roughness: 0.28, metalness: 0.75 });
  const tinZ = safeLip - 0.036 - 0.016;
  const tin = new THREE.Mesh(new THREE.CylinderGeometry(0.036, 0.036, 0.125, 14), tinMat);
  tin.position.set(-0.22, 1.166, tinZ);
  const tinTop = new THREE.Mesh(new THREE.CylinderGeometry(0.036, 0.036, 0.008, 14), lidMat);
  tinTop.position.set(-0.22, 1.232, tinZ);
  grp.add(tin, tinTop);

  // Break up top-shelf strip with printed retail packaging cartons, shopped gap & roasted coffee tins (all strictly <= safeLip - 0.014!)
  const topBack = new THREE.Mesh(
    new THREE.BoxGeometry(1.06, 0.27, 0.02),
    new THREE.MeshStandardMaterial({ color: 0x243040, roughness: 0.90 })
  );
  topBack.position.set(0.0, 1.84, safeLip - 0.105);
  grp.add(topBack);

  const oatMats = makeCartonMaterials(THREE, { base: '#1e3a5f', accent: '#fef08a', stripe: '#38bdf8', badge: '#0f172a', top: '#172554', brand: 'BLUE GRANOLA', sub: 'WHOLE OAT', wt: 'NET 450g' });
  const flakeMats = makeCartonMaterials(THREE, { base: '#b91c1c', accent: '#fef3c7', stripe: '#f59e0b', badge: '#7f1d1d', top: '#991b1b', brand: 'BERRY FLAKES', sub: 'CRISP WHEAT', wt: 'NET 400g' });
  const crackerMats = makeCartonMaterials(THREE, { base: '#14532d', accent: '#fde68a', stripe: '#4ade80', badge: '#052e16', top: '#166534', brand: 'HERB CRISPS', sub: 'SEA SALT', wt: 'NET 250g' });
  const topY = 1.710;
  // 3 distinct high-contrast facing groups separated by clean ~4 cm gaps (navy granola | crimson berry flakes | forest herb crisps + espresso tins!)
  for (const [bx, dz, ry, mats, w, h] of [
    [-0.45, -0.056,  0.03, oatMats,   0.104, 0.244],
    [-0.33, -0.064, -0.02, oatMats,   0.104, 0.244],
    [-0.21, -0.052,  0.05, oatMats,   0.104, 0.244],
    [-0.04, -0.054, -0.04, flakeMats, 0.100, 0.232],
    [ 0.08, -0.062,  0.03, flakeMats, 0.100, 0.232],
    [ 0.19, -0.050, -0.03, flakeMats, 0.096, 0.228]
  ]) {
    const box = new THREE.Mesh(new THREE.BoxGeometry(w, h, 0.066), mats);
    box.position.set(bx, topY + h * 0.5, Math.min(safeLip + dz, safeLip - 0.033 - 0.014));
    box.rotation.y = ry;
    grp.add(box);
  }
  for (const [bx, dz, ry] of [[0.33, -0.056, -0.04], [0.43, -0.050, 0.04]]) {
    const box = new THREE.Mesh(new THREE.BoxGeometry(0.086, 0.210, 0.064), crackerMats);
    box.position.set(bx, topY + 0.105, Math.min(safeLip + dz, safeLip - 0.032 - 0.014));
    box.rotation.y = ry;
    grp.add(box);
  }
  const roastTex = makeLabelTexture(THREE, 'DARK ROAST', 'ESPRESSO', '#3f2e21', '#f59e0b');
  const coffeeMat = roastTex
    ? new THREE.MeshStandardMaterial({ map: roastTex, roughness: 0.42, metalness: 0.16 })
    : new THREE.MeshStandardMaterial({ color: 0x3f2e21, roughness: 0.40, metalness: 0.22 });
  for (const [tx, dz] of [[0.515, -0.058]]) {
    const cz = Math.min(safeLip + dz, safeLip - 0.033 - 0.014);
    const c = new THREE.Mesh(new THREE.CylinderGeometry(0.033, 0.033, 0.172, 16), coffeeMat);
    c.position.set(tx, topY + 0.086, cz);
    const cap = new THREE.Mesh(new THREE.CylinderGeometry(0.034, 0.034, 0.010, 16), lidMat);
    cap.position.set(tx, topY + 0.176, cz);
    grp.add(c, cap);
  }
  addShoppedShelfFacings(THREE, shelfObj, grp, size);
  shelfObj.add(grp);
}

export function measurePosScreenFace(group, size) {
  // Isolate the tilted lower-front touchscreen (exclude the tall rear pole display above 0.62 * H!)
  let nSumY = 0, nSumZ = 0, nCnt = 0;
  const cand = [];
  const yLo = size.y * 0.10, yHi = size.y * 0.62, zLo = -size.z * 0.18;
  group.traverse(n => {
    if (!n.isMesh || !n.geometry?.attributes?.position) return;
    const pos = n.geometry.attributes.position;
    const norm = n.geometry.attributes.normal;
    for (let i = 0; i < pos.count; i++) {
      const vx = pos.getX(i), vy = pos.getY(i), vz = pos.getZ(i);
      if (vy < yLo || vy > yHi || vz < zLo) continue;
      const nx = norm ? norm.getX(i) : 0;
      const ny = norm ? norm.getY(i) : 0.60;
      const nz = norm ? norm.getZ(i) : 0.80;
      if (nz > 0.22 && ny > 0.12 && Math.abs(nx) < 0.38) {
        nSumY += ny; nSumZ += nz; nCnt++;
        cand.push([vx, vy, vz]);
      }
    }
  });
  let ny = 0.60, nz = 0.80;
  if (nCnt >= 8) {
    const len = Math.hypot(nSumY, nSumZ) || 1;
    ny = nSumY / len; nz = nSumZ / len;
  } else {
    // Fallback: collect all front vertices in the touchscreen height band
    group.traverse(n => {
      if (!n.isMesh || !n.geometry?.attributes?.position) return;
      const pos = n.geometry.attributes.position;
      for (let i = 0; i < pos.count; i++) {
        const vx = pos.getX(i), vy = pos.getY(i), vz = pos.getZ(i);
        if (vy >= yLo && vy <= yHi && vz >= 0) cand.push([vx, vy, vz]);
      }
    });
  }
  if (cand.length < 4) return null;
  let maxD = -Infinity;
  for (const [, vy, vz] of cand) {
    const d = vy * ny + vz * nz;
    if (d > maxD) maxD = d;
  }
  // Tangent up-axis along tilted screen plane is (0, nz, -ny)
  let minX = Infinity, maxX = -Infinity, minU = Infinity, maxU = -Infinity;
  for (const [vx, vy, vz] of cand) {
    const d = vy * ny + vz * nz;
    if (maxD - d > 0.040) continue;
    const u = vy * nz - vz * ny;
    if (vx < minX) minX = vx; if (vx > maxX) maxX = vx;
    if (u < minU) minU = u; if (u > maxU) maxU = u;
  }
  if (!isFinite(minX) || maxX - minX < 0.12 || maxU - minU < 0.10) return null;
  const cx = (minX + maxX) * 0.5;
  const cu = (minU + maxU) * 0.5;
  const cy = maxD * ny + cu * nz;
  const cz = maxD * nz - cu * ny;
  return {
    w: +(maxX - minX).toFixed(3),
    h: +(maxU - minU).toFixed(3),
    cx: +cx.toFixed(3),
    cy: +cy.toFixed(3),
    frontZ: +cz.toFixed(3),
    ny: +ny.toFixed(4),
    nz: +nz.toFixed(4),
    tiltX: +(-Math.atan2(ny, nz)).toFixed(4)
  };
}

export function addWalnutHeadboardGrain(THREE, bedObj, tpl) {
  if (typeof document === 'undefined' || !bedObj || !tpl) return;
  const size = tpl.size || { x: 1.81, y: 1.04, z: 2.22 };
  const hz = size.z * 0.5;
  const mattY = tpl.surfaces?.mattressY || 0.56;
  // Measure exact front-facing Z plane of the wooden headboard slab behind the mattress
  let minX = Infinity, maxX = -Infinity, maxY = -Infinity, frontZ = -Infinity;
  bedObj.traverse(n => {
    if (!n.isMesh || !n.geometry?.attributes?.position) return;
    const pos = n.geometry.attributes.position;
    for (let i = 0; i < pos.count; i++) {
      const vx = pos.getX(i), vy = pos.getY(i), vz = pos.getZ(i);
      if (vz > -hz * 0.78 || vy < mattY + 0.04) continue;
      if (vx < minX) minX = vx; if (vx > maxX) maxX = vx;
      if (vy > maxY) maxY = vy;
      if (vz > frontZ) frontZ = vz;
    }
  });
  if (!isFinite(frontZ) || maxX - minX < 0.8 || maxY <= mattY + 0.16) return;

  const c = document.createElement('canvas');
  c.width = 1024; c.height = 512;
  const ctx = c.getContext('2d');
  // Rich espresso-walnut fine horizontal wood grain matching Bed04 frame rails
  const grad = ctx.createLinearGradient(0, 0, 0, 512);
  grad.addColorStop(0, '#4b2d1f');
  grad.addColorStop(0.5, '#553425');
  grad.addColorStop(1, '#44281b');
  ctx.fillStyle = grad;
  ctx.fillRect(0, 0, 1024, 512);

  for (let y = 0; y < 512; y += 2) {
    const wave = Math.sin(y * 0.09) * 0.5 + Math.sin(y * 0.27) * 0.3;
    const alpha = 0.05 + Math.abs(wave) * 0.08;
    ctx.fillStyle = wave >= 0 ? `rgba(28, 14, 8, ${alpha.toFixed(3)})` : `rgba(116, 74, 52, ${(alpha * 0.7).toFixed(3)})`;
    ctx.fillRect(0, y, 1024, 2);
  }
  // Subtle horizontal oak/walnut slat join lines & crisp perimeter bevel
  ctx.fillStyle = 'rgba(24, 12, 6, 0.32)';
  ctx.fillRect(0, 168, 1024, 3);
  ctx.fillRect(0, 340, 1024, 3);
  ctx.strokeStyle = 'rgba(26, 14, 8, 0.45)';
  ctx.lineWidth = 10;
  ctx.strokeRect(5, 5, 1014, 502);

  const tex = new THREE.CanvasTexture(c);
  if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = 4;

  const w = (maxX - minX) * 0.96;
  const h = (maxY - mattY) * 0.92;
  const mesh = new THREE.Mesh(
    new THREE.PlaneGeometry(w, h),
    new THREE.MeshStandardMaterial({
      map: tex, roughness: 0.70, metalness: 0.04, side: THREE.FrontSide,
      polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: -2
    })
  );
  mesh.position.set((minX + maxX) * 0.5, mattY + h * 0.50, frontZ + 0.004);
  mesh.receiveShadow = true;
  mesh.name = 'headboard-walnut-grain';
  bedObj.add(mesh);
}
