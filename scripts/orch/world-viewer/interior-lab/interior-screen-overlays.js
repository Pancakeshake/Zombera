/* interior-screen-overlays.js - High-contrast procedural display & glass-door overlays
   for Zombera Interior Lab. Provides continuous, artifact-free surfaces for:
     - clinic_schedule / clinic_reception (workstation monitors)
     - oled_tv (65" widescreen living-room broadcast artwork, zero diagonal split)
     - vitals_ecg (bedside clinical ECG / SpO2 / NIBP telemetry monitor)
     - beverage_cooler (stocked upright glass-door cooler with aluminum frame & chilled rows) */

function drawClinicMonitorCanvas(variant) {
  const c = document.createElement('canvas');
  c.width = 512; c.height = 300;
  const ctx = c.getContext('2d');
  ctx.fillStyle = '#182230';
  ctx.fillRect(0, 0, 512, 300);
  ctx.fillStyle = '#243548';
  ctx.fillRect(0, 0, 512, 42);
  ctx.fillStyle = '#5ea8a7';
  ctx.fillRect(0, 39, 512, 3);
  ctx.fillStyle = '#e2e8f0';
  ctx.font = 'bold 17px "Segoe UI", sans-serif';
  const hdr = variant === 'clinic_reception'
    ? 'RECEPTION · PATIENT CHECK-IN'
    : 'CLINIC ROSTER · CONSULTING SCHEDULE';
  ctx.fillText(hdr, 18, 27);

  ctx.fillStyle = '#131c27';
  ctx.fillRect(0, 42, 118, 258);
  const nav = ['Overview', 'Consult 1', 'Consult 2', 'Triage', 'Records', 'Supplies'];
  ctx.font = '13px "Segoe UI", sans-serif';
  nav.forEach((lbl, idx) => {
    if (idx === 1) { ctx.fillStyle = '#243a4d'; ctx.fillRect(8, 56 + idx * 34, 102, 26); }
    ctx.fillStyle = idx === 1 ? '#e2e8f0' : '#94a3b8';
    ctx.fillText(lbl, 16, 74 + idx * 34);
  });

  const rows = [
    ['09:00', 'Room 1 · General Intake', 'ACTIVE'],
    ['09:30', 'Room 2 · Wound Dressing', 'READY'],
    ['10:15', 'Room 3 · Vitals Check', 'QUEUED'],
    ['11:00', 'Supply Inventory Audit', 'PENDING'],
    ['13:30', 'Shift Handover Report', 'DRAFT']
  ];
  rows.forEach((r, idx) => {
    const y = 60 + idx * 44;
    ctx.fillStyle = idx % 2 === 0 ? '#1e2c3d' : '#1b2736';
    ctx.fillRect(132, y, 364, 34);
    ctx.fillStyle = '#cbd5e1';
    ctx.font = 'bold 13px Consolas, monospace';
    ctx.fillText(r[0], 144, y + 22);
    ctx.font = '13px "Segoe UI", sans-serif';
    ctx.fillStyle = '#e2e8f0';
    ctx.fillText(r[1], 204, y + 22);
    ctx.fillStyle = idx === 0 ? '#5ea8a7' : '#94a3b8';
    ctx.font = 'bold 11px Consolas, monospace';
    ctx.fillText(r[2], 426, y + 21);
  });
  return c;
}

function drawOledTvCanvas() {
  const c = document.createElement('canvas');
  c.width = 768; c.height = 432;
  const ctx = c.getContext('2d');

  // Continuous golden-hour coastal valley broadcast (zero diagonal seam or harsh reflection)
  const sky = ctx.createLinearGradient(0, 0, 0, 268);
  sky.addColorStop(0, '#1e3a5f');
  sky.addColorStop(0.48, '#3b6d8f');
  sky.addColorStop(0.82, '#c0825a');
  sky.addColorStop(1, '#e6b17a');
  ctx.fillStyle = sky;
  ctx.fillRect(0, 0, 768, 270);

  // Soft setting sun disc + warm horizon glow
  const sun = ctx.createRadialGradient(545, 195, 8, 545, 195, 130);
  sun.addColorStop(0, 'rgba(255, 244, 214, 0.92)');
  sun.addColorStop(0.32, 'rgba(246, 189, 128, 0.42)');
  sun.addColorStop(1, 'rgba(246, 189, 128, 0)');
  ctx.fillStyle = sun;
  ctx.fillRect(380, 50, 320, 240);

  // Distant mountain ridges
  ctx.fillStyle = '#334d66';
  ctx.beginPath();
  ctx.moveTo(0, 255);
  ctx.lineTo(115, 178); ctx.lineTo(245, 222); ctx.lineTo(390, 165);
  ctx.lineTo(520, 212); ctx.lineTo(655, 172); ctx.lineTo(768, 218);
  ctx.lineTo(768, 285); ctx.lineTo(0, 285); ctx.closePath();
  ctx.fill();

  // Midground forested hills
  ctx.fillStyle = '#243a47';
  ctx.beginPath();
  ctx.moveTo(0, 274);
  ctx.lineTo(175, 228); ctx.lineTo(340, 256); ctx.lineTo(560, 232);
  ctx.lineTo(768, 260); ctx.lineTo(768, 310); ctx.lineTo(0, 310); ctx.closePath();
  ctx.fill();

  // Calm bay water with gentle horizontal sun shimmer
  const sea = ctx.createLinearGradient(0, 266, 0, 376);
  sea.addColorStop(0, '#2a4d69');
  sea.addColorStop(0.55, '#1e3b52');
  sea.addColorStop(1, '#142636');
  ctx.fillStyle = sea;
  ctx.fillRect(0, 266, 768, 114);
  for (let i = 0; i < 9; i++) {
    const y = 276 + i * 10;
    const w = 128 - i * 8;
    ctx.fillStyle = `rgba(246, 200, 146, ${(0.28 - i * 0.025).toFixed(3)})`;
    ctx.fillRect(545 - w * 0.5, y, w, 3);
  }

  // Broadcast lower-third weather/news band for unmistakable living-room TV readability
  ctx.fillStyle = 'rgba(13, 21, 33, 0.90)';
  ctx.fillRect(0, 374, 768, 58);
  ctx.fillStyle = '#d97706';
  ctx.fillRect(0, 374, 152, 58);
  ctx.fillStyle = '#fffbeb';
  ctx.font = 'bold 20px "Segoe UI", sans-serif';
  ctx.fillText('CHANNEL 4', 20, 410);
  ctx.fillStyle = '#f1f5f9';
  ctx.font = 'bold 18px "Segoe UI", sans-serif';
  ctx.fillText('EVENING REGIONAL FORECAST · COASTAL ADVISORY', 172, 401);
  ctx.fillStyle = '#93c5fd';
  ctx.font = '14px Consolas, monospace';
  ctx.fillText('CLEAR 18°C · LIGHT WESTERLY BREEZE · LOCAL ROADWAYS OPEN', 172, 422);

  // Thin crisp dark outer screen border
  ctx.strokeStyle = '#0a0f17';
  ctx.lineWidth = 8;
  ctx.strokeRect(4, 4, 760, 424);
  return c;
}

function drawVitalsEcgCanvas() {
  const c = document.createElement('canvas');
  c.width = 512; c.height = 340;
  const ctx = c.getContext('2d');

  ctx.fillStyle = '#08111c';
  ctx.fillRect(0, 0, 512, 340);

  // Subtle diagnostic grid lines
  ctx.strokeStyle = 'rgba(56, 189, 248, 0.08)';
  ctx.lineWidth = 1;
  for (let x = 24; x < 512; x += 28) { ctx.beginPath(); ctx.moveTo(x, 42); ctx.lineTo(x, 326); ctx.stroke(); }
  for (let y = 42; y < 340; y += 28) { ctx.beginPath(); ctx.moveTo(12, y); ctx.lineTo(500, y); ctx.stroke(); }

  // Header strip
  ctx.fillStyle = '#112236';
  ctx.fillRect(0, 0, 512, 40);
  ctx.fillStyle = '#e2e8f0';
  ctx.font = 'bold 16px Consolas, monospace';
  ctx.fillText('EXAM 1 · PATIENT TELEMETRY', 16, 26);
  ctx.fillStyle = '#4ade80';
  ctx.fillText('SINUS NORMAL', 376, 26);

  // Row 1: Green ECG Lead II waveform + HR readout
  ctx.strokeStyle = '#22c55e';
  ctx.lineWidth = 3.5;
  ctx.beginPath();
  for (let x = 18; x <= 338; x += 2) {
    const p = ((x - 18) % 88) / 88;
    let dy = 0;
    if (p > 0.14 && p < 0.22) dy = -8 * Math.sin(((p - 0.14) / 0.08) * Math.PI);
    else if (p > 0.28 && p < 0.32) dy = 10;
    else if (p >= 0.32 && p < 0.37) dy = -48;
    else if (p >= 0.37 && p < 0.42) dy = 18;
    else if (p > 0.54 && p < 0.68) dy = -14 * Math.sin(((p - 0.54) / 0.14) * Math.PI);
    if (x === 18) ctx.moveTo(x, 118 + dy); else ctx.lineTo(x, 118 + dy);
  }
  ctx.stroke();
  ctx.fillStyle = '#4ade80';
  ctx.font = 'bold 14px Consolas, monospace';
  ctx.fillText('HR bpm', 362, 74);
  ctx.font = 'bold 54px Consolas, monospace';
  ctx.fillText('74', 362, 128);

  // Row 2: Cyan SpO2 pleth waveform + readout
  ctx.strokeStyle = '#38bdf8';
  ctx.lineWidth = 3.2;
  ctx.beginPath();
  for (let x = 18; x <= 338; x += 2) {
    const p = ((x - 18) % 88) / 88;
    const wave = -24 * Math.pow(Math.sin(p * Math.PI), 2) - 7 * Math.exp(-Math.pow((p - 0.65) / 0.1, 2));
    if (x === 18) ctx.moveTo(x, 214 + wave); else ctx.lineTo(x, 214 + wave);
  }
  ctx.stroke();
  ctx.fillStyle = '#38bdf8';
  ctx.font = 'bold 14px Consolas, monospace';
  ctx.fillText('SpO2 %', 362, 174);
  ctx.font = 'bold 50px Consolas, monospace';
  ctx.fillText('98', 362, 224);

  // Row 3: Amber NIBP + Resp strip
  ctx.fillStyle = '#101d2d';
  ctx.fillRect(16, 252, 480, 72);
  ctx.fillStyle = '#fbbf24';
  ctx.font = 'bold 14px Consolas, monospace';
  ctx.fillText('NIBP mmHg', 30, 276);
  ctx.font = 'bold 34px Consolas, monospace';
  ctx.fillText('118 / 76', 30, 312);
  ctx.fillStyle = '#cbd5e1';
  ctx.font = 'bold 14px Consolas, monospace';
  ctx.fillText('RESP /min', 292, 276);
  ctx.font = 'bold 34px Consolas, monospace';
  ctx.fillText('16', 292, 312);
  ctx.fillStyle = '#94a3b8';
  ctx.font = 'bold 14px Consolas, monospace';
  ctx.fillText('TEMP °C', 404, 276);
  ctx.font = 'bold 30px Consolas, monospace';
  ctx.fillText('36.8', 404, 311);

  ctx.strokeStyle = '#1e293b';
  ctx.lineWidth = 10;
  ctx.strokeRect(5, 5, 502, 330);
  return c;
}

function drawBeverageCoolerCanvas(isDairy = false) {
  const c = document.createElement('canvas');
  c.width = 440; c.height = 960;
  const ctx = c.getContext('2d');

  // Outer dark anodized steel cabinet frame
  ctx.fillStyle = '#1b222c';
  ctx.fillRect(0, 0, 440, 960);

  // Illuminated top brand header panel (distinct signage per merchandiser!)
  ctx.fillStyle = isDairy ? '#1e3a5f' : '#1b365d';
  ctx.fillRect(18, 18, 404, 78);
  ctx.fillStyle = isDairy ? '#fbbf24' : '#38bdf8';
  ctx.fillRect(18, 88, 404, 8);
  ctx.fillStyle = '#f8fafc';
  ctx.font = 'bold 33px "Segoe UI", sans-serif';
  ctx.fillText(isDairy ? 'JUICE & DAIRY' : 'COLD DRINKS', isDairy ? 94 : 108, 68);

  // Chilled recessed interior cavity with cool LED top glow
  const cavity = ctx.createLinearGradient(0, 114, 0, 816);
  cavity.addColorStop(0, isDairy ? '#2a3748' : '#243447');
  cavity.addColorStop(1, '#121a24');
  ctx.fillStyle = cavity;
  ctx.fillRect(26, 114, 388, 702);

  if (isDairy) {
    // 4 distinct tall-packaging rows: gable milk cartons, OJ jugs, berry smoothies, chilled coffee/yogurt
    const rows = [
      { y: 274, h: 118, w: 56, gap: 68, kind: 'carton', cols: ['#f8fafc', '#f8fafc', '#e0f2fe', '#fef3c7', '#fee2e2'] },
      { y: 446, h: 114, w: 54, gap: 68, kind: 'jug',    cols: ['#f59e0b', '#f97316', '#f59e0b', '#fb7185', '#f59e0b'] },
      { y: 616, h: 102, w: 44, gap: 58, kind: 'bottle', cols: ['#9333ea', '#16a34a', '#e11d48', '#16a34a', '#9333ea', '#0ea5e9'] },
      { y: 778, h: 78,  w: 42, gap: 54, kind: 'cup',    cols: ['#78350f', '#92400e', '#78350f', '#f8fafc', '#fde68a', '#f8fafc'] }
    ];
    for (const row of rows) {
      row.cols.forEach((col, i) => {
        const bx = 46 + i * row.gap, by = row.y - row.h - 4;
        ctx.fillStyle = col;
        if (row.kind === 'carton') {
          ctx.fillRect(bx, by + 22, row.w, row.h - 22);
          ctx.beginPath(); ctx.moveTo(bx, by + 22); ctx.lineTo(bx + row.w * 0.5, by); ctx.lineTo(bx + row.w, by + 22); ctx.fill();
          ctx.fillStyle = i < 2 ? '#2563eb' : (i === 2 ? '#0284c7' : '#dc2626');
          ctx.fillRect(bx + 4, by + 48, row.w - 8, 28);
        } else if (row.kind === 'jug') {
          ctx.fillRect(bx, by + 22, row.w, row.h - 22);
          ctx.fillRect(bx + 14, by + 6, row.w - 28, 16);
          ctx.fillStyle = '#ffffff'; ctx.fillRect(bx + 15, by, row.w - 30, 8);
          ctx.fillStyle = 'rgba(255,255,255,0.88)'; ctx.fillRect(bx + 5, by + 46, row.w - 10, 26);
        } else if (row.kind === 'bottle') {
          ctx.fillRect(bx, by + 18, row.w, row.h - 18);
          ctx.fillRect(bx + 12, by + 4, row.w - 24, 14);
          ctx.fillStyle = '#e2e8f0'; ctx.fillRect(bx + 13, by, row.w - 26, 6);
          ctx.fillStyle = 'rgba(255,255,255,0.82)'; ctx.fillRect(bx + 4, by + 38, row.w - 8, 18);
        } else {
          ctx.fillRect(bx, by + 6, row.w, row.h - 6);
          ctx.fillStyle = '#e2e8f0'; ctx.fillRect(bx - 2, by, row.w + 4, 8);
          ctx.fillStyle = 'rgba(15,23,42,0.22)'; ctx.fillRect(bx + 4, by + 26, row.w - 8, 16);
        }
      });
      ctx.fillStyle = '#cbd5e1'; ctx.fillRect(28, row.y - 4, 384, 8);
      ctx.fillStyle = '#475569'; ctx.fillRect(28, row.y + 4, 384, 6);
    }
  } else {
    // 5 tidy stocked rows of chilled sodas, sparkling waters & sports bottles
    const rowPalettes = [
      ['#d9483b', '#c93b2f', '#e05344', '#b9342a', '#d9483b', '#c93b2f', '#e05344'],
      ['#3b82f6', '#2563eb', '#60a5fa', '#2563eb', '#3b82f6', '#60a5fa', '#2563eb'],
      ['#16a34a', '#22c55e', '#15803d', '#22c55e', '#16a34a', '#15803d', '#22c55e'],
      ['#eab308', '#f59e0b', '#d97706', '#f59e0b', '#eab308', '#d97706', '#f59e0b'],
      ['#0284c7', '#0ea5e9', '#38bdf8', '#0284c7', '#0ea5e9', '#38bdf8', '#0284c7']
    ];
    for (let r = 0; r < 5; r++) {
      const shelfY = 248 + r * 134, cols = rowPalettes[r], isBottle = r === 1 || r === 4;
      for (let i = 0; i < cols.length; i++) {
        const bx = 46 + i * 50, bw = 36, bh = isBottle ? 96 : 74, by = shelfY - bh - 4;
        ctx.fillStyle = cols[i];
        ctx.fillRect(bx, by + (isBottle ? 18 : 0), bw, bh - (isBottle ? 18 : 0));
        if (isBottle) {
          ctx.fillRect(bx + 10, by + 4, 16, 16);
          ctx.fillStyle = '#e2e8f0'; ctx.fillRect(bx + 11, by, 14, 6);
        } else {
          ctx.fillStyle = '#cbd5e1'; ctx.fillRect(bx + 2, by, bw - 4, 5);
        }
        ctx.fillStyle = 'rgba(255,255,255,0.82)'; ctx.fillRect(bx + 3, by + (isBottle ? 40 : 24), bw - 6, 16);
        ctx.fillStyle = 'rgba(255,255,255,0.22)'; ctx.fillRect(bx + 5, by + (isBottle ? 20 : 6), 6, bh - (isBottle ? 24 : 10));
      }
      ctx.fillStyle = '#cbd5e1'; ctx.fillRect(28, shelfY - 4, 384, 8);
      ctx.fillStyle = '#475569'; ctx.fillRect(28, shelfY + 4, 384, 6);
    }
  }

  // Lower louvered compressor vent grille
  ctx.fillStyle = '#18202a';
  ctx.fillRect(22, 834, 396, 108);
  ctx.fillStyle = '#0d131b';
  for (let vy = 848; vy <= 924; vy += 14) ctx.fillRect(42, vy, 356, 7);
  return c;
}

function drawPosCheckoutCanvas() {
  const c = document.createElement('canvas');
  c.width = 512; c.height = 360;
  const ctx = c.getContext('2d');

  // Crisp dark matte POS bezel & display body
  ctx.fillStyle = '#0f172a';
  ctx.fillRect(0, 0, 512, 360);

  // Header bar
  ctx.fillStyle = '#1e293b';
  ctx.fillRect(14, 14, 484, 52);
  ctx.fillStyle = '#f8fafc';
  ctx.font = 'bold 21px "Segoe UI", sans-serif';
  ctx.fillText('CORNER SHOP · LANE 01', 28, 48);
  ctx.fillStyle = '#0d9488';
  ctx.fillRect(384, 24, 98, 30);
  ctx.fillStyle = '#f0fdfa';
  ctx.font = 'bold 15px Consolas, monospace';
  ctx.fillText('CHECKOUT', 397, 44);

  // Clean itemized purchase rows
  const items = [
    ['Canned Soup (x2)', '$7.00'],
    ['Bottled Water (x3)', '$6.50'],
    ['Fresh Loaf Bread', '$4.50'],
    ['AA Batteries 4-Pack', '$6.50']
  ];
  items.forEach((it, idx) => {
    const y = 80 + idx * 42;
    ctx.fillStyle = idx % 2 === 0 ? '#162133' : '#131d2d';
    ctx.fillRect(14, y, 484, 36);
    ctx.fillStyle = '#e2e8f0';
    ctx.font = '18px "Segoe UI", sans-serif';
    ctx.fillText(it[0], 28, y + 24);
    ctx.fillStyle = '#93c5fd';
    ctx.font = 'bold 18px Consolas, monospace';
    ctx.fillText(it[1], 418, y + 24);
  });

  // Total & bold high-contrast Contactless NFC Tap Target Pad directly at the lower-right card tap zone!
  ctx.fillStyle = '#1e3a5f';
  ctx.fillRect(14, 248, 484, 98);
  ctx.fillStyle = '#cbd5e1';
  ctx.font = 'bold 16px "Segoe UI", sans-serif';
  ctx.fillText('TOTAL DUE', 26, 278);
  ctx.fillStyle = '#f8fafc';
  ctx.font = 'bold 38px Consolas, monospace';
  ctx.fillText('$24.50', 26, 326);

  ctx.fillStyle = '#0d9488';
  ctx.fillRect(202, 254, 290, 86);
  ctx.strokeStyle = '#99f6e4';
  ctx.lineWidth = 4;
  ctx.strokeRect(204, 256, 286, 82);
  // High-contrast circular glowing NFC contactless target emblem + bold radiating wave arcs clearly legible in T1!
  ctx.fillStyle = '#042f2e';
  ctx.beginPath(); ctx.arc(254, 297, 34, 0, Math.PI * 2); ctx.fill();
  ctx.strokeStyle = '#5eead4'; ctx.lineWidth = 3; ctx.stroke();
  ctx.strokeStyle = '#ffffff'; ctx.lineWidth = 4.5;
  for (const r of [9, 17, 25]) { ctx.beginPath(); ctx.arc(240, 297, r, -0.78, 0.78); ctx.stroke(); }
  ctx.fillStyle = '#ffffff';
  ctx.font = 'bold 22px "Segoe UI", sans-serif';
  ctx.fillText('TAP TO PAY', 302, 294);
  ctx.fillStyle = '#ccfbf1';
  ctx.font = 'bold 14px Consolas, monospace';
  ctx.fillText('CONTACTLESS NFC', 302, 320);

  ctx.strokeStyle = '#020617';
  ctx.lineWidth = 10;
  ctx.strokeRect(5, 5, 502, 350);
  return c;
}

export function createSurfaceOverlayMesh(THREE, screenFace, variant = 'clinic_schedule') {
  if (!screenFace || typeof document === 'undefined') return null;

  let canvas = null;
  let wScale = 0.90, hScale = 0.84, zOff = 0.006;
  let litCooler = false;

  if (variant === 'oled_tv') {
    canvas = drawOledTvCanvas();
    wScale = 0.96; hScale = 0.93; zOff = 0.008;
  } else if (variant === 'vitals_ecg') {
    canvas = drawVitalsEcgCanvas();
    wScale = 0.86; hScale = 0.78; zOff = 0.008;
  } else if (variant === 'beverage_cooler' || variant === 'beverage_cooler_dairy') {
    canvas = drawBeverageCoolerCanvas(variant === 'beverage_cooler_dairy');
    wScale = 0.96; hScale = 0.96; zOff = 0.004;
    litCooler = true;
  } else if (variant === 'pos_checkout') {
    canvas = drawPosCheckoutCanvas();
    wScale = 0.94; hScale = 0.90; zOff = 0.012;
  } else {
    canvas = drawClinicMonitorCanvas(variant);
  }

  const tex = new THREE.CanvasTexture(canvas);
  if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = 4;

  const mat = litCooler
    ? new THREE.MeshStandardMaterial({
      map: tex, emissiveMap: tex, emissive: new THREE.Color(0xffffff), emissiveIntensity: 0.36,
      roughness: 0.38, metalness: 0.08, side: THREE.FrontSide,
      polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: -2
    })
    : new THREE.MeshBasicMaterial({
      map: tex, side: THREE.FrontSide, polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: -2
    });

  const w = Math.max(0.16, screenFace.w * wScale);
  const h = Math.max(0.12, screenFace.h * hScale);
  const mesh = new THREE.Mesh(new THREE.PlaneGeometry(w, h), mat);
  if (litCooler) {
    // True 3D recessed glass-front merchandiser door: raised charcoal frame, tinted reflective glass & steel handle
    const grp = new THREE.Group();
    grp.name = `surface-overlay-${variant}`;
    mesh.position.set(screenFace.cx, screenFace.cy, screenFace.frontZ + zOff);
    grp.add(mesh);
    const fMat = new THREE.MeshStandardMaterial({ color: 0x18212d, roughness: 0.42, metalness: 0.38 });
    const gMat = new THREE.MeshStandardMaterial({ color: 0xdbeafe, transparent: true, opacity: 0.16, roughness: 0.07, metalness: 0.35, depthWrite: false });
    const hMat = new THREE.MeshStandardMaterial({ color: 0xdbe4ef, roughness: 0.22, metalness: 0.85 });
    const dY = screenFace.cy + h * 0.015, dH = h * 0.72, dW = w * 0.92, bar = 0.024, fZ = screenFace.frontZ + 0.015;
    const addBar = (bw, bh, bd, x, y, z, m) => {
      const b = new THREE.Mesh(new THREE.BoxGeometry(bw, bh, bd), m);
      b.position.set(x, y, z); grp.add(b);
    };
    addBar(dW, bar, 0.022, screenFace.cx, dY + dH * 0.5, fZ, fMat);
    addBar(dW, bar, 0.022, screenFace.cx, dY - dH * 0.5, fZ, fMat);
    addBar(bar, dH, 0.022, screenFace.cx - dW * 0.5 + bar * 0.5, dY, fZ, fMat);
    addBar(bar, dH, 0.022, screenFace.cx + dW * 0.5 - bar * 0.5, dY, fZ, fMat);
    const glass = new THREE.Mesh(new THREE.PlaneGeometry(dW - bar * 1.6, dH - bar * 1.6), gMat);
    glass.position.set(screenFace.cx, dY, screenFace.frontZ + 0.020);
    grp.add(glass);
    const hx = screenFace.cx + dW * 0.5 - bar * 0.5;
    addBar(0.015, h * 0.24, 0.016, hx, dY + h * 0.02, screenFace.frontZ + 0.032, hMat);
    addBar(0.014, 0.016, 0.016, hx, dY + h * 0.11, screenFace.frontZ + 0.024, hMat);
    addBar(0.014, 0.016, 0.016, hx, dY - h * 0.07, screenFace.frontZ + 0.024, hMat);
    return grp;
  }
  if (Number.isFinite(screenFace.tiltX)) {
    const ny = Number(screenFace.ny || 0);
    const nz = Number(screenFace.nz || 1);
    mesh.position.set(screenFace.cx, screenFace.cy + ny * zOff, screenFace.frontZ + nz * zOff);
    mesh.rotation.x = screenFace.tiltX;
  } else {
    mesh.position.set(screenFace.cx, screenFace.cy, screenFace.frontZ + zOff);
  }
  mesh.castShadow = false;
  mesh.receiveShadow = false;
  mesh.name = `surface-overlay-${variant}`;
  return mesh;
}

export const createMonitorScreenMesh = createSurfaceOverlayMesh;
