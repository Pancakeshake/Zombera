/* unity-follow-camera.js - 1:1 port of Zombera's Unity PlayerFollowCamera.cs,
   PlayerFollowCamera.Profiles.cs (OwnerKeyedStack<FollowCameraProfile>), and
   VehicleCameraAnchor / HorseCameraAnchor (VehicleLookAhead) running at 60fps unscaled time. */

import * as THREE from 'three';

const DEG2RAD = Math.PI / 180;
const RAD2DEG = 180 / Math.PI;

export function defaultUnityCameraConfig() {
  return {
    offsetX: 0, offsetY: 12, offsetZ: -8,
    smoothSpeed: 8,
    focusSmoothTime: 0.08,
    focusVerticalDeadZone: 0.03,
    lookSmoothing: 14,
    zoomSpeed: 2,
    minZoom: 5,
    maxZoom: 20,
    zoomSmoothTime: 0.08,
    maxScrollStepPerFrame: 120,
    enableShiftScrollTilt: true,
    shiftScrollTiltSpeed: 0.08,
    middleMouseOrbitSensitivity: 0.2,
    invertMiddleMouseOrbit: false,
    allowVerticalOrbit: true,
    invertMiddleMouseVerticalOrbit: false,
    verticalOrbitPitchMin: -80,
    verticalOrbitPitchMax: 85,
    orbitSmoothTime: 0.05,
    maxOrbitMouseDeltaPerFrame: 120,
    allowRightMouseOrbitFallback: true
  };
}

function clamp(v, lo, hi) { return v < lo ? lo : (v > hi ? hi : v); }

function repeat360(deg) {
  const r = deg % 360;
  return r < 0 ? r + 360 : r;
}

function deltaAngle(cur, tgt) {
  let d = (tgt - cur) % 360;
  if (d > 180) d -= 360;
  if (d < -180) d += 360;
  return d;
}

function smoothDamp(cur, tgt, velRef, smoothTime, dt) {
  const st = Math.max(0.0001, smoothTime);
  const omega = 2 / st;
  const x = omega * dt;
  const exp = 1 / (1 + x + 0.48 * x * x + 0.235 * x * x * x);
  const change = cur - tgt;
  const temp = (velRef.v + omega * change) * dt;
  velRef.v = (velRef.v - omega * temp) * exp;
  let out = tgt + (change + temp) * exp;
  if ((tgt - cur > 0) === (out > tgt)) {
    out = tgt;
    velRef.v = (out - tgt) / Math.max(0.0001, dt);
  }
  return out;
}

function smoothDampAngle(cur, tgt, velRef, smoothTime, dt) {
  return smoothDamp(cur, cur + deltaAngle(cur, tgt), velRef, smoothTime, dt);
}

export function createUnityFollowCamera(domElement, camera, getTargetPose) {
  const cfg = defaultUnityCameraConfig();
  const profiles = []; // OwnerKeyedStack<FollowCameraProfile>
  let enabled = false;
  let baseOffsetDistance = 14.422;
  let currentZoom = 1;
  let targetZoom = 1;
  let orbitYaw = 180;
  let targetOrbitYaw = 180;
  let orbitPitch = 56.31;
  let targetOrbitPitch = 56.31;

  const zoomVel = { v: 0 };
  const yawVel = { v: 0 };
  const pitchVel = { v: 0 };
  const focusVelX = { v: 0 };
  const focusVelY = { v: 0 };
  const focusVelZ = { v: 0 };
  const focusPt = new THREE.Vector3();
  let hasFocus = false;

  // Vehicle/Horse LookAhead anchor state (exact VehicleCameraAnchor.cs constants)
  let anchorX = 0, anchorZ = 0, hasAnchor = false;
  let prevTargetX = 0, prevTargetZ = 0, hasPrevTarget = false;
  let activeProfileName = 'foot';

  const desiredPos = new THREE.Vector3();
  const lookTarget = new THREE.Vector3();
  const lookMat = new THREE.Matrix4();
  const targetQuat = new THREE.Quaternion();
  const upVec = new THREE.Vector3(0, 1, 0);

  let orbiting = false;
  let lastMouseX = 0, lastMouseY = 0;

  function clampPitch(p) {
    const lo = clamp(Math.min(cfg.verticalOrbitPitchMin, cfg.verticalOrbitPitchMax), -89, 89);
    const hi = clamp(Math.max(cfg.verticalOrbitPitchMin, cfg.verticalOrbitPitchMax), -89, 89);
    return clamp(p, lo, hi);
  }

  function syncOrbitFromOffset() {
    const len = Math.hypot(cfg.offsetX, cfg.offsetY, cfg.offsetZ);
    baseOffsetDistance = Math.max(0.01, len);
    const dx = cfg.offsetX / baseOffsetDistance;
    const dy = cfg.offsetY / baseOffsetDistance;
    const dz = cfg.offsetZ / baseOffsetDistance;
    orbitYaw = Math.atan2(dx, dz) * RAD2DEG;
    orbitPitch = clampPitch(Math.asin(clamp(dy, -1, 1)) * RAD2DEG);
    targetOrbitYaw = orbitYaw;
    targetOrbitPitch = orbitPitch;
    targetZoom = currentZoom;
    zoomVel.v = yawVel.v = pitchVel.v = 0;
  }

  function topProfile() { return profiles.length ? profiles[profiles.length - 1] : null; }
  function effectiveSmoothSpeed() { const p = topProfile(); return p ? p.smoothSpeed : cfg.smoothSpeed; }
  function effectiveFocusSmoothTime() { const p = topProfile(); return p ? p.focusSmoothTime : cfg.focusSmoothTime; }
  function effectiveBaseDistance() { const p = topProfile(); return p ? p.distance : baseOffsetDistance; }

  function getOrbitDirection(out) {
    const yr = orbitYaw * DEG2RAD;
    const pr = orbitPitch * DEG2RAD;
    const h = Math.cos(pr);
    out.set(Math.sin(yr) * h, Math.sin(pr), Math.cos(yr) * h);
    if (out.lengthSq() <= 0.0001) out.set(0, 0, -1); else out.normalize();
    return out;
  }
  const dirTmp = new THREE.Vector3();

  function snapToTarget() {
    const pose = getTargetPose();
    if (!pose) return;
    focusPt.set(pose.x, pose.y, pose.z);
    focusVelX.v = focusVelY.v = focusVelZ.v = 0;
    hasFocus = true;
    anchorX = pose.x; anchorZ = pose.z; hasAnchor = true;
    prevTargetX = pose.x; prevTargetZ = pose.z; hasPrevTarget = true;

    const dist = Math.max(0.01, effectiveBaseDistance()) * currentZoom;
    getOrbitDirection(dirTmp);
    camera.position.copy(focusPt).addScaledVector(dirTmp, dist);
    lookTarget.set(focusPt.x, focusPt.y + 1, focusPt.z);
    camera.lookAt(lookTarget);
  }

  function pushProfile(owner, distance, smoothSpeed, focusSmoothTime) {
    const entry = {
      owner,
      distance: Math.max(0.01, Number(distance) || 14.42),
      smoothSpeed: Math.max(0, Number(smoothSpeed) || 8),
      focusSmoothTime: Math.max(0.01, Number(focusSmoothTime) || 0.08)
    };
    const idx = profiles.findIndex(p => p.owner === owner);
    if (idx >= 0) profiles[idx] = entry;
    else profiles.push(entry);
  }

  function popProfile(owner) {
    const idx = profiles.findIndex(p => p.owner === owner);
    if (idx >= 0) profiles.splice(idx, 1);
  }

  function syncServerProfile(worldMeta) {
    if (!worldMeta) return;
    const next = worldMeta.activeCameraProfile || 'foot';
    activeProfileName = next;
    if (next === 'vehicle') {
      popProfile('horse');
      pushProfile('vehicle', worldMeta.cameraProfileDistance || 19.5, worldMeta.cameraProfileSmoothSpeed || 6.5, worldMeta.cameraProfileFocusSmoothTime || 0.12);
    } else if (next === 'horse') {
      popProfile('vehicle');
      pushProfile('horse', worldMeta.cameraProfileDistance || 16.8, worldMeta.cameraProfileSmoothSpeed || 7.2, worldMeta.cameraProfileFocusSmoothTime || 0.10);
    } else {
      popProfile('vehicle');
      popProfile('horse');
    }
  }

  function resolveFocusWithLookAhead(pose, dt) {
    let tx = pose.x, ty = pose.y, tz = pose.z;
    if (activeProfileName === 'vehicle' || activeProfileName === 'horse') {
      const vx = hasPrevTarget ? (pose.x - prevTargetX) / dt : 0;
      const vz = hasPrevTarget ? (pose.z - prevTargetZ) / dt : 0;
      let lx = vx * 0.35, lz = vz * 0.35;
      const mag = Math.hypot(lx, lz);
      if (mag > 8) { lx = (lx / mag) * 8; lz = (lz / mag) * 8; }
      const aimX = pose.x + lx, aimZ = pose.z + lz;
      const factor = 1 - Math.exp(-dt / 0.12);
      if (!hasAnchor) { anchorX = aimX; anchorZ = aimZ; hasAnchor = true; }
      else { anchorX += (aimX - anchorX) * factor; anchorZ += (aimZ - anchorZ) * factor; }
      tx = anchorX; tz = anchorZ;
      ty = pose.y + (activeProfileName === 'horse' ? 1.2 : 1.0);
    }
    prevTargetX = pose.x; prevTargetZ = pose.z; hasPrevTarget = true;

    if (!hasFocus) { focusPt.set(tx, ty, tz); hasFocus = true; return focusPt; }
    if (Math.abs(ty - focusPt.y) < cfg.focusVerticalDeadZone) ty = focusPt.y;
    const fst = Math.max(0.01, effectiveFocusSmoothTime());
    focusPt.x = smoothDamp(focusPt.x, tx, focusVelX, fst, dt);
    focusPt.y = smoothDamp(focusPt.y, ty, focusVelY, fst, dt);
    focusPt.z = smoothDamp(focusPt.z, tz, focusVelZ, fst, dt);
    return focusPt;
  }

  function tick(unscaledDt) {
    if (!enabled) return;
    const pose = getTargetPose();
    if (!pose) return;
    const dt = Math.max(0.0001, Math.min(unscaledDt, 0.1));

    currentZoom = smoothDamp(currentZoom, targetZoom, zoomVel, Math.max(0.01, cfg.zoomSmoothTime), dt);
    orbitYaw = smoothDampAngle(orbitYaw, targetOrbitYaw, yawVel, Math.max(0.01, cfg.orbitSmoothTime), dt);
    orbitPitch = clampPitch(smoothDampAngle(orbitPitch, targetOrbitPitch, pitchVel, Math.max(0.01, cfg.orbitSmoothTime), dt));

    const fp = resolveFocusWithLookAhead(pose, dt);
    const orbitDist = Math.max(0.01, effectiveBaseDistance()) * currentZoom;
    getOrbitDirection(dirTmp);
    desiredPos.copy(fp).addScaledVector(dirTmp, orbitDist);

    const posAlpha = clamp(effectiveSmoothSpeed() * dt, 0, 1);
    camera.position.lerp(desiredPos, posAlpha);

    lookTarget.set(fp.x, fp.y + 1, fp.z);
    lookMat.lookAt(camera.position, lookTarget, upVec);
    targetQuat.setFromRotationMatrix(lookMat);
    camera.quaternion.slerp(targetQuat, clamp(cfg.lookSmoothing * dt, 0, 1));
  }

  // Exact PlayerFollowCamera.cs input handlers (Wheel zoom, Shift+Wheel tilt, MMB/RMB orbit)
  domElement.addEventListener('wheel', ev => {
    if (!enabled) return;
    ev.preventDefault();
    const raw = clamp(-ev.deltaY, -Math.max(1, cfg.maxScrollStepPerFrame), Math.max(1, cfg.maxScrollStepPerFrame));
    if (Math.abs(raw) <= 0.01) return;
    if (cfg.enableShiftScrollTilt && ev.shiftKey) {
      targetOrbitPitch = clampPitch(targetOrbitPitch + raw * cfg.shiftScrollTiltSpeed);
      return;
    }
    const base = Math.max(0.01, baseOffsetDistance);
    targetZoom = clamp(targetZoom - raw * cfg.zoomSpeed * 0.0025, cfg.minZoom / base, cfg.maxZoom / base);
  }, { passive: false });

  domElement.addEventListener('pointerdown', ev => {
    if (!enabled) return;
    if (ev.button === 1 || (cfg.allowRightMouseOrbitFallback && ev.button === 2)) {
      orbiting = true; lastMouseX = ev.clientX; lastMouseY = ev.clientY;
      ev.preventDefault();
    }
  });
  window.addEventListener('pointermove', ev => {
    if (!enabled || !orbiting) return;
    const maxD = Math.max(1, cfg.maxOrbitMouseDeltaPerFrame);
    const dx = clamp(ev.clientX - lastMouseX, -maxD, maxD);
    const dy = clamp(-(ev.clientY - lastMouseY), -maxD, maxD);
    lastMouseX = ev.clientX; lastMouseY = ev.clientY;
    if (dx * dx + dy * dy <= 0.0001) return;
    const yawDir = cfg.invertMiddleMouseOrbit ? -1 : 1;
    targetOrbitYaw = repeat360(targetOrbitYaw + dx * cfg.middleMouseOrbitSensitivity * yawDir);
    if (!cfg.allowVerticalOrbit) return;
    const pitchDir = cfg.invertMiddleMouseVerticalOrbit ? 1 : -1;
    targetOrbitPitch = clampPitch(targetOrbitPitch + dy * cfg.middleMouseOrbitSensitivity * pitchDir);
  });
  window.addEventListener('pointerup', () => { orbiting = false; });
  domElement.addEventListener('contextmenu', ev => { if (enabled) ev.preventDefault(); });

  syncOrbitFromOffset();

  return {
    config: cfg,
    isEnabled: () => enabled,
    setEnabled(v) {
      enabled = Boolean(v);
      orbiting = false;
      if (enabled) snapToTarget();
    },
    updateConfig(patch) {
      Object.assign(cfg, patch || {});
      if (patch && typeof patch.fov === 'number') { camera.fov = patch.fov; camera.updateProjectionMatrix(); }
      syncOrbitFromOffset();
    },
    getConfig: () => ({ ...cfg }),
    setConfig(patch) {
      Object.assign(cfg, patch || {});
      if (patch && typeof patch.fov === 'number') { camera.fov = patch.fov; camera.updateProjectionMatrix(); }
      syncOrbitFromOffset();
    },
    resetDefaults() {
      Object.assign(cfg, defaultUnityCameraConfig());
      currentZoom = 1; targetZoom = 1;
      syncOrbitFromOffset();
      if (enabled) snapToTarget();
    },
    resetToUnityDefaults() {
      Object.assign(cfg, defaultUnityCameraConfig());
      currentZoom = 1; targetZoom = 1;
      syncOrbitFromOffset();
      if (enabled) snapToTarget();
    },
    snapToTarget,
    pushProfile,
    popProfile,
    syncServerProfile,
    tick,
    getDebugState: () => ({
      enabled,
      profile: activeProfileName,
      distance: Number((effectiveBaseDistance() * currentZoom).toFixed(2)),
      yawDeg: Number(orbitYaw.toFixed(1)),
      pitchDeg: Number(orbitPitch.toFixed(1)),
      zoomMult: Number(currentZoom.toFixed(2)),
      smoothSpeed: effectiveSmoothSpeed(),
      focusSmoothTime: effectiveFocusSmoothTime()
    })
  };
}
