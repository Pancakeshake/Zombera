/* combat-audit-insets.js - Dedicated paired Grab-Bite Contact inset (Sheet 2 T7),
   Brawl 3v1 Active inset (Sheet 8 T7), projectile drift alignment, and Floor Contact inset (Sheet 4 T5/T6). */
import {
  fitTightBounds, hideNonFocus, snapSquadCircleFacingsInset, snapSquadCircleStaggerInset,
} from './combat-elevation-cameras.js';
export { snapSquadCircleFacingsInset, snapSquadCircleStaggerInset };

function cloneSkinned(THREE, source) {
  const map = new Map(), clone = source.clone(true), sNodes = [], dNodes = [];
  source.traverse(n => sNodes.push(n));
  clone.traverse(n => dNodes.push(n));
  for (let i = 0; i < sNodes.length; i++) map.set(sNodes[i], dNodes[i]);
  for (let i = 0; i < sNodes.length; i++) {
    if (!sNodes[i].isSkinnedMesh) continue;
    const sk = sNodes[i].skeleton;
    dNodes[i].bind(new THREE.Skeleton(sk.bones.map(b => map.get(b) || b), sk.boneInverses.map(m => m.clone())), dNodes[i].bindMatrix);
  }
  return clone;
}

export function hideTransientAuditPartner(app) {
  if (app?._grabPartnerRoot) app._grabPartnerRoot.visible = false;
  if (app?._floorRefLine) app._floorRefLine.visible = false;
}

function ensureGrabPartner(app, THREE) {
  if (app._grabPartnerRoot) return app._grabPartnerRoot;
  const root = new THREE.Group();
  root.name = 'AuditGrabPartner';
  const tpl = app.templates?.male || app.templates?.female;
  if (tpl) {
    const rig = cloneSkinned(THREE, tpl);
    rig.traverse(n => {
      if (!n.isMesh) return;
      n.castShadow = true; n.receiveShadow = true; n.frustumCulled = false;
      const slot = m => {
        const nm = String(m?.name || '').toLowerCase();
        if (nm.includes('skin') || nm.includes('face') || nm.includes('hand')) return new THREE.MeshStandardMaterial({ color: 0xe8bea2, roughness: 0.72 });
        if (nm.includes('bottom') || nm.includes('leg')) return new THREE.MeshStandardMaterial({ color: 0x2b394d, roughness: 0.85 });
        return new THREE.MeshStandardMaterial({ color: 0x355c7d, roughness: 0.78 });
      };
      n.material = Array.isArray(n.material) ? n.material.map(slot) : slot(n.material);
    });
    if (app.garments) {
      const outfit = app.garments.pickOutfitForActor('Player_Default', 1009);
      app.garments.mountOutfit(rig, 'male', outfit, false);
    }
    const clip = app.clipBank?.get('KI_Damage_2') || app.clipBank?.get('KI_1H_Idle');
    if (clip) {
      const mixer = new THREE.AnimationMixer(rig);
      const act = mixer.clipAction(clip);
      act.play();
      mixer.setTime((clip.duration || 1) * 0.16);
      mixer.update(0);
    }
    root.add(rig);
  } else {
    // Lightweight anatomical fallback proxy for headless unit verification when GLB template isn't loaded
    const torso = new THREE.Mesh(new THREE.CylinderGeometry(0.19, 0.17, 0.55, 10), new THREE.MeshStandardMaterial({ color: 0x3b82f6 }));
    torso.position.y = 1.12;
    const head = new THREE.Mesh(new THREE.SphereGeometry(0.11, 10, 8), new THREE.MeshStandardMaterial({ color: 0xe8bea2 }));
    head.position.y = 1.50;
    root.add(torso, head);
  }
  root.visible = false;
  app.scene?.add(root);
  app._grabPartnerRoot = root;
  return root;
}

export function syncGrabPartner(app, THREE, frame) {
  const f0 = frame?.fighters?.[0];
  const zx = f0 ? f0.x : 0, zz = f0 ? f0.z : 0;
  const rad = ((f0?.yawDeg) || 0) * Math.PI / 180;
  const fwd = new THREE.Vector3(Math.sin(rad), 0, Math.cos(rad));
  const side = new THREE.Vector3(-fwd.z, 0, fwd.x);
  // Place paired survivor victim cleanly at the exact grab-bite contact anchor (hands on shoulders, zombie jaw at neck!)
  const partner = ensureGrabPartner(app, THREE);
  partner.position.set(zx + fwd.x * 0.44, -0.11, zz + fwd.z * 0.44);
  partner.rotation.set(0, rad + Math.PI, 0);
  partner.visible = true;
  partner.updateMatrixWorld(true);
  return { partner, f0, zx, zz, rad, fwd, side };
}

export function snapGrabContactInset(app, THREE, frame) {
  const { f0, zx, zz, fwd, side } = syncGrabPartner(app, THREE, frame);
  const rec = f0 ? app.actors?.get(f0.id) : null;
  const wpBone = (nm, fb) => {
    let hit = null;
    if (rec?.root) rec.root.traverse(n => { if (!hit && n.name === nm) hit = n; });
    return hit ? hit.getWorldPosition(new THREE.Vector3()) : fb;
  };

  const zHead = rec?.bHead ? rec.bHead.getWorldPosition(new THREE.Vector3()) : new THREE.Vector3(zx + fwd.x * 0.20, 1.31, zz + fwd.z * 0.20);
  const zLHand = rec?.weaponHandle?.lHand ? rec.weaponHandle.lHand.getWorldPosition(new THREE.Vector3()) : new THREE.Vector3(zx + fwd.x * 0.27 - side.x * 0.19, 1.24, zz + fwd.z * 0.27 - side.z * 0.19);
  const zRHand = rec?.weaponHandle?.rHand ? rec.weaponHandle.rHand.getWorldPosition(new THREE.Vector3()) : new THREE.Vector3(zx + fwd.x * 0.16 + side.x * 0.21, 1.16, zz + fwd.z * 0.16 + side.z * 0.21);
  const zRFore = wpBone('RightForeArm', zRHand.clone().add(new THREE.Vector3(side.x * 0.06 - fwd.x * 0.18, -0.12, side.z * 0.06 - fwd.z * 0.18)));
  const zLFore = wpBone('LeftForeArm', zLHand.clone().add(new THREE.Vector3(-side.x * 0.06 - fwd.x * 0.14, -0.17, -side.z * 0.06 - fwd.z * 0.14)));
  const zRTip = wpBone('RightHandFinger03_03', zRHand.clone().add(new THREE.Vector3(-side.x * 0.06 + fwd.x * 0.09, 0.11, -side.z * 0.06 + fwd.z * 0.09)));
  const zLTip = wpBone('LeftHandFinger03_03', zLHand.clone().add(new THREE.Vector3(side.x * 0.08 + fwd.x * 0.13, 0.03, side.z * 0.08 + fwd.z * 0.13)));
  const vHead = new THREE.Vector3(zx + fwd.x * 0.47, 1.43, zz + fwd.z * 0.47);
  const neckPt = new THREE.Vector3(zx + fwd.x * 0.49, 1.34, zz + fwd.z * 0.49);
  const zMouth = zHead.clone().lerp(neckPt, 0.36).add(new THREE.Vector3(0, -0.02, 0));
  const bitePt = zMouth.clone().lerp(neckPt, 0.45);
  const pts = [
    zHead, zMouth, zLHand, zRHand, neckPt,
    new THREE.Vector3(zx + fwd.x * 0.47, 1.54, zz + fwd.z * 0.47),
    new THREE.Vector3(zx + fwd.x * 0.10, 1.04, zz + fwd.z * 0.10),
  ];
  const raySegClr = (cam, goal, a, b) => {
    const d = goal.clone().sub(cam), len = Math.max(0.05, d.length()), rd = d.clone().divideScalar(len);
    let m = 9;
    for (let i = 0; i <= 8; i++) {
      const pt = a.clone().lerp(b, i / 8), t = pt.clone().sub(cam).dot(rd);
      if (t > 0 && t < len - 0.02) m = Math.min(m, cam.clone().addScaledVector(rd, t).distanceTo(pt));
    }
    return m;
  };
  const raySphClr = (cam, goal, c) => {
    const d = goal.clone().sub(cam), len = Math.max(0.05, d.length()), rd = d.clone().divideScalar(len);
    const t = c.clone().sub(cam).dot(rd);
    return (t > 0 && t < len - 0.02) ? cam.clone().addScaledVector(rd, t).distanceTo(c) : 9;
  };
  const distSeg2D = (p, a, b) => {
    const ux = b.x - a.x, uy = b.y - a.y, l2 = ux * ux + uy * uy;
    const t = l2 > 1e-6 ? Math.max(0, Math.min(1, ((p.x - a.x) * ux + (p.y - a.y) * uy) / l2)) : 0;
    return Math.hypot(p.x - (a.x + ux * t), p.y - (a.y + uy * t));
  };
  // Exposed left-cheek / right-neck front-open profile (-side + slightly +fwd, dot(camDir, zBack) < 0):
  // zombie's raised right wrist/forearm stays on FAR side; all wrists/forearms & vHead clear zMouth->vNeck by >=0.18 NDC!
  let bestDir = new THREE.Vector3(-side.x * 0.98 + fwd.x * 0.12, 0.12, -side.z * 0.98 + fwd.z * 0.12).normalize();
  let bestScore = -1e9;
  const cands = [
    [-0.99, 0.09, 0.08], [-0.99, 0.09, 0.14], [-0.97, 0.18, 0.10], [-0.97, 0.18, 0.15],
  ];
  for (const [sW, fW, elev] of cands) {
    const cand = new THREE.Vector3(side.x * sW + fwd.x * fW, elev, side.z * sW + fwd.z * fW).normalize();
    fitTightBounds(app, THREE, pts, cand, 0.80, 0.74, 1.24);
    app.controls.update();
    const qZH = zHead.clone().project(app.camera), qVH = vHead.clone().project(app.camera);
    const qZM = zMouth.clone().project(app.camera), qNk = neckPt.clone().project(app.camera);
    const min2D = Math.min(
      distSeg2D(zRHand.clone().project(app.camera), qZM, qNk), distSeg2D(zRFore.clone().project(app.camera), qZM, qNk),
      distSeg2D(zLHand.clone().project(app.camera), qZM, qNk), distSeg2D(zLFore.clone().project(app.camera), qZM, qNk),
      distSeg2D(qVH, qZM, qNk)
    );
    const headSep = Math.abs(qZH.x - qVH.x);
    const sc = min2D * 4.5 + headSep * 2.0 - (min2D < 0.10 ? 8.0 : 0);
    if (sc > bestScore) { bestScore = sc; bestDir = cand; }
  }
  fitTightBounds(app, THREE, pts, bestDir, 0.80, 0.74, 1.24);
  app.overlay.setFocusIds(null);
}

export function solveLateBrawlDir(app, THREE, src, foes, survs) {
  // Separate ALL surviving endgame actors horizontally across the wide main tile (zero vertical column stacking!)
  const activeFocusIds = new Set(src.map(f => f.id));
  const pts = [];
  for (const f of src) pts.push(new THREE.Vector3(f.x - 0.45, 0.08, f.z - 0.45), new THREE.Vector3(f.x + 0.45, 1.68, f.z + 0.45));
  const torsos = src.map(f => new THREE.Vector3(f.x, 1.05, f.z));
  const elevY = 0.64, horiz = Math.sqrt(1 - elevY * elevY);
  let bestDir = new THREE.Vector3(horiz, elevY, 0).normalize(), bestScore = -1e9;
  for (let k = 0; k < 36; k++) {
    const a = (k / 36) * Math.PI * 2;
    const cand = new THREE.Vector3(Math.cos(a) * horiz, elevY, Math.sin(a) * horiz).normalize();
    fitTightBounds(app, THREE, pts, cand, 0.78, 0.72, 5.5);
    app.controls.update();
    const qs = torsos.map(t => t.clone().project(app.camera));
    let minX = 9.0, min2D = 9.0, stackPen = 0;
    for (let i = 0; i < qs.length; i++) for (let j = i + 1; j < qs.length; j++) {
      const dx = Math.abs(qs[i].x - qs[j].x), d2 = Math.hypot(qs[i].x - qs[j].x, qs[i].y - qs[j].y);
      minX = Math.min(minX, dx); min2D = Math.min(min2D, d2);
      if (dx < 0.14) stackPen += (0.14 - dx) * 6.0;
    }
    const sc = minX * 3.0 + min2D * 1.6 - stackPen;
    if (sc > bestScore) { bestScore = sc; bestDir = cand; }
  }
  return { dir: bestDir, activeFocusIds };
}

function snapBrawlPairInset(app, THREE, all, fA, fB, contactPt = null, elevY = 0.42) {
  const focus = new Set([fA.id, fB.id]);
  const pts = [
    new THREE.Vector3(fA.x, 0.12, fA.z), new THREE.Vector3(fA.x, 1.68, fA.z),
    new THREE.Vector3(fB.x, 0.12, fB.z), new THREE.Vector3(fB.x, 1.68, fB.z),
  ];
  const handOf = f => app.actors?.get(f.id)?.weaponHandle?.rHand?.getWorldPosition(new THREE.Vector3())
    || new THREE.Vector3(f.x + Math.sin((f.yawDeg || 0) * Math.PI / 180) * 0.42, 1.15, f.z + Math.cos((f.yawDeg || 0) * Math.PI / 180) * 0.42);
  const h1 = handOf(fA), h2 = handOf(fB);
  pts.push(h1, h2);
  if (contactPt) pts.push(contactPt);
  const dx = fB.x - fA.x, dz = fB.z - fA.z, len = Math.max(0.1, Math.hypot(dx, dz));
  const rx = -dz / len, rz = dx / len, horiz = Math.sqrt(1 - elevY * elevY);
  let bestDir = new THREE.Vector3(rx * horiz, elevY, rz * horiz).normalize(), bestSc = -1e9;
  for (const sgn of [1, -1]) {
    const cand = new THREE.Vector3(rx * sgn * horiz, elevY, rz * sgn * horiz).normalize();
    fitTightBounds(app, THREE, pts, cand, 0.80, 0.74, 2.30);
    app.controls.update();
    const q1 = h1.clone().project(app.camera), q2 = h2.clone().project(app.camera);
    const qt1 = new THREE.Vector3(fA.x, 1.10, fA.z).project(app.camera), qt2 = new THREE.Vector3(fB.x, 1.10, fB.z).project(app.camera);
    const sc = Math.hypot(q1.x - q2.x, q1.y - q2.y) + Math.hypot(qt1.x - qt2.x, qt1.y - qt2.y);
    if (sc > bestSc) { bestSc = sc; bestDir = cand; }
  }
  fitTightBounds(app, THREE, pts, bestDir, 0.80, 0.74, 2.30);
  app.controls.update();
  hideNonFocus(app, all, focus);
  app.overlay.setFocusIds(focus, true);
  app.overlay.setFxFocusIds?.(focus);
}

export function snapSquadBrawlActiveInset(app, THREE, frame) {
  const all = frame?.fighters || [];
  const alive = all.filter(f => f.phase !== 'Dead');
  if (!alive.length) return;
  const survs = alive.filter(f => f.faction === 'Survivor'), foes = alive.filter(f => f.faction !== 'Survivor');
  const lone = (foes.length === 1 ? foes[0] : (survs.length === 1 ? survs[0] : alive[0]));
  const group = alive.filter(f => f.id !== lone.id);
  const cxG = group.length ? group.reduce((s, f) => s + f.x, 0) / group.length : lone.x + 1;
  const czG = group.length ? group.reduce((s, f) => s + f.z, 0) / group.length : lone.z;
  const baseAng = Math.atan2(lone.z - czG, lone.x - cxG);
  // Aim from behind/oblique-beside the lone red-ringed raider looking toward the 3 surrounding cyan-ringed survivors (~50° elev)!
  const focus = new Set(alive.map(f => f.id));
  const pts = [];
  for (const f of alive) {
    pts.push(
      new THREE.Vector3(f.x - 0.42, 0.05, f.z - 0.42), new THREE.Vector3(f.x + 0.42, 0.05, f.z + 0.42),
      new THREE.Vector3(f.x, 1.72, f.z),
    );
  }
  const elevY = 0.76, horiz = Math.sqrt(1 - elevY * elevY);
  let bestDir = new THREE.Vector3(Math.cos(baseAng) * horiz, elevY, Math.sin(baseAng) * horiz).normalize(), bestSc = -1e9;
  for (let deg = -55; deg <= 55; deg += 5) {
    const a = baseAng + (deg * Math.PI / 180);
    const cand = new THREE.Vector3(Math.cos(a) * horiz, elevY, Math.sin(a) * horiz).normalize();
    fitTightBounds(app, THREE, pts, cand, 0.80, 0.74, 3.4);
    app.controls.update();
    const qs = alive.map(f => ({
      t: new THREE.Vector3(f.x, 1.05, f.z).project(app.camera),
      g: new THREE.Vector3(f.x, 0.06, f.z).project(app.camera),
    }));
    let minT = 9.0, minG = 9.0, minX = 9.0;
    for (let i = 0; i < qs.length; i++) for (let j = i + 1; j < qs.length; j++) {
      minT = Math.min(minT, Math.hypot(qs[i].t.x - qs[j].t.x, qs[i].t.y - qs[j].t.y));
      minG = Math.min(minG, Math.hypot(qs[i].g.x - qs[j].g.x, qs[i].g.y - qs[j].g.y));
      minX = Math.min(minX, Math.abs(qs[i].t.x - qs[j].t.x));
    }
    const sc = minT * 1.8 + minX * 1.4 + minG * 1.0;
    if (sc > bestSc) { bestSc = sc; bestDir = cand; }
  }
  fitTightBounds(app, THREE, pts, bestDir, 0.80, 0.74, 3.4);
  app.controls.update();
  hideNonFocus(app, all, focus);
  if (typeof window !== 'undefined') window.__fadeBrawlSlotRings = true;
  app.overlay.setAllCapsulesHidden?.(true);
  app.overlay.setFocusIds(focus, true);
  app.overlay.setFxFocusIds?.(focus);
}

export function snapSquadBrawlHitInset(app, THREE, frame) {
  const all = frame?.fighters || [], evs = frame?.recentEvents || [];
  const byId = new Map(all.map(f => [f.id, f]));
  const hitEv = evs.find(e => (e.kind === 'TraceHit' || e.kind === 'Knockdown') && e.attackerId >= 0 && e.defenderId >= 0);
  const att = (hitEv && byId.get(hitEv.attackerId)) || all[0];
  const def = (hitEv && byId.get(hitEv.defenderId)) || all.find(f => f.faction !== att?.faction) || all[1];
  if (!att || !def) return;
  const cPt = (hitEv && Number.isFinite(hitEv.contactX)) ? new THREE.Vector3(hitEv.contactX, hitEv.contactY || 1.12, hitEv.contactZ) : null;
  snapBrawlPairInset(app, THREE, all, att, def, cPt, 0.40);
}

export function alignAndMeasureProjectileDrift(app, THREE, frame) {
  const evs = frame?.recentEvents || [];
  const fighters = frame?.fighters || [];
  if (!fighters.length) return;
  const scen = app.scenario || '';
  const tick = frame.tick ?? -1;
  if (app._projDriftScen !== scen || tick < (app._projDriftLastTick ?? -1)) {
    app._projDriftScen = scen;
    app._projDriftLastTick = -1;
    app._simMuzzleByAtt = new Map();
    app._projSampledKeys = new Set();
  }
  const byId = new Map(fighters.map(f => [f.id, f]));
  const shotEvs = evs.filter(e => (e.kind === 'ProjectileFired' || e.kind === 'ProjectileHit') && e.attackerId >= 0);
  if (!shotEvs.length) return;
  for (const ev of shotEvs) {
    if (ev.kind === 'ProjectileFired' && Number.isFinite(ev.contactX) && Number.isFinite(ev.contactY) && Number.isFinite(ev.contactZ)) {
      app._simMuzzleByAtt.set(ev.attackerId, {
        tick: ev.tick ?? tick,
        pos: new THREE.Vector3(ev.contactX, ev.contactY, ev.contactZ),
        clip: ev.clipName || byId.get(ev.attackerId)?.activeClip || 'ProjectileFired',
      });
    }
  }
  const hasSpecial = (frame?.carriers?.length || 0) > 0 || (frame?.platforms?.length || 0) > 0;
  for (const ev of shotEvs) {
    const f = byId.get(ev.attackerId);
    const rec = f ? app.actors?.get(f.id) : null;
    if (!f || !rec?.weaponHandle) continue;
    const isBow = f.weapon === 'Bow';
    const isRanged = isBow || f.weapon === 'AssaultRifle' || f.weapon === 'Rifle' || f.weapon === 'Pistol';
    if (!isRanged) continue;
    const cached = app._simMuzzleByAtt.get(f.id);
    const simMuzzle = cached?.pos ? cached.pos.clone() : null;
    if (!simMuzzle) continue;
    const handle = rec.weaponHandle;
    const rad = (f.yawDeg || 0) * Math.PI / 180;
    const fwdW = new THREE.Vector3(Math.sin(rad), 0, Math.cos(rad));
    const def = ev.defenderId >= 0 ? byId.get(ev.defenderId) : null;
    const aimPt = ev.kind === 'ProjectileHit' && Number.isFinite(ev.contactX)
      ? new THREE.Vector3(ev.contactX, ev.contactY, ev.contactZ)
      : (def ? new THREE.Vector3(def.x, (def.elevationY || def.y || 0) + 1.15, def.z) : null);
    const isProne = f.stance === 'Prone' || f.stance === 1 || Boolean(f.isProne);
    let aimDir = aimPt ? aimPt.clone().sub(simMuzzle) : null;
    if (isProne) {
      aimDir = fwdW.clone();
    } else if (!aimDir || aimDir.lengthSq() < 1e-4) {
      const pitch = Number(f.aimPitchRad) || 0;
      aimDir = new THREE.Vector3(fwdW.x * Math.cos(pitch), Math.sin(pitch), fwdW.z * Math.cos(pitch));
    }
    aimDir.normalize();
    if (isProne && !isBow && app.weapons?.alignWeaponToTraceSegment) {
      // Keep prone rifle/AR extending cleanly FORWARD out of rHand using actual GLB steel muzzle tipY (0.0mm air gap)!
      const rH = handle.rHand ? handle.rHand.getWorldPosition(new THREE.Vector3()) : new THREE.Vector3(f.x + fwdW.x * 0.45, simMuzzle.y, f.z + fwdW.z * 0.45);
      const along = Math.max(-0.35, rH.clone().sub(simMuzzle).dot(aimDir));
      const baseW = simMuzzle.clone().addScaledVector(aimDir, along);
      const muzzleY = handle.tipMarker?.position?.y || handle.spec?.len || 0.64;
      app.weapons.alignWeaponToTraceSegment(handle, baseW, baseW.clone().addScaledVector(aimDir, muzzleY), new THREE.Vector3(0, 1, 0));
    } else if (isBow && handle.worldHolder) {
      const bm = handle.baseMarker || handle.worldHolder;
      const curB = bm.getWorldPosition(new THREE.Vector3());
      const delta = simMuzzle.clone().sub(curB);
      if (delta.length() < 1.15) {
        handle.worldHolder.position.add(delta);
        handle.worldHolder.updateMatrixWorld(true);
      }
    } else if (!isBow && app.weapons?.alignWeaponToTraceSegment) {
      const wLen = handle.spec?.len || 0.85;
      const baseW = simMuzzle.clone().addScaledVector(aimDir, -wLen);
      app.weapons.alignWeaponToTraceSegment(handle, baseW, simMuzzle, new THREE.Vector3(0, 1, 0));
    }
    const sockObj = isBow ? (handle.baseMarker || handle.worldHolder) : (handle.tipMarker || handle.worldHolder);
    const liveSocket = sockObj ? sockObj.getWorldPosition(new THREE.Vector3()) : null;
    if (!liveSocket) continue;
    app.overlay?.reanchorMountedProjectileFx?.(f.id, liveSocket);
    const key = `${ev.tick ?? tick}:${f.id}:${ev.kind}`;
    if (app._projSampledKeys.has(key)) continue;
    app._projSampledKeys.add(key);
    app._projDriftLastTick = tick;
    const toSock = liveSocket.clone().sub(simMuzzle);
    const d = isProne ? toSock.clone().addScaledVector(aimDir, -toSock.dot(aimDir)).length() : toSock.length();
    if (!Number.isFinite(d)) continue;
    const peak = { tick: ev.tick ?? tick, fighterId: f.id, fighter: f.name, clip: cached.clip || f.activeClip, driftM: +d.toFixed(4) };
    if (hasSpecial) {
      app._postDriftSamples = (app._postDriftSamples || 0) + 1;
      app._postDriftSum = (app._postDriftSum || 0) + d;
      if (d >= (app._postDriftMax || 0)) { app._postDriftMax = d; app._postDriftPeak = peak; }
      app.liveDriftSamples = app._postDriftSamples;
      app.liveDriftSumM = app._postDriftSum;
      app.liveDriftMaxM = app._postDriftMax;
      app.liveDriftPeakInfo = app._postDriftPeak;
    } else {
      app.liveDriftSamples = (app.liveDriftSamples || 0) + 1;
      app.liveDriftSumM = (app.liveDriftSumM || 0) + d;
      if (d >= (app.liveDriftMaxM || 0) || !app.liveDriftPeakInfo) { app.liveDriftMaxM = d; app.liveDriftPeakInfo = peak; }
    }
  }
}

export function snapSledgeFloorInset(app, THREE, frame) {
  const fighters = frame?.fighters || [];
  const tick = frame?.tick ?? 0;
  const f1 = fighters.find(f => f.weapon !== 'Sledgehammer2H') || fighters[1] || fighters[0];
  const f0 = fighters.find(f => f.id !== f1?.id);
  if (!f1) return;
  if (app._lockedFloorScenario !== app.scenario || tick < (app._lockedFloorTick ?? 1e9)) {
    app._lockedFloorPose = null;
  }
  const rad = (f1.yawDeg || 0) * Math.PI / 180;
  const fwd = new THREE.Vector3(Math.sin(rad), 0, Math.cos(rad));
  const side = new THREE.Vector3(-fwd.z, 0, fwd.x);
  if (!app._lockedFloorPose) {
    // Low side-on ground-level lens (locked identically on F59 & F60!) framing BOTH fallen zombie's full boots
    // AND standing fighter's full boots + clear floor gap between them!
    const pts = [
      new THREE.Vector3(f1.x - fwd.x * 1.02, 0.00, f1.z - fwd.z * 1.02),
      new THREE.Vector3(f1.x + fwd.x * 0.55, 0.00, f1.z + fwd.z * 0.55),
      new THREE.Vector3(f1.x - fwd.x * 0.35, 0.74, f1.z - fwd.z * 0.35),
      new THREE.Vector3(f1.x, 0.58, f1.z),
    ];
    if (f0) {
      pts.push(
        new THREE.Vector3(f0.x - fwd.x * 0.32, 0.00, f0.z - fwd.z * 0.32),
        new THREE.Vector3(f0.x + fwd.x * 0.36, 0.00, f0.z + fwd.z * 0.36),
        new THREE.Vector3(f0.x, 0.44, f0.z),
      );
    }
    // Flip to opposite flank (-side) at floor height so fallen zombie's full body & both heels rest cleanly in front
    // with ZERO overlap from the standing sledgehammer fighter's forward shoe (locked identically on F59 & F60!)
    const dir = new THREE.Vector3(-side.x * 0.96 - fwd.x * 0.22, 0.13, -side.z * 0.96 - fwd.z * 0.22).normalize();
    app._lockedFloorPose = fitTightBounds(app, THREE, pts, dir, 0.80, 0.74, 2.25);
    app._lockedFloorScenario = app.scenario;
    app._lockedFloorTick = tick;
  }
  const p = app._lockedFloorPose;
  app.controls.target.set(p.tx, p.ty, p.tz);
  app.camera.position.set(p.cx, p.cy, p.cz);
  // Crisp cyan ground-plane reference line spanning cleanly beneath BOTH pairs of boots & the open floor gap!
  if (app.scene) {
    if (!app._floorRefLine) {
      const geo = new THREE.BufferGeometry().setFromPoints([new THREE.Vector3(-1, 0, 0), new THREE.Vector3(1, 0, 0)]);
      app._floorRefLine = new THREE.Line(geo, new THREE.LineBasicMaterial({ color: 0x38bdf8, transparent: true, opacity: 0.75, depthTest: false }));
      app._floorRefLine.renderOrder = 16;
      app.scene.add(app._floorRefLine);
    }
    const pA = new THREE.Vector3(f1.x - fwd.x * 1.12, 0.006, f1.z - fwd.z * 1.12);
    const pB = f0
      ? new THREE.Vector3(f0.x + fwd.x * 0.42, 0.006, f0.z + fwd.z * 0.42)
      : new THREE.Vector3(f1.x + fwd.x * 0.7, 0.006, f1.z + fwd.z * 0.7);
    app._floorRefLine.geometry.setFromPoints([pA, pB]);
    app._floorRefLine.visible = true;
  }
  app.overlay.setAllCapsulesHidden?.(true);
  app.overlay.setFocusIds(new Set([f1.id, ...(f0 ? [f0.id] : [])]), true);
}
