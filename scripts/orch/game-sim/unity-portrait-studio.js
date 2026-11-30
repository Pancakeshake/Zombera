/* unity-portrait-studio.js - Offscreen 3D PortraitStudioManager for Zombera HUD SquadCards.
   Reuses vp.renderer via a 128x128 WebGLRenderTarget (no extra WebGL context) to bake
   sculpted head-and-shoulder survivor busts matching anim-controllers.js palettes. */

const SIZE = 128;
const SKIN_TONES = [0xe8bea2, 0xd8a382, 0xbf8664, 0x8e5b3e, 0xf2ccb3, 0xc99271];
const SURVIVOR_TOPS = [0x4c5f41, 0x384e68, 0x5c5243, 0x3f4752, 0x6b4738, 0x354d47];
const HAIR_COLS = [0x261b14, 0x4a2f1e, 0x161414, 0x7a5735, 0x6b3220, 0x3d3630, 0x9b7a49];
const EYE_COLS = [0x4a3b2c, 0x3c5870, 0x455e4d, 0x2f2118, 0x5c4932, 0x4c6278];
const BEANIE_COLS = [0x3b4238, 0x323842, 0x4d3a30, 0x2b3036];
const MALE_HAIR = ['short', 'swept', 'buzz', 'beanie'];
const FEMALE_HAIR = ['shoulder', 'ponytail', 'swept', 'beanie'];
const FACIAL_STYLES = ['none', 'stubble', 'beard', 'goatee'];

const SRGB_LUT = new Uint8Array(256);
for (let i = 0; i < 256; i++) {
  const c = i / 255;
  SRGB_LUT[i] = Math.max(0, Math.min(255, Math.round((c <= 0.0031308 ? c * 12.92 : 1.055 * Math.pow(c, 1 / 2.4) - 0.055) * 255)));
}

function hashStr(str) {
  let h = 2166136261;
  for (let i = 0; i < str.length; i++) h = Math.imul(h ^ str.charCodeAt(i), 16777619);
  return h >>> 0;
}

function mixHex(a, b, t) {
  const r = (((a >> 16) & 255) * (1 - t) + ((b >> 16) & 255) * t) | 0;
  const g = (((a >> 8) & 255) * (1 - t) + ((b >> 8) & 255) * t) | 0;
  return (r << 16) | (g << 8) | (((a & 255) * (1 - t) + (b & 255) * t) | 0);
}

const unitKey = u => `${(u && u.id) ?? ''}|${(u && u.name) ?? ''}|${(u && u.sex) || ''}`;

function resolveSpec(unit) {
  const u = unit || {}, id = u.id ?? 0, name = String(u.name || '').trim();
  const sex = String(u.sex || '').toLowerCase();
  const femaleName = /elena|sarah|maya|claire|anna/i.test(name);
  const female = femaleName || sex === 'female' || sex === 'f';

  if (femaleName || (female && (Number(id) === 1 || !name))) return { female: true, skin: SKIN_TONES[4], top: SURVIVOR_TOPS[1], collar: 0x263547, hair: 0x6b3220, hairStyle: 'shoulder', facial: 'none', eye: 0x455f54, beanie: BEANIE_COLS[1], vest: false, brow: false, jaw: 0.92, yaw: 0.175 };
  if (/marcus/i.test(name) || (!female && Number(id) === 2)) return { female: false, skin: SKIN_TONES[3], top: SURVIVOR_TOPS[3], collar: 0x242930, hair: 0x161414, hairStyle: 'buzz', facial: 'goatee', eye: 0x302016, beanie: BEANIE_COLS[3], vest: true, brow: true, jaw: 1.04, yaw: 0.175 };
  if (/devon/i.test(name) || (!female && Number(id) === 3)) return { female: false, skin: SKIN_TONES[5], top: SURVIVOR_TOPS[2], collar: 0x3d362c, hair: 0xa48252, hairStyle: 'beanie', facial: 'stubble', eye: 0x46637d, beanie: BEANIE_COLS[0], vest: false, brow: false, jaw: 0.95, yaw: 0.16 };
  if (/^survivor$/i.test(name) || (!female && Number(id) === 0)) return { female: false, skin: SKIN_TONES[0], top: SURVIVOR_TOPS[0], collar: 0x33402c, hair: 0x2b1e16, hairStyle: 'short', facial: 'beard', eye: 0x4a3d2e, beanie: BEANIE_COLS[0], vest: false, brow: true, jaw: 1.02, yaw: 0.18 };

  const h = hashStr(`${id}|${name}`), top = SURVIVOR_TOPS[h % SURVIVOR_TOPS.length];
  const styles = female ? FEMALE_HAIR : MALE_HAIR;
  return {
    female, skin: SKIN_TONES[(h >>> 3) % SKIN_TONES.length], top, collar: mixHex(top, 0x14171a, 0.35),
    hair: HAIR_COLS[(h >>> 7) % HAIR_COLS.length], hairStyle: styles[(h >>> 11) % styles.length],
    facial: female ? 'none' : FACIAL_STYLES[(h >>> 15) % FACIAL_STYLES.length],
    eye: EYE_COLS[(h >>> 19) % EYE_COLS.length], beanie: BEANIE_COLS[(h >>> 22) % BEANIE_COLS.length],
    vest: ((h >>> 25) & 1) === 1, brow: !female && (((h >>> 26) & 1) === 1),
    jaw: female ? 0.92 : 0.95 + ((h >>> 27) % 10) * 0.012, yaw: 0.155 + ((h >>> 29) % 4) * 0.012
  };
}

const HAIR_PARTS = {
  beanie: [['sp', 'beanie', 0, 0.315, -0.012, 0.091, 0.088, 0.102], ['tr', 'beanie', 0, 0.298, -0.002, 0.084, 0.088, 0.065, Math.PI / 2 - 0.16], ['sp', 'hair', -0.074, 0.262, 0.006, 0.022, 0.034, 0.044], ['sp', 'hair', 0.074, 0.262, 0.006, 0.022, 0.034, 0.044]],
  shoulder: [['sp', 'hair', 0, 0.298, -0.012, 0.089, 0.084, 0.10], ['sp', 'hair', -0.042, 0.312, 0.048, 0.048, 0.036, 0.046, 0, 0, 0.24], ['sp', 'hair', 0.048, 0.306, 0.04, 0.044, 0.034, 0.044, 0, 0, -0.22], ['sp', 'hair', 0, 0.195, -0.058, 0.092, 0.13, 0.056], ['tc', 'hair', -0.082, 0.175, -0.008, 0.03, 0.21, 0.044, 0, 0, -0.12], ['tc', 'hair', 0.082, 0.175, -0.008, 0.03, 0.21, 0.044, 0, 0, 0.12]],
  ponytail: [['sp', 'hair', 0, 0.296, -0.012, 0.086, 0.082, 0.098], ['tc', 'hair', 0, 0.21, -0.108, 0.032, 0.15, 0.032, 0.35]],
  buzz: [['sp', 'hair', 0, 0.292, -0.01, 0.084, 0.08, 0.095], ['sp', 'hair', 0, 0.312, 0.028, 0.072, 0.032, 0.055]],
  swept: [['sp', 'hair', 0, 0.298, -0.012, 0.087, 0.081, 0.098], ['sp', 'hair', 0.02, 0.342, 0.042, 0.068, 0.034, 0.054, 0, 0, -0.22], ['sp', 'hair', -0.074, 0.278, 0.006, 0.022, 0.044, 0.052], ['sp', 'hair', 0.074, 0.278, 0.006, 0.022, 0.044, 0.052]],
  short: [['sp', 'hair', 0, 0.298, -0.012, 0.087, 0.081, 0.098], ['sp', 'hair', -0.018, 0.335, 0.042, 0.052, 0.034, 0.054, 0, 0, 0.12], ['sp', 'hair', 0.028, 0.33, 0.034, 0.046, 0.028, 0.044], ['sp', 'hair', -0.074, 0.278, 0.006, 0.022, 0.044, 0.052], ['sp', 'hair', 0.074, 0.278, 0.006, 0.022, 0.044, 0.052]]
};

const FACIAL_PARTS = {
  beard: [['sp', 'hair', 0, 0.178, 0.038, 0.066, 0.044, 0.058], ['sp', 'hair', 0, 0.153, 0.056, 0.036, 0.028, 0.034], ['sp', 'hair', 0, 0.203, 0.084, 0.027, 0.008, 0.012], ['sp', 'stubble', -0.052, 0.205, 0.035, 0.026, 0.032, 0.03], ['sp', 'stubble', 0.052, 0.205, 0.035, 0.026, 0.032, 0.03]],
  goatee: [['sp', 'hair', 0, 0.158, 0.064, 0.026, 0.026, 0.024], ['sp', 'hair', 0, 0.203, 0.085, 0.026, 0.008, 0.011], ['sp', 'hair', -0.02, 0.18, 0.074, 0.007, 0.022, 0.01], ['sp', 'hair', 0.02, 0.18, 0.074, 0.007, 0.022, 0.01]],
  stubble: [['sp', 'stubble', 0, 0.174, 0.042, 0.062, 0.04, 0.052]]
};

export function createUnityPortraitStudio(THREE, vp) {
  const renderer = vp && vp.renderer;
  const rt = new THREE.WebGLRenderTarget(SIZE, SIZE, { minFilter: THREE.LinearFilter, magFilter: THREE.LinearFilter });
  const studioScene = new THREE.Scene();
  const studioCam = new THREE.PerspectiveCamera(28, 1, 0.05, 10);
  studioCam.position.set(0, 0.205, 1.04);
  studioCam.lookAt(0, 0.19, 0);

  const keyLight = new THREE.DirectionalLight(0xffead2, 2.3); keyLight.position.set(-1.4, 1.8, 1.6);
  const rimLight = new THREE.DirectionalLight(0x7ca6d8, 1.35); rimLight.position.set(1.6, 1.1, -1.5);
  const fillLight = new THREE.HemisphereLight(0x6b7c93, 0x1b1e24, 0.85);
  const bustRoot = new THREE.Group();
  studioScene.add(keyLight, rimLight, fillLight, bustRoot);

  const geos = {
    sp: new THREE.SphereGeometry(1, 20, 16), cy: new THREE.CylinderGeometry(1, 1, 1, 16),
    tc: new THREE.CylinderGeometry(0.82, 1, 1, 16), bx: new THREE.BoxGeometry(1, 1, 1),
    tr: new THREE.TorusGeometry(1, 0.28, 10, 20)
  };
  const std = (c, r, m = 0.04) => new THREE.MeshStandardMaterial({ color: c, roughness: r, metalness: m });
  const mats = {
    skin: std(0xe8bea2, 0.68), skinDark: std(0xc09278, 0.76), lip: std(0xa86b5c, 0.56),
    sclera: std(0xe8e4dc, 0.22), iris: std(0x4a3b2c, 0.16), pupil: std(0x0d0e11, 0.08),
    glint: new THREE.MeshBasicMaterial({ color: 0xffffff }), hair: std(0x2b1e16, 0.84),
    stubble: std(0x705647, 0.86), top: std(0x4c5f41, 0.85, 0.06), collar: std(0x33402c, 0.82, 0.08),
    shirt: std(0x22262b, 0.88), strap: std(0x1f2227, 0.78, 0.12), metal: std(0x8e959d, 0.34, 0.75),
    beanie: std(0x3b4238, 0.90)
  };

  const pxBuf = new Uint8Array(SIZE * SIZE * 4);
  const cache = new Map();
  let renderCount = 0, busy = false, disposed = false;
  let outCanvas = null, outCtx = null, bustCanvas = null, bustCtx = null, imgData = null;

  function ensureCanvases() {
    if (outCtx || typeof document === 'undefined') return Boolean(outCtx);
    outCanvas = document.createElement('canvas'); outCanvas.width = outCanvas.height = SIZE; outCtx = outCanvas.getContext('2d');
    bustCanvas = document.createElement('canvas'); bustCanvas.width = bustCanvas.height = SIZE; bustCtx = bustCanvas.getContext('2d');
    imgData = bustCtx ? bustCtx.createImageData(SIZE, SIZE) : null;
    return Boolean(outCtx && bustCtx && imgData);
  }

  function part(gk, mk, px, py, pz, sx, sy, sz, rx = 0, ry = 0, rz = 0) {
    const mesh = new THREE.Mesh(geos[gk], mats[mk]);
    mesh.position.set(px, py, pz); mesh.scale.set(sx, sy, sz);
    if (rx || ry || rz) mesh.rotation.set(rx, ry, rz);
    bustRoot.add(mesh);
  }

  function buildBust(sp) {
    while (bustRoot.children.length) bustRoot.remove(bustRoot.children[0]);
    const f = sp.female ? 1 : 0, jw = sp.jaw;
    mats.skin.color.setHex(sp.skin); mats.skinDark.color.setHex(mixHex(sp.skin, 0x3b241c, 0.34));
    mats.lip.color.setHex(mixHex(sp.skin, f ? 0x9c484c : 0x7c453c, f ? 0.44 : 0.32));
    mats.iris.color.setHex(sp.eye); mats.hair.color.setHex(sp.hair);
    mats.stubble.color.setHex(mixHex(sp.skin, sp.hair, 0.48));
    mats.top.color.setHex(sp.top); mats.collar.color.setHex(sp.collar); mats.beanie.color.setHex(sp.beanie);

    const center = [
      ['sp', 'top', 0, -0.02, -0.01, 0.175 - 0.018 * f, 0.135, 0.105 - 0.01 * f], ['sp', 'shirt', 0, 0.056, 0.048, 0.056, 0.06, 0.04],
      ['tc', 'collar', 0, 0.088, -0.014, 0.068 - 0.006 * f, 0.062, 0.064], ['bx', 'strap', -0.045, 0.005, 0.066, 0.032, 0.21, 0.024, 0.12, 0.18, -0.58],
      ['bx', 'metal', -0.072, 0.046, 0.078, 0.036, 0.02, 0.014, 0.12, 0.18, -0.58], ['tc', 'skin', 0, 0.125, -0.006, 0.046 - 0.008 * f, 0.095, 0.046 - 0.007 * f],
      ['sp', 'skin', 0, 0.278, -0.006, 0.082 - 0.004 * f, 0.092, 0.094], ['sp', 'skin', 0, 0.228, 0.014, (0.074 - 0.006 * f) * jw, 0.074, 0.078],
      ['sp', 'skin', 0, 0.156, 0.054, (0.03 - 0.005 * f) * jw, 0.028, 0.034], ['sp', 'skin', 0, 0.275, 0.072, 0.062 - 0.004 * f, 0.016 - 0.002 * f, 0.024],
      ['tc', 'skin', 0, 0.237, 0.089, 0.01, 0.036, 0.014, -0.24], ['sp', 'skin', 0, 0.22, 0.098, 0.013 - 0.002 * f, 0.011, 0.014],
      ['sp', 'lip', 0, 0.193, 0.083, 0.022 - 0.002 * f, 0.005 + 0.001 * f, 0.009], ['sp', 'lip', 0, 0.186, 0.082, 0.019 - 0.002 * f, 0.0055 + 0.001 * f, 0.009]
    ];
    for (const r of center) part(...r);

    const pairs = [
      ['sp', 'top', 0.155 - 0.018 * f, 0.018, -0.015, 0.072 - 0.008 * f, 0.068, 0.078], ['cy', 'top', 0.175 - 0.02 * f, -0.055, -0.015, 0.052, 0.14, 0.056],
      ['bx', 'collar', 0.056, 0.066, 0.048, 0.036, 0.078, 0.022, 0.18, 0.42, -0.28], ['sp', 'skin', 0.052, 0.078, 0.042, 0.042, 0.013, 0.016, 0, 0, -0.18],
      ['sp', 'skin', (0.042 - 0.007 * f) * jw, 0.182, 0.016, 0.034 - 0.004 * f, 0.04, 0.046], ['sp', 'skin', 0.05 - 0.003 * f, 0.224, 0.058, 0.028, 0.022, 0.024],
      ['sp', 'skin', 0.08 - 0.004 * f, 0.242, -0.004, 0.015, 0.03, 0.02, 0, 0.2], ['sp', 'skin', 0.01, 0.217, 0.09, 0.008, 0.006, 0.008],
      ['sp', 'skinDark', 0.031, 0.252, 0.07, 0.022, 0.016, 0.014], ['sp', 'sclera', 0.03, 0.252, 0.076, 0.0135, 0.0105, 0.0105],
      ['sp', 'iris', 0.03, 0.252, 0.0845, 0.0072, 0.0072, 0.004], ['sp', 'pupil', 0.03, 0.252, 0.0875, 0.0038, 0.0038, 0.0025],
      ['bx', 'pupil', 0.03, 0.261, 0.083, 0.026, 0.004 + 0.0016 * f, 0.008, 0, 0, -0.06],
      ['bx', 'hair', 0.031, 0.273, 0.088, 0.03, 0.0068 - 0.0016 * f, 0.009, 0.05, 0.16, sp.brow ? 0.12 : 0.03]
    ];
    for (const s of [-1, 1]) {
      for (const [g, m, x, y, z, sx, sy, sz, rx = 0, ry = 0, rz = 0] of pairs) part(g, m, s * x, y, z, sx, sy, sz, rx, s * ry, s * rz);
      part('sp', 'glint', s * 0.03 - 0.0028, 0.2548, 0.0895, 0.002, 0.002, 0.0015);
      if (sp.vest) part('bx', 'collar', s * 0.076, -0.005, 0.052, 0.068, 0.132, 0.052);
    }
    for (const r of (HAIR_PARTS[sp.hairStyle] || HAIR_PARTS.short)) part(...r);
    for (const r of (FACIAL_PARTS[sp.facial] || [])) part(...r);
    bustRoot.rotation.set(0, sp.yaw, 0);
  }

  function fillGrad(grad, stops) {
    for (const [o, c] of stops) grad.addColorStop(o, c);
    outCtx.fillStyle = grad; outCtx.fillRect(0, 0, SIZE, SIZE);
  }

  function compositeToDataUrl() {
    if (!ensureCanvases()) return '';
    fillGrad(outCtx.createLinearGradient(0, 0, 0, SIZE), [[0, '#28312b'], [0.55, '#192023'], [1, '#0d1114']]);
    fillGrad(outCtx.createRadialGradient(64, 54, 6, 64, 58, 74), [[0, 'rgba(116,134,124,0.28)'], [1, 'rgba(10,13,16,0)']]);
    fillGrad(outCtx.createLinearGradient(0, 0, 108, 118), [[0, 'rgba(222,206,174,0.14)'], [0.4, 'rgba(195,184,156,0.05)'], [0.75, 'rgba(0,0,0,0)']]);

    const dst = imgData.data;
    for (let y = 0; y < SIZE; y++) {
      const sr = (SIZE - 1 - y) * SIZE * 4, dr = y * SIZE * 4;
      for (let x = 0; x < SIZE * 4; x += 4) {
        const a = pxBuf[sr + x + 3];
        dst[dr + x] = a ? SRGB_LUT[pxBuf[sr + x]] : 0;
        dst[dr + x + 1] = a ? SRGB_LUT[pxBuf[sr + x + 1]] : 0;
        dst[dr + x + 2] = a ? SRGB_LUT[pxBuf[sr + x + 2]] : 0;
        dst[dr + x + 3] = a;
      }
    }
    bustCtx.putImageData(imgData, 0, 0); outCtx.drawImage(bustCanvas, 0, 0);
    fillGrad(outCtx.createRadialGradient(64, 58, 34, 64, 64, 92), [[0, 'rgba(0,0,0,0)'], [0.68, 'rgba(7,9,11,0.22)'], [1, 'rgba(4,6,8,0.62)']]);
    fillGrad(outCtx.createLinearGradient(0, 96, 0, SIZE), [[0, 'rgba(4,6,8,0)'], [1, 'rgba(4,6,8,0.44)']]);
    return outCanvas.toDataURL('image/png');
  }

  function findActorVisual(unit) {
    if (!unit || !vp) return null;
    if (unit.id === 0 || unit.isLeader) return vp.playerVisual || null;
    return (vp.realSquad && vp.realSquad.get(unit.id)) || null;
  }

  function countActorGarments(vis) {
    let n = 0;
    if (!vis || !vis.root) return 0;
    vis.root.traverse(o => { if (o.userData && o.userData.isGarment) n++; });
    return n;
  }

  function tryBuildRealUmaBust(unit, sp) {
    const vis = findActorVisual(unit);
    if (!vis || !vis.root) return false;
    vis.root.updateMatrixWorld(true);
    const rootInv = vis.root.matrixWorld.clone().invert();
    const meshes = [];
    vis.root.traverse(o => { if (o.isSkinnedMesh && o.geometry) meshes.push(o); });
    if (!meshes.length) return false;

    const grp = new THREE.Group();
    const tmpBox = new THREE.Box3();
    let bodyBox = null;
    for (const sm of meshes) {
      const m = new THREE.Mesh(sm.geometry, sm.material);
      const rel = rootInv.clone().multiply(sm.matrixWorld);
      m.applyMatrix4(rel);
      tmpBox.setFromObject(m);
      const mSz = tmpBox.getSize(new THREE.Vector3());
      if (mSz.z > mSz.y * 1.35) m.rotateX(-Math.PI * 0.5);
      grp.add(m);
      if (!sm.userData?.isGarment) {
        tmpBox.setFromObject(m);
        if (!tmpBox.isEmpty()) bodyBox = tmpBox.clone();
      }
    }
    const refBox = bodyBox && !bodyBox.isEmpty() ? bodyBox : new THREE.Box3().setFromObject(grp);
    const sz = refBox.getSize(new THREE.Vector3());
    if (sz.y < 0.0005) return false;
    const normScale = 1.72 / sz.y;
    const ctr = refBox.getCenter(new THREE.Vector3());
    grp.scale.setScalar(normScale);
    const headY = (refBox.max.y - sz.y * 0.115) * normScale;
    grp.position.set(-ctr.x * normScale, 0.18 - headY, -ctr.z * normScale);
    while (bustRoot.children.length) bustRoot.remove(bustRoot.children[0]);
    bustRoot.add(grp);
    const hasHat = meshes.some(sm => sm.userData?.slot === 'Helmet');
    if (!hasHat && sp.hairStyle !== 'buzz') {
      mats.hair.color.setHex(sp.hair);
      for (const r of (HAIR_PARTS[sp.hairStyle] || HAIR_PARTS.short)) part(...r);
    }
    bustRoot.rotation.set(0, sp.yaw * 1.1, 0);
    return true;
  }

  function renderUnitNow(unit, key) {
    if (disposed || !renderer) return '';
    busy = true;
    const prevTarget = renderer.getRenderTarget(), prevClear = new THREE.Color();
    const gotClear = renderer.getClearColor(prevClear);
    const savedClear = gotClear && gotClear.isColor ? gotClear : prevClear;
    const prevAlpha = renderer.getClearAlpha(), prevTone = renderer.toneMapping;
    const hasShadow = Boolean(renderer.shadowMap), prevShadowAuto = hasShadow ? renderer.shadowMap.autoUpdate : false;
    try {
      const sp = resolveSpec(unit);
      if (!tryBuildRealUmaBust(unit, sp)) buildBust(sp);
      if (hasShadow) renderer.shadowMap.autoUpdate = false;
      if (THREE.ACESFilmicToneMapping !== undefined) renderer.toneMapping = THREE.ACESFilmicToneMapping;
      renderer.setRenderTarget(rt); renderer.setClearColor(0x000000, 0); renderer.clear(true, true, false);
      renderer.render(studioScene, studioCam);
      renderer.readRenderTargetPixels(rt, 0, 0, SIZE, SIZE, pxBuf);
      const url = compositeToDataUrl();
      if (url) { cache.set(key, url); renderCount++; }
      return url;
    } finally {
      renderer.setRenderTarget(prevTarget); renderer.setClearColor(savedClear, prevAlpha);
      renderer.toneMapping = prevTone;
      if (hasShadow) renderer.shadowMap.autoUpdate = prevShadowAuto;
      busy = false;
    }
  }

  function getPortraitUrl(unit, onReady) {
    if (disposed || !renderer) return '';
    const vis = findActorVisual(unit);
    const readyTag = vis && vis.anim && vis.anim.isRigged && vis.anim.isRigged() ? `uma${countActorGarments(vis)}` : 'fb';
    const key = unitKey(unit) + '|' + readyTag;
    if (cache.has(key)) return cache.get(key);
    if (busy) {
      Promise.resolve().then(() => {
        if (disposed) return;
        const url = cache.has(key) ? cache.get(key) : renderUnitNow(unit, key);
        if (url && typeof onReady === 'function') onReady(url);
      });
      return '';
    }
    const url = renderUnitNow(unit, key);
    if (url && typeof onReady === 'function') onReady(url);
    return url;
  }

  function warmRoster(units, onUpdate) {
    if (disposed || !renderer || !Array.isArray(units)) return;
    let baked = 0;
    for (let i = 0; i < Math.min(8, units.length); i++) if (units[i] && !cache.has(unitKey(units[i])) && getPortraitUrl(units[i])) baked++;
    if (baked > 0 && typeof onUpdate === 'function') onUpdate();
  }

  function dispose() {
    if (disposed) return;
    disposed = true;
    while (bustRoot.children.length) bustRoot.remove(bustRoot.children[0]);
    studioScene.remove(bustRoot, keyLight, rimLight, fillLight);
    rt.dispose();
    Object.values(geos).forEach(g => g.dispose());
    Object.values(mats).forEach(m => m.dispose());
    cache.clear(); outCanvas = outCtx = bustCanvas = bustCtx = imgData = null;
  }

  return { getPortraitUrl, warmRoster, getStats: () => ({ cached: cache.size, rendered: renderCount }), dispose };
}
