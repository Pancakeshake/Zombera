/* interior-room-dresser.js - Deterministic real-prop interior layout solver & hard
   geometric oracle evaluator for Zombera Interior Lab. Places verified FBX props using
   measured Box3 bounds against solid walls (clearing doors & stairs), pairs facing props,
   emits world-space InteractionAnchors, and evaluates all 5 hard geometric oracles. */

import { createSurfaceOverlayMesh } from './interior-screen-overlays.js';
import { dressOfficeBookcaseCubbies, addWalnutHeadboardGrain, addRetailShelfBrowseCues } from './interior-prop-dressing.js';
import { dressKitchenCounterShelves } from './interior-hand-props.js';
import { buildReal3dGlassCooler, dressPrepCounterCabinet, applyBedroomBeddingAndRug } from './interior-scene-upgrades.js';
import { customizeDiningPlate, dressClinicReceptionDesk } from './interior-cooler-stock.js';
import { dressShopCheckoutCounter, dressMatteWovenSofa, dressClerkRegisterScreen, smoothHospitalBedBlanket } from './interior-garment-fit.js';
import { buildRetailBottleCrateDisplay, dressDiningTableFurniture } from './interior-npc-appearance.js';

const DEG2RAD = Math.PI / 180;
const FLOOR_SLAB_THICKNESS = 0.12;
const WALL_CLEARANCE = 0.14;

export function faceToYaw(face) {
  switch (String(face || 'S').toUpperCase()) {
    case 'N': return Math.PI;
    case 'E': return Math.PI * 0.5;
    case 'W': return -Math.PI * 0.5;
    default:  return 0; // 'S' -> +Z in Three.js
  }
}

export function oppositeFace(face) {
  switch (String(face || 'S').toUpperCase()) {
    case 'N': return 'S';
    case 'S': return 'N';
    case 'E': return 'W';
    case 'W': return 'E';
    default:  return 'N';
  }
}

export function measureLayoutBounds(layout) {
  let minX = Infinity, maxX = -Infinity, minZ = Infinity, maxZ = -Infinity;
  const expand = (x, z) => {
    if (x < minX) minX = x; if (x > maxX) maxX = x;
    if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
  };
  for (const lvl of (layout.levels || [])) {
    for (const pt of (lvl.outline || [])) expand(Number(pt[0] || 0), Number(pt[1] || 0));
    for (const rm of (lvl.rooms || [])) {
      for (const rc of (rm.rects || [])) {
        if (!Array.isArray(rc) || rc.length < 4) continue;
        expand(Number(rc[0] || 0), Number(rc[1] || 0));
        expand(Number(rc[2] || 0), Number(rc[3] || 0));
      }
    }
  }
  return isFinite(minX) ? { minX, maxX, minZ, maxZ } : { minX: 0, maxX: 10, minZ: 0, maxZ: 10 };
}

function normRect(rc) {
  return [
    Math.min(Number(rc[0]), Number(rc[2])),
    Math.min(Number(rc[1]), Number(rc[3])),
    Math.max(Number(rc[0]), Number(rc[2])),
    Math.max(Number(rc[1]), Number(rc[3]))
  ];
}

function clamp(v, lo, hi) {
  return hi < lo ? (lo + hi) * 0.5 : Math.max(lo, Math.min(hi, v));
}

function rotatedFootprint(size, yaw) {
  const c = Math.abs(Math.cos(yaw)), s = Math.abs(Math.sin(yaw));
  return {
    wx: size.x * c + size.z * s,
    wz: size.x * s + size.z * c
  };
}

function collectExclusions(layout, li, toWorld) {
  const lvl = (layout.levels || [])[li];
  const prevLvl = li > 0 ? (layout.levels || [])[li - 1] : null;
  const boxes = [];

  const pushLayoutRect = (x0, z0, x1, z1, kind, label) => {
    const a = toWorld(x0, 0, z0);
    const b = toWorld(x1, 0, z1);
    boxes.push({
      kind,
      label,
      minX: Math.min(a.x, b.x), maxX: Math.max(a.x, b.x),
      minZ: Math.min(a.z, b.z), maxZ: Math.max(a.z, b.z)
    });
  };

  for (const op of (lvl?.openings || [])) {
    const kind = String(op.kind || 'door').toLowerCase();
    if (kind.includes('win') || kind.includes('store') || kind.includes('shop')) continue;
    const axis = String(op.axis || 'x').toLowerCase();
    const line = Number(op.line || 0);
    const start = Number(op.start || 0);
    const width = Math.max(0.5, Number(op.width || 1.0));
    const pad = kind.includes('arch') ? 0.52 : 0.72;
    if (axis === 'x') pushLayoutRect(start + 0.08, line - pad, start + width - 0.08, line + pad, 'door', kind);
    else pushLayoutRect(line - pad, start + 0.08, line + pad, start + width - 0.08, 'door', kind);
  }

  for (const st of [...(lvl?.stairs || []), ...(prevLvl?.stairs || [])]) {
    for (const rKey of ['rect', 'bottomLanding', 'topLanding']) {
      if (Array.isArray(st?.[rKey]) && st[rKey].length >= 4) {
        const [x0, z0, x1, z1] = normRect(st[rKey]);
        pushLayoutRect(x0, z0, x1, z1, 'stair', rKey);
      }
    }
  }
  return boxes;
}

function addHospitalBedFrame(THREE, bedObj, tpl) {
  const mattY = Number(tpl?.surfaces?.mattressY || 0.56);
  const bedW = Number(tpl?.size?.x || 1.05), bedLen = Number(tpl?.size?.z || 2.31);
  const fw = Math.min(bedW - 0.06, 0.95), hx = fw * 0.5, deckY = mattY - 0.132;
  const zH = -(bedLen * 0.5 - 0.045), zF = bedLen * 0.5 - 0.045, spanZ = zF - zH;
  const steel = new THREE.MeshStandardMaterial({ color: 0xcbd5e1, roughness: 0.34, metalness: 0.42 });
  const dark = new THREE.MeshStandardMaterial({ color: 0x334155, roughness: 0.52, metalness: 0.36 });
  const wheel = new THREE.MeshStandardMaterial({ color: 0x1e293b, roughness: 0.78, metalness: 0.12 });
  const grp = new THREE.Group(); grp.name = 'exam-bed-metal-frame';
  const put = (g, m, x, y, z, rx = 0, rz = 0) => { const o = new THREE.Mesh(g, m); o.position.set(x, y, z); o.rotation.set(rx, 0, rz); o.castShadow = o.receiveShadow = true; grp.add(o); };
  put(new THREE.BoxGeometry(fw - 0.02, 0.026, spanZ - 0.04), steel, 0, deckY - 0.014, 0);
  for (const sx of [-1, 1]) {
    put(new THREE.BoxGeometry(0.036, 0.044, spanZ), steel, sx * hx, deckY - 0.022, 0);
    put(new THREE.CylinderGeometry(0.012, 0.012, spanZ - 0.14, 10), steel, sx * (hx + 0.004), deckY + 0.032, 0, Math.PI * 0.5, 0);
  }
  for (const [zEnd, hTop] of [[zH, 0.90], [zF, 0.72]]) {
    put(new THREE.CylinderGeometry(0.018, 0.018, fw, 12), steel, 0, hTop, zEnd, 0, Math.PI * 0.5);
    put(new THREE.BoxGeometry(fw, 0.040, 0.034), steel, 0, deckY - 0.022, zEnd);
    put(new THREE.CylinderGeometry(0.013, 0.013, fw - 0.02, 10), dark, 0, 0.20, zEnd, 0, Math.PI * 0.5);
    for (const bx of [-0.30, -0.10, 0.10, 0.30]) {
      put(new THREE.CylinderGeometry(0.009, 0.009, hTop - deckY + 0.02, 8), steel, bx, (hTop + deckY - 0.02) * 0.5, zEnd);
    }
    for (const sx of [-1, 1]) {
      put(new THREE.CylinderGeometry(0.042, 0.042, 0.026, 14), wheel, sx * hx, 0.042, zEnd, 0, Math.PI * 0.5);
      put(new THREE.CylinderGeometry(0.021, 0.024, 0.068, 10), dark, sx * hx, 0.076, zEnd);
      put(new THREE.CylinderGeometry(0.018, 0.018, hTop - 0.10, 12), steel, sx * hx, (hTop + 0.10) * 0.5, zEnd);
      put(new THREE.SphereGeometry(0.019, 10, 8), steel, sx * hx, hTop, zEnd);
    }
  }
  bedObj.add(grp);
}

function buildFallbackBlueprintForRoom(rm) {
  const low = `${rm.type || ''} ${rm.label || ''} ${rm.id || ''}`.toLowerCase();
  const rect = rm.rects?.[0] ? normRect(rm.rects[0]) : null;
  if (!rect) return [];
  const [x0, z0, x1, z1] = rect;
  const cx = (x0 + x1) * 0.5, cz = (z0 + z1) * 0.5;
  const rw = x1 - x0, rd = z1 - z0;
  if (rw < 2.2 || rd < 2.2 || /stair|hall|corridor|entry|lift/.test(low)) return [];

  if (/bed/.test(low)) {
    return [{ id: rm.id + '_bed', prop: 'bed_double', wallSnap: 'N', along: cx, face: 'S', spawnAnchors: true }];
  }
  if (/living|lounge/.test(low)) {
    return [
      { id: rm.id + '_tv', prop: 'media_console', wallSnap: 'E', along: cz, face: 'W', children: [{ prop: 'tv_oled', localOffset: [0, 0, 0], localYawDeg: 0 }] },
      { id: rm.id + '_sofa', prop: 'sofa_3seat', wallSnap: 'W', along: cz, face: 'E', pairTarget: rm.id + '_tv', spawnAnchors: true }
    ];
  }
  if (/reception/.test(low)) {
    return [{ id: rm.id + '_rec', prop: 'clinic_reception', lx: cx, lz: cz, face: 'S', spawnAnchors: true }];
  }
  if (/sales|shop|retail/.test(low)) {
    return [{ id: rm.id + '_ctr', prop: 'shop_counter', lx: cx, lz: cz, face: 'S', spawnAnchors: true }];
  }
  if (/exam|clinic/.test(low)) {
    return [{ id: rm.id + '_exam', prop: 'exam_bed', wallSnap: 'E', along: cz, face: 'W', spawnAnchors: true }];
  }
  if (/office/.test(low)) {
    return [
      { id: rm.id + '_desk', prop: 'office_desk', lx: cx, lz: cz + 0.4, face: 'S', children: [{ prop: 'monitor', localOffset: [0, 0, -0.14], localYawDeg: 0 }] },
      { id: rm.id + '_chair', prop: 'office_chair', pairTo: rm.id + '_desk', pairMode: 'chairInFront', spawnAnchors: true }
    ];
  }
  if (/dining/.test(low)) {
    return [
      { id: rm.id + '_tbl', prop: 'dining_table', lx: cx, lz: cz, face: 'S' },
      { id: rm.id + '_ch', prop: 'dining_chair', pairTo: rm.id + '_tbl', pairMode: 'diningSide', side: 'N', alongOff: 0, spawnAnchors: true }
    ];
  }
  if (/kitchen/.test(low)) {
    return [
      { id: rm.id + '_kctr', prop: 'kitchen_counter', wallSnap: 'N', along: cx - 0.5, face: 'S' },
      { id: rm.id + '_kfr', prop: 'fridge', wallSnap: 'N', along: x1 - 0.7, face: 'S' }
    ];
  }
  return [];
}

function resolvePlacementCoords(item, tpl, roomRects, placedById, toWorld, floorSurfaceY) {
  const rect = normRect(roomRects[Math.min(item.rectIdx || 0, roomRects.length - 1)]);
  const [rx0, rz0, rx1, rz1] = rect;
  let face = item.face || 'S';
  let yaw = faceToYaw(face) + Number(item.yawOffsetDeg || 0) * DEG2RAD;
  let lx = Number(item.lx ?? (rx0 + rx1) * 0.5);
  let lz = Number(item.lz ?? (rz0 + rz1) * 0.5);
  let pairTargetId = item.pairTarget || null;

  if (item.pairTo && placedById.has(item.pairTo)) {
    const host = placedById.get(item.pairTo);
    pairTargetId = host.id;
    if (item.pairMode === 'chairInFront') {
      face = oppositeFace(host.face);
      yaw = faceToYaw(face);
      const dist = host.tpl.size.z * 0.5 + tpl.size.z * 0.5 + 0.09;
      // Move along host forward in layout space: (sin(hostYaw), -cos(hostYaw))
      lx = host.lx + Math.sin(host.yaw) * dist;
      lz = host.lz - Math.cos(host.yaw) * dist;
    } else if (item.pairMode === 'diningSide') {
      const side = String(item.side || 'N').toUpperCase();
      face = oppositeFace(side);
      yaw = faceToYaw(face);
      const dist = host.tpl.size.z * 0.5 + tpl.size.z * 0.5 + 0.09;
      const off = Number(item.alongOff || 0);
      lx = host.lx + off;
      lz = host.lz + (side === 'N' ? dist : -dist);
    }
  } else if (item.wallSnap) {
    const w = String(item.wallSnap).toUpperCase();
    const pad = Number(item.wallPad ?? WALL_CLEARANCE);
    const fp = rotatedFootprint(tpl.size, yaw);
    if (w === 'N') {
      lz = rz1 - pad - fp.wz * 0.5;
      lx = clamp(Number(item.along ?? (rx0 + rx1) * 0.5), rx0 + fp.wx * 0.5 + 0.12, rx1 - fp.wx * 0.5 - 0.12);
    } else if (w === 'S') {
      lz = rz0 + pad + fp.wz * 0.5;
      lx = clamp(Number(item.along ?? (rx0 + rx1) * 0.5), rx0 + fp.wx * 0.5 + 0.12, rx1 - fp.wx * 0.5 - 0.12);
    } else if (w === 'E') {
      lx = rx1 - pad - fp.wx * 0.5;
      lz = clamp(Number(item.along ?? (rz0 + rz1) * 0.5), rz0 + fp.wz * 0.5 + 0.12, rz1 - fp.wz * 0.5 - 0.12);
    } else if (w === 'W') {
      lx = rx0 + pad + fp.wx * 0.5;
      lz = clamp(Number(item.along ?? (rz0 + rz1) * 0.5), rz0 + fp.wz * 0.5 + 0.12, rz1 - fp.wz * 0.5 - 0.12);
    }
  }

  const pos = toWorld(lx, floorSurfaceY, lz);
  return { lx, lz, worldX: pos.x, worldY: pos.y, worldZ: pos.z, yaw, face, pairTargetId, roomRect: rect };
}

function collectBlueprintPropKeys(layout, bp) {
  const keys = new Set();
  const addItems = list => {
    for (const it of list || []) {
      if (it.prop) keys.add(it.prop);
      for (const ch of (it.children || [])) if (ch.prop) keys.add(ch.prop);
    }
  };
  if (bp && bp.rooms) {
    for (const list of Object.values(bp.rooms)) addItems(list);
  } else {
    for (const lvl of (layout.levels || [])) {
      for (const rm of (lvl.rooms || [])) addItems(buildFallbackBlueprintForRoom(rm));
    }
  }
  return Array.from(keys);
}

export async function dressBuildingInterior(THREE, layout, buildingId, bindings, propLoader) {
  const bnd = measureLayoutBounds(layout);
  const cx = (bnd.minX + bnd.maxX) * 0.5;
  const cz = (bnd.minZ + bnd.maxZ) * 0.5;
  const toWorld = (lx, wy, lz) => ({ x: lx - cx, y: wy, z: -(lz - cz) });
  const bp = bindings.buildingBlueprints?.[buildingId] || null;
  const storeyH = Math.max(2.4, Number(layout.storeyHeight || 3.0));

  const propKeys = collectBlueprintPropKeys(layout, bp);
  const templates = await propLoader.preloadKeys(propKeys, bindings.props || {});

  const propsByFloor = [];
  const placedProps = [];
  const anchors = [];
  const exclusionsByFloor = [];
  const placedById = new Map();

  for (let li = 0; li < (layout.levels || []).length; li++) {
    const lvl = layout.levels[li];
    const floorY = Number.isFinite(Number(lvl.floorY)) ? Number(lvl.floorY) : li * storeyH;
    const floorSurfaceY = floorY + FLOOR_SLAB_THICKNESS;
    const floorGroup = new THREE.Group();
    floorGroup.name = `dressed-floor-${li}`;
    propsByFloor[li] = floorGroup;
    exclusionsByFloor[li] = collectExclusions(layout, li, toWorld);

    for (const rm of (lvl.rooms || [])) {
      const roomItems = bp ? (bp.rooms?.[rm.id] || []) : buildFallbackBlueprintForRoom(rm);
      if (!roomItems.length || !Array.isArray(rm.rects) || !rm.rects.length) continue;

      for (const item of roomItems) {
        const tpl = templates.get(item.prop);
        if (!tpl) continue;
        const coord = resolvePlacementCoords(item, tpl, rm.rects, placedById, toWorld, floorSurfaceY);
        const rootUi = item.screenUi || tpl.screenUi;
        const isReal3dCooler = item.prop === 'shop_single_cooler' && (rootUi === 'beverage_cooler' || rootUi === 'beverage_cooler_dairy');
        const obj = isReal3dCooler ? buildReal3dGlassCooler(THREE, tpl.size, rootUi) : propLoader.instantiate(tpl);
        if (!isReal3dCooler && rootUi && tpl.surfaces?.screenFace) {
          const overlayMesh = createSurfaceOverlayMesh(THREE, tpl.surfaces.screenFace, rootUi);
          if (overlayMesh) obj.add(overlayMesh);
        }
        if (item.dressBookcase) {
          dressOfficeBookcaseCubbies(THREE, obj, tpl);
        }
        if (item.crispHeadboard || tpl.crispHeadboard) {
          addWalnutHeadboardGrain(THREE, obj, tpl);
        }
        if (item.dressKitchen) {
          dressKitchenCounterShelves(THREE, obj, tpl);
          dressPrepCounterCabinet(THREE, obj, tpl, false);
        }
        if (item.dressPrepCabinet) {
          dressPrepCounterCabinet(THREE, obj, tpl, true);
        }
        if (item.bedPalette || item.rugColor) {
          applyBedroomBeddingAndRug(THREE, obj, tpl, item);
        }
        if (item.browseCues) {
          addRetailShelfBrowseCues(THREE, obj, tpl);
        }
        if (item.prop === 'clinic_reception') {
          dressClinicReceptionDesk(THREE, obj, tpl);
        }
        if (item.prop === 'shop_counter') dressShopCheckoutCounter(THREE, obj, tpl);
        if (item.retailCrateDisplay) buildRetailBottleCrateDisplay(THREE, obj);
        if (item.prop === 'sofa_3seat') dressMatteWovenSofa(THREE, obj);
        if (item.prop === 'dining_table') dressDiningTableFurniture(THREE, obj, tpl);
        if (item.prop === 'exam_bed') {
          obj.traverse(n => {
            if (!n.isMesh || !n.material) return;
            const ms = Array.isArray(n.material) ? n.material.map(m => m.clone()) : [n.material.clone()];
            for (const m of ms) {
              const c = m.color;
              if (c && c.r > 0.68 && c.g > 0.68 && c.b > 0.68 && Math.abs(c.r - c.b) < 0.14) {
                m.color.setHex(0xc4d0dc); m.metalness = 0.18; m.roughness = 0.56; m.needsUpdate = true;
              }
            }
            n.material = Array.isArray(n.material) ? ms : ms[0];
          });
          // Soft floor AO shadow pad beneath hospital bed frame so every tubular leg & bottom bar pops cleanly
          const ao = new THREE.Mesh(
            new THREE.PlaneGeometry(tpl.size.x * 0.96, tpl.size.z * 0.94),
            new THREE.MeshBasicMaterial({ color: 0x1e293b, transparent: true, opacity: 0.22, depthWrite: false })
          );
          ao.rotation.x = -Math.PI * 0.5; ao.position.set(0, 0.005, 0); obj.add(ao);
          smoothHospitalBedBlanket(THREE, obj, tpl, !item.spawnAnchors);
          addHospitalBedFrame(THREE, obj, tpl);
        }
        obj.position.set(coord.worldX, coord.worldY, coord.worldZ);
        obj.rotation.set(0, coord.yaw, 0);
        obj.updateMatrixWorld(true);
        floorGroup.add(obj);

        const box = new THREE.Box3().setFromObject(obj);
        const rec = {
          id: item.id || `${rm.id}_${item.prop}`,
          propKey: item.prop,
          propId: tpl.id,
          role: tpl.role,
          floor: li,
          roomId: rm.id,
          roomLabel: rm.label || rm.type || rm.id,
          parentId: null,
          wallSnap: item.wallSnap || null,
          pairTargetId: coord.pairTargetId,
          face: coord.face,
          lx: coord.lx,
          lz: coord.lz,
          worldX: coord.worldX,
          worldY: coord.worldY,
          worldZ: coord.worldZ,
          supportY: floorSurfaceY,
          yaw: coord.yaw,
          tpl,
          object: obj,
          box
        };
        placedProps.push(rec);
        placedById.set(rec.id, rec);

        // Place tabletop / mounted child props directly onto host's measured flatTopY
        for (let ci = 0; ci < (item.children || []).length; ci++) {
          const ch = item.children[ci];
          const chTpl = templates.get(ch.prop);
          if (!chTpl) continue;
          const [ox, oy, oz] = ch.localOffset || [0, 0, 0];
          const cs = Math.cos(rec.yaw), sn = Math.sin(rec.yaw);
          const wx = rec.worldX + ox * cs + oz * sn;
          const wz = rec.worldZ - ox * sn + oz * cs;
          const wy = rec.worldY + tpl.surfaces.flatTopY + (oy || 0);
          const cYaw = rec.yaw + Number(ch.localYawDeg || 0) * DEG2RAD;
          const cObj = propLoader.instantiate(chTpl);
          if (ch.prop === 'cash_register') dressClerkRegisterScreen(THREE, cObj, chTpl);
          if (ch.plateVariant) customizeDiningPlate(THREE, cObj, ch.plateVariant);
          const chUi = ch.screenUi || chTpl.screenUi;
          if (chUi && chTpl.surfaces?.screenFace) {
            const screenMesh = createSurfaceOverlayMesh(THREE, chTpl.surfaces.screenFace, chUi);
            if (screenMesh) cObj.add(screenMesh);
          }
          cObj.position.set(wx, wy, wz);
          cObj.rotation.set(0, cYaw, 0);
          cObj.updateMatrixWorld(true);
          floorGroup.add(cObj);

          const cBox = new THREE.Box3().setFromObject(cObj);
          const cRec = {
            id: `${rec.id}_ch_${ci}`,
            propKey: ch.prop,
            propId: chTpl.id,
            role: chTpl.role,
            floor: li,
            roomId: rm.id,
            roomLabel: rm.label || rm.type || rm.id,
            parentId: rec.id,
            wallSnap: null,
            pairTargetId: null,
            face: rec.face,
            lx: rec.lx,
            lz: rec.lz,
            worldX: wx,
            worldY: wy,
            worldZ: wz,
            supportY: wy,
            yaw: cYaw,
            tpl: chTpl,
            object: cObj,
            box: cBox
          };
          placedProps.push(cRec);
          placedById.set(cRec.id, cRec);
        }

        // Emit typed InteractionAnchors in world space
        if (item.spawnAnchors && Array.isArray(tpl.anchors)) {
          const cs = Math.cos(rec.yaw), sn = Math.sin(rec.yaw);
          for (let ai = 0; ai < tpl.anchors.length; ai++) {
            const aDef = tpl.anchors[ai];
            const [ax, ay, az] = aDef.localPos || [0, 0, 0];
            const wx = rec.worldX + ax * cs + az * sn;
            const wz = rec.worldZ - ax * sn + az * cs;
            const aYaw = rec.yaw + Number(aDef.localYawDeg || 0) * DEG2RAD;
            anchors.push({
              id: `${rec.id}_${aDef.kind}_${ai}`,
              kind: aDef.kind,
              floor: li,
              roomId: rm.id,
              roomLabel: rm.label || rm.type || rm.id,
              hostPropId: rec.id,
              hostPropAssetId: tpl.id,
              hostRole: tpl.role,
              hostYaw: rec.yaw,
              pairTargetId: rec.pairTargetId,
              sex: aDef.sex || 'male',
              x: +wx.toFixed(3),
              y: +(floorSurfaceY + (ay || 0)).toFixed(3),
              z: +wz.toFixed(3),
              floorY: floorSurfaceY,
              seatSurfaceY: +(floorSurfaceY + tpl.surfaces.seatY).toFixed(3),
              seatFrontZ: +(tpl.surfaces.seatFrontZ ?? tpl.size.z * 0.48).toFixed(3),
              mattressSurfaceY: +(floorSurfaceY + tpl.surfaces.mattressY).toFixed(3),
              hostCenterX: +rec.worldX.toFixed(3),
              hostCenterZ: +rec.worldZ.toFixed(3),
              hostSize: { ...tpl.size },
              yaw: aYaw
            });
          }
        }
      }
    }
  }

  return {
    buildingId,
    bounds: bnd,
    center: { cx, cz },
    toWorld,
    propsByFloor,
    placedProps,
    placedById,
    anchors,
    exclusionsByFloor
  };
}

export { evaluateInteriorOracles, buildDoorSwingPlanOverlays } from './interior-oracles.js';
