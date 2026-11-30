/* interior-npc-appearance.js - Deterministic per-NPC identity profiles (distinct realistic
   skin complexions + sculpted low-poly hairstyles + facial hair) fitted to GLB-measured UMA
   Male/Female Head craniums in 1:1 world meters on actor root, plus soft-radial grounded
   shoe AO contact shadow ovals beneath every standing & seated character's feet. */

const hairTexCache = new Map();
let shoeShadowTex = null;

// Distinct deterministic profiles across all 11 flagship NPCs (zero identical bald clones!)
const NPC_PROFILES = {
  'clinic:BehindCounter_Receptionist': { skinHex: 0xc68e68, hairHex: 0x382216, style: 'low_bun' },
  'clinic:FrontCounter_Customer':      { skinHex: 0xe6bd9f, hairHex: 0x2d1e15, style: 'side_part_stubble' },
  'clinic:Waiting_Seated':             { skinHex: 0x8a5638, hairHex: 0x3b3d42, style: 'short_crop', saltPepper: true },
  'clinic:Sleep_Supine':               { skinHex: 0xd4a480, hairHex: 0x4a3121, style: 'sleep_crop' },
  'clinic:Sit_DeskWork':               { skinHex: 0xedc6ab, hairHex: 0x543824, style: 'side_part' },
  'corner-shop:BehindCounter_Clerk':   { skinHex: 0xe2b190, hairHex: 0x6b3a22, style: 'ponytail' },
  'corner-shop:FrontCounter_Customer': { skinHex: 0xc9946e, hairHex: 0x241913, style: 'crop_beard' },
  'corner-shop:Browse_Shelf':          { skinHex: 0x8d593b, hairHex: 0x1d1a19, style: 'short_crop' },
  'house-two-storey:Sit_WatchTV':      { skinHex: 0xd8a682, hairHex: 0x332015, style: 'side_part_stubble' },
  'house-two-storey:Sit_Eat':          { skinHex: 0xc88f69, hairHex: 0x261913, style: 'bob' },
  'house-two-storey:Sleep_Supine':     { skinHex: 0xe9bfa4, hairHex: 0x8c5630, style: 'sleep_bob' }
};

const FALLBACK_SKINS = [0xe6bd9f, 0xc9946e, 0x8d593b, 0xd8a682, 0xc68e68];
const FALLBACK_HAIRS = [0x2c1e16, 0x4a3121, 0x1d1a19, 0x6b3a22, 0x3d3f44];

export function resolveNpcAppearance(buildingId, anchor, kindDef, idx = 0) {
  const key = `${buildingId || ''}:${anchor?.kind || ''}`;
  if (NPC_PROFILES[key]) return NPC_PROFILES[key];
  const isF = anchor?.sex === 'female';
  return {
    skinHex: FALLBACK_SKINS[Math.abs(idx) % FALLBACK_SKINS.length],
    hairHex: FALLBACK_HAIRS[Math.abs(idx * 3 + 1) % FALLBACK_HAIRS.length],
    style: isF ? (kindDef?.posture === 'supine' ? 'sleep_bob' : 'bob') : 'short_crop'
  };
}

function makeHairStrandTexture(THREE, hex, saltPepper = false) {
  if (typeof document === 'undefined') return null;
  const k = `${hex}_${saltPepper ? 1 : 0}`;
  if (hairTexCache.has(k)) return hairTexCache.get(k);
  const c = document.createElement('canvas');
  c.width = 128; c.height = 128;
  const ctx = c.getContext('2d');
  const col = new THREE.Color(hex);
  const r = Math.round(col.r * 255), g = Math.round(col.g * 255), b = Math.round(col.b * 255);
  ctx.fillStyle = `rgb(${r},${g},${b})`;
  ctx.fillRect(0, 0, 128, 128);
  for (let x = 0; x < 128; x += 2) {
    const d = Math.sin(x * 0.73) * 14 + Math.cos(x * 1.9) * 8;
    const rr = Math.max(0, Math.min(255, Math.round(r + d)));
    const gg = Math.max(0, Math.min(255, Math.round(g + d)));
    const bb = Math.max(0, Math.min(255, Math.round(b + d)));
    ctx.fillStyle = `rgb(${rr},${gg},${bb})`;
    ctx.fillRect(x, 0, 2, 128);
  }
  if (saltPepper) {
    ctx.fillStyle = 'rgba(218, 224, 232, 0.45)';
    for (let i = 0; i < 42; i++) {
      const sx = (i * 37) % 126, sy = (i * 53) % 120;
      ctx.fillRect(sx, sy, 2, 18);
    }
  }
  const tex = new THREE.CanvasTexture(c);
  tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
  tex.repeat.set(3, 2);
  if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
  hairTexCache.set(k, tex);
  return tex;
}

function buildCranialHairCap(THREE, sex, style) {
  // Exact GLB-measured UMA cranium centers & radii in Head-local 1:1 meters (-Z=face, +Z=occiput, +Y=crown)
  const isF = sex === 'female';
  const cy = isF ? 0.114 : 0.125;
  const cz = isF ? -0.015 : -0.018;
  const rx = isF ? 0.077 : 0.083;
  const ry = isF ? 0.096 : 0.103;
  const rz = isF ? 0.095 : 0.099;

  const isBob = style === 'bob' || style === 'sleep_bob';
  const isSleep = style === 'sleep_bob' || style === 'sleep_crop';
  const isSidePart = style === 'side_part' || style === 'side_part_stubble';
  const isCrop = style === 'short_crop' || style === 'crop_beard' || style === 'sleep_crop';

  const geo = new THREE.SphereGeometry(1.0, 28, 22);
  const pos = geo.attributes.position;
  for (let i = 0; i < pos.count; i++) {
    const ux = pos.getX(i), uy = pos.getY(i), uz = pos.getZ(i);
    const angle = Math.atan2(ux, uz);
    const strand = 0.0028 * Math.sin(angle * 11 + uy * 4) + 0.0018 * Math.cos(angle * 17);

    // Hairline curve across forehead (uz < 0): clean clearance above eyes/brow, organic dip at temples
    const baseHL = isBob ? 0.22 : (isSidePart ? 0.30 : (isCrop ? 0.36 : 0.26));
    const sideSweep = (style === 'low_bun' || isSidePart || isBob) ? -0.07 * ux : 0;
    const hairlineY = baseHL - 0.16 * ux * ux + sideSweep;

    // Mask: 1 = full outer hair volume, 0 = tucked cleanly inside face/neck (zero eye or face clip!)
    let cov = 1.0;
    if (uz < 0.08) {
      const faceWeight = Math.min(1, (0.08 - uz) / 0.32);
      const aboveLine = Math.max(0, Math.min(1, (uy - hairlineY + 0.10) / 0.20));
      cov = 1 - faceWeight * (1 - aboveLine);
    }
    // Nape/ear lower cutout on short male & tied-up styles (leave ears & neck clean)
    const lowerCut = isBob ? -0.82 : (style === 'low_bun' || style === 'ponytail' ? -0.52 : -0.44);
    if (uy < lowerCut) {
      cov *= Math.max(0, 1 - (lowerCut - uy) / 0.24);
    }
    if (!isBob && Math.abs(ux) > 0.68 && uy < 0.08 && uz < 0.28) {
      // Taper around ears so ears read cleanly on short crops & updos
      cov *= Math.max(0.15, (uy + 0.18) / 0.28);
    }

    // Style-specific loft thickness above scalp
    let loft = isCrop ? 0.011 : (isSidePart ? 0.017 : (isBob ? 0.019 : 0.014));
    if (uy > 0.35 && isSidePart) {
      // Subtle sculpted executive part & top volume wave
      const partDip = Math.exp(-Math.pow((ux + 0.32) / 0.14, 2)) * 0.007;
      loft += 0.009 * Math.max(0, uy - 0.35) - partDip;
    }
    if (isCrop && uy > 0.40) loft += 0.006 * (uy - 0.40);

    // Bob cheek/nape fullness drapes smoothly downward to jawline
    let dropY = 0;
    let flareX = 1.0, flareZ = 1.0;
    if (isBob && uy < 0.10 && (uz > -0.22 || Math.abs(ux) > 0.55)) {
      const sideFactor = Math.max(0, Math.min(1, (0.10 - uy) / 0.65));
      dropY = -0.038 * sideFactor * cov;
      flareX = 1 + 0.15 * sideFactor * cov;
      flareZ = 1 + 0.09 * sideFactor * cov;
    }

    // Compress occiput slightly on supine sleepers so zero pillow/headboard clipping!
    const occScale = (isSleep && uz > 0.38) ? (1 - 0.06 * (uz - 0.38)) : 1.0;

    // Inside-skull tuck where cov -> 0 guarantees crisp organic hairline edge with zero floating seam
    const rScale = 0.78 + 0.22 * cov;
    const thick = (loft + strand) * cov;
    const x = ux * (rx * flareX * rScale + thick);
    const y = cy + uy * (ry * rScale + thick * 0.95) + dropY;
    const z = cz + uz * (rz * flareZ * occScale * rScale + thick * (isSleep && uz > 0.35 ? 0.25 : 0.95));
    pos.setXYZ(i, x, y, z);
  }
  geo.computeVertexNormals();
  return { geo, cy, cz, rx, ry, rz };
}

function addFacialHair(THREE, grp, style, hairHex) {
  const isBeard = style === 'crop_beard';
  const mat = new THREE.MeshStandardMaterial({
    color: hairHex, roughness: 0.92, metalness: 0.0,
    transparent: !isBeard, opacity: isBeard ? 0.96 : 0.62
  });
  // Ultra-snug sculpted lower-jaw / chin contour fitted directly to Male Head-local jaw (y=0.00..0.055, z=-0.04..-0.118)
  const geo = new THREE.SphereGeometry(1.0, 20, 14);
  const pos = geo.attributes.position;
  for (let i = 0; i < pos.count; i++) {
    const ux = pos.getX(i), uy = pos.getY(i), uz = pos.getZ(i);
    // Keep only front-lower jaw arc (uz < 0.15, uy < 0.35); tuck rear inside skull
    const inJaw = (uz < 0.12 && uy < 0.35) ? Math.min(1, (0.12 - uz) / 0.35) * Math.min(1, (0.35 - uy) / 0.35) : 0;
    const sc = 0.68 + 0.32 * inJaw;
    const thick = (isBeard ? 0.0075 : 0.0025) * inJaw;
    const x = ux * (0.068 * sc + thick);
    const y = 0.022 + uy * (0.040 * sc + thick * 1.1);
    const z = -0.056 + uz * (0.062 * sc + thick);
    pos.setXYZ(i, x, y, z);
  }
  geo.computeVertexNormals();
  const mesh = new THREE.Mesh(geo, mat);
  mesh.castShadow = isBeard;
  grp.add(mesh);
}

export function attachNpcHairAndFacialDetail(THREE, rig, root, sex, profile) {
  if (!rig || !root || !profile) return null;
  let head = null;
  rig.traverse(n => { if (n.isBone && n.name === 'Head') head = n; });
  if (!head) return null;

  rig.updateMatrixWorld(true);
  root.updateMatrixWorld(true);
  const headW = new THREE.Vector3();
  const headQ = new THREE.Quaternion();
  head.getWorldPosition(headW);
  head.getWorldQuaternion(headQ);
  const invRootQ = root.getWorldQuaternion(new THREE.Quaternion()).invert();

  const grp = new THREE.Group();
  grp.name = `npc-hair-${profile.style}`;
  grp.position.copy(root.worldToLocal(headW.clone()));
  grp.quaternion.copy(invRootQ.multiply(headQ));

  const tex = makeHairStrandTexture(THREE, profile.hairHex, Boolean(profile.saltPepper));
  const hairMat = new THREE.MeshStandardMaterial({
    color: tex ? 0xffffff : profile.hairHex,
    map: tex || null,
    roughness: 0.80,
    metalness: 0.04,
    envMapIntensity: 0.35
  });
  const tieMat = new THREE.MeshStandardMaterial({ color: 0x1e293b, roughness: 0.68, metalness: 0.06 });

  const { geo, cy, cz, rx, ry, rz } = buildCranialHairCap(THREE, sex, profile.style);
  const cap = new THREE.Mesh(geo, hairMat);
  cap.castShadow = true; cap.receiveShadow = true;
  grp.add(cap);

  if (profile.style === 'low_bun') {
    const bun = new THREE.Mesh(new THREE.SphereGeometry(0.052, 16, 12), hairMat);
    bun.scale.set(1.06, 0.94, 0.88);
    bun.position.set(0, cy - 0.022, cz + rz + 0.032);
    bun.castShadow = true;
    const tie = new THREE.Mesh(new THREE.TorusGeometry(0.034, 0.008, 8, 16), tieMat);
    tie.position.set(0, cy - 0.020, cz + rz + 0.006);
    grp.add(bun, tie);
  } else if (profile.style === 'ponytail') {
    const tie = new THREE.Mesh(new THREE.TorusGeometry(0.024, 0.007, 8, 16), tieMat);
    tie.position.set(0, cy + 0.008, cz + rz + 0.012);
    const tailGeo = new THREE.CylinderGeometry(0.026, 0.042, 0.165, 14, 6);
    const tp = tailGeo.attributes.position;
    for (let i = 0; i < tp.count; i++) {
      const y = tp.getY(i), frac = (0.0825 - y) / 0.165;
      const taper = frac > 0.65 ? (1 - (frac - 0.65) * 1.8) : 1.0;
      tp.setXYZ(i, tp.getX(i) * Math.max(0.22, taper), y, tp.getZ(i) * Math.max(0.22, taper) + Math.sin(frac * 2.1) * 0.022);
    }
    tailGeo.computeVertexNormals();
    const tail = new THREE.Mesh(tailGeo, hairMat);
    tail.position.set(0, cy - 0.068, cz + rz + 0.034);
    tail.rotation.x = 0.24;
    tail.castShadow = true;
    grp.add(tie, tail);
  } else if (profile.style === 'bob' || profile.style === 'sleep_bob') {
    // Soft side-swept forehead bangs framing brow cleanly without blocking eyes
    const bang = new THREE.Mesh(new THREE.SphereGeometry(0.044, 14, 10), hairMat);
    bang.scale.set(1.55, 0.42, 0.55);
    bang.position.set(-rx * 0.28, cy + ry * 0.46, cz - rz * 0.84);
    bang.rotation.set(0.18, 0.24, -0.22);
    grp.add(bang);
  }

  if (profile.style === 'side_part_stubble' || profile.style === 'crop_beard') {
    addFacialHair(THREE, grp, profile.style, profile.hairHex);
  }

  root.add(grp);
  return {
    group: grp,
    dispose() {
      const mats = new Set();
      grp.traverse(n => {
        if (n.geometry) n.geometry.dispose();
        if (n.material) mats.add(n.material);
      });
      mats.forEach(m => m.dispose());
    }
  };
}

function getShoeShadowTexture(THREE) {
  if (shoeShadowTex) return shoeShadowTex;
  if (typeof document === 'undefined') return null;
  const c = document.createElement('canvas');
  c.width = 128; c.height = 128;
  const ctx = c.getContext('2d');
  const g = ctx.createRadialGradient(64, 64, 10, 64, 64, 62);
  g.addColorStop(0.00, 'rgba(12, 16, 24, 0.72)');
  g.addColorStop(0.42, 'rgba(14, 18, 26, 0.50)');
  g.addColorStop(0.72, 'rgba(16, 20, 28, 0.22)');
  g.addColorStop(1.00, 'rgba(16, 20, 28, 0.00)');
  ctx.fillStyle = g;
  ctx.fillRect(0, 0, 128, 128);
  shoeShadowTex = new THREE.CanvasTexture(c);
  return shoeShadowTex;
}

export function attachGroundedShoeShadows(THREE, rig, root, anchor) {
  if (!rig || !root || !anchor) return null;
  const tex = getShoeShadowTexture(THREE);
  if (!tex) return null;

  const bones = {};
  rig.traverse(n => {
    if (!n.isBone) return;
    if (n.name === 'LeftFoot' || n.name === 'LeftToeBase' || n.name === 'RightFoot' || n.name === 'RightToeBase') {
      bones[n.name] = n;
    }
  });
  rig.updateMatrixWorld(true);
  root.updateMatrixWorld(true);

  const grp = new THREE.Group();
  grp.name = 'npc-shoe-contact-shadows';
  const mat = new THREE.MeshBasicMaterial({
    map: tex, transparent: true, opacity: 0.96, depthWrite: false,
    polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: -2
  });
  const geo = new THREE.PlaneGeometry(0.24, 0.37);
  const floorY = Number.isFinite(anchor.floorY) ? anchor.floorY : root.position.y;
  const rootYaw = root.rotation.y || 0;

  for (const [fName, tName] of [['LeftFoot', 'LeftToeBase'], ['RightFoot', 'RightToeBase']]) {
    const fb = bones[fName];
    if (!fb) continue;
    const fw = new THREE.Vector3();
    fb.getWorldPosition(fw);
    let yawW = anchor.yaw || 0;
    const cxW = fw.clone();
    if (bones[tName]) {
      const tw = new THREE.Vector3();
      bones[tName].getWorldPosition(tw);
      cxW.lerp(tw, 0.48);
      const dx = tw.x - fw.x, dz = tw.z - fw.z;
      if (dx * dx + dz * dz > 1e-5) yawW = Math.atan2(dx, dz);
    }
    cxW.y = floorY + 0.002;
    const loc = root.worldToLocal(cxW);
    const disc = new THREE.Mesh(geo, mat);
    disc.rotation.order = 'YXZ';
    disc.rotation.x = -Math.PI * 0.5;
    disc.rotation.y = yawW - rootYaw;
    disc.position.set(loc.x, loc.y, loc.z);
    disc.renderOrder = 2;
    grp.add(disc);
  }
  if (!grp.children.length) { geo.dispose(); mat.dispose(); return null; }
  root.add(grp);
  return {
    group: grp,
    dispose() { geo.dispose(); mat.dispose(); }
  };
}

export function buildVitalsSpo2LeadConnection(THREE, vitalsProp, bones) {
  if (!vitalsProp?.object || !bones) return null;
  vitalsProp.object.updateMatrixWorld(true);
  const vBox = new THREE.Box3().setFromObject(vitalsProp.object);
  const vCenter = vBox.getCenter(new THREE.Vector3());

  // Pick monitor-side hand & extend along forearm->hand axis onto visible index finger on top of navy mattress!
  const lHand = bones.leftHand || bones.leftForeArm, rHand = bones.rightHand || bones.rightForeArm;
  if (!lHand && !rHand) return null;
  const pickR = (rHand && (!lHand || rHand.distanceTo(vCenter) < lHand.distanceTo(vCenter)));
  const handPt = pickR ? rHand : lHand, forePt = pickR ? bones.rightForeArm : bones.leftForeArm;
  const fingerDir = (forePt && handPt) ? handPt.clone().sub(forePt).setY(0).normalize() : new THREE.Vector3(0, 0, 1);
  const pEnd = handPt.clone().addScaledVector(fingerDir, 0.095).add(new THREE.Vector3(0, 0.018, 0));
  const toHand = pEnd.clone().sub(vCenter); toHand.y = 0; if (toHand.lengthSq() > 1e-5) toHand.normalize();
  const pStart = new THREE.Vector3(vCenter.x + toHand.x * 0.14, vBox.min.y + 0.055, vCenter.z + toHand.z * 0.14);
  const mid1 = new THREE.Vector3(pStart.x * 0.76 + pEnd.x * 0.24, Math.min(pStart.y - 0.14, pEnd.y + 0.02), pStart.z * 0.76 + pEnd.z * 0.24);
  const mid2 = new THREE.Vector3(pStart.x * 0.40 + pEnd.x * 0.60, pEnd.y + 0.012, pStart.z * 0.40 + pEnd.z * 0.60);
  const mid3 = new THREE.Vector3(pStart.x * 0.14 + pEnd.x * 0.86, pEnd.y + 0.022, pStart.z * 0.14 + pEnd.z * 0.86);

  const grp = new THREE.Group(); grp.name = 'active-vitals-spo2-lead';
  const curve = new THREE.CatmullRomCurve3([pStart, mid1, mid2, mid3, pEnd]);
  const cableMat = new THREE.MeshStandardMaterial({ color: 0x1e3f52, roughness: 0.48, metalness: 0.10 });
  const plugMat = new THREE.MeshStandardMaterial({ color: 0x0d9488, roughness: 0.36, metalness: 0.16 });
  const clipMat = new THREE.MeshStandardMaterial({ color: 0xf8fafc, roughness: 0.34, metalness: 0.08 });
  const trimMat = new THREE.MeshStandardMaterial({ color: 0x0284c7, roughness: 0.38, metalness: 0.10 });
  const ledMat = new THREE.MeshBasicMaterial({ color: 0xff2222 });
  const cable = new THREE.Mesh(new THREE.TubeGeometry(curve, 28, 0.0046, 8, false), cableMat);
  const plug = new THREE.Mesh(new THREE.CylinderGeometry(0.0085, 0.0085, 0.024, 10), plugMat);
  plug.position.copy(pStart); plug.rotation.x = Math.PI * 0.5;
  // Crisp white-and-blue hinged pulse-oximeter finger clip + glowing red SpO2 sensor dot clearly visible on patient's hand!
  const clip = new THREE.Mesh(new THREE.BoxGeometry(0.030, 0.024, 0.052), clipMat); clip.position.copy(pEnd); clip.rotation.y = Math.atan2(fingerDir.x, fingerDir.z);
  const stripe = new THREE.Mesh(new THREE.BoxGeometry(0.032, 0.009, 0.038), trimMat); stripe.position.copy(pEnd).add(new THREE.Vector3(0, 0.006, 0)); stripe.rotation.y = clip.rotation.y;
  const led = new THREE.Mesh(new THREE.SphereGeometry(0.007, 10, 8), ledMat); led.position.copy(pEnd).add(new THREE.Vector3(0, 0.015, 0));
  grp.add(cable, plug, clip, stripe, led);

  return {
    group: grp,
    dispose() {
      cable.geometry.dispose(); cableMat.dispose();
      plug.geometry.dispose(); plugMat.dispose();
      clip.geometry.dispose(); clipMat.dispose();
      stripe.geometry.dispose(); trimMat.dispose();
      led.geometry.dispose(); ledMat.dispose();
    }
  };
}

export function makePillowCreaseTexture(THREE) {
  if (typeof document === 'undefined') return null;
  const c = document.createElement('canvas'); c.width = 512; c.height = 512;
  const ctx = c.getContext('2d');
  // Crisp warm ivory-cream cotton pillowcase (#f3efe6) separating dark hair, light-blue pajamas & dark walnut headboard!
  ctx.fillStyle = '#f3efe6'; ctx.fillRect(0, 0, 512, 512);
  for (let y = 0; y < 512; y += 3) {
    ctx.fillStyle = y % 6 === 0 ? 'rgba(156,142,124,0.11)' : 'rgba(255,253,248,0.14)';
    ctx.fillRect(0, y, 512, 1);
  }
  for (let x = 0; x < 512; x += 3) {
    ctx.fillStyle = x % 6 === 0 ? 'rgba(150,136,118,0.09)' : 'rgba(255,252,246,0.10)';
    ctx.fillRect(x, 0, 1, 512);
  }
  const g = ctx.createRadialGradient(256, 256, 22, 256, 256, 240);
  g.addColorStop(0.00, 'rgba(148,134,116,0.22)'); g.addColorStop(0.42, 'rgba(164,150,132,0.11)');
  g.addColorStop(0.74, 'rgba(255,252,245,0.18)'); g.addColorStop(1.00, 'rgba(142,128,112,0.18)');
  ctx.fillStyle = g; ctx.fillRect(0, 0, 512, 512);
  ctx.save(); ctx.translate(256, 256);
  for (let i = 0; i < 10; i++) {
    ctx.rotate(Math.PI * 0.20 + (i % 3) * 0.04);
    ctx.strokeStyle = i % 2 === 0 ? 'rgba(146,132,114,0.14)' : 'rgba(255,253,248,0.18)';
    ctx.lineWidth = i % 3 === 0 ? 7 : 4;
    ctx.beginPath(); ctx.moveTo(32, -8); ctx.quadraticCurveTo(126, 20, 224, 6); ctx.stroke();
  }
  ctx.restore();
  ctx.fillStyle = 'rgba(138,124,108,0.28)'; ctx.fillRect(0, 250, 512, 10);
  ctx.strokeStyle = 'rgba(255,252,246,0.55)'; ctx.lineWidth = 2; ctx.setLineDash([7, 5]);
  ctx.beginPath(); ctx.moveTo(0, 256); ctx.lineTo(512, 256); ctx.stroke();
  ctx.setLineDash([]);
  const tex = new THREE.CanvasTexture(c);
  if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = 4;
  return tex;
}

export function buildRetailBottleCrateDisplay(THREE, hostObj) {
  hostObj.traverse(n => { if (n.isMesh) n.visible = false; });
  const grp = new THREE.Group(); grp.name = 'retail-bottle-crate-display';
  const m = (col, r, mt = 0.04) => new THREE.MeshStandardMaterial({ color: col, roughness: r, metalness: mt });
  const palMat = m(0x9b744c, 0.84, 0.02), kraftMat = m(0xb88b58, 0.82), redCan = m(0xc81e1e, 0.28, 0.34), lblMat = m(0xf8fafc, 0.44);
  const grnGlass = m(0x15803d, 0.16, 0.20), ambGlass = m(0xb45309, 0.16, 0.20), capMat = m(0xe2e8f0, 0.20, 0.88), postMat = m(0x475569, 0.42, 0.65);
  for (const rz of [-0.19, 0, 0.19]) { const r = new THREE.Mesh(new THREE.BoxGeometry(0.62, 0.044, 0.06), palMat); r.position.set(0, 0.022, rz); r.castShadow = r.receiveShadow = true; grp.add(r); }
  for (let i = -2; i <= 2; i++) { const b = new THREE.Mesh(new THREE.BoxGeometry(0.105, 0.020, 0.48), palMat); b.position.set(i * 0.125, 0.054, 0); b.castShadow = b.receiveShadow = true; grp.add(b); }
  const makeTrayMat = (brand, sub, bandHex, accHex) => {
    if (typeof document === 'undefined') return kraftMat;
    const c = document.createElement('canvas'); c.width = 512; c.height = 128; const ctx = c.getContext('2d');
    ctx.fillStyle = '#c59862'; ctx.fillRect(0, 0, 512, 128); ctx.fillStyle = 'rgba(92,62,32,0.16)'; for (let y = 0; y < 128; y += 6) ctx.fillRect(0, y, 512, 2);
    ctx.fillStyle = bandHex; ctx.fillRect(0, 14, 512, 76); ctx.fillStyle = accHex; ctx.fillRect(0, 90, 512, 12);
    ctx.fillStyle = '#ffffff'; ctx.fillRect(10, 14, 14, 88); ctx.fillRect(488, 14, 14, 88); ctx.font = 'bold 42px "Segoe UI", sans-serif'; ctx.textAlign = 'center'; ctx.fillText(brand, 256, 56);
    ctx.fillStyle = '#fef08a'; ctx.font = 'bold 20px Consolas, monospace'; ctx.fillText(sub, 256, 82);
    const t = new THREE.CanvasTexture(c); if (THREE.SRGBColorSpace) t.colorSpace = THREE.SRGBColorSpace; t.anisotropy = 4; return new THREE.MeshStandardMaterial({ map: t, roughness: 0.72, metalness: 0.02 });
  };
  const addOpenTray = (y, ry, w, d, wallH, sideMat, fillFn) => {
    const tg = new THREE.Group(); tg.position.set(-0.02, y, 0); tg.rotation.y = ry;
    const fl = new THREE.Mesh(new THREE.BoxGeometry(w, 0.012, d), kraftMat); fl.position.y = 0.006; fl.castShadow = fl.receiveShadow = true; tg.add(fl);
    for (const [pw, pd, px, pz] of [[w, 0.012, 0, d * 0.5], [w, 0.012, 0, -d * 0.5], [0.012, d, w * 0.5, 0], [0.012, d, -w * 0.5, 0]]) {
      const wl = new THREE.Mesh(new THREE.BoxGeometry(pw, wallH, pd), sideMat); wl.position.set(px, wallH * 0.5, pz); wl.castShadow = wl.receiveShadow = true; tg.add(wl);
    }
    fillFn(tg); grp.add(tg);
  };
  addOpenTray(0.064, 0.02, 0.54, 0.42, 0.095, makeTrayMat('SPARK COLA', '24 × 355mL CANS · CASE', '#b91c1c', '#0f172a'), tg => {
    for (let ix = 0; ix < 4; ix++) for (let iz = 0; iz < 3; iz++) {
      const x = -0.18 + ix * 0.12, z = -0.12 + iz * 0.12;
      const can = new THREE.Mesh(new THREE.CylinderGeometry(0.044, 0.044, 0.138, 12), redCan); can.position.set(x, 0.081, z); can.castShadow = true;
      const top = new THREE.Mesh(new THREE.CylinderGeometry(0.042, 0.044, 0.010, 12), capMat); top.position.set(x, 0.153, z); tg.add(can, top);
    }
  });
  const slip = new THREE.Mesh(new THREE.BoxGeometry(0.53, 0.010, 0.41), kraftMat); slip.position.set(-0.02, 0.226, 0); grp.add(slip);
  addOpenTray(0.231, -0.05, 0.52, 0.40, 0.095, makeTrayMat('FROST LIME', '12 GLASS BOTTLES · RETURNABLE', '#14532d', '#1e3a5f'), tg => {
    for (let ix = 0; ix < 4; ix++) for (let iz = 0; iz < 3; iz++) {
      const x = -0.175 + ix * 0.116, z = -0.115 + iz * 0.115, gM = (ix + iz) % 2 === 0 ? grnGlass : ambGlass;
      const b = new THREE.Mesh(new THREE.CylinderGeometry(0.036, 0.038, 0.145, 10), gM); b.position.set(x, 0.084, z); b.castShadow = true;
      const lb = new THREE.Mesh(new THREE.CylinderGeometry(0.038, 0.038, 0.058, 10), lblMat); lb.position.set(x, 0.095, z);
      const nk = new THREE.Mesh(new THREE.CylinderGeometry(0.012, 0.032, 0.082, 10), gM); nk.position.set(x, 0.195, z);
      const cp = new THREE.Mesh(new THREE.CylinderGeometry(0.014, 0.014, 0.010, 10), capMat); cp.position.set(x, 0.240, z); tg.add(b, lb, nk, cp);
    }
  });
  // Terminate sign support pole cleanly AT bottom rim (y=0.675) of cream "$5.99" price placard so pole NEVER cuts through price text!
  const post = new THREE.Mesh(new THREE.CylinderGeometry(0.007, 0.007, 0.610, 8), postMat); post.position.set(0.25, 0.369, 0.19); grp.add(post);
  const clamp = new THREE.Mesh(new THREE.BoxGeometry(0.034, 0.012, 0.016), postMat); clamp.position.set(0.25, 0.674, 0.19); clamp.rotation.y = 0.28; grp.add(clamp);
  if (typeof document !== 'undefined') {
    const sc = document.createElement('canvas'); sc.width = 256; sc.height = 160; const sctx = sc.getContext('2d');
    sctx.fillStyle = '#fef08a'; sctx.fillRect(0, 0, 256, 160); sctx.fillStyle = '#b91c1c'; sctx.fillRect(0, 0, 256, 48);
    sctx.fillStyle = '#ffffff'; sctx.font = 'bold 26px "Segoe UI", sans-serif'; sctx.textAlign = 'center'; sctx.fillText('CASE SPECIAL', 128, 34);
    sctx.fillStyle = '#0f172a'; sctx.font = 'bold 46px "Segoe UI", sans-serif'; sctx.fillText('$5.99', 128, 108); sctx.font = 'bold 18px Consolas, monospace'; sctx.fillText('OPEN TRAY DEALS', 128, 144);
    const stex = new THREE.CanvasTexture(sc); if (THREE.SRGBColorSpace) stex.colorSpace = THREE.SRGBColorSpace;
    const card = new THREE.Mesh(new THREE.BoxGeometry(0.24, 0.15, 0.012), new THREE.MeshStandardMaterial({ map: stex, roughness: 0.42 })); card.position.set(0.25, 0.75, 0.19); card.rotation.y = 0.28; grp.add(card);
  }
  hostObj.add(grp);
}

export function dressDiningTableFurniture(THREE, tableObj, tpl) {
  if (!THREE || !tableObj || typeof document === 'undefined') return;
  const c = document.createElement('canvas'); c.width = 512; c.height = 256; const ctx = c.getContext('2d');
  ctx.fillStyle = '#926740'; ctx.fillRect(0, 0, 512, 256);
  for (let y = 0; y < 256; y += 3) {
    ctx.fillStyle = y % 9 === 0 ? 'rgba(58,34,16,0.12)' : (y % 6 === 0 ? 'rgba(236,204,166,0.06)' : 'rgba(68,42,22,0.06)');
    ctx.fillRect(0, y, 512, 2);
  }
  const tex = new THREE.CanvasTexture(c); tex.wrapS = tex.wrapT = THREE.RepeatWrapping; tex.repeat.set(2, 2); tex.anisotropy = 8;
  if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
  const woodMat = new THREE.MeshStandardMaterial({ map: tex, color: 0xffffff, roughness: 0.56, metalness: 0.04 });
  const edgeMat = new THREE.MeshStandardMaterial({ color: 0x674325, roughness: 0.50, metalness: 0.05 });
  tableObj.traverse(n => { if (n.isMesh) n.material = woodMat; });
  const w = Number(tpl?.size?.x || 1.82), d = Number(tpl?.size?.z || 1.02), topY = Number(tpl?.surfaces?.flatTopY || tpl?.size?.y || 0.80);
  const grp = new THREE.Group(); grp.name = 'dining-table-edge-band';
  for (const [bw, bd, x, z] of [[w, 0.014, 0, d * 0.5 - 0.007], [w, 0.014, 0, -d * 0.5 + 0.007], [0.014, d, w * 0.5 - 0.007, 0], [0.014, d, -w * 0.5 + 0.007, 0]]) {
    const b = new THREE.Mesh(new THREE.BoxGeometry(bw, 0.036, bd), edgeMat); b.position.set(x, topY - 0.020, z); b.castShadow = b.receiveShadow = true; grp.add(b);
  }
  tableObj.add(grp);
}
