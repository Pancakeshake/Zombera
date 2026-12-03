#!/usr/bin/env node
// Assemble Godot building GLBs from source OBJs, fitted joinery and approved layouts.
// Converts clean assembled building OBJs (artifacts/offline-world/building-library/models/*.obj)
// into crisp, watertight, compact glTF 2.0 binary (.glb) models using:
//   1. Exact Unity-OBJ -> glTF right-handed transform (x - cx, y - minY, -(z - cz)) + CCW winding flip
//   2. Exact hidden internal seam cancellation (opposite-facing coincident opaque quads)
//   3. Exact greedy coplanar rectangle merging (zero edge collapse, zero wall tearing)
//   4. Shared KitSlot finishes, fitted doors and windows, and local-space opening metadata

import fs from 'fs';
import path from 'path';
import { residentialSashStyle, appendWindowSashes } from './residential-window-sashes.mjs';
import { assembleDoor } from './residential-door-details.mjs';
import { doorLookup, placedDoor } from './kit-door-profiles.mjs';
import { kitArchitecture } from './kit-door-architecture.mjs';
import { groundExteriorPassages } from './kit-open-passages.mjs';
import { kitRooms } from './kit-room-layouts.mjs';
import { addStoreys, hasUpperLevels, storeyGroup } from './kit-storeys.mjs';
import { hospitalStairRepair, drawHospitalStairs, slabQuads } from './kit-hospital-stairs.mjs';
import { guardJulietOpenings } from './kit-juliet-guards.mjs';
import { fitStairHandrails } from './kit-stair-handrails.mjs';
import { exteriorCarpentry } from './kit-exterior-carpentry.mjs';
import { fitGarageGuides } from './kit-door-surrounds.mjs';
import { fitRoomExtracts } from './kit-room-extracts.mjs';
import { fittingContext } from './kit-fitting-supports.mjs';
import { homeFittings } from './kit-home-fittings.mjs';
import { serviceFittings } from './kit-service-fittings.mjs';
import { architecturalPart, measurePart, architecturalFeatures } from './kit-architectural-features.mjs';
import { ExteriorLod, unionCoplanar } from './kit-exterior-lod.mjs';

const REPO_ROOT = 'A:\\Zombera';
const OBJ_DIR = path.join(REPO_ROOT, 'artifacts', 'offline-world', 'building-library', 'models');
const LAY_DIR = path.join(REPO_ROOT, 'artifacts', 'offline-world', 'building-library', 'layouts');
const OUT_DIR = process.argv[2] || 'A:\\ZomberaTemp\\wb-par\\viewer-current\\kit';
const FILTER = process.argv[3] ? new RegExp(process.argv[3], 'i') : null;

const BASE_SRGB = {
  KitSlot_door_frit_ext: [235/255, 232/255, 225/255],
  KitSlot_door_frit_edge_ext: [60/255, 60/255, 62/255],
  KitSlot_wall:     [0.78, 0.74, 0.66],
  KitSlot_wall_int: [0.84, 0.82, 0.77],
  KitSlot_floor:    [0.54, 0.48, 0.41],
  KitSlot_roof:     [0.36, 0.33, 0.30],
  KitSlot_trim:     [0.88, 0.85, 0.79],
  KitSlot_glass:    [0.34, 0.54, 0.66],
  KitSlot_frame:    [0.20, 0.22, 0.24],
  KitSlot_door:     [0.44, 0.28, 0.18],
  KitSlot_stair:    [0.58, 0.54, 0.49],
  KitSlot_handrail_int: [0.43, 0.45, 0.46],
  KitSlot_corner_board: [0.79,0.76,0.67],
  KitSlot_verandah_beam: [0.68,0.65,0.57],
  KitSlot_garage_channel: [0.52,0.55,0.55],
  KitSlot_service_kickplate_ext: [0.69,0.71,0.70],
  KitSlot_wall_extract: [0.67,0.69,0.67],
  KitSlot_letterplate_ext: [190/255,180/255,165/255],
  KitSlot_meter_cupboard: [150/255,150/255,150/255],
  KitSlot_window_hood: [190/255,180/255,165/255],
  KitSlot_boot_scraper: [60/255,60/255,62/255],
  KitSlot_post_shoe: [150/255,150/255,150/255],
  KitSlot_roof_flue: [150/255,150/255,150/255],
  KitSlot_trolley_rail: [200/255,200/255,198/255],
  KitSlot_dock_fender: [110/255,80/255,55/255],
  KitSlot_bay_bollard: [220/255,190/255,90/255],
  KitSlot_bollard_band: [60/255,60/255,62/255],
  KitSlot_condenser: [200/255,200/255,198/255],
  KitSlot_condenser_well: [60/255,60/255,62/255],
  KitSlot_condenser_rotor: [150/255,150/255,150/255],
  KitSlot_fire_inlet: [160/255,50/255,40/255],
  KitSlot_plant_louvre: [150/255,150/255,150/255],
  KitSlot_rainwater: [0.45, 0.49, 0.49],
  KitSlot_shopfront: [0.23, 0.30, 0.31],
  KitSlot_signboard: [0.32, 0.39, 0.40],
  KitSlot_flashing: [78/255,90/255,93/255],
  KitSlot_sill: [141/255,150/255,136/255],
  KitSlot_attic_vent: [60/255,60/255,62/255],
  KitSlot_entry_enamel: [60/255,60/255,62/255],
  KitSlot_entry_diffuser: [235/255,232/255,225/255],
  KitSlot_ground:   [0.44, 0.46, 0.42]
};

function srgbToLinear(c) {
  return c <= 0.04045 ? c / 12.92 : Math.pow((c + 0.055) / 1.055, 2.4);
}

function paletteForBuilding(name, spec) {
  const s = (name + ' ' + (spec || '')).toLowerCase();
  const pal = {};
  for (const [k, v] of Object.entries(BASE_SRGB)) pal[k] = v.slice();

  // Exterior wall tint from architectural spec
  if (/red[- ]?brick|brick cottage|heritage brick|victorian/.test(s)) pal.KitSlot_wall = [0.64, 0.34, 0.26];
  else if (/brown[- ]?brick|tan[- ]?brick/.test(s)) pal.KitSlot_wall = [0.62, 0.46, 0.35];
  else if (/cream[- ]?brick|cream|sandstone|stucco/.test(s)) pal.KitSlot_wall = [0.84, 0.79, 0.67];
  else if (/white|render|plaster|clinic|hospital|church/.test(s)) pal.KitSlot_wall = [0.87, 0.86, 0.83];
  else if (/concrete|brutalist|tower|skyscraper|office|bank|courthouse|police/.test(s)) pal.KitSlot_wall = [0.70, 0.71, 0.72];
  else if (/timber|weatherboard|wooden|cottage|barn|shed/.test(s)) pal.KitSlot_wall = [0.72, 0.63, 0.50];
  else if (/metal|iron|steel|warehouse|depot|factory|industrial|storage/.test(s)) pal.KitSlot_wall = [0.60, 0.64, 0.67];

  // Roof tint from architectural spec
  if (/terracotta|clay tile|tiled/.test(s)) pal.KitSlot_roof = [0.62, 0.36, 0.24];
  else if (/slate|dark|charcoal|membrane|flat/.test(s)) pal.KitSlot_roof = [0.28, 0.30, 0.33];
  else if (/corrugated|tin|galvan|iron|metal|zinc/.test(s)) pal.KitSlot_roof = [0.46, 0.50, 0.53];
  else if (/green roof|green/.test(s)) pal.KitSlot_roof = [0.30, 0.42, 0.32];
  else if (/red roof|crimson/.test(s)) pal.KitSlot_roof = [0.54, 0.24, 0.20];
  pal.KitSlot_canopy = [0.46, 0.50, 0.53];
  return pal;
}

const Q = 1000; // 1mm quantization for exact coplanar matching
const qInt = v => Math.round(v * Q);

function parseObj(objPath, sashStyle, layout, kitName) {
  const txt = fs.readFileSync(objPath, 'utf8');
  const verts = [];
  let minX = 1e9, maxX = -1e9, minY = 1e9, maxY = -1e9, minZ = 1e9, maxZ = -1e9;
  const lines = txt.split(/\r?\n/);

  const featureParts=[];
  let currentFeature=null;
  const storeyed=hasUpperLevels(layout), storeyParts=[];
  let currentStorey=null;
  let doorVertices = false;
  for (let i = 0; i < lines.length; i++) {
    const ln = lines[i];
    if (ln.startsWith('o ')) {
      doorVertices = /_Walls_(?:Exterior|Interior)_(?:Door|StorefrontDoor)_/.test(ln);
      if(currentFeature) currentFeature.end=verts.length/3;
      currentFeature=architecturalPart(ln,Boolean(sashStyle),verts.length/3);
      if(currentFeature) featureParts.push(currentFeature);
      if(currentStorey) currentStorey.end=verts.length/3;
      currentStorey=storeyed ? storeyGroup(ln,verts.length/3) : null;
      if(currentStorey && kitName==='hospital') currentStorey.group=ln;
      if(currentStorey) storeyParts.push(currentStorey);
    }
    if (ln.charCodeAt(0) === 118 && ln.charCodeAt(1) === 32) { // 'v '
      const p = ln.trim().split(/\s+/);
      const x = +p[1], y = +p[2], z = +p[3];
      // Right-angle placement rotations occasionally leave 30-nanometre noise on a
      // half-millimetre. Clean only door vertices before the rectangle pairing step.
      if (doorVertices) verts.push(...[x,y,z].map(v=>Math.round(v*10000)/10000));
      else verts.push(x, y, z);
      if (x < minX) minX = x; if (x > maxX) maxX = x;
      if (y < minY) minY = y; if (y > maxY) maxY = y;
      if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
    }
  }
  if(currentFeature) currentFeature.end=verts.length/3;
  if(currentStorey) currentStorey.end=verts.length/3;
  const cx = (minX + maxX) * 0.5;
  const cz = (minZ + maxZ) * 0.5;
  // Convert to glTF centered right-handed coordinates: (x - cx, y - minY, -(z - cz))
  const vCount = verts.length / 3;
  const gVerts = new Float32Array(verts.length);
  for (let i = 0; i < vCount; i++) {
    gVerts[i * 3]     = verts[i * 3] - cx;
    gVerts[i * 3 + 1] = verts[i * 3 + 1] - minY;
    gVerts[i * 3 + 2] = -(verts[i * 3 + 2] - cz);
  }

  for(const part of featureParts) measurePart(part,gVerts);
  for(const part of storeyParts) measurePart(part,gVerts);
  const stairRepair=kitName==='hospital' ? hospitalStairRepair(layout,storeyParts,cx,cz) : null;
  let slabPieces=null, rebuiltSlab=false;
  let curMat = 'KitSlot_wall';
  const rawQuads = []; // axis-aligned exact rectangles: { axis, plane, sign, u0, u1, v0, v1, mat }
  const freeTris = []; // non-axis-aligned or non-rectangular triangles: { mat, verts: [9 floats], norm: [3 floats] }
  const lod = new ExteriorLod(layout,cx,cz,txt.includes('_Walls_Exterior_Arch_'),featureParts);
  let lodGroup={kind:'structure'};
  let rawTriCount = 0;
  let windowFaces = null;
  let glazing = null;
  const windowGlass = [];
  let door = null;
  const doors = [], openings = doorLookup(layout);
  let canopySlab = false;
  let signBand = false;
  const windows = [];
  const kitLimit = [Math.floor((maxX - minX) * Q / 2), 0, Math.floor((maxZ - minZ) * Q / 2)];

  function recordRect(rect) {
    if (canopySlab && rect.mat === 'KitSlot_trim' && rect.axis === 1 && rect.sign > 0)
      rect.mat = 'KitSlot_canopy';
    if(signBand && rect.mat === 'KitSlot_trim') rect.mat='KitSlot_signboard';
    if (door && rect.mat === 'KitSlot_frame') rect.mat = door.casing;
    if (door && rect.mat === 'KitSlot_door') {
      rect.mat = door.leaf;
      if (rect.axis !== 1 && rect.u1-rect.u0>500 && rect.v1-rect.v0>1400) {
        door.faces.push(rect);
        return;
      }
    }
    rawQuads.push(rect);
    lod.accept(rect,lodGroup);
    if (windowFaces && rect.mat === 'KitSlot_glass' && rect.axis !== 1 &&
        rect.u1 - rect.u0 > 250 && rect.v1 - rect.v0 > 250)
      windowFaces.push(rect);
  }

  function emitTri(i0, i1, i2, mat, sourceGroup=lodGroup) {
    rawTriCount++;
    // Winding already swapped for z-mirror by caller
    const ax = gVerts[i0*3], ay = gVerts[i0*3+1], az = gVerts[i0*3+2];
    const bx = gVerts[i1*3], by = gVerts[i1*3+1], bz = gVerts[i1*3+2];
    const cx0 = gVerts[i2*3], cy0 = gVerts[i2*3+1], cz0 = gVerts[i2*3+2];
    const gx = (by - ay) * (cz0 - az) - (bz - az) * (cy0 - ay);
    const gy = (bz - az) * (cx0 - ax) - (bx - ax) * (cz0 - az);
    const gz = (bx - ax) * (cy0 - ay) - (by - ay) * (cx0 - ax);
    const len = Math.hypot(gx, gy, gz);
    if (len < 1e-8) return;
    const tri={ mat, v: [ax, ay, az, bx, by, bz, cx0, cy0, cz0], n: [gx / len, gy / len, gz / len] };
    freeTris.push(tri);
    lod.sourceTriangle(tri,sourceGroup);
  }

  function tryAxisRect(pts, mat) {
    // pts = array of 4 vertex indices in glTF CCW order
    const coords = pts.map(id => [gVerts[id*3], gVerts[id*3+1], gVerts[id*3+2]]);
    // Compute normal from first 3 verts
    const [a, b, c, d] = coords;
    const gx = (b[1]-a[1])*(c[2]-a[2]) - (b[2]-a[2])*(c[1]-a[1]);
    const gy = (b[2]-a[2])*(c[0]-a[0]) - (b[0]-a[0])*(c[2]-a[2]);
    const gz = (b[0]-a[0])*(c[1]-a[1]) - (b[1]-a[1])*(c[0]-a[0]);
    const len = Math.hypot(gx, gy, gz);
    if (len < 1e-8) return true; // degenerate -> drop
    const nx = gx / len, ny = gy / len, nz = gz / len;

    let axis = -1, sign = 0;
    if (Math.abs(nx) > 0.999) { axis = 0; sign = nx > 0 ? 1 : -1; }
    else if (Math.abs(ny) > 0.999) { axis = 1; sign = ny > 0 ? 1 : -1; }
    else if (Math.abs(nz) > 0.999) { axis = 2; sign = nz > 0 ? 1 : -1; }
    else return false;

    const p0 = qInt(a[axis]);
    if (qInt(b[axis]) !== p0 || qInt(c[axis]) !== p0 || qInt(d[axis]) !== p0) return false;
    const uAx = axis === 0 ? 2 : 0;
    const vAx = axis === 1 ? 2 : 1;
    const us = [qInt(a[uAx]), qInt(b[uAx]), qInt(c[uAx]), qInt(d[uAx])];
    const vs = [qInt(a[vAx]), qInt(b[vAx]), qInt(c[vAx]), qInt(d[vAx])];
    const u0 = Math.min(...us), u1 = Math.max(...us);
    const v0 = Math.min(...vs), v1 = Math.max(...vs);
    if (u1 <= u0 || v1 <= v0) return true;
    // Verify it is a true axis-aligned rectangle (every vertex at a corner and area matches)
    for (let k = 0; k < 4; k++) {
      if ((us[k] !== u0 && us[k] !== u1) || (vs[k] !== v0 && vs[k] !== v1)) return false;
    }
    const quadArea = (len + Math.hypot(
      (c[1]-a[1])*(d[2]-a[2]) - (c[2]-a[2])*(d[1]-a[1]),
      (c[2]-a[2])*(d[0]-a[0]) - (c[0]-a[0])*(d[2]-a[2]),
      (c[0]-a[0])*(d[1]-a[1]) - (c[1]-a[1])*(d[0]-a[0])
    )) * 0.5;
    const rectArea = ((u1 - u0) / Q) * ((v1 - v0) / Q);
    if (Math.abs(quadArea - rectArea) > rectArea * 0.01 + 1e-4) return false;

    rawTriCount += 2;
    recordRect({ axis, plane: p0, sign, u0, u1, v0, v1, mat });
    return true;
  }

  // Pair consecutive axis-aligned right triangles that form a rectangle (in case OBJ is pre-triangulated)
  const pendingTri = new Map(); // key -> tri info
  for (let i = 0; i < lines.length; i++) {
    const ln = lines[i];
    if (ln.startsWith('o ')) {
      slabPieces=stairRepair?.replacements.get(ln) ?? null;
      rebuiltSlab=false;
      const glass = /Level(\d+)_Walls_Exterior_(Window|Storefront)_/.exec(ln);
      glazing = glass ? {id:ln.replace(/^o p\d+_/,''),level:+glass[1],kind:glass[2].toLowerCase(),
        min:[Infinity,Infinity,Infinity],max:[-Infinity,-Infinity,-Infinity]} : null;
      if (glazing) windowGlass.push(glazing);
      door = placedDoor(ln, openings, sashStyle);
      lodGroup=lod.group(ln,door);
      if (door) doors.push(door);
      canopySlab = ln.includes('_Deck_CanopySlab_');
      signBand = ln.includes('_SignBand_');
      windowFaces = sashStyle && ln.includes('_Walls_Exterior_Window_') ? [] : null;
      if (windowFaces) windows.push(windowFaces);
      continue;
    }
    if (ln.startsWith('usemtl ')) {
      curMat = ln.slice(7).trim() || 'KitSlot_wall';
      continue;
    }
    if (ln.charCodeAt(0) !== 102 || ln.charCodeAt(1) !== 32) continue; // 'f '
    const toks = ln.trim().split(/\s+/).slice(1);
    if (slabPieces) {
      rawTriCount+=toks.length-2;
      if (!rebuiltSlab) {
        for(const piece of slabPieces)for(const q of slabQuads(piece,curMat))recordRect(q);
        rebuiltSlab=true;
      }
      continue;
    }
    const ids = new Array(toks.length);
    for (let k = 0; k < toks.length; k++) {
      const idx = parseInt(toks[k].split('/')[0], 10);
      ids[k] = idx < 0 ? vCount + idx : idx - 1;
      if (glazing && curMat === 'KitSlot_glass') {
        const vi=ids[k]*3;
        for (let axis=0;axis<3;axis++) {
          glazing.min[axis]=Math.min(glazing.min[axis],gVerts[vi+axis]);
          glazing.max[axis]=Math.max(glazing.max[axis],gVerts[vi+axis]);
        }
      }
    }
    if (ids.length < 3) continue;
    // Reverse order because z -> -z reflection reverses winding!
    const rev = ids.slice().reverse();
    if (rev.length === 4) {
      if (!tryAxisRect(rev, curMat)) {
        emitTri(rev[0], rev[1], rev[2], curMat);
        emitTri(rev[0], rev[2], rev[3], curMat);
      }
    } else if (rev.length === 3) {
      // Check if axis-aligned right triangle that pairs with another triangle into a rectangle
      const a = [gVerts[rev[0]*3], gVerts[rev[0]*3+1], gVerts[rev[0]*3+2]];
      const b = [gVerts[rev[1]*3], gVerts[rev[1]*3+1], gVerts[rev[1]*3+2]];
      const c = [gVerts[rev[2]*3], gVerts[rev[2]*3+1], gVerts[rev[2]*3+2]];
      const gx = (b[1]-a[1])*(c[2]-a[2]) - (b[2]-a[2])*(c[1]-a[1]);
      const gy = (b[2]-a[2])*(c[0]-a[0]) - (b[0]-a[0])*(c[2]-a[2]);
      const gz = (b[0]-a[0])*(c[1]-a[1]) - (b[1]-a[1])*(c[0]-a[0]);
      const len = Math.hypot(gx, gy, gz);
      if (len < 1e-8) continue;
      const nx = gx / len, ny = gy / len, nz = gz / len;
      let axis = -1, sign = 0;
      if (Math.abs(nx) > 0.999) { axis = 0; sign = nx > 0 ? 1 : -1; }
      else if (Math.abs(ny) > 0.999) { axis = 1; sign = ny > 0 ? 1 : -1; }
      else if (Math.abs(nz) > 0.999) { axis = 2; sign = nz > 0 ? 1 : -1; }
      if (axis >= 0 && qInt(a[axis]) === qInt(b[axis]) && qInt(a[axis]) === qInt(c[axis])) {
        const p0 = qInt(a[axis]);
        const uAx = axis === 0 ? 2 : 0;
        const vAx = axis === 1 ? 2 : 1;
        const us = [qInt(a[uAx]), qInt(b[uAx]), qInt(c[uAx])];
        const vs = [qInt(a[vAx]), qInt(b[vAx]), qInt(c[vAx])];
        const u0 = Math.min(...us), u1 = Math.max(...us);
        const v0 = Math.min(...vs), v1 = Math.max(...vs);
        const rectArea = ((u1 - u0) / Q) * ((v1 - v0) / Q);
        const triArea = len * 0.5;
        const allCorners = us.every(u => u === u0 || u === u1) && vs.every(v => v === v0 || v === v1);
        if (allCorners && Math.abs(triArea * 2 - rectArea) < rectArea * 0.01 + 1e-4) {
          const rk = `${curMat}|${axis}|${p0}|${sign}|${u0}|${u1}|${v0}|${v1}`;
          const prev = pendingTri.get(rk);
          if (prev) {
            pendingTri.delete(rk);
            rawTriCount += 2;
            recordRect({ axis, plane: p0, sign, u0, u1, v0, v1, mat: curMat });
          } else {
            pendingTri.set(rk, { rev, mat: curMat, lodGroup });
          }
          continue;
        }
      }
      emitTri(rev[0], rev[1], rev[2], curMat);
    } else {
      for (let k = 1; k + 1 < rev.length; k++) emitTri(rev[0], rev[k], rev[k + 1], curMat);
    }
  }
  for (const rem of pendingTri.values()) emitTri(rem.rev[0], rem.rev[1], rem.rev[2], rem.mat,rem.lodGroup);
  const sashes = appendWindowSashes(rawQuads, windows, sashStyle);
  const profiles = {};
  for (const part of doors) {
    const first=rawQuads.length;
    if (!assembleDoor(rawQuads, freeTris, part, kitLimit)) throw Error('Missing door leaf in '+objPath+': '+part.id);
    if(part.scope==='ext') lod.door(part,rawQuads.slice(first));
    const key=part.scope+'/'+part.profile;
    profiles[key]=(profiles[key]??0)+1;
  }
  const architecture = kitArchitecture(layout,cx,cz,doors,windowGlass.filter((w)=>w.level===0));
  const archPassages=groundExteriorPassages(layout,cx,cz,featureParts,gVerts);
  if(archPassages.length) architecture.exteriorPassages=archPassages;
  architecture.rooms=kitRooms(layout,cx,cz);
  architecture.storeyHeight=layout.storeyHeight ?? 3;
  const envelope={lo:[minX-cx,0,cz-maxZ],hi:[maxX-cx,maxY-minY,cz-minZ]};
  if (stairRepair) drawHospitalStairs({tris:freeTris,envelope},stairRepair.stairs);
  const firstDetail=freeTris.length;
  const features=architecturalFeatures({name:kitName,sashStyle,layout,cx,cz,architecture,parts:featureParts,positions:gVerts,envelope,quads:rawQuads,tris:freeTris,lod});
  if (storeyed) addStoreys(architecture,layout,stairRepair?.surfaces ?? storeyParts,gVerts,doors,windowGlass,cx,cz);
  if (stairRepair) architecture.stairs.push(...stairRepair.stairs);
  features.julietGuards = guardJulietOpenings({layout,cx,cz,architecture,envelope,tris:freeTris});
  Object.assign(features,fitStairHandrails({architecture,envelope,quads:rawQuads,tris:freeTris}));
  const fittings={name:kitName,layout,cx,cz,sashStyle,architecture,parts:featureParts,envelope,quads:rawQuads,tris:freeTris,lod};
  Object.assign(features,exteriorCarpentry(fittings));
  features.garageGuideSets=fitGarageGuides(fittings);
  features.wallExtracts=fitRoomExtracts(fittings);
  const fitContext=fittingContext(fittings);
  Object.assign(features,homeFittings(fitContext),serviceFittings(fitContext));
  for(let i=firstDetail;i<freeTris.length;i++)lod.detail(freeTris[i]);
  lod.tris=lod.tris.filter(t=>!t.gableCut);

  return {
    rawQuads, freeTris:freeTris.filter(t=>!t.gableCut), rawTriCount, sashes, profiles, architecture, features, lod,
    width: maxX - minX, height: envelope.hi[1], placementHeight:maxY-minY, depth: maxZ - minZ
  };
}

function optimizeQuads(rawQuads) {
  // Step 1: Cancel exact internal coincident opposite-facing opaque quads (seam culling)
  const posMap = new Map();
  const negMap = new Map();
  const keep = [];
  for (const q of rawQuads) {
    if (q.mat === 'KitSlot_glass') { keep.push(q); continue; }
    const k = `${q.axis}|${q.plane}|${q.u0}|${q.u1}|${q.v0}|${q.v1}`;
    if (q.sign > 0) {
      const opp = negMap.get(k);
      if (opp && opp.length) opp.pop();
      else { let arr = posMap.get(k); if (!arr) { arr = []; posMap.set(k, arr); } arr.push(q); }
    } else {
      const opp = posMap.get(k);
      if (opp && opp.length) opp.pop();
      else { let arr = negMap.get(k); if (!arr) { arr = []; negMap.set(k, arr); } arr.push(q); }
    }
  }
  for (const arr of posMap.values()) for (const q of arr) keep.push(q);
  for (const arr of negMap.values()) for (const q of arr) keep.push(q);

  // Step 2: Deduplicate identical same-sign quads (exact overlaps from overlapping wall boxes)
  const deduped = [];
  const seen = new Set();
  for (const q of keep) {
    const dk = `${q.mat}|${q.axis}|${q.plane}|${q.sign}|${q.u0}|${q.u1}|${q.v0}|${q.v1}`;
    if (seen.has(dk)) continue;
    seen.add(dk);
    deduped.push(q);
  }

  // Step 3: Exact greedy coplanar rectangle merging per (mat, axis, plane, sign)
  const groups = new Map();
  for (const q of deduped) {
    const gk = `${q.mat}|${q.axis}|${q.plane}|${q.sign}`;
    let g = groups.get(gk);
    if (!g) { g = []; groups.set(gk, g); }
    g.push(q);
  }

  const merged = [];
  for (const list of groups.values()) {
    let cur = list;
    for (let pass = 0; pass < 3; pass++) {
      const before = cur.length;
      // Merge along U where V matches
      cur.sort((a, b) => a.v0 - b.v0 || a.v1 - b.v1 || a.u0 - b.u0);
      const uMerged = [];
      for (const q of cur) {
        const last = uMerged[uMerged.length - 1];
        if (last && last.v0 === q.v0 && last.v1 === q.v1 && last.u1 === q.u0) {
          last.u1 = q.u1;
        } else {
          uMerged.push({ ...q });
        }
      }
      // Merge along V where U matches
      uMerged.sort((a, b) => a.u0 - b.u0 || a.u1 - b.u1 || a.v0 - b.v0);
      const vMerged = [];
      for (const q of uMerged) {
        const last = vMerged[vMerged.length - 1];
        if (last && last.u0 === q.u0 && last.u1 === q.u1 && last.v1 === q.v0) {
          last.v1 = q.v1;
        } else {
          vMerged.push({ ...q });
        }
      }
      cur = vMerged;
      if (cur.length === before) break;
    }
    for (const q of cur) merged.push(q);
  }
  return merged;
}

function quadToVerts(q) {
  const p = q.plane / Q, u0 = q.u0 / Q, u1 = q.u1 / Q, v0 = q.v0 / Q, v1 = q.v1 / Q;
  let c0, c1, c2, c3, n;
  if (q.axis === 0) {
    // u = z, v = y; (+1,0,0) = (0,1,0)x(0,0,1)? Wait: (0,0,1)x(0,1,0)=(-1,0,0), so for +X: (u0,v0)->(u0,v1)->(u1,v1)->(u1,v0)
    if (q.sign > 0) { c0=[p,v0,u0]; c1=[p,v1,u0]; c2=[p,v1,u1]; c3=[p,v0,u1]; n=[1,0,0]; }
    else            { c0=[p,v0,u0]; c1=[p,v0,u1]; c2=[p,v1,u1]; c3=[p,v1,u0]; n=[-1,0,0]; }
  } else if (q.axis === 1) {
    // u = x, v = z; (1,0,0)x(0,0,1)=(0,-1,0), so for +Y: (u0,v0)->(u0,v1)->(u1,v1)->(u1,v0)
    if (q.sign > 0) { c0=[u0,p,v0]; c1=[u0,p,v1]; c2=[u1,p,v1]; c3=[u1,p,v0]; n=[0,1,0]; }
    else            { c0=[u0,p,v0]; c1=[u1,p,v0]; c2=[u1,p,v1]; c3=[u0,p,v1]; n=[0,-1,0]; }
  } else {
    // u = x, v = y; (1,0,0)x(0,1,0)=(0,0,1), so for +Z: (u0,v0)->(u1,v0)->(u1,v1)->(u0,v1)
    if (q.sign > 0) { c0=[u0,v0,p]; c1=[u1,v0,p]; c2=[u1,v1,p]; c3=[u0,v1,p]; n=[0,0,1]; }
    else            { c0=[u0,v0,p]; c1=[u0,v1,p]; c2=[u1,v1,p]; c3=[u1,v0,p]; n=[0,0,-1]; }
  }
  return { c0, c1, c2, c3, n };
}

function buildGlbBuffer(name, quads, freeTris, palette) {
  const byMat = new Map();
  const getBucket = (m) => {
    let b = byMat.get(m);
    if (!b) { b = { pos: [], norm: [], idx: [], uv:[] }; byMat.set(m, b); }
    return b;
  };

  for (const q of quads) {
    const b = getBucket(q.mat);
    const { c0, c1, c2, c3, n } = quadToVerts(q);
    const base = b.pos.length / 3;
    b.pos.push(...c0, ...c1, ...c2, ...c3);
    if(q.mat==='KitSlot_lod_window') for(const p of [c0,c1,c2,c3])
      b.uv.push((p[q.axis===0?2:0]*Q-q.u0)/(q.u1-q.u0), (p[1]*Q-q.v0)/(q.v1-q.v0));
    for (let k = 0; k < 4; k++) b.norm.push(...n);
    b.idx.push(base, base + 1, base + 2, base, base + 2, base + 3);
  }
  for (const t of freeTris) {
    const b = getBucket(t.mat);
    const base = b.pos.length / 3;
    b.pos.push(...t.v);
    b.norm.push(...t.n, ...t.n, ...t.n);
    b.idx.push(base, base + 1, base + 2);
  }

  const materials = [];
  const primitives = [];
  const accessors = [];
  const bufferViews = [];
  const binChunks = [];
  let byteOffset = 0;

  const pushChunk = (typedArr, target) => {
    const raw = Buffer.from(typedArr.buffer, typedArr.byteOffset, typedArr.byteLength);
    const pad = (4 - (raw.length % 4)) % 4;
    const bvIdx = bufferViews.length;
    bufferViews.push({ buffer: 0, byteOffset, byteLength: raw.length, target });
    binChunks.push(raw);
    if (pad) binChunks.push(Buffer.alloc(pad));
    byteOffset += raw.length + pad;
    return bvIdx;
  };

  let outTris = 0;
  for (const [matName, b] of byMat) {
    if (b.idx.length === 0) continue;
    const hardware=matName.startsWith('KitSlot_door_hardware_') || matName==='KitSlot_rainwater';
    const isDoorGlass=matName.startsWith('KitSlot_door_glass_');
    const srgb = (matName==='KitSlot_lod_window'?palette.KitSlot_glass:palette[matName]) ?? (hardware ? [0.62,0.64,0.63] : isDoorGlass ? [0.40,0.57,0.59] :
      matName.startsWith('KitSlot_door_steel_') ? [0.52,0.56,0.56] : matName.startsWith('KitSlot_door_casing_') ?
      [0.77,0.75,0.70] : matName==='KitSlot_door_int' ? BASE_SRGB.KitSlot_door : BASE_SRGB.KitSlot_wall);
    const matIdx = materials.length;
    const isGlass = matName === 'KitSlot_glass' || matName==='KitSlot_lod_window' || isDoorGlass;
    materials.push({
      name: matName,
      doubleSided: false,
      pbrMetallicRoughness: {
        baseColorFactor: [srgbToLinear(srgb[0]), srgbToLinear(srgb[1]), srgbToLinear(srgb[2]), 1.0],
        metallicFactor: hardware ? 0.85 : isGlass ? 0.25 : 0.04,
        roughnessFactor: hardware ? 0.32 : isGlass ? 0.22 : 0.85
      }
    });

    const posArr = new Float32Array(b.pos);
    const normArr = new Float32Array(b.norm);
    const vCount = posArr.length / 3;
    const useU32 = vCount > 65535;
    const idxArr = useU32 ? new Uint32Array(b.idx) : new Uint16Array(b.idx);
    outTris += b.idx.length / 3;

    let minX = 1e9, minY = 1e9, minZ = 1e9, maxX = -1e9, maxY = -1e9, maxZ = -1e9;
    for (let i = 0; i < vCount; i++) {
      const x = posArr[i*3], y = posArr[i*3+1], z = posArr[i*3+2];
      if (x < minX) minX = x; if (x > maxX) maxX = x;
      if (y < minY) minY = y; if (y > maxY) maxY = y;
      if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
    }

    const posBv = pushChunk(posArr, 34962);
    const normBv = pushChunk(normArr, 34962);
    const idxBv = pushChunk(idxArr, 34963);

    const posAcc = accessors.length;
    accessors.push({ bufferView: posBv, componentType: 5126, count: vCount, type: 'VEC3', min: [minX, minY, minZ], max: [maxX, maxY, maxZ] });
    const normAcc = accessors.length;
    accessors.push({ bufferView: normBv, componentType: 5126, count: vCount, type: 'VEC3' });
    const idxAcc = accessors.length;
    accessors.push({ bufferView: idxBv, componentType: useU32 ? 5125 : 5123, count: idxArr.length, type: 'SCALAR' });

    const attributes={POSITION:posAcc,NORMAL:normAcc};
    if(b.uv.length) {
      const view=pushChunk(new Float32Array(b.uv),34962);
      attributes.TEXCOORD_0=accessors.length;
      accessors.push({bufferView:view,componentType:5126,count:vCount,type:'VEC2'});
    }
    primitives.push({ attributes, indices: idxAcc, material: matIdx });
  }

  const binBuf = Buffer.concat(binChunks);
  const gltf = {
    asset: { version: '2.0', generator: 'Zombera Lossless Kit Builder' },
    scene: 0,
    scenes: [{ nodes: [0] }],
    nodes: [{ name, mesh: 0 }],
    meshes: [{ name, primitives }],
    materials,
    accessors,
    bufferViews,
    buffers: [{ byteLength: binBuf.length }]
  };

  let jsonBuf = Buffer.from(JSON.stringify(gltf), 'utf8');
  const jsonPad = (4 - (jsonBuf.length % 4)) % 4;
  if (jsonPad) jsonBuf = Buffer.concat([jsonBuf, Buffer.alloc(jsonPad, 0x20)]);

  const totalLen = 12 + 8 + jsonBuf.length + 8 + binBuf.length;
  const header = Buffer.alloc(12);
  header.write('glTF', 0);
  header.writeUInt32LE(2, 4);
  header.writeUInt32LE(totalLen, 8);

  const jsonHdr = Buffer.alloc(8);
  jsonHdr.writeUInt32LE(jsonBuf.length, 0);
  jsonHdr.writeUInt32LE(0x4E4F534A, 4); // JSON

  const binHdr = Buffer.alloc(8);
  binHdr.writeUInt32LE(binBuf.length, 0);
  binHdr.writeUInt32LE(0x004E4942, 4); // BIN

  return { glb: Buffer.concat([header, jsonHdr, jsonBuf, binHdr, binBuf]), outTris };
}

function publishFile(target, bytes) {
  const pending = target + '.' + process.pid + '.tmp';
  try {
    fs.writeFileSync(pending, bytes, {flag:'wx'});
    fs.renameSync(pending, target);
  } finally {
    if (fs.existsSync(pending)) fs.unlinkSync(pending);
  }
}

function main() {
  fs.mkdirSync(OUT_DIR, { recursive: true });
  const lodDir=path.join(OUT_DIR,'lod');
  fs.mkdirSync(lodDir,{recursive:true});
  const files = fs.readdirSync(OBJ_DIR).filter(f => f.endsWith('.obj')).sort();
  const indexPath = path.join(OUT_DIR,'index.json');
  const previousEntries = fs.existsSync(indexPath) ? JSON.parse(fs.readFileSync(indexPath,'utf8')) : [];
  const existing = new Map(previousEntries.map(entry => [entry.name, entry]));
  const index = [];
  const architecture = {version:1,kits:{}};
  let totRawTris = 0, totOutTris = 0, totBytes = 0;
  const t0 = Date.now();

  for (const f of files) {
    const name = f.slice(0, -4);
    if (FILTER && !FILTER.test(name)) continue;
    const layPath = path.join(LAY_DIR, name + '.json');
    const layout = JSON.parse(fs.readFileSync(layPath,'utf8').replace(/^\uFEFF/,''));
    const spec = layout.spec ?? '';
    const parsed = parseObj(path.join(OBJ_DIR, f), residentialSashStyle(name, spec), layout, name);
    // The exterior pool hides the interior group. Culling across that boundary would
    // delete exterior wall faces wherever a stair or partition meets the shell.
    const exterior = [], interior = [];
    for (const q of parsed.rawQuads) {
      (q.mat.endsWith('_int') || q.mat === 'KitSlot_stair' ? interior : exterior).push(q);
    }
    const optQuads = optimizeQuads(exterior).concat(optimizeQuads(interior));
    const pal = paletteForBuilding(name, spec);
    const { glb, outTris } = buildGlbBuffer(name, optQuads, parsed.freeTris, pal);
    const lod=buildGlbBuffer(name, unionCoplanar(optimizeQuads(parsed.lod.quads)).concat(parsed.lod.panes()), parsed.lod.tris, pal);
    architecture.kits[name] = parsed.architecture;

    publishFile(path.join(OUT_DIR, name + '.glb'), glb);
    publishFile(path.join(lodDir,name+'.glb'),lod.glb);
    index.push({
      ...existing.get(name),
      name,
      width: +parsed.width.toFixed(3),
      depth: +parsed.depth.toFixed(3),
      height: +parsed.height.toFixed(3),
      ...(parsed.height>parsed.placementHeight+.001?{placementHeight:+parsed.placementHeight.toFixed(3)}:{}),
      file: name + '.glb'
    });
    totRawTris += parsed.rawTriCount;
    totOutTris += outTris;
    totBytes += glb.length;
    console.log(`  ${name.padEnd(28)} raw=${parsed.rawTriCount} -> clean=${outTris} tris sashes=${parsed.sashes} entrances=${parsed.architecture.doors.length} profiles=${JSON.stringify(parsed.profiles)} features=${JSON.stringify(parsed.features)}`);
  }
  if (!FILTER) {
    publishFile(indexPath, JSON.stringify(index, null, 2));
    publishFile(path.join(OUT_DIR, 'architecture.json'), JSON.stringify(architecture));
  } else {
    const archPath=path.join(OUT_DIR,'architecture.json');
    const previous=fs.existsSync(archPath)?JSON.parse(fs.readFileSync(archPath,'utf8')):{version:1,kits:{}};
    Object.assign(previous.kits,architecture.kits);
    publishFile(archPath,JSON.stringify(previous));
  }
  console.log(`DONE ${index.length} models in ${((Date.now()-t0)/1000).toFixed(1)}s: ${totRawTris} raw -> ${totOutTris} output tris (${(totBytes/1048576).toFixed(1)} MB)`);
}

main();
