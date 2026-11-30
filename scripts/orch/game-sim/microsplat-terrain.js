/* microsplat-terrain.js - Real Unity MicroSplat multi-layer PBR terrain, road asphalt, and
   concrete lot shaders using Zombera's live TerrainLayer textures from /api/game-sim/enviro-microsplat/tex/.
   Implements world-space UV tiling, distance-resampling anti-tiling, triplanar cliff projection,
   micro-shadow bump, height fog, wetness puddles, snow accumulation, and 9-tap PCF sun shadows. */

import { TERRAIN_VERT, TERRAIN_FRAG, SURFACE_VERT, SURFACE_FRAG } from './microsplat-terrain-glsl.js';

const TEX_PREFIX = '/api/game-sim/enviro-microsplat/tex/';

function texUrl(relPath, sizePx) {
  if (!relPath) return '';
  const enc = relPath.split('/').map(encodeURIComponent).join('/');
  return TEX_PREFIX + enc + (sizePx ? ('?size=' + sizePx) : '');
}

export function createMicroSplatTerrainSystem(THREE) {
  const loader = new THREE.TextureLoader(), textures = new Map();
  let enabled = true, manifest = null, terrainMesh = null, originalTerrainMat = null, microSplatMat = null;
  let roadMesh = null, originalRoadMat = null, roadMat = null, lotsMesh = null, originalLotsMat = null, lotsMat = null, loadedCount = 0;

  const fallbackShadowTex = makeFallbackTex(0xffffff);
  const sharedUniforms = {
    uWetness: { value: 0.0 }, uSnowCover: { value: 0.0 },
    uSunDir: { value: new THREE.Vector3(-0.45, 0.78, 0.42).normalize() },
    uSunColor: { value: new THREE.Color(0xfff4e0) }, uSkyAmbient: { value: new THREE.Color(0xb8d4f0) },
    uGroundAmbient: { value: new THREE.Color(0x3a3d38) }, uFogColor: { value: new THREE.Color(0x9ab4cf) },
    uFogDensity: { value: 0.0016 }, uFogHeightFalloff: { value: 0.012 }, uSeaLevel: { value: 0.0 },
    uShadowMap: { value: fallbackShadowTex }, uShadowMatrix: { value: new THREE.Matrix4() },
    uHasShadow: { value: 0.0 }, uShadowBias: { value: 0.00055 }, uShadowTexel: { value: 1.0 / 2048.0 }, uShadowStrength: { value: 0.78 }
  };

  function makeFallbackTex(hex) {
    const c = new THREE.Color(hex);
    const data = new Uint8Array([Math.round(c.r * 255), Math.round(c.g * 255), Math.round(c.b * 255), 255]);
    const t = new THREE.DataTexture(data, 1, 1);
    t.wrapS = t.wrapT = THREE.RepeatWrapping;
    t.colorSpace = THREE.SRGBColorSpace;
    t.needsUpdate = true;
    return t;
  }

  function loadLayerTex(key, relPath, fallbackHex) {
    const tex = makeFallbackTex(fallbackHex);
    textures.set(key, tex);
    if (!relPath) return tex;
    loader.load(texUrl(relPath, 512), loaded => {
      loaded.wrapS = loaded.wrapT = THREE.RepeatWrapping;
      loaded.anisotropy = 8;
      loaded.colorSpace = THREE.SRGBColorSpace;
      loaded.needsUpdate = true;
      textures.set(key, loaded);
      loadedCount++;
      syncMaterialTextures();
    });
    return tex;
  }

  function initFromManifest(envManifest) {
    manifest = envManifest;
    const byKey = new Map();
    for (const l of (envManifest && envManifest.microSplatLayers) || []) byKey.set(l.key, l);
    const getP = k => (byKey.get(k) && byKey.get(k).diffusePath) || '';
    loadLayerTex('grassGreen', getP('grassGreen'), 0x4f7438);
    loadLayerTex('grassYellow', getP('grassYellow'), 0x878349);
    loadLayerTex('dirt', getP('dirt'), 0x6c5942);
    loadLayerTex('sand', getP('sand'), 0xc4b082);
    loadLayerTex('cliffBright', getP('cliffBright'), 0x807c75);
    loadLayerTex('cliffDark', getP('cliffDark'), 0x4b4a4d);
    loadLayerTex('snow', getP('snow'), 0xe4ebf2);
    loadLayerTex('asphalt', getP('asphalt'), 0x3b3d42);
    loadLayerTex('roughConcrete', getP('roughConcrete'), 0x7b7d7c);
  }

  function syncMaterialTextures() {
    if (microSplatMat) {
      const u = microSplatMat.uniforms;
      u.uGrassGreen.value = textures.get('grassGreen');
      u.uGrassYellow.value = textures.get('grassYellow');
      u.uDirt.value = textures.get('dirt');
      u.uSand.value = textures.get('sand');
      u.uCliffBright.value = textures.get('cliffBright');
      u.uCliffDark.value = textures.get('cliffDark');
      u.uSnow.value = textures.get('snow');
    }
    if (roadMat) roadMat.uniforms.uAlbedo.value = textures.get('asphalt');
    if (lotsMat) lotsMat.uniforms.uAlbedo.value = textures.get('roughConcrete');
  }

  function attachTerrain(mesh, terrainData, macroUrl) {
    terrainMesh = mesh;
    originalTerrainMat = mesh ? mesh.material : null;
    if (!mesh || !terrainData) return;

    sharedUniforms.uSeaLevel.value = terrainData.seaLevel || 0;
    const macroTex = makeFallbackTex(0xffffff);
    const uniforms = {
      ...sharedUniforms,
      uGrassGreen: { value: textures.get('grassGreen') || makeFallbackTex(0x4f7438) },
      uGrassYellow: { value: textures.get('grassYellow') || makeFallbackTex(0x878349) },
      uDirt: { value: textures.get('dirt') || makeFallbackTex(0x6c5942) },
      uSand: { value: textures.get('sand') || makeFallbackTex(0xc4b082) },
      uCliffBright: { value: textures.get('cliffBright') || makeFallbackTex(0x807c75) },
      uCliffDark: { value: textures.get('cliffDark') || makeFallbackTex(0x4b4a4d) },
      uSnow: { value: textures.get('snow') || makeFallbackTex(0xe4ebf2) },
      uMacroMap: { value: macroTex },
      uHasMacro: { value: 0.0 },
      uMinY: { value: terrainData.minY || 0 },
      uMaxY: { value: terrainData.maxY || 120 },
      uTileScale: { value: 18.0 }
    };
    if (microSplatMat) microSplatMat.dispose();
    microSplatMat = new THREE.ShaderMaterial({
      uniforms,
      vertexShader: TERRAIN_VERT,
      fragmentShader: TERRAIN_FRAG,
      vertexColors: true
    });
    if (macroUrl) {
      loader.load(macroUrl, t => {
        t.colorSpace = THREE.SRGBColorSpace;
        t.anisotropy = 8;
        if (microSplatMat) {
          microSplatMat.uniforms.uMacroMap.value = t;
          microSplatMat.uniforms.uHasMacro.value = 1.0;
        }
      });
    }
    if (enabled) terrainMesh.material = microSplatMat;
  }

  function attachRoadMesh(mesh) {
    roadMesh = mesh;
    originalRoadMat = mesh ? mesh.material : null;
    if (!mesh) return;
    if (roadMat) roadMat.dispose();
    roadMat = new THREE.ShaderMaterial({
      uniforms: {
        ...sharedUniforms,
        uAlbedo: { value: textures.get('asphalt') || makeFallbackTex(0x3b3d42) },
        uTileSize: { value: 6.0 },
        uTexBlend: { value: 0.92 }
      },
      vertexShader: SURFACE_VERT,
      fragmentShader: SURFACE_FRAG,
      vertexColors: true,
      side: THREE.DoubleSide,
      polygonOffset: true,
      polygonOffsetFactor: -1,
      polygonOffsetUnits: -1
    });
    if (enabled) roadMesh.material = roadMat;
  }

  function attachLotsMesh(mesh) {
    lotsMesh = mesh;
    originalLotsMat = mesh ? mesh.material : null;
    if (!mesh) return;
    if (lotsMat) lotsMat.dispose();
    lotsMat = new THREE.ShaderMaterial({
      uniforms: {
        ...sharedUniforms,
        uAlbedo: { value: textures.get('roughConcrete') || makeFallbackTex(0x7b7d7c) },
        uTileSize: { value: 4.5 },
        uTexBlend: { value: 0.68 }
      },
      vertexShader: SURFACE_VERT,
      fragmentShader: SURFACE_FRAG,
      vertexColors: true
    });
    if (enabled) lotsMesh.material = lotsMat;
  }

  function setEnabled(on) {
    enabled = Boolean(on);
    if (terrainMesh) terrainMesh.material = enabled && microSplatMat ? microSplatMat : originalTerrainMat;
    if (roadMesh) roadMesh.material = enabled && roadMat ? roadMat : originalRoadMat;
    if (lotsMesh) lotsMesh.material = enabled && lotsMat ? lotsMat : originalLotsMat;
  }

  function applyAtmosphere(envState) {
    if (!envState) return;
    sharedUniforms.uSunDir.value.copy(envState.sunDir);
    sharedUniforms.uSunColor.value.copy(envState.sunLightColor);
    sharedUniforms.uSkyAmbient.value.copy(envState.skyAmbient);
    sharedUniforms.uGroundAmbient.value.copy(envState.groundAmbient);
    sharedUniforms.uFogColor.value.copy(envState.fogColor);
    sharedUniforms.uFogDensity.value = envState.fogDensity;
    sharedUniforms.uFogHeightFalloff.value = envState.fogHeightFalloff;
    sharedUniforms.uWetness.value = envState.wetness;
    sharedUniforms.uSnowCover.value = envState.snowCover;
  }

  function applyShadow(sunLight, strength) {
    if (sunLight && sunLight.castShadow && sunLight.shadow && sunLight.shadow.map && sunLight.shadow.map.texture) {
      sharedUniforms.uShadowMap.value = sunLight.shadow.map.texture;
      sharedUniforms.uShadowMatrix.value.copy(sunLight.shadow.matrix);
      sharedUniforms.uHasShadow.value = 1.0;
      sharedUniforms.uShadowTexel.value = 1.0 / Math.max(512, sunLight.shadow.mapSize.x || 2048);
      if (typeof strength === 'number') sharedUniforms.uShadowStrength.value = strength;
    } else {
      sharedUniforms.uHasShadow.value = 0.0;
    }
  }

  return {
    initFromManifest,
    attachTerrain,
    attachRoadMesh,
    attachLotsMesh,
    applyAtmosphere,
    applyShadow,
    setEnabled,
    isEnabled: () => enabled,
    getStats: () => ({ enabled, loadedLayers: loadedCount, totalLayers: (manifest && manifest.microSplatLayers && manifest.microSplatLayers.length) || 0 })
  };
}
