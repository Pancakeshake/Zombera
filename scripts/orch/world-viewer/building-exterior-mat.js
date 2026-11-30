/* building-exterior-mat.js - Unity-parity PBR exterior facade material (LOD1 + LOD2)
   with world-space triplanar architectural textures, Enviro-synced warm night windows,
   and single-draw-call InstancedMesh street-lamp road glow pools. */

const MANIFEST_URL = '/api/game-sim/enviro-microsplat/manifest';
const TEX_PREFIX = '/api/game-sim/enviro-microsplat/tex/';
const FALLBACK_WALL = 'Assets/02_Shared/Textures/Generic/Plaster/painted_plaster_wall_diff_2k.jpg';
const FALLBACK_ROOF = 'Assets/02_Shared/Textures/Generic/Concrete/Fresh_Concrete/fresh_concrete_67_46_basecolor_diffuse.png';
const MAX_LAMPS = 120, LAMP_RADIUS = 260, BANK_CACHE = new WeakMap();

function toTexUrl(pathOrUrl, sizePx) {
  if (!pathOrUrl || typeof pathOrUrl !== 'string') return '';
  if (pathOrUrl.startsWith('/api/')) return pathOrUrl.includes('?') ? pathOrUrl : `${pathOrUrl}?size=${sizePx}`;
  return `${TEX_PREFIX}${pathOrUrl.trim().replace(/^\/+/, '').split('/').map(encodeURIComponent).join('/')}?size=${sizePx}`;
}

function configureTex(THREE, tex, repeat) {
  tex.wrapS = tex.wrapT = repeat ? THREE.RepeatWrapping : THREE.ClampToEdgeWrapping;
  if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
  if (repeat) {
    tex.generateMipmaps = true;
    if (THREE.LinearMipmapLinearFilter) tex.minFilter = THREE.LinearMipmapLinearFilter;
  }
  tex.anisotropy = 8; tex.needsUpdate = true;
  return tex;
}

function makeProceduralFacadeTex(THREE, isRoof) {
  if (typeof document === 'undefined') return configureTex(THREE, new THREE.DataTexture(new Uint8Array([178, 176, 172, 255]), 1, 1), true);
  const s = 256, c = document.createElement('canvas'); c.width = c.height = s;
  const ctx = c.getContext('2d'), img = ctx.createImageData(s, s), d = img.data;
  for (let y = 0; y < s; y++) {
    for (let x = 0; x < s; x++) {
      const h1 = Math.sin(x * 12.9898 + y * 78.233) * 43758.5453;
      const h2 = Math.sin((x >> 2) * 39.346 + (y >> 2) * 11.135) * 24634.6345;
      let v = 166 + (h1 - Math.floor(h1) - 0.5) * (isRoof ? 18 : 26) + (h2 - Math.floor(h2) - 0.5) * (isRoof ? 22 : 32);
      if (!isRoof) {
        if ((y % 32) < 2 || ((x + (((y >> 5) & 1) * 32)) % 64) < 2) v -= 16;
      } else {
        v += Math.sin((y / s) * Math.PI * 16) * 4.5;
      }
      const g = Math.max(96, Math.min(230, v | 0)), i = (y * s + x) * 4;
      d[i] = d[i + 1] = d[i + 2] = g; d[i + 3] = 255;
    }
  }
  ctx.putImageData(img, 0, 0);
  return configureTex(THREE, new THREE.CanvasTexture(c), true);
}

function makeLampPoolTex(THREE) {
  if (typeof document === 'undefined') return configureTex(THREE, new THREE.DataTexture(new Uint8Array([255, 200, 110, 180]), 1, 1), false);
  const s = 64, c = document.createElement('canvas'); c.width = c.height = s;
  const ctx = c.getContext('2d'), h = s * 0.5, g = ctx.createRadialGradient(h, h, 0, h, h, h);
  g.addColorStop(0.0, 'rgba(255, 224, 152, 0.96)'); g.addColorStop(0.32, 'rgba(255, 184, 86, 0.54)');
  g.addColorStop(0.70, 'rgba(255, 146, 44, 0.14)'); g.addColorStop(1.0, 'rgba(255, 128, 30, 0.0)');
  ctx.fillStyle = g; ctx.fillRect(0, 0, s, s);
  return configureTex(THREE, new THREE.CanvasTexture(c), false);
}

function pickTexPath(manifest, keys, regex, fallback) {
  const bt = manifest && manifest.buildingTextures;
  const unpack = v => (typeof v === 'string' ? v : (v && (v.url || v.path || v.diffusePath)) || '');
  if (bt && typeof bt === 'object' && !Array.isArray(bt)) {
    for (const k of keys) { const p = unpack(bt[k]); if (p) return p; }
    for (const [k, v] of Object.entries(bt)) if (regex.test(k)) { const p = unpack(v); if (p) return p; }
  } else if (Array.isArray(bt)) {
    for (const it of bt) if (it && regex.test(String(it.key || it.name || ''))) { const p = unpack(it); if (p) return p; }
  }
  if (keys.includes('concrete') && Array.isArray(manifest && manifest.microSplatLayers)) {
    const hit = manifest.microSplatLayers.find(l => l && /roughconcrete|concrete|asphalt/i.test(String(l.key || '')));
    if (hit && hit.diffusePath) return hit.diffusePath;
  }
  return fallback;
}

function getSharedTexBank(THREE) {
  let bank = BANK_CACHE.get(THREE);
  if (bank) return bank;
  bank = {
    wallTex: makeProceduralFacadeTex(THREE, false), roofTex: makeProceduralFacadeTex(THREE, true),
    wallLoaded: false, roofLoaded: false, manifestLoaded: false, subs: new Set()
  };
  BANK_CACHE.set(THREE, bank);

  const loadTex = (url, isRoof) => {
    if (!url || typeof document === 'undefined' || typeof THREE.TextureLoader !== 'function') return;
    new THREE.TextureLoader().load(url, tex => {
      configureTex(THREE, tex, true);
      if (isRoof) { bank.roofTex = tex; bank.roofLoaded = true; } else { bank.wallTex = tex; bank.wallLoaded = true; }
      for (const u of bank.subs) { u.uExtWallTex.value = bank.wallTex; u.uExtRoofTex.value = bank.roofTex; }
    }, undefined, () => {});
  };
  if (typeof fetch === 'function' && typeof document !== 'undefined') {
    fetch(MANIFEST_URL).then(r => (r.ok ? r.json() : null)).then(d => {
      const m = (d && d.manifest) || d || null;
      if (m) bank.manifestLoaded = true;
      loadTex(toTexUrl(pickTexPath(m, ['wall', 'plaster'], /wall|plaster|brick|stucco/i, FALLBACK_WALL), 512), false);
      loadTex(toTexUrl(pickTexPath(m, ['concrete', 'tile', 'roof'], /concrete|tile|roof/i, FALLBACK_ROOF), 512), true);
    }).catch(() => { loadTex(toTexUrl(FALLBACK_WALL, 512), false); loadTex(toTexUrl(FALLBACK_ROOF, 512), true); });
  }
  return bank;
}

const VERT_PARS = `#include <common>
varying vec3 vExtWorldPos; varying vec3 vExtWorldNormal; varying float vExtBaseH; varying vec3 vExtInstTint;`;

const VERT_WORLD = `#include <worldpos_vertex>
vec4 extWp = vec4( transformed, 1.0 ); vec4 extOrig = vec4( 0.0, 0.0, 0.0, 1.0 ); vec3 extWn = objectNormal;
#ifdef USE_BATCHING
  extWp = batchingMatrix * extWp; extOrig = batchingMatrix * extOrig; extWn = mat3( batchingMatrix ) * extWn;
#endif
#ifdef USE_INSTANCING
  extWp = instanceMatrix * extWp; extOrig = instanceMatrix * extOrig; extWn = mat3( modelMatrix * instanceMatrix ) * extWn;
#else
  extWn = mat3( modelMatrix ) * extWn;
#endif
#ifdef USE_INSTANCING_COLOR
  vExtInstTint = instanceColor;
#else
  vExtInstTint = vec3( 1.0 );
#endif
extWp = modelMatrix * extWp; extOrig = modelMatrix * extOrig;
vExtWorldPos = extWp.xyz; vExtBaseH = extWp.y - extOrig.y;
vExtWorldNormal = length( extWn ) > 1e-5 ? normalize( extWn ) : vec3( 0.0, 1.0, 0.0 );`;

const FRAG_PARS = `#include <common>
uniform sampler2D uExtWallTex; uniform sampler2D uExtRoofTex; uniform float uNightGlow;
varying vec3 vExtWorldPos; varying vec3 vExtWorldNormal; varying float vExtBaseH; varying vec3 vExtInstTint;
float extHash31( vec3 p ) { p = fract( p * vec3( 0.1031, 0.1030, 0.0973 ) ); p += dot( p, p.yxz + 33.33 ); return fract( ( p.x + p.y ) * p.z ); }
vec3 extTriplanar( sampler2D tex, vec3 wp, vec3 wn, float sc ) {
  vec3 w = abs( wn ); w = w * w * w * w + 0.0001; w /= ( w.x + w.y + w.z );
  return texture2D( tex, wp.zy * sc ).rgb * w.x + texture2D( tex, wp.xz * sc ).rgb * w.y + texture2D( tex, wp.xy * sc ).rgb * w.z;
}`;

const FRAG_COLOR = `#include <color_fragment>
vec3 extWn = normalize( vExtWorldNormal );
float extIsRoof = smoothstep( 0.48, 0.64, abs( extWn.y ) );
vec3 extTex = mix( extTriplanar( uExtWallTex, vExtWorldPos, extWn, 0.22 ), extTriplanar( uExtRoofTex, vExtWorldPos, extWn, 0.16 ), extIsRoof );
float extLuma = clamp( pow( max( dot( extTex, vec3( 0.299, 0.587, 0.114 ) ), 0.0001 ), 0.45 ), 0.0, 1.0 );
vec3 extVc = vec3( 1.0 );
vec3 extSafeTint = max( vExtInstTint, vec3( 0.1 ) );
#if defined( USE_COLOR_ALPHA ) || defined( USE_COLOR )
  extVc = vColor.rgb / extSafeTint;
#endif
bool extSlate = ( extVc.b > extVc.r * 1.06 ) && ( extVc.b < 0.65 ) && ( ( extVc.b - extVc.r ) > 0.105 || ( extVc.r < 0.15 && extVc.b > extVc.r * 1.35 && extVc.b > 0.025 ) );
bool extTeal = ( extVc.b > extVc.r * 1.35 ) && ( extVc.g > extVc.r * 1.25 ) && ( extVc.b < 0.85 ) && ( extVc.b - extVc.g < 0.18 );
bool extDark = ( extVc.b >= extVc.r * 1.05 ) && ( extVc.b < 0.16 ) && ( extVc.r < 0.12 ) && ( extVc.b > 0.015 );
float extWin = ( abs( extWn.y ) < 0.35 && vExtBaseH > 0.42 && ( extSlate || extTeal || extDark ) ) ? 1.0 : 0.0;
float extWarmth = clamp( ( vExtInstTint.r - vExtInstTint.b ) * 2.4, -0.45, 0.45 );
vec3 extRoofTint = mix( vec3( 0.82, 0.88, 0.98 ), vec3( 1.24, 0.78, 0.60 ), clamp( extWarmth + 0.5, 0.0, 1.0 ) );
float extHasTint = smoothstep( 0.015, 0.06, length( vExtInstTint - vec3( 1.0 ) ) );
vec3 extSurfaceBase = mix( diffuseColor.rgb, ( diffuseColor.rgb / extSafeTint ) * extRoofTint, extIsRoof * extHasTint );
float extSf = fract( max( vExtBaseH, 0.0 ) / 3.0 );
float extCourse = mix( 0.90, 1.0, smoothstep( 0.0, 0.05, extSf ) * smoothstep( 1.0, 0.95, extSf ) );
float extWallMod = mix( 0.84, 1.14, extLuma ) * mix( extCourse, 1.0, extIsRoof ) * mix( 0.78, 1.0, smoothstep( 0.0, 1.45, vExtBaseH ) );
float extNdv = clamp( abs( dot( extWn, normalize( cameraPosition - vExtWorldPos ) ) ), 0.0, 1.0 );
float extDaySheen = 1.0 - smoothstep( 0.08, 0.30, uNightGlow );
vec3 extGlassCol = mix( ( diffuseColor.rgb / extSafeTint ) * mix( 0.65, 1.0, extDaySheen ), vec3( 0.44, 0.66, 0.86 ), ( 0.18 + 0.36 * pow( max( 1.0 - extNdv, 0.0001 ), 2.4 ) ) * extDaySheen );
diffuseColor.rgb = mix( extSurfaceBase * extWallMod, extGlassCol, extWin );`;

const FRAG_EMISSIVE = `#include <emissivemap_fragment>
if ( extWin > 0.5 && uNightGlow > 0.01 ) {
  vec3 extCell = floor( vExtWorldPos / vec3( 2.8, 3.0, 2.8 ) );
  float h1 = extHash31( extCell ), h2 = extHash31( extCell + vec3( 19.7, 7.3, 41.1 ) );
  vec3 warm = mix( vec3( 1.0, 0.72, 0.34 ), vec3( 1.0, 0.86, 0.56 ), h2 );
  totalEmissiveRadiance += warm * ( step( 0.58, h1 ) * uNightGlow * ( 0.82 + 0.56 * h2 ) * mix( 0.78, 1.15, fract( vExtWorldPos.y / 3.0 ) ) );
}`;

export function createBuildingExteriorMaterial(THREE, opts = {}) {
  const bank = getSharedTexBank(THREE);
  const uniforms = { uExtWallTex: { value: bank.wallTex }, uExtRoofTex: { value: bank.roofTex }, uNightGlow: { value: 0.0 } };
  bank.subs.add(uniforms);

  const material = new THREE.MeshLambertMaterial({ vertexColors: true, side: opts.doubleSide ? THREE.DoubleSide : THREE.FrontSide });
  if (opts.name) material.name = opts.name;
  material.customProgramCacheKey = () => 'zombera-bldg-ext-v3';
  material.onBeforeCompile = shader => {
    shader.uniforms.uExtWallTex = uniforms.uExtWallTex;
    shader.uniforms.uExtRoofTex = uniforms.uExtRoofTex;
    shader.uniforms.uNightGlow = uniforms.uNightGlow;
    shader.vertexShader = shader.vertexShader.replace('#include <common>', VERT_PARS).replace('#include <worldpos_vertex>', VERT_WORLD);
    shader.fragmentShader = shader.fragmentShader
      .replace('#include <common>', FRAG_PARS)
      .replace('#include <color_fragment>', FRAG_COLOR)
      .replace('#include <emissivemap_fragment>', FRAG_EMISSIVE);
  };

  return {
    material,
    setNightFactor(night01) { uniforms.uNightGlow.value = Math.max(0, Math.min(1, Number(night01) || 0)); },
    getStats: () => ({ name: opts.name || 'building-exterior', nightFactor: uniforms.uNightGlow.value, wallLoaded: bank.wallLoaded, roofLoaded: bank.roofLoaded, manifestLoaded: bank.manifestLoaded }),
    dispose() { bank.subs.delete(uniforms); material.dispose(); }
  };
}

export function createNightStreetLightsLayer(THREE, worldGroup) {
  const geo = new THREE.PlaneGeometry(1, 1); geo.rotateX(-Math.PI * 0.5);
  const glowTex = makeLampPoolTex(THREE);
  const mat = new THREE.MeshBasicMaterial({
    map: glowTex, transparent: true, opacity: 0.0, blending: THREE.AdditiveBlending, depthWrite: false,
    fog: false, side: THREE.DoubleSide, polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: -2
  });
  const mesh = new THREE.InstancedMesh(geo, mat, MAX_LAMPS);
  mesh.name = 'night-street-lights-pools'; mesh.frustumCulled = false; mesh.renderOrder = 3; mesh.count = 0; mesh.visible = false;
  if (worldGroup) worldGroup.add(mesh);

  const m4 = new THREE.Matrix4(), posV = new THREE.Vector3(), quat = new THREE.Quaternion(), sclV = new THREE.Vector3();
  let nightFactor = 0, activeCount = 0, lampCount = 0, fallbackCount = 0;

  function applyVisibility() {
    const t = Math.max(0, Math.min(1, (nightFactor - 0.12) / 0.68)), s = t * t * (3 - 2 * t);
    mat.opacity = s * 0.58; mesh.visible = s > 0.005 && activeCount > 0;
  }

  function syncFromScene(sceneGroup, anchorX, anchorZ, hAtFn) {
    const root = sceneGroup || worldGroup, ax = Number(anchorX) || 0, az = Number(anchorZ) || 0, r2 = LAMP_RADIUS * LAMP_RADIUS;
    const seen = new Set(), lamps = [], fallbacks = [];
    const pushPt = (arr, x, y, z, cell, isLamp) => {
      const dx = x - ax, dz = z - az, d2 = dx * dx + dz * dz;
      if (d2 > r2) return;
      const key = `${Math.round(x / cell)},${Math.round(z / cell)}`;
      if (!seen.has(key)) { seen.add(key); arr.push({ x, y, z, d2, isLamp }); }
    };
    if (root && Array.isArray(root.userData && root.userData.lampPoints)) {
      for (const p of root.userData.lampPoints) pushPt(lamps, p.x, p.y || 0, p.z, 12, true);
    }
    const streetGrp = root && root.getObjectByName ? root.getObjectByName('dress-street') : null;
    if (streetGrp) streetGrp.traverse(ch => {
      if (!ch.isInstancedMesh || !ch.count || !ch.geometry) return;
      if (!ch.geometry.boundingBox) ch.geometry.computeBoundingBox();
      const bb = ch.geometry.boundingBox, bh = bb ? (bb.max.y - bb.min.y) : 0, bw = bb ? Math.max(bb.max.x - bb.min.x, bb.max.z - bb.min.z) : 99;
      const named = /lamp|light|pole|lantern/i.test(String(ch.name || (ch.userData && ch.userData.prefab) || ''));
      if (!named && !(bh >= 3.8 && bh <= 14.5 && bw <= 4.5)) return;
      for (let i = 0, a = ch.instanceMatrix.array; i < ch.count; i++) pushPt(lamps, a[i * 16 + 12], a[i * 16 + 13], a[i * 16 + 14], 13, true);
    });
    if (lamps.length < 18 && root && root.traverse) root.traverse(ch => {
      if (ch === mesh || !ch.visible) return;
      const nm = `${ch.name || ''} ${(ch.parent && ch.parent.name) || ''}`;
      if (ch.isInstancedMesh && ch.count && /bldg|shell|building/i.test(nm)) {
        const a = ch.instanceMatrix.array, step = Math.max(1, Math.floor(ch.count / 180));
        for (let i = 0; i < ch.count; i += step) {
          const x = a[i * 16 + 12], y = a[i * 16 + 13], z = a[i * 16 + 14];
          if (x !== 0 || y !== 0 || z !== 0) pushPt(fallbacks, x + 5.5, y, z + 5.5, 22, false);
        }
      } else if (ch.isMesh && /road/i.test(nm) && ch.geometry && ch.geometry.attributes.position) {
        const pa = ch.geometry.attributes.position.array, n = pa.length / 3, step = Math.max(3, Math.floor(n / 420));
        for (let i = 0; i < n; i += step) pushPt(fallbacks, pa[i * 3], pa[i * 3 + 1], pa[i * 3 + 2], 24, false);
      }
    });

    lamps.sort((a, b) => a.d2 - b.d2); fallbacks.sort((a, b) => a.d2 - b.d2);
    const chosen = lamps.slice(0, MAX_LAMPS);
    if (chosen.length < MAX_LAMPS) chosen.push(...fallbacks.slice(0, MAX_LAMPS - chosen.length));
    lampCount = Math.min(lamps.length, MAX_LAMPS);
    fallbackCount = Math.max(0, chosen.length - lampCount);
    activeCount = chosen.length;
    for (let i = 0; i < activeCount; i++) {
      const p = chosen[i], gy = typeof hAtFn === 'function' ? hAtFn(p.x, p.z) : p.y;
      const diam = p.isLamp ? (12.0 + ((Math.abs(Math.round(p.x * 7 + p.z * 13)) % 5) * 0.55)) : 10.5;
      posV.set(p.x, (Number.isFinite(gy) ? gy : p.y) + 0.16, p.z); sclV.set(diam, 1, diam);
      mesh.setMatrixAt(i, m4.compose(posV, quat, sclV));
    }
    mesh.count = activeCount; mesh.instanceMatrix.needsUpdate = true; applyVisibility();
  }

  return {
    syncFromScene,
    setNightFactor(night01) { nightFactor = Math.max(0, Math.min(1, Number(night01) || 0)); applyVisibility(); },
    getStats: () => ({ count: activeCount, max: MAX_LAMPS, lampCount, fallbackCount, nightFactor, visible: mesh.visible }),
    dispose() { if (mesh.parent) mesh.parent.remove(mesh); geo.dispose(); mat.dispose(); glowTex.dispose(); mesh.dispose(); }
  };
}
