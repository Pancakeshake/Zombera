/* unity-weapons-3d.js - Builds recognizable 3D weapon models from Unity's WeaponCatalog
   archetypes (rifles, pistols, shotguns, axes, katanas, bats, knives, bows), mounts them
   directly onto the UMA RightHand bone, and fires 3D muzzle flash effects at the barrel tip. */

function addPart(THREE, grp, geo, hex, x, y, z, rx, ry, rz, rough, metal) {
  const mat = new THREE.MeshStandardMaterial({
    color: hex,
    roughness: rough ?? 0.55,
    metalness: metal ?? 0.35
  });
  const m = new THREE.Mesh(geo, mat);
  m.position.set(x, y, z);
  if (rx) m.rotation.x = rx;
  if (ry) m.rotation.y = ry;
  if (rz) m.rotation.z = rz;
  m.castShadow = true;
  m.receiveShadow = true;
  grp.add(m);
  return m;
}

export function classifyWeaponModel(weaponId, weaponName, isMelee) {
  const s = (String(weaponId || '') + ' ' + String(weaponName || '')).toLowerCase();
  if (!s.trim() || s.includes('unarmed') || s.includes('fist')) return 'none';
  if (s.includes('shotgun') || s.includes('remington') || s.includes('mossberg') || s.includes('spas')) return 'shotgun';
  if (s.includes('sniper') || s.includes('m24') || s.includes('svd') || s.includes('bolt')) return 'sniper';
  if (s.includes('pistol') || s.includes('glock') || s.includes('beretta') || s.includes('1911') || s.includes('revolver') || s.includes('9mm')) return 'pistol';
  if (s.includes('uzi') || s.includes('mp5') || s.includes('smg')) return 'smg';
  if (s.includes('katana') || s.includes('sword') || s.includes('machete')) return 'katana';
  if (s.includes('axe') || s.includes('hatchet') || s.includes('pickaxe')) return 'axe';
  if (s.includes('bat') || s.includes('club') || s.includes('hammer') || s.includes('sledge')) return 'bat';
  if (s.includes('knife') || s.includes('dagger') || s.includes('shiv')) return 'knife';
  if (s.includes('crowbar') || s.includes('pipe')) return 'crowbar';
  if (s.includes('bow')) return 'bow';
  return isMelee ? 'bat' : 'rifle';
}

export function buildWeaponMesh3D(THREE, kind) {
  const g = new THREE.Group();
  g.name = 'unity-weapon-' + kind;
  let muzzleLocal = new THREE.Vector3(0, 0.04, 0.55);

  if (kind === 'pistol') {
    addPart(THREE, g, new THREE.BoxGeometry(0.036, 0.11, 0.052), 0x1e2229, 0, -0.04, 0.0, 0.22, 0, 0, 0.72, 0.15);
    addPart(THREE, g, new THREE.BoxGeometry(0.038, 0.048, 0.22), 0x2f3640, 0, 0.028, 0.08, 0, 0, 0, 0.38, 0.72);
    muzzleLocal.set(0, 0.03, 0.22);
  } else if (kind === 'smg') {
    addPart(THREE, g, new THREE.BoxGeometry(0.042, 0.12, 0.055), 0x1d2128, 0, -0.04, 0.0, 0.18, 0, 0, 0.7, 0.2);
    addPart(THREE, g, new THREE.BoxGeometry(0.052, 0.072, 0.38), 0x262d36, 0, 0.035, 0.12, 0, 0, 0, 0.42, 0.65);
    addPart(THREE, g, new THREE.BoxGeometry(0.03, 0.16, 0.04), 0x1b2026, 0, -0.05, 0.16, 0.12, 0, 0, 0.5, 0.6);
    addPart(THREE, g, new THREE.CylinderGeometry(0.014, 0.014, 0.16, 6), 0x3b434e, 0, 0.035, 0.36, Math.PI * 0.5, 0, 0, 0.35, 0.8);
    muzzleLocal.set(0, 0.035, 0.45);
  } else if (kind === 'shotgun') {
    addPart(THREE, g, new THREE.BoxGeometry(0.048, 0.085, 0.28), 0x6b472b, 0, -0.01, -0.18, 0.12, 0, 0, 0.75, 0.08);
    addPart(THREE, g, new THREE.BoxGeometry(0.05, 0.072, 0.26), 0x293038, 0, 0.035, 0.06, 0, 0, 0, 0.4, 0.72);
    addPart(THREE, g, new THREE.CylinderGeometry(0.018, 0.018, 0.56, 7), 0x37404a, 0, 0.052, 0.42, Math.PI * 0.5, 0, 0, 0.35, 0.8);
    addPart(THREE, g, new THREE.BoxGeometry(0.048, 0.048, 0.22), 0x634127, 0, 0.018, 0.34, 0, 0, 0, 0.72, 0.1);
    muzzleLocal.set(0, 0.052, 0.72);
  } else if (kind === 'rifle' || kind === 'sniper') {
    const isSnip = kind === 'sniper';
    const barrelLen = isSnip ? 0.64 : 0.46;
    addPart(THREE, g, new THREE.BoxGeometry(0.044, 0.095, 0.26), isSnip ? 0x4b5642 : 0x5c3e26, 0, -0.005, -0.18, 0.06, 0, 0, 0.72, 0.12);
    addPart(THREE, g, new THREE.BoxGeometry(0.048, 0.074, 0.34), 0x262c34, 0, 0.036, 0.09, 0, 0, 0, 0.42, 0.72);
    addPart(THREE, g, new THREE.BoxGeometry(0.032, 0.14, 0.06), 0x1d2228, 0, -0.055, 0.14, 0.16, 0, 0, 0.48, 0.65);
    addPart(THREE, g, new THREE.CylinderGeometry(0.014, 0.015, barrelLen, 7), 0x323a44, 0, 0.045, 0.26 + barrelLen * 0.5, Math.PI * 0.5, 0, 0, 0.32, 0.82);
    if (isSnip) {
      addPart(THREE, g, new THREE.CylinderGeometry(0.022, 0.022, 0.24, 7), 0x181c22, 0, 0.10, 0.10, Math.PI * 0.5, 0, 0, 0.3, 0.75);
    }
    muzzleLocal.set(0, 0.045, 0.28 + barrelLen);
  } else if (kind === 'axe') {
    addPart(THREE, g, new THREE.CylinderGeometry(0.018, 0.021, 0.82, 6), 0x7c5432, 0, 0.26, 0.06, 0.15, 0, 0, 0.78, 0.05);
    addPart(THREE, g, new THREE.BoxGeometry(0.03, 0.16, 0.22), 0x992626, 0, 0.60, 0.15, 0.15, 0, 0, 0.38, 0.72);
    addPart(THREE, g, new THREE.BoxGeometry(0.016, 0.18, 0.06), 0xcbd5e1, 0, 0.61, 0.26, 0.15, 0, 0, 0.22, 0.9);
    muzzleLocal.set(0, 0.62, 0.26);
  } else if (kind === 'katana') {
    addPart(THREE, g, new THREE.CylinderGeometry(0.016, 0.016, 0.24, 6), 0x1e2028, 0, 0.04, 0.0, 0.18, 0, 0, 0.75, 0.1);
    addPart(THREE, g, new THREE.BoxGeometry(0.07, 0.016, 0.07), 0xc7a24b, 0, 0.16, 0.02, 0.18, 0, 0, 0.35, 0.85);
    addPart(THREE, g, new THREE.BoxGeometry(0.014, 0.86, 0.036), 0xd8e2ec, 0, 0.58, 0.09, 0.18, 0, 0, 0.18, 0.92);
    muzzleLocal.set(0, 0.95, 0.15);
  } else if (kind === 'knife') {
    addPart(THREE, g, new THREE.CylinderGeometry(0.014, 0.015, 0.13, 6), 0x262930, 0, 0.0, 0.0, 0.2, 0, 0, 0.75, 0.15);
    addPart(THREE, g, new THREE.BoxGeometry(0.012, 0.24, 0.034), 0xcfd8e3, 0, 0.18, 0.03, 0.2, 0, 0, 0.22, 0.9);
    muzzleLocal.set(0, 0.28, 0.04);
  } else if (kind === 'crowbar') {
    addPart(THREE, g, new THREE.CylinderGeometry(0.014, 0.014, 0.72, 6), 0x7c2d12, 0, 0.28, 0.04, 0.15, 0, 0, 0.45, 0.75);
    addPart(THREE, g, new THREE.BoxGeometry(0.024, 0.04, 0.14), 0x9a3412, 0, 0.62, 0.10, 0.3, 0, 0, 0.42, 0.78);
    muzzleLocal.set(0, 0.64, 0.14);
  } else if (kind === 'bat') {
    addPart(THREE, g, new THREE.CylinderGeometry(0.036, 0.016, 0.84, 7), 0xa47a4c, 0, 0.34, 0.05, 0.16, 0, 0, 0.72, 0.06);
    muzzleLocal.set(0, 0.72, 0.1);
  } else if (kind === 'bow') {
    addPart(THREE, g, new THREE.TorusGeometry(0.45, 0.018, 6, 12, Math.PI), 0x6b472b, 0, 0.22, 0.08, 0, Math.PI * 0.5, 0, 0.7, 0.1);
    muzzleLocal.set(0, 0.22, 0.35);
  }

  // Align grip nicely with UMA RightHand local axes
  g.rotation.set(-0.25, 0.12, 0.0);
  g.userData.muzzleLocal = muzzleLocal;
  return g;
}

export function createWeaponAttachmentManager(THREE, scene) {
  const attached = new WeakMap(); // actorRoot -> { bone, kind, mesh }
  const flashes = [];

  const flashGeo = new THREE.OctahedronGeometry(0.18, 0);
  const flashMat = new THREE.MeshBasicMaterial({ color: 0xffe484, transparent: true, opacity: 0.95 });

  function disposeGroup(g) {
    g.traverse(n => {
      if (!n.isMesh) return;
      if (n.geometry) n.geometry.dispose();
      if (n.material) n.material.dispose();
    });
  }

  function syncActorWeapon(actorVis, weaponId, weaponName, isMelee) {
    if (!actorVis || !actorVis.root || !actorVis.anim || !actorVis.anim.getRightHandBone) return;
    const bone = actorVis.anim.getRightHandBone();
    if (!bone) return;
    const wantKind = classifyWeaponModel(weaponId, weaponName, isMelee);
    const prev = attached.get(actorVis.root);
    if (prev && prev.bone === bone && prev.kind === wantKind) return;
    if (prev && prev.mesh && prev.mesh.parent) {
      prev.mesh.parent.remove(prev.mesh);
      disposeGroup(prev.mesh);
    }
    if (wantKind === 'none') {
      attached.delete(actorVis.root);
      return;
    }
    const mesh = buildWeaponMesh3D(THREE, wantKind);
    actorVis.root.updateWorldMatrix(true, true);
    const ws = new THREE.Vector3(1, 1, 1);
    bone.getWorldScale(ws);
    const inv = v => Math.min(180, Math.max(0.2, 1 / Math.max(0.004, Math.abs(v))));
    mesh.scale.set(inv(ws.x), inv(ws.y), inv(ws.z));
    bone.add(mesh);
    attached.set(actorVis.root, { bone, kind: wantKind, mesh });
  }

  function getMuzzleWorldPos(actorVis, fallbackVec) {
    const rec = actorVis && actorVis.root ? attached.get(actorVis.root) : null;
    if (rec && rec.mesh) {
      rec.mesh.updateWorldMatrix(true, false);
      const local = rec.mesh.userData.muzzleLocal || new THREE.Vector3(0, 0, 0.5);
      return local.clone().applyMatrix4(rec.mesh.matrixWorld);
    }
    return fallbackVec ? fallbackVec.clone() : new THREE.Vector3();
  }

  function spawnMuzzleFlash(pos) {
    if (!pos) return;
    const star = new THREE.Mesh(flashGeo, flashMat.clone());
    star.position.copy(pos);
    star.scale.set(1.1, 1.1, 1.8);
    const light = new THREE.PointLight(0xffcb66, 6.5, 11);
    light.position.copy(pos);
    scene.add(star, light);
    flashes.push({ star, light, age: 0, life: 0.085 });
  }

  function tick(dt) {
    for (let i = flashes.length - 1; i >= 0; i--) {
      const f = flashes[i];
      f.age += dt;
      const t = Math.max(0, 1 - f.age / f.life);
      f.star.material.opacity = t;
      f.star.scale.setScalar(0.7 + t * 1.1);
      f.light.intensity = t * 6.5;
      if (f.age >= f.life) {
        scene.remove(f.star, f.light);
        f.star.material.dispose();
        flashes.splice(i, 1);
      }
    }
  }

  return { syncActorWeapon, getMuzzleWorldPos, spawnMuzzleFlash, tick };
}
