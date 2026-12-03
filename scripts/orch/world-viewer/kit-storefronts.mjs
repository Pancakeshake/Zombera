import { basis, fixedBox, tube, quad, fits } from './kit-feature-mesh.mjs';
const FRAME = 'KitSlot_shopfront',
  FACE = 'KitSlot_signboard',
  SHEET = 'KitSlot_canopy';
const mm = (v) => Math.round(v * 1000) / 1000 || 0;
const frontShops =
  /^(bakery|bottle-shop|butcher|cafe|clothing-shop|corner-shop|diner|drive-through-food|garden-centre|gun-store|hardware-store|hotel|newsagent|pharmacy|shopping-mall|supermarket|takeaway|twin-cinema|gas-station|post-office|gym|bowling-alley|neighbourhood-bar|pub|restaurant)$/;
const bladeShops =
  /^(bakery|butcher|cafe|newsagent|pharmacy|clothing-shop|corner-shop|takeaway|neighbourhood-bar|pub|restaurant)$/;
const foldedAwnings =
  /^(bakery|butcher|cafe|clothing-shop|corner-shop|diner|newsagent|takeaway|pub|restaurant)$/;
const normalSign = (axis, nx, nz) => (axis === 'x' ? nz : nx);
function streetVector(street) {
  const first = String(street ?? 'south')
    .trim()
    .toLowerCase()[0];
  return { s: [0, 1], n: [0, -1], e: [1, 0], w: [-1, 0] }[first] ?? [0, 1];
}
function frameAt(w) {
  return basis(w.axis, normalSign(w.axis, w.nx, w.nz));
}
function along(f, x, z) {
  return f.along === 0 ? x : z;
}
function depth(f, x, z) {
  return (f.normal === 0 ? x : z) * f.sign;
}
function extremum(part, f, outer) {
  return (f.sign > 0 === outer ? part.hi : part.lo)[f.normal] * f.sign;
}
function merged(parts) {
  return {
    lo: [0, 1, 2].map((i) => Math.min(...parts.map((p) => p.lo[i]))),
    hi: [0, 1, 2].map((i) => Math.max(...parts.map((p) => p.hi[i]))),
    parts,
  };
}
function groups(parts, kind) {
  const byName = new Map();
  for (const p of parts.filter((p) => p.kind === kind)) {
    if (!byName.has(p.name)) byName.set(p.name, []);
    byName.get(p.name).push(p);
  }
  return new Map([...byName].map(([id, arr]) => [id, merged(arr)]));
}
function frameBay(ctx, w) {
  const f = frameAt(w),
    u = along(f, w.x, w.z),
    d = depth(f, w.x, w.z);
  const rail = w.y + w.height - Math.min(0.56, w.height * 0.24);
  fixedBox(ctx, FRAME, f, u, rail, d, w.width, 0.043, 0.065);
  // The transom is subdivided only above wide display lights. Keep the sales display clear.
  if (w.width > 1.6)
    fixedBox(ctx, FRAME, f, u, (rail + w.y + w.height) / 2, d, 0.033, w.y + w.height - rail, 0.058);
  const kick = Math.min(0.185, w.height * 0.12);
  fixedBox(ctx, FRAME, f, u, w.y + kick / 2, d, w.width, kick, 0.041);
}
function faceAnchor(ctx, id, kind, f, u, y, d, w, h) {
  const normal = f.p(0, 0, 1),
    [x, , z] = f.p(u, y, d);
  ctx.architecture.signs.push({
    id,
    kind,
    profile: ctx.name,
    x: mm(x),
    y: mm(y),
    z: mm(z),
    nx: normal[0],
    nz: normal[2],
    width: mm(w),
    height: mm(h),
  });
}
function printableBand(ctx, f, u, y, plane, width, height) {
  const half = width * 0.5,
    low = y - height * 0.5,
    high = y + height * 0.5;
  const covers = [];
  for (const t of ctx.tris) {
    if (t.mat !== 'KitSlot_roof' && t.mat !== 'KitSlot_canopy') continue;
    const points = [0, 3, 6].map((i) => [t.v[i + f.along], t.v[i + 1], t.v[i + f.normal] * f.sign - plane]);
    if (
      points.every((p) => p[0] < u - half) ||
      points.every((p) => p[0] > u + half) ||
      points.every((p) => p[1] < low) ||
      points.every((p) => p[1] > high) ||
      points.every((p) => p[2] < 0.005) ||
      points.every((p) => p[2] > 0.55)
    )
      continue;
    const [a, b, c] = points,
      du = b[0] - a[0],
      dv = b[1] - a[1],
      eu = c[0] - a[0],
      ev = c[1] - a[1],
      den = du * ev - dv * eu;
    if (Math.abs(den) < 1e-8) continue;
    covers.push((x, y) => {
      const bu = ((x - a[0]) * ev - (y - a[1]) * eu) / den,
        cv = (du * (y - a[1]) - dv * (x - a[0])) / den;
      const depth = a[2] + bu * (b[2] - a[2]) + cv * (c[2] - a[2]);
      return bu >= 0 && cv >= 0 && bu + cv <= 1 && depth >= 0.005 && depth <= 0.55;
    });
  }
  for (const r of ctx.quads) {
    if ((r.mat !== 'KitSlot_roof' && r.mat !== 'KitSlot_canopy') || r.axis !== f.normal) continue;
    const depth = (r.plane / 1000) * f.sign - plane;
    if (
      depth < 0.005 ||
      depth > 0.55 ||
      r.v1 < 1000 * low ||
      r.v0 > 1000 * high ||
      r.u0 > 1000 * (u + half) ||
      r.u1 < 1000 * (u - half)
    )
      continue;
    covers.push((x, y) => r.u0 <= 1000 * x && 1000 * x <= r.u1 && r.v0 <= 1000 * y && 1000 * y <= r.v1);
  }
  if (!covers.length) return { y, height };
  // Take one continuous, unobstructed strip of the box below an intervening roof edge.
  let bestLo = 0,
    bestHi = 0,
    start = null;
  const rows = 32;
  for (let i = 0; i <= rows; i++) {
    const v = low + ((high - low) * i) / rows;
    const hit = [-0.495, -0.38, -0.2, 0, 0.2, 0.38, 0.495].some((t) =>
      covers.some((ray) => ray(u + t * width, v)),
    );
    if (!hit && start === null) start = v;
    if ((hit || i === rows) && start !== null) {
      const end = hit ? v - height / rows : v;
      if (end - start > bestHi - bestLo) {
        bestLo = start;
        bestHi = end;
      }
      start = null;
    }
  }
  return { y: (bestLo + bestHi) / 2, height: bestHi - bestLo };
}
function fascia(ctx, status, street) {
  if (ctx.sashStyle) return;
  const boards = groups(ctx.parts, 'sign');
  const openings = [...ctx.architecture.doors, ...ctx.architecture.windows];
  for (const spec of ctx.layout.exterior?.signBands ?? []) {
    const board = boards.get(spec.id);
    if (!board || /loading|delivery|service|platform/i.test(spec.id)) continue;
    // Ground-floor opening normals distinguish the street face from a rear loading elevation.
    const candidate = openings.filter(
      (w) => w.axis === spec.axis && w.nx * street[0] + w.nz * street[1] > 0.5,
    );
    if (!candidate.length) continue;
    const f = frameAt(candidate[0]),
      l = board.lo[f.along],
      r = board.hi[f.along],
      u = (l + r) / 2,
      y = (board.lo[1] + board.hi[1]) / 2,
      h = board.hi[1] - board.lo[1],
      base = extremum(board, f, true);
    if (
      !candidate.some(
        (w) =>
          Math.abs(depth(f, w.x, w.z) - base) < 3.25 &&
          along(f, w.x, w.z) > l - 2 &&
          along(f, w.x, w.z) < r + 2,
      )
    )
      continue;
    if (r - l < 1.1 || h < 0.33) continue;
    const face = Math.min(base + 0.035, f.outer(ctx.envelope) - 0.001);
    if (face > base + 0.004) {
      const t = face - base;
      for (const y0 of [board.lo[1] + 0.03, board.hi[1] - 0.03])
        fixedBox(ctx, FRAME, f, u, y0, base + t / 2, r - l, 0.055, t);
      for (const x of [l + 0.03, r - 0.03]) fixedBox(ctx, FRAME, f, x, y, base + t / 2, 0.052, h - 0.1, t);
    }
    const band = printableBand(ctx, f, u, y, base, r - l - 0.2, h - 0.14);
    if (band.height < 0.22) continue;
    faceAnchor(ctx, spec.id, 'fascia', f, u, band.y, base, r - l - 0.2, band.height);
    status.fasciaSigns++;
  }
}
function slabCovers(can, f, u, d) {
  return can.parts.some(
    (p) =>
      u >= p.lo[f.along] - 0.002 &&
      u <= p.hi[f.along] + 0.002 &&
      d >= extremum(p, f, false) - 0.002 &&
      d <= extremum(p, f, true) + 0.002,
  );
}
function blade(ctx, cans, w, clearance) {
  const f = frameAt(w),
    u = along(f, w.x, w.z),
    d = depth(f, w.x, w.z),
    width = 0.68,
    thick = 0.072,
    h = 0.305;
  const center = d + 0.66,
    posts = [center - width * 0.3, center + width * 0.3];
  const can = cans.find((c) => posts.every((p) => slabCovers(c, f, u, p)));
  if (!can) return false;
  const top = can.lo[1] - 0.09,
    y = top - h / 2;
  if (top - h < clearance) return false;
  if (!fixedBox(ctx, FRAME, f, u, y, center, thick, h, width)) return false;
  const faceThickness = 0.004;
  for (const sign of [-1, 1]) {
    fixedBox(
      ctx,
      FACE,
      f,
      u + sign * (thick / 2 + faceThickness / 2),
      y,
      center,
      faceThickness,
      h - 0.028,
      width - 0.028,
    );
    const ff = basis(w.axis === 'x' ? 'z' : 'x', sign),
      [x0, , z0] = f.p(u + sign * (thick / 2 + faceThickness), y, center);
    faceAnchor(
      ctx,
      'blade-' + w.id + (sign > 0 ? '-front' : '-back'),
      'blade',
      ff,
      along(ff, x0, z0),
      y,
      depth(ff, x0, z0),
      width - 0.075,
      h - 0.042,
    );
  }
  for (const p of posts) fixedBox(ctx, FRAME, f, u, top + 0.047, p, 0.024, 0.097, 0.024);
  return true;
}
function valance(ctx, status, can, f) {
  const u = (can.lo[f.along] + can.hi[f.along]) / 2,
    w = can.hi[f.along] - can.lo[f.along],
    d = extremum(can, f, true);
  const low = can.lo[1],
    n = can.parts.filter((p) => Math.abs(extremum(p, f, true) - d) < 0.02);
  if (w < 1.3 || !n.length) return;
  // Only dress the actual leading slab edge. Cutouts stay clear.
  const intervals = n.map((p) => [p.lo[f.along], p.hi[f.along]]).sort((a, b) => a[0] - b[0]),
    spans = [];
  for (const [l, r] of intervals) {
    const prev = spans.at(-1);
    if (prev && l <= prev[1] + 0.006) prev[1] = Math.max(prev[1], r);
    else spans.push([l, r]);
  }
  for (const [l, r] of spans)
    if (r - l > 1 && fixedBox(ctx, FRAME, f, (l + r) / 2, low - 0.038, d - 0.026, r - l, 0.1, 0.05))
      status.canopyValances++;
}
function canopyBrackets(ctx, can, f, bays) {
  const front = extremum(can, f, true),
    ceiling = can.lo[1],
    attached = [];
  for (const bay of bays) {
    const wall = depth(f, bay.x, bay.z),
      mid = along(f, bay.x, bay.z);
    if (front - wall < 0.65 || front - wall > 3.1) continue;
    // At each jamb, a short load-bearing knee connects the frame to the original soffit.
    for (const side of [-1, 1]) {
      const u = mid + side * (bay.width / 2 + 0.037);
      if (attached.some((x) => Math.abs(u - x) < 1.8)) continue;
      if (
        ctx.architecture.doors.some(
          (d) =>
            d.axis === bay.axis &&
            Math.abs(depth(f, d.x, d.z) - wall) < 0.2 &&
            Math.abs(along(f, d.x, d.z) - u) < d.width / 2 + 0.12,
        )
      )
        continue;
      const tip = wall + Math.min(front - wall - 0.1, 0.92);
      if (!slabCovers(can, f, u, tip)) continue;
      const base = f.p(u, ceiling - 0.39, wall + 0.082),
        end = f.p(u, ceiling - 0.016, tip);
      if (!tube(ctx, FRAME, base, end, 0.024, 4)) continue;
      fixedBox(ctx, FRAME, f, u, ceiling - 0.32, wall + 0.065, 0.066, 0.21, 0.045);
      attached.push(u);
    }
  }
  return attached.length;
}
function awning(ctx, w, canopies) {
  const f = frameAt(w),
    u = along(f, w.x, w.z),
    d = depth(f, w.x, w.z);
  if (canopies.some((c) => slabCovers(c, f, u, d + 0.28)) || w.width < 1.12) return false;
  if (
    ctx.architecture.doors.some(
      (door) =>
        door.axis === w.axis &&
        Math.abs(depth(f, door.x, door.z) - d) < 0.2 &&
        Math.abs(along(f, door.x, door.z) - u) < (door.width + w.width) / 2 + 0.08,
    )
  )
    return false;
  const dims = ctx.envelope,
    project = Math.min(0.92, f.outer(dims) - d - 0.035);
  if (project < 0.55) return false;
  const half = w.width / 2 + 0.035,
    l = u - half,
    r = u + half,
    y = w.y + w.height + 0.07,
    outer = d + project,
    tip = y - 0.25;
  const A = f.p(l, y, d + 0.045),
    B = f.p(r, y, d + 0.045),
    C = f.p(r, tip, outer),
    D = f.p(l, tip, outer);
  if ([A, B, C, D].some((p) => !fits(ctx, p))) return false;
  quad(ctx, SHEET, A, B, C, D, [0, 1, 0]);
  const under = [A, B, C, D].map((p) => [p[0], p[1] - 0.035, p[2]]);
  quad(ctx, FRAME, ...under, [0, -1, 0]);
  quad(ctx, FRAME, D, C, under[2], under[3], f.p(0, 0, 1));
  quad(ctx, FRAME, A, D, under[3], under[0], f.p(-1, 0, 0));
  quad(ctx, FRAME, B, C, under[2], under[1], f.p(1, 0, 0));
  for (const at of [l + 0.06, r - 0.06])
    tube(ctx, FRAME, f.p(at, y - 0.52, d + 0.06), f.p(at, tip - 0.035, outer - 0.08), 0.019, 6);
  return true;
}
export function fitStorefronts(ctx, status) {
  const street = streetVector(ctx.layout.street),
    shops = ctx.architecture.windows.filter((w) => w.kind === 'storefront');
  for (const w of shops) {
    frameBay(ctx, w);
    status.displays++;
  }
  fascia(ctx, status, street);
  if (!frontShops.test(ctx.name) || !shops.length) return;
  const onStreet = shops.filter((w) => w.nx * street[0] + w.nz * street[1] > 0.5);
  if (!onStreet.length) return;
  const cans = [...groups(ctx.parts, 'canopy').values()];
  const floorY = Math.min(...ctx.architecture.doors.map((d) => d.y - 0.08));
  if (bladeShops.test(ctx.name) && onStreet.some((w) => blade(ctx, cans, w, floorY + 2.08)))
    status.bladeSigns++;
  const f = frameAt(onStreet[0]);
  for (const c of cans) {
    const shaded = onStreet.filter((w) => slabCovers(c, f, along(f, w.x, w.z), depth(f, w.x, w.z) + 0.3));
    if (!shaded.length) continue;
    valance(ctx, status, c, f);
    status.canopyBrackets += canopyBrackets(ctx, c, f, shaded);
  }
  if (foldedAwnings.test(ctx.name)) for (const w of onStreet) if (awning(ctx, w, cans)) status.awnings++;
}
