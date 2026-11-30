/* playtest-fx.js - Three.js 3D visualizers for live Playtest systems:
   gunfire tracers, blood/spark bursts, 3D melee arcs, persistent corpses,
   BuildCatalog 3D structures, power grid props, farm plots, and FireRules flames. */

import * as THREE from 'three';
import { buildStructureMesh, createBaseWorldPropsLayer } from './unity-base-3d.js';

const MAX_CORPSES = 18;
const BLOOD_COLORS = [0xb91c1c, 0xdc2626, 0x991b1b, 0xef4444, 0xb91c1c, 0x991b1b, 0xffb703, 0xff9f1c];
const MELEE_SPARK_COLORS = [0xe0f2fe, 0x38bdf8, 0xfbbf24, 0xffffff, 0x7dd3fc, 0xf59e0b];

function disposeGroup(g) {
  g.traverse(n => {
    if (!n.isMesh) return;
    if (n.geometry) n.geometry.dispose();
    const mats = Array.isArray(n.material) ? n.material : (n.material ? [n.material] : []);
    for (const m of mats) m.dispose();
  });
}

function buildCorpseAssets() {
  return {
    poolGeo: new THREE.CircleGeometry(0.64, 12),
    torsoGeo: new THREE.BoxGeometry(0.42, 0.16, 0.58),
    headGeo: new THREE.SphereGeometry(0.145, 8, 8),
    armGeo: new THREE.BoxGeometry(0.12, 0.11, 0.54),
    legGeo: new THREE.BoxGeometry(0.14, 0.13, 0.66),
    poolMat: new THREE.MeshBasicMaterial({ color: 0x5c0f14, transparent: true, opacity: 0.72, depthWrite: false }),
    clothMat: new THREE.MeshStandardMaterial({ color: 0x3a423a, roughness: 0.9, metalness: 0.04 }),
    skinMat: new THREE.MeshStandardMaterial({ color: 0x616b58, roughness: 0.86, metalness: 0.04 }),
    pantsMat: new THREE.MeshStandardMaterial({ color: 0x2b313a, roughness: 0.9, metalness: 0.04 })
  };
}

export function createPlaytestFxLayer(scene) {
  const root = new THREE.Group();
  root.name = 'playtest-fx-root';
  scene.add(root);

  const piecesGroup = new THREE.Group(), firesGroup = new THREE.Group();
  const tracersGroup = new THREE.Group(), particlesGroup = new THREE.Group(), corpsesGroup = new THREE.Group();
  root.add(piecesGroup, firesGroup, tracersGroup, particlesGroup, corpsesGroup);

  const baseProps = createBaseWorldPropsLayer(THREE, root);
  const pieceMeshes = new Map(), fireMeshes = new Map(), seenFxIds = new Set();
  const activeTracers = [], activeParticles = [], activeArcs = [], corpses = [];

  const flameMat = new THREE.MeshBasicMaterial({ color: 0xff6b1a, transparent: true, opacity: 0.85 });
  const coreMat = new THREE.MeshBasicMaterial({ color: 0xffdf59, transparent: true, opacity: 0.92 });
  const flameGeo = new THREE.ConeGeometry(0.65, 1.85, 8);
  const coreGeo = new THREE.ConeGeometry(0.32, 1.15, 6);
  const particleGeo = new THREE.BoxGeometry(0.085, 0.085, 0.085);
  const meleeArcGeo = new THREE.RingGeometry(0.55, 1.48, 16, 1, -Math.PI * 0.92, Math.PI * 0.84);
  const corpseAssets = buildCorpseAssets();
  let elapsed = 0;

  function spawnParticleBurst(x, y, z, count, colors, life) {
    for (let i = 0; i < count; i++) {
      const ang = (i / count) * Math.PI * 2 + (Math.random() - 0.5) * 0.45;
      const spd = 1.6 + Math.random() * 2.8;
      const mat = new THREE.MeshBasicMaterial({ color: colors[i % colors.length], transparent: true, opacity: 0.95 });
      const mesh = new THREE.Mesh(particleGeo, mat);
      mesh.position.set(x, y, z);
      particlesGroup.add(mesh);
      activeParticles.push({ mesh, mat, vx: Math.cos(ang) * spd, vy: 1.5 + Math.random() * 2.8, vz: Math.sin(ang) * spd, age: 0, life });
    }
  }

  function spawnMeleeArc(x1, y1, z1, x2, z2) {
    const yaw = Math.atan2((x2 - x1) || 0, (z2 - z1) || 0.001);
    const pivot = new THREE.Group();
    pivot.position.set(x1, y1, z1);
    pivot.rotation.y = yaw - 0.36;
    const mat = new THREE.MeshBasicMaterial({
      color: 0xbbe9ff, side: THREE.DoubleSide, transparent: true, opacity: 0.88,
      depthWrite: false, blending: THREE.AdditiveBlending
    });
    const arc = new THREE.Mesh(meleeArcGeo, mat);
    arc.rotation.x = -Math.PI * 0.5;
    arc.rotation.z = 0.16;
    pivot.add(arc);
    tracersGroup.add(pivot);
    activeArcs.push({ pivot, mat, startYaw: yaw - 0.36, endYaw: yaw + 0.38, age: 0, life: 0.34 });
  }

  function addTracerLine(x1, y1, z1, x2, y2, z2, colorHex, life, markerRadius) {
    const geo = new THREE.BufferGeometry().setFromPoints([new THREE.Vector3(x1, y1, z1), new THREE.Vector3(x2, y2, z2)]);
    const line = new THREE.Line(geo, new THREE.LineBasicMaterial({ color: colorHex, transparent: true, opacity: 0.95 }));
    tracersGroup.add(line);
    let marker = null;
    if (markerRadius > 0) {
      marker = new THREE.Mesh(
        new THREE.SphereGeometry(markerRadius, 8, 8),
        new THREE.MeshBasicMaterial({ color: colorHex, transparent: true, opacity: 0.9 })
      );
      marker.position.set(x2, y2, z2);
      tracersGroup.add(marker);
    }
    activeTracers.push({ line, marker, age: 0, life });
  }

  function syncPlacedPieces(list) {
    const keep = new Set();
    for (const p of (list || [])) {
      keep.add(p.id);
      if (pieceMeshes.has(p.id)) continue;
      const g = buildStructureMesh(THREE, p);
      g.position.set(p.x, p.y, p.z);
      g.rotation.y = ((Number(p.yawDeg) || 0) * Math.PI) / 180;
      g.userData.pieceId = p.id;
      piecesGroup.add(g);
      pieceMeshes.set(p.id, g);
    }
    for (const [id, mesh] of pieceMeshes) {
      if (keep.has(id)) continue;
      piecesGroup.remove(mesh); disposeGroup(mesh); pieceMeshes.delete(id);
    }
  }

  function syncFires(list) {
    const keep = new Set();
    for (const f of (list || [])) {
      if (!f.lit) continue;
      keep.add(f.id);
      let entry = fireMeshes.get(f.id);
      if (!entry) {
        const g = new THREE.Group();
        const outer = new THREE.Mesh(flameGeo, flameMat); outer.position.y = 0.92;
        const inner = new THREE.Mesh(coreGeo, coreMat); inner.position.y = 0.58;
        const glow = new THREE.PointLight(0xff7722, 2.2, 14); glow.position.y = 1.4;
        g.add(outer, inner, glow); g.position.set(f.x, f.y, f.z);
        firesGroup.add(g);
        entry = { group: g, outer, inner, glow, seed: f.id * 1.73 };
        fireMeshes.set(f.id, entry);
      }
      entry.baseScale = 0.6 + Math.min(1.0, (f.heat || 50) / 100) * 0.7;
    }
    for (const [id, entry] of fireMeshes) {
      if (keep.has(id)) continue;
      firesGroup.remove(entry.group); fireMeshes.delete(id);
    }
  }

  function spawnFxEvents(list) {
    for (const ev of (list || [])) {
      if (!ev || !ev.id || seenFxIds.has(ev.id)) continue;
      seenFxIds.add(ev.id);
      if (seenFxIds.size > 160) seenFxIds.delete(seenFxIds.values().next().value);
      if (ev.kind === 'melee') {
        spawnMeleeArc(ev.x1, ev.y1, ev.z1, ev.x2, ev.z2);
        spawnParticleBurst(ev.x2, ev.y2, ev.z2, 6, MELEE_SPARK_COLORS, 0.36);
        addTracerLine(ev.x1, ev.y1, ev.z1, ev.x2, ev.y2, ev.z2, 0x38bdf8, 0.28, 0.24);
      } else if (ev.kind === 'parry') {
        spawnMeleeArc(ev.x1, ev.y1, ev.z1, ev.x2, ev.z2);
        spawnParticleBurst(ev.x1, ev.y1 + 0.1, ev.z1, 10, [0xfbbf24, 0xfef08a, 0xffffff, 0xf59e0b], 0.48);
        addTracerLine(ev.x1, ev.y1, ev.z1, ev.x2, ev.y2, ev.z2, 0xfbbf24, 0.42, 0.28);
      } else if (ev.kind === 'block') {
        spawnMeleeArc(ev.x1, ev.y1, ev.z1, ev.x2, ev.z2);
        spawnParticleBurst(ev.x1, ev.y1, ev.z1, 5, [0x38bdf8, 0xbae6fd, 0xffffff], 0.32);
      } else if (ev.kind === 'dodge') {
        addTracerLine(ev.x1, ev.y1, ev.z1, ev.x2, ev.y2, ev.z2, 0x7dd3fc, 0.38, 0.14);
        spawnParticleBurst(ev.x1, ev.y1, ev.z1, 6, [0xe0f2fe, 0x94a3b8], 0.34);
      } else if (ev.kind === 'tracer_hit') {
        addTracerLine(ev.x1, ev.y1, ev.z1, ev.x2, ev.y2, ev.z2, 0xff4d4d, 0.48, 0.2);
        spawnParticleBurst(ev.x2, ev.y2, ev.z2, 8, BLOOD_COLORS, 0.45);
      } else {
        addTracerLine(ev.x1, ev.y1, ev.z1, ev.x2, ev.y2, ev.z2, 0xffd166, 0.42, 0);
      }
    }
  }

  function spawnLocalTracer(x1, y1, z1, x2, y2, z2, colorHex) {
    addTracerLine(x1, y1, z1, x2, y2, z2, colorHex === undefined ? 0xffd166 : colorHex, 0.26, 0.14);
  }

  function spawnCorpse(x, y, z, yaw) {
    const a = corpseAssets, g = new THREE.Group();
    g.position.set(x, y, z); g.rotation.y = Number(yaw) || 0;
    const pool = new THREE.Mesh(a.poolGeo, a.poolMat);
    pool.rotation.x = -Math.PI * 0.5; pool.position.set(0, 0.03, 0.08);
    g.add(pool);
    const parts = [
      [a.torsoGeo, a.clothMat, 0, 0.1, 0, 0], [a.headGeo, a.skinMat, 0.03, 0.13, 0.42, 0],
      [a.armGeo, a.clothMat, -0.32, 0.09, 0.1, 0.45], [a.armGeo, a.clothMat, 0.31, 0.09, 0.04, -0.52],
      [a.legGeo, a.pantsMat, -0.15, 0.09, -0.56, 0.14], [a.legGeo, a.pantsMat, 0.17, 0.09, -0.58, -0.18]
    ];
    for (const [geo, mat, px, py, pz, ry] of parts) {
      const m = new THREE.Mesh(geo, mat);
      m.position.set(px, py, pz); m.rotation.y = ry; m.castShadow = true; m.receiveShadow = true; g.add(m);
    }
    corpsesGroup.add(g); corpses.push(g);
    if (corpses.length > MAX_CORPSES) corpsesGroup.remove(corpses.shift());
  }

  function ingestOverlay(overlay) {
    if (!overlay) return;
    syncPlacedPieces(overlay.placedPieces);
    syncFires(overlay.fires);
    spawnFxEvents(overlay.recentFx);
  }

  function tickTracers(dt) {
    for (let i = activeTracers.length - 1; i >= 0; i--) {
      const tr = activeTracers[i];
      tr.age += dt;
      const t = Math.max(0, 1 - tr.age / tr.life);
      tr.line.material.opacity = t;
      if (tr.marker) { tr.marker.material.opacity = t; const s = 1 + (1 - t) * 1.4; tr.marker.scale.set(s, s, s); }
      if (tr.age < tr.life) continue;
      tracersGroup.remove(tr.line); tr.line.geometry.dispose(); tr.line.material.dispose();
      if (tr.marker) { tracersGroup.remove(tr.marker); tr.marker.geometry.dispose(); tr.marker.material.dispose(); }
      activeTracers.splice(i, 1);
    }
  }

  function tickParticlesAndArcs(dt) {
    for (let i = activeParticles.length - 1; i >= 0; i--) {
      const p = activeParticles[i];
      p.age += dt; p.vy -= 13.5 * dt;
      p.mesh.position.x += p.vx * dt; p.mesh.position.y += p.vy * dt; p.mesh.position.z += p.vz * dt;
      const t = Math.max(0, 1 - p.age / p.life);
      p.mat.opacity = t; p.mesh.scale.setScalar(0.45 + 0.55 * t);
      if (p.age < p.life) continue;
      particlesGroup.remove(p.mesh); p.mat.dispose(); activeParticles.splice(i, 1);
    }
    for (let i = activeArcs.length - 1; i >= 0; i--) {
      const a = activeArcs[i];
      a.age += dt;
      const u = Math.min(1, a.age / a.life);
      a.pivot.rotation.y = a.startYaw + (a.endYaw - a.startYaw) * u;
      a.pivot.scale.setScalar(0.82 + u * 0.36); a.mat.opacity = (1 - u) * 0.9;
      if (a.age < a.life) continue;
      tracersGroup.remove(a.pivot); a.mat.dispose(); activeArcs.splice(i, 1);
    }
  }

  function tick(dt) {
    elapsed += dt;
    for (const entry of fireMeshes.values()) {
      const flick = 0.86 + Math.sin(elapsed * 14 + entry.seed) * 0.16;
      const sc = (entry.baseScale || 1) * flick;
      entry.outer.scale.set(sc, sc * (0.95 + Math.cos(elapsed * 19 + entry.seed) * 0.15), sc);
      entry.inner.scale.set(sc * 0.85, sc * 0.95, sc * 0.85);
      entry.glow.intensity = 1.6 + flick * 1.1;
    }
    tickTracers(dt);
    tickParticlesAndArcs(dt);
  }

  return {
    ingestOverlay,
    syncBaseProps: (overlay, anchorPos, terrainYAt, day01) => baseProps.sync(overlay, anchorPos, terrainYAt, day01),
    getBaseInteractables: () => baseProps.getInteractables(),
    spawnLocalTracer,
    spawnCorpse,
    tick,
    group: root
  };
}
