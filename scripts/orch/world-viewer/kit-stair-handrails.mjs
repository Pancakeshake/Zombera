import { tube } from './kit-feature-mesh.mjs';

const steel = 'KitSlot_handrail_int';
const mm = (n) => Math.round(n * 1000);

function runTreads(s, topFaces) {
  const [x, z, u, v] = s.rect,
    ax = s.top[0] === s.bottom[0] ? 2 : 0,
    sign = Math.sign(s.top[ax] - s.bottom[ax]);
  const side = 2 - ax,
    loc = (lo, hi) => [(lo + hi) / 2000, lo / 1000, hi / 1000];
  const rows = [];
  for (const q of topFaces) {
    if (q.plane / 1000 < s.bottom[1] + 0.01 || q.plane / 1000 > s.top[1] + 0.002) continue;
    const [xx, l, r] = loc(q.u0, q.u1),
      [zz, b, t] = loc(q.v0, q.v1);
    if (l < x - 0.005 || r > u + 0.005 || b < z - 0.005 || t > v + 0.005) continue;
    rows.push({ along: ax === 0 ? xx : zz, y: q.plane / 1000, l: side === 0 ? l : b, r: side === 0 ? r : t });
  }
  rows.sort((a, b) => (a.along - b.along) * sign);
  if (rows.length < 5 || rows.at(-1).y < s.top[1] - 0.01) return null;
  for (let i = 1; i < rows.length; i++) if (rows[i].y < rows[i - 1].y - 0.002) return null;
  return { rows, ax, side };
}

function touchesWall(s, axis, sideAt, walls) {
  const other = 2 - axis;
  const left = s.rect[axis === 0 ? 0 : 1],
    right = s.rect[axis === 0 ? 2 : 3];
  const y = (along) =>
    s.bottom[1] + ((s.top[1] - s.bottom[1]) * (along - s.bottom[axis])) / (s.top[axis] - s.bottom[axis]);
  for (const q of walls) {
    const parallel = q.axis === other;
    if (parallel && Math.abs(q.plane / 1000 - sideAt) > 0.045) continue;
    if (!parallel && (q.u0 > mm(sideAt + 0.03) || q.u1 < mm(sideAt - 0.03))) continue;
    const a = parallel ? Math.max(left, q.u0 / 1000) : q.plane / 1000;
    const b = parallel ? Math.min(right, q.u1 / 1000) : a;
    if (a > b || a < left + 0.07 || b > right - 0.07) {
      if (!parallel || Math.min(b, right - 0.07) < Math.max(a, left + 0.07)) continue;
    }
    if (q.v0 / 1000 < Math.max(y(a), y(b)) + 0.98 && q.v1 / 1000 > Math.min(y(a), y(b)) + 0.025) return true;
  }
  return false;
}

function railSide(ctx, run, at) {
  const { rows, ax } = run,
    first = rows[0],
    last = rows.at(-1);
  const sideClear = rows.every((r) => at >= r.l + 0.02 && at <= r.r - 0.02);
  if (!sideClear) return false;
  const pos = (along, y) => (ax === 0 ? [along, y, at] : [at, y, along]);
  const diff = last.along - first.along,
    rise = last.y - first.y;
  const points = Math.ceil(Math.hypot(diff, rise) / 1.35);
  const firstTri = ctx.tris.length;
  const low = pos(first.along, first.y + 0.925),
    high = pos(last.along, last.y + 0.925);
  if (!tube(ctx, steel, low, high, 0.022, 8)) return false;
  // Feet are cast into measured horizontal treads at both ends and intermediate pickets.
  for (let i = 0; i <= points; i++) {
    const at = rows[Math.round((i * (rows.length - 1)) / points)];
    const h = first.y + 0.925 + (rise * (at.along - first.along)) / diff;
    if (!tube(ctx, steel, pos(at.along, at.y - 0.006), pos(at.along, h), 0.017, 4, false)) {
      ctx.tris.length = firstTri;
      return false;
    }
  }
  for (let i = firstTri; i < ctx.tris.length; i++) ctx.tris[i].nearOnly = true;
  return true;
}

export function fitStairHandrails(ctx) {
  const stairs = ctx.architecture.stairs?.filter((s) => !s.segments);
  if (!stairs?.length) return { railedFlights: 0, inclinedRails: 0 };
  const faces = ctx.quads.filter((q) => q.mat === 'KitSlot_stair' && q.axis === 1 && q.sign > 0);
  const walls = ctx.quads.filter(
    (q) =>
      q.axis !== 1 &&
      (q.mat === 'KitSlot_wall' || q.mat === 'KitSlot_wall_int' || q.mat.includes('door_casing')),
  );
  let railedFlights = 0,
    inclinedRails = 0;
  for (const s of stairs) {
    const run = runTreads(s, faces);
    if (!run) continue;
    const left = run.side === 0 ? s.rect[0] : s.rect[1],
      right = run.side === 0 ? s.rect[2] : s.rect[3];
    const width = right - left;
    if (width - 0.101 < 0.84) continue;
    let count = 0;
    for (const at of [left + 0.074, right - 0.074]) {
      if (touchesWall(s, run.ax, at, walls) || !railSide(ctx, run, at)) continue;
      count++;
      if (width < 1.18) break;
    }
    if (count) railedFlights++;
    inclinedRails += count;
  }
  return { railedFlights, inclinedRails };
}
