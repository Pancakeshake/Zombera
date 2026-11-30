/* sim-interior-textures.js - Cached Unity architectural PBR texture & material bank
   for Game Sim house cutaway interiors. Streams read-only 512px textures from the
   local enviro-microsplat endpoint with immediate clean fallback colors. */

const TEX_BASE = '/api/game-sim/enviro-microsplat/tex/Assets/02_Shared/Textures/Generic/';

const TEX_URLS = {
  wood:     TEX_BASE + 'Wood/brown_planks_08_diff_2k.jpg?size=512',
  darkWood: TEX_BASE + 'Wood/dark_wood_diff_2k.jpg?size=512',
  tile:     TEX_BASE + 'Tile/granite_tile_04_diff_2k.jpg?size=512',
  carpet:   TEX_BASE + 'Fabric/dirty_carpet_diff_2k.jpg?size=512',
  plaster:  TEX_BASE + 'Plaster/painted_plaster_wall_diff_2k.jpg?size=512',
  concrete: TEX_BASE + 'Concrete/Fresh_Concrete/fresh_concrete_67_46_basecolor_diffuse.png?size=512'
};

const BANK_CACHE = new WeakMap();

const FLOOR_RULES = [
  ['concreteFloor', /garage|storage|basement|workshop|cellar|warehouse|utility|mech/],
  ['tileFloor',     /kitchen|bath|wc|toilet|shower|laundry|lounge|living/],
  ['carpetFloor',   /office|study|shop|retail|guest|nursery|den|closet|carpet/],
  ['woodFloor',     /hall|corridor|dining|bed|master|lobby|foyer|entry|stair/]
];

function configureTexture(THREE, tex) {
  tex.wrapS = THREE.RepeatWrapping;
  tex.wrapT = THREE.RepeatWrapping;
  if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = 4;
  tex.needsUpdate = true;
}

function loadSharedTexture(THREE, loader, url, targets) {
  if (!loader) return;
  loader.load(
    url,
    tex => {
      configureTexture(THREE, tex);
      for (const m of targets) {
        m.map = tex;
        if (m.emissiveIntensity > 0) m.emissiveMap = tex;
        m.needsUpdate = true;
      }
    },
    undefined,
    () => {}
  );
}

function createMat(THREE, opts) {
  const mat = new THREE.MeshStandardMaterial({
    color: opts.color,
    roughness: opts.roughness ?? 0.86,
    metalness: opts.metalness ?? 0.0,
    emissive: opts.emissive ?? opts.color,
    emissiveIntensity: opts.emissiveIntensity ?? 0.08
  });
  // Cached singleton materials survive per-building cutaway rebuilds & clearGroup calls.
  mat.dispose = () => {};
  return mat;
}

function buildInteriorMaterialBank(THREE) {
  const loader = typeof THREE.TextureLoader === 'function' ? new THREE.TextureLoader() : null;
  const subs = { wood: [], darkWood: [], tile: [], carpet: [], plaster: [], concrete: [] };
  const bind = (key, mat) => { subs[key].push(mat); return mat; };

  const mats = {
    extWall:        bind('plaster',  createMat(THREE, { color: 0x8e9aab, roughness: 0.90, emissiveIntensity: 0.11 })),
    intWall:        bind('plaster',  createMat(THREE, { color: 0x9aa7b8, roughness: 0.90, emissiveIntensity: 0.12 })),
    wallCap:        createMat(THREE, { color: 0xf2f5f8, roughness: 0.78, emissiveIntensity: 0.16 }),
    woodFloor:      bind('wood',     createMat(THREE, { color: 0xd8b282, roughness: 0.74, emissiveIntensity: 0.14 })),
    tileFloor:      bind('tile',     createMat(THREE, { color: 0xe8e0d0, roughness: 0.58, emissiveIntensity: 0.14 })),
    carpetFloor:    bind('carpet',   createMat(THREE, { color: 0xc4beb2, roughness: 0.95, emissiveIntensity: 0.12 })),
    concreteFloor:  bind('concrete', createMat(THREE, { color: 0xa8adb3, roughness: 0.90, emissiveIntensity: 0.11 })),
    darkWood:       bind('darkWood', createMat(THREE, { color: 0x8a6548, roughness: 0.68, emissiveIntensity: 0.07 })),
    fabricBed:      createMat(THREE, { color: 0x16a39a, roughness: 0.92, emissiveIntensity: 0.08 }),
    fabricSofa:     createMat(THREE, { color: 0x7c8591, roughness: 0.92, emissiveIntensity: 0.07 }),
    pillowWhite:    createMat(THREE, { color: 0xf1f5f9, roughness: 0.86, emissiveIntensity: 0.10 }),
    applianceWhite: createMat(THREE, { color: 0xedf2f7, roughness: 0.38, metalness: 0.06, emissiveIntensity: 0.09 }),
    applianceDark:  createMat(THREE, { color: 0x242933, roughness: 0.42, metalness: 0.16, emissiveIntensity: 0.05 }),
    windowFrame:    createMat(THREE, { color: 0x9c6c43, roughness: 0.72, emissiveIntensity: 0.07 }),
    doorWood:       createMat(THREE, { color: 0xd2c4ae, roughness: 0.72, emissiveIntensity: 0.09 }),
    cushionRed:     createMat(THREE, { color: 0xc94444, roughness: 0.90, emissiveIntensity: 0.08 }),
    rugWarm:        bind('carpet',   createMat(THREE, { color: 0xb69c7e, roughness: 0.95, emissiveIntensity: 0.09 })),
    stairTread:     bind('wood',     createMat(THREE, { color: 0xc99c67, roughness: 0.74, emissiveIntensity: 0.10 })),
    stairRail:      createMat(THREE, { color: 0x475569, roughness: 0.55, metalness: 0.15, emissiveIntensity: 0.06 })
  };

  for (const [key, url] of Object.entries(TEX_URLS)) {
    loadSharedTexture(THREE, loader, url, subs[key]);
  }
  return mats;
}

export function getInteriorMaterials(THREE) {
  let bank = BANK_CACHE.get(THREE);
  if (!bank) {
    bank = buildInteriorMaterialBank(THREE);
    BANK_CACHE.set(THREE, bank);
  }
  return bank;
}

export function pickFloorMaterial(mats, type, label) {
  const s = (String(type || '') + ' ' + String(label || '')).toLowerCase();
  for (const [key, rx] of FLOOR_RULES) {
    if (rx.test(s)) {
      if (key === 'woodFloor' && /bed/.test(s) && /2|3|guest|kid|small/.test(s)) {
        return mats.carpetFloor;
      }
      return mats[key];
    }
  }
  return mats.woodFloor;
}
