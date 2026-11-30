/* combat-arena.js - Real-animation 3D Combat Arena for Zombera Orch Sim.
   Loads UMA Male/Female rigs + garments + all 4 modular combat clip GLB packs (Kevin Iglesias,
   UAL1/UAL2, ZombieFemale) + real weapons, syncs exact normalized time from Zombera.Sim ticks,
   measures live-vs-baked blade drift, and exposes window.__combatArena for headless contact sheets. */
import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { createUmaGarmentBank } from '/game-sim/unity-garments-3d.js';
import { createWeaponBank } from '/combat-arena/combat-weapons.js';
import { createCombatDebugOverlay } from '/combat-arena/combat-debug-overlay.js';
import { computeFocusCenter, snapArenaCamera, updateArenaCameraTracking } from '/combat-arena/combat-arena-cameras.js';
import { stitchContactSheetDataUrl } from '/combat-arena/combat-arena-stitch.js';

const PACK_FILES = ['clips_ki_melee.glb', 'clips_ki_ranged.glb', 'clips_ual_combat.glb', 'clips_zombie_combat.glb'];
const SKIN_TONES = [0xe8bea2, 0xd8a382, 0xbf8664, 0xf2ccb3];
const SURV_TOPS = [0x355c7d, 0x4c6b45, 0x6b4f3a, 0x3f4c63];
const HOSTILE_TOPS = [0x7c2d12, 0x6b2135];
const ZOMBIE_TOPS = [0x4a3b39, 0x3b3d38, 0x543836];

function cloneSkinned(source) {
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

function tintUmaClone(clone, faction, seed) {
  const isZ = faction === 'Zombie';
  const isH = faction === 'HostileHuman';
  const skinCol = isZ ? 0x768b72 : SKIN_TONES[Math.abs(seed) % SKIN_TONES.length];
  const topCol = isZ ? ZOMBIE_TOPS[Math.abs(seed) % ZOMBIE_TOPS.length]
    : (isH ? HOSTILE_TOPS[Math.abs(seed) % HOSTILE_TOPS.length] : SURV_TOPS[Math.abs(seed) % SURV_TOPS.length]);
  const botCol = isZ ? 0x262930 : (isH ? 0x1f242c : 0x2b394d);
  const makeSlot = m => {
    const nm = String(m?.name || '').toLowerCase();
    if (nm.includes('skin') || nm.includes('face') || nm.includes('hand')) return new THREE.MeshStandardMaterial({ color: skinCol, roughness: 0.72 });
    if (nm.includes('bottom') || nm.includes('leg')) return new THREE.MeshStandardMaterial({ color: botCol, roughness: 0.85 });
    if (nm.includes('shoe') || nm.includes('foot')) return new THREE.MeshStandardMaterial({ color: 0x1a1c20, roughness: 0.78 });
    return new THREE.MeshStandardMaterial({ color: topCol, roughness: 0.8 });
  };
  clone.traverse(n => {
    if (!n.isMesh) return;
    n.castShadow = true;
    n.receiveShadow = true;
    n.frustumCulled = false;
    n.material = Array.isArray(n.material) ? n.material.map(makeSlot) : makeSlot(n.material);
  });
}

function buildFloorGrid() {
  const group = new THREE.Group();
  const floor = new THREE.Mesh(
    new THREE.PlaneGeometry(48, 48),
    new THREE.MeshStandardMaterial({ color: 0x1c2330, roughness: 0.92, metalness: 0.04 })
  );
  floor.rotation.x = -Math.PI * 0.5;
  floor.receiveShadow = true;
  const grid1m = new THREE.GridHelper(40, 40, 0x3b4d68, 0x283447);
  grid1m.position.y = 0.004;
  const grid5m = new THREE.GridHelper(40, 8, 0x60a5fa, 0x475569);
  grid5m.position.y = 0.007;
  group.add(floor, grid1m, grid5m);
  return group;
}

class CombatArenaApp {
  constructor() {
    this.vp = document.getElementById('ca-viewport');
    this.scene = new THREE.Scene();
    this.scene.background = new THREE.Color(0x131822);
    this.camera = new THREE.PerspectiveCamera(42, 16 / 9, 0.1, 140);
    this.camera.position.set(3.2, 2.25, 3.9);

    this.renderer = new THREE.WebGLRenderer({ antialias: true, preserveDrawingBuffer: true });
    this.renderer.setPixelRatio(Math.min(2, window.devicePixelRatio || 1));
    this.renderer.shadowMap.enabled = true;
    this.renderer.shadowMap.type = THREE.PCFSoftShadowMap;
    this.renderer.toneMapping = THREE.ACESFilmicToneMapping;
    this.renderer.toneMappingExposure = 1.15;
    this.vp.appendChild(this.renderer.domElement);

    this.controls = new OrbitControls(this.camera, this.renderer.domElement);
    this.controls.enableDamping = true;
    this.controls.target.set(0, 1.0, 0);

    const hemi = new THREE.HemisphereLight(0xdbeafe, 0x1e293b, 1.1);
    const key = new THREE.DirectionalLight(0xfffbeb, 1.65);
    key.position.set(6, 12, 7);
    key.castShadow = true;
    key.shadow.mapSize.set(2048, 2048);
    key.shadow.camera.near = 1;
    key.shadow.camera.far = 36;
    const d = 14;
    key.shadow.camera.left = -d; key.shadow.camera.right = d;
    key.shadow.camera.top = d; key.shadow.camera.bottom = -d;
    const rim = new THREE.DirectionalLight(0xbae6fd, 1.55);
    rim.position.set(-6, 5, -7);
    const fill = new THREE.DirectionalLight(0xcbe6ff, 1.05);
    fill.position.set(-6, 4.5, 6);
    const sideFill = new THREE.DirectionalLight(0xe2e8f0, 0.65);
    sideFill.position.set(6, 3.2, 5);
    // Dedicated neutral-cool side key/rim lights activated ONLY for zombie clip-audit tiles so dark sleeves separate cleanly from chest
    this.auditZombieSideKey = new THREE.DirectionalLight(0xe0f2fe, 0);
    this.auditZombieSideKey.position.set(3.5, 2.1, 4.5);
    this.auditZombieSideRim = new THREE.DirectionalLight(0xdbeafe, 0);
    this.auditZombieSideRim.position.set(2.5, 2.0, -4.5);
    this.scene.add(hemi, key, rim, fill, sideFill, this.auditZombieSideKey, this.auditZombieSideRim, buildFloorGrid());

    this.loader = new GLTFLoader();
    this.garments = createUmaGarmentBank(THREE);
    this.weaponsRoot = new THREE.Group();
    this.scene.add(this.weaponsRoot);
    this.weapons = createWeaponBank(THREE, this.weaponsRoot);
    this.overlay = createCombatDebugOverlay(THREE, this.scene);
    this.actorsRoot = new THREE.Group();
    this.scene.add(this.actorsRoot);

    this.templates = { male: null, female: null };
    this.clipBank = new Map();
    this.catalog = null;
    this.actors = new Map();
    this.csrf = '';
    this.sessionId = 'default';
    this.scenario = '1v1_katana_vs_zombie';
    this.seed = 42;
    this.camPreset = 'broadcast';
    this.playing = false;
    this.speed = 1;
    this.accSec = 0;
    this.lastFrame = null;
    this.liveDriftMaxM = 0;
    this.liveDriftSamples = 0;
    this.liveDriftSumM = 0;
    this.liveDriftPeakInfo = null;
    this.auditOverrideClip = null;
    this.auditOverrideNorm = 0;
    this.ready = false;

    this.bindUi();
    window.addEventListener('resize', () => this.resize());
    this.resize();
    this.exposeAutomation();
    this.init();
  }

  resize() {
    const w = Math.max(320, this.vp.clientWidth || 1280);
    const h = Math.max(240, this.vp.clientHeight || 720);
    this.camera.aspect = w / h;
    this.camera.updateProjectionMatrix();
    this.renderer.setSize(w, h, false);
  }

  async init() {
    try {
      const me = await fetch('/api/hub/me').then(r => r.ok ? r.json() : {});
      this.csrf = me?.csrfToken || '';
    } catch { }

    this.catalog = await fetch('/api/combat-arena/catalog').then(r => r.ok ? r.json() : null).catch(() => null);
    this.weapons.setCalibratedGrips(this.catalog);

    await Promise.all([
      this.loadBaseUma('male', '/api/game-sim/assets/uma_male_animated.glb?v=2'),
      this.loadBaseUma('female', '/api/game-sim/assets/uma_female_animated.glb?v=2'),
      this.preloadGarments('male'),
      this.preloadGarments('female'),
      ...PACK_FILES.map(f => this.loadCombatClipPack(f)),
    ]);

    this.populateClipSelect();
    await this.resetScenario(this.scenario, this.seed);
    this.ready = true;
    this.startLoop();
  }

  preloadGarments(sex) {
    return new Promise(resolve => {
      let done = false;
      const finish = () => { if (!done) { done = true; resolve(); } };
      this.garments.ensurePack(sex, finish);
      setTimeout(finish, 8000);
    });
  }

  loadBaseUma(sex, url) {
    return new Promise(resolve => {
      this.loader.load(url, gltf => {
        this.templates[sex] = gltf.scene;
        for (const c of (gltf.animations || [])) {
          const short = String(c.name || '').split('|').pop().trim();
          if (!this.clipBank.has(short)) this.clipBank.set(short, c);
        }
        resolve();
      }, undefined, () => resolve());
    });
  }

  loadCombatClipPack(file) {
    return new Promise(resolve => {
      this.loader.load(`/api/combat-arena/assets/${encodeURIComponent(file)}?v=10`, gltf => {
        for (const c of (gltf.animations || [])) {
          const short = String(c.name || '').split('|').pop().trim();
          this.clipBank.set(short, c);
        }
        resolve();
      }, undefined, () => resolve());
    });
  }

  populateClipSelect() {
    const sel = document.getElementById('ca-clip-select');
    const names = Array.from(this.clipBank.keys()).sort();
    document.getElementById('ca-clip-count').textContent = `${names.length} clips`;
    sel.innerHTML = names.map(n => `<option value="${n}">${n}</option>`).join('');
  }

  async postJson(url, body) {
    const res = await fetch(url, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'X-Orch-Token': this.csrf },
      body: JSON.stringify(body || {})
    });
    if (!res.ok) throw new Error(`HTTP ${res.status} ${url}`);
    return res.json();
  }

  async resetScenario(scenario, seed) {
    this.scenario = scenario;
    this.seed = Number(seed) || 42;
    this.auditOverrideClip = null;
    this.liveDriftMaxM = 0;
    this.liveDriftSamples = 0;
    this.liveDriftSumM = 0;
    this.liveDriftPeakInfo = null;
    this.clearActors();
    this.overlay.reset();
    const frame = await this.postJson('/api/combat-arena/reset', {
      sessionId: this.sessionId,
      scenario: this.scenario,
      seed: this.seed
    });
    this.overlay.updateWalls(frame.walls || []);
    await this.applyFrame(frame);
    this.snapCamera(frame);
    return frame;
  }

  async stepTicks(ticks = 1) {
    const frame = await this.postJson('/api/combat-arena/step', {
      sessionId: this.sessionId,
      ticks
    });
    await this.applyFrame(frame);
    return frame;
  }

  clearActors() {
    for (const rec of this.actors.values()) {
      this.weapons.disposeHandle(rec.weaponHandle);
      this.actorsRoot.remove(rec.root);
    }
    this.actors.clear();
  }

  async ensureActor(f) {
    if (this.actors.has(f.id)) return this.actors.get(f.id);
    const tpl = this.templates[f.sex === 'female' ? 'female' : 'male'] || this.templates.male;
    const root = new THREE.Group();
    root.name = `Fighter_${f.id}_${f.name}`;
    let rig = null, mixer = null, weaponHandle = null;
    if (tpl) {
      rig = cloneSkinned(tpl);
      tintUmaClone(rig, f.faction, f.id);
      root.add(rig);
      mixer = new THREE.AnimationMixer(rig);
      const ctrl = f.faction === 'Zombie' ? 'Zombie_Default' : 'Player_Default';
      const outfit = this.garments.pickOutfitForActor(ctrl, f.id * 997);
      this.garments.mountOutfit(rig, f.sex === 'female' ? 'female' : 'male', outfit, f.faction === 'Zombie');
      if (f.faction === 'Zombie' && this.scenario === 'clip_audit') {
        // Subtly lift zombie clip-audit dark garment albedo & specular grazing contrast so elbow-to-wrist sleeves separate cleanly from jacket chest
        rig.traverse(n => {
          if (!n.isMesh || !n.userData?.isGarment || !n.material) return;
          const liftMat = m => {
            if (!m || !m.isMeshStandardMaterial) return m;
            const c = m.clone();
            if (c.color) c.color.multiplyScalar(1.48).lerp(new THREE.Color(0x8894a0), 0.14);
            c.roughness = 0.56;
            return c;
          };
          n.material = Array.isArray(n.material) ? n.material.map(liftMat) : liftMat(n.material);
        });
      }
      rig.updateMatrixWorld(true);
      weaponHandle = await this.weapons.mountWeapon(rig, f.weapon);
    }
    this.actorsRoot.add(root);
    const findBone = (obj, name) => {
      let found = null;
      obj?.traverse(n => { if (!found && n.name === name) found = n; });
      return found;
    };
    const rec = {
      root, rig, mixer, weaponHandle, actions: new Map(), activeClip: null,
      bHead: findBone(rig, 'Head'), bTorso: findBone(rig, 'Spine1') || findBone(rig, 'Spine'),
      bHips: findBone(rig, 'Hips'), bLFoot: findBone(rig, 'LeftFoot'), bRFoot: findBone(rig, 'RightFoot'),
      bLToe: findBone(rig, 'LeftToeBase'), bRToe: findBone(rig, 'RightToeBase'),
      bRArm: findBone(rig, 'RightArm'), bRFore: findBone(rig, 'RightForeArm'), bRHand: findBone(rig, 'RightHand')
    };
    this.actors.set(f.id, rec);
    return rec;
  }

  resolveClip(clipName, faction) {
    if (clipName && this.clipBank.has(clipName)) return this.clipBank.get(clipName);
    if (faction === 'Zombie') return this.clipBank.get('ZF_Idle') || this.clipBank.get('ZombieIdle') || this.clipBank.get('Idle');
    return this.clipBank.get('KI_1H_Idle') || this.clipBank.get('Idle');
  }

  applyPose(rec, clipName, normTime, faction) {
    if (!rec.mixer) return;
    const clip = this.resolveClip(clipName, faction);
    if (!clip) return;
    let act = rec.actions.get(clip.name);
    if (!act) {
      act = rec.mixer.clipAction(clip);
      act.clampWhenFinished = true;
      rec.actions.set(clip.name, act);
    }
    if (rec.activeClip !== act) {
      if (rec.activeClip) rec.activeClip.stop();
      act.reset();
      act.play();
      rec.activeClip = act;
    }
    if (clip._tMin === undefined) {
      let tMin = Infinity, tMax = -Infinity;
      for (const tr of (clip.tracks || [])) {
        if (tr.times && tr.times.length) {
          if (tr.times[0] < tMin) tMin = tr.times[0];
          const last = tr.times[tr.times.length - 1];
          if (last > tMax) tMax = last;
        }
      }
      clip._tMin = Number.isFinite(tMin) ? tMin : 0;
      clip._tSpan = (Number.isFinite(tMax) && tMax > clip._tMin) ? (tMax - clip._tMin) : Math.max(0.01, clip.duration || 1.0);
    }
    const u = Math.max(0, Math.min(0.9999, normTime || 0));
    const t = clip._tMin + u * clip._tSpan;
    act.paused = false;
    act.time = t;
    rec.mixer.update(0);
    rec.root.updateMatrixWorld(true);
  }

  rotateBoneWorld(bone, axisW, angleRad) {
    if (!bone || !bone.parent || !angleRad) return;
    const parentQ = bone.parent.getWorldQuaternion(new THREE.Quaternion());
    const curW = bone.getWorldQuaternion(new THREE.Quaternion());
    const qRotW = new THREE.Quaternion().setFromAxisAngle(axisW, angleRad);
    curW.premultiply(qRotW);
    bone.quaternion.copy(parentQ.invert().multiply(curW));
    bone.updateMatrixWorld(true);
  }

  applyRangedAimPolish(rec, clipName, yawDeg) {
    if (!rec?.bRArm) return;
    const rad = (yawDeg || 0) * Math.PI / 180;
    // World-space axis perpendicular to character forward (+sin, 0, +cos) that pitches +fwd UP toward +Y
    const pitchAxisW = new THREE.Vector3(-Math.cos(rad), 0, Math.sin(rad)).normalize();
    const upAxisW = new THREE.Vector3(0, 1, 0);
    const fwdAxisW = new THREE.Vector3(Math.sin(rad), 0, Math.cos(rad)).normalize();
    if (clipName === 'KI_Gun_Shoot' || clipName === 'KI_Gun_Aim') {
      const liftDeg = clipName === 'KI_Gun_Aim' ? 14 : 10;
      this.rotateBoneWorld(rec.bRArm, pitchAxisW, liftDeg * Math.PI / 180);
      rec.root.updateMatrixWorld(true);
    } else if (clipName === 'KI_Bow_Hold') {
      // Bring draw fist forward & inward right up to the archer's cheek/jaw anchor while keeping string/arrow glued to rPalm
      this.rotateBoneWorld(rec.bRArm, upAxisW, 40 * Math.PI / 180);
      this.rotateBoneWorld(rec.bRArm, pitchAxisW, 7 * Math.PI / 180);
      rec.root.updateMatrixWorld(true);
      if (rec.bRFore) {
        this.rotateBoneWorld(rec.bRFore, upAxisW, 16 * Math.PI / 180);
        rec.root.updateMatrixWorld(true);
      }
    } else if (clipName === 'KI_1H_Parry_Loop' || clipName === 'KI_1H_Parry_Hit') {
      // Raise & supinate defensive 1H parry guard so sword hilt sits at chest/shoulder height (y=1.37) and blade points UP/forward (tipY=1.60, dirY=+0.29)
      this.rotateBoneWorld(rec.bRArm, pitchAxisW, 22 * Math.PI / 180);
      this.rotateBoneWorld(rec.bRArm, upAxisW, 16 * Math.PI / 180);
      rec.root.updateMatrixWorld(true);
      if (rec.bRFore) {
        this.rotateBoneWorld(rec.bRFore, fwdAxisW, 85 * Math.PI / 180);
        rec.root.updateMatrixWorld(true);
      }
      if (rec.bRHand) {
        this.rotateBoneWorld(rec.bRHand, fwdAxisW, 55 * Math.PI / 180);
        rec.root.updateMatrixWorld(true);
      }
    }
  }

  async applyFrame(frame) {
    this.lastFrame = frame;
    const fighters = frame.fighters || [];
    const fighterById = new Map();
    const shieldFaceById = new Map();
    for (const f of fighters) fighterById.set(f.id, f);
    this.overlay.registerFrameEvents(frame.recentEvents || []);

    const CROWD_FALL_CLIPS = ['KI_Knockdown_Fall', 'KI_Death_1', 'KI_Death_2', 'ZF_Death_1', 'ZF_Death_2'];
    const isCrowd = fighters.length > 4;

    for (const f of fighters) {
      const rec = await this.ensureActor(f);
      let visualYawDeg = f.yawDeg || 0;
      let clipName = (this.auditOverrideClip && f.id === fighters[0]?.id) ? this.auditOverrideClip : f.activeClip;
      let norm = (this.auditOverrideClip && f.id === fighters[0]?.id) ? this.auditOverrideNorm : f.clipNormTime;

      // In multi-victim crowd scenarios (e.g. grenade blast), deterministically diversify knocked-down / dead fall clips,
      // post-impact playback rate, phase offset, and yaw scatter by fighter.id so blast victims tumble naturally instead of cloning!
      if (isCrowd && !this.auditOverrideClip && (f.phase === 'Down' || f.phase === 'Dead') && clipName === 'KI_Knockdown_Fall') {
        const h = Math.imul((f.id | 0) ^ 0x9e3779b9, 2654435761) >>> 0;
        const altClip = CROWD_FALL_CLIPS[h % CROWD_FALL_CLIPS.length];
        if (this.clipBank.has(altClip)) clipName = altClip;
        const rate = 0.78 + ((h >>> 4) % 100) / 100 * 0.46; // 0.78..1.24
        const phaseOff = ((h >>> 12) % 15) * 0.01;          // 0.00..0.14
        norm = norm <= 0.001 ? 0 : Math.min(0.99, norm * rate + phaseOff);
        visualYawDeg += (((h >>> 16) % 57) - 28);           // ±28° fall scatter
      }

      rec.root.position.set(f.x, f.y, f.z);
      rec.root.rotation.y = visualYawDeg * Math.PI / 180;
      this.applyPose(rec, clipName, norm, f.faction);
      this.applyRangedAimPolish(rec, clipName, visualYawDeg);
      // Ground-clamp standing/lunge poses so skinned sneaker soles & toes sit flush on y=0 (fixes UAL_Sword_Heavy_A sink)
      const isGroundClip = /knockdown|death|down|kipup|fall/i.test(clipName || '');
      const isAudit = Boolean(this.auditOverrideClip) || this.scenario === 'clip_audit';
      if (!isGroundClip && f.phase !== 'Down' && f.phase !== 'Dead' && (isAudit || f.phase !== 'Release')) {
        const tmpV = new THREE.Vector3();
        let minToeY = Infinity, minFootY = Infinity;
        if (rec.bLToe) { rec.bLToe.getWorldPosition(tmpV); if (tmpV.y < minToeY) minToeY = tmpV.y; }
        if (rec.bRToe) { rec.bRToe.getWorldPosition(tmpV); if (tmpV.y < minToeY) minToeY = tmpV.y; }
        if (rec.bLFoot) { rec.bLFoot.getWorldPosition(tmpV); if (tmpV.y < minFootY) minFootY = tmpV.y; }
        if (rec.bRFoot) { rec.bRFoot.getWorldPosition(tmpV); if (tmpV.y < minFootY) minFootY = tmpV.y; }
        const toeClear = (f.y || 0) + (isAudit ? 0.031 : 0.014);
        const footClear = (f.y || 0) + (isAudit ? 0.104 : 0.088);
        let liftY = 0;
        if (Number.isFinite(minToeY) && minToeY < toeClear) liftY = Math.max(liftY, toeClear - minToeY);
        if (Number.isFinite(minFootY) && minFootY < footClear) liftY = Math.max(liftY, footClear - minFootY);
        liftY = Math.min(isAudit ? 0.12 : 0.08, liftY);
        if (liftY > 0.001) {
          rec.root.position.y = (f.y || 0) + liftY;
          rec.root.updateMatrixWorld(true);
        }
      }
      this.weapons.updateLiveTransform(rec.weaponHandle, f.yawDeg);
      if (rec.weaponHandle?.offWorldHolder) {
        const shPos = new THREE.Vector3();
        rec.weaponHandle.offWorldHolder.getWorldPosition(shPos);
        const rad = (f.yawDeg || 0) * Math.PI / 180;
        shPos.x += Math.sin(rad) * 0.045;
        shPos.z += Math.cos(rad) * 0.045;
        shieldFaceById.set(f.id, shPos);
      }

      const liveSeg = this.weapons.sampleLiveWorldSegment(rec.weaponHandle, clipName);
      if (liveSeg && f.hasBladeTrace && f.phase === 'Release') {
        const bakedTip = new THREE.Vector3(f.bladeTipX, f.bladeTipY, f.bladeTipZ);
        const drift = liveSeg.tip.distanceTo(bakedTip);
        if (Number.isFinite(drift)) {
          if (drift > this.liveDriftMaxM) {
            this.liveDriftMaxM = drift;
            this.liveDriftPeakInfo = { tick: frame.tick, fighterId: f.id, fighter: f.name, clip: clipName, driftM: +drift.toFixed(4) };
          }
          this.liveDriftSumM += drift;
          this.liveDriftSamples++;
        }
      }
      let bonePose = null;
      if (rec.bHead && rec.bTorso && rec.bHips) {
        const headW = new THREE.Vector3(), torsoW = new THREE.Vector3(), hipsW = new THREE.Vector3();
        rec.bHead.getWorldPosition(headW);
        rec.bTorso.getWorldPosition(torsoW);
        rec.bHips.getWorldPosition(hipsW);
        let feetLocal = null;
        if (rec.bLFoot && rec.bRFoot) {
          const lfW = new THREE.Vector3(), rfW = new THREE.Vector3();
          rec.bLFoot.getWorldPosition(lfW);
          rec.bRFoot.getWorldPosition(rfW);
          feetLocal = rec.root.worldToLocal(lfW.add(rfW).multiplyScalar(0.5));
        }
        bonePose = {
          headLocal: rec.root.worldToLocal(headW.clone()),
          torsoLocal: rec.root.worldToLocal(torsoW.clone()),
          hipsLocal: rec.root.worldToLocal(hipsW.clone()),
          feetLocal,
        };
      }
      this.overlay.updateFighter(f, liveSeg, bonePose);
    }

    for (const ev of (frame.recentEvents || [])) this.overlay.spawnEventFx(ev, fighterById, shieldFaceById);
    this.overlay.updateProjectiles(frame.projectiles || []);
    this.overlay.tickFx();
    this.updateCameraTracking(frame);
    this.overlay.orientBillboards(this.camera.quaternion);
    this.renderUi(frame);
    this.renderer.render(this.scene, this.camera);
  }

  computeFocusCenter(frame) { return computeFocusCenter(frame); }

  snapCamera(frame) { snapArenaCamera(this, THREE, frame); }

  updateCameraTracking(frame) { updateArenaCameraTracking(this, frame); }

  renderUi(frame) {
    const f0 = (frame.fighters || [])[0];
    const f1 = (frame.fighters || [])[1];
    document.getElementById('ca-tick-pill').textContent = `F#${frame.tick} · ${(frame.timeSec || 0).toFixed(2)}s`;
    document.getElementById('ca-winner').textContent = frame.winner || 'Active';

    const stamp = f0 && f1
      ? `F=${frame.tick} t=${frame.timeSec.toFixed(2)}s | ${f0.name}: ${f0.phase} [${f0.activeClip} ${(f0.clipNormTime * 100).toFixed(0)}%] HP=${f0.hp.toFixed(0)} | ${f1.name}: ${f1.phase} [${f1.activeClip} ${(f1.clipNormTime * 100).toFixed(0)}%] HP=${f1.hp.toFixed(0)}`
      : (f0 ? `F=${frame.tick} | ${f0.name}: ${this.auditOverrideClip || f0.activeClip} @ ${((this.auditOverrideClip ? this.auditOverrideNorm : f0.clipNormTime) * 100).toFixed(0)}%` : 'Idle');
    document.getElementById('ca-hud-stamp').textContent = stamp;

    const o = frame.oracles || {};
    const avgDrift = this.liveDriftSamples > 0 ? (this.liveDriftSumM / this.liveDriftSamples) : 0;
    const ok = (o.phantomHits || 0) === 0 && (o.nanCount || 0) === 0;
    const oEl = document.getElementById('ca-oracle-strip');
    oEl.className = 'ca-oracle-strip' + (ok ? '' : ' bad');
    oEl.textContent = `Oracles ${ok ? 'PASS' : 'FAIL'} | Phantom=${o.phantomHits || 0} Ghosts=${o.visualGhosts || 0} ReactLag=${o.reactionLagViolations || 0} LiveDrift=${avgDrift.toFixed(2)}m (max ${this.liveDriftMaxM.toFixed(2)}m)`;

    document.getElementById('ca-fighters').innerHTML = (frame.fighters || []).slice(0, 12).map(f => {
      const hpPct = Math.max(0, Math.min(100, (f.hp / Math.max(1, f.maxHp)) * 100));
      const stPct = Math.max(0, Math.min(100, (f.stamina / Math.max(1, f.maxStamina)) * 100));
      return `<div class="ca-fitem ${f.phase === 'Dead' ? 'dead' : ''}">
        <div><b>${f.name}</b> (${f.weapon} Lv${f.skillLevel}) · ${f.phase}</div>
        <div class="ca-mono">${f.activeClip} ${(f.clipNormTime * 100).toFixed(0)}% | Hits:${f.hitsLanded} Blk:${f.blocksCount} Par:${f.parriesCount}</div>
        <div class="ca-bar"><div class="ca-bar-hp ${f.faction === 'Zombie' ? 'z' : ''}" style="width:${hpPct}%"></div></div>
        <div class="ca-bar"><div class="ca-bar-st" style="width:${stPct}%"></div></div>
      </div>`;
    }).join('');

    const evs = frame.eventLogTail || [];
    document.getElementById('ca-event-count').textContent = String(o.totalEvents || evs.length);
    document.getElementById('ca-events').innerHTML = evs.slice(-16).reverse().map(e => {
      const cls = e.kind.includes('Hit') ? 'hit' : (e.kind === 'Parried' ? 'parry' : (e.kind === 'Blocked' ? 'block' : (e.kind.includes('Grab') ? 'grab' : '')));
      return `<div class="ca-ev ${cls}">F${e.tick} ${e.kind} #${e.attackerId}->#${e.defenderId} ${e.zone} dmg=${(e.damage || 0).toFixed(1)} d=${(e.bladeToCapsuleDistM || 0).toFixed(2)}m</div>`;
    }).join('');
  }

  bindUi() {
    document.getElementById('ca-reset').onclick = () => this.resetScenario(document.getElementById('ca-scenario').value, document.getElementById('ca-seed').value);
    document.getElementById('ca-scenario').onchange = e => this.resetScenario(e.target.value, document.getElementById('ca-seed').value);
    document.getElementById('ca-play').onclick = () => {
      this.playing = !this.playing;
      document.getElementById('ca-play').textContent = this.playing ? 'Pause' : 'Play';
    };
    document.getElementById('ca-step1').onclick = () => this.stepTicks(1);
    document.getElementById('ca-step5').onclick = () => this.stepTicks(5);
    document.getElementById('ca-debug').onchange = e => {
      this.overlay.setVisible(e.target.checked);
      this.renderer.render(this.scene, this.camera);
    };
    document.querySelectorAll('#ca-speeds .ca-seg-btn').forEach(btn => btn.onclick = () => {
      this.speed = Number(btn.dataset.spd) || 1;
      document.querySelectorAll('#ca-speeds .ca-seg-btn').forEach(b => b.setAttribute('aria-pressed', String(b === btn)));
    });
    document.querySelectorAll('#ca-cams .ca-seg-btn').forEach(btn => btn.onclick = () => {
      this.camPreset = btn.dataset.cam;
      document.querySelectorAll('#ca-cams .ca-seg-btn').forEach(b => b.setAttribute('aria-pressed', String(b === btn)));
      if (this.lastFrame) this.snapCamera(this.lastFrame);
    });
    document.getElementById('ca-clip-select').onchange = e => this.previewAuditClip(e.target.value, Number(document.getElementById('ca-clip-scrub').value) / 100);
    document.getElementById('ca-clip-scrub').oninput = e => {
      document.getElementById('ca-clip-pct').textContent = `${e.target.value}%`;
      this.previewAuditClip(document.getElementById('ca-clip-select').value, Number(e.target.value) / 100);
    };
    document.getElementById('ca-batch').onclick = async () => {
      const card = document.getElementById('ca-matrix-card');
      const pre = document.getElementById('ca-matrix-out');
      card.hidden = false;
      pre.textContent = 'Running Kenshi Lv1-100 x 1..20 zombie batch...';
      const data = await this.postJson('/api/combat-arena/batch', { seedsPerCell: 10 });
      pre.textContent = data.tableText || JSON.stringify(data, null, 2);
    };
  }

  async previewAuditClip(clipName, normTime, weaponKindOverride) {
    this.auditOverrideClip = clipName;
    this.auditOverrideNorm = Math.max(0, Math.min(0.999, normTime || 0));
    const meta = (this.catalog?.clips || []).find(c => c.id === clipName);
    if (meta) {
      document.getElementById('ca-clip-meta').textContent = `${meta.pack} | ${meta.weaponKind} | dir=${meta.direction} | dur=${meta.duration}s | rel=${meta.releaseStart}-${meta.releaseEnd} | reach=${meta.reachM}m`;
    }
    if (this.lastFrame?.fighters?.length) {
      const f0 = this.lastFrame.fighters[0];
      const wantWeapon = weaponKindOverride || meta?.weaponKind;
      const isZombieClip = String(clipName || '').startsWith('ZF_') || meta?.pack === 'zombie_combat';
      const wantFaction = isZombieClip ? 'Zombie' : 'Survivor';
      const wantSex = isZombieClip ? 'female' : 'male';
      const needsRebuild = (wantWeapon && f0.weapon !== wantWeapon) || f0.faction !== wantFaction || f0.sex !== wantSex;
      if (needsRebuild) {
        if (wantWeapon) f0.weapon = wantWeapon;
        f0.faction = wantFaction;
        f0.sex = wantSex;
        const old = this.actors.get(f0.id);
        if (old) {
          this.weapons.disposeHandle(old.weaponHandle);
          this.actorsRoot.remove(old.root);
          this.actors.delete(f0.id);
        }
      }
      await this.applyFrame(this.lastFrame);
      // Isolate single audited actor during closeup clip audits so no stray reference actor clips the tile border
      for (const [id, rec] of this.actors.entries()) {
        rec.root.visible = (id === f0.id);
      }
    }
  }

  startLoop() {
    let lastTs = performance.now();
    const tick = async now => {
      requestAnimationFrame(tick);
      const dt = Math.min(0.1, (now - lastTs) / 1000);
      lastTs = now;
      if (this.playing && !this._stepping) {
        this.accSec += dt * this.speed;
        const step = 1 / 30;
        if (this.accSec >= step) {
          const n = Math.min(6, Math.floor(this.accSec / step));
          this.accSec -= n * step;
          this._stepping = true;
          try { await this.stepTicks(n); } finally { this._stepping = false; }
        }
      } else {
        this.controls.update();
        this.renderer.render(this.scene, this.camera);
      }
    };
    requestAnimationFrame(tick);
  }

  exposeAutomation() {
    window.__combatArena = {
      isReady: () => this.ready,
      areGarmentsReady: () => {
        const st = this.garments.getStats();
        if (!st.maleLoaded) return false;
        const f0 = this.lastFrame?.fighters?.[0];
        if (!f0) return true;
        if (f0.sex === 'female' && !st.femaleLoaded) return false;
        const rec = this.actors.get(f0.id);
        return Boolean(rec?.rig?.userData?.wornOutfit);
      },
      listClips: () => Array.from(this.clipBank.keys()).sort(),
      setCleanCapture: on => {
        document.body.classList.toggle('capture-clean', Boolean(on));
        this.resize();
        this.overlay.orientBillboards(this.camera.quaternion);
        this.renderer.render(this.scene, this.camera);
      },
      setDebug: on => {
        this.overlay.setVisible(Boolean(on));
        document.getElementById('ca-debug').checked = Boolean(on);
        this.overlay.orientBillboards(this.camera.quaternion);
        this.renderer.render(this.scene, this.camera);
      },
      setFxVisible: on => {
        this.overlay.setFxVisible(Boolean(on));
        this.renderer.render(this.scene, this.camera);
      },
      setBlockLeadersVisible: on => {
        this.overlay.setBlockLeadersVisible(Boolean(on));
        this.renderer.render(this.scene, this.camera);
      },
      setDeathBadgesVisible: on => {
        this.overlay.setDeathBadgesVisible(Boolean(on));
        this.renderer.render(this.scene, this.camera);
      },
      setCameraPreset: preset => {
        this.camPreset = preset;
        if (this.lastFrame) this.snapCamera(this.lastFrame);
      },
      resetScenario: async (scenario, seed = 42) => this.resetScenario(scenario, seed),
      stepTicks: async (ticks = 1) => this.stepTicks(ticks),
      inspectClip: async (clipName, normTime, weaponKind) => {
        await this.previewAuditClip(clipName, normTime, weaponKind);
        this.snapCamera(this.lastFrame);
        return { clipName, normTime, loaded: this.clipBank.has(clipName) };
      },
      captureCanvasDataUrl: () => {
        this.overlay.orientBillboards(this.camera.quaternion);
        this.renderer.render(this.scene, this.camera);
        return this.renderer.domElement.toDataURL('image/png');
      },
      stitchSheetDataUrl: (tiles, sheetTitle) => stitchContactSheetDataUrl(tiles, sheetTitle),
      getDriftStats: () => ({
        samples: this.liveDriftSamples,
        avgDriftM: this.liveDriftSamples > 0 ? +(this.liveDriftSumM / this.liveDriftSamples).toFixed(4) : 0,
        maxDriftM: +this.liveDriftMaxM.toFixed(4),
        peak: this.liveDriftPeakInfo,
      }),
    };
  }
}

new CombatArenaApp();
