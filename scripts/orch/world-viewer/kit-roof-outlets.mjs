// A through-parapet overflow feeds a folded hopper and a strapped pipe on the service wall.
import { basis, fixedBox, quad, tube } from './kit-feature-mesh.mjs';
import { exteriorEdges } from './kit-door-architecture.mjs';

const metal = 'KitSlot_rainwater',
  mm = (n) => Math.round(n * 1000);
const street = { north: [0, -1], south: [0, 1], east: [1, 0], west: [-1, 0] };
const retail =
  /bakery|butcher|pharmacy|shop|cafe|diner|restaurant|supermarket|takeaway|newsagent|garden-centre|shopping-mall/;

function support(ctx, f, u, d, y) {
  return ctx.quads.some(
    (q) =>
      q.mat === 'KitSlot_wall' &&
      q.axis === f.normal &&
      q.sign === f.sign &&
      Math.abs((q.plane * f.sign) / 1000 - d) < 0.18 &&
      q.u0 < mm(u - 0.07) &&
      q.u1 > mm(u + 0.07) &&
      q.v0 <= mm(y) &&
      q.v1 >= mm(y),
  );
}
function clear(ctx, f, u, d, y) {
  const a = f.p(u - 0.29, 0.05, d - 0.12),
    b = f.p(u + 0.29, y - 0.12, d + 0.31);
  return !ctx.parts.some(
    (p) =>
      ['opening', 'canopy', 'canopyPost', 'sign'].includes(p.kind) &&
      p.lo.every((v, i) => v < Math.max(a[i], b[i]) && p.hi[i] > Math.min(a[i], b[i])),
  );
}
function walls(ctx, f, u, s) {
  const wall = -s.d,
    qlo = mm(u - 0.125),
    qhi = mm(u + 0.125);
  const faces = ctx.quads.filter(
    (q) =>
      q.mat === 'KitSlot_wall' &&
      q.axis === f.normal &&
      q.u0 <= qlo &&
      q.u1 >= qhi &&
      Math.abs((q.plane * f.sign) / 1000 - wall) < 0.3 &&
      q.v0 / 1000 < s.y + 0.09 &&
      q.v1 / 1000 > s.y + 0.22,
  );
  const inside = faces.find((q) => q.sign === -f.sign && Math.abs((q.plane * f.sign) / 1000 - wall) < 0.006);
  const outside = faces.find((q) => q.sign === f.sign && inside && (q.plane - inside.plane) * f.sign > 65);
  return inside && outside ? { inside, outside, d: (outside.plane * f.sign) / 1000 } : null;
}
function location(ctx, s, facade, edges) {
  const f = basis(s.axis, -s.sign),
    normal = f.p(0, 0, 1);
  if (normal[0] * facade[0] + normal[2] * facade[1] > 0.5 || s.r - s.l < 1.7) return null;
  for (const inset of [0.55, 0.9, 1.4, 2, 2.55, 3.1])
    for (const u of [s.l + inset, s.r - inset]) {
      if (u < s.l + 0.32 || u > s.r - 0.32) continue;
      const faces = walls(ctx, f, u, s);
      if (!faces || faces.d + 0.27 > f.outer(ctx.envelope) || !clear(ctx, f, u, faces.d, s.y)) continue;
      const p = f.p(u, 0, faces.d);
      const edge = edges.find(
        (e) =>
          Math.abs(e.nx - normal[0]) < 0.01 &&
          Math.abs(e.nz - normal[2]) < 0.01 &&
          Math.abs((p[0] - e.x) * e.nx + (p[2] - e.z) * e.nz) < 0.2 &&
          ((p[0] - e.x) * e.dx + (p[2] - e.z) * e.dz) / e.len >= 0.27 &&
          ((p[0] - e.x) * e.dx + (p[2] - e.z) * e.dz) / e.len <= e.len - 0.27,
      );
      if (!edge || ![0.78, s.y * 0.55, s.y - 0.52].every((y) => support(ctx, f, u, faces.d, y))) continue;
      const floor = ctx.quads.filter(
        (q) => q.mat === 'KitSlot_roof' && q.axis === 1 && q.sign > 0 && Math.abs(q.plane / 1000 - s.y) < 0.1,
      );
      const roofPoint = f.p(u, 0, -s.d - 0.2);
      const tile = floor.find(
        (q) =>
          mm(roofPoint[0]) >= q.u0 &&
          mm(roofPoint[0]) <= q.u1 &&
          mm(roofPoint[2]) >= q.v0 &&
          mm(roofPoint[2]) <= q.v1,
      );
      if (!tile) continue;
      const y0 = Math.max(
        tile.plane / 1000 + 0.005,
        faces.inside.v0 / 1000 + 0.005,
        faces.outside.v0 / 1000 + 0.005,
      );
      return { s, f, u, faces, y0, priority: normal[0] * facade[0] + normal[2] * facade[1] };
    }
  return null;
}
export function splitScupperFace(q, u0, u1, v0, v1) {
  if (u0 <= q.u0 || u1 >= q.u1 || v0 <= q.v0 || v1 >= q.v1) return [];
  return [
    { ...q, u1: u0 },
    { ...q, u0: u1 },
    { ...q, u0, u1, v1: v0 },
    { ...q, u0, u1, v0: v1 },
  ];
}
function openMasonry(ctx, cut) {
  const { u, y0, faces } = cut;
  const replace = new Map();
  // Separate modules sometimes duplicate a parapet at a shared roof seam.
  const facesAtOpening = ctx.quads.filter((q) => q.axis === faces.inside.axis && q.mat === faces.inside.mat &&
    (q.plane === faces.inside.plane || q.plane === faces.outside.plane) &&
    q.u0 < mm(u-.115) && q.u1 > mm(u+.115) && q.v0 < mm(y0) && q.v1 > mm(y0+.155));
  for (const q of facesAtOpening) {
    const quads = splitScupperFace(q, mm(u - 0.115), mm(u + 0.115), mm(y0), mm(y0 + 0.155));
    if (!quads.length) return false;
    replace.set(q, quads);
  }
  for (const list of [ctx.quads, ctx.lod.quads])
    for (const [q, pieces] of replace) {
      const i = list.indexOf(q);
      if (i >= 0) list.splice(i, 1, ...pieces);
    }
  return true;
}
function openPipe(ctx, f, u, d, top) {
  // Join the vertical pipe and kick-out at a common mitred ring. Both ends have an open bore.
  const ends = [
      [top, d, 0],
      [0.23, d, 0.305],
      [0.115, d + 0.08, 0.608],
    ],
    radius = 0.045;
  const ring = (p, r) =>
    Array.from({ length: 8 }, (_, i) => {
      const a = (i * Math.PI) / 4,
        side = Math.cos(a) * r,
        across = Math.sin(a) * r;
      return f.p(u + side, p[0] + across * Math.sin(p[2]), p[1] + across * Math.cos(p[2]));
    });
  const outer = ends.map((v) => ring(v, radius)),
    inner = ends.map((v) => ring(v, radius - 0.004));
  for (let i = 0; i < 8; i++) {
    const j = (i + 1) % 8,
      a = ((i + 0.5) * Math.PI) / 4,
      n = f.p(Math.cos(a), 0, Math.sin(a));
    for (let k = 0; k < ends.length - 1; k++) {
      quad(ctx, metal, outer[k][i], outer[k][j], outer[k + 1][j], outer[k + 1][i], n);
      quad(
        ctx,
        metal,
        inner[k][i],
        inner[k][j],
        inner[k + 1][j],
        inner[k + 1][i],
        n.map((x) => -x),
      );
    }
    for (const k of [0, 2])
      quad(ctx, metal, outer[k][i], outer[k][j], inner[k][j], inner[k][i], [0, k ? -1 : 1, 0]);
  }
}
function hopper(ctx, cut) {
  const { f, u, y0, faces } = cut,
    inside = (faces.inside.plane * f.sign) / 1000,
    outer = faces.d;
  // Leave the mouth and the end of the liner open to the membrane and the receiver.
  for (const du of [-0.115, 0.115])
    quad(
      ctx,
      metal,
      f.p(u + du, y0, inside - 0.035),
      f.p(u + du, y0 + 0.155, inside - 0.035),
      f.p(u + du, y0 + 0.155, outer + 0.13),
      f.p(u + du, y0, outer + 0.13),
      f.p(-Math.sign(du), 0, 0),
    );
  for (const dy of [0, 0.155])
    quad(
      ctx,
      metal,
      f.p(u - 0.115, y0 + dy, inside - 0.035),
      f.p(u + 0.115, y0 + dy, inside - 0.035),
      f.p(u + 0.115, y0 + dy, outer + 0.13),
      f.p(u - 0.115, y0 + dy, outer + 0.13),
      [0, dy ? -1 : 1, 0],
    );
  const ring = (w, a, b, y) => [f.p(u - w, y, a), f.p(u + w, y, a), f.p(u + w, y, b), f.p(u - w, y, b)];
  const high = ring(0.2, outer + 0.008, outer + 0.243, y0 - 0.045),
    low = ring(0.047, outer + 0.067, outer + 0.152, y0 - 0.32);
  const normals = [f.p(0, 0, -1), f.p(1, 0, 0), f.p(0, 0, 1), f.p(-1, 0, 0)];
  for (let i = 0; i < 4; i++) {
    const next = (i + 1) % 4;
    quad(ctx, metal, high[i], high[next], low[next], low[i], normals[i]);
    tube(ctx, metal, high[i], high[next], 0.009, 6);
  }
  const d = outer + 0.11;
  openPipe(ctx, f, u, d, y0 - 0.32);
  for (let y = 0.72; y < y0 - 0.55; y += 1.75) {
    fixedBox(ctx, metal, f, u, y, outer + 0.032, 0.063, 0.045, 0.064);
    // The strap wraps the pipe without closing its bore.
    for (let i = 0; i < 8; i++) {
      const a = (i * Math.PI) / 4,
        b = ((i + 1) * Math.PI) / 4;
      const edge = (angle, h) => f.p(u + Math.cos(angle) * 0.051, h, d + Math.sin(angle) * 0.051);
      quad(
        ctx,
        metal,
        edge(a, y - 0.016),
        edge(b, y - 0.016),
        edge(b, y + 0.016),
        edge(a, y + 0.016),
        f.p(Math.cos((a + b) / 2), 0, Math.sin((a + b) / 2)),
      );
    }
  }
  // Silhouette strips suffice for the distant profile. All joins and straps remain in the close kit.
  const lod = { tris: ctx.lod.tris };
  quad(lod, metal, high[2], high[3], low[3], low[2], normals[2]);
  quad(
    lod,
    metal,
    f.p(u - 0.042, y0 - 0.32, d + 0.045),
    f.p(u + 0.042, y0 - 0.32, d + 0.045),
    f.p(u + 0.042, 0.18, d + 0.045),
    f.p(u - 0.042, 0.18, d + 0.045),
    normals[2],
  );
}

export function serviceScupper(ctx, spans) {
  const facade = street[ctx.layout.street];
  if (!retail.test(ctx.name) || !facade || !spans.length) return { spans, count: 0 };
  const edges = exteriorEdges(ctx.layout, ctx.cx, ctx.cz, 0);
  const sites = spans
    .map((s) => location(ctx, s, facade, edges))
    .filter(Boolean)
    .sort((a, b) => a.priority - b.priority);
  const cut = sites.find((site) => openMasonry(ctx, site));
  if (!cut) return { spans, count: 0 };
  hopper(ctx, cut);
  return {
    count: 1,
    spans: spans.flatMap((s) =>
      s === cut.s
        ? [
            { ...s, r: cut.u - 0.115 },
            { ...s, l: cut.u + 0.115 },
          ]
        : [s],
    ),
  };
}
