/* combat-elevation-cameras.js - Dynamic overview & close-up PiP inset camera solvers for
   Phase 3 Prone Marksman Firing & +5.5m Elevated Rooftop Downward Defense (Sheet 11). */

function fitElevBounds(app, THREE, pts, dir, maxNdcLimit, padTargetNdc, minDist) {
  let minX = 1e9, maxX = -1e9, minZ = 1e9, maxZ = -1e9, sumY = 0;
  for (const p of pts) {
    if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x;
    if (p.z < minZ) minZ = p.z; if (p.z > maxZ) maxZ = p.z;
    sumY += p.y;
  }
  const tgt = new THREE.Vector3(0.5 * (minX + maxX), sumY / Math.max(1, pts.length), 0.5 * (minZ + maxZ));
  const camFwd = dir.clone().negate().normalize();
  let dist = Math.min(44, Math.max(1.0, minDist));
  for (let it = 0; it < 7; it++) {
    app.controls.target.copy(tgt);
    app.camera.position.copy(tgt).addScaledVector(dir, dist);
    app.camera.lookAt(tgt);
    app.camera.updateMatrixWorld(true);
    let maxNdc = 0, behind = false;
    for (const p of pts) {
      // Exact linear view-space depth test (NEVER compare perspective q.z >= 0.995, which misfires on distant in-front points!)
      if (p.clone().sub(app.camera.position).dot(camFwd) <= 0.25) { behind = true; break; }
      const q = p.clone().project(app.camera);
      maxNdc = Math.max(maxNdc, Math.abs(q.x), Math.abs(q.y));
    }
    if (behind) { dist = Math.min(44, dist * 1.45); continue; }
    if (maxNdc <= maxNdcLimit) break;
    dist = Math.min(44, dist * Math.min(2.0, maxNdc / padTargetNdc));
  }
  app.controls.target.copy(tgt);
  app.camera.position.copy(tgt).addScaledVector(dir, dist);
}

export function snapProneOverviewCam(app, THREE, frame) {
  const all = frame?.fighters || [];
  const alive = all.filter(f => f.phase !== 'Dead');
  const marksmen = alive.filter(f => f.faction === 'Survivor');
  const marksman = marksmen[0] || alive[0] || all[0];
  if (!marksman) return;
  const hitDefIds = new Set((frame?.recentEvents || [])
    .filter(e => e.kind === 'ProjectileHit' || e.kind === 'TraceHit' || e.kind === 'Death')
    .map(e => e.defenderId));
  let foes = all
    .filter(f => f.faction !== 'Survivor' && (f.phase !== 'Dead' || hitDefIds.has(f.id)))
    .sort((a, b) => Math.hypot(a.x - marksman.x, a.z - marksman.z) - Math.hypot(b.x - marksman.x, b.z - marksman.z))
    .slice(0, 4);
  if (!foes.length) {
    foes = all
      .filter(f => f.faction !== 'Survivor')
      .sort((a, b) => Math.hypot(a.x - marksman.x, a.z - marksman.z) - Math.hypot(b.x - marksman.x, b.z - marksman.z))
      .slice(0, 2);
  }
  const rad = (marksman.yawDeg || 0) * Math.PI / 180;
  const fx = Math.sin(rad), fz = Math.cos(rad), rx = -fz, rz = fx;
  const pts = [];
  for (const m of (marksmen.length ? marksmen : [marksman])) {
    pts.push(
      new THREE.Vector3(m.x - fx * 0.8, 0.05, m.z - fz * 0.8),
      new THREE.Vector3(m.x + fx * 1.1, m.stance === 'Prone' ? 0.58 : 1.70, m.z + fz * 1.1)
    );
  }
  const activeFoes = foes.filter(e => e.phase !== 'Dead' || hitDefIds.has(e.id)).slice(0, 2);
  const distantHit = activeFoes.find(e => hitDefIds.has(e.id) && Math.hypot(e.x - marksman.x, e.z - marksman.z) > 8.2);
  if (distantHit) {
    // True 3/4 oblique over-the-shoulder camera directly behind & slightly above ALL THREE prone marksmen
    // looking diagonally down the shot line: ALL 3 prone bodies (+0.55m boot/side margin) + FULL trail + impact!
    const hitEv = (frame?.recentEvents || []).find(e => (e.kind === 'ProjectileHit' || e.kind === 'TraceHit') && e.defenderId === distantHit.id);
    const shooter = (hitEv && all.find(f => f.id === hitEv.attackerId)) || marksman;
    const sdx = distantHit.x - shooter.x, sdz = distantHit.z - shooter.z;
    const slen = Math.max(0.1, Math.hypot(sdx, sdz));
    const sx = sdx / slen, sz = sdz / slen, srx = -sz, srz = sx;
    const squad = marksmen.length ? marksmen : [shooter];
    const checkPts = [
      new THREE.Vector3(distantHit.x, 0.12, distantHit.z),
      new THREE.Vector3(distantHit.x, 1.65, distantHit.z),
    ];
    let avgMx = 0, avgMz = 0;
    for (const m of squad) {
      avgMx += m.x; avgMz += m.z;
      checkPts.push(
        new THREE.Vector3(m.x - sx * 1.15 - srx * 0.55, 0.05, m.z - sz * 1.15 - srz * 0.55),
        new THREE.Vector3(m.x - sx * 1.15 + srx * 0.55, 0.05, m.z - sz * 1.15 + srz * 0.55),
        new THREE.Vector3(m.x + sx * 1.15, 0.65, m.z + sz * 1.15)
      );
    }
    avgMx /= squad.length; avgMz /= squad.length;
    const tgt = new THREE.Vector3(avgMx * 0.64 + distantHit.x * 0.36, 0.72, avgMz * 0.64 + distantHit.z * 0.36);
    let back = 4.6, side = 1.6, elev = 2.15;
    for (let it = 0; it < 8; it++) {
      app.controls.target.copy(tgt);
      app.camera.position.set(avgMx - sx * back + srx * side, elev, avgMz - sz * back + srz * side);
      app.camera.lookAt(tgt);
      app.camera.updateMatrixWorld(true);
      let maxNdc = 0;
      const fwd = tgt.clone().sub(app.camera.position).normalize();
      for (const p of checkPts) {
        const inFront = p.clone().sub(app.camera.position).dot(fwd) > 0.25;
        const q = p.clone().project(app.camera);
        maxNdc = Math.max(maxNdc, !inFront ? 2.0 : Math.max(Math.abs(q.x), Math.abs(q.y)));
      }
      if (maxNdc <= 0.84) break;
      const sc = Math.min(1.32, Math.max(1.10, maxNdc / 0.78));
      back *= sc; side *= Math.min(1.12, sc); elev = Math.min(3.8, elev * Math.min(1.14, sc));
    }
    app.overlay.setFocusIds(null);
    return;
  }
  for (const e of activeFoes) {
    const d = Math.hypot(e.x - marksman.x, e.z - marksman.z);
    if (d <= 8.2) {
      pts.push(new THREE.Vector3(e.x, 0.1, e.z), new THREE.Vector3(e.x, e.phase === 'Dead' ? 0.95 : 1.65, e.z));
    }
  }
  // Elevated side-oblique (+1.9m higher, ~31° elev) looking gently down across all 3 prone shooters so
  // all 3 firing lanes fan out distinctly while keeping prone silhouettes large & clear!
  const dir = new THREE.Vector3(rx * 0.82 - fx * 0.24, 0.52, rz * 0.82 - fz * 0.24).normalize();
  fitElevBounds(app, THREE, pts, dir, 0.82, 0.76, 5.4);
  app.overlay.setFocusIds(null);
}

export function snapProneTargetInset(app, THREE, frame) {
  const all = frame?.fighters || [];
  const evs = frame?.recentEvents || [];
  const hitEv = evs.find(e => (e.kind === 'ProjectileHit' || e.kind === 'TraceHit') && e.defenderId >= 0);
  const def = (hitEv && all.find(f => f.id === hitEv.defenderId))
    || all.find(f => f.faction !== 'Survivor' && f.phase !== 'Dead')
    || all.find(f => f.faction !== 'Survivor');
  const marksman = all.find(f => f.faction === 'Survivor') || all[0];
  if (!def) return;
  const dx = marksman ? (marksman.x - def.x) : -1, dz = marksman ? (marksman.z - def.z) : 0;
  const len = Math.max(0.1, Math.hypot(dx, dz));
  const fx = dx / len, fz = dz / len, rx = -fz, rz = fx;
  const pts = [
    new THREE.Vector3(def.x - 0.36, 0.08, def.z - 0.36),
    new THREE.Vector3(def.x + 0.36, 2.30, def.z + 0.36), // +0.52m clean headroom below top "Prone Impact" caption bar!
    new THREE.Vector3(def.x + fx * 0.72, 1.02, def.z + fz * 0.72),
  ];
  const dir = new THREE.Vector3(rx * 0.76 + fx * 0.50, 0.24, rz * 0.76 + fz * 0.50).normalize();
  fitElevBounds(app, THREE, pts, dir, 0.74, 0.68, 3.05);
  app.controls.target.y += 0.16;
  app.camera.position.y += 0.16;
  app.camera.lookAt(app.controls.target);
  app.camera.updateMatrixWorld(true);
  app.overlay.setFocusIds(new Set([def.id]), true);
}

export function snapProneMuzzleInset(app, THREE, frame) {
  const fighters = frame?.fighters || [];
  const evs = frame?.recentEvents || [];
  const prones = fighters.filter(f => f.stance === 'Prone');
  // Prioritize ProjectileHit FIRST (active visible yellow tracer beam!) before ProjectileFired so F2 frames the MIDDLE firing shooter!
  const shotEv = evs.find(e => e.kind === 'ProjectileHit' && e.attackerId >= 0)
    || evs.find(e => e.kind === 'ProjectileFired' && e.attackerId >= 0);
  const marksman = (shotEv && fighters.find(f => f.id === shotEv.attackerId))
    || prones[0] || fighters.find(f => f.faction === 'Survivor') || fighters[0];
  if (!marksman) return;
  const rad = (marksman.yawDeg || 0) * Math.PI / 180;
  const fx = Math.sin(rad), fz = Math.cos(rad), rx = -fz, rz = fx;
  const y0 = Number.isFinite(marksman.elevationY) ? marksman.elevationY : (marksman.y || 0);
  const clrM = Number(marksman.muzzleClearanceM) || 0.28;
  const rec = app.actors?.get(marksman.id);
  const liveSeg = rec?.weaponHandle ? app.weapons?.sampleLiveWorldSegment(rec.weaponHandle, marksman.activeClip) : null;
  const mBase = liveSeg?.base ? liveSeg.base.clone() : new THREE.Vector3(marksman.x + fx * 0.45, y0 + clrM, marksman.z + fz * 0.45);
  const mTip = liveSeg?.tip ? liveSeg.tip.clone() : new THREE.Vector3(marksman.x + fx * 1.35, y0 + clrM, marksman.z + fz * 1.35);
  // Hide all neighboring prone shooters & bystanders strictly inside this inset pass (auto-restored next frame!)
  if (app.actors) {
    if (!app._insetHiddenObjs) app._insetHiddenObjs = [];
    for (const o of fighters) {
      if (o.id === marksman.id) continue;
      const oRec = app.actors.get(o.id);
      for (const obj of [oRec?.root, oRec?.weaponHandle?.worldHolder, oRec?.weaponHandle?.offWorldHolder]) {
        if (obj?.visible) { obj.visible = false; app._insetHiddenObjs.push(obj); }
      }
    }
  }
  // Crisp low side-profile (~10° elev, broadside to barrel) framing hands, brushed-steel AR receiver + barrel + muzzle crown,
  // 0.0mm tracer overlap micro-cross & vertical 0.28m cyan clearance tick against the dark grid floor!
  const pts = [
    new THREE.Vector3(marksman.x + fx * 0.22, y0 + 0.05, marksman.z + fz * 0.22),
    new THREE.Vector3(marksman.x + fx * 0.42, y0 + 0.46, marksman.z + fz * 0.42),
    mBase,
    new THREE.Vector3(mTip.x, y0 + 0.01, mTip.z),
    new THREE.Vector3(mTip.x, mTip.y + 0.08, mTip.z),
    new THREE.Vector3(mTip.x + fx * 0.48, y0 + clrM, mTip.z + fz * 0.48),
  ];
  const dir = new THREE.Vector3(rx * 0.96 + fx * 0.16, 0.17, rz * 0.96 + fz * 0.16).normalize();
  fitElevBounds(app, THREE, pts, dir, 0.78, 0.72, 1.48);
  app.overlay.setFocusIds(new Set([marksman.id]), true);
}

export function snapRooftopOverviewCam(app, THREE, frame) {
  const all = frame?.fighters || [];
  const fighters = all.filter(f => f.phase !== 'Dead');
  const plats = frame?.platforms || [];
  const p0 = plats[0];
  const roofDef = fighters.filter(f => f.faction === 'Survivor' || (f.elevationY || f.y || 0) > 1.5);
  const streetFoes = fighters
    .filter(f => f.faction !== 'Survivor' && (f.elevationY || f.y || 0) <= 1.5)
    .slice(0, 8);
  const pts = [];
  for (const d of roofDef) {
    const ey = Number.isFinite(d.elevationY) ? d.elevationY : (d.y || 5.5);
    pts.push(new THREE.Vector3(d.x, ey, d.z), new THREE.Vector3(d.x, ey + 1.75, d.z));
  }
  for (const z of streetFoes) {
    pts.push(new THREE.Vector3(z.x, 0.1, z.z), new THREE.Vector3(z.x, 1.55, z.z));
  }
  if (p0) {
    const cx = 0.5 * ((p0.minX ?? -3) + (p0.maxX ?? 3));
    const pz = Number.isFinite(p0.parapetEdgeZ) ? p0.parapetEdgeZ : (p0.maxZ ?? 2);
    pts.push(new THREE.Vector3(cx, (p0.topY || 5.5) + (p0.parapetHeightM || 0.85), pz));
    if (p0.hasRamp && Number.isFinite(p0.rampBottomZ)) {
      const rcx = 0.5 * ((p0.rampMinX ?? -1.5) + (p0.rampMaxX ?? 1.5));
      pts.push(new THREE.Vector3(rcx, 0.12, p0.rampBottomZ));
    }
  }
  // On F48 RoofBlast (or any GrenadeBlast tick), enclose the ENTIRE blast outer radius perimeter + detonation crosshair
  // cleanly inside the main frame with bottom margin so ZERO orange/dashed blast ring clips off the bottom edge!
  const evs = frame?.recentEvents || [];
  const blastEv = evs.find(e => e.kind === 'GrenadeBlast');
  if (blastEv) {
    const bx = Number.isFinite(blastEv.contactX) ? blastEv.contactX : 0;
    const bz = Number.isFinite(blastEv.contactZ) ? blastEv.contactZ : 0;
    let maxDist = 0;
    for (const f of all) {
      if (f.phase === 'Down' || f.phase === 'Dead') {
        const d = Math.hypot(f.x - bx, f.z - bz);
        if (d < 5.5) maxDist = Math.max(maxDist, d);
      }
    }
    const rad = Math.min(6.5, Math.max(blastEv.radius || 3.5, maxDist + 0.38) + 0.45);
    for (let k = 0; k < 8; k++) {
      const a = (k / 8) * Math.PI * 2;
      pts.push(new THREE.Vector3(bx + Math.cos(a) * rad, 0.06, bz + Math.sin(a) * rad));
    }
  }
  if (!pts.length) pts.push(new THREE.Vector3(0, 2.8, 0));
  const dir = new THREE.Vector3(0.76, blastEv ? 0.56 : 0.44, 0.56).normalize();
  fitElevBounds(app, THREE, pts, dir, blastEv ? 0.86 : 0.80, blastEv ? 0.80 : 0.74, blastEv ? 14.5 : 12.5);
  app.overlay.setFocusIds(null);
}

export function snapRooftopParapetInset(app, THREE, frame) {
  const fighters = (frame?.fighters || []).filter(f => f.phase !== 'Dead');
  const plats = frame?.platforms || [];
  const p0 = plats[0];
  const roofDef = fighters
    .filter(f => f.faction === 'Survivor' || (f.elevationY || f.y || 0) > 1.5)
    .sort((a, b) => (a.aimPitchRad || 0) - (b.aimPitchRad || 0)); // steepest negative downward pitch first!
  const focusList = roofDef.slice(0, 1);
  if (!focusList.length) return;
  const d = focusList[0];
  const pts = [];
  const topY = p0?.topY || d.elevationY || 5.5;
  const pH = p0?.parapetHeightM || 0.85;
  const pZ = Number.isFinite(p0?.parapetEdgeZ) ? p0.parapetEdgeZ : (d.z + 0.55);
  const ey = Number.isFinite(d.elevationY) ? d.elevationY : topY;
  const rad = (d.yawDeg || 0) * Math.PI / 180;
  const fx = Math.sin(rad), fz = Math.cos(rad), rx = -fz, rz = fx;
  const pitch = Number(d.aimPitchRad) || -1.08;
  const rec = app.actors?.get(d.id);
  const liveSeg = rec?.weaponHandle ? app.weapons?.sampleLiveWorldSegment(rec.weaponHandle, d.activeClip) : null;
  const muzzle = (d.weapon === 'Bow' ? liveSeg?.base : liveSeg?.tip)
    || new THREE.Vector3(d.x + fx * 0.55, ey + 1.28, d.z + fz * 0.55);
  const aimDir = new THREE.Vector3(fx * Math.cos(pitch), Math.sin(pitch), fz * Math.cos(pitch)).normalize();
  // Low side profile across the parapet wall (~8° elev, perpendicular to the -62° downward aim) so the barrel & muzzle
  // silhouette cleanly ABOVE & OUTSIDE the white parapet edge against the dark backdrop, with crisp muzzle & clearance ticks!
  const lipY = topY + pH;
  pts.push(
    new THREE.Vector3(d.x, ey + 0.35, d.z),
    new THREE.Vector3(d.x, ey + 1.72, d.z),
    new THREE.Vector3(d.x, lipY, pZ),
    new THREE.Vector3(d.x, lipY - 0.30, pZ),
    muzzle.clone(),
    muzzle.clone().addScaledVector(aimDir, 1.45)
  );
  const dir = new THREE.Vector3(rx * 0.96 - fx * 0.22, 0.14, rz * 0.96 - fz * 0.22).normalize();
  fitElevBounds(app, THREE, pts, dir, 0.78, 0.72, 2.85);
  const lipPt = new THREE.Vector3(muzzle.x, lipY, pZ);
  const clrTop = new THREE.Vector3(muzzle.x, Math.max(lipY + 0.08, muzzle.y), pZ);
  app.overlay.setInsetCue?.({ segs: [
    { a: muzzle.clone().add(new THREE.Vector3(0, -0.05, 0)), b: muzzle.clone().add(new THREE.Vector3(0, 0.05, 0)), color: 0xfef08a, radius: 0.015, opacity: 0.98 },
    { a: muzzle.clone().addScaledVector(aimDir, -0.05), b: muzzle.clone().addScaledVector(aimDir, 0.05), color: 0xfef08a, radius: 0.015, opacity: 0.98 },
    { a: lipPt, b: clrTop, color: 0x38bdf8, radius: 0.012, opacity: 0.95 },
    { a: muzzle.clone(), b: muzzle.clone().addScaledVector(aimDir, 1.35), color: 0xfef08a, radius: 0.009, opacity: 0.82 },
  ] });
  app.overlay.setFocusIds(new Set([d.id]), false);
}

export function snapRooftopMuzzleInset(app, THREE, frame) {
  const fighters = (frame?.fighters || []).filter(f => f.phase !== 'Dead');
  const evs = frame?.recentEvents || [];
  const p0 = (frame?.platforms || [])[0];
  const roofDef = fighters.filter(f => f.faction === 'Survivor' || (f.elevationY || f.y || 0) > 1.5);
  const shotEv = evs.find(e => (e.kind === 'ProjectileHit' || e.kind === 'ProjectileFired') && e.attackerId >= 0);
  const shooter = (shotEv && roofDef.find(d => d.id === shotEv.attackerId))
    || roofDef.slice().sort((a, b) => (a.aimPitchRad || 0) - (b.aimPitchRad || 0))[0];
  if (!shooter) return;
  const topY = p0?.topY || shooter.elevationY || 5.5;
  const pH = p0?.parapetHeightM || 0.85;
  const pZ = Number.isFinite(p0?.parapetEdgeZ) ? p0.parapetEdgeZ : (shooter.z + 0.55);
  const ey = Number.isFinite(shooter.elevationY) ? shooter.elevationY : topY;
  const rad = (shooter.yawDeg || 0) * Math.PI / 180;
  const fx = Math.sin(rad), fz = Math.cos(rad), rx = -fz, rz = fx;
  const pitch = Number(shooter.aimPitchRad) || -0.98;
  const rec = app.actors?.get(shooter.id);
  const liveSeg = rec?.weaponHandle ? app.weapons?.sampleLiveWorldSegment(rec.weaponHandle, shooter.activeClip) : null;
  const muzzle = (shooter.weapon === 'Bow' ? liveSeg?.base : liveSeg?.tip)
    || new THREE.Vector3(shooter.x + fx * 0.55, ey + 1.28, shooter.z + fz * 0.55);
  const aimDir = new THREE.Vector3(fx * Math.cos(pitch), Math.sin(pitch), fz * Math.cos(pitch)).normalize();
  // Parapet-height side profile (~8.6° elev) alongside the active shooter's barrel (matching F10 Parapet Pitch -62°!),
  // isolating ONLY the active shooter's downward trace with crisp amber muzzle & cyan clearance markers above the lip!
  const lipY = topY + pH;
  const pts = [
    new THREE.Vector3(shooter.x, ey + 0.72, shooter.z),
    new THREE.Vector3(shooter.x, ey + 1.72, shooter.z),
    muzzle.clone(),
    new THREE.Vector3(shooter.x, lipY, pZ),
    new THREE.Vector3(shooter.x, lipY - 0.30, pZ),
    muzzle.clone().addScaledVector(aimDir, 1.35),
  ];
  const dir = new THREE.Vector3(rx * 0.96 - fx * 0.18, 0.15, rz * 0.96 - fz * 0.18).normalize();
  fitElevBounds(app, THREE, pts, dir, 0.78, 0.72, 2.55);
  const lipPt = new THREE.Vector3(muzzle.x, lipY, pZ);
  const clrTop = new THREE.Vector3(muzzle.x, Math.max(lipY + 0.08, muzzle.y), pZ);
  app.overlay.setInsetCue?.({ segs: [
    { a: muzzle.clone().add(new THREE.Vector3(0, -0.05, 0)), b: muzzle.clone().add(new THREE.Vector3(0, 0.05, 0)), color: 0xfef08a, radius: 0.015, opacity: 0.98 },
    { a: muzzle.clone().addScaledVector(aimDir, -0.05), b: muzzle.clone().addScaledVector(aimDir, 0.05), color: 0xfef08a, radius: 0.015, opacity: 0.98 },
    { a: lipPt, b: clrTop, color: 0x38bdf8, radius: 0.012, opacity: 0.95 },
  ] });
  const focus = new Set([shooter.id]);
  app.overlay.setFocusIds(focus, false);
  app.overlay.setFxFocusIds?.(focus);
}

export function fitTightBounds(app, THREE, pts, dir, maxNdcLimit, padTargetNdc, minDist) {
  let minX = 1e9, maxX = -1e9, minZ = 1e9, maxZ = -1e9, sumY = 0;
  for (const p of pts) {
    if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x;
    if (p.z < minZ) minZ = p.z; if (p.z > maxZ) maxZ = p.z;
    sumY += p.y;
  }
  const tgt = new THREE.Vector3(0.5 * (minX + maxX), sumY / Math.max(1, pts.length), 0.5 * (minZ + maxZ));
  const camFwd = dir.clone().negate().normalize();
  let dist = minDist;
  for (let it = 0; it < 6; it++) {
    app.controls.target.copy(tgt);
    app.camera.position.copy(tgt).addScaledVector(dir, dist);
    app.camera.lookAt(tgt);
    app.camera.updateMatrixWorld(true);
    let maxNdc = 0, behind = false;
    for (const p of pts) {
      if (p.clone().sub(app.camera.position).dot(camFwd) <= 0.18) { behind = true; break; }
      const q = p.clone().project(app.camera);
      maxNdc = Math.max(maxNdc, Math.abs(q.x), Math.abs(q.y));
    }
    if (behind) { dist *= 1.35; continue; }
    if (maxNdc <= maxNdcLimit) break;
    dist *= Math.min(1.8, maxNdc / padTargetNdc);
  }
  app.controls.target.copy(tgt);
  app.camera.position.copy(tgt).addScaledVector(dir, dist);
  return { tx: tgt.x, ty: tgt.y, tz: tgt.z, cx: app.camera.position.x, cy: app.camera.position.y, cz: app.camera.position.z };
}

export function hideNonFocus(app, all, focus) {
  if (!app.actors) return;
  if (!app._insetHiddenObjs) app._insetHiddenObjs = [];
  for (const o of all) {
    if (focus.has(o.id)) continue;
    const rec = app.actors.get(o.id);
    for (const obj of [rec?.root, rec?.weaponHandle?.worldHolder, rec?.weaponHandle?.offWorldHolder, rec?.weaponHandle?.boneHolder]) {
      if (obj?.visible) { obj.visible = false; app._insetHiddenObjs.push(obj); }
    }
  }
}

export function snapSquadCircleFacingsInset(app, THREE, frame) {
  const all = frame?.fighters || [];
  const survs = all.filter(f => f.faction === 'Survivor' && f.phase !== 'Dead');
  if (!survs.length) return;
  const focus = new Set(survs.map(f => f.id));
  const pts = [];
  const segs = [];
  for (const s of survs) {
    const rad = Number.isFinite(s.formationFacingRad) ? s.formationFacingRad : ((s.yawDeg || 0) * Math.PI / 180);
    const fx = Math.sin(rad), fz = Math.cos(rad);
    const rx = -fz, rz = fx;
    const tipX = s.x + fx * 1.02, tipZ = s.z + fz * 1.02;
    const headBaseX = s.x + fx * 0.76, headBaseZ = s.z + fz * 0.76;
    pts.push(
      new THREE.Vector3(s.x - 0.34, 0.08, s.z - 0.34),
      new THREE.Vector3(s.x + 0.34, 1.68, s.z + 0.34),
      new THREE.Vector3(tipX, 0.12, tipZ)
    );
    const yA = 0.09;
    const base = new THREE.Vector3(s.x + fx * 0.30, yA, s.z + fz * 0.30);
    const tip = new THREE.Vector3(tipX, yA, tipZ);
    const wingL = new THREE.Vector3(headBaseX - rx * 0.20, yA, headBaseZ - rz * 0.20);
    const wingR = new THREE.Vector3(headBaseX + rx * 0.20, yA, headBaseZ + rz * 0.20);
    segs.push(
      { a: base, b: tip, color: 0x2dd4bf, radius: 0.026, opacity: 0.96 },
      { a: tip, b: wingL, color: 0x2dd4bf, radius: 0.024, opacity: 0.96 },
      { a: tip, b: wingR, color: 0x2dd4bf, radius: 0.024, opacity: 0.96 }
    );
  }
  const dir = new THREE.Vector3(0.22, 0.95, 0.22).normalize();
  fitTightBounds(app, THREE, pts, dir, 0.80, 0.74, 3.35);
  app.controls.update();
  hideNonFocus(app, all, focus);
  app.overlay.setFocusIds(focus, false);
  app.overlay.setInsetCue?.({ segs });
}

export function snapSquadCircleStaggerInset(app, THREE, frame) {
  const all = frame?.fighters || [];
  const evs = frame?.recentEvents || [];
  const stagEv = evs.find(e => e.kind === 'StaggerHeavy' && e.defenderId >= 0)
    || evs.find(e => (e.kind === 'TraceHit' || e.kind === 'StaggerLight') && e.defenderId >= 0);
  const def = (stagEv && all.find(f => f.id === stagEv.defenderId))
    || all.find(f => f.phase === 'StaggerHeavy')
    || all.find(f => f.faction !== 'Survivor' && f.phase !== 'Dead')
    || all[0];
  if (!def) return;
  const hitEv = evs.find(e => e.defenderId === def.id && e.attackerId >= 0);
  const attId = (stagEv && stagEv.attackerId >= 0) ? stagEv.attackerId : (hitEv ? hitEv.attackerId : -1);
  const att = (attId >= 0 && all.find(f => f.id === attId))
    || all.filter(f => f.faction !== def.faction && f.phase !== 'Dead')
      .sort((a, b) => Math.hypot(a.x - def.x, a.z - def.z) - Math.hypot(b.x - def.x, b.z - def.z))[0];
  const focus = new Set([def.id, ...(att ? [att.id] : [])]);
  const pts = [
    new THREE.Vector3(def.x - 0.38, 0.08, def.z - 0.38),
    new THREE.Vector3(def.x + 0.38, 1.74, def.z + 0.38),
  ];
  let tipPt = null;
  if (att) {
    // Include attacking wielder's FULL body, weapon hand & live weapon blade so zero blade enters from a cropped border!
    pts.push(
      new THREE.Vector3(att.x - 0.42, 0.08, att.z - 0.42),
      new THREE.Vector3(att.x + 0.42, 1.74, att.z + 0.42),
    );
    const recA = app.actors?.get(att.id);
    const rH = recA?.weaponHandle?.rHand?.getWorldPosition(new THREE.Vector3());
    if (rH) pts.push(rH);
    const seg = recA?.weaponHandle ? app.weapons?.sampleLiveWorldSegment?.(recA.weaponHandle, att.activeClip) : null;
    if (seg?.base) pts.push(seg.base.clone());
    if (seg?.tip) { pts.push(seg.tip.clone()); tipPt = seg.tip.clone(); }
    if (att.hasBladeTrace && Number.isFinite(att.bladeTipX)) {
      const bt = new THREE.Vector3(att.bladeTipX, att.bladeTipY || 1.12, att.bladeTipZ);
      pts.push(bt);
      if (!tipPt) tipPt = bt;
    }
  }
  const dx = att ? (def.x - att.x) : 1, dz = att ? (def.z - att.z) : 0;
  const len = Math.max(0.1, Math.hypot(dx, dz)), rx = -dz / len, rz = dx / len;
  let bestDir = new THREE.Vector3(rx * 0.88, 0.44, rz * 0.88).normalize(), bestSc = -1e9;
  for (const sgn of [1, -1]) {
    const cand = new THREE.Vector3(rx * sgn * 0.88, 0.44, rz * sgn * 0.88).normalize();
    fitTightBounds(app, THREE, pts, cand, 0.80, 0.74, 2.45);
    app.controls.update();
    const qD = new THREE.Vector3(def.x, 1.1, def.z).project(app.camera);
    const qA = att ? new THREE.Vector3(att.x, 1.1, att.z).project(app.camera) : qD;
    const qT = tipPt ? tipPt.clone().project(app.camera) : qA;
    const sc = Math.hypot(qA.x - qD.x, qA.y - qD.y) + 0.6 * Math.hypot(qT.x - qA.x, qT.y - qA.y);
    if (sc > bestSc) { bestSc = sc; bestDir = cand; }
  }
  fitTightBounds(app, THREE, pts, bestDir, 0.80, 0.74, 2.45);
  app.controls.update();
  hideNonFocus(app, all, focus);
  app.overlay.setFocusIds(focus, true);
  app.overlay.setFxFocusIds?.(focus);
}
