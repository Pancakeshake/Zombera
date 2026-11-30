/* game-clone-drive.js - Live 3D drivable vehicle controller matching Unity's VehicleDriving +
   PlayerFollowCamera VehicleLookAhead profile, complete with real vehicle GLB model, terrain
   conforming, dual dusk/night SpotLight headlights, and real Unity engine/horn audio. */

import { hAt } from '/world-viewer/app/world-loaders.js';

export function createCloneVehicleDriver(THREE, vp, st, extra, audio) {
  const { unityCam, playtest, stepNow } = extra;
  let driving = false;
  let vehicleGroup = null;
  let headlightL = null;
  let headlightR = null;
  let headTarget = null;
  let speed = 0;
  let vx = 0, vy = 0, vz = 0, vyaw = 0;
  let syncAccum = 0;
  const keys = new Set();

  window.addEventListener('keydown', ev => {
    if (ev.target && (ev.target.tagName === 'INPUT' || ev.target.tagName === 'SELECT')) return;
    if (['KeyW', 'KeyA', 'KeyS', 'KeyD', 'Space'].includes(ev.code)) keys.add(ev.code);
  });
  window.addEventListener('keyup', ev => keys.delete(ev.code));
  window.addEventListener('blur', () => keys.clear());

  let beamGroup = null;
  let headLenses = null;
  let driveY = 0;

  function ensureVehicleMesh() {
    if (vehicleGroup) return vehicleGroup;
    const vis = vp.assets.createDetailedVehicleGroup('svp_jeep1');
    vehicleGroup = vis.root;
    vehicleGroup.name = 'gs-player-drivable-vehicle';
    vehicleGroup.traverse(n => {
      if (n.isMesh) { n.castShadow = true; n.receiveShadow = true; }
    });

    headTarget = new THREE.Object3D();
    headTarget.position.set(0, 0.35, 16);
    vehicleGroup.add(headTarget);

    headlightL = new THREE.SpotLight(0xfff1c9, 0, 42, Math.PI * 0.28, 0.5, 1.3);
    headlightL.position.set(-0.68, 0.88, 2.05);
    headlightL.target = headTarget;
    headlightR = new THREE.SpotLight(0xfff1c9, 0, 42, Math.PI * 0.28, 0.5, 1.3);
    headlightR.position.set(0.68, 0.88, 2.05);
    headlightR.target = headTarget;

    // Visible emissive headlight lenses + soft radial-gradient road headlight pools
    headLenses = new THREE.Group();
    const bulbMat = new THREE.MeshBasicMaterial({ color: 0xfff5cc });
    const tailMat = new THREE.MeshBasicMaterial({ color: 0xff2a2a });
    for (const sx of [-0.62, 0.62]) {
      const bulb = new THREE.Mesh(new THREE.BoxGeometry(0.28, 0.14, 0.06), bulbMat);
      bulb.position.set(sx, 0.84, 1.98);
      const tail = new THREE.Mesh(new THREE.BoxGeometry(0.30, 0.12, 0.06), tailMat);
      tail.position.set(sx, 0.84, -2.02);
      headLenses.add(bulb, tail);
    }

    const gradCan = document.createElement('canvas');
    gradCan.width = 128; gradCan.height = 256;
    const gctx = gradCan.getContext('2d');
    const rg = gctx.createRadialGradient(64, 240, 4, 64, 128, 130);
    rg.addColorStop(0, 'rgba(255,244,205,0.68)');
    rg.addColorStop(0.45, 'rgba(255,236,180,0.28)');
    rg.addColorStop(1, 'rgba(255,230,165,0.0)');
    gctx.fillStyle = rg;
    gctx.fillRect(0, 0, 128, 256);
    const beamTex = new THREE.CanvasTexture(gradCan);

    beamGroup = new THREE.Group();
    const beamMat = new THREE.MeshBasicMaterial({
      map: beamTex, transparent: true, opacity: 0.92,
      blending: THREE.AdditiveBlending, depthWrite: false, side: THREE.DoubleSide
    });
    const poolGeo = new THREE.PlaneGeometry(6.8, 16.5);
    poolGeo.rotateX(-Math.PI * 0.5);
    const pool = new THREE.Mesh(poolGeo, beamMat);
    pool.position.set(0, 0.16, 10.1);
    pool.renderOrder = 7;
    beamGroup.add(pool);
    beamGroup.visible = false;

    vehicleGroup.add(headlightL, headlightR, headLenses, beamGroup);
    vp.worldGroup.add(vehicleGroup);
    return vehicleGroup;
  }

  function enterVehicle() {
    const p = vp.getPlayerPos();
    const g = ensureVehicleMesh();
    vx = p.x;
    vz = p.z;
    const ty = vp.world.terrain ? hAt(vp.world.terrain, vx, vz) : p.y;
    vy = Math.max(p.y, ty);
    driveY = vy;
    vyaw = p.yaw || 0;
    speed = 0;
    g.position.set(vx, vy + 0.08, vz);
    g.rotation.y = vyaw;
    g.visible = true;
    driving = true;

    if (vp.playerVisual && vp.playerVisual.root) vp.playerVisual.root.visible = false;
    if (unityCam && unityCam.pushProfile) unityCam.pushProfile('vehicle', 19.5, 6.5, 0.12);
    if (playtest && playtest.act) playtest.act('vehicle.enter', {});
    audio.playBank('door.close', { volume: 0.7 });
    return true;
  }

  function exitVehicle() {
    driving = false;
    speed = 0;
    if (headlightL) headlightL.intensity = 0;
    if (headlightR) headlightR.intensity = 0;
    if (beamGroup) beamGroup.visible = false;
    if (unityCam && unityCam.popProfile) unityCam.popProfile('vehicle');
    const exitX = vx + Math.cos(vyaw) * 2.1;
    const exitZ = vz - Math.sin(vyaw) * 2.1;
    st.pendingTeleportPlayer = { x: exitX, z: exitZ };
    if (vp.playerVisual && vp.playerVisual.root) vp.playerVisual.root.visible = true;
    if (playtest && playtest.act) playtest.act('vehicle.enter', {});
    if (stepNow) stepNow(1);
    audio.playBank('door.open', { volume: 0.7 });
  }

  function toggleDrive() {
    if (driving) { exitVehicle(); return false; }
    return enterVehicle();
  }

  function honk() {
    audio.playBank('car.horn', { volume: 0.85, pitchJitter: 0.03 });
  }

  function tick(dt, envState) {
    if (!driving || !vehicleGroup) return;
    if (vp.playerVisual && vp.playerVisual.root) vp.playerVisual.root.visible = false;
    vehicleGroup.traverse(n => { if (n.isMesh && !n.castShadow) { n.castShadow = true; n.receiveShadow = true; } });

    const accel = (keys.has('KeyW') ? 1 : 0) - (keys.has('KeyS') ? 1 : 0);
    const steer = (keys.has('KeyA') ? 1 : 0) - (keys.has('KeyD') ? 1 : 0);
    const braking = keys.has('Space');

    if (braking) speed *= Math.max(0, 1 - dt * 6.5);
    else if (accel > 0) speed = Math.min(24.0, speed + dt * 11.5);
    else if (accel < 0) speed = Math.max(-9.0, speed - dt * 10.5);
    else speed *= Math.max(0, 1 - dt * 2.4);

    if (Math.abs(speed) > 0.25) {
      const turnDir = speed >= 0 ? 1 : -1;
      const turnRate = 1.95 * Math.min(1, Math.abs(speed) / 4.5);
      vyaw += steer * turnRate * turnDir * dt;
    }

    vx += Math.sin(vyaw) * speed * dt;
    vz += Math.cos(vyaw) * speed * dt;
    const ty = vp.world.terrain ? hAt(vp.world.terrain, vx, vz) : vy;
    vy = Math.abs(speed) > 0.2 ? Math.max(ty, driveY - 0.15) : Math.max(ty, driveY);
    driveY = vy;

    vehicleGroup.position.set(vx, vy + 0.08, vz);
    vehicleGroup.rotation.y = vyaw;

    if (vp.playerState) {
      vp.playerState.x = vp.playerState.tx = vx;
      vp.playerState.y = vp.playerState.ty = vy;
      vp.playerState.z = vp.playerState.tz = vz;
      vp.playerState.yaw = vp.playerState.tyaw = vyaw;
      vp.playerState.active = true;
    }

    const nightAmt = envState && typeof envState.day01 === 'number' ? Math.max(0, 1 - envState.day01 * 1.35) : 0;
    const lightsOn = nightAmt > 0.12;
    const beamIntensity = lightsOn ? 5.2 * nightAmt : 0;
    if (headlightL) headlightL.intensity = beamIntensity;
    if (headlightR) headlightR.intensity = beamIntensity;
    if (beamGroup) beamGroup.visible = lightsOn;
    if (headLenses) headLenses.visible = true;

    // Periodically sync vehicle position back to C# simulation host
    syncAccum += dt;
    if (syncAccum >= 0.35 && Math.abs(speed) > 0.4) {
      syncAccum = 0;
      st.pendingTeleportPlayer = { x: vx, z: vz };
    }
  }

  return {
    toggleDrive,
    enterVehicle,
    exitVehicle,
    honk,
    tick,
    isDriving: () => driving,
    getSpeedKmh: () => Math.round(Math.abs(speed) * 3.6)
  };
}
