// Entry fittings use the outward face of a real wall panel as their mounting plane.
import { basis, fits, fixedBox, quad } from './kit-feature-mesh.mjs';

const iron = 'KitSlot_entry_enamel',
  glass = 'KitSlot_entry_diffuser';
const oval = Array.from({ length: 12 }, (_, i) => [Math.cos((i * Math.PI) / 6), Math.sin((i * Math.PI) / 6)]);
const square = [
  [-1, -1],
  [1, -1],
  [1, 1],
  [-1, 1],
];

// Store the optical centre on the diffuser face. The runtime offsets the emitter clear of its housing.
function recordLight(ctx, kind, center, normal, push) {
  const [x, y, z] = center.map((v) => Math.round(v * 10000) / 10000);
  const [nx, ny, nz] = normal;
  const lights = (ctx.architecture.entryLights ??= []);
  if (!lights.some((l) => l.x === x && l.y === y && l.z === z && l.nx === nx && l.ny === ny && l.nz === nz))
    lights.push({ x, y, z, nx, ny, nz, push, kind });
}

// Closed sides between two rings. Each ring supplies an outward reference for either kit handedness.
function sides(ctx, mat, a, b, normals) {
  for (let i = 0; i < a.length; i++) {
    const j = (i + 1) % a.length;
    quad(ctx, mat, a[i], a[j], b[j], b[i], normals[i]);
  }
}

function bulkhead(ctx, f, u, y, wall) {
  const ring = (w, h, d) => oval.map(([x, v]) => f.p(u + x * w, y + v * h, wall + d));
  const normals = oval.map(([x, v], i) => f.p(x + oval[(i + 1) % 12][0], v + oval[(i + 1) % 12][1], 0.4));
  const base = ring(0.102, 0.169, 0),
    rim = ring(0.106, 0.172, 0.032),
    opening = ring(0.088, 0.151, 0.042);
  const lens = ring(0.075, 0.132, 0.068),
    crown = ring(0.036, 0.065, 0.082);
  const center = f.p(u, y, wall + 0.085);
  sides(ctx, iron, base, rim, normals);
  sides(ctx, iron, rim, opening, normals);
  sides(ctx, glass, opening, lens, normals);
  sides(ctx, glass, lens, crown, normals);
  sides(
    ctx,
    glass,
    crown,
    crown.map(() => center),
    normals,
  );
  fixedBox(ctx, iron, f, u, y, wall + 0.079, 0.174, 0.016, 0.017);
  recordLight(ctx, 'bulkhead', center, f.p(0, 0, 1), 0.1);
}

function lantern(ctx, f, u, y, wall) {
  const at = wall + 0.137;
  const ring = (half, high) => square.map(([x, z]) => f.p(u + half * x, y + high, at + half * z));
  const normal = square.map(([x, z], i) => f.p(x + square[(i + 1) % 4][0], 0, z + square[(i + 1) % 4][1]));
  fixedBox(ctx, iron, f, u, y + 0.015, wall + 0.012, 0.085, 0.157, 0.024);
  fixedBox(ctx, iron, f, u, y + 0.06, wall + 0.068, 0.03, 0.035, 0.101);
  const lower = ring(0.07, -0.112),
    upper = ring(0.089, 0.094);
  sides(ctx, iron, ring(0.038, -0.144), lower, normal);
  sides(ctx, glass, lower, upper, normal);
  // Four narrow glazing bars follow the taper of the lantern rather than covering its glass.
  for (const [x, z] of square) {
    const a = f.p(u + x * 0.071, y - 0.112, at + z * 0.071),
      b = f.p(u + x * 0.09, y + 0.094, at + z * 0.09);
    quad(
      ctx,
      iron,
      a,
      f.p(u + x * 0.061, y - 0.112, at + z * 0.071),
      f.p(u + x * 0.08, y + 0.094, at + z * 0.09),
      b,
      f.p(0, 0, z),
    );
    quad(
      ctx,
      iron,
      a,
      f.p(u + x * 0.071, y - 0.112, at + z * 0.061),
      f.p(u + x * 0.09, y + 0.094, at + z * 0.08),
      b,
      f.p(x, 0, 0),
    );
  }
  sides(ctx, iron, upper, ring(0.106, 0.103), normal);
  sides(ctx, iron, ring(0.106, 0.103), ring(0.024, 0.172), normal);
  fixedBox(ctx, iron, f, u, y + 0.177, at, 0.048, 0.012, 0.048);
  fixedBox(ctx, iron, f, u, y - 0.144, at, 0.076, 0.01, 0.076);
  const front = [lower[2], lower[3], upper[2], upper[3]];
  const center = front[0].map((_, axis) => front.reduce((sum, v) => sum + v[axis], 0) / front.length);
  recordLight(ctx, 'lantern', center, f.p(0, 0, 1), 0.1);
}

function supportedDepth(ctx, door, f, u, y, w, h) {
  const depth = (f.normal === 0 ? door.x : door.z) * f.sign;
  let outside = -Infinity;
  for (const q of ctx.quads) {
    if (q.mat !== 'KitSlot_wall' || q.axis !== f.normal || q.sign !== f.sign) continue;
    const plane = (q.plane * f.sign) / 1000;
    if (plane < depth - 0.12 || plane > depth + 0.25) continue;
    if (q.u0 <= (u - w) * 1000 && q.u1 >= (u + w) * 1000 && q.v0 <= (y - h) * 1000 && q.v1 >= (y + h) * 1000)
      outside = Math.max(outside, plane);
  }
  return outside;
}

function blocked(ctx, f, u, y, wall, depth, h) {
  const a = f.p(u - 0.12, y - h, wall + 0.002),
    b = f.p(u + 0.12, y + h, wall + depth);
  if (!fits(ctx, a) || !fits(ctx, b)) return true;
  const min = a.map((v, i) => Math.min(v, b[i])),
    max = a.map((v, i) => Math.max(v, b[i]));
  return ctx.parts.some(
    (p) =>
      ['opening', 'sign', 'canopy', 'canopyPost'].includes(p.kind) &&
      p.lo.every((v, i) => v < max[i] && p.hi[i] > min[i]),
  );
}

function place(ctx, door, home) {
  const f = basis(door.axis, door.nx || door.nz),
    center = f.along === 0 ? door.x : door.z;
  const heritage = door.profile === 'heritage-entry',
    y = door.y + (heritage ? 1.78 : 1.9),
    depth = heritage ? 0.246 : 0.093;
  for (const side of [1, -1]) {
    for (const inset of [0.25, 0.39, 0.55]) {
      const u = center + side * (door.width / 2 + inset);
      const wall = supportedDepth(ctx, door, f, u, y, 0.11, 0.18);
      if (!Number.isFinite(wall) || blocked(ctx, f, u, y, wall, depth, 0.18)) continue;
      if (heritage) lantern(ctx, f, u, y, wall);
      else bulkhead(ctx, f, u, y, wall);
      const by = door.y + 1.17,
        backing = supportedDepth(ctx, door, f, u, by, 0.025, 0.045);
      const bell = home && Number.isFinite(backing) && !blocked(ctx, f, u, by, backing, 0.039, 0.045);
      if (bell) {
        fixedBox(ctx, iron, f, u, by, backing + 0.011, 0.045, 0.085, 0.022);
        fixedBox(ctx, 'KitSlot_door_casing_ext', f, u, by, backing + 0.024, 0.024, 0.028, 0.006);
      }
      return { heritage, bell };
    }
  }
  return null;
}

// A fully glazed entrance can carry a recessed downlight in an actual overhead slab.
function fitSoffitLight(ctx, door) {
  if (door.kind !== 'storefront') return false;
  let mount,
    nearest = Infinity;
  for (const p of ctx.parts) {
    if (p.kind !== 'canopy') continue;
    const x = (p.lo[0] + p.hi[0]) / 2,
      z = (p.lo[2] + p.hi[2]) / 2,
      y = p.lo[1];
    if (
      p.hi[0] - p.lo[0] < 0.2 ||
      p.hi[2] - p.lo[2] < 0.2 ||
      y < door.y + door.height + 0.12 ||
      y > door.y + 4.5
    )
      continue;
    const dx = x - door.x,
      dz = z - door.z,
      out = dx * door.nx + dz * door.nz,
      across = dx * door.nz - dz * door.nx;
    if (out < 0.28 || out > 1.5 || Math.abs(across) > 0.8) continue;
    const score = across * across + (out - 0.7) * (out - 0.7);
    if (score < nearest) {
      nearest = score;
      mount = [x, y, z];
    }
  }
  if (!mount) return false;
  const [x, y, z] = mount;
  const bearing = ctx.quads.some(
    (q) =>
      q.axis === 1 &&
      q.sign === -1 &&
      Math.abs(q.plane - y * 1000) < 1 &&
      q.u0 <= (x - 0.09) * 1000 &&
      q.u1 >= (x + 0.09) * 1000 &&
      q.v0 <= (z - 0.09) * 1000 &&
      q.v1 >= (z + 0.09) * 1000,
  );
  if (!bearing) return false;
  const ring = (r, drop) => oval.map(([a, b]) => [x + a * r, y - drop, z + b * r]);
  const normals = oval.map(([a, b]) => [a, -0.1, b]);
  const center = [x, y - 0.027, z];
  sides(ctx, iron, ring(0.09, 0), ring(0.09, 0.014), normals);
  sides(
    ctx,
    iron,
    ring(0.09, 0.014),
    ring(0.068, 0.021),
    oval.map(() => [0, -1, 0]),
  );
  sides(
    ctx,
    glass,
    ring(0.068, 0.021),
    oval.map(() => center),
    oval.map(() => [0, -1, 0]),
  );
  recordLight(ctx, 'downlight', center, [0, -1, 0], 0.09);
  return true;
}

export function fitEntryLights(ctx) {
  const doors = ctx.architecture.doors,
    primary = doors.filter((d) => d.kind === 'front_door' || d.kind === 'storefront');
  const home = Boolean(ctx.sashStyle);
  const selected = primary.length
    ? primary
    : doors.filter((d) => d.profile !== 'sectional' && d.profile !== 'service').slice(0, 1);
  const stats = { entryLanterns: 0, entryBulkheads: 0, entryButtons: 0, entryDownlights: 0 };
  const start = ctx.tris.length;
  for (const d of selected) {
    const part = place(ctx, d, home);
    if (!part) {
      if (fitSoffitLight(ctx, d)) stats.entryDownlights++;
      continue;
    }
    stats[part.heritage ? 'entryLanterns' : 'entryBulkheads']++;
    if (part.bell) stats.entryButtons++;
  }
  for (let i = start; i < ctx.tris.length; i++) ctx.tris[i].nearOnly = true;
  ctx.architecture.entryLights?.sort((a, b) => a.x - b.x || a.z - b.z || a.y - b.y || a.nx - b.nx || a.nz - b.nz);
  return stats;
}
