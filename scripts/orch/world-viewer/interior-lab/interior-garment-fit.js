/* interior-garment-fit.js - Clean indexBuffer body-skin & base-underwear triangle culling
   for dressed UMA NPCs, seated shirt-over-thigh clearance (preventing jacket-through-trouser
   poke-through), and relaxed supine female chest gravity drape for Zombera Interior Lab. */

const LONG_SLEEVE = new Set([
  'High_Collared_Jacket', 'Denim_Jacket', 'Long_shirt', 'Plaid_Jacket', 'Brown_Leather_Jacket'
]);

export function cullCoveredBodySkinTriangles(THREE, rig, outfit, posture = 'standing', sex = 'male') {
  if (!THREE || !rig || !outfit) return 0;
  const hasChest = Boolean(outfit.Chest), hasLegs = Boolean(outfit.Legs), hasFeet = Boolean(outfit.Feet);
  const longSleeve = hasChest && LONG_SLEEVE.has(outfit.Chest);
  const longPants = hasLegs && outfit.Legs !== 'Gym_Shorts';

  const covered = new Set();
  if (hasChest) {
    ['Hips', 'LowerBack', 'LowerBackAdjust', 'LowerBackBelly', 'Spine', 'SpineAdjust', 'Spine1', 'Spine1Adjust', 'Spine2',
      'LeftShoulder', 'LeftShoulderAdjust', 'RightShoulder', 'RightShoulderAdjust',
      'LeftOuterBreast', 'RightOuterBreast', 'LeftInnerBreast', 'RightInnerBreast', 'LeftTrapezius', 'RightTrapezius']
      .forEach(b => covered.add(b));
  }
  if (longSleeve) {
    ['LeftArm', 'LeftArmAdjust', 'RightArm', 'RightArmAdjust',
      'LeftForeArm', 'LeftForeArmAdjust', 'RightForeArm', 'RightForeArmAdjust'].forEach(b => covered.add(b));
  }
  if (hasLegs) {
    ['Hips', 'LowerBack', 'LowerBackAdjust', 'LowerBackBelly',
      'LeftUpLeg', 'LeftUpLegAdjust', 'RightUpLeg', 'RightUpLegAdjust'].forEach(b => covered.add(b));
  }
  if (longPants) {
    ['LeftLeg', 'LeftLegAdjust', 'RightLeg', 'RightLegAdjust'].forEach(b => covered.add(b));
  }
  let culledTris = 0;

  rig.traverse(n => {
    if (!n.isSkinnedMesh || !n.geometry?.attributes?.position) return;

    if (!n.userData?.isGarment) {
      const matName = String((Array.isArray(n.material) ? n.material[0]?.name : n.material?.name) || '').toLowerCase();
      if (longPants && matName.includes('bottom')) { n.visible = false; return; }
      if (hasFeet && matName.includes('shoe')) { n.visible = false; return; }
      if (!n.skeleton?.bones || !n.geometry.attributes.skinIndex) return;
      const isBaseBody = matName.includes('top') || matName.includes('skin') || matName.includes('bottom');
      if (!isBaseBody) return;

      const geo = n.geometry.clone(), pos = geo.attributes.position;
      const sIdx = geo.attributes.skinIndex, sWgt = geo.attributes.skinWeight;
      const covIdx = new Set(), whIdx = new Set();
      n.skeleton.bones.forEach((b, bi) => {
        const bn = b?.name || '';
        if (covered.has(bn)) covIdx.add(bi);
        if (bn.includes('ForeArmTwist') || bn.includes('Hand')) whIdx.add(bi);
      });
      const wOf = (i, set) =>
        (set.has(sIdx.getX(i)) ? sWgt.getX(i) : 0) +
        (set.has(sIdx.getY(i)) ? sWgt.getY(i) : 0) +
        (set.has(sIdx.getZ(i)) ? sWgt.getZ(i) : 0) +
        (set.has(sIdx.getW(i)) ? sWgt.getW(i) : 0);

      const idxAttr = geo.getIndex();
      const triCount = idxAttr ? (idxAttr.count / 3) : Math.floor(pos.count / 3);
      const keep = [];
      for (let t = 0; t < triCount; t++) {
        const a = idxAttr ? idxAttr.getX(t * 3) : t * 3;
        const b = idxAttr ? idxAttr.getX(t * 3 + 1) : t * 3 + 1;
        const c = idxAttr ? idxAttr.getX(t * 3 + 2) : t * 3 + 2;
        const avgCov = (wOf(a, covIdx) + wOf(b, covIdx) + wOf(c, covIdx)) / 3;
        const maxWh = Math.max(wOf(a, whIdx), wOf(b, whIdx), wOf(c, whIdx));
        if (maxWh >= 0.20 || avgCov < 0.42) keep.push(a, b, c);
        else culledTris++;
      }
      if (!keep.length) { n.visible = false; return; }
      if (keep.length < triCount * 3) {
        geo.clearGroups();
        geo.setIndex(new THREE.BufferAttribute(pos.count > 65535 ? new Uint32Array(keep) : new Uint16Array(keep), 1));
        n.geometry = geo;
      }
      return;
    }

    if (n.userData?.slot === 'Chest') {
      const isSeated = posture === 'seated_desk' || posture === 'seated_tv' || posture === 'seated_eat';
      const isSupineF = posture === 'supine' && sex === 'female';
      if (!isSeated && !isSupineF) return;

      const geo = n.geometry.clone(), pos = geo.attributes.position;
      let minY = Infinity, maxY = -Infinity, sumX = 0, sumZ = 0, maxChestZ = -Infinity;
      for (let i = 0; i < pos.count; i++) {
        const y = pos.getY(i);
        if (y < minY) minY = y;
        if (y > maxY) maxY = y;
        sumX += pos.getX(i);
        sumZ += pos.getZ(i);
      }
      const span = maxY - minY;
      if (!isFinite(span) || span < 1e-3) return;
      const unit = span > 10 ? 100 : 1;
      const cx = sumX / pos.count, cz = sumZ / pos.count;

      if (isSupineF) {
        for (let i = 0; i < pos.count; i++) {
          const y = pos.getY(i), z = pos.getZ(i);
          if (y >= minY + span * 0.36 && y <= minY + span * 0.80 && z > maxChestZ) maxChestZ = z;
        }
      }
      for (let i = 0; i < pos.count; i++) {
        let x = pos.getX(i), y = pos.getY(i), z = pos.getZ(i);
        // Keep seated jacket/shirt hem cleanly ABOVE & OUTSIDE seated thighs (zero blue-through-tan poke-through!)
        if (isSeated && y <= minY + 0.11 * unit && z > cz - 0.01 * unit) {
          const t = Math.max(0, 1 - (y - minY) / (0.11 * unit));
          const dx = x - cx, dz = z - cz, r = Math.hypot(dx, dz) || 1;
          x += (dx / r) * 0.012 * unit * t;
          y += 0.024 * unit * t;
          z += 0.014 * unit * t;
        }
        // Relax rigid standing bust peak gently downward with gravity onto supine ribcage (-Z -> -Y after -90 X pitch)
        if (isSupineF && isFinite(maxChestZ) && y >= minY + span * 0.32 && y <= minY + span * 0.84 && z > cz + 0.03 * unit) {
          const uY = (y - (minY + span * 0.56)) / (span * 0.26);
          const bellY = Math.max(0, Math.cos(Math.min(1, Math.abs(uY)) * Math.PI * 0.5));
          const zFrac = Math.max(0, (z - (cz + 0.03 * unit)) / Math.max(0.01 * unit, maxChestZ - (cz + 0.03 * unit)));
          z -= 0.034 * unit * bellY * bellY * Math.pow(zFrac, 0.75);
        }
        pos.setXYZ(i, x, y, z);
      }
      pos.needsUpdate = true;
      geo.computeVertexNormals();
      n.geometry = geo;
    }
  });
  return culledTris;
}

export function dressShopCheckoutCounter(THREE, counterObj, tpl) {
  if (!THREE || !counterObj) return;
  counterObj.updateMatrixWorld(true);
  const box = new THREE.Box3().setFromObject(counterObj);
  const sx = box.max.x - box.min.x, sz = box.max.z - box.min.z;
  const cx = (box.min.x + box.max.x) * 0.5, cz = (box.min.z + box.max.z) * 0.5;
  const topY = Number(tpl?.surfaces?.flatTopY ?? box.max.y);
  if (!isFinite(sx) || sx < 0.4 || !isFinite(sz) || sz < 0.3 || topY < 0.4) return;

  // 1. Strip exposed office-desk metal legs & floating modesty panel below tabletop slab (keep exact tabletop & flatTopY!)
  const keepMinY = topY - 0.11;
  const tv = new THREE.Vector3();
  counterObj.traverse(n => {
    if (!n.isMesh || !n.geometry?.attributes?.position) return;
    const geo = n.geometry.clone(), pos = geo.attributes.position, idx = geo.getIndex();
    const triCount = idx ? Math.floor(idx.count / 3) : Math.floor(pos.count / 3);
    const groups = geo.groups?.length ? geo.groups : [{ start: 0, count: triCount * 3, materialIndex: 0 }];
    const wy = i => tv.fromBufferAttribute(pos, i).applyMatrix4(n.matrixWorld).y;
    const newIdx = [], newGroups = [];
    for (const g of groups) {
      const startOut = newIdx.length, end = Math.min(triCount * 3, g.start + g.count);
      for (let k = g.start; k + 2 < end; k += 3) {
        const a = idx ? idx.getX(k) : k, b = idx ? idx.getX(k + 1) : k + 1, c = idx ? idx.getX(k + 2) : k + 2;
        if (Math.min(wy(a), wy(b), wy(c)) >= keepMinY) newIdx.push(a, b, c);
      }
      if (newIdx.length > startOut) newGroups.push({ start: startOut, count: newIdx.length - startOut, materialIndex: g.materialIndex });
    }
    if (!newIdx.length) { n.visible = false; return; }
    geo.clearGroups();
    for (const ng of newGroups) geo.addGroup(ng.start, ng.count, ng.materialIndex);
    geo.setIndex(new THREE.BufferAttribute(pos.count > 65535 ? new Uint32Array(newIdx) : new Uint16Array(newIdx), 1));
    n.geometry = geo;
  });

  // 2. Build full-depth warm honey-oak retail cabinet carcass + dark recessed 8 cm toe kick strictly inside footprint
  const grp = new THREE.Group();
  grp.name = 'shop-checkout-retail-base';
  const woodMat = new THREE.MeshStandardMaterial({ color: 0xc2864e, roughness: 0.66, metalness: 0.04 });
  const trimMat = new THREE.MeshStandardMaterial({ color: 0x9b6535, roughness: 0.72, metalness: 0.04 });
  const kickMat = new THREE.MeshStandardMaterial({ color: 0x262930, roughness: 0.86, metalness: 0.06 });

  const kickH = 0.082, cabW = sx - 0.120, cabD = sz - 0.160, cabH = Math.max(0.20, topY - 0.036 - kickH);
  const carcass = new THREE.Mesh(new THREE.BoxGeometry(cabW, cabH, cabD), woodMat);
  carcass.position.set(cx, kickH + cabH * 0.5, cz);
  carcass.castShadow = true; carcass.receiveShadow = true;
  grp.add(carcass);

  const kick = new THREE.Mesh(new THREE.BoxGeometry(Math.max(0.2, sx - 0.18), kickH, Math.max(0.2, sz - 0.22)), kickMat);
  kick.position.set(cx, kickH * 0.5, cz);
  kick.castShadow = true; kick.receiveShadow = true;
  grp.add(kick);

  // Subtle architectural shaker apron rail, bottom bead & vertical panel dividers on customer front (+Z) and ends (±X)
  const topRail = new THREE.Mesh(new THREE.BoxGeometry(cabW + 0.008, 0.034, cabD + 0.008), trimMat);
  topRail.position.set(cx, kickH + cabH - 0.017, cz);
  const botRail = new THREE.Mesh(new THREE.BoxGeometry(cabW + 0.008, 0.024, cabD + 0.008), trimMat);
  botRail.position.set(cx, kickH + 0.012, cz);
  grp.add(topRail, botRail);
  for (const fx of [-cabW * 0.24, cabW * 0.24]) {
    const seam = new THREE.Mesh(new THREE.BoxGeometry(0.014, cabH - 0.04, 0.008), trimMat);
    seam.position.set(cx + fx, kickH + cabH * 0.5, cz + cabD * 0.5 + 0.002);
    grp.add(seam);
  }
  for (const sxSign of [-1, 1]) {
    const endSeam = new THREE.Mesh(new THREE.BoxGeometry(0.008, cabH - 0.04, 0.014), trimMat);
    endSeam.position.set(cx + sxSign * (cabW * 0.5 + 0.002), kickH + cabH * 0.5, cz);
    grp.add(endSeam);
  }
  // Stage a colorful scanned cereal carton + chilled drink bottle neatly on the open right-hand oak staging workspace (0 overhang!)
  const boxM = new THREE.Mesh(new THREE.BoxGeometry(0.14, 0.20, 0.065), new THREE.MeshStandardMaterial({ color: 0x0284c7, roughness: 0.46 }));
  boxM.position.set(0.46, topY + 0.10, -0.04); boxM.rotation.y = -0.22; boxM.castShadow = boxM.receiveShadow = true;
  const bandM = new THREE.Mesh(new THREE.BoxGeometry(0.142, 0.055, 0.067), new THREE.MeshStandardMaterial({ color: 0xfacc15, roughness: 0.40 }));
  bandM.position.set(0.46, topY + 0.13, -0.04); bandM.rotation.y = -0.22;
  const btlM = new THREE.Mesh(new THREE.CylinderGeometry(0.032, 0.034, 0.19, 12), new THREE.MeshStandardMaterial({ color: 0x16a34a, roughness: 0.24, metalness: 0.12 }));
  btlM.position.set(0.55, topY + 0.095, 0.09); btlM.castShadow = true;
  grp.add(boxM, bandM, btlM);
  counterObj.add(grp);
}

export function dressMatteWovenSofa(THREE, sofaObj) {
  if (!THREE || !sofaObj || typeof document === 'undefined') return;
  const c = document.createElement('canvas'); c.width = 256; c.height = 256;
  const ctx = c.getContext('2d');
  ctx.fillStyle = '#c6c4be'; ctx.fillRect(0, 0, 256, 256);
  // Smooth isotropic non-directional linen micro-weave (eliminates FBX vertical cushion streaking!)
  for (let y = 0; y < 256; y += 2) {
    for (let x = 0; x < 256; x += 2) {
      const n = (((x * 37 + y * 17) ^ (x * 13 - y * 29)) & 15) - 7;
      const v = 196 + Math.round(n * 0.65);
      ctx.fillStyle = `rgb(${v},${v - 2},${v - 6})`;
      ctx.fillRect(x, y, 2, 2);
    }
  }
  const tex = new THREE.CanvasTexture(c);
  tex.wrapS = THREE.RepeatWrapping; tex.wrapT = THREE.RepeatWrapping; tex.repeat.set(6, 6);
  if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
  const fabMat = new THREE.MeshStandardMaterial({ map: tex, color: 0xffffff, roughness: 0.91, metalness: 0.0, normalMap: null, bumpMap: null });
  // Measure exact seat cushion top Y in sofa local space and sculpt a subtle 2.6 cm weight deflection + soft contact AO under the seated viewer!
  sofaObj.updateMatrixWorld(true);
  const invSofa = new THREE.Matrix4().copy(sofaObj.matrixWorld).invert(), tv = new THREE.Vector3();
  let seatTopY = 0.44, seatMaxZ = 0.40;
  sofaObj.traverse(n => {
    if (!n.isMesh || !n.geometry?.attributes?.position) return;
    const pos = n.geometry.attributes.position, step = Math.max(1, Math.floor(pos.count / 1200));
    for (let i = 0; i < pos.count; i += step) {
      tv.fromBufferAttribute(pos, i).applyMatrix4(n.matrixWorld).applyMatrix4(invSofa);
      if (Math.abs(tv.x) < 0.35 && tv.z > 0.02 && tv.y > 0.34 && tv.y < 0.54) { if (tv.y > seatTopY) seatTopY = tv.y; if (tv.z > seatMaxZ) seatMaxZ = tv.z; }
    }
  });
  sofaObj.traverse(n => {
    if (!n.isMesh || !n.material) return;
    const ms = Array.isArray(n.material) ? n.material : [n.material];
    const next = ms.map(m => (m?.color && m.color.r < 0.24 && m.color.g < 0.24 && m.color.b < 0.24) ? m : fabMat);
    n.material = Array.isArray(n.material) ? next : next[0];
    if (!n.geometry?.attributes?.position) return;
    const geo = n.geometry.clone(), pos = geo.attributes.position, toLocal = new THREE.Matrix4().multiplyMatrices(invSofa, n.matrixWorld), backLocal = toLocal.clone().invert();
    let moved = false;
    for (let i = 0; i < pos.count; i++) {
      tv.fromBufferAttribute(pos, i).applyMatrix4(toLocal);
      if (tv.y > seatTopY - 0.14 && tv.y < seatTopY + 0.05 && Math.abs(tv.x) < 0.42 && tv.z > -0.18) {
        const dz = tv.z - (seatMaxZ - 0.26), w = Math.exp(-(tv.x * tv.x / 0.055 + dz * dz / 0.048));
        if (w > 0.02) { tv.y -= 0.026 * w; tv.applyMatrix4(backLocal); pos.setXYZ(i, tv.x, tv.y, tv.z); moved = true; }
      }
    }
    if (moved) { pos.needsUpdate = true; geo.computeVertexNormals(); n.geometry = geo; }
  });
  const aoC = document.createElement('canvas'); aoC.width = 128; aoC.height = 128;
  const actx = aoC.getContext('2d'), ag = actx.createRadialGradient(64, 64, 6, 64, 64, 60);
  ag.addColorStop(0.0, 'rgba(30, 34, 42, 0.34)'); ag.addColorStop(0.55, 'rgba(38, 42, 50, 0.16)'); ag.addColorStop(1.0, 'rgba(38, 42, 50, 0.0)');
  actx.fillStyle = ag; actx.fillRect(0, 0, 128, 128);
  const aoMesh = new THREE.Mesh(new THREE.PlaneGeometry(0.52, 0.46), new THREE.MeshBasicMaterial({ map: new THREE.CanvasTexture(aoC), transparent: true, depthWrite: false, polygonOffset: true, polygonOffsetFactor: -1 }));
  aoMesh.rotation.x = -Math.PI * 0.5; aoMesh.position.set(0, seatTopY - 0.018, seatMaxZ - 0.26); aoMesh.name = 'sofa-seat-contact-ao'; sofaObj.add(aoMesh);
}

export function makeExamWindowBlindTexture(THREE) {
  if (!THREE || typeof document === 'undefined') return null;
  const c = document.createElement('canvas'); c.width = 256; c.height = 256; const ctx = c.getContext('2d');
  ctx.fillStyle = '#8e9ca9'; ctx.fillRect(0, 0, 256, 256);
  for (let y = 0; y < 256; y += 16) { ctx.fillStyle = 'rgba(220, 232, 242, 0.14)'; ctx.fillRect(0, y, 256, 3); ctx.fillStyle = 'rgba(56, 70, 86, 0.24)'; ctx.fillRect(0, y + 13, 256, 3); }
  const tex = new THREE.CanvasTexture(c);
  tex.wrapS = THREE.RepeatWrapping; tex.wrapT = THREE.RepeatWrapping;
  if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;
  return tex;
}

export function dressClerkRegisterScreen(THREE, regObj, tpl) {
  if (!THREE || !regObj || typeof document === 'undefined') return;
  regObj.updateMatrixWorld(true);
  const box = new THREE.Box3().setFromObject(regObj);
  const H = Math.max(0.20, box.max.y - box.min.y);
  const minBandY = box.min.y + H * 0.46;
  const tv = new THREE.Vector3();
  let dMinX = Infinity, dMaxX = -Infinity, dMinY = Infinity, dMaxY = -Infinity;
  let zTopSum = 0, zTopN = 0, zBotSum = 0, zBotN = 0;
  // Measure upper upright display bezel in local space (+Z faces clerk after localYawDeg=152!)
  regObj.traverse(n => {
    if (!n.isMesh || !n.geometry?.attributes?.position) return;
    const pos = n.geometry.attributes.position, step = Math.max(1, Math.floor(pos.count / 1000));
    for (let i = 0; i < pos.count; i += step) {
      tv.fromBufferAttribute(pos, i).applyMatrix4(n.matrixWorld);
      if (tv.y < minBandY) continue;
      if (tv.x < dMinX) dMinX = tv.x; if (tv.x > dMaxX) dMaxX = tv.x;
      if (tv.y < dMinY) dMinY = tv.y; if (tv.y > dMaxY) dMaxY = tv.y;
    }
  });
  if (!isFinite(dMinX)) return;
  const scrH = Math.max(0.15, Math.min(0.24, dMaxY - dMinY));
  const scrW = Math.max(0.20, Math.min(0.32, dMaxX - dMinX));
  const cx = (dMinX + dMaxX) * 0.5, cy = (dMinY + dMaxY) * 0.5;
  regObj.traverse(n => {
    if (!n.isMesh || !n.geometry?.attributes?.position) return;
    const pos = n.geometry.attributes.position, step = Math.max(1, Math.floor(pos.count / 1000));
    for (let i = 0; i < pos.count; i += step) {
      tv.fromBufferAttribute(pos, i).applyMatrix4(n.matrixWorld);
      if (tv.y < minBandY || Math.abs(tv.x - cx) > scrW * 0.42) continue;
      if (tv.y >= dMaxY - scrH * 0.28) { zTopSum = Math.max(zTopSum, tv.z); zTopN = 1; }
      if (tv.y <= dMinY + scrH * 0.28) { zBotSum = Math.max(zBotSum, tv.z); zBotN = 1; }
    }
    // Clean any speckled grey panel material on the FBX chassis into smooth matte charcoal
    const ms = Array.isArray(n.material) ? n.material : (n.material ? [n.material] : []);
    for (const m of ms) {
      if (m?.map) { m.map = null; m.color?.setHex(0x222834); m.roughness = 0.72; m.metalness = 0.12; m.needsUpdate = true; }
    }
  });
  const zTop = zTopN ? zTopSum : box.max.z * 0.35, zBot = zBotN ? zBotSum : box.max.z * 0.55;
  const cz = (zTop + zBot) * 0.5;
  const tiltX = -Math.max(0.20, Math.min(0.50, Math.atan2(Math.max(0.02, zBot - zTop), Math.max(0.08, scrH))));

  // Crisp backlit dark-navy clerk POS register UI canvas (zero grey/black speckle!)
  const c = document.createElement('canvas'); c.width = 512; c.height = 384;
  const ctx = c.getContext('2d');
  ctx.fillStyle = '#0b1626'; ctx.fillRect(0, 0, 512, 384);
  ctx.fillStyle = '#132740'; ctx.fillRect(0, 0, 512, 54);
  ctx.fillStyle = '#38bdf8'; ctx.font = 'bold 26px "Segoe UI", sans-serif'; ctx.fillText('CHECKOUT POS #01', 20, 36);
  ctx.fillStyle = '#94a3b8'; ctx.font = '20px Consolas, monospace';
  ctx.fillText('1x SPARK COLA 330ml      $2.49', 22, 102);
  ctx.fillText('1x ARTISAN LOAF          $4.80', 22, 138);
  ctx.fillText('1x FRESH MILK 1L         $3.20', 22, 174);
  ctx.fillStyle = '#1e3a5f'; ctx.fillRect(20, 198, 472, 3);
  ctx.fillStyle = '#f8fafc'; ctx.font = 'bold 30px "Segoe UI", sans-serif';
  ctx.fillText('TOTAL DUE', 22, 244); ctx.fillStyle = '#34d399'; ctx.fillText('$10.49', 368, 244);
  ctx.fillStyle = '#0d9488'; ctx.fillRect(24, 274, 290, 82);
  ctx.fillStyle = '#ffffff'; ctx.font = 'bold 30px "Segoe UI", sans-serif'; ctx.fillText('PAY / TAP CARD', 44, 326);
  ctx.fillStyle = '#334155'; ctx.fillRect(330, 274, 158, 82);
  ctx.fillStyle = '#cbd5e1'; ctx.font = 'bold 24px "Segoe UI", sans-serif'; ctx.fillText('RECEIPT', 356, 324);
  const tex = new THREE.CanvasTexture(c);
  if (THREE.SRGBColorSpace) tex.colorSpace = THREE.SRGBColorSpace;

  const panelGrp = new THREE.Group(); panelGrp.name = 'clerk-pos-register-ui';
  panelGrp.position.set(cx, cy, cz + 0.012);
  panelGrp.rotation.x = tiltX;
  const bezel = new THREE.Mesh(
    new THREE.BoxGeometry(scrW + 0.022, scrH + 0.022, 0.016),
    new THREE.MeshStandardMaterial({ color: 0x1b212c, roughness: 0.56, metalness: 0.22 })
  );
  const screen = new THREE.Mesh(
    new THREE.PlaneGeometry(scrW, scrH),
    new THREE.MeshStandardMaterial({ map: tex, emissive: 0x0f2942, emissiveMap: tex, emissiveIntensity: 0.55, roughness: 0.24, metalness: 0.06 })
  );
  screen.position.z = 0.009;
  panelGrp.add(bezel, screen);
  regObj.add(panelGrp);
  // Exact touch point right on the glowing teal PAY / TAP button face in regObj local coordinates!
  const touchLocal = new THREE.Vector3(-scrW * 0.06, -scrH * 0.14, 0.012);
  panelGrp.updateMatrix();
  touchLocal.applyMatrix4(panelGrp.matrix);
  regObj.userData.clerkScreenLocal = touchLocal;
}

function flattenOpenFingers(rig, side, findBoneFn, a1, a2, a3, thumb = true) {
  for (let i = 1; i <= 4; i++) {
    const b1 = findBoneFn(rig, `${side}HandFinger0${i}_01`), b2 = findBoneFn(rig, `${side}HandFinger0${i}_02`), b3 = findBoneFn(rig, `${side}HandFinger0${i}_03`);
    if (b1) { b1.quaternion.identity(); b1.rotateX(a1); }
    if (b2) { b2.quaternion.identity(); b2.rotateX(a2); }
    if (b3) { b3.quaternion.identity(); b3.rotateX(a3); }
  }
  if (!thumb) return;
  const t1 = findBoneFn(rig, `${side}HandFinger05_01`), t2 = findBoneFn(rig, `${side}HandFinger05_02`);
  if (t1) { t1.quaternion.identity(); t1.rotateX(0.05); }
  if (t2) { t2.quaternion.identity(); t2.rotateX(0.05); }
}

export function solveClerkRegisterTouchClosedLoop(THREE, rig, regProp, anchor, solveArmIkFn, findBoneFn) {
  if (!regProp?.object || !anchor || !solveArmIkFn || !findBoneFn) return;
  regProp.object.updateMatrixWorld(true);
  const regBox = new THREE.Box3().setFromObject(regProp.object);
  const counterTopY = regBox.min.y;
  const yaw = anchor.yaw;
  const fwd = new THREE.Vector3(Math.sin(yaw), 0, Math.cos(yaw));
  const right = new THREE.Vector3(-Math.cos(yaw), 0, Math.sin(yaw));
  const down = new THREE.Vector3(0, -1, 0);

  // Natural attentive retail lean (-0.10 Spine) so shoulder comfortably reaches 0.92 m oak countertop with a bent elbow!
  const rotW = (bName, angle) => {
    const b = findBoneFn(rig, bName); if (!b?.parent) return;
    rig.updateMatrixWorld(true);
    const qD = new THREE.Quaternion().setFromAxisAngle(right, angle);
    const curW = b.getWorldQuaternion(new THREE.Quaternion());
    const parW = b.parent.getWorldQuaternion(new THREE.Quaternion());
    b.quaternion.copy(parW.invert().multiply(qD.multiply(curW)));
  };
  rotW('Spine', -0.17); rotW('Spine1', -0.08);
  rig.updateMatrixWorld(true);

  // Rest clerk's right forearm & relaxed open palm squarely FLAT on her side of the warm oak countertop (y = counterTopY + 0.016 m)!
  const bRA = findBoneFn(rig, 'RightArm');
  if (!bRA) return;
  const pRA = bRA.getWorldPosition(new THREE.Vector3());
  // Anchor wrist 5 cm strictly INSIDE clerk's oak countertop edge (open palm & fingers spread 5..20 cm onto oak, 97% reach = bent elbow!)
  const halfD = Number(anchor.hostSize?.z || 0.80) * 0.5;
  const counterBackZ = (anchor.hostCenterZ ?? regBox.min.z) - fwd.z * halfD;
  const palmZ = counterBackZ + fwd.z * 0.05;
  const palmX = pRA.x - right.x * 0.05;
  const palmTarget = new THREE.Vector3(palmX, counterTopY + 0.016, palmZ);
  const hintR = down.clone().multiplyScalar(0.76).addScaledVector(right, 0.56).addScaledVector(fwd, -0.26);
  const flatHand = fwd.clone().multiplyScalar(0.94).addScaledVector(down, 0.10).addScaledVector(right, -0.24);
  solveArmIkFn(THREE, rig, 'RightArm', 'RightForeArm', 'RightHand', 'RightHandFinger03_01', palmTarget, hintR, flatHand);
  rig.updateMatrixWorld(true);

  // Straight natural wrist & relaxed flat open fingers resting lightly on oak countertop (zero droop, zero fist!)
  flattenOpenFingers(rig, 'Right', findBoneFn, 0.06, 0.08, 0.04, true);
  flattenOpenFingers(rig, 'Left', findBoneFn, 0.12, 0.16, 0.10, false);
  const neck = findBoneFn(rig, 'Neck');
  if (neck) { neck.quaternion.identity(); neck.rotateX(-0.12); }
  rig.updateMatrixWorld(true);
}

export function smoothHospitalBedBlanket(THREE, bedObj, tpl, addStaticPillow = false) {
  if (!THREE || !bedObj) return;
  const mattY = Number(tpl?.surfaces?.mattressY || 0.56);
  const bedW = Number(tpl?.size?.x || 1.05), bedLen = Number(tpl?.size?.z || 2.31);
  bedObj.updateMatrixWorld(true);
  const invBed = new THREE.Matrix4().copy(bedObj.matrixWorld).invert();
  const bBox = new THREE.Box3(), tmpV = new THREE.Vector3(), jagged = [];
  bedObj.traverse(n => {
    if (!n.isMesh || !n.geometry?.attributes?.position || !n.material) return;
    const ms = Array.isArray(n.material) ? n.material : [n.material];
    if (!ms.some(m => m?.color && m.color.b > m.color.r + 0.05 && m.color.b > 0.14)) return;
    const p = n.geometry.attributes.position, lm = new THREE.Matrix4().multiplyMatrices(invBed, n.matrixWorld);
    for (let i = 0; i < p.count; i++) bBox.expandByPoint(tmpV.fromBufferAttribute(p, i).applyMatrix4(lm));
    jagged.push(n);
  });
  for (const n of jagged) if (n.parent) n.parent.remove(n);
  // Build C-inf smooth superellipsoid hospital-cornered cotton bedding (0 sharp triangles, 0 hanging spikes, exact mattY!)
  const makeSlab = (w, h, l, pExp, ripple) => {
    const g = new THREE.SphereGeometry(0.5, 48, 28), pos = g.attributes.position;
    for (let i = 0; i < pos.count; i++) {
      const sx = pos.getX(i) * 2, sy = pos.getY(i) * 2, sz = pos.getZ(i) * 2;
      const s = Math.pow(Math.pow(Math.abs(sx), pExp) + Math.pow(Math.abs(sy), pExp) + Math.pow(Math.abs(sz), pExp) + 1e-8, 1 / pExp);
      const ux = sx / s, uy = sy / s, uz = sz / s, tuck = 1 - Math.max(0, -uy) * 0.025;
      const fold = ripple && uy > 0.35 ? 0.0024 * Math.sin(ux * 3.1 + uz * 5.2) * Math.cos(uz * 2.6) * (1 - ux * ux * 0.72) : 0;
      pos.setXYZ(i, ux * w * 0.5 * tuck, uy * h * 0.5 + fold, uz * l * 0.5 * tuck);
    }
    g.computeVertexNormals(); return g;
  };
  const cx = bBox.isEmpty() ? 0 : Math.max(-0.04, Math.min(0.04, (bBox.min.x + bBox.max.x) * 0.5));
  const w = Math.min(bedW - 0.11, Math.max(0.84, bBox.isEmpty() ? bedW - 0.12 : (bBox.max.x - bBox.min.x - 0.02)));
  const zMin = Math.max(-(bedLen * 0.5 - 0.135), bBox.isEmpty() ? -(bedLen * 0.5 - 0.14) : bBox.min.z + 0.02);
  const zMax = Math.min(bedLen * 0.5 - 0.135, bBox.isEmpty() ? (bedLen * 0.5 - 0.14) : bBox.max.z - 0.02);
  const fullL = Math.max(1.75, zMax - zMin), drapeH = 0.132, splitZ = zMin + 0.42;
  let weaveTex = null;
  if (typeof document !== 'undefined') {
    const c = document.createElement('canvas'); c.width = 128; c.height = 128; const x = c.getContext('2d');
    x.fillStyle = '#274673'; x.fillRect(0, 0, 128, 128); x.fillStyle = 'rgba(255,255,255,0.045)';
    for (let k = 0; k < 128; k += 4) { x.fillRect(k, 0, 1, 128); x.fillRect(0, k, 128, 1); }
    weaveTex = new THREE.CanvasTexture(c); weaveTex.wrapS = weaveTex.wrapT = THREE.RepeatWrapping; weaveTex.repeat.set(6, 10);
    if (THREE.SRGBColorSpace) weaveTex.colorSpace = THREE.SRGBColorSpace;
  }
  const sheetMat = new THREE.MeshStandardMaterial({ color: 0xeef3f8, roughness: 0.90, metalness: 0.01 });
  const navyMat = new THREE.MeshStandardMaterial({ color: weaveTex ? 0xffffff : 0x274673, map: weaveTex, roughness: 0.91, metalness: 0.01 });
  const sheet = new THREE.Mesh(makeSlab(w - 0.012, drapeH - 0.008, fullL - 0.012, 8, false), sheetMat);
  sheet.name = 'exam-bed-fitted-sheet'; sheet.position.set(cx, mattY - drapeH * 0.5 - 0.003, (zMin + zMax) * 0.5);
  const blLen = Math.max(1.30, zMax - splitZ);
  const blanket = new THREE.Mesh(makeSlab(w, drapeH, blLen, 8, true), navyMat);
  blanket.name = 'exam-bed-smooth-blanket'; blanket.position.set(cx, mattY - drapeH * 0.5, splitZ + blLen * 0.5);
  const cuff = new THREE.Mesh(makeSlab(w + 0.006, 0.022, 0.095, 6, false), sheetMat);
  cuff.name = 'exam-bed-sheet-cuff'; cuff.position.set(cx, mattY - 0.006, splitZ + 0.032);
  for (const m of [sheet, blanket, cuff]) { m.castShadow = m.receiveShadow = true; bedObj.add(m); }
  if (addStaticPillow) {
    const pMesh = new THREE.Mesh(makeSlab(0.56, 0.064, 0.34, 4, false), new THREE.MeshStandardMaterial({ color: 0x7f9eb8, roughness: 0.56, metalness: 0.02 }));
    pMesh.name = 'exam-bed-clinical-pillow'; pMesh.position.set(cx, mattY + 0.028, -(bedLen * 0.5 - 0.38));
    pMesh.castShadow = pMesh.receiveShadow = true; bedObj.add(pMesh);
  }
}

export function solveDinerTableHands(THREE, rig, tblProp, anchor, solveArmIkFn, findBoneFn) {
  if (!tblProp?.object || !anchor || !solveArmIkFn || !findBoneFn) return;
  tblProp.object.updateMatrixWorld(true);
  const tBox = new THREE.Box3().setFromObject(tblProp.object);
  const topY = tBox.max.y, yaw = anchor.yaw;
  const fwd = new THREE.Vector3(Math.sin(yaw), 0, Math.cos(yaw));
  const right = new THREE.Vector3(-Math.cos(yaw), 0, Math.sin(yaw));
  const down = new THREE.Vector3(0, -1, 0);
  const bLA = findBoneFn(rig, 'LeftArm');
  if (!bLA) return;
  rig.updateMatrixWorld(true);
  const pLA = bLA.getWorldPosition(new THREE.Vector3());
  const tgtL = new THREE.Vector3(Math.max(tBox.min.x + 0.16, Math.min(tBox.max.x - 0.18, pLA.x + 0.04)), topY + 0.020, fwd.z >= 0 ? tBox.min.z + 0.16 : tBox.max.z - 0.16);
  const hintL = down.clone().multiplyScalar(0.68).addScaledVector(right, -0.62).addScaledVector(fwd, -0.25);
  const flatHand = fwd.clone().multiplyScalar(0.96).addScaledVector(down, 0.14).addScaledVector(right, 0.12);
  solveArmIkFn(THREE, rig, 'LeftArm', 'LeftForeArm', 'LeftHand', 'LeftHandFinger03_01', tgtL, hintL, flatHand);
  rig.updateMatrixWorld(true);
  flattenOpenFingers(rig, 'Left', findBoneFn, 0.06, 0.08, 0.04, true);
  rig.updateMatrixWorld(true);
}
