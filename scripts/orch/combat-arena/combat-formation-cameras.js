/* combat-formation-cameras.js - Dynamic overview & close-up PiP inset camera solvers for
   Phase 1 Squad Formations & 4v4 Multi-Combat Melee (Sheets 7 & 8: SPW Phalanx, CIR 360°,
   4v4 Wedge vs Raider Line, R2Pole reach gap, Clash block/parry, and 2v1 Flank peel). */
import { solveLateBrawlDir } from './combat-audit-insets.js';

function fitPointsCamera(app, THREE, pts, dir, maxNdcLimit, padTargetNdc, minDist) {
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
  app.controls.target.copy(tgt);
  app.camera.position.copy(tgt).addScaledVector(dir, dist);
}

function addFighterBounds(THREE, pts, f, pad = 0.45, includeAnchor = true) {
  pts.push(
    new THREE.Vector3(f.x - pad, 0.05, f.z - pad),
    new THREE.Vector3(f.x + pad, 0.05, f.z + pad),
    new THREE.Vector3(f.x, f.phase === 'Down' ? 0.55 : 1.72, f.z)
  );
  if (includeAnchor && f.hasFormationSlot && Number.isFinite(f.formationAnchorX) && Number.isFinite(f.formationAnchorZ)) {
    pts.push(new THREE.Vector3(f.formationAnchorX, 0.05, f.formationAnchorZ));
  }
}

function centroidOf(list) {
  if (!list.length) return { x: 0, z: 0 };
  let sx = 0, sz = 0;
  for (const f of list) { sx += f.x; sz += f.z; }
  return { x: sx / list.length, z: sz / list.length };
}

function getFormationForward(survs, enemies) {
  let fx = 0, fz = 0;
  for (const s of survs) {
    if (s.hasFormationSlot && Number.isFinite(s.formationFacingRad)) {
      fx += Math.sin(s.formationFacingRad);
      fz += Math.cos(s.formationFacingRad);
    }
  }
  if (Math.hypot(fx, fz) > 0.2) {
    const l = Math.hypot(fx, fz);
    return { fx: fx / l, fz: fz / l };
  }
  const cS = centroidOf(survs), cE = centroidOf(enemies);
  const dx = cE.x - cS.x, dz = cE.z - cS.z;
  const len = Math.hypot(dx, dz);
  return len > 0.1 ? { fx: dx / len, fz: dz / len } : { fx: 0, fz: 1 };
}

export function snapSquadPhalanxCam(app, THREE, frame) {
  const fighters = (frame?.fighters || []).filter(f => f.phase !== 'Dead');
  const survs = fighters.filter(f => f.faction === 'Survivor');
  const enemies = fighters.filter(f => f.faction !== 'Survivor');
  const cS = centroidOf(survs.length ? survs : fighters);
  const { fx, fz } = getFormationForward(survs, enemies);
  const rx = -fz, rz = fx;
  const pts = [];
  for (const s of survs) addFighterBounds(THREE, pts, s, 0.45);
  const isOpening = (frame?.tick ?? 0) <= 16;
  const nearE = enemies
    .map(e => ({ e, d: Math.hypot(e.x - cS.x, e.z - cS.z) }))
    .sort((a, b) => a.d - b.d)
    .slice(0, isOpening ? 5 : 8);
  for (const { e } of nearE) addFighterBounds(THREE, pts, e, 0.30);
  if (!pts.length) pts.push(new THREE.Vector3(0, 0.9, 0));
  const dir = new THREE.Vector3(rx * 0.72 + fx * 0.46, isOpening ? 0.66 : 0.80, rz * 0.72 + fz * 0.46).normalize();
  fitPointsCamera(app, THREE, pts, dir, 0.82, 0.76, isOpening ? 5.2 : 6.4);
  const r2Foc = (typeof window !== 'undefined' && Array.isArray(window.__r2pMainFocusIds) && window.__r2pMainFocusIds.length)
    ? new Set(window.__r2pMainFocusIds) : null;
  app.overlay.setFocusIds(r2Foc, false);
  app.overlay.setFxFocusIds?.(r2Foc);
}

export function snapSquadPhalanxRanksInset(app, THREE, frame) {
  const fighters = (frame?.fighters || []).filter(f => f.phase !== 'Dead');
  const survs = fighters.filter(f => f.faction === 'Survivor');
  const enemies = fighters.filter(f => f.faction !== 'Survivor');
  if (!survs.length) return;
  const { fx, fz } = getFormationForward(survs, enemies);
  const rx = -fz, rz = fx;
  const pts = [];
  for (const s of survs) addFighterBounds(THREE, pts, s, 0.34, false);
  // Crisp low side-oblique inset (~22° elev) isolating ONLY the 5 ranked phalanx survivors (3 front shields + 2 rear polearms!)
  const dir = new THREE.Vector3(rx * 0.88 + fx * 0.32, 0.38, rz * 0.88 + fz * 0.32).normalize();
  fitPointsCamera(app, THREE, pts, dir, 0.82, 0.76, 3.1);
  app.controls.update();
  const focus = new Set(survs.map(s => s.id));
  hideCrowdInInset(app, THREE, frame?.fighters || [], focus, true);
  app.overlay.setFocusIds(focus, true);
}

function hideCrowdInInset(app, THREE, fighters, keepIds, strictAll = false) {
  if (!app?.actors) return;
  if (!app._insetHiddenObjs) app._insetHiddenObjs = [];
  const camP = app.camera.position, tgtP = app.controls.target;
  const ray = tgtP.clone().sub(camP), rayLen = Math.max(0.1, ray.length());
  const rayDir = ray.clone().divideScalar(rayLen);
  const hideObj = o => { if (o && o.visible) { o.visible = false; app._insetHiddenObjs.push(o); } };
  for (const f of (fighters || [])) {
    if (keepIds.has(f.id)) continue;
    const rec = app.actors.get(f.id);
    if (!rec?.root) continue;
    let shouldHide = strictAll;
    if (!shouldHide) {
      const toF = new THREE.Vector3(f.x - camP.x, 0.9 - camP.y, f.z - camP.z);
      const along = toF.dot(rayDir);
      const perp = toF.clone().addScaledVector(rayDir, -along).length();
      const q = new THREE.Vector3(f.x, 1.0, f.z).project(app.camera);
      if ((along > -0.6 && along < rayLen + 0.6 && perp < 1.45) || (q.z < 1.0 && Math.abs(q.x) < 1.05 && Math.abs(q.y) < 1.05)) {
        shouldHide = true;
      }
    }
    if (shouldHide) {
      hideObj(rec.root); hideObj(rec.weaponHandle?.worldHolder); hideObj(rec.weaponHandle?.offWorldHolder); hideObj(rec.weaponHandle?.boneHolder);
    }
  }
}

export function snapSquadR2PoleInset(app, THREE, frame) {
  const all = frame?.fighters || [];
  const fighters = all.filter(f => f.phase !== 'Dead');
  const evs = frame?.recentEvents || [];
  const secondRank = fighters.filter(f => f.formationRole === 'SecondRank' || (f.faction === 'Survivor' && f.weapon === 'Polearm'));
  const srIds = new Set(secondRank.map(f => f.id));
  const pinAtt = typeof window !== 'undefined' ? window.__r2pAttackerId : null;
  const pinTgt = typeof window !== 'undefined' ? window.__r2pTargetId : null;
  const hitEv = (pinAtt != null && evs.find(e => e.attackerId === pinAtt && (e.kind === 'TraceHit' || e.kind === 'Knockdown')))
    || evs.find(e => srIds.has(e.attackerId) && (e.kind === 'TraceHit' || e.kind === 'Knockdown' || e.kind === 'StaggerHeavy'));
  const pole = (pinAtt != null && fighters.find(f => f.id === pinAtt))
    || (hitEv && fighters.find(f => f.id === hitEv.attackerId))
    || secondRank.find(f => f.phase === 'Release')
    || secondRank[0] || fighters[0];
  if (!pole) return;
  const tgt = (pinTgt != null && all.find(f => f.id === pinTgt))
    || (hitEv && all.find(f => f.id === hitEv.defenderId))
    || (pole.engagedTargetId >= 0 && fighters.find(f => f.id === pole.engagedTargetId))
    || fighters.filter(f => f.faction !== pole.faction).sort((a, b) => Math.hypot(a.x - pole.x, a.z - pole.z) - Math.hypot(b.x - pole.x, b.z - pole.z))[0];
  const dx = pole.hasBladeTrace ? (pole.bladeTipX - pole.bladeBaseX) : (tgt ? (tgt.x - pole.x) : Math.sin(pole.formationFacingRad || 0));
  const dz = pole.hasBladeTrace ? (pole.bladeTipZ - pole.bladeBaseZ) : (tgt ? (tgt.z - pole.z) : Math.cos(pole.formationFacingRad || 0));
  const len = Math.max(0.1, Math.hypot(dx, dz));
  const fx = dx / len, fz = dz / len, rx = -fz, rz = fx;
  const midX = pole.hasBladeTrace ? 0.5 * (pole.bladeBaseX + pole.bladeTipX) : (tgt ? 0.5 * (pole.x + tgt.x) : pole.x);
  const midZ = pole.hasBladeTrace ? 0.5 * (pole.bladeBaseZ + pole.bladeTipZ) : (tgt ? 0.5 * (pole.z + tgt.z) : pole.z);
  // Explicitly pick the 1 best intervening FrontLine / SwordAndShield shield-bearer offset beside the shaft line!
  const shields = fighters
    .filter(f => f.faction === pole.faction && f.id !== pole.id && (f.weapon === 'SwordAndShield' || f.formationRole === 'FrontLine'))
    .sort((a, b) => Math.hypot(a.x - midX, a.z - midZ) - Math.hypot(b.x - midX, b.z - midZ))
    .slice(0, 1);
  const focus = new Set([pole.id, ...(tgt ? [tgt.id] : [])]);
  const keepActors = new Set([...focus, ...shields.map(s => s.id)]);
  const pts = [];
  addFighterBounds(THREE, pts, pole, 0.24, false);
  if (tgt) addFighterBounds(THREE, pts, tgt, 0.24, false);
  if (pole.hasBladeTrace) pts.push(new THREE.Vector3(pole.bladeBaseX, pole.bladeBaseY, pole.bladeBaseZ), new THREE.Vector3(pole.bladeTipX, pole.bladeTipY, pole.bladeTipZ));
  for (const sh of shields) {
    const shPos = app.actors?.get(sh.id)?.weaponHandle?.offWorldHolder?.getWorldPosition(new THREE.Vector3());
    pts.push(new THREE.Vector3(sh.x, 0.35, sh.z), new THREE.Vector3(sh.x, 1.55, sh.z));
    if (shPos) pts.push(shPos);
  }
  const polePt = new THREE.Vector3(pole.x, 1.20, pole.z), tgtPt = tgt ? new THREE.Vector3(tgt.x, 1.15, tgt.z) : polePt.clone().add(new THREE.Vector3(fx, 0, fz));
  const recP = app.actors?.get(pole.id), liveSeg = recP?.weaponHandle ? app.weapons?.sampleLiveWorldSegment?.(recP.weaponHandle, pole.activeClip) : null;
  const sBase = pole.hasBladeTrace ? new THREE.Vector3(pole.bladeBaseX, pole.bladeBaseY, pole.bladeBaseZ) : (liveSeg?.base?.clone() || polePt);
  const sTip = pole.hasBladeTrace ? new THREE.Vector3(pole.bladeTipX, pole.bladeTipY, pole.bladeTipZ) : (liveSeg?.tip?.clone() || tgtPt);
  const distSeg2 = (p, a, b) => {
    const ux = b.x - a.x, uy = b.y - a.y, l2 = ux * ux + uy * uy, t = l2 > 1e-6 ? Math.max(0, Math.min(1, ((p.x - a.x) * ux + (p.y - a.y) * uy) / l2)) : 0;
    return Math.hypot(p.x - (a.x + ux * t), p.y - (a.y + uy * t));
  };
  // High top-across-ranks oblique (elev 57°-63°, elevY in [0.84, 0.89]) sweeping 36 azimuths to enforce ZERO
  // 2D overlap between the full polearm shaft (sBase->sTip) and the front-rank shield ally's body silhouette!
  let bestDir = new THREE.Vector3(rx * 0.50, 0.86, rz * 0.50).normalize(), bestClr = -1e9;
  for (const elevY of [0.84, 0.89]) {
    const hz = Math.sqrt(1 - elevY * elevY);
    for (let k = 0; k < 36; k++) {
      const a = (k / 36) * Math.PI * 2;
      const d = new THREE.Vector3(Math.cos(a) * hz, elevY, Math.sin(a) * hz).normalize();
      fitPointsCamera(app, THREE, pts, d, 0.80, 0.74, 2.95);
      const qP = polePt.clone().project(app.camera), qT = tgtPt.clone().project(app.camera);
      const qB = sBase.clone().project(app.camera), qE = sTip.clone().project(app.camera);
      let minCol = Math.abs(qP.x - qE.x), shaftBodyClr = 9.0, ovlPen = 0;
      for (const sh of shields) {
        const qA = new THREE.Vector3(sh.x, 1.15, sh.z).project(app.camera);
        for (const hy of [0.15, 0.65, 1.15, 1.65]) {
          const qH = new THREE.Vector3(sh.x, hy, sh.z).project(app.camera);
          shaftBodyClr = Math.min(shaftBodyClr, distSeg2(qH, qB, qE));
        }
        const cTip = Math.abs(qE.x - qA.x), cTgt = Math.abs(qT.x - qA.x), cPol = Math.abs(qP.x - qA.x);
        minCol = Math.min(minCol, cTip, cTgt, cPol);
        if (shaftBodyClr < 0.20) ovlPen += (0.20 - shaftBodyClr) * 65.0;
        if (cTip < 0.24) ovlPen += (0.24 - cTip) * 40.0;
        if (cPol < 0.20) ovlPen += (0.20 - cPol) * 28.0;
      }
      const sc = Math.min(0.45, shaftBodyClr) * 4.5 + minCol * 2.4 - ovlPen;
      if (sc > bestClr) { bestClr = sc; bestDir = d; }
    }
  }
  fitPointsCamera(app, THREE, pts, bestDir, 0.80, 0.74, 2.95);
  app.controls.update(); hideCrowdInInset(app, THREE, all, keepActors, true);
  app.overlay.setFocusIds(focus, true); app.overlay.setFxFocusIds?.(focus);
  app.overlay.setInsetCue?.({ segs: [
    { a: sBase, b: sTip, color: 0x38bdf8, radius: 0.025, opacity: 0.48 },
    { a: sBase, b: sTip, color: 0xfef08a, radius: 0.013, opacity: 0.96 },
  ] });
}

export function snapSquadCircleCam(app, THREE, frame) {
  const fighters = (frame?.fighters || []).filter(f => f.phase !== 'Dead');
  const survs = fighters.filter(f => f.faction === 'Survivor');
  const cS = centroidOf(survs.length ? survs : fighters);
  const pts = [];
  for (const s of survs) addFighterBounds(THREE, pts, s, 0.45);
  const isOpening = (frame?.tick ?? 0) <= 20;
  for (const z of fighters) if (z.faction !== 'Survivor') pts.push(new THREE.Vector3(z.x, 0.04, z.z), new THREE.Vector3(z.x, 1.65, z.z));
  if (isOpening) {
    // Wide F8 opening ring establishing all 360° attackers with generous bottom margin
    for (let i = 0; i < 8; i++) { const a = (i / 8) * Math.PI * 2; pts.push(new THREE.Vector3(cS.x + Math.cos(a) * 5.5, 0.35, cS.z + Math.sin(a) * 5.5)); }
    fitPointsCamera(app, THREE, pts, new THREE.Vector3(0.52, 0.98, 0.54).normalize(), 0.74, 0.68, 9.6);
  } else {
    // Tight engaged perimeter fit (F78, F92, F116) so the fighting cluster fills ~65% of the tile!
    fitPointsCamera(app, THREE, pts, new THREE.Vector3(0.56, 0.86, 0.58).normalize(), 0.84, 0.78, 4.8);
  }
  app.overlay.setFocusIds(null);
}

function findFlankTrio(frame, allowFallback = false) {
  const all = frame?.fighters || [];
  const byId = new Map(all.map(f => [f.id, f]));
  const hitEvs = (frame?.recentEvents || []).filter(e =>
    (e.kind === 'TraceHit' || e.kind === 'Knockdown' || e.kind === 'StaggerHeavy') && e.attackerId >= 0 && e.defenderId >= 0
  );
  const ev = hitEvs.find(e => {
    const d = byId.get(e.defenderId);
    return d && d.engagedTargetId >= 0 && d.engagedTargetId !== e.attackerId;
  }) || hitEvs.find(e => {
    const a = byId.get(e.attackerId), d = byId.get(e.defenderId);
    if (!a || !d) return false;
    const dx = a.x - d.x, dz = a.z - d.z, len = Math.max(0.05, Math.hypot(dx, dz));
    const yr = (d.yawDeg || 0) * Math.PI / 180;
    return ((dx / len) * Math.sin(yr) + (dz / len) * Math.cos(yr)) < 0.35;
  }) || (allowFallback ? hitEvs[0] : null);
  const att = (ev && byId.get(ev.attackerId)) || (allowFallback ? all[0] : null);
  const def = (ev && byId.get(ev.defenderId)) || (allowFallback ? all[1] : null);
  if (!att || !def) return null;
  let ally = def.engagedTargetId >= 0 && def.engagedTargetId !== att.id ? byId.get(def.engagedTargetId) : null;
  if (!ally || ally.phase === 'Dead' || Math.hypot(ally.x - def.x, ally.z - def.z) > 3.2) {
    ally = all.filter(f => f.faction === att.faction && f.id !== att.id && f.phase !== 'Dead' && Math.hypot(f.x - def.x, f.z - def.z) < 3.2)
      .sort((a, b) => Math.hypot(a.x - def.x, a.z - def.z) - Math.hypot(b.x - def.x, b.z - def.z))[0] || null;
  }
  const trio = [att, def, ...(ally ? [ally] : [])];
  const contact = (ev && Number.isFinite(ev.contactX) && Number.isFinite(ev.contactZ))
    ? { x: ev.contactX, y: Number.isFinite(ev.contactY) ? ev.contactY : 1.08, z: ev.contactZ }
    : { x: (att.x + def.x) * 0.5, y: 1.08, z: (att.z + def.z) * 0.5 };
  return { att, def, ally, trio, contact };
}

function pickBroadsideDir(THREE, trio, contact, spreadSrc, elevY) {
  const c = centroidOf(trio), horiz = Math.sqrt(Math.max(0.1, 1 - elevY * elevY));
  let best = new THREE.Vector3(horiz, elevY, 0).normalize(), bestScore = -1e9;
  for (let k = 0; k < 12; k++) {
    const a = (k / 12) * Math.PI * 2;
    const cand = new THREE.Vector3(Math.cos(a) * horiz, elevY, Math.sin(a) * horiz).normalize();
    const viewR = new THREE.Vector3(-cand.z, 0, cand.x).normalize();
    const camH = new THREE.Vector3(cand.x, 0, cand.z).normalize();
    const ss = trio.map(f => (f.x - c.x) * viewR.x + (f.z - c.z) * viewR.z);
    let minSep = 9.0, occPen = 0;
    for (let i = 0; i < ss.length; i++) for (let j = i + 1; j < ss.length; j++) minSep = Math.min(minSep, Math.abs(ss[i] - ss[j]));
    for (const f of trio) {
      if ((f.x - contact.x) * camH.x + (f.z - contact.z) * camH.z > 0.25 && Math.abs((f.x - contact.x) * viewR.x + (f.z - contact.z) * viewR.z) < 0.48) occPen += 1.8;
    }
    let spread = 0;
    if (spreadSrc && spreadSrc.length) {
      const allS = spreadSrc.map(f => (f.x - c.x) * viewR.x + (f.z - c.z) * viewR.z);
      spread = Math.max(...allS) - Math.min(...allS);
      for (const f of spreadSrc) {
        if (!trio.includes(f) && (f.x - contact.x) * camH.x + (f.z - contact.z) * camH.z > 0.35 && Math.abs((f.x - contact.x) * viewR.x + (f.z - contact.z) * viewR.z) < 0.55) occPen += 0.9;
      }
    }
    const score = minSep * 2.4 + spread * 0.35 - occPen;
    if (score > bestScore) { bestScore = score; best = cand; }
  }
  return best;
}

export function snapSquadBrawlCam(app, THREE, frame) {
  const fighters = (frame?.fighters || []).filter(f => f.phase !== 'Dead');
  const src = fighters.length ? fighters : (frame?.fighters || []);
  const survs = src.filter(f => f.faction === 'Survivor');
  const foes = src.filter(f => f.faction !== 'Survivor');
  const { fx, fz } = getFormationForward(survs, foes);
  const rx = -fz, rz = fx;
  const pts = [];
  for (const f of src) addFighterBounds(THREE, pts, f, 0.55);
  if (!pts.length) pts.push(new THREE.Vector3(0, 0.9, 0));
  const isEndgame = src.length >= 2 && src.length <= 5 && (foes.length === 1 || survs.length === 1);
  if (typeof window !== 'undefined') window.__fadeBrawlSlotRings = isEndgame;
  const flank = !isEndgame ? findFlankTrio(frame, false) : null;
  let dir = new THREE.Vector3(rx * 0.86 - fx * 0.24, 0.62, rz * 0.86 - fz * 0.24).normalize();
  let activeFocus = null;
  if (flank) {
    dir = pickBroadsideDir(THREE, flank.trio, flank.contact, src, 0.62);
  } else if (isEndgame) {
    const solved = solveLateBrawlDir(app, THREE, src, foes, survs);
    dir = solved.dir;
    activeFocus = solved.activeFocusIds;
  }
  fitPointsCamera(app, THREE, pts, dir, 0.78, 0.72, isEndgame ? 5.5 : 6.2);
  app.overlay.setAllCapsulesHidden?.(isEndgame);
  app.overlay.setFocusIds(activeFocus, false);
}

export function snapSquadBrawlClashInset(app, THREE, frame) {
  const fighters = frame?.fighters || [];
  const evs = frame?.recentEvents || [];
  const ev = evs.find(e => e.kind === 'Parried' && e.attackerId >= 0 && e.defenderId >= 0)
    || evs.find(e => e.kind === 'Blocked' && e.attackerId >= 0 && e.defenderId >= 0)
    || evs.find(e => e.kind === 'TraceHit' && e.attackerId >= 0 && e.defenderId >= 0);
  const att = (ev && fighters.find(f => f.id === ev.attackerId)) || fighters[0];
  const def = (ev && fighters.find(f => f.id === ev.defenderId)) || fighters[1];
  if (!att || !def) return;
  const getWepSeg = f => {
    const rec = app.actors?.get(f.id);
    const live = rec?.weaponHandle ? app.weapons?.sampleLiveWorldSegment?.(rec.weaponHandle, f.activeClip) : null;
    if (live?.base && live?.tip) return { a: live.base.clone(), b: live.tip.clone(), hand: rec.weaponHandle.rHand?.getWorldPosition(new THREE.Vector3()) || live.base.clone() };
    if (f.hasBladeTrace) return { a: new THREE.Vector3(f.bladeBaseX, f.bladeBaseY, f.bladeBaseZ), b: new THREE.Vector3(f.bladeTipX, f.bladeTipY, f.bladeTipZ), hand: new THREE.Vector3(f.bladeBaseX, f.bladeBaseY, f.bladeBaseZ) };
    const rad = (f.yawDeg || 0) * Math.PI / 180;
    const h = new THREE.Vector3(f.x + Math.sin(rad) * 0.25, 1.15, f.z + Math.cos(rad) * 0.25);
    return { a: h.clone(), b: h.clone().add(new THREE.Vector3(Math.sin(rad) * 0.72, 0.08, Math.cos(rad) * 0.72)), hand: h };
  };
  const segA = getWepSeg(att), segD = getWepSeg(def);
  // Find exact closest crossing midpoint between the two parrying blades so the cyan/white spark sits ON the crossing!
  const u = segA.b.clone().sub(segA.a), v = segD.b.clone().sub(segD.a), w0 = segA.a.clone().sub(segD.a);
  const a = u.dot(u), b = u.dot(v), c = v.dot(v), d = u.dot(w0), e = v.dot(w0), denom = a * c - b * b;
  const sc = denom > 1e-5 ? Math.max(0, Math.min(1, (b * e - c * d) / denom)) : 0.65;
  const tc = denom > 1e-5 ? Math.max(0, Math.min(1, (a * e - b * d) / denom)) : 0.65;
  const pA = segA.a.clone().addScaledVector(u, sc), pD = segD.a.clone().addScaledVector(v, tc);
  const crossMid = pA.distanceTo(pD) < 0.85 ? pA.clone().lerp(pD, 0.5) : null;
  const parryPt = crossMid || ((ev && Number.isFinite(ev.contactY) && ev.contactY > 0.1)
    ? new THREE.Vector3(ev.contactX || 0, ev.contactY, ev.contactZ || 0)
    : segA.b.clone().lerp(segD.b, 0.5));
  const dx = def.x - att.x, dz = def.z - att.z, len = Math.max(0.1, Math.hypot(dx, dz));
  const dir = new THREE.Vector3((-dz / len) * 0.90, 0.42, (dx / len) * 0.90).normalize();
  const checkPts = [
    parryPt, segA.a, segA.b, segA.hand, segD.a, segD.b, segD.hand,
    new THREE.Vector3(att.x, 1.55, att.z), new THREE.Vector3(att.x, 0.65, att.z),
    new THREE.Vector3(def.x, 1.55, def.z), new THREE.Vector3(def.x, 0.65, def.z),
  ];
  let dist = 2.4;
  for (let it = 0; it < 6; it++) {
    app.controls.target.copy(parryPt); app.camera.position.copy(parryPt).addScaledVector(dir, dist);
    app.camera.lookAt(parryPt); app.camera.updateMatrixWorld(true);
    let maxNdc = 0; const camFwd = dir.clone().negate();
    for (const p of checkPts) {
      const inFront = p.clone().sub(app.camera.position).dot(camFwd) > 0.2, q = p.clone().project(app.camera);
      maxNdc = Math.max(maxNdc, !inFront ? 2.0 : Math.max(Math.abs(q.x), Math.abs(q.y)));
    }
    if (maxNdc <= 0.80) break;
    dist *= Math.min(1.8, maxNdc / 0.72);
  }
  app.controls.target.copy(parryPt); app.camera.position.copy(parryPt).addScaledVector(dir, dist); app.controls.update();
  const focus = new Set([att.id, def.id]);
  hideCrowdInInset(app, THREE, fighters, focus, true);
  app.overlay.setFocusIds(focus, true); app.overlay.setFxFocusIds?.(focus);
  // Render ultra-faint sweep trails (opacity 0.14) with slim clash guides stopping 9cm short of parryPt!
  const mkClash = (seg, hist, col, ribCol) => {
    const lenB = Math.max(0.55, seg.a.distanceTo(seg.b)), dirC = parryPt.clone().sub(seg.hand);
    if (dirC.lengthSq() < 1e-4) dirC.copy(seg.b).sub(seg.a);
    dirC.normalize();
    const clashA = seg.hand.clone(), stopDist = Math.max(0.18, clashA.distanceTo(parryPt) - 0.09);
    const clashStop = clashA.clone().addScaledVector(dirC, stopDist), clashTip = clashA.clone().addScaledVector(dirC, Math.max(lenB, clashA.distanceTo(parryPt) + 0.10));
    const ribs = [{ a0: clashA, a1: clashTip, b0: seg.a, b1: seg.b, color: ribCol, edgeColor: col, opacity: 0.14 }];
    if (hist?.prev?.base && hist?.prev?.tip && hist.prev.tip.distanceTo(seg.b) < 2.2) {
      ribs.push({ a0: hist.prev.base.clone(), a1: hist.prev.tip.clone(), b0: clashA, b1: clashTip, color: ribCol, edgeColor: col, opacity: 0.09 });
    }
    return { ribs, segs: [{ a: clashA, b: clashStop, color: col, radius: 0.008, opacity: 0.68 }] };
  };
  const hA = app.overlay.getWeaponHistory?.(att.id), hD = app.overlay.getWeaponHistory?.(def.id);
  const cA = mkClash(segA, hA, 0xfef08a, 0xfbbf24), cD = mkClash(segD, hD, 0x7dd3fc, 0x38bdf8);
  app.overlay.setInsetCue?.({
    parryPt,
    ribbons: [...cA.ribs, ...cD.ribs],
    segs: [...cA.segs, ...cD.segs],
  });
}

export function snapSquadBrawlFlankInset(app, THREE, frame) {
  const fighters = frame?.fighters || [];
  const ft = findFlankTrio(frame, true);
  if (!ft) return;
  const { att, def, trio, contact } = ft;
  const focus = new Set(trio.map(f => f.id));
  const pts = [];
  for (const f of trio) addFighterBounds(THREE, pts, f, 0.28, false);
  // High overhead-oblique (~62°, elevY=0.88) looking cleanly down across the 3-fighter triangle so ALL 3 torsos,
  // shoulders, striking flank weapon & yellow impact marker have 0% foreground backpack/torso occlusion!
  const elevY = 0.88, horiz = Math.sqrt(1 - elevY * elevY);
  const torsos = trio.map(f => new THREE.Vector3(f.x, 1.05, f.z));
  const contactPt = new THREE.Vector3(contact.x, contact.y ?? 1.08, contact.z);
  let bestDir = pickBroadsideDir(THREE, trio, contact, null, elevY), bestScore = -1e9;
  for (let k = 0; k < 24; k++) {
    const a = (k / 24) * Math.PI * 2;
    const cand = new THREE.Vector3(Math.cos(a) * horiz, elevY, Math.sin(a) * horiz).normalize();
    fitPointsCamera(app, THREE, pts, cand, 0.80, 0.74, 2.65);
    const qs = torsos.map(p => p.clone().project(app.camera));
    const qC = contactPt.clone().project(app.camera);
    const camH = new THREE.Vector3(cand.x, 0, cand.z).normalize();
    let minGap2D = 9.0, minGapX = 9.0, occ = 0;
    for (let i = 0; i < qs.length; i++) for (let j = i + 1; j < qs.length; j++) {
      minGap2D = Math.min(minGap2D, Math.hypot(qs[i].x - qs[j].x, qs[i].y - qs[j].y));
      minGapX = Math.min(minGapX, Math.abs(qs[i].x - qs[j].x));
    }
    for (const f of trio) {
      const towardCam = (f.x - contact.x) * camH.x + (f.z - contact.z) * camH.z;
      const qB = new THREE.Vector3(f.x, 1.28, f.z).project(app.camera);
      if (towardCam > 0.04 && Math.hypot(qB.x - qC.x, qB.y - qC.y) < 0.28) occ += 2.5;
    }
    const sc = minGap2D * 1.40 + minGapX * 0.70 - occ;
    if (sc > bestScore) { bestScore = sc; bestDir = cand; }
  }
  fitPointsCamera(app, THREE, pts, bestDir, 0.80, 0.74, 2.65);
  app.controls.update();
  hideCrowdInInset(app, THREE, fighters, focus, true);
  app.overlay.setFocusIds(focus, true);
  app.overlay.setFxFocusIds?.(focus);
  app.overlay.setFlankHighlight?.(def, att);
}

export function snapSquadCircleKickInset(app, THREE, frame) {
  const fighters = frame?.fighters || [];
  const kicker = fighters.find(f => f.activeClip === 'UAL_Kick' || f.activeClip === 'KI_Kick_R1' || f.isShove) || fighters.find(f => f.faction === 'Survivor') || fighters[0];
  if (!kicker) return;
  const foe = fighters.filter(f => f.faction !== kicker.faction && f.phase !== 'Dead').sort((a, b) => Math.hypot(a.x - kicker.x, a.z - kicker.z) - Math.hypot(b.x - kicker.x, b.z - kicker.z))[0];
  const pts = [], focus = new Set([kicker.id]);
  addFighterBounds(THREE, pts, kicker, 0.28, false);
  if (foe && Math.hypot(foe.x - kicker.x, foe.z - kicker.z) < 3.2) { focus.add(foe.id); addFighterBounds(THREE, pts, foe, 0.28, false); }
  const dx = foe ? (foe.x - kicker.x) : Math.sin((kicker.yawDeg || 0) * Math.PI / 180), dz = foe ? (foe.z - kicker.z) : Math.cos((kicker.yawDeg || 0) * Math.PI / 180);
  const len = Math.max(0.1, Math.hypot(dx, dz)), rx = -dz / len, rz = dx / len;
  fitPointsCamera(app, THREE, pts, new THREE.Vector3(rx * 0.90, 0.36, rz * 0.90).normalize(), 0.80, 0.74, 2.35);
  app.overlay.setFocusIds(focus, true);
}

export function snapSquadCircleKdInset(app, THREE, frame) {
  const fighters = frame?.fighters || [], evs = frame?.recentEvents || [], tick = frame?.tick ?? 0;
  const byId = new Map(fighters.map(f => [f.id, f]));
  const kdEv = evs.find(e => e.kind === 'Knockdown' && e.defenderId >= 0);
  if (typeof window !== 'undefined' && (window.__circleKdScenario !== app.scenario || tick < (window.__circleKdTick ?? 1e9))) {
    window.__circleKdTargetId = null; window.__circleKdAttackerId = null; window.__circleKdDir = null;
  }
  if (kdEv && typeof window !== 'undefined') {
    window.__circleKdTargetId = kdEv.defenderId; window.__circleKdAttackerId = kdEv.attackerId;
    window.__circleKdScenario = app.scenario; window.__circleKdTick = tick;
  }
  const lockedDefId = typeof window !== 'undefined' ? window.__circleKdTargetId : null, lockedAttId = typeof window !== 'undefined' ? window.__circleKdAttackerId : null;
  const def = (kdEv && byId.get(kdEv.defenderId)) || (lockedDefId != null && byId.get(lockedDefId))
    || fighters.find(f => f.faction !== 'Survivor' && (f.phase === 'Down' || f.phase === 'Dead')) || fighters.find(f => f.faction !== 'Survivor');
  const att = (kdEv && kdEv.attackerId >= 0 && byId.get(kdEv.attackerId)) || (lockedAttId != null && byId.get(lockedAttId))
    || (def && fighters.filter(f => f.faction === 'Survivor').sort((a, b) => Math.hypot(a.x - def.x, a.z - def.z) - Math.hypot(b.x - def.x, b.z - def.z))[0]);
  if (!def) return;
  const focus = new Set([def.id, ...(att ? [att.id] : [])]);
  const pts = [new THREE.Vector3(def.x - 0.55, 0.02, def.z - 0.55), new THREE.Vector3(def.x + 0.55, 0.02, def.z + 0.55), new THREE.Vector3(def.x, 1.48, def.z)];
  if (att) addFighterBounds(THREE, pts, att, 0.28, false);
  let dir;
  if (typeof window !== 'undefined' && window.__circleKdDir && !kdEv) {
    dir = new THREE.Vector3(window.__circleKdDir.x, window.__circleKdDir.y, window.__circleKdDir.z).normalize();
  } else {
    const dx = att ? (def.x - att.x) : 1, dz = att ? (def.z - att.z) : 0, len = Math.max(0.1, Math.hypot(dx, dz));
    dir = new THREE.Vector3((-dz / len) * 0.92, 0.34, (dx / len) * 0.92).normalize();
    if (typeof window !== 'undefined') window.__circleKdDir = { x: dir.x, y: dir.y, z: dir.z };
  }
  fitPointsCamera(app, THREE, pts, dir, 0.80, 0.74, 2.55);
  app.controls.update(); hideCrowdInInset(app, THREE, fighters, focus, true); app.overlay.setFocusIds(focus, true);
  if (!kdEv) {
    // Grounded floor-contact ring at y=0.06m squarely around the lying fighter's body (zero airborne rings in mid-air!)
    const segs = [];
    for (let k = 0; k < 10; k++) {
      const a0 = (k / 10) * Math.PI * 2, a1 = ((k + 1) / 10) * Math.PI * 2;
      segs.push({ a: new THREE.Vector3(def.x + Math.cos(a0) * 0.42, 0.06, def.z + Math.sin(a0) * 0.42), b: new THREE.Vector3(def.x + Math.cos(a1) * 0.42, 0.06, def.z + Math.sin(a1) * 0.42), color: 0xfbbf24, radius: 0.014, opacity: 0.88 });
    }
    app.overlay.setInsetCue?.({ segs });
  }
}
