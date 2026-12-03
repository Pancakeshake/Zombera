import { basis, fixedBox, fits, quad, tube } from './kit-feature-mesh.mjs';
const METAL = 'KitSlot_rainwater';
const near = (x, y) => Math.abs(x - y) < 0.085;
const canonical = (x) =>
  String(x ?? '')
    .toLowerCase()
    .replace(/[^a-z0-9]/g, '');
function inside(p, ring) {
  let yes = false;
  for (let a = 0, b = ring.length - 1; a < ring.length; b = a++) {
    const [x, z] = ring[a],
      [u, v] = ring[b];
    if (z > p[1] !== v > p[1] && p[0] < ((u - x) * (p[1] - z)) / (v - z) + x) yes = !yes;
  }
  return yes;
}
function local(ctx, p) {
  return [p[0] - ctx.cx, ctx.cz - p[1]];
}
function polygonEdges(ctx, poly) {
  if (!Array.isArray(poly) || poly.length < 3) return [];
  const pts = poly.map((p) => local(ctx, p)),
    result = [];
  for (let i = 0; i < pts.length; i++) {
    const a = pts[i],
      b = pts[(i + 1) % pts.length];
    if (Math.hypot(a[0] - b[0], a[1] - b[1]) < 0.1) continue;
    const axis = Math.abs(a[1] - b[1]) < 0.02 ? 'x' : Math.abs(a[0] - b[0]) < 0.02 ? 'z' : null;
    if (!axis) continue;
    const ai = axis === 'x' ? 0 : 1,
      ni = 1 - ai,
      mid = [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2];
    mid[ni] += 0.025;
    const sign = inside(mid, pts) ? -1 : 1;
    result.push({ axis, sign, wall: a[ni] * sign, l: Math.min(a[ai], b[ai]), r: Math.max(a[ai], b[ai]) });
  }
  return result;
}
function point(ctx, edge, p) {
  const a = local(ctx, p);
  return edge.axis === 'x' ? [a[0], edge.sign * a[1]] : [a[1], edge.sign * a[0]];
}
function atDepth(part, f) {
  return f.sign > 0 ? part.hi[f.normal] : -part.lo[f.normal];
}
function sampleLowEdge(ctx, part, f, ideal) {
  const actualD = atDepth(part, f);
  if (Math.abs(actualD - ideal) > 0.13) return null;
  let low = Infinity,
    high = -Infinity;
  for (let i = part.start; i < part.end; i++) {
    const p = i * 3;
    if (actualD - ctx.positions[p + f.normal] * f.sign > 0.068) continue;
    low = Math.min(low, ctx.positions[p + 1]);
    high = Math.max(high, ctx.positions[p + 1]);
  }
  // The rake rises along a gable. Water collects along a level eave only.
  if (!Number.isFinite(low) || high - low > 0.22) return null;
  return { l: part.lo[f.along], r: part.hi[f.along], y: low, d: actualD };
}
function eaveSpans(ctx, roof, wallEdge, sourceEdge, parts) {
  const f = basis(wallEdge.axis, wallEdge.sign);
  const overhang = sourceEdge.overhang ?? roof.overhang ?? 0,
    ideal = wallEdge.wall + overhang;
  if (overhang < 0.16 || sourceEdge.role === 'gable_end') return [];
  const a = point(ctx, wallEdge, sourceEdge.a),
    b = point(ctx, wallEdge, sourceEdge.b);
  let clips = [[Math.min(a[0], b[0]), Math.max(a[0], b[0])]];
  if (roof.eaveEdges?.length) {
    clips = roof.eaveEdges
      .map((e) => [point(ctx, wallEdge, [e.a[0], e.a[2]]), point(ctx, wallEdge, [e.b[0], e.b[2]])])
      .filter(([p, q]) => Math.abs(p[1] - ideal) < 0.13 && Math.abs(q[1] - ideal) < 0.13)
      .map(([p, q]) => [Math.min(p[0], q[0]), Math.max(p[0], q[0])]);
  }
  const segments = [];
  for (const p of parts) {
    const support = sampleLowEdge(ctx, p, f, ideal);
    if (!support) continue;
    for (const [l, r] of clips) {
      const start = Math.max(l, support.l),
        end = Math.min(r, support.r);
      if (end - start > 0.15) segments.push({ ...support, l: start, r: end });
    }
  }
  const merged = [];
  for (const seg of segments.sort((x, y) => x.l - y.l)) {
    const prev = merged.at(-1);
    if (prev && seg.l <= prev.r + 0.035 && near(seg.y, prev.y) && near(seg.d, prev.d))
      prev.r = Math.max(prev.r, seg.r);
    else merged.push(seg);
  }
  // At a cross gable or an overlapping verandah stop at the other roof. Its polygon
  // bounds are conservative here; an uninterrupted edge is preferable to a buried gutter.
  const other = ctx.parts.filter(
    (p) => p.kind === 'canopy' || (p.kind === 'roof' && canonical(p.name) !== canonical(roof.id)),
  );
  return merged.flatMap((s) => {
    let runs = [s];
    for (const p of other) {
      const lo = Math.min(p.lo[f.normal] * f.sign, p.hi[f.normal] * f.sign),
        hi = atDepth(p, f);
      if (lo > s.d + 0.025 || hi < s.d - 0.1 || p.lo[1] > s.y + 0.06 || p.hi[1] < s.y - 0.1) continue;
      const l = p.lo[f.along] - 0.025,
        r = p.hi[f.along] + 0.025;
      runs = runs.flatMap((q) =>
        r <= q.l || l >= q.r
          ? [q]
          : [
              { ...q, r: Math.min(q.r, l) },
              { ...q, l: Math.max(q.l, r) },
            ],
      );
    }
    return runs.filter((q) => q.r - q.l > 1.45);
  });
}
function obstructed(ctx, f, u, d, top, roofName) {
  return ctx.parts.some((p) => {
    if (
      !['opening', 'canopy', 'roof'].includes(p.kind) ||
      (p.kind === 'roof' && canonical(p.name) === roofName)
    )
      return false;
    if (p.hi[1] < 0.2 || p.lo[1] > top - 0.17) return false;
    const pt = f.p(u, 0, d);
    const clearance = p.kind === 'opening' ? 0.17 : 0.06;
    return (
      pt[0] >= p.lo[0] - clearance &&
      pt[0] <= p.hi[0] + clearance &&
      pt[2] >= p.lo[2] - clearance &&
      pt[2] <= p.hi[2] + clearance
    );
  });
}
function outlet(ctx, f, edge, s, roofName, levels) {
  const pipeD = edge.wall + 0.124;
  for (const inset of [0.24, 0.5, 0.85, 1.2, 1.65, 2.2, 3]) {
    for (const u of [s.r - inset, s.l + inset]) {
      if (u <= s.l + 0.08 || u >= s.r - 0.08) continue;
      if (
        !levels.every((lev) =>
          lev.some(
            (e) =>
              e.axis === edge.axis &&
              e.sign === edge.sign &&
              near(e.wall, edge.wall) &&
              u >= e.l + 0.14 &&
              u <= e.r - 0.14,
          ),
        )
      )
        continue;
      if (obstructed(ctx, f, u, pipeD, s.y, roofName)) continue;
      return u;
    }
  }
  return null;
}
function channel(ctx, f, s, u) {
  const outer = Math.min(s.d + 0.035, f.outer(ctx.envelope) - 0.008);
  const y = s.y + 0.014,
    l = s.l + 0.018,
    r = s.r - 0.018;
  // Roll the front lip and fold the back toward the roof. Give the trough two visible faces.
  const section = [
    [-0.127, 0.013],
    [-0.121, -0.043],
    [-0.1, -0.08],
    [-0.071, -0.096],
    [-0.037, -0.095],
    [-0.013, -0.077],
    [0, -0.043],
    [0, 0.002],
    [-0.012, 0.01],
    [-0.019, 0.003],
  ];
  const fall = Math.min(0.022, (r - l) * 0.002);
  const lowLeft = u < (l + r) / 2;
  const make = (along, d, h) => f.p(along, y + h + ((along === l) === lowLeft ? 0 : fall), outer + d);
  const left = section.map(([d, h]) => make(l, d, h)),
    right = section.map(([d, h]) => make(r, d, h));
  if ([...left, ...right].some((p) => !fits(ctx, p))) return null;
  for (let i = 1; i < section.length; i++) {
    const [d0, h0] = section[i - 1],
      [d1, h1] = section[i];
    const outside = f.p(0, -(d1 - d0), h1 - h0);
    quad(ctx, METAL, left[i - 1], right[i - 1], right[i], left[i], outside);
    const inner = [left[i - 1], right[i - 1], right[i], left[i]].map((p) => [p[0], p[1] + 0.003, p[2]]);
    quad(
      ctx,
      METAL,
      ...inner,
      outside.map((x) => -x),
    );
  }
  // End plates close the trough above its outlet.
  for (const [end, ring, side] of [
    [l, left, -1],
    [r, right, 1],
  ]) {
    const apex = make(end, -0.067, 0.005);
    for (let i = 1; i < ring.length - 1; i++)
      quad(ctx, METAL, apex, ring[i - 1], ring[i], apex, f.p(side, 0, 0));
  }
  for (let at = l + 0.4; at < r - 0.2; at += 1.15)
    fixedBox(ctx, METAL, f, at, y - 0.058, outer - 0.115, 0.032, 0.052, 0.062);
  return { d: outer - 0.064, y: y - 0.088 };
}
function drop(ctx, f, edge, u, spout) {
  const wall = edge.wall + 0.124,
    r = 0.038;
  const a = f.p(u, spout.y, spout.d),
    b = f.p(u, spout.y - 0.14, spout.d),
    c = f.p(u, spout.y - 0.42, wall),
    d = f.p(u, 0.31, wall),
    e = f.p(u, 0.135, Math.min(wall + 0.135, f.outer(ctx.envelope) - 0.047));
  for (const [from, to] of [
    [a, b],
    [b, c],
    [c, d],
    [d, e],
  ])
    tube(ctx, METAL, from, to, r);
  if (!fits(ctx, e)) return;
  for (const y of [0.68, spout.y - 0.62]) {
    if (y < 0.42) continue;
    fixedBox(ctx, METAL, f, u, y, wall - 0.045, 0.064, 0.044, 0.087);
    tube(ctx, METAL, f.p(u, y - 0.017, wall), f.p(u, y + 0.017, wall), r + 0.007);
  }
}
export function fitRainwater(ctx, status) {
  const occupied = new Set();
  for (const roof of ctx.layout.roofs ?? []) {
    if (!roof.eaves?.length || roof.shape === 'flat') continue;
    const roofName = canonical(roof.id),
      parts = ctx.parts.filter((p) => p.kind === 'roof' && canonical(p.name) === roofName);
    if (!parts.length) continue;
    const perimeter = polygonEdges(ctx, roof.outline);
    const levels = ctx.layout.levels
      .filter((l) => (l.level ?? 0) <= (roof.overLevel ?? 0))
      .map((l) => polygonEdges(ctx, l.outline));
    for (const e of roof.eaves) {
      const a = local(ctx, e.a),
        b = local(ctx, e.b),
        axis = Math.abs(a[1] - b[1]) < 0.02 ? 'x' : 'z',
        ai = axis === 'x' ? 0 : 1,
        mid = (a[ai] + b[ai]) / 2;
      const edge = perimeter.find(
        (p) => p.axis === axis && near(p.wall, a[1 - ai] * p.sign) && mid > p.l - 0.03 && mid < p.r + 0.03,
      );
      if (!edge) continue;
      const f = basis(edge.axis, edge.sign);
      for (const s of eaveSpans(ctx, roof, edge, e, parts)) {
        const key = [edge.axis, edge.sign, s.l, s.r, s.d, s.y]
          .map((x) => (typeof x === 'number' ? Math.round(x * 100) : x))
          .join('/');
        if (occupied.has(key)) continue;
        const u = outlet(ctx, f, edge, s, roofName, levels);
        if (u === null) continue;
        const spout = channel(ctx, f, s, u);
        if (!spout) continue;
        drop(ctx, f, edge, u, spout);
        occupied.add(key);
        status.gutters++;
        status.downpipes++;
      }
    }
  }
}
