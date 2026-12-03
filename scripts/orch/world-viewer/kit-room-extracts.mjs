// Ducts pierce both faces of a measured opaque wall serving the named wet room.
import { exteriorEdges } from './kit-door-architecture.mjs';
import { basis, fixedBox, quad } from './kit-feature-mesh.mjs';
const metal = 'KitSlot_wall_extract',
  mm = (n) => Math.round(n * 1000);
const targets = /^laundry|kitchen|washroom|bathroom|change.?room/i;

function interval(rect, edge, f) {
  const x = f.normal === 0 ? (f.sign > 0 ? rect[2] : rect[0]) : f.sign > 0 ? rect[3] : rect[1];
  if (Math.abs(x - (f.normal === 0 ? edge.x : edge.z)) > 0.08) return null;
  const a = f.along === 0 ? edge.x : edge.z,
    b = a + (f.along === 0 ? edge.dx : edge.dz);
  const low = Math.max(Math.min(a, b), rect[f.along === 0 ? 0 : 1]),
    high = Math.min(Math.max(a, b), rect[f.along === 0 ? 2 : 3]);
  return high - low > 0.75 ? [low, high] : null;
}
function protectedPart(ctx, f, u, y, d) {
  const a = f.p(u - 0.26, y - 0.27, d - 0.12),
    b = f.p(u + 0.26, y + 0.25, d + 0.22);
  const spans = (lo, hi) => lo.every((x, i) => x < Math.max(a[i], b[i]) && hi[i] > Math.min(a[i], b[i]));
  return ctx.parts.some(
    (p) => ['opening', 'sign', 'canopy', 'canopyPost'].includes(p.kind) && spans(p.lo, p.hi),
  );
}
function probeWall(ctx, f, u, y, d) {
  if (protectedPart(ctx, f, u, y, d)) return null;
  const backing = ctx.walls.filter(
    (q) =>
      q.axis === f.normal &&
      Math.abs((q.plane * f.sign) / 1000 - d) < 0.115 &&
      q.u0 < mm(u - 0.103) &&
      q.u1 > mm(u + 0.103) &&
      q.v0 < mm(y - 0.1) &&
      q.v1 > mm(y + 0.1),
  );
  const ext = backing.find((q) => q.sign === f.sign),
    inside = backing.find((q) => q.sign === -f.sign);
  if (!ext || !inside) return null;
  const wall = (ext.plane * f.sign) / 1000,
    inner = (inside.plane * f.sign) / 1000;
  const depth = Math.min(0.146, f.outer(ctx.envelope) - wall - 0.002);
  if (wall - inner < 0.07 || wall - inner > 0.18 || depth < 0.082) return null;
  return { f, u, y, wall, inner, depth, ext, inside };
}

function mountAcrossSegment(ctx, f, d, base, [left, right]) {
  for (const fraction of [0.27, 0.73, 0.5, 0.14, 0.86]) {
    const u = left + (right - left) * fraction;
    if (u - left < 0.29 || right - u < 0.29) continue;
    for (const height of [2.22, 2.48, 1.96]) {
      const mount = probeWall(ctx, f, u, base + height, d);
      if (mount) return mount;
    }
  }
  return null;
}

function findMount(ctx, room, edges, base) {
  for (const edge of edges) {
    const f = basis(edge.nx ? 'z' : 'x', edge.nx || edge.nz);
    const d = (f.normal === 0 ? edge.x : edge.z) * f.sign;
    for (const rect of room.rects) {
      const segment = interval(rect, edge, f);
      if (!segment) continue;
      const mount = mountAcrossSegment(ctx, f, d, base, segment);
      if (mount) return mount;
    }
  }
  return null;
}
function clipFace(q, l, r, b, t) {
  l = Math.max(l, q.u0);
  r = Math.min(r, q.u1);
  b = Math.max(b, q.v0);
  t = Math.min(t, q.v1);
  if (r <= l || t <= b) return null;
  return [
    { ...q, u1: l },
    { ...q, u0: r },
    { ...q, u0: l, u1: r, v1: b },
    { ...q, u0: l, u1: r, v0: t },
  ].filter((p) => p.u1 > p.u0 && p.v1 > p.v0);
}
export function cutWallOpening(ctx, m, halfWidth = .088, halfHeight = .077) {
  for (const list of [ctx.quads, ctx.lod.quads]) {
    // Some backing modules duplicate faces around a seam. All overlapping faces must be cut.
    for (let i = list.length - 1; i >= 0; i--) {
      const q = list[i];
      if (
        q.mat !== 'KitSlot_wall' ||
        q.axis !== m.f.normal ||
        (q.plane !== m.ext.plane && q.plane !== m.inside.plane)
      )
        continue;
      const split = clipFace(q, mm(m.u-halfWidth), mm(m.u+halfWidth), mm(m.y-halfHeight), mm(m.y+halfHeight));
      if (split) list.splice(i, 1, ...split);
    }
  }
}
function hood(ctx, m) {
  const { f, u, y, wall, inner, depth } = m,
    outer = wall + depth;
  const p = (x, h, d) => f.p(u + x, y + h, d),
    n = (x, h, d) => f.p(x, h, d);
  const sheet = (a, b, c, d, normal) => quad(ctx, metal, p(...a), p(...b), p(...c), p(...d), normal);
  for (const s of [-1, 1]) {
    sheet(
      [s * 0.088, -0.077, inner],
      [s * 0.088, 0.077, inner],
      [s * 0.088, 0.077, wall + 0.005],
      [s * 0.088, -0.077, wall + 0.005],
      n(-s, 0, 0),
    );
    sheet(
      [-0.088, s * 0.077, inner],
      [0.088, s * 0.077, inner],
      [0.088, s * 0.077, wall + 0.005],
      [-0.088, s * 0.077, wall + 0.005],
      n(0, -s, 0),
    );
    fixedBox(ctx, metal, f, u + s * 0.112, y, wall + 0.006, 0.043, 0.246, 0.012);
    sheet(
      [s * 0.115, 0.113, wall + 0.008],
      [s * 0.115, 0.09, outer],
      [s * 0.115, -0.015, outer],
      [s * 0.115, -0.09, wall + 0.009],
      n(s, 0, 0),
    );
  }
  for (const s of [-1, 1]) fixedBox(ctx, metal, f, u, y + s * 0.103, wall + 0.006, 0.185, 0.038, 0.012);
  sheet(
    [-0.118, 0.114, wall + 0.007],
    [0.118, 0.114, wall + 0.007],
    [0.118, 0.09, outer],
    [-0.118, 0.09, outer],
    n(0, 1, 0),
  );
  sheet(
    [-0.118, 0.09, outer],
    [0.118, 0.09, outer],
    [0.118, -0.015, outer],
    [-0.118, -0.015, outer],
    n(0, 0, 1),
  );
  for (const h of [-0.052, -0.021, 0.01, 0.041])
    sheet(
      [-0.086, h, inner + 0.012],
      [0.086, h, inner + 0.012],
      [0.086, h - 0.019, inner + 0.031],
      [-0.086, h - 0.019, inner + 0.031],
      n(0, 0.3, 1),
    );
}
export function fitRoomExtracts(ctx) {
  if (
    (ctx.layout.levels?.length ?? 0) > 3 ||
    (!ctx.sashStyle && !/bakery|butcher|cafe|restaurant|hotel|pub|takeaway/.test(ctx.name))
  )
    return 0;
  const edges = exteriorEdges(ctx.layout, ctx.cx, ctx.cz, 0),
    base = ctx.architecture.groundY ?? 0.5;
  const working = { ...ctx, walls: ctx.quads.filter((q) => q.mat === 'KitSlot_wall' && q.axis !== 1) };
  const rooms = (ctx.architecture.rooms ?? [])
    .filter((r) => targets.test(r.role))
    .sort((a, b) => Number(!/kitchen|laundry/i.test(a.role)) - Number(!/kitchen|laundry/i.test(b.role)));
  const used = [];
  let count = 0;
  for (const room of rooms) {
    if (count === 3) break;
    const m = findMount(working, room, edges, base);
    if (!m) continue;
    const pt = m.f.p(m.u, m.y, m.wall);
    if (used.some((q) => Math.hypot(...q.map((x, i) => x - pt[i])) < 0.7)) continue;
    cutWallOpening(ctx, m);
    hood(ctx, m);
    used.push(pt);
    count++;
  }
  return count;
}
