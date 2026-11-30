/* anim-controllers.js - Real Unity AnimatorController state-machine runtime for Three.js
   driven by Zombera's actual rigged UMA Male (uma_male_animated.glb) and UMA Female
   (uma_female_animated.glb) meshes with all 21 real UAL1/UAL2 animation clips.
   Mirrors:
     1. Player_Default.controller       (Player + RTS Squad)
     2. Civilian_Locomotion.controller  (Outdoor & Indoor Civilians)
     3. Zombie_Default.controller       (Zombies) */

import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { createUmaGarmentBank } from './unity-garments-3d.js';

const SKIN_TONES = [0xe8bea2, 0xd8a382, 0xbf8664, 0x8e5b3e, 0xf2ccb3, 0xc99271];
const PANTS_COLORS = [0x2a3950, 0x373c46, 0x483b2e, 0x22323d, 0x3b3549, 0x2d3f36];
const SURVIVOR_TOPS = [0x4c5f41, 0x384e68, 0x5c5243, 0x3f4752, 0x6b4738, 0x354d47];
const ZOMBIE_TOPS = [0x4a3b39, 0x3b3d38, 0x543836, 0x363a42];

function cloneSkinnedScene(T, source) {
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
    dNodes[i].bind(new T.Skeleton(bones, inv), dNodes[i].bindMatrix);
  }
  return clone;
}

export const CONTROLLER_DEFS = {
  Player_Default: {
    asset: 'Assets/02_Shared/Animations/Players/Player_Default.controller',
    params: ['Speed', 'IsInCombat', 'IsSprinting', 'IsCrouching', 'IsSitting', 'IsDead', 'AttackTrigger', 'HitTrigger'],
    states: ['Idle', 'Walk', 'Jog', 'Sprint', 'CrouchIdle', 'CrouchWalk', 'SitIdle', 'Attack', 'Hit', 'Dead']
  },
  Civilian_Locomotion: {
    asset: 'Assets/02_Shared/Animations/Civilians/Civilian_Locomotion.controller',
    params: ['Gait', 'AnimSpeed', 'Activity'],
    states: ['Idle', 'IdleTalk', 'Walk', 'Jog', 'Sprint', 'SitIdle', 'SitTalk', 'Consume', 'Work', 'Exercise', 'Sleep']
  },
  Zombie_Default: {
    asset: 'Assets/02_Shared/Animations/Zombies/Zombie_Default.controller',
    params: ['Speed', 'IsInCombat', 'IsDead', 'AttackTrigger', 'AltAttackTrigger', 'HitTrigger'],
    states: ['ZombieIdle', 'ZombieWalk', 'ZombieRun', 'ZombieBite', 'ZombieScratch', 'Hit', 'Dead']
  }
};

function mapIndoorActivityToClip(activity) {
  const a = String(activity || '').toLowerCase();
  if (a.includes('sleep') || a.includes('bed') || a.includes('nap')) return 'Sleep';
  if (a.includes('eat') || a.includes('drink') || a.includes('cook') || a.includes('meal')) return 'Consume';
  if (a.includes('talk') || a.includes('chat') || a.includes('social')) return 'IdleTalk';
  if (a.includes('exerc') || a.includes('train') || a.includes('gym') || a.includes('stretch')) return 'Exercise';
  if (a.includes('work') || a.includes('craft') || a.includes('fix') || a.includes('clean')) return 'Work';
  if (a.includes('sit') || a.includes('rest') || a.includes('read') || a.includes('tv') || a.includes('watch')) return 'SitIdle';
  return 'Idle';
}

function buildUmaMaterialSet(T, origMat, controllerName, tintColor, variantSeed) {
  const isZombie = controllerName === 'Zombie_Default';
  const isPlayer = controllerName === 'Player_Default';
  const skinCol = isZombie ? 0x768b72 : SKIN_TONES[Math.abs(variantSeed) % SKIN_TONES.length];
  const botCol = isZombie ? 0x282a30 : PANTS_COLORS[Math.abs(variantSeed * 3 + 1) % PANTS_COLORS.length];
  const topCol = isZombie
    ? ZOMBIE_TOPS[Math.abs(variantSeed) % ZOMBIE_TOPS.length]
    : (isPlayer ? SURVIVOR_TOPS[Math.abs(variantSeed) % SURVIVOR_TOPS.length] : tintColor);
  const shoeCol = 0x1d1c20;

  const makeSlot = m => {
    const nm = String((m && m.name) || '').toLowerCase();
    if (nm.includes('skin') || nm.includes('face') || nm.includes('hand') || nm.includes('eye')) {
      return new T.MeshLambertMaterial({ color: skinCol });
    }
    if (nm.includes('bottom') || nm.includes('leg')) {
      return new T.MeshLambertMaterial({ color: botCol });
    }
    if (nm.includes('shoe') || nm.includes('feet') || nm.includes('foot')) {
      return new T.MeshLambertMaterial({ color: shoeCol });
    }
    return new T.MeshLambertMaterial({ color: topCol });
  };

  if (Array.isArray(origMat)) {
    const mats = origMat.map(makeSlot);
    const topMat = mats.find((_, i) => String((origMat[i] && origMat[i].name) || '').toLowerCase().includes('top')) || mats[0];
    return { mat: mats, topMat, disposeList: mats };
  }
  const single = makeSlot(origMat);
  return { mat: single, topMat: single, disposeList: [single] };
}

export function createCharacterAnimBank(THREE) {
  const loader = new GLTFLoader();
  const garmentBank = createUmaGarmentBank(THREE);
  const templates = { male: null, female: null, fallback: null };
  let loadStarted = false;
  let playerActorSeq = 0;
  let globalActorSeq = 0;
  const waiters = [];

  function parseTemplate(gltf, targetHeight, preScaled) {
    let scale = 1.0, yOff = 0.0;
    if (!preScaled) {
      const box = new THREE.Box3().setFromObject(gltf.scene);
      const sz = box.getSize(new THREE.Vector3());
      const h = Math.max(0.1, sz.y);
      scale = targetHeight / h;
      yOff = -box.min.y * scale;
    }
    const clipsByName = new Map();
    for (const c of (gltf.animations || [])) {
      const shortName = String(c.name || '').split('|').pop().trim();
      clipsByName.set(shortName, c);
      clipsByName.set(c.name, c);
    }
    return { scene: gltf.scene, clipsByName, scale, yOff };
  }

  function flushWaiters() {
    for (let i = waiters.length - 1; i >= 0; i--) {
      const w = waiters[i];
      const tpl = resolveTemplate(w.sex);
      if (tpl) {
        waiters.splice(i, 1);
        try { w.fn(tpl); } catch { }
      }
    }
  }

  function resolveTemplate(sex) {
    const want = String(sex || 'male').toLowerCase() === 'female' ? 'female' : 'male';
    return templates[want] || templates.fallback;
  }

  function loadUrl(key, url, height, preScaled) {
    loader.load(url, gltf => {
      templates[key] = parseTemplate(gltf, height, preScaled);
      flushWaiters();
    }, undefined, () => {
      if (key !== 'fallback' && !templates.fallback) {
        loadUrl('fallback', '/api/game-sim/assets/humanoid_animated.glb', 1.74, false);
      }
    });
  }

  function load(onReady, sex) {
    const existing = resolveTemplate(sex);
    if (existing) { if (onReady) onReady(existing); return; }
    if (onReady) waiters.push({ sex, fn: onReady });
    if (loadStarted) return;
    loadStarted = true;
    loadUrl('male', '/api/game-sim/assets/uma_male_animated.glb?v=2', 1.76, true);
    loadUrl('female', '/api/game-sim/assets/uma_female_animated.glb?v=2', 1.66, true);
  }

  function createActorAnimator(controllerName, hostGroup, tintColor, THREE_REF, sex) {
    const T = THREE_REF || THREE;
    const ctrlName = CONTROLLER_DEFS[controllerName] ? controllerName : 'Civilian_Locomotion';
    const normSex = String(sex || 'male').toLowerCase() === 'female' ? 'female' : 'male';
    const actorSeq = globalActorSeq++;
    const playerPreset = ctrlName === 'Player_Default' ? playerActorSeq++ : null;
    const baseOutfit = garmentBank.pickOutfitForActor(ctrlName, ((Number(tintColor) || 0) ^ (actorSeq * 2654435761)), playerPreset);
    const state = {
      controller: ctrlName,
      sex: normSex,
      baseOutfit,
      lastEquippedKey: '',
      currentState: 'Idle',
      activeClip: 'Idle',
      params: {},
      mixer: null,
      actions: new Map(),
      currentAction: null,
      rigRoot: null,
      topMat: null,
      disposeMats: [],
      oneShotUntil: 0,
      attached: false,
      phaseSeed: Math.random() * 1.4
    };

    function attachRig(tpl) {
      if (state.attached || !tpl) return;
      state.attached = true;
      const clone = cloneSkinnedScene(T, tpl.scene);
      clone.scale.setScalar(tpl.scale);
      clone.position.y = tpl.yOff;

      const seed = (Number(tintColor) || 0) ^ (normSex === 'female' ? 131 : 17);
      state.rightHandBone = null;
      clone.traverse(n => {
        if (n.isBone && !state.rightHandBone && (n.name === 'RightHand' || /righthand$/i.test(n.name))) {
          state.rightHandBone = n;
        }
        if (!n.isMesh) return;
        const mset = buildUmaMaterialSet(T, n.material, ctrlName, tintColor, seed);
        n.material = mset.mat;
        n.frustumCulled = false;
        n.castShadow = true;
        n.receiveShadow = true;
        if (!state.topMat) state.topMat = mset.topMat;
        for (const dm of mset.disposeList) state.disposeMats.push(dm);
      });
      state.rigRoot = clone;

      while (hostGroup.children.length) hostGroup.remove(hostGroup.children[0]);
      hostGroup.add(clone);

      state.mixer = new T.AnimationMixer(clone);
      for (const [name, clip] of tpl.clipsByName) {
        if (!state.actions.has(name)) state.actions.set(name, state.mixer.clipAction(clip));
      }
      playClip(defaultClipFor(ctrlName), 0, 1.0, true, state.phaseSeed);
      garmentBank.mountOutfit(clone, normSex, state.baseOutfit, ctrlName === 'Zombie_Default');
    }

    function syncEquippedOutfit(equippedSlots) {
      if (!state.rigRoot) return;
      const merged = garmentBank.resolveOutfitFromEquipped(state.baseOutfit, equippedSlots);
      const key = JSON.stringify(merged);
      if (key === state.lastEquippedKey) return;
      state.lastEquippedKey = key;
      garmentBank.mountOutfit(state.rigRoot, normSex, merged, ctrlName === 'Zombie_Default');
    }

    function defaultClipFor(c) {
      return c === 'Zombie_Default' ? 'ZombieIdle' : 'Idle';
    }

    function playClip(clipName, fadeSec, timeScale, loop, startOffset) {
      if (!state.mixer) { state.activeClip = clipName; return; }
      const act = state.actions.get(clipName) || state.actions.get(defaultClipFor(ctrlName));
      if (!act) return;
      state.activeClip = clipName;
      act.setEffectiveTimeScale(timeScale || 1.0);
      act.setLoop(loop ? T.LoopRepeat : T.LoopOnce, loop ? Infinity : 1);
      act.clampWhenFinished = !loop;
      if (state.currentAction === act) return;
      act.reset();
      if (startOffset) act.time = startOffset % Math.max(0.2, act.getClip().duration || 1);
      act.play();
      if (state.currentAction && fadeSec > 0) state.currentAction.crossFadeTo(act, fadeSec, false);
      else if (state.currentAction) state.currentAction.stop();
      state.currentAction = act;
    }

    function setColor(hex) {
      if (state.topMat) state.topMat.color.setHex(hex);
    }

    function updatePlayerDefault(p, dt, nowSec) {
      const spd = Number(p.speed || 0);
      const dead = Boolean(p.isDead);
      const sprint = Boolean(p.isSprinting) || spd > 4.6;
      const crouch = Boolean(p.isCrouching);
      const sit = Boolean(p.isSitting);
      const combat = Boolean(p.isInCombat);
      state.params = { Speed: +spd.toFixed(2), IsInCombat: combat, IsSprinting: sprint, IsCrouching: crouch, IsSitting: sit, IsDead: dead };

      if (dead) { state.currentState = 'Dead'; playClip('Dead', 0.12, 1.0, false); return; }
      if (p.hitTrigger) { state.currentState = 'Hit'; state.oneShotUntil = nowSec + 0.45; playClip('Hit', 0.08, 1.0, false); return; }
      if (p.attackTrigger) { state.currentState = 'Attack_Sword'; state.oneShotUntil = nowSec + 0.65; playClip('Attack', 0.08, 1.1, false); return; }
      if (nowSec < state.oneShotUntil) return;

      if (sit && spd < 0.2) { state.currentState = 'Sit'; playClip('SitIdle', 0.2, 1.0, true); }
      else if (crouch) {
        state.currentState = spd > 0.25 ? 'CrouchLocomotion' : 'CrouchIdle';
        playClip(spd > 0.25 ? 'CrouchWalk' : 'CrouchIdle', 0.18, Math.max(0.7, spd / 1.8), true);
      } else if (spd > 4.6 || (sprint && spd > 2.6)) {
        state.currentState = 'Sprint';
        playClip('Sprint', 0.16, Math.min(1.45, Math.max(0.85, spd / 5.4)), true);
      } else if (spd > 2.3) {
        state.currentState = 'Locomotion(Jog)';
        playClip('Jog', 0.18, Math.min(1.35, Math.max(0.75, spd / 3.4)), true);
      } else if (spd > 0.2) {
        state.currentState = combat ? 'CombatLocomotion' : 'Locomotion(Walk)';
        playClip('Walk', 0.18, Math.min(1.4, Math.max(0.65, spd / 1.45)), true);
      } else {
        state.currentState = 'Idle';
        playClip('Idle', 0.22, 1.0, true);
      }
    }

    function updateCivilianLocomotion(p) {
      const spd = Number(p.speed || 0);
      const fleeing = Boolean(p.fleeing);
      const paused = Boolean(p.paused);
      const activity = p.activity || '';
      const gait = (paused || spd < 0.16) ? 0 : ((fleeing || spd > 2.35) ? 2 : 1);
      const animSpeed = gait === 0 ? 1.0 : (gait === 2 ? Math.min(1.45, Math.max(0.85, spd / 3.6)) : Math.min(1.4, Math.max(0.68, spd / 1.35)));
      state.params = { Gait: gait, AnimSpeed: +animSpeed.toFixed(2), Activity: activity || (gait === 0 ? 'Idle' : gait === 2 ? 'Run' : 'Walk') };

      if (gait === 0 && activity) {
        state.currentState = 'Indoor:' + activity;
        playClip(mapIndoorActivityToClip(activity), 0.25, 0.95, true);
      } else if (gait === 2) {
        state.currentState = 'Run';
        playClip(fleeing && spd > 4.2 ? 'Sprint' : 'Jog', 0.16, animSpeed, true);
      } else if (gait === 1) {
        state.currentState = p.onStairs ? 'Stairs' : 'Walk';
        playClip('Walk', 0.18, animSpeed, true);
      } else {
        state.currentState = 'Idle';
        playClip('Idle', 0.24, 1.0, true);
      }
    }

    function updateZombieDefault(p, dt, nowSec) {
      const spd = Number(p.speed || 0);
      const stStr = String(p.state || '').toLowerCase();
      const dead = Boolean(p.isDead) || stStr === 'dead';
      const combat = Boolean(p.isInCombat) || stStr === 'chasing' || stStr === 'attacking' || stStr === 'lunging';
      const attacking = Boolean(p.attackTrigger) || stStr === 'attacking';
      state.params = { Speed: +spd.toFixed(2), IsInCombat: combat, IsDead: dead };

      if (dead) { state.currentState = 'Dead1'; playClip('Dead', 0.12, 1.0, false); return; }
      if (p.hitTrigger) { state.currentState = 'Hit'; state.oneShotUntil = nowSec + 0.45; playClip('Hit', 0.08, 1.0, false); return; }
      if (attacking && nowSec >= state.oneShotUntil) {
        const alt = Boolean(p.altAttack);
        state.currentState = alt ? 'AttackAlt' : 'Attack';
        state.oneShotUntil = nowSec + 0.85;
        playClip(alt ? 'ZombieScratch' : 'ZombieBite', 0.1, 1.05, false);
        return;
      }
      if (nowSec < state.oneShotUntil) return;

      if (spd > 2.3 || stStr === 'chasing') {
        state.currentState = 'Locomotion(Chase)';
        playClip('ZombieRun', 0.16, Math.min(1.4, Math.max(0.8, spd / 3.2)), true);
      } else if (spd > 0.15) {
        state.currentState = 'Locomotion(Shamble)';
        playClip('ZombieWalk', 0.2, Math.min(1.4, Math.max(0.65, spd / 1.25)), true);
      } else {
        state.currentState = combat ? 'CombatIdle' : 'Idle';
        playClip('ZombieIdle', 0.24, 1.0, true);
      }
    }

    function update(params, dt, nowSec) {
      if (ctrlName === 'Player_Default') updatePlayerDefault(params, dt, nowSec);
      else if (ctrlName === 'Zombie_Default') updateZombieDefault(params, dt, nowSec);
      else updateCivilianLocomotion(params);
      if (state.mixer) state.mixer.update(Math.min(dt, 0.08));
    }

    const readyTpl = resolveTemplate(normSex);
    if (readyTpl) attachRig(readyTpl);
    else load(attachRig, normSex);

    return {
      update,
      setColor,
      syncEquippedOutfit,
      getGarmentStats: () => garmentBank.getStats(),
      getSex: () => state.sex,
      isRigged: () => state.attached,
      getRightHandBone: () => state.rightHandBone || null,
      getDebugInfo: () => ({
        controller: state.controller,
        sex: state.sex,
        state: state.currentState,
        clip: state.activeClip,
        params: state.params,
        rigged: state.attached
      }),
      dispose: () => {
        if (state.mixer) state.mixer.stopAllAction();
        for (const m of state.disposeMats) m.dispose();
        state.disposeMats.length = 0;
      }
    };
  }

  function createAnimatedHumanGroup(controllerName, colorHex, showLabel, makeLabelFn, sex) {
    const root = new THREE.Group();
    const bodyPivot = new THREE.Group();
    root.add(bodyPivot);
    const fallbackMat = new THREE.MeshLambertMaterial({ color: colorHex });
    const cap = new THREE.Mesh(new THREE.CylinderGeometry(0.22, 0.2, 1.55, 8), fallbackMat);
    cap.position.y = 0.85;
    bodyPivot.add(cap);
    const anim = createActorAnimator(controllerName, bodyPivot, colorHex, THREE, sex);
    let labelObj = null;
    if (showLabel && makeLabelFn) {
      labelObj = makeLabelFn(THREE);
      labelObj.sprite.position.y = sex === 'female' ? 2.04 : 2.14;
      root.add(labelObj.sprite);
    }
    return {
      root, bodyPivot, anim, labelObj,
      sex: String(sex || 'male').toLowerCase() === 'female' ? 'female' : 'male',
      mat: fallbackMat,
      setLabelVisible: v => { if (labelObj && labelObj.sprite) labelObj.sprite.visible = Boolean(v); },
      setColor: hex => { fallbackMat.color.setHex(hex); anim.setColor(hex); },
      dispose: () => { anim.dispose(); fallbackMat.dispose(); if (labelObj) labelObj.dispose(); }
    };
  }

  return {
    load,
    isReady: () => Boolean(templates.male || templates.female || templates.fallback),
    getLoadedSexes: () => (templates.male ? 1 : 0) + (templates.female ? 1 : 0),
    getClipCount: () => {
      const t = templates.male || templates.female || templates.fallback;
      return t ? t.clipsByName.size : 0;
    },
    createActorAnimator,
    createAnimatedHumanGroup
  };
}
