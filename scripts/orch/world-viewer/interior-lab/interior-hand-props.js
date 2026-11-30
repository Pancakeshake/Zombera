/* interior-hand-props.js - True 1:1 world-meter handheld interaction props (mounted on
   unscaled actor root so 0.01 UMA bone scales NEVER shrink them!), sculpted residential
   bed pillows, and bold front-aligned kitchen counter shelf dressing. */

import { makePillowCreaseTexture } from './interior-npc-appearance.js';

export function createSupineBedPillow(THREE, bones, mattressY, root, hostProp, sampleTopFn) {
  if (!bones?.head || !hostProp) return null;
  const pk = String(hostProp.propKey || '');
  const isExam = pk === 'exam_bed';
  if (pk !== 'bed_double' && pk !== 'bed_single' && pk !== 'bed_queen' && !isExam) return null;

  root.updateMatrixWorld(true);
  const invWorld = new THREE.Matrix4().copy(root.matrixWorld).invert();
  const bedY = sampleTopFn(THREE, hostProp, bones.head.x, bones.head.z, mattressY);
  const bottomY = bedY - 0.004, dipM = isExam ? 0.016 : 0.040;
  const W = isExam ? 0.56 : 0.66, D = isExam ? 0.34 : 0.44, H = isExam ? 0.064 : 0.094, seamY = isExam ? 0.014 : 0.019;

  // Tailored cotton pillowcase: pinched flanged perimeter seam, crisp pointed pillow corners & deep realistic head-weight depression!
  const buildPillowGeo = (cradled) => {
    const geo = new THREE.SphereGeometry(0.5, 48, 32), pos = geo.attributes.position;
    for (let i = 0; i < pos.count; i++) {
      const ux = pos.getX(i) * 2, uy = pos.getY(i) * 2, uz = pos.getZ(i) * 2;
      const r = Math.hypot(ux, uz), r4 = Math.pow(Math.pow(Math.abs(ux), 4) + Math.pow(Math.abs(uz), 4) + 1e-6, 0.25);
      const cornerEar = isExam ? 0 : 0.055 * Math.pow(Math.abs(ux * uz), 1.4);
      const flange = (isExam ? 0.022 : 0.058) * Math.exp(-uy * uy * 32);
      const rectS = (r > 1e-4 ? 1 + (isExam ? 0.72 : 0.88) * (r / r4 - 1) : 1) + cornerEar + flange;
      const pinch = isExam ? 1.0 : Math.pow(Math.max(0.02, 1 - 0.82 * Math.pow(Math.min(1, r4), 3.2)), 0.55);
      let py = uy < 0 ? seamY * (1 - Math.pow(-uy, 0.48) * pinch) : seamY + (H - seamY) * Math.pow(uy, isExam ? 0.56 : 0.78) * pinch;
      if (uy >= 0 && !isExam) py = Math.max(seamY * 0.78, py + 0.0028 * Math.sin(ux * 6.5 + uz * 4.2) * Math.cos(uz * 5.8 - ux * 2.4) * uy * pinch);
      if (uy >= 0 && cradled) {
        const saddle = dipM * Math.exp(-(ux * ux * 1.9 + uz * uz * 3.4));
        const rimPuff = isExam ? 0 : 0.009 * Math.exp(-Math.pow(r - 0.62, 2) * 6.0) * uy;
        const fold = 0.003 * Math.sin(Math.atan2(ux, uz) * 6.0) * Math.exp(-Math.pow(r - 0.58, 2) * 4.0) * uy;
        py = Math.max(seamY * 0.72, py - saddle + rimPuff + fold);
      }
      pos.setXYZ(i, ux * W * 0.5 * rectS, py, uz * D * 0.5 * rectS);
    }
    geo.computeVertexNormals(); return geo;
  };
  const geoMain = buildPillowGeo(true), geoSide = (pk === 'bed_double' || pk === 'bed_queen') ? buildPillowGeo(false) : null;
  const creaseTex = isExam ? null : makePillowCreaseTexture(THREE);
  const matMain = isExam
    ? new THREE.MeshStandardMaterial({ color: 0x7f9eb8, roughness: 0.56, metalness: 0.02 })
    : new THREE.MeshStandardMaterial({ color: creaseTex ? 0xffffff : 0xf3efe6, map: creaseTex, bumpMap: creaseTex, bumpScale: 0.005, roughness: 0.94, metalness: 0.0, envMapIntensity: 0.12 });
  const matSide = new THREE.MeshStandardMaterial({ color: creaseTex ? 0xfaf7f0 : 0xeee8dc, map: creaseTex, bumpMap: creaseTex, bumpScale: 0.0055, roughness: 0.94, metalness: 0.0, envMapIntensity: 0.12 });
  const grp = new THREE.Group(); grp.name = 'supine-bed-pillow';
  // On exam_bed, shift slim 6.4 cm clinical pillow 4.2 cm toward headboard so it cradles occiput while face/jaw/neck stay 100% visible!
  const hYaw = Number(hostProp.yaw || 0);
  const pxW = bones.head.x + (isExam ? -Math.sin(hYaw) * 0.042 : 0);
  const pzW = bones.head.z + (isExam ? -Math.cos(hYaw) * 0.042 : 0);
  const cL = new THREE.Vector3(pxW, bottomY, pzW).applyMatrix4(invWorld);
  const pMain = new THREE.Mesh(geoMain, matMain);
  pMain.position.copy(cL); pMain.castShadow = true; pMain.receiveShadow = true; grp.add(pMain);
  if (!isExam && typeof document !== 'undefined') {
    const ac = document.createElement('canvas'); ac.width = 96; ac.height = 96;
    const ax = ac.getContext('2d'), ag = ax.createRadialGradient(48, 48, 4, 48, 48, 44);
    ag.addColorStop(0, 'rgba(20,26,38,0.46)'); ag.addColorStop(0.55, 'rgba(26,34,48,0.20)'); ag.addColorStop(1, 'rgba(26,34,48,0)');
    ax.fillStyle = ag; ax.fillRect(0, 0, 96, 96);
    const ao = new THREE.Mesh(new THREE.PlaneGeometry(0.32, 0.28), new THREE.MeshBasicMaterial({ map: new THREE.CanvasTexture(ac), transparent: true, depthWrite: false, polygonOffset: true, polygonOffsetFactor: -1 }));
    ao.rotation.x = -Math.PI * 0.5; ao.position.set(cL.x, cL.y + (H - dipM) + 0.008, cL.z); grp.add(ao);
  }
  if (geoSide) { const pSide = new THREE.Mesh(geoSide, matSide); pSide.position.set(cL.x + (pk === 'bed_queen' ? 0.46 : 0.56), cL.y - 0.004, cL.z); pSide.castShadow = pSide.receiveShadow = true; grp.add(pSide); }
  return { group: grp, dispose() { geoMain.dispose(); if (geoSide) geoSide.dispose(); if (creaseTex) creaseTex.dispose(); matMain.dispose(); matSide.dispose(); } };
}

function getPalmWorld(THREE, rig, side, lerpT = 0.55) {
  let hand = null, finger = null;
  const hName = side === 'left' ? 'LeftHand' : 'RightHand', fName = side === 'left' ? 'LeftHandFinger03_01' : 'RightHandFinger03_01';
  rig.traverse(n => { if (!n.isBone) return; if (n.name === hName) hand = n; else if (n.name === fName) finger = n; });
  if (!hand) return null;
  rig.updateMatrixWorld(true);
  const pH = hand.getWorldPosition(new THREE.Vector3());
  return finger ? pH.lerp(finger.getWorldPosition(new THREE.Vector3()), lerpT) : pH;
}

function mountInRootMeters(THREE, root, worldPos, zAxisW, upHintW, grp) {
  root.updateMatrixWorld(true);
  const zW = zAxisW.clone().normalize();
  const xW = new THREE.Vector3().crossVectors(upHintW, zW);
  if (xW.lengthSq() < 1e-5) xW.set(1, 0, 0);
  xW.normalize();
  const yW = new THREE.Vector3().crossVectors(zW, xW).normalize();
  const worldQ = new THREE.Quaternion().setFromRotationMatrix(new THREE.Matrix4().makeBasis(xW, yW, zW));
  const invRootQ = root.getWorldQuaternion(new THREE.Quaternion()).invert();
  grp.position.copy(root.worldToLocal(worldPos.clone()));
  grp.quaternion.copy(invRootQ.multiply(worldQ));
  root.add(grp);
}

function disposeGroupResources(grp) {
  const mats = new Set();
  grp.traverse(n => {
    if (n.geometry) n.geometry.dispose();
    if (n.material) {
      if (Array.isArray(n.material)) n.material.forEach(m => mats.add(m));
      else mats.add(n.material);
    }
  });
  mats.forEach(m => m.dispose());
}

export function attachDiningForkToHand(THREE, rig, root, yaw = 0) {
  curlRightHandFingers(rig, 'card_pinch');
  const palmW = getPalmWorld(THREE, rig, 'right', 0.62);
  if (!palmW) return null;

  const grp = new THREE.Group();
  grp.name = 'dining-fork-utensil';

  // Slide grip 4.5 cm back along walnut handle + bright polished steel shaft & 3 tines clearly bridging fingers to plate!
  const steelMat = new THREE.MeshStandardMaterial({ color: 0xdbe4ee, metalness: 0.86, roughness: 0.18, emissive: 0x334155, emissiveIntensity: 0.26 });
  const woodMat = new THREE.MeshStandardMaterial({ color: 0x4b2c1a, metalness: 0.06, roughness: 0.54 });
  const handle = new THREE.Mesh(new THREE.BoxGeometry(0.012, 0.0075, 0.118), woodMat); handle.position.set(0, 0, 0.068);
  const bolster = new THREE.Mesh(new THREE.BoxGeometry(0.011, 0.0055, 0.032), steelMat); bolster.position.set(0, 0, 0.136);
  const neck = new THREE.Mesh(new THREE.BoxGeometry(0.030, 0.005, 0.018), steelMat); neck.position.set(0, 0, 0.158);
  grp.add(handle, bolster, neck);
  for (let i = -1; i <= 1; i += 1) {
    const t = new THREE.Mesh(new THREE.BoxGeometry(0.0044, 0.0042, 0.062), steelMat);
    t.position.set(i * 0.0096, 0.001, 0.194); grp.add(t);
  }
  const fleshMat = new THREE.MeshStandardMaterial({ color: 0xfef3c7, roughness: 0.64, metalness: 0.02 });
  const skinMat = new THREE.MeshStandardMaterial({ color: 0xc83e3b, roughness: 0.44, metalness: 0.04 });
  const bite = new THREE.Mesh(new THREE.SphereGeometry(0.011, 10, 8), fleshMat);
  bite.scale.set(1.15, 0.68, 0.88); bite.position.set(0, 0.002, 0.214);
  const peel = new THREE.Mesh(new THREE.SphereGeometry(0.0115, 10, 6, 0, Math.PI * 2, 0, Math.PI * 0.38), skinMat);
  peel.scale.set(1.15, 0.68, 0.88); peel.position.set(0, 0.003, 0.214);
  grp.add(bite, peel);

  const fwd = new THREE.Vector3(Math.sin(yaw), 0, Math.cos(yaw));
  const right = new THREE.Vector3(-Math.cos(yaw), 0, Math.sin(yaw));
  // Angle fork ~20 deg downward from elevated wrist so shiny steel shaft & tines bridge cleanly to the food on plate!
  const zW = fwd.clone().multiplyScalar(0.62).addScaledVector(right, -0.66).add(new THREE.Vector3(0, -0.34, 0));
  mountInRootMeters(THREE, root, palmW, zW, new THREE.Vector3(0, 1, 0), grp);
  curlRightHandFingers(rig, 'open_left');
  return { group: grp, dispose: () => disposeGroupResources(grp) };
}

export function attachClipboardToHand(THREE, rig, root, yaw = 0) {
  const pL = getPalmWorld(THREE, rig, 'left', 0.55);
  const pR = getPalmWorld(THREE, rig, 'right', 0.55);
  if (!pL) return null;

  const fwd = new THREE.Vector3(Math.sin(yaw), 0, Math.cos(yaw));
  const right = new THREE.Vector3(-Math.cos(yaw), 0, Math.sin(yaw));
  const up = new THREE.Vector3(0, 1, 0);
  const anchorW = pR ? pL.clone().lerp(pR, 0.40) : pL.clone();
  anchorW.addScaledVector(fwd, 0.055).addScaledVector(up, 0.035);

  const grp = new THREE.Group();
  grp.name = 'reception-clipboard';

  const boardMat = new THREE.MeshStandardMaterial({ color: 0x1e3a5f, roughness: 0.58, metalness: 0.08 });
  const paperMat = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.85, emissive: 0x1e293b, emissiveIntensity: 0.12 });
  const headerMat = new THREE.MeshStandardMaterial({ color: 0x0d9488, roughness: 0.65 });
  const clipMat = new THREE.MeshStandardMaterial({ color: 0xe2e8f0, roughness: 0.25, metalness: 0.82 });
  const inkMat = new THREE.MeshStandardMaterial({ color: 0x334155, roughness: 0.85 });

  // True 1:1 world meters: 26 cm wide x 34 cm tall clinical intake clipboard
  const board = new THREE.Mesh(new THREE.BoxGeometry(0.26, 0.014, 0.34), boardMat);
  board.castShadow = true;
  const paper = new THREE.Mesh(new THREE.BoxGeometry(0.22, 0.005, 0.28), paperMat);
  paper.position.set(0, 0.009, 0.010);
  const banner = new THREE.Mesh(new THREE.BoxGeometry(0.20, 0.003, 0.032), headerMat);
  banner.position.set(0, 0.012, -0.095);
  const clip = new THREE.Mesh(new THREE.BoxGeometry(0.10, 0.020, 0.038), clipMat);
  clip.position.set(0, 0.015, -0.145);
  grp.add(board, paper, banner, clip);

  for (let i = 0; i < 6; i++) {
    const ln = new THREE.Mesh(new THREE.BoxGeometry(0.175, 0.003, 0.011), inkMat);
    ln.position.set(0, 0.012, -0.052 + i * 0.034);
    grp.add(ln);
  }

  // Tilt board ~38 deg facing up-and-forward toward standing Customer & Reception camera
  const zW = fwd.clone().multiplyScalar(0.64).addScaledVector(up, -0.74).addScaledVector(right, 0.22);
  const upHint = fwd.clone().multiplyScalar(0.68).addScaledVector(up, 0.68).addScaledVector(right, 0.26);
  mountInRootMeters(THREE, root, anchorW, zW, upHint, grp);
  return { group: grp, dispose: () => disposeGroupResources(grp) };
}

function curlRightHandFingers(rig, mode) {
  const bones = new Map();
  rig.traverse(n => {
    if (n.isBone && (n.name.startsWith('RightHandFinger') || n.name.startsWith('LeftHandFinger'))) bones.set(n.name, n);
  });
  const setFinger = (prefix, idx, a1, a2, a3, reset = false) => {
    const b1 = bones.get(`${prefix}HandFinger0${idx}_01`), b2 = bones.get(`${prefix}HandFinger0${idx}_02`), b3 = bones.get(`${prefix}HandFinger0${idx}_03`);
    if (reset) { if (b1) b1.quaternion.identity(); if (b2) b2.quaternion.identity(); if (b3) b3.quaternion.identity(); }
    if (b1) b1.rotateX(a1); if (b2) b2.rotateX(a2); if (b3) b3.rotateX(a3);
  };
  if (mode === 'card_pinch') {
    setFinger('Right', 1, 0.95, 1.10, 0.80);
    setFinger('Right', 2, 0.95, 1.10, 0.80);
    setFinger('Right', 3, 0.90, 1.05, 0.75);
    setFinger('Right', 4, 0.38, 0.36, 0.22);
    setFinger('Right', 5, 0.22, 0.30, 0.20);
  } else if (mode === 'remote_grip') {
    setFinger('Right', 1, 1.32, 1.30, 0.98);
    setFinger('Right', 2, 1.32, 1.30, 0.98);
    setFinger('Right', 3, 1.28, 1.26, 0.95);
    setFinger('Right', 4, 1.18, 1.18, 0.88);
    const t1 = bones.get('RightHandFinger05_01');
    if (t1) t1.rotateZ(0.42);
    setFinger('Right', 5, 0.42, 0.46, 0.30);
    // Softly relax free left hand resting on top of left thigh
    for (let i = 1; i <= 4; i++) setFinger('Left', i, 0.38, 0.42, 0.26);
    setFinger('Left', 5, 0.18, 0.22, 0.14);
  } else if (mode === 'can_grip') {
    for (let i = 1; i <= 4; i++) setFinger('Right', i, 0.62, 0.70, 0.48);
    setFinger('Right', 5, 0.28, 0.32, 0.20);
  } else if (mode === 'typing_arch') {
    // Crisp arched typing fingers poised over ASDF/JKL; keycaps (proximal ~35 deg, middle ~50 deg, distal ~21 deg, thumb near spacebar!)
    for (const side of ['Left', 'Right']) {
      setFinger(side, 1, 0.56, 0.82, 0.34, true); setFinger(side, 2, 0.62, 0.88, 0.36, true);
      setFinger(side, 3, 0.66, 0.92, 0.38, true); setFinger(side, 4, 0.60, 0.86, 0.35, true); setFinger(side, 5, 0.22, 0.28, 0.14, true);
    }
  } else if (mode === 'open_idle' || mode === 'open_left') {
    for (const side of (mode === 'open_left' ? ['Left'] : ['Left', 'Right'])) {
      for (let i = 1; i <= 4; i++) setFinger(side, i, 0.12, 0.16, 0.10, true);
      setFinger(side, 5, 0.06, 0.08, 0.04, true);
    }
  } else if (mode === 'seated_relax' || mode === 'sleep_relax' || mode === 'exam_palm_down') {
    const k = mode === 'sleep_relax' ? 1.55 : (mode === 'exam_palm_down' ? 1.15 : 1.0);
    for (const side of ['Left', 'Right']) {
      for (let i = 1; i <= 4; i++) setFinger(side, i, 0.34 * k, 0.38 * k, 0.24 * k, mode === 'exam_palm_down');
      setFinger(side, 5, 0.16 * k, 0.20 * k, 0.12 * k, mode === 'exam_palm_down');
    }
  }
  rig.updateMatrixWorld(true);
}

export function relaxSeatedHands(rig, mode = 'seated_relax', THREE = null) {
  curlRightHandFingers(rig, mode);
  // Geometrically pronate BOTH LeftHand & RightHand around forearm axis so knuckles lie horizontal & palms face DOWN onto abdomen/mattress!
  if (mode === 'exam_palm_down' && THREE && rig) {
    const bm = new Map(); rig.traverse(n => { if (n.isBone) bm.set(n.name, n); });
    const bHead = bm.get('Head'), bHips = bm.get('Hips');
    if (bHead && bHips) {
      rig.updateMatrixWorld(true);
      const toHead = bHead.getWorldPosition(new THREE.Vector3()).sub(bHips.getWorldPosition(new THREE.Vector3())); toHead.y = 0; toHead.normalize();
      for (const s of ['Left', 'Right']) {
        const bFore = bm.get(`${s}ForeArm`), bHand = bm.get(`${s}Hand`), bIdx = bm.get(`${s}HandFinger04_01`), bPnk = bm.get(`${s}HandFinger01_01`);
        if (!bFore || !bHand || !bIdx || !bPnk || !bHand.parent) continue;
        rig.updateMatrixWorld(true);
        const pF = bFore.getWorldPosition(new THREE.Vector3()), pH = bHand.getWorldPosition(new THREE.Vector3());
        const pI = bIdx.getWorldPosition(new THREE.Vector3()), pP = bPnk.getWorldPosition(new THREE.Vector3());
        const axis = pH.clone().sub(pF).normalize(), curSpan = pI.sub(pP).addScaledVector(axis, -pI.dot(axis));
        const wantSpan = new THREE.Vector3(0, 1, 0).cross(axis); if (wantSpan.dot(toHead) < 0) wantSpan.negate();
        if (curSpan.lengthSq() > 1e-6 && wantSpan.lengthSq() > 1e-6) {
          const qDelta = new THREE.Quaternion().setFromUnitVectors(curSpan.normalize(), wantSpan.normalize());
          const qW = bHand.getWorldQuaternion(new THREE.Quaternion()), pW = bHand.parent.getWorldQuaternion(new THREE.Quaternion());
          bHand.quaternion.copy(pW.invert().multiply(qDelta.multiply(qW))); rig.updateMatrixWorld(true);
        }
      }
    }
  }
}

export { solveClerkRegisterTouchClosedLoop as solveClerkRegisterTouch, solveDinerTableHands } from './interior-garment-fit.js';

const UNIFORM_PALETTES = {
  clinic_staff:   { Chest: 0x2a6875, Legs: 0x1f4e59 },
  shop_clerk:     { Chest: 0x1e5642, Legs: 0x252c36 },
  clinic_patient: { Chest: 0x7a2e3a, Legs: 0x1f2e42, Feet: 0x4e3222 },
  office_worker:  { Chest: 0x23374d, Legs: 0x9f8b70, Feet: 0x3f2718 },
  home_diner:     { Chest: 0x7c2d3a, Legs: 0x2d333d, Feet: 0x8c5230 },
  clinic_visitor: { Chest: 0x2c4257, Legs: 0xa89476, Feet: 0x2d343e },
  home_sleeper:   { Chest: 0x4a5c72 },
  clinic_exam_patient: { Chest: 0x8bbdb3, Legs: 0x76a69d }
};

export function tintClinicStaffScrubs(THREE, rig, preset = 'clinic_staff') {
  const pal = UNIFORM_PALETTES[preset];
  if (!rig || !pal) return;
  rig.traverse(n => {
    if (!n.isMesh || !n.userData?.isGarment || !n.material) return;
    const slot = String(n.userData.slot || ''), hex = pal[slot] || null;
    if (!hex) return;
    const mats = Array.isArray(n.material) ? n.material : [n.material];
    const cloned = mats.map(m => {
      const mc = m.clone(); mc.map = null; mc.color = new THREE.Color(hex);
      mc.roughness = slot === 'Feet' ? 0.58 : (slot === 'Chest' ? 0.78 : 0.84);
      mc.metalness = 0.02; mc.needsUpdate = true; return mc;
    });
    n.material = Array.isArray(n.material) ? cloned : cloned[0];
  });
}

export function attachTvRemoteToHand(THREE, rig, root, yaw = 0, tvProp = null) {
  // Aim TV watcher's eye-line (Head local (0, 0.008, -1), verified from UMA IBM) squarely at 65" OLED TV center (0 +/- 2 deg)
  let neck = null, head = null;
  rig.traverse(n => { if (n.isBone) { if (n.name === 'Neck') neck = n; else if (n.name === 'Head') head = n; } });
  if (neck && head && neck.parent) {
    neck.quaternion.identity(); head.quaternion.identity(); rig.updateMatrixWorld(true);
    const headW = head.getWorldPosition(new THREE.Vector3());
    let tgtW = headW.clone().add(new THREE.Vector3(Math.sin(yaw) * 3.8, -0.06, Math.cos(yaw) * 3.8));
    if (tvProp?.object) {
      tvProp.object.updateMatrixWorld(true);
      tgtW = new THREE.Box3().setFromObject(tvProp.object).getCenter(new THREE.Vector3());
      tgtW.y += 0.06;
    }
    const wantW = tgtW.sub(headW).normalize();
    const curW = new THREE.Vector3(0, 0.008, -1).applyQuaternion(head.getWorldQuaternion(new THREE.Quaternion())).normalize();
    const qDelta = new THREE.Quaternion().setFromUnitVectors(curW, wantW);
    const pW = neck.parent.getWorldQuaternion(new THREE.Quaternion());
    const nW = neck.getWorldQuaternion(new THREE.Quaternion());
    neck.quaternion.copy(pW.invert().multiply(qDelta.multiply(nW)));
    rig.updateMatrixWorld(true);
  }
  curlRightHandFingers(rig, 'remote_grip');
  const palmW = getPalmWorld(THREE, rig, 'right', 0.42);
  if (!palmW) return null;

  const grp = new THREE.Group();
  grp.name = 'tv-remote-control';

  const bodyMat = new THREE.MeshStandardMaterial({ color: 0x161c26, roughness: 0.44, metalness: 0.16 });
  const trimMat = new THREE.MeshStandardMaterial({ color: 0xcbd5e1, roughness: 0.40, metalness: 0.25 });
  const pwrMat = new THREE.MeshStandardMaterial({ color: 0xef4444, roughness: 0.35, emissive: 0x991b1b, emissiveIntensity: 0.35 });

  // True 1:1 world meters: 21 cm remote seated deep INSIDE curled finger cavity (thumb on top buttons, fingers snug underneath, zero gap!)
  const body = new THREE.Mesh(new THREE.BoxGeometry(0.052, 0.022, 0.21), bodyMat);
  body.position.set(0, -0.032, 0.034); body.castShadow = true;
  const pwr = new THREE.Mesh(new THREE.CylinderGeometry(0.007, 0.007, 0.006, 12), pwrMat); pwr.position.set(-0.013, -0.019, 0.116);
  const dpad = new THREE.Mesh(new THREE.CylinderGeometry(0.015, 0.015, 0.005, 14), trimMat); dpad.position.set(0, -0.019, 0.068);
  const keys = new THREE.Mesh(new THREE.BoxGeometry(0.034, 0.005, 0.056), trimMat); keys.position.set(0, -0.019, 0.008);
  grp.add(body, pwr, dpad, keys);

  const fwd = new THREE.Vector3(Math.sin(yaw), 0, Math.cos(yaw));
  const right = new THREE.Vector3(-Math.cos(yaw), 0, Math.sin(yaw));
  const zW = fwd.clone().multiplyScalar(0.95).add(new THREE.Vector3(0, 0.20, 0)).addScaledVector(right, -0.08);
  mountInRootMeters(THREE, root, palmW, zW, new THREE.Vector3(0, 0.92, 0).addScaledVector(right, -0.38), grp);
  return { group: grp, dispose: () => disposeGroupResources(grp) };
}

export function attachPaymentCardToHand(THREE, rig, root, yaw = 0, posProp = null) {
  curlRightHandFingers(rig, 'card_pinch');
  const palmW = getPalmWorld(THREE, rig, 'right', 0.72);
  if (!palmW) return null;

  const grp = new THREE.Group();
  grp.name = 'customer-payment-card';

  // Unmistakably bright metallic gold & pure-white contactless credit card (10.5 x 6.5 x 0.80 cm) bridging straight from fingertips to NFC icon!
  const whiteMat = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.22, metalness: 0.10, emissive: 0xffffff, emissiveIntensity: 0.62 });
  const goldMat = new THREE.MeshStandardMaterial({ color: 0xfbbf24, roughness: 0.20, metalness: 0.48, emissive: 0xf59e0b, emissiveIntensity: 0.52 });
  const navyMat = new THREE.MeshStandardMaterial({ color: 0x0f2a44, roughness: 0.30, metalness: 0.16 });
  const chipMat = new THREE.MeshStandardMaterial({ color: 0xfef08a, roughness: 0.18, metalness: 0.85, emissive: 0xfde047, emissiveIntensity: 0.55 });
  const waveMat = new THREE.MeshStandardMaterial({ color: 0xffffff, roughness: 0.18, emissive: 0xffffff, emissiveIntensity: 0.72 });

  const fwd = new THREE.Vector3(Math.sin(yaw), 0, Math.cos(yaw));
  const right = new THREE.Vector3(-Math.cos(yaw), 0, Math.sin(yaw));
  const sf = posProp?.tpl?.surfaces?.screenFace;
  let zW = fwd.clone().multiplyScalar(0.84).add(new THREE.Vector3(0, -0.42, 0)).addScaledVector(right, 0.04);
  let upHint = new THREE.Vector3(0, 0.72, 0).addScaledVector(right, 0.68);
  let span = 0.072;
  if (sf && posProp?.object) {
    posProp.object.updateMatrixWorld(true);
    const ny = sf.ny || 0.60, nz = sf.nz || 0.80, nfcU = -0.18 * sf.h * 0.90;
    const tapFace = new THREE.Vector3(sf.cx + 0.06 * sf.w * 0.94, sf.cy + nfcU * nz + ny * 0.012, sf.frontZ - nfcU * ny + nz * 0.012).applyMatrix4(posProp.object.matrixWorld);
    const tapNormal = new THREE.Vector3(0, ny, nz).transformDirection(posProp.object.matrixWorld).normalize();
    // Closed-loop bridge: rear 35% pinched inside fingertips, front 65% (~6.8 cm) projects straight into 1.5 mm kissing contact on cyan NFC pad!
    const nfcKiss = tapFace.clone().addScaledVector(tapNormal, 0.0055);
    const toKiss = nfcKiss.clone().sub(palmW);
    if (toKiss.lengthSq() > 1e-5) { span = Math.max(0.056, Math.min(0.092, toKiss.length())); zW = toKiss.normalize(); }
    upHint = tapNormal.clone().addScaledVector(right, 0.22).normalize();
  }
  const cz = span - 0.052;
  const rim = new THREE.Mesh(new THREE.BoxGeometry(0.067, 0.0074, 0.107), whiteMat); rim.position.set(0, 0, cz);
  const body = new THREE.Mesh(new THREE.BoxGeometry(0.062, 0.0082, 0.101), goldMat); body.position.set(0, 0, cz); body.castShadow = true;
  const band = new THREE.Mesh(new THREE.BoxGeometry(0.063, 0.0088, 0.020), navyMat); band.position.set(0, 0, cz - 0.024);
  const chip = new THREE.Mesh(new THREE.BoxGeometry(0.020, 0.0096, 0.024), chipMat); chip.position.set(-0.012, 0, cz + 0.018);
  const wave = new THREE.Mesh(new THREE.BoxGeometry(0.024, 0.0094, 0.010), waveMat); wave.position.set(0.013, 0, cz + 0.032);
  grp.add(rim, body, band, chip, wave);
  mountInRootMeters(THREE, root, palmW, zW, upHint, grp);
  return { group: grp, dispose: () => disposeGroupResources(grp) };
}

export function attachGroceryCanToHand(THREE, rig, root, yaw = 0) {
  curlRightHandFingers(rig, 'can_grip');
  const palmW = getPalmWorld(THREE, rig, 'right', 0.66);
  if (!palmW) return null;

  const grp = new THREE.Group();
  grp.name = 'browsed-grocery-can';

  // High-contrast bright sunny-gold & crisp-white sparkling can contrasting cleanly against dark sleeve & red/blue shelf boxes!
  let wrapMat = new THREE.MeshStandardMaterial({ color: 0xfacc15, roughness: 0.30, metalness: 0.22 });
  if (typeof document !== 'undefined') {
    const c = document.createElement('canvas');
    c.width = 256; c.height = 192;
    const ctx = c.getContext('2d');
    ctx.fillStyle = '#facc15'; ctx.fillRect(0, 0, 256, 192);
    ctx.fillStyle = '#0284c7'; ctx.fillRect(0, 14, 256, 26);
    ctx.fillStyle = '#ffffff'; ctx.fillRect(0, 40, 256, 12);
    ctx.fillStyle = '#ffffff'; ctx.fillRect(0, 124, 256, 32);
    ctx.fillStyle = '#0f766e'; ctx.fillRect(0, 156, 256, 16);
    ctx.fillStyle = '#0f172a'; ctx.font = 'bold 28px "Segoe UI", sans-serif';
    ctx.fillText('LEMON', 18, 98); ctx.fillText('LEMON', 142, 98);
    ctx.fillStyle = '#0369a1'; ctx.font = 'bold 17px Consolas, monospace';
    ctx.fillText('FIZZ 355mL', 18, 146); ctx.fillText('FIZZ 355mL', 140, 146);
    const tex = new THREE.CanvasTexture(c);
    if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
    wrapMat = new THREE.MeshStandardMaterial({ map: tex, roughness: 0.28, metalness: 0.24 });
  }
  const metalMat = new THREE.MeshStandardMaterial({ color: 0xe2e8f0, roughness: 0.22, metalness: 0.85 });
  const can = new THREE.Mesh(new THREE.CylinderGeometry(0.037, 0.037, 0.136, 18), wrapMat);
  const topRim = new THREE.Mesh(new THREE.CylinderGeometry(0.035, 0.037, 0.010, 18), metalMat);
  topRim.position.y = 0.071;
  const botRim = new THREE.Mesh(new THREE.CylinderGeometry(0.037, 0.035, 0.008, 18), metalMat);
  botRim.position.y = -0.070;
  grp.add(can, topRim, botRim);

  const fwd = new THREE.Vector3(Math.sin(yaw), 0, Math.cos(yaw));
  const targetPos = palmW.clone().addScaledVector(fwd, -0.010).add(new THREE.Vector3(0, 0.016, 0));
  mountInRootMeters(THREE, root, targetPos, fwd, new THREE.Vector3(0, 1, 0), grp);
  return { group: grp, dispose: () => disposeGroupResources(grp) };
}

export function dressKitchenCounterShelves(THREE, counterObj, tpl) {
  if (!counterObj || !tpl) return;
  const size = tpl.size || { x: 2.02, y: 0.92, z: 0.63 };
  const hx = size.x * 0.5;
  const hz = size.z * 0.5;

  const grp = new THREE.Group();
  grp.name = 'kitchen-counter-dressing';

  const woodDoorMat = new THREE.MeshStandardMaterial({ color: 0x7c5436, roughness: 0.68, metalness: 0.04 });
  const woodTrimMat = new THREE.MeshStandardMaterial({ color: 0x664329, roughness: 0.72 });
  const pullMat = new THREE.MeshStandardMaterial({ color: 0xd4af37, roughness: 0.30, metalness: 0.78 });
  const ceramicMat = new THREE.MeshStandardMaterial({ color: 0xf8fafc, roughness: 0.34, metalness: 0.04 });
  const navyRimMat = new THREE.MeshStandardMaterial({ color: 0x1e3a5f, roughness: 0.40, metalness: 0.06 });
  const crimsonPotMat = new THREE.MeshStandardMaterial({ color: 0xb91c1c, roughness: 0.30, metalness: 0.22 });
  const copperMat = new THREE.MeshStandardMaterial({ color: 0xc2591a, roughness: 0.30, metalness: 0.64 });
  const charcoalMat = new THREE.MeshStandardMaterial({ color: 0x1e293b, roughness: 0.52, metalness: 0.14 });
  const steelMat = new THREE.MeshStandardMaterial({ color: 0xe2e8f0, roughness: 0.24, metalness: 0.80 });
  const boardMat = new THREE.MeshStandardMaterial({ color: 0xa16207, roughness: 0.74 });

  // 1. Left bay: warm walnut shaker under-sink cabinet doors with brushed-brass handles
  const bayW = (size.x - 0.16) / 3;
  const leftBayX = -hx + 0.08 + bayW * 0.5;
  const doorH = 0.66, doorY = 0.12 + doorH * 0.5;
  for (const s of [-1, 1]) {
    const dx = leftBayX + s * (bayW * 0.245);
    const panel = new THREE.Mesh(new THREE.BoxGeometry(bayW * 0.46, doorH, 0.024), woodDoorMat);
    panel.position.set(dx, doorY, hz - 0.024);
    panel.castShadow = true; panel.receiveShadow = true;
    const inset = new THREE.Mesh(new THREE.BoxGeometry(bayW * 0.34, doorH - 0.10, 0.028), woodTrimMat);
    inset.position.copy(panel.position);
    const pull = new THREE.Mesh(new THREE.BoxGeometry(0.014, 0.13, 0.026), pullMat);
    pull.position.set(dx - s * (bayW * 0.15), doorY + 0.12, hz - 0.010);
    grp.add(panel, inset, pull);
  }

  // 2. Center bay (front-aligned z=+0.17..+0.20 so clearly legible from dining room!)
  const fz = hz - 0.13;
  for (let i = 0; i < 7; i++) {
    const py = 0.49 + i * 0.024;
    const plate = new THREE.Mesh(new THREE.CylinderGeometry(0.135, 0.118, 0.016, 18), ceramicMat);
    plate.position.set(-0.15, py, fz);
    const rim = new THREE.Mesh(new THREE.CylinderGeometry(0.138, 0.136, 0.008, 18), navyRimMat);
    rim.position.set(-0.15, py + 0.006, fz);
    grp.add(plate, rim);
  }
  for (let i = 0; i < 4; i++) {
    const bowl = new THREE.Mesh(new THREE.CylinderGeometry(0.095, 0.065, 0.048, 16), navyRimMat);
    bowl.position.set(0.15, 0.50 + i * 0.032, fz);
    grp.add(bowl);
  }
  // Bold crimson-enamel cast-iron Dutch oven with lid & steel knob on lower shelf
  const dutch = new THREE.Mesh(new THREE.CylinderGeometry(0.155, 0.145, 0.19, 20), crimsonPotMat);
  dutch.position.set(-0.08, 0.14 + 0.095, fz - 0.02);
  dutch.castShadow = true;
  const lid = new THREE.Mesh(new THREE.CylinderGeometry(0.160, 0.160, 0.022, 20), crimsonPotMat);
  lid.position.set(-0.08, 0.34, fz - 0.02);
  const knob = new THREE.Mesh(new THREE.CylinderGeometry(0.022, 0.018, 0.024, 12), steelMat);
  knob.position.set(-0.08, 0.362, fz - 0.02);
  const baking = new THREE.Mesh(new THREE.BoxGeometry(0.22, 0.09, 0.18), ceramicMat);
  baking.position.set(0.19, 0.14 + 0.045, fz);
  grp.add(dutch, lid, knob, baking);

  // 3. Right bay (next to cooker): polished copper pot, tall charcoal canisters & wood board
  const rightBayX = hx - 0.08 - bayW * 0.5;
  const copperPot = new THREE.Mesh(new THREE.CylinderGeometry(0.115, 0.105, 0.17, 18), copperMat); copperPot.position.set(rightBayX - 0.12, 0.565, fz);
  const copperLid = new THREE.Mesh(new THREE.CylinderGeometry(0.12, 0.12, 0.018, 18), steelMat); copperLid.position.set(rightBayX - 0.12, 0.66, fz);
  const canA = new THREE.Mesh(new THREE.CylinderGeometry(0.062, 0.062, 0.21, 16), charcoalMat); canA.position.set(rightBayX + 0.09, 0.585, fz + 0.01);
  const canALid = new THREE.Mesh(new THREE.CylinderGeometry(0.064, 0.064, 0.020, 16), boardMat); canALid.position.set(rightBayX + 0.09, 0.70, fz + 0.01);
  const canB = new THREE.Mesh(new THREE.CylinderGeometry(0.056, 0.056, 0.17, 16), charcoalMat); canB.position.set(rightBayX + 0.22, 0.565, fz + 0.01);
  const board = new THREE.Mesh(new THREE.BoxGeometry(0.32, 0.028, 0.22), boardMat); board.position.set(rightBayX, 0.154, fz);
  const mixBowl = new THREE.Mesh(new THREE.CylinderGeometry(0.135, 0.09, 0.13, 18), crimsonPotMat); mixBowl.position.set(rightBayX + 0.02, 0.245, fz);
  grp.add(copperPot, copperLid, canA, canALid, canB, board, mixBowl);
  counterObj.add(grp);
}
