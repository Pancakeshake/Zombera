/* viewport3d.js - Three.js 3D viewport for the Orch 'Game' tab.
   Reuses World Viewer binary loaders, building-lod, real vehicle FBX/UMA assets, and
   cutaway building interiors, adding live Zombies (proxy <-> crimson UMA) and Virtual Player Focus. */

import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import {
  decodeTerrainBin, hAt, buildTerrainMesh, buildRoadsGroup, resolveRoadCoverage, syncRoadRibbonCutout,
  buildRoadRibbonsGroup, buildBuildingsMesh, buildLotsMesh, buildOverlaysGroup
} from '/world-viewer/app/world-loaders.js';
import { createBuildingLodManager } from '/world-viewer/app/building-lod.js';
import { createWorldDressingManager } from '/world-viewer/app/world-dressing.js';
import { createSimAssetBank, vehicleSpec, OUTFIT_COLORS, makeTextSprite } from '/world-viewer/app/sim-assets.js';
import { createInteriorMaterializer } from '/world-viewer/app/sim-interior.js';
import { createCharacterAnimBank } from './anim-controllers.js';
import { createRoadAuditOverlay, fetchRoadMeshZrm1 } from './road-audit.js';
import { createPlaytestFxLayer } from './playtest-fx.js';
import { safeLerpYaw, getRoadLaneIndex, alignVehiclePoseToRoad } from './traffic-lane-align.js';
const MAX_CARS = 96, MAX_PEDS = 80, MAX_ZOMBIES = 80;

function lerpAngle(a, b, t) {
  let d = b - a;
  while (d > Math.PI) d -= Math.PI * 2;
  while (d < -Math.PI) d += Math.PI * 2;
  return a + d * t;
}

export function createGameViewport3D(host, hooks) {
  const renderer = new THREE.WebGLRenderer({ antialias: true, logarithmicDepthBuffer: true, powerPreference: 'high-performance' });
  renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
  renderer.outputColorSpace = THREE.SRGBColorSpace;
  renderer.toneMapping = THREE.ACESFilmicToneMapping;
  renderer.toneMappingExposure = 1.04;
  host.appendChild(renderer.domElement);

  const scene = new THREE.Scene();
  const playtestFx = createPlaytestFxLayer(scene);
  let extCamTick = null;
  scene.background = new THREE.Color(0x080c13);
  const camera = new THREE.PerspectiveCamera(60, 1, 0.25, 120000);
  const controls = new OrbitControls(camera, renderer.domElement);
  controls.enableDamping = true;
  controls.dampingFactor = 0.08;
  controls.screenSpacePanning = false;
  controls.maxPolarAngle = Math.PI * 0.495;

  const hemi = new THREE.HemisphereLight(0xe6f0fa, 0x2c303a, 1.25); scene.add(hemi);
  const sun = new THREE.DirectionalLight(0xfff4e0, 2.0);
  sun.position.set(-1800, 3200, 1600);
  scene.add(sun);

  const worldGroup = new THREE.Group();
  scene.add(worldGroup);

  const buildingLod = createBuildingLodManager(THREE, worldGroup, camera, controls, () => {});
  const dressing = createWorldDressingManager(THREE, worldGroup, camera, controls);
  const assets = createSimAssetBank(THREE);
  const animBank = createCharacterAnimBank(THREE);
  animBank.load();
  const interiors = createInteriorMaterializer(THREE, worldGroup, buildingLod, assets, animBank);
  const roadAudit = createRoadAuditOverlay(THREE, worldGroup);

  const simRoot = new THREE.Group(); simRoot.name = 'gs-sim-root';
  worldGroup.add(simRoot);

  const { carProxy, pedProxy } = assets.createProxyPools(MAX_CARS, MAX_PEDS);
  const zGeo = new THREE.CylinderGeometry(0.35, 0.3, 1.72, 6); zGeo.translate(0, 0.86, 0);
  const zombieProxy = new THREE.InstancedMesh(zGeo, new THREE.MeshLambertMaterial({ color: 0xef4444 }), MAX_ZOMBIES);
  zombieProxy.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
  zombieProxy.frustumCulled = false; zombieProxy.count = 0;

  const realCarsGroup = new THREE.Group();
  const realPedsGroup = new THREE.Group();
  const realZombiesGroup = new THREE.Group();
  const squadGroup = new THREE.Group();
  const navGeo = new THREE.PlaneGeometry(1, 1); navGeo.rotateX(-Math.PI * 0.5);
  const navMeshInst = new THREE.InstancedMesh(navGeo, new THREE.MeshBasicMaterial({ color: 0x38bdf8, transparent: true, opacity: 0.16, depthWrite: false }), 400);
  navMeshInst.count = 0; navMeshInst.visible = false; navMeshInst.frustumCulled = false;
  const coneGeo = new THREE.CircleGeometry(1, 12, -Math.PI * 0.34, Math.PI * 0.68); coneGeo.rotateX(-Math.PI * 0.5);
  const coneInst = new THREE.InstancedMesh(coneGeo, new THREE.MeshBasicMaterial({ color: 0xef4444, transparent: true, opacity: 0.14, depthWrite: false, side: THREE.DoubleSide }), MAX_ZOMBIES);
  coneInst.count = 0; coneInst.visible = false; coneInst.frustumCulled = false;
  const rings = assets.createLodRings();

  // Virtual Player Focus avatar (actual UMA Male rig + Player_Default.controller) + ground target marker
  const playerVisual = animBank.createAnimatedHumanGroup('Player_Default', 0xa855f7, true, makeTextSprite, 'male');
  playerVisual.labelObj.draw('PLAYER FOCUS', 'Player_Default', '#c084fc');
  playerVisual.root.visible = false;
  const targetRing = new THREE.Mesh(
    new THREE.RingGeometry(0.5, 0.85, 24),
    new THREE.MeshBasicMaterial({ color: 0xc084fc, side: THREE.DoubleSide, transparent: true, opacity: 0.85 })
  );
  targetRing.rotation.x = -Math.PI * 0.5;
  targetRing.visible = false;

  simRoot.add(carProxy, pedProxy, zombieProxy, realCarsGroup, realPedsGroup, realZombiesGroup, squadGroup, navMeshInst, coneInst, rings.group, playerVisual.root, targetRing);

  const world = { seedId: 'seed-1', manifest: null, terrain: null, terrainApi: null, roadsGroup: null, realRoadMesh: null, realRoadCoverage: null, roadMeshStats: null, lotsMesh: null, overlays: null, buildingsMesh: null, plinthMesh: null, loadGen: 0 };
  const layers = { terrain: true, roads: true, roadMesh: true, roadFaults: true, buildings: true, realBldg: true, trees: true, street: true, fences: true, overlays: true, cars: true, peds: true, zombies: true, squad: true, interiors: true, rings: true, nav: false, cones: false };

  const carStates = new Map(), pedStates = new Map(), zStates = new Map(), squadStates = new Map();
  const realCars = new Map(), realPeds = new Map(), realZombies = new Map(), realSquad = new Map();
  const playerState = { x: 0, y: 0, z: 0, yaw: 0, tx: 0, ty: 0, tz: 0, tyaw: 0, active: false, targetX: null, targetZ: null };
  let lastFrame = null, simTime = 0, loadBanner = document.getElementById('gs-status-bar');

  const m4 = new THREE.Matrix4(), posV = new THREE.Vector3(), quat = new THREE.Quaternion(), sclV = new THREE.Vector3();
  const yUp = new THREE.Vector3(0, 1, 0), colTmp = new THREE.Color(), raycaster = new THREE.Raycaster(), ptr = new THREE.Vector2();

  function setBanner(txt, hideMs) {
    if (!loadBanner) return;
    loadBanner.textContent = txt; loadBanner.hidden = false;
    if (hideMs) setTimeout(() => { if (loadBanner.textContent === txt) loadBanner.hidden = true; }, hideMs);
  }

  function clearWorld() {
    buildingLod.disposeSeed();
    dressing.disposeSeed();
    interiors.clearAll();
    roadAudit.clear();
    for (let i = worldGroup.children.length - 1; i >= 0; i--) {
      const ch = worldGroup.children[i];
      if (ch === simRoot || ch === buildingLod.realGroup || ch === buildingLod.shellGroup || ch === dressing.rootGroup || ch === interiors.rootGroup || ch === roadAudit.group) continue;
      worldGroup.remove(ch);
      ch.traverse(n => {
        if (n.geometry) n.geometry.dispose();
        if (n.material) (Array.isArray(n.material) ? n.material : [n.material]).forEach(m => m && m.dispose && m.dispose());
      });
    }
    world.terrain = null; world.terrainApi = null; world.roadsGroup = null; world.realRoadMesh = null; world.realRoadCoverage = null; world.roadMeshStats = null; world.lotsMesh = null; world.overlays = null; world.buildingsMesh = null; world.plinthMesh = null;
    carStates.clear(); pedStates.clear(); zStates.clear(); squadStates.clear();
  }

  function focusXZ(x, z, dist, yOffset) {
    const y = (world.terrain ? hAt(world.terrain, x, z) : 0) + (Number(yOffset) || 0);
    const d = Number(dist) || 180;
    controls.target.set(x, y, z);
    camera.position.set(x + d * 0.55, y + d * 0.62, z + d * 0.55);
    controls.update();
    buildingLod.update(performance.now(), true);
    dressing.update(performance.now(), true);
  }

  function flyToCity(dist) {
    const sites = (world.manifest && world.manifest.sites) || [];
    const pick = sites.find(s => /city/i.test(s.kind || '')) || sites.find(s => /town/i.test(s.kind || '')) || sites[0];
    if (pick) { focusXZ(pick.x, pick.z, dist || 175); return pick; }
    return null;
  }

  async function loadSeed(seedId, initXZ, bustCache) {
    const gen = ++world.loadGen;
    world.seedId = seedId;
    clearWorld();
    setBanner('Streaming ' + seedId + ' terrain...');
    const base = '/api/world/viewer/' + encodeURIComponent(seedId);
    const cb = bustCache ? ('&_cb=' + Date.now()) : '';
    const cbq = bustCache ? ('?_cb=' + Date.now()) : '';
    const [mRes, tRes] = await Promise.all([fetch(base + '/manifest' + cbq, { cache: 'no-store' }), fetch(base + '/terrain.bin?step=1' + cb, { cache: 'no-store' })]);
    if (gen !== world.loadGen || !mRes.ok || !tRes.ok) return null;
    const [manifest, tBuf] = await Promise.all([mRes.json(), tRes.arrayBuffer()]);
    if (gen !== world.loadGen) return null;

    world.manifest = manifest;
    world.terrain = decodeTerrainBin(tBuf);
    world.terrainApi = buildTerrainMesh(THREE, world.terrain);
    if (world.terrainApi.applyTextureUrl) world.terrainApi.applyTextureUrl(base + '/terrain.png' + cbq);
    worldGroup.add(world.terrainApi.mesh, world.terrainApi.waterMesh);

    if (initXZ && Number.isFinite(initXZ.x) && Number.isFinite(initXZ.z)) focusXZ(initXZ.x, initXZ.z, 165);
    else flyToCity(180);

    setBanner('Streaming baseline roads, lots, overlays, trees & buildings...');
    const [rRes, bRes, lRes, oRes] = await Promise.all([
      fetch(base + '/roads-ribbons.bin' + cbq, { cache: 'no-store' }).then(r => (r.ok ? r : fetch(base + '/roads.bin' + cbq, { cache: 'no-store' }))),
      fetch(base + '/buildings.bin' + cbq, { cache: 'no-store' }),
      fetch(base + '/lots.bin' + cbq, { cache: 'no-store' }),
      fetch(base + '/overlays' + cbq, { cache: 'no-store' })
    ]);
    if (gen !== world.loadGen) return null;
    if (rRes.ok) {
      const r = buildRoadRibbonsGroup(THREE, await rRes.arrayBuffer());
      world.roadsGroup = r.group; worldGroup.add(r.group);
      dressing.setRoadGroup?.(r.group);
    }
    if (lRes.ok) {
      const l = buildLotsMesh(THREE, await lRes.arrayBuffer());
      if (l) { world.lotsMesh = l; worldGroup.add(l); }
    }
    if (oRes.ok) {
      const ov = buildOverlaysGroup(THREE, await oRes.json(), world.terrain);
      world.overlays = ov;
      worldGroup.add(ov.waterways, ov.infra, ov.sitesGroup);
    }
    if (bRes.ok) {
      const b = buildBuildingsMesh(THREE, await bRes.arrayBuffer());
      if (b.mesh) { world.buildingsMesh = b.mesh; worldGroup.add(b.mesh); }
      if (b.plinthMesh) { world.plinthMesh = b.plinthMesh; worldGroup.add(b.plinthMesh); }
      buildingLod.attachBuildings(b);
      dressing.setGroundContext(world.terrain, b.rawData, b.stride);
    } else dressing.setGroundContext(world.terrain, null, 0);
    dressing.attachSeed(seedId);
    applyLayers();
    setBanner(seedId + ' baseline world ready — live C# sim + Unity anim controllers', 2200);
    return manifest;
  }

  async function loadRealRoadMesh(seedId, cx, cz, radius) {
    const cov = resolveRoadCoverage(cx, cz, radius, controls.target);
    const res = await fetchRoadMeshZrm1(THREE, seedId, cov.x, cov.z, cov.r);
    if (world.realRoadMesh) { worldGroup.remove(world.realRoadMesh); world.realRoadMesh.geometry.dispose(); world.realRoadMesh.material.dispose(); world.realRoadMesh = null; }
    world.roadMeshStats = res ? { triCount: res.triCount, junctionCount: res.junctionCount, roadCount: res.roadCount } : null;
    world.realRoadCoverage = (res && res.mesh) ? cov : null;
    if (res && res.mesh) { world.realRoadMesh = res.mesh; worldGroup.add(res.mesh); }
    applyLayers(); return world.roadMeshStats;
  }

  async function reloadSeedPreservingCamera(seedId) {
    const savedPos = camera.position.clone(), savedTgt = controls.target.clone();
    const manifest = await loadSeed(seedId, { x: savedTgt.x, z: savedTgt.z }, true);
    camera.position.copy(savedPos); controls.target.copy(savedTgt); controls.update();
    buildingLod.update(performance.now(), true); dressing.update(performance.now(), true);
    return manifest;
  }

  function applyLayers() {
    if (world.terrainApi) { world.terrainApi.mesh.visible = layers.terrain; world.terrainApi.waterMesh.visible = layers.terrain; }
    if (world.realRoadMesh) world.realRoadMesh.visible = layers.roads && layers.roadMesh;
    syncRoadRibbonCutout(world.roadsGroup, world.realRoadMesh, world.realRoadCoverage, layers);
    roadAudit.setVisible(layers.roadFaults);
    if (world.lotsMesh) world.lotsMesh.visible = layers.terrain && layers.buildings;
    if (world.overlays) {
      world.overlays.waterways.visible = layers.overlays;
      world.overlays.infra.visible = layers.overlays;
      world.overlays.sitesGroup.visible = layers.overlays;
    }
    dressing.setCategoryVisible('trees', layers.trees);
    dressing.setCategoryVisible('cliffs', layers.trees);
    dressing.setCategoryVisible('street', layers.street);
    dressing.setCategoryVisible('fences', layers.fences);
    if (world.buildingsMesh) world.buildingsMesh.visible = layers.buildings;
    if (world.plinthMesh) world.plinthMesh.visible = layers.buildings;
    buildingLod.setBuildingsVisible(layers.buildings);
    buildingLod.setEnabled(layers.realBldg);
    carProxy.visible = layers.cars; realCarsGroup.visible = layers.cars;
    pedProxy.visible = layers.peds; realPedsGroup.visible = layers.peds;
    zombieProxy.visible = layers.zombies; realZombiesGroup.visible = layers.zombies;
    squadGroup.visible = layers.squad;
    navMeshInst.visible = layers.nav;
    coneInst.visible = layers.cones && layers.zombies;
    interiors.rootGroup.visible = layers.interiors;
    if (!layers.interiors) interiors.clearAll();
    rings.group.visible = layers.rings;
  }

  function ingestFrame(frame) {
    lastFrame = frame;
    syncEntityMap(carStates, frame.cars || []);
    syncEntityMap(pedStates, frame.pedestrians || []);
    syncEntityMap(zStates, frame.zombies || []);
    syncEntityMap(squadStates, frame.squad || []);
    const cells = frame.navCells || [];
    const nCnt = Math.min(400, cells.length);
    for (let i = 0; i < nCnt; i++) {
      const c = cells[i];
      posV.set(c.x, c.y + 0.14, c.z); quat.identity(); sclV.set(c.size * 0.92, 1, c.size * 0.92);
      m4.compose(posV, quat, sclV); navMeshInst.setMatrixAt(i, m4);
    }
    navMeshInst.count = nCnt; navMeshInst.instanceMatrix.needsUpdate = true;
    if (frame.player) {
      const pl = frame.player;
      if (!playerState.active) { playerState.x = pl.x; playerState.y = pl.y; playerState.z = pl.z; playerState.yaw = pl.yaw; }
      playerState.tx = pl.x; playerState.ty = pl.y; playerState.tz = pl.z; playerState.tyaw = pl.yaw;
      playerState.active = Boolean(pl.active);
      playerState.targetX = pl.targetX; playerState.targetZ = pl.targetZ;
    }
    if (frame.playtestOverlay) playtestFx.ingestOverlay(frame.playtestOverlay);
  }

  function tick(dt, flyInput, followPlayer) {
    simTime += dt; playtestFx.tick(dt);
    if (extCamTick) { extCamTick(dt); } else { if (flyInput) applyCameraFly(dt, flyInput); controls.update(); }
    buildingLod.update(performance.now());
    dressing.update(performance.now());

    const alpha = Math.min(1, dt * 12);
    const tun = (lastFrame && lastFrame.tuning) || {};
    const carDist = tun.carRealDistMeters || 95;
    const pedDist = tun.pedRealDistMeters || 55;

    renderCars(alpha, carDist);
    renderPeds(alpha, pedDist, dt);
    renderZombies(alpha, pedDist, dt);
    renderSquad(alpha, dt);
    renderPlayer(alpha, followPlayer, dt);

    if (lastFrame) {
      const fy = world.terrain ? hAt(world.terrain, lastFrame.focusX, lastFrame.focusZ) : 0;
      if (world.overlays && world.overlays.sitesGroup) {
        const camAlt = Math.max(0, camera.position.y - fy);
        world.overlays.sitesGroup.visible = layers.overlays && camAlt > 240;
      }
      if (layers.rings) rings.update(lastFrame.focusX, fy, lastFrame.focusZ, pedDist, carDist, 260, lastFrame.focusMode === 'pin');
      if (layers.interiors) interiors.sync(lastFrame.peekBuildings, dt, simTime);
    }
    renderer.render(scene, camera);
  }

  function applyCameraFly(dt, inp) {
    if (!inp.f && !inp.r && !inp.u) return;
    const fwd = new THREE.Vector3(); camera.getWorldDirection(fwd); fwd.y = 0;
    if (fwd.lengthSq() < 1e-6) fwd.set(0, 0, -1); else fwd.normalize();
    const right = new THREE.Vector3().crossVectors(fwd, camera.up).normalize();
    const mv = new THREE.Vector3().addScaledVector(fwd, inp.f).addScaledVector(right, inp.r); mv.y += inp.u;
    mv.normalize().multiplyScalar(Math.max(55, camera.position.distanceTo(controls.target)) * (inp.fast ? 2.2 : 0.75) * dt);
    camera.position.add(mv); controls.target.add(mv);
  }

  function renderCars(alpha, realDist) {
    let px = 0; const activeReal = new Set(), cam = camera.position, roadIdx = getRoadLaneIndex({ world });
    for (const c of carStates.values()) {
      c.x += (c.tx - c.x) * alpha; c.y += (c.ty - c.y) * alpha; c.z += (c.tz - c.z) * alpha; c.yaw = safeLerpYaw(c.yaw, c.tyaw, alpha);
      const spec = vehicleSpec(c.kind), pose = alignVehiclePoseToRoad(c.x, c.z, c.yaw, spec.wid, c.state, roadIdx);
      if (roadIdx && !pose.onRoad) continue;
      if (Math.hypot(pose.x - cam.x, c.y - cam.y, pose.z - cam.z) <= realDist) {
        activeReal.add(c.id);
        let vis = realCars.get(c.id);
        if (!vis) { vis = assets.createDetailedVehicleGroup(c.kind); realCarsGroup.add(vis.root); realCars.set(c.id, vis); }
        vis.root.position.set(pose.x, c.y + 0.06, pose.z); vis.root.rotation.y = pose.yaw;
        vis.brakeMat.opacity = (c.state !== 'Running' || c.speed < 1.2) ? 0.95 : 0.2;
      } else if (px < MAX_CARS) {
        posV.set(pose.x, c.y + spec.h * 0.45 + 0.08, pose.z); quat.setFromAxisAngle(yUp, pose.yaw); sclV.set(spec.wid, spec.h * 0.85, spec.len);
        m4.compose(posV, quat, sclV); carProxy.setMatrixAt(px, m4); colTmp.setHex(spec.color); carProxy.setColorAt(px, colTmp); px++;
      }
    }
    carProxy.count = px; carProxy.instanceMatrix.needsUpdate = true; if (carProxy.instanceColor) carProxy.instanceColor.needsUpdate = true;
    for (const [id, v] of realCars) if (!activeReal.has(id)) { realCarsGroup.remove(v.root); realCars.delete(id); }
  }
  function renderPeds(alpha, realDist, dt) {
    let px = 0; const activeReal = new Set(); const cam = camera.position;
    for (const p of pedStates.values()) {
      p.x += (p.tx - p.x) * alpha; p.y += (p.ty - p.y) * alpha; p.z += (p.tz - p.z) * alpha; p.yaw = lerpAngle(p.yaw, p.tyaw, alpha);
      if (Math.hypot(p.x - cam.x, p.y - cam.y, p.z - cam.z) <= realDist) {
        activeReal.add(p.id);
        let vis = realPeds.get(p.id);
        if (!vis) {
          const col = OUTFIT_COLORS[Math.abs(p.bodyIdx || 0) % OUTFIT_COLORS.length];
          vis = animBank.createAnimatedHumanGroup('Civilian_Locomotion', col, false, null, p.sex || 'male');
          realPedsGroup.add(vis.root); realPeds.set(p.id, vis);
        }
        vis.root.position.set(p.x, p.y, p.z); vis.root.rotation.y = p.yaw;
        vis.anim.update({ speed: p.speed, fleeing: p.fleeing, paused: p.paused }, dt, simTime);
      } else if (px < MAX_PEDS) {
        const bob = (!p.paused && p.speed > 0.15) ? Math.abs(Math.sin(simTime * (p.fleeing ? 11 : 7) + p.id)) * 0.08 : 0;
        posV.set(p.x, p.y + bob, p.z); quat.setFromAxisAngle(yUp, p.yaw); sclV.set(1, 1, 1);
        m4.compose(posV, quat, sclV); pedProxy.setMatrixAt(px, m4);
        colTmp.setHex(p.fleeing ? 0xfbbf24 : OUTFIT_COLORS[Math.abs(p.bodyIdx) % OUTFIT_COLORS.length]); pedProxy.setColorAt(px, colTmp); px++;
      }
    }
    pedProxy.count = px; pedProxy.instanceMatrix.needsUpdate = true; if (pedProxy.instanceColor) pedProxy.instanceColor.needsUpdate = true;
    for (const [id, v] of realPeds) if (!activeReal.has(id)) { realPedsGroup.remove(v.root); v.dispose(); realPeds.delete(id); }
  }

  function renderZombies(alpha, realDist, dt) {
    let px = 0, cx = 0; const activeReal = new Set(); const cam = camera.position;
    for (const z of zStates.values()) {
      z.x += (z.tx - z.x) * alpha; z.y += (z.ty - z.y) * alpha; z.z += (z.tz - z.z) * alpha; z.yaw = lerpAngle(z.yaw, z.tyaw, alpha);
      if (Math.hypot(z.x - cam.x, z.y - cam.y, z.z - cam.z) <= realDist) {
        activeReal.add(z.id);
        let vis = realZombies.get(z.id);
        if (!vis) {
          vis = animBank.createAnimatedHumanGroup('Zombie_Default', 0x991b1b, false, null, z.sex || 'male');
          realZombiesGroup.add(vis.root); realZombies.set(z.id, vis);
        }
        vis.root.position.set(z.x, z.y, z.z); vis.root.rotation.y = z.yaw;
        vis.anim.update({ speed: z.speed, state: z.state, altAttack: (z.id % 2) === 1 }, dt, simTime);
      } else if (px < MAX_ZOMBIES) {
        const bob = Math.abs(Math.sin(simTime * 8 + z.id)) * 0.09;
        posV.set(z.x, z.y + bob, z.z); quat.setFromAxisAngle(yUp, z.yaw); sclV.set(1.05, 1, 1.05);
        m4.compose(posV, quat, sclV); zombieProxy.setMatrixAt(px, m4); px++;
      }
      if (layers.cones && cx < MAX_ZOMBIES) {
        const vr = z.visionRange || 26;
        posV.set(z.x, z.y + 0.18, z.z); quat.setFromAxisAngle(yUp, z.yaw - Math.PI * 0.5); sclV.set(vr, 1, vr);
        m4.compose(posV, quat, sclV); coneInst.setMatrixAt(cx++, m4);
      }
    }
    zombieProxy.count = px; zombieProxy.instanceMatrix.needsUpdate = true;
    coneInst.count = cx; coneInst.instanceMatrix.needsUpdate = true;
    for (const [id, v] of realZombies) if (!activeReal.has(id)) { realZombiesGroup.remove(v.root); v.dispose(); realZombies.delete(id); }
  }

  function renderSquad(alpha, dt) {
    const active = new Set();
    for (const m of squadStates.values()) {
      const prevX = m.x, prevZ = m.z;
      m.x += (m.tx - m.x) * alpha; m.y += (m.ty - m.y) * alpha; m.z += (m.tz - m.z) * alpha; m.yaw = lerpAngle(m.yaw, m.tyaw, alpha);
      const effSpd = Math.max(Number(m.speed || 0), dt > 1e-4 ? Math.hypot(m.x - prevX, m.z - prevZ) / dt : 0);
      active.add(m.id);
      let vis = realSquad.get(m.id);
      if (!vis) {
        vis = animBank.createAnimatedHumanGroup('Player_Default', 0x22d3ee, true, makeTextSprite, m.sex || 'male');
        vis.labelObj.draw(m.name || ('Squad #' + m.id), m.order || 'Follow', '#22d3ee');
        squadGroup.add(vis.root); realSquad.set(m.id, vis);
      }
      vis.root.position.set(m.x, m.y, m.z); vis.root.rotation.y = m.yaw;
      vis.anim.update({ speed: effSpd, isInCombat: m.order === 'AttackMove', isSprinting: effSpd > 4.4 }, dt, simTime);
    }
    for (const [id, v] of realSquad) if (!active.has(id)) { squadGroup.remove(v.root); v.dispose(); realSquad.delete(id); }
  }

  function renderPlayer(alpha, followPlayer, dt) {
    playerVisual.root.visible = playerState.active;
    if (!playerState.active) { targetRing.visible = false; return; }
    const prevX = playerState.x, prevZ = playerState.z;
    playerState.x += (playerState.tx - playerState.x) * alpha;
    playerState.y += (playerState.ty - playerState.y) * alpha;
    playerState.z += (playerState.tz - playerState.z) * alpha;
    playerState.yaw = lerpAngle(playerState.yaw, playerState.tyaw, alpha);
    const pSpd = dt > 1e-4 ? Math.hypot(playerState.x - prevX, playerState.z - prevZ) / dt : 0;
    playerVisual.root.position.set(playerState.x, playerState.y, playerState.z);
    playerVisual.root.rotation.y = playerState.yaw;
    playerVisual.anim.update({ speed: pSpd, isSprinting: pSpd > 4.6 }, dt, simTime);

    if (followPlayer) {
      const dx = playerState.x - controls.target.x, dz = playerState.z - controls.target.z;
      controls.target.x += dx * alpha * 0.5; controls.target.z += dz * alpha * 0.5;
      camera.position.x += dx * alpha * 0.5; camera.position.z += dz * alpha * 0.5;
    }
    if (playerState.targetX !== null && playerState.targetZ !== null) {
      const ty = world.terrain ? hAt(world.terrain, playerState.targetX, playerState.targetZ) : playerState.y;
      targetRing.position.set(playerState.targetX, ty + 0.16, playerState.targetZ);
      targetRing.visible = true;
    } else targetRing.visible = false;
  }

  // Click handling: inspect buildings OR set virtual player target in Player mode
  let downXY = null;
  renderer.domElement.addEventListener('pointerdown', ev => { if (ev.button === 0) downXY = [ev.clientX, ev.clientY]; });
  window.addEventListener('pointerup', ev => {
    if (!downXY) return;
    const moved = Math.hypot(ev.clientX - downXY[0], ev.clientY - downXY[1]); downXY = null;
    if (moved >= 5) return;
    const rect = renderer.domElement.getBoundingClientRect();
    if (ev.clientX < rect.left || ev.clientX > rect.right || ev.clientY < rect.top || ev.clientY > rect.bottom) return;
    ptr.x = ((ev.clientX - rect.left) / rect.width) * 2 - 1;
    ptr.y = -((ev.clientY - rect.top) / rect.height) * 2 + 1;
    raycaster.setFromCamera(ptr, camera);

    const bHit = buildingLod.pickAt(raycaster);
    if (bHit && hooks.onBuildingClick) { hooks.onBuildingClick(bHit.buildingIdx); return; }
    if (world.buildingsMesh && world.buildingsMesh.visible) {
      const cHits = raycaster.intersectObject(world.buildingsMesh, false);
      if (cHits.length && cHits[0].instanceId !== undefined && hooks.onBuildingClick) { hooks.onBuildingClick(cHits[0].instanceId); return; }
    }
    if (world.terrainApi && world.terrainApi.mesh.visible) {
      const gHits = raycaster.intersectObject(world.terrainApi.mesh, false);
      if (gHits.length && hooks.onGroundClick) hooks.onGroundClick(gHits[0].point.x, gHits[0].point.z);
    }
  });

  function resize() {
    const w = Math.max(1, host.clientWidth), h = Math.max(1, host.clientHeight);
    camera.aspect = w / h; camera.updateProjectionMatrix(); renderer.setSize(w, h, false);
  }
  new ResizeObserver(resize).observe(host); resize();

  return {
    renderer, scene, sun, hemi, camera, controls, world, layers, worldGroup, playtestFx, assets,
    playerVisual, playerState, realSquad, realZombies, realCars, zStates, squadStates, carStates,
    loadSeed, focusXZ, flyToCity, applyLayers, ingestFrame, tick, resize,
    getCamAltitude: () => Math.max(0, camera.position.y - (world.terrain ? hAt(world.terrain, camera.position.x, camera.position.z) : 0)),
    getPlayerPos: () => ({ x: playerState.x, y: playerState.y, z: playerState.z, yaw: playerState.yaw }),
    setExternalCameraTick: fn => { extCamTick = fn; controls.enabled = !fn; },
    setLayer: (k, v) => { layers[k] = Boolean(v); applyLayers(); },
    clearInteriors: () => interiors.clearAll(),
    setFloorSlice: (bi, floor) => interiors.setFloorSlice(bi, floor),
    getFloorSlice: bi => interiors.getFloorSlice(bi),
    getAnimSummary: () => ({ ready: animBank.isReady(), umaSexes: animBank.getLoadedSexes ? animBank.getLoadedSexes() : 0, clips: animBank.getClipCount(), riggedActors: realPeds.size + realZombies.size + realSquad.size + (playerState.active ? 1 : 0), playerState: playerVisual.anim.getDebugInfo().state }),
    getDressingStats: () => dressing.getStats(),
    getParkedCars: () => (dressing.getParkedCars ? dressing.getParkedCars() : []),
    getBuildingLodStats: () => buildingLod.getStats(),
    loadRealRoadMesh, reloadSeedPreservingCamera,
    getRoadMeshStats: () => world.roadMeshStats,
    setRoadAudit: (rpt, filt) => roadAudit.setAudit(rpt, filt),
    setRoadHotspots: hs => roadAudit.setHotspots(hs),
    setHighlightedFault: f => roadAudit.setHighlightedFault(f),
    setCameraPose: (px, py, pz, tx, ty, tz) => { camera.position.set(px, py, pz); controls.target.set(tx, ty, tz); controls.update(); }
  };
}

function syncEntityMap(map, arr) {
  const seen = new Set();
  for (const it of arr) {
    seen.add(it.id);
    let s = map.get(it.id);
    if (!s) { s = { ...it, tx: it.x, ty: it.y, tz: it.z, tyaw: it.yaw }; map.set(it.id, s); }
    else { Object.assign(s, { tx: it.x, ty: it.y, tz: it.z, tyaw: it.yaw, speed: it.speed, state: it.state, lod: it.lod, paused: it.paused, fleeing: it.fleeing, kind: it.kind, sex: it.sex, health: it.health }); }
  }
  for (const id of Array.from(map.keys())) if (!seen.has(id)) map.delete(id);
}
