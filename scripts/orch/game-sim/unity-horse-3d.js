/* unity-horse-3d.js - Playable 3D Horse Riding controller matching Unity's HorseModel,
   HorseGait (Halt / Walk / Trot / Gallop), and PlayerFollowCamera horse profile. */

import { hAt } from '/world-viewer/app/world-loaders.js';

const MAX_GALLOP = 13.5, MAX_TROT = 6.8, MAX_REVERSE = -2.6;
const GAIT_HALT_MAX = 0.25, GAIT_WALK_MAX = 3.0, GAIT_TROT_MAX = 7.4;
const SADDLE_SEAT_Y = 1.12, DISMOUNT_SIDE = 1.6, REMOUNT_SNAP = 4.5;
const TRACKED_KEYS = new Set(['KeyW', 'KeyA', 'KeyS', 'KeyD', 'ShiftLeft', 'ShiftRight', 'Space']);
const GAIT_CFG = {
  Walk: { offsets: [0, Math.PI, Math.PI * 0.5, Math.PI * 1.5], bounce: 0.015, pitch: 0 },
  Trot: { offsets: [0, Math.PI, Math.PI, 0], bounce: 0.038, pitch: 0 },
  Gallop: { offsets: [0, 0.55, Math.PI, Math.PI + 0.55], bounce: 0.068, pitch: 0.05 }
};

function addParts(THREE, parent, specs) {
  for (const [geo, mat, pos, rot, scale] of specs) {
    const m = new THREE.Mesh(geo, mat);
    m.castShadow = m.receiveShadow = true;
    if (pos) m.position.set(pos[0], pos[1], pos[2]);
    if (rot) m.rotation.set(rot[0], rot[1], rot[2]);
    if (scale) m.scale.set(scale[0], scale[1], scale[2]);
    parent.add(m);
  }
}

function buildHorseLeg(THREE, mats, isFront, sideX, posZ) {
  const uLen = isFront ? 0.48 : 0.50, topR = isFront ? 0.088 : 0.115, midR = isFront ? 0.064 : 0.072;
  const pivot = new THREE.Group();
  pivot.position.set(sideX, isFront ? 1.02 : 1.04, posZ);
  pivot.userData.isFront = isFront;
  addParts(THREE, pivot, [
    [new THREE.CylinderGeometry(topR, midR, uLen, 9), mats.coat, [0, -uLen * 0.5, 0]],
    [new THREE.SphereGeometry(midR * 1.06, 8, 8), mats.darkCoat, [0, -uLen, 0]]
  ]);
  const lower = new THREE.Group();
  lower.position.set(0, -uLen, 0);
  addParts(THREE, lower, [
    [new THREE.CylinderGeometry(0.055, 0.044, 0.44, 8), mats.darkCoat, [0, -0.22, 0]],
    [new THREE.CylinderGeometry(0.052, 0.064, 0.11, 9), mats.hoof, [0, -0.485, 0.01]]
  ]);
  pivot.add(lower);
  pivot.userData.lowerPivot = lower;
  return pivot;
}

function buildHeadAndNeck(THREE, mats) {
  const neck = new THREE.Group();
  neck.position.set(0, 1.38, 0.62);
  addParts(THREE, neck, [
    [new THREE.CylinderGeometry(0.135, 0.24, 0.78, 12), mats.coat, [0, 0.28, 0.23], [0.64, 0, 0]],
    [new THREE.BoxGeometry(0.07, 0.66, 0.12), mats.mane, [0, 0.34, 0.12], [0.64, 0, 0]],
    [new THREE.SphereGeometry(0.165, 12, 10), mats.coat, [0, 0.63, 0.46], [0.48, 0, 0], [0.84, 0.94, 1.22]],
    [new THREE.CylinderGeometry(0.082, 0.122, 0.36, 10), mats.darkCoat, [0, 0.47, 0.65], [1.14, 0, 0]],
    [new THREE.ConeGeometry(0.042, 0.16, 7), mats.coat, [-0.085, 0.78, 0.42], [0.18, 0, 0.18]],
    [new THREE.ConeGeometry(0.042, 0.16, 7), mats.coat, [0.085, 0.78, 0.42], [0.18, 0, -0.18]],
    [new THREE.SphereGeometry(0.045, 7, 7), mats.mane, [0, 0.74, 0.50], null, [0.9, 0.8, 1.3]],
    [new THREE.TorusGeometry(0.098, 0.014, 6, 12), mats.saddle, [0, 0.52, 0.61], [1.14, 0, 0]],
    [new THREE.CylinderGeometry(0.012, 0.012, 0.20, 6), mats.metal, [0, 0.45, 0.66], [0, 0, Math.PI * 0.5]]
  ]);
  return neck;
}

function buildSaddleAndTack(THREE, mats) {
  const tack = new THREE.Group();
  const specs = [
    [new THREE.BoxGeometry(0.64, 0.10, 0.74), mats.blanket, [0, 1.44, 0.02]],
    [new THREE.BoxGeometry(0.48, 0.11, 0.56), mats.saddle, [0, 1.50, 0]],
    [new THREE.CylinderGeometry(0.068, 0.082, 0.40, 10), mats.saddle, [0, 1.58, 0.24], [0, 0, Math.PI * 0.5]],
    [new THREE.CylinderGeometry(0.064, 0.080, 0.42, 10), mats.saddle, [0, 1.59, -0.24], [0, 0, Math.PI * 0.5]]
  ];
  for (const sx of [-1, 1]) {
    specs.push(
      [new THREE.BoxGeometry(0.05, 0.34, 0.42), mats.saddle, [sx * 0.31, 1.29, 0.03], [0, 0, sx * 0.10]],
      [new THREE.BoxGeometry(0.026, 0.62, 0.04), mats.saddle, [sx * 0.33, 1.07, 0.08]],
      [new THREE.TorusGeometry(0.062, 0.014, 6, 12), mats.metal, [sx * 0.34, 0.73, 0.08], [0, Math.PI * 0.5, 0]]
    );
  }
  addParts(THREE, tack, specs);
  return tack;
}

export function buildHorseMesh(THREE) {
  const mk = (c, r, m) => new THREE.MeshStandardMaterial({ color: c, roughness: r, metalness: m });
  const mats = {
    coat: mk(0x6b3e26, 0.78, 0.04), darkCoat: mk(0x472716, 0.82, 0.04),
    mane: mk(0x1d1612, 0.88, 0.05), hoof: mk(0x1d1612, 0.46, 0.12),
    saddle: mk(0x3c2618, 0.62, 0.08), blanket: mk(0x594836, 0.92, 0), metal: mk(0x8a8f96, 0.32, 0.82)
  };
  const root = new THREE.Group(), bodyGroup = new THREE.Group();
  root.name = 'gs-player-horse';
  root.add(bodyGroup);
  addParts(THREE, bodyGroup, [
    [new THREE.CylinderGeometry(0.30, 0.32, 1.12, 14), mats.coat, [0, 1.18, 0], [Math.PI * 0.5, 0, 0], [0.92, 1, 1]],
    [new THREE.SphereGeometry(0.34, 14, 12), mats.coat, [0, 1.22, 0.54], null, [0.94, 1.05, 1.08]],
    [new THREE.SphereGeometry(0.25, 12, 10), mats.coat, [0, 1.05, 0.64], null, [0.86, 0.84, 0.78]],
    [new THREE.SphereGeometry(0.36, 14, 12), mats.coat, [0, 1.23, -0.56], null, [0.96, 1.04, 1.12]],
    [new THREE.SphereGeometry(0.22, 10, 8), mats.coat, [0, 1.44, 0.42], null, [0.68, 0.55, 0.92]]
  ]);
  const neckPivot = buildHeadAndNeck(THREE, mats), tailPivot = new THREE.Group();
  tailPivot.position.set(0, 1.34, -0.90);
  addParts(THREE, tailPivot, [
    [new THREE.CylinderGeometry(0.052, 0.078, 0.28, 8), mats.mane, [0, -0.10, -0.06], [0.42, 0, 0]],
    [new THREE.CylinderGeometry(0.088, 0.036, 0.72, 9), mats.mane, [0, -0.52, -0.13], [0.12, 0, 0]]
  ]);
  const legs = [
    buildHorseLeg(THREE, mats, true, -0.22, 0.54), buildHorseLeg(THREE, mats, true, 0.22, 0.54),
    buildHorseLeg(THREE, mats, false, -0.23, -0.56), buildHorseLeg(THREE, mats, false, 0.23, -0.56)
  ];
  bodyGroup.add(neckPivot, buildSaddleAndTack(THREE, mats), tailPivot, ...legs);
  root.traverse(n => { if (n.isMesh) { n.castShadow = true; n.receiveShadow = true; } });
  return { root, bodyGroup, neckPivot, tailPivot, legs };
}

const computeGait = s => (s < GAIT_HALT_MAX ? 'Halt' : (s < GAIT_WALK_MAX ? 'Walk' : (s <= GAIT_TROT_MAX ? 'Trot' : 'Gallop')));
const strideFreq = (g, s) => (g === 'Gallop' ? 9.2 + (s - GAIT_TROT_MAX) * 0.5 : (g === 'Trot' ? 5.6 + (s - GAIT_WALK_MAX) * 0.65 : 2.8 + s * 1.2));
const turnRateFor = s => (s < 0.3 ? 1.55 : (s > 8.0 ? 1.45 : 2.15));
const terrainY = (vp, x, z, fb) => (vp.world && vp.world.terrain ? hAt(vp.world.terrain, x, z) : fb);
const keyAxis = (keys, pos, neg) => (keys.has(pos) ? 1 : 0) - (keys.has(neg) ? 1 : 0);

function advanceForward(speed, galloping, dt) {
  const cap = galloping ? MAX_GALLOP : MAX_TROT;
  return speed < cap ? Math.min(cap, speed + dt * (galloping ? 8.8 : 5.8)) : Math.max(cap, speed - dt * 6.5);
}

function updateRiderSpeed(speed, accel, galloping, braking, dt) {
  if (braking) return speed * Math.max(0, 1 - dt * 7.5);
  if (accel > 0) return advanceForward(speed, galloping, dt);
  if (accel < 0) return speed > 0 ? Math.max(0, speed - dt * 11.0) : Math.max(MAX_REVERSE, speed - dt * 4.2);
  const coast = speed * Math.max(0, 1 - dt * 3.6);
  return Math.abs(coast) < 0.03 ? 0 : coast;
}

function relaxHorseRig(horse, anim, dt) {
  const keep = 1 - Math.min(1, dt * 8);
  for (const leg of horse.legs) {
    leg.rotation.x *= keep;
    if (leg.userData.lowerPivot) leg.userData.lowerPivot.rotation.x *= keep;
  }
  horse.bodyGroup.position.y *= keep;
  horse.bodyGroup.rotation.x *= keep;
  horse.neckPivot.rotation.x = Math.sin(anim.tailPhase * 0.5) * 0.025;
}

function applyLegStride(legs, phase, offsets, amp) {
  for (let i = 0; i < 4; i++) {
    const leg = legs[i], p = phase + offsets[i], lower = leg.userData.lowerPivot;
    leg.rotation.x = Math.sin(p) * amp;
    if (!lower) continue;
    const bend = Math.max(0, Math.cos(p)) * amp * 0.85;
    lower.rotation.x = leg.userData.isFront ? bend : -bend * 0.65;
  }
}

function animateHorseRig(horse, speed, gait, anim, dt) {
  const absSpd = Math.abs(speed);
  anim.tailPhase += dt * (1.6 + absSpd * 0.42);
  horse.tailPivot.rotation.z = Math.sin(anim.tailPhase) * (0.12 + Math.min(0.24, absSpd * 0.02));
  horse.tailPivot.rotation.x = 0.08 + Math.min(0.46, absSpd * 0.034);
  if (absSpd < 0.18) { relaxHorseRig(horse, anim, dt); return 0; }
  anim.stridePhase += dt * strideFreq(gait, absSpd) * (speed < 0 ? -0.75 : 1);
  const cfg = GAIT_CFG[gait] || GAIT_CFG.Walk;
  applyLegStride(horse.legs, anim.stridePhase, cfg.offsets, Math.min(0.68, 0.18 + absSpd * 0.038));
  const bounce = (0.5 - 0.5 * Math.cos(anim.stridePhase * 2)) * cfg.bounce;
  horse.bodyGroup.position.y = bounce;
  horse.bodyGroup.rotation.x = Math.sin(anim.stridePhase) * cfg.pitch;
  horse.neckPivot.rotation.x = Math.sin(anim.stridePhase) * Math.min(0.14, absSpd * 0.012);
  return bounce;
}

export function createCloneHorseRider(THREE, vp, st, extra, audio) {
  const { unityCam, playtest, stepNow } = extra || {};
  let mounted = false, horse = null, speed = 0, syncAccum = 0, hoofAccum = 0;
  let hx = 0, hy = 0, hz = 0, hyaw = 0, horseY = 0;
  const anim = { stridePhase: 0, tailPhase: 0 }, keys = new Set();

  window.addEventListener('keydown', ev => {
    if (ev.target && ['INPUT', 'SELECT', 'TEXTAREA'].includes(ev.target.tagName)) return;
    if (TRACKED_KEYS.has(ev.code)) keys.add(ev.code);
  });
  window.addEventListener('keyup', ev => keys.delete(ev.code));
  window.addEventListener('blur', () => keys.clear());

  const isDriverActive = () => Boolean(extra && extra.driver && extra.driver.isDriving && extra.driver.isDriving());

  function syncPlayerPose(x, y, z, yaw, seatOffset) {
    const riderY = y + seatOffset;
    const vis = vp.playerVisual && vp.playerVisual.root;
    if (vis) { vis.visible = true; vis.position.set(x, riderY, z); vis.rotation.y = yaw; }
    const ps = vp.playerState;
    if (!ps) return;
    ps.x = ps.tx = x; ps.y = ps.ty = riderY; ps.z = ps.tz = z; ps.yaw = ps.tyaw = yaw; ps.active = true;
  }

  function mount() {
    if (mounted) return true;
    if (isDriverActive()) return false;
    const p = vp.getPlayerPos(), isNew = !horse;
    if (isNew) { horse = buildHorseMesh(THREE); (vp.worldGroup || vp.scene).add(horse.root); }
    if (isNew || Math.hypot(p.x - hx, p.z - hz) > REMOUNT_SNAP) {
      hx = p.x; hz = p.z; hy = Math.max(p.y, terrainY(vp, hx, hz, p.y)); hyaw = p.yaw || 0;
    }
    horseY = hy; speed = 0; hoofAccum = 0; mounted = true;
    horse.root.position.set(hx, hy, hz); horse.root.rotation.y = hyaw; horse.root.visible = true;
    animateHorseRig(horse, 0, 'Halt', anim, 1);
    syncPlayerPose(hx, hy, hz, hyaw, SADDLE_SEAT_Y);
    if (unityCam && unityCam.pushProfile) unityCam.pushProfile('horse', 16.8, 7.2, 0.10);
    if (playtest && playtest.act) playtest.act('riding.mount', {});
    if (audio && audio.playBank) audio.playBank('footstep.dirt', { volume: 0.6 });
    return true;
  }

  function dismount() {
    if (!mounted) return false;
    mounted = false; speed = 0; hoofAccum = 0;
    if (horse) animateHorseRig(horse, 0, 'Halt', anim, 1);
    if (unityCam && unityCam.popProfile) unityCam.popProfile('horse');
    const exitX = hx + Math.cos(hyaw) * DISMOUNT_SIDE, exitZ = hz - Math.sin(hyaw) * DISMOUNT_SIDE;
    st.pendingTeleportPlayer = { x: exitX, z: exitZ };
    syncPlayerPose(exitX, terrainY(vp, exitX, exitZ, hy), exitZ, hyaw, 0);
    if (playtest && playtest.act) playtest.act('riding.mount', {});
    if (stepNow) stepNow(1);
    if (audio && audio.playBank) audio.playBank('footstep.dirt', { volume: 0.5 });
    return true;
  }

  function tickHoofbeats(absSpd, dt) {
    if (absSpd < 0.35) { hoofAccum = 0; return; }
    hoofAccum += dt;
    if (hoofAccum < Math.max(0.15, 0.56 - absSpd * 0.032)) return;
    hoofAccum = 0;
    if (audio && audio.playBank) audio.playBank('footstep.dirt', { volume: 0.32, pitchJitter: 0.12 });
  }

  function tick(rawDt) {
    const dt = Math.min(0.1, Math.max(0, Number(rawDt) || 0));
    if (!horse) return;
    if (!mounted) { animateHorseRig(horse, 0, 'Halt', anim, dt); return; }
    if (isDriverActive()) return;
    const accel = keyAxis(keys, 'KeyW', 'KeyS'), steer = keyAxis(keys, 'KeyA', 'KeyD');
    speed = updateRiderSpeed(speed, accel, keys.has('ShiftLeft') || keys.has('ShiftRight'), keys.has('Space'), dt);
    const absSpd = Math.abs(speed);
    hyaw += steer * turnRateFor(absSpd) * (speed < -0.15 ? -1 : 1) * dt;
    hx += Math.sin(hyaw) * speed * dt; hz += Math.cos(hyaw) * speed * dt;
    const ty = terrainY(vp, hx, hz, hy);
    hy = absSpd > 0.15 ? Math.max(ty, horseY - Math.max(0.06, dt * 14)) : Math.max(ty, horseY);
    horseY = hy;
    horse.root.position.set(hx, hy, hz); horse.root.rotation.y = hyaw;
    syncPlayerPose(hx, hy, hz, hyaw, SADDLE_SEAT_Y + animateHorseRig(horse, speed, computeGait(absSpd), anim, dt));
    tickHoofbeats(absSpd, dt);
    syncAccum += dt;
    if (syncAccum >= 0.35 && absSpd > 0.35) { syncAccum = 0; st.pendingTeleportPlayer = { x: hx, z: hz }; }
  }

  return {
    toggleMount: () => (mounted ? (dismount(), false) : mount()),
    mount, dismount, tick,
    isMounted: () => mounted,
    getGait: () => computeGait(Math.abs(speed)),
    getSpeedMps: () => Number(Math.abs(speed).toFixed(2)),
    getHorsePos: () => (horse ? { x: hx, y: hy, z: hz, yaw: hyaw } : null)
  };
}
