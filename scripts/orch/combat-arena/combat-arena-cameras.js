/* combat-arena-cameras.js - Deterministic audit, duel, side, and choke camera presets
   with continuous single-scale duel framing, guard-cheek separation, full-body + PiP insets,
   occlusion-scored choke views, and close-up choke wall floor-footprint toggling. */
import {
  snapDynamicChokeBlast, snapChokeProjInset, snapChokeHitInset, snapChokeRecoveryZoom,
  snapDuelBlockInset, snapDuelCounterInset, snapPeakDriftInset, snapSledgeTop34Inset,
  snapKatanaApproachInset, snapChokeBlastEdgeInset
} from './combat-arena-insets.js';
import {
  snapSquadPhalanxCam, snapSquadPhalanxRanksInset, snapSquadR2PoleInset, snapSquadCircleCam, snapSquadCircleKickInset, snapSquadCircleKdInset,
  snapSquadBrawlCam, snapSquadBrawlClashInset, snapSquadBrawlFlankInset
} from './combat-formation-cameras.js';
import { createMountedRigManager } from './combat-mounted-rigs.js';
import {
  snapMountedHorseCam, snapMountedMotoCam, snapMountedCarCam, snapMountedOverviewCam,
  snapMountedImpactInset, snapCarWindowCam, snapCarWindowInset, snapCarWindowSweepInset, snapCarWindowReturnInset, snapDrivebyJeepCam, snapDrivebyAimInset
} from './combat-mounted-cameras.js';
import { createElevationStageManager } from './combat-elevation-stage.js';
import {
  snapProneOverviewCam, snapProneMuzzleInset, snapProneTargetInset, snapRooftopOverviewCam, snapRooftopParapetInset, snapRooftopMuzzleInset
} from './combat-elevation-cameras.js';
import {
  syncGrabPartner, snapGrabContactInset, snapSquadCircleFacingsInset, snapSquadCircleStaggerInset, snapSledgeFloorInset, hideTransientAuditPartner, alignAndMeasureProjectileDrift, snapSquadBrawlActiveInset, snapSquadBrawlHitInset
} from './combat-audit-insets.js';

function recomputePostPoseDrift(app, THREE, frame) {
  const hasSpecial = (frame?.carriers?.length || 0) > 0 || (frame?.platforms?.length || 0) > 0;
  if (!hasSpecial || !frame?.fighters?.length) return;
  const scen = app.scenario || '';
  const tick = frame.tick ?? -1;
  if (app._postDriftScen !== scen || tick < (app._postDriftLastTick ?? -1)) {
    app._postDriftScen = scen;
    app._postDriftLastTick = -1;
    app._postDriftSamples = 0;
    app._postDriftSum = 0;
    app._postDriftMax = 0;
    app._postDriftPeak = null;
  }
  if (tick === app._postDriftLastTick) return;
  app._postDriftLastTick = tick;
  for (const f of frame.fighters) {
    const isCouched = Boolean(f.lanceCouched) || f.mountedAttackMode === 'CouchedLance';
    if (!f.hasBladeTrace || (f.phase !== 'Release' && !isCouched)) continue;
    const rec = app.actors?.get(f.id);
    const liveSeg = rec?.weaponHandle ? app.weapons?.sampleLiveWorldSegment(rec.weaponHandle, f.activeClip) : null;
    if (!liveSeg) continue;
    app.overlay?.syncLiveTip?.(f.id, liveSeg);
    const d = liveSeg.tip.distanceTo(new THREE.Vector3(f.bladeTipX, f.bladeTipY, f.bladeTipZ));
    if (!Number.isFinite(d)) continue;
    app._postDriftSamples++;
    app._postDriftSum += d;
    if (d > app._postDriftMax) {
      app._postDriftMax = d;
      app._postDriftPeak = { tick, fighterId: f.id, fighter: f.name, clip: f.activeClip, driftM: +d.toFixed(4) };
    }
  }
  app.liveDriftSamples = app._postDriftSamples;
  app.liveDriftSumM = app._postDriftSum;
  app.liveDriftMaxM = app._postDriftMax;
  app.liveDriftPeakInfo = app._postDriftPeak;
}

function syncMountedScene(app, THREE, frame) {
  const T = THREE || app._THREE;
  if (!T) return;
  app._THREE = T;
  if ((frame?.carriers?.length || 0) > 0) {
    if (!app.mountedRigs) app.mountedRigs = createMountedRigManager(T, app.scene, app.loader);
    app.mountedRigs.syncFrame(app, frame);
  } else if (app.mountedRigs) {
    app.mountedRigs.clear();
  }
  if (!app.elevationStage) app.elevationStage = createElevationStageManager(T, app.scene);
  app.elevationStage.syncFrame(app, frame);
  recomputePostPoseDrift(app, T, frame);
  alignAndMeasureProjectileDrift(app, T, frame);
}

export function computeFocusCenter(frame) {
  const alive = (frame?.fighters || []).filter(f => f.phase !== 'Dead');
  const src = alive.length ? alive : (frame?.fighters || []);
  if (!src.length) return { cx: 0, cz: 0, span: 3.0 };
  let minX = 1e9, maxX = -1e9, minZ = 1e9, maxZ = -1e9;
  for (const f of src) {
    if (f.x < minX) minX = f.x; if (f.x > maxX) maxX = f.x;
    if (f.z < minZ) minZ = f.z; if (f.z > maxZ) maxZ = f.z;
  }
  return {
    cx: 0.5 * (minX + maxX),
    cz: 0.5 * (minZ + maxZ),
    span: Math.max(2.6, Math.hypot(maxX - minX, maxZ - minZ))
  };
}

function snapCloseupAudit(app, THREE, frame, cx, cz) {
  const f0 = frame?.fighters?.[0];
  const fx = f0 ? f0.x : cx, fz = f0 ? f0.z : cz;
  const activeName = app.auditOverrideClip || f0?.activeClip || '';
  const isGroundClip = /knockdown|death|down|kipup/i.test(activeName);
  const isZombieLunge = /^ZF_Attack_Lunge/i.test(activeName);
  const isZombieGrab = /^ZF_Grab_Bite$/i.test(activeName);
  const isHeavyKatana = /^UAL_Sword_Heavy_A$/i.test(activeName);
  const isSlashR1 = /^KI_1H_Slash_R1$/i.test(activeName);
  const isParryLoop = /^KI_1H_Parry/i.test(activeName);
  const isFireAxe = /^KI_2H_Swing_1$/i.test(activeName);

  if (isGroundClip) {
    app.controls.target.set(fx, 0.62, fz);
    app.camera.position.set(fx + 2.25, 1.52, fz + 2.65);
  } else if (f0?.weapon === 'Polearm') {
    app.controls.target.set(fx + 0.14, 0.86, fz + 0.18);
    app.camera.position.set(fx + 2.65, 1.56, fz + 3.12);
  } else if (f0?.weapon === 'Bow') {
    app.controls.target.set(fx + 0.10, 1.06, fz);
    app.camera.position.set(fx + 2.25, 1.52, fz + 3.05);
  } else if (f0?.weapon === 'Rifle') {
    // Full-body left support-hand (-Z) primary view with clear floor margin below both boots (shoeY=-0.76, headTopY=+0.63);
    // tight upper-body support grip detail is shown in the top-right 'Grip' PiP inset (audit_rifle_grip)!
    app.controls.target.set(fx + 0.02, 0.88, fz);
    app.camera.position.set(fx + 1.05, 1.38, fz - 3.15);
  } else if (f0?.weapon === 'Grenade') {
    app.controls.target.set(fx + 0.15, 0.84, fz - 0.05);
    app.camera.position.set(fx + 0.35, 1.10, fz - 2.55);
  } else if (isZombieLunge) {
    app.controls.target.set(fx + 0.05, 0.88, fz);
    app.camera.position.set(fx + 2.95, 1.45, fz - 1.05);
  } else if (isZombieGrab) {
    // Keep paired blue-shirted survivor victim visible at the EXACT same grab-bite pose in BOTH T7 main view & inset,
    // framed broadside-front shifted gently lower-right so BOTH bodies sit 100% clear of the tl 'Grab Contact' inset!
    const g = syncGrabPartner(app, THREE, frame);
    const dir = new THREE.Vector3(g.side.x * 0.78 + g.fwd.x * 0.56, 0.24, g.side.z * 0.78 + g.fwd.z * 0.56).normalize();
    const camRight = new THREE.Vector3(-dir.x, 0, -dir.z).cross(new THREE.Vector3(0, 1, 0)).normalize();
    const mid = new THREE.Vector3(g.zx + g.fwd.x * 0.22, 0.92, g.zz + g.fwd.z * 0.22);
    const tgt = mid.clone().addScaledVector(camRight, -0.34);
    app.controls.target.copy(tgt);
    app.camera.position.copy(tgt).addScaledVector(dir, 3.15);
  } else if (isHeavyKatana) {
    // Open front-left 3/4 view (C6 verified: d(lP,blade)=78px, d(lP,rP)=81px, blade=151px, faceCos=-0.57, tr inset 100% clear!):
    // cleanly separates the free counterbalance left hand from the right sword hand & gleaming katana blade!
    app.controls.target.set(fx - 0.25, 0.76, fz + 0.05);
    app.camera.position.set(fx - 0.55, 1.35, fz + 2.90);
  } else if (isSlashR1) {
    // Orbited +48° front-right 3/4 view (az≈71°, Blade Grip inset untouched!) exposing full broad silver blade face, crossguard & tip!
    app.controls.target.set(fx + 0.16, 0.88, fz + 0.08);
    app.camera.position.set(fx + 0.94, 1.12, fz + 2.80);
  } else if (isParryLoop) {
    // Sword-hand side (+Z, az=80°) separating guard/knuckles from lower face/jaw by 42px (rH-Head=52px, len=126px, shoeY=-0.78)!
    app.controls.target.set(fx + 0.15, 0.96, fz + 0.10);
    app.camera.position.set(fx + 0.56, 1.75, fz + 3.15);
  } else if (isFireAxe) {
    app.controls.target.set(fx + 0.35, 0.88, fz);
    app.camera.position.set(fx + 1.85, 1.65, fz - 2.45);
  } else {
    app.controls.target.set(fx, 0.96, fz);
    app.camera.position.set(fx + 1.98, 1.48, fz + 2.38);
  }
  app.overlay.setFocusIds(null);
}

function snapChokeCloseups(app, THREE, frame) {
  const fighters = frame?.fighters || [];
  const actor0 = fighters[0] || { id: 1, x: -0.98, z: -0.35, faction: 'Survivor' };
  const isWindup = app.camPreset === 'choke_windup';
  const enemies = fighters
    .filter(f => f.faction !== actor0.faction && f.phase !== 'Dead' && (isWindup || f.phase !== 'Down'))
    .sort((a, b) => Math.hypot(a.x - actor0.x, a.z - actor0.z) - Math.hypot(b.x - actor0.x, b.z - actor0.z));
  const nearE = enemies[0] || fighters.find(f => f.faction !== actor0.faction && f.phase !== 'Dead') || { x: actor0.x + 0.2, z: actor0.z + 1.0 };
  const focus = new Set([actor0.id]);
  if (nearE.id !== undefined) focus.add(nearE.id);
  if (isWindup && enemies[1]?.id !== undefined) focus.add(enemies[1].id);

  const tx = isWindup ? (actor0.x * 0.62 + nearE.x * 0.38) : (actor0.x * 0.55 + nearE.x * 0.45);
  const tz = isWindup ? (actor0.z * 0.62 + nearE.z * 0.38) : (actor0.z * 0.55 + nearE.z * 0.45);
  const goalPts = isWindup
    ? [
      new THREE.Vector3(actor0.x, 1.15, actor0.z),
      new THREE.Vector3(actor0.x - 0.35, 1.05, actor0.z - 0.25),
      new THREE.Vector3(nearE.x, 1.05, nearE.z)
    ]
    : [
      new THREE.Vector3(actor0.x, 0.95, actor0.z + 0.32),
      new THREE.Vector3(nearE.x, 1.05, nearE.z)
    ];

  const candidates = isWindup
    ? [
      [tx - 2.3, 3.2, tz - 2.5], // Open defenders'-side weapon-shoulder oblique (~43°)
      [tx + 2.4, 3.5, tz - 2.5], // Opposite defenders'-side oblique
      [tx - 3.0, 4.2, tz - 1.8],
      [tx + 3.0, 4.4, tz - 2.0]
    ]
    : [
      [tx + 3.2, 5.2, tz - 2.4],
      [tx + 3.8, 5.4, tz - 0.6],
      [tx - 3.0, 5.3, tz - 2.5],
      [tx + 3.4, 5.6, tz + 1.8],
      [tx - 3.4, 5.6, tz + 1.8],
      [tx + 4.4, 7.6, tz + 4.4]
    ];

  const rayBlocked = (camPos, goalPt) => {
    const seg = goalPt.clone().sub(camPos);
    const len2 = Math.max(1e-4, seg.lengthSq());
    for (const o of fighters) {
      if (focus.has(o.id) || o.phase === 'Dead') continue;
      const oPt = new THREE.Vector3(o.x, o.phase === 'Down' ? 0.35 : 1.05, o.z);
      const t = oPt.clone().sub(camPos).dot(seg) / len2;
      if (t <= 0.05 || t >= 0.94) continue;
      if (camPos.clone().addScaledVector(seg, t).distanceTo(oPt) < (o.phase === 'Down' ? 0.45 : 0.60)) return true;
    }
    return false;
  };

  let bestCam = candidates[isWindup ? 0 : candidates.length - 1];
  for (const c of candidates) {
    const cv = new THREE.Vector3(c[0], c[1], c[2]);
    if (goalPts.every(gp => !rayBlocked(cv, gp))) { bestCam = c; break; }
  }
  app.controls.target.set(tx, isWindup ? 0.95 : 0.85, tz);
  app.camera.position.set(bestCam[0], bestCam[1], bestCam[2]);
  app.overlay.setFocusIds(focus);
}

function computeDuelBroadcastPose(alive, cx, cz, span, d) {
  const hasPole = alive.some(f => f.weapon === 'Polearm');
  const f0 = hasPole ? (alive.find(f => f.weapon === 'SwordAndShield') || alive[0]) : alive[0];
  const f1 = alive.find(f => f !== f0) || alive[1];
  const dx = f1.x - f0.x;
  const dz = f1.z - f0.z;
  const len = Math.max(0.1, Math.hypot(dx, dz));
  const px = -dz / len, pz = dx / len;
  const fx = dx / len, fz = dz / len;
  if (hasPole) {
    // ONE unified continuous camera scale across ALL 8 tiles (F62 through counter Recovery, zero zoom jump!):
    // dDuel=5.05, ty=0.84 keeps downward F71 polearm spearhead cleanly inside frame (lowTip ny=-0.813, +34px bottom margin!)
    // while keeping F63 block & F87-F89 counter full-silhouette crisp!
    const dDuel = Math.min(18, Math.max(5.05, span * 1.28));
    const ty = 0.84;
    const hD = dDuel * 0.834; // cos(33.5°)
    const camY = Math.max(3.37, ty + dDuel * 0.552); // sin(33.5°)
    // On counter Recovery finish (F91), orbit +36° toward the front-right weapon/shield side so both sword finish & shield face silhouette cleanly!
    const isRecFinish = f0.phase === 'Recovery';
    const pw = isRecFinish ? 0.47 : 0.90, fw = isRecFinish ? 0.88 : 0.43;
    return { tx: cx, ty, tz: cz, x: cx + (px * pw + fx * fw) * hD, y: camY, z: cz + (pz * pw + fz * fw) * hD };
  }
  // Katana vs Zombie: weapon-side behind-right (+0.68, -0.73) -> F19 windup 111px in front of pack, F24=84px, F28=69px
  const ty = 1.05;
  const distMul = 1.08;
  return {
    tx: cx, ty, tz: cz,
    x: cx + (px * 0.68 - fx * 0.73) * d * distMul,
    y: Math.max(2.35, d * 0.55),
    z: cz + (pz * 0.68 - fz * 0.73) * d * distMul
  };
}

function applyKatanaOverlayModes(app) {
  const clearKatanaContact = app.scenario === '1v1_katana_vs_zombie' && app.camPreset === 'katana_approach_inset';
  const hollowKatanaMain = app.scenario === '1v1_katana_vs_zombie' && app.camPreset === 'broadcast';
  app.overlay.setCombatMarksVisible?.(!clearKatanaContact);
  app.overlay.setHollowReticleMode?.(hollowKatanaMain);
  app.overlay.setHideHitTorsoCapsule?.(clearKatanaContact);
  app.overlay.setFadeHitTorsoCapsule?.(hollowKatanaMain);
}

export function snapArenaCamera(app, THREE, frame) {
  syncMountedScene(app, THREE, frame);
  const { cx, cz, span } = computeFocusCenter(frame);
  const d = Math.min(18, Math.max(4.2, span * 1.24));
  app.controls.target.set(cx, 1.05, cz);

  const isZombieAudit = app.camPreset === 'closeup' && frame?.fighters?.[0]?.faction === 'Zombie';
  if (app.auditZombieSideKey) app.auditZombieSideKey.intensity = isZombieAudit ? 0.95 : 0;
  if (app.auditZombieSideRim) app.auditZombieSideRim.intensity = isZombieAudit ? 0.80 : 0;

  // Render near choke walls as crisp floor footprints in close-up choke views (zero translucent washout over melee front!),
  // while preserving full tall 3D choke walls in overview tiles!
  const useFloorFootprintWalls = app.camPreset === 'choke_windup' || app.camPreset === 'choke_hit_inset'
    || app.camPreset === 'choke_kick' || app.camPreset === 'peak_drift_inset' || app.camPreset === 'choke_blast_edge_inset';
  app.overlay.setWallFootprintMode(useFloorFootprintWalls);
  const sweepDim = app.camPreset === 'duel_counter_inset' ? 0.06 : (app.camPreset === 'sledge_top34_inset' ? 0.08 : 1.0);
  app.overlay.setSweepDim(sweepDim);
  if (app.camPreset !== 'choke_blast_edge_inset') app.overlay.setEdgeTargetMarker(null);
  if (app.camPreset !== 'choke_blast_edge_inset' && app.camPreset !== 'sledge_floor_inset' && app.camPreset !== 'squad_brawl_active_inset') app.overlay.setAllCapsulesHidden?.(false);
  const activeAuditClip = app.auditOverrideClip || frame?.fighters?.[0]?.activeClip || '';
  const keepGrabPartner = app.camPreset === 'audit_grab_contact'
    || (app.camPreset === 'closeup' && /^ZF_Grab_Bite$/i.test(activeAuditClip));
  if (!keepGrabPartner && app.camPreset !== 'sledge_floor_inset') hideTransientAuditPartner(app);
  if (app._insetHiddenObjs?.length) {
    for (const o of app._insetHiddenObjs) o.visible = true;
    app._insetHiddenObjs.length = 0;
  }
  if (app._insetRestores?.length) {
    for (const fn of app._insetRestores) fn();
    app._insetRestores.length = 0;
  }
  if (app.camPreset !== 'squad_r2pole_inset' && app.camPreset !== 'squad_brawl_clash_inset' && app.camPreset !== 'duel_counter_inset' && app.camPreset !== 'squad_circle_facings_inset' && app.camPreset !== 'squad_circle_kd_inset' && app.camPreset !== 'katana_approach_inset' && app.camPreset !== 'rooftop_parapet_inset' && app.camPreset !== 'rooftop_muzzle_inset' && app.camPreset !== 'driveby_aim_inset') app.overlay.setInsetCue?.(null);
  const keepPhalanxR2 = app.camPreset === 'squad_phalanx' && typeof window !== 'undefined' && Array.isArray(window.__r2pMainFocusIds) && window.__r2pMainFocusIds.length > 0;
  if (!keepPhalanxR2 && app.camPreset !== 'squad_brawl_clash_inset' && app.camPreset !== 'squad_r2pole_inset' && app.camPreset !== 'squad_brawl_flank_inset' && app.camPreset !== 'squad_brawl_hit_inset' && app.camPreset !== 'squad_brawl_active_inset' && app.camPreset !== 'squad_circle_stagger_inset' && app.camPreset !== 'rooftop_muzzle_inset') app.overlay.setFxFocusIds?.(null);
  app.overlay.setProjBeamScale?.(app.camPreset === 'choke_proj_inset' ? 0.35 : 1.0);
  app.overlay.setHideAgedReticles?.(app.camPreset === 'choke_kick');
  applyKatanaOverlayModes(app);
  if (typeof window !== 'undefined' && app.camPreset !== 'squad_brawl' && app.camPreset !== 'squad_brawl_active_inset') window.__fadeBrawlSlotRings = false;
  if (app.camPreset !== 'squad_brawl_flank_inset' && app.camPreset !== 'squad_r2pole_inset') app.overlay.setFlankHighlight?.(null, null);

  if (app.camPreset === 'closeup') {
    snapCloseupAudit(app, THREE, frame, cx, cz);
  } else if (app.camPreset === 'audit_heavy_katana_grip') {
    const f0 = frame?.fighters?.[0], fx = f0 ? f0.x : cx, fz = f0 ? f0.z : cz;
    app.controls.target.set(fx - 0.54, 0.61, fz - 0.09); app.camera.position.set(fx - 0.86, 0.93, fz - 0.63); app.overlay.setFocusIds(null);
  } else if (app.camPreset === 'audit_shield_inner') {
    const f0 = frame?.fighters?.[0], fx = f0 ? f0.x : cx, fz = f0 ? f0.z : cz;
    app.controls.target.set(fx + 0.49, 0.96, fz - 0.08); app.camera.position.set(fx + 0.32, 1.02, fz + 0.50); app.overlay.setFocusIds(null);
  } else if (app.camPreset === 'audit_slash_blade') {
    const f0 = frame?.fighters?.[0], fx = f0 ? f0.x : cx, fz = f0 ? f0.z : cz;
    app.controls.target.set(fx + 0.56, 0.72, fz + 0.19); app.camera.position.set(fx + 0.86, 0.82, fz + 0.81); app.overlay.setFocusIds(null);
  } else if (app.camPreset === 'audit_polearm_grip') {
    // Oblique two-hand grip close-up framing BOTH left & right hands wrapping the wooden polearm shaft!
    const f0 = frame?.fighters?.[0], rec = f0 ? app.actors?.get(f0.id) : null;
    const fx = f0 ? f0.x : cx, fz = f0 ? f0.z : cz;
    const rP = new THREE.Vector3(fx - 0.18, 1.18, fz + 0.08), lP = new THREE.Vector3(fx + 0.18, 1.24, fz + 0.14);
    if (rec?.weaponHandle?.rHand) rec.weaponHandle.rHand.getWorldPosition(rP);
    if (rec?.weaponHandle?.lHand) rec.weaponHandle.lHand.getWorldPosition(lP);
    const mid = rP.clone().add(lP).multiplyScalar(0.5);
    const shaft = lP.clone().sub(rP); const span = Math.max(0.36, shaft.length());
    if (shaft.lengthSq() < 1e-4) shaft.set(1, 0, 0); shaft.normalize();
    const perp = new THREE.Vector3(0, 1, 0).cross(shaft); if (perp.lengthSq() < 1e-4) perp.set(0, 0, 1); perp.normalize();
    if (perp.z < 0) perp.negate();
    app.controls.target.copy(mid);
    app.camera.position.copy(mid).addScaledVector(perp, span * 1.48).addScaledVector(shaft, span * 0.24).add(new THREE.Vector3(0, 0.16, 0));
    app.overlay.setFocusIds(null);
  } else if (app.camPreset === 'audit_rifle_grip') {
    const f0 = frame?.fighters?.[0], fx = f0 ? f0.x : cx, fz = f0 ? f0.z : cz;
    app.controls.target.set(fx + 0.26, 1.47, fz + 0.04); app.camera.position.set(fx + 0.27, 1.52, fz - 0.53); app.overlay.setFocusIds(null);
  } else if (app.camPreset === 'audit_ar_grip') {
    const f0 = frame?.fighters?.[0], fx = f0 ? f0.x : cx, fz = f0 ? f0.z : cz;
    app.controls.target.set(fx + 0.44, 1.49, fz + 0.05); app.camera.position.set(fx + 0.56, 1.51, fz - 0.96); app.overlay.setFocusIds(null);
  } else if (app.camPreset === 'audit_pistol_grip') {
    const f0 = frame?.fighters?.[0], rec = f0 ? app.actors?.get(f0.id) : null;
    const rP = new THREE.Vector3((f0?.x || cx) + 0.36, 1.46, (f0?.z || cz) + 0.08);
    const tip = new THREE.Vector3(rP.x + 0.26, rP.y + 0.02, rP.z);
    if (rec?.weaponHandle?.rHand) rec.weaponHandle.rHand.getWorldPosition(rP);
    if (rec?.weaponHandle?.tipMarker) rec.weaponHandle.tipMarker.getWorldPosition(tip);
    const d = tip.clone().sub(rP); if (d.lengthSq() < 1e-4) d.set(1, 0, 0); d.normalize();
    const s = new THREE.Vector3(0, 1, 0).cross(d).normalize();
    const mid = rP.clone().lerp(tip, 0.44);
    app.controls.target.copy(mid);
    app.camera.position.copy(mid).addScaledVector(s, -0.52).addScaledVector(d, 0.16).add(new THREE.Vector3(0, 0.07, 0));
    app.overlay.setFocusIds(null);
  } else if (app.camPreset === 'audit_bow_grip') {
    // Dynamic draw-side two-hand grip inset on KI_Bow_Hold @50% framing BOTH the cheek draw hand/string/nock
    // AND the extended forward left hand gripping the wooden bow riser cleanly inside 184x128!
    const f0 = frame?.fighters?.[0];
    const fx = f0 ? f0.x : cx, fz = f0 ? f0.z : cz;
    const rec = f0 ? app.actors?.get(f0.id) : null;
    const rP = new THREE.Vector3(fx + 0.06, 1.46, fz + 0.06);
    const lP = new THREE.Vector3(fx + 0.68, 1.44, fz + 0.04);
    if (rec?.weaponHandle?.rHand) rec.weaponHandle.rHand.getWorldPosition(rP);
    if (rec?.weaponHandle?.lHand) rec.weaponHandle.lHand.getWorldPosition(lP);
    const mid = rP.clone().add(lP).multiplyScalar(0.5);
    const span = Math.max(0.55, rP.distanceTo(lP));
    app.controls.target.set(mid.x, mid.y + 0.03, mid.z);
    app.camera.position.set(mid.x + span * 0.42, mid.y - 0.02, mid.z + span * 1.45);
    app.overlay.setFocusIds(null);
  } else if (app.camPreset === 'side') {
    // CONSTANT fixed distance (dSide=5.05, NEVER shrinks with span!) & azimuth (sideW=0.997, fwdW=0.07) across ALL 8 tiles F34..F72:
    // F62/F72 idle hammer head clears face cleanly (21-26px), F38=79px/F39=45px open air, and F72 landing hand >= -0.47 NDC!
    const alive = (frame?.fighters || []).filter(f => f.phase !== 'Dead');
    const dSide = 5.05;
    const ty = 0.66;
    const hD = dSide * 0.799; // cos(37°)
    const camY = ty + dSide * 0.602; // 3.70m, sin(37°)
    app.controls.target.set(cx, ty, cz);
    if (alive.length >= 2) {
      const dx = alive[1].x - alive[0].x, dz = alive[1].z - alive[0].z;
      const len = Math.max(0.1, Math.hypot(dx, dz));
      const px = -dz / len, pz = dx / len;
      const fx = dx / len, fz = dz / len;
      // On F62/F72 Ready return-to-idle (zombie Down), orbit ~28° forward-side so the upright steel hammer head clears the face cleanly!
      const isIdleReady = alive[0]?.phase === 'Ready' && alive[1]?.phase === 'Down';
      const sw = isIdleReady ? 0.87 : 0.997, fw = isIdleReady ? 0.49 : 0.07;
      app.camera.position.set(cx + (px * sw + fx * fw) * hD, camY, cz + (pz * sw + fz * fw) * hD);
    } else {
      app.camera.position.set(cx - hD * 0.997, camY, cz + hD * 0.07);
    }
    app.overlay.setFocusIds(null);
  } else if (app.camPreset === 'choke') {
    app.controls.target.set(1.6, 0.4, 3.6);
    app.camera.position.set(18.5, 14.2, 9.2);
    app.overlay.setFocusIds(null);
  } else if (app.camPreset === 'choke_closeup') {
    app.controls.target.set(0.0, 0.8, -0.4);
    app.camera.position.set(2.1, 11.6, -0.1);
    app.overlay.setFocusIds(null);
  } else if (app.camPreset === 'choke_blast') {
    snapDynamicChokeBlast(app, THREE, frame);
  } else if (app.camPreset === 'choke_blast_edge_inset') { snapChokeBlastEdgeInset(app, THREE, frame);
  } else if (app.camPreset === 'choke_proj_inset') { snapChokeProjInset(app, THREE, frame);
  } else if (app.camPreset === 'choke_hit_inset') { snapChokeHitInset(app, THREE, frame);
  } else if (app.camPreset === 'duel_block_inset') { snapDuelBlockInset(app, THREE, frame);
  } else if (app.camPreset === 'duel_counter_inset') { snapDuelCounterInset(app, THREE, frame);
  } else if (app.camPreset === 'peak_drift_inset') { snapPeakDriftInset(app, THREE, frame);
  } else if (app.camPreset === 'sledge_top34_inset') { snapSledgeTop34Inset(app, THREE, frame);
  } else if (app.camPreset === 'sledge_floor_inset') { snapSledgeFloorInset(app, THREE, frame);
  } else if (app.camPreset === 'katana_approach_inset') { snapKatanaApproachInset(app, THREE, frame);
  } else if (app.camPreset === 'audit_grab_contact') { snapGrabContactInset(app, THREE, frame);
  } else if (app.camPreset === 'choke_kick') { snapChokeRecoveryZoom(app, THREE, frame);
  } else if (app.camPreset === 'choke_windup') { snapChokeCloseups(app, THREE, frame);
  } else if (app.camPreset === 'squad_phalanx') { snapSquadPhalanxCam(app, THREE, frame);
  } else if (app.camPreset === 'squad_phalanx_ranks_inset') { snapSquadPhalanxRanksInset(app, THREE, frame);
  } else if (app.camPreset === 'squad_r2pole_inset') { snapSquadR2PoleInset(app, THREE, frame);
  } else if (app.camPreset === 'squad_circle') { snapSquadCircleCam(app, THREE, frame);
  } else if (app.camPreset === 'squad_circle_facings_inset') { snapSquadCircleFacingsInset(app, THREE, frame);
  } else if (app.camPreset === 'squad_circle_stagger_inset') { snapSquadCircleStaggerInset(app, THREE, frame);
  } else if (app.camPreset === 'squad_circle_kick_inset') { snapSquadCircleKickInset(app, THREE, frame);
  } else if (app.camPreset === 'squad_circle_kd_inset') { snapSquadCircleKdInset(app, THREE, frame);
  } else if (app.camPreset === 'squad_brawl') { snapSquadBrawlCam(app, THREE, frame);
  } else if (app.camPreset === 'squad_brawl_clash_inset') { snapSquadBrawlClashInset(app, THREE, frame);
  } else if (app.camPreset === 'squad_brawl_flank_inset') { snapSquadBrawlFlankInset(app, THREE, frame);
  } else if (app.camPreset === 'squad_brawl_hit_inset') { snapSquadBrawlHitInset(app, THREE, frame);
  } else if (app.camPreset === 'squad_brawl_active_inset') { snapSquadBrawlActiveInset(app, THREE, frame);
  } else if (app.camPreset === 'mounted_horse') { snapMountedHorseCam(app, THREE, frame);
  } else if (app.camPreset === 'mounted_moto') { snapMountedMotoCam(app, THREE, frame);
  } else if (app.camPreset === 'mounted_car') { snapMountedCarCam(app, THREE, frame);
  } else if (app.camPreset === 'mounted_overview') { snapMountedOverviewCam(app, THREE, frame);
  } else if (app.camPreset === 'mounted_impact_inset') { snapMountedImpactInset(app, THREE, frame);
  } else if (app.camPreset === 'car_window') { snapCarWindowCam(app, THREE, frame);
  } else if (app.camPreset === 'car_window_inset') { snapCarWindowInset(app, THREE, frame);
  } else if (app.camPreset === 'car_window_sweep_inset') { snapCarWindowSweepInset(app, THREE, frame);
  } else if (app.camPreset === 'car_window_return_inset') { snapCarWindowReturnInset(app, THREE, frame);
  } else if (app.camPreset === 'driveby_jeep') { snapDrivebyJeepCam(app, THREE, frame);
  } else if (app.camPreset === 'driveby_aim_inset') { snapDrivebyAimInset(app, THREE, frame);
  } else if (app.camPreset === 'prone_overview') { snapProneOverviewCam(app, THREE, frame);
  } else if (app.camPreset === 'prone_muzzle_inset') { snapProneMuzzleInset(app, THREE, frame);
  } else if (app.camPreset === 'prone_target_inset') { snapProneTargetInset(app, THREE, frame);
  } else if (app.camPreset === 'rooftop_overview') { snapRooftopOverviewCam(app, THREE, frame);
  } else if (app.camPreset === 'rooftop_parapet_inset') { snapRooftopParapetInset(app, THREE, frame);
  } else if (app.camPreset === 'rooftop_muzzle_inset') { snapRooftopMuzzleInset(app, THREE, frame);
  } else if (app.camPreset === 'rts') {
    app.camera.position.set(cx, Math.max(7.2, d * 1.45), cz + Math.max(6.2, d * 1.05));
    app.overlay.setFocusIds(null);
  } else {
    app.overlay.setFocusIds(null);
    const alive = (frame?.fighters || []).filter(f => f.phase !== 'Dead');
    if (alive.length === 2) {
      const p = computeDuelBroadcastPose(alive, cx, cz, span, d);
      app.controls.target.set(p.tx, p.ty, p.tz);
      app.camera.position.set(p.x, p.y, p.z);
    } else {
      app.camera.position.set(cx + d * 0.74, Math.max(2.0, d * 0.48), cz + d * 0.80);
    }
  }
  app.controls.update();
  app.overlay.orientBillboards(app.camera.quaternion);
  app.renderer.render(app.scene, app.camera);
}

const LOCKED_PRESETS = new Set([
  'choke', 'choke_closeup', 'choke_blast', 'choke_blast_edge_inset', 'choke_kick', 'choke_windup',
  'choke_proj_inset', 'choke_hit_inset', 'duel_block_inset', 'duel_counter_inset', 'peak_drift_inset',
  'sledge_top34_inset', 'sledge_floor_inset', 'katana_approach_inset',
  'squad_phalanx', 'squad_phalanx_ranks_inset', 'squad_r2pole_inset', 'squad_circle', 'squad_circle_facings_inset', 'squad_circle_stagger_inset', 'squad_circle_kick_inset', 'squad_circle_kd_inset', 'squad_brawl', 'squad_brawl_clash_inset', 'squad_brawl_flank_inset', 'squad_brawl_hit_inset', 'squad_brawl_active_inset',
  'mounted_horse', 'mounted_moto', 'mounted_car', 'mounted_overview', 'mounted_impact_inset',
  'car_window', 'car_window_inset', 'car_window_sweep_inset', 'car_window_return_inset', 'driveby_jeep', 'driveby_aim_inset',
  'prone_overview', 'prone_muzzle_inset', 'prone_target_inset', 'rooftop_overview', 'rooftop_parapet_inset', 'rooftop_muzzle_inset',
  'audit_heavy_katana_grip', 'audit_shield_inner', 'audit_slash_blade', 'audit_polearm_grip', 'audit_rifle_grip', 'audit_ar_grip', 'audit_pistol_grip', 'audit_bow_grip', 'audit_grab_contact'
]);

export function updateArenaCameraTracking(app, frame) {
  syncMountedScene(app, null, frame);
  applyKatanaOverlayModes(app);
  const { cx, cz, span } = computeFocusCenter(frame);
  const alive = (frame?.fighters || []).filter(f => f.phase !== 'Dead');
  if (app.camPreset === 'broadcast' && alive.length === 2) {
    const d = Math.min(18, Math.max(4.2, span * 1.24));
    const p = computeDuelBroadcastPose(alive, cx, cz, span, d);
    app.controls.target.x += (p.tx - app.controls.target.x) * 0.28;
    app.controls.target.y += (p.ty - app.controls.target.y) * 0.28;
    app.controls.target.z += (p.tz - app.controls.target.z) * 0.28;
    app.camera.position.x += (p.x - app.camera.position.x) * 0.18;
    app.camera.position.y += (p.y - app.camera.position.y) * 0.18;
    app.camera.position.z += (p.z - app.camera.position.z) * 0.18;
    app.controls.update();
    return;
  }
  if (LOCKED_PRESETS.has(app.camPreset)) {
    app.controls.update();
    return;
  }
  const deltaX = (cx - app.controls.target.x) * 0.22;
  const deltaZ = (cz - app.controls.target.z) * 0.22;
  app.controls.target.x += deltaX;
  app.controls.target.z += deltaZ;
  app.camera.position.x += deltaX;
  app.camera.position.z += deltaZ;
  app.controls.update();
}
