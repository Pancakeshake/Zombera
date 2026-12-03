import { basis, fixedBox } from './kit-feature-mesh.mjs';

const steel = 'KitSlot_entry_enamel';

function plannedOpening(layout, frame, door, cx, cz) {
  const center = frame.along === 0 ? door.x + cx : cz - door.z;
  const line = frame.normal === 0 ? door.x + cx : cz - door.z;
  return layout.site.some((site) => {
    const part = layout.parts?.[site.part];
    if (part?.kind !== 'balcony' || site.level !== door.level || site.rect?.length !== 4) return false;
    const [x, z, u, v] = site.rect;
    const lo = frame.along === 0 ? x : z,
      hi = frame.along === 0 ? u : v;
    const near = frame.normal === 0 ? [x, u] : [z, v];
    return center >= lo - 0.002 && center <= hi + 0.002 && near.some((n) => Math.abs(n - line) < 0.002);
  });
}

function fitGuard(ctx, f, door, floorY) {
  const along = f.along === 0 ? door.x : door.z;
  const wall = (f.normal === 0 ? door.x : door.z) * f.sign;
  const allowance = f.outer(ctx.envelope) - wall;
  // This is the thin guard for flush openings. A real projecting platform needs its own slab.
  if (allowance < 0.06 || allowance > 0.15) return false;
  const outside = f.outer(ctx.envelope) - 0.002,
    span = door.width + 0.18;
  const member = (u, y, d, w, h, t, nearOnly = false) => {
    const first = ctx.tris.length;
    fixedBox(ctx, steel, f, along + u, floorY + y, d, w, h, t);
    // At city distance the guard is viewed from outside. Keep its outward silhouettes in one batch.
    for (let i = first; i < ctx.tris.length; i++) {
      if (nearOnly || ctx.tris[i].n[f.normal] * f.sign < 0.999) ctx.tris[i].nearOnly = true;
    }
  };
  for (const side of [-1, 1]) {
    const u = (side * span) / 2;
    member(u, 0.595, outside - 0.017, 0.031, 1.035, 0.034);
    for (const h of [0.15, 0.9]) member(u, h, wall + 0.028, 0.078, 0.095, 0.052, true);
  }
  member(0, 1.125, outside - 0.021, span + 0.065, 0.044, 0.042);
  member(0, 0.084, outside - 0.012, span, 0.026, 0.024);
  // A narrow band leaves the outward lever free. The open intervals above it remain below 100 mm.
  member(0, 0.975, outside - 0.011, span, 0.017, 0.022);
  member(0, 1.072, outside - 0.011, span, 0.017, 0.022);
  const spaces = Math.ceil(span / 0.103);
  for (let i = 1; i < spaces; i++)
    member(-span / 2 + (span * i) / spaces, 0.53, outside - 0.011, 0.013, 0.872, 0.016, i % 3 !== 0);
  return true;
}

export function guardJulietOpenings(ctx) {
  if (!Array.isArray(ctx.layout.site)) return 0;
  let count = 0;
  for (const floor of ctx.architecture.upperFloors ?? []) {
    for (const door of floor.doors) {
      const f = basis(door.axis, door.nx || door.nz);
      if (!plannedOpening(ctx.layout, f, door, ctx.cx, ctx.cz)) continue;
      const x = door.x + door.nx * 0.3,
        z = door.z + door.nz * 0.3;
      if (floor.floorRects.some(([l, b, r, t]) => x >= l && x <= r && z >= b && z <= t)) continue;
      if (fitGuard(ctx, f, door, floor.baseY)) count++;
    }
  }
  return count;
}
