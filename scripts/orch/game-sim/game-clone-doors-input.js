/* game-clone-doors-input.js - Faithful port of Unity's PlayerInputController.DoorInteraction.cs
   (gold #FFD14D door leaf hover highlight + smooth 90-deg hinge swing animation) and exact
   GameplayInputBindings.cs hotkeys (C crouch, Z prone/crawl, 1-5 squad commands, J horse,
   G vehicle, R reload, F attack, H horn/gallop). */

const DOOR_HOVER_HEX = 0xffd14d;

export function createDoorInteractionController(THREE, vp) {
  const raycaster = new THREE.Raycaster();
  const ndc = new THREE.Vector2();
  const activeDoors = new Set();
  let hoveredDoor = null;
  let scanAccum = 0;

  function setDoorTint(door, hex) {
    if (!door || !door.leaf || !door.leaf.material || !door.leaf.material.color) return;
    door.leaf.material.color.setHex(hex);
  }

  function clearHover() {
    if (!hoveredDoor) return;
    setDoorTint(hoveredDoor, hoveredDoor.baseHex || 0x8b623f);
    hoveredDoor = null;
  }

  function pickDoorAtClient(cx, cy) {
    const intGrp = vp.worldGroup && vp.worldGroup.getObjectByName('sim-interiors-live');
    if (!intGrp || !intGrp.visible || !intGrp.children.length) return null;
    const rect = vp.renderer.domElement.getBoundingClientRect();
    if (cx < rect.left || cx > rect.right || cy < rect.top || cy > rect.bottom) return null;
    ndc.x = ((cx - rect.left) / rect.width) * 2 - 1;
    ndc.y = -((cy - rect.top) / rect.height) * 2 + 1;
    raycaster.setFromCamera(ndc, vp.camera);
    const hits = raycaster.intersectObjects(intGrp.children, true);
    for (let i = 0; i < hits.length; i++) {
      const d = hits[i].object && hits[i].object.userData && hits[i].object.userData.interactiveDoor;
      if (d && d.pivot) return d;
    }
    return null;
  }

  function toggleDoor(door, audio) {
    if (!door || !door.pivot) return false;
    door.open = !door.open;
    door.targetAngle = door.open ? Math.PI * 0.48 : 0;
    activeDoors.add(door);
    if (audio && audio.playBank) {
      audio.playBank(door.open ? 'door.open' : 'door.close', { volume: 0.75 });
    }
    return door.open;
  }

  function tick(dt, hudOn, cursorClient, blocked) {
    // Animate all swinging doors smoothly toward their target hinge angle
    const rate = Math.min(1, dt * 10.5);
    for (const d of activeDoors) {
      if (!d.pivot || !d.pivot.parent) { activeDoors.delete(d); continue; }
      const diff = (d.targetAngle || 0) - (d.currentAngle || 0);
      if (Math.abs(diff) < 0.004) {
        d.currentAngle = d.targetAngle || 0;
        d.pivot.rotation.y = d.currentAngle;
        activeDoors.delete(d);
      } else {
        d.currentAngle = (d.currentAngle || 0) + diff * rate;
        d.pivot.rotation.y = d.currentAngle;
      }
    }

    if (!hudOn || blocked || !cursorClient || !cursorClient.inside) {
      clearHover();
      return null;
    }
    scanAccum += dt;
    if (scanAccum < 0.06) return hoveredDoor;
    scanAccum = 0;

    const hit = pickDoorAtClient(cursorClient.x, cursorClient.y);
    if (hit !== hoveredDoor) {
      clearHover();
      if (hit) {
        hoveredDoor = hit;
        setDoorTint(hit, DOOR_HOVER_HEX);
      }
    }
    return hoveredDoor;
  }

  return {
    tick,
    toggleDoor,
    getHoveredDoor: () => hoveredDoor,
    trackDoor: d => { if (d) activeDoors.add(d); }
  };
}

export function handleUnityGameplayKey(ev, ctx) {
  const { st, vp, unityHud, playtest, stepNow, audio, driver, horse, fireWater, digCrops, getHoveredZombie,
    triggerDirectAttack, triggerOrderChevron, raycastCursor, getBuildYaw, setBuildYaw } = ctx;

  if (!unityHud || !unityHud.isEnabled || !unityHud.isEnabled()) return;
  if (unityHud.hasOpenModal && unityHud.hasOpenModal()) return;
  if (ev.target && (ev.target.tagName === 'INPUT' || ev.target.tagName === 'SELECT' || ev.target.tagName === 'TEXTAREA')) return;

  const bs = unityHud.getBuildState ? unityHud.getBuildState() : { buildMode: false };
  if (bs.buildMode) {
    if (ev.code === 'KeyQ') { setBuildYaw((getBuildYaw() - 15 + 360) % 360); return; }
    if (ev.code === 'KeyE') { setBuildYaw((getBuildYaw() + 15) % 360); return; }
    if (ev.code === 'KeyX') {
      const ps = playtest.getState();
      const placed = ps && ps.base && ps.base.placedPieces;
      if (placed && placed.length) {
        playtest.act('build.remove', { id: placed[placed.length - 1].id });
        audio.playBank('ui.click', { volume: 0.55 });
        stepNow(1);
      }
    }
    return;
  }

  if (ev.code === 'KeyR') { playtest.act('combat.reload', {}); audio.playBank('gun.reload', { volume: 0.8 }); return; }
  if (ev.code === 'KeyF' && !driver.isDriving()) { triggerDirectAttack(getHoveredZombie()); return; }

  // Direct-Control Melee Block/Parry (Q) and Agility Dodge Dash (K / AltLeft) via MeleeDefenseRules.cs
  if (ev.code === 'KeyQ' && !driver.isDriving() && !(horse && horse.isMounted())) {
    const blocking = Boolean(playtest.getState()?.combat?.isBlocking);
    playtest.act('combat.block', { active: !blocking }).then(() => stepNow(1));
    audio.playBank('melee.swing', { volume: 0.52, pitchJitter: 0.08 });
    return;
  }
  if ((ev.code === 'KeyK' || ev.code === 'AltLeft') && !driver.isDriving() && !(horse && horse.isMounted())) {
    const p = vp.getPlayerPos();
    const pt = raycastCursor();
    const yaw = pt ? Math.atan2(pt.x - p.x, pt.z - p.z) : (p.yaw || 0);
    playtest.act('combat.dodge', { yaw }).then(res => {
      if (res && res.ok && res.detail && typeof res.detail.x === 'number') {
        st.pendingTeleportPlayer = { x: res.detail.x, z: res.detail.z };
        stepNow(1);
      }
    });
    audio.playBank('footstep.dirt', { volume: 0.72, pitchJitter: 0.1 });
    return;
  }

  // Exact Unity GameplayInputBindings.cs posture keys: C (Crouch), Z (Crawl/Prone), V (Crouch alias)
  if (ev.code === 'KeyC' || ev.code === 'KeyV') {
    const cur = (playtest.getState()?.combat?.stance) || 'Upright';
    playtest.act('combat.stance', { stance: cur === 'Crouch' ? 'Upright' : 'Crouch' });
    audio.playBank('ui.click', { volume: 0.4 });
    return;
  }
  if (ev.code === 'KeyZ') {
    const cur = (playtest.getState()?.combat?.stance) || 'Upright';
    playtest.act('combat.stance', { stance: cur === 'Prone' ? 'Upright' : 'Prone' });
    audio.playBank('ui.click', { volume: 0.4 });
    return;
  }

  // Exact Unity GameplayInputBindings.cs Squad Commands: 1 Move, 2 Attack, 3 Hold, 4 Follow, 5 Defend
  if (['Digit1', 'Digit2', 'Digit3', 'Digit4', 'Digit5'].includes(ev.code)) {
    const pt = raycastCursor() || vp.getPlayerPos();
    const map = {
      Digit1: { order: 'MoveTo', col: 0x4ade80 },
      Digit2: { order: 'AttackMove', col: 0xf87171 },
      Digit3: { order: 'Hold', col: 0xfbbf24 },
      Digit4: { order: 'Follow', col: 0x38bdf8 },
      Digit5: { order: 'Follow', form: 'DefensiveCircle', col: 0x38bdf8 }
    }[ev.code];
    if (map.form) { st.squadFormation = map.form; st.pendingSquadFormation = map.form; }
    st.pendingSquadOrder = { order: map.order, x: pt.x, z: pt.z };
    triggerOrderChevron(pt.x, pt.z, map.col);
    audio.playBank('ui.click', { volume: 0.42 });
    stepNow(1);
    return;
  }

  // Vehicle (G) & Horse (J) riding + Horn / Gallop (H)
  if (ev.code === 'KeyG') {
    if (horse && horse.isMounted()) horse.dismount();
    driver.toggleDrive();
    return;
  }
  if (ev.code === 'KeyJ' && horse) {
    if (driver.isDriving()) driver.exitVehicle();
    horse.toggleMount();
    return;
  }
  if (ev.code === 'KeyH') {
    if (horse && horse.isMounted()) { playtest.act('riding.gallop', {}); audio.playBank('footstep.dirt', { volume: 0.55 }); }
    else driver.honk();
    return;
  }
  // Unity FireDirector hotkey: T = Campfire near player / cursor, Shift+T = Molotov fire zone
  if (ev.code === 'KeyT' && fireWater) {
    const pt = raycastCursor() || vp.getPlayerPos();
    const preset = ev.shiftKey ? 'molotov' : 'campfire';
    fireWater.spawnFire(pt.x, pt.y || 0, pt.z, preset);
    audio.playBank(ev.shiftKey ? 'bullet.impact' : 'ui.confirm', { volume: 0.65 });
    return;
  }
  // Unity DiggingSystem hotkey: U = Hold/Start 1.5s soil dig -> stamps 3x3 CropPlotVisual bed
  if (ev.code === 'KeyU' && digCrops && !ev.repeat) {
    const pt = raycastCursor() || vp.getPlayerPos();
    digCrops.startDig(pt.x, pt.y || 0, pt.z, ev.shiftKey ? 'tomato' : 'potato');
  }
}
