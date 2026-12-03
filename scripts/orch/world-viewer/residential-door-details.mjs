// Architectural joinery in the assembler's millimetre coordinates. Preserve the original
// jamb and leaf perimeter. Cut panel fields and lights into the two real faces of each leaf.
import {quad} from './kit-feature-mesh.mjs';
function faceRect(quads, f, mat, l, r, b, t, offset = 0) {
  if (l < r && b < t) quads.push({ ...f, mat, u0: l, u1: r, v0: b, v1: t, plane: f.plane + f.sign * offset });
}

function hardwareBox(quads, f, mat, l, r, b, t, rear, front) {
  if (front <= rear) return;
  faceRect(quads, f, mat, l, r, b, t, front);
  if (rear > 0) faceRect(quads, { ...f, sign: -f.sign }, mat, l, r, b, t, -rear);
  const d0 = f.plane + f.sign * rear,
    d1 = f.plane + f.sign * front,
    lo = Math.min(d0, d1),
    hi = Math.max(d0, d1);
  const cross = 2 - f.axis;
  for (const [plane, sign] of [
    [l, -1],
    [r, 1],
  ])
    quads.push({ mat, axis: cross, plane, sign, u0: lo, u1: hi, v0: b, v1: t });
  const span = f.axis === 0 ? { u0: lo, u1: hi, v0: l, v1: r } : { u0: l, u1: r, v0: lo, v1: hi };
  for (const [plane, sign] of [
    [b, -1],
    [t, 1],
  ])
    quads.push({ mat, axis: 1, plane, sign, ...span });
}

function field(l, r, b, t, glass = false) {
  return { l, r, b, t, glass };
}

function fieldsFor(profile, l, r, b, t) {
  const w = r - l,
    h = t - b,
    mid = Math.round((l + r) / 2),
    lock = b + 935;
  const stile = Math.round(Math.min(126, w * 0.14)),
    L = l + stile,
    R = r - stile;
  const a = b + Math.min(245, Math.round(h * 0.14)),
    z = t - Math.min(150, Math.round(h * 0.09));
  switch (profile) {
    case 'heritage-entry':
    case 'fielded': {
      const cols =
        w >= 580
          ? [
              [L, mid - 31],
              [mid + 31, R],
            ]
          : [[L, R]];
      const sill = profile === 'heritage-entry' ? lock + 180 : lock + 60;
      return cols.flatMap(([x, u]) => [field(x, u, a, lock - 60), field(x, u, sill, z)]);
    }
    case 'shaker':
      return [field(L, R, a, lock - 55), field(L, R, lock + 60, z)];
    case 'privacy':
      return [field(L, R, a, z)];
    case 'modern-entry':
      return [field(L, L + Math.round((R - L) * 0.37), lock + 90, z, true), field(L, R, a, lock - 100)];
    case 'vision':
      return [field(L, L + Math.min(200, R - L), t - 870, z, true)];
    case 'glazed-entry':
    case 'storefront':
      return [field(l + 62, r - 62, b + (profile === 'storefront' ? 200 : 650), t - 75, true)];
    case 'sectional': {
      const n = Math.max(3, Math.round(h / 540)),
        bands = [];
      const cols = w > 2500 ? 3 : w > 1350 ? 2 : 1;
      for (let row = 0; row < n; row++)
        for (let col = 0; col < cols; col++)
          bands.push(
            field(
              Math.round(l + (w * col) / cols) + 60,
              Math.round(l + (w * (col + 1)) / cols) - 60,
              Math.round(b + (h * row) / n) + 46,
              Math.round(b + (h * (row + 1)) / n) - 46
            )
          );
      return bands;
    }
    default:
      return [];
  }
}

// Fill each opaque rail/stile only once. Vision lights have an actual hole on both faces.
function faceAroundFields(quads, f, mat, l, r, b, t, fields) {
  const cuts = [...new Set([b, t, ...fields.flatMap((h) => [h.b, h.t])])].sort((a, c) => a - c);
  for (let i = 1; i < cuts.length; i++) {
    const bottom = cuts[i - 1],
      top = cuts[i];
    let start = l;
    for (const hole of fields.filter((h) => h.b <= bottom && h.t >= top).sort((a, c) => a.l - c.l)) {
      faceRect(quads, f, mat, start, hole.l, bottom, top);
      start = hole.r;
    }
    faceRect(quads, f, mat, start, r, bottom, top);
  }
}

function reveal(quads, tris, f, door, h, thickness) {
  const recess = h.glass
    ? Math.max(2, Math.round(thickness / 2) - 2)
    : Math.min(14, Math.floor(thickness / 3));
  const bevel = h.glass ? 12 : door.profile === 'sectional' ? 16 : 22;
  const point = (u, v, depth) => {
    const p = f.plane + f.sign * depth;
    return (f.axis === 0 ? [p, v, u] : [u, v, p]).map((mm) => mm / 1000);
  };
  const ring = (l, r, b, t, depth) => [
    point(l, b, depth),
    point(r, b, depth),
    point(r, t, depth),
    point(l, t, depth),
  ];
  const edge = ring(h.l, h.r, h.b, h.t, 0);
  const inner = ring(h.l + bevel, h.r - bevel, h.b + bevel, h.t - bevel, -recess);
  function emit(a, b, c) {
    const ux = b[0] - a[0],
      uy = b[1] - a[1],
      uz = b[2] - a[2];
    const vx = c[0] - a[0],
      vy = c[1] - a[1],
      vz = c[2] - a[2];
    const n = [uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx];
    const sign = n[f.axis] * f.sign < 0 ? -1 : 1,
      len = Math.hypot(...n);
    tris.push({
      mat: door.leaf,
      v: sign > 0 ? [...a, ...b, ...c] : [...a, ...c, ...b],
      n: n.map((k) => (k * sign) / len),
    });
  }
  for (let i = 0; i < 4; i++) {
    const j = (i + 1) % 4;
    emit(edge[i], edge[j], inner[j]);
    emit(edge[i], inner[j], inner[i]);
  }
  faceRect(
    quads,
    f,
    h.glass ? door.glass : door.leaf,
    h.l + bevel,
    h.r - bevel,
    h.b + bevel,
    h.t - bevel,
    -recess
  );
  if (h.glass && door.profile === 'storefront') printGlassBand(quads, f, h, bevel, recess);
}

// Two-tone ceramic ink on the glass stays visible against both bright interiors and dark pavement.
function printGlassBand(quads, f, h, bevel, recess) {
  const lo = h.l + bevel + 30, hi = h.r - bevel - 30;
  if (hi - lo < 140) return;
  const count = Math.min(12, Math.floor((hi - lo) / 106));
  const stride = (hi - lo) / count;
  for (const height of [960, 1430]) {
    const y = f.v0 + height;
    if (y - 25 < h.b + bevel || y + 25 > h.t - bevel) continue;
    for (let i = 0; i < count; i++) {
      const x = Math.round(lo + (i + 0.5) * stride);
      faceRect(quads, f, 'KitSlot_door_frit_ext', x - 25, x + 25, y - 12, y + 17, 2 - recess);
      faceRect(quads, f, 'KitSlot_door_frit_edge_ext', x - 25, x + 25, y - 18, y - 12, 2 - recess);
    }
  }
}

function latch(quads, f, door, l, r, rightLatch, space) {
  if (space < 9 || r - l < 350) return;
  const d = Math.min(60, space),
    plate = Math.max(2, Math.round(d * 0.13)),
    stem = Math.round(d * 0.72);
  const x = rightLatch ? r - 63 : l + 63,
    y = f.v0 + 945,
    hand = rightLatch ? -1 : 1;
  const box = (left, right, b, t, back, front) =>
    hardwareBox(quads, f, door.hardware, left, right, b, t, back, front);
  if (door.profile === 'sectional') {
    const at = Math.round((l + r) / 2);
    box(at - 86, at - 64, f.v0 + 540, f.v0 + 566, 0, stem);
    box(at + 64, at + 86, f.v0 + 540, f.v0 + 566, 0, stem);
    box(at - 86, at + 86, f.v0 + 537, f.v0 + 567, stem, d);
  } else if (door.profile === 'storefront' || door.profile === 'glazed-entry') {
    box(x - 9, x + 9, y - 150, y - 130, 0, stem);
    box(x - 9, x + 9, y + 130, y + 150, 0, stem);
    box(x - 12, x + 12, y - 160, y + 160, stem, d);
  } else {
    box(x - 19, x + 19, y - 65, y + 47, 0, plate);
    box(x - 10, x + 10, y - 11, y + 11, plate, stem);
    const end = x + hand * 104;
    box(Math.min(x, end) - 6, Math.max(x, end) + 6, y - 9, y + 9, stem, d);
    if ((door.profile === 'service' || door.profile === 'vision') && !hasServicePlate(door, l, r, space))
      faceRect(quads, f, door.hardware, l + 28, r - 28, f.v0 + 24, f.v0 + 205, Math.min(2, space));
  }
}

function hasServicePlate(door, l, r, space) {
  return door.scope === 'ext' && door.profile === 'service' && r - l >= 520 && space >= 3;
}

function servicePlate(quads, f, l, r, space) {
  const mat = 'KitSlot_service_kickplate_ext';
  hardwareBox(quads, f, mat, l + 25, r - 25, f.v0 + 33, f.v0 + 238, 0, 3);
  if (space < 5) return;
  for (const x of [l + 39, r - 39])
    for (const y of [f.v0 + 49, f.v0 + 222])
      hardwareBox(quads, f, mat, x - 3, x + 3, y - 3, y + 3, 3, 5);
}

function letterplate(quads,tris,f,h,thickness,space) {
  const mat='KitSlot_letterplate_ext', {l,r,b,t}=h,depth=Math.min(12,space);
  const p=(u,y,d)=>(f.axis===0?[f.plane+f.sign*d,y,u]:[u,y,f.plane+f.sign*d]).map(n=>n/1000);
  const normal=[0,0,0];normal[f.axis]=f.sign;
  for(const [x,z] of [[l-11,l],[r,r+11]]) hardwareBox(quads,f,mat,x,z,b-11,t+11,0,3);
  for(const [y,z] of [[b-11,b],[t,t+11]]) hardwareBox(quads,f,mat,l,r,y,z,0,3);
  const sleeve=Math.round(thickness/2);
  for(const [x,sign] of [[l,1],[r,-1]]){
    const n=[0,0,0];n[2-f.axis]=sign;
    quad({tris},mat,p(x,b,0),p(x,t,0),p(x,t,-sleeve),p(x,b,-sleeve),n);
  }
  for(const [y,sign] of [[b,1],[t,-1]])
    quad({tris},mat,p(l,y,0),p(r,y,0),p(r,y,-sleeve),p(l,y,-sleeve),[0,sign,0]);
  hardwareBox(quads,f,mat,l+2,r-2,t-3,t+4,3,Math.min(depth,7));
  quad({tris},mat,p(l+2,t,6),p(r-2,t,6),p(r-2,b+4,depth),p(l+2,b+4,depth),normal);
}

export function doorSplitMm(door, width) {
  if (door.profile === 'sectional' || width < 1300) return null;
  return !door.isDouble && width < 1600 ? 860 : Math.round(width / 2);
}

function faceOfLeaf(quads, tris, f, door, thickness, space) {
  const splitOffset = doorSplitMm(door, f.u1 - f.u0);
  const split = f.u0 + splitOffset;
  const leaves =
    splitOffset !== null
      ? [
          [f.u0, split - 2, true],
          [split + 2, f.u1, false],
        ]
      : [[f.u0, f.u1, true]];
  for (const [l, r, rightLatch] of leaves) {
    const fields = fieldsFor(door.profile, l, r, f.v0, f.v1);
    const mail = door.letterplate && r-l>=640
      ? field(Math.round((l+r)/2)-115,Math.round((l+r)/2)+115,f.v0+995,f.v0+1037) : null;
    if(mail) fields.push(mail);
    faceAroundFields(quads, f, door.leaf, l, r, f.v0, f.v1, fields);
    for (const h of fields) {
      if(h===mail) letterplate(quads,tris,f,h,thickness,space);
      else reveal(quads, tris, f, door, h, thickness);
    }
    latch(quads, f, door, l, r, rightLatch, space);
    if (hasServicePlate(door, l, r, space)) servicePlate(quads, f, l, r, space);
  }
  if (
    space > 30 &&
    ['heritage-entry', 'shaker', 'fielded', 'privacy', 'modern-entry'].includes(door.profile)
  ) {
    // Profile the inside edge of the existing 80 mm jamb. The stop stays fixed when the leaf swings.
    const depth = Math.min(space, 58);
    hardwareBox(quads, f, door.casing, f.u0 - 58, f.u0 - 18, f.v0, f.v1 + 18, 18, depth);
    hardwareBox(quads, f, door.casing, f.u1 + 18, f.u1 + 58, f.v0, f.v1 + 18, 18, depth);
    hardwareBox(quads, f, door.casing, f.u0 - 58, f.u1 + 58, f.v1 + 18, f.v1 + 58, 18, depth);
  }
}

export function assembleDoor(quads, tris, door, kitLimit) {
  const faces = door.faces;
  if (faces.length !== 2 || faces[0].axis !== faces[1].axis || faces[0].sign === faces[1].sign) {
    for (const f of faces) quads.push({ ...f, mat: door.leaf });
    return false;
  }
  const thickness = Math.abs(faces[0].plane - faces[1].plane);
  door.letterplate=door.profile==='heritage-entry' && door.scope==='ext' &&
    faces.every(f=>kitLimit[f.axis]-f.sign*f.plane>=12);
  for (const f of faces) faceOfLeaf(quads, tris, f, door, thickness, kitLimit[f.axis] - f.sign * f.plane);
  return true;
}
