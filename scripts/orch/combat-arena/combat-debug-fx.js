/* combat-debug-fx.js - Precision event markers, age-decayed impact reticles,
   first-contact ghost sledgehammer head + swept motion arc, leader-offset block badges,
   casualty Death X markers, projectile tracers, and grenade blast rings. */

export function createCombatDebugFx(THREE, fxRoot) {
  const flashes = [];
  const projectiles = new Map();
  const contactMarkedKeys = new Set();
  const projRingDefIds = new Set();
  const projHitDefIds = new Set();
  const tickMountedProjFx = [];
  let frameEvents = [];
  let frameHasBlast = false;
  let blockLeadersVisible = true;
  let deathBadgesVisible = true;

  function beginFrame(events) {
    frameEvents = events || [];
    contactMarkedKeys.clear(); projRingDefIds.clear(); projHitDefIds.clear();
    tickMountedProjFx.length = 0;
    frameHasBlast = false;
    for (const e of frameEvents) {
      if (e.kind === 'GrenadeBlast') frameHasBlast = true;
      if (e.kind === 'ProjectileHit' && e.defenderId >= 0) projHitDefIds.add(e.defenderId);
    }
  }

  function spawnTracerBeam(fromPos, toPos, colorHex, radius, ttl, opacity = 0.94, renderOrder = 13, tipRadius = radius, ageCurve = null, thinOnAge = false, isProjBeam = false) {
    const d = toPos.clone().sub(fromPos), len = d.length();
    if (len < 0.03) return null;
    const beam = new THREE.Mesh(
      new THREE.CylinderGeometry(tipRadius, radius, len, 6),
      new THREE.MeshBasicMaterial({ color: colorHex, transparent: true, opacity, depthTest: false, depthWrite: false })
    );
    beam.position.copy(fromPos).addScaledVector(d, 0.5);
    beam.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), d.normalize());
    beam.renderOrder = renderOrder;
    fxRoot.add(beam);
    flashes.push(ageCurve
      ? { mesh: beam, age: 0, ageCurve, noScale: true, baseOpacity: opacity, thinOnAge, isProjBeam }
      : { mesh: beam, ttl, maxTtl: ttl, noScale: true, baseOpacity: opacity, isProjBeam });
    return beam;
  }

  function spawnProjBeams(muzzle, contact, coreCol, glowCol, outBeams, attId = -1) {
    const vec = contact.clone().sub(muzzle), dist = vec.length();
    const dir = dist > 1e-4 ? vec.clone().divideScalar(dist) : new THREE.Vector3(0, 0, 1);
    const leadEnd = dist > 0.85 ? muzzle.clone().addScaledVector(dir, 0.50) : muzzle.clone();
    const taperStart = dist > 0.40 ? contact.clone().addScaledVector(dir, -0.28) : muzzle.clone();
    const add = m => { if (!m) return; flashes[flashes.length - 1].attId = attId; if (outBeams) outBeams.push(m); };
    // Active firing tick (age===0) renders at full opacity 1.0 & full radius; next step (age===1) fades to 0.24 & 0.50x, age>=2 to 0.06!
    const curve = [0.24, 0.06];
    if (dist > 0.85) {
      add(spawnTracerBeam(muzzle, leadEnd, coreCol, 0.008, 4, 0.96, 14, 0.026, curve, true, true));
      add(spawnTracerBeam(leadEnd, taperStart, coreCol, 0.032, 4, 1.0, 14, 0.028, curve, true, true));
      add(spawnTracerBeam(leadEnd, taperStart, glowCol, 0.048, 4, 0.32, 13, 0.036, [0.10, 0.02], true, true));
    } else if (dist > 0.40) {
      add(spawnTracerBeam(muzzle, taperStart, coreCol, 0.012, 4, 1.0, 14, 0.028, curve, true, true));
    }
    add(spawnTracerBeam(taperStart, contact, coreCol, 0.028, 4, 0.88, 14, 0.014, curve, true, true));
  }

  function spawnZoneCapsuleLink(contact, def, zone) {
    if (!def || !zone || zone === 'None') return;
    const sp = zone === 'Head' ? [1.59, 0.025, 0.14] : (zone === 'Legs' ? [0.45, 0.18, 0.22] : [1.14, 0.03, 0.26]);
    const spine = new THREE.Vector3(def.x, Math.max(sp[0] - sp[1], Math.min(sp[0] + sp[1], contact.y)), def.z);
    const dir = contact.clone().sub(spine), dist = dir.length();
    if (dist <= sp[2] + 0.04) return;
    const capPt = spine.clone().addScaledVector(dir.divideScalar(dist), sp[2]);
    const ln = spawnTracerBeam(contact, capPt, 0xfde047, 0.011, 2, 0.96, 17, 0.011);
    if (ln) { const fl = flashes[flashes.length - 1]; fl.defId = def.id; fl.isCombatMark = true; fl.isZoneLink = true; }
    const dot = new THREE.Group(); dot.position.copy(capPt);
    const mk = (c, o) => new THREE.MeshBasicMaterial({ color: c, side: THREE.DoubleSide, transparent: true, opacity: o, depthTest: false, depthWrite: false });
    const m0 = mk(0x0f172a, 0.92), m1 = mk(0xf87171, 0.98), m2 = mk(0xffffff, 1.0);
    const r0 = new THREE.Mesh(new THREE.RingGeometry(0.050, 0.064, 16), m0); r0.renderOrder = 17;
    const r1 = new THREE.Mesh(new THREE.RingGeometry(0.028, 0.050, 16), m1); r1.renderOrder = 18;
    const c2 = new THREE.Mesh(new THREE.CircleGeometry(0.028, 14), m2); c2.renderOrder = 19;
    dot.add(r0, r1, c2); fxRoot.add(dot);
    flashes.push({ mesh: dot, defId: def.id, isCombatMark: true, isZoneLink: true, matEntries: [{ mat: m0, base: 0.92 }, { mat: m1, base: 0.98 }, { mat: m2, base: 1.0 }], age: 0, ageCurve: [1.0], noScale: true, billboard: true });
  }

  function spawnFirstContactGhost(contact, prevSeg, currSeg) {
    if (!currSeg?.tip || !currSeg?.base) return;
    const followDist = currSeg.tip.distanceTo(contact);
    if (followDist < 0.06) return;

    // Orient ghost sledgehammer head at the exact recorded first-contact surface point
    const shaftDir = contact.clone().sub(currSeg.base);
    if (shaftDir.lengthSq() < 1e-4) shaftDir.set(0, 0, 1);
    shaftDir.normalize();
    const sweepDir = currSeg.tip.clone().sub(prevSeg?.tip || contact);
    sweepDir.addScaledVector(shaftDir, -sweepDir.dot(shaftDir));
    if (sweepDir.lengthSq() < 1e-4) sweepDir.set(0, 1, 0).cross(shaftDir);
    if (sweepDir.lengthSq() < 1e-4) sweepDir.set(1, 0, 0);
    sweepDir.normalize();
    const sideDir = new THREE.Vector3().crossVectors(shaftDir, sweepDir).normalize();
    const rotMat = new THREE.Matrix4().makeBasis(sweepDir, shaftDir, sideDir);

    const ghostGrp = new THREE.Group(); ghostGrp.position.copy(contact); ghostGrp.quaternion.setFromRotationMatrix(rotMat);
    const headGeo = new THREE.BoxGeometry(0.24, 0.115, 0.115);
    const coreMat = new THREE.MeshBasicMaterial({ color: 0xfbbf24, transparent: true, opacity: 0.26, depthTest: false, depthWrite: false });
    const edgeMat = new THREE.LineBasicMaterial({ color: 0xfef08a, transparent: true, opacity: 0.96, depthTest: false, depthWrite: false });
    const coreMesh = new THREE.Mesh(headGeo, coreMat); coreMesh.renderOrder = 14;
    const edgeMesh = new THREE.LineSegments(new THREE.EdgesGeometry(headGeo), edgeMat); edgeMesh.renderOrder = 15;
    ghostGrp.add(coreMesh, edgeMesh); fxRoot.add(ghostGrp);
    flashes.push({ mesh: ghostGrp, matEntries: [{ mat: coreMat, base: 0.26 }, { mat: edgeMat, base: 0.96 }], age: 0, ageCurve: [1.0, 0.32], noScale: true });
    const mid = contact.clone().lerp(currSeg.tip, 0.5).addScaledVector(shaftDir, Math.min(0.08, followDist * 0.22));
    const arcMat = new THREE.MeshBasicMaterial({ color: 0xfbbf24, transparent: true, opacity: 0.86, depthTest: false, depthWrite: false });
    const arcMesh = new THREE.Mesh(new THREE.TubeGeometry(new THREE.QuadraticBezierCurve3(contact.clone(), mid, currSeg.tip.clone()), 12, 0.013, 6, false), arcMat);
    arcMesh.renderOrder = 14; fxRoot.add(arcMesh);
    flashes.push({ mesh: arcMesh, matEntries: [{ mat: arcMat, base: 0.86 }], age: 0, ageCurve: [1.0, 0.30], noScale: true });
  }

  function spawnDeathMarker(def) {
    // Anchor compact death badge cleanly just above the struck fighter's head (headY+0.35m -> baseY+1.98m) with a
    // short 0.20m stem so it stays visually tethered to its target and NEVER floats up onto background vehicles!
    const baseY = Number.isFinite(def.elevationY) ? def.elevationY : (def.y || 0);
    const basePos = new THREE.Vector3(def.x, baseY + 1.68, def.z);
    const topPos = new THREE.Vector3(def.x, baseY + 1.88, def.z);
    const stemMat = new THREE.MeshBasicMaterial({ color: 0xf43f5e, transparent: true, opacity: 0.78, depthTest: false, depthWrite: false });
    const stem = new THREE.Mesh(new THREE.CylinderGeometry(0.008, 0.008, topPos.distanceTo(basePos), 6), stemMat);
    stem.position.copy(basePos).lerp(topPos, 0.5);
    stem.renderOrder = 16;
    stem.visible = deathBadgesVisible;
    fxRoot.add(stem);
    flashes.push({ mesh: stem, mat: stemMat, ttl: 4, maxTtl: 4, noScale: true, baseOpacity: 0.78, isDeathBadge: true });

    const badge = new THREE.Group();
    badge.position.set(def.x, baseY + 1.98, def.z);
    badge.visible = deathBadgesVisible;
    const bgMat = new THREE.MeshBasicMaterial({ color: 0x0f172a, side: THREE.DoubleSide, transparent: true, opacity: 0.86, depthTest: false, depthWrite: false });
    const ringMat = new THREE.MeshBasicMaterial({ color: 0xf43f5e, side: THREE.DoubleSide, transparent: true, opacity: 0.96, depthTest: false, depthWrite: false });
    const xMat = new THREE.MeshBasicMaterial({ color: 0xffffff, side: THREE.DoubleSide, transparent: true, opacity: 1.0, depthTest: false, depthWrite: false });
    const bg = new THREE.Mesh(new THREE.CircleGeometry(0.125, 16), bgMat); bg.renderOrder = 17;
    const ring = new THREE.Mesh(new THREE.RingGeometry(0.125, 0.168, 20), ringMat); ring.renderOrder = 18;
    const bar1 = new THREE.Mesh(new THREE.PlaneGeometry(0.17, 0.038), xMat); bar1.rotation.z = Math.PI * 0.25; bar1.renderOrder = 19;
    const bar2 = new THREE.Mesh(new THREE.PlaneGeometry(0.17, 0.038), xMat); bar2.rotation.z = -Math.PI * 0.25; bar2.renderOrder = 19;
    badge.add(bg, ring, bar1, bar2); fxRoot.add(badge);
    flashes.push({ mesh: badge, matEntries: [{ mat: bgMat, base: 0.86 }, { mat: ringMat, base: 0.98 }, { mat: xMat, base: 1.0 }], ttl: 4, maxTtl: 4, noScale: true, billboard: true, isDeathBadge: true });
  }

  function spawnBlockBadge(ev, def, shieldFaceById, currSegById) {
    const liveShieldPt = shieldFaceById?.get(def.id);
    const defRad = (def.yawDeg || 0) * Math.PI / 180;
    const shOut = new THREE.Vector3(Math.sin(defRad), 0, Math.cos(defRad));
    const shCenter = liveShieldPt
      ? liveShieldPt.clone()
      : new THREE.Vector3(def.x, 1.05, def.z).addScaledVector(shOut, 0.48);
    // Anchor contact dot strictly at the resolved spearhead/weapon-tip intersection on the outer shield face plane!
    const attTip = currSegById?.get(ev.attackerId)?.tip
      || (Number.isFinite(ev.contactY) && ev.contactY > 0.05 ? new THREE.Vector3(ev.contactX || 0, ev.contactY, ev.contactZ || 0) : null);
    let blockPt = shCenter.clone();
    if (attTip) {
      const tangent = attTip.clone().sub(shCenter);
      tangent.addScaledVector(shOut, -tangent.dot(shOut));
      if (tangent.length() > 0.25) tangent.setLength(0.25);
      blockPt.add(tangent);
    }
    // Single unambiguous contact reticle directly on the outer shield face at the exact spearhead intersection
    // (no floating upper reticle or vertical yellow line in overview!)
    const col = ev.kind === 'Parried' ? 0x38bdf8 : 0xfbbf24;
    const dotGrp = new THREE.Group();
    dotGrp.position.copy(blockPt);
    const dkMat = new THREE.MeshBasicMaterial({ color: 0x0f172a, side: THREE.DoubleSide, transparent: true, opacity: 0.92, depthTest: false, depthWrite: false });
    const dotRimMat = new THREE.MeshBasicMaterial({ color: col, side: THREE.DoubleSide, transparent: true, opacity: 0.98, depthTest: false, depthWrite: false });
    const dotCoreMat = new THREE.MeshBasicMaterial({ color: 0xffffff, side: THREE.DoubleSide, transparent: true, opacity: 1.0, depthTest: false, depthWrite: false });
    const dkRim = new THREE.Mesh(new THREE.RingGeometry(0.034, 0.044, 16), dkMat); dkRim.renderOrder = 15;
    const dotRim = new THREE.Mesh(new THREE.RingGeometry(0.018, 0.034, 16), dotRimMat); dotRim.renderOrder = 16;
    const dotCore = new THREE.Mesh(new THREE.CircleGeometry(0.018, 12), dotCoreMat); dotCore.renderOrder = 17;
    dotGrp.add(dkRim, dotRim, dotCore);
    fxRoot.add(dotGrp);
    flashes.push({
      mesh: dotGrp, attId: ev.attackerId, defId: ev.defenderId, isCombatMark: true,
      matEntries: [{ mat: dkMat, base: 0.92 }, { mat: dotRimMat, base: 0.98 }, { mat: dotCoreMat, base: 1.0 }],
      age: 0, ageCurve: [1.0, 0.45, 0.18], noScale: true, billboard: true
    });
  }

  function spawnBlastRings(contact, dmgRadius) {
    const outerR = Math.max(3.5, dmgRadius || 3.5);
    const shockR = outerR * 0.56;
    const addRing = (r0, r1, y, col, op, ttl, segs = 56, ageCurve = null) => {
      const m = new THREE.Mesh(
        new THREE.RingGeometry(r0, r1, segs),
        new THREE.MeshBasicMaterial({ color: col, side: THREE.DoubleSide, transparent: true, opacity: op, depthWrite: false })
      );
      m.rotation.x = -Math.PI * 0.5; m.position.set(contact.x, y, contact.z); fxRoot.add(m);
      flashes.push(ageCurve
        ? { mesh: m, age: 0, ageCurve, noScale: true, baseOpacity: op, isBlastFlash: true }
        : { mesh: m, ttl, maxTtl: ttl, noScale: true, baseOpacity: op });
    };
    // 1. Outer resolved damage-radius boundary (crisp 24-dash perimeter; subdued char ring persists at F36 aftermath!)
    const dashGrp = new THREE.Group(); dashGrp.position.set(contact.x, 0.068, contact.z); dashGrp.rotation.x = -Math.PI * 0.5;
    const dashMat = new THREE.MeshBasicMaterial({ color: 0xfef08a, side: THREE.DoubleSide, transparent: true, opacity: 0.90, depthWrite: false });
    for (let k = 0; k < 24; k++) {
      dashGrp.add(new THREE.Mesh(new THREE.RingGeometry(outerR - 0.055, outerR + 0.055, 4, 1, (k / 24) * Math.PI * 2, (Math.PI * 2 / 24) * 0.62), dashMat));
    }
    fxRoot.add(dashGrp);
    flashes.push({ mesh: dashGrp, matEntries: [{ mat: dashMat, base: 0.90 }], age: 0, ageCurve: [1.0, 0.52, 0.30, 0.16], noScale: true });
    addRing(outerR + 0.055, outerR + 0.085, 0.066, 0x94a3b8, 0.45, 5, 64);
    addRing(shockR - 0.06, shockR + 0.05, 0.050, 0x64748b, 0.34, 5, 48); // Subdued slate-char aftermath ring at F36+

    // 2. Strictly 1-frame F34 bright orange shockwave + detonation origin bullseye (GONE by F36 aftermath!)
    addRing(shockR - 0.075, shockR + 0.055, 0.058, 0xf97316, 0.94, 1, 52, [1.0]);
    addRing(shockR - 0.22, shockR - 0.075, 0.052, 0xfb923c, 0.26, 1, 52, [1.0]);
    const mkO = (c, o) => new THREE.MeshBasicMaterial({ color: c, side: THREE.DoubleSide, transparent: true, opacity: o, depthTest: false, depthWrite: false });
    const orig = new THREE.Group(); orig.position.set(contact.x, Math.max(0.32, contact.y || 0.35), contact.z);
    const mDk = mkO(0x0f172a, 0.95), mOr = mkO(0xf97316, 0.98), mWh = mkO(0xffffff, 1.0);
    const oDk = new THREE.Mesh(new THREE.RingGeometry(0.24, 0.30, 24), mDk); oDk.renderOrder = 997;
    const oRg = new THREE.Mesh(new THREE.RingGeometry(0.14, 0.24, 24), mOr); oRg.renderOrder = 998;
    const oCr = new THREE.Mesh(new THREE.CircleGeometry(0.13, 18), mWh); oCr.renderOrder = 999;
    const hBar = new THREE.Mesh(new THREE.PlaneGeometry(0.95, 0.055), mWh); hBar.renderOrder = 999;
    const vBar = new THREE.Mesh(new THREE.PlaneGeometry(0.055, 0.95), mWh); vBar.renderOrder = 999;
    orig.add(oDk, oRg, oCr, hBar, vBar); fxRoot.add(orig);
    flashes.push({ mesh: orig, matEntries: [{ mat: mDk, base: 0.95 }, { mat: mOr, base: 0.98 }, { mat: mWh, base: 1.0 }], age: 0, ageCurve: [1.0, 0.16], noScale: true, billboard: true, isBlastFlash: true });
    // 3. Strictly 1-tick radiant detonation flash (F34 ONLY, completely removed at F36 aftermath!)
    const burst = new THREE.Group(); burst.position.set(contact.x, 0.14, contact.z); burst.rotation.x = -Math.PI * 0.5;
    const bWash = mkO(0xf97316, 0.52), bHot = mkO(0xfef08a, 0.92), bCore = mkO(0xffffff, 0.98);
    const wDisc = new THREE.Mesh(new THREE.CircleGeometry(Math.min(2.1, shockR * 0.82), 28), bWash); wDisc.renderOrder = 994;
    const hDisc = new THREE.Mesh(new THREE.CircleGeometry(0.72, 20), bHot); hDisc.renderOrder = 995;
    const cDisc = new THREE.Mesh(new THREE.CircleGeometry(0.34, 16), bCore); cDisc.renderOrder = 996;
    burst.add(wDisc, hDisc, cDisc);
    for (let k = 0; k < 8; k++) {
      const ray = new THREE.Mesh(new THREE.PlaneGeometry(0.11, Math.min(2.6, shockR * 1.02)), k % 2 === 0 ? bCore : bHot);
      ray.rotation.z = (k / 8) * Math.PI; ray.renderOrder = 996; burst.add(ray);
    }
    fxRoot.add(burst);
    flashes.push({ mesh: burst, matEntries: [{ mat: bWash, base: 0.52 }, { mat: bHot, base: 0.92 }, { mat: bCore, base: 0.98 }], age: 0, ageCurve: [1.0], noScale: true, isBlastFlash: true });
  }

  function spawnEventFx(ev, fighterById, shieldFaceById, prevSegById, currSegById) {
    const isBlood = ev.kind === 'TraceHit' || ev.kind === 'TraceGraze' || ev.kind === 'ProjectileHit' || ev.kind === 'GrabBite'
      || (ev.kind === 'Knockdown' && !frameHasBlast);
    const isDeath = ev.kind === 'Death' && !frameHasBlast;
    const isParry = ev.kind === 'Parried' || ev.kind === 'Blocked';
    const isBlast = ev.kind === 'GrenadeBlast';
    const isShot = ev.kind === 'ProjectileFired';
    if (!isBlood && !isDeath && !isParry && !isBlast && !isShot) return;

    const att = fighterById?.get(ev.attackerId);
    const def = fighterById?.get(ev.defenderId);
    const defElev = Number.isFinite(def?.elevationY) ? def.elevationY : (def?.y || 0);
    const hasContact = Number.isFinite(ev.contactY) && ev.contactY > 0.05;
    const contact = hasContact
      ? new THREE.Vector3(ev.contactX || 0, Math.max(defElev + 0.18, Math.min(defElev + 1.65, ev.contactY)), ev.contactZ || 0)
      : (def ? new THREE.Vector3(def.x, defElev + 0.96, def.z) : new THREE.Vector3(ev.contactX || 0, 1.05, ev.contactZ || 0));

    if (isDeath && def) {
      if (!projHitDefIds.has(ev.defenderId)) spawnDeathMarker(def);
      return;
    }

    if ((ev.kind === 'ProjectileHit' || isShot) && att) {
      const attElev = Number.isFinite(att.elevationY) ? att.elevationY : (att.y || 0);
      const isProne = att.stance === 'Prone' || att.stance === 1 || Boolean(att.isProne);
      const isBow = att.weapon === 'Bow';
      const rad = (att.yawDeg || 0) * Math.PI / 180;
      const fx = Math.sin(rad), fz = Math.cos(rad);
      const muzzleY = isProne ? (attElev + (Number(att.muzzleClearanceM) || 0.28))
        : (att.mountId >= 0 ? Math.max(1.42, (att.y || 0.58) + 0.90) : (attElev + 1.38));
      const seg = att.mountId >= 0 ? currSegById?.get(att.id) : null;
      const livePt = seg ? (isBow ? seg.base : seg.tip) : null;
      const validLive = livePt && Math.hypot(livePt.x - att.x, livePt.z - att.z) < 1.15 && livePt.y >= 1.25 && livePt.y <= 1.82;
      const muzzle = validLive ? livePt.clone()
        : new THREE.Vector3(att.x + fx * (isProne ? 0.74 : 0.36), muzzleY, att.z + fz * (isProne ? 0.74 : 0.36));
      const coreCol = isBow ? 0x38bdf8 : 0xfef08a, glowCol = isBow ? 0x0284c7 : 0xf59e0b;
      const beams = [];
      if (ev.kind === 'ProjectileHit') spawnProjBeams(muzzle, contact, coreCol, glowCol, beams, att.id);
      const org = new THREE.Group(); org.position.copy(muzzle);
      const dkM = new THREE.MeshBasicMaterial({ color: 0x0f172a, side: THREE.DoubleSide, transparent: true, opacity: 0.85, depthTest: false, depthWrite: false });
      const rgM = new THREE.MeshBasicMaterial({ color: coreCol, side: THREE.DoubleSide, transparent: true, opacity: 0.96, depthTest: false, depthWrite: false });
      const o1 = new THREE.Mesh(new THREE.RingGeometry(0.042, 0.050, 16), dkM); o1.renderOrder = 15;
      const o2 = new THREE.Mesh(new THREE.RingGeometry(0.025, 0.042, 16), rgM); o2.renderOrder = 16;
      org.add(o1, o2); fxRoot.add(org);
      flashes.push({ mesh: org, matEntries: [{ mat: dkM, base: 0.85 }, { mat: rgM, base: 0.96 }], ttl: 3, maxTtl: 3, noScale: true, billboard: true });
      tickMountedProjFx.push({ attId: att.id, hasHit: ev.kind === 'ProjectileHit', contact: contact.clone(), coreCol, glowCol, org, beams });
    }
    if (isShot) return;

    if (isParry && def && (ev.kind === 'Parried' || ev.kind === 'Blocked')) {
      spawnBlockBadge(ev, def, shieldFaceById, currSegById);
      return;
    }

    if (!isBlast && isBlood) {
      if (ev.kind === 'ProjectileHit') {
        // 1. Crisp tiny glowing dot at EACH exact world-space projectile torso intersection
        const dotGrp = new THREE.Group();
        dotGrp.position.copy(contact);
        const coreMat = new THREE.MeshBasicMaterial({ color: 0xffffff, side: THREE.DoubleSide, transparent: true, opacity: 1.0, depthTest: false, depthWrite: false });
        const rimMat = new THREE.MeshBasicMaterial({ color: 0xfbbf24, side: THREE.DoubleSide, transparent: true, opacity: 0.96, depthTest: false, depthWrite: false });
        const core = new THREE.Mesh(new THREE.CircleGeometry(0.032, 14), coreMat); core.renderOrder = 22;
        const rim = new THREE.Mesh(new THREE.RingGeometry(0.032, 0.056, 16), rimMat); rim.renderOrder = 21;
        dotGrp.add(rim, core); fxRoot.add(dotGrp);
        flashes.push({ mesh: dotGrp, matEntries: [{ mat: coreMat, base: 1.0 }, { mat: rimMat, base: 0.96 }], age: 0, ageCurve: [1.0, 0.45, 0.16], noScale: true, billboard: true });
        if (def && !projRingDefIds.has(def.id)) {
          projRingDefIds.add(def.id);
          const haloGrp = new THREE.Group(); haloGrp.position.copy(contact);
          const dkMat = new THREE.MeshBasicMaterial({ color: 0x0f172a, side: THREE.DoubleSide, transparent: true, opacity: 0.88, depthTest: false, depthWrite: false });
          const amMat = new THREE.MeshBasicMaterial({ color: 0xfbbf24, side: THREE.DoubleSide, transparent: true, opacity: 0.98, depthTest: false, depthWrite: false });
          const hOuter = new THREE.Mesh(new THREE.RingGeometry(0.118, 0.134, 22), dkMat); hOuter.renderOrder = 19;
          const hRing = new THREE.Mesh(new THREE.RingGeometry(0.082, 0.118, 22), amMat); hRing.renderOrder = 20;
          haloGrp.add(hOuter, hRing); fxRoot.add(haloGrp);
          flashes.push({ mesh: haloGrp, matEntries: [{ mat: dkMat, base: 0.88 }, { mat: amMat, base: 0.98 }], age: 0, ageCurve: [1.0, 0.45, 0.16], noScale: true, billboard: true });

          const gRing = new THREE.Mesh(
            new THREE.RingGeometry(0.39, 0.425, 28),
            new THREE.MeshBasicMaterial({ color: 0x38bdf8, side: THREE.DoubleSide, transparent: true, opacity: 0.38, depthWrite: false })
          );
          gRing.rotation.x = -Math.PI * 0.5;
          gRing.position.set(def.x, 0.06, def.z);
          fxRoot.add(gRing);
          flashes.push({ mesh: gRing, age: 0, ageCurve: [1.0, 0.45, 0.16], noScale: true, baseOpacity: 0.38 });
        }
        return;
      }

      const dedupKey = `${ev.tick ?? ''}:${ev.defenderId ?? ''}`;
      if (contactMarkedKeys.has(dedupKey)) return;
      contactMarkedKeys.add(dedupKey);

      // For heavy 2H melee hits/knockdowns where follow-through passes past the target on the impact tick,
      // show the first-contact ghost hammer-head outline + curved motion arc right at the recorded surface contact!
      const isHeavyWeapon = att && (att.weapon === 'Sledgehammer2H' || att.weapon === 'FireAxe2H');
      // Unify Knockdown/TraceHit contact reticle + center contact dot at the EXACT highlighted zone capsule height (|ringY - dotY| === 0)!
      let markPt = contact;
      let snappedOnZone = false;
      if (def && ev.zone && ev.zone !== 'None' && (ev.kind === 'Knockdown' || ev.kind === 'TraceHit')) {
        const sp = ev.zone === 'Head' ? [1.59, 0.06, 0.14] : (ev.zone === 'Legs' ? [0.45, 0.16, 0.22] : [1.14, 0.10, 0.26]);
        const clampedY = Math.max(defElev + sp[0] - sp[1], Math.min(defElev + sp[0] + sp[1], contact.y));
        const radV = new THREE.Vector3(contact.x - def.x, 0, contact.z - def.z);
        const rLen = radV.length();
        const surfX = rLen > 0.02 ? (def.x + (radV.x / rLen) * sp[2]) : contact.x;
        const surfZ = rLen > 0.02 ? (def.z + (radV.z / rLen) * sp[2]) : contact.z;
        if (ev.kind === 'Knockdown' || Math.abs(contact.y - clampedY) > 0.06) {
          markPt = new THREE.Vector3(surfX, clampedY, surfZ);
          snappedOnZone = true;
        }
      }
      if (isHeavyWeapon && (ev.kind === 'TraceHit' || ev.kind === 'Knockdown')) {
        spawnFirstContactGhost(markPt, prevSegById?.get(att.id), currSegById?.get(att.id));
      }
      if (!snappedOnZone && (ev.kind === 'TraceHit' || ev.kind === 'Knockdown')) spawnZoneCapsuleLink(contact, def, ev.zone);

      // Single unified open-center hollow impact reticle at exact markPt (zero solid inner dot occluding blade contact!)
      const reticle = new THREE.Group(); reticle.position.copy(markPt);
      const isHeavyOrHit = ev.kind === 'TraceHit' || ev.kind === 'Knockdown';
      const mkM = (c, o) => new THREE.MeshBasicMaterial({ color: c, side: THREE.DoubleSide, transparent: true, opacity: o, depthTest: false, depthWrite: false });
      const darkMat = mkM(0x0f172a, 0.92), ringMat = mkM(isHeavyOrHit ? 0xfbbf24 : 0xef4444, 0.98), arcMat = mkM(isHeavyOrHit ? 0xfde047 : 0xf87171, 0.88);
      const outerDark = new THREE.Mesh(new THREE.RingGeometry(0.114, 0.126, 24), darkMat); outerDark.renderOrder = 15; outerDark.userData.isInnerRing = true;
      const amberRing = new THREE.Mesh(new THREE.RingGeometry(0.088, 0.114, 24), ringMat); amberRing.renderOrder = 16; amberRing.userData.isInnerRing = true;
      reticle.add(outerDark, amberRing);
      const mats = [{ mat: darkMat, base: 0.92 }, { mat: ringMat, base: 0.98 }, { mat: arcMat, base: 0.88 }];
      for (let k = 0; k < 4; k++) {
        const arc = new THREE.Mesh(new THREE.RingGeometry(0.156, 0.178, 8, 1, (Math.PI * 0.25) + k * (Math.PI * 0.5) - 0.28, 0.56), arcMat);
        arc.renderOrder = 16; reticle.add(arc);
      }
      fxRoot.add(reticle);
      flashes.push({
        mesh: reticle, attId: ev.attackerId, defId: ev.defenderId, isCombatMark: true,
        matEntries: mats, age: 0, ageCurve: [1.0], noScale: true, billboard: true
      });
      return;
    }

    if (isBlast) {
      let maxDist = 0; const blastIds = new Set();
      for (const e of frameEvents) {
        if (e.defenderId >= 0 && (e.kind === 'GrenadeBlast' || e.kind === 'Knockdown' || e.kind === 'Death' || e.kind === 'StaggerHeavy' || e.kind === 'StaggerLight')) blastIds.add(e.defenderId);
      }
      if (fighterById) {
        for (const [id, f] of fighterById.entries()) {
          if (!blastIds.has(id) && f.phase !== 'Down' && f.phase !== 'Dead') continue;
          const d = Math.hypot(f.x - contact.x, f.z - contact.z);
          if (blastIds.has(id) || d < 5.5) maxDist = Math.max(maxDist, d);
        }
      }
      spawnBlastRings(contact, Math.max(ev.radius || 3.5, maxDist + 0.38));
      return;
    }

    const mesh = new THREE.Mesh(new THREE.SphereGeometry(0.14, 10, 8), new THREE.MeshBasicMaterial({ color: isParry ? 0x38bdf8 : 0xef4444, transparent: true, opacity: 0.85, depthWrite: false }));
    mesh.position.copy(contact); mesh.renderOrder = 15; fxRoot.add(mesh);
    flashes.push({ mesh, attId: ev.attackerId, defId: ev.defenderId, isCombatMark: true, ttl: 3, maxTtl: 3, baseOpacity: 0.85 });
  }

  function updateProjectiles(projList) {
    const alive = new Set();
    for (const p of (projList || [])) {
      alive.add(p.id);
      let mesh = projectiles.get(p.id);
      const isGren = p.kind === 'Grenade';
      if (!mesh) {
        mesh = new THREE.Mesh(
          isGren ? new THREE.SphereGeometry(0.14, 8, 6) : new THREE.CylinderGeometry(0.011, 0.011, 0.36, 6),
          new THREE.MeshBasicMaterial({ color: isGren ? 0xf59e0b : 0xfef08a })
        );
        fxRoot.add(mesh); projectiles.set(p.id, mesh);
      }
      mesh.position.set(p.x, p.y, p.z);
      if (!isGren) {
        const vx = Number(p.vx) || 0, vy = Number(p.vy) || 0, vz = Number(p.vz) || 0;
        const vLen = Math.hypot(vx, vy, vz);
        if (vLen > 0.1) { mesh.visible = true; mesh.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), new THREE.Vector3(vx / vLen, vy / vLen, vz / vLen)); }
        else mesh.visible = false;
      }
    }
    for (const [id, mesh] of projectiles.entries()) { if (!alive.has(id)) { fxRoot.remove(mesh); projectiles.delete(id); } }
  }

  function reanchorMountedProjectileFx(attId, socketW) {
    if (!socketW) return;
    for (const rec of tickMountedProjFx) {
      if (rec.attId !== attId) continue;
      rec.org.position.copy(socketW);
      if (!rec.hasHit) continue;
      for (const old of rec.beams) {
        fxRoot.remove(old);
        const idx = flashes.findIndex(x => x.mesh === old);
        if (idx >= 0) flashes.splice(idx, 1);
      }
      rec.beams.length = 0;
      spawnProjBeams(socketW, rec.contact, rec.coreCol, rec.glowCol, rec.beams, rec.attId);
    }
  }

  function tickFx() {
    for (let i = flashes.length - 1; i >= 0; i--) {
      const f = flashes[i];
      if (f.ageCurve) {
        const idx = f.age++;
        if (idx >= f.ageCurve.length) { fxRoot.remove(f.mesh); flashes.splice(i, 1); continue; }
        const mult = f.ageCurve[idx];
        if (f.matEntries) for (let k = 0; k < f.matEntries.length; k++) f.matEntries[k].mat.opacity = mult * f.matEntries[k].base;
        else if (f.mat || f.mesh.material) (f.mat || f.mesh.material).opacity = mult * (f.baseOpacity ?? 0.90);
        if (f.thinOnAge && idx >= 0) f.mesh.scale.set(0.50, 1, 0.50);
        continue;
      }
      f.ttl--;
      const ratio = Math.max(0, f.ttl / f.maxTtl);
      if (f.matEntries) for (let k = 0; k < f.matEntries.length; k++) f.matEntries[k].mat.opacity = ratio * f.matEntries[k].base;
      else if (f.mat || f.mesh.material) (f.mat || f.mesh.material).opacity = ratio * (f.baseOpacity ?? 0.90);
      if (!f.noScale) f.mesh.scale.setScalar(1.0 + (1.0 - ratio) * 0.55);
      if (f.ttl <= 0) { fxRoot.remove(f.mesh); flashes.splice(i, 1); }
    }
  }

  function orientBillboards(camQuat) {
    if (!camQuat) return;
    for (let i = 0; i < flashes.length; i++) if (flashes[i].billboard) flashes[i].mesh.quaternion.copy(camQuat);
  }

  function clearFx() {
    for (const m of projectiles.values()) fxRoot.remove(m);
    projectiles.clear();
    for (const f of flashes) fxRoot.remove(f.mesh);
    flashes.length = 0; tickMountedProjFx.length = 0;
    contactMarkedKeys.clear(); projRingDefIds.clear(); projHitDefIds.clear();
    frameEvents = []; frameHasBlast = false;
    blockLeadersVisible = true; deathBadgesVisible = true; fxRoot.visible = true;
  }
  const setVisible = v => { fxRoot.visible = Boolean(v); };
  const setBlockLeadersVisible = v => { blockLeadersVisible = Boolean(v); for (let i = 0; i < flashes.length; i++) if (flashes[i].isBlockLeader) flashes[i].mesh.visible = blockLeadersVisible; };
  const setDeathBadgesVisible = v => { deathBadgesVisible = Boolean(v); for (let i = 0; i < flashes.length; i++) if (flashes[i].isDeathBadge) flashes[i].mesh.visible = deathBadgesVisible; };
  const setProjBeamScale = mult => {
    const m = Math.max(0.1, Number(mult) || 1);
    for (const f of flashes) if (f.isProjBeam) { const b = (f.thinOnAge && (f.age || 0) >= 1) ? 0.50 : 1.0; f.mesh.scale.set(b * m, 1, b * m); }
  };
  const setFxFocusIds = idSet => {
    for (const f of flashes) {
      if (!f.isCombatMark && !f.isDeathBadge && !f.isProjBeam) continue;
      if (!idSet) { f.mesh.visible = f.isDeathBadge ? deathBadgesVisible : true; continue; }
      const keep = f.isProjBeam ? (f.attId !== undefined && idSet.has(f.attId))
        : (f.isCombatMark && f.defId !== undefined && idSet.size >= 2)
          ? (idSet.has(f.defId) && (f.attId === undefined || idSet.has(f.attId)))
          : ((f.attId !== undefined && idSet.has(f.attId)) || (f.defId !== undefined && idSet.has(f.defId)));
      f.mesh.visible = keep && (!f.isDeathBadge || deathBadgesVisible);
    }
  };
  const setHideAgedReticles = hide => { for (const f of flashes) if (f.isCombatMark && (f.age || 0) >= 2) f.mesh.visible = !hide; };
  const setCombatMarksVisible = v => { for (const f of flashes) if (f.isCombatMark) f.mesh.visible = Boolean(v); };
  const setHollowReticleMode = on => {
    const h = Boolean(on);
    for (const f of flashes) {
      if (f.isZoneLink) f.mesh.visible = !h;
      if (f.isCombatMark && f.mesh?.children) {
        f.mesh.scale.setScalar(h ? 1.42 : 1.0);
        for (const c of f.mesh.children) {
          if (c.userData?.isInnerRing) c.visible = !h;
          else if (c.material) c.material.depthTest = h;
        }
      }
    }
  };
  return { beginFrame, spawnEventFx, reanchorMountedProjectileFx, updateProjectiles, tickFx, orientBillboards, clearFx, setVisible, setFxFocusIds, setProjBeamScale, setHideAgedReticles, setCombatMarksVisible, setHollowReticleMode, setBlockLeadersVisible, setDeathBadgesVisible };
}
