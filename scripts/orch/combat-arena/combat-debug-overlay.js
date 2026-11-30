/* combat-debug-overlay.js - Renders 3-capsule body zones, age-faded weapon blade sweep
   ribbons with current-blade edge highlight, live-vs-baked tip alignment lines, floor-footprint
   or full 3D choke walls, and delegates event markers/tracers to combat-debug-fx.js. */
import { createCombatDebugFx } from './combat-debug-fx.js';
import { createCombatFormationOverlay, buildChokeWalls } from './combat-formation-overlay.js';

const RIBBON_AGE_OPACITIES = [0.16, 0.05, 0.015];
const POST_HIT_OPACITIES = [0.04, 0.0, 0.0];

export function createCombatDebugOverlay(THREE, parent) {
  const root = new THREE.Group();
  root.name = 'CombatDebugOverlay';
  parent.add(root);

  const fxRoot = new THREE.Group();
  fxRoot.name = 'CombatVisualFx';
  parent.add(fxRoot);

  const wallRoot = new THREE.Group();
  wallRoot.name = 'CombatWalls';
  parent.add(wallRoot);

  const edgeMarkerRoot = new THREE.Group();
  edgeMarkerRoot.name = 'CombatEdgeTargetMarker';
  edgeMarkerRoot.visible = false;
  parent.add(edgeMarkerRoot);

  const fx = createCombatDebugFx(THREE, fxRoot);
  const formations = createCombatFormationOverlay(THREE, root);
  const frameFighters = new Map();
  const fighterOverlays = new Map();
  const ribbons = new Map();
  const hitPulseById = new Map();
  const hitZoneById = new Map();
  const blockedAttackerIds = new Set();
  const proneIds = new Set();
  const hiddenCapsuleIds = new Set();
  const pendingPostHitIds = new Set();
  const postHitReleaseIds = new Set();
  const lastOpponentById = new Map();
  const prevSegById = new Map();
  const currSegById = new Map();
  const wallPairs = [];
  let focusIds = null;
  let isolateFocus = false;
  let allCapsulesHidden = false;
  let sweepDimMult = 1.0;
  let edgeHighlightedId = -1;

  const capMats = {
    idle:          new THREE.MeshBasicMaterial({ color: 0x22c55e, wireframe: true, transparent: true, opacity: 0.16 }),
    hit:           new THREE.MeshBasicMaterial({ color: 0xef4444, wireframe: true, transparent: true, opacity: 0.18 }),
    hitFaint:      new THREE.MeshBasicMaterial({ color: 0xef4444, wireframe: true, transparent: true, opacity: 0.09 }),
    downHit:       new THREE.MeshBasicMaterial({ color: 0xef4444, wireframe: true, transparent: true, opacity: 0.36 }),
    down:          new THREE.MeshBasicMaterial({ color: 0xfb923c, wireframe: true, transparent: true, opacity: 0.16 }),
    hurtRecover:   new THREE.MeshBasicMaterial({ color: 0x94a3b8, wireframe: true, transparent: true, opacity: 0.10 }),
    unstruck:      new THREE.MeshBasicMaterial({ color: 0x94a3b8, wireframe: true, transparent: true, opacity: 0.08 }),
    guard:         new THREE.MeshBasicMaterial({ color: 0x38bdf8, wireframe: true, transparent: true, opacity: 0.28 }),
    dead:          new THREE.MeshBasicMaterial({ color: 0x64748b, wireframe: true, transparent: true, opacity: 0.14 }),
    dim:           new THREE.MeshBasicMaterial({ color: 0x475569, wireframe: true, transparent: true, opacity: 0.04 }),
    edgeHighlight: new THREE.MeshBasicMaterial({ color: 0x22d3ee, wireframe: true, transparent: true, opacity: 0.80, depthTest: false }),
  };

  function makeCapsuleMesh(radius, height) {
    const cylLen = Math.max(0.05, height - 2 * radius);
    return new THREE.Mesh(new THREE.CapsuleGeometry(radius, cylLen, 4, 10), capMats.idle);
  }

  function ensureFighterOverlay(id) {
    if (fighterOverlays.has(id)) return fighterOverlays.get(id);
    const g = new THREE.Group();
    const legs = makeCapsuleMesh(0.22, 0.80); legs.position.y = 0.45;
    const torso = makeCapsuleMesh(0.26, 0.58); torso.position.y = 1.14;
    const head = makeCapsuleMesh(0.14, 0.28); head.position.y = 1.59;
    const arrow = new THREE.ArrowHelper(new THREE.Vector3(0, 0, 1), new THREE.Vector3(0, 0.06, 0), 0.85, 0x93c5fd, 0.22, 0.14);
    const bakedLine = new THREE.Line(
      new THREE.BufferGeometry().setFromPoints([new THREE.Vector3(), new THREE.Vector3(0, 1, 0)]),
      new THREE.LineBasicMaterial({ color: 0xfef08a, depthTest: false })
    );
    bakedLine.renderOrder = 11;
    const liveTipDot = new THREE.Mesh(
      new THREE.SphereGeometry(0.021, 8, 6),
      new THREE.MeshBasicMaterial({ color: 0x22d3ee, depthTest: false })
    );
    liveTipDot.renderOrder = 12;
    const bakedTipDot = new THREE.Mesh(
      new THREE.SphereGeometry(0.021, 8, 6),
      new THREE.MeshBasicMaterial({ color: 0xf97316, depthTest: false })
    );
    bakedTipDot.renderOrder = 11;
    g.add(legs, torso, head, arrow);
    root.add(g, bakedLine, liveTipDot, bakedTipDot);
    const rec = { g, legs, torso, head, arrow, bakedLine, liveTipDot, bakedTipDot };
    fighterOverlays.set(id, rec);
    return rec;
  }

  function ensureRibbon(id) {
    if (ribbons.has(id)) return ribbons.get(id);
    const grp = new THREE.Group();
    const quadMeshes = RIBBON_AGE_OPACITIES.map((op, ageIdx) => {
      const geo = new THREE.BufferGeometry();
      const mat = new THREE.MeshBasicMaterial({
        color: ageIdx === 0 ? 0xfbbf24 : 0xf97316,
        side: THREE.DoubleSide, transparent: true, opacity: op, depthWrite: false
      });
      const m = new THREE.Mesh(geo, mat);
      m.frustumCulled = false;
      m.visible = false;
      m.renderOrder = 5 - ageIdx;
      grp.add(m);
      return m;
    });
    const edgeLine = new THREE.Line(
      new THREE.BufferGeometry().setFromPoints([new THREE.Vector3(), new THREE.Vector3(0, 1, 0)]),
      new THREE.LineBasicMaterial({ color: 0xe0f2fe, transparent: true, opacity: 0.92, depthTest: false })
    );
    edgeLine.visible = false;
    edgeLine.renderOrder = 11;
    grp.add(edgeLine);
    root.add(grp);
    const rec = { grp, quadMeshes, edgeLine, segs: [] };
    ribbons.set(id, rec);
    return rec;
  }

  function updateWalls(walls) {
    wallPairs.length = 0;
    for (const p of buildChokeWalls(THREE, wallRoot, walls)) wallPairs.push(p);
  }

  function setWallFootprintMode(compact) {
    const useFlat = Boolean(compact);
    for (const p of wallPairs) {
      p.tallMesh.visible = !useFlat;
      p.flatMesh.visible = true;
    }
  }

  function applyBonePoseToOverlay(ov, bp) {
    ov.head.position.copy(bp.headLocal);
    const sp = bp.headLocal.clone().sub(bp.hipsLocal);
    if (Math.abs(sp.y) < 0.35 && Math.hypot(sp.x, sp.z) > 0.20) {
      ov.torso.position.copy(bp.hipsLocal).lerp(bp.headLocal, 0.48);
      ov.torso.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), sp.normalize());
      ov.torso.scale.set(0.58, 1, 0.58);
    } else { ov.torso.position.copy(bp.torsoLocal); ov.torso.quaternion.identity(); ov.torso.scale.set(1, 1, 1); }
    if (bp.feetLocal) {
      const lv = bp.feetLocal.clone().sub(bp.hipsLocal), ll = lv.length();
      ov.legs.position.copy(bp.hipsLocal).addScaledVector(lv, 0.5);
      const flatL = Math.abs(lv.y) < 0.35 && ll > 0.25 ? 0.65 : 1;
      if (ll > 0.05) ov.legs.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), lv.normalize()); else ov.legs.quaternion.identity();
      ov.legs.scale.set(flatL, Math.max(0.35, Math.min(1.15, ll / 0.80)), flatL);
    } else {
      ov.legs.quaternion.identity();
      ov.legs.position.set(bp.hipsLocal.x, Math.max(0.24, bp.hipsLocal.y * 0.52), bp.hipsLocal.z);
      ov.legs.scale.set(1, Math.max(0.35, Math.min(1.0, bp.hipsLocal.y / 0.88)), 1);
    }
  }

  function updateFighter(f, liveSeg, bonePose) {
    frameFighters.set(f.id, f);
    const ov = ensureFighterOverlay(f.id);
    ov.g.position.set(f.x, f.y, f.z);
    ov.g.rotation.y = (f.yawDeg || 0) * Math.PI / 180;
    const isCarMount = f.mountId >= 0 && f.mountKind !== 'Horse' && f.mountKind !== 'Motorcycle';
    if (isCarMount) hiddenCapsuleIds.add(f.id);
    ov.g.visible = !allCapsulesHidden && !hiddenCapsuleIds.has(f.id) && !(isolateFocus && focusIds && !focusIds.has(f.id));
    const isProne = proneIds.has(f.id) || f.stance === 'Prone' || f.stance === 1 || Boolean(f.isProne);
    const justStruck = hitPulseById.get(f.id) === 2;
    const standingDead = !justStruck && (f.phase === 'Dead' || (f.hp !== undefined && f.hp <= 0)) && bonePose?.headLocal?.y > 0.70;
    ov.g.scale.set(1, (isProne || standingDead) ? 0.34 : 1, 1);

    if (bonePose?.headLocal && bonePose?.torsoLocal && bonePose?.hipsLocal) {
      applyBonePoseToOverlay(ov, bonePose);
    } else {
      const isDown = (!justStruck && (f.phase === 'Down' || f.phase === 'Dead')) || isProne;
      ov.g.scale.y = isDown ? 0.34 : 1.0;
      ov.legs.quaternion.identity();
      ov.legs.position.set(0, 0.45, 0); ov.legs.scale.set(1, 1, 1);
      ov.torso.position.set(0, 1.14, 0);
      ov.head.position.set(0, 1.59, 0);
    }

    const hasPulse = (hitPulseById.get(f.id) || 0) > 0;
    const hitZone = hasPulse ? (hitZoneById.get(f.id) || '') : '';
    let headMat = capMats.idle, torsoMat = capMats.idle, legsMat = capMats.idle;
    if (f.phase === 'Dead') {
      headMat = torsoMat = legsMat = capMats.dead;
    } else if (f.phase === 'Down' || f.phase === 'Grabbed') {
      if (hasPulse && (hitZone === 'Head' || hitZone === 'Torso' || hitZone === 'Legs')) {
        headMat = hitZone === 'Head' ? capMats.downHit : capMats.unstruck;
        torsoMat = hitZone === 'Torso' ? capMats.downHit : capMats.unstruck;
        legsMat = hitZone === 'Legs' ? capMats.downHit : capMats.unstruck;
      } else {
        headMat = torsoMat = legsMat = hasPulse ? capMats.downHit : capMats.down;
      }
    } else if (f.phase === 'StaggerLight' || f.phase === 'StaggerHeavy') {
      if (hasPulse && (hitZone === 'Head' || hitZone === 'Torso' || hitZone === 'Legs')) {
        headMat = hitZone === 'Head' ? capMats.hit : capMats.unstruck;
        torsoMat = hitZone === 'Torso' ? capMats.hit : capMats.unstruck;
        legsMat = hitZone === 'Legs' ? capMats.hit : capMats.unstruck;
      } else {
        headMat = torsoMat = legsMat = hasPulse ? capMats.hit : capMats.hurtRecover;
      }
    } else if (f.phase === 'Guard' || f.phase === 'Parry') {
      headMat = torsoMat = legsMat = capMats.guard;
    }
    ov.isDead = f.phase === 'Dead' || (f.hp !== undefined && f.hp <= 0);
    ov.baseMats = { head: headMat, torso: torsoMat, legs: legsMat };
    const isDimmed = Boolean(focusIds && !focusIds.has(f.id));
    ov.g.visible = !ov.isDead && !allCapsulesHidden && !hiddenCapsuleIds.has(f.id) && !(isolateFocus && isDimmed);
    ov.head.material = isDimmed ? capMats.dim : headMat;
    ov.torso.material = isDimmed ? capMats.dim : torsoMat;
    ov.legs.material = isDimmed ? capMats.dim : legsMat;
    ov.arrow.visible = !ov.isDead && !isDimmed;

    const prevCur = currSegById.get(f.id);
    if (prevCur) prevSegById.set(f.id, prevCur);
    if (liveSeg) {
      currSegById.set(f.id, { base: liveSeg.base.clone(), tip: liveSeg.tip.clone() });
    }

    if (f.phase !== 'Release') {
      postHitReleaseIds.delete(f.id);
      pendingPostHitIds.delete(f.id);
    }

    const hasBlade = Boolean(f.hasBladeTrace) && f.phase === 'Release' && f.phase !== 'Dead' && (f.hp === undefined || f.hp > 0);
    ov.bakedLine.visible = hasBlade; ov.bakedTipDot.visible = hasBlade; ov.liveTipDot.visible = hasBlade && Boolean(liveSeg);

    const rib = ensureRibbon(f.id);
    if (hasBlade) {
      const b0 = new THREE.Vector3(f.bladeBaseX, f.bladeBaseY, f.bladeBaseZ);
      const t0 = new THREE.Vector3(f.bladeTipX, f.bladeTipY, f.bladeTipZ);
      ov.bakedLine.geometry.setFromPoints([b0, t0]);
      ov.bakedLine.material.color.setHex(0xfef08a);
      ov.bakedTipDot.position.copy(t0);
      if (liveSeg) ov.liveTipDot.position.copy(liveSeg.tip);
      // Guard against stitching across discontinuous frame jumps or teleport deltas (> 1.8m)
      const prev = rib.segs[rib.segs.length - 1];
      if (prev && (prev.b.distanceTo(b0) > 1.8 || prev.t.distanceTo(t0) > 1.8)) rib.segs.length = 0;
      rib.segs.push({ b: b0, t: t0 });
      if (rib.segs.length > RIBBON_AGE_OPACITIES.length + 1) rib.segs.shift();
      rebuildRibbon(rib, blockedAttackerIds.has(f.id), postHitReleaseIds.has(f.id));
    } else {
      rib.segs.length = 0;
      for (const m of rib.quadMeshes) { m.userData._baseOp = 0; m.visible = false; }
      rib.edgeLine.visible = false;
    }
  }

  function rebuildRibbon(rib, hideFill, isPostHit) {
    const n = rib.segs.length;
    if (n < 2) {
      for (const m of rib.quadMeshes) { m.userData._baseOp = 0; m.visible = false; }
      rib.edgeLine.visible = false;
      return;
    }
    const ops = isPostHit ? POST_HIT_OPACITIES : RIBBON_AGE_OPACITIES;
    for (let ageIdx = 0; ageIdx < rib.quadMeshes.length; ageIdx++) {
      const segIdx = n - 2 - ageIdx;
      const m = rib.quadMeshes[ageIdx];
      const op = hideFill ? 0 : (ops[ageIdx] || 0);
      if (segIdx < 0 || op <= 0.001) { m.userData._baseOp = 0; m.visible = false; continue; }
      const a = rib.segs[segIdx], b = rib.segs[segIdx + 1];
      const verts = [a.b.x, a.b.y, a.b.z, a.t.x, a.t.y, a.t.z, b.t.x, b.t.y, b.t.z, a.b.x, a.b.y, a.b.z, b.t.x, b.t.y, b.t.z, b.b.x, b.b.y, b.b.z];
      m.geometry.setAttribute('position', new THREE.Float32BufferAttribute(verts, 3));
      m.userData._baseOp = op;
      m.material.opacity = op * sweepDimMult;
      m.visible = (op * sweepDimMult) > 0.001;
    }
    const latest = rib.segs[n - 1];
    rib.edgeLine.geometry.setFromPoints([latest.b, latest.t]);
    rib.edgeLine.visible = true;
  }

  function setSweepDim(mult) {
    sweepDimMult = Math.max(0, Math.min(1, Number(mult) ?? 1));
    for (const r of ribbons.values()) {
      for (const m of r.quadMeshes) {
        const base = m.userData._baseOp || 0;
        if (r.segs.length < 2 || base <= 0.001) { m.visible = false; continue; }
        const nextOp = base * sweepDimMult;
        m.material.opacity = nextOp;
        m.visible = nextOp > 0.001;
      }
    }
  }

  function registerFrameEvents(events) {
    frameFighters.clear();
    fx.beginFrame(events);
    blockedAttackerIds.clear();
    for (const id of pendingPostHitIds) postHitReleaseIds.add(id);
    pendingPostHitIds.clear();
    for (const [id, rem] of hitPulseById.entries()) {
      if (rem <= 1) { hitPulseById.delete(id); hitZoneById.delete(id); }
      else hitPulseById.set(id, rem - 1);
    }
    for (const ev of (events || [])) {
      if (ev.attackerId >= 0 && ev.defenderId >= 0 && ev.attackerId !== ev.defenderId && (
        ev.kind === 'TraceHit' || ev.kind === 'TraceGraze' || ev.kind === 'Knockdown' ||
        ev.kind === 'Parried' || ev.kind === 'Blocked' || ev.kind === 'Death'
      )) {
        lastOpponentById.set(ev.attackerId, ev.defenderId);
        lastOpponentById.set(ev.defenderId, ev.attackerId);
      }
      if (ev.attackerId >= 0 && (ev.kind === 'Blocked' || ev.kind === 'Parried')) {
        blockedAttackerIds.add(ev.attackerId);
      }
      if (ev.attackerId >= 0 && (ev.kind === 'TraceHit' || ev.kind === 'TraceGraze' || ev.kind === 'Knockdown')) {
        pendingPostHitIds.add(ev.attackerId);
      }
      if (ev.defenderId >= 0 && (
        ev.kind === 'TraceHit' || ev.kind === 'TraceGraze' || ev.kind === 'ProjectileHit' ||
        ev.kind === 'GrabBite' || ev.kind === 'Knockdown' || ev.kind === 'StaggerHeavy' || ev.kind === 'StaggerLight'
      )) {
        hitPulseById.set(ev.defenderId, 2);
        if (ev.zone && ev.zone !== 'None') hitZoneById.set(ev.defenderId, ev.zone);
      }
    }
  }

  function setFocusIds(idSet, isolate = false) {
    focusIds = idSet && idSet.size ? idSet : null;
    isolateFocus = Boolean(focusIds && isolate);
    for (const [id, ov] of fighterOverlays.entries()) {
      const isDimmed = Boolean(focusIds && !focusIds.has(id));
      const bm = ov.baseMats || { head: capMats.idle, torso: capMats.idle, legs: capMats.idle };
      ov.g.visible = !ov.isDead && !allCapsulesHidden && !hiddenCapsuleIds.has(id) && !(isolateFocus && isDimmed);
      ov.head.material = isDimmed ? capMats.dim : bm.head;
      ov.torso.material = isDimmed ? capMats.dim : bm.torso;
      ov.legs.material = isDimmed ? capMats.dim : bm.legs;
      ov.arrow.visible = !ov.isDead && !isDimmed;
      const rib = ribbons.get(id);
      if (isolateFocus && isDimmed) {
        if (ov._savedBladeVis === undefined) {
          ov._savedBladeVis = { b: ov.bakedLine.visible, bt: ov.bakedTipDot.visible, lt: ov.liveTipDot.visible };
        }
        ov.bakedLine.visible = false; ov.bakedTipDot.visible = false; ov.liveTipDot.visible = false;
        if (rib) rib.grp.visible = false;
      } else {
        if (ov._savedBladeVis) {
          ov.bakedLine.visible = ov._savedBladeVis.b;
          ov.bakedTipDot.visible = ov._savedBladeVis.bt;
          ov.liveTipDot.visible = ov._savedBladeVis.lt;
          ov._savedBladeVis = undefined;
        }
        if (rib) rib.grp.visible = true;
      }
    }
    formations.syncFrame(frameFighters, focusIds, isolateFocus);
  }

  function setEdgeTargetMarker(blastPos, victim, dmgR) {
    while (edgeMarkerRoot.children.length) edgeMarkerRoot.remove(edgeMarkerRoot.children[0]);
    if (edgeHighlightedId >= 0) {
      const prevOv = fighterOverlays.get(edgeHighlightedId);
      if (prevOv?.baseMats) {
        prevOv.head.material = prevOv.baseMats.head; prevOv.head.renderOrder = 0;
        prevOv.torso.material = prevOv.baseMats.torso; prevOv.torso.renderOrder = 0;
        prevOv.legs.material = prevOv.baseMats.legs; prevOv.legs.renderOrder = 0;
      }
      edgeHighlightedId = -1;
    }
    if (!blastPos || !victim) { edgeMarkerRoot.visible = false; return; }
    edgeMarkerRoot.visible = true;
    const yG = 0.015;
    const vx = victim.x, vz = victim.z, bx = blastPos.x, bz = blastPos.z;
    const dx = vx - bx, dz = vz - bz;
    const dist = Math.max(0.05, Math.hypot(dx, dz));
    const ux = dx / dist, uz = dz / dist;
    const sx = -uz, sz = ux;
    const radR = Math.max(dmgR || dist, dist + 0.15);

    const addFlat = (geo, col, op, order, x, y, z) => {
      const m = new THREE.Mesh(geo, new THREE.MeshBasicMaterial({ color: col, side: THREE.DoubleSide, transparent: true, opacity: op, depthTest: true, depthWrite: false }));
      m.rotation.x = -Math.PI * 0.5;
      m.position.set(x, y, z);
      m.renderOrder = order;
      edgeMarkerRoot.add(m);
    };
    // 1. Clean grounded cyan floor ring strictly BENEATH the selected edge victim mesh (depthTest:true at y=0.015m!)
    addFlat(new THREE.RingGeometry(0.42, 0.47, 28), 0x0f172a, 0.88, 6, vx, yG, vz);
    addFlat(new THREE.RingGeometry(0.35, 0.42, 28), 0x22d3ee, 0.96, 7, vx, yG + 0.002, vz);

    // 2. Grounded radial measurement line from blast center -> selected fighter -> perimeter tick (beneath meshes!)
    const lineMat = new THREE.LineBasicMaterial({ color: 0x22d3ee, transparent: true, opacity: 0.94, depthTest: true, depthWrite: false });
    const bndX = bx + ux * radR, bndZ = bz + uz * radR;
    const radLine = new THREE.Line(new THREE.BufferGeometry().setFromPoints([
      new THREE.Vector3(bx, yG + 0.004, bz), new THREE.Vector3(bndX, yG + 0.004, bndZ)
    ]), lineMat);
    radLine.renderOrder = 7;
    const tickLine = new THREE.Line(new THREE.BufferGeometry().setFromPoints([
      new THREE.Vector3(bndX - sx * 0.28, yG + 0.006, bndZ - sz * 0.28),
      new THREE.Vector3(bndX + sx * 0.28, yG + 0.006, bndZ + sz * 0.28)
    ]), lineMat);
    tickLine.renderOrder = 7;
    // 3. Clean cyan diamond pin hovering clear ABOVE the tracked casualty (never slicing across torso!)
    const isDown = victim.phase === 'Dead' || victim.phase === 'Down' || (victim.hp !== undefined && victim.hp <= 0);
    const chY = isDown ? 0.56 : 1.88;
    const chMat = new THREE.MeshBasicMaterial({ color: 0x22d3ee, side: THREE.DoubleSide, transparent: true, opacity: 0.98, depthTest: false, depthWrite: false });
    const chDk = new THREE.MeshBasicMaterial({ color: 0x0f172a, side: THREE.DoubleSide, transparent: true, opacity: 0.92, depthTest: false, depthWrite: false });
    const chOut = new THREE.Mesh(new THREE.CircleGeometry(0.115, 4), chDk); chOut.position.set(vx, chY, vz); chOut.renderOrder = 17; chOut.userData.billboard = true;
    const chIn = new THREE.Mesh(new THREE.CircleGeometry(0.082, 4), chMat); chIn.position.set(vx, chY, vz); chIn.renderOrder = 18; chIn.userData.billboard = true;
    edgeMarkerRoot.add(radLine, tickLine, chOut, chIn);
  }

  function reset() {
    for (const ov of fighterOverlays.values()) {
      root.remove(ov.g, ov.bakedLine, ov.liveTipDot, ov.bakedTipDot);
    }
    fighterOverlays.clear();
    for (const r of ribbons.values()) root.remove(r.grp);
    ribbons.clear();
    setEdgeTargetMarker(null);
    frameFighters.clear();
    formations.reset();
    fx.clearFx();
    hitPulseById.clear();
    hitZoneById.clear();
    blockedAttackerIds.clear(); proneIds.clear(); hiddenCapsuleIds.clear();
    pendingPostHitIds.clear();
    postHitReleaseIds.clear();
    lastOpponentById.clear();
    prevSegById.clear();
    currSegById.clear();
    focusIds = null;
    isolateFocus = false;
    sweepDimMult = 1.0;
  }

  function setVisible(v) { root.visible = Boolean(v); }
  function setAllCapsulesHidden(hide) {
    allCapsulesHidden = Boolean(hide);
    for (const [id, ov] of fighterOverlays.entries()) ov.g.visible = !ov.isDead && !allCapsulesHidden && !hiddenCapsuleIds.has(id) && !(isolateFocus && focusIds && !focusIds.has(id));
  }
  function setHideHitTorsoCapsule(hide) { for (const [id, ov] of fighterOverlays.entries()) ov.torso.visible = !(Boolean(hide) && (hitPulseById.get(id) || 0) > 0); }
  function setFadeHitTorsoCapsule(fade) {
    const f = Boolean(fade);
    for (const [id, ov] of fighterOverlays.entries()) {
      if ((hitPulseById.get(id) || 0) > 0 && ov.baseMats) ov.torso.material = f ? capMats.hitFaint : ov.baseMats.torso;
    }
  }
  function setProneFighter(id, on) { if (on) proneIds.add(id); else proneIds.delete(id); const ov = fighterOverlays.get(id); if (ov) ov.g.scale.y = on ? 0.34 : 1.0; }
  function syncMountedCapsule(id, rec, hide) {
    if (hide) hiddenCapsuleIds.add(id); else hiddenCapsuleIds.delete(id);
    const ov = fighterOverlays.get(id);
    if (!ov) return;
    if (hide) { ov.g.visible = false; return; }
    ov.g.visible = !ov.isDead && !(isolateFocus && focusIds && !focusIds.has(id));
    if (rec?.root) { ov.g.position.set(rec.root.position.x, rec.root.position.y, rec.root.position.z); ov.g.scale.set(1, 1, 1); }
  }
  function syncBoneCapsulePose(id, rec, bp) {
    const ov = fighterOverlays.get(id);
    if (!ov || !bp?.headLocal || !bp?.torsoLocal || !bp?.hipsLocal) return;
    if (rec?.root) ov.g.position.set(rec.root.position.x, rec.root.position.y, rec.root.position.z);
    applyBonePoseToOverlay(ov, bp);
  }
  function syncLiveTip(id, seg) { const ov = fighterOverlays.get(id); if (ov && seg?.tip) { ov.liveTipDot.position.copy(seg.tip); currSegById.set(id, seg); } }
  function getLastOpponentId(id) { return lastOpponentById.has(id) ? lastOpponentById.get(id) : -1; }
  function getWeaponHistory(id) { return { prev: prevSegById.get(id) || null, curr: currSegById.get(id) || null }; }

  return {
    updateWalls, setWallFootprintMode, registerFrameEvents, setFocusIds, setAllCapsulesHidden, setHideHitTorsoCapsule, setFadeHitTorsoCapsule, setSweepDim, setEdgeTargetMarker,
    setFlankHighlight: formations.setFlankHighlight, setInsetCue: formations.setInsetCue, setProneFighter, syncMountedCapsule, syncBoneCapsulePose, syncLiveTip, getLastOpponentId, getWeaponHistory, updateFighter,
    spawnEventFx: (ev, fighterById, shieldFaceById) => fx.spawnEventFx(ev, fighterById, shieldFaceById, prevSegById, currSegById),
    reanchorMountedProjectileFx: fx.reanchorMountedProjectileFx,
    updateProjectiles: fx.updateProjectiles, tickFx: fx.tickFx,
    orientBillboards: q => {
      formations.syncFrame(frameFighters, focusIds, isolateFocus); formations.orientBillboards(q); fx.orientBillboards(q);
      for (const ch of edgeMarkerRoot.children) if (ch.userData?.billboard) ch.quaternion.copy(q);
    },
    reset, setVisible, setFxVisible: fx.setVisible, setFxFocusIds: fx.setFxFocusIds, setProjBeamScale: fx.setProjBeamScale, setHideAgedReticles: fx.setHideAgedReticles, setCombatMarksVisible: fx.setCombatMarksVisible, setHollowReticleMode: fx.setHollowReticleMode, setBlockLeadersVisible: fx.setBlockLeadersVisible, setDeathBadgesVisible: fx.setDeathBadgesVisible
  };
}
