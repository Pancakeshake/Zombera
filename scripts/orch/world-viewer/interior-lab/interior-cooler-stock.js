/* interior-cooler-stock.js - Crisp printed-label 3D retail beverage cans, sculpted PET
   bottles, gable-top dairy cartons, shopped shelf gaps, differentiated dining settings,
   clinic reception dressing, warm residential plaster walls & shop canopy fascia. */

import { getInteriorMaterials } from '../sim-interior-textures.js';

const labelTexCache = new Map();

function makeDrinkWrapTexture(THREE, spec) {
  if (typeof document === 'undefined') return null;
  const key = `${spec.brand}|${spec.sub}|${spec.bg}|${spec.band}|${spec.accent}`;
  if (labelTexCache.has(key)) return labelTexCache.get(key);
  const c = document.createElement('canvas');
  c.width = 256; c.height = 192;
  const ctx = c.getContext('2d');

  // Rich retail base + dark contrast top header + vibrant accent stripe + crisp lower info strip
  ctx.fillStyle = spec.bg; ctx.fillRect(0, 0, 256, 192);
  ctx.fillStyle = spec.band; ctx.fillRect(0, 10, 256, 28);
  ctx.fillStyle = spec.accent; ctx.fillRect(0, 38, 256, 10);
  ctx.fillStyle = spec.footBg || '#f8fafc'; ctx.fillRect(0, 132, 256, 30);
  ctx.fillStyle = spec.accent; ctx.fillRect(0, 162, 256, 12);

  // Subtle vertical specular highlight & dark edge vignette for unmistakable cylindrical volume
  const grad = ctx.createLinearGradient(0, 0, 256, 0);
  grad.addColorStop(0.00, 'rgba(0,0,0,0.22)');
  grad.addColorStop(0.24, 'rgba(255,255,255,0.12)');
  grad.addColorStop(0.50, 'rgba(0,0,0,0.08)');
  grad.addColorStop(0.76, 'rgba(255,255,255,0.12)');
  grad.addColorStop(1.00, 'rgba(0,0,0,0.22)');
  ctx.fillStyle = grad; ctx.fillRect(0, 0, 256, 192);

  // Repeat bold brand logo twice around wrap so EVERY viewing angle reads crisply
  ctx.fillStyle = spec.ink || '#ffffff';
  ctx.font = 'bold 28px "Segoe UI", sans-serif';
  ctx.textAlign = 'center';
  ctx.fillText(spec.brand, 64, 96, 118);
  ctx.fillText(spec.brand, 192, 96, 118);
  ctx.fillStyle = spec.subInk || '#0f172a';
  ctx.font = 'bold 16px Consolas, monospace';
  ctx.fillText(spec.sub, 64, 152, 118);
  ctx.fillText(spec.sub, 192, 152, 118);

  const tex = new THREE.CanvasTexture(c);
  if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = 4;
  labelTexCache.set(key, tex);
  return tex;
}

function makeLabeledCanMat(THREE, spec, rough = 0.30, metal = 0.26) {
  const map = makeDrinkWrapTexture(THREE, spec);
  return map
    ? new THREE.MeshStandardMaterial({ map, roughness: rough, metalness: metal })
    : new THREE.MeshStandardMaterial({ color: spec.bg, roughness: rough, metalness: metal });
}

function addLabeledCan(THREE, parent, x, y, z, r, h, wrapMat, rimMat, yaw = 0) {
  const g = new THREE.Group();
  g.position.set(x, y, z); g.rotation.y = yaw;
  const body = new THREE.Mesh(new THREE.CylinderGeometry(r, r, h - 0.016, 16), wrapMat);
  body.position.y = h * 0.5; body.castShadow = true; body.receiveShadow = true;
  const topRim = new THREE.Mesh(new THREE.CylinderGeometry(r * 0.92, r, 0.010, 16), rimMat);
  topRim.position.y = h - 0.004;
  const botRim = new THREE.Mesh(new THREE.CylinderGeometry(r, r * 0.92, 0.008, 16), rimMat);
  botRim.position.y = 0.004;
  g.add(body, topRim, botRim);
  parent.add(g);
}

function addLabeledBottle(THREE, parent, x, y, z, r, h, bodyMat, wrapMat, capMat, yaw = 0) {
  const g = new THREE.Group();
  g.position.set(x, y, z); g.rotation.y = yaw;
  const bodyH = h * 0.64, shH = h * 0.20, neckH = h * 0.08, capH = h * 0.08;
  const body = new THREE.Mesh(new THREE.CylinderGeometry(r, r * 0.96, bodyH, 16), bodyMat);
  body.position.y = bodyH * 0.5; body.castShadow = true; body.receiveShadow = true;
  const wrap = new THREE.Mesh(new THREE.CylinderGeometry(r * 1.02, r * 1.02, bodyH * 0.62, 16, 1, true), wrapMat);
  wrap.position.y = bodyH * 0.54;
  const shoulder = new THREE.Mesh(new THREE.CylinderGeometry(r * 0.42, r * 0.98, shH, 16), bodyMat);
  shoulder.position.y = bodyH + shH * 0.5;
  const neck = new THREE.Mesh(new THREE.CylinderGeometry(r * 0.40, r * 0.42, neckH, 14), bodyMat);
  neck.position.y = bodyH + shH + neckH * 0.5;
  const cap = new THREE.Mesh(new THREE.CylinderGeometry(r * 0.44, r * 0.44, capH, 14), capMat);
  cap.position.y = bodyH + shH + neckH + capH * 0.5;
  g.add(body, wrap, shoulder, neck, cap);
  parent.add(g);
}

function addLabeledCarton(THREE, parent, x, y, z, w, h, d, wrapMat, roofMat, yaw = 0) {
  const g = new THREE.Group();
  g.position.set(x, y, z); g.rotation.y = yaw;
  const baseH = h * 0.78, roofH = h * 0.22;
  const body = new THREE.Mesh(new THREE.BoxGeometry(w, baseH, d), wrapMat);
  body.position.y = baseH * 0.5; body.castShadow = true; body.receiveShadow = true;
  const roof = new THREE.Mesh(new THREE.CylinderGeometry(0.004, w * 0.68, roofH, 4), roofMat);
  roof.rotation.y = Math.PI * 0.25;
  roof.position.y = baseH + roofH * 0.5;
  const fin = new THREE.Mesh(new THREE.BoxGeometry(w * 0.92, 0.016, 0.010), roofMat);
  fin.position.y = baseH + roofH + 0.004;
  g.add(body, roof, fin);
  parent.add(g);
}

const COLD_SHELVES = [
  // s=0 bottom: iced tea & sports bottles
  { kind: 'bottle', r: 0.036, h: 0.205, skus: [
    { brand: 'PEACH TEA', sub: '500mL ICED', bg: '#b45309', band: '#451a03', accent: '#fbbf24', body: 0x92400e, cap: 0xf59e0b },
    { brand: 'GREEN TEA', sub: '500mL BREW', bg: '#15803d', band: '#052e16', accent: '#86efac', body: 0x166534, cap: 0x22c55e },
    { brand: 'ION SPORT', sub: '500mL ZERO', bg: '#0369a1', band: '#0c4a6e', accent: '#38bdf8', body: 0x0284c7, cap: 0xf8fafc },
    { brand: 'LEMON TEA', sub: '500mL ICED', bg: '#a16207', band: '#422006', accent: '#fde047', body: 0x854d0e, cap: 0xfacc15 }
  ]},
  // s=1 lower-mid: energy & citrus cans
  { kind: 'can', r: 0.034, h: 0.162, skus: [
    { brand: 'FROST', sub: 'LIME 355mL', bg: '#15803d', band: '#052e16', accent: '#a3e635' },
    { brand: 'CITRUS', sub: 'POP 355mL',  bg: '#c2410c', band: '#431407', accent: '#fde047' },
    { brand: 'MANGO', sub: 'VOLT 355mL', bg: '#b45309', band: '#1e1b4b', accent: '#facc15' },
    { brand: 'BERRY', sub: 'FIZZ 355mL', bg: '#9d174d', band: '#3b0764', accent: '#f9a8d4' }
  ]},
  // s=2 upper-mid: chilled water & sparkling bottles
  { kind: 'bottle', r: 0.035, h: 0.212, skus: [
    { brand: 'HYDRO', sub: 'SPRING 500mL', bg: '#1d4ed8', band: '#0f172a', accent: '#38bdf8', body: 0x93c5fd, cap: 0x1d4ed8 },
    { brand: 'GLACIER', sub: 'PURE 500mL', bg: '#0e7490', band: '#083344', accent: '#67e8f9', body: 0xa5f3fc, cap: 0xf8fafc },
    { brand: 'SPARKLE', sub: 'SODA 500mL', bg: '#1e3a8a', band: '#0f172a', accent: '#fbbf24', body: 0x7dd3fc, cap: 0xe2e8f0 },
    { brand: 'HYDRO', sub: 'SPRING 500mL', bg: '#1d4ed8', band: '#0f172a', accent: '#38bdf8', body: 0x93c5fd, cap: 0x1d4ed8 }
  ]},
  // s=3 top: signature cola & dark soda cans matching open aisle cans!
  { kind: 'can', r: 0.034, h: 0.148, skus: [
    { brand: 'SPARK', sub: 'COLA 355mL', bg: '#b91c1c', band: '#0f172a', accent: '#fbbf24' },
    { brand: 'SPARK', sub: 'COLA 355mL', bg: '#b91c1c', band: '#0f172a', accent: '#fbbf24' },
    { brand: 'VOLT', sub: 'ZERO 355mL',  bg: '#1e3a8a', band: '#090d1a', accent: '#38bdf8' },
    { brand: 'RUBY', sub: 'CHERRY 355',  bg: '#881337', band: '#1f0710', accent: '#fda4af' }
  ]}
];

const DAIRY_SHELVES = [
  // s=0 bottom: cold brew coffee tins
  { kind: 'can', r: 0.035, h: 0.156, skus: [
    { brand: 'COLD BREW', sub: 'BLACK 330mL', bg: '#3b2416', band: '#140c07', accent: '#d97706' },
    { brand: 'MOCHA', sub: 'ICED 330mL',      bg: '#5c3318', band: '#1e1008', accent: '#fbbf24' },
    { brand: 'LATTE', sub: 'VANILLA 330',     bg: '#78492a', band: '#29170b', accent: '#fef3c7' },
    { brand: 'ESPRESSO', sub: 'BOLD 330mL',   bg: '#1e293b', band: '#090d16', accent: '#f59e0b' }
  ]},
  // s=1 lower-mid: fruit smoothies
  { kind: 'bottle', r: 0.036, h: 0.188, skus: [
    { brand: 'BERRY', sub: 'SMOOTHIE', bg: '#6b21a8', band: '#2e1065', accent: '#f0abfc', body: 0x581c87, cap: 0xf8fafc },
    { brand: 'DETOX', sub: 'GREEN MIX', bg: '#166534', band: '#052e16', accent: '#86efac', body: 0x15803d, cap: 0xf8fafc },
    { brand: 'MANGO', sub: 'SMOOTHIE', bg: '#c2410c', band: '#431407', accent: '#fde047', body: 0xd97706, cap: 0xf8fafc },
    { brand: 'CHIA', sub: 'BLUEBERRY', bg: '#1e40af', band: '#172554', accent: '#93c5fd', body: 0x1d4ed8, cap: 0xf8fafc }
  ]},
  // s=2 upper-mid: chilled juice carafes
  { kind: 'bottle', r: 0.040, h: 0.210, skus: [
    { brand: 'SUNNY OJ', sub: '100% JUICE', bg: '#d97706', band: '#7c2d12', accent: '#fef08a', body: 0xea580c, cap: 0xf8fafc },
    { brand: 'PULP FREE', sub: 'ORANGE 1L', bg: '#c2410c', band: '#431407', accent: '#fed7aa', body: 0xd97706, cap: 0xf8fafc },
    { brand: 'ORCHARD', sub: 'APPLE 1L',    bg: '#991b1b', band: '#450a0a', accent: '#86efac', body: 0xb91c1c, cap: 0xf8fafc }
  ]},
  // s=3 top: gable-top milk cartons
  { kind: 'carton', w: 0.086, h: 0.212, d: 0.084, skus: [
    { brand: 'FARM MILK', sub: '2% FRESH 1L', bg: '#1d4ed8', band: '#0f172a', accent: '#93c5fd', roof: 0xe2e8f0 },
    { brand: 'WHOLE', sub: 'DAIRY 1L',        bg: '#b91c1c', band: '#450a0a', accent: '#fecaca', roof: 0xf1f5f9 },
    { brand: 'OAT MILK', sub: 'BARISTA 1L',   bg: '#166534', band: '#052e16', accent: '#fde68a', roof: 0xe7e5e4 }
  ]}
];

export function populateCoolerShelves(THREE, grp, shelfYs, innerW, shelfD, isDairy, shelfMat, railMat, addBox) {
  const rimAl = new THREE.MeshStandardMaterial({ color: 0xe2e8f0, roughness: 0.20, metalness: 0.88 });
  const aoStripMat = new THREE.MeshBasicMaterial({ color: 0x0b111b, transparent: true, opacity: 0.44, depthWrite: false });
  const defs = isDairy ? DAIRY_SHELVES : COLD_SHELVES;

  for (let s = 0; s < shelfYs.length; s++) {
    const sy = shelfYs[s];
    const def = defs[s % defs.length];
    addBox(innerW + 0.03, 0.014, shelfD, 0, sy - 0.007, -0.02, shelfMat);
    addBox(innerW + 0.03, 0.024, 0.026, 0, sy - 0.005, -0.01 + shelfD * 0.5, railMat);
    // Subtle dark shelf contact shadow strip beneath front & rear container rows
    const ao = new THREE.Mesh(new THREE.PlaneGeometry(innerW * 0.94, shelfD * 0.72), aoStripMat);
    ao.rotation.x = -Math.PI * 0.5; ao.position.set(0, sy + 0.001, -0.005);
    grp.add(ao);

    const cols = def.skus.length;
    const span = innerW * (cols === 3 ? 0.68 : 0.78);
    for (const [ri, rz] of [[0, 0.064], [1, -0.048]]) {
      for (let i = 0; i < cols; i++) {
        const sku = def.skus[i];
        const frac = cols === 1 ? 0 : (i / (cols - 1) - 0.5);
        const bx = frac * span + (ri ? 0.014 : 0);
        const hJit = ((i + s) % 3 === 1 ? 0.008 : 0);
        const yaw = ((i * 7 + s * 3 + ri) % 5 - 2) * 0.07;
        const wrapMat = makeLabeledCanMat(THREE, sku, def.kind === 'carton' ? 0.46 : 0.28, def.kind === 'can' ? 0.30 : 0.10);
        if (def.kind === 'can') {
          addLabeledCan(THREE, grp, bx, sy, rz, def.r, def.h + hJit, wrapMat, rimAl, yaw);
        } else if (def.kind === 'bottle') {
          const bodyMat = new THREE.MeshStandardMaterial({ color: sku.body, roughness: 0.18, metalness: 0.14 });
          const capMat = new THREE.MeshStandardMaterial({ color: sku.cap, roughness: 0.30, metalness: 0.06 });
          addLabeledBottle(THREE, grp, bx, sy, rz, def.r, def.h + hJit, bodyMat, wrapMat, capMat, yaw);
        } else {
          const roofMat = new THREE.MeshStandardMaterial({ color: sku.roof || 0xe2e8f0, roughness: 0.52, metalness: 0.02 });
          addLabeledCarton(THREE, grp, bx, sy, rz, def.w, def.h + hJit, def.d, wrapMat, roofMat, yaw * 0.5);
        }
      }
    }
  }
}

export function addShoppedShelfFacings(THREE, shelfObj, cueGrp, size) {
  const hz = (size?.z || 0.45) * 0.5;
  // Measure physical front lip Z of each shelf deck directly from shelfObj mesh (clamped <= hz - 0.052 so ZERO items overhang past recessed middle/upper shelves!)
  const measureLipZ = (yDeck) => {
    let maxZ = -Infinity;
    shelfObj.traverse(n => {
      if (!n.isMesh || !n.geometry?.attributes?.position) return;
      const p = n.geometry.attributes.position;
      for (let i = 0; i < p.count; i++) { const vy = p.getY(i), vz = p.getZ(i); if (Math.abs(p.getX(i)) <= 0.52 && vy >= yDeck - 0.045 && vy <= yDeck + 0.008 && vz > maxZ) maxZ = vz; }
    });
    return Math.min(isFinite(maxZ) ? maxZ : hz - 0.055, hz - 0.052);
  };
  const lipHi = measureLipZ(1.07), lipLo = measureLipZ(0.72);
  const pockets = [
    { x0: -0.56, x1: 0.56, y0: 1.712, y1: 2.04, zMin: lipHi - 0.18, lipZ: lipHi },
    { x0: -0.14, x1: 0.11, y0: 1.075, y1: 1.37, zMin: lipHi - 0.145, lipZ: lipHi },
    { x0:  0.10, x1: 0.34, y0: 0.740, y1: 1.03, zMin: lipLo - 0.145, lipZ: lipLo }
  ];
  const inAnyPocket = (x, y, z) => pockets.some(p => x >= p.x0 && x <= p.x1 && y >= p.y0 && y <= p.y1 && z >= p.zMin);
  shelfObj.traverse(n => {
    if (!n.isMesh || !n.geometry?.attributes?.position) return;
    const geo = n.geometry, pos = geo.attributes.position, idx = geo.index, keep = [];
    // Compress lower/mid FBX product rows vertically (0.82x from shelf base) so >= 7 cm air gap separates can lids from steel shelf bar above!
    for (let i = 0; i < pos.count; i++) {
      const vx = pos.getX(i), vy = pos.getY(i), vz = pos.getZ(i);
      if (Math.abs(vx) < 0.54 && vz > lipLo - 0.16) {
        if (vy > 0.39 && vy < 0.735) pos.setY(i, 0.39 + (vy - 0.39) * 0.80);
        else if (vy > 0.76 && vy < 1.065) pos.setY(i, 0.76 + (vy - 0.76) * 0.82);
      }
    }
    pos.needsUpdate = true;
    const triCount = idx ? (idx.count / 3) : Math.floor(pos.count / 3);
    for (let t = 0; t < triCount; t++) {
      const a = idx ? idx.getX(t * 3) : t * 3, b = idx ? idx.getX(t * 3 + 1) : t * 3 + 1, c = idx ? idx.getX(t * 3 + 2) : t * 3 + 2;
      if (!inAnyPocket((pos.getX(a) + pos.getX(b) + pos.getX(c)) / 3, (pos.getY(a) + pos.getY(b) + pos.getY(c)) / 3, (pos.getZ(a) + pos.getZ(b) + pos.getZ(c)) / 3)) keep.push(a, b, c);
    }
    if (keep.length > 0 && keep.length < triCount * 3) geo.setIndex(new THREE.BufferAttribute(pos.count > 65535 ? new Uint32Array(keep) : new Uint16Array(keep), 1));
  });

  // Light brushed gondola steel backs + bold FULL-WIDTH 2.8 cm horizontal steel shelf bars with bright front price rails!
  const backMat = new THREE.MeshStandardMaterial({ color: 0xcfd7e0, roughness: 0.64, metalness: 0.24 });
  const deckMat = new THREE.MeshStandardMaterial({ color: 0xcbd4de, roughness: 0.44, metalness: 0.36 });
  const railMat = new THREE.MeshStandardMaterial({ color: 0xe6ecf2, roughness: 0.34, metalness: 0.42 });
  const rimAl = new THREE.MeshStandardMaterial({ color: 0xe2e8f0, roughness: 0.20, metalness: 0.88 });
  for (const [yBot, lZ] of [[0.740, lipLo], [1.075, lipHi], [1.400, lipHi], [1.682, lipHi]]) {
    const bar = new THREE.Mesh(new THREE.BoxGeometry(1.12, 0.028, 0.165), deckMat); bar.position.set(0, yBot + 0.014, lZ - 0.0825); bar.castShadow = bar.receiveShadow = true;
    const rail = new THREE.Mesh(new THREE.BoxGeometry(1.124, 0.026, 0.008), railMat); rail.position.set(0, yBot + 0.014, lZ + 0.002);
    cueGrp.add(bar, rail);
  }
  for (const p of pockets) {
    const back = new THREE.Mesh(new THREE.BoxGeometry(p.x1 - p.x0, p.y1 - p.y0, 0.010), backMat);
    back.position.set((p.x0 + p.x1) * 0.5, (p.y0 + p.y1) * 0.5, p.lipZ - 0.140); cueGrp.add(back);
  }
  const addBoxPack = (x, y, wantZ, lipZ, w, h, d, sku, topHex, yaw = 0) => {
    const face = makeLabeledCanMat(THREE, sku, 0.44, 0.06);
    const side = new THREE.MeshStandardMaterial({ color: topHex, roughness: 0.54, metalness: 0.04 });
    const box = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), [side, side, side, side, face, face]);
    box.position.set(x, y + h * 0.5, Math.min(wantZ, lipZ - d * 0.5 - 0.014)); box.rotation.y = yaw; box.castShadow = true; cueGrp.add(box);
  };
  const heroMat = makeLabeledCanMat(THREE, { brand: 'SPARK', sub: 'COLA 355mL', bg: '#c81e1e', band: '#0f172a', accent: '#fbbf24' }, 0.28, 0.30);
  const limeMat = makeLabeledCanMat(THREE, { brand: 'FROST', sub: 'LIME 355mL', bg: '#15803d', band: '#052e16', accent: '#a3e635' }, 0.28, 0.30);
  // Every box & can rests squarely on 2.8 cm steel deckTopY (1.103 / 0.768), >= 7 cm above lower can lids, frontZ <= lipZ - 0.014!
  addLabeledCan(THREE, cueGrp, -0.17, 1.103, lipHi - 0.050, 0.036, 0.134, heroMat, rimAl, 0.22);
  addBoxPack(-0.08, 1.103, lipHi - 0.064, lipHi, 0.088, 0.214, 0.068, { brand: 'SUNRISE', sub: 'HONEY OATS', bg: '#d97706', band: '#7c2d12', accent: '#fef08a' }, 0xb45309, 0.04);
  addBoxPack( 0.05, 1.103, lipHi - 0.056, lipHi, 0.090, 0.208, 0.066, { brand: 'CRISP', sub: 'CRACKERS', bg: '#b91c1c', band: '#450a0a', accent: '#fde68a' }, 0x991b1b, -0.04);
  addBoxPack( 0.27, 0.768, lipLo - 0.060, lipLo, 0.094, 0.194, 0.068, { brand: 'GRANOLA', sub: 'CRUNCH', bg: '#0f766e', band: '#042f2e', accent: '#fde68a' }, 0x115e59, -0.03);
  addBoxPack( 0.16, 0.768, lipLo - 0.088, lipLo, 0.090, 0.188, 0.064, { brand: 'GOLDEN', sub: 'CORN FLAKES', bg: '#ca8a04', band: '#713f12', accent: '#fef9c3' }, 0xa16207, 0.04);
  addLabeledCan(THREE, cueGrp,  0.15, 0.768, lipLo - 0.051, 0.035, 0.132, limeMat, rimAl, 0.34);
}

export function customizeDiningPlate(THREE, plateObj, variant) {
  if (!plateObj || !variant) return;
  plateObj.traverse(n => { if (n.isMesh) n.visible = false; });
  const grp = new THREE.Group();
  grp.name = `dining-setting-${variant}`;

  const whiteCer = new THREE.MeshStandardMaterial({ color: 0xf8fafc, roughness: 0.28, metalness: 0.04 });
  const navyCer = new THREE.MeshStandardMaterial({ color: 0x1e3a5f, roughness: 0.36, metalness: 0.06 });
  const steelMat = new THREE.MeshStandardMaterial({ color: 0xe2e8f0, roughness: 0.20, metalness: 0.85 });

  if (variant === 'eaten_entree') {
    // Sculpted organic dinner: seared grilled steak medallion w/ char marks, herb potato mound, clustered broccoli florets, glazed carrots & fork bite!
    const dish = new THREE.Mesh(new THREE.CylinderGeometry(0.125, 0.095, 0.016, 24), whiteCer);
    dish.position.y = 0.008; dish.castShadow = dish.receiveShadow = true;
    const rim = new THREE.Mesh(new THREE.TorusGeometry(0.120, 0.006, 8, 24), navyCer);
    rim.rotation.x = Math.PI * 0.5; rim.position.y = 0.015;
    const searMat = new THREE.MeshStandardMaterial({ color: 0x6f371b, roughness: 0.62, metalness: 0.04 });
    const charMat = new THREE.MeshStandardMaterial({ color: 0x2b140a, roughness: 0.78 });
    const potMat = new THREE.MeshStandardMaterial({ color: 0xe6c88c, roughness: 0.78 });
    const carMat = new THREE.MeshStandardMaterial({ color: 0xea6a1e, roughness: 0.34, metalness: 0.06 });
    const greens = [0x2d6a36, 0x3d8443, 0x23532b].map(h => new THREE.MeshStandardMaterial({ color: h, roughness: 0.76 }));
    const steak = new THREE.Mesh(new THREE.SphereGeometry(0.046, 16, 12), searMat);
    steak.scale.set(1.22, 0.36, 0.82); steak.position.set(-0.026, 0.024, -0.012); steak.rotation.y = 0.25; steak.castShadow = true;
    grp.add(dish, rim, steak);
    for (let g = -1; g <= 1; g++) { const mk = new THREE.Mesh(new THREE.CapsuleGeometry(0.0022, 0.046, 4, 6), charMat); mk.rotation.set(Math.PI * 0.5, 0, -0.55); mk.position.set(-0.026 + g * 0.017, 0.040, -0.012); grp.add(mk); }
    for (const [px, pz, r] of [[0.036, 0.036, 0.022], [0.056, 0.022, 0.018], [0.026, 0.056, 0.017], [0.048, 0.048, 0.016]]) { const m = new THREE.Mesh(new THREE.SphereGeometry(r, 12, 10), potMat); m.scale.set(1.1, 0.68, 1.0); m.position.set(px, 0.024, pz); m.castShadow = true; grp.add(m); }
    for (const [bx, bz, r, gi] of [[0.030, -0.042, 0.015, 0], [0.048, -0.034, 0.014, 1], [0.038, -0.056, 0.013, 2], [0.018, -0.052, 0.013, 1], [0.054, -0.050, 0.012, 0]]) { const fl = new THREE.Mesh(new THREE.IcosahedronGeometry(r, 1), greens[gi]); fl.position.set(bx, 0.026, bz); fl.castShadow = true; grp.add(fl); }
    for (const [cx, cz, ry] of [[-0.008, -0.062, 0.2], [0.006, -0.070, -0.3], [-0.020, -0.072, 0.5]]) { const cr = new THREE.Mesh(new THREE.CylinderGeometry(0.012, 0.012, 0.006, 12), carMat); cr.position.set(cx, 0.020, cz); cr.rotation.set(0.14, ry, 0.08); grp.add(cr); }
    const bite = new THREE.Mesh(new THREE.SphereGeometry(0.013, 10, 8), searMat);
    bite.scale.set(1.15, 0.66, 0.88); bite.position.set(-0.002, 0.023, 0.046); bite.castShadow = true;
    const napkin = new THREE.Mesh(new THREE.BoxGeometry(0.078, 0.009, 0.145), new THREE.MeshStandardMaterial({ color: 0xb95c3b, roughness: 0.90 }));
    napkin.position.set(-0.165, 0.005, 0.01); napkin.rotation.y = 0.08;
    grp.add(bite, napkin);
  } else {
    // Unoccupied opposite place: distinct matte-navy ceramic soup/salad bowl on woven mat + cream napkin & spoon
    const matDisk = new THREE.Mesh(new THREE.CylinderGeometry(0.145, 0.145, 0.005, 24), new THREE.MeshStandardMaterial({ color: 0xc2a882, roughness: 0.92 }));
    matDisk.position.y = 0.0025; matDisk.receiveShadow = true;
    const bowlOut = new THREE.Mesh(new THREE.CylinderGeometry(0.092, 0.058, 0.066, 22), navyCer);
    bowlOut.position.y = 0.036; bowlOut.castShadow = bowlOut.receiveShadow = true;
    const bowlIn = new THREE.Mesh(new THREE.CylinderGeometry(0.084, 0.056, 0.012, 22), whiteCer);
    bowlIn.position.y = 0.064;
    const napkin = new THREE.Mesh(new THREE.BoxGeometry(0.072, 0.009, 0.138), new THREE.MeshStandardMaterial({ color: 0xeae2d3, roughness: 0.90 }));
    napkin.position.set(0.148, 0.006, 0.0); napkin.rotation.y = -0.06;
    const spoon = new THREE.Mesh(new THREE.BoxGeometry(0.010, 0.005, 0.130), steelMat);
    spoon.position.set(0.150, 0.013, 0.0);
    grp.add(matDisk, bowlOut, bowlIn, napkin, spoon);
  }
  plateObj.add(grp);
}

export function dressClinicReceptionDesk(THREE, deskObj, tpl) {
  if (!deskObj || !tpl) return;
  const W = tpl.size?.x || 2.24, D = tpl.size?.z || 1.23;
  const topY = tpl.surfaces?.flatTopY || 0.78;
  const grp = new THREE.Group();
  grp.name = 'clinic-reception-dressing';

  // 1. Curved architectural medical reception modesty front skirt enclosing café pedestal (strictly within desk bounds!)
  const skirtMat = new THREE.MeshStandardMaterial({ color: 0x1f4b57, roughness: 0.64, metalness: 0.08 });
  const steelMat = new THREE.MeshStandardMaterial({ color: 0x94a3b8, roughness: 0.30, metalness: 0.68 });
  const oakMat = new THREE.MeshStandardMaterial({ color: 0x8f623c, roughness: 0.68, metalness: 0.04 });
  const skirtH = Math.max(0.52, topY - 0.09);
  const segs = 12, rx = W * 0.43, rz = D * 0.24, zBase = D * 0.10;
  for (let i = 0; i < segs; i++) {
    const a0 = -Math.PI * 0.44 + (i / segs) * Math.PI * 0.88;
    const a1 = -Math.PI * 0.44 + ((i + 1) / segs) * Math.PI * 0.88;
    const x0 = Math.sin(a0) * rx, z0 = zBase + Math.cos(a0) * rz;
    const x1 = Math.sin(a1) * rx, z1 = zBase + Math.cos(a1) * rz;
    const len = Math.hypot(x1 - x0, z1 - z0) + 0.012;
    const midX = (x0 + x1) * 0.5, midZ = (z0 + z1) * 0.5;
    const ang = -Math.atan2(z1 - z0, x1 - x0);
    const panel = new THREE.Mesh(new THREE.BoxGeometry(len, skirtH, 0.036), skirtMat);
    panel.position.set(midX, 0.055 + skirtH * 0.5, midZ);
    panel.rotation.y = ang; panel.castShadow = panel.receiveShadow = true;
    const kick = new THREE.Mesh(new THREE.BoxGeometry(len + 0.002, 0.055, 0.042), steelMat);
    kick.position.set(midX, 0.028, midZ); kick.rotation.y = ang;
    const reveal = new THREE.Mesh(new THREE.BoxGeometry(len + 0.002, 0.022, 0.042), steelMat);
    reveal.position.set(midX, topY - 0.042, midZ); reveal.rotation.y = ang;
    grp.add(panel, kick, reveal);
    if (i % 2 === 1) {
      const slat = new THREE.Mesh(new THREE.BoxGeometry(0.026, skirtH - 0.08, 0.014), oakMat);
      slat.position.set(midX, 0.055 + skirtH * 0.5, midZ + 0.022 * Math.cos(ang));
      slat.rotation.y = ang; grp.add(slat);
    }
  }

  // 2. Customer-side intake forms tray + printed form stack + pen cup + loose check-in pen in open sightline
  const trayMat = new THREE.MeshStandardMaterial({ color: 0x2a3542, roughness: 0.56, metalness: 0.16 });
  const tray = new THREE.Mesh(new THREE.BoxGeometry(0.24, 0.022, 0.30), trayMat);
  tray.position.set(0.20, topY + 0.011, 0.12); tray.rotation.y = -0.06; tray.castShadow = true;
  let formMat = new THREE.MeshStandardMaterial({ color: 0xf8fafc, roughness: 0.80 });
  if (typeof document !== 'undefined') {
    const c = document.createElement('canvas'); c.width = 192; c.height = 256;
    const ctx = c.getContext('2d');
    ctx.fillStyle = '#f8fafc'; ctx.fillRect(0, 0, 192, 256);
    ctx.fillStyle = '#1b5563'; ctx.fillRect(10, 12, 172, 28);
    ctx.fillStyle = '#ffffff'; ctx.font = 'bold 14px "Segoe UI", sans-serif';
    ctx.fillText('PATIENT INTAKE', 30, 31);
    ctx.fillStyle = '#94a3b8';
    for (let y = 58; y < 230; y += 22) ctx.fillRect(16, y, 160, 4);
    const tex = new THREE.CanvasTexture(c);
    if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
    formMat = new THREE.MeshStandardMaterial({ map: tex, roughness: 0.78 });
  }
  const sheet = new THREE.Mesh(new THREE.BoxGeometry(0.205, 0.012, 0.265), formMat);
  sheet.position.set(0.20, topY + 0.025, 0.12); sheet.rotation.y = -0.04;
  const cup = new THREE.Mesh(new THREE.CylinderGeometry(0.032, 0.028, 0.086, 14), skirtMat);
  cup.position.set(0.35, topY + 0.043, -0.02); cup.castShadow = true;
  const penBlue = new THREE.MeshStandardMaterial({ color: 0x1d4ed8, roughness: 0.32, metalness: 0.20 });
  const penDark = new THREE.MeshStandardMaterial({ color: 0x0f172a, roughness: 0.36, metalness: 0.25 });
  for (const [dx, rz, mat] of [[-0.008, 0.16, penBlue], [0.009, -0.14, penDark]]) {
    const p = new THREE.Mesh(new THREE.CylinderGeometry(0.004, 0.0035, 0.132, 8), mat);
    p.position.set(0.35 + dx, topY + 0.066, -0.02); p.rotation.z = rz; grp.add(p);
  }
  const loosePen = new THREE.Mesh(new THREE.CylinderGeometry(0.0045, 0.0035, 0.138, 8), penBlue);
  loosePen.position.set(0.04, topY + 0.006, 0.18);
  loosePen.rotation.set(Math.PI * 0.5, 0, -0.46);
  grp.add(tray, sheet, cup, loosePen);
  deskObj.add(grp);
}

let warmIntPlasterMat = null, warmExtPlasterMat = null;
export function dressResidentialPlasterWalls(THREE, shellGroup) {
  if (!shellGroup || typeof document === 'undefined') return;
  const mats = getInteriorMaterials(THREE);
  if (!mats?.intWall && !mats?.extWall) return;
  // True non-periodic pixel-hash smooth matte painted plaster (<= +-2 RGB micro-grain, ZERO diagonal lattice/speckles!)
  const makePlaster = (r0, g0, b0, seed) => {
    const c = document.createElement('canvas'); c.width = 256; c.height = 256;
    const ctx = c.getContext('2d'), img = ctx.createImageData(256, 256), d = img.data;
    for (let y = 0; y < 256; y++) {
      for (let x = 0; x < 256; x++) {
        let h = Math.imul(x + 374761393, 668265263) ^ Math.imul(y + 1274126177, 2246822519) ^ seed;
        h = Math.imul(h ^ (h >>> 13), 1274126177); h = (h ^ (h >>> 16)) >>> 0;
        const n = ((h & 255) / 255 - 0.5) * 4.0; // subtle +-2.0 RGB fine smooth plaster grain
        const idx = (y * 256 + x) * 4;
        d[idx] = Math.min(255, Math.max(0, Math.round(r0 + n)));
        d[idx + 1] = Math.min(255, Math.max(0, Math.round(g0 + n)));
        d[idx + 2] = Math.min(255, Math.max(0, Math.round(b0 + n)));
        d[idx + 3] = 255;
      }
    }
    ctx.putImageData(img, 0, 0);
    const tex = new THREE.CanvasTexture(c);
    tex.wrapS = tex.wrapT = THREE.RepeatWrapping; tex.repeat.set(2, 2);
    tex.minFilter = THREE.LinearMipmapLinearFilter; tex.magFilter = THREE.LinearFilter; tex.anisotropy = 4;
    if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
    return new THREE.MeshStandardMaterial({ map: tex, roughness: 0.92, metalness: 0.0, envMapIntensity: 0.20 });
  };
  if (!warmIntPlasterMat) warmIntPlasterMat = makePlaster(227, 221, 210, 0x9e3779b1); // #e3ddd2 warm cream-linen
  if (!warmExtPlasterMat) warmExtPlasterMat = makePlaster(219, 212, 199, 0x85ebca6b); // #dbd4c7 warm sand-plaster
  const swapMat = m => (m === mats.intWall ? warmIntPlasterMat : (m === mats.extWall ? warmExtPlasterMat : m));
  shellGroup.traverse(n => {
    if (!n.isMesh || !n.material) return;
    n.material = Array.isArray(n.material) ? n.material.map(swapMat) : swapMat(n.material);
  });
}

export function dressShopEntranceCanopy(THREE, shellGroup, dressed, layout) {
  const can = layout?.exterior?.canopies?.[0];
  if (!can || !Array.isArray(can.rect) || !shellGroup || !dressed || typeof document === 'undefined') return;
  const [x0, z0, x1, z1] = can.rect;
  const wA = dressed.toWorld(x0, 0, z0), wB = dressed.toWorld(x1, 0, z1);
  const cMinX = Math.min(wA.x, wB.x), cMaxX = Math.max(wA.x, wB.x);
  const cMinZ = Math.min(wA.z, wB.z), cMaxZ = Math.max(wA.z, wB.z);
  const cw = cMaxX - cMinX, cd = cMaxZ - cMinZ, cx = (cMinX + cMaxX) * 0.5, cz = (cMinZ + cMaxZ) * 0.5;

  // Locate exact canopy slab in shellGroup to match its clipped cutaway Y bounds (0 overhang/clip!)
  shellGroup.updateMatrixWorld(true);
  let topY = Math.min(2.22, Number(can.height || 2.5)), botY = topY - Number(can.thickness || 0.3);
  const box = new THREE.Box3();
  const cTexCanvas = document.createElement('canvas'); cTexCanvas.width = 512; cTexCanvas.height = 256;
  const cctx = cTexCanvas.getContext('2d');
  cctx.fillStyle = '#1b4332'; cctx.fillRect(0, 0, 512, 256);
  for (let x = 0; x < 512; x += 32) {
    cctx.fillStyle = x % 64 === 0 ? '#163829' : '#21503c';
    cctx.fillRect(x, 0, 29, 256);
    cctx.fillStyle = 'rgba(10, 24, 18, 0.45)'; cctx.fillRect(x + 29, 0, 3, 256);
  }
  const awnTex = new THREE.CanvasTexture(cTexCanvas);
  if (THREE.SRGBColorSpace) awnTex.colorSpace = THREE.SRGBColorSpace;
  awnTex.anisotropy = 4;
  const awnMat = new THREE.MeshStandardMaterial({ map: awnTex, roughness: 0.72, metalness: 0.08 });
  shellGroup.traverse(n => {
    if (!n.isMesh) return;
    box.setFromObject(n);
    const sz = box.getSize(new THREE.Vector3());
    const ctr = box.getCenter(new THREE.Vector3());
    if (sz.x > cw * 0.75 && sz.z > cd * 0.70 && sz.y < 0.85 && Math.abs(ctr.z - cz) < 0.6) {
      topY = box.max.y; botY = box.min.y;
      n.material = awnMat;
    }
  });
  const slabH = Math.max(0.18, topY - botY), midY = (topY + botY) * 0.5;
  const grp = new THREE.Group(); grp.name = 'shop-canopy-fascia';
  const trimMat = new THREE.MeshStandardMaterial({ color: 0x1e293b, roughness: 0.44, metalness: 0.42 });
  const fEdge = new THREE.Mesh(new THREE.BoxGeometry(cw + 0.02, slabH + 0.04, 0.04), trimMat); fEdge.position.set(cx, midY, cMaxZ + 0.01);
  const sL = new THREE.Mesh(new THREE.BoxGeometry(0.04, slabH + 0.04, cd + 0.02), trimMat); sL.position.set(cMinX - 0.01, midY, cz);
  const sR = sL.clone(); sR.position.x = cMaxX + 0.01;
  const sc = document.createElement('canvas'); sc.width = 1024; sc.height = 128; const sctx = sc.getContext('2d');
  sctx.fillStyle = '#153b2c'; sctx.fillRect(0, 0, 1024, 128); sctx.fillStyle = '#c81e1e'; sctx.fillRect(0, 0, 1024, 16);
  sctx.fillStyle = '#eab308'; sctx.fillRect(0, 112, 1024, 16); sctx.fillStyle = '#ffffff'; sctx.font = 'bold 54px "Segoe UI", sans-serif'; sctx.textAlign = 'center';
  sctx.fillText('CORNER MARKET  ·  FRESH GROCERIES', 512, 78);
  const signTex = new THREE.CanvasTexture(sc); if (THREE.SRGBColorSpace) signTex.colorSpace = THREE.SRGBColorSpace; signTex.anisotropy = 4;
  const sign = new THREE.Mesh(new THREE.PlaneGeometry(cw - 0.16, Math.max(0.24, slabH * 0.92)), new THREE.MeshStandardMaterial({ map: signTex, roughness: 0.38, metalness: 0.08 }));
  sign.position.set(cx, midY, cMaxZ + 0.032);
  const topCap = new THREE.Mesh(new THREE.PlaneGeometry(cw - 0.04, cd - 0.04), awnMat); topCap.rotation.x = -Math.PI * 0.5; topCap.position.set(cx, topY + 0.008, cz);
  grp.add(fEdge, sL, sR, sign, topCap); shellGroup.add(grp);
}



