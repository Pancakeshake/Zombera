/* interior-oracles.js - Hard geometric & pose oracle evaluator for Zombera Interior Lab.
   Validates 5 strict spatial & pose invariants directly against live Three.js Box3 bounds
   and rigged UMA world bone measurements:
     1. floatingPropCount     (|minY - supportY| > 0.03 m OR tabletop footprint overhang)
     2. doorStairBlockedCount (prop intersecting door swing or stair/landing clearance)
     3. propOverlapCount      (prop-prop AABB overlap > 0.03 m on all 3 axes)
     4. backwardsFacingCount  (wall-backed prop facing wall or paired prop facing away)
     5. npcClipCount          (foot grounding, seated shin-vs-cushion clearance, 4-point
                               flat supine contact & faceNormalY >= 0.65, torso clearance) */

function clamp(v, lo, hi) {
  return hi < lo ? (lo + hi) * 0.5 : Math.max(lo, Math.min(hi, v));
}

function aabbOverlap2D(a, b, tol = 0) {
  const ox = Math.min(a.maxX, b.maxX) - Math.max(a.minX, b.minX);
  const oz = Math.min(a.maxZ, b.maxZ) - Math.max(a.minZ, b.minZ);
  return ox > tol && oz > tol ? { ox, oz } : null;
}

function worldSupportBoundsForHost(host) {
  const fb = host.tpl?.surfaces?.flatTopBounds;
  if (!fb) return { minX: host.box.min.x, maxX: host.box.max.x, minZ: host.box.min.z, maxZ: host.box.max.z };
  const cs = Math.cos(host.yaw), sn = Math.sin(host.yaw);
  const corners = [
    [fb.minX, fb.minZ], [fb.maxX, fb.minZ],
    [fb.minX, fb.maxZ], [fb.maxX, fb.maxZ]
  ];
  let minX = Infinity, maxX = -Infinity, minZ = Infinity, maxZ = -Infinity;
  for (const [lx, lz] of corners) {
    const wx = host.worldX + lx * cs + lz * sn;
    const wz = host.worldZ - lx * sn + lz * cs;
    if (wx < minX) minX = wx; if (wx > maxX) maxX = wx;
    if (wz < minZ) minZ = wz; if (wz > maxZ) maxZ = wz;
  }
  return { minX, maxX, minZ, maxZ };
}

export function evaluateInteriorOracles(dressed, npcRecords, propLoaderStats) {
  const violations = [];
  let floatingPropCount = 0;
  let doorStairBlockedCount = 0;
  let propOverlapCount = 0;
  let backwardsFacingCount = 0;
  let npcClipCount = 0;
  let dressedNpcCount = 0;

  const solidFloorProps = dressed.placedProps.filter(p => !p.parentId && p.role !== 'rug');

  // 1. Floating / sunk props + tabletop footprint containment inside host worktop
  for (const p of dressed.placedProps) {
    p.object.updateMatrixWorld(true);
    p.box.setFromObject(p.object);
    const dy = Math.abs(p.box.min.y - p.supportY);
    if (dy > 0.03) {
      floatingPropCount++;
      violations.push({ oracle: 'floatingProp', id: p.id, propId: p.propId, dy: +dy.toFixed(3) });
    }
    if (p.parentId && dressed.placedById.has(p.parentId)) {
      const host = dressed.placedById.get(p.parentId);
      const sb = worldSupportBoundsForHost(host);
      const tol = 0.04;
      const over = Math.max(
        sb.minX - p.box.min.x, p.box.max.x - sb.maxX,
        sb.minZ - p.box.min.z, p.box.max.z - sb.maxZ
      );
      if (over > tol) {
        floatingPropCount++;
        violations.push({ oracle: 'tabletopOverhang', id: p.id, hostId: host.id, overhangM: +over.toFixed(3) });
      }
    }
  }

  // 2. Door & stairwell blocking
  for (const p of solidFloorProps) {
    const p2 = { minX: p.box.min.x, maxX: p.box.max.x, minZ: p.box.min.z, maxZ: p.box.max.z };
    for (const ex of (dressed.exclusionsByFloor[p.floor] || [])) {
      const ov = aabbOverlap2D(p2, ex, 0.04);
      if (ov) {
        doorStairBlockedCount++;
        violations.push({ oracle: 'doorStairBlocked', id: p.id, exKind: ex.kind, ox: +ov.ox.toFixed(2), oz: +ov.oz.toFixed(2) });
        break;
      }
    }
  }

  // 3. Prop-prop interpenetration (> 3 cm on all 3 axes)
  for (let i = 0; i < solidFloorProps.length; i++) {
    const a = solidFloorProps[i];
    for (let j = i + 1; j < solidFloorProps.length; j++) {
      const b = solidFloorProps[j];
      if (a.floor !== b.floor) continue;
      const ox = Math.min(a.box.max.x, b.box.max.x) - Math.max(a.box.min.x, b.box.min.x);
      const oy = Math.min(a.box.max.y, b.box.max.y) - Math.max(a.box.min.y, b.box.min.y);
      const oz = Math.min(a.box.max.z, b.box.max.z) - Math.max(a.box.min.z, b.box.min.z);
      if (ox > 0.03 && oy > 0.03 && oz > 0.03) {
        propOverlapCount++;
        violations.push({ oracle: 'propOverlap', a: a.id, b: b.id, ox: +ox.toFixed(3), oz: +oz.toFixed(3) });
      }
    }
  }

  // 4. Backwards facing (wall-backed inward normal & paired target dot product)
  const wallInward = { N: [0, 1], S: [0, -1], E: [-1, 0], W: [1, 0] };
  for (const p of dressed.placedProps) {
    const fx = Math.sin(p.yaw), fz = Math.cos(p.yaw);
    if (p.wallSnap && wallInward[p.wallSnap]) {
      const [nx, nz] = wallInward[p.wallSnap];
      if (fx * nx + fz * nz < 0.5) {
        backwardsFacingCount++;
        violations.push({ oracle: 'backwardsFacing', id: p.id, reason: `facing into ${p.wallSnap} wall` });
      }
    }
    if (p.pairTargetId && dressed.placedById.has(p.pairTargetId)) {
      const tgt = dressed.placedById.get(p.pairTargetId);
      const dx = tgt.worldX - p.worldX, dz = tgt.worldZ - p.worldZ;
      const len = Math.hypot(dx, dz) || 1;
      const dot = (fx * dx + fz * dz) / len;
      if (dot < 0.65) {
        backwardsFacingCount++;
        violations.push({ oracle: 'backwardsFacing', id: p.id, target: tgt.id, dot: +dot.toFixed(2) });
      }
    }
  }

  // 5. NPC contact, shin-vs-cushion clearance, 4-point flat supine contact, & standing torso clearance
  for (const npc of (npcRecords || [])) {
    const m = npc.metrics;
    if (!m) continue;
    if ((m.wornGarmentCount || 0) > 0) dressedNpcCount++;

    if (m.clipReasons && m.clipReasons.length) {
      npcClipCount += m.clipReasons.length;
      for (const reason of m.clipReasons) {
        violations.push({ oracle: 'npcClip', anchorId: npc.anchor.id, kind: npc.anchor.kind, reason });
      }
    }
    if ((m.posture === 'seated' || m.posture === 'seated_tv' || m.posture === 'seated_desk' || m.posture === 'seated_eat') && typeof m.kneeClearanceM === 'number') {
      if (m.kneeClearanceM < 0.02) {
        npcClipCount++;
        violations.push({ oracle: 'npcClip', anchorId: npc.anchor.id, kind: npc.anchor.kind, reason: `seated knee behind cushion front (${m.kneeClearanceM.toFixed(3)}m)` });
      }
    }
    if (m.posture === 'supine') {
      if (typeof m.faceNormalY === 'number' && m.faceNormalY < 0.65) {
        npcClipCount++;
        violations.push({ oracle: 'npcClip', anchorId: npc.anchor.id, kind: npc.anchor.kind, reason: `Sleep_Supine not face-up (faceNormalY=${m.faceNormalY.toFixed(2)})` });
      }
      if (m.supineContact) {
        const sc = m.supineContact;
        if (sc.maxHeelLiftM > 0.12) {
          npcClipCount++;
          violations.push({ oracle: 'npcClip', anchorId: npc.anchor.id, kind: npc.anchor.kind, reason: `supine heel raised (${sc.maxHeelLiftM.toFixed(3)}m)` });
        }
        if (sc.headLiftM > 0.12) {
          npcClipCount++;
          violations.push({ oracle: 'npcClip', anchorId: npc.anchor.id, kind: npc.anchor.kind, reason: `supine head floating (${sc.headLiftM.toFixed(3)}m)` });
        }
      }
    }
    if (m.posture === 'standing' || m.posture === 'standing_browse' || m.posture === 'standing_reception' || m.posture === 'standing_checkout' || m.posture === 'standing_clerk') {
      const nx = m.hipsWorld.x, nz = m.hipsWorld.z;
      const r = 0.18;
      for (const p of solidFloorProps) {
        if (p.floor !== npc.anchor.floor) continue;
        if (p.box.max.y < npc.anchor.floorY + 0.18) continue;
        const cx = clamp(nx, p.box.min.x, p.box.max.x);
        const cz = clamp(nz, p.box.min.z, p.box.max.z);
        const dist = Math.hypot(nx - cx, nz - cz);
        if (dist < r - 0.04) {
          npcClipCount++;
          violations.push({ oracle: 'npcClip', anchorId: npc.anchor.id, propId: p.id, reason: `standing torso overlaps prop (${dist.toFixed(2)}m)` });
        }
      }
    }
  }

  const failedProps = propLoaderStats?.failedIds || [];
  const totalDefects = floatingPropCount + doorStairBlockedCount + propOverlapCount + backwardsFacingCount + npcClipCount + failedProps.length;
  return {
    ok: totalDefects === 0,
    buildingId: dressed.buildingId,
    placedPropCount: dressed.placedProps.length,
    uniqueLoadedProps: propLoaderStats?.loadedCount || 0,
    failedPropCount: failedProps.length,
    failedProps,
    anchorCount: dressed.anchors.length,
    npcCount: (npcRecords || []).length,
    dressedNpcCount,
    floatingPropCount,
    doorStairBlockedCount,
    propOverlapCount,
    backwardsFacingCount,
    npcClipCount,
    violations
  };
}

export function buildDoorSwingPlanOverlays(THREE, layout, dressed) {
  const byFloor = [];
  if (!THREE || !layout || !dressed) return byFloor;
  const sectorMat = new THREE.MeshBasicMaterial({ color: 0x38bdf8, transparent: true, opacity: 0.18, side: THREE.DoubleSide, depthTest: false });
  const arcMat = new THREE.MeshBasicMaterial({ color: 0x0284c7, transparent: true, opacity: 0.94, side: THREE.DoubleSide, depthTest: false });
  const leafMat = new THREE.MeshBasicMaterial({ color: 0x0369a1, transparent: true, opacity: 0.96, side: THREE.DoubleSide, depthTest: false });
  const roomKindAt = (lvl, x, z) => {
    for (const rm of (lvl.rooms || [])) {
      for (const rc of (rm.rects || [])) {
        const x0 = Math.min(rc[0], rc[2]), x1 = Math.max(rc[0], rc[2]), z0 = Math.min(rc[1], rc[3]), z1 = Math.max(rc[1], rc[3]);
        if (x >= x0 && x <= x1 && z >= z0 && z <= z1) return /hall|corr|stair|entry/i.test(`${rm.id} ${rm.type}`) ? 'hall' : 'room';
      }
    }
    return null;
  };
  const addLeaf = (grp, hx, hz, y, cdx, cdz, odx, odz, r) => {
    const segs = 16, pts = [];
    for (let i = 0; i <= segs; i++) { const t = (i / segs) * Math.PI * 0.5; pts.push([hx + r * (Math.cos(t) * cdx + Math.sin(t) * odx), hz + r * (Math.cos(t) * cdz + Math.sin(t) * odz)]); }
    const sPos = [], rPos = [], rw = 0.036;
    for (let i = 0; i < segs; i++) {
      const [x0, z0] = pts[i], [x1, z1] = pts[i + 1];
      sPos.push(hx, y, hz, x0, y, z0, x1, y, z1);
      const ix0 = hx + (x0 - hx) * (1 - rw / r), iz0 = hz + (z0 - hz) * (1 - rw / r);
      const ix1 = hx + (x1 - hx) * (1 - rw / r), iz1 = hz + (z1 - hz) * (1 - rw / r);
      rPos.push(ix0, y + 0.002, iz0, x0, y + 0.002, z0, x1, y + 0.002, z1, ix0, y + 0.002, iz0, x1, y + 0.002, z1, ix1, y + 0.002, iz1);
    }
    const sg = new THREE.BufferGeometry(); sg.setAttribute('position', new THREE.Float32BufferAttribute(sPos, 3));
    const sm = new THREE.Mesh(sg, sectorMat); sm.renderOrder = 14; grp.add(sm);
    const rg = new THREE.BufferGeometry(); rg.setAttribute('position', new THREE.Float32BufferAttribute(rPos, 3));
    const rm = new THREE.Mesh(rg, arcMat); rm.renderOrder = 15; grp.add(rm);
    const lf = new THREE.Mesh(new THREE.PlaneGeometry(0.055, r), leafMat);
    lf.rotation.order = 'YXZ'; lf.rotation.x = -Math.PI * 0.5; lf.rotation.y = Math.atan2(odx, odz);
    lf.position.set(hx + odx * r * 0.5, y + 0.004, hz + odz * r * 0.5); lf.renderOrder = 15; grp.add(lf);
    const pin = new THREE.Mesh(new THREE.CircleGeometry(0.068, 12), arcMat);
    pin.rotation.x = -Math.PI * 0.5; pin.position.set(hx, y + 0.006, hz); pin.renderOrder = 16; grp.add(pin);
  };
  for (let li = 0; li < (layout.levels || []).length; li++) {
    const lvl = layout.levels[li], floorY = Number.isFinite(Number(lvl?.floorY)) ? Number(lvl.floorY) : li * 3.0;
    const grp = new THREE.Group(); grp.name = `plan-door-arcs-f${li}`; grp.visible = false;
    const y = floorY + 0.16;
    for (const op of (lvl?.openings || [])) {
      const kind = String(op.kind || 'door').toLowerCase();
      if (kind.includes('win') || kind.includes('store') || kind.includes('shop') || kind.includes('arch')) continue;
      const axis = String(op.axis || 'x').toLowerCase(), line = Number(op.line || 0), start = Number(op.start || 0), w = Math.max(0.55, Number(op.width || 0.9));
      const mid = start + w * 0.5, isDbl = w >= 1.35, r = isDbl ? w * 0.5 : w;
      if (axis === 'x') {
        const sP = roomKindAt(lvl, mid, line + 0.45), sM = roomKindAt(lvl, mid, line - 0.45);
        const dirL = (sP === 'room' && sM !== 'room') ? 1 : ((sM === 'room' && sP !== 'room') ? -1 : (sP ? 1 : -1));
        const h0 = dressed.toWorld(start, y, line); addLeaf(grp, h0.x, h0.z, y, 1, 0, 0, -dirL, r);
        if (isDbl) { const h1 = dressed.toWorld(start + w, y, line); addLeaf(grp, h1.x, h1.z, y, -1, 0, 0, -dirL, r); }
      } else {
        const sP = roomKindAt(lvl, line + 0.45, mid), sM = roomKindAt(lvl, line - 0.45, mid);
        const dirX = (sP === 'room' && sM !== 'room') ? 1 : ((sM === 'room' && sP !== 'room') ? -1 : (sP ? 1 : -1));
        const h0 = dressed.toWorld(line, y, start); addLeaf(grp, h0.x, h0.z, y, 0, -1, dirX, 0, r);
        if (isDbl) { const h1 = dressed.toWorld(line, y, start + w); addLeaf(grp, h1.x, h1.z, y, 0, 1, dirX, 0, r); }
      }
    }
    byFloor.push(grp);
  }
  return byFloor;
}
