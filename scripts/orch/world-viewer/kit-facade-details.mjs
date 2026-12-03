import { basis, fixedBox, quad } from './kit-feature-mesh.mjs';
import { exteriorEdges } from './kit-door-architecture.mjs';

function outerEdge(ctx, axis, u, plane, level) {
  if (!ctx.edgesByLevel.has(level))
    ctx.edgesByLevel.set(level, exteriorEdges(ctx.layout, ctx.cx, ctx.cz, level));
  const alongX = axis === 'x';
  let best = null,
    min = 0.19;
  for (const e of ctx.edgesByLevel.get(level)) {
    const a = alongX ? e.x : e.z,
      b = a + (alongX ? e.dx : e.dz),
      sign = alongX ? e.nz : e.nx;
    if (Math.abs(sign) < 0.99 || u < Math.min(a, b) - 0.002 || u > Math.max(a, b) + 0.002) continue;
    const distance = Math.abs(plane - (alongX ? e.z : e.x));
    if (distance < min) {
      min = distance;
      best = { sign: Math.sign(sign), l: Math.min(a, b), r: Math.max(a, b) };
    }
  }
  return best;
}
function nearOnly(ctx, start) {
  for (let i = start; i < ctx.tris.length; i++) ctx.tris[i].nearOnly = true;
}
function sill(ctx, p, allOpenings) {
  const m = /Level(\d+)_Walls_Exterior_Window_([xz])_/.exec(p.name);
  if (!m || (Number(m[1]) > 0 && (ctx.layout.storeys ?? ctx.layout.levels?.length ?? 0) > 3)) return false;
  const level = Number(m[1]),
    axis = m[2],
    along = axis === 'x' ? 0 : 2,
    n = 2 - along;
  const u = (p.lo[along] + p.hi[along]) / 2,
    center = (p.lo[n] + p.hi[n]) / 2;
  const edge = outerEdge(ctx, axis, u, center, level);
  if (!edge) return false;
  const f = basis(axis, edge.sign),
    d = edge.sign > 0 ? p.hi[n] : -p.lo[n],
    top = p.lo[1] - 0.008;
  const width = p.hi[along] - p.lo[along],
    projection = Math.min(0.121, f.outer(ctx.envelope) - d - 0.001);
  if (width < 0.7 || width > 3.3 || projection < 0.065) return false;
  const l = Math.max(p.lo[along] - 0.07, edge.l + 0.02),
    r = Math.min(p.hi[along] + 0.07, edge.r - 0.02);
  if (l >= p.lo[along] + 0.001 || r <= p.hi[along] - 0.001) return false;
  if (
    allOpenings.some(
      (other) =>
        other !== p &&
        other.lo[1] < top + 0.02 &&
        other.hi[1] > top - 0.14 &&
        other.lo[along] < r + 0.025 &&
        other.hi[along] > l - 0.025 &&
        Math.abs((other.hi[n] + other.lo[n]) / 2 - center) < 0.18,
    )
  )
    return false;
  const touch = (s) =>
    Math.abs((s.nx || s.nz) - edge.sign) < 0.01 &&
    (axis === 'x' ? s.nz : s.nx) !== 0 &&
    s.y - s.height / 2 < top + 0.02 &&
    s.y + s.height / 2 > top - 0.15 &&
    Math.abs((along === 0 ? s.x : s.z) - u) < (s.width + width) / 2 + 0.1;
  if (ctx.architecture.signs.some(touch)) return false;
  const start = ctx.tris.length;
  const section = [
    [0, top],
    [projection, top - 0.022],
    [projection, top - 0.105],
    [projection - 0.025, top - 0.105],
    [projection - 0.031, top - 0.087],
    [projection - 0.042, top - 0.105],
    [0, top - 0.105],
  ];
  const points = (at) => section.map(([d0, y]) => f.p(at, y, d + d0));
  const left = points(l),
    right = points(r);
  for (let i = 1; i < section.length; i++) {
    const [d0, y0] = section[i - 1],
      [d1, y1] = section[i];
    quad(ctx, 'KitSlot_sill', left[i - 1], right[i - 1], right[i], left[i], f.p(0, d1 - d0, y0 - y1));
  }
  // A square end return hides the drip groove at each horn; all stone remains below the frame.
  for (const [side, pts] of [
    [-1, left],
    [1, right],
  ])
    quad(ctx, 'KitSlot_sill', pts[0], pts[1], pts[2], pts.at(-1), f.p(side, 0, 0));
  nearOnly(ctx, start);
  return true;
}
function weightAt(t, f, u, y) {
  const p = t.v,
    a = p[f.along],
    b = p[1],
    ax = p[3 + f.along] - a,
    ay = p[4] - b,
    bx = p[6 + f.along] - a,
    by = p[7] - b;
  const det = ax * by - ay * bx;
  if (Math.abs(det) < 1e-9) return null;
  const wa = ((u - a) * by - (y - b) * bx) / det,
    wb = (ax * (y - b) - ay * (u - a)) / det;
  if (wa < -0.00001 || wb < -0.00001 || wa + wb > 1.00001) return null;
  return f.sign * (p[f.normal] + wa * (p[3 + f.normal] - p[f.normal]) + wb * (p[6 + f.normal] - p[f.normal]));
}
function clip(poly, axis, limit, positive) {
  if (!poly.length) return [];
  const output = [];
  let a = poly.at(-1);
  for (const b of poly) {
    const da = (a[axis] - limit) * positive,
      db = (b[axis] - limit) * positive;
    if (da >= 0 !== db >= 0) output.push(a.map((v, i) => v + ((b[i] - v) * da) / (da - db)));
    if (db >= 0) output.push(b);
    a = b;
  }
  return output;
}
function cutVent(ctx, wall, f, l, r, b, t) {
  const rectTest = (q) => [q.v.slice(0, 3), q.v.slice(3, 6), q.v.slice(6, 9)];
  for (const tri of wall) {
    let pending = rectTest(tri);
    const keep = [];
    for (const [axis, limit, sign] of [
      [f.along, l, 1],
      [f.along, r, -1],
      [1, b, 1],
      [1, t, -1],
    ]) {
      const outside = clip(pending, axis, limit, -sign);
      if (outside.length >= 3) keep.push(outside);
      pending = clip(pending, axis, limit, sign);
      if (!pending.length) break;
    }
    if (pending.length < 3) continue;
    tri.gableCut = true;
    for (const loop of keep)
      for (let i = 1; i < loop.length - 1; i++) {
        const a = loop[0],
          p = loop[i],
          q = loop[i + 1];
        const doubleArea =
          (p[f.along] - a[f.along]) * (q[1] - a[1]) - (q[f.along] - a[f.along]) * (p[1] - a[1]);
        if (Math.abs(doubleArea) > 1e-8) ctx.tris.push({ mat: tri.mat, n: tri.n, v: [...a, ...p, ...q] });
      }
  }
}
function gableVent(ctx, pieces, roof) {
  const lo = [0, 1, 2].map((i) => Math.min(...pieces.map((p) => p.lo[i]))),
    hi = [0, 1, 2].map((i) => Math.max(...pieces.map((p) => p.hi[i])));
  const axis = hi[0] - lo[0] > hi[2] - lo[2] ? 'x' : 'z',
    a = axis === 'x' ? 0 : 2,
    n = 2 - a;
  const span = hi[a] - lo[a],
    rise = hi[1] - lo[1],
    u = (lo[a] + hi[a]) / 2;
  if (span < 3 || rise < 1.15 || hi[n] - lo[n] > 0.17) return false;
  const side = outerEdge(ctx, axis, u, (lo[n] + hi[n]) / 2, roof.overLevel ?? 0);
  if (!side) return false;
  const f = basis(axis, side.sign),
    d = side.sign > 0 ? hi[n] : -lo[n],
    inner = side.sign > 0 ? lo[n] : -hi[n];
  if (f.outer(ctx.envelope) - d < 0.046) return false;
  const w = Math.min(1.12, Math.max(0.54, span * 0.092)),
    h = Math.min(0.68, Math.max(0.38, rise * 0.18));
  const l = u - w / 2,
    r = u + w / 2,
    m = lo[1] + rise * 0.53,
    b = m - h / 2,
    t = m + h / 2;
  const samples = [
    [u, m],
    [l, b],
    [l, t],
    [r, b],
    [r, t],
  ];
  const planes = ctx.tris.filter(
    (tri) =>
      !tri.gableCut &&
      tri.mat === 'KitSlot_wall' &&
      Math.abs(tri.n[n]) > 0.9999 &&
      [d, inner].some((plane) => Math.abs(tri.v[n] * side.sign - plane) < 0.003) &&
      [0, 3, 6].some((k) => tri.v[k + 1] >= b) &&
      [0, 3, 6].some((k) => tri.v[k + 1] <= t),
  );
  if (
    !samples.every(([x, y]) => planes.some((q) => Math.abs((weightAt(q, f, x, y) ?? -Infinity) - d) < 0.004))
  )
    return false;
  const blocks = ctx.quads.some(
    (q) =>
      q.axis === n &&
      (q.plane * side.sign) / 1000 > d + 0.015 &&
      (q.plane * side.sign) / 1000 < d + 2.1 &&
      q.u1 / 1000 > l &&
      q.u0 / 1000 < r &&
      q.v1 / 1000 > b &&
      q.v0 / 1000 < t,
  );
  if (blocks) return false;
  const foreground = ctx.tris.filter(
    (q) => q.mat === 'KitSlot_roof' || q.mat === 'KitSlot_canopy' || q.mat === 'KitSlot_wall',
  );
  if (
    samples.some(([x, y]) =>
      foreground.some((q) => {
        const z = weightAt(q, f, x, y);
        return z !== null && z > d + 0.018 && z < d + 2.1;
      }),
    )
  )
    return false;
  cutVent(ctx, planes, f, l, r, b, t);
  // Dark insect screen at the inner reveal also carries the vent's shape into the medium exterior.
  quad(
    ctx,
    'KitSlot_attic_vent',
    f.p(l, b, inner + 0.006),
    f.p(r, b, inner + 0.006),
    f.p(r, t, inner + 0.006),
    f.p(l, t, inner + 0.006),
    f.p(0, 0, 1),
  );
  const start = ctx.tris.length,
    trim = 0.045;
  for (const y of [b, t]) fixedBox(ctx, 'KitSlot_trim', f, u, y, d + 0.01, w + trim, trim, 0.06);
  for (const x of [l, r]) fixedBox(ctx, 'KitSlot_trim', f, x, m, d + 0.01, trim, h - trim, 0.06);
  const rows = Math.max(4, Math.round((h - trim) / 0.082)),
    pitch = (h - trim) / rows;
  for (let row = 0; row < rows; row++) {
    const y = b + trim * 0.5 + (row + 0.84) * pitch,
      left = l + trim * 0.5,
      right = r - trim * 0.5;
    quad(
      ctx,
      'KitSlot_attic_vent',
      f.p(left, y, d - 0.04),
      f.p(right, y, d - 0.04),
      f.p(right, y - pitch * 0.62, d + 0.02),
      f.p(left, y - pitch * 0.62, d + 0.02),
      f.p(0, 1, 1),
    );
    quad(
      ctx,
      'KitSlot_attic_vent',
      f.p(left, y - pitch * 0.62, d + 0.02),
      f.p(right, y - pitch * 0.62, d + 0.02),
      f.p(right, y - pitch * 0.62 - 0.012, d + 0.02),
      f.p(left, y - pitch * 0.62 - 0.012, d + 0.02),
      f.p(0, 0, 1),
    );
  }
  nearOnly(ctx, start);
  return true;
}
export function finishFacades(ctx) {
  const stats = { masonrySills: 0, atticVents: 0 };
  ctx.edgesByLevel = new Map();
  const spec = ctx.layout.spec ?? '';
  if (
    /brick|masonry|sandstone|stone[- ]clad|render|stucco|concrete/i.test(spec) &&
    !/curtain.?wall|glass tower|weatherboard|metal[- ]clad|steel[- ]clad/i.test(spec)
  ) {
    const openings = ctx.parts.filter((p) => p.kind === 'opening');
    for (const p of openings) if (sill(ctx, p, openings)) stats.masonrySills++;
  }
  const gables = new Map();
  for (const p of ctx.parts.filter((p) => p.kind === 'gable')) {
    const id = p.name + '|' + p.endIndex;
    if (!gables.has(id)) gables.set(id, []);
    gables.get(id).push(p);
  }
  for (const pieces of gables.values()) {
    const roof = ctx.layout.roofs?.find((r) => r.id === pieces[0].name);
    if (roof && gableVent(ctx, pieces, roof)) stats.atticVents++;
  }
  return stats;
}
