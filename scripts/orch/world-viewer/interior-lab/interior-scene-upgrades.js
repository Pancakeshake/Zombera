/* interior-scene-upgrades.js - Real 3D recessed glass-front beverage & dairy coolers,
   residential L-shaped kitchen worktop cabinet dressing, distinct per-bedroom bedding/rug/floor
   palettes, master bedroom linen window blinds, and low-contrast exterior street backdrop. */

import { populateCoolerShelves, dressResidentialPlasterWalls, dressShopEntranceCanopy } from './interior-cooler-stock.js';
import { makeExamWindowBlindTexture } from './interior-garment-fit.js';

function makeHeaderTexture(THREE, text, bgHex, accentHex) {
  if (typeof document === 'undefined') return null;
  const c = document.createElement('canvas');
  c.width = 512; c.height = 128;
  const ctx = c.getContext('2d');
  ctx.fillStyle = bgHex; ctx.fillRect(0, 0, 512, 128);
  ctx.fillStyle = accentHex; ctx.fillRect(0, 108, 512, 14);
  ctx.fillStyle = '#f8fafc';
  ctx.font = 'bold 52px "Segoe UI", sans-serif';
  ctx.textAlign = 'center';
  ctx.fillText(text, 256, 78);
  const tex = new THREE.CanvasTexture(c);
  if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = 4;
  return tex;
}

export function buildReal3dGlassCooler(THREE, size, variant = 'beverage_cooler') {
  const isDairy = variant === 'beverage_cooler_dairy';
  const W = Number(size?.x || 0.57), H = Number(size?.y || 1.70), D = Number(size?.z || 0.43);
  const grp = new THREE.Group();
  grp.name = `cooler-3d-${variant}`;

  const shellMat = new THREE.MeshStandardMaterial({ color: 0x1e252f, roughness: 0.46, metalness: 0.32 });
  // Deep shaded refrigerated steel cavity (zero washout) so printed 3D aisle-grade cans/bottles pop in true recessed depth!
  const cavityMat = new THREE.MeshStandardMaterial({
    color: 0x252f3c, emissive: 0x0b121c, emissiveIntensity: 0.02, roughness: 0.78, metalness: 0.22
  });
  const shelfMat = new THREE.MeshStandardMaterial({ color: 0x64748b, roughness: 0.44, metalness: 0.52 });
  const railMat = new THREE.MeshStandardMaterial({ color: 0xcbd5e1, roughness: 0.30, metalness: 0.58 });
  const bezelMat = new THREE.MeshStandardMaterial({ color: 0xcbd5e1, roughness: 0.24, metalness: 0.72 });
  const trimMat = new THREE.MeshStandardMaterial({ color: 0x0f172a, roughness: 0.40, metalness: 0.40 });
  const handleMat = new THREE.MeshStandardMaterial({ color: 0xf8fafc, roughness: 0.14, metalness: 0.92 });
  const glassMat = new THREE.MeshStandardMaterial({
    color: 0xdbeafe, transparent: true, opacity: 0.12, roughness: 0.05, metalness: 0.52, depthWrite: false
  });
  const addBox = (bw, bh, bd, x, y, z, mat) => {
    const m = new THREE.Mesh(new THREE.BoxGeometry(bw, bh, bd), mat);
    m.position.set(x, y, z); m.castShadow = true; m.receiveShadow = true;
    grp.add(m); return m;
  };

  // 1. Hollow insulated charcoal outer shell + deep shaded refrigerated cavity (~0.32 m deep)
  const wallT = 0.034, baseH = 0.22, headH = 0.19;
  const cavBot = baseH, cavTop = H - headH, cavH = cavTop - cavBot, cavMidY = (cavBot + cavTop) * 0.5;
  addBox(W, baseH, D, 0, baseH * 0.5, 0, shellMat);
  for (let i = 0; i < 4; i++) addBox(W * 0.80, 0.014, 0.012, 0, 0.045 + i * 0.038, D * 0.5 - 0.002, trimMat);
  addBox(W, headH, D, 0, H - headH * 0.5, 0, shellMat);
  addBox(wallT, cavH, D, -W * 0.5 + wallT * 0.5, cavMidY, 0, shellMat);
  addBox(wallT, cavH, D,  W * 0.5 - wallT * 0.5, cavMidY, 0, shellMat);
  addBox(W - wallT * 2, cavH, 0.04, 0, cavMidY, -D * 0.5 + 0.02, cavityMat);
  addBox(0.012, cavH, D - 0.06, -W * 0.5 + wallT + 0.006, cavMidY, 0, cavityMat);
  addBox(0.012, cavH, D - 0.06,  W * 0.5 - wallT - 0.006, cavMidY, 0, cavityMat);
  addBox(W - wallT * 2, 0.016, D - 0.06, 0, cavBot + 0.008, 0, cavityMat);
  addBox(W - wallT * 2, 0.016, D - 0.06, 0, cavTop - 0.008, 0, cavityMat);
  const hdrTex = makeHeaderTexture(THREE, isDairy ? 'JUICE & DAIRY' : 'COLD DRINKS', isDairy ? '#1e3a5f' : '#16325b', isDairy ? '#fbbf24' : '#38bdf8');
  const hdrPlane = new THREE.Mesh(
    new THREE.PlaneGeometry(W * 0.90, headH * 0.78),
    hdrTex ? new THREE.MeshStandardMaterial({ map: hdrTex, emissiveMap: hdrTex, emissive: 0xffffff, emissiveIntensity: 0.44, roughness: 0.30 }) : shellMat
  );
  hdrPlane.position.set(0, H - headH * 0.5, D * 0.5 + 0.002); grp.add(hdrPlane);

  // 2. Four shaded shelves populated with crisp printed-label 3D cans, PET bottles & dairy cartons (2 rows deep!)
  const shelfYs = [cavBot + 0.04, cavBot + cavH * 0.27, cavBot + cavH * 0.52, cavBot + cavH * 0.77];
  const innerW = W - wallT * 2 - 0.04, shelfD = D - 0.11;
  populateCoolerShelves(THREE, grp, shelfYs, innerW, shelfD, isDairy, shelfMat, railMat, addBox);

  // 3. Deep 3D recessed inner gasket reveal + thick brushed-silver bezel + bold chrome pull handle with dark shadow spacer
  const fZ = D * 0.5 + 0.012, bar = 0.044, fD = 0.052;
  addBox(W + 0.014, bar, fD, 0, cavTop - bar * 0.5, fZ - 0.008, bezelMat);
  addBox(W + 0.014, bar, fD, 0, cavBot + bar * 0.5, fZ - 0.008, bezelMat);
  addBox(bar, cavH, fD, -W * 0.5 + bar * 0.45, cavMidY, fZ - 0.008, bezelMat);
  addBox(bar, cavH, fD,  W * 0.5 - bar * 0.45, cavMidY, fZ - 0.008, bezelMat);
  addBox(W - bar * 1.4, 0.014, 0.044, 0, cavTop - bar, fZ - 0.012, trimMat);
  addBox(W - bar * 1.4, 0.014, 0.044, 0, cavBot + bar, fZ - 0.012, trimMat);
  const glass = new THREE.Mesh(new THREE.PlaneGeometry(W - bar * 1.7, cavH - bar * 1.7), glassMat);
  glass.position.set(0, cavMidY, fZ + 0.012);
  const sheen = new THREE.Mesh(
    new THREE.PlaneGeometry(0.085, cavH * 0.84),
    new THREE.MeshBasicMaterial({ color: 0xffffff, transparent: true, opacity: 0.11, depthWrite: false })
  );
  sheen.position.set(-W * 0.14, cavMidY + 0.02, fZ + 0.015);
  sheen.rotation.z = -0.22;
  grp.add(glass, sheen);
  const hx = W * 0.5 - bar * 0.45;
  addBox(0.024, 0.46, 0.024, hx, cavMidY + 0.04, fZ + 0.052, handleMat);
  addBox(0.018, 0.44, 0.010, hx, cavMidY + 0.04, fZ + 0.036, trimMat);
  addBox(0.018, 0.022, 0.042, hx, cavMidY + 0.23, fZ + 0.032, handleMat);
  addBox(0.018, 0.022, 0.042, hx, cavMidY - 0.15, fZ + 0.032, handleMat);

  return grp;
}

export function dressPrepCounterCabinet(THREE, counterObj, tpl, isPrepReturn = false) {
  if (!counterObj || !tpl) return;
  const size = tpl.size || { x: 2.02, y: 0.92, z: 0.63 };
  const hx = size.x * 0.5, hz = size.z * 0.5;
  const grp = new THREE.Group();
  grp.name = isPrepReturn ? 'kitchen-prep-l-cabinet' : 'kitchen-worktop-cap';

  // Continuous clean pale stone / butcher-block worktop slab providing wide usable prep surface
  const topMat = new THREE.MeshStandardMaterial({ color: 0xe3dcd0, roughness: 0.52, metalness: 0.04 });
  const topSlab = new THREE.Mesh(new THREE.BoxGeometry(size.x, 0.042, size.z), topMat);
  topSlab.position.set(0, size.y - 0.021, 0);
  topSlab.castShadow = true; topSlab.receiveShadow = true;
  grp.add(topSlab);

  if (isPrepReturn) {
    // Full enclosed walnut shaker base cabinet front + recessed dark toe-kick + neat corner cutting board
    const cabMat = new THREE.MeshStandardMaterial({ color: 0x6f4a2e, roughness: 0.68, metalness: 0.04 });
    const doorMat = new THREE.MeshStandardMaterial({ color: 0x7d5536, roughness: 0.66, metalness: 0.04 });
    const insetMat = new THREE.MeshStandardMaterial({ color: 0x644127, roughness: 0.72 });
    const pullMat = new THREE.MeshStandardMaterial({ color: 0xd4af37, roughness: 0.28, metalness: 0.80 });
    const kickMat = new THREE.MeshStandardMaterial({ color: 0x262930, roughness: 0.85 });
    const carcass = new THREE.Mesh(new THREE.BoxGeometry(size.x - 0.02, size.y - 0.14, size.z - 0.04), cabMat);
    carcass.position.set(0, 0.10 + (size.y - 0.14) * 0.5, -0.01);
    carcass.castShadow = true; carcass.receiveShadow = true;
    const kick = new THREE.Mesh(new THREE.BoxGeometry(size.x - 0.04, 0.10, size.z - 0.10), kickMat);
    kick.position.set(0, 0.05, -0.03);
    grp.add(carcass, kick);

    const doorW = (size.x - 0.12) / 4;
    for (let i = 0; i < 4; i++) {
      const dx = -hx + 0.06 + (i + 0.5) * doorW;
      const panel = new THREE.Mesh(new THREE.BoxGeometry(doorW - 0.02, 0.68, 0.022), doorMat);
      panel.position.set(dx, 0.49, hz - 0.012);
      const inset = new THREE.Mesh(new THREE.BoxGeometry(doorW - 0.09, 0.56, 0.026), insetMat);
      inset.position.copy(panel.position);
      const pull = new THREE.Mesh(new THREE.BoxGeometry(0.013, 0.13, 0.024), pullMat);
      pull.position.set(dx + (i % 2 === 0 ? doorW * 0.30 : -doorW * 0.30), 0.64, hz + 0.002);
      grp.add(panel, inset, pull);
    }
    // Small oak cutting board tucked neatly in far-left corner (>82% of worktop stays wide open!)
    const board = new THREE.Mesh(
      new THREE.BoxGeometry(0.32, 0.020, 0.24),
      new THREE.MeshStandardMaterial({ color: 0xa66a2c, roughness: 0.68 })
    );
    board.position.set(-hx + 0.26, size.y + 0.012, 0.02);
    grp.add(board);
  }
  counterObj.add(grp);
}

const BED_PALETTES = {
  navy:       { duvet: 0x2c4869, cuff: 0xdbe4ef, pillow: 0xcbd5e1 },
  sage:       { duvet: 0x5d7e66, cuff: 0xf1ece0, pillow: 0xe6dfd0 },
  terracotta: { duvet: 0xc0673a, cuff: 0xefe3d2, pillow: 0xe5d4be }
};

export function applyBedroomBeddingAndRug(THREE, obj, tpl, item) {
  if (!obj) return;
  if (item.bedPalette && BED_PALETTES[item.bedPalette]) {
    const pal = BED_PALETTES[item.bedPalette];
    obj.traverse(n => {
      if (!n.isMesh || !n.material) return;
      const ms = Array.isArray(n.material) ? n.material : [n.material];
      const out = ms.map(m => {
        const mc = m.clone();
        const nm = String(mc.name || '').toLowerCase();
        const c = mc.color;
        if (nm.includes('blanket') || nm.includes('duvet') || nm.includes('sheet') || nm.includes('fabric') || (c && c.r > 0.42 && c.r - c.b > 0.10)) {
          mc.map = null; mc.color.setHex(pal.duvet); mc.roughness = 0.90; mc.needsUpdate = true;
        }
        return mc;
      });
      n.material = Array.isArray(n.material) ? out : out[0];
    });
    const sz = tpl?.size || { x: 1.28, y: 1.01, z: 2.24 };
    const grp = new THREE.Group();
    grp.name = `bedding-palette-${item.bedPalette}`;
    const duvetMat = new THREE.MeshStandardMaterial({ color: pal.duvet, roughness: 0.90, metalness: 0.0 });
    const cuffMat = new THREE.MeshStandardMaterial({ color: pal.cuff, roughness: 0.86, metalness: 0.0 });
    const pilMat = new THREE.MeshStandardMaterial({ color: pal.pillow, roughness: 0.90, metalness: 0.0 });
    const topY = Math.max(0.48, Number(tpl?.surfaces?.mattressY || 0.52));
    // Tailored sculpted coverlet + crisp turned-down sheet cuff + pillow seated strictly within bed footprint
    const duvet = new THREE.Mesh(new THREE.BoxGeometry(sz.x * 0.94, 0.095, sz.z * 0.67), duvetMat);
    duvet.position.set(0, topY + 0.022, sz.z * 0.13);
    duvet.castShadow = true; duvet.receiveShadow = true;
    const cuff = new THREE.Mesh(new THREE.BoxGeometry(sz.x * 0.945, 0.10, sz.z * 0.14), cuffMat);
    cuff.position.set(0, topY + 0.026, -sz.z * 0.22);
    const pillow = new THREE.Mesh(new THREE.BoxGeometry(sz.x * 0.64, 0.12, 0.34), pilMat);
    pillow.position.set(0, topY + 0.075, -sz.z * 0.36);
    grp.add(duvet, cuff, pillow);
    obj.add(grp);
  }
  if (item.rugColor) {
    const col = new THREE.Color(item.rugColor);
    obj.traverse(n => {
      if (!n.isMesh || !n.material) return;
      const mats = Array.isArray(n.material) ? n.material.map(m => m.clone()) : [n.material.clone()];
      for (const m of mats) { m.map = null; m.color.copy(col); m.roughness = 0.94; m.metalness = 0.0; m.needsUpdate = true; }
      n.material = Array.isArray(n.material) ? mats : mats[0];
    });
  }
}

export function addDistinctBedroomFloors(THREE, layout, dressed, buildingId) {
  if (buildingId !== 'house-two-storey' || !layout || !dressed?.propsByFloor?.[1]) return;
  const roomTones = {
    l1_main_bedroom: ['#be986d', '#b89166', '#c39e74', '#b48d62'], // Master: realistic 15 cm residential honey oak planks
    l1_bedroom_4: ['#b89166', '#b0895e', '#be986e'], // Study: warm tan oak
    l1_bedroom_3: ['#cdb99e', '#c6b196', '#d3c0a6'], // Reading: light warm-neutral ash
    l1_bedroom_2: ['#bc8752', '#b37e49', '#c48f5a']  // Cozy: rich honey pine
  };
  const lvl = (layout.levels || [])[1];
  if (!lvl) return;
  const floorY = Number.isFinite(Number(lvl.floorY)) ? Number(lvl.floorY) : 3.0;
  const grp = new THREE.Group();
  grp.name = 'f1-distinct-bedroom-floors';
  for (const rm of (lvl.rooms || [])) {
    const tones = roomTones[rm.id];
    if (!tones || typeof document === 'undefined') continue;
    // 12 staggered planks per 1.80 m tile = 15.0 cm oak plank width, crisp groove seams & subtle low-contrast wood grain!
    const c = document.createElement('canvas'); c.width = 512; c.height = 512; const ctx = c.getContext('2d');
    ctx.fillStyle = '#8b6844'; ctx.fillRect(0, 0, 512, 512);
    const rows = 12, rh = 512 / rows;
    for (let r = 0; r < rows; r++) {
      const y = Math.round(r * rh), h = Math.round(rh) - 2, off = (r * 197) % 512;
      for (let k = -1; k <= 1; k++) {
        const x = off + k * 512;
        ctx.fillStyle = tones[(r * 3 + k + 5) % tones.length]; ctx.fillRect(x + 1, y + 1, 510, h);
        ctx.fillStyle = 'rgba(84, 54, 26, 0.065)'; for (let g = 5; g < h - 2; g += 5) ctx.fillRect(x + 2, y + g, 508, 1.5);
        ctx.fillStyle = 'rgba(255, 244, 224, 0.05)'; ctx.fillRect(x + 2, y + 2, 508, 2);
      }
    }
    const tex = new THREE.CanvasTexture(c);
    tex.wrapS = tex.wrapT = THREE.RepeatWrapping; tex.anisotropy = 8;
    if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
    for (const rc of (rm.rects || [])) {
      const x0 = Math.min(rc[0], rc[2]), x1 = Math.max(rc[0], rc[2]);
      const z0 = Math.min(rc[1], rc[3]), z1 = Math.max(rc[1], rc[3]);
      const rw = x1 - x0 - 0.10, rd = z1 - z0 - 0.10;
      const w0 = dressed.toWorld(x0 + 0.05, floorY + 0.123, z0 + 0.05);
      const w1 = dressed.toWorld(x1 - 0.05, floorY + 0.123, z1 - 0.05);
      const t = tex.clone(); t.repeat.set(Math.max(1, rw / 1.8), Math.max(1, rd / 1.8)); t.needsUpdate = true;
      const m = new THREE.Mesh(
        new THREE.PlaneGeometry(rw, rd),
        new THREE.MeshStandardMaterial({ map: t, roughness: 0.72, metalness: 0.02, polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1 })
      );
      m.rotation.x = -Math.PI * 0.5;
      m.position.set((w0.x + w1.x) * 0.5, floorY + 0.123, (w0.z + w1.z) * 0.5);
      m.receiveShadow = true;
      grp.add(m);
    }
  }
  // Add descending wooden stair flight inside F1 stairwell so isolating F1 keeps stairs crisp with zero F0 garage!
  const f0Stairs = (layout.levels || [])[0]?.stairs || [];
  const treadMat = new THREE.MeshStandardMaterial({ color: 0x9c6e44, roughness: 0.72 });
  const railMat = new THREE.MeshStandardMaterial({ color: 0x475569, roughness: 0.55, metalness: 0.35 });
  for (const st of f0Stairs) {
    if (!Array.isArray(st?.rect) || st.rect.length < 4) continue;
    const [sx0, sz0, sx1, sz1] = st.rect;
    const steps = 11, sw = (sx1 - sx0) / steps, sd = sz1 - sz0;
    for (let k = 0; k < steps; k++) {
      const lx = sx0 + (k + 0.5) * sw, y = floorY - 1.8 + ((k + 0.5) / steps) * 1.86;
      const wp = dressed.toWorld(lx, y, (sz0 + sz1) * 0.5);
      const t = new THREE.Mesh(new THREE.BoxGeometry(sw + 0.02, 0.14, sd - 0.06), treadMat);
      t.position.set(wp.x, wp.y, wp.z); t.receiveShadow = true; grp.add(t);
    }
    const r0 = dressed.toWorld((sx0 + sx1) * 0.5, floorY + 0.55, sz1 - 0.04);
    const guard = new THREE.Mesh(new THREE.BoxGeometry(sx1 - sx0, 0.05, 0.05), railMat);
    guard.position.set(r0.x, r0.y, r0.z); grp.add(guard);
  }
  // Dress l1_main_bedroom windows with richer warm oatmeal-linen roller blinds (#bfb5a3), dark-oak pull bar & clear lower glass!
  let oatTex = null;
  if (typeof document !== 'undefined') {
    const sc = document.createElement('canvas'); sc.width = 128; sc.height = 128;
    const sctx = sc.getContext('2d');
    sctx.fillStyle = '#bfb5a3'; sctx.fillRect(0, 0, 128, 128);
    for (let y = 0; y < 128; y += 3) {
      sctx.fillStyle = y % 6 === 0 ? 'rgba(92, 78, 60, 0.18)' : 'rgba(244, 236, 224, 0.14)';
      sctx.fillRect(0, y, 128, 1);
    }
    for (let x = 0; x < 128; x += 4) { sctx.fillStyle = 'rgba(95, 82, 65, 0.10)'; sctx.fillRect(x, 0, 1, 128); }
    oatTex = new THREE.CanvasTexture(sc);
    oatTex.wrapS = oatTex.wrapT = THREE.RepeatWrapping; oatTex.repeat.set(3, 3);
    if (THREE.SRGBColorSpace) oatTex.colorSpace = THREE.SRGBColorSpace;
  }
  const bCasMat = new THREE.MeshStandardMaterial({ color: 0xb5ab99, roughness: 0.48, metalness: 0.14 });
  const bTopMat = new THREE.MeshStandardMaterial({ color: 0xffffff, map: oatTex, roughness: 0.88, metalness: 0.0 });
  const bTrimMat = new THREE.MeshStandardMaterial({ color: 0x5c3e26, roughness: 0.56, metalness: 0.10 });
  const bShadMat = new THREE.MeshBasicMaterial({ color: 0x2e261e, transparent: true, opacity: 0.24, depthWrite: false });
  const bSheerMat = new THREE.MeshStandardMaterial({
    color: 0xe6eef4, emissive: 0xcbd5e1, emissiveIntensity: 0.06, roughness: 0.36, metalness: 0.04, transparent: true, opacity: 0.38, side: THREE.DoubleSide
  });
  for (const op of (lvl.openings || [])) {
    if (op.kind !== 'window' || op.from !== 'l1_main_bedroom') continue;
    const sill = floorY + Number(op.sill ?? 0.9), head = floorY + Math.min(2.15, Number(op.head ?? 2.1));
    const winH = Math.max(0.6, head - sill), winW = Math.max(0.6, Number(op.width || 1.5)) - 0.06;
    const mid = Number(op.start || 0) + Number(op.width || 1.5) * 0.5, isX = op.axis === 'x';
    const wp = isX ? dressed.toWorld(mid, sill, Number(op.line) - 0.12) : dressed.toWorld(Number(op.line) + 0.12, sill, mid);
    const wg = new THREE.Group(); wg.position.set(wp.x, sill, wp.z);
    if (!isX) wg.rotation.y = Math.PI * 0.5;
    const cas = new THREE.Mesh(new THREE.BoxGeometry(winW + 0.04, 0.065, 0.055), bCasMat); cas.position.set(0, winH - 0.03, 0);
    const dropH = winH * 0.36;
    const blind = new THREE.Mesh(new THREE.BoxGeometry(winW, dropH, 0.014), bTopMat); blind.position.set(0, winH - 0.06 - dropH * 0.5, 0.009);
    const hem = new THREE.Mesh(new THREE.BoxGeometry(winW + 0.01, 0.024, 0.024), bTrimMat); hem.position.set(0, winH - 0.06 - dropH, 0.012);
    const shad = new THREE.Mesh(new THREE.PlaneGeometry(winW, 0.038), bShadMat); shad.position.set(0, winH - 0.06 - dropH - 0.022, 0.006);
    const cord = new THREE.Mesh(new THREE.CylinderGeometry(0.004, 0.004, winH * 0.52, 6), bTrimMat); cord.position.set(winW * 0.46, winH * 0.58, 0.016);
    const sheer = new THREE.Mesh(new THREE.PlaneGeometry(winW, winH - 0.05), bSheerMat); sheer.position.set(0, (winH - 0.05) * 0.5, -0.004);
    wg.add(cas, blind, hem, shad, cord, sheer); grp.add(wg);
  }
  dressed.propsByFloor[1].add(grp);
}

export function addClinicArchitectureDetails(THREE, layout, dressed, buildingId, shellGroup) {
  if (!layout || !dressed || !shellGroup) return;
  const lvl = (layout.levels || [])[0];
  if (!lvl) return;
  const floorY = Number.isFinite(Number(lvl.floorY)) ? Number(lvl.floorY) : 0;
  if (buildingId === 'house-two-storey') { dressResidentialPlasterWalls(THREE, shellGroup); return; }
  if (buildingId === 'corner-shop') {
    dressShopEntranceCanopy(THREE, shellGroup, dressed, layout);
    // Sleek lower 22% translucent storefront kick-band + brushed transom + upper 12% valance so middle 66% looks onto street!
    const grp = new THREE.Group(); grp.name = 'shopfront-window-glazing';
    const casMat = new THREE.MeshStandardMaterial({ color: 0x334155, roughness: 0.42, metalness: 0.45 });
    const railMat = new THREE.MeshStandardMaterial({ color: 0x9aa8b8, roughness: 0.34, metalness: 0.62 });
    const shadeMat = new THREE.MeshStandardMaterial({ color: 0x7e8d9c, roughness: 0.84, metalness: 0.02 });
    const frostMat = new THREE.MeshStandardMaterial({
      color: 0x8ea0b2, emissive: 0x526273, emissiveIntensity: 0.06, roughness: 0.38, metalness: 0.06,
      transparent: true, opacity: 0.78, side: THREE.DoubleSide
    });
    for (const op of (lvl.openings || [])) {
      if (op.kind !== 'window' || op.axis !== 'z' || Number(op.line) !== 0) continue;
      if (op.from !== 'l0_shop' && op.from !== 'l0_counter') continue;
      const sill = floorY + Number(op.sill ?? 0.9), head = floorY + Math.min(2.22, Number(op.head ?? 2.22));
      const winH = Math.max(0.6, head - sill), winW = Math.max(0.6, Number(op.width || 1.5)) - 0.06;
      const mid = Number(op.start || 0) + Number(op.width || 1.5) * 0.5;
      const wp = dressed.toWorld(Number(op.line) + 0.13, sill, mid);
      const wg = new THREE.Group(); wg.position.set(wp.x, sill, wp.z); wg.rotation.y = Math.PI * 0.5;
      const frostH = winH * 0.22;
      const frost = new THREE.Mesh(new THREE.PlaneGeometry(winW, frostH), frostMat);
      frost.position.set(0, frostH * 0.5, -0.004);
      const bar = new THREE.Mesh(new THREE.BoxGeometry(winW, 0.022, 0.022), railMat);
      bar.position.set(0, frostH, 0.004);
      const cas = new THREE.Mesh(new THREE.BoxGeometry(winW + 0.04, 0.055, 0.048), casMat);
      cas.position.set(0, winH - 0.025, 0);
      const dropH = winH * 0.11;
      const shade = new THREE.Mesh(new THREE.BoxGeometry(winW, dropH, 0.012), shadeMat);
      shade.position.set(0, winH - 0.05 - dropH * 0.5, 0.008);
      wg.add(frost, bar, cas, shade); grp.add(wg);
    }
    shellGroup.add(grp);
    return;
  }
  if (buildingId !== 'clinic') return;
  const grp = new THREE.Group();
  grp.name = 'clinic-exam-blinds-and-reception-sign';

  // 1. Exam bay windows: partially lowered pale-slate clinical roller blind + lower-55% frosted privacy panel
  const casMat = new THREE.MeshStandardMaterial({ color: 0xdbe4ef, roughness: 0.32, metalness: 0.55 });
  const blindMat = new THREE.MeshStandardMaterial({ color: 0xe6edf4, roughness: 0.84, metalness: 0.02 });
  const frostMat = new THREE.MeshStandardMaterial({
    color: 0xdce7f0, emissive: 0xcbd9e6, emissiveIntensity: 0.22, roughness: 0.42, metalness: 0.04,
    transparent: true, opacity: 0.94, side: THREE.DoubleSide
  });
  const trimMat = new THREE.MeshStandardMaterial({ color: 0x94a3b8, roughness: 0.35, metalness: 0.55 });
  const examBlindMat = new THREE.MeshStandardMaterial({
    map: makeExamWindowBlindTexture(THREE), color: 0xffffff, emissive: 0x64748b, emissiveIntensity: 0.02, roughness: 0.88, metalness: 0.02, side: THREE.DoubleSide
  });
  for (const op of (lvl.openings || [])) {
    if (op.kind !== 'window' || !/^l0_(consult_|reception)/.test(String(op.from || ''))) continue;
    const isRec = op.from === 'l0_reception';
    const sill = floorY + Number(op.sill ?? 1.5), head = floorY + Math.min(2.20, Number(op.head ?? 2.2));
    const winH = Math.max(0.45, head - sill), winW = Math.max(0.6, Number(op.width || 2.0)) - 0.08;
    const mid = Number(op.start || 0) + Number(op.width || 2.0) * 0.5, isX = op.axis === 'x';
    const wp = isX ? dressed.toWorld(mid, sill, Number(op.line) + (isRec ? 0.13 : -0.13)) : dressed.toWorld(Number(op.line) + 0.13, sill, mid);
    const wg = new THREE.Group(); wg.position.set(wp.x, sill, wp.z); wg.rotation.y = isX ? (isRec ? Math.PI : 0) : Math.PI * 0.5;
    const cas = new THREE.Mesh(new THREE.BoxGeometry(winW + 0.04, 0.06, 0.05), casMat); cas.position.set(0, winH - 0.03, 0);
    if (!isRec) {
      // Subdued cool clinical-slate slatted shade (~35% lower luminance) so exam patient, SpO2 & IV dominate contrast!
      const shade = new THREE.Mesh(new THREE.PlaneGeometry(winW, winH - 0.04), examBlindMat); shade.position.set(0, (winH - 0.04) * 0.5, 0.004);
      const hem = new THREE.Mesh(new THREE.BoxGeometry(winW + 0.01, 0.018, 0.018), trimMat); hem.position.set(0, 0.02, 0.010);
      const cord = new THREE.Mesh(new THREE.CylinderGeometry(0.004, 0.004, winH * 0.65, 6), trimMat); cord.position.set(winW * 0.46, winH * 0.55, 0.014);
      wg.add(cas, shade, hem, cord); grp.add(wg); continue;
    }
    const topDrop = winH * 0.20, privH = winH * 0.54;
    const blind = new THREE.Mesh(new THREE.BoxGeometry(winW, topDrop, 0.012), blindMat); blind.position.set(0, winH - 0.05 - topDrop * 0.5, 0.008);
    const hem = new THREE.Mesh(new THREE.BoxGeometry(winW + 0.01, 0.018, 0.018), trimMat); hem.position.set(0, winH - 0.05 - topDrop, 0.010);
    const cord = new THREE.Mesh(new THREE.CylinderGeometry(0.004, 0.004, winH * 0.55, 6), trimMat); cord.position.set(winW * 0.46, winH * 0.62, 0.014);
    const frost = new THREE.Mesh(new THREE.PlaneGeometry(winW, privH), frostMat); frost.position.set(0, privH * 0.5, -0.004);
    const divBar = new THREE.Mesh(new THREE.BoxGeometry(winW, 0.016, 0.016), trimMat); divBar.position.set(0, privH, 0.002);
    wg.add(cas, blind, hem, cord, frost, divBar); grp.add(wg);
  }

  // 2. Clinic Reception architectural wall plaque on solid East wall behind receptionist (clear of badges & above customer!)
  if (typeof document !== 'undefined') {
    const c = document.createElement('canvas');
    c.width = 512; c.height = 208;
    const ctx = c.getContext('2d');
    ctx.fillStyle = '#1b5563'; ctx.fillRect(0, 0, 512, 208);
    ctx.strokeStyle = '#cbd5e1'; ctx.lineWidth = 10; ctx.strokeRect(5, 5, 502, 198);
    ctx.fillStyle = '#2dd4bf'; ctx.fillRect(14, 158, 484, 6);
    // Crisp white medical cross emblem on left
    ctx.fillStyle = '#f8fafc';
    ctx.fillRect(58, 46, 28, 86); ctx.fillRect(29, 75, 86, 28);
    ctx.fillStyle = '#ffffff';
    ctx.font = 'bold 46px "Segoe UI", sans-serif';
    ctx.fillText('CLINIC', 138, 80);
    ctx.fillText('RECEPTION', 138, 132);
    ctx.fillStyle = '#ccfbf1';
    ctx.font = 'bold 24px Consolas, monospace';
    ctx.fillText('CHECK-IN · APPOINTMENTS', 138, 190);
    const tex = new THREE.CanvasTexture(c);
    if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
    tex.anisotropy = 4;
    const plaque = new THREE.Mesh(
      new THREE.BoxGeometry(0.88, 0.36, 0.024),
      [casMat, casMat, casMat, casMat, new THREE.MeshStandardMaterial({ map: tex, roughness: 0.36, metalness: 0.08 }), casMat]
    );
    const sp = dressed.toWorld(16.36, floorY + 1.62, 9.04);
    plaque.position.set(sp.x, sp.y, sp.z);
    plaque.rotation.y = -Math.PI * 0.5;
    grp.add(plaque);
  }
  shellGroup.add(grp);
}

export function createExteriorStreetBackdrop(THREE, lw, ld) {
  const grp = new THREE.Group(); grp.name = 'interior-exterior-street-backdrop';
  const walkMat = new THREE.MeshStandardMaterial({ color: 0xaab4be, roughness: 0.94, metalness: 0.0 });
  const curbMat = new THREE.MeshStandardMaterial({ color: 0x9aa4ae, roughness: 0.90, metalness: 0.0 });
  // Textured residential ground streetscape (warm sidewalk, lush green verge/hedges & textured asphalt road — ZERO bare flat blue-gray cutoff from F1 windows!)
  let roadMat = new THREE.MeshStandardMaterial({ color: 0x7c868e, roughness: 0.96, metalness: 0.0 });
  if (typeof document !== 'undefined') {
    const gc = document.createElement('canvas'); gc.width = 512; gc.height = 512; const gctx = gc.getContext('2d');
    gctx.fillStyle = '#6c757d'; gctx.fillRect(0, 0, 512, 512);
    gctx.fillStyle = '#5c7258'; gctx.fillRect(0, 0, 512, 118); gctx.fillRect(0, 394, 512, 118); // lush lawn verges
    gctx.fillStyle = '#4e634b'; for (let x = 18; x < 512; x += 64) { gctx.beginPath(); gctx.arc(x, 60, 26, 0, Math.PI * 2); gctx.arc(x + 28, 452, 24, 0, Math.PI * 2); gctx.fill(); }
    gctx.fillStyle = '#a3aab0'; gctx.fillRect(0, 114, 512, 34); gctx.fillRect(0, 364, 512, 34); // sidewalks
    gctx.fillStyle = 'rgba(235,232,216,0.45)'; for (let x = 12; x < 512; x += 56) gctx.fillRect(x, 253, 28, 6); // street dashes
    const gt = new THREE.CanvasTexture(gc); gt.wrapS = gt.wrapT = THREE.RepeatWrapping; gt.repeat.set(6, 6); gt.anisotropy = 4;
    if (THREE.SRGBColorSpace) gt.colorSpace = THREE.SRGBColorSpace;
    roadMat = new THREE.MeshStandardMaterial({ map: gt, roughness: 0.94, metalness: 0.0 });
  }
  const walk = new THREE.Mesh(new THREE.PlaneGeometry(lw + 6.4, ld + 6.4), walkMat); walk.rotation.x = -Math.PI * 0.5; walk.position.y = -0.02;
  const curb = new THREE.Mesh(new THREE.BoxGeometry(lw + 6.6, 0.12, ld + 6.6), curbMat); curb.position.y = -0.09;
  const road = new THREE.Mesh(new THREE.PlaneGeometry(lw + 44, ld + 44), roadMat); road.rotation.x = -Math.PI * 0.5; road.position.y = -0.14;
  grp.add(walk, curb, road);

  if (typeof document !== 'undefined') {
    // High-DPI 3x-tiled two-depth streetscape extending full height from ground-level hedges/storefronts to upper rooftops (continuous through F1 windows!)
    const c = document.createElement('canvas'); c.width = 2048; c.height = 512; const ctx = c.getContext('2d');
    const sky = ctx.createLinearGradient(0, 0, 0, 512);
    sky.addColorStop(0.00, '#8ea4ba'); sky.addColorStop(0.42, '#a8b9c9'); sky.addColorStop(0.75, '#9eaab6'); sky.addColorStop(1.00, '#6e7972');
    ctx.fillStyle = sky; ctx.fillRect(0, 0, 2048, 512);
    ctx.fillStyle = '#8b99a8';
    for (const [dx, dw, dh] of [[180,220,310],[580,260,330],[980,210,300],[1340,280,322],[1760,230,314]]) ctx.fillRect(dx, 468 - dh, dw, dh);
    for (const [tx, tr, col] of [[242,50,'#637860'],[274,40,'#546852'],[712,54,'#5e735c'],[1192,48,'#667a64'],[1412,56,'#596e57'],[1682,46,'#637860'],[1954,52,'#586c56']]) {
      ctx.fillStyle = col; ctx.beginPath(); ctx.arc(tx, 412, tr, 0, Math.PI * 2); ctx.fill();
      ctx.fillStyle = 'rgba(210,222,204,0.16)'; ctx.beginPath(); ctx.arc(tx - tr * 0.25, 412 - tr * 0.25, tr * 0.55, 0, Math.PI * 2); ctx.fill();
    }
    const bldgs = [
      [12,232,332,'#a38779','#5c463d'],[272,200,308,'#afa79b','#52606e'],[488,230,352,'#8d9aa7','#455666'],[744,212,320,'#a99585','#645147'],
      [972,224,338,'#9aa59c','#4c5d56'],[1214,202,314,'#a58c7e','#5f4b42'],[1432,246,348,'#909ba7','#475665'],[1700,248,326,'#aba093','#565d65']
    ];
    for (const [bx, bw, bh, col, awn] of bldgs) {
      const topY = 472 - bh;
      ctx.fillStyle = col; ctx.fillRect(bx, topY, bw, bh + 30);
      ctx.fillStyle = 'rgba(54, 48, 44, 0.22)'; for (let ry = topY + 18; ry < 472; ry += 10) ctx.fillRect(bx, ry, bw, 1.5);
      ctx.fillStyle = 'rgba(235, 232, 226, 0.18)'; ctx.fillRect(bx, topY, 6, bh); ctx.fillRect(bx + bw - 6, topY, 6, bh);
      ctx.fillStyle = 'rgba(42, 38, 36, 0.52)'; ctx.fillRect(bx - 4, topY, bw + 8, 9);
      ctx.fillStyle = 'rgba(228, 226, 220, 0.45)'; ctx.fillRect(bx - 3, topY + 9, bw + 6, 4);
      for (let wx = bx + 18; wx < bx + bw - 34; wx += 46) {
        for (const wy of [topY + 24, topY + 86, topY + 148]) {
          if (wy + 46 > 332) continue;
          ctx.fillStyle = 'rgba(38, 42, 48, 0.48)'; ctx.fillRect(wx - 2, wy - 4, 32, 5);
          ctx.fillStyle = '#394859'; ctx.fillRect(wx, wy, 28, 44); ctx.fillStyle = 'rgba(182, 206, 226, 0.24)'; ctx.fillRect(wx + 2, wy + 2, 24, 15);
          ctx.strokeStyle = '#d8dee4'; ctx.lineWidth = 2.5; ctx.strokeRect(wx + 1, wy + 1, 26, 42);
          ctx.beginPath(); ctx.moveTo(wx + 14, wy + 1); ctx.lineTo(wx + 14, wy + 43); ctx.moveTo(wx + 1, wy + 22); ctx.lineTo(wx + 27, wy + 22); ctx.stroke();
          ctx.fillStyle = '#cfd4d8'; ctx.fillRect(wx - 3, wy + 44, 34, 5);
        }
      }
      ctx.fillStyle = awn; ctx.fillRect(bx + 4, 336, bw - 8, 16);
      ctx.fillStyle = 'rgba(235, 238, 242, 0.30)'; for (let sx = bx + 10; sx < bx + bw - 12; sx += 14) ctx.fillRect(sx, 336, 5, 16);
      ctx.fillStyle = '#334252'; ctx.fillRect(bx + 12, 354, bw * 0.56, 44); ctx.fillStyle = '#4f3a2e'; ctx.fillRect(bx + bw - 48, 356, 32, 58);
      ctx.fillStyle = 'rgba(186, 210, 232, 0.24)'; ctx.fillRect(bx + 15, 357, bw * 0.56 - 6, 16); ctx.strokeStyle = '#d8dee4'; ctx.lineWidth = 2.5; ctx.strokeRect(bx + 12, 354, bw * 0.56, 44);
    }
    ctx.fillStyle = '#b4bcc4'; ctx.fillRect(0, 414, 2048, 18); ctx.fillStyle = '#8b95a0'; ctx.fillRect(0, 430, 2048, 5);
    ctx.fillStyle = '#5e6770'; ctx.fillRect(0, 435, 2048, 34); ctx.fillStyle = 'rgba(235,232,216,0.45)'; for (let x = 20; x < 2048; x += 72) ctx.fillRect(x, 450, 34, 4);
    ctx.fillStyle = '#556953'; ctx.fillRect(0, 469, 2048, 22); ctx.fillStyle = '#737d87'; ctx.fillRect(0, 491, 2048, 21);
    const tex = new THREE.CanvasTexture(c); tex.wrapS = THREE.RepeatWrapping; tex.repeat.set(3, 1); tex.anisotropy = 8;
    if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
    const rad = Math.max(lw, ld) * 0.5 + 11.5;
    const cyl = new THREE.Mesh(new THREE.CylinderGeometry(rad, rad, 13.5, 48, 1, true), new THREE.MeshBasicMaterial({ map: tex, side: THREE.BackSide, fog: false }));
    cyl.position.y = 4.6; grp.add(cyl);
  }
  grp.visible = false; return grp;
}
