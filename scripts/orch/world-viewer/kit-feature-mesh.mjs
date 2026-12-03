// Shared mesh emitters for fitted building details in the kit's local metre coordinates.
export const add = (a, b) => a.map((v, i) => v + b[i]);
export const sub = (a, b) => a.map((v, i) => v - b[i]);
export const mul = (v, k) => v.map((n) => n * k);
export const dot = (a, b) => a.reduce((sum, v, i) => sum + v * b[i], 0);
export const cross = (a, b) => [
  a[1] * b[2] - a[2] * b[1],
  a[2] * b[0] - a[0] * b[2],
  a[0] * b[1] - a[1] * b[0],
];
const unit = (v) => mul(v, 1 / Math.hypot(...v));
export const fits = (ctx, p) =>
  p.every((v, i) => v >= ctx.envelope.lo[i] - 0.00002 && v <= ctx.envelope.hi[i] + 0.00002);
function triangle(ctx, mat, a, b, c, out) {
  const crossNormal = cross(sub(b, a), sub(c, a)),
    length = Math.hypot(...crossNormal);
  if (length < 1e-8) return;
  const sign = dot(crossNormal, out) < 0 ? -1 : 1;
  ctx.tris.push({
    mat,
    n: mul(crossNormal, sign / length),
    v: sign > 0 ? [...a, ...b, ...c] : [...a, ...c, ...b],
  });
}
export function quad(ctx, mat, a, b, c, d, out) {
  triangle(ctx, mat, a, b, c, out);
  triangle(ctx, mat, a, c, d, out);
}
export function box(ctx, mat, center, size) {
  if (size.some((v) => v <= 0)) return false;
  const low = sub(center, mul(size, 0.5)),
    high = add(center, mul(size, 0.5));
  if (!fits(ctx, low) || !fits(ctx, high)) return false;
  for (let axis = 0; axis < 3; axis++)
    for (const sign of [-1, 1]) {
      const u = (axis + 1) % 3,
        v = (axis + 2) % 3,
        normal = [0, 0, 0];
      normal[axis] = sign;
      const side = (x, y) => {
        const p = [...low];
        p[axis] = sign > 0 ? high[axis] : low[axis];
        p[u] = x ? high[u] : low[u];
        p[v] = y ? high[v] : low[v];
        return p;
      };
      quad(ctx, mat, side(0, 0), side(1, 0), side(1, 1), side(0, 1), normal);
    }
  return true;
}
export function tube(ctx, mat, a, b, radius, sides = 8, caps = true) {
  const delta = sub(b, a);
  if (Math.hypot(...delta) < 0.008) return false;
  const direction = unit(delta),
    ref = Math.abs(direction[1]) > 0.9 ? [1, 0, 0] : [0, 1, 0];
  const u = unit(cross(direction, ref)),
    v = cross(direction, u),
    ring = [];
  for (let i = 0; i < sides; i++) {
    const angle = (i * 2 * Math.PI) / sides;
    ring.push(add(mul(u, Math.cos(angle) * radius), mul(v, Math.sin(angle) * radius)));
  }
  if (ring.some((n) => !fits(ctx, add(a, n)) || !fits(ctx, add(b, n)))) return false;
  for (let i = 0; i < sides; i++) {
    const n = ring[i],
      m = ring[(i + 1) % sides];
    quad(ctx, mat, add(a, n), add(a, m), add(b, m), add(b, n), add(n, m));
    if (caps) {
      triangle(ctx, mat, a, add(a, m), add(a, n), mul(direction, -1));
      triangle(ctx, mat, b, add(b, n), add(b, m), direction);
    }
  }
  return true;
}
// Coordinates along a facade increase in local +X or +Z; depth increases outwards.
export function basis(axis, sign) {
  const along = axis === 'x' ? 0 : 2,
    normal = 2 - along;
  return {
    along,
    normal,
    sign,
    p: (u, y, d) => (along === 0 ? [u, y, d * sign] : [d * sign, y, u]),
    dims: (width, height, depth) => (along === 0 ? [width, height, depth] : [depth, height, width]),
    outer: (envelope) => (sign > 0 ? envelope.hi[normal] : -envelope.lo[normal]),
  };
}
export function fixedBox(ctx, mat, frame, u, y, d, width, height, depth) {
  return box(ctx, mat, frame.p(u, y, d), frame.dims(width, height, depth));
}
