// Exterior joinery derives its bearing surfaces from the wall modules, post tops and canopy undersides.
import { basis, box, fixedBox } from './kit-feature-mesh.mjs';

const metres = (x) => Math.round(x * 1000) / 1000;
const overlap = (a, b) => a[0] < b[1] && b[0] < a[1];
const wood = 'KitSlot_corner_board',
  beam = 'KitSlot_verandah_beam';

function wallSide(ctx, a, b, normals, at, y0, y1) {
  const axis = a[1] === b[1] ? 'x' : 'z',
    f = basis(axis, axis === 'x' ? normals[1] : normals[0]);
  const ix = f.along === 0 ? 0 : 1,
    dir = Math.sign(b[ix] - a[ix]);
  const across = 1 - ix,
    line = a[across] * f.sign,
    sample = (at[ix] + (at === a ? dir : -dir) * 0.11) * 1000;
  const pieces = ctx.quads.filter(
    (q) =>
      q.mat === 'KitSlot_wall' &&
      q.axis === f.normal &&
      q.sign === f.sign &&
      q.u0 - 0.6 <= sample &&
      q.u1 + 0.6 >= sample &&
      Math.abs((q.plane * f.sign) / 1000 - line) < 0.105 &&
      overlap([q.v0 / 1000, q.v1 / 1000], [y0, y1]),
  );
  const face = Math.max(...pieces.map((q) => (q.plane * f.sign) / 1000));
  if (!Number.isFinite(face) || face + 0.011 > f.outer(ctx.envelope)) return null;
  const spans = pieces
    .filter((q) => Math.abs((q.plane * f.sign) / 1000 - face) < 0.002)
    .map((q) => [Math.max(y0, q.v0 / 1000), Math.min(y1, q.v1 / 1000)])
    .sort((a, b) => a[0] - b[0]);
  if (!spans.length) return null;
  let [base, top] = spans[0];
  for (const [lo, hi] of spans.slice(1)) {
    if (lo > top + 0.003) break;
    top = Math.max(top, hi);
  }
  return { f, face, base, top, go: at === a ? dir : -dir };
}

function corner(ctx, ring, i, winding, y0, y1) {
  const p = ring[(i + ring.length - 1) % ring.length],
    c = ring[i],
    n = ring[(i + 1) % ring.length];
  const v = [c[0] - p[0], c[1] - p[1]],
    w = [n[0] - c[0], n[1] - c[1]];
  if ((v[0] * w[1] - v[1] * w[0]) * winding <= 0) return false;
  const normal = (v) => [Math.sign(v[1]) * winding, -Math.sign(v[0]) * winding];
  const one = wallSide(ctx, p, c, normal(v), c, y0, y1),
    two = wallSide(ctx, c, n, normal(w), c, y0, y1);
  if (!one || !two) return false;
  const base = Math.max(one.base, two.base) + 0.019,
    top = Math.min(one.top, two.top) - 0.014;
  if (top - base < 1.95) return false;
  const start = ctx.tris.length;
  for (const [side, other] of [
    [one, two],
    [two, one],
  ]) {
    const corner = other.face * other.f.sign,
      t = Math.min(0.019, side.f.outer(ctx.envelope) - side.face - 0.001);
    const width = side === one ? 0.139 : 0.122;
    const out = side === one ? Math.min(0.015, other.f.outer(ctx.envelope) - other.face - 0.001) : 0;
    if (
      !fixedBox(
        ctx,
        wood,
        side.f,
        corner + side.go * (width / 2 - out),
        (base + top) / 2,
        side.face + t / 2,
        width,
        top - base,
        t,
      )
    ) {
      ctx.tris.length = start;
      return false;
    }
  }
  return true;
}

function cornerBoards(ctx) {
  if (!/weatherboard|lap[- ]sided/i.test(ctx.layout.spec ?? '')) return 0;
  let count = 0;
  for (const level of ctx.layout.levels ?? []) {
    const ring = level.outline.map(([x, z]) => [metres(x - ctx.cx), metres(ctx.cz - z)]);
    const area = ring.reduce((tot, p, i) => {
      const n = ring[(i + 1) % ring.length];
      return tot + p[0] * n[1] - n[0] * p[1];
    }, 0);
    const base = level.floorY + (ctx.architecture.groundY ?? 0.5),
      end = base + (ctx.layout.storeyHeight ?? 3);
    for (let i = 0; i < ring.length; i++) if (corner(ctx, ring, i, Math.sign(area), base, end)) count++;
  }
  return count;
}

function bearingCap(ctx, p, along, normal, top) {
  const c = p.lo.map((n, i) => (n + p.hi[i]) / 2),
    dim = p.hi.map((n, i) => n - p.lo[i]);
  dim[along] += 0.09;
  dim[normal] += 0.047;
  dim[1] = 0.082;
  c[1] = top - 0.225;
  for (const i of [along, normal])
    c[i] = Math.max(
      ctx.envelope.lo[i] + dim[i] / 2 + 0.001,
      Math.min(c[i], ctx.envelope.hi[i] - dim[i] / 2 - 0.001),
    );
  box(ctx, beam, c, dim);
}
const center = (p, i) => (p.lo[i] + p.hi[i]) / 2;
function soffitHeight(slabs, axis, normal, line, u, v, postA, postB) {
  const soffit = slabs.filter(
    (p) => p.lo[normal] - 0.02 <= line && p.hi[normal] + 0.02 >= line && p.lo[axis] <= v && p.hi[axis] >= u,
  );
  const y = Math.min(...soffit.map((p) => p.lo[1]));
  if (!Number.isFinite(y) || Math.abs(y - postA) > 0.025 || Math.abs(y - postB) > 0.025) return null;
  let supported = u;
  for (const slab of soffit.sort((a, b) => a.lo[axis] - b.lo[axis])) {
    if (Math.abs(slab.lo[1] - y) < 0.01 && slab.lo[axis] <= supported + 0.012)
      supported = Math.max(supported, slab.hi[axis]);
  }
  return supported < v - 0.012 ? null : y;
}

function fitBeam(ctx, slabs, a, b, axis, used) {
  const normal = 2 - axis;
  const line = (center(a, normal) + center(b, normal)) / 2;
  const u = center(a, axis),
    v = center(b, axis),
    length = v - u;
  if (Math.abs(center(a, normal) - center(b, normal)) > 0.025 || length < 1.1 || length > 5.1) return false;
  const y = soffitHeight(slabs, axis, normal, line, u, v, a.hi[1], b.hi[1]);
  if (y === null) return false;
  const c = [0, y - 0.101, 0];
  c[axis] = (u + v) / 2;
  c[normal] = line;
  const dims = [0, 0.202, 0];
  dims[axis] = length;
  dims[normal] = Math.min(0.145, a.hi[normal] - a.lo[normal], b.hi[normal] - b.lo[normal]) - 0.004;
  if (!box(ctx, beam, c, dims)) return false;
  for (const post of [a, b])
    if (!used.has(post)) {
      bearingCap(ctx, post, axis, normal, y);
      used.add(post);
    }
  return true;
}

function porch(ctx, canopy) {
  const slabs = ctx.parts.filter((p) => p.kind === 'canopy' && p.name === canopy.id);
  const placed = (canopy.postPositions ?? []).map(([x, z]) => [x - ctx.cx, ctx.cz - z]);
  if (slabs.length === 0 || placed.length < 2) return 0;
  const posts = placed.map(([x, z]) =>
    ctx.parts.find(
      (p) =>
        p.kind === 'canopyPost' && Math.hypot((p.lo[0] + p.hi[0]) / 2 - x, (p.lo[2] + p.hi[2]) / 2 - z) < 0.08,
    ),
  );
  if (posts.some((p) => !p)) return 0;
  const range = (i) => Math.max(...placed.map((p) => p[i])) - Math.min(...placed.map((p) => p[i]));
  const axis = range(0) > range(1) ? 0 : 2;
  const used = new Set();
  let count = 0;
  const sorted = posts.slice().sort((a, b) => center(a, axis) - center(b, axis));
  for (let i = 1; i < sorted.length; i++)
    if (fitBeam(ctx, slabs, sorted[i - 1], sorted[i], axis, used)) count++;
  return count;
}
export function exteriorCarpentry(ctx) {
  const cornerBoardPairs = cornerBoards(ctx);
  const verandahBeams = ctx.sashStyle
    ? (ctx.layout.exterior?.canopies ?? []).reduce((n, c) => n + porch(ctx, c), 0)
    : 0;
  return { cornerBoardPairs, verandahBeams };
}
