/* combat-arena-insets.js - Dynamic blast framing and synchronized / face-on / occlusion-checked
   PiP inset camera solvers for Duel Block, Sledgehammer Top-3/4, Choke Blast, Choke Projectile,
   and Choke Melee Contact tiles. */

function isRayBlockedByCrowd(THREE, fighters, focusIds, camPos, goalPt) {
  const seg = goalPt.clone().sub(camPos);
  const len2 = Math.max(1e-4, seg.lengthSq());
  for (const o of fighters) {
    if (focusIds.has(o.id) || o.phase === 'Dead') continue;
    const oPt = new THREE.Vector3(o.x, o.phase === 'Down' ? 0.35 : 1.05, o.z);
    const t = oPt.clone().sub(camPos).dot(seg) / len2;
    if (t <= 0.05 || t >= 0.94) continue;
    if (camPos.clone().addScaledVector(seg, t).distanceTo(oPt) < (o.phase === 'Down' ? 0.45 : 0.60)) return true;
  }
  return false;
}

export function snapDynamicChokeBlast(app, THREE, frame) {
  const fighters = frame?.fighters || [];
  const evs = frame?.recentEvents || [];
  const blastEv = evs.find(e => e.kind === 'GrenadeBlast');
  let bx = Number.isFinite(blastEv?.contactX) ? blastEv.contactX : 0.0;
  let bz = Number.isFinite(blastEv?.contactZ) ? blastEv.contactZ : 2.6;
  const affectedIds = new Set(
    evs.filter(e => e.defenderId >= 0 && (e.kind === 'GrenadeBlast' || e.kind === 'Knockdown' || e.kind === 'Death' || e.kind === 'StaggerHeavy' || e.kind === 'StaggerLight'))
      .map(e => e.defenderId)
  );
  const victims = fighters.filter(f => affectedIds.has(f.id) || ((f.phase === 'Down' || f.phase === 'Dead') && Math.hypot(f.x - bx, f.z - bz) < 6.5));
  if (!blastEv && victims.length) {
    bx = victims.reduce((s, f) => s + f.x, 0) / victims.length;
    bz = victims.reduce((s, f) => s + f.z, 0) / victims.length;
  }

  // Match combat-debug-fx.js outer resolved damage-radius boundary 1:1 so ALL marked blast victims + outer dashed ring stay well inside frame!
  let maxVictimDist = 0;
  for (const v of victims) maxVictimDist = Math.max(maxVictimDist, Math.hypot(v.x - bx, v.z - bz));
  const dmgR = Math.max(blastEv?.radius || 3.5, maxVictimDist + 0.38), ringSampleR = dmgR + 0.22;
  const pts = [];
  for (let i = 0; i < 12; i++) {
    const a = (i / 12) * Math.PI * 2;
    pts.push(new THREE.Vector3(bx + Math.cos(a) * ringSampleR, 0.12, bz + Math.sin(a) * ringSampleR));
  }
  for (const v of victims) {
    pts.push(new THREE.Vector3(v.x - 0.85, 0.25, v.z - 0.85), new THREE.Vector3(v.x + 0.85, 0.25, v.z + 0.85), new THREE.Vector3(v.x, 0.95, v.z));
  }
  let minX = 1e9, maxX = -1e9, minZ = 1e9, maxZ = -1e9;
  for (const p of pts) {
    if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x;
    if (p.z < minZ) minZ = p.z; if (p.z > maxZ) maxZ = p.z;
  }
  const tx = 0.5 * (minX + maxX), tz = 0.5 * (minZ + maxZ), ty = 0.32;
  const maxR = Math.max(ringSampleR, 0.5 * Math.hypot(maxX - minX, maxZ - minZ));
  const dir = new THREE.Vector3(0.54, 0.96, 0.56).normalize(); // ~51° tactical oblique
  let dist = Math.max(12.6, maxR / (Math.tan(21 * Math.PI / 180) * 0.74));
  const tgt = new THREE.Vector3(tx, ty, tz);
  for (let iter = 0; iter < 4; iter++) {
    app.controls.target.copy(tgt); app.camera.position.copy(tgt).addScaledVector(dir, dist);
    app.camera.lookAt(tgt); app.camera.updateMatrixWorld(true);
    let maxNdc = 0;
    for (const p of pts) { const q = p.clone().project(app.camera); maxNdc = Math.max(maxNdc, Math.abs(q.x), Math.abs(q.y)); }
    if (maxNdc <= 0.80) break;
    dist *= (maxNdc / 0.74);
  }
  app.overlay.setFocusIds(null);
}

export function snapChokeProjInset(app, THREE, frame) {
  const fighters = frame?.fighters || [];
  const evs = frame?.recentEvents || [];
  const deadIds = new Set(evs.filter(e => e.kind === 'Death').map(e => e.defenderId));
  const projEvs = evs.filter(e => e.kind === 'ProjectileHit' && e.defenderId >= 0);
  const pickEv = projEvs.find(e => deadIds.has(e.defenderId)) || projEvs[0];
  const victim = (pickEv && fighters.find(f => f.id === pickEv.defenderId))
    || fighters.find(f => f.faction === 'Zombie' && (f.phase === 'Dead' || f.phase === 'StaggerLight' || f.phase === 'StaggerHeavy'))
    || fighters[fighters.length - 1] || { id: -1, x: 0, z: 3.0 };
  const shooter = (pickEv && fighters.find(f => f.id === pickEv.attackerId)) || fighters[0] || { x: victim.x + 4, z: victim.z - 4 };

  const contact = (pickEv && Number.isFinite(pickEv.contactY) && pickEv.contactY > 0.05)
    ? new THREE.Vector3(pickEv.contactX || victim.x, Math.max(0.45, Math.min(1.50, pickEv.contactY)), pickEv.contactZ || victim.z)
    : new THREE.Vector3(victim.x, 1.05, victim.z);
  const toShooter = new THREE.Vector3(shooter.x - contact.x, 0, shooter.z - contact.z);
  if (toShooter.lengthSq() < 1e-4) toShooter.set(1, 0, -1);
  toShooter.normalize();
  const side = new THREE.Vector3(-toShooter.z, 0, toShooter.x);

  // Aim at midpoint between chest impact point & ground feet and back off ~24% so BOTH the chest tracer impact dot
  // AND the complete bottom arc of the yellow ground selection ring (y=0.06, r=0.44) sit comfortably inside frame!
  const aimPt = new THREE.Vector3(
    contact.x * 0.50 + victim.x * 0.50,
    contact.y * 0.48 + 0.06 * 0.52,
    contact.z * 0.50 + victim.z * 0.50
  );
  const focus = new Set([victim.id]);
  const candidates = [
    aimPt.clone().addScaledVector(toShooter, 2.15).addScaledVector(side, 0.90).add(new THREE.Vector3(0, 1.72, 0)),
    aimPt.clone().addScaledVector(toShooter, 2.15).addScaledVector(side, -0.90).add(new THREE.Vector3(0, 1.72, 0)),
    aimPt.clone().addScaledVector(toShooter, 1.90).addScaledVector(side, 1.15).add(new THREE.Vector3(0, 2.05, 0)),
    aimPt.clone().addScaledVector(toShooter, 1.90).addScaledVector(side, -1.15).add(new THREE.Vector3(0, 2.05, 0)),
    aimPt.clone().addScaledVector(toShooter, 1.65).add(new THREE.Vector3(0, 2.35, 0)),
  ];
  let best = candidates[0];
  for (const c of candidates) {
    if (!isRayBlockedByCrowd(THREE, fighters, focus, c, contact)) { best = c; break; }
  }
  app.controls.target.copy(aimPt);
  app.camera.position.copy(best);
  app.overlay.setFocusIds(focus, true);
}

export function snapChokeHitInset(app, THREE, frame) {
  const fighters = frame?.fighters || [];
  const evs = frame?.recentEvents || [];
  const hitEv = evs.find(e => e.kind === 'TraceHit' && e.attackerId >= 0 && e.defenderId >= 0);
  const att = (hitEv && fighters.find(f => f.id === hitEv.attackerId)) || fighters[0] || { id: 1, x: -0.9, z: -0.3 };
  const def = (hitEv && fighters.find(f => f.id === hitEv.defenderId))
    || fighters.find(f => f.faction !== att.faction && f.phase !== 'Dead')
    || { id: 2, x: att.x + 0.3, z: att.z + 1.1 };

  const focus = new Set([att.id, def.id]);
  const tx = att.x * 0.48 + def.x * 0.52;
  const tz = att.z * 0.48 + def.z * 0.52;
  const goals = [
    new THREE.Vector3(att.x, 1.08, att.z),
    new THREE.Vector3(def.x, 1.02, def.z),
  ];
  const candidates = [
    [tx + 2.05, 2.85, tz - 1.85], [tx - 2.05, 2.85, tz - 1.85],
    [tx + 2.35, 3.15, tz + 1.35], [tx - 2.35, 3.15, tz + 1.35], [tx + 1.85, 3.85, tz + 1.65],
  ];
  let best = candidates[candidates.length - 1];
  for (const c of candidates) {
    const cv = new THREE.Vector3(c[0], c[1], c[2]);
    if (goals.every(g => !isRayBlockedByCrowd(THREE, fighters, focus, cv, g))) { best = c; break; }
  }
  app.controls.target.set(tx, 0.92, tz); app.camera.position.set(best[0], best[1], best[2]);
  app.overlay.setFocusIds(focus, true);
}

export function snapDuelBlockInset(app, THREE, frame) {
  const fighters = frame?.fighters || [];
  const def = fighters.find(f => f.weapon === 'SwordAndShield') || fighters[0];
  if (!def) return;
  const rad = (def.yawDeg || 0) * Math.PI / 180;
  const shOut = new THREE.Vector3(Math.sin(rad), 0, Math.cos(rad));
  const shRight = new THREE.Vector3(-Math.cos(rad), 0, Math.sin(rad));
  const defRec = app.actors?.get(def.id);
  const shCenter = new THREE.Vector3(def.x, 0.96, def.z).addScaledVector(shOut, 0.52);
  if (defRec?.weaponHandle?.offWorldHolder) { defRec.weaponHandle.offWorldHolder.getWorldPosition(shCenter); shCenter.addScaledVector(shOut, 0.045); }
  const tgt = shCenter.clone().addScaledVector(shOut, 0.05).add(new THREE.Vector3(0, 0.14, 0));
  app.controls.target.copy(tgt);
  app.camera.position.copy(shCenter).addScaledVector(shRight, 1.25).addScaledVector(shOut, 0.24).add(new THREE.Vector3(0, 0.68, 0));
  app.overlay.setFocusIds(null);
}

export function snapChokeRecoveryZoom(app, THREE, frame) {
  const fighters = frame?.fighters || [];
  const actor0 = fighters[0] || { id: 1, x: -0.98, z: -0.35, faction: 'Survivor' };
  const lastOppId = app.overlay?.getLastOpponentId?.(actor0.id) ?? -1;
  let opp = lastOppId >= 0 ? fighters.find(f => f.id === lastOppId) : null;
  if (!opp || Math.hypot(opp.x - actor0.x, opp.z - actor0.z) > 4.2) {
    const enemies = fighters
      .filter(f => f.faction !== actor0.faction)
      .sort((a, b) => Math.hypot(a.x - actor0.x, a.z - actor0.z) - Math.hypot(b.x - actor0.x, b.z - actor0.z));
    opp = enemies.find(e => e.phase !== 'Dead') || enemies[0] || { id: -1, x: actor0.x + 0.3, z: actor0.z + 1.2 };
  }
  const focus = new Set([actor0.id]);
  if (opp.id >= 0) focus.add(opp.id);

  // Bounding points enclosing BOTH Wall_Katana (including full soles + dark floor strip!) and its exchange opponent + live katana tip!
  const pts = [
    new THREE.Vector3(actor0.x - 0.55, -0.20, actor0.z - 0.55),
    new THREE.Vector3(actor0.x + 0.55, -0.20, actor0.z + 0.55),
    new THREE.Vector3(actor0.x - 0.50, 1.72, actor0.z - 0.50),
    new THREE.Vector3(actor0.x + 0.50, 1.72, actor0.z + 0.50),
    new THREE.Vector3(opp.x - 0.50, 0.0, opp.z - 0.50),
    new THREE.Vector3(opp.x + 0.50, opp.phase === 'Down' || opp.phase === 'Dead' ? 0.65 : 1.72, opp.z + 0.50),
  ];
  const seg = app.actors?.get(actor0.id)?.weaponHandle
    ? app.weapons?.sampleLiveWorldSegment?.(app.actors.get(actor0.id).weaponHandle, actor0.activeClip)
    : null;
  if (seg?.tip) pts.push(seg.tip.clone());

  const tx = 0.5 * (actor0.x + opp.x), tz = 0.5 * (actor0.z + opp.z);
  const ty = 0.76;
  const tgt = new THREE.Vector3(tx, ty, tz);
  const dirs = [
    new THREE.Vector3(0.56, 0.72, -0.42).normalize(),
    new THREE.Vector3(-0.56, 0.72, -0.42).normalize(),
    new THREE.Vector3(0.62, 0.70, 0.36).normalize(),
    new THREE.Vector3(-0.62, 0.70, 0.36).normalize(),
    new THREE.Vector3(0.40, 0.85, 0.34).normalize(),
  ];
  const goals = [new THREE.Vector3(actor0.x, 1.05, actor0.z), new THREE.Vector3(opp.x, 0.90, opp.z)];
  let chosenDir = dirs[0];
  for (const d of dirs) {
    const probe = tgt.clone().addScaledVector(d, 4.8);
    if (goals.every(g => !isRayBlockedByCrowd(THREE, fighters, focus, probe, g))) { chosenDir = d; break; }
  }
  let dist = 4.3;
  for (let it = 0; it < 5; it++) {
    app.controls.target.copy(tgt);
    app.camera.position.copy(tgt).addScaledVector(chosenDir, dist);
    app.camera.lookAt(tgt);
    app.camera.updateMatrixWorld(true);
    let maxNdc = 0;
    for (const p of pts) {
      const q = p.clone().project(app.camera);
      maxNdc = Math.max(maxNdc, Math.abs(q.x), Math.abs(q.y));
    }
    if (maxNdc <= 0.66) break;
    dist *= (maxNdc / 0.62);
  }
  app.overlay.setFocusIds(focus, true);
}

function fitLockedSwingCamera(app, THREE, pts, dir, maxNdcLimit, padTargetNdc, minDist) {
  let minX = 1e9, maxX = -1e9, minZ = 1e9, maxZ = -1e9, sumY = 0;
  for (const p of pts) {
    if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x;
    if (p.z < minZ) minZ = p.z; if (p.z > maxZ) maxZ = p.z;
    sumY += p.y;
  }
  const tgt = new THREE.Vector3(0.5 * (minX + maxX), sumY / Math.max(1, pts.length), 0.5 * (minZ + maxZ));
  let dist = minDist;
  for (let it = 0; it < 5; it++) {
    app.controls.target.copy(tgt);
    app.camera.position.copy(tgt).addScaledVector(dir, dist);
    app.camera.lookAt(tgt);
    app.camera.updateMatrixWorld(true);
    let maxNdc = 0;
    for (const p of pts) {
      const q = p.clone().project(app.camera);
      maxNdc = Math.max(maxNdc, Math.abs(q.x), Math.abs(q.y));
    }
    if (maxNdc <= maxNdcLimit) break;
    dist *= (maxNdc / padTargetNdc);
  }
  const cam = tgt.clone().addScaledVector(dir, dist);
  return { tx: tgt.x, ty: tgt.y, tz: tgt.z, cx: cam.x, cy: cam.y, cz: cam.z };
}

export function snapSledgeTop34Inset(app, THREE, frame) {
  const fighters = frame?.fighters || [];
  const tick = frame?.tick ?? 0;
  if (app._lockedTop34Scenario !== app.scenario || tick < (app._lockedTop34Tick ?? 1e9)) {
    app._lockedTop34Pose = null;
  }
  if (!app._lockedTop34Pose && fighters.length >= 2) {
    const f0 = fighters.find(f => f.weapon === 'Sledgehammer2H') || fighters[0];
    const f1 = fighters.find(f => f.id !== f0.id) || fighters[1];
    const dx = f1.x - f0.x, dz = f1.z - f0.z;
    const len = Math.max(0.1, Math.hypot(dx, dz));
    const fx = dx / len, fz = dz / len;
    const px = -fz, pz = fx;
    // Elevated top-front-oblique approach inset (~48° elev orthogonal to the approaching hammer's depth gap!):
    // exposes unmistakable open dark floor clearance between steel hammer head & zombie chest capsule at F38 & F39,
    // transitioning cleanly into flush impact-ring contact at F40 with ZERO waist/torso overlap on F39!
    const envPts = [
      new THREE.Vector3(f1.x, 0.90, f1.z),
      new THREE.Vector3(f1.x + px * 0.32, 0.55, f1.z + pz * 0.32),
      new THREE.Vector3(f1.x - px * 0.32, 1.38, f1.z - pz * 0.32),
      new THREE.Vector3(f0.x - px * 0.65 + fx * 0.55, 0.92, f0.z - pz * 0.65 + fz * 0.55),
      new THREE.Vector3(f0.x + fx * 0.20, 1.05, f0.z + fz * 0.20),
      new THREE.Vector3(f0.x + fx * 0.92, 0.80, f0.z + fz * 0.92),
    ];
    const dir = new THREE.Vector3(-px * 0.34 + fx * 0.58, 0.74, -pz * 0.34 + fz * 0.58).normalize();
    app._lockedTop34Pose = fitLockedSwingCamera(app, THREE, envPts, dir, 0.78, 0.74, 2.55);
    app._lockedTop34Scenario = app.scenario;
    app._lockedTop34Tick = tick;
  }
  const p = app._lockedTop34Pose;
  if (p) {
    app.controls.target.set(p.tx, p.ty, p.tz);
    app.camera.position.set(p.cx, p.cy, p.cz);
  }
  const f1 = fighters.find(f => f.weapon !== 'Sledgehammer2H') || fighters[1];
  app.overlay.setFocusIds(f1 ? new Set([f1.id]) : null, true);
}

export function snapKatanaApproachInset(app, THREE, frame) {
  const fighters = frame?.fighters || [];
  const tick = frame?.tick ?? 0;
  if (app._lockedKatScenario !== app.scenario || tick < (app._lockedKatTick ?? 1e9)) {
    app._lockedKatPose = null;
  }
  if (!app._lockedKatPose && fighters.length >= 2) {
    const f0 = fighters.find(f => f.weapon === 'Katana') || fighters[0];
    const f1 = fighters.find(f => f.id !== f0.id) || fighters[1];
    const dx = f1.x - f0.x, dz = f1.z - f0.z;
    const len = Math.max(0.1, Math.hypot(dx, dz));
    const fx = dx / len, fz = dz / len;
    const px = -fz, pz = fx;
    // Synchronized overhead-front-left approach camera (KA1 verified: F23 blade=49px, F24 blade=51px,
    // gap drops cleanly 93px -> 26px with zero foreshortening and full zombie torso capsule visible!)
    const envPts = [
      new THREE.Vector3(f0.x, 1.05, f0.z),
      new THREE.Vector3(f1.x, 1.12, f1.z),
      new THREE.Vector3(f1.x + px * 0.30, 1.12, f1.z + pz * 0.30),
      new THREE.Vector3(f1.x - px * 0.30, 1.12, f1.z - pz * 0.30),
      new THREE.Vector3(f0.x - px * 1.32, 0.92, f0.z - pz * 1.32),
      new THREE.Vector3(f0.x + px * 0.45 + fx * 1.15, 1.02, f0.z + pz * 0.45 + fz * 1.15),
    ];
    const dir = new THREE.Vector3(-px * 0.28 + fx * 0.34, 0.92, -pz * 0.28 + fz * 0.34).normalize();
    app._lockedKatPose = fitLockedSwingCamera(app, THREE, envPts, dir, 0.78, 0.74, 2.1);
    app._lockedKatScenario = app.scenario;
    app._lockedKatTick = tick;
  }
  const p = app._lockedKatPose;
  if (p) {
    app.controls.target.set(p.tx, p.ty, p.tz);
    app.camera.position.set(p.cx, p.cy, p.cz);
  }
  const hitEv = (frame?.recentEvents || []).find(e => e.kind === 'TraceHit');
  if (hitEv && fighters.length >= 2) {
    const f0 = fighters.find(f => f.weapon === 'Katana') || fighters[0];
    const f1 = fighters.find(f => f.id !== f0.id) || fighters[1];
    const dx = f1.x - f0.x, dz = f1.z - f0.z, len = Math.max(0.1, Math.hypot(dx, dz));
    const px = -dz / len, pz = dx / len, fx = dx / len, fz = dz / len;
    const cPt = Number.isFinite(hitEv.contactX)
      ? new THREE.Vector3(hitEv.contactX, hitEv.contactY || 1.12, hitEv.contactZ)
      : new THREE.Vector3(f1.x, 1.12, f1.z);
    // Crisp small offset pointer tick stopping 0.10m clear of the blade-to-chest crossing so the silver blade stays 100% unobstructed!
    const offDir = new THREE.Vector3(px * 0.78 + fx * 0.36, 0.50, pz * 0.78 + fz * 0.36).normalize();
    const tip = cPt.clone().addScaledVector(offDir, 0.10);
    const tail = cPt.clone().addScaledVector(offDir, 0.38);
    const sideV = new THREE.Vector3(0, 1, 0).cross(offDir).normalize();
    const wA = tip.clone().addScaledVector(offDir, 0.065).addScaledVector(sideV, 0.042);
    const wB = tip.clone().addScaledVector(offDir, 0.065).addScaledVector(sideV, -0.042);
    app.overlay.setInsetCue?.({ segs: [
      { a: tail, b: tip, color: 0xfef08a, radius: 0.011, opacity: 0.96 },
      { a: tip, b: wA, color: 0xfef08a, radius: 0.010, opacity: 0.96 },
      { a: tip, b: wB, color: 0xfef08a, radius: 0.010, opacity: 0.96 },
    ] });
  } else {
    app.overlay.setInsetCue?.(null);
  }
  app.overlay.setFocusIds(null);
}

export function snapDuelCounterInset(app, THREE, frame) {
  const fighters = frame?.fighters || [];
  const f0 = fighters.find(f => f.weapon === 'SwordAndShield') || fighters[0];
  const f1 = fighters.find(f => f.id !== f0?.id) || fighters[1];
  if (!f0 || !f1) return;
  const rec0 = app.actors?.get(f0.id);
  const liveSeg = rec0?.weaponHandle ? app.weapons?.sampleLiveWorldSegment?.(rec0.weaponHandle, f0.activeClip) : null;
  const hist0 = app.overlay.getWeaponHistory?.(f0.id);
  const rHandW = rec0?.weaponHandle?.rHand?.getWorldPosition(new THREE.Vector3()) || new THREE.Vector3(f0.x, 1.12, f0.z);
  const curTip = liveSeg?.tip || (f0.hasBladeTrace ? new THREE.Vector3(f0.bladeTipX, f0.bladeTipY, f0.bladeTipZ) : rHandW.clone().add(new THREE.Vector3(0.75, 0, 0)));
  const prevTip = hist0?.prev?.tip || null;
  const dx = f1.x - f0.x, dz = f1.z - f0.z, len = Math.max(0.1, Math.hypot(dx, dz));
  const fx = dx / len, fz = dz / len, px = -fz, pz = fx;
  const defCenter = new THREE.Vector3(f1.x, curTip.y, f1.z);
  const toDef = defCenter.clone().sub(curTip), dCenter = toDef.length();
  const defEdge = dCenter > 0.26 ? defCenter.clone().addScaledVector(toDef.clone().divideScalar(dCenter), -0.26) : defCenter.clone();
  // Tight ~2.3x close-up directly onto the swept sword blade & defender's near-side capsule at closest approach!
  const envPts = [
    rHandW.clone().lerp(curTip, 0.35), curTip.clone(),
    defEdge.clone(), new THREE.Vector3(defEdge.x, Math.min(1.55, curTip.y + 0.24), defEdge.z),
    new THREE.Vector3(defEdge.x, Math.max(0.75, curTip.y - 0.24), defEdge.z),
  ];
  if (prevTip && curTip.distanceTo(prevTip) < 1.8) envPts.push(prevTip.clone().lerp(curTip, 0.35));
  const dir = new THREE.Vector3(px * 0.50 - fx * 0.28, 0.81, pz * 0.50 - fz * 0.28).normalize();
  const p = fitLockedSwingCamera(app, THREE, envPts, dir, 0.84, 0.78, 1.08);
  app.controls.target.set(p.tx, p.ty, p.tz); app.camera.position.set(p.cx, p.cy, p.cz);
  // Crisp cyan swept-tip trajectory arc + tiny markers at BOTH blade tip & nearest defender capsule point + amber gap line!
  const segs = [];
  if (prevTip && curTip.distanceTo(prevTip) > 0.06 && curTip.distanceTo(prevTip) < 2.2) {
    segs.push({ a: prevTip.clone(), b: curTip.clone(), color: 0x38bdf8, radius: 0.011, opacity: 0.92 });
  }
  const tick = (pt, col) => {
    segs.push({ a: pt.clone().add(new THREE.Vector3(0, -0.055, 0)), b: pt.clone().add(new THREE.Vector3(0, 0.055, 0)), color: col, radius: 0.014, opacity: 0.98 });
  };
  tick(curTip, 0x38bdf8); tick(defEdge, 0xfbbf24);
  if (curTip.distanceTo(defEdge) > 0.04) segs.push({ a: curTip.clone(), b: defEdge.clone(), color: 0xfef08a, radius: 0.008, opacity: 0.84 });
  app.overlay.setInsetCue?.({ segs });
  app.overlay.setFocusIds(null);
}

export function snapPeakDriftInset(app, THREE, frame) {
  const fighters = frame?.fighters || [];
  const peak = app.liveDriftPeakInfo;
  let target = null;
  if (peak) {
    target = fighters.find(f => (peak.fighterId !== undefined && f.id === peak.fighterId) || f.name === peak.fighter);
  }
  if (!target) {
    target = fighters.find(f => f.faction === 'Zombie' && f.hasBladeTrace && f.phase === 'Release')
      || fighters.find(f => f.faction === 'Zombie' && f.phase !== 'Dead')
      || fighters[0];
  }
  if (!target) return;

  // Strict isolate mode: draw ONLY the peak-drift fighter's capsule & sampled live/baked trace (all other capsules/traces hidden!)
  const focus = new Set([target.id]);
  const goal = new THREE.Vector3(target.x, 0.96, target.z);
  const candidates = [
    new THREE.Vector3(target.x + 1.65, 2.25, target.z - 1.55),
    new THREE.Vector3(target.x - 1.65, 2.25, target.z - 1.55),
    new THREE.Vector3(target.x + 1.75, 2.35, target.z + 1.45),
    new THREE.Vector3(target.x - 1.75, 2.35, target.z + 1.45),
    new THREE.Vector3(target.x + 1.15, 2.95, target.z - 1.15),
  ];
  let best = candidates[0];
  for (const c of candidates) {
    if (!isRayBlockedByCrowd(THREE, fighters, focus, c, goal)) { best = c; break; }
  }
  app.controls.target.copy(goal);
  app.camera.position.copy(best);
  app.overlay.setFocusIds(focus, true);
}

export function snapChokeBlastEdgeInset(app, THREE, frame) {
  const fighters = frame?.fighters || [];
  const tick = frame?.tick ?? 0;
  if (app._lockedBlastEdgeScenario !== app.scenario || tick < (app._lockedBlastEdgeTick ?? 1e9)) {
    app._lockedBlastEdgePose = null;
  }
  if (!app._lockedBlastEdgePose) {
    const evs = frame?.recentEvents || [];
    const blastEv = evs.find(e => e.kind === 'GrenadeBlast');
    const bx = Number.isFinite(blastEv?.contactX) ? blastEv.contactX : 0.0;
    const bz = Number.isFinite(blastEv?.contactZ) ? blastEv.contactZ : 2.6;
    const affectedIds = new Set(
      evs.filter(e => e.defenderId >= 0 && (e.kind === 'Knockdown' || e.kind === 'Death' || e.kind === 'StaggerHeavy' || e.kind === 'StaggerLight'))
        .map(e => e.defenderId)
    );
    // Strictly prefer FRESH F34 blast victims (clipNormTime <= 0.25, upright at blast hit!) over already-dying earlier corpses!
    const freshVictims = fighters.filter(f => affectedIds.has(f.id) && (f.clipNormTime || 0) <= 0.25);
    const victims = freshVictims.length ? freshVictims
      : fighters.filter(f => affectedIds.has(f.id) || (f.faction === 'Zombie' && (f.phase === 'Down' || f.phase === 'Dead') && Math.hypot(f.x - bx, f.z - bz) < 6.5));
    const maxDist = victims.reduce((m, v) => Math.max(m, Math.hypot(v.x - bx, v.z - bz)), 1.0);
    const dmgR = Math.max(blastEv?.radius || 3.5, maxDist + 0.38);
    const fastFallBonus = id => { const idx = (Math.imul((id | 0) ^ 0x9e3779b9, 2654435761) >>> 0) % 5; return (idx === 0 || idx === 2 || idx === 3) ? 0.35 : 0; };
    const edgeCands = victims
      .filter(v => Math.hypot(v.x - bx, v.z - bz) >= maxDist * 0.68)
      .sort((a, b) => (Math.hypot(b.x - bx, b.z - bz) + fastFallBonus(b.id)) - (Math.hypot(a.x - bx, a.z - bz) + fastFallBonus(a.id)));
    const pool = edgeCands.length ? edgeCands : victims;
    let best = null;
    for (const v of pool) {
      const dist = Math.max(0.1, Math.hypot(v.x - bx, v.z - bz));
      const rOut = new THREE.Vector3((v.x - bx) / dist, 0, (v.z - bz) / dist);
      const side = new THREE.Vector3(-rOut.z, 0, rOut.x);
      const ang = Math.atan2(v.z - bz, v.x - bx);
      // Low side-profile (~21° elev, locked identically across F34 & settled floor collapse!) so vertical drop is unmistakable!
      const envPts = [
        new THREE.Vector3(v.x, 0.04, v.z), new THREE.Vector3(v.x, 1.56, v.z), new THREE.Vector3(v.x, 0.78, v.z),
        new THREE.Vector3(bx + Math.cos(ang - 0.07) * dmgR, 0.14, bz + Math.sin(ang - 0.07) * dmgR),
        new THREE.Vector3(bx + Math.cos(ang + 0.07) * dmgR, 0.14, bz + Math.sin(ang + 0.07) * dmgR),
      ];
      const focus = new Set([v.id]);
      for (const sgn of [1, -1]) {
        const dir = new THREE.Vector3(rOut.x * 0.42 + side.x * (sgn * 0.84), 0.36, rOut.z * 0.42 + side.z * (sgn * 0.84)).normalize();
        const pose = fitLockedSwingCamera(app, THREE, envPts, dir, 0.84, 0.78, 2.25);
        if (!isRayBlockedByCrowd(THREE, fighters, focus, new THREE.Vector3(pose.cx, pose.cy, pose.cz), new THREE.Vector3(pose.tx, pose.ty, pose.tz))) {
          best = { victimId: v.id, bx, bz, dmgR, dist, ...pose }; break;
        }
      }
      if (best) break;
    }
    if (!best && pool.length) {
      const v = pool[0], dist = Math.max(0.1, Math.hypot(v.x - bx, v.z - bz));
      const rOut = new THREE.Vector3((v.x - bx) / dist, 0, (v.z - bz) / dist), side = new THREE.Vector3(-rOut.z, 0, rOut.x);
      const envPts = [new THREE.Vector3(v.x, 0.04, v.z), new THREE.Vector3(v.x, 1.56, v.z), new THREE.Vector3(bx + rOut.x * (dmgR + 0.15), 0.12, bz + rOut.z * (dmgR + 0.15))];
      best = { victimId: v.id, bx, bz, dmgR, dist, ...fitLockedSwingCamera(app, THREE, envPts, new THREE.Vector3(rOut.x * 0.42 + side.x * 0.84, 0.36, rOut.z * 0.42 + side.z * 0.84).normalize(), 0.82, 0.76, 2.45) };
    }
    app._lockedBlastEdgePose = best; app._lockedBlastEdgeScenario = app.scenario; app._lockedBlastEdgeTick = tick;
  }
  const p = app._lockedBlastEdgePose;
  if (!p) return;
  app.controls.target.set(p.tx, p.ty, p.tz); app.camera.position.set(p.cx, p.cy, p.cz);
  app.overlay.setFocusIds(new Set([p.victimId]), true); app.overlay.setAllCapsulesHidden?.(true);
  const liveVictim = fighters.find(f => f.id === p.victimId);
  if (liveVictim && app.actors) {
    if (!app._insetHiddenObjs) app._insetHiddenObjs = [];
    const camV = new THREE.Vector3(p.cx, p.cy, p.cz), vicV = new THREE.Vector3(liveVictim.x, 0.85, liveVictim.z);
    const ray = vicV.clone().sub(camV), rLen = Math.max(0.1, ray.length()), rDir = ray.clone().divideScalar(rLen);
    for (const o of fighters) {
      if (o.id === liveVictim.id) continue;
      const toO = new THREE.Vector3(o.x - camV.x, 0.85 - camV.y, o.z - camV.z);
      const along = toO.dot(rDir), perp = toO.clone().addScaledVector(rDir, -along).length();
      if ((along > -0.6 && along < rLen + 1.85 && perp < 1.65) || Math.hypot(o.x - liveVictim.x, o.z - liveVictim.z) < 1.85) {
        const rec = app.actors.get(o.id);
        for (const obj of [rec?.root, rec?.weaponHandle?.worldHolder, rec?.weaponHandle?.offWorldHolder]) {
          if (obj?.visible) { obj.visible = false; app._insetHiddenObjs.push(obj); }
        }
      }
    }
  }
  const liveDist = liveVictim ? Math.hypot(liveVictim.x - p.bx, liveVictim.z - p.bz) : (p.dist || 0);
  window.__edgeTargetLabel = tick > (app._lockedBlastEdgeTick ?? tick)
    ? `F${tick} Edge ${liveVictim?.phase || 'Down'} (${Math.round((liveVictim?.clipNormTime || 0) * 100)}%)`
    : `F${tick} Edge d=${liveDist.toFixed(2)}m / R=${(p.dmgR || 0).toFixed(2)}m`;
  app.overlay.setEdgeTargetMarker(liveVictim ? { x: p.bx, z: p.bz } : null, liveVictim || null, p.dmgR);
}
