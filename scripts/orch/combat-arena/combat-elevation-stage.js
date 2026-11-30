/* combat-elevation-stage.js - Phase 3 Rooftop Platform + Parapet + Ramp renderer,
   Prone Marksman pose + muzzle-clearance cue, Rooftop steep downward aim pitch (-25°..-68°)
   + curved Bow/Grenade trajectory arcs, AND dead-fighter ground-collapse guard across all scenarios. */

function clearGroup(grp) {
  while (grp.children.length) {
    const ch = grp.children[0];
    grp.remove(ch);
    if (ch.geometry) ch.geometry.dispose();
  }
}

function findBone(root, name) {
  let hit = null;
  root?.traverse(n => { if (!hit && n.name === name) hit = n; });
  return hit;
}

function rotateBoneWorld(THREE, bone, axisW, rad) {
  if (!bone || !bone.parent || !rad) return;
  const pQ = bone.parent.getWorldQuaternion(new THREE.Quaternion());
  const cQ = bone.getWorldQuaternion(new THREE.Quaternion());
  cQ.premultiply(new THREE.Quaternion().setFromAxisAngle(axisW, rad));
  bone.quaternion.copy(pQ.invert().multiply(cQ));
  bone.updateMatrixWorld(true);
}

function aimBoneWorld(THREE, bone, childBone, targetDirW) {
  if (!bone || !childBone || !bone.parent || targetDirW.lengthSq() < 1e-6) return;
  const cur = childBone.getWorldPosition(new THREE.Vector3()).sub(bone.getWorldPosition(new THREE.Vector3()));
  if (cur.lengthSq() < 1e-6) return;
  const qD = new THREE.Quaternion().setFromUnitVectors(cur.normalize(), targetDirW.clone().normalize());
  const pQ = bone.parent.getWorldQuaternion(new THREE.Quaternion());
  bone.quaternion.copy(pQ.invert().multiply(bone.getWorldQuaternion(new THREE.Quaternion()).premultiply(qD)));
  bone.updateMatrixWorld(true);
}

function buildPlatformMeshes(THREE, root, platforms) {
  const mk = (c, r, m = 0.05) => new THREE.MeshStandardMaterial({ color: c, roughness: r, metalness: m });
  const roofMat = mk(0x475569, 0.88);
  const wallMat = mk(0x334155, 0.90);
  const parapetMat = mk(0x64748b, 0.82);
  const trimMat = mk(0x94a3b8, 0.68, 0.14);
  const rampMat = mk(0x4b5563, 0.86);
  const edgeMat = new THREE.LineBasicMaterial({ color: 0x94a3b8, transparent: true, opacity: 0.72 });

  const addBox = (w, h, d, mat, x, y, z, rx = 0, edge = false) => {
    const geo = new THREE.BoxGeometry(Math.max(0.05, w), Math.max(0.05, h), Math.max(0.05, d));
    const mesh = new THREE.Mesh(geo, mat);
    mesh.position.set(x, y, z);
    mesh.rotation.x = rx;
    mesh.castShadow = true; mesh.receiveShadow = true; mesh.frustumCulled = false;
    if (edge) mesh.add(new THREE.LineSegments(new THREE.EdgesGeometry(geo), edgeMat));
    root.add(mesh);
  };

  for (const p of platforms) {
    const w = Math.max(1.0, (p.maxX ?? 4) - (p.minX ?? -4));
    const d = Math.max(1.0, (p.maxZ ?? 3) - (p.minZ ?? -3));
    const cx = 0.5 * ((p.minX ?? -4) + (p.maxX ?? 4));
    const cz = 0.5 * ((p.minZ ?? -3) + (p.maxZ ?? 3));
    const topY = Math.max(0.2, Number(p.topY) || 5.5);

    // Building facade block down to ground + crisp top rooftop concrete slab & perimeter trim
    addBox(w, Math.max(0.2, topY - 0.18), d, wallMat, cx, (topY - 0.18) * 0.5, cz, 0, true);
    addBox(w + 0.16, 0.20, d + 0.16, roofMat, cx, topY - 0.10, cz, 0, true);
    addBox(w + 0.24, 0.06, d + 0.24, trimMat, cx, topY - 0.02, cz, 0, false);

    // Waist-high concrete parapet along parapetEdgeZ (e.g. 0.85m high, 0.25m thick)
    const pH = Number(p.parapetHeightM) || 0;
    if (pH > 0.05) {
      const pT = Math.max(0.16, Number(p.parapetThicknessM) || 0.25);
      const pZ = Number.isFinite(p.parapetEdgeZ) ? p.parapetEdgeZ : (p.maxZ ?? (cz + d * 0.5));
      addBox(w + 0.12, pH, pT, parapetMat, cx, topY + pH * 0.5, pZ, 0, true);
      addBox(w + 0.18, 0.07, pT + 0.06, trimMat, cx, topY + pH + 0.035, pZ, 0, false);
    }

    // Sloped concrete access ramp
    if (p.hasRamp) {
      const rw = Math.max(0.8, (p.rampMaxX ?? 1.5) - (p.rampMinX ?? -1.5));
      const rcx = 0.5 * ((p.rampMinX ?? -1.5) + (p.rampMaxX ?? 1.5));
      const zBot = Number(p.rampBottomZ) || (cz - d * 0.5 - 6);
      const zTop = Number(p.rampTopZ) || (cz - d * 0.5);
      const rTopY = Number(p.rampTopY) || topY;
      const dz = zTop - zBot;
      const len = Math.max(0.5, Math.hypot(dz, rTopY));
      const slope = -Math.atan2(rTopY, dz);
      addBox(rw, 0.22, len, rampMat, rcx, rTopY * 0.5 - 0.08, 0.5 * (zBot + zTop), slope, true);
    }
  }
}

export function createElevationStageManager(THREE, scene) {
  const stageRoot = new THREE.Group();
  stageRoot.name = 'CombatElevationStage';
  scene.add(stageRoot);

  const cuesRoot = new THREE.Group();
  cuesRoot.name = 'CombatElevationCues';
  scene.add(cuesRoot);

  let builtSig = '';
  const lineMatCyan = new THREE.LineBasicMaterial({ color: 0x22d3ee, transparent: true, opacity: 0.92, depthTest: false });
  const lineMatAmber = new THREE.LineBasicMaterial({ color: 0xfbbf24, transparent: true, opacity: 0.88, depthTest: false });
  const lineMatArc = new THREE.LineBasicMaterial({ color: 0x38bdf8, transparent: true, opacity: 0.86, depthTest: false });
  const lineMatGren = new THREE.LineBasicMaterial({ color: 0xf97316, transparent: true, opacity: 0.90, depthTest: false });

  function addCueLine(pts, mat, order = 14) {
    const l = new THREE.Line(new THREE.BufferGeometry().setFromPoints(pts), mat);
    l.renderOrder = order;
    cuesRoot.add(l);
  }

  function addArcCurve(p0, p1, apexLift, mat) {
    const pts = [];
    for (let i = 0; i <= 14; i++) {
      const u = i / 14;
      const x = p0.x + (p1.x - p0.x) * u;
      const z = p0.z + (p1.z - p0.z) * u;
      const y = p0.y + (p1.y - p0.y) * u + Math.sin(u * Math.PI) * apexLift;
      pts.push(new THREE.Vector3(x, Math.max(0.06, y), z));
    }
    addCueLine(pts, mat, 15);
  }

  function ensureBones(rec) {
    if (rec._eBones) return rec._eBones;
    const b = nm => findBone(rec.rig, nm);
    rec._eBones = {
      hips: b('Hips'), spine: b('Spine'), spine1: b('Spine1'), head: b('Head'),
      lArm: b('LeftArm'), rArm: b('RightArm'), lFore: b('LeftForeArm'), rFore: b('RightForeArm'),
      lHand: b('LeftHand'), rHand: b('RightHand'),
      lUp: b('LeftUpLeg'), rUp: b('RightUpLeg'), lLeg: b('LeftLeg'), rLeg: b('RightLeg'),
      lFoot: b('LeftFoot'), rFoot: b('RightFoot'), lToe: b('LeftToeBase'), rToe: b('RightToeBase'),
    };
    return rec._eBones;
  }

  function settleDeadLimbsFlat(app, rec, f, baseElev) {
    const eb = ensureBones(rec);
    const legs = [[eb.lUp, eb.lLeg, eb.lFoot, eb.lToe, 1], [eb.rUp, eb.rLeg, eb.rFoot, eb.rToe, -1]];
    const arms = [[eb.lArm, eb.lFore, eb.lHand, 1], [eb.rArm, eb.rFore, eb.rHand, -1]];
    let maxLegY = 0, maxArmY = 0;
    for (const [, leg, foot, toe] of legs) {
      if (leg) maxLegY = Math.max(maxLegY, leg.getWorldPosition(new THREE.Vector3()).y - baseElev);
      if (foot) maxLegY = Math.max(maxLegY, foot.getWorldPosition(new THREE.Vector3()).y - baseElev);
      if (toe) maxLegY = Math.max(maxLegY, toe.getWorldPosition(new THREE.Vector3()).y - baseElev);
    }
    for (const [, fore, hand] of arms) {
      if (fore) maxArmY = Math.max(maxArmY, fore.getWorldPosition(new THREE.Vector3()).y - baseElev);
      if (hand) maxArmY = Math.max(maxArmY, hand.getWorldPosition(new THREE.Vector3()).y - baseElev);
    }
    if (maxLegY <= 0.14 && maxArmY <= 0.18) return;
    const hW = (eb.hips || rec.bHips)?.getWorldPosition(new THREE.Vector3());
    const hdW = rec.bHead.getWorldPosition(new THREE.Vector3());
    const legDir = hW ? hW.clone().sub(hdW).setY(0) : new THREE.Vector3(0, 0, 0);
    if (legDir.lengthSq() < 1e-4) {
      const r = (f.yawDeg || 0) * Math.PI / 180;
      legDir.set(-Math.sin(r), 0, -Math.cos(r));
    }
    legDir.normalize();
    const sideW = new THREE.Vector3(-legDir.z, 0, legDir.x);
    if (maxLegY > 0.14) {
      for (const [up, leg, foot, toe, sgn] of legs) {
        if (!up || !leg) continue;
        const uW = up.getWorldPosition(new THREE.Vector3());
        const thDy = Math.max(-0.45, Math.min(0.0, (baseElev + 0.08 - uW.y) * 1.6));
        aimBoneWorld(THREE, up, leg, legDir.clone().addScaledVector(sideW, sgn * 0.20).setY(thDy));
        if (foot) {
          const lW = leg.getWorldPosition(new THREE.Vector3());
          const shDy = Math.max(-0.45, Math.min(0.0, (baseElev + 0.06 - lW.y) * 1.8));
          aimBoneWorld(THREE, leg, foot, legDir.clone().addScaledVector(sideW, sgn * 0.12).setY(shDy));
        }
        if (foot && toe) {
          aimBoneWorld(THREE, foot, toe, legDir.clone().addScaledVector(sideW, sgn * 0.55).setY(-0.18));
        }
      }
    }
    if (maxArmY > 0.18) {
      for (const [arm, fore, hand, sgn] of arms) {
        if (!arm || !fore) continue;
        const aW = arm.getWorldPosition(new THREE.Vector3());
        const aDy = Math.max(-0.55, Math.min(0.0, (baseElev + 0.09 - aW.y) * 1.8));
        aimBoneWorld(THREE, arm, fore, sideW.clone().multiplyScalar(sgn * 0.72).addScaledVector(legDir, 0.55).setY(aDy));
        if (hand) {
          const fW = fore.getWorldPosition(new THREE.Vector3());
          const hDy = Math.max(-0.55, Math.min(0.0, (baseElev + 0.07 - fW.y) * 1.8));
          aimBoneWorld(THREE, fore, hand, sideW.clone().multiplyScalar(sgn * 0.45).addScaledVector(legDir, 0.78).setY(hDy));
        }
      }
      if (rec.weaponHandle) app.weapons?.updateLiveTransform(rec.weaponHandle, f.yawDeg);
    }
    rec.root.updateMatrixWorld(true);
  }

  function enforceDeadGroundCollapse(app, rec, f, justStruckIds) {
    if (!rec?.root || !rec?.bHead) return;
    const isDead = f.phase === 'Dead' || (f.hp !== undefined && f.hp <= 0);
    const baseElev = Number.isFinite(f.elevationY) ? f.elevationY : (f.y || 0);
    // On the EXACT lethal impact tick (TraceHit/ProjectileHit/Knockdown), retain upright impact-stagger pose
    // so lance tips, bullet tracers & chest contact rings meet the upright torso instead of empty air!
    if (!isDead || justStruckIds.has(f.id)) {
      if (rec._deadCollapsed) {
        rec.root.rotation.x = 0;
        rec._deadCollapsed = false;
      }
      if (isDead && justStruckIds.has(f.id)) {
        rec.root.position.y = baseElev;
        rec.root.rotation.order = 'YXZ';
        rec.root.rotation.x = 0;
        rec.root.updateMatrixWorld(true);
      }
      return;
    }
    rec.root.updateMatrixWorld(true);
    const headW = rec.bHead.getWorldPosition(new THREE.Vector3());
    if (headW.y - baseElev > 0.70) {
      rec.root.position.y = baseElev + 0.14;
      rec.root.rotation.order = 'YXZ';
      rec.root.rotation.x = -Math.PI * 0.48;
      rec.root.updateMatrixWorld(true);
      rec._deadCollapsed = true;
      if (rec.weaponHandle) app.weapons?.updateLiveTransform(rec.weaponHandle, f.yawDeg);
    }
    // Floor-clearance guard: keep dead pelvis/spine/chest/head cleanly ABOVE opaque floor (>= baseElev+0.11m)
    // so fallen casualties NEVER slice into the ground plane as disconnected limbs, then settle all limbs flat!
    const eb = ensureBones(rec);
    let minBodyY = Infinity;
    for (const bn of [eb.hips, eb.spine, eb.spine1, eb.head]) {
      if (bn) minBodyY = Math.min(minBodyY, bn.getWorldPosition(new THREE.Vector3()).y);
    }
    if (Number.isFinite(minBodyY) && minBodyY < baseElev + 0.11) {
      rec.root.position.y += (baseElev + 0.11) - minBodyY;
      rec.root.updateMatrixWorld(true);
    }
    settleDeadLimbsFlat(app, rec, f, baseElev);
  }

  function enforcePolearmReadyStance(app, rec, f) {
    if (!rec?.rig || !rec?.root || f.weapon !== 'Polearm' || (f.mountId !== undefined && f.mountId !== null && f.mountId >= 0)) return;
    if (f.phase === 'Dead' || f.phase === 'Down' || f.phase === 'Release' || f.phase === 'Windup' || f.phase === 'Dodge') return;
    const isGuard = f.phase === 'Ready' || f.phase === 'Recovery' || f.phase === 'Idle' || f.activeClip === 'KI_Pole_Idle';
    if (!isGuard) return;
    const baseElev = Number.isFinite(f.elevationY) ? f.elevationY : (f.y || 0);
    const eb = ensureBones(rec);
    if (!eb.hips) return;
    rec.root.updateMatrixWorld(true);
    const hipsY = eb.hips.getWorldPosition(new THREE.Vector3()).y - baseElev;
    const rad = (f.yawDeg || 0) * Math.PI / 180;
    const fwdW = new THREE.Vector3(Math.sin(rad), 0, Math.cos(rad));
    const pitchAxisW = new THREE.Vector3(-Math.cos(rad), 0, Math.sin(rad));
    const shinFolded = (leg, foot) => {
      if (!leg || !foot) return false;
      const d = foot.getWorldPosition(new THREE.Vector3()).sub(leg.getWorldPosition(new THREE.Vector3()));
      const l = d.length();
      return l > 0.05 && ((-d.dot(fwdW) / l) > 0.42 || (foot.getWorldPosition(new THREE.Vector3()).y - baseElev) > 0.16);
    };
    if (hipsY >= 0.86 && !shinFolded(eb.lLeg, eb.lFoot) && !shinFolded(eb.rLeg, eb.rFoot)) return;
    // Reset both legs to zero-twist UMA neutral standing rest, then apply clean athletic guard flexion (both boots flat on deck, <=20° shin fold!)
    const setQ = (bn, a) => { if (bn) bn.quaternion.set(a[0], a[1], a[2], a[3]); };
    setQ(eb.lUp, [0.994, 0.054, -0.076, 0.061]); setQ(eb.lLeg, [0.040, -0.044, -0.022, 0.998]); setQ(eb.lFoot, [0.015, 0.860, -0.504, 0.074]);
    setQ(eb.rUp, [0.994, -0.054, 0.076, 0.061]); setQ(eb.rLeg, [0.040, 0.044, 0.022, 0.998]); setQ(eb.rFoot, [0.015, -0.860, 0.504, 0.074]);
    rec.root.updateMatrixWorld(true);
    // Lead left leg forward (+15° thigh, -18° knee, flat sole); trail right leg back (-14° thigh, -10° knee, flat sole)
    rotateBoneWorld(THREE, eb.lUp, pitchAxisW, 0.26); rotateBoneWorld(THREE, eb.lUp, fwdW, -0.08);
    rotateBoneWorld(THREE, eb.lLeg, pitchAxisW, -0.32); rotateBoneWorld(THREE, eb.lFoot, pitchAxisW, 0.06);
    rotateBoneWorld(THREE, eb.rUp, pitchAxisW, -0.18); rotateBoneWorld(THREE, eb.rUp, fwdW, 0.08);
    rotateBoneWorld(THREE, eb.rLeg, pitchAxisW, -0.10); rotateBoneWorld(THREE, eb.rFoot, pitchAxisW, 0.28);
    rec.root.updateMatrixWorld(true);
    let minSoleY = Infinity;
    for (const bn of [eb.lToe, eb.rToe, eb.lFoot, eb.rFoot]) if (bn) minSoleY = Math.min(minSoleY, bn.getWorldPosition(new THREE.Vector3()).y);
    if (Number.isFinite(minSoleY)) {
      rec.root.position.y += (baseElev + 0.012) - minSoleY;
      rec.root.updateMatrixWorld(true);
    }
    if (rec.weaponHandle) app.weapons?.updateLiveTransform(rec.weaponHandle, f.yawDeg);
  }

  function smoothKnockdownLanding(app, rec, f) {
    if (!rec?.rig || !rec?.root || f.phase !== 'Down' || (f.hp !== undefined && f.hp <= 0)) return;
    if (f.mountId !== undefined && f.mountId !== null && f.mountId >= 0) return;
    if (!/(?:knockdown|fall)/i.test(f.activeClip || '')) return;
    const t = Number(f.clipNormTime) || 0;
    if (t < 0.42) return;
    const baseElev = Number.isFinite(f.elevationY) ? f.elevationY : (f.y || 0);
    const eb = ensureBones(rec);
    if (!eb.hips || !eb.spine1) return;
    rec.root.updateMatrixWorld(true);
    const hW = eb.hips.getWorldPosition(new THREE.Vector3());
    const sW = eb.spine1.getWorldPosition(new THREE.Vector3());
    const legs = [[eb.lUp, eb.lLeg, eb.lFoot, eb.lToe, 1], [eb.rUp, eb.rLeg, eb.rFoot, eb.rToe, -1]];
    let maxFootY = 0;
    for (const [, lg, ft] of legs) {
      if (lg) maxFootY = Math.max(maxFootY, lg.getWorldPosition(new THREE.Vector3()).y - baseElev);
      if (ft) maxFootY = Math.max(maxFootY, ft.getWorldPosition(new THREE.Vector3()).y - baseElev);
    }
    if ((hW.y - sW.y) <= 0.04 && maxFootY <= 0.40) return;
    // Smoothly damp KI_Knockdown_Fall's inverted hip-kick / leg-overhead spike (norm>=0.42) into a natural supine floor landing!
    const p = Math.max(0, Math.min(1, (t - 0.42) / 0.24));
    const u = p * p * (3 - 2 * p);
    const fallDir = hW.clone().sub(sW).setY(0);
    if (fallDir.lengthSq() < 1e-4) {
      const r = (f.yawDeg || 0) * Math.PI / 180;
      fallDir.set(Math.sin(r), 0, Math.cos(r));
    }
    fallDir.normalize();
    const sideW = new THREE.Vector3(-fallDir.z, 0, fallDir.x);
    if (hW.y > sW.y + 0.03) {
      const tilt = Math.atan2(hW.y - sW.y, Math.max(0.18, Math.hypot(hW.x - sW.x, hW.z - sW.z)));
      rotateBoneWorld(THREE, eb.hips, sideW, -tilt * Math.max(0.65, u));
      rec.root.updateMatrixWorld(true);
    }
    for (const [up, leg, foot, toe, sgn] of legs) {
      if (!up || !leg) continue;
      const uW = up.getWorldPosition(new THREE.Vector3());
      const curD = leg.getWorldPosition(new THREE.Vector3()).sub(uW).normalize();
      const tgtD = fallDir.clone().addScaledVector(sideW, sgn * 0.18).setY(Math.max(-0.14, Math.min(-0.02, (baseElev + 0.12 - uW.y) * 0.5))).normalize();
      aimBoneWorld(THREE, up, leg, curD.lerp(tgtD, Math.max(0.76, u)).normalize());
      if (foot) {
        const lW = leg.getWorldPosition(new THREE.Vector3());
        const cS = foot.getWorldPosition(new THREE.Vector3()).sub(lW).normalize();
        const tS = fallDir.clone().addScaledVector(sideW, sgn * 0.12).setY(Math.max(-0.14, Math.min(-0.02, (baseElev + 0.10 - lW.y) * 0.5))).normalize();
        aimBoneWorld(THREE, leg, foot, cS.lerp(tS, Math.max(0.82, u)).normalize());
      }
      if (foot && toe) aimBoneWorld(THREE, foot, toe, fallDir.clone().addScaledVector(sideW, sgn * 0.40).setY(-0.14));
    }
    rec.root.updateMatrixWorld(true);
    let minY = Infinity;
    for (const bn of [eb.hips, eb.spine, eb.spine1, eb.head, eb.lFoot, eb.rFoot]) {
      if (bn) minY = Math.min(minY, bn.getWorldPosition(new THREE.Vector3()).y);
    }
    if (Number.isFinite(minY)) {
      rec.root.position.y += (baseElev + 0.10) - minY;
      rec.root.updateMatrixWorld(true);
    }
    const loc = bn => bn ? rec.root.worldToLocal(bn.getWorldPosition(new THREE.Vector3())) : null;
    const fL = eb.lFoot ? eb.lFoot.getWorldPosition(new THREE.Vector3()) : null, fR = eb.rFoot ? eb.rFoot.getWorldPosition(new THREE.Vector3()) : null;
    const feetLocal = (fL && fR) ? rec.root.worldToLocal(fL.add(fR).multiplyScalar(0.5)) : null;
    app.overlay?.syncBoneCapsulePose?.(f.id, rec, { headLocal: loc(eb.head), torsoLocal: loc(eb.spine1), hipsLocal: loc(eb.hips), feetLocal });
  }

  function applyStaggerRecoilProgression(rec, f) {
    if (!rec?.rig || !rec?.root || f.faction !== 'Zombie') return;
    if (f.phase !== 'StaggerHeavy' && f.phase !== 'StaggerLight') return;
    const t = Number(f.clipNormTime) || 0;
    if (t <= 0.30) return; // Preserve crisp F24..F26 impact recoil apex untouched!
    const p = Math.max(0, Math.min(1, (t - 0.30) / 0.34));
    const u = p * p * (3 - 2 * p);
    const eb = ensureBones(rec);
    const rad = (f.yawDeg || 0) * Math.PI / 180;
    const fwdW = new THREE.Vector3(Math.sin(rad), 0, Math.cos(rad));
    const pitchAxisW = new THREE.Vector3(-Math.cos(rad), 0, Math.sin(rad));
    // Progressively ease frozen backward stagger recoil across F28 -> F30 -> F33 back toward balanced ready posture!
    rotateBoneWorld(THREE, eb.spine, pitchAxisW, -u * 0.24);
    rotateBoneWorld(THREE, eb.spine1, pitchAxisW, -u * 0.28);
    rotateBoneWorld(THREE, eb.head, pitchAxisW, -u * 0.18);
    rotateBoneWorld(THREE, eb.rArm, fwdW, -u * 0.56);
    rotateBoneWorld(THREE, eb.lArm, fwdW, u * 0.56);
    rotateBoneWorld(THREE, eb.rArm, pitchAxisW, -u * 0.22);
    rotateBoneWorld(THREE, eb.lArm, pitchAxisW, -u * 0.22);
    rec.root.updateMatrixWorld(true);
  }

  function applyStanceAndPitch(app, rec, f, frame, byId) {
    if (!rec?.rig || f.phase === 'Dead' || (f.hp !== undefined && f.hp <= 0)) return;
    const stance = String(f.stance || 'Standing');
    const pitch = Number(f.aimPitchRad) || ((Number(f.aimPitchDeg) || 0) * Math.PI / 180);
    const elevY = Number.isFinite(f.elevationY) ? f.elevationY : (f.y || 0);
    const isProne = stance === 'Prone' || stance === '1' || Boolean(f.isProne);
    const isDownPitch = pitch < -0.08;
    app.overlay.setProneFighter?.(f.id, isProne);
    if (!isProne && !isDownPitch) return;

    const poseKey = `${app.scenario || ''}:${frame?.tick ?? -1}:${stance}:${pitch.toFixed(3)}:${(f.clipNormTime || 0).toFixed(4)}`;
    const rad = (f.yawDeg || 0) * Math.PI / 180;
    const fwdW = new THREE.Vector3(Math.sin(rad), 0, Math.cos(rad));
    // pitchAxisW rotates +fwd UP (+Y) for positive angles, so negative pitch rotates +fwd DOWN (-Y)!
    const pitchAxisW = new THREE.Vector3(-Math.cos(rad), 0, Math.sin(rad)).normalize();

    if (rec._lastElevPoseKey !== poseKey) {
      rec._lastElevPoseKey = poseKey;
      const eb = ensureBones(rec);
      if (isProne) {
        rec.root.position.y = elevY;
        rec.root.updateMatrixWorld(true);
        // Lay Hips belly-down horizontal, gently arch chest & head forward along the barrel
        rotateBoneWorld(THREE, eb.hips, pitchAxisW, -1.42);
        rotateBoneWorld(THREE, eb.spine, pitchAxisW, 0.24);
        rotateBoneWorld(THREE, eb.spine1, pitchAxisW, 0.36);
        rotateBoneWorld(THREE, eb.head, pitchAxisW, 0.38);
        rotateBoneWorld(THREE, eb.rArm, pitchAxisW, 0.24);
        rotateBoneWorld(THREE, eb.lArm, pitchAxisW, 0.24);
        rec.root.updateMatrixWorld(true);
        // Ground-drop root so belly/pelvis & elbows rest FLAT ON THE DECK (y ≈ 0.16m) inside the 0.55m hurtbox!
        const pHips = eb.hips ? eb.hips.getWorldPosition(new THREE.Vector3()) : null;
        const pChest = eb.spine1 ? eb.spine1.getWorldPosition(new THREE.Vector3()) : null;
        const minBodyY = (pHips && pChest) ? Math.min(pHips.y, pChest.y) : (pHips ? pHips.y : (elevY + 0.96));
        rec.root.position.y += (elevY + 0.16) - minBodyY;
      } else if (isDownPitch) {
        const clamped = Math.max(-1.22, Math.min(-0.08, pitch));
        // Distribute steep rooftop downward aim cleanly across upper spine, arms & head over the parapet
        rotateBoneWorld(THREE, eb.spine, pitchAxisW, clamped * 0.22);
        rotateBoneWorld(THREE, eb.spine1, pitchAxisW, clamped * 0.30);
        rotateBoneWorld(THREE, eb.head, pitchAxisW, clamped * 0.28);
        rotateBoneWorld(THREE, eb.rArm, pitchAxisW, clamped * 0.48);
        rotateBoneWorld(THREE, eb.lArm, pitchAxisW, clamped * 0.48);
      }
      rec.root.updateMatrixWorld(true);
      if (rec.weaponHandle) {
        const usePitchedBlade = isDownPitch && f.hasBladeTrace && f.phase === 'Release' && app.weapons?.alignWeaponToTraceSegment;
        if (usePitchedBlade) {
          const baseW = new THREE.Vector3(f.bladeBaseX, f.bladeBaseY, f.bladeBaseZ);
          const tipW = new THREE.Vector3(f.bladeTipX, f.bladeTipY, f.bladeTipZ);
          app.weapons.alignWeaponToTraceSegment(rec.weaponHandle, baseW, tipW, fwdW);
        } else if (isProne && rec.weaponHandle.worldHolder && app.weapons?.alignWeaponToTraceSegment) {
          // Lock prone Rifle/AR/Pistol barrel DEAD-HORIZONTAL (dir.y=0) at exact muzzleClearanceM matching the horizontal shot ray!
          const clrY = elevY + (Number(f.muzzleClearanceM) || 0.28);
          const rH = rec.weaponHandle.rHand ? rec.weaponHandle.rHand.getWorldPosition(new THREE.Vector3())
            : new THREE.Vector3(f.x + fwdW.x * 0.22, clrY, f.z + fwdW.z * 0.22);
          const wLen = rec.weaponHandle.tipMarker?.position?.y || rec.weaponHandle.spec?.len || 0.64;
          const baseW = new THREE.Vector3(rH.x, clrY, rH.z);
          const tipW = baseW.clone().addScaledVector(fwdW, wLen);
          app.weapons.alignWeaponToTraceSegment(rec.weaponHandle, baseW, tipW, new THREE.Vector3(0, 1, 0));
        } else {
          app.weapons?.updateLiveTransform(rec.weaponHandle, f.yawDeg);
        }
      }
    }

    // Visual cues: prone muzzle clearance tick OR rooftop steep downward aim ray + Bow/Grenade parabolic arcs!
    const seg = rec.weaponHandle ? app.weapons?.sampleLiveWorldSegment(rec.weaponHandle, f.activeClip) : null;
    if (isProne) {
      const clrY = elevY + (Number(f.muzzleClearanceM) || 0.28);
      const mPt = new THREE.Vector3(
        seg?.tip ? seg.tip.x : (f.x + fwdW.x * 1.35),
        clrY,
        seg?.tip ? seg.tip.z : (f.z + fwdW.z * 1.35)
      );
      const flrPt = new THREE.Vector3(mPt.x, elevY + 0.015, mPt.z);
      // Crisp 0.28m cool-cyan vertical clearance bar + muzzle-overlap micro-cross directly on the rendered steel barrel tip!
      addCueLine([flrPt, mPt], lineMatCyan, 16);
      addCueLine([mPt.clone().addScaledVector(fwdW, -0.06), mPt.clone().addScaledVector(fwdW, 0.06)], lineMatCyan, 16);
      addCueLine([mPt.clone().add(new THREE.Vector3(0, -0.04, 0)), mPt.clone().add(new THREE.Vector3(0, 0.04, 0))], lineMatAmber, 17);
      addCueLine([flrPt.clone().addScaledVector(fwdW, -0.08), flrPt.clone().addScaledVector(fwdW, 0.08)], lineMatCyan, 16);
    } else if (isDownPitch) {
      const origin = seg?.tip || new THREE.Vector3(f.x + fwdW.x * 0.55, elevY + 1.28, f.z + fwdW.z * 0.55);
      const aimDir = new THREE.Vector3(fwdW.x * Math.cos(pitch), Math.sin(pitch), fwdW.z * Math.cos(pitch)).normalize();
      const target = f.engagedTargetId >= 0 ? byId.get(f.engagedTargetId) : null;
      const endPt = target && target.phase !== 'Dead'
        ? new THREE.Vector3(target.x, (target.y || 0) + 1.0, target.z)
        : origin.clone().addScaledVector(aimDir, Math.min(8.5, Math.max(2.0, (origin.y - 0.5) / Math.max(0.15, -aimDir.y))));
      if (f.weapon === 'Bow') {
        addArcCurve(origin, endPt, 0.85, lineMatArc);
      } else if (f.weapon === 'Grenade') {
        addArcCurve(origin, new THREE.Vector3(endPt.x, 0.12, endPt.z), 1.45, lineMatGren);
      } else {
        addCueLine([origin, origin.clone().addScaledVector(aimDir, Math.min(3.6, origin.distanceTo(endPt)))], lineMatCyan, 14);
      }
    }
  }

  function syncFrame(app, frame) {
    const platforms = frame?.platforms || [];
    const sig = platforms.length ? platforms.map(p => `${p.id}:${p.topY}:${p.parapetEdgeZ}`).join('|') : '';
    if (sig !== builtSig) {
      clearGroup(stageRoot);
      if (platforms.length) buildPlatformMeshes(THREE, stageRoot, platforms);
      builtSig = sig;
    }
    clearGroup(cuesRoot);
    const fighters = frame?.fighters || [];
    const byId = new Map(fighters.map(f => [f.id, f]));
    const justStruckIds = new Set(
      (frame?.recentEvents || [])
        .filter(e => e.defenderId >= 0 && (e.kind === 'TraceHit' || e.kind === 'ProjectileHit' || e.kind === 'Knockdown' || e.kind === 'Death'))
        .map(e => e.defenderId)
    );
    for (const f of fighters) {
      const rec = app.actors?.get(f.id);
      if (!rec) continue;
      enforceDeadGroundCollapse(app, rec, f, justStruckIds);
      smoothKnockdownLanding(app, rec, f);
      enforcePolearmReadyStance(app, rec, f);
      applyStaggerRecoilProgression(rec, f);
      applyStanceAndPitch(app, rec, f, frame, byId);
    }
  }

  function clear() {
    clearGroup(stageRoot);
    clearGroup(cuesRoot);
    builtSig = '';
  }

  return { syncFrame, clear };
}
