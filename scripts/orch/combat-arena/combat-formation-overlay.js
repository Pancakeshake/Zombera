/* combat-formation-overlay.js - Ground formation slot anchors, facing chevrons, drift tethers,
   team distinction rings, and ground engagement pairing lines for multi-fighter squad scenarios.
   No-ops cleanly on legacy 1v1 / audit scenarios (zero visual change to Sheets 1..6). */

const ROLE_COLORS = {
  FrontLine:   0x38bdf8, // sky-cyan
  SecondRank:  0xc084fc, // violet
  CircleFlank: 0x2dd4bf, // teal
  WedgeWing:   0xfbbf24, // amber
};

function clearGroup(grp) {
  while (grp.children.length) {
    const ch = grp.children[0];
    grp.remove(ch);
    // Only dispose per-frame Line BufferGeometries; Meshes reuse shared ringGeo/teamRingGeo/dotGeo!
    if (ch.isLine && ch.geometry) ch.geometry.dispose();
  }
}

export function createCombatFormationOverlay(THREE, parent) {
  const root = new THREE.Group();
  root.name = 'CombatFormationOverlay';
  parent.add(root);

  const flankRoot = new THREE.Group();
  flankRoot.name = 'CombatFlankHighlight';
  parent.add(flankRoot);

  const insetCueRoot = new THREE.Group();
  insetCueRoot.name = 'CombatInsetWeaponCue';
  parent.add(insetCueRoot);

  const ringGeo = new THREE.RingGeometry(0.28, 0.34, 24);
  const teamRingGeo = new THREE.RingGeometry(0.36, 0.41, 20);
  const koRingGeo = new THREE.RingGeometry(0.38, 0.44, 20);
  const flankHaloGeo = new THREE.RingGeometry(0.24, 0.31, 24);
  const dotGeo = new THREE.CircleGeometry(0.055, 10);

  const matCache = new Map();
  function getFlatMat(hex, op) {
    const key = `${hex}_${op}`;
    if (!matCache.has(key)) {
      matCache.set(key, new THREE.MeshBasicMaterial({
        color: hex, side: THREE.DoubleSide, transparent: true, opacity: op, depthWrite: false
      }));
    }
    return matCache.get(key);
  }
  function getLineMat(hex, op) {
    const key = `L_${hex}_${op}`;
    if (!matCache.has(key)) {
      matCache.set(key, new THREE.LineBasicMaterial({ color: hex, transparent: true, opacity: op, depthWrite: false }));
    }
    return matCache.get(key);
  }

  function addFlat(geo, col, op, x, y, z, order = 8) {
    const m = new THREE.Mesh(geo, getFlatMat(col, op));
    m.rotation.x = -Math.PI * 0.5;
    m.position.set(x, y, z);
    m.renderOrder = order;
    root.add(m);
  }

  function addSegment(pts, col, op, order = 9) {
    const line = new THREE.Line(new THREE.BufferGeometry().setFromPoints(pts), getLineMat(col, op));
    line.renderOrder = order;
    root.add(line);
  }

  function addFacingChevron(ax, az, rad, col, op) {
    const fx = Math.sin(rad || 0), fz = Math.cos(rad || 0);
    const rx = -fz, rz = fx;
    const tipX = ax + fx * 0.48, tipZ = az + fz * 0.48;
    const baseX = ax + fx * 0.34, baseZ = az + fz * 0.34;
    const pts = [
      new THREE.Vector3(baseX - rx * 0.13, 0.036, baseZ - rz * 0.13),
      new THREE.Vector3(tipX, 0.036, tipZ),
      new THREE.Vector3(baseX + rx * 0.13, 0.036, baseZ + rz * 0.13),
    ];
    addSegment(pts, col, op, 9);
  }

  function syncFrame(frameFighters, focusIds, isolateFocus) {
    clearGroup(root);
    if (!frameFighters || frameFighters.size === 0) return;

    let anyFormation = false;
    let aliveHumans = 0;
    for (const f of frameFighters.values()) {
      if (f.hasFormationSlot) anyFormation = true;
      if (f.phase !== 'Dead' && f.faction !== 'Zombie') aliveHumans++;
    }
    if (!anyFormation) return;

    const showTeamRings = aliveHumans >= 4;
    const cleanEndgame = typeof window !== 'undefined' && Boolean(window.__fadeBrawlSlotRings);
    for (const f of frameFighters.values()) {
      const inFocus = !focusIds || focusIds.has(f.id);
      if (f.phase === 'Dead' || (f.hp !== undefined && f.hp <= 0)) {
        if (!cleanEndgame && (!isolateFocus || inFocus)) {
          addFlat(koRingGeo, 0x64748b, 0.52 * (inFocus ? 1.0 : 0.35), f.x, 0.022, f.z, 7);
        }
        continue;
      }
      if (isolateFocus && !inFocus) continue;
      const dim = inFocus ? 1.0 : 0.32;

      // 1. Formation slot anchor ring, facing chevron, and assigned-slot-to-root alignment line (hidden in clean F294 endgame!)
      if (!cleanEndgame && !isolateFocus && f.hasFormationSlot && Number.isFinite(f.formationAnchorX) && Number.isFinite(f.formationAnchorZ)) {
        const col = ROLE_COLORS[f.formationRole] || 0x94a3b8;
        const ax = f.formationAnchorX, az = f.formationAnchorZ;
        addFlat(ringGeo, col, 0.78 * dim, ax, 0.030, az, 8);
        addFacingChevron(ax, az, f.formationFacingRad, col, 0.88 * dim);
        const drift = Math.hypot(f.x - ax, f.z - az);
        if (drift > 0.05) {
          addSegment([
            new THREE.Vector3(ax, 0.038, az),
            new THREE.Vector3(f.x, 0.038, f.z)
          ], col, 0.72 * dim, 8);
          addFlat(dotGeo, col, 0.80 * dim, f.x, 0.039, f.z, 9);
        }
      }

      // 2. Crisp team floor facing ring + overhead team diamond marker on active fighters (CYAN Squad vs RED Raider!)
      if (showTeamRings && f.faction !== 'Zombie') {
        const tCol = f.faction === 'Survivor' ? 0x38bdf8 : 0xef4444;
        addFlat(teamRingGeo, tCol, (cleanEndgame ? 0.90 : 0.62) * dim, f.x, 0.024, f.z, 7);
        if (cleanEndgame) addFacingChevron(f.x, f.z, (f.yawDeg || 0) * Math.PI / 180, tCol, 0.92 * dim);
        const mkGrp = new THREE.Group();
        mkGrp.position.set(f.x, (f.y || 0) + 1.94, f.z);
        mkGrp.userData.billboard = true;
        const mOut = new THREE.Mesh(new THREE.CircleGeometry(0.082, 4), getFlatMat(0x0f172a, 0.94 * dim)); mOut.renderOrder = 16;
        const mIn = new THREE.Mesh(new THREE.CircleGeometry(0.058, 4), getFlatMat(tCol, 0.98 * dim)); mIn.renderOrder = 17;
        mkGrp.add(mOut, mIn);
        root.add(mkGrp);
      }

      // 3. Ground engagement pairing line from fighter -> engagedTargetId
      if (Number.isFinite(f.engagedTargetId) && f.engagedTargetId >= 0) {
        const tgt = frameFighters.get(f.engagedTargetId);
        if (tgt && tgt.phase !== 'Dead') {
          const pairFocus = !focusIds || focusIds.has(f.id) || focusIds.has(tgt.id);
          if (!isolateFocus || pairFocus) {
            const dx = tgt.x - f.x, dz = tgt.z - f.z;
            const dist = Math.hypot(dx, dz);
            if (dist > 0.55) {
              const ux = dx / dist, uz = dz / dist;
              const p0 = new THREE.Vector3(f.x + ux * 0.28, 0.044, f.z + uz * 0.28);
              const p1 = new THREE.Vector3(tgt.x - ux * 0.28, 0.044, tgt.z - uz * 0.28);
              const isSurv = f.faction === 'Survivor';
              const eCol = isSurv ? 0x34d399 : 0xf87171;
              const eOp = (isSurv ? 0.58 : 0.36) * (pairFocus ? 1.0 : 0.28);
              addSegment([p0, p1], eCol, eOp, 9);
              addFlat(dotGeo, eCol, Math.min(0.85, eOp + 0.18), p1.x, 0.045, p1.z, 9);
            }
          }
        }
      }
    }
  }

  function setFlankHighlight(target, flanker) {
    clearGroup(flankRoot);
    if (!target || !flanker) return;
    // Highlight credited flank attacker in bright amber-gold (grounded ring ONLY — no floating overhead halo in oblique insets!)
    const addF = (geo, col, op, x, y, z, ord) => {
      const m = new THREE.Mesh(geo, getFlatMat(col, op));
      m.rotation.x = -Math.PI * 0.5; m.position.set(x, y, z); m.renderOrder = ord;
      flankRoot.add(m);
    };
    addF(koRingGeo, 0xfbbf24, 0.96, flanker.x, 0.05, flanker.z, 15);
    // Draw crisp cyan facing arrow on the flanked target showing its forward facing vs the flank strike direction
    const rad = (target.yawDeg || 0) * Math.PI / 180;
    const fDir = new THREE.Vector3(Math.sin(rad), 0, Math.cos(rad));
    const arrow = new THREE.ArrowHelper(fDir, new THREE.Vector3(target.x, 0.14, target.z), 1.15, 0x22d3ee, 0.28, 0.18);
    arrow.renderOrder = 16;
    flankRoot.add(arrow);
  }

  function setInsetCue(cfg) {
    clearGroup(insetCueRoot);
    if (!cfg) return;
    const mk = (c, o) => new THREE.MeshBasicMaterial({ color: c, side: THREE.DoubleSide, transparent: true, opacity: o, depthTest: false, depthWrite: false });
    for (const r of (cfg.ribbons || [])) {
      if (!r?.a0 || !r?.a1 || !r?.b0 || !r?.b1) continue;
      const g = new THREE.BufferGeometry();
      g.setAttribute('position', new THREE.Float32BufferAttribute([
        r.a0.x, r.a0.y, r.a0.z, r.a1.x, r.a1.y, r.a1.z, r.b1.x, r.b1.y, r.b1.z,
        r.a0.x, r.a0.y, r.a0.z, r.b1.x, r.b1.y, r.b1.z, r.b0.x, r.b0.y, r.b0.z
      ], 3));
      const qm = new THREE.Mesh(g, mk(r.color || 0x38bdf8, r.opacity ?? 0.14));
      qm.renderOrder = 16;
      insetCueRoot.add(qm);
      // Crisp thin tip-sweep edge wire so steel blades & contact dot remain 100% unoccluded on top!
      const edge = new THREE.Line(
        new THREE.BufferGeometry().setFromPoints([r.a1.clone(), r.b1.clone()]),
        new THREE.LineBasicMaterial({ color: r.edgeColor || r.color || 0x38bdf8, transparent: true, opacity: 0.78, depthTest: false, depthWrite: false })
      );
      edge.renderOrder = 17;
      insetCueRoot.add(edge);
    }
    for (const s of (cfg.segs || [])) {
      if (!s?.a || !s?.b) continue;
      const d = s.b.clone().sub(s.a), len = d.length();
      if (len < 0.04) continue;
      const r = s.radius || 0.018;
      const m = new THREE.Mesh(new THREE.CylinderGeometry(r, r, len, 8), mk(s.color || 0xfef08a, s.opacity ?? 0.90));
      m.position.copy(s.a).addScaledVector(d, 0.5);
      m.quaternion.setFromUnitVectors(new THREE.Vector3(0, 1, 0), d.normalize());
      m.renderOrder = 18;
      insetCueRoot.add(m);
    }
    if (cfg.parryPt) {
      const grp = new THREE.Group();
      grp.position.copy(cfg.parryPt);
      grp.userData.billboard = true;
      const rDk = new THREE.Mesh(new THREE.RingGeometry(0.088, 0.104, 22), mk(0x0f172a, 0.94)); rDk.renderOrder = 19;
      const rCy = new THREE.Mesh(new THREE.RingGeometry(0.056, 0.088, 22), mk(0x38bdf8, 0.98)); rCy.renderOrder = 20;
      const x1 = new THREE.Mesh(new THREE.PlaneGeometry(0.18, 0.024), mk(0xffffff, 1.0)); x1.rotation.z = Math.PI * 0.25; x1.renderOrder = 21;
      const x2 = new THREE.Mesh(new THREE.PlaneGeometry(0.18, 0.024), mk(0xffffff, 1.0)); x2.rotation.z = -Math.PI * 0.25; x2.renderOrder = 21;
      grp.add(rDk, rCy, x1, x2);
      insetCueRoot.add(grp);
    }
  }

  function orientBillboards(camQuat) {
    if (!camQuat) return;
    for (const ch of insetCueRoot.children) if (ch.userData?.billboard) ch.quaternion.copy(camQuat);
    for (const ch of root.children) if (ch.userData?.billboard) ch.quaternion.copy(camQuat);
  }

  function reset() { clearGroup(root); clearGroup(flankRoot); clearGroup(insetCueRoot); }

  return { syncFrame, setFlankHighlight, setInsetCue, orientBillboards, reset };
}

export function buildChokeWalls(THREE, wallRoot, walls) {
  while (wallRoot.children.length) wallRoot.remove(wallRoot.children[0]);
  const pairs = [];
  if (!walls || !walls.length) return pairs;
  const sideMat = new THREE.MeshStandardMaterial({
    color: 0x475569, roughness: 0.82, metalness: 0.14,
    transparent: true, opacity: 0.40, depthWrite: false,
  });
  // High-contrast concrete/steel end-cap jamb faces + top cap so the choke opening reads unmistakably at sheet scale!
  const endCapMat = new THREE.MeshStandardMaterial({
    color: 0xcbd5e1, emissive: 0x334155, emissiveIntensity: 0.78,
    roughness: 0.52, metalness: 0.28, transparent: true, opacity: 0.92, depthWrite: true,
  });
  const topCapMat = new THREE.MeshStandardMaterial({
    color: 0x94a3b8, emissive: 0x1e293b, emissiveIntensity: 0.55,
    roughness: 0.65, metalness: 0.22, transparent: true, opacity: 0.76, depthWrite: false,
  });
  const tallEdgeMat = new THREE.LineBasicMaterial({ color: 0xe2e8f0, transparent: true, opacity: 0.86 });
  const baseMat = new THREE.MeshStandardMaterial({
    color: 0x334155, emissive: 0x1e293b, emissiveIntensity: 0.65,
    roughness: 0.75, metalness: 0.15, transparent: true, opacity: 0.82, depthWrite: false,
  });
  const baseBorderMat = new THREE.LineBasicMaterial({ color: 0x7dd3fc, transparent: true, opacity: 0.96 });
  for (const w of walls) {
    const h = w.heightY || 2.4;
    const longX = w.sizeX >= w.sizeZ;
    // BoxGeometry material groups: [+X, -X, +Y, -Y, +Z, -Z] -> highlight the 2 end-cap jamb faces flanking the choke gap!
    const mats = longX
      ? [endCapMat, endCapMat, topCapMat, sideMat, sideMat, sideMat]
      : [sideMat, sideMat, topCapMat, sideMat, endCapMat, endCapMat];
    const tallGeo = new THREE.BoxGeometry(w.sizeX, h, w.sizeZ);
    const tallMesh = new THREE.Mesh(tallGeo, mats);
    tallMesh.position.set(w.x, h * 0.5, w.z);
    tallMesh.add(new THREE.LineSegments(new THREE.EdgesGeometry(tallGeo), tallEdgeMat));

    // Continuous architectural floor footprint plinth + bright steel-cyan border (always visible, stopping cleanly at choke jambs!)
    const flatGeo = new THREE.BoxGeometry(w.sizeX, 0.055, w.sizeZ);
    const flatMesh = new THREE.Mesh(flatGeo, baseMat);
    flatMesh.position.set(w.x, 0.028, w.z);
    flatMesh.add(new THREE.LineSegments(new THREE.EdgesGeometry(flatGeo), baseBorderMat));
    flatMesh.visible = true;

    wallRoot.add(tallMesh, flatMesh);
    pairs.push({ tallMesh, flatMesh });
  }
  return pairs;
}
