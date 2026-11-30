/* interior-npc-actors.js - Real rigged UMA Male/Female NPC interaction actor stage for
   Zombera Interior Lab. Loads uma_male_animated.glb / uma_female_animated.glb + fitted 3D
   UMA garments (with recessed covered skin vertices so zero skin pokes through sleeves),
   applies barefoot relaxed-ankle flat supine sleep with bedding contact shadows, seated
   shin-vs-cushion clearance, Sit_Eat / Sit_DeskWork / Browse_Shelf arm poses, and badges. */

import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { createUmaGarmentBank } from '/game-sim/unity-garments-3d.js';
import {
  PELVIS_SEAT_OFFSET, KNEE_FRONT_CLEARANCE, sampleKeyBones, measureMinFootY, measureSupineContact,
  samplePropTopYAtXZ, recessCoveredBodyVertices, poseFlatSupineArmsAndAnkles, settleSupineLegsToBedding,
  createSupineContactShadows, buildBedsideIvDripConnection, solveDeskHandsToKeyboard,
  solveCustomerCardTapToPos, solveTwoBoneArmIK, findBone, poseContextualArms
} from './interior-npc-poses.js';
import {
  createSupineBedPillow, attachDiningForkToHand, attachClipboardToHand, attachTvRemoteToHand,
  attachPaymentCardToHand, attachGroceryCanToHand, relaxSeatedHands, solveClerkRegisterTouch, solveDinerTableHands, tintClinicStaffScrubs
} from './interior-hand-props.js';
import { attachShopClerkApron } from './interior-lab-stage.js';
import { resolveNpcAppearance, attachNpcHairAndFacialDetail, attachGroundedShoeShadows, buildVitalsSpo2LeadConnection } from './interior-npc-appearance.js';
import { cullCoveredBodySkinTriangles } from './interior-garment-fit.js';

const OUTFIT_PRESETS = {
  shop_clerk:    { Chest: 'Button_Up_Shirt',      Legs: 'Suit_Pants',    Feet: 'Black_Canvas_Shoes' },
  clinic_staff:  { Chest: 'White_Shirt',          Legs: 'Suit_Pants',    Feet: 'Black_Dress_Shoes' },
  clinic_patient:{ Chest: 'Long_shirt',           Legs: 'Suit_Pants',    Feet: 'Black_Canvas_Shoes' },
  office_worker: { Chest: 'High_Collared_Jacket', Legs: 'Suit_Pants',    Feet: 'Black_Dress_Shoes' },
  casual_home:   { Chest: 'High_Collared_Jacket', Legs: 'Camo_Pants',    Feet: 'Black_Canvas_Shoes' },
  sleep_lounge:  { Chest: 'Long_shirt',           Legs: 'Gym_Shorts' },
  civilian_a:    { Chest: 'Denim_Jacket',         Legs: 'Camo_Pants',    Feet: 'Red_Joggers' },
  civilian_b:    { Chest: 'High_Collared_Jacket', Legs: 'Suit_Pants',    Feet: 'Black_Canvas_Shoes' },
  home_diner:    { Chest: 'Long_shirt',           Legs: 'Suit_Pants',    Feet: 'Black_Dress_Shoes' },
  clinic_visitor:{ Chest: 'Button_Up_Shirt',      Legs: 'Suit_Pants',    Feet: 'Black_Canvas_Shoes' }
};

const SKIN_TONES = [0xe8bea2, 0xd8a382, 0xbf8664, 0xf2ccb3];
const SUPINE_SETTLE_M = 0.020;

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));

function cloneSkinned(THREE, source) {
  const map = new Map();
  const clone = source.clone(true);
  const sNodes = [], dNodes = [];
  source.traverse(n => sNodes.push(n));
  clone.traverse(n => dNodes.push(n));
  for (let i = 0; i < sNodes.length; i++) map.set(sNodes[i], dNodes[i]);
  for (let i = 0; i < sNodes.length; i++) {
    if (!sNodes[i].isSkinnedMesh) continue;
    const sk = sNodes[i].skeleton;
    const bones = sk.bones.map(b => map.get(b) || b);
    const inv = sk.boneInverses.map(m => m.clone());
    dNodes[i].bind(new THREE.Skeleton(bones, inv), dNodes[i].bindMatrix);
  }
  return clone;
}

function tintBaseUma(THREE, clone, seed, isBarefoot, explicitSkinHex = null) {
  const skinCol = explicitSkinHex || SKIN_TONES[Math.abs(seed) % SKIN_TONES.length];
  clone.traverse(n => {
    if (!n.isMesh) return;
    n.castShadow = true;
    n.receiveShadow = true;
    n.frustumCulled = false;
    const makeMat = m => {
      const origName = String(m?.name || '');
      const nm = origName.toLowerCase();
      // For barefoot sleepers, match UMA_Shoes to skinCol so ankle polygon seam disappears seamlessly
      const col = (!isBarefoot && (nm.includes('shoe') || nm.includes('foot'))) ? 0x1e242c : skinCol;
      return new THREE.MeshStandardMaterial({
        name: origName,
        color: col,
        roughness: explicitSkinHex ? 0.80 : 0.74,
        metalness: 0.02,
        envMapIntensity: explicitSkinHex ? 0.24 : 0.60,
        polygonOffset: true,
        polygonOffsetFactor: 2,
        polygonOffsetUnits: 2
      });
    };
    n.material = Array.isArray(n.material) ? n.material.map(makeMat) : makeMat(n.material);
  });
}

function makeBadgeSprite(THREE, title, subtitle, accent) {
  const canvas = document.createElement('canvas');
  canvas.width = 384; canvas.height = 106;
  const ctx = canvas.getContext('2d');
  ctx.fillStyle = 'rgba(13, 19, 29, 0.95)';
  ctx.fillRect(2, 2, 380, 102);
  ctx.fillStyle = accent || '#60a5fa';
  ctx.fillRect(2, 2, 14, 102);
  ctx.strokeStyle = 'rgba(226, 232, 240, 0.84)';
  ctx.lineWidth = 3;
  ctx.strokeRect(2, 2, 380, 102);
  ctx.fillStyle = '#ffffff';
  ctx.font = 'bold 36px "Segoe UI", sans-serif';
  ctx.fillText(title, 26, 43, 344);
  ctx.fillStyle = '#80f0ff';
  ctx.font = 'bold 33px Consolas, monospace';
  ctx.fillText(subtitle, 26, 89, 344);

  const tex = new THREE.CanvasTexture(canvas);
  if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
  const mat = new THREE.SpriteMaterial({ map: tex, transparent: true, depthTest: false });
  const sprite = new THREE.Sprite(mat);
  sprite.scale.set(1.12, 1.12 * (106 / 384), 1);
  sprite.renderOrder = 20;
  return { sprite, dispose() { tex.dispose(); mat.dispose(); } };
}

function countMountedGarments(rig) {
  let n = 0;
  rig.traverse(o => { if (o.userData && o.userData.isGarment) n++; });
  return n;
}

export function createInteriorNpcManager(THREE) {
  const loader = new GLTFLoader();
  const garments = createUmaGarmentBank(THREE);
  const templates = { male: null, female: null };
  const clipsBySex = { male: new Map(), female: new Map() };
  let readyPromise = null;
  let labelsVisible = true;
  let badgeFilter = null;
  let debugVisible = false;

  function loadSex(sex, url) {
    return new Promise(resolve => {
      loader.load(url, gltf => {
        templates[sex] = gltf.scene;
        for (const c of (gltf.animations || [])) {
          const short = String(c.name || '').split('|').pop().trim();
          clipsBySex[sex].set(short, c);
        }
        resolve();
      }, undefined, () => resolve());
    });
  }

  function preloadGarmentPack(sex) {
    return new Promise(resolve => {
      let done = false;
      const fin = () => { if (!done) { done = true; resolve(); } };
      garments.ensurePack(sex, fin);
      setTimeout(fin, 8000);
    });
  }

  function ensureLoaded() {
    if (!readyPromise) {
      readyPromise = Promise.all([
        loadSex('male', '/api/game-sim/assets/uma_male_animated.glb?v=2'),
        loadSex('female', '/api/game-sim/assets/uma_female_animated.glb?v=2'),
        preloadGarmentPack('male'),
        preloadGarmentPack('female')
      ]);
    }
    return readyPromise;
  }

  function snapActorToAnchor(root, rigHolder, rig, anchor, kindDef, hostProp) {
    const posture = kindDef.posture || 'standing';
    const clipReasons = [];
    let kneeClearanceM = null;
    let faceNormalY = null;
    let supineContact = null;
    let contactShadow = null;
    let pillow = null;

    root.position.set(anchor.x, anchor.floorY, anchor.z);
    root.rotation.set(0, anchor.yaw, 0);
    rigHolder.position.set(0, 0, 0);
    rigHolder.rotation.set(0, 0, 0);

    let bones = sampleKeyBones(THREE, rig);

    if (posture === 'supine') {
      // Straight bind-pose spine & legs + lowered arms + pillow-cradled chin-tuck + barefoot ankles, then pitch -90 X
      root.rotation.set(0, anchor.hostYaw, 0);
      root.updateMatrixWorld(true);
      poseFlatSupineArmsAndAnkles(THREE, rig, anchor.hostYaw, hostProp?.propKey === 'exam_bed');
      rigHolder.rotation.set(-Math.PI * 0.5, 0, 0);
      bones = sampleKeyBones(THREE, rig);

      rigHolder.updateMatrixWorld(true);
      const qWorld = new THREE.Quaternion();
      rigHolder.getWorldQuaternion(qWorld);
      faceNormalY = +new THREE.Vector3(0, 0, 1).applyQuaternion(qWorld).y.toFixed(3);

      const headDirX = -Math.sin(anchor.hostYaw);
      const headDirZ = -Math.cos(anchor.hostYaw);
      const bedLen = Number(anchor.hostSize?.z || hostProp?.tpl?.size?.z || 2.2);
      const bedCx = Number(anchor.hostCenterX ?? anchor.x);
      const bedCz = Number(anchor.hostCenterZ ?? anchor.z);

      if (bones.head) {
        const wantHeadX = bedCx + headDirX * (bedLen * 0.5 - 0.42);
        const wantHeadZ = bedCz + headDirZ * (bedLen * 0.5 - 0.42);
        root.position.x += (wantHeadX - bones.head.x);
        root.position.z += (wantHeadZ - bones.head.z);
        bones = sampleKeyBones(THREE, rig);
      }

      const pre = measureSupineContact(bones, anchor.mattressSurfaceY);
      root.position.y += (anchor.mattressSurfaceY - pre.torsoMinY) - SUPINE_SETTLE_M;
      settleSupineLegsToBedding(THREE, rig, hostProp, anchor.mattressSurfaceY);
      bones = sampleKeyBones(THREE, rig);
      supineContact = measureSupineContact(bones, anchor.mattressSurfaceY);

      contactShadow = createSupineContactShadows(THREE, bones, anchor.mattressSurfaceY, root, hostProp);
      if (contactShadow) root.add(contactShadow.group);
      pillow = createSupineBedPillow(THREE, bones, anchor.mattressSurfaceY, root, hostProp, samplePropTopYAtXZ);
      if (pillow) root.add(pillow.group);

      if (Math.abs(supineContact.torsoMinY - anchor.mattressSurfaceY) > 0.04) {
        clipReasons.push(`supine mattress gap ${(supineContact.torsoMinY - anchor.mattressSurfaceY).toFixed(3)}m`);
      }
      if (hostProp && hostProp.box && bones.hips) {
        const b = hostProp.box, pad = 0.08;
        if (bones.hips.x < b.min.x - pad || bones.hips.x > b.max.x + pad ||
            bones.hips.z < b.min.z - pad || bones.hips.z > b.max.z + pad) {
          clipReasons.push('supine hips outside mattress bounds');
        }
      }
    } else if (posture === 'seated' || posture === 'seated_tv' || posture === 'seated_desk' || posture === 'seated_eat') {
      poseContextualArms(THREE, rig, posture, anchor.yaw);
      bones = sampleKeyBones(THREE, rig);

      const fx = Math.sin(anchor.yaw), fz = Math.cos(anchor.yaw);
      const seatFrontZ = Number(anchor.seatFrontZ ?? hostProp?.tpl?.surfaces?.seatFrontZ ?? (hostProp?.tpl?.size?.z || 0.6) * 0.48);
      const hostCx = Number(anchor.hostCenterX ?? anchor.x);
      const hostCz = Number(anchor.hostCenterZ ?? anchor.z);
      const cushionFrontDot = hostCx * fx + hostCz * fz + seatFrontZ;

      if (bones.leftLeg && bones.rightLeg) {
        const minKneeDot = Math.min(
          bones.leftLeg.x * fx + bones.leftLeg.z * fz,
          bones.rightLeg.x * fx + bones.rightLeg.z * fz
        );
        const kneePad = posture === 'seated_tv' ? 0.022 : KNEE_FRONT_CLEARANCE;
        const needFwd = (cushionFrontDot + kneePad) - minKneeDot;
        if (needFwd > 0) {
          root.position.x += fx * needFwd;
          root.position.z += fz * needFwd;
          bones = sampleKeyBones(THREE, rig);
        }
        const finalKneeDot = Math.min(
          bones.leftLeg.x * fx + bones.leftLeg.z * fz,
          bones.rightLeg.x * fx + bones.rightLeg.z * fz
        );
        kneeClearanceM = +(finalKneeDot - cushionFrontDot).toFixed(3);
      }

      if (bones.hips) {
        const wantHipsY = anchor.seatSurfaceY + PELVIS_SEAT_OFFSET;
        let dy = wantHipsY - bones.hips.y;
        const footAfter = measureMinFootY(bones) + dy;
        if (footAfter < anchor.floorY - 0.008) dy += (anchor.floorY - footAfter);
        else if (footAfter > anchor.floorY + 0.015) dy -= Math.min(0.065, footAfter - anchor.floorY);
        root.position.y += dy;
        bones = sampleKeyBones(THREE, rig);

        const seatErr = (bones.hips.y - PELVIS_SEAT_OFFSET) - anchor.seatSurfaceY;
        const footErr = measureMinFootY(bones) - anchor.floorY;
        if (Math.abs(seatErr) > 0.09) clipReasons.push(`seat contact offset ${seatErr.toFixed(3)}m`);
        if (footErr < -0.04) clipReasons.push(`seated feet sunk ${footErr.toFixed(3)}m`);
        if (footErr > 0.06) clipReasons.push(`seated feet floating ${footErr.toFixed(3)}m`);
      }
    } else {
      poseContextualArms(THREE, rig, posture, anchor.yaw);
      bones = sampleKeyBones(THREE, rig);
      const minFootY = measureMinFootY(bones);
      root.position.y += (anchor.floorY - minFootY);
      bones = sampleKeyBones(THREE, rig);
      const footErr = Math.abs(measureMinFootY(bones) - anchor.floorY);
      if (footErr > 0.04) clipReasons.push(`standing foot grounding error ${footErr.toFixed(3)}m`);
    }

    return {
      posture,
      wornGarmentCount: countMountedGarments(rig),
      hipsWorld: bones.hips ? { x: +bones.hips.x.toFixed(3), y: +bones.hips.y.toFixed(3), z: +bones.hips.z.toFixed(3) } : { x: anchor.x, y: anchor.floorY + 0.9, z: anchor.z },
      headWorld: bones.head ? { x: +bones.head.x.toFixed(3), y: +bones.head.y.toFixed(3), z: +bones.head.z.toFixed(3) } : null,
      rightHandY: bones.rightHand ? +bones.rightHand.y.toFixed(3) : null,
      leftHandY: bones.leftHand ? +bones.leftHand.y.toFixed(3) : null,
      minFootY: +measureMinFootY(bones).toFixed(3),
      kneeClearanceM,
      faceNormalY,
      supineContact,
      contactShadow,
      pillow,
      clipReasons
    };
  }

  function buildDebugGizmo(anchor, accent) {
    const grp = new THREE.Group();
    const col = new THREE.Color(accent || '#38bdf8');
    const ring = new THREE.Mesh(
      new THREE.RingGeometry(0.24, 0.30, 24),
      new THREE.MeshBasicMaterial({ color: col, side: THREE.DoubleSide })
    );
    ring.rotation.x = -Math.PI * 0.5; ring.position.y = 0.02;
    const arrow = new THREE.ArrowHelper(new THREE.Vector3(0, 0, 1), new THREE.Vector3(0, 0.06, 0), 0.55, col.getHex(), 0.16, 0.12);
    grp.add(ring, arrow);
    grp.position.set(anchor.x, anchor.floorY, anchor.z);
    grp.rotation.y = anchor.yaw;
    grp.visible = debugVisible;
    return grp;
  }

  function applyBadgeVisibility(npcRecords) {
    for (const r of npcRecords || []) {
      if (!r.badge?.sprite) continue;
      if (!labelsVisible) { r.badge.sprite.visible = false; continue; }
      if (!badgeFilter) { r.badge.sprite.visible = true; continue; }
      r.badge.sprite.visible = badgeFilter.includes(r.anchor.kind) || badgeFilter.includes(r.anchor.id);
    }
  }

  async function spawnActorsForBuilding(dressed, bindings) {
    await ensureLoaded();
    const actorsByFloor = [];
    const npcRecords = [];
    for (let li = 0; li < dressed.propsByFloor.length; li++) {
      const grp = new THREE.Group();
      grp.name = `npc-floor-${li}`;
      actorsByFloor[li] = grp;
    }

    for (let i = 0; i < dressed.anchors.length; i++) {
      const anchor = dressed.anchors[i];
      const kindDef = bindings.interactionKinds?.[anchor.kind] || { clip: 'Idle', posture: 'standing', label: anchor.kind, accent: '#60a5fa' };
      const sex = anchor.sex === 'female' ? 'female' : 'male';
      const tpl = templates[sex] || templates.male;
      if (!tpl) continue;

      const presetKey = (dressed.buildingId === 'clinic' && anchor.kind === 'FrontCounter_Customer') ? 'clinic_visitor' : kindDef.outfitPreset;
      const outfit = OUTFIT_PRESETS[presetKey] || OUTFIT_PRESETS.civilian_a;
      const isBarefoot = !outfit.Feet;

      const root = new THREE.Group(); root.name = `npc:${anchor.id}`;
      const rigHolder = new THREE.Group();
      const rig = cloneSkinned(THREE, tpl);
      const appearance = resolveNpcAppearance(dressed.buildingId, anchor, kindDef, i);
      const staffPresets = new Set(['clinic_staff', 'shop_clerk', 'clinic_patient', 'office_worker', 'home_diner', 'clinic_visitor', 'home_sleeper', 'clinic_exam_patient']);
      const tintKey = anchor.kind === 'Sleep_Supine' ? (dressed.buildingId === 'house-two-storey' ? 'home_sleeper' : (dressed.buildingId === 'clinic' ? 'clinic_exam_patient' : presetKey)) : presetKey;
      tintBaseUma(THREE, rig, i + 7, isBarefoot, appearance.skinHex);
      recessCoveredBodyVertices(rig, outfit);
      rigHolder.add(rig); root.add(rigHolder);
      garments.mountOutfit(rig, sex, outfit, false);
      if (staffPresets.has(tintKey)) tintClinicStaffScrubs(THREE, rig, tintKey);
      cullCoveredBodySkinTriangles(THREE, rig, outfit, kindDef.posture, sex);

      const mixer = new THREE.AnimationMixer(rig);
      let action = null;
      if (kindDef.posture !== 'supine') {
        const clipMap = clipsBySex[sex];
        const clip = clipMap.get(kindDef.clip) || clipMap.get('Idle');
        if (clip) {
          let tMin = Infinity, tMax = -Infinity;
          for (const tr of (clip.tracks || [])) {
            if (tr.times && tr.times.length) {
              if (tr.times[0] < tMin) tMin = tr.times[0];
              const last = tr.times[tr.times.length - 1];
              if (last > tMax) tMax = last;
            }
          }
          const span = (Number.isFinite(tMin) && Number.isFinite(tMax) && tMax > tMin) ? (tMax - tMin) : Math.max(0.05, clip.duration || 1);
          const startT = Number.isFinite(tMin) ? tMin : 0;
          action = mixer.clipAction(clip);
          action.clampWhenFinished = true;
          action.reset();
          action.play();
          action.time = startT + 0.42 * span;
          mixer.update(0);
        }
      }
      rig.updateMatrixWorld(true);

      const hostProp = dressed.placedById.get(anchor.hostPropId) || null;
      const metrics = snapActorToAnchor(root, rigHolder, rig, anchor, kindDef, hostProp);

      let ivDrip = null, spo2Lead = null, utensil = null;
      if (kindDef.posture === 'supine') {
        relaxSeatedHands(rig, 'exam_palm_down', THREE);
        const ivProp = dressed.placedProps.find(p =>
          p.floor === anchor.floor && p.roomId === anchor.roomId && p.tpl?.surfaces?.ivDripOrigin
        );
        const vitalsProp = dressed.placedProps.find(p =>
          p.floor === anchor.floor && p.roomId === anchor.roomId && p.propKey === 'vitals_monitor'
        );
        if (ivProp || vitalsProp) {
          const liveBones = sampleKeyBones(THREE, rig);
          if (ivProp) { ivDrip = buildBedsideIvDripConnection(THREE, ivProp, liveBones); if (ivDrip) actorsByFloor[anchor.floor].add(ivDrip.group); }
          if (vitalsProp) { spo2Lead = buildVitalsSpo2LeadConnection(THREE, vitalsProp, liveBones); if (spo2Lead) actorsByFloor[anchor.floor].add(spo2Lead.group); }
        }
      } else if (kindDef.posture === 'seated_desk') {
        const kbProp = dressed.placedProps.find(p =>
          p.floor === anchor.floor && p.roomId === anchor.roomId && p.propKey === 'keyboard_mouse' &&
          (!anchor.pairTargetId || p.parentId === anchor.pairTargetId)
        );
        if (kbProp) {
          solveDeskHandsToKeyboard(THREE, rig, root, kbProp, anchor); relaxSeatedHands(rig, 'typing_arch');
          const kbBones = sampleKeyBones(THREE, rig);
          if (kbBones.head) {
            metrics.headWorld = { x: +kbBones.head.x.toFixed(3), y: +kbBones.head.y.toFixed(3), z: +kbBones.head.z.toFixed(3) };
          }
        }
      } else if (kindDef.posture === 'seated_eat') {
        utensil = attachDiningForkToHand(THREE, rig, root, anchor.yaw); solveDinerTableHands(THREE, rig, dressed.placedProps.find(p => p.floor === anchor.floor && p.roomId === anchor.roomId && p.propKey === 'dining_table'), anchor, solveTwoBoneArmIK, findBone);
      } else if (kindDef.posture === 'standing_reception') {
        utensil = attachClipboardToHand(THREE, rig, root, anchor.yaw);
      } else if (kindDef.posture === 'seated_tv') {
        const tvProp = dressed.placedProps.find(p => p.floor === anchor.floor && p.roomId === anchor.roomId && p.propKey === 'tv_oled');
        utensil = attachTvRemoteToHand(THREE, rig, root, anchor.yaw, tvProp);
      } else if (kindDef.posture === 'standing_checkout') {
        const posProp = dressed.placedProps.find(p =>
          p.parentId === anchor.hostPropId && p.propKey === 'pos_terminal' && Math.cos(p.yaw - anchor.yaw) < -0.5
        );
        if (posProp) {
          solveCustomerCardTapToPos(THREE, rig, posProp, anchor);
          utensil = attachPaymentCardToHand(THREE, rig, root, anchor.yaw, posProp);
        } else { relaxSeatedHands(rig, 'open_idle'); }
      } else if (kindDef.posture === 'standing_clerk') {
        const regProp = dressed.placedProps.find(p => p.parentId === anchor.hostPropId && p.propKey === 'cash_register');
        if (regProp) solveClerkRegisterTouch(THREE, rig, regProp, anchor, solveTwoBoneArmIK, findBone, root);
        utensil = attachShopClerkApron(THREE, rig, root);
      } else if (kindDef.posture === 'standing_browse') {
        utensil = attachGroceryCanToHand(THREE, rig, root, anchor.yaw);
      } else if (kindDef.posture === 'seated') {
        relaxSeatedHands(rig);
      }
      metrics.ivDrip = ivDrip;
      metrics.spo2Lead = spo2Lead;
      metrics.utensil = utensil;
      metrics.hair = attachNpcHairAndFacialDetail(THREE, rig, root, sex, appearance);
      if (kindDef.posture !== 'supine') metrics.shoeShadow = attachGroundedShoeShadows(THREE, rig, root, anchor);

      const badge = makeBadgeSprite(THREE, kindDef.label, anchor.kind, kindDef.accent);
      const badgeLift = anchor.kind === 'Browse_Shelf' ? 0.36 : (anchor.kind === 'BehindCounter_Receptionist' ? 0.38 : (anchor.kind === 'Sit_Eat' ? 0.34 : (anchor.kind === 'Sit_DeskWork' ? 0.50 : 0.34)));
      const bOffX = anchor.kind === 'BehindCounter_Receptionist' ? -0.16 : (anchor.kind === 'Browse_Shelf' ? -0.48 : (anchor.kind === 'Sit_Eat' ? -0.44 : 0));
      const bOffZ = anchor.kind === 'BehindCounter_Receptionist' ? 0.12 : (anchor.kind === 'Browse_Shelf' ? -0.25 : (anchor.kind === 'Sit_Eat' ? 1.48 : 0));
      const badgeAnchorX = (metrics.headWorld ? (metrics.headWorld.x - root.position.x) : 0) + bOffX;
      const badgeAnchorZ = (metrics.headWorld ? (metrics.headWorld.z - root.position.z) : 0) + bOffZ;
      const headLocalY = metrics.headWorld ? (metrics.headWorld.y - root.position.y + badgeLift) : 2.02;
      const invRot = -root.rotation.y;
      const lx = badgeAnchorX * Math.cos(invRot) + badgeAnchorZ * Math.sin(invRot);
      const lz = -badgeAnchorX * Math.sin(invRot) + badgeAnchorZ * Math.cos(invRot);
      badge.sprite.position.set(lx, Math.max(0.92, headLocalY), lz);
      root.add(badge.sprite);

      const gizmo = buildDebugGizmo(anchor, kindDef.accent);
      actorsByFloor[anchor.floor].add(root, gizmo);
      npcRecords.push({ anchor, kindDef, root, rig, mixer, action, badge, gizmo, metrics });
    }

    applyBadgeVisibility(npcRecords);
    return { actorsByFloor, npcRecords };
  }

  function updateBadgeScales(npcRecords, camera) {
    if (!camera || !npcRecords) return;
    const wp = new THREE.Vector3();
    for (const r of npcRecords) {
      const sp = r.badge?.sprite;
      if (!sp || !sp.visible) continue;
      sp.getWorldPosition(wp);
      const dist = camera.position.distanceTo(wp);
      const kind = r.anchor?.kind || '';
      const w = kind === 'Browse_Shelf'
        ? clamp(dist * 0.195, 0.68, 1.56)
        : (kind === 'Sit_Eat' ? clamp(dist * 0.192, 0.68, 1.02) : (kind === 'Sit_DeskWork' ? clamp(dist * 0.165, 0.48, 0.70) : clamp(dist * 0.174, 0.56, 1.48)));
      sp.scale.set(w, w * (106 / 384), 1);
    }
  }

  return {
    ensureLoaded, spawnActorsForBuilding, updateBadgeScales,
    setLabelsVisible(npcRecords, vis) { labelsVisible = Boolean(vis); applyBadgeVisibility(npcRecords); },
    setBadgeFilter(npcRecords, filter) { badgeFilter = Array.isArray(filter) ? filter : null; applyBadgeVisibility(npcRecords); },
    setDebugVisible(npcRecords, vis) { debugVisible = Boolean(vis); for (const r of npcRecords || []) if (r.gizmo) r.gizmo.visible = debugVisible; },
    disposeActors(npcRecords) {
      for (const r of npcRecords || []) {
        if (r.mixer) r.mixer.stopAllAction();
        if (r.badge) r.badge.dispose();
        if (r.metrics?.contactShadow) r.metrics.contactShadow.dispose();
        if (r.metrics?.pillow) r.metrics.pillow.dispose();
        if (r.metrics?.ivDrip) r.metrics.ivDrip.dispose();
        if (r.metrics?.spo2Lead) r.metrics.spo2Lead.dispose();
        if (r.metrics?.utensil) r.metrics.utensil.dispose();
        if (r.metrics?.hair) r.metrics.hair.dispose();
        if (r.metrics?.shoeShadow) r.metrics.shoeShadow.dispose();
      }
    }
  };
}
