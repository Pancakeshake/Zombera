/* unity-wildlife-ambient.js - Unity Zombera Ambient World Life (02_World/Atmosphere):
   overhead flocking 3D V-wing birds, grazing & fleeing 3D deer and stray dogs on
   town outskirts, and pulsing golden dusk/night fireflies. */

const BIRD_COUNT = 10, DEER_COUNT = 4, DOG_COUNT = 3, FIREFLY_COUNT = 28;
const SPOOK_DIST = 11, FLEE_SPEED = 7.5, FIREFLY_DAY_CUTOFF = 0.55;
const TROT_PHASES = [0, Math.PI, Math.PI, 0], GALLOP_PHASES = [0, 0.55, Math.PI, Math.PI + 0.55];
const DEER_LEGS = [[-0.14, 0.38], [0.14, 0.38], [-0.14, -0.38], [0.14, -0.38]];
const DOG_LEGS = [[-0.105, 0.25], [0.105, 0.25], [-0.105, -0.25], [0.105, -0.25]];

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
const wrapAngle = a => { const r = (a + Math.PI) % (Math.PI * 2); return r < 0 ? r + Math.PI : r - Math.PI; };

function readPlayerPos(vp) {
  const p = vp?.getPlayerPos?.();
  return p && Number.isFinite(p.x) && Number.isFinite(p.z) ? { x: p.x, y: Number.isFinite(p.y) ? p.y : 0, z: p.z } : null;
}

function addParts(THREE, parent, specs, shadow = true) {
  for (const [geo, mat, x, y, z, rx = 0, ry = 0, rz = 0] of specs) {
    const m = new THREE.Mesh(geo, mat);
    m.position.set(x, y, z);
    if (rx || ry || rz) m.rotation.set(rx, ry, rz);
    m.castShadow = m.receiveShadow = shadow;
    parent.add(m);
  }
}

function createSharedAssets(THREE) {
  const std = (c, r = 0.82, m = 0.04) => new THREE.MeshStandardMaterial({ color: c, roughness: r, metalness: m });
  const glow = (c, o) => new THREE.MeshBasicMaterial({ color: c, transparent: true, opacity: o, depthWrite: false, blending: THREE.AdditiveBlending });
  return {
    geos: {
      birdBody: new THREE.BoxGeometry(0.10, 0.08, 0.36), birdWing: new THREE.BoxGeometry(0.42, 0.02, 0.13),
      birdTail: new THREE.BoxGeometry(0.13, 0.02, 0.11), deerTorso: new THREE.CylinderGeometry(0.20, 0.22, 0.94, 10),
      deerCap: new THREE.SphereGeometry(0.21, 9, 8), deerLegHi: new THREE.CylinderGeometry(0.052, 0.038, 0.42, 7),
      deerLegLo: new THREE.CylinderGeometry(0.034, 0.026, 0.36, 7), deerHoof: new THREE.CylinderGeometry(0.028, 0.034, 0.06, 6),
      deerNeck: new THREE.CylinderGeometry(0.082, 0.13, 0.54, 8), deerHead: new THREE.BoxGeometry(0.17, 0.17, 0.30),
      deerEar: new THREE.ConeGeometry(0.04, 0.15, 6), antlerMain: new THREE.CylinderGeometry(0.015, 0.022, 0.34, 6),
      antlerTine: new THREE.CylinderGeometry(0.01, 0.014, 0.18, 5), deerTail: new THREE.ConeGeometry(0.08, 0.24, 7),
      dogTorso: new THREE.CylinderGeometry(0.14, 0.15, 0.60, 9), dogCap: new THREE.SphereGeometry(0.145, 8, 7),
      dogLeg: new THREE.CylinderGeometry(0.04, 0.03, 0.40, 7), dogPaw: new THREE.BoxGeometry(0.062, 0.045, 0.09),
      dogNeck: new THREE.CylinderGeometry(0.082, 0.105, 0.22, 8), dogHead: new THREE.BoxGeometry(0.165, 0.155, 0.195),
      dogSnout: new THREE.BoxGeometry(0.095, 0.085, 0.155), dogNose: new THREE.BoxGeometry(0.042, 0.036, 0.03),
      dogEar: new THREE.ConeGeometry(0.04, 0.13, 5), dogTail: new THREE.CylinderGeometry(0.022, 0.042, 0.32, 6),
      fireflyCore: new THREE.SphereGeometry(0.055, 7, 6), fireflyHalo: new THREE.SphereGeometry(0.15, 7, 6)
    },
    mats: {
      birdBody: std(0x646e7a, 0.78, 0.06), birdWing: std(0x8893a2, 0.80, 0.05),
      deerCoat: std(0x8b6240, 0.82, 0.03), deerDark: std(0x2b2017, 0.72, 0.08),
      deerAntler: std(0xd8c9ae, 0.68, 0.05), deerTailWhite: std(0xf5f2eb, 0.88, 0.0),
      dogCharcoal: std(0x5c5346, 0.84, 0.04), dogTan: std(0x9c7b56, 0.82, 0.03),
      haloGold: glow(0xfef08a, 0.22), haloLime: glow(0xa3e635, 0.22)
    }
  };
}

function buildBirdMesh(THREE, { geos, mats }) {
  const group = new THREE.Group(), leftWing = new THREE.Group(), rightWing = new THREE.Group();
  group.rotation.order = 'YXZ';
  addParts(THREE, group, [[geos.birdBody, mats.birdBody, 0, 0, 0], [geos.birdTail, mats.birdBody, 0, 0.01, -0.25, 0.12]], false);
  leftWing.position.set(-0.045, 0.015, 0.02); rightWing.position.set(0.045, 0.015, 0.02);
  addParts(THREE, leftWing, [[geos.birdWing, mats.birdWing, -0.20, 0, -0.05, 0, 0.36]], false);
  addParts(THREE, rightWing, [[geos.birdWing, mats.birdWing, 0.20, 0, -0.05, 0, -0.36]], false);
  group.add(leftWing, rightWing);
  return { group, leftWing, rightWing };
}

function buildDeerMesh(THREE, { geos: g, mats: m }) {
  const root = new THREE.Group(), bodyGroup = new THREE.Group(), neckPivot = new THREE.Group(), tailPivot = new THREE.Group();
  root.add(bodyGroup);
  addParts(THREE, bodyGroup, [[g.deerTorso, m.deerCoat, 0, 0.94, 0, Math.PI * 0.5], [g.deerCap, m.deerCoat, 0, 0.95, 0.44], [g.deerCap, m.deerCoat, 0, 0.95, -0.44]]);
  const legs = DEER_LEGS.map(([lx, lz]) => {
    const leg = new THREE.Group(); leg.position.set(lx, 0.82, lz);
    addParts(THREE, leg, [[g.deerLegHi, m.deerCoat, 0, -0.21, 0], [g.deerLegLo, m.deerCoat, 0, -0.60, 0], [g.deerHoof, m.deerDark, 0, -0.79, 0.01]]);
    bodyGroup.add(leg); return leg;
  });
  neckPivot.position.set(0, 1.04, 0.44); tailPivot.position.set(0, 1.02, -0.56);
  const headSpecs = [[g.deerNeck, m.deerCoat, 0, 0.23, 0.09, 0.36], [g.deerHead, m.deerCoat, 0, 0.48, 0.24, 0.12], [g.dogNose, m.deerDark, 0, 0.45, 0.39]];
  for (const s of [-1, 1]) {
    headSpecs.push(
      [g.deerEar, m.deerCoat, s * 0.10, 0.59, 0.17, 0.15, 0, -s * 0.42],
      [g.antlerMain, m.deerAntler, s * 0.09, 0.69, 0.19, -0.18, 0, -s * 0.42],
      [g.antlerTine, m.deerAntler, s * 0.12, 0.72, 0.28, 0.45, 0, -s * 0.22],
      [g.antlerTine, m.deerAntler, s * 0.19, 0.84, 0.22, 0.12, 0, -s * 0.18]
    );
  }
  addParts(THREE, neckPivot, headSpecs);
  addParts(THREE, tailPivot, [[g.deerTail, m.deerTailWhite, 0, 0.02, -0.08, -0.85]]);
  bodyGroup.add(neckPivot, tailPivot);
  return { root, bodyGroup, neckPivot, tailPivot, legs };
}

function buildDogMesh(THREE, { geos: g, mats: m }, coat, accent) {
  const root = new THREE.Group(), bodyGroup = new THREE.Group(), neckPivot = new THREE.Group(), tailPivot = new THREE.Group();
  root.add(bodyGroup);
  addParts(THREE, bodyGroup, [[g.dogTorso, coat, 0, 0.50, 0, Math.PI * 0.5], [g.dogCap, coat, 0, 0.51, 0.27], [g.dogCap, coat, 0, 0.50, -0.27]]);
  const legs = DOG_LEGS.map(([lx, lz]) => {
    const leg = new THREE.Group(); leg.position.set(lx, 0.44, lz);
    addParts(THREE, leg, [[g.dogLeg, accent, 0, -0.20, 0], [g.dogPaw, m.deerDark, 0, -0.415, 0.015]]);
    bodyGroup.add(leg); return leg;
  });
  neckPivot.position.set(0, 0.57, 0.30); tailPivot.position.set(0, 0.56, -0.35);
  const headSpecs = [
    [g.dogNeck, coat, 0, 0.08, 0.06, 0.44], [g.dogHead, coat, 0, 0.19, 0.15],
    [g.dogSnout, accent, 0, 0.155, 0.28], [g.dogNose, m.deerDark, 0, 0.175, 0.36]
  ];
  for (const s of [-1, 1]) headSpecs.push([g.dogEar, coat, s * 0.066, 0.30, 0.12, 0.12, 0, -s * 0.22]);
  addParts(THREE, neckPivot, headSpecs);
  addParts(THREE, tailPivot, [[g.dogTail, coat, 0, 0.10, -0.10, -0.78]]);
  bodyGroup.add(neckPivot, tailPivot);
  return { root, bodyGroup, neckPivot, tailPivot, legs };
}

function buildFireflies(THREE, { geos, mats }, parent) {
  const list = [];
  for (let i = 0; i < FIREFLY_COUNT; i++) {
    const isLime = i % 3 === 0;
    const mat = new THREE.MeshBasicMaterial({
      color: isLime ? 0xa3e635 : 0xfef08a, transparent: true, opacity: 0.9,
      depthWrite: false, blending: THREE.AdditiveBlending
    });
    const group = new THREE.Group();
    group.add(new THREE.Mesh(geos.fireflyCore, mat), new THREE.Mesh(geos.fireflyHalo, isLime ? mats.haloLime : mats.haloGold));
    parent.add(group);
    const a = (i / FIREFLY_COUNT) * Math.PI * 2 + (i % 5) * 0.23, r = 3.4 + ((i * 3.17) % 9.4);
    list.push({
      group, mat, ox: Math.cos(a) * r, oz: Math.sin(a) * r, driftR: 0.55 + (i % 4) * 0.22,
      baseH: 0.85 + ((i * 0.43) % 1.42), bobH: 0.22 + (i % 3) * 0.06, phase: i * 1.13,
      fxFreq: 0.45 + (i % 5) * 0.09, fzFreq: 0.38 + (i % 4) * 0.11, fyFreq: 0.9 + (i % 3) * 0.22, pulseRate: 2.3 + (i % 5) * 0.42
    });
  }
  return list;
}

function updateBirds(birds, anchor, terrainY, simTime, step) {
  for (const b of birds) {
    b.angle += b.speed * b.dir * step;
    const x = anchor.x + Math.cos(b.angle) * b.radius + Math.sin(simTime * 0.32 + b.phase) * 1.1;
    const z = anchor.z + Math.sin(b.angle) * b.radius + Math.cos(simTime * 0.27 + b.phase) * 1.1;
    const alt = clamp(b.alt + Math.sin(simTime * 0.95 + b.phase) * 0.7, 28, 48);
    b.group.position.set(x, terrainY(x, z) + alt, z);
    b.group.rotation.set(0, Math.atan2(-Math.sin(b.angle) * b.dir, Math.cos(b.angle) * b.dir), -0.22 * b.dir);
    const flap = Math.sin(simTime * 7.5 + b.phase) * 0.58 + 0.14;
    b.leftWing.rotation.z = flap; b.rightWing.rotation.z = -flap;
  }
}

function triggerFlee(animal, fromX, fromZ, duration = 3.8) {
  let dx = animal.x - fromX, dz = animal.z - fromZ;
  if (Math.hypot(dx, dz) < 0.05) { dx = Math.cos(animal.phase); dz = Math.sin(animal.phase); }
  animal.state = 'flee'; animal.targetYaw = Math.atan2(dx, dz); animal.stateTimer = duration;
}

function pickIdleState(animal, anchor) {
  const next = animal.state === 'graze' ? 'wander' : 'graze';
  animal.state = next;
  animal.stateTimer = next === 'graze' ? 3.4 + (animal.id % 4) * 0.8 : 2.8 + (animal.id % 3) * 0.9;
  if (next !== 'wander') return;
  const dx = anchor.x - animal.x, dz = anchor.z - animal.z;
  animal.targetYaw = Math.hypot(dx, dz) > 22
    ? Math.atan2(dx, dz) + (Math.random() - 0.5) * 0.9
    : animal.yaw + (Math.random() - 0.5) * 2.1;
}

function animateAnimal(animal, speed, step, simTime) {
  const isDeer = animal.kind === 'deer';
  if (animal.state === 'graze') {
    for (const leg of animal.legs) leg.rotation.x *= Math.max(0, 1 - step * 8);
    animal.bodyGroup.position.y = 0;
    animal.neckPivot.rotation.x = (isDeer ? 0.68 : 0.44) + Math.sin(simTime * (isDeer ? 2.1 : 2.7) + animal.phase) * 0.13;
    animal.tailPivot.rotation.x = 0;
    animal.tailPivot.rotation.z = isDeer ? 0 : Math.sin(simTime * 4.8 + animal.phase) * 0.30;
    return;
  }
  const fleeing = animal.state === 'flee';
  animal.stride += step * (fleeing ? 14.5 : 5.8 + speed * 0.5);
  const amp = fleeing ? 0.76 : 0.35, phases = fleeing ? GALLOP_PHASES : TROT_PHASES;
  for (let i = 0; i < animal.legs.length; i++) animal.legs[i].rotation.x = Math.sin(animal.stride + phases[i]) * amp;
  animal.bodyGroup.position.y = Math.abs(Math.sin(animal.stride)) * (fleeing ? 0.10 : 0.028);
  animal.neckPivot.rotation.x = (fleeing ? -0.08 : 0.04) + Math.sin(animal.stride) * 0.06;
  animal.tailPivot.rotation.x = isDeer ? (fleeing ? 0.65 : 0.10) : 0;
  animal.tailPivot.rotation.z = isDeer ? 0 : Math.sin(simTime * (fleeing ? 11.5 : 7.5) + animal.phase) * 0.44;
}

function updateAnimal(animal, step, simTime, playerPos, anchor, terrainY) {
  const pDist = playerPos ? Math.hypot(animal.x - playerPos.x, animal.z - playerPos.z) : Infinity;
  if (pDist < SPOOK_DIST) triggerFlee(animal, playerPos.x, playerPos.z, 3.6);
  animal.stateTimer -= step;
  if (animal.state === 'flee' && animal.stateTimer <= 0) {
    if (pDist < SPOOK_DIST + 4) triggerFlee(animal, playerPos.x, playerPos.z, 2.0);
    else { animal.state = 'wander'; animal.stateTimer = 3.2; }
  } else if (animal.state !== 'flee' && animal.stateTimer <= 0) pickIdleState(animal, anchor);
  const speed = animal.state === 'flee' ? FLEE_SPEED : (animal.state === 'wander' ? animal.wanderSpeed : 0);
  const turnRate = animal.state === 'flee' ? 9.5 : 3.2;
  animal.yaw += wrapAngle(animal.targetYaw - animal.yaw) * Math.min(1, turnRate * step);
  animal.x += Math.sin(animal.yaw) * speed * step; animal.z += Math.cos(animal.yaw) * speed * step;
  animal.y = terrainY(animal.x, animal.z);
  animateAnimal(animal, speed, step, simTime);
  animal.root.position.set(animal.x, animal.y, animal.z);
  animal.root.rotation.y = animal.yaw;
}

function updateFireflies(fireflies, group, anchor, terrainY, simTime, day01, forceFireflies) {
  const visible = forceFireflies || day01 < FIREFLY_DAY_CUTOFF;
  group.visible = visible;
  if (!visible) return;
  const strength = forceFireflies ? 1 : clamp((FIREFLY_DAY_CUTOFF - day01) / 0.35, 0.3, 1);
  for (const f of fireflies) {
    const fx = anchor.x + f.ox + Math.sin(simTime * f.fxFreq + f.phase) * f.driftR;
    const fz = anchor.z + f.oz + Math.cos(simTime * f.fzFreq + f.phase * 1.3) * f.driftR;
    const h = clamp(f.baseH + Math.sin(simTime * f.fyFreq + f.phase * 0.7) * f.bobH, 0.5, 2.6);
    const pulse = 0.5 + 0.5 * Math.sin(simTime * f.pulseRate + f.phase);
    f.group.position.set(fx, terrainY(fx, fz) + h, fz);
    f.group.scale.setScalar(0.68 + pulse * 0.72);
    f.mat.opacity = (0.34 + pulse * 0.64) * strength;
  }
}

export function createUnityWildlifeAmbient(THREE, vp, extra) {
  const rootGroup = new THREE.Group(); rootGroup.name = 'unity-wildlife-ambient-3d';
  const ensureAttached = () => { const s = vp?.scene; if (s && rootGroup.parent !== s) s.add(rootGroup); };
  ensureAttached();

  const assets = createSharedAssets(THREE);
  const birdGroup = new THREE.Group(), animalGroup = new THREE.Group(), fireflyGroup = new THREE.Group();
  birdGroup.name = 'wildlife-birds'; animalGroup.name = 'wildlife-fauna'; fireflyGroup.name = 'wildlife-fireflies';
  rootGroup.add(birdGroup, animalGroup, fireflyGroup);

  const terrainY = (x, z) => { const y = extra?.terrainYAt?.(x, z); return Number.isFinite(y) ? y : 0; };
  const anchor = { x: 0, z: 0, pinned: false };
  let simTime = 0, initialized = false, forceFireflies = false, lastDay01 = 1;

  const birds = Array.from({ length: BIRD_COUNT }, (_, i) => {
    const m = buildBirdMesh(THREE, assets); birdGroup.add(m.group);
    return { ...m, angle: (i / BIRD_COUNT) * Math.PI * 2, speed: 0.34 + (i % 4) * 0.07, radius: 18 + (i % 5) * 3.5, alt: 30 + ((i * 2.7) % 15), phase: i * 0.91, dir: i % 2 === 0 ? 1 : -1 };
  });

  const animals = [];
  for (let i = 0; i < DEER_COUNT; i++) {
    const m = buildDeerMesh(THREE, assets); animalGroup.add(m.root);
    animals.push({ id: i, kind: 'deer', ...m, x: 0, y: 0, z: 0, yaw: i * 1.4, targetYaw: i * 1.4, state: i % 2 === 0 ? 'graze' : 'wander', stateTimer: 3.5 + i * 0.7, wanderSpeed: 1.55 + (i % 2) * 0.25, stride: i * 0.9, phase: i * 1.37 });
  }
  for (let i = 0; i < DOG_COUNT; i++) {
    const coat = i === 1 ? assets.mats.dogTan : assets.mats.dogCharcoal, accent = i === 1 ? assets.mats.dogCharcoal : assets.mats.dogTan;
    const m = buildDogMesh(THREE, assets, coat, accent); animalGroup.add(m.root);
    animals.push({ id: DEER_COUNT + i, kind: 'dog', ...m, x: 0, y: 0, z: 0, yaw: i * 2.1, targetYaw: i * 2.1, state: i === 2 ? 'graze' : 'wander', stateTimer: 2.8 + i * 0.8, wanderSpeed: 2.05 + (i % 2) * 0.25, stride: i * 1.2, phase: (DEER_COUNT + i) * 1.51 });
  }
  const fireflies = buildFireflies(THREE, assets, fireflyGroup);
  fireflyGroup.visible = false;

  function placeAround(cx, cz, minR, maxR) {
    const span = Math.max(1, maxR - minR);
    animals.forEach((a, idx) => {
      const ang = (idx / animals.length) * Math.PI * 2 + 0.28;
      const frac = a.kind === 'dog' ? (0.14 + (idx % 3) * 0.22) : (0.34 + (idx % 4) * 0.20);
      const r = clamp(minR + span * frac, minR, maxR);
      a.x = cx + Math.cos(ang) * r; a.z = cz + Math.sin(ang) * r; a.y = terrainY(a.x, a.z);
      a.yaw = a.targetYaw = ang + Math.PI * 0.55; a.state = idx % 2 === 0 ? 'graze' : 'wander'; a.stateTimer = 3.5 + (idx % 4) * 0.9;
      animateAnimal(a, 0, 0, simTime); a.root.position.set(a.x, a.y, a.z); a.root.rotation.y = a.yaw;
    });
    fireflies.forEach((f, i) => {
      const ang = (i / FIREFLY_COUNT) * Math.PI * 2 + (i % 4) * 0.19;
      const r = clamp(minR + ((i * 2.71) % Math.max(1, span - f.driftR)), minR, maxR - f.driftR);
      f.ox = Math.cos(ang) * r; f.oz = Math.sin(ang) * r;
    });
    birds.forEach((b, i) => { b.radius = clamp(Math.max(18, minR + 5) + (i % 5) * 3.2, 18, Math.max(32, maxR + 8)); });
    updateBirds(birds, anchor, terrainY, simTime, 0);
    updateFireflies(fireflies, fireflyGroup, anchor, terrainY, simTime, lastDay01, forceFireflies);
  }

  function spawnWildlifeNear(x, z) {
    ensureAttached();
    const p = readPlayerPos(vp);
    const cx = Number.isFinite(Number(x)) ? Number(x) : (p ? p.x : 0);
    const cz = Number.isFinite(Number(z)) ? Number(z) : (p ? p.z : 0);
    anchor.x = cx; anchor.z = cz; anchor.pinned = true; initialized = true;
    placeAround(cx, cz, 3.2, 13.6);
    return { x: cx, z: cz, deer: DEER_COUNT, dogs: DOG_COUNT, birds: BIRD_COUNT, fireflies: FIREFLY_COUNT };
  }

  function setForceFireflies(enabled) {
    forceFireflies = Boolean(enabled);
    updateFireflies(fireflies, fireflyGroup, anchor, terrainY, simTime, lastDay01, forceFireflies);
    return forceFireflies;
  }

  function spookNear(x, z, radius = 14) {
    const p = readPlayerPos(vp);
    const sx = Number.isFinite(Number(x)) ? Number(x) : (p ? p.x : anchor.x);
    const sz = Number.isFinite(Number(z)) ? Number(z) : (p ? p.z : anchor.z);
    const r = Math.max(1, Number(radius) || 14);
    let spooked = 0;
    for (const a of animals) if (Math.hypot(a.x - sx, a.z - sz) <= r) { triggerFlee(a, sx, sz, 4.2); spooked++; }
    return spooked;
  }

  function tick(dt, envState) {
    ensureAttached();
    const step = clamp(Number(dt) || 0, 0, 0.25);
    simTime += step;
    if (envState && Number.isFinite(envState.day01)) lastDay01 = envState.day01;
    const p = readPlayerPos(vp);
    if (!initialized) { anchor.x = p ? p.x : 0; anchor.z = p ? p.z : 0; initialized = true; placeAround(anchor.x, anchor.z, 12, 24); }
    else if (!anchor.pinned && p) { anchor.x = p.x; anchor.z = p.z; }
    updateBirds(birds, anchor, terrainY, simTime, step);
    for (const a of animals) updateAnimal(a, step, simTime, p, anchor, terrainY);
    updateFireflies(fireflies, fireflyGroup, anchor, terrainY, simTime, lastDay01, forceFireflies);
  }

  function getStats() {
    let fleeing = 0, grazing = 0, wandering = 0;
    for (const a of animals) { if (a.state === 'flee') fleeing++; else if (a.state === 'graze') grazing++; else wandering++; }
    return {
      birds: birds.length, deer: DEER_COUNT, dogs: DOG_COUNT, animals: animals.length,
      fleeing, grazing, wandering, fireflies: fireflies.length, firefliesVisible: fireflyGroup.visible,
      forceFireflies, anchor: { x: anchor.x, z: anchor.z, pinned: anchor.pinned },
      attached: Boolean(vp?.scene && rootGroup.parent === vp.scene)
    };
  }

  function dispose() {
    for (const f of fireflies) f.mat.dispose();
    fireflies.length = 0; birds.length = 0; animals.length = 0;
    if (rootGroup.parent) rootGroup.parent.remove(rootGroup);
    for (const geo of Object.values(assets.geos)) geo.dispose();
    for (const mat of Object.values(assets.mats)) mat.dispose();
  }

  return { tick, spawnWildlifeNear, setForceFireflies, spookNear, getStats, dispose };
}
