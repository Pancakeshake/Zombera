import { box, fixedBox, tube, quad } from './kit-feature-mesh.mjs';
import { fittingFrame, groundAt, mountRoom, reserve, facePlane } from './kit-fitting-supports.mjs';

function meterCupboard(ctx) {
  const room = ctx.architecture.rooms.filter((r) =>
    /utility|laundry|garage|store|entry/i.test(r.role + ' ' + r.label),
  );
  for (const service of room) {
    const m = mountRoom(ctx, service, 0.45, 0.6, 0.125, [1.56, 1.78]);
    if (!m) continue;
    const { f, u, y, wall } = m,
      mat = 'KitSlot_meter_cupboard';
    fixedBox(ctx, mat, f, u, y, wall + 0.046, 0.404, 0.55, 0.092);
    fixedBox(ctx, mat, f, u, y, wall + 0.1, 0.386, 0.532, 0.014);
    fixedBox(ctx, mat, f, u, y + 0.281, wall + 0.062, 0.432, 0.018, 0.124);
    fixedBox(ctx, mat, f, u + 0.136, y - 0.055, wall + 0.112, 0.025, 0.054, 0.01);
    for (const dy of [-0.165, -0.14, -0.115])
      fixedBox(ctx, mat, f, u - 0.07, y + dy, wall + 0.109, 0.152, 0.009, 0.004);
    return 1;
  }
  return 0;
}
function windowHead(ctx, w) {
  const part = ctx.parts.find((p) => p.kind === 'opening' && p.name === w.id);
  if (!part) return false;
  const { f, u, d } = fittingFrame(w),
    y = part.hi[1] + 0.02;
  const width = part.hi[f.along] - part.lo[f.along] + 0.075;
  const wall = facePlane(ctx, f, u, y + 0.015, d, 0.075, 0.023);
  if (
    !Number.isFinite(wall) ||
    !reserve(ctx, f, u - width / 2, u + width / 2, y - 0.023, y + 0.075, wall + 0.0001, wall + 0.082, w.id)
  )
    return false;
  const mat = 'KitSlot_window_hood',
    top = y + 0.04;
  fixedBox(ctx, mat, f, u, top, wall + 0.004, width, 0.061, 0.008);
  const l = u - width / 2,
    r = u + width / 2;
  quad(
    ctx,
    mat,
    f.p(l, y + 0.025, wall),
    f.p(r, y + 0.025, wall),
    f.p(r, y + 0.004, wall + 0.082),
    f.p(l, y + 0.004, wall + 0.082),
    [0, 1, 0],
  );
  fixedBox(ctx, mat, f, u, y - 0.004, wall + 0.079, width, 0.016, 0.006);
  return true;
}
function scraper(ctx, door) {
  const { f, u, d } = fittingFrame(door);
  for (const side of [-1, 1]) {
    const x = u + side * (door.width / 2 + 0.46),
      p = f.p(x, 0, d + 0.24);
    const y = groundAt(ctx, p[0], p[2], door.y + 0.05);
    // A cast fixture bolts to the authored porch/deck, never to an implied doorstep.
    const stone = y < 0.08;
    if (stone && !/heritage|cottage|farm|period|verandah/i.test(ctx.layout.spec ?? '')) continue;
    if (!reserve(ctx, f, x - 0.17, x + 0.17, y + 0.002, y + 0.195, d + 0.15, d + 0.33)) continue;
    const mat = 'KitSlot_boot_scraper';
    const foot = stone ? y + 0.026 : y;
    if (stone) fixedBox(ctx, 'KitSlot_sill', f, x, y + 0.013, d + 0.24, 0.337, 0.026, 0.179);
    for (const end of [-0.128, 0.128]) {
      fixedBox(ctx, mat, f, x + end, foot + 0.009, d + 0.24, 0.075, 0.018, 0.17);
      fixedBox(ctx, mat, f, x + end, foot + 0.081, d + 0.24, 0.023, 0.144, 0.034);
    }
    fixedBox(ctx, mat, f, x, foot + 0.146, d + 0.24, 0.281, 0.049, 0.008);
    return 1;
  }
  return 0;
}
function postShoe(ctx, post) {
  const [x, , z] = post.lo.map((v, i) => (v + post.hi[i]) / 2),
    w = post.hi[0] - post.lo[0],
    d = post.hi[2] - post.lo[2];
  if (w < 0.06 || w > 0.3 || d < 0.06 || d > 0.3) return false;
  const y = groundAt(ctx, x, z, post.lo[1] + 0.06),
    lo = [
      Math.max(ctx.envelope.lo[0] + 0.001, x - w / 2 - 0.047),
      Math.max(ctx.envelope.lo[2] + 0.001, z - d / 2 - 0.052),
    ],
    hi = [
      Math.min(ctx.envelope.hi[0] - 0.001, x + w / 2 + 0.047),
      Math.min(ctx.envelope.hi[2] - 0.001, z + d / 2 + 0.052),
    ];
  const holes = [];
  for (const dx of [-1, 1])
    for (const dz of [-1, 1]) {
      const px = x + dx * (w / 2 + 0.025),
        pz = z + dz * (d / 2 + 0.028);
      if (px - 0.012 >= lo[0] && px + 0.012 <= hi[0] && pz - 0.012 >= lo[1] && pz + 0.012 <= hi[1])
        holes.push([px, pz]);
    }
  if (holes.length < 2) return false;
  const mat = 'KitSlot_post_shoe';
  box(ctx, mat, [(lo[0] + hi[0]) / 2, y + 0.009, (lo[1] + hi[1]) / 2], [hi[0] - lo[0], 0.018, hi[1] - lo[1]]);
  for (const sign of [-1, 1]) {
    box(ctx, mat, [x, y + 0.076, z + sign * (d / 2 + 0.003)], [w - 0.002, 0.12, 0.006]);
    box(ctx, mat, [x + sign * (w / 2 + 0.003), y + 0.076, z], [0.006, 0.12, d - 0.002]);
  }
  for (const [px, pz] of holes) tube(ctx, mat, [px, y + 0.017, pz], [px, y + 0.032, pz], 0.012, 6);
  return true;
}
function roofAt(tri, x, z) {
  const [ax, ay, az, bx, by, bz, cx, cy, cz] = tri.v;
  const den = (bx - ax) * (cz - az) - (bz - az) * (cx - ax);
  if (Math.abs(den) < 1e-6) return null;
  const u = ((x - ax) * (cz - az) - (z - az) * (cx - ax)) / den,
    v = ((bx - ax) * (z - az) - (bz - az) * (x - ax)) / den;
  if (u < -0.0001 || v < -0.0001 || u + v > 1.0001) return null;
  return ay + u * (by - ay) + v * (cy - ay);
}
function bootOnRoof(ctx, roof, x, z) {
  const y = roofAt(roof, x, z);
  if (y === null || y + 0.87 > ctx.envelope.hi[1] || y < 2.5) return false;
  const points = [
    [-0.19, -0.19],
    [0.19, -0.19],
    [0.19, 0.19],
    [-0.19, 0.19],
  ].map(([dx, dz]) => [x + dx, roofAt(roof, x + dx, z + dz), z + dz]);
  if (points.some((p) => p[1] === null)) return false;
  const mat = 'KitSlot_roof_flue';
  for (const p of points) p[1] += 0.012;
  quad(ctx, mat, ...points, [0, 1, 0]);
  const ring = Array.from({ length: 12 }, (_, i) => [Math.cos((i * Math.PI) / 6), Math.sin((i * Math.PI) / 6)]);
  const shoulder = y + 0.19;
  for (let i = 0; i < ring.length; i++) {
    const a = ring[i],
      b = ring[(i + 1) % ring.length],
      foot = (q) => [
        x + q[0] * 0.152,
        roofAt(roof, x + q[0] * 0.152, z + q[1] * 0.152) + 0.015,
        z + q[1] * 0.152,
      ];
    const collar = (q) => [x + q[0] * 0.092, shoulder, z + q[1] * 0.092];
    quad(ctx, mat, foot(a), foot(b), collar(b), collar(a), [a[0] + b[0], 0.7, a[1] + b[1]]);
  }
  tube(ctx, mat, [x, shoulder, z], [x, y + 0.69, z], 0.09, 12, false);
  for (const dx of [-0.065, 0.065]) box(ctx, mat, [x + dx, y + 0.725, z], [0.011, 0.11, 0.02]);
  tube(ctx, mat, [x, y + 0.762, z], [x, y + 0.784, z], 0.139, 12);
  return true;
}
function flue(ctx) {
  const slopes = ctx.tris.filter((t) => t.mat === 'KitSlot_roof' && t.n[1] > 0.32 && t.n[1] < 0.985);
  if (!slopes.length || ctx.layout.levels?.length !== 1) return 0;
  for (const r of ctx.architecture.rooms.filter((r) => /kitchen|hearth/i.test(r.role + ' ' + r.label)))
    for (const rect of r.rects) if (flueInRoom(ctx, slopes, rect)) return 1;
  return 0;
}
function flueInRoom(ctx, slopes, [l, b, r, t]) {
  for (const [du, dv] of [
    [0.3, 0.3],
    [0.7, 0.6],
    [0.35, 0.72],
    [0.5, 0.5],
  ]) {
    const x = l + (r - l) * du,
      z = b + (t - b) * dv;
    const above = slopes
      .map((s) => ({ s, y: roofAt(s, x, z) }))
      .filter((o) => o.y !== null)
      .sort((a, b) => b.y - a.y);
    if (above.length && bootOnRoof(ctx, above[0].s, x, z)) return true;
  }
  return false;
}
export function homeFittings(ctx) {
  if (!ctx.sashStyle || /apartment/.test(ctx.name)) return {};
  const entrances = ctx.architecture.doors.filter((d) => d.kind === 'front_door');
  const start = ctx.tris.length;
  const result = {
    meterCupboards: meterCupboard(ctx),
    windowHoods: /weatherboard|lap[- ]sided|timber|fibro/i.test(ctx.layout.spec ?? '')
      ? ctx.architecture.windows.filter((w) => w.kind === 'window' && windowHead(ctx, w)).length
      : 0,
    bootScrapers: entrances.some((d) => scraper(ctx, d)) ? 1 : 0,
    postShoes: ctx.parts.filter((p) => p.kind === 'canopyPost' && postShoe(ctx, p)).length,
    roofFlues: flue(ctx),
  };
  for (let i = start; i < ctx.tris.length; i++) {
    const part = ctx.tris[i];
    if (part.mat !== 'KitSlot_roof_flue' && part.mat !== 'KitSlot_meter_cupboard') part.nearOnly = true;
  }
  return result;
}
