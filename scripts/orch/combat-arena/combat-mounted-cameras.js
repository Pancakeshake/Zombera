/* combat-mounted-cameras.js - Dynamic tracking overview & close-up PiP inset camera solvers for
   Phase 2 Mounted Couched Lancing (Horse, Motorcycle, Car Passenger Window) and Car-Window
   Lean-Out Katana / Passenger Bow & AR Drive-By contact sheets (Sheets 9 & 10). */

function fitMountedBounds(app, THREE, pts, dir, maxNdcLimit, padTargetNdc, minDist, tight = false) {
  let minX = 1e9, maxX = -1e9, minZ = 1e9, maxZ = -1e9, sumY = 0;
  for (const p of pts) {
    if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x;
    if (p.z < minZ) minZ = p.z; if (p.z > maxZ) maxZ = p.z;
    sumY += p.y;
  }
  const tgt = new THREE.Vector3(0.5 * (minX + maxX), sumY / Math.max(1, pts.length), 0.5 * (minZ + maxZ));
  // Start strictly outside the bounding sphere so NO point ever falls behind the camera plane (prevents NDC explosion / empty tiles!)
  let maxR = tight ? 0.35 : 1.2;
  for (const p of pts) maxR = Math.max(maxR, p.distanceTo(tgt));
  const vFov = (app.camera.fov || 45) * Math.PI / 180;
  const hFov = 2 * Math.atan(Math.tan(vFov * 0.5) * (app.camera.aspect || 1.6));
  const sinHalf = Math.sin(Math.min(vFov, hFov) * 0.5);
  const padStart = tight ? 0.55 : 2.4, padMin = tight ? 0.45 : 2.0;
  let dist = Math.min(46, Math.max(minDist, maxR + padStart, (maxR / Math.max(0.2, sinHalf)) * 0.85));
  for (let it = 0; it < 6; it++) {
    app.controls.target.copy(tgt);
    app.camera.position.copy(tgt).addScaledVector(dir, dist);
    app.camera.lookAt(tgt);
    app.camera.updateMatrixWorld(true);
    let maxNdc = 0;
    for (const p of pts) {
      const q = p.clone().project(app.camera);
      if (q.z > 1.0) { maxNdc = 1.6; break; }
      maxNdc = Math.max(maxNdc, Math.abs(q.x), Math.abs(q.y));
    }
    if (maxNdc <= maxNdcLimit && maxNdc >= padTargetNdc * 0.78) break;
    const ratio = maxNdc > 1e-3 ? (maxNdc / padTargetNdc) : 1.0;
    dist = Math.min(46, Math.max(minDist, maxR + padMin, dist * Math.max(0.68, Math.min(1.55, ratio))));
  }
  app.controls.target.copy(tgt);
  app.camera.position.copy(tgt).addScaledVector(dir, dist);
  app.camera.lookAt(tgt);
  app.camera.updateMatrixWorld(true);
}

function addCarrierAndRiderBounds(THREE, pts, carrier, riders, nearFoes, deadBadgeIds) {
  const hw = carrier.halfWidth || 0.95, hl = carrier.halfLength || 1.85;
  const h = carrier.headingRad || 0;
  const fx = Math.sin(h), fz = Math.cos(h), rx = -fz, rz = fx;
  for (const sx of [-1, 1]) {
    for (const sz of [-1, 1]) {
      pts.push(new THREE.Vector3(carrier.x + rx * hw * sx + fx * hl * sz, 0.12, carrier.z + rz * hw * sx + fz * hl * sz));
    }
  }
  pts.push(new THREE.Vector3(carrier.x, (carrier.cabinMaxY || 1.55) + 0.55, carrier.z));
  for (const r of riders) pts.push(new THREE.Vector3(r.x, 1.85, r.z), new THREE.Vector3(r.x, 0.35, r.z));
  for (const z of nearFoes) {
    const topY = (z.phase === 'Dead' || (z.hp !== undefined && z.hp <= 0) || deadBadgeIds?.has(z.id)) ? 2.75 : 1.60;
    pts.push(new THREE.Vector3(z.x, 0.15, z.z), new THREE.Vector3(z.x, topY, z.z));
  }
}

function findCarrierByMatch(frame, matchFn) {
  const list = frame?.carriers || [];
  return list.find(matchFn) || list[0] || null;
}

function snapSingleMountPass(app, THREE, frame, modelSubstr, minDist = 6.2) {
  const carrier = findCarrierByMatch(frame, c => String(c.modelId || c.kind || '').toLowerCase().includes(modelSubstr));
  const fighters = frame?.fighters || [];
  if (!carrier) return;
  const h = carrier.headingRad || 0;
  const fx = Math.sin(h), fz = Math.cos(h), rx = -fz, rz = fx;
  const riders = fighters.filter(f => f.mountId === carrier.id);
  const deadBadgeIds = new Set((frame?.recentEvents || []).filter(e => e.defenderId >= 0 && (e.kind === 'Death' || e.kind === 'Knockdown' || e.kind === 'TraceHit')).map(e => e.defenderId));
  // Keep single-lane passes tightly focused on this lane's targets (ignore zombies in distant parallel lanes!)
  const isJeep = modelSubstr === 'jeep';
  const foes = fighters
    .filter(f => f.faction !== 'Survivor' && f.mountId !== carrier.id)
    .map(f => {
      const dx = f.x - carrier.x, dz = f.z - carrier.z;
      const lat = Math.abs(dx * rx + dz * rz);
      return { f, d: Math.hypot(dx, dz), lat };
    })
    .filter(x => (isJeep ? (x.d < 10.5 && x.lat < 7.8) : (x.d < 7.5 && x.lat < 2.8)) || deadBadgeIds.has(x.f.id))
    .sort((a, b) => a.d - b.d)
    .slice(0, 3)
    .map(x => x.f);
  const pts = [];
  addCarrierAndRiderBounds(THREE, pts, carrier, riders, foes, deadBadgeIds);
  if (isJeep) {
    for (const z of foes) {
      pts.push(new THREE.Vector3(z.x - 0.55, 0.1, z.z - 0.55), new THREE.Vector3(z.x + 0.55, 1.95, z.z + 0.55));
    }
  }
  const isSedan = modelSubstr === 'sedan', isVehicle = isSedan || isJeep;
  const activeRider = riders.find(r => r.leanOutRatio > 0.05 || (r.mountedAttackMode && r.mountedAttackMode !== 'None')) || riders[0];
  // For Sedan couched lance, swing further onto passenger side (+ox) so wooden shaft silhouettes in open dark space clear of front corner!
  const { ox, oz } = isVehicle ? getOutwardSide(carrier, activeRider, rx, rz) : { ox: rx, oz: rz };
  const dir = isSedan
    ? new THREE.Vector3(ox * 0.94 - fx * 0.12, 0.42, oz * 0.94 - fz * 0.12).normalize()
    : new THREE.Vector3(ox * 0.76 + fx * 0.50, isVehicle ? 0.48 : 0.44, oz * 0.76 + fz * 0.50).normalize();
  fitMountedBounds(app, THREE, pts, dir, isJeep ? 0.76 : 0.80, isJeep ? 0.70 : 0.75, minDist);
  app.overlay.setFocusIds(null);
}

export function snapMountedHorseCam(app, THREE, frame) { snapSingleMountPass(app, THREE, frame, 'horse', 5.2); }
export function snapMountedMotoCam(app, THREE, frame) { snapSingleMountPass(app, THREE, frame, 'motorcycle', 5.2); }
export function snapMountedCarCam(app, THREE, frame) { snapSingleMountPass(app, THREE, frame, 'sedan', 6.2); }

export function snapMountedOverviewCam(app, THREE, frame) {
  const carriers = frame?.carriers || [];
  const allFighters = frame?.fighters || [];
  const pts = [];
  for (const c of carriers) {
    const riders = allFighters.filter(f => f.mountId === c.id);
    addCarrierAndRiderBounds(THREE, pts, c, riders, []);
  }
  for (const f of allFighters) {
    if (f.mountId >= 0) continue;
    const nearAny = carriers.some(c => Math.hypot(f.x - c.x, f.z - c.z) < 7.0);
    if (nearAny) pts.push(new THREE.Vector3(f.x, 0.85, f.z));
  }
  if (!pts.length) pts.push(new THREE.Vector3(0, 1.0, 0));
  const h = carriers[0]?.headingRad || 0;
  const fx = Math.sin(h), fz = Math.cos(h), rx = -fz, rz = fx;
  const dir = new THREE.Vector3(rx * 0.74 + fx * 0.44, 0.52, rz * 0.74 + fz * 0.44).normalize();
  fitMountedBounds(app, THREE, pts, dir, 0.86, 0.80, 6.2);
  let allVisible = carriers.length > 0;
  for (const c of carriers) {
    const q = new THREE.Vector3(c.x || 0, 0.8, c.z || 0).project(app.camera);
    if (q.z > 1.0 || Math.abs(q.x) > 0.92 || Math.abs(q.y) > 0.92) allVisible = false;
  }
  if (typeof window !== 'undefined') window.__mountedOverviewInFrame = allVisible;
  app.overlay.setFocusIds(null);
}

function getOutwardSide(carrier, fighter, rx, rz) {
  if (!carrier || !fighter) return { ox: -rx, oz: -rz };
  const dot = (fighter.x - (carrier.x || 0)) * rx + (fighter.z - (carrier.z || 0)) * rz;
  const sgn = Math.abs(dot) > 0.08 ? Math.sign(dot) : -1;
  return { ox: rx * sgn, oz: rz * sgn };
}

export function snapMountedImpactInset(app, THREE, frame) {
  const fighters = frame?.fighters || [];
  const evs = frame?.recentEvents || [];
  const byId = new Map(fighters.map(f => [f.id, f]));
  const focusAttId = typeof window !== 'undefined' ? window.__mountedImpactAttackerId : null;
  const hitEv = (focusAttId != null && evs.find(e => e.attackerId === focusAttId && (e.kind === 'Knockdown' || e.kind === 'TraceHit')))
    || evs.find(e => (e.kind === 'Knockdown' || e.kind === 'TraceHit') && e.attackerId >= 0 && e.defenderId >= 0);
  const att = (hitEv && byId.get(hitEv.attackerId)) || (focusAttId != null && byId.get(focusAttId)) || fighters.find(f => f.lanceCouched) || fighters[0];
  const def = (hitEv && byId.get(hitEv.defenderId)) || fighters.find(f => f.faction !== 'Survivor') || fighters[1];
  if (!att || !def) return;
  const carrier = (frame?.carriers || []).find(c => c.id === att.mountId) || null;
  const h = carrier?.headingRad ?? att.mountHeadingRad ?? 0;
  const fx = Math.sin(h), fz = Math.cos(h), rx = -fz, rz = fx;
  const isCarAtt = att.mountKind === 'CarPassengerRight' || att.mountKind === 'CarPassengerLeft';
  const { ox, oz } = isCarAtt ? getOutwardSide(carrier, att, rx, rz) : { ox: -rx, oz: -rz };
  const topRiderY = att.mountKind === 'Horse' ? 2.12 : 1.58;
  const attRec = app.actors?.get(att.id);
  const handW = attRec?.weaponHandle?.rHand?.getWorldPosition(new THREE.Vector3());
  const pts = [
    new THREE.Vector3(att.x, topRiderY, att.z), new THREE.Vector3(att.x, 0.55, att.z),
    new THREE.Vector3(def.x - 0.42, 0.25, def.z - 0.42), new THREE.Vector3(def.x + 0.42, 1.58, def.z + 0.42),
  ];
  if (handW) pts.push(handW);
  if (att.hasBladeTrace) {
    pts.push(
      new THREE.Vector3(att.bladeBaseX, att.bladeBaseY, att.bladeBaseZ),
      new THREE.Vector3(att.bladeTipX, att.bladeTipY, att.bladeTipZ)
    );
  }
  if (isCarAtt) {
    // Sill-height close-up (y ~ 1.12-1.20m, dir.y=0.03) strictly BELOW sedan roofline, positioned just outside & slightly
    // aft of the open passenger door looking forward-inward along the wooden lance so gripping hand, shaft, open window
    // sill/pillar frame edge & lance tip piercing the struck zombie ahead are ALL clearly visible together!
    const sillX = (carrier?.x ?? att.x) + ox * 0.82 + fx * 0.14, sillZ = (carrier?.z ?? att.z) + oz * 0.82 + fz * 0.14;
    const carPts = [
      new THREE.Vector3(att.x, 1.32, att.z), new THREE.Vector3(sillX, 0.88, sillZ), new THREE.Vector3(sillX, 1.32, sillZ),
      new THREE.Vector3(def.x - 0.36, 0.55, def.z - 0.36), new THREE.Vector3(def.x + 0.36, 1.56, def.z + 0.36),
    ];
    if (handW) carPts.push(handW);
    if (att.hasBladeTrace) carPts.push(new THREE.Vector3(att.bladeBaseX, att.bladeBaseY, att.bladeBaseZ), new THREE.Vector3(att.bladeTipX, att.bladeTipY, att.bladeTipZ));
    if (hitEv && Number.isFinite(hitEv.contactX)) carPts.push(new THREE.Vector3(hitEv.contactX, hitEv.contactY || 1.15, hitEv.contactZ));
    const dir = new THREE.Vector3(ox * 0.78 - fx * 0.62, -0.01, oz * 0.78 - fz * 0.62).normalize();
    fitMountedBounds(app, THREE, carPts, dir, 0.80, 0.74, 2.55, true);
    app.overlay.setFocusIds(new Set([att.id, def.id]), false);
    return;
  }
  const isHorse = att.mountKind === 'Horse';
  const dir = isHorse
    ? new THREE.Vector3(ox * 0.90 + fx * 0.34, 0.22, oz * 0.90 + fz * 0.34).normalize()
    : new THREE.Vector3(ox * 0.80 + fx * 0.42, 0.28, oz * 0.80 + fz * 0.42).normalize();
  fitMountedBounds(app, THREE, pts, dir, 0.78, 0.72, isHorse ? 3.85 : 4.2);
  app.overlay.setFocusIds(new Set([att.id, def.id]), false);
}

export function snapCarWindowCam(app, THREE, frame) {
  // Consistent front-right oblique passenger-side camera across F4, F6, F10:
  // looks from AHEAD & OUTSIDE the passenger side past the open window toward the struck zombie so the
  // leaning passenger's head, outstretched sword arm, gleaming Katana blade & target separate cleanly in projection!
  const carrier = findCarrierByMatch(frame, c => String(c.modelId || c.kind || '').toLowerCase().includes('sedan'));
  const fighters = frame?.fighters || [];
  if (!carrier) { snapSingleMountPass(app, THREE, frame, 'sedan', 6.0); return; }
  const h = carrier.headingRad || 0;
  const fx = Math.sin(h), fz = Math.cos(h), rx = -fz, rz = fx;
  const riders = fighters.filter(f => f.mountId === carrier.id);
  const deadBadgeIds = new Set((frame?.recentEvents || []).filter(e => e.defenderId >= 0 && (e.kind === 'Death' || e.kind === 'Knockdown' || e.kind === 'TraceHit')).map(e => e.defenderId));
  const foes = fighters
    .filter(f => f.faction !== 'Survivor' && f.mountId !== carrier.id)
    .map(f => ({ f, d: Math.hypot(f.x - carrier.x, f.z - carrier.z), lat: Math.abs((f.x - carrier.x) * rx + (f.z - carrier.z) * rz) }))
    .filter(x => x.d < 7.5 && x.lat < 3.0)
    .sort((a, b) => a.d - b.d).slice(0, 3).map(x => x.f);
  const activeRider = riders.find(r => r.leanOutRatio > 0.05 || (r.mountedAttackMode && r.mountedAttackMode !== 'None')) || riders[0];
  const { ox, oz } = getOutwardSide(carrier, activeRider, rx, rz);
  const pts = [];
  addCarrierAndRiderBounds(THREE, pts, carrier, riders, foes, deadBadgeIds);
  if (activeRider?.hasBladeTrace) {
    pts.push(new THREE.Vector3(activeRider.bladeTipX, activeRider.bladeTipY, activeRider.bladeTipZ));
  }
  const dir = new THREE.Vector3(ox * 0.56 + fx * 0.76, 0.34, oz * 0.56 + fz * 0.76).normalize();
  fitMountedBounds(app, THREE, pts, dir, 0.80, 0.75, 5.8);
  app.overlay.setFocusIds(null);
}

export function snapCarWindowInset(app, THREE, frame) {
  const fighters = frame?.fighters || [];
  const carrier = findCarrierByMatch(frame, c => String(c.modelId || '').toLowerCase().includes('sedan'));
  const pass = fighters.find(f => f.mountId === carrier?.id && (f.leanOutRatio > 0.05 || (f.mountedAttackMode && f.mountedAttackMode !== 'None')))
    || fighters.find(f => f.faction === 'Survivor' && f.weapon !== 'Unarmed') || fighters[0];
  if (!pass) return;
  const evs = frame?.recentEvents || [];
  const hitEv = evs.find(e => e.attackerId === pass.id && (e.kind === 'TraceHit' || e.kind === 'Knockdown'));
  const foe = (hitEv && fighters.find(f => f.id === hitEv.defenderId))
    || fighters.filter(f => f.faction !== 'Survivor').sort((a, b) => Math.hypot(a.x - pass.x, a.z - pass.z) - Math.hypot(b.x - pass.x, b.z - pass.z))[0];
  const h = carrier?.headingRad || pass.mountHeadingRad || 0;
  const fx = Math.sin(h), fz = Math.cos(h), rx = -fz, rz = fx;
  const { ox, oz } = getOutwardSide(carrier, pass, rx, rz);
  // Position camera OUTSIDE the right passenger window looking cleanly ALONG the open door sill from the side
  // OPPOSITE the target zombie (aft-right when target is ahead-right at F6!) so zombie NEVER blocks passenger's
  // shoulder, outstretched arm, hilt, or open sill!
  const rec = app.actors?.get(pass.id);
  const handW = rec?.weaponHandle?.rHand?.getWorldPosition(new THREE.Vector3());
  const pts = [
    new THREE.Vector3(pass.x, 1.34, pass.z), new THREE.Vector3(pass.x, 0.78, pass.z),
    new THREE.Vector3(pass.x + ox * 0.65, 1.12, pass.z + oz * 0.65),
  ];
  if (handW) pts.push(handW);
  if (pass.hasBladeTrace) {
    pts.push(
      new THREE.Vector3(pass.bladeBaseX, pass.bladeBaseY, pass.bladeBaseZ),
      new THREE.Vector3(pass.bladeTipX, pass.bladeTipY, pass.bladeTipZ)
    );
  }
  if (foe && Math.hypot(foe.x - pass.x, foe.z - pass.z) < 4.5) {
    pts.push(new THREE.Vector3(foe.x, 1.48, foe.z), new THREE.Vector3(foe.x, 0.48, foe.z));
  }
  const foeAhead = foe ? ((foe.x - pass.x) * fx + (foe.z - pass.z) * fz) : 1.0;
  const fSign = foeAhead >= -0.15 ? -1 : 1;
  // Window-sill height (dir.y=0.14 -> camera ~1.28m) OUTSIDE the open right passenger window looking horizontally
  // ALONG the door sill so roofline never shadows the shoulder, elbow, gripping hand on hilt, Katana blade & target!
  const dir = new THREE.Vector3(ox * 0.72 + fx * fSign * 0.68, 0.14, oz * 0.72 + fz * fSign * 0.68).normalize();
  fitMountedBounds(app, THREE, pts, dir, 0.76, 0.70, 2.55);
  app.overlay.setFocusIds(new Set([pass.id, ...(foe ? [foe.id] : [])]), false);
}

function hideBystandersNearWindow(app, THREE, fighters, pass, carrier, hideAllOutside = false, keepIds = null) {
  if (!app.actors) return;
  if (!app._insetHiddenObjs) app._insetHiddenObjs = [];
  const camP = app.camera.position, tgtP = app.controls.target;
  const ray = tgtP.clone().sub(camP), rLen = Math.max(0.1, ray.length()), rDir = ray.clone().divideScalar(rLen);
  for (const o of fighters) {
    if (o.id === pass.id || o.mountId === carrier?.id || keepIds?.has(o.id)) continue;
    let shouldHide = hideAllOutside;
    if (!shouldHide) {
      const toO = new THREE.Vector3(o.x - camP.x, 0.95 - camP.y, o.z - camP.z);
      const along = toO.dot(rDir), perp = toO.clone().addScaledVector(rDir, -along).length();
      shouldHide = (along > -0.4 && along < rLen + 0.6 && perp < 1.35) || Math.hypot(o.x - pass.x, o.z - pass.z) < 2.2;
    }
    if (!shouldHide) continue;
    const oRec = app.actors.get(o.id);
    for (const obj of [oRec?.root, oRec?.weaponHandle?.worldHolder, oRec?.weaponHandle?.offWorldHolder]) {
      if (obj?.visible) { obj.visible = false; app._insetHiddenObjs.push(obj); }
    }
  }
}

export function snapCarWindowSweepInset(app, THREE, frame) {
  const fighters = frame?.fighters || [];
  const carrier = findCarrierByMatch(frame, c => String(c.modelId || '').toLowerCase().includes('sedan'));
  const pass = fighters.find(f => f.mountId === carrier?.id && (f.leanOutRatio > 0.05 || (f.mountedAttackMode && f.mountedAttackMode !== 'None')))
    || fighters.find(f => f.faction === 'Survivor' && f.weapon !== 'Unarmed') || fighters[0];
  if (!pass) return;
  const h = carrier?.headingRad || pass.mountHeadingRad || 0;
  const fx = Math.sin(h), fz = Math.cos(h), rx = -fz, rz = fx;
  const { ox, oz } = getOutwardSide(carrier, pass, rx, rz);
  const rec = app.actors?.get(pass.id);
  const handW = rec?.weaponHandle?.rHand?.getWorldPosition(new THREE.Vector3());
  const seg = rec?.weaponHandle ? app.weapons?.sampleLiveWorldSegment?.(rec.weaponHandle, pass.activeClip) : null;
  const sillX = (carrier?.x ?? pass.x) + ox * 0.82 + fx * 0.14, sillZ = (carrier?.z ?? pass.z) + oz * 0.82 + fz * 0.14;
  // Pull slightly back & outside the passenger door (matching LeanOut Return clarity) so the passenger's seated torso,
  // head, leaning shoulder, open window sill/pillar, extended sword arm & full swept katana blade are ALL cleanly framed!
  const pts = [
    new THREE.Vector3(pass.x, 1.48, pass.z),
    new THREE.Vector3(pass.x, 0.96, pass.z),
    new THREE.Vector3(sillX, 1.36, sillZ),
    new THREE.Vector3(sillX, 0.94, sillZ),
    new THREE.Vector3(sillX + ox * 0.42, 1.14, sillZ + oz * 0.42),
  ];
  if (handW) pts.push(handW);
  if (seg?.tip) pts.push(seg.base, seg.tip);
  else if (pass.hasBladeTrace) {
    pts.push(
      new THREE.Vector3(pass.bladeBaseX, pass.bladeBaseY, pass.bladeBaseZ),
      new THREE.Vector3(pass.bladeTipX, pass.bladeTipY, pass.bladeTipZ)
    );
  }
  const dir = new THREE.Vector3(ox * 0.56 + fx * 0.78, 0.28, oz * 0.56 + fz * 0.78).normalize();
  fitMountedBounds(app, THREE, pts, dir, 0.80, 0.74, 1.95, true);
  app.controls.update();
  hideBystandersNearWindow(app, THREE, fighters, pass, carrier, true);
  app.overlay.setFocusIds(new Set([pass.id]), true);
}

export function snapCarWindowReturnInset(app, THREE, frame) {
  const fighters = frame?.fighters || [];
  const carrier = findCarrierByMatch(frame, c => String(c.modelId || '').toLowerCase().includes('sedan'));
  const pass = fighters.find(f => f.mountId === carrier?.id && (f.leanOutRatio > 0.05 || (f.mountedAttackMode && f.mountedAttackMode !== 'None')))
    || fighters.find(f => f.faction === 'Survivor' && f.weapon !== 'Unarmed') || fighters[0];
  if (!pass) return;
  const h = carrier?.headingRad || pass.mountHeadingRad || 0;
  const fx = Math.sin(h), fz = Math.cos(h), rx = -fz, rz = fx;
  const { ox, oz } = getOutwardSide(carrier, pass, rx, rz);
  const rec = app.actors?.get(pass.id);
  const handW = rec?.weaponHandle?.rHand?.getWorldPosition(new THREE.Vector3());
  const seg = rec?.weaponHandle ? app.weapons?.sampleLiveWorldSegment?.(rec.weaponHandle, pass.activeClip) : null;
  // Tight 1.65m close-up strictly OUTSIDE the active passenger's open window sill (aft-outside angle so A-pillar
  // never hides the leaning shoulder, outstretched sleeve/hand, bright sill & gleaming retracting Katana blade!)
  const sillX = (carrier?.x ?? pass.x) + ox * 0.82 + fx * 0.14, sillZ = (carrier?.z ?? pass.z) + oz * 0.82 + fz * 0.14;
  const pts = [
    new THREE.Vector3(sillX, 1.34, sillZ),
    new THREE.Vector3(sillX, 0.96, sillZ),
    new THREE.Vector3(sillX + ox * 0.28, 1.16, sillZ + oz * 0.28),
  ];
  if (handW) pts.push(handW);
  if (seg?.tip) pts.push(seg.base, seg.base.clone().lerp(seg.tip, 0.82));
  const dir = new THREE.Vector3(ox * 0.80 + fx * 0.46, 0.38, oz * 0.80 + fz * 0.46).normalize();
  fitMountedBounds(app, THREE, pts, dir, 0.84, 0.78, 1.65, true);
  app.controls.update();
  hideBystandersNearWindow(app, THREE, fighters, pass, carrier, false);
  app.overlay.setFocusIds(new Set([pass.id]), true);
}

export function snapDrivebyJeepCam(app, THREE, frame) {
  snapSingleMountPass(app, THREE, frame, 'jeep', 6.6);
}

export function snapDrivebyAimInset(app, THREE, frame) {
  const fighters = frame?.fighters || [];
  const evs = frame?.recentEvents || [];
  const carrier = findCarrierByMatch(frame, c => String(c.modelId || '').toLowerCase().includes('jeep'));
  const hitEvs = evs.filter(e => e.kind === 'ProjectileHit');
  const shotAttId = (hitEvs[0] || evs.find(e => e.kind === 'ProjectileFired' && e.attackerId >= 0))?.attackerId;
  const passengers = fighters.filter(f => f.mountId === carrier?.id && (f.leanOutRatio > 0.05 || f.weapon === 'Bow' || f.weapon === 'AssaultRifle'));
  const activePass = (shotAttId != null && passengers.find(p => p.id === shotAttId)) || passengers[0];
  const src = passengers.length ? passengers : fighters.filter(f => f.faction === 'Survivor');
  if (!src.length) return;
  const h = carrier?.headingRad || 0;
  const fx = Math.sin(h), fz = Math.cos(h), rx = -fz, rz = fx;
  const { ox, oz } = getOutwardSide(carrier, activePass || src[0], rx, rz);
  // Tight elevated close-up across the open Jeep cabin seats framing BOTH seated passengers (front Bow vs rear AR),
  // their distinct rendered weapon origins AND the first ~1.75m of each colored trajectory cleanly above the roll cage!
  const pts = [];
  const hitTargetIds = new Set(hitEvs.filter(e => e.defenderId >= 0).map(e => e.defenderId));
  const focusIds = new Set([...src.map(p => p.id), ...hitTargetIds]);
  const hitByAtt = new Map();
  for (const ev of hitEvs) if (ev.attackerId >= 0 && Number.isFinite(ev.contactX)) hitByAtt.set(ev.attackerId, new THREE.Vector3(ev.contactX, ev.contactY || 1.1, ev.contactZ));
  for (const tid of hitTargetIds) {
    const tf = fighters.find(f => f.id === tid);
    if (tf) pts.push(new THREE.Vector3(tf.x, 0.25, tf.z), new THREE.Vector3(tf.x, 1.65, tf.z));
  }
  const originSegs = [];
  for (const p of src) {
    const rec = app.actors?.get(p.id);
    const wh = rec?.weaponHandle?.worldHolder;
    const seg = rec?.weaponHandle ? app.weapons?.sampleLiveWorldSegment?.(rec.weaponHandle, p.activeClip) : null;
    const orig = (p.weapon === 'Bow' ? seg?.base : seg?.tip) || new THREE.Vector3(p.x + ox * 0.45, 1.38, p.z + oz * 0.45);
    const hitPt = hitByAtt.get(p.id);
    const tgtPt = hitPt || orig.clone().add(new THREE.Vector3(ox * 2.2, -0.25, oz * 2.2));
    const tDir = tgtPt.clone().sub(orig).normalize();
    const oCol = p.weapon === 'Bow' ? 0x38bdf8 : 0xfef08a;
    originSegs.push(
      { a: orig.clone().add(new THREE.Vector3(0, -0.055, 0)), b: orig.clone().add(new THREE.Vector3(0, 0.055, 0)), color: oCol, radius: 0.018, opacity: 0.98 },
      { a: orig.clone().add(new THREE.Vector3(-0.055, 0, 0)), b: orig.clone().add(new THREE.Vector3(0.055, 0, 0)), color: oCol, radius: 0.018, opacity: 0.98 },
    );
    // Include full passenger heads/upper bodies, full Bow upper+lower limb tips & arrow, full AR barrel, AND struck targets!
    pts.push(
      new THREE.Vector3(p.x - 0.34, 1.88, p.z - 0.34),
      new THREE.Vector3(p.x + 0.34, 1.88, p.z + 0.34),
      new THREE.Vector3(p.x, 0.88, p.z),
      orig.clone(),
      hitPt ? hitPt.clone() : orig.clone().addScaledVector(tDir, 1.85),
    );
    if (seg?.base) pts.push(seg.base.clone());
    if (seg?.tip) pts.push(seg.tip.clone());
    if (p.weapon === 'Bow') {
      if (wh) {
        wh.updateMatrixWorld(true);
        pts.push(wh.localToWorld(new THREE.Vector3(0, 0.68, -0.24)), wh.localToWorld(new THREE.Vector3(0, -0.66, -0.24)));
      } else {
        pts.push(new THREE.Vector3(orig.x, orig.y + 0.70, orig.z), new THREE.Vector3(orig.x, orig.y - 0.66, orig.z));
      }
      const rH = rec?.weaponHandle?.rHand?.getWorldPosition(new THREE.Vector3());
      if (rH) pts.push(rH);
    }
  }
  // Passenger-side broadside (~58° lateral perpendicular to front-to-rear seating!) separating front Bow vs rear AR passengers left-to-right!
  const dir = new THREE.Vector3(ox * 0.86 - fx * 0.22, 0.46, oz * 0.86 - fz * 0.22).normalize();
  fitMountedBounds(app, THREE, pts, dir, 0.78, 0.70, 2.85, true);
  app.controls.update();
  hideBystandersNearWindow(app, THREE, fighters, activePass || src[0], carrier, true, focusIds);
  app.overlay.setInsetCue?.({ segs: originSegs });
  app.overlay.setFocusIds(focusIds, false);
}
