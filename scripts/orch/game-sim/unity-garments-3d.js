/* unity-garments-3d.js - Real Zombera custom-fitted UMA 3D garment wardrobe system.
   Loads the 38 Male & 38 Female fitted, skinned, textured garment meshes exported from
   artifacts/finished-fits/finished-fits.blend and binds them directly onto live animated
   UMA character skeletons (Player, Squadmates, Civilians, and Zombies) with zero extra
   animation mixers and live Inventory equipment syncing. */

import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';

const CIVILIAN_CHEST = [
  'Brown_Leather_Jacket', 'Denim_Jacket', 'Plaid_Jacket', 'Hi_Vis_Jacket',
  'High_Collared_Jacket', 'Button_Up_Shirt', 'Long_shirt', 'White_Shirt',
  'Singlet_Shirt', 'Fur_Rimmed_Jacket', 'Police_Shirt'
];
const CIVILIAN_LEGS = [
  'Camo_Pants', 'Suit_Pants', 'Leather_Pants', 'Hi_Vis_Pants',
  'Police_Pants', 'Denim_Shorts', 'Gym_Shorts'
];
const CIVILIAN_FEET = [
  'Black_Canvas_Shoes', 'Black_Dress_Shoes', 'Brown_Cowboy_Boots',
  'Camo_boots', 'Red_Joggers'
];
const OPTIONAL_HATS = ['Camo_Hat', 'Police_Hat', 'Fire_Man_Helmet', 'Swat_Helmet'];
const OPTIONAL_GLOVES = ['Black_Tactical_Gloves', 'Brown_Leather_Gloves', 'Swat_Gloves'];

const SQUAD_PRESETS = [
  { Chest: 'Brown_Leather_Jacket', Legs: 'Camo_Pants', Feet: 'Camo_boots', Cape: 'Backpack', Hands: 'Black_Tactical_Gloves' },
  { Chest: 'Denim_Jacket', Legs: 'Camo_Pants', Feet: 'Black_Canvas_Shoes', Cape: 'Backpack' },
  { Chest: 'Plaid_Jacket', Legs: 'Leather_Pants', Feet: 'Brown_Cowboy_Boots', Helmet: 'Camo_Hat' },
  { Chest: 'High_Collared_Jacket', Legs: 'Suit_Pants', Feet: 'Swat_Boots', Hands: 'Brown_Leather_Gloves' },
  { Chest: 'Hi_Vis_Jacket', Legs: 'Hi_Vis_Pants', Feet: 'Red_Joggers', Cape: 'Backpack' },
  { Chest: 'Police_Shirt', Legs: 'Police_Pants', Feet: 'Black_Dress_Shoes', Helmet: 'Police_Hat' }
];

function hashSeed(n) {
  let h = (Number(n) | 0) ^ 0x9e3779b9;
  h = Math.imul(h ^ (h >>> 16), 0x85ebca6b);
  h = Math.imul(h ^ (h >>> 13), 0xc2b2ae35);
  return (h ^ (h >>> 16)) >>> 0;
}

function normalizeId(s) {
  return String(s || '').toLowerCase().replace(/[^a-z0-9]/g, '');
}

export function createUmaGarmentBank(THREE) {
  const loader = new GLTFLoader();
  const packs = { male: null, female: null };
  const loading = { male: false, female: false };
  const waiters = [];
  const zombieMatCache = new WeakMap();
  let attachedActors = 0;

  function parsePack(gltf) {
    const byId = new Map();
    const byNorm = new Map();
    const bySlot = new Map();
    gltf.scene.updateMatrixWorld(true);
    gltf.scene.traverse(n => {
      if (!n.isSkinnedMesh) return;
      const nm = String(n.name || '');
      const m = /^G_([^_]+)_(.+)$/.exec(nm);
      if (!m) return;
      const slot = m[1];
      const id = m[2];
      const entry = { id, slot, mesh: n };
      byId.set(id, entry);
      byNorm.set(normalizeId(id), entry);
      if (!bySlot.has(slot)) bySlot.set(slot, []);
      bySlot.get(slot).push(entry);
    });
    return { byId, byNorm, bySlot, count: byId.size };
  }

  function flushWaiters(sex) {
    const pack = packs[sex];
    if (!pack) return;
    for (let i = waiters.length - 1; i >= 0; i--) {
      if (waiters[i].sex !== sex) continue;
      const fn = waiters[i].fn;
      waiters.splice(i, 1);
      try { fn(pack); } catch { }
    }
  }

  function ensurePack(sex, onReady) {
    const key = sex === 'female' ? 'female' : 'male';
    if (packs[key]) { if (onReady) onReady(packs[key]); return; }
    if (onReady) waiters.push({ sex: key, fn: onReady });
    if (loading[key]) return;
    loading[key] = true;
    const url = `/api/game-sim/assets/uma_garments_${key}.glb?v=1`;
    loader.load(url, gltf => {
      packs[key] = parsePack(gltf);
      flushWaiters(key);
    }, undefined, () => {
      loading[key] = false;
    });
  }

  function getZombieMaterial(srcMat) {
    if (!srcMat) return srcMat;
    if (zombieMatCache.has(srcMat)) return zombieMatCache.get(srcMat);
    const cloned = srcMat.clone();
    if (cloned.color) cloned.color.multiplyScalar(0.58).lerp(new THREE.Color(0x5a6854), 0.25);
    if (typeof cloned.roughness === 'number') cloned.roughness = 0.92;
    zombieMatCache.set(srcMat, cloned);
    return cloned;
  }

  function pickOutfitForActor(controllerName, seed, presetIndex) {
    if (controllerName === 'Player_Default') {
      const idx = Math.abs(presetIndex ?? seed) % SQUAD_PRESETS.length;
      return { ...SQUAD_PRESETS[idx] };
    }
    const h = hashSeed(seed);
    const chest = CIVILIAN_CHEST[h % CIVILIAN_CHEST.length];
    const legs = CIVILIAN_LEGS[(h >>> 4) % CIVILIAN_LEGS.length];
    const feet = CIVILIAN_FEET[(h >>> 8) % CIVILIAN_FEET.length];
    const out = { Chest: chest, Legs: legs, Feet: feet };
    if (controllerName === 'Civilian_Locomotion') {
      if (((h >>> 12) % 4) === 0) out.Cape = 'Backpack';
      if (((h >>> 15) % 5) === 0) out.Helmet = OPTIONAL_HATS[(h >>> 18) % OPTIONAL_HATS.length];
    } else if (controllerName === 'Zombie_Default') {
      if (((h >>> 13) % 6) === 0) out.Helmet = OPTIONAL_HATS[(h >>> 17) % OPTIONAL_HATS.length];
      if (((h >>> 19) % 5) === 0) out.Hands = OPTIONAL_GLOVES[(h >>> 22) % OPTIONAL_GLOVES.length];
    }
    return out;
  }

  function resolveEntry(pack, nameOrItemId) {
    if (!pack || !nameOrItemId) return null;
    if (pack.byId.has(nameOrItemId)) return pack.byId.get(nameOrItemId);
    let cleaned = String(nameOrItemId).replace(/_(m|f)(_recipe|_armor)?$/i, '').replace(/^(armor|clothing|item)_/i, '');
    const norm = normalizeId(cleaned);
    if (pack.byNorm.has(norm)) return pack.byNorm.get(norm);
    for (const [k, v] of pack.byNorm) {
      if (norm.includes(k) || k.includes(norm)) return v;
    }
    return null;
  }

  function collectRigBindings(rigRoot) {
    const bonesByName = new Map();
    let bodyMesh = null;
    rigRoot.traverse(n => {
      if (n.isBone) bonesByName.set(n.name, n);
      else if (n.isSkinnedMesh && !n.userData.isGarment && !bodyMesh) bodyMesh = n;
    });
    return { bonesByName, bodyMesh };
  }

  function clearGarments(rigRoot) {
    const removeList = [];
    rigRoot.traverse(n => { if (n.userData && n.userData.isGarment) removeList.push(n); });
    for (const m of removeList) {
      if (m.parent) m.parent.remove(m);
    }
  }

  function mountOutfit(rigRoot, sex, outfitMap, isZombie) {
    const key = sex === 'female' ? 'female' : 'male';
    const apply = pack => {
      if (!rigRoot || !rigRoot.parent) return;
      const { bonesByName, bodyMesh } = collectRigBindings(rigRoot);
      if (!bodyMesh || !bodyMesh.parent || !bonesByName.size) return;
      clearGarments(rigRoot);
      const fallbackBone = bonesByName.get('Hips') || bonesByName.values().next().value;
      const host = bodyMesh.parent;
      let mounted = 0;

      for (const [, itemName] of Object.entries(outfitMap || {})) {
        const entry = resolveEntry(pack, itemName);
        if (!entry) continue;
        const src = entry.mesh;
        const cloned = src.clone();
        cloned.name = 'Worn_' + entry.id;
        cloned.userData = { isGarment: true, garmentId: entry.id, slot: entry.slot };
        cloned.frustumCulled = false;
        cloned.castShadow = true;
        cloned.receiveShadow = true;
        if (isZombie && src.material) cloned.material = getZombieMaterial(src.material);

        const srcSkel = src.skeleton;
        const mappedBones = srcSkel.bones.map(b => bonesByName.get(b.name) || fallbackBone);
        const inverses = srcSkel.boneInverses.map(m => m.clone());
        cloned.bind(new THREE.Skeleton(mappedBones, inverses), src.bindMatrix.clone());
        host.add(cloned);
        mounted++;
      }
      if (mounted > 0) attachedActors++;
      rigRoot.userData.wornOutfit = { ...(outfitMap || {}) };
    };
    ensurePack(key, apply);
  }

  function resolveOutfitFromEquipped(baseOutfit, equippedSlots) {
    const merged = { ...(baseOutfit || SQUAD_PRESETS[0]) };
    if (!equippedSlots || typeof equippedSlots !== 'object') return merged;
    for (const [slot, val] of Object.entries(equippedSlots)) {
      if (!val) continue;
      const sl = String(slot).toLowerCase();
      if (sl.includes('chest') || sl.includes('torso') || sl.includes('armor') || sl.includes('jacket')) merged.Chest = val;
      else if (sl.includes('leg') || sl.includes('pant')) merged.Legs = val;
      else if (sl.includes('feet') || sl.includes('boot') || sl.includes('shoe')) merged.Feet = val;
      else if (sl.includes('head') || sl.includes('helm') || sl.includes('hat')) merged.Helmet = val;
      else if (sl.includes('back') || sl.includes('cape') || sl.includes('pack')) merged.Cape = val;
      else if (sl.includes('hand') || sl.includes('glove')) merged.Hands = val;
    }
    return merged;
  }

  return {
    ensurePack,
    pickOutfitForActor,
    mountOutfit,
    resolveOutfitFromEquipped,
    getStats: () => ({
      maleLoaded: Boolean(packs.male),
      femaleLoaded: Boolean(packs.female),
      maleGarments: packs.male ? packs.male.count : 0,
      femaleGarments: packs.female ? packs.female.count : 0,
      dressedActors: attachedActors
    })
  };
}
