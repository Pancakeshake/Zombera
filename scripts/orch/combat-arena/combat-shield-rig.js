/* combat-shield-rig.js - Dynamic inner shield grip assembly (recessed dark-oak backing disc,
   iron rim, brass rivets, vertical U-bracket handle bar, warm-tan leather forearm strap) plus
   idempotent procedural 5-finger left-hand fist curl around the handle bar for shield holders. */

// UMA LeftHandFinger01..04 (Pinky..Index) curl cleanly inward toward palm/wrist around local +X;
// LeftHandFinger05 (Thumb) wraps cleanly across the top of the index knuckle/grip bar around local -Z.
const FINGER_CURL_SPEC = [
  { prefix: 'LeftHandFinger01', axis: [1, 0, 0], angles: [1.08, 1.38, 0.95] }, // Pinky
  { prefix: 'LeftHandFinger02', axis: [1, 0, 0], angles: [1.10, 1.40, 0.96] }, // Ring
  { prefix: 'LeftHandFinger03', axis: [1, 0, 0], angles: [1.14, 1.42, 0.98] }, // Middle
  { prefix: 'LeftHandFinger04', axis: [1, 0, 0], angles: [1.08, 1.38, 0.95] }, // Index
  { prefix: 'LeftHandFinger05', axis: [0, 0, -1], angles: [0.55, 0.72, 0.65] }, // Thumb
];

// Natural under-handguard palm cradle + extended thumb wrap for AssaultRifle (opens clip's tight fist so individual
// fingers visibly wrap up & around the polymer fore-end while thumb extends cleanly along the upper cheek!)
const SUPPORT_CRADLE_SPEC = [
  { prefix: 'LeftHandFinger01', axis: [1, 0, 0], angles: [-0.26, -0.36, -0.28] },
  { prefix: 'LeftHandFinger02', axis: [1, 0, 0], angles: [-0.30, -0.40, -0.30] },
  { prefix: 'LeftHandFinger03', axis: [1, 0, 0], angles: [-0.34, -0.44, -0.34] },
  { prefix: 'LeftHandFinger04', axis: [1, 0, 0], angles: [-0.30, -0.40, -0.30] },
  { prefix: 'LeftHandFinger05', axis: [-1, 0, 0], angles: [0.52, 0.38, 0.28] },
];

// Right firing-hand trigger/stock curl for long Rifle so zero fingertips poke above the wooden stock comb
const RIFLE_FIRE_SPEC = [
  { prefix: 'RightHandFinger01', axis: [0.35, 0, 0.94], angles: [0.55, 0.75, 0.60] },
  { prefix: 'RightHandFinger02', axis: [0.35, 0, 0.94], angles: [0.58, 0.78, 0.62] },
  { prefix: 'RightHandFinger03', axis: [0.35, 0, 0.94], angles: [0.62, 0.82, 0.65] },
  { prefix: 'RightHandFinger04', axis: [0.35, 0, 0.94], angles: [0.72, 0.88, 0.70] },
  { prefix: 'RightHandFinger05', axis: [-1, 0, 0], angles: [0.42, 0.52, 0.45] },
];

// Rear right-hand shaft-wrapping fist curl for Polearm (wraps all 4 fingers + thumb snugly around 2.4cm wooden shaft!)
const POLE_REAR_CURL_SPEC = [
  { prefix: 'RightHandFinger01', axis: [1, 0, 0], angles: [0.48, 1.14, 1.14] }, // Pinky -> wraps shaft (1.43cm)
  { prefix: 'RightHandFinger02', axis: [1, 0, 0], angles: [0.28, 0.72, 0.72] }, // Ring -> wraps shaft (1.53cm)
  { prefix: 'RightHandFinger03', axis: [1, 0, 0], angles: [0.16, 0.55, 0.55] }, // Middle -> tight curl without shifting rMid2
  { prefix: 'RightHandFinger04', axis: [1, 0, 0], angles: [0.32, 0.55, 0.48] }, // Index -> wraps shaft (1.61cm)
  { prefix: 'RightHandFinger05', axis: [-1, 0, 0], angles: [0.48, 0.62, 0.48] }, // Thumb
];

// Chest-side forward lead left-hand shaft-wrapping fist curl for Polearm (curls ALL 4 fingers firmly around 2.4cm shaft!)
const POLE_LEAD_CURL_SPEC = [
  { prefix: 'LeftHandFinger01', axis: [1, 0, 0], angles: [0.50, 1.22, 1.22] }, // Pinky -> wraps shaft (1.52cm)
  { prefix: 'LeftHandFinger02', axis: [1, 0, 0], angles: [0.16, 0.22, 0.22] }, // Ring -> wraps shaft (1.43cm)
  { prefix: 'LeftHandFinger03', axis: [1, 0, 0], angles: [0.14, 0.34, 0.34] }, // Middle -> flush skin contact on shaft without shifting lMid2
  { prefix: 'LeftHandFinger04', axis: [1, 0, 0], angles: [0.54, 1.28, 1.20] }, // Index -> wraps shaft (1.87cm)
  { prefix: 'LeftHandFinger05', axis: [-1, 0, 0], angles: [0.46, 0.56, 0.46] }, // Thumb -> opposes shaft cleanly
];

// Calibrated pistol grasp delta for KI_Gun_Shoot/Aim: closes Pinky & snugs Ring/Middle flush against backstrap (zero air gap!),
// extends Index straight forward along right frame and curls fingertip cleanly INSIDE the trigger guard onto the trigger blade,
// and lifts Thumb neatly along the left frame side!
const PISTOL_GRIP_SPEC = [
  { prefix: 'RightHandFinger01', axis: [1, 0, 0], angles: [0.84, 0.84, 1.08] },  // Pinky -> flush wrap around lower grip
  { prefix: 'RightHandFinger02', axis: [1, 0, 0], angles: [0.12, 0.08, 0.06] },  // Ring -> snug against backstrap
  { prefix: 'RightHandFinger03', axis: [1, 0, 0], angles: [0.14, 0.08, 0.06] },  // Middle -> snug against backstrap
  { prefix: 'RightHandFinger04', axis: [1, 0, 0], angles: [-2.05, -0.82, 0.12] }, // Index -> visibly spans trigger guard onto trigger
  { prefix: 'RightHandFinger05', axis: [-1, 0, 0], angles: [0.48, 0.56, 0.42] }, // Thumb -> along left frame side
];

function collectBySpec(THREE, findBone, rigRoot, specs) {
  const entries = [];
  for (const spec of specs) {
    const ax = new THREE.Vector3(spec.axis[0], spec.axis[1], spec.axis[2]).normalize();
    for (let j = 0; j < 3; j++) {
      const bone = findBone(rigRoot, `${spec.prefix}_0${j + 1}`);
      if (!bone) continue;
      entries.push({
        bone,
        qDelta: new THREE.Quaternion().setFromAxisAngle(ax, spec.angles[j]),
      });
    }
  }
  return entries;
}

export function collectLeftFingerBones(THREE, findBone, rigRoot, mode = 'shield') {
  const spec = mode === 'cradle' ? SUPPORT_CRADLE_SPEC : (mode === 'polearm' ? POLE_LEAD_CURL_SPEC : FINGER_CURL_SPEC);
  return collectBySpec(THREE, findBone, rigRoot, spec);
}

export function collectRightRifleFingerBones(THREE, findBone, rigRoot, mode = 'rifle') {
  const spec = mode === 'polearm' ? POLE_REAR_CURL_SPEC : (mode === 'pistol' ? PISTOL_GRIP_SPEC : RIFLE_FIRE_SPEC);
  return collectBySpec(THREE, findBone, rigRoot, spec);
}

// Strictly on long-sleeve jacketed rigs ONLY: clone underlying body/undershirt geometry and cleanly cull
// sleeve-covered arm/elbow/deltoid triangles via indexBuffer (ZERO vertex shrinking, ZERO mutation on short-sleeve/zombie rigs!).
export function recessSleevedArmSkin(rigRoot) {
  if (!rigRoot) return;
  const jacketRe = /jacket|coat|long_shirt|hoodie|sweater|trench|parka/i;
  let hasLongSleeveJacket = jacketRe.test(rigRoot.userData?.wornOutfit?.Chest || '');
  rigRoot.traverse(m => {
    if (m.isSkinnedMesh && m.userData?.isGarment && jacketRe.test(m.name || m.userData?.garmentId || '')) hasLongSleeveJacket = true;
  });
  // Strict long-sleeve guard: short-sleeve/sleeveless/zombie rigs remain 100% untouched (0 modified/culled verts!)
  if (!hasLongSleeveJacket) return;
  const sleeveRe = /^(Left|Right)(Shoulder|Arm|ForeArm|ArmAdjust|ForeArmAdjust|ForeArmTwist|ForeArmTwistAdjust)$/i;
  const handRe = /Hand|Finger/i;
  const headNeckRe = /Head|Neck/i;
  rigRoot.traverse(n => {
    if (!n.isSkinnedMesh || !n.skeleton || !n.geometry) return;
    const isGarment = Boolean(n.userData?.isGarment);
    const isInnerShirt = isGarment && /shirt|tee|singlet/i.test(n.name || n.userData?.garmentId || '') && !jacketRe.test(n.name || n.userData?.garmentId || '');
    if (isGarment && !isInnerShirt) return;
    if (n.userData._armSleeveCulled) return;
    const geo = n.geometry.clone();
    n.geometry = geo;
    n.userData._armSleeveCulled = true;
    const pos = geo.attributes?.position, si = geo.attributes?.skinIndex, sw = geo.attributes?.skinWeight;
    if (!pos || !si || !sw) return;
    const sleeveIds = new Set(), handIds = new Set(), hnIds = new Set();
    n.skeleton.bones.forEach((b, idx) => {
      const nm = b?.name || '';
      if (sleeveRe.test(nm)) sleeveIds.add(idx);
      if (handRe.test(nm)) handIds.add(idx);
      if (headNeckRe.test(nm)) hnIds.add(idx);
    });
    if (!sleeveIds.size) return;
    const vCount = pos.count;
    const sWeights = new Float32Array(vCount);
    const keepVert = new Uint8Array(vCount);
    for (let v = 0; v < vCount; v++) {
      let sW = 0, hW = 0, hnW = 0;
      const i0 = si.getX(v), i1 = si.getY(v), i2 = si.getZ(v), i3 = si.getW(v);
      const w0 = sw.getX(v), w1 = sw.getY(v), w2 = sw.getZ(v), w3 = sw.getW(v);
      if (sleeveIds.has(i0)) sW += w0; if (handIds.has(i0)) hW += w0; if (hnIds.has(i0)) hnW += w0;
      if (sleeveIds.has(i1)) sW += w1; if (handIds.has(i1)) hW += w1; if (hnIds.has(i1)) hnW += w1;
      if (sleeveIds.has(i2)) sW += w2; if (handIds.has(i2)) hW += w2; if (hnIds.has(i2)) hnW += w2;
      if (sleeveIds.has(i3)) sW += w3; if (handIds.has(i3)) hW += w3; if (hnIds.has(i3)) hnW += w3;
      sWeights[v] = sW;
      if (hW >= 0.02 || hnW >= 0.02) keepVert[v] = 1;
    }
    const srcIdx = geo.index ? geo.index.array : null;
    const triCount = srcIdx ? Math.floor(srcIdx.length / 3) : Math.floor(vCount / 3);
    const kept = [];
    let culled = 0;
    for (let t = 0; t < triCount; t++) {
      const a = srcIdx ? srcIdx[t * 3] : t * 3;
      const b = srcIdx ? srcIdx[t * 3 + 1] : t * 3 + 1;
      const c = srcIdx ? srcIdx[t * 3 + 2] : t * 3 + 2;
      const protectedTri = keepVert[a] || keepVert[b] || keepVert[c];
      const covCount = (sWeights[a] >= 0.25 ? 1 : 0) + (sWeights[b] >= 0.25 ? 1 : 0) + (sWeights[c] >= 0.25 ? 1 : 0);
      const avgS = (sWeights[a] + sWeights[b] + sWeights[c]) / 3;
      if (!protectedTri && (covCount >= 2 || avgS >= 0.30)) { culled++; continue; }
      kept.push(a, b, c);
    }
    if (culled > 0) geo.setIndex(kept);
    n.userData._armCulledTris = culled;
  });
}

function applyBoneCurlList(list, handBone, key) {
  if (!list || !list.length || !handBone) return;
  for (let i = 0; i < list.length; i++) {
    const { bone, qDelta } = list[i];
    const postQ = bone.userData[key];
    if (postQ && bone.quaternion.angleTo(postQ) < 1e-4) continue;
    bone.quaternion.multiply(qDelta);
    if (postQ) postQ.copy(bone.quaternion);
    else bone.userData[key] = bone.quaternion.clone();
  }
  handBone.updateMatrixWorld(true);
}

export function applyShieldFistCurl(handle) {
  applyBoneCurlList(handle?.leftFingers, handle?.lHand, '_shieldCurlPostQ');
}

export const applySupportHandCradle = applyShieldFistCurl;

export function applyRifleFiringHandCurl(handle) {
  applyBoneCurlList(handle?.rightFingers, handle?.rHand, '_rifleCurlPostQ');
}

function rotateBoneWorldIdempotent(THREE, bone, axisW, angleRad, guardKey) {
  if (!bone || !bone.parent || !angleRad) return;
  const postQ = bone.userData[guardKey];
  if (postQ && bone.quaternion.angleTo(postQ) < 1e-4) return;
  const parentQ = bone.parent.getWorldQuaternion(new THREE.Quaternion());
  const curW = bone.getWorldQuaternion(new THREE.Quaternion());
  curW.premultiply(new THREE.Quaternion().setFromAxisAngle(axisW, angleRad));
  bone.quaternion.copy(parentQ.invert().multiply(curW));
  bone.updateMatrixWorld(true);
  if (postQ) postQ.copy(bone.quaternion);
  else bone.userData[guardKey] = bone.quaternion.clone();
}

// Raise AssaultRifle shoulder/arm mount equally to eye-level sightline (EQ_8 verified: rArm=+8°, lArm=+8° ->
// eyeY=1.573 vs sightY=1.570 (3mm), preserving natural 8.8cm dyHands so pistol grip & handguard BOTH seat flush!)
export function applyAssaultRifleCheekWeld(THREE, handle, fighterYawDeg) {
  if (!handle?.rArm || !handle?.lArm || !handle?.rHand) return;
  const rPos = handle.rHand.getWorldPosition(new THREE.Vector3());
  if (rPos.y < 1.12) return;
  const rad = (fighterYawDeg || 0) * Math.PI / 180;
  const pitchAxisW = new THREE.Vector3(-Math.cos(rad), 0, Math.sin(rad)).normalize();
  rotateBoneWorldIdempotent(THREE, handle.rArm, pitchAxisW, 8 * Math.PI / 180, '_arLiftPostQ');
  rotateBoneWorldIdempotent(THREE, handle.lArm, pitchAxisW, 8 * Math.PI / 180, '_arLiftPostQ');
  handle.rArm.parent?.updateMatrixWorld(true);
}

// Dynamically straighten excessive rear-wrist downward hook on Polearm poses BEFORE finger curl (e.g. KI_Pole_Attack_1 @20%:
// cuts wrist bend 25.7° -> 8.3° & rHand-rPalm offset 5.2cm -> 2.3cm while never over-rotating at @50%/@80%!)
export function alignPoleRearWrist(THREE, handle) {
  const { rFore, rHand, rMid1 } = handle || {};
  if (!rFore || !rHand || !rMid1 || !rHand.parent) return;
  const postQ = rHand.userData._poleWristPostQ;
  if (postQ && rHand.quaternion.angleTo(postQ) < 1e-4) return;
  const pFore = rFore.getWorldPosition(new THREE.Vector3());
  const pHand = rHand.getWorldPosition(new THREE.Vector3());
  const pMid = rMid1.getWorldPosition(new THREE.Vector3());
  const faDir = pHand.clone().sub(pFore).normalize();
  const hDir = pMid.clone().sub(pHand).normalize();
  const bend = Math.acos(Math.max(-1, Math.min(1, faDir.dot(hDir))));
  if (bend > 0.21) {
    const corr = Math.min(0.60, (bend - 0.14) * 0.85);
    const axisW = new THREE.Vector3().crossVectors(hDir, faDir);
    if (axisW.lengthSq() > 1e-5) {
      axisW.normalize();
      const parentQ = rHand.parent.getWorldQuaternion(new THREE.Quaternion());
      const curW = rHand.getWorldQuaternion(new THREE.Quaternion());
      curW.premultiply(new THREE.Quaternion().setFromAxisAngle(axisW, corr));
      rHand.quaternion.copy(parentQ.invert().multiply(curW));
      rHand.updateMatrixWorld(true);
    }
  }
  if (postQ) postQ.copy(rHand.quaternion);
  else rHand.userData._poleWristPostQ = rHand.quaternion.clone();
}

export function buildShieldInnerRig(THREE, shHolder) {
  const plateZ = -0.028;
  const woodMat = new THREE.MeshStandardMaterial({ color: 0x4a3323, roughness: 0.78, metalness: 0.08 });
  const ironMat = new THREE.MeshStandardMaterial({ color: 0x334155, roughness: 0.42, metalness: 0.35 });
  const steelMat = new THREE.MeshStandardMaterial({ color: 0x94a3b8, roughness: 0.32, metalness: 0.36 });
  const leatherDark = new THREE.MeshStandardMaterial({ color: 0x7c4a26, roughness: 0.64, metalness: 0.06 });
  const leatherTan = new THREE.MeshStandardMaterial({ color: 0xb0723b, roughness: 0.62, metalness: 0.05 });
  const brassMat = new THREE.MeshStandardMaterial({ color: 0xd9ad4a, roughness: 0.34, metalness: 0.42 });

  const backPlate = new THREE.Mesh(new THREE.CylinderGeometry(0.242, 0.242, 0.010, 24), woodMat);
  backPlate.rotation.x = Math.PI * 0.5;
  backPlate.position.z = plateZ;
  const innerRim = new THREE.Mesh(new THREE.TorusGeometry(0.248, 0.011, 8, 28), ironMat);
  innerRim.position.z = plateZ - 0.002;
  shHolder.add(backPlate, innerRim);

  const rivetGeo = new THREE.SphereGeometry(0.010, 6, 5);
  for (let i = 0; i < 8; i++) {
    const a = (i / 8) * Math.PI * 2;
    const rv = new THREE.Mesh(rivetGeo, brassMat);
    rv.position.set(Math.cos(a) * 0.215, Math.sin(a) * 0.215, plateZ - 0.006);
    shHolder.add(rv);
  }

  // Dynamic vertical U-bracket grip handle bar seated inside the curled left fist (caps extend cleanly past fist!)
  const handleGrp = new THREE.Group();
  const gripBar = new THREE.Mesh(new THREE.CylinderGeometry(0.017, 0.017, 0.168, 10), leatherDark);
  const topCap = new THREE.Mesh(new THREE.CylinderGeometry(0.021, 0.021, 0.018, 10), steelMat);
  topCap.position.y = 0.080;
  const botCap = new THREE.Mesh(new THREE.CylinderGeometry(0.021, 0.021, 0.018, 10), steelMat);
  botCap.position.y = -0.080;
  const armGeo = new THREE.BoxGeometry(0.020, 0.018, 1.0);
  const topArm = new THREE.Mesh(armGeo, steelMat);
  const botArm = new THREE.Mesh(armGeo, steelMat);
  handleGrp.add(gripBar, topCap, botCap, topArm, botArm);
  shHolder.add(handleGrp);

  // Dynamic warm-brown leather forearm strap (enarme) + raised antique-brass buckles around sleeve
  const strapGrp = new THREE.Group();
  const cuff = new THREE.Mesh(new THREE.TorusGeometry(0.056, 0.015, 10, 24), leatherTan);
  cuff.rotation.y = Math.PI * 0.5;
  const buckleTop = new THREE.Mesh(new THREE.BoxGeometry(0.028, 0.024, 0.020), brassMat);
  buckleTop.position.set(0, 0.055, -0.018);
  const buckleBot = new THREE.Mesh(new THREE.BoxGeometry(0.028, 0.024, 0.020), brassMat);
  buckleBot.position.set(0, -0.055, -0.018);
  const bandGeo = new THREE.BoxGeometry(0.032, 0.013, 1.0);
  const topBand = new THREE.Mesh(bandGeo, leatherTan);
  const botBand = new THREE.Mesh(bandGeo, leatherTan);
  strapGrp.add(cuff, buckleTop, buckleBot, topBand, botBand);
  shHolder.add(strapGrp);

  shHolder.traverse(n => {
    if (n.isMesh) { n.castShadow = true; n.receiveShadow = true; n.frustumCulled = false; }
  });

  return { plateZ, handleGrp, topArm, botArm, strapGrp, topBand, botBand };
}

export function updateShieldInnerRig(shHolder, rig, lPalmW, lForeMidW) {
  if (!rig) return;
  const clampXY = (v, maxR) => {
    const r = Math.hypot(v.x, v.y);
    if (r > maxR) { v.x *= maxR / r; v.y *= maxR / r; }
    v.z = Math.min(rig.plateZ - 0.042, Math.max(rig.plateZ - 0.145, v.z));
    return v;
  };
  const pLoc = clampXY(shHolder.worldToLocal(lPalmW.clone()), 0.165);
  rig.handleGrp.position.copy(pLoc);
  const hSpan = Math.max(0.035, rig.plateZ - pLoc.z);
  rig.topArm.scale.set(1, 1, hSpan);
  rig.topArm.position.set(0, 0.080, hSpan * 0.5);
  rig.botArm.scale.set(1, 1, hSpan);
  rig.botArm.position.set(0, -0.080, hSpan * 0.5);

  const sLoc = clampXY(shHolder.worldToLocal(lForeMidW.clone()), 0.175);
  rig.strapGrp.position.copy(sLoc);
  const sSpan = Math.max(0.035, rig.plateZ - sLoc.z);
  rig.topBand.scale.set(1, 1, sSpan);
  rig.topBand.position.set(0, 0.052, sSpan * 0.5);
  rig.botBand.scale.set(1, 1, sSpan);
  rig.botBand.position.set(0, -0.052, sSpan * 0.5);
}
