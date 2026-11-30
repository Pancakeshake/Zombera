/* sim-interior.js - Close-range multi-floor building interior materializer for World & Game 3D Viewers.
   Hides the solid roofed exterior shell, renders EVERY real floor of the matched building layout JSON
   (real rooms, openings, furniture, and 3D stepped staircases), supports live floor slicing (All vs F1..FN),
   and drives real Male & Female UMA characters along C#-simulated multi-floor room and stair paths. */

import { makeTextSprite, OUTFIT_COLORS } from './sim-assets.js';
import { buildMultiFloorLayoutShell, applyFloorSliceVisibility } from './sim-interior-layout.js';

const ACTIVITY_ACCENT = {
  sleeping:   '#818cf8',
  exercising: '#3ddc84',
  eating:     '#fbbf24',
  cooking:    '#f97316',
  talking:    '#38bdf8',
  working:    '#a78bfa',
  freshening: '#2dd4bf',
  sheltering: '#f87171',
  relaxing:   '#94a3b8'
};

function lerpAngle(a, b, t) {
  let d = b - a;
  while (d > Math.PI) d -= Math.PI * 2;
  while (d < -Math.PI) d += Math.PI * 2;
  return a + d * t;
}

export function createInteriorMaterializer(THREE, worldGroup, buildingLod, assets, animBank) {
  const rootGroup = new THREE.Group();
  rootGroup.name = 'sim-interiors-live';
  worldGroup.add(rootGroup);

  const layoutCache = new Map();
  const activeInteriors = new Map(); // buildingIdx -> rec
  const floorSlices = new Map();     // buildingIdx -> null (all) | floorIdx
  let activeHiddenIds = new Set();

  function fetchLayout(layoutName) {
    if (!layoutName) return Promise.resolve(null);
    if (layoutCache.has(layoutName)) return layoutCache.get(layoutName);
    const p = fetch('/api/buildings/' + encodeURIComponent(layoutName) + '/layout')
      .then(r => (r.ok ? r.json() : null))
      .then(j => (j && j.layout ? j.layout : j))
      .catch(() => null);
    layoutCache.set(layoutName, p);
    return p;
  }

  const terrainRay = new THREE.Raycaster();
  const rayOrig = new THREE.Vector3();
  const rayDown = new THREE.Vector3(0, -1, 0);

  function computeClearGroundY(bMeta) {
    let baseY = Number(bMeta.y || 0);
    const terrainMesh = worldGroup.getObjectByName('terrain');
    if (!terrainMesh) return baseY + 0.06;
    const hw = Math.max(2, (bMeta.width || 10) * 0.44);
    const hd = Math.max(2, (bMeta.depth || 10) * 0.44);
    const yaw = (Number(bMeta.yaw) || 0) + Math.PI;
    const cs = Math.cos(yaw), sn = Math.sin(yaw);
    let maxTy = baseY;
    const pts = [[0, 0], [-hw, -hd], [hw, -hd], [-hw, hd], [hw, hd]];
    for (let i = 0; i < pts.length; i++) {
      const wx = bMeta.x + pts[i][0] * cs + pts[i][1] * sn;
      const wz = bMeta.z - pts[i][0] * sn + pts[i][1] * cs;
      rayOrig.set(wx, baseY + 25, wz);
      terrainRay.set(rayOrig, rayDown);
      const hits = terrainRay.intersectObject(terrainMesh, false);
      if (hits.length && hits[0].point.y > maxTy && hits[0].point.y < baseY + 4.5) {
        maxTy = hits[0].point.y;
      }
    }
    return maxTy + 0.08;
  }

  function setFloorSlice(buildingIdx, floorOrNull) {
    const val = (floorOrNull === null || floorOrNull === undefined || floorOrNull === 'all') ? null : Number(floorOrNull);
    if (val === null) floorSlices.delete(buildingIdx);
    else floorSlices.set(buildingIdx, val);
    const rec = activeInteriors.get(buildingIdx);
    if (rec) {
      rec.focusFloor = val;
      if (rec.ensureFloor && val !== null) rec.ensureFloor(val);
      applyFloorSliceVisibility(rec.floorGroups, val);
    }
  }

  function getFloorSlice(buildingIdx) {
    return floorSlices.has(buildingIdx) ? floorSlices.get(buildingIdx) : null;
  }

  function createCutawayForBuilding(bMeta) {
    const grp = new THREE.Group();
    grp.position.set(bMeta.x, computeClearGroundY(bMeta), bMeta.z);
    grp.rotation.y = (Number(bMeta.yaw) || 0) + Math.PI;
    rootGroup.add(grp);

    const shellGroup = new THREE.Group();
    const actorsGroup = new THREE.Group();
    grp.add(shellGroup, actorsGroup);

    const rec = {
      buildingIdx: bMeta.buildingIdx,
      meta: bMeta,
      group: grp,
      shellGroup,
      actorsGroup,
      floorGroups: [],
      roomsByFloor: [],
      ensureFloor: null,
      storeys: Math.max(1, Number(bMeta.storeys || 1)),
      storeyHeight: Math.max(2.4, Number(bMeta.storeyHeight || 3.0)),
      focusFloor: getFloorSlice(bMeta.buildingIdx),
      layoutLoaded: '',
      shellReady: false,
      actors: new Map(),
      lastResidents: []
    };

    const layoutName = (buildingLod.getBuildingLayoutName ? buildingLod.getBuildingLayoutName(bMeta.buildingIdx) : null) || bMeta.layoutName;
    if (layoutName) loadLayoutIntoRec(rec, layoutName);
    else { buildFallbackShell(THREE, rec); rec.shellReady = true; }
    return rec;
  }

  function loadLayoutIntoRec(rec, layoutName) {
    if (!layoutName || rec.layoutLoaded === layoutName) return;
    rec.layoutLoaded = layoutName;
    fetchLayout(layoutName).then(layout => {
      if (!activeInteriors.has(rec.buildingIdx)) return;
      if (!layout || !Array.isArray(layout.levels) || !layout.levels.length) {
        if (!rec.shellReady) { buildFallbackShell(THREE, rec); rec.shellReady = true; }
        return;
      }
      clearGroup(rec.shellGroup);
      const built = buildMultiFloorLayoutShell(THREE, rec.shellGroup, rec.meta, layout, rec.focusFloor);
      rec.floorGroups = built.floorGroups;
      rec.roomsByFloor = built.roomsByFloor;
      rec.ensureFloor = built.ensureFloor;
      rec.storeys = built.storeys;
      rec.storeyHeight = built.storeyHeight;
      rec.shellReady = true;
      applyFloorSliceVisibility(rec.floorGroups, rec.focusFloor);
      syncHiddenSet();
    });
  }

  function syncHiddenSet() {
    const readyHidden = new Set();
    for (const [bi, rec] of activeInteriors) if (rec.shellReady) readyHidden.add(bi);
    if (!setsEqual(readyHidden, activeHiddenIds)) {
      activeHiddenIds = readyHidden;
      if (buildingLod.setHiddenBuildings) buildingLod.setHiddenBuildings(readyHidden);
    }
  }

  function buildFallbackShell(THREE, rec) {
    clearGroup(rec.shellGroup);
    const w = Math.max(5, rec.meta.width || 10);
    const d = Math.max(5, rec.meta.depth || 9);
    const storeys = Math.max(1, Math.min(6, Number(rec.meta.storeys || 1)));
    const sh = Math.max(2.6, Number(rec.meta.storeyHeight || 3.0));
    const fakeLayout = {
      storeyHeight: sh,
      levels: []
    };
    for (let f = 0; f < storeys; f++) {
      const hw = w * 0.5, hd = d * 0.5;
      fakeLayout.levels.push({
        level: f,
        floorY: f * sh,
        outline: [[0, 0], [w, 0], [w, d], [0, d]],
        rooms: [
          { id: 'bed_' + f, type: 'Bedroom', label: 'Bedroom', rects: [[0, 0, hw, hd]] },
          { id: 'kit_' + f, type: 'Kitchen', label: 'Kitchen', rects: [[hw, 0, w, hd]] },
          { id: 'lng_' + f, type: 'Lounge', label: 'Lounge', rects: [[0, hd, w * 0.66, d]] },
          { id: 'bth_' + f, type: 'Bathroom', label: 'Bathroom', rects: [[w * 0.66, hd, w, d]] }
        ],
        openings: [],
        stairs: f + 1 < storeys ? [{ rect: [hw - 0.7, hd - 1.5, hw + 0.7, hd + 1.5], up: 'N', toLevel: f + 1, rise: sh }] : []
      });
    }
    const built = buildMultiFloorLayoutShell(THREE, rec.shellGroup, rec.meta, fakeLayout);
    rec.shellGroup.traverse(n => { if (n.isMesh) { n.castShadow = true; n.receiveShadow = true; } });
    rec.floorGroups = built.floorGroups;
    rec.roomsByFloor = built.roomsByFloor;
    rec.storeys = built.storeys;
    rec.storeyHeight = built.storeyHeight;
    applyFloorSliceVisibility(rec.floorGroups, rec.focusFloor);
  }

  function sync(peekBuildings, dt, timeSec) {
    const want = new Set();
    for (const b of peekBuildings || []) {
      want.add(b.buildingIdx);
      let rec = activeInteriors.get(b.buildingIdx);
      if (!rec) {
        rec = createCutawayForBuilding(b);
        activeInteriors.set(b.buildingIdx, rec);
      } else {
        const wantLayout = (buildingLod.getBuildingLayoutName ? buildingLod.getBuildingLayoutName(b.buildingIdx) : null) || b.layoutName;
        if (wantLayout && rec.layoutLoaded !== wantLayout) loadLayoutIntoRec(rec, wantLayout);
      }
      rec.meta = b;
      rec.lastResidents = b.residents || [];
      syncInteriorActors(rec, dt, timeSec);
    }

    for (const [bi, rec] of activeInteriors) {
      if (!want.has(bi)) {
        disposeInterior(rec);
        activeInteriors.delete(bi);
      }
    }

    syncHiddenSet();
  }

  function syncInteriorActors(rec, dt, timeSec) {
    const residents = rec.lastResidents;
    const aliveIds = new Set();
    const alpha = Math.min(1, Math.max(0.08, dt * 8.5));

    for (let i = 0; i < residents.length; i++) {
      const r = residents[i];
      aliveIds.add(r.personId);
      const sex = r.sex === 'female' ? 'female' : 'male';
      let actor = rec.actors.get(r.personId);
      if (!actor) {
        let vis, anim = null;
        if (animBank && animBank.createAnimatedHumanGroup) {
          const col = OUTFIT_COLORS[Math.abs(r.bodyIdx || 0) % OUTFIT_COLORS.length];
          vis = animBank.createAnimatedHumanGroup('Civilian_Locomotion', col, true, makeTextSprite, sex);
          anim = vis.anim;
        } else {
          vis = assets.createRealHumanGroup(r.bodyIdx, true);
        }
        actor = { personId: r.personId, visual: vis, anim, x: 0, y: 0, z: 0, yaw: 0, initialized: false };
        rec.actorsGroup.add(actor.visual.root);
        rec.actors.set(r.personId, actor);
      }

      const hasServerPose = Number.isFinite(Number(r.localX)) && Number.isFinite(Number(r.localZ)) &&
        (Math.abs(Number(r.localX)) > 1e-4 || Math.abs(Number(r.localZ)) > 1e-4 || Math.abs(Number(r.localY)) > 1e-4 || Boolean(r.roomId));
      const floorIdx = Math.max(0, Number(r.floor || 0));
      let tx, ty, tz, tyaw;
      if (hasServerPose) {
        tx = Number(r.localX || 0);
        ty = Number(r.localY || (floorIdx * rec.storeyHeight));
        tz = Number(r.localZ || 0);
        tyaw = Number(r.localYaw || 0);
      } else {
        const fb = fallbackSpotFor(rec, r, i, floorIdx);
        tx = fb.x; ty = fb.y; tz = fb.z; tyaw = fb.yaw;
      }

      if (!actor.initialized) {
        actor.x = tx; actor.y = ty; actor.z = tz; actor.yaw = tyaw;
        actor.initialized = true;
      } else {
        actor.x += (tx - actor.x) * alpha;
        actor.y += (ty - actor.y) * alpha;
        actor.z += (tz - actor.z) * alpha;
        actor.yaw = lerpAngle(actor.yaw, tyaw, alpha);
      }

      // Floor slice visibility: isolate selected floor's residents cleanly when sliced
      const visible = (rec.focusFloor === null || rec.focusFloor === undefined)
        ? true
        : (floorIdx === rec.focusFloor || (r.onStairs && (floorIdx === rec.focusFloor || Number(r.targetFloor || floorIdx) === rec.focusFloor)));
      actor.visual.root.visible = visible;
      if (!visible) continue;

      const moveSpd = Math.max(Number(r.speed || 0), r.onStairs ? 0.95 : 0);
      const yLift = (!r.onStairs && moveSpd < 0.15 && r.activity === 'sleeping') ? 0.44 : 0.12;
      actor.visual.root.position.set(actor.x, actor.y + yLift, actor.z);
      actor.visual.root.rotation.set(0, actor.yaw, 0);

      if (actor.anim && actor.anim.isRigged()) {
        actor.visual.bodyPivot.rotation.set(0, 0, 0);
        actor.visual.bodyPivot.position.set(0, 0, 0);
        actor.anim.update({
          speed: moveSpd,
          paused: moveSpd < 0.12,
          activity: moveSpd < 0.12 ? r.activity : '',
          onStairs: Boolean(r.onStairs)
        }, dt, timeSec);
      } else {
        applyFallbackPose(actor, r, timeSec);
      }

      const hideLbl = Boolean(rootGroup.userData && rootGroup.userData.hideLabels);
      if (actor.visual.labelObj) {
        if (actor.visual.labelObj.sprite) actor.visual.labelObj.sprite.visible = !hideLbl;
        if (!hideLbl) {
          const shortName = String(r.name || 'Resident').split(' ')[0];
          const floorTag = rec.storeys > 1 ? (' [F' + (floorIdx + 1) + ']') : '';
          const accent = r.onStairs ? '#facc15' : (ACTIVITY_ACCENT[r.activity] || '#93c5fd');
          actor.visual.labelObj.draw(shortName + floorTag, r.label || r.activity, accent);
        }
      }
    }

    for (const [pid, actor] of rec.actors) {
      if (!aliveIds.has(pid)) {
        rec.actorsGroup.remove(actor.visual.root);
        if (actor.anim) actor.anim.dispose();
        if (actor.visual.labelObj) actor.visual.labelObj.dispose();
        rec.actors.delete(pid);
      }
    }
  }

  function clearAll() {
    for (const rec of activeInteriors.values()) disposeInterior(rec);
    activeInteriors.clear();
    if (activeHiddenIds.size > 0) {
      activeHiddenIds = new Set();
      if (buildingLod.setHiddenBuildings) buildingLod.setHiddenBuildings(activeHiddenIds);
    }
  }

  function disposeInterior(rec) {
    for (const actor of rec.actors.values()) {
      if (actor.anim) actor.anim.dispose();
      if (actor.visual.labelObj) actor.visual.labelObj.dispose();
    }
    rec.actors.clear();
    clearGroup(rec.shellGroup);
    rootGroup.remove(rec.group);
  }

  return {
    rootGroup, sync, clearAll, setFloorSlice, getFloorSlice,
    getActiveCount: () => activeInteriors.size
  };
}

function fallbackSpotFor(rec, r, idx, floorIdx) {
  const list = rec.roomsByFloor[Math.min(floorIdx, Math.max(0, rec.roomsByFloor.length - 1))] || [];
  if (!list.length) return { x: 0, y: floorIdx * rec.storeyHeight, z: 0, yaw: 0 };
  const rm = list[Math.abs(r.personId || idx) % list.length];
  const ang = ((idx * 2.1) + ((r.personId || 0) % 7)) % (Math.PI * 2);
  const rad = Math.min(rm.w, rm.d) * 0.2;
  return { x: rm.x + Math.cos(ang) * rad, y: rm.floorY, z: rm.z + Math.sin(ang) * rad, yaw: ang + Math.PI };
}

function applyFallbackPose(actor, r, timeSec) {
  const pivot = actor.visual.bodyPivot;
  const p = timeSec * 3.8 + (r.phase || 0);
  if (r.activity === 'sleeping' && !r.onStairs) {
    pivot.rotation.set(-Math.PI * 0.5, 0, 0);
    pivot.position.set(0, 0.14, 0.85);
  } else if (r.activity === 'exercising' && !r.onStairs) {
    const sq = Math.abs(Math.sin(p));
    pivot.rotation.set(0.16 * sq, 0, Math.sin(p) * 0.1);
    pivot.position.set(0, sq * 0.18, 0);
  } else {
    pivot.rotation.set(0, 0, Math.sin(p * 0.4) * 0.03);
    pivot.position.set(0, 0, 0);
  }
}

function clearGroup(g) {
  while (g.children.length) {
    const ch = g.children[0];
    g.remove(ch);
    ch.traverse(n => {
      if (n.geometry) n.geometry.dispose();
      if (n.material) (Array.isArray(n.material) ? n.material : [n.material]).forEach(m => m && m.dispose && m.dispose());
    });
  }
}

function setsEqual(a, b) {
  if (a.size !== b.size) return false;
  for (const v of a) if (!b.has(v)) return false;
  return true;
}
