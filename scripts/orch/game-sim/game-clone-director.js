/* game-clone-director.js - Closes the visual & interactive parity gap between Game Sim and
   live Unity Zombera: real-time 2048px PCFSoftShadowMap sun shadows, clean Unity gameplay
   mode (hiding Workbench debug clutter), authentic ground selection/target rings & move
   chevron, 3D RightHand weapons, cursor-snapping Build Ghost, direct click-to-shoot/move,
   live vehicle driving, and real Unity audio triggers. */

import { hAt } from '/world-viewer/app/world-loaders.js';
import { createWeaponAttachmentManager } from './unity-weapons-3d.js';
import { createCloneVehicleDriver } from './game-clone-drive.js';
import { createCloneHorseRider } from './unity-horse-3d.js';
import { createCloneHudFx } from './game-clone-hud-fx.js';
import { createDoorInteractionController, handleUnityGameplayKey } from './game-clone-doors-input.js';
import { createNightStreetLightsLayer } from '/world-viewer/app/building-exterior-mat.js';
import { createUnityRtsGhosts } from './unity-rts-ghosts.js';
import { createUnityFireAndWater } from './unity-fire-water-3d.js';
import { createUnityDigAndCrops } from './unity-dig-crops-3d.js';
import { createCloneSystemsHub } from './game-clone-systems-hub.js';

export function createGameCloneDirector(THREE, vp, st, extra, microSplat, audio) {
  const { unityHud, playtest, stepNow } = extra;
  const weapons3d = createWeaponAttachmentManager(THREE, vp.scene);
  const driver = createCloneVehicleDriver(THREE, vp, st, extra, audio);
  const horse = createCloneHorseRider(THREE, vp, st, { ...extra, driver }, audio);
  const doors = createDoorInteractionController(THREE, vp);
  const hudFx = createCloneHudFx(vp, st, extra, audio, driver, horse);
  const streetLights = createNightStreetLightsLayer(THREE, vp.worldGroup);
  const fireWater = createUnityFireAndWater(THREE, vp, audio);
  const terrainYAt = (x, z) => (vp.world.terrain ? hAt(vp.world.terrain, x, z) : 0);
  const digCrops = createUnityDigAndCrops(THREE, vp, { ...extra, terrainYAt }, audio);
  const systemsHub = createCloneSystemsHub(THREE, vp, st, { ...extra, driver, horse, hudFx, fireWater, digCrops }, audio, terrainYAt);

  // 1. Real-time PCFSoftShadowMap Directional Sun Shadow Rig
  const sun = vp.sun;
  vp.renderer.shadowMap.enabled = true;
  vp.renderer.shadowMap.type = THREE.PCFSoftShadowMap;
  if (!sun.target.parent) vp.scene.add(sun.target);
  sun.castShadow = true; sun.shadow.mapSize.set(2048, 2048);
  Object.assign(sun.shadow.camera, { left: -88, right: 88, top: 88, bottom: -88, near: 10, far: 360 });
  sun.shadow.bias = -0.0005; sun.shadow.normalBias = 0.05;
  sun.shadow.camera.updateProjectionMatrix();

  // 2. Authentic Unity Ground Rings, Move Chevron, Enemy Reticle & 3D Build Ghost
  const fxRoot = new THREE.Group(); fxRoot.name = 'gs-clone-gameplay-rings';
  vp.scene.add(fxRoot);

  const mkRing = (r0, r1, seg, col, op) => {
    const m = new THREE.Mesh(new THREE.RingGeometry(r0, r1, seg), new THREE.MeshBasicMaterial({ color: col, side: THREE.DoubleSide, transparent: true, opacity: op, depthWrite: false }));
    m.rotation.x = -Math.PI * 0.5; m.visible = false; return m;
  };
  const playerRing = mkRing(0.46, 0.62, 28, 0x4ade80, 0.78);
  const hoverTargetRing = mkRing(0.55, 0.76, 28, 0xf87171, 0.88);
  const orderChevron = mkRing(0.28, 0.66, 4, 0xfbbf24, 0.9);

  const ghostMat = new THREE.MeshStandardMaterial({ color: 0x34d399, transparent: true, opacity: 0.46, depthWrite: false, roughness: 0.5 });
  const ghostWireMat = new THREE.LineBasicMaterial({ color: 0x6ee7b7, transparent: true, opacity: 0.95 });
  const buildGhost = new THREE.Group();
  buildGhost.visible = false;
  let ghostPieceKey = '';
  let ghostYawDeg = 0;
  let ghostPos = new THREE.Vector3();

  fxRoot.add(playerRing, hoverTargetRing, orderChevron, buildGhost);

  const squadRings = new Map();
  let lastHudMode = false;
  let savedWorkbenchLayers = null;
  let orderPulse = 0;
  let hoveredZombieId = null;
  let lastPlayerX = 0, lastPlayerZ = 0;
  let shadowTagAccum = 0;
  let squadFireAccum = 0;
  let lastAttackAt = 0;

  const raycaster = new THREE.Raycaster();
  const ptrNdc = new THREE.Vector2();
  let cursorClient = { x: 0, y: 0, inside: false };
  let lmbDown = null;
  let rmbDown = null;

  function ensureShadowFlags() {
    if (vp.world.buildingsMesh && !vp.world.buildingsMesh.castShadow) {
      vp.world.buildingsMesh.castShadow = true;
      vp.world.buildingsMesh.receiveShadow = true;
    }
    if (vp.world.terrainApi && vp.world.terrainApi.mesh && !vp.world.terrainApi.mesh.receiveShadow) {
      vp.world.terrainApi.mesh.receiveShadow = true;
    }
    for (const v of vp.realCars.values()) {
      if (v.root && !v.root.userData._sh) {
        v.root.userData._sh = true;
        v.root.traverse(n => { if (n.isMesh) { n.castShadow = true; n.receiveShadow = true; } });
      }
    }
  }

  function syncHudClutterMode() {
    const hudOn = Boolean(unityHud && unityHud.isEnabled && unityHud.isEnabled());
    if (hudOn !== lastHudMode) {
      lastHudMode = hudOn;
      if (hudOn) {
        savedWorkbenchLayers = { roadFaults: vp.layers.roadFaults, rings: vp.layers.rings, overlays: vp.layers.overlays };
        vp.setLayer('roadFaults', false); vp.setLayer('rings', false); vp.setLayer('overlays', false);
      } else if (savedWorkbenchLayers) {
        vp.setLayer('roadFaults', savedWorkbenchLayers.roadFaults); vp.setLayer('rings', savedWorkbenchLayers.rings);
        if (savedWorkbenchLayers.overlays !== undefined) vp.setLayer('overlays', savedWorkbenchLayers.overlays);
        savedWorkbenchLayers = null;
      }
    }
    const showDebugLabels = !hudOn;
    if (vp.playerVisual && vp.playerVisual.setLabelVisible) vp.playerVisual.setLabelVisible(showDebugLabels);
    for (const sq of vp.realSquad.values()) {
      if (sq && sq.setLabelVisible) sq.setLabelVisible(showDebugLabels);
    }
    const intGrp = (vp.worldGroup && vp.worldGroup.getObjectByName('sim-interiors-live')) || (vp.scene && vp.scene.getObjectByName('sim-interiors-live'));
    if (intGrp) {
      intGrp.userData.hideLabels = !showDebugLabels;
      intGrp.traverse(n => { if (n.isSprite) n.visible = showDebugLabels; });
    }
  }

  function syncWeapons3D() {
    const ps = playtest && playtest.getState ? playtest.getState() : null;
    const c = ps && ps.combat ? ps.combat : null;
    if (vp.playerVisual) {
      weapons3d.syncActorWeapon(vp.playerVisual, c ? c.equippedWeaponId : 'glock', c ? c.equippedWeaponName : 'Glock', c ? c.isMelee : false);
    }
    let idx = 0;
    for (const sq of vp.realSquad.values()) {
      const roleGun = (idx++ % 2) === 0 ? ['m14', 'M14 Rifle', false] : ['fire_axe', 'Fire Axe', true];
      weapons3d.syncActorWeapon(sq, roleGun[0], roleGun[1], roleGun[2]);
    }
  }

  function rebuildGhostMesh(pieceDef) {
    while (buildGhost.children.length) {
      const ch = buildGhost.children[0];
      buildGhost.remove(ch);
      if (ch.geometry) ch.geometry.dispose();
    }
    const fp = (pieceDef && pieceDef.footprint) || [2.4, 2.6, 0.45];
    const w = Math.max(0.8, Number(fp[0]) || 2.4);
    const h = Math.max(1.0, Number(fp[1]) > 0.2 ? Number(fp[1]) : 2.6);
    const d = Math.max(0.35, Number(fp[2]) || 0.45);
    const geo = new THREE.BoxGeometry(w, h, d);
    const solid = new THREE.Mesh(geo, ghostMat);
    solid.position.y = h * 0.5;
    const wire = new THREE.LineSegments(new THREE.EdgesGeometry(geo), ghostWireMat);
    wire.position.y = h * 0.5;
    buildGhost.add(solid, wire);
  }

  function getSelectedBuildPiece() {
    const bs = unityHud && unityHud.getBuildState ? unityHud.getBuildState() : null;
    if (!bs || !bs.buildMode) return null;
    const cat = playtest && playtest.getCatalog ? playtest.getCatalog() : null;
    const list = (cat && cat.buildPieces) || [];
    return list.find(p => p.id === bs.selectedBuildId) || list[0] || { id: 'wall', footprint: [2.4, 2.6, 0.45] };
  }

  function raycastTerrainAtClient(cx, cy) {
    const rect = vp.renderer.domElement.getBoundingClientRect();
    if (cx < rect.left || cx > rect.right || cy < rect.top || cy > rect.bottom) return null;
    ptrNdc.x = ((cx - rect.left) / rect.width) * 2 - 1;
    ptrNdc.y = -((cy - rect.top) / rect.height) * 2 + 1;
    raycaster.setFromCamera(ptrNdc, vp.camera);
    const targets = [];
    if (vp.world.realRoadMesh && vp.world.realRoadMesh.visible) targets.push(vp.world.realRoadMesh);
    if (vp.world.lotsMesh && vp.world.lotsMesh.visible) targets.push(vp.world.lotsMesh);
    if (vp.world.terrainApi && vp.world.terrainApi.mesh && vp.world.terrainApi.mesh.visible) targets.push(vp.world.terrainApi.mesh);
    if (!targets.length) return null;
    const hits = raycaster.intersectObjects(targets, false);
    return hits.length ? hits[0].point : null;
  }

  function pickZombieAtClient(cx, cy) {
    const rect = vp.renderer.domElement.getBoundingClientRect();
    if (cx < rect.left || cx > rect.right || cy < rect.top || cy > rect.bottom) return null;
    ptrNdc.x = ((cx - rect.left) / rect.width) * 2 - 1;
    ptrNdc.y = -((cy - rect.top) / rect.height) * 2 + 1;
    raycaster.setFromCamera(ptrNdc, vp.camera);
    const ray = raycaster.ray;
    let best = null, bestDist = 1.65;
    for (const [id, z] of vp.zStates) {
      const zp = new THREE.Vector3(z.x, z.y + 0.95, z.z);
      const d = ray.distanceToPoint(zp);
      if (d < bestDist) { bestDist = d; best = { id, x: z.x, y: z.y, z: z.z }; }
    }
    return best;
  }

  function triggerOrderChevron(x, z, colorHex) {
    const y = vp.world.terrain ? hAt(vp.world.terrain, x, z) : 0;
    orderChevron.position.set(x, y + 0.14, z);
    orderChevron.material.color.setHex(colorHex || 0xfbbf24);
    orderChevron.visible = true;
    orderPulse = 1.0;
  }

  async function triggerDirectAttack(target) {
    const now = performance.now();
    if (now - lastAttackAt < 180) return;
    lastAttackAt = now;
    const ps = playtest && playtest.getState ? playtest.getState() : null;
    const c = ps && ps.combat ? ps.combat : {};
    const p = vp.getPlayerPos();
    const aimYaw = target ? Math.atan2(target.x - p.x, target.z - p.z) : p.yaw;
    if (vp.playerState) vp.playerState.tyaw = aimYaw;

    if (c.isMelee) {
      audio.playBank('melee.swing', { volume: 0.78 });
      const res = await playtest.act('combat.melee', target ? { targetId: target.id } : {});
      const dmg = res && res.detail ? (res.detail.damage || 0) : 0;
      if (dmg > 0) audio.playBank('melee.hit', { volume: 0.8, delayMs: 90 });
      systemsHub.onCombatEvent({ kind: 'melee', x: p.x, y: p.y, z: p.z, yaw: aimYaw, hit: dmg > 0, heavy: dmg >= 35, killed: Boolean(res?.detail?.killed), target });
    } else {
      const muzzle = weapons3d.getMuzzleWorldPos(vp.playerVisual, new THREE.Vector3(p.x, p.y + 1.38, p.z));
      weapons3d.spawnMuzzleFlash(muzzle);
      audio.playFirearm(c.equippedWeaponId, c.equippedWeaponName);
      const args = (target && target.id >= 0) ? { targetId: target.id, aimYaw } : { aimYaw };
      const res = await playtest.act('combat.fire', args);
      const hitP = res && res.detail ? (res.detail.hitPellets || 0) : 0;
      if (res && res.detail && res.detail.empty) audio.playBank('gun.dryfire', { volume: 0.85 });
      else if (hitP > 0) audio.playBank('bullet.flesh', { volume: 0.7, delayMs: 65 });
      systemsHub.onCombatEvent({ kind: 'fire', x: muzzle.x, y: muzzle.y, z: muzzle.z, yaw: aimYaw, hit: hitP > 0, killed: Boolean(res?.detail?.killed), target });
      if (res && res.detail && res.detail.killed) {
        audio.playBank('zombie.death', { volume: 0.75, delayMs: 110 });
        if (target && target.id >= 0 && vp.playtestFx && vp.playtestFx.spawnCorpse) vp.playtestFx.spawnCorpse(target.x, target.y, target.z, aimYaw);
      }
    }
    if (unityHud && unityHud.renderAll) unityHud.renderAll();
    if (stepNow) stepNow(1);
  }

  function bindInputListeners() {
    const dom = vp.renderer.domElement;
    dom.addEventListener('pointermove', ev => {
      cursorClient = { x: ev.clientX, y: ev.clientY, inside: true };
    });
    dom.addEventListener('pointerleave', () => { cursorClient.inside = false; });

    dom.addEventListener('pointerdown', ev => {
      if (ev.button === 0) lmbDown = [ev.clientX, ev.clientY];
      if (ev.button === 2) rmbDown = [ev.clientX, ev.clientY];
    });

    window.addEventListener('pointerup', ev => {
      const hudOn = Boolean(unityHud && unityHud.isEnabled && unityHud.isEnabled());
      const modalOpen = Boolean(unityHud && unityHud.hasOpenModal && unityHud.hasOpenModal());
      if (ev.button === 0 && lmbDown) {
        const moved = Math.hypot(ev.clientX - lmbDown[0], ev.clientY - lmbDown[1]);
        lmbDown = null;
        if (moved >= 6 || modalOpen) return;
        const piece = getSelectedBuildPiece();
        if (hudOn && piece) {
          const hit = raycastTerrainAtClient(ev.clientX, ev.clientY);
          if (hit) {
            const sx = Math.round(hit.x * 2) * 0.5;
            const sz = Math.round(hit.z * 2) * 0.5;
            const bs = unityHud.getBuildState();
            playtest.act('build.place', { pieceId: piece.id, tier: bs.buildTier || 1, x: sx, y: hit.y, z: sz, yawDeg: ghostYawDeg, free: true });
            audio.playBank('build.place', { volume: 0.85 });
            stepNow(1);
          }
          return;
        }
        if (hudOn && !driver.isDriving()) {
          const zHit = pickZombieAtClient(ev.clientX, ev.clientY);
          if (zHit) { triggerDirectAttack(zHit); return; }
          const ps = playtest && playtest.getState ? playtest.getState() : null;
          if (ps && ps.combat && !ps.combat.isMelee) {
            const aimPt = raycastTerrainAtClient(ev.clientX, ev.clientY);
            if (aimPt) { triggerDirectAttack({ id: -1, x: aimPt.x, y: aimPt.y, z: aimPt.z }); return; }
          }
        }
      }
      if (ev.button === 2 && rmbDown) {
        const moved = Math.hypot(ev.clientX - rmbDown[0], ev.clientY - rmbDown[1]);
        rmbDown = null;
        if (rtsGhosts.justCommittedPreview() || moved >= 6 || !hudOn || modalOpen || driver.isDriving()) return;
        const zHit = pickZombieAtClient(ev.clientX, ev.clientY);
        if (zHit) {
          st.pendingSquadOrder = { order: 'AttackMove', x: zHit.x, z: zHit.z };
          triggerOrderChevron(zHit.x, zHit.z, 0xf87171);
          rtsGhosts.showOrderLines(zHit.x, zHit.z, undefined, 0xf87171);
          triggerDirectAttack(zHit);
          return;
        }
        const pt = raycastTerrainAtClient(ev.clientX, ev.clientY);
        if (pt) {
          st.pendingPlayerTarget = { x: pt.x, z: pt.z };
          st.pendingSquadOrder = { order: ev.shiftKey ? 'AttackMove' : 'MoveTo', x: pt.x, z: pt.z };
          triggerOrderChevron(pt.x, pt.z, ev.shiftKey ? 0xf87171 : 0x4ade80);
          rtsGhosts.showOrderLines(pt.x, pt.z, undefined, ev.shiftKey ? 0xf87171 : 0x4ade80);
          audio.playBank('ui.click', { volume: 0.35 });
          stepNow(1);
        }
      }
    });

    window.addEventListener('keydown', ev => handleUnityGameplayKey(ev, {
      st, vp, unityHud, playtest, stepNow, audio, driver, horse, fireWater, digCrops,
      getHoveredZombie: () => { const z = hoveredZombieId !== null ? vp.zStates.get(hoveredZombieId) : null; return z ? { id: z.id, x: z.x, y: z.y, z: z.z } : null; },
      triggerDirectAttack, triggerOrderChevron,
      raycastCursor: () => cursorClient.inside ? raycastTerrainAtClient(cursorClient.x, cursorClient.y) : null,
      getBuildYaw: () => ghostYawDeg, setBuildYaw: deg => { ghostYawDeg = deg; }
    }));
  }

  const rtsGhosts = createUnityRtsGhosts(THREE, vp, st, extra, {
    raycastTerrainAtClient, getTerrainY: terrainYAt,
    getSelectedSquadIds: () => hudFx.getSelectedSquadIds(),
    getActiveFormation: () => (unityHud && unityHud.getActiveFormation ? unityHud.getActiveFormation() : (st.squadFormation || 'DefaultMovement')),
    onCommitMove: (x, z) => {
      st.pendingPlayerTarget = { x, z }; st.pendingSquadOrder = { order: 'MoveTo', x, z };
      triggerOrderChevron(x, z, 0x34d399); audio.playBank('ui.click', { volume: 0.42 }); stepNow(1);
    },
    isBlocked: () => !Boolean(unityHud && unityHud.isEnabled && unityHud.isEnabled())
      || Boolean(unityHud && unityHud.hasOpenModal && unityHud.hasOpenModal())
      || Boolean(unityHud && unityHud.getBuildState && unityHud.getBuildState().buildMode)
      || driver.isDriving() || Boolean(hudFx.dialogue && hudFx.dialogue.isOpen())
  });

  function updateGroundRingsAndGhost(dt) {
    const hudOn = Boolean(unityHud && unityHud.isEnabled && unityHud.isEnabled());
    const p = vp.getPlayerPos();
    const groundY = vp.world.terrain ? hAt(vp.world.terrain, p.x, p.z) : p.y;
    const py = horse.isMounted() ? groundY : Math.max(p.y, groundY);

    playerRing.renderOrder = 6;
    playerRing.visible = hudOn && vp.playerState && vp.playerState.active && !driver.isDriving();
    if (playerRing.visible) playerRing.position.set(p.x, py + 0.14, p.z);

    // Subtle ground rings under squadmates in Unity HUD mode
    const activeSq = new Set();
    const selArr = hudFx.getSelectedSquadIds ? hudFx.getSelectedSquadIds() : null;
    const selIds = selArr ? new Set(selArr) : null;
    if (hudOn) {
      for (const [id, m] of vp.squadStates) {
        activeSq.add(id);
        let r = squadRings.get(id);
        if (!r) {
          r = new THREE.Mesh(
            new THREE.RingGeometry(0.40, 0.54, 24),
            new THREE.MeshBasicMaterial({ color: 0x38bdf8, side: THREE.DoubleSide, transparent: true, opacity: 0.72, depthWrite: false })
          );
          r.rotation.x = -Math.PI * 0.5;
          r.renderOrder = 6;
          fxRoot.add(r);
          squadRings.set(id, r);
        }
        const isSel = selIds && selIds.has(id);
        r.material.color.setHex(isSel ? 0x4ade80 : 0x38bdf8);
        const sy = Math.max(m.y, vp.world.terrain ? hAt(vp.world.terrain, m.x, m.z) : m.y);
        r.position.set(m.x, sy + 0.13, m.z);
        r.visible = true;
      }
    }
    for (const [id, r] of squadRings) {
      if (!activeSq.has(id)) r.visible = false;
    }

    if (orderPulse > 0) {
      orderPulse = Math.max(0, orderPulse - dt * 1.4);
      orderChevron.scale.setScalar(0.85 + (1 - orderPulse) * 0.7);
      orderChevron.material.opacity = orderPulse * 0.9;
      orderChevron.rotation.z += dt * 2.5;
      if (orderPulse <= 0) orderChevron.visible = false;
    }

    // Hover zombie reticle & 3D Build Ghost
    const piece = hudOn ? getSelectedBuildPiece() : null;
    if (piece && cursorClient.inside) {
      const key = piece.id + '|' + (piece.footprint ? piece.footprint.join(',') : '');
      if (key !== ghostPieceKey) { ghostPieceKey = key; rebuildGhostMesh(piece); }
      const pt = raycastTerrainAtClient(cursorClient.x, cursorClient.y);
      if (pt) {
        ghostPos.set(Math.round(pt.x * 2) * 0.5, pt.y, Math.round(pt.z * 2) * 0.5);
        buildGhost.position.copy(ghostPos);
        buildGhost.rotation.y = (ghostYawDeg * Math.PI) / 180;
        buildGhost.visible = true;
      } else buildGhost.visible = false;
      hoverTargetRing.visible = false;
      hoveredZombieId = null;
    } else {
      buildGhost.visible = false;
      if (hudOn && cursorClient.inside && !driver.isDriving()) {
        const zHit = pickZombieAtClient(cursorClient.x, cursorClient.y);
        if (zHit) {
          hoveredZombieId = zHit.id;
          const zy = Math.max(zHit.y, vp.world.terrain ? hAt(vp.world.terrain, zHit.x, zHit.z) : zHit.y);
          hoverTargetRing.renderOrder = 6;
          hoverTargetRing.position.set(zHit.x, zy + 0.15, zHit.z);
          hoverTargetRing.visible = true;
        } else {
          hoveredZombieId = null;
          hoverTargetRing.visible = false;
        }
      } else {
        hoveredZombieId = null;
        hoverTargetRing.visible = false;
      }
    }
  }

  function tickSquadEngagement(dt) {
    squadFireAccum += dt;
    if (squadFireAccum < 1.15 || !vp.zStates.size || !vp.squadStates.size) return;
    squadFireAccum = 0;
    for (const [sid, m] of vp.squadStates) {
      let near = null, bestD = 24;
      for (const z of vp.zStates.values()) {
        const d = Math.hypot(z.x - m.x, z.z - m.z);
        if (d < bestD) { bestD = d; near = z; }
      }
      if (!near) continue;
      const sqVis = vp.realSquad.get(sid);
      const muz = weapons3d.getMuzzleWorldPos(sqVis, new THREE.Vector3(m.x, m.y + 1.35, m.z));
      weapons3d.spawnMuzzleFlash(muz);
      if (vp.playtestFx && vp.playtestFx.spawnLocalTracer) {
        vp.playtestFx.spawnLocalTracer(muz.x, muz.y, muz.z, near.x, near.y + 1.15, near.z, 0xffe066);
      }
      audio.playBank('gun.rifle', { volume: 0.28, pitchJitter: 0.1 });
      break;
    }
  }

  function tick(dt, envState) {
    syncHudClutterMode();
    driver.tick(dt, envState); horse.tick(dt); weapons3d.tick(dt); rtsGhosts.tick(dt);
    tickSquadEngagement(dt);

    sun.updateMatrixWorld();
    if (sun.shadow && sun.shadow.updateMatrices) sun.shadow.updateMatrices(sun);
    const shadowStr = envState ? Math.max(0.18, 0.78 * (1 - (envState.lightDim01 || 0) * 0.65) * Math.max(0.25, envState.day01 || 0.25)) : 0.72;
    microSplat.applyShadow(sun, shadowStr);

    const p = vp.getPlayerPos();
    fireWater.tick(dt, envState, p); digCrops.tick(dt, envState); systemsHub.tick(dt, envState);
    const nightAmt = envState && typeof envState.day01 === 'number' ? Math.max(0, 1 - envState.day01 * 1.45) : 0;
    if (vp.worldGroup?.userData?.setBuildingNightFactor) vp.worldGroup.userData.setBuildingNightFactor(nightAmt);
    streetLights.setNightFactor(nightAmt);
    shadowTagAccum += dt;
    if (shadowTagAccum >= 0.4) {
      shadowTagAccum = 0; ensureShadowFlags(); syncWeapons3D();
      const psNow = playtest?.getState ? playtest.getState() : null;
      if (psNow?.inventory && vp.playerVisual?.anim?.syncEquippedOutfit) vp.playerVisual.anim.syncEquippedOutfit(psNow.inventory.equippedSlots);
      if (nightAmt > 0.12) streetLights.syncFromScene(vp.worldGroup, p.x, p.z, terrainYAt);
      if (st.lastFrame?.playtestOverlay) {
        if (vp.playtestFx?.syncBaseProps) vp.playtestFx.syncBaseProps(st.lastFrame.playtestOverlay, p, terrainYAt, envState ? envState.day01 : 0.85);
        fireWater.syncFromBaseProps(st.lastFrame.playtestOverlay.structures, terrainYAt);
        digCrops.syncFromBackendPlots(st.lastFrame.playtestOverlay.farmPlots, terrainYAt);
      }
      systemsHub.syncSlow(st.lastFrame);
    }

    updateGroundRingsAndGhost(dt);
    const hudOn = Boolean(unityHud && unityHud.isEnabled && unityHud.isEnabled());
    const modalOpen = Boolean(unityHud && unityHud.hasOpenModal && unityHud.hasOpenModal());
    const bs = unityHud && unityHud.getBuildState ? unityHud.getBuildState() : null;
    const hoveredDoor = doors.tick(dt, hudOn, cursorClient, modalOpen || Boolean(bs && bs.buildMode) || driver.isDriving());
    if (hoveredDoor && Math.abs((hoveredDoor.targetAngle || 0) - (hoveredDoor.currentAngle || 0)) > 0.005) doors.trackDoor(hoveredDoor);
    const baseInts = vp.playtestFx && vp.playtestFx.getBaseInteractables ? vp.playtestFx.getBaseInteractables() : [];
    const extraInts = digCrops.getInteractables().concat(systemsHub.getInteractables());
    hudFx.tick(dt, hoveredZombieId, extraInts.length ? baseInts.concat(extraInts) : baseInts, { cursorClient, hoveredDoor, mounted: horse.isMounted() });
    audio.syncEnvironment(envState, dt);

    if (!driver.isDriving() && !horse.isMounted() && vp.playerState && vp.playerState.active) {
      const spd = dt > 1e-4 ? Math.hypot(p.x - lastPlayerX, p.z - lastPlayerZ) / dt : 0;
      lastPlayerX = p.x; lastPlayerZ = p.z;
      audio.tickFootsteps(spd, dt, 'concrete');
    }
  }

  bindInputListeners();
  ensureShadowFlags();

  return {
    tick, driver, horse, doors, weapons3d, audio, hudFx, systemsHub,
    rtsGhosts, fireWater, digCrops, dialogue: hudFx.dialogue, worldMap: unityHud && unityHud.worldMap,
    ...systemsHub.exposed,
    setBuildGhostYaw: deg => { ghostYawDeg = ((Number(deg) || 0) % 360 + 360) % 360; },
    getStats: () => ({
      shadowsEnabled: vp.renderer.shadowMap.enabled, shadowMapReady: Boolean(sun.shadow && sun.shadow.map),
      driving: driver.isDriving(), speedKmh: driver.getSpeedKmh(),
      mountedHorse: horse.isMounted(), horseGait: horse.getGait(),
      garments: vp.playerVisual?.anim?.getGarmentStats ? vp.playerVisual.anim.getGarmentStats() : null,
      streetLights: streetLights.getStats(), rtsGhosts: rtsGhosts.getStats(),
      fireWater: fireWater.getStats(), digCrops: digCrops.getStats(), systemsHub: systemsHub.getStats(),
      dialogue: hudFx.dialogue ? hudFx.dialogue.getStats() : null,
      worldMap: unityHud && unityHud.worldMap ? unityHud.worldMap.getStats() : null,
      selectedSquadCount: hudFx.getSelectedSquadIds ? hudFx.getSelectedSquadIds().length : 0,
      audio: audio.getStats()
    })
  };
}
