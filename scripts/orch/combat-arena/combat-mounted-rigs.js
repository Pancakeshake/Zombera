/* combat-mounted-rigs.js - Phase 2 3D carrier rigs (real svp_sedan1 / svp_jeep1 GLBs,
   sculpted galloping Horse, detailed Motorcycle with spinning spoked wheels), speed streaks,
   and mounted rider seated / car-window lean-out / couched-lance posture alignment.
   Zero-overhead no-op on non-mounted scenarios (Sheets 1..8 completely untouched). */

function addParts(THREE, parent, specs) {
  for (const [geo, mat, pos, rot, scale] of specs) {
    const m = new THREE.Mesh(geo, mat);
    m.castShadow = true; m.receiveShadow = true; m.frustumCulled = false;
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

function buildHorseCarrier(THREE) {
  const mk = (c, r, m) => new THREE.MeshStandardMaterial({ color: c, roughness: r, metalness: m });
  const mats = {
    coat: mk(0x7c4527, 0.76, 0.04), darkCoat: mk(0x4b2816, 0.80, 0.04),
    mane: mk(0x1a1410, 0.88, 0.05), hoof: mk(0x1a1816, 0.46, 0.12),
    saddle: mk(0x3f2616, 0.60, 0.08), blanket: mk(0x6b5742, 0.90, 0), metal: mk(0x9ca3af, 0.30, 0.65)
  };
  const root = new THREE.Group(), body = new THREE.Group();
  root.add(body);
  addParts(THREE, body, [
    [new THREE.CylinderGeometry(0.30, 0.32, 1.12, 14), mats.coat, [0, 1.18, 0], [Math.PI * 0.5, 0, 0], [0.92, 1, 1]],
    [new THREE.SphereGeometry(0.34, 14, 12), mats.coat, [0, 1.22, 0.54], null, [0.94, 1.05, 1.08]],
    [new THREE.SphereGeometry(0.25, 12, 10), mats.coat, [0, 1.05, 0.64], null, [0.86, 0.84, 0.78]],
    [new THREE.SphereGeometry(0.36, 14, 12), mats.coat, [0, 1.23, -0.56], null, [0.96, 1.04, 1.12]],
    [new THREE.SphereGeometry(0.22, 10, 8), mats.coat, [0, 1.44, 0.42], null, [0.68, 0.55, 0.92]],
    [new THREE.BoxGeometry(0.62, 0.10, 0.72), mats.blanket, [0, 1.44, 0.02]],
    [new THREE.BoxGeometry(0.46, 0.11, 0.54), mats.saddle, [0, 1.50, 0]],
    [new THREE.CylinderGeometry(0.066, 0.080, 0.38, 10), mats.saddle, [0, 1.57, 0.24], [0, 0, Math.PI * 0.5]],
    [new THREE.CylinderGeometry(0.062, 0.078, 0.40, 10), mats.saddle, [0, 1.58, -0.24], [0, 0, Math.PI * 0.5]],
  ]);
  for (const sx of [-1, 1]) {
    addParts(THREE, body, [
      [new THREE.BoxGeometry(0.045, 0.34, 0.40), mats.saddle, [sx * 0.30, 1.29, 0.03], [0, 0, sx * 0.10]],
      [new THREE.BoxGeometry(0.024, 0.60, 0.038), mats.saddle, [sx * 0.32, 1.07, 0.08]],
      [new THREE.TorusGeometry(0.060, 0.013, 6, 12), mats.metal, [sx * 0.33, 0.74, 0.08], [0, Math.PI * 0.5, 0]]
    ]);
  }
  const neck = new THREE.Group();
  neck.position.set(0, 1.38, 0.62);
  addParts(THREE, neck, [
    [new THREE.CylinderGeometry(0.135, 0.24, 0.78, 12), mats.coat, [0, 0.28, 0.23], [0.64, 0, 0]],
    [new THREE.BoxGeometry(0.07, 0.66, 0.12), mats.mane, [0, 0.34, 0.12], [0.64, 0, 0]],
    [new THREE.SphereGeometry(0.165, 12, 10), mats.coat, [0, 0.63, 0.46], [0.48, 0, 0], [0.84, 0.94, 1.22]],
    [new THREE.CylinderGeometry(0.082, 0.122, 0.36, 10), mats.darkCoat, [0, 0.47, 0.65], [1.14, 0, 0]],
    [new THREE.ConeGeometry(0.042, 0.16, 7), mats.coat, [-0.085, 0.78, 0.42], [0.18, 0, 0.18]],
    [new THREE.ConeGeometry(0.042, 0.16, 7), mats.coat, [0.085, 0.78, 0.42], [0.18, 0, -0.18]],
    [new THREE.TorusGeometry(0.098, 0.014, 6, 12), mats.saddle, [0, 0.52, 0.61], [1.14, 0, 0]],
    [new THREE.CylinderGeometry(0.012, 0.012, 0.20, 6), mats.metal, [0, 0.45, 0.66], [0, 0, Math.PI * 0.5]],
    [new THREE.CylinderGeometry(0.008, 0.008, 0.72, 6), mats.saddle, [-0.11, 0.34, 0.32], [1.15, 0.12, 0]],
    [new THREE.CylinderGeometry(0.008, 0.008, 0.72, 6), mats.saddle, [0.11, 0.34, 0.32], [1.15, -0.12, 0]],
  ]);
  const tail = new THREE.Group();
  tail.position.set(0, 1.34, -0.90);
  addParts(THREE, tail, [
    [new THREE.CylinderGeometry(0.052, 0.078, 0.28, 8), mats.mane, [0, -0.10, -0.06], [0.42, 0, 0]],
    [new THREE.CylinderGeometry(0.088, 0.036, 0.72, 9), mats.mane, [0, -0.52, -0.13], [0.12, 0, 0]]
  ]);
  const legs = [
    buildHorseLeg(THREE, mats, true, -0.22, 0.54), buildHorseLeg(THREE, mats, true, 0.22, 0.54),
    buildHorseLeg(THREE, mats, false, -0.23, -0.56), buildHorseLeg(THREE, mats, false, 0.23, -0.56)
  ];
  body.add(neck, tail, ...legs);
  return { root, kind: 'horse', body, neck, tail, legs };
}

function buildSpokedWheel(THREE, tireMat, rimMat, radius, width) {
  const grp = new THREE.Group();
  const tire = new THREE.Mesh(new THREE.TorusGeometry(radius - width * 0.38, width * 0.42, 10, 22), tireMat);
  tire.rotation.y = Math.PI * 0.5;
  tire.castShadow = true;
  const hub = new THREE.Mesh(new THREE.CylinderGeometry(0.055, 0.055, width * 0.9, 10), rimMat);
  hub.rotation.z = Math.PI * 0.5;
  grp.add(tire, hub);
  const spokeGeo = new THREE.CylinderGeometry(0.008, 0.008, (radius - 0.06) * 2, 5);
  for (let i = 0; i < 6; i++) {
    const sp = new THREE.Mesh(spokeGeo, rimMat);
    sp.rotation.x = (i / 6) * Math.PI;
    grp.add(sp);
  }
  return grp;
}

function buildMotorcycleCarrier(THREE) {
  const mk = (c, r, m) => new THREE.MeshStandardMaterial({ color: c, roughness: r, metalness: m });
  const mats = {
    tire: mk(0x16181d, 0.86, 0.08), chrome: mk(0xcbd5e1, 0.24, 0.62),
    frame: mk(0x272d38, 0.48, 0.35), tank: mk(0xb91c1c, 0.34, 0.32),
    seat: mk(0x1f1d1b, 0.78, 0.06), engine: mk(0x475569, 0.44, 0.45),
    head: new THREE.MeshBasicMaterial({ color: 0xfef3c7 }),
    tail: new THREE.MeshBasicMaterial({ color: 0xef4444 }),
  };
  const root = new THREE.Group();
  const frontW = buildSpokedWheel(THREE, mats.tire, mats.chrome, 0.33, 0.13);
  frontW.position.set(0, 0.33, 0.74);
  const rearW = buildSpokedWheel(THREE, mats.tire, mats.chrome, 0.32, 0.16);
  rearW.position.set(0, 0.32, -0.72);
  root.add(frontW, rearW);
  addParts(THREE, root, [
    // Frame spine, engine block, sculpted fuel tank & contoured leather saddle
    [new THREE.CylinderGeometry(0.042, 0.048, 1.18, 8), mats.frame, [0, 0.66, 0.04], [1.34, 0, 0]],
    [new THREE.BoxGeometry(0.28, 0.34, 0.44), mats.engine, [0, 0.46, 0.02]],
    [new THREE.CylinderGeometry(0.095, 0.095, 0.24, 10), mats.chrome, [0, 0.56, 0.14], [0.42, 0, 0]],
    [new THREE.CylinderGeometry(0.095, 0.095, 0.24, 10), mats.chrome, [0, 0.56, -0.08], [-0.42, 0, 0]],
    [new THREE.SphereGeometry(0.21, 12, 10), mats.tank, [0, 0.86, 0.26], null, [0.85, 0.72, 1.48]],
    [new THREE.BoxGeometry(0.26, 0.11, 0.62), mats.seat, [0, 0.79, -0.26], [-0.08, 0, 0]],
    [new THREE.BoxGeometry(0.20, 0.06, 0.42), mats.tank, [0, 0.74, -0.68], [-0.28, 0, 0]],
    // Twin front forks, handlebars, grips, headlight & taillight
    [new THREE.CylinderGeometry(0.024, 0.024, 0.76, 8), mats.chrome, [-0.11, 0.68, 0.61], [-0.38, 0, 0]],
    [new THREE.CylinderGeometry(0.024, 0.024, 0.76, 8), mats.chrome, [0.11, 0.68, 0.61], [-0.38, 0, 0]],
    [new THREE.CylinderGeometry(0.020, 0.020, 0.78, 8), mats.chrome, [0, 1.02, 0.46], [0, 0, Math.PI * 0.5]],
    [new THREE.CylinderGeometry(0.026, 0.026, 0.14, 8), mats.seat, [-0.36, 1.02, 0.46], [0, 0, Math.PI * 0.5]],
    [new THREE.CylinderGeometry(0.026, 0.026, 0.14, 8), mats.seat, [0.36, 1.02, 0.46], [0, 0, Math.PI * 0.5]],
    [new THREE.CylinderGeometry(0.09, 0.075, 0.14, 12), mats.frame, [0, 0.90, 0.64], [Math.PI * 0.5, 0, 0]],
    [new THREE.CircleGeometry(0.082, 12), mats.head, [0, 0.90, 0.715]],
    [new THREE.BoxGeometry(0.14, 0.06, 0.04), mats.tail, [0, 0.74, -0.89]],
    // Twin chrome exhaust pipes & rear swingarm
    [new THREE.CylinderGeometry(0.032, 0.038, 0.92, 8), mats.chrome, [-0.18, 0.34, -0.34], [Math.PI * 0.5 - 0.12, 0, 0]],
    [new THREE.CylinderGeometry(0.032, 0.038, 0.92, 8), mats.chrome, [0.18, 0.34, -0.34], [Math.PI * 0.5 - 0.12, 0, 0]],
  ]);
  return { root, kind: 'motorcycle', wheels: [frontW, rearW] };
}

function addSpeedStreaks(THREE, parent, halfW, halfL) {
  const grp = new THREE.Group();
  const mat = new THREE.MeshBasicMaterial({ color: 0xbae6fd, transparent: true, opacity: 0.48, depthWrite: false, side: THREE.DoubleSide });
  for (const [sx, sy, len] of [[-halfW * 0.85, 0.45, 2.2], [halfW * 0.85, 0.45, 2.2], [0, 1.05, 1.8]]) {
    const m = new THREE.Mesh(new THREE.PlaneGeometry(0.045, len), mat);
    m.rotation.x = -Math.PI * 0.5; m.position.set(sx, sy, -halfL - len * 0.55); m.renderOrder = 6; grp.add(m);
  }
  grp.add(new THREE.ArrowHelper(new THREE.Vector3(0, 0, 1), new THREE.Vector3(0, 0.08, halfL + 0.15), 1.35, 0xfbbf24, 0.34, 0.22));
  parent.add(grp);
  return grp;
}

function rotateBoneLocal(THREE, bone, ax, rad) {
  if (bone && rad) bone.quaternion.multiply(new THREE.Quaternion().setFromAxisAngle(new THREE.Vector3(ax[0], ax[1], ax[2]).normalize(), rad));
}

function rotateBoneWorld(THREE, bone, axisW, rad) {
  if (!bone || !bone.parent || !rad) return;
  const pQ = bone.parent.getWorldQuaternion(new THREE.Quaternion());
  const cQ = bone.getWorldQuaternion(new THREE.Quaternion()).premultiply(new THREE.Quaternion().setFromAxisAngle(axisW, rad));
  bone.quaternion.copy(pQ.invert().multiply(cQ)); bone.updateMatrixWorld(true);
}

function aimBoneWorld(THREE, bone, childBone, targetDirW) {
  if (!bone || !childBone || !bone.parent) return;
  const cur = childBone.getWorldPosition(new THREE.Vector3()).sub(bone.getWorldPosition(new THREE.Vector3()));
  if (cur.lengthSq() < 1e-6) return;
  const qD = new THREE.Quaternion().setFromUnitVectors(cur.normalize(), targetDirW.clone().normalize());
  const pQ = bone.parent.getWorldQuaternion(new THREE.Quaternion());
  bone.quaternion.copy(pQ.invert().multiply(bone.getWorldQuaternion(new THREE.Quaternion()).premultiply(qD)));
  bone.updateMatrixWorld(true);
}

function findBone(root, name) {
  let hit = null; root?.traverse(n => { if (!hit && n.name === name) hit = n; }); return hit;
}

function applyVehicleWindowGlass(THREE, model, isJeep) {
  const glassMat = new THREE.MeshStandardMaterial({ color: 0x38bdf8, roughness: 0.15, metalness: 0.1, transparent: true, opacity: isJeep ? 0.22 : 0.06, depthWrite: false, side: THREE.DoubleSide });
  const toAdd = [];
  model.traverse(n => {
    if (!n.isMesh || !n.geometry?.index) return;
    const pos = n.geometry.getAttribute('position');
    if (!pos) return;
    const idx = n.geometry.index.array, keep = [], glass = [];
    for (let i = 0; i < idx.length; i += 3) {
      const a = idx[i], b = idx[i + 1], c = idx[i + 2];
      const cx = (pos.getX(a) + pos.getX(b) + pos.getX(c)) / 3, cy = (pos.getY(a) + pos.getY(b) + pos.getY(c)) / 3, cz = (pos.getZ(a) + pos.getZ(b) + pos.getZ(c)) / 3;
      const ux = pos.getX(b) - pos.getX(a), uy = pos.getY(b) - pos.getY(a), uz = pos.getZ(b) - pos.getZ(a);
      const vx = pos.getX(c) - pos.getX(a), vy = pos.getY(c) - pos.getY(a), vz = pos.getZ(c) - pos.getZ(a);
      const nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
      const nLen = Math.hypot(nx, ny, nz) || 1;
      const hit = isJeep
        ? (cy > 1.08 && cy < 1.50 && cz > 0.06 && cz < 0.30 && Math.abs(cx) < 0.66 && Math.abs(nz / nLen) > 0.65)
        : (cy > 0.96 && cy < 1.36 && cz > -0.10 && cz < 0.62 && Math.abs(cx) > 0.56 && Math.abs(nx / nLen) > 0.58);
      if (hit) glass.push(a, b, c); else keep.push(a, b, c);
    }
    if (!glass.length) return;
    const gGeo = n.geometry.clone(); gGeo.setIndex(glass);
    n.geometry = n.geometry.clone(); n.geometry.setIndex(keep);
    const gm = new THREE.Mesh(gGeo, glassMat); gm.renderOrder = 6; gm.frustumCulled = false;
    toAdd.push([n.parent, gm, n]);
  });
  for (const [par, gm, src] of toAdd) {
    if (!par) continue;
    gm.position.copy(src.position); gm.quaternion.copy(src.quaternion); gm.scale.copy(src.scale); par.add(gm);
  }
}

export function createMountedRigManager(THREE, scene, loader) {
  const carriersRoot = new THREE.Group();
  carriersRoot.name = 'CombatMountedCarriers';
  scene.add(carriersRoot);

  const glbCache = new Map();
  const carrierEntries = new Map();
  let pendingLoads = 0;
  let lastScenario = '';

  function refreshReadyFlag() {
    let ok = pendingLoads === 0;
    if (ok) { for (const e of carrierEntries.values()) { if (e.kind === 'vehicle' && !e.loaded) { ok = false; break; } } }
    window.__mountedReady = ok;
  }

  function loadVehicleGlb(modelId) {
    if (glbCache.has(modelId)) return glbCache.get(modelId);
    pendingLoads++; window.__mountedReady = false;
    const p = new Promise(resolve => {
      loader.load(`/api/game-sim/vehicles/${encodeURIComponent(modelId)}.glb?v=1`,
        gltf => { pendingLoads = Math.max(0, pendingLoads - 1); resolve(gltf.scene); }, undefined,
        () => { pendingLoads = Math.max(0, pendingLoads - 1); resolve(null); });
    });
    glbCache.set(modelId, p); return p;
  }

  function ensureCarrier(c) {
    const modelId = String(c.modelId || c.kind || 'svp_sedan1').toLowerCase();
    const prev = carrierEntries.get(c.id);
    if (prev && prev.modelId === modelId) return prev;
    if (prev) {
      prev.disposed = true;
      carriersRoot.remove(prev.root);
      carrierEntries.delete(c.id);
    }
    const hw = c.halfWidth || (modelId === 'horse' ? 0.42 : (modelId === 'motorcycle' ? 0.38 : 0.95));
    const hl = c.halfLength || (modelId === 'horse' ? 1.15 : (modelId === 'motorcycle' ? 1.05 : 2.05));
    let entry;
    if (modelId === 'horse') {
      entry = buildHorseCarrier(THREE);
      entry.modelId = 'horse';
    } else if (modelId === 'motorcycle') {
      entry = buildMotorcycleCarrier(THREE);
      entry.modelId = 'motorcycle';
    } else {
      const root = new THREE.Group();
      const bodyHolder = new THREE.Group();
      root.add(bodyHolder);
      entry = { root, kind: 'vehicle', modelId, bodyHolder, loaded: false };
      window.__mountedReady = false;
      loadVehicleGlb(modelId).then(tpl => {
        if (!tpl || entry.disposed) { entry.loaded = true; refreshReadyFlag(); return; }
        const m = tpl.clone(true);
        const box = new THREE.Box3().setFromObject(m);
        const sz = box.getSize(new THREE.Vector3());
        if (sz.x > 0.2 && sz.z > 0.2) {
          const sx = (hw * 2) / sz.x, szScale = (hl * 2) / sz.z;
          const s = 0.5 * (sx + szScale);
          if (Math.abs(s - 1.0) > 0.12) m.scale.setScalar(s);
        }
        m.traverse(n => {
          if (!n.isMesh) return;
          n.castShadow = true; n.receiveShadow = true; n.frustumCulled = false;
        });
        if (modelId.includes('jeep') || modelId.includes('sedan')) applyVehicleWindowGlass(THREE, m, modelId.includes('jeep'));
        bodyHolder.add(m);
        entry.loaded = true;
        refreshReadyFlag();
      });
    }
    entry.streaks = addSpeedStreaks(THREE, entry.root, hw, hl);
    carriersRoot.add(entry.root);
    carrierEntries.set(c.id, entry);
    return entry;
  }

  function animateCarrier(entry, c, timeSec) {
    const spd = Math.max(0, Number(c.speedMps) || 0);
    entry.root.position.set(c.x || 0, c.y || 0, c.z || 0);
    entry.root.rotation.y = c.headingRad || 0;
    if (entry.streaks) entry.streaks.visible = spd >= 2.5;
    if (entry.kind === 'horse' && entry.legs) {
      // Distance-driven gallop cycle: F2 (d≈0.63m -> ph≈1.55) = full airborne extension (+45° fore, -42° hind);
      // F5 (d≈1.58m -> ph≈3.50) = sharp gathered compression (delta >= 55° front leg swing!).
      const ph = spd > 0.5 ? (spd * (timeSec || 0) * 2.05 + 0.25) : 0;
      const offs = [0, 0.38, Math.PI, Math.PI + 0.38];
      entry.body.position.y = spd > 0.5 ? Math.sin(ph) * 0.07 : 0;
      entry.body.rotation.x = spd > 0.5 ? -Math.sin(ph) * 0.085 : 0;
      entry.neck.rotation.x = spd > 0.5 ? Math.sin(ph) * 0.12 : 0;
      entry.tail.rotation.x = spd > 0.5 ? 0.42 + Math.sin(ph) * 0.18 : 0.05;
      entry.legs.forEach((leg, i) => {
        const s = Math.sin(ph + offs[i]);
        const isF = leg.userData.isFront;
        // Negative X rotation swings hanging -Y leg FORWARD (+Z); positive X swings BACKWARD (-Z).
        leg.rotation.x = spd > 0.3 ? -s * (isF ? 0.82 : 0.76) : 0;
        if (leg.userData.lowerPivot) {
          leg.userData.lowerPivot.rotation.x = spd > 0.3 ? (isF ? (0.36 + Math.max(0, -s) * 0.72) : -(0.22 + Math.max(0, s) * 0.55)) : 0;
        }
      });
    } else if (entry.kind === 'motorcycle' && entry.wheels) {
      const rot = (timeSec || 0) * (spd / 0.33);
      for (const w of entry.wheels) w.rotation.x = rot;
    }
  }

  function syncMountedProjOrigin(app, rec, f) {
    if (!rec?.weaponHandle) return;
    const isBow = f.weapon === 'Bow';
    const isRanged = isBow || f.weapon === 'AssaultRifle' || f.weapon === 'Rifle' || f.weapon === 'Pistol';
    if (!isRanged) return;
    const m = isBow ? (rec.weaponHandle.baseMarker || rec.weaponHandle.worldHolder) : (rec.weaponHandle.tipMarker || rec.weaponHandle.worldHolder);
    if (!m) return;
    const w = m.getWorldPosition(new THREE.Vector3());
    if (Number.isFinite(w.y) && w.y >= 1.15 && w.y <= 1.88) app.overlay?.reanchorMountedProjectileFx?.(f.id, w);
  }

  function applyMountedRiderPose(app, rec, f, carrier, frame) {
    if (!rec?.rig || !carrier) return;
    const modelId = String(carrier.modelId || carrier.kind || '').toLowerCase();
    const isHorse = modelId === 'horse', isMoto = modelId === 'motorcycle', isCar = !isHorse && !isMoto;
    const poseKey = `${app.scenario || ''}:${frame?.tick ?? -1}:${(f.clipNormTime || 0).toFixed(4)}:${(f.leanOutRatio || 0).toFixed(3)}`;
    if (rec._lastMountedPoseKey === poseKey) { if (isCar) syncMountedProjOrigin(app, rec, f); return; }
    rec._lastMountedPoseKey = poseKey;
    const h = carrier.headingRad || f.mountHeadingRad || 0;
    const fwdW = new THREE.Vector3(Math.sin(h), 0, Math.cos(h));
    const rightW = new THREE.Vector3(-Math.cos(h), 0, Math.sin(h));
    if (!rec._mBones) {
      const b = nm => findBone(rec.rig, nm);
      rec._mBones = {
        spine: b('Spine'), spine1: b('Spine1'), spine2: b('Spine2') || b('Chest'), head: b('Head'),
        lUp: b('LeftUpLeg'), rUp: b('RightUpLeg'), lLeg: b('LeftLeg'), rLeg: b('RightLeg'),
        lFoot: b('LeftFoot'), rFoot: b('RightFoot'), lToe: b('LeftToeBase'), rToe: b('RightToeBase'),
        lArm: b('LeftArm'), lFore: b('LeftForeArm'), lHand: b('LeftHand'),
        rArm: b('RightArm'), rFore: b('RightForeArm'), rHand: b('RightHand'),
      };
    }
    const mb = rec._mBones;

    if (isHorse || isMoto) {
      rec.root.position.y = (carrier.y || 0) + (isHorse ? 0.56 : -0.06);
      rec.root.updateMatrixWorld(true);
      if (isHorse) {
        // Athletic equestrian bent-knee riding posture: thigh pitched ~52° forward onto knee roll,
        // knee bent ~68° backward-downward into stirrup, ankle dorsiflexed heel-down (+10° toe-up)!
        const hW = rec.bHips ? rec.bHips.getWorldPosition(new THREE.Vector3()) : new THREE.Vector3(f.x, 1.52, f.z);
        for (const [up, leg, foot, toe, defSgn] of [[mb.lUp, mb.lLeg, mb.lFoot, mb.lToe, 1], [mb.rUp, mb.rLeg, mb.rFoot, mb.rToe, -1]]) {
          if (!up || !leg) continue;
          const uW = up.getWorldPosition(new THREE.Vector3());
          const d = (uW.x - hW.x) * rightW.x + (uW.z - hW.z) * rightW.z;
          const sgn = Math.abs(d) > 0.02 ? Math.sign(d) : defSgn;
          aimBoneWorld(THREE, up, leg, new THREE.Vector3(rightW.x * sgn * 0.34 + fwdW.x * 0.74, -0.58, rightW.z * sgn * 0.34 + fwdW.z * 0.74));
          if (foot) aimBoneWorld(THREE, leg, foot, new THREE.Vector3(rightW.x * sgn * 0.04 - fwdW.x * 0.38, -0.92, rightW.z * sgn * 0.04 - fwdW.z * 0.38));
          if (foot && toe) aimBoneWorld(THREE, foot, toe, new THREE.Vector3(fwdW.x * 0.985, 0.17, fwdW.z * 0.985));
        }
      } else {
        rotateBoneLocal(THREE, mb.lUp, [1, 0, 0], -0.95); rotateBoneLocal(THREE, mb.lUp, [0, 0, 1], -0.36);
        rotateBoneLocal(THREE, mb.rUp, [1, 0, 0], -0.95); rotateBoneLocal(THREE, mb.rUp, [0, 0, 1], 0.36);
        rotateBoneLocal(THREE, mb.lLeg, [1, 0, 0], 1.08); rotateBoneLocal(THREE, mb.rLeg, [1, 0, 0], 1.08);
        rotateBoneLocal(THREE, mb.spine1, [1, 0, 0], 0.30);
      }
      if (f.lanceCouched) { rotateBoneWorld(THREE, mb.rArm, rightW, -0.32); rotateBoneWorld(THREE, mb.lArm, rightW, -0.25); }
    } else if (isCar) {
      const isJeep = modelId.includes('jeep');
      const lean = Math.max(0, Math.min(1, Number(f.leanOutRatio) || 0));
      const isDriver = lean < 0.05 && (!f.mountedAttackMode || f.mountedAttackMode === 'None');
      const relX = f.x - (carrier.x || 0), relZ = f.z - (carrier.z || 0);
      const localX = relX * rightW.x + relZ * rightW.z, localZ = relX * fwdW.x + relZ * fwdW.z;
      if (isJeep) {
        const seatX = Math.max(-0.44, Math.min(0.44, localX)), seatZ = Math.max(-1.02, Math.min(-0.22, localZ - 0.48));
        rec.root.position.set((carrier.x || 0) + rightW.x * seatX + fwdW.x * seatZ, (carrier.y || 0) + (isDriver ? -0.26 : 0.02), (carrier.z || 0) + rightW.z * seatX + fwdW.z * seatZ);
        rec.root.updateMatrixWorld(true);
        if (mb.lUp) mb.lUp.scale.y = 0.58; if (mb.rUp) mb.rUp.scale.y = 0.58; if (mb.lLeg) mb.lLeg.scale.y = 0.35; if (mb.rLeg) mb.rLeg.scale.y = 0.35;
        rotateBoneLocal(THREE, mb.lUp, [1, 0, 0], -1.72); rotateBoneLocal(THREE, mb.rUp, [1, 0, 0], -1.72); rotateBoneLocal(THREE, mb.lLeg, [1, 0, 0], 0.55); rotateBoneLocal(THREE, mb.rLeg, [1, 0, 0], 0.55);
        if (isDriver) {
          rotateBoneLocal(THREE, mb.lArm, [1, 0, 0], -0.78); rotateBoneLocal(THREE, mb.lArm, [0, 0, 1], 0.44); rotateBoneLocal(THREE, mb.rArm, [1, 0, 0], -0.78); rotateBoneLocal(THREE, mb.rArm, [0, 0, 1], -0.44);
        }
      } else {
        const isCarCouched = Boolean(f.lanceCouched) || f.mountedAttackMode === 'CouchedLance';
        const outSign0 = Math.abs(localX) > 0.10 ? Math.sign(localX) : -1;
        const slashReach = (!isDriver && !isCarCouched && Boolean(f.hasBladeTrace) && lean > 0.05) ? (outSign0 * 0.14) : 0;
        const seatX = Math.max(-0.56, Math.min(0.56, Math.max(-0.42, Math.min(0.42, localX)) + slashReach)), seatZ = Math.max(-0.12, Math.min(0.28, localZ));
        rec.root.position.set((carrier.x || 0) + rightW.x * seatX + fwdW.x * seatZ, (carrier.y || 0) + (isDriver ? -0.56 : -0.27), (carrier.z || 0) + rightW.z * seatX + fwdW.z * seatZ);
        rec.root.updateMatrixWorld(true);
        if (mb.lUp) mb.lUp.scale.y = 0.50; if (mb.rUp) mb.rUp.scale.y = 0.50; if (mb.lLeg) mb.lLeg.scale.y = 0.28; if (mb.rLeg) mb.rLeg.scale.y = 0.28;
        rotateBoneLocal(THREE, mb.lUp, [1, 0, 0], -1.75); rotateBoneLocal(THREE, mb.rUp, [1, 0, 0], -1.75); rotateBoneLocal(THREE, mb.lLeg, [1, 0, 0], 0.45); rotateBoneLocal(THREE, mb.rLeg, [1, 0, 0], 0.45);
        if (isDriver) {
          rotateBoneLocal(THREE, mb.lArm, [1, 0, 0], -0.72); rotateBoneLocal(THREE, mb.lArm, [0, 0, 1], 0.50); rotateBoneLocal(THREE, mb.rArm, [1, 0, 0], -0.72); rotateBoneLocal(THREE, mb.rArm, [0, 0, 1], -0.50);
        } else if (lean > 0.05 || isCarCouched) {
          const outSign = Math.abs(localX) > 0.10 ? Math.sign(localX) : -1, effLean = Math.max(0.65, lean), upW = new THREE.Vector3(0, 1, 0);
          rotateBoneWorld(THREE, mb.spine, upW, -outSign * 0.68 * effLean); rotateBoneWorld(THREE, mb.spine1, upW, -outSign * 0.52 * effLean);
          rotateBoneWorld(THREE, mb.spine, fwdW, outSign * 0.16 * effLean); rotateBoneWorld(THREE, mb.spine1, fwdW, outSign * 0.18 * effLean);
          if (mb.lArm && mb.lFore) {
            aimBoneWorld(THREE, mb.lArm, mb.lFore, new THREE.Vector3(-rightW.x * outSign * 0.30 + fwdW.x * 0.32, -0.88, -rightW.z * outSign * 0.30 + fwdW.z * 0.32));
            if (mb.lHand) aimBoneWorld(THREE, mb.lFore, mb.lHand, new THREE.Vector3(fwdW.x * 0.58, -0.80, fwdW.z * 0.58));
          }
          rec.root.updateMatrixWorld(true);
          let maxInRoofY = 0;
          for (const [bn, pad] of [[mb.head, 0.12], [mb.spine2, 0.05], [mb.lArm, 0.06], [mb.lFore, 0.05]]) {
            if (!bn) continue;
            const wp = bn.getWorldPosition(new THREE.Vector3());
            if (Math.abs((wp.x - (carrier.x || 0)) * rightW.x + (wp.z - (carrier.z || 0)) * rightW.z) < 0.68) maxInRoofY = Math.max(maxInRoofY, wp.y + pad);
          }
          if (maxInRoofY > 1.37) { rec.root.position.y -= Math.min(0.18, maxInRoofY - 1.37); rec.root.updateMatrixWorld(true); }
          if (mb.rArm && mb.rFore && mb.rHand && (isCarCouched || f.hasBladeTrace || lean > 0.35)) {
            const aimPt = isCarCouched
              ? new THREE.Vector3((carrier.x || 0) + rightW.x * (outSign * 1.24) + fwdW.x * (seatZ + 0.36), 1.14, (carrier.z || 0) + rightW.z * (outSign * 1.24) + fwdW.z * (seatZ + 0.36))
              : (f.hasBladeTrace
                ? new THREE.Vector3(f.bladeBaseX, Math.min(1.20, f.bladeBaseY), f.bladeBaseZ)
                : new THREE.Vector3((carrier.x || 0) + rightW.x * (outSign * (0.76 + 0.36 * lean)) + fwdW.x * (seatZ + 0.16), 1.16, (carrier.z || 0) + rightW.z * (outSign * (0.76 + 0.36 * lean)) + fwdW.z * (seatZ + 0.16)));
            aimBoneWorld(THREE, mb.rArm, mb.rFore, aimPt.clone().sub(mb.rArm.getWorldPosition(new THREE.Vector3())));
            aimBoneWorld(THREE, mb.rFore, mb.rHand, aimPt.clone().sub(mb.rFore.getWorldPosition(new THREE.Vector3())));
          }
        }
      }
    }
    rec.root.updateMatrixWorld(true);
    if (rec.weaponHandle) {
      const evs = frame?.recentEvents || [];
      const isCouchedFlag = Boolean(f.lanceCouched) || f.mountedAttackMode === 'CouchedLance';
      const couchedHitEv = isCouchedFlag ? evs.find(e => e.attackerId === f.id && (e.kind === 'TraceHit' || e.kind === 'Knockdown')) : null;
      const isCouched = isCouchedFlag || Boolean(couchedHitEv);
      const leanVal = Math.max(0, Math.min(1, Number(f.leanOutRatio) || 0));
      const isWinSlash = isCar && !isCouched && Boolean(f.hasBladeTrace) && leanVal > 0.05;
      const isWinReturn = isCar && !modelId.includes('jeep') && !isCouched && !isWinSlash && leanVal > 0.35 && f.weapon !== 'Unarmed';
      if (isCouched && app.weapons?.alignWeaponToTraceSegment) {
        const handW = rec.weaponHandle.rHand ? rec.weaponHandle.rHand.getWorldPosition(new THREE.Vector3()) : new THREE.Vector3(f.bladeBaseX, f.bladeBaseY, f.bladeBaseZ);
        let tipW = new THREE.Vector3(f.bladeTipX, f.bladeTipY, f.bladeTipZ);
        if (couchedHitEv && Number.isFinite(couchedHitEv.contactX) && Number.isFinite(couchedHitEv.contactZ)) {
          const def = (frame?.fighters || []).find(x => x.id === couchedHitEv.defenderId);
          const cy = Math.max(0.85, couchedHitEv.contactY || f.bladeTipY || 1.15);
          tipW.set(couchedHitEv.contactX, cy, couchedHitEv.contactZ);
          if (def && couchedHitEv.zone && couchedHitEv.zone !== 'None') {
            const sp = couchedHitEv.zone === 'Head' ? [1.59, 0.06, 0.14] : (couchedHitEv.zone === 'Legs' ? [0.45, 0.16, 0.22] : [1.14, 0.10, 0.26]);
            const cY = Math.max(sp[0] - sp[1], Math.min(sp[0] + sp[1], cy)), rxD = tipW.x - def.x, rzD = tipW.z - def.z, rl = Math.hypot(rxD, rzD);
            if (couchedHitEv.kind === 'Knockdown' || Math.abs(cy - cY) > 0.06) tipW.set(rl > 0.02 ? def.x + (rxD / rl) * sp[2] : tipW.x, cY, rl > 0.02 ? def.z + (rzD / rl) * sp[2] : tipW.z);
          }
        }
        app.weapons.alignWeaponToTraceSegment(rec.weaponHandle, handW, tipW, fwdW, { stretchToSpan: true, rearButtM: isCar ? 0.28 : 0.42 });
      } else if (isWinSlash && app.weapons?.alignWeaponToTraceSegment) {
        const handW = rec.weaponHandle.rHand ? rec.weaponHandle.rHand.getWorldPosition(new THREE.Vector3()) : new THREE.Vector3(f.bladeBaseX, f.bladeBaseY, f.bladeBaseZ);
        app.weapons.alignWeaponToTraceSegment(rec.weaponHandle, handW, new THREE.Vector3(f.bladeTipX, f.bladeTipY, f.bladeTipZ), fwdW, { anchorAtBase: true, stretchToSpan: true, rearButtM: 0.06 });
      } else if (isWinReturn && app.weapons?.alignWeaponToTraceSegment) {
        const lx = (f.x - (carrier.x || 0)) * rightW.x + (f.z - (carrier.z || 0)) * rightW.z, oSgn = Math.abs(lx) > 0.10 ? Math.sign(lx) : -1;
        const handW = rec.weaponHandle.rHand ? rec.weaponHandle.rHand.getWorldPosition(new THREE.Vector3()) : new THREE.Vector3(f.x, 1.16, f.z);
        const tipW = handW.clone().addScaledVector(rightW, oSgn * 0.46).addScaledVector(fwdW, -0.48).add(new THREE.Vector3(0, 0.10, 0));
        app.weapons.alignWeaponToTraceSegment(rec.weaponHandle, handW, tipW, fwdW, { anchorAtBase: true, stretchToSpan: false, rearButtM: 0.06 });
      } else app.weapons?.updateLiveTransform(rec.weaponHandle, f.yawDeg);
      if (isCar) syncMountedProjOrigin(app, rec, f);
      if (isCar || isCouched) {
        const seg = app.weapons?.sampleLiveWorldSegment?.(rec.weaponHandle, f.activeClip);
        if (seg) app.overlay?.syncLiveTip?.(f.id, seg);
      }
    }
    app.overlay?.syncMountedCapsule?.(f.id, rec, isCar);
  }

  function syncFrame(app, frame) {
    if ((app.scenario || '') !== lastScenario) { clear(); lastScenario = app.scenario || ''; }
    const carriers = frame?.carriers || [];
    if (!carriers.length) { if (carrierEntries.size > 0) clear(); window.__mountedReady = true; return; }
    const activeIds = new Set(), byId = new Map();
    for (const c of carriers) { activeIds.add(c.id); byId.set(c.id, c); animateCarrier(ensureCarrier(c), c, frame.timeSec || 0); }
    for (const [id, e] of carrierEntries.entries()) if (!activeIds.has(id)) { e.disposed = true; carriersRoot.remove(e.root); carrierEntries.delete(id); }
    for (const f of (frame.fighters || [])) {
      if (f.mountId == null || f.mountId < 0) continue;
      const carrier = byId.get(f.mountId), rec = app.actors?.get(f.id);
      if (carrier && rec) applyMountedRiderPose(app, rec, f, carrier, frame);
    }
    refreshReadyFlag();
  }
  function clear() { for (const e of carrierEntries.values()) { e.disposed = true; carriersRoot.remove(e.root); } carrierEntries.clear(); }
  return { syncFrame, clear };
}
