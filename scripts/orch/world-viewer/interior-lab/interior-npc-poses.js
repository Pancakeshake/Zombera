/* interior-npc-poses.js - Skeletal pose, long-sleeve garment body-recess, raycast-driven
   supine heel-to-duvet grounding, bedding contact shadows, bedside IV drip attachment,
   and world bone measurement helpers for Zombera Interior Lab UMA NPC actors. */

export const FOOT_SOLE_OFFSET = 0.075;
export const PELVIS_SEAT_OFFSET = 0.11;
export const SUPINE_BACK_OFFSET = 0.10;
export const KNEE_FRONT_CLEARANCE = 0.068;

const LONG_SLEEVE_CHEST = new Set(['High_Collared_Jacket', 'Denim_Jacket', 'Long_shirt', 'Plaid_Jacket', 'Brown_Leather_Jacket']);
const TORSO_COVERED_BONES = new Set(['Spine', 'SpineAdjust', 'Spine1', 'Spine1Adjust', 'Spine2', 'LeftShoulder', 'LeftShoulderAdjust', 'RightShoulder', 'RightShoulderAdjust']);
const SLEEVE_COVERED_BONES = new Set(['LeftArm', 'LeftArmAdjust', 'RightArm', 'RightArmAdjust', 'LeftForeArm', 'LeftForeArmAdjust', 'RightForeArm', 'RightForeArmAdjust']);

export function findBone(root, name) {
  let hit = null;
  root.traverse(n => { if (!hit && n.isBone && n.name === name) hit = n; });
  return hit;
}

export function aimBoneSegmentWorld(THREE, rig, boneName, childName, wantDirW) {
  const bone = findBone(rig, boneName);
  const child = findBone(rig, childName);
  if (!bone || !child || !bone.parent) return;
  rig.updateMatrixWorld(true);
  const p0 = new THREE.Vector3(), p1 = new THREE.Vector3();
  bone.getWorldPosition(p0);
  child.getWorldPosition(p1);
  const curDir = p1.sub(p0);
  if (curDir.lengthSq() < 1e-6) return;
  curDir.normalize();
  const tgt = wantDirW.clone().normalize();
  const qDelta = new THREE.Quaternion().setFromUnitVectors(curDir, tgt);
  const curW = bone.getWorldQuaternion(new THREE.Quaternion());
  const parentW = bone.parent.getWorldQuaternion(new THREE.Quaternion());
  bone.quaternion.copy(parentW.invert().multiply(qDelta.multiply(curW)));
  rig.updateMatrixWorld(true);
}

export function sampleKeyBones(THREE, rig) {
  rig.updateMatrixWorld(true);
  const wp = name => {
    const b = findBone(rig, name);
    if (!b) return null;
    const v = new THREE.Vector3();
    b.getWorldPosition(v);
    return v;
  };
  return {
    hips: wp('Hips'),
    spine1: wp('Spine1') || wp('Spine'),
    head: wp('Head') || wp('Neck'),
    leftUpLeg: wp('LeftUpLeg'),
    rightUpLeg: wp('RightUpLeg'),
    leftLeg: wp('LeftLeg'),
    rightLeg: wp('RightLeg'),
    leftFoot: wp('LeftFoot'),
    rightFoot: wp('RightFoot'),
    leftToe: wp('LeftToeBase'),
    rightToe: wp('RightToeBase'),
    leftArm: wp('LeftArm'),
    rightArm: wp('RightArm'),
    leftForeArm: wp('LeftForeArm'),
    rightForeArm: wp('RightForeArm'),
    leftHand: wp('LeftHand'),
    rightHand: wp('RightHand')
  };
}

export function measureMinFootY(bones) {
  const ys = [];
  if (bones.leftFoot) ys.push(bones.leftFoot.y - FOOT_SOLE_OFFSET);
  if (bones.rightFoot) ys.push(bones.rightFoot.y - FOOT_SOLE_OFFSET);
  if (bones.leftToe) ys.push(bones.leftToe.y - 0.031);
  if (bones.rightToe) ys.push(bones.rightToe.y - 0.031);
  return ys.length ? Math.min(...ys) : 0;
}

export function measureSupineContact(bones, mattressY) {
  const headBase = bones.head ? (bones.head.y - 0.095) : mattressY;
  const spineBase = bones.spine1 ? (bones.spine1.y - SUPINE_BACK_OFFSET) : mattressY;
  const hipsBase = bones.hips ? (bones.hips.y - SUPINE_BACK_OFFSET) : mattressY;
  const lHeel = bones.leftFoot ? (bones.leftFoot.y - 0.055) : mattressY;
  const rHeel = bones.rightFoot ? (bones.rightFoot.y - 0.055) : mattressY;
  const torsoMinY = Math.min(headBase, spineBase, hipsBase);
  const minY = Math.min(torsoMinY, lHeel, rHeel);
  return {
    minY,
    torsoMinY,
    headLiftM: +(headBase - mattressY).toFixed(3),
    spineLiftM: +(spineBase - mattressY).toFixed(3),
    hipsLiftM: +(hipsBase - mattressY).toFixed(3),
    leftHeelLiftM: +(lHeel - mattressY).toFixed(3),
    rightHeelLiftM: +(rHeel - mattressY).toFixed(3),
    maxHeelLiftM: +(Math.max(lHeel, rHeel) - mattressY).toFixed(3)
  };
}

export function samplePropTopYAtXZ(THREE, hostProp, wx, wz, fallbackY) {
  if (!hostProp || !hostProp.object) return fallbackY;
  hostProp.object.updateMatrixWorld(true);
  const rc = new THREE.Raycaster(
    new THREE.Vector3(wx, fallbackY + 0.55, wz),
    new THREE.Vector3(0, -1, 0),
    0.01,
    1.15
  );
  const hits = rc.intersectObject(hostProp.object, true);
  for (const h of hits) {
    if (h.point.y >= fallbackY - 0.22 && h.point.y <= fallbackY + 0.14) return h.point.y;
  }
  return fallbackY;
}

export function recessCoveredBodyVertices(rig, outfit) {
  if (!outfit || !outfit.Chest || !LONG_SLEEVE_CHEST.has(outfit.Chest)) return;
  const pushIn = (pos, norm, i, d) =>
    pos.setXYZ(i, pos.getX(i) - norm.getX(i) * d, pos.getY(i) - norm.getY(i) * d, pos.getZ(i) - norm.getZ(i) * d);
  rig.traverse(n => {
    if (!n.isSkinnedMesh || n.userData?.isGarment || !n.geometry || !n.skeleton) return;
    const matName = String((Array.isArray(n.material) ? n.material[0]?.name : n.material?.name) || '').toLowerCase();
    const isTop = matName.includes('top');
    if (!isTop && !matName.includes('skin')) return;

    const geo = n.geometry.clone();
    const { position: pos, normal: norm, skinIndex: sIdx, skinWeight: sWgt } = geo.attributes;
    if (!pos || !norm || !sIdx || !sWgt) return;
    const torsoIdx = new Set(), sleeveIdx = new Set(), wristIdx = new Set(), handIdx = new Set();
    (n.skeleton.bones || []).forEach((b, bi) => {
      const bn = b?.name || '';
      if (TORSO_COVERED_BONES.has(bn)) torsoIdx.add(bi);
      if (SLEEVE_COVERED_BONES.has(bn)) sleeveIdx.add(bi);
      if (bn.includes('ForeArmTwist')) wristIdx.add(bi);
      if (bn.includes('Hand')) handIdx.add(bi);
    });
    const wOf = (i, set) => {
      let s = 0;
      if (set.has(sIdx.getX(i))) s += sWgt.getX(i);
      if (set.has(sIdx.getY(i))) s += sWgt.getY(i);
      if (set.has(sIdx.getZ(i))) s += sWgt.getZ(i);
      if (set.has(sIdx.getW(i))) s += sWgt.getW(i);
      return s;
    };
    if (isTop) {
      // On female UMA rigs, keep ONLY the skin-tinted distal wrist bridge inside the cuff so hands stay seamless
      const idxAttr = geo.getIndex();
      if (!idxAttr || !wristIdx.size) { n.visible = false; return; }
      const keepV = new Uint8Array(pos.count);
      for (let i = 0; i < pos.count; i++) {
        const wW = wOf(i, wristIdx), wH = wOf(i, handIdx);
        if (wW + wH >= 0.35) { keepV[i] = 1; if (wH < 0.05 && wW < 0.85) pushIn(pos, norm, i, 0.005); }
      }
      const arr = idxAttr.array, out = [];
      for (let t = 0; t < arr.length; t += 3) {
        if (keepV[arr[t]] && keepV[arr[t + 1]] && keepV[arr[t + 2]]) out.push(arr[t], arr[t + 1], arr[t + 2]);
      }
      if (!out.length) { n.visible = false; return; }
      geo.clearGroups(); geo.setIndex(out); pos.needsUpdate = true; n.geometry = geo;
      return;
    }
    for (let i = 0; i < pos.count; i++) {
      if (wOf(i, wristIdx) + wOf(i, handIdx) >= 0.15) continue;
      const wSleeve = wOf(i, sleeveIdx), wTorso = wOf(i, torsoIdx);
      const d = wSleeve >= 0.25 ? 0.018 * Math.min(1, wSleeve) : (wTorso >= 0.35 ? 0.012 * Math.min(1, wTorso) : 0);
      if (d > 0) pushIn(pos, norm, i, d);
    }
    pos.needsUpdate = true; n.geometry = geo;
  });
}

function rotateBoneAroundWorldAxis(THREE, rig, boneName, axisW, rad) {
  const bone = findBone(rig, boneName);
  if (!bone || !bone.parent) return;
  rig.updateMatrixWorld(true);
  const qDelta = new THREE.Quaternion().setFromAxisAngle(axisW.clone().normalize(), rad);
  const curW = bone.getWorldQuaternion(new THREE.Quaternion());
  const parentW = bone.parent.getWorldQuaternion(new THREE.Quaternion());
  bone.quaternion.copy(parentW.invert().multiply(qDelta.multiply(curW)));
  rig.updateMatrixWorld(true);
}

export function poseFlatSupineArmsAndAnkles(THREE, rig, yaw, isExam = false) {
  const fwd = new THREE.Vector3(Math.sin(yaw), 0, Math.cos(yaw));
  const right = new THREE.Vector3(-Math.cos(yaw), 0, Math.sin(yaw));
  const down = new THREE.Vector3(0, -1, 0);

  // Relax clavicles smoothly; residential: asymmetric sleep (near LeftHand flat beside hip on pink duvet, far RightHand palm-down on lower abdomen); exam_bed: near LeftHand outward ON blue mattress!
  aimBoneSegmentWorld(THREE, rig, 'LeftShoulder', 'LeftArm', right.clone().multiplyScalar(-0.82).addScaledVector(down, 0.42).addScaledVector(fwd, -0.20));
  aimBoneSegmentWorld(THREE, rig, 'RightShoulder', 'RightArm', right.clone().multiplyScalar(0.82).addScaledVector(down, 0.42).addScaledVector(fwd, -0.22));
  aimBoneSegmentWorld(THREE, rig, 'LeftArm', 'LeftForeArm', down.clone().multiplyScalar(0.90).addScaledVector(right, isExam ? -0.38 : -0.36).addScaledVector(fwd, 0.04));
  aimBoneSegmentWorld(THREE, rig, 'LeftForeArm', 'LeftHand', down.clone().multiplyScalar(isExam ? 0.94 : 0.95).addScaledVector(right, isExam ? -0.22 : -0.16).addScaledVector(fwd, isExam ? 0.02 : 0.01));
  aimBoneSegmentWorld(THREE, rig, 'RightArm', 'RightForeArm', down.clone().multiplyScalar(isExam ? 0.90 : 0.90).addScaledVector(right, isExam ? 0.36 : 0.26).addScaledVector(fwd, isExam ? 0.04 : 0.06));
  aimBoneSegmentWorld(THREE, rig, 'RightForeArm', 'RightHand', down.clone().multiplyScalar(isExam ? 0.92 : 0.88).addScaledVector(right, isExam ? 0.16 : -0.28).addScaledVector(fwd, isExam ? 0.04 : 0.08));
  // Goldilocks supine flexion (on exam_bed, add gentle +2.2 cm upper-back lift so entire face/jaw/neck stays 100% clear above slim 6.4 cm clinical pillow!)
  const neck = findBone(rig, 'Neck'), head = findBone(rig, 'Head');
  if (neck) neck.quaternion.identity(); if (head) head.quaternion.identity();
  rotateBoneAroundWorldAxis(THREE, rig, 'Spine1', right, isExam ? -0.115 : -0.035);
  rotateBoneAroundWorldAxis(THREE, rig, 'Neck', right, isExam ? -0.065 : -0.075);
  rotateBoneAroundWorldAxis(THREE, rig, 'Head', right, isExam ? -0.055 : -0.095);
  rotateBoneAroundWorldAxis(THREE, rig, 'LeftUpLeg', down, isExam ? -0.10 : -0.18);
  aimBoneSegmentWorld(THREE, rig, 'RightUpLeg', 'RightLeg', down.clone().multiplyScalar(isExam ? 1.0 : 0.94).addScaledVector(fwd, isExam ? 0.11 : 0.24).addScaledVector(right, isExam ? 0.12 : 0.24));
  aimBoneSegmentWorld(THREE, rig, 'RightLeg', 'RightFoot', down.clone().multiplyScalar(isExam ? 1.0 : 0.97).addScaledVector(fwd, isExam ? -0.10 : -0.16).addScaledVector(right, isExam ? 0.05 : 0.04));
  rotateBoneAroundWorldAxis(THREE, rig, 'RightUpLeg', down, isExam ? 0.26 : 0.30);
  aimBoneSegmentWorld(THREE, rig, 'LeftFoot', 'LeftToeBase', down.clone().multiplyScalar(isExam ? 0.84 : 0.80).addScaledVector(fwd, isExam ? 0.44 : 0.36).addScaledVector(right, isExam ? -0.22 : -0.48));
  aimBoneSegmentWorld(THREE, rig, 'RightFoot', 'RightToeBase', down.clone().multiplyScalar(isExam ? 0.86 : 0.80).addScaledVector(fwd, isExam ? 0.30 : 0.24).addScaledVector(right, isExam ? 0.48 : 0.55));
}

export function settleSupineLegsToBedding(THREE, rig, hostProp, mattressY) {
  for (const [upName, footName] of [['LeftUpLeg', 'LeftFoot'], ['RightUpLeg', 'RightFoot']]) {
    const upBone = findBone(rig, upName), footBone = findBone(rig, footName);
    if (!upBone || !footBone) continue;
    rig.updateMatrixWorld(true);
    const pUp = upBone.getWorldPosition(new THREE.Vector3()), pFoot = footBone.getWorldPosition(new THREE.Vector3());
    const localBedY = samplePropTopYAtXZ(THREE, hostProp, pFoot.x, pFoot.z, mattressY);
    const drop = (pFoot.y - 0.055) - Math.max(mattressY - 0.12, localBedY - 0.014);
    if (drop > 0.003) { const wantDir = pFoot.clone().sub(pUp); wantDir.y -= Math.min(0.14, drop); aimBoneSegmentWorld(THREE, rig, upName, footName, wantDir); }
  }
  const isEx = hostProp?.propKey === 'exam_bed', bHips = findBone(rig, 'Hips');
  const hipsY = bHips ? bHips.getWorldPosition(new THREE.Vector3()).y : mattressY + 0.10;
  const armGuards = isEx
    ? [['LeftArm', 'LeftForeArm', 0.048, 0], ['LeftForeArm', 'LeftHand', 0.028, 0], ['RightArm', 'RightForeArm', 0.048, 0], ['RightForeArm', 'RightHand', 0.028, 0]]
    : [['LeftArm', 'LeftForeArm', 0.052, 0], ['LeftForeArm', 'LeftHand', 0.028, 0], ['RightArm', 'RightForeArm', 0.052, 0], ['RightForeArm', 'RightHand', 0.028, hipsY + 0.084]];
  for (const [bA, bB, pad, floorMinY] of armGuards) {
    const ba = findBone(rig, bA), bb = findBone(rig, bB); if (!ba || !bb) continue;
    rig.updateMatrixWorld(true);
    const pA = ba.getWorldPosition(new THREE.Vector3()), pB = bb.getWorldPosition(new THREE.Vector3());
    const dY = Math.max(samplePropTopYAtXZ(THREE, hostProp, pB.x, pB.z, mattressY), samplePropTopYAtXZ(THREE, hostProp, (pA.x + pB.x) * 0.5, (pA.z + pB.z) * 0.5, mattressY));
    const wantY = Math.max(dY + pad, floorMinY);
    if (pB.y < wantY) { const w = pB.clone().sub(pA); w.y += Math.min(0.15, (wantY - pB.y) * 1.08); aimBoneSegmentWorld(THREE, rig, bA, bB, w); }
  }
}

export function createSupineContactShadows(THREE, bones, mattressY, root, hostProp) {
  if (typeof document === 'undefined' || !bones) return null;
  const c = document.createElement('canvas');
  c.width = 128; c.height = 128;
  const ctx = c.getContext('2d');
  const g = ctx.createRadialGradient(64, 64, 6, 64, 64, 60);
  g.addColorStop(0, 'rgba(8, 13, 24, 0.52)');
  g.addColorStop(0.55, 'rgba(8, 13, 24, 0.24)');
  g.addColorStop(1, 'rgba(8, 13, 24, 0.0)');
  ctx.fillStyle = g;
  ctx.fillRect(0, 0, 128, 128);

  const tex = new THREE.CanvasTexture(c);
  const mat = new THREE.MeshBasicMaterial({
    map: tex, transparent: true, depthWrite: false,
    polygonOffset: true, polygonOffsetFactor: -1, polygonOffsetUnits: -1
  });
  const grp = new THREE.Group();
  grp.name = 'supine-contact-shadows';

  root.updateMatrixWorld(true);
  const invWorld = new THREE.Matrix4().copy(root.matrixWorld).invert();
  const addBlob = (wx, wz, sx, sz) => {
    const bedY = samplePropTopYAtXZ(THREE, hostProp, wx, wz, mattressY);
    const lp = new THREE.Vector3(wx, bedY + 0.004, wz).applyMatrix4(invWorld);
    const m = new THREE.Mesh(new THREE.PlaneGeometry(sx, sz), mat);
    m.rotation.x = -Math.PI * 0.5;
    m.position.copy(lp);
    m.renderOrder = 3;
    grp.add(m);
  };

  if (bones.leftFoot) addBlob(bones.leftFoot.x, bones.leftFoot.z, 0.22, 0.28);
  if (bones.rightFoot) addBlob(bones.rightFoot.x, bones.rightFoot.z, 0.22, 0.28);
  if (bones.leftLeg && bones.leftFoot) {
    addBlob((bones.leftLeg.x + bones.leftFoot.x) * 0.5, (bones.leftLeg.z + bones.leftFoot.z) * 0.5, 0.24, 0.42);
  }
  if (bones.rightLeg && bones.rightFoot) {
    addBlob((bones.rightLeg.x + bones.rightFoot.x) * 0.5, (bones.rightLeg.z + bones.rightFoot.z) * 0.5, 0.24, 0.42);
  }
  if (bones.hips) addBlob(bones.hips.x, bones.hips.z, 0.52, 0.58);
  if (bones.head) addBlob(bones.head.x, bones.head.z, 0.30, 0.34);

  return { group: grp, dispose() { tex.dispose(); mat.dispose(); } };
}

export function buildBedsideIvDripConnection(THREE, ivProp, bones) {
  const originLocal = ivProp?.tpl?.surfaces?.ivDripOrigin;
  if (!originLocal || !ivProp.object || !bones) return null;
  ivProp.object.updateMatrixWorld(true);
  const pStart = new THREE.Vector3(originLocal.x, originLocal.y, originLocal.z).applyMatrix4(ivProp.object.matrixWorld);

  const pickArm = (fore, hand) => {
    if (!fore || !hand) return null;
    return fore.clone().lerp(hand, 0.62);
  };
  const lArm = pickArm(bones.leftForeArm, bones.leftHand);
  const rArm = pickArm(bones.rightForeArm, bones.rightHand);
  if (!lArm && !rArm) return null;
  const target = (lArm && rArm)
    ? (lArm.distanceTo(pStart) <= rArm.distanceTo(pStart) ? lArm : rArm)
    : (lArm || rArm);

  const pEnd = target.clone().add(new THREE.Vector3(0, 0.022, 0));
  // Single seamless continuous IV line starting INSIDE saline bag port -> vertical drip chamber -> smooth sweep to forearm (gapM === 0.000!)
  const pDrop = new THREE.Vector3(pStart.x, pStart.y - 0.105, pStart.z);
  const mid1 = new THREE.Vector3(pStart.x * 0.88 + pEnd.x * 0.12, pStart.y - 0.34, pStart.z * 0.88 + pEnd.z * 0.12);
  const mid2 = new THREE.Vector3(pStart.x * 0.42 + pEnd.x * 0.58, Math.min(pStart.y - 0.52, pEnd.y + 0.04), pStart.z * 0.42 + pEnd.z * 0.58);
  const mid3 = new THREE.Vector3(pStart.x * 0.14 + pEnd.x * 0.86, pEnd.y + 0.035, pStart.z * 0.14 + pEnd.z * 0.86);
  const grp = new THREE.Group(); grp.name = 'active-bedside-iv-drip';
  const curve = new THREE.CatmullRomCurve3([pStart, pDrop, mid1, mid2, mid3, pEnd]);
  const tubeMat = new THREE.MeshStandardMaterial({ color: 0xe0f2fe, transparent: true, opacity: 0.88, roughness: 0.24, metalness: 0.05 });
  const tube = new THREE.Mesh(new THREE.TubeGeometry(curve, 36, 0.0044, 8, false), tubeMat);
  tube.castShadow = false; grp.add(tube);
  // Translucent drip chamber collar mounted coaxially around the vertical port drop (zero seam gap!)
  const chMat = new THREE.MeshStandardMaterial({ color: 0xf0f9ff, transparent: true, opacity: 0.72, roughness: 0.18, metalness: 0.08 });
  const chamber = new THREE.Mesh(new THREE.CylinderGeometry(0.010, 0.0085, 0.052, 10), chMat);
  chamber.position.set(pStart.x, pStart.y - 0.046, pStart.z); grp.add(chamber);

  // Small green IV cannula hub + crisp white medical tape dressing on patient's bedside forearm
  const hubMat = new THREE.MeshStandardMaterial({ color: 0x16a34a, roughness: 0.38 });
  const tapeMat = new THREE.MeshStandardMaterial({ color: 0xf8fafc, roughness: 0.82 });
  const hub = new THREE.Mesh(new THREE.CylinderGeometry(0.006, 0.006, 0.026, 8), hubMat);
  hub.position.copy(pEnd); hub.rotation.z = Math.PI * 0.5;
  const tape = new THREE.Mesh(new THREE.BoxGeometry(0.046, 0.008, 0.034), tapeMat);
  tape.position.copy(pEnd).add(new THREE.Vector3(0, 0.002, 0));
  grp.add(hub, tape);

  return {
    group: grp,
    dispose() { tube.geometry.dispose(); tubeMat.dispose(); chamber.geometry.dispose(); chMat.dispose(); hub.geometry.dispose(); hubMat.dispose(); tape.geometry.dispose(); tapeMat.dispose(); }
  };
}

export function solveTwoBoneArmIK(THREE, rig, armName, foreName, handName, fingerName, targetW, hintW, handFwdW) {
  const bArm = findBone(rig, armName);
  const bFore = findBone(rig, foreName);
  const bHand = findBone(rig, handName);
  if (!bArm || !bFore || !bHand) return;
  rig.updateMatrixWorld(true);
  const S = new THREE.Vector3(), E = new THREE.Vector3(), W = new THREE.Vector3();
  bArm.getWorldPosition(S);
  bFore.getWorldPosition(E);
  bHand.getWorldPosition(W);
  const L1 = Math.max(0.15, E.distanceTo(S));
  const L2 = Math.max(0.15, W.distanceTo(E));

  const toT = targetW.clone().sub(S);
  const rawD = toT.length();
  if (rawD < 1e-4) return;
  const d = Math.max(Math.abs(L1 - L2) + 0.04, Math.min((L1 + L2) * 0.97, rawD));
  const u = toT.normalize();
  const a = (L1 * L1 + d * d - L2 * L2) / (2 * d);
  const h = Math.sqrt(Math.max(0.0001, L1 * L1 - a * a));
  const pole = hintW.clone().addScaledVector(u, -hintW.dot(u));
  if (pole.lengthSq() < 1e-5) pole.set(0, -1, 0);
  pole.normalize();

  const elbowW = S.clone().addScaledVector(u, a).addScaledVector(pole, h);
  aimBoneSegmentWorld(THREE, rig, armName, foreName, elbowW.clone().sub(S));

  rig.updateMatrixWorld(true);
  bFore.getWorldPosition(E);
  aimBoneSegmentWorld(THREE, rig, foreName, handName, targetW.clone().sub(E));

  if (fingerName && handFwdW) {
    aimBoneSegmentWorld(THREE, rig, handName, fingerName, handFwdW);
  }
}

export function solveDeskHandsToKeyboard(THREE, rig, root, kbProp, anchor) {
  if (!kbProp?.object || !anchor) return;
  kbProp.object.updateMatrixWorld(true);
  const kbBox = new THREE.Box3().setFromObject(kbProp.object);
  const kbCenter = new THREE.Vector3();
  kbBox.getCenter(kbCenter);
  const topY = kbBox.max.y;

  const yaw = anchor.yaw;
  const fwd = new THREE.Vector3(Math.sin(yaw), 0, Math.cos(yaw));
  const right = new THREE.Vector3(-Math.cos(yaw), 0, Math.sin(yaw));
  const down = new THREE.Vector3(0, -1, 0);

  // Shift center -8.5 cm away from mouse (+right side) onto actual black keyboard center, then spread ASDF (-11.5 cm) vs JKL; (+9.5 cm) -> 21 cm across BOTH halves!
  const kbMid = kbCenter.clone().addScaledVector(right, -0.085);
  const tgtL = kbMid.clone().addScaledVector(right, -0.115).addScaledVector(fwd, -0.095); tgtL.y = topY + 0.032;
  const tgtR = kbMid.clone().addScaledVector(right, 0.095).addScaledVector(fwd, -0.072); tgtR.y = topY + 0.032;

  // If shoulders are slightly too far for bent-elbow reach, nudge seated torso smoothly toward desk
  const bLA = findBone(rig, 'LeftArm'), bLF = findBone(rig, 'LeftForeArm'), bLH = findBone(rig, 'LeftHand');
  const bRA = findBone(rig, 'RightArm');
  if (bLA && bLF && bLH && bRA) {
    rig.updateMatrixWorld(true);
    const pLA = new THREE.Vector3(), pLF = new THREE.Vector3(), pLH = new THREE.Vector3(), pRA = new THREE.Vector3();
    bLA.getWorldPosition(pLA); bLF.getWorldPosition(pLF); bLH.getWorldPosition(pLH); bRA.getWorldPosition(pRA);
    const comfortReach = (pLA.distanceTo(pLF) + pLF.distanceTo(pLH)) * 0.85;
    const needMax = Math.max(pLA.distanceTo(tgtL), pRA.distanceTo(tgtR));
    if (needMax > comfortReach) {
      const nudge = Math.min(0.12, needMax - comfortReach + 0.02);
      root.position.x += fwd.x * nudge;
      root.position.z += fwd.z * nudge;
      root.updateMatrixWorld(true);
    }
  }

  const handSlope = fwd.clone().multiplyScalar(0.88).addScaledVector(down, 0.42);
  const hintL = down.clone().multiplyScalar(0.80).addScaledVector(right, -0.52).addScaledVector(fwd, -0.22);
  const hintR = down.clone().multiplyScalar(0.80).addScaledVector(right, 0.52).addScaledVector(fwd, -0.22);
  solveTwoBoneArmIK(THREE, rig, 'LeftArm', 'LeftForeArm', 'LeftHand', 'LeftHandFinger03_01', tgtL, hintL, handSlope);
  solveTwoBoneArmIK(THREE, rig, 'RightArm', 'RightForeArm', 'RightHand', 'RightHandFinger03_01', tgtR, hintR, handSlope);
}
export function solveCustomerCardTapToPos(THREE, rig, posProp, anchor) {
  if (!posProp?.object || !anchor) return;
  posProp.object.updateMatrixWorld(true);
  const sf = posProp.tpl?.surfaces?.screenFace;
  const yaw = anchor.yaw;
  const fwd = new THREE.Vector3(Math.sin(yaw), 0, Math.cos(yaw));
  const right = new THREE.Vector3(-Math.cos(yaw), 0, Math.sin(yaw));
  const down = new THREE.Vector3(0, -1, 0);
  // Natural retail tap lean + wrist aligned so sleek contactless phone/card bridges fingertips into 2 mm kissing contact on cyan NFC icon!
  rotateBoneAroundWorldAxis(THREE, rig, 'Spine', right, -0.11);
  rotateBoneAroundWorldAxis(THREE, rig, 'Spine1', right, -0.04);
  const ny = sf?.ny || 0.60, nz = sf?.nz || 0.80, nfcU = sf ? -0.18 * sf.h * 0.90 : 0;
  const tapFace = sf ? new THREE.Vector3(sf.cx + 0.06 * sf.w * 0.94, sf.cy + nfcU * nz + ny * 0.012, sf.frontZ - nfcU * ny + nz * 0.012).applyMatrix4(posProp.object.matrixWorld)
    : new THREE.Box3().setFromObject(posProp.object).getCenter(new THREE.Vector3()).addScaledVector(fwd, -0.08);
  const tapNormal = sf ? new THREE.Vector3(0, ny, nz).transformDirection(posProp.object.matrixWorld).normalize()
    : fwd.clone().multiplyScalar(-0.80).add(new THREE.Vector3(0, 0.60, 0)).normalize();
  const scrUp = sf ? new THREE.Vector3(0, nz, -ny).transformDirection(posProp.object.matrixWorld).normalize()
    : new THREE.Vector3(0, 1, 0).addScaledVector(tapNormal, -tapNormal.y).normalize();
  const tapWrist = tapFace.clone().addScaledVector(tapNormal, 0.064).addScaledVector(scrUp, -0.052).addScaledVector(right, 0.008);
  const hintR = down.clone().multiplyScalar(0.84).addScaledVector(right, 0.42).addScaledVector(fwd, -0.22);
  solveTwoBoneArmIK(THREE, rig, 'RightArm', 'RightForeArm', 'RightHand', 'RightHandFinger04_01', tapWrist, hintR, tapFace.clone().sub(tapWrist).normalize());
  const neck = findBone(rig, 'Neck'); if (neck) { neck.quaternion.identity(); neck.rotateX(-0.18); }
}

export function poseContextualArms(THREE, rig, posture, yaw) {
  const fwd = new THREE.Vector3(Math.sin(yaw), 0, Math.cos(yaw));
  const right = new THREE.Vector3(-Math.cos(yaw), 0, Math.sin(yaw));
  const down = new THREE.Vector3(0, -1, 0);
  const up = new THREE.Vector3(0, 1, 0);

  if (posture === 'seated_eat') {
    // Elevate fork wrist ~20 deg cleanly above plate so full shiny steel shaft + tines visibly bridge hand to food!
    aimBoneSegmentWorld(THREE, rig, 'RightArm', 'RightForeArm', fwd.clone().multiplyScalar(0.84).addScaledVector(down, 0.44).addScaledVector(right, 0.14));
    aimBoneSegmentWorld(THREE, rig, 'RightForeArm', 'RightHand', fwd.clone().multiplyScalar(0.84).addScaledVector(up, 0.22).addScaledVector(right, -0.24));
    aimBoneSegmentWorld(THREE, rig, 'LeftArm', 'LeftForeArm', fwd.clone().multiplyScalar(0.82).addScaledVector(down, 0.40).addScaledVector(right, -0.34));
    aimBoneSegmentWorld(THREE, rig, 'LeftForeArm', 'LeftHand', fwd.clone().multiplyScalar(0.88).addScaledVector(down, 0.28).addScaledVector(right, -0.04));
  } else if (posture === 'seated') {
    // Waiting patient: lift both forearms/wrists ~6 cm cleanly onto top of thighs (zero sinking into trousers)
    aimBoneSegmentWorld(THREE, rig, 'LeftArm', 'LeftForeArm', down.clone().multiplyScalar(0.84).addScaledVector(fwd, 0.50).addScaledVector(right, -0.14));
    aimBoneSegmentWorld(THREE, rig, 'LeftForeArm', 'LeftHand', fwd.clone().multiplyScalar(0.88).addScaledVector(down, 0.24).addScaledVector(right, 0.34));
    aimBoneSegmentWorld(THREE, rig, 'RightArm', 'RightForeArm', down.clone().multiplyScalar(0.84).addScaledVector(fwd, 0.50).addScaledVector(right, 0.14));
    aimBoneSegmentWorld(THREE, rig, 'RightForeArm', 'RightHand', fwd.clone().multiplyScalar(0.88).addScaledVector(down, 0.24).addScaledVector(right, -0.34));
  } else if (posture === 'seated_desk') {
    // Clear wrist & fingertip alignment directly over keyboard keys (left) and mouse (right)
    aimBoneSegmentWorld(THREE, rig, 'LeftArm', 'LeftForeArm', fwd.clone().multiplyScalar(0.60).addScaledVector(down, 0.78).addScaledVector(right, -0.06));
    aimBoneSegmentWorld(THREE, rig, 'LeftForeArm', 'LeftHand', fwd.clone().multiplyScalar(0.94).addScaledVector(down, 0.28).addScaledVector(right, 0.20));
    aimBoneSegmentWorld(THREE, rig, 'RightArm', 'RightForeArm', fwd.clone().multiplyScalar(0.60).addScaledVector(down, 0.78).addScaledVector(right, 0.12));
    aimBoneSegmentWorld(THREE, rig, 'RightForeArm', 'RightHand', fwd.clone().multiplyScalar(0.95).addScaledVector(down, 0.28).addScaledVector(right, -0.06));
  } else if (posture === 'seated_tv') {
    // Deep plush sofa lounge: matched vertical leg drops + exact -30.7 deg UMA flat-sole ankle pitch so BOTH sneakers sit dead-flat on tiled floor!
    aimBoneSegmentWorld(THREE, rig, 'LeftUpLeg', 'LeftLeg', fwd.clone().multiplyScalar(0.995).addScaledVector(down, 0.100));
    aimBoneSegmentWorld(THREE, rig, 'RightUpLeg', 'RightLeg', fwd.clone().multiplyScalar(0.998).addScaledVector(down, 0.064));
    aimBoneSegmentWorld(THREE, rig, 'LeftLeg', 'LeftFoot', down.clone().multiplyScalar(0.946).addScaledVector(fwd, 0.324));
    aimBoneSegmentWorld(THREE, rig, 'RightLeg', 'RightFoot', down.clone().multiplyScalar(0.979).addScaledVector(fwd, 0.204));
    aimBoneSegmentWorld(THREE, rig, 'LeftFoot', 'LeftToeBase', fwd.clone().multiplyScalar(0.848).addScaledVector(down, 0.511).addScaledVector(right, -0.138));
    aimBoneSegmentWorld(THREE, rig, 'RightFoot', 'RightToeBase', fwd.clone().multiplyScalar(0.848).addScaledVector(down, 0.511).addScaledVector(right, 0.138));
    aimBoneSegmentWorld(THREE, rig, 'LowerBack', 'Spine', up.clone().multiplyScalar(0.76).addScaledVector(fwd, -0.65));
    aimBoneSegmentWorld(THREE, rig, 'Spine', 'Spine1', up.clone().multiplyScalar(0.72).addScaledVector(fwd, -0.69));
    aimBoneSegmentWorld(THREE, rig, 'Spine1', 'Spine2', up.clone().multiplyScalar(0.77).addScaledVector(fwd, -0.64));
    const neck = findBone(rig, 'Neck'), head = findBone(rig, 'Head');
    if (neck) neck.quaternion.identity(); if (head) head.quaternion.identity();
    aimBoneSegmentWorld(THREE, rig, 'LeftArm', 'LeftForeArm', down.clone().multiplyScalar(0.82).addScaledVector(fwd, 0.56).addScaledVector(right, -0.14));
    aimBoneSegmentWorld(THREE, rig, 'LeftForeArm', 'LeftHand', fwd.clone().multiplyScalar(0.84).addScaledVector(down, 0.44).addScaledVector(right, 0.34));
    aimBoneSegmentWorld(THREE, rig, 'RightArm', 'RightForeArm', down.clone().multiplyScalar(0.76).addScaledVector(fwd, 0.64).addScaledVector(right, 0.12));
    aimBoneSegmentWorld(THREE, rig, 'RightForeArm', 'RightHand', fwd.clone().multiplyScalar(0.96).addScaledVector(up, 0.04).addScaledVector(right, -0.12));
  } else if (posture === 'standing_reception') {
    const neck = findBone(rig, 'Neck'), head = findBone(rig, 'Head');
    if (neck) neck.quaternion.identity(); if (head) head.quaternion.identity();
    aimBoneSegmentWorld(THREE, rig, 'LeftArm', 'LeftForeArm', down.clone().multiplyScalar(0.78).addScaledVector(fwd, 0.56).addScaledVector(right, -0.14));
    aimBoneSegmentWorld(THREE, rig, 'LeftForeArm', 'LeftHand', fwd.clone().multiplyScalar(0.88).addScaledVector(up, 0.22).addScaledVector(right, 0.34));
    aimBoneSegmentWorld(THREE, rig, 'RightArm', 'RightForeArm', down.clone().multiplyScalar(0.82).addScaledVector(fwd, 0.48).addScaledVector(right, 0.18));
    aimBoneSegmentWorld(THREE, rig, 'RightForeArm', 'RightHand', fwd.clone().multiplyScalar(0.90).addScaledVector(up, 0.22).addScaledVector(right, 0.06));
  } else if (posture === 'standing_checkout') {
    const neck = findBone(rig, 'Neck'), head = findBone(rig, 'Head');
    if (neck) neck.quaternion.identity(); if (head) head.quaternion.identity();
  } else if (posture === 'standing_clerk') {
    aimBoneSegmentWorld(THREE, rig, 'Spine', 'Spine2', up.clone().multiplyScalar(0.985).addScaledVector(fwd, 0.175));
    const neck = findBone(rig, 'Neck'), head = findBone(rig, 'Head');
    if (neck) { neck.quaternion.identity(); neck.rotateX(-0.14); }
    if (head) head.quaternion.identity();
    aimBoneSegmentWorld(THREE, rig, 'RightArm', 'RightForeArm', down.clone().multiplyScalar(0.66).addScaledVector(fwd, 0.72).addScaledVector(right, 0.16));
    aimBoneSegmentWorld(THREE, rig, 'RightForeArm', 'RightHand', fwd.clone().multiplyScalar(0.92).addScaledVector(down, 0.26).addScaledVector(right, -0.26));
    aimBoneSegmentWorld(THREE, rig, 'LeftArm', 'LeftForeArm', down.clone().multiplyScalar(0.96).addScaledVector(right, -0.20).addScaledVector(fwd, 0.08));
    aimBoneSegmentWorld(THREE, rig, 'LeftForeArm', 'LeftHand', down.clone().multiplyScalar(0.96).addScaledVector(fwd, 0.20).addScaledVector(right, -0.04));
  } else if (posture === 'standing_browse') {
    // Pull browsing wrist & contrasting package ~7-9 cm clear in front of shelf edge for unmistakable hand/package silhouette!
    aimBoneSegmentWorld(THREE, rig, 'RightArm', 'RightForeArm', down.clone().multiplyScalar(0.92).addScaledVector(fwd, 0.28).addScaledVector(right, 0.08));
    aimBoneSegmentWorld(THREE, rig, 'RightForeArm', 'RightHand', fwd.clone().multiplyScalar(0.74).addScaledVector(up, 0.26).addScaledVector(right, -0.16));
  }
}
