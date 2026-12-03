// Local fitting frames use the assembled walls, floors, service rooms and existing entry hardware.
import { basis, fits } from './kit-feature-mesh.mjs';
import { exteriorEdges } from './kit-door-architecture.mjs';
export const fittingFrame = (p) => {
  const f = basis(p.axis, p.nx || p.nz);
  return { f, u: f.along === 0 ? p.x : p.z, d: (f.normal === 0 ? p.x : p.z) * f.sign };
};
function clearApproach(door) {
  const { f, u, d } = fittingFrame(door);
  const a = f.p(u - door.width / 2 - 0.035, 0, d - 0.075),
    b = f.p(u + door.width / 2 + 0.035, door.y + door.height, d + 1.3);
  return { lo: a.map((v, i) => Math.min(v, b[i])), hi: a.map((v, i) => Math.max(v, b[i])) };
}
export function fittingContext(ctx) {
  const reserved = [];
  for (const t of ctx.tris.filter((t) =>
    ['KitSlot_wall_extract', 'KitSlot_entry_enamel', 'KitSlot_rainwater', 'KitSlot_corner_board'].includes(
      t.mat,
    ),
  )) {
    const pts = [t.v.slice(0, 3), t.v.slice(3, 6), t.v.slice(6, 9)];
    reserved.push({
      lo: [0, 1, 2].map((i) => Math.min(...pts.map((p) => p[i]))),
      hi: [0, 1, 2].map((i) => Math.max(...pts.map((p) => p[i]))),
    });
  }
  return {
    ...ctx,
    reserved,
    routes: [...ctx.architecture.doors, ...(ctx.architecture.exteriorPassages ?? [])].map(clearApproach),
    walls: ctx.quads.filter((q) => q.mat === 'KitSlot_wall' && q.axis !== 1),
    tops: ctx.quads.filter(
      (q) => q.axis === 1 && q.sign > 0 && ['KitSlot_floor', 'KitSlot_ground', 'KitSlot_trim'].includes(q.mat),
    ),
    edges: exteriorEdges(ctx.layout, ctx.cx, ctx.cz, 0),
  };
}
export function facePlane(ctx, f, u, y, d, w, h) {
  const q = ctx.walls.filter(
    (q) =>
      q.axis === f.normal &&
      q.sign === f.sign &&
      Math.abs((q.plane * f.sign) / 1000 - d) < 0.16 &&
      q.u0 <= (u - w / 2) * 1000 + 0.5 &&
      q.u1 >= (u + w / 2) * 1000 - 0.5 &&
      q.v0 <= (y - h / 2) * 1000 + 0.5 &&
      q.v1 >= (y + h / 2) * 1000 - 0.5,
  );
  return Math.max(...q.map((q) => (q.plane * f.sign) / 1000));
}
export function reserve(ctx, f, l, r, b, t, back, front, ignore) {
  const a = f.p(l, b, back),
    c = f.p(r, t, front);
  if (!fits(ctx, a) || !fits(ctx, c)) return false;
  const lo = a.map((v, i) => Math.min(v, c[i])),
    hi = a.map((v, i) => Math.max(v, c[i]));
  const clash = (p) => p.lo.every((v, i) => v < hi[i] - 0.001 && p.hi[i] > lo[i] + 0.001);
  if (
    ctx.parts.some(
      (p) => p.name !== ignore && ['opening', 'sign', 'canopyPost', 'canopy'].includes(p.kind) && clash(p),
    ) ||
    ctx.reserved.some(clash) ||
    ctx.routes.some(clash)
  )
    return false;
  ctx.reserved.push({ lo, hi });
  return true;
}
export function groundAt(ctx, x, z, max = 0.95) {
  const tops = ctx.tops.filter(
    (q) =>
      q.u0 <= x * 1000 + 0.2 &&
      q.u1 >= x * 1000 - 0.2 &&
      q.v0 <= z * 1000 + 0.2 &&
      q.v1 >= z * 1000 - 0.2 &&
      q.plane / 1000 <= max,
  );
  return Math.max(0, ...tops.map((q) => q.plane / 1000));
}
export function roomFor(ctx, x, z) {
  return ctx.architecture.rooms.find((r) =>
    r.rects.some(([a, b, c, d]) => x >= a - 0.02 && x <= c + 0.02 && z >= b - 0.02 && z <= d + 0.02),
  );
}
function roomSpan(room, e, f) {
  const along = f.along === 0 ? 0 : 1,
    normal = 1 - along,
    edgeLine = f.normal === 0 ? e.x : e.z;
  const start = f.along === 0 ? e.x : e.z,
    end = start + (f.along === 0 ? e.dx : e.dz);
  const spans = [];
  for (const r of room.rects) {
    if (Math.abs(r[normal + (f.sign > 0 ? 2 : 0)] - edgeLine) > 0.07) continue;
    const l = Math.max(Math.min(start, end), r[along]),
      h = Math.min(Math.max(start, end), r[along + 2]);
    if (h - l > 0.67) spans.push([l, h]);
  }
  return spans;
}
export function mountRoom(ctx, room, w, h, depth, heights) {
  for (const edge of ctx.edges) {
    const f = basis(edge.nx ? 'z' : 'x', edge.nx || edge.nz),
      d = (f.normal === 0 ? edge.x : edge.z) * f.sign;
    const spans = roomSpan(room, edge, f);
    for (const span of spans) {
      const fit = mountOnSpan(ctx, f, d, span, w, h, depth, heights);
      if (fit) return fit;
    }
  }
  return null;
}
function mountOnSpan(ctx, f, d, [l, r], w, h, depth, heights) {
  if (r - l < w + 0.18) return null;
  for (const ratio of [0.33, 0.7, 0.5, 0.12, 0.88]) {
    const u = l + (r - l) * ratio;
    if (u - w / 2 < l + 0.05 || u + w / 2 > r - 0.05) continue;
    for (const y of heights) {
      const wall = facePlane(ctx, f, u, y, d, w, h);
      if (
        Number.isFinite(wall) &&
        reserve(ctx, f, u - w / 2, u + w / 2, y - h / 2, y + h / 2, wall + 0.0005, wall + depth)
      )
        return { f, u, y, wall };
    }
  }
  return null;
}
