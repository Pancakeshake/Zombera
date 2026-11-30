/* interior-lab.js - Interactive 3D Cutaway Interior & NPC Prop-Interaction Lab (Stage I1).
   Renders real Zombera Shared Building Library layouts via sim-interior-layout.js (zero
   placeholder boxes), procedural studio IBL for crisp PBR contrast, real game-ready FBX
   props, clothed UMA NPCs on typed InteractionAnchors, wall-clear inside-room close-up
   cameras, and window.__INTERIOR_LAB__ for headless capture & Codex Visual QA. */

import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { buildMultiFloorLayoutShell, applyFloorSliceVisibility } from '../sim-interior-layout.js';
import { getInteriorMaterials } from '../sim-interior-textures.js';
import { createInteriorPropLoader } from './interior-prop-loader.js';
import { dressBuildingInterior, evaluateInteriorOracles, buildDoorSwingPlanOverlays, measureLayoutBounds } from './interior-room-dresser.js';
import { createInteriorNpcManager } from './interior-npc-actors.js';
import { stitchSheetDataUrl, buildStudioEnvironment, createCommercialFloorMaterial, createFineOakFloorMaterial, createArchitecturalGlassMaterial, createInteriorCeilingCap, measureFloorCameraBounds, computeOverviewCameraPose, computeTopdownCameraPose, addClinicVinylFloors, deoverlapNpcBadges, addDistinctBedroomFloors, addClinicArchitectureDetails, createExteriorStreetBackdrop } from './interior-lab-stage.js';

const q = id => document.getElementById(id);

function cloneLayoutWithoutPlaceholderFurniture(layout) {
  const copy = JSON.parse(JSON.stringify(layout));
  for (const lvl of (copy.levels || [])) {
    for (const rm of (lvl.rooms || [])) {
      rm.id = String(rm.id || 'room') + '_stair';
    }
  }
  return copy;
}

function disposeGroupMeshes(grp) {
  while (grp.children.length) {
    const ch = grp.children[0];
    grp.remove(ch);
    ch.traverse(n => {
      if (n.geometry && !n.userData?.sharedGeo) n.geometry.dispose();
    });
  }
}

function clamp(v, lo, hi) {
  return hi < lo ? (lo + hi) * 0.5 : Math.max(lo, Math.min(hi, v));
}

class InteriorLabApp {
  constructor() {
    this.vp = q('il-viewport');
    this.scene = new THREE.Scene();
    this.scene.background = new THREE.Color(0x111722);
    this.camera = new THREE.PerspectiveCamera(44, 16 / 9, 0.1, 180);
    this.camera.position.set(11, 12, 13);

    this.renderer = new THREE.WebGLRenderer({ antialias: true, preserveDrawingBuffer: true });
    this.renderer.setPixelRatio(Math.min(2, window.devicePixelRatio || 1));
    this.renderer.outputColorSpace = THREE.SRGBColorSpace;
    this.renderer.shadowMap.enabled = true;
    this.renderer.shadowMap.type = THREE.PCFSoftShadowMap;
    this.renderer.toneMapping = THREE.ACESFilmicToneMapping;
    this.renderer.toneMappingExposure = 1.15;
    this.vp.appendChild(this.renderer.domElement);

    this.scene.environment = buildStudioEnvironment(THREE, this.renderer);
    if ('environmentIntensity' in this.scene) this.scene.environmentIntensity = 0.65;

    this.controls = new OrbitControls(this.camera, this.renderer.domElement);
    this.controls.enableDamping = true;
    this.controls.dampingFactor = 0.08;
    this.controls.maxPolarAngle = Math.PI * 0.49;

    this.setupLightingAndStage();

    this.buildingRoot = new THREE.Group();
    this.shellGroup = new THREE.Group();
    this.propsRoot = new THREE.Group();
    this.actorsRoot = new THREE.Group();
    this.buildingRoot.add(this.shellGroup, this.propsRoot, this.actorsRoot);
    this.scene.add(this.buildingRoot);

    this.raycaster = new THREE.Raycaster();
    this.propLoader = createInteriorPropLoader(THREE);
    this.npcManager = createInteriorNpcManager(THREE);
    this.bindings = null;
    this.layout = null;
    this.buildingId = 'corner-shop';
    this.shellBuilt = null;
    this.dressed = null;
    this.npcState = null;
    this.focusFloor = 0;
    this.lastOracles = null;
    this.ready = false;

    this.bindUi();
    window.addEventListener('resize', () => this.resize());
    this.resize();
    this.exposeAutomation();
    this.startRenderLoop();
    this.init();
  }

  setupLightingAndStage() {
    const hemi = new THREE.HemisphereLight(0xf1f5ff, 0x3b4658, 1.42);
    const key = new THREE.DirectionalLight(0xfff7e6, 1.85);
    key.position.set(14, 24, 16);
    key.castShadow = true;
    key.shadow.mapSize.set(2048, 2048);
    key.shadow.camera.near = 2;
    key.shadow.camera.far = 70;
    const d = 18;
    key.shadow.camera.left = -d; key.shadow.camera.right = d;
    key.shadow.camera.top = d; key.shadow.camera.bottom = -d;
    key.shadow.normalBias = 0.02;
    const fill = new THREE.DirectionalLight(0xcbe6ff, 1.05);
    fill.position.set(-14, 14, -10);
    const rim = new THREE.DirectionalLight(0xbae6fd, 0.80);
    rim.position.set(-10, 10, 14);
    this.scene.add(hemi, key, fill, rim);

    const ground = new THREE.Mesh(
      new THREE.PlaneGeometry(90, 90),
      new THREE.MeshStandardMaterial({ color: 0x18202c, roughness: 0.95, metalness: 0.02 })
    );
    ground.rotation.x = -Math.PI * 0.5;
    ground.position.y = -0.04;
    ground.receiveShadow = true;
    const grid = new THREE.GridHelper(60, 60, 0x334155, 0x222d3d);
    grid.position.y = -0.02;
    this.groundMesh = ground;
    this.gridHelper = grid;
    this.scene.add(ground, grid);
  }

  resize() {
    const w = Math.max(320, this.vp.clientWidth || 1280);
    const h = Math.max(240, this.vp.clientHeight || 720);
    this.camera.aspect = w / h;
    this.camera.updateProjectionMatrix();
    this.renderer.setSize(w, h, false);
  }

  setStatus(txt) {
    const el = q('il-status-pill');
    if (el) el.textContent = txt;
  }

  async init() {
    this.setStatus('Loading prop bindings & UMA rigs...');
    const [bRes] = await Promise.all([
      fetch('./interior-lab/interior-prop-bindings.json', { cache: 'no-store' }),
      this.npcManager.ensureLoaded()
    ]);
    this.bindings = await bRes.json();
    const qs = new URLSearchParams(location.search);
    const initialId = qs.get('building') || 'corner-shop';
    const initialFloor = qs.has('floor') ? Number(qs.get('floor')) : null;
    await this.loadBuilding(initialId, initialFloor);
    this.ready = true;
  }

  async loadBuilding(buildingId, floorIdx = null) {
    this.ready = false;
    this.buildingId = buildingId || 'corner-shop';
    const sel = q('il-building-sel');
    if (sel && sel.value !== this.buildingId) sel.value = this.buildingId;
    this.setStatus(`Loading ${this.buildingId}...`);

    if (this.npcState) {
      this.npcManager.disposeActors(this.npcState.npcRecords);
      this.npcState = null;
    }
    disposeGroupMeshes(this.shellGroup);
    disposeGroupMeshes(this.propsRoot);
    disposeGroupMeshes(this.actorsRoot);
    this.propLoader.resetStats();

    const res = await fetch('/api/buildings/' + encodeURIComponent(this.buildingId) + '/layout');
    if (!res.ok) throw new Error(`Layout fetch failed (${res.status}) for ${this.buildingId}`);
    const payload = await res.json();
    this.layout = payload.layout || payload;

    const bnd = measureLayoutBounds(this.layout);
    const lw = Math.max(1, bnd.maxX - bnd.minX);
    const ld = Math.max(1, bnd.maxZ - bnd.minZ);
    const shellLayout = cloneLayoutWithoutPlaceholderFurniture(this.layout);
    const bpDefault = this.bindings?.buildingBlueprints?.[this.buildingId]?.defaultFloor ?? 0;
    const storeys = Math.max(1, (this.layout.levels || []).length);
    this.focusFloor = (floorIdx === null || floorIdx === undefined || Number.isNaN(Number(floorIdx)))
      ? Math.min(bpDefault, storeys - 1)
      : clamp(Number(floorIdx), 0, storeys - 1);

    this.shellBuilt = buildMultiFloorLayoutShell(THREE, this.shellGroup, { width: lw, depth: ld }, shellLayout, storeys - 1);
    const storeyH = Math.max(2.4, Number(this.layout.storeyHeight || 3.0)), cutH = Math.min(2.22, Math.max(1.85, storeyH - 0.55));
    this.ceilingCap = createInteriorCeilingCap(THREE, lw, ld, cutH, 2.76);
    this.exteriorBackdrop = createExteriorStreetBackdrop(THREE, lw, ld);
    this.shellGroup.add(this.ceilingCap, this.exteriorBackdrop);
    this.upgradeCommercialFloorMaterials();

    this.dressed = await dressBuildingInterior(THREE, this.layout, this.buildingId, this.bindings, this.propLoader);
    addClinicVinylFloors(THREE, this.layout, this.dressed, this.buildingId, this.shellGroup);
    addClinicArchitectureDetails(THREE, this.layout, this.dressed, this.buildingId, this.shellGroup);
    addDistinctBedroomFloors(THREE, this.layout, this.dressed, this.buildingId);
    this.planDoorArcsByFloor = buildDoorSwingPlanOverlays(THREE, this.layout, this.dressed);
    for (const dg of this.planDoorArcsByFloor) this.shellGroup.add(dg);
    for (const fg of this.dressed.propsByFloor) this.propsRoot.add(fg);

    this.npcState = await this.npcManager.spawnActorsForBuilding(this.dressed, this.bindings);
    for (const ag of this.npcState.actorsByFloor) this.actorsRoot.add(ag);

    this.setFloor(this.focusFloor);
    this.lastOracles = evaluateInteriorOracles(this.dressed, this.npcState.npcRecords, this.propLoader.getStats());
    this.renderSidebar();
    this.snapCamera('overview');
    this.renderNow();
    this.setStatus(`${this.buildingId} · F${this.focusFloor} · ${this.lastOracles.placedPropCount} props · ${this.lastOracles.dressedNpcCount}/${this.lastOracles.npcCount} clothed NPCs`);
    this.ready = true;
    return this.lastOracles;
  }

  upgradeCommercialFloorMaterials() {
    const mats = getInteriorMaterials(THREE);
    const baseCarpet = mats?.carpetFloor, baseWood = mats?.woodFloor;
    if (!baseCarpet || !this.shellGroup) return;
    if (!this.floorOverrides) {
      this.floorOverrides = {
        retail_tile: createCommercialFloorMaterial(THREE, 'retail_tile'),
        office_carpet: createCommercialFloorMaterial(THREE, 'office_carpet'),
        fine_oak: createFineOakFloorMaterial(THREE),
        glass_daylight: createArchitecturalGlassMaterial(THREE, false),
        glass_clinic: createArchitecturalGlassMaterial(THREE, true)
      };
    }
    const replacement = this.buildingId === 'corner-shop' ? this.floorOverrides.retail_tile : this.floorOverrides.office_carpet;
    const glassMat = this.buildingId === 'clinic' ? this.floorOverrides.glass_clinic : this.floorOverrides.glass_daylight;
    const oakMat = this.buildingId === 'clinic' ? this.floorOverrides.fine_oak : null;
    this.shellGroup.traverse(n => {
      if (!n.isMesh) return;
      if (replacement && n.material === baseCarpet) n.material = replacement;
      else if (oakMat && baseWood && n.material === baseWood) n.material = oakMat;
      else if (glassMat && n.material?.transparent && n.material.opacity < 0.6) n.material = glassMat;
    });
  }

  setFloor(floorIdx) {
    const storeys = Math.max(1, (this.layout?.levels || []).length);
    const val = (floorIdx === null || floorIdx === undefined || floorIdx === 'all')
      ? null
      : clamp(Number(floorIdx), 0, storeys - 1);
    this.focusFloor = val === null ? storeys - 1 : val;
    if (this.shellBuilt) {
      if (val !== null) this.shellBuilt.ensureFloor(val);
      applyFloorSliceVisibility(this.shellBuilt.floorGroups, val);
      // Isolate upper floors cleanly so lower single-storey wings (e.g. F0 garage) never appear as F1 drop-off doors
      if (val !== null && val > 0) this.shellBuilt.floorGroups.forEach((fg, i) => { if (fg) fg.visible = (i === val); });
    }
    for (let i = 0; i < (this.dressed?.propsByFloor?.length || 0); i++) {
      this.dressed.propsByFloor[i].visible = val === null ? true : (i === val);
    }
    for (let i = 0; i < (this.npcState?.actorsByFloor?.length || 0); i++) {
      this.npcState.actorsByFloor[i].visible = val === null ? true : (i === val);
    }
    this.updateFloorButtons(val);
    this.renderNow();
  }

  getRoomWorldRect(roomId, floorIdx) {
    const lvl = (this.layout?.levels || [])[floorIdx];
    const rm = (lvl?.rooms || []).find(r => r.id === roomId);
    if (!rm || !rm.rects?.length || !this.dressed) return null;
    let minX = Infinity, maxX = -Infinity, minZ = Infinity, maxZ = -Infinity;
    for (const rc of rm.rects) {
      const a = this.dressed.toWorld(rc[0], 0, rc[1]);
      const b = this.dressed.toWorld(rc[2], 0, rc[3]);
      minX = Math.min(minX, a.x, b.x); maxX = Math.max(maxX, a.x, b.x);
      minZ = Math.min(minZ, a.z, b.z); maxZ = Math.max(maxZ, a.z, b.z);
    }
    return { minX, maxX, minZ, maxZ };
  }

  ensureUnobstructedCam(camPos, targetPos, roomRect) {
    const dir = new THREE.Vector3().subVectors(targetPos, camPos);
    const dist = dir.length();
    if (dist < 0.25) return camPos;
    this.shellGroup.updateMatrixWorld(true);
    const activeShell = this.shellBuilt?.floorGroups?.[this.focusFloor] || this.shellGroup;
    this.raycaster.set(camPos, dir.clone().normalize());
    this.raycaster.far = Math.max(0.1, dist - 0.18);
    const hits = this.raycaster.intersectObject(activeShell, true);
    if (!hits.length) return camPos;

    // Pull camera cleanly past the blocking wall face and clamp inside target room if known
    const hitDist = hits[0].distance;
    const step = Math.min(dist - 0.85, hitDist + 0.35);
    const nudged = camPos.clone().addScaledVector(dir.normalize(), Math.max(0, step));
    if (roomRect) {
      nudged.x = clamp(nudged.x, roomRect.minX + 0.28, roomRect.maxX - 0.28);
      nudged.z = clamp(nudged.z, roomRect.minZ + 0.28, roomRect.maxZ - 0.28);
    }
    return nudged;
  }

  snapCamera(spec) {
    if (!this.layout || !this.dressed) return;
    const storeyH = Math.max(2.4, Number(this.layout.storeyHeight || 3.0));
    const lvl = (this.layout.levels || [])[this.focusFloor];
    const floorY = Number.isFinite(Number(lvl?.floorY)) ? Number(lvl.floorY) : this.focusFloor * storeyH;
    const { lw, ld, cxOff, czOff } = measureFloorCameraBounds(lvl, this.dressed.bounds, this.focusFloor > 0);

    const isCutawayShot = (typeof spec === 'string' && (spec === 'overview' || spec === 'topdown')) || Boolean(spec?.cutaway);
    if (this.gridHelper) this.gridHelper.visible = isCutawayShot;
    if (this.ceilingCap) { this.ceilingCap.position.y = floorY; this.ceilingCap.visible = !isCutawayShot; }
    if (this.exteriorBackdrop) { this.exteriorBackdrop.visible = !isCutawayShot; this.exteriorBackdrop.position.y = this.focusFloor > 0 ? -1.9 : 0; }
    (this.planDoorArcsByFloor || []).forEach((g, idx) => { g.visible = (spec === 'topdown' && idx === this.focusFloor); });
    if (this.scene?.background) this.scene.background.setHex(isCutawayShot ? 0x111722 : 0x7e94ab);
    if (this.groundMesh?.material?.color) this.groundMesh.material.color.setHex(isCutawayShot ? 0x18202c : 0x4b5563);

    this.camera.up.set(0, 1, 0);
    if (typeof spec === 'string') {
      if (spec === 'overview') {
        const pose = computeOverviewCameraPose(THREE, lw, ld, floorY, this.camera.fov, this.camera.aspect, cxOff, czOff, this.focusFloor > 0);
        this.controls.target.copy(pose.target);
        this.camera.position.copy(pose.pos);
      } else if (spec === 'topdown') {
        const td = computeTopdownCameraPose(THREE, lw, ld, floorY, this.camera.fov, this.camera.aspect, cxOff, czOff);
        this.camera.up.copy(td.up);
        this.controls.target.copy(td.target);
        this.camera.position.copy(td.pos);
      } else if (spec.startsWith('anchor:')) {
        const key = spec.slice(7);
        const anchor = this.dressed.anchors.find(a => a.id === key || a.kind === key);
        if (anchor) this.snapCamera({ anchorId: anchor.id, view: 'hero34' });
        return;
      }
    } else if (spec && typeof spec === 'object') {
      if (spec.layoutCam) {
        const p = this.dressed.toWorld(spec.layoutCam.pos[0], floorY + 0.12 + spec.layoutCam.pos[1], spec.layoutCam.pos[2]);
        const t = this.dressed.toWorld(spec.layoutCam.target[0], floorY + 0.12 + spec.layoutCam.target[1], spec.layoutCam.target[2]);
        this.controls.target.set(t.x, t.y, t.z);
        this.camera.position.set(p.x, p.y, p.z);
      } else if (spec.target && spec.pos) {
        this.controls.target.set(...spec.target);
        this.camera.position.set(...spec.pos);
      } else if (spec.anchorId || spec.anchorKind || spec.propId) {
        const anchor = this.dressed.anchors.find(a =>
          (spec.anchorId && a.id === spec.anchorId) ||
          (spec.anchorKind && a.kind === spec.anchorKind && (spec.floor === undefined || a.floor === spec.floor))
        );
        const prop = spec.propId ? this.dressed.placedById.get(spec.propId) : (anchor ? this.dressed.placedById.get(anchor.hostPropId) : null);
        const tx = anchor ? anchor.x : (prop ? prop.worldX : 0);
        const tz = anchor ? anchor.z : (prop ? prop.worldZ : 0);
        const fy = anchor ? anchor.floorY : (prop ? prop.worldY : floorY + 0.12);
        const yaw = anchor ? anchor.yaw : (prop ? prop.yaw : 0);
        const fx = Math.sin(yaw), fz = Math.cos(yaw);
        const rx = Math.cos(yaw), rz = -Math.sin(yaw);
        const view = spec.view || 'hero34';
        const dist = Number(spec.dist || (view === 'side' ? 2.15 : 2.85));
        let px = tx, py = fy + 2.25, pz = tz;
        let aimX = tx, aimY = fy + 0.85, aimZ = tz;

        if (anchor?.pairTargetId && this.dressed.placedById.has(anchor.pairTargetId) && view === 'pair') {
          const tgt = this.dressed.placedById.get(anchor.pairTargetId);
          aimX = (tx + tgt.worldX) * 0.5;
          aimZ = (tz + tgt.worldZ) * 0.5;
          aimY = fy + 0.82;
          const sideSign = spec.sideSign ?? 1;
          px = aimX + rx * sideSign * dist * 0.92 - fx * dist * 0.45;
          pz = aimZ + rz * sideSign * dist * 0.92 - fz * dist * 0.45;
          py = fy + (spec.height ?? 2.35);
        } else if (view === 'side') {
          const sideSign = spec.sideSign ?? 1;
          px = tx + rx * sideSign * dist + fx * 0.30;
          pz = tz + rz * sideSign * dist + fz * 0.30;
          py = fy + (spec.height ?? 1.10);
          aimY = fy + (anchor?.kind === 'Sleep_Supine' ? 0.62 : 0.68);
        } else {
          const sideSign = spec.sideSign ?? 0.68;
          const frontSign = spec.frontSign ?? 0.82;
          px = tx + fx * frontSign * dist + rx * sideSign * dist;
          pz = tz + fz * frontSign * dist + rz * sideSign * dist;
          py = fy + (spec.height ?? 2.35);
          aimY = fy + (anchor?.kind === 'Sleep_Supine' ? 0.65 : 0.88);
        }

        const roomRect = anchor ? this.getRoomWorldRect(anchor.roomId, anchor.floor) : null;
        if (roomRect && (view === 'side' || spec.insideRoom)) {
          px = clamp(px, roomRect.minX + 0.30, roomRect.maxX - 0.30);
          pz = clamp(pz, roomRect.minZ + 0.30, roomRect.maxZ - 0.30);
        }
        const targetV = new THREE.Vector3(aimX, aimY, aimZ);
        const camV = this.ensureUnobstructedCam(new THREE.Vector3(px, py, pz), targetV, roomRect);
        this.controls.target.copy(targetV);
        this.camera.position.copy(camV);
      }
    }
    this.controls.update();
    this.renderNow();
  }

  renderNow() {
    this.npcManager.updateBadgeScales(this.npcState?.npcRecords, this.camera);
    deoverlapNpcBadges(THREE, this.npcState?.npcRecords, this.camera);
    this.renderer.render(this.scene, this.camera);
  }

  startRenderLoop() {
    const tick = () => {
      this.controls.update();
      this.npcManager.updateBadgeScales(this.npcState?.npcRecords, this.camera);
      this.renderer.render(this.scene, this.camera);
      requestAnimationFrame(tick);
    };
    requestAnimationFrame(tick);
  }

  updateFloorButtons(active) {
    const host = q('il-floor-btns');
    if (!host) return;
    const storeys = Math.max(1, (this.layout?.levels || []).length);
    host.innerHTML = '';
    for (let i = 0; i < storeys; i++) {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'il-seg-btn';
      btn.textContent = `F${i}`;
      btn.setAttribute('aria-pressed', String(active === i));
      btn.addEventListener('click', () => this.setFloor(i));
      host.appendChild(btn);
    }
  }

  renderSidebar() {
    const o = this.lastOracles;
    const box = q('il-oracles');
    if (box && o) {
      const badge = (lbl, val) => `<div class="il-kv-row"><span>${lbl}</span><b class="${val === 0 ? 'ok' : 'bad'}">${val}</b></div>`;
      box.innerHTML =
        `<div class="il-kv-row"><span>Loaded FBX Props</span><b>${o.placedPropCount} (${o.uniqueLoadedProps} uniq)</b></div>` +
        `<div class="il-kv-row"><span>Clothed UMA NPCs</span><b class="${o.dressedNpcCount === o.npcCount ? 'ok' : 'bad'}">${o.dressedNpcCount}/${o.npcCount}</b></div>` +
        badge('Floating Props (>3cm)', o.floatingPropCount) +
        badge('Door/Stair Blocked', o.doorStairBlockedCount) +
        badge('Prop Overlaps (>3cm)', o.propOverlapCount) +
        badge('Backwards Facing', o.backwardsFacingCount) +
        badge('NPC Clipping/Pose', o.npcClipCount) +
        badge('Failed FBX Loads', o.failedPropCount);
    }
    const list = q('il-anchors');
    if (list && this.dressed) {
      list.innerHTML = '';
      for (const a of this.dressed.anchors) {
        const b = document.createElement('button');
        b.type = 'button';
        b.className = 'il-anchor-btn';
        b.textContent = `[F${a.floor}] ${a.kind} · ${a.roomLabel}`;
        b.addEventListener('click', () => {
          this.setFloor(a.floor);
          this.snapCamera({ anchorId: a.id, view: 'hero34', insideRoom: true });
        });
        list.appendChild(b);
      }
    }
  }

  bindUi() {
    q('il-building-sel')?.addEventListener('change', e => this.loadBuilding(e.target.value));
    q('il-cam-overview')?.addEventListener('click', () => this.snapCamera('overview'));
    q('il-cam-topdown')?.addEventListener('click', () => this.snapCamera('topdown'));
    q('il-tg-labels')?.addEventListener('change', e => {
      this.npcManager.setLabelsVisible(this.npcState?.npcRecords, e.target.checked);
      this.renderNow();
    });
    q('il-tg-debug')?.addEventListener('change', e => {
      this.npcManager.setDebugVisible(this.npcState?.npcRecords, e.target.checked);
      this.renderNow();
    });
  }

  exposeAutomation() {
    window.__INTERIOR_LAB__ = {
      isReady: () => Boolean(this.ready),
      loadBuilding: (id, floorIdx = null) => this.loadBuilding(id, floorIdx),
      setFloor: f => this.setFloor(f),
      snapCamera: spec => this.snapCamera(spec),
      getOracles: () => this.lastOracles,
      getAnchors: () => (this.dressed?.anchors || []).map(a => ({ ...a })),
      setLabelsVisible: v => { this.npcManager.setLabelsVisible(this.npcState?.npcRecords, v); this.renderNow(); },
      setBadgeFilter: f => { this.npcManager.setBadgeFilter(this.npcState?.npcRecords, f); this.renderNow(); },
      setDebugAnchors: v => { this.npcManager.setDebugVisible(this.npcState?.npcRecords, v); this.renderNow(); },
      setCleanCapture: clean => {
        document.body.classList.toggle('clean-capture', Boolean(clean));
        this.resize();
        this.renderNow();
      },
      captureCanvasDataUrl: () => {
        this.renderNow();
        return this.renderer.domElement.toDataURL('image/png');
      },
      stitchSheetDataUrl: (tiles, title, gridMode) => stitchSheetDataUrl(tiles, title, gridMode)
    };
  }
}

new InteriorLabApp();
