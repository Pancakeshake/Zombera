/* combat-weapons.js - Loads real Zombera weapon GLBs, anchors 1H & 2H grips to real UMA
   palm centers (midpoint of index/pinky knuckles), dynamically renders drawn bowstring + nocked
   arrow locked to the draw hand, offsets shield cleanly in front of LeftForeArm, and samples
   the exact live weapon/shield tip matching activeClip for zero-drift verification. */
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import {
  collectLeftFingerBones, collectRightRifleFingerBones, applyShieldFistCurl,
  applySupportHandCradle, applyRifleFiringHandCurl, buildShieldInnerRig, updateShieldInnerRig,
  recessSleevedArmSkin, applyAssaultRifleCheekWeld, alignPoleRearWrist
} from './combat-shield-rig.js';

const WEAPON_FILE_MAP = {
  Katana:         { file: 'katana.glb',        len: 0.91, mode: '1H_R',      offHand: null },
  Sword1H:        { file: 'sword_1h.glb',      len: 0.79, mode: '1H_R',      offHand: null },
  SwordAndShield: { file: 'sword_1h.glb',      len: 0.79, mode: '1H_R',      offHand: 'shield.glb' },
  FireAxe2H:      { file: 'fire_axe.glb',      len: 0.77, mode: '2H_MELEE',  offHand: null },
  Sledgehammer2H: { file: 'sledgehammer.glb',  len: 0.79, mode: '2H_MELEE',  offHand: null },
  Polearm:        { file: 'polearm.glb',       len: 1.51, mode: '2H_POLE',   offHand: null },
  Bow:            { file: 'bow.glb',           len: 1.28, mode: 'BOW',       offHand: null },
  Pistol:         { file: 'pistol.glb',        len: 0.26, mode: 'PISTOL',    offHand: null },
  Rifle:          { file: 'rifle.glb',         len: 1.08, mode: '2H_RIFLE',  offHand: null },
  AssaultRifle:   { file: 'assault_rifle.glb', len: 0.92, mode: '2H_RIFLE',  offHand: null },
  Grenade:        { file: 'grenade.glb',       len: 0.13, mode: '1H_R',      offHand: null },
};

export function createWeaponBank(THREE, worldParent) {
  const loader = new GLTFLoader();
  const cache = new Map();
  let gripRight = { dir: new THREE.Vector3(-0.78, 0.60, -0.18).normalize(), offset: new THREE.Vector3(0.4, 5.6, 0.2) };
  let gripLeft = { dir: new THREE.Vector3(0.78, 0.60, -0.18).normalize(), offset: new THREE.Vector3(-0.4, 5.6, 0.2) };

  function setCalibratedGrips(catalog) {
    if (catalog?.handGripRight?.dir) {
      const d = catalog.handGripRight.dir;
      const o = catalog.handGripRight.offset || [0.4, 5.6, 0.2];
      gripRight.dir.set(d[0], d[1], d[2]).normalize();
      // Pull slightly back (~15%) into palm cradle so closed fingers wrap tightly around handle
      gripRight.offset.set(o[0] * 0.85, o[1] * 0.84, o[2] * 0.85);
    }
    if (catalog?.handGripLeft?.dir) {
      const d = catalog.handGripLeft.dir;
      const o = catalog.handGripLeft.offset || [-0.4, 5.6, 0.2];
      gripLeft.dir.set(d[0], d[1], d[2]).normalize();
      gripLeft.offset.set(o[0] * 0.85, o[1] * 0.84, o[2] * 0.85);
    }
  }

  function loadGlb(file) {
    if (cache.has(file)) return cache.get(file);
    const p = new Promise(resolve => {
      loader.load(`/api/combat-arena/assets/weapons/${encodeURIComponent(file)}?v=4`,
        gltf => resolve(gltf.scene), undefined, () => resolve(null));
    });
    cache.set(file, p);
    return p;
  }

  function findBone(root, name) {
    let hit = null;
    root.traverse(n => { if (!hit && n.name === name) hit = n; });
    return hit;
  }

  function getPalmWorld(handle, side, outVec) {
    const idx = side === 'Right' ? handle.rIdx : handle.lIdx;
    const pnk = side === 'Right' ? handle.rPnk : handle.lPnk;
    const mid2 = side === 'Right' ? handle.rMid2 : handle.lMid2;
    const hnd = side === 'Right' ? handle.rHand : handle.lHand;
    if (idx && pnk) {
      const a = new THREE.Vector3(), b = new THREE.Vector3();
      idx.getWorldPosition(a);
      pnk.getWorldPosition(b);
      outVec.copy(a).add(b).multiplyScalar(0.5);
      if (hnd) {
        const w = new THREE.Vector3();
        hnd.getWorldPosition(w);
        outVec.lerp(w, 0.22);
      }
      // Pull 40% toward curled middle-finger second joint so shafts sit dead-center INSIDE the closed fist!
      if (mid2) {
        const m = new THREE.Vector3();
        mid2.getWorldPosition(m);
        outVec.lerp(m, 0.40);
      }
      return outVec;
    }
    if (hnd) return hnd.getWorldPosition(outVec);
    return outVec.set(0, 1, 0);
  }

  function buildGripRotation(grip) {
    const q = new THREE.Quaternion();
    if (grip.dir.lengthSq() > 0.1) q.setFromUnitVectors(new THREE.Vector3(0, 1, 0), grip.dir.clone().normalize());
    return q;
  }

  function buildWorldBasisFromUp(axisY, hintFwd) {
    const y = axisY.clone().normalize();
    let z = hintFwd.clone().addScaledVector(y, -hintFwd.dot(y));
    if (z.lengthSq() < 1e-4) z.set(0, 0, 1).addScaledVector(y, -y.z);
    if (z.lengthSq() < 1e-4) z.set(1, 0, 0);
    z.normalize();
    const x = new THREE.Vector3().crossVectors(y, z).normalize();
    return new THREE.Quaternion().setFromRotationMatrix(new THREE.Matrix4().makeBasis(x, y, z));
  }

  function createDynamicBowExtras(parent) {
    const strMat = new THREE.MeshBasicMaterial({ color: 0xf1f5f9 });
    const shaftMat = new THREE.MeshStandardMaterial({ color: 0x7c4d26, roughness: 0.72 });
    const tipMat = new THREE.MeshStandardMaterial({ color: 0xcbd5e1, metalness: 0.9, roughness: 0.2 });
    const fletchMat = new THREE.MeshStandardMaterial({ color: 0xdc2626, roughness: 0.8 });

    const strTop = new THREE.Mesh(new THREE.CylinderGeometry(0.0045, 0.0045, 1.0, 6), strMat);
    const strBot = new THREE.Mesh(new THREE.CylinderGeometry(0.0045, 0.0045, 1.0, 6), strMat);

    const arrowGrp = new THREE.Group();
    const shaft = new THREE.Mesh(new THREE.CylinderGeometry(0.007, 0.007, 0.82, 8), shaftMat);
    shaft.position.y = 0.41;
    const head = new THREE.Mesh(new THREE.ConeGeometry(0.022, 0.09, 4), tipMat);
    head.position.y = 0.85;
    const fletch = new THREE.Mesh(new THREE.BoxGeometry(0.045, 0.08, 0.006), fletchMat);
    fletch.position.y = 0.06;
    arrowGrp.add(shaft, head, fletch);

    parent.add(strTop, strBot, arrowGrp);
    return { strTop, strBot, arrowGrp };
  }

  function alignSegmentMesh(mesh, pA, pB) {
    const d = pB.clone().sub(pA);
    const len = Math.max(0.02, d.length());
    mesh.position.copy(pA).addScaledVector(d, 0.5);
    mesh.scale.set(1, len, 1);
    mesh.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), d.normalize());
  }

  async function mountWeapon(rigRoot, weaponKind) {
    recessSleevedArmSkin(rigRoot);
    const spec = WEAPON_FILE_MAP[weaponKind];
    const rHand = findBone(rigRoot, 'RightHand');
    const lHand = findBone(rigRoot, 'LeftHand');
    const rFore = findBone(rigRoot, 'RightForeArm') || rHand;
    const lFore = findBone(rigRoot, 'LeftForeArm') || lHand;
    const rArm = findBone(rigRoot, 'RightArm');
    const lArm = findBone(rigRoot, 'LeftArm');
    const rIdx = findBone(rigRoot, 'RightHandFinger02_01');
    const rPnk = findBone(rigRoot, 'RightHandFinger05_01');
    const lIdx = findBone(rigRoot, 'LeftHandFinger02_01');
    const lPnk = findBone(rigRoot, 'LeftHandFinger05_01');
    const rMid1 = findBone(rigRoot, 'RightHandFinger03_01');
    const rMid2 = findBone(rigRoot, 'RightHandFinger03_02');
    const lMid2 = findBone(rigRoot, 'LeftHandFinger03_02');
    const rHip = findBone(rigRoot, 'RightUpLeg') || findBone(rigRoot, 'Hips');
    const rFoot = findBone(rigRoot, 'RightFoot');
    const rToe = findBone(rigRoot, 'RightToeBase') || rFoot;
    const leftFingers = spec?.offHand
      ? collectLeftFingerBones(THREE, findBone, rigRoot, 'shield')
      : (weaponKind === 'AssaultRifle' ? collectLeftFingerBones(THREE, findBone, rigRoot, 'cradle')
        : (weaponKind === 'Polearm' ? collectLeftFingerBones(THREE, findBone, rigRoot, 'polearm') : null));
    const rightFingers = weaponKind === 'Rifle'
      ? collectRightRifleFingerBones(THREE, findBone, rigRoot, 'rifle')
      : (weaponKind === 'Polearm' ? collectRightRifleFingerBones(THREE, findBone, rigRoot, 'polearm')
        : (weaponKind === 'Pistol' ? collectRightRifleFingerBones(THREE, findBone, rigRoot, 'pistol') : null));
    const handle = {
      weaponKind, spec, rHand, lHand, rFore, lFore, rArm, lArm, rIdx, rPnk, lIdx, lPnk, rMid1, rMid2, lMid2, rHip, rFoot, rToe, leftFingers, rightFingers,
      worldHolder: null, boneHolder: null, offWorldHolder: null, bowExtras: null,
      baseMarker: null, tipMarker: null, offBaseMarker: null, offTipMarker: null, shoveTipMarker: null,
      lengthM: spec?.len || 0.35
    };

    if (!spec) {
      if (rHand) {
        // Match export_combat_library.py unarmed/zombie trace grip & length 1:1 so live drift stays < 0.08m
        const unarmedLen = weaponKind === 'ZombieLunge' ? 0.40 : (weaponKind === 'ZombieClaw' ? 0.35 : 0.25);
        const holder = new THREE.Group();
        holder.position.copy(gripRight.offset);
        holder.quaternion.copy(buildGripRotation(gripRight));
        const wScale = new THREE.Vector3();
        rHand.getWorldScale(wScale);
        const invS = wScale.y > 1e-4 ? (1.0 / wScale.y) : 1.0;
        const bm = new THREE.Object3D(), tm = new THREE.Object3D();
        tm.position.set(0, unarmedLen * invS, 0);
        holder.add(bm, tm);
        rHand.add(holder);
        handle.boneHolder = holder;
        handle.baseMarker = bm;
        handle.tipMarker = tm;
        handle.lengthM = unarmedLen;
      }
      return handle;
    }

    const tpl = await loadGlb(spec.file);
    const model = tpl ? tpl.clone(true) : new THREE.Mesh(
      new THREE.BoxGeometry(0.05, spec.len, 0.04),
      new THREE.MeshStandardMaterial({ color: 0x94a3b8, metalness: 0.7, roughness: 0.3 })
    );
    model.traverse(n => {
      if (!n.isMesh) return;
      n.castShadow = true; n.receiveShadow = true; n.frustumCulled = false;
      // Without an IBL environment map, metalness >= 0.85 reflects black; tune metallic blades to gleaming brushed steel!
      const mats = Array.isArray(n.material) ? n.material : [n.material];
      for (const m of mats) {
        if (m && m.isMeshStandardMaterial && m.metalness > 0.55) {
          m.metalness = 0.34;
          m.roughness = Math.min(0.38, Math.max(0.22, m.roughness));
          if (m.color && (m.color.r + m.color.g + m.color.b) > 1.2) {
            m.color.setRGB(0.90, 0.94, 0.98); m.emissive.setRGB(0.16, 0.20, 0.26);
          } else if (m.color) {
            // Lift dark gunmetal firearm steel so AR/Rifle barrels silhouette crisply against the dark grid floor!
            m.color.setRGB(0.56, 0.62, 0.70); m.emissive.setRGB(0.10, 0.13, 0.17);
          }
        }
      }
    });

    if (spec.mode === '1H_R' && rHand) {
      const holder = new THREE.Group();
      holder.position.copy(gripRight.offset);
      holder.quaternion.copy(buildGripRotation(gripRight));
      const wScale = new THREE.Vector3();
      rHand.getWorldScale(wScale);
      const invS = wScale.y > 1e-4 ? (1.0 / wScale.y) : 1.0;
      model.scale.setScalar(invS);
      if (weaponKind === 'Katana') {
        // Align curved katana sori tip (-0.0117, 0.9116, -0.076) dead-center onto live tip marker (0, 0.91, 0) with 0mm grip shift!
        model.rotation.set(0.0832, 0, -0.0128);
      }
      holder.add(model);
      const bm = new THREE.Object3D(), tm = new THREE.Object3D(), sm = new THREE.Object3D();
      tm.position.set(0, spec.len * invS, 0);
      sm.position.set(0, 0.55 * invS, 0);
      holder.add(bm, tm, sm);
      rHand.add(holder);
      handle.boneHolder = holder; handle.baseMarker = bm; handle.tipMarker = tm; handle.shoveTipMarker = sm;
    } else if (worldParent) {
      const wh = new THREE.Group();
      wh.name = `WorldWeapon_${weaponKind}`;
      if (weaponKind === 'Rifle') { model.rotation.y = Math.PI * 0.5; model.position.x = 0.015; }
      else if (weaponKind === 'AssaultRifle') { model.position.set(0.012, 0.015, 0.016); }
      else if (weaponKind === 'Pistol') { model.rotation.y = Math.PI * 0.5; model.position.set(0, 0.005, 0.030); }
      wh.add(model);
      const bm = new THREE.Object3D(), tm = new THREE.Object3D();
      // Exact 3D physical steel muzzle crown offsets verified from weapon GLB tip vertices (0.0mm air gap to tracers!)
      if (weaponKind === 'AssaultRifle') tm.position.set(-0.002, 0.641, 0.098);
      else if (weaponKind === 'Rifle') tm.position.set(0.001, 0.713, 0.059);
      else if (weaponKind === 'Pistol') tm.position.set(0.000, 0.208, 0.090);
      else tm.position.set(0, spec.len, 0);
      wh.add(bm, tm);
      worldParent.add(wh);
      handle.worldHolder = wh; handle.baseMarker = bm; handle.tipMarker = tm;
      if (spec.mode === 'BOW') handle.bowExtras = createDynamicBowExtras(worldParent);
    }

    if (spec.offHand && worldParent) {
      const shTpl = await loadGlb(spec.offHand);
      if (shTpl) {
        // World-space shield holder anchored cleanly IN FRONT of LeftForeArm/LeftPalm so zero fingers poke through!
        const shHolder = new THREE.Group();
        shHolder.name = 'WorldShield';
        const shModel = shTpl.clone(true);
        shModel.traverse(n => { if (n.isMesh) { n.castShadow = true; n.receiveShadow = true; n.frustumCulled = false; } });
        shHolder.add(shModel);
        handle.offInnerRig = buildShieldInnerRig(THREE, shHolder);
        const obm = new THREE.Object3D(), otm = new THREE.Object3D();
        otm.position.set(0, 0, 0.42);
        shHolder.add(obm, otm);
        worldParent.add(shHolder);
        handle.offWorldHolder = shHolder;
        handle.offBaseMarker = obm;
        handle.offTipMarker = otm;
      }
    }
    return handle;
  }

  function updateLiveTransform(handle, fighterYawDeg) {
    if (!handle?.spec || !handle.rHand) return;
    if (handle._stretched && handle.worldHolder) {
      handle.worldHolder.scale.set(1, 1, 1);
      handle._stretched = false;
    }
    if (handle._boneHolderAligned && handle.boneHolder) {
      handle.boneHolder.position.copy(gripRight.offset);
      handle.boneHolder.quaternion.copy(buildGripRotation(gripRight));
      handle.boneHolder.updateMatrixWorld(true);
      handle._boneHolderAligned = false;
    }
    const rad = (fighterYawDeg || 0) * Math.PI / 180;
    const charFwd = new THREE.Vector3(Math.sin(rad), 0, Math.cos(rad));
    const worldUp = new THREE.Vector3(0, 1, 0);

    // Align AR eye-level shoulder cheek-weld & straighten polearm rear wrist BEFORE curling fingers and sampling palms!
    if (handle.weaponKind === 'AssaultRifle') {
      applyAssaultRifleCheekWeld(THREE, handle, fighterYawDeg);
    } else if (handle.weaponKind === 'Polearm') {
      alignPoleRearWrist(THREE, handle);
    }

    // Curl left fingers (shield fist / AR cradle / polearm lead hand) & right firing/polearm/pistol fingers BEFORE sampling palms!
    if ((handle.offWorldHolder || handle.weaponKind === 'Polearm') && handle.leftFingers) {
      applyShieldFistCurl(handle);
    } else if (handle.weaponKind === 'AssaultRifle' && handle.leftFingers) {
      applySupportHandCradle(handle);
    }
    if ((handle.weaponKind === 'Rifle' || handle.weaponKind === 'Polearm' || handle.weaponKind === 'Pistol') && handle.rightFingers) {
      applyRifleFiringHandCurl(handle);
    }

    const rPalm = getPalmWorld(handle, 'Right', new THREE.Vector3());
    const lPalm = getPalmWorld(handle, 'Left', new THREE.Vector3());
    const rForePos = new THREE.Vector3();
    const lForePos = new THREE.Vector3();
    if (handle.rFore) handle.rFore.getWorldPosition(rForePos);
    if (handle.lFore) handle.lFore.getWorldPosition(lForePos);

    // Update off-hand shield clearly forward of LeftForeArm/LeftHand/LeftPalm (zero wrist/finger clipping into inner plate!)
    // and dynamically anchor the vertical U-handle bar at lPalm + warm-brown leather forearm strap around lForeMid!
    if (handle.offWorldHolder && handle.lHand) {
      const lHandPos = new THREE.Vector3();
      handle.lHand.getWorldPosition(lHandPos);
      const shOut = charFwd.clone().normalize();
      const shBase = lForePos.clone().lerp(lPalm, 0.55);
      const fwdMax = Math.max(lForePos.dot(shOut), lHandPos.dot(shOut), lPalm.dot(shOut));
      const baseFwd = shBase.dot(shOut);
      // Place shield origin at fwdMax + 0.068m so inner plate (local z=-0.028) sits >= 4.0cm clear of wrist/knuckles!
      handle.offWorldHolder.position.copy(shBase).addScaledVector(shOut, (fwdMax + 0.068) - baseFwd);
      const qSh = new THREE.Quaternion().setFromUnitVectors(new THREE.Vector3(0, 0, 1), shOut);
      handle.offWorldHolder.quaternion.copy(qSh);
      handle.offWorldHolder.updateMatrixWorld(true);
      const lForeMid = lForePos.clone().lerp(lHandPos, 0.44);
      updateShieldInnerRig(handle.offWorldHolder, handle.offInnerRig, lPalm, lForeMid);
      handle.offWorldHolder.updateMatrixWorld(true);
    }

    if (!handle.worldHolder) {
      if (handle._boneHolderAligned && handle.boneHolder) {
        handle.boneHolder.position.copy(gripRight.offset); handle.boneHolder.quaternion.copy(buildGripRotation(gripRight));
        handle.boneHolder.scale.set(1, 1, 1); handle._boneHolderAligned = false;
      }
      return;
    }
    const mode = handle.spec.mode;
    const wh = handle.worldHolder;

    if (mode === '2H_RIFLE') {
      const dir = lPalm.distanceTo(rPalm) > 0.08
        ? lPalm.clone().sub(rPalm).normalize()
        : charFwd.clone();
      if (handle.weaponKind === 'AssaultRifle') {
        // Keep AR barrel dead-level (eyeY=1.573 vs sightY=1.570) anchored squarely at rPalm so pistol grip & handguard BOTH lock in!
        dir.y = 0.015;
        dir.normalize();
        wh.position.copy(rPalm);
      } else {
        wh.position.copy(rPalm).addScaledVector(dir, 0.018).add(new THREE.Vector3(0, 0.016, 0));
      }
      wh.quaternion.copy(buildWorldBasisFromUp(dir, worldUp));
    } else if (mode === '2H_POLE') {
      const dir = lPalm.distanceTo(rPalm) > 0.015
        ? lPalm.clone().sub(rPalm).normalize()
        : charFwd.clone().add(new THREE.Vector3(0, 0.25, 0)).normalize();
      // Consistent rear-hand (rPalm) -> lead-hand (lPalm) shaft vector matching export_combat_library.py 1:1
      wh.position.copy(rPalm);
      wh.quaternion.copy(buildWorldBasisFromUp(dir, worldUp));
    } else if (mode === '2H_MELEE') {
      let dir;
      if (rPalm.distanceTo(lPalm) > 0.015) {
        dir = rPalm.clone().sub(lPalm).normalize();
        wh.position.copy(lPalm);
      } else {
        const gripW = gripRight.dir.clone().applyQuaternion(handle.rHand.getWorldQuaternion(new THREE.Quaternion())).normalize();
        dir = gripW;
        wh.position.copy(handle.rHand.localToWorld(gripRight.offset.clone()));
      }
      wh.quaternion.copy(buildWorldBasisFromUp(dir, charFwd));
    } else if (mode === 'BOW') {
      const aimDir = lPalm.distanceTo(rPalm) > 0.08
        ? lPalm.clone().sub(rPalm).setY(0).normalize()
        : charFwd.clone();
      wh.position.copy(lPalm);
      const qBow = new THREE.Quaternion().setFromUnitVectors(new THREE.Vector3(0, 0, 1), aimDir);
      wh.quaternion.copy(qBow);
      if (handle.bowExtras) {
        // Compute world limb tips (in bow.glb local: upper=(0, +0.64, -0.24), lower=(0, -0.64, -0.24))
        const topTip = new THREE.Vector3(0, 0.64, -0.24).applyQuaternion(qBow).add(lPalm);
        const botTip = new THREE.Vector3(0, -0.64, -0.24).applyQuaternion(qBow).add(lPalm);
        // Seat arrow cleanly on the upper arrow shelf (+32mm ABOVE top curled bow-hand finger & +12mm outer shelf side!)
        const bowSide = new THREE.Vector3(-1, 0, 0).applyQuaternion(qBow);
        const nockPt = rPalm.clone().add(new THREE.Vector3(0, 0.022, 0)).addScaledVector(bowSide, 0.008);
        const shelfPt = lPalm.clone().add(new THREE.Vector3(0, 0.034, 0)).addScaledVector(bowSide, 0.012);
        alignSegmentMesh(handle.bowExtras.strTop, topTip, nockPt);
        alignSegmentMesh(handle.bowExtras.strBot, botTip, nockPt);
        const arrowDir = shelfPt.clone().sub(nockPt).normalize();
        handle.bowExtras.arrowGrp.position.copy(nockPt);
        handle.bowExtras.arrowGrp.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), arrowDir);
      }
    } else if (mode === 'PISTOL') {
      const aimDir = rPalm.distanceTo(rForePos) > 0.05
        ? rPalm.clone().sub(rForePos).normalize()
        : charFwd.clone();
      // Keep pistol barrel level & upright handle centered snugly inside closed rPalm!
      aimDir.y = Math.max(-0.04, Math.min(0.05, aimDir.y));
      aimDir.normalize();
      wh.position.copy(rPalm);
      wh.quaternion.copy(buildWorldBasisFromUp(aimDir, worldUp));
    }
    wh.updateMatrixWorld(true);
  }

  function disposeHandle(handle) {
    if (!handle || !worldParent) return;
    if (handle.worldHolder) worldParent.remove(handle.worldHolder);
    if (handle.offWorldHolder) worldParent.remove(handle.offWorldHolder);
    if (handle.bowExtras) {
      worldParent.remove(handle.bowExtras.strTop, handle.bowExtras.strBot, handle.bowExtras.arrowGrp);
    }
  }

  function sampleLiveWorldSegment(handle, activeClip) {
    if (!handle) return null;
    if ((activeClip === 'UAL_Kick' || activeClip === 'KI_Kick_R1') && (handle.rToe || handle.rFoot)) {
      const base = new THREE.Vector3(), tip = new THREE.Vector3();
      (handle.rHip || handle.rFoot).getWorldPosition(base);
      (handle.rToe || handle.rFoot).getWorldPosition(tip);
      return { base, tip };
    }
    const useShield = activeClip === 'KI_Shield_Bash_1' && handle.offBaseMarker && handle.offTipMarker;
    const useShove = (activeClip === 'UAL_Kick' || activeClip === 'KI_Kick_R1') && handle.shoveTipMarker;
    const bm = useShield ? handle.offBaseMarker : handle.baseMarker;
    const tm = useShield ? handle.offTipMarker : (useShove ? handle.shoveTipMarker : handle.tipMarker);
    if (!bm || !tm) return null;
    const base = new THREE.Vector3(), tip = new THREE.Vector3();
    bm.getWorldPosition(base);
    tm.getWorldPosition(tip);
    return { base, tip };
  }

  function alignWeaponToTraceSegment(handle, baseW, tipW, hintFwd, opts) {
    if (!handle || !baseW || !tipW) return false;
    const dir = tipW.clone().sub(baseW);
    const segLen = dir.length();
    if (segLen < 0.05) return false;
    dir.divideScalar(segLen);
    const targetQ = buildWorldBasisFromUp(dir, hintFwd || new THREE.Vector3(0, 1, 0));
    if (handle.worldHolder) {
      const tipY = handle.tipMarker ? (handle.tipMarker.position.y || handle.spec?.len || segLen) : segLen;
      const wh = handle.worldHolder;
      if (opts?.stretchToSpan) {
        // Anchor rear couched-lance buttstock behind the rider's palm/elbow & stretch shaft cleanly to exact tipW (0 daylight, 0 drift!)
        const rearM = Number.isFinite(opts.rearButtM) ? opts.rearButtM : 0.42;
        const buttW = baseW.clone().addScaledVector(dir, -rearM);
        const spanLen = tipW.distanceTo(buttW);
        wh.position.copy(buttW);
        wh.quaternion.copy(targetQ);
        wh.scale.set(1, Math.max(0.85, spanLen / Math.max(0.1, tipY)), 1);
        handle._stretched = true;
      } else {
        wh.scale.set(1, 1, 1);
        handle._stretched = false;
        const tipLocal = handle.tipMarker ? handle.tipMarker.position.clone() : new THREE.Vector3(0, tipY, 0);
        wh.position.copy(tipW).sub(tipLocal.applyQuaternion(targetQ));
        wh.quaternion.copy(targetQ);
      }
      wh.updateMatrixWorld(true);
      return true;
    }
    if (handle.boneHolder && handle.boneHolder.parent) {
      const bh = handle.boneHolder, parent = bh.parent;
      parent.updateMatrixWorld(true);
      const lenM = handle.spec?.len || handle.lengthM || segLen;
      let targetPosW = tipW.clone().addScaledVector(dir, -lenM), useQ = targetQ, yScale = 1.0;
      if (opts?.anchorAtBase) {
        const palmW = getPalmWorld(handle, 'Right', baseW.clone());
        const bDir = tipW.clone().sub(palmW), span = bDir.length();
        if (span > 0.05) {
          targetPosW = palmW;
          useQ = buildWorldBasisFromUp(bDir.divideScalar(span), hintFwd || new THREE.Vector3(0, 1, 0));
          if (opts?.stretchToSpan) yScale = Math.max(0.88, span / Math.max(0.2, lenM));
        }
      }
      bh.position.copy(parent.worldToLocal(targetPosW));
      bh.quaternion.copy(parent.getWorldQuaternion(new THREE.Quaternion()).invert().multiply(useQ));
      bh.scale.set(1, yScale, 1); bh.updateMatrixWorld(true);
      handle._boneHolderAligned = true;
      return true;
    }
    return false;
  }

  return { setCalibratedGrips, mountWeapon, updateLiveTransform, alignWeaponToTraceSegment, disposeHandle, sampleLiveWorldSegment };
}
