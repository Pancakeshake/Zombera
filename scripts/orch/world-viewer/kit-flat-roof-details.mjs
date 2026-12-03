import { basis, fixedBox, quad } from './kit-feature-mesh.mjs';
import { serviceScupper } from './kit-roof-outlets.mjs';

const local = (ctx, p) => [p[0] - ctx.cx, ctx.cz - p[1]];
const key = (v) => Math.round(v * 1000);
function inside(x, z, ring) {
  let result = false;
  for (let i = 0, j = ring.length - 1; i < ring.length; j = i++) {
    const a = ring[i],
      b = ring[j];
    if (a[1] > z !== b[1] > z && x < ((b[0] - a[0]) * (z - a[1])) / (b[1] - a[1]) + a[0]) result = !result;
  }
  return result;
}
function roofCells(ring) {
  const xs = [...new Set(ring.map((p) => p[0]))].sort((a, b) => a - b);
  const zs = [...new Set(ring.map((p) => p[1]))].sort((a, b) => a - b);
  const cells = [];
  for (let i = 1; i < xs.length; i++)
    for (let j = 1; j < zs.length; j++) {
      if (inside((xs[i - 1] + xs[i]) / 2, (zs[j - 1] + zs[j]) / 2, ring))
        cells.push([xs[i - 1], zs[j - 1], xs[i], zs[j]]);
    }
  return cells;
}
function onRect(q, x, z) {
  return q.u0 <= x * 1000 + 0.5 && q.u1 >= x * 1000 - 0.5 && q.v0 <= z * 1000 + 0.5 && q.v1 >= z * 1000 - 0.5;
}
function boundary(roof, ring, ctx) {
  const edges =
    roof.parapet.edges === 'all'
      ? ring.map((a, i) => [a, ring[(i + 1) % ring.length]])
      : (roof.parapet.edges ?? []).map(([a, b]) => [local(ctx, a), local(ctx, b)]);
  return edges.map(([a, b]) => {
    const ax = Math.abs(a[1] - b[1]) < 0.001 ? 'x' : 'z',
      i = ax === 'x' ? 0 : 1,
      n = 1 - i;
    const pt = [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2];
    pt[n] += 0.035;
    const sign = inside(pt[0], pt[1], ring) ? 1 : -1;
    return { axis: ax, sign, l: Math.min(a[i], b[i]), r: Math.max(a[i], b[i]), d: a[n] * sign };
  });
}
function restoreDecks(ctx, roofs, existing, stats) {
  if (existing.length || ctx.tris.some((t) => t.mat === 'KitSlot_roof')) return [];
  const floors = ctx.quads.filter((q) => q.mat === 'KitSlot_floor' && q.axis === 1 && q.sign > 0),
    restored = [];
  for (const roof of roofs) {
    const ring = roof.outline.map((p) => local(ctx, p));
    if (
      ring.some((p, i) => p[0] !== ring[(i + 1) % ring.length][0] && p[1] !== ring[(i + 1) % ring.length][1])
    )
      continue;
    const cells = roofCells(ring);
    if (!cells.length) continue;
    // Every cell must bear on an actual ceiling at the same datum. Never bridge an absent wing.
    const samples = cells.map(([x, z, u, v]) =>
      floors
        .filter(
          (q) => onRect(q, (x + u) / 2, (z + v) / 2) && Math.abs(q.plane / 1000 - roof.eaveY - 0.5) < 0.12,
        )
        .map((q) => q.plane),
    );
    if (samples.some((a) => !a.length)) continue;
    const deckPlane = Math.max(...samples[0]);
    if (samples.some((s) => !s.includes(deckPlane))) continue;
    const deck = deckPlane / 1000,
      membrane = deck + 0.008,
      cap = deck + roof.parapet.height;
    ctx.envelope.hi[1] = Math.max(ctx.envelope.hi[1], cap + 0.05);
    for (const [x, z, u, v] of cells)
      quad(
        ctx,
        'KitSlot_roof',
        [x, membrane, z],
        [x, membrane, v],
        [u, membrane, v],
        [u, membrane, z],
        [0, 1, 0],
      );
    stats.restoredRoofs++;
    for (const edge of boundary(roof, ring, ctx)) {
      const { l, r, d, axis, sign } = edge,
        f = basis(axis, sign),
        length = r - l;
      // Match the existing kit's 100 mm masonry and folded 150 mm cover. The reveal stays inside the lot.
      fixedBox(ctx, 'KitSlot_wall', f, (l + r) / 2, (deck + cap) / 2, d + 0.052, length, cap - deck, 0.1);
      fixedBox(ctx, 'KitSlot_flashing', f, (l + r) / 2, cap + 0.025, d + 0.07, length, 0.05, 0.14);
      restored.push({ ...edge, d: d + 0.102, y: deck });
      stats.restoredParapets++;
    }
  }
  return restored;
}
function deckBands(ctx, roofSurfaces) {
  const spans = [];
  for (const p of ctx.parts.filter((p) => p.kind === 'parapet')) {
    const f = basis(p.axis, 1),
      u = (p.lo[f.along] + p.hi[f.along]) / 2;
    const center = (p.lo[f.normal] + p.hi[f.normal]) / 2,
      y = p.lo[1];
    const supported = (sign) => {
      const point = f.p(u, y, center + sign * 0.19);
      return roofSurfaces.some((q) => Math.abs(q.plane / 1000 - y) < 0.095 && onRect(q, point[0], point[2]));
    };
    const pos = supported(1),
      neg = supported(-1);
    if (pos === neg) continue;
    const sign = pos ? 1 : -1,
      d = sign > 0 ? p.hi[f.normal] : -p.lo[f.normal];
    spans.push({ axis: p.axis, sign, l: p.lo[f.along], r: p.hi[f.along], d, y });
  }
  return spans;
}
function joinBands(spans) {
  const byLine = new Map();
  for (const s of spans) {
    const k = [s.axis, s.sign, key(s.d), key(s.y)].join('|');
    if (!byLine.has(k)) byLine.set(k, []);
    byLine.get(k).push(s);
  }
  return [...byLine.values()].flatMap((items) => {
    const runs = [];
    for (const s of items.sort((a, b) => a.l - b.l)) {
      const last = runs.at(-1);
      if (last && s.l <= last.r + 0.004) last.r = Math.max(last.r, s.r);
      else runs.push({ ...s });
    }
    return runs;
  });
}
function addBand(ctx, s) {
  const f = basis(s.axis, s.sign),
    l = s.l + 0.048,
    r = s.r - 0.048;
  if (r - l < 0.28) return false;
  // Folded termination, 210 mm upstand, 45 degree cant and 120 mm cover on the roof membrane.
  // The runtime lifts membranes 45 mm. The foot clears both the GLB and the lifted membrane.
  const profile = [
    [0.003, 0.28],
    [0.021, 0.263],
    [0.021, 0.134],
    [0.09, 0.065],
    [0.184, 0.056],
    [0.205, 0.011],
    [0.205, 0.002],
  ];
  for (let i = 1; i < profile.length; i++) {
    const [d0, y0] = profile[i - 1],
      [d1, y1] = profile[i];
    const start = ctx.tris.length;
    quad(
      ctx,
      'KitSlot_flashing',
      f.p(l, s.y + y0, s.d + d0),
      f.p(r, s.y + y0, s.d + d0),
      f.p(r, s.y + y1, s.d + d1),
      f.p(l, s.y + y1, s.d + d1),
      f.p(0, d1 - d0, y0 - y1),
    );
    if (i !== 2) for (let j = start; j < ctx.tris.length; j++) ctx.tris[j].nearOnly = true;
  }
  return true;
}
export function finishFlatRoofs(ctx) {
  const stats = { restoredRoofs: 0, restoredParapets: 0, flashingRuns: 0 };
  const roofs = (ctx.layout.roofs ?? []).filter(
    (r) => r.parapet?.height > 0 && r.outline?.length && r.pitchRatio?.[0] === 0,
  );
  if (!roofs.length) return stats;
  const existing = ctx.quads.filter((q) => q.mat === 'KitSlot_roof' && q.axis === 1 && q.sign > 0);
  const restored = restoreDecks(ctx, roofs, existing, stats);
  const outlets=serviceScupper(ctx,joinBands([...deckBands(ctx, existing), ...restored]));
  stats.shopScuppers=outlets.count;
  for (const span of outlets.spans)
    if (addBand(ctx, span)) stats.flashingRuns++;
  return stats;
}
