// Fit the hospital's two authored, vertically aligned stair rooms to their existing corridor doors.
import { box, cross, quad, sub } from './kit-feature-mesh.mjs';

const concrete = 'KitSlot_stair',
  rail = 'KitSlot_trim';
const mm = (n) => Math.round(n * 1000),
  m = (n) => mm(n) / 1000;
const unit = (v) => v.map((n) => n / Math.hypot(...v));
const point = (x, y, z) => [m(x), m(y), m(z)];

function subtract(rect, opening) {
  const [x, z, u, v] = rect;
  const a = Math.max(x, opening[0]),
    b = Math.max(z, opening[1]);
  const c = Math.min(u, opening[2]),
    d = Math.min(v, opening[3]);
  if (c <= a || d <= b) return [rect];
  return [
    [x, z, a, v],
    [c, z, u, v],
    [a, z, c, b],
    [a, d, c, v],
  ].filter((r) => r[2] > r[0] && r[3] > r[1]);
}

// The source tile is a solid cuboid. Rebuild its surviving pieces with the original material.
export function slabQuads(piece, mat) {
  const lo = piece.lo.map(mm),
    hi = piece.hi.map(mm);
  const quads = [];
  for (let axis = 0; axis < 3; axis++) {
    const u = axis === 0 ? 2 : 0,
      v = axis === 1 ? 2 : 1;
    for (const sign of [-1, 1])
      quads.push({
        axis,
        sign,
        mat,
        plane: sign > 0 ? hi[axis] : lo[axis],
        u0: lo[u],
        u1: hi[u],
        v0: lo[v],
        v1: hi[v],
      });
  }
  return quads;
}

function clippedTiles(parts, holes) {
  const replacements = new Map(),
    surfaces = [];
  for (const p of parts) {
    const cuts = holes.get(p.kind + p.level) ?? [];
    const original = [p.lo[0], p.lo[2], p.hi[0], p.hi[2]].map(m);
    const tiles = cuts.reduce((list, hole) => list.flatMap((r) => subtract(r, hole)), [original]);
    if (tiles[0] === original) {
      surfaces.push(p);
      continue;
    }
    const pieces = tiles.map(([x, z, u, v]) => ({ ...p, lo: [x, p.lo[1], z], hi: [u, p.hi[1], v] }));
    replacements.set(p.group, pieces);
    surfaces.push(...pieces);
  }
  return { replacements, surfaces };
}

function dogleg(id, level, rect, y, topY, cx, cz) {
  const [x0, z0, x1, z1] = rect;
  const x = x0 - cx,
    front = cz - z1,
    back = cz - z0,
    mid = m((y + topY) / 2);
  const mouth = m(front + 1.35),
    turn = m(back - 1.4),
    end = m(back - 0.3);
  const left = [m(x + 1.35), m(x + 2.75)],
    right = [m(x + 3.25), m(x + 4.65)];
  const flight = (span, start, finish, from, to) => {
    const centre = (span[0] + span[1]) / 2;
    return {
      rect: [span[0], mouth, span[1], turn],
      bottom: point(centre, from, start),
      top: point(centre, to, finish),
    };
  };
  const segments = [flight(left, mouth, turn, y, mid), flight(right, turn, mouth, mid, topY)];
  return {
    id: 'Hospital_' + id.replace(/^l\d+_/, '') + '_L' + level + '_to_L' + (level + 1),
    fromLevel: level,
    toLevel: level + 1,
    rect: [left[0], mouth, right[1], end],
    bottom: segments[0].bottom,
    top: segments[1].top,
    bottomLanding: [left[0], m(front + 0.1), left[1], mouth],
    topLanding: [right[0], m(front + 0.1), right[1], mouth],
    segments,
    landings: [{ y: mid, rect: [left[0], turn, right[1], end] }],
  };
}

function rooms(level) {
  return level.rooms.filter((r) => r.type === 'Stairwell');
}

function hasCorridorDoor(level, room, rect) {
  const others = new Set(level.rooms.filter((r) => r.type === 'Hallway').map((r) => r.id));
  return level.openings.some(
    (op) =>
      op.kind.includes('door') &&
      op.axis === 'x' &&
      op.line === rect[3] &&
      ((op.from === room.id && others.has(op.to)) || (op.to === room.id && others.has(op.from))),
  );
}

export function hospitalStairRepair(layout, parts, cx, cz) {
  if (layout.levels.some((f) => f.stairs?.length) || parts.some((p) => p.kind === 'stair')) return null;
  const heights = new Map(parts.filter((p) => p.kind === 'floor').map((p) => [p.level, m(p.hi[1])]));
  const stairs = [],
    holes = new Map();
  for (let i = 1; i < layout.levels.length; i++) {
    const lower = layout.levels[i - 1],
      upper = layout.levels[i];
    const from = heights.get(lower.level),
      to = heights.get(upper.level);
    if (to - from !== 4) throw Error('Unexpected hospital rise');
    for (const room of rooms(lower)) {
      const rect = room.rects[0];
      const above = rooms(upper).find((r) => r.rects.length === 1 && r.rects[0].every((v, j) => v === rect[j]));
      if (
        !above ||
        rect[2] - rect[0] !== 6 ||
        rect[3] - rect[1] !== 6 ||
        !hasCorridorDoor(lower, room, rect) ||
        !hasCorridorDoor(upper, above, rect)
      )
        throw Error('Unsupported hospital stairwell');
      const s = dogleg(room.id, lower.level, rect, from, to, cx, cz);
      stairs.push(s);
      for (const key of ['ceiling' + lower.level, 'floor' + upper.level]) {
        if (!holes.has(key)) holes.set(key, []);
        holes.get(key).push(s.rect);
      }
    }
  }
  return { ...clippedTiles(parts, holes), stairs };
}

function beam(ctx, a, b, size = 0.038) {
  const axis = unit(sub(b, a)),
    across = unit(cross(axis, Math.abs(axis[0]) < 0.8 ? [1, 0, 0] : [0, 0, 1])),
    other = cross(axis, across);
  const ring = (at) =>
    [
      [-1, -1],
      [1, -1],
      [1, 1],
      [-1, 1],
    ].map(([u, v]) => at.map((n, i) => n + (size / 2) * (u * across[i] + v * other[i])));
  const first = ring(a),
    last = ring(b);
  for (let i = 0; i < 4; i++) {
    const j = (i + 1) % 4,
      n = first[i].map((x, k) => (x + first[j][k]) / 2 - a[k]);
    quad(ctx, rail, first[i], first[j], last[j], last[i], n);
  }
  quad(
    ctx,
    rail,
    ...first,
    axis.map((n) => -n),
  );
  quad(ctx, rail, ...last, axis);
}

function handrail(ctx, a, b, height, posts) {
  const lift = (p, h) => [p[0], p[1] + h, p[2]];
  for (const h of [height * 0.55, height]) beam(ctx, lift(a, h), lift(b, h));
  for (let i = 0; i <= posts; i++) {
    const p = a.map((v, j) => v + ((b[j] - v) * i) / posts);
    beam(ctx, p, lift(p, height), 0.033);
  }
}

function makeRun(ctx, flight) {
  const { bottom, top, rect } = flight;
  const rise = top[1] - bottom[1],
    length = top[2] - bottom[2],
    sign = Math.sign(length),
    count = Math.ceil(rise / 0.175);
  const zz = (i) => bottom[2] + (length * i) / count,
    yy = (i) => bottom[1] + (rise * i) / count;
  const left = rect[0],
    right = rect[2],
    thickness = 0.15;
  for (let i = 0; i < count; i++) {
    const z = zz(i),
      next = zz(i + 1),
      y = yy(i),
      high = yy(i + 1);
    quad(ctx, concrete, [left, high, z], [right, high, z], [right, high, next], [left, high, next], [0, 1, 0]);
    quad(ctx, concrete, [left, y, z], [right, y, z], [right, high, z], [left, high, z], [0, 0, -sign]);
    for (const x of [left, right])
      quad(
        ctx,
        concrete,
        [x, y - thickness, z],
        [x, high, z],
        [x, high, next],
        [x, high - thickness, next],
        [x === left ? -1 : 1, 0, 0],
      );
  }
  const begin = bottom[2],
    end = top[2],
    y = bottom[1],
    high = top[1];
  quad(
    ctx,
    concrete,
    [left, y - thickness, begin],
    [right, y - thickness, begin],
    [right, high - thickness, end],
    [left, high - thickness, end],
    [0, -1, 0],
  );
  for (const [z, h, d] of [
    [begin, y, -sign],
    [end, high, sign],
  ])
    quad(
      ctx,
      concrete,
      [left, h - thickness, z],
      [right, h - thickness, z],
      [right, h, z],
      [left, h, z],
      [0, 0, d],
    );
  for (const x of [left + 0.045, right - 0.045])
    handrail(ctx, [x, y + rise / count, begin], [x, high, end], 0.91, 4);
}

export function drawHospitalStairs(ctx, stairs) {
  for (const s of stairs) {
    for (const flight of s.segments) makeRun(ctx, flight);
    const {
      y,
      rect: [x, z, u, v],
    } = s.landings[0];
    box(ctx, concrete, [(x + u) / 2, y - 0.09, (z + v) / 2], [u - x, 0.18, v - z]);
    handrail(ctx, [x + 0.045, y, v - 0.045], [u - 0.045, y, v - 0.045], 1.03, 3);
    for (const side of [x + 0.045, u - 0.045])
      handrail(ctx, [side, y, z + 0.04], [side, y, v - 0.045], 1.03, 1);
    const [l, front, r, back] = s.rect,
      h = s.top[1];
    for (const side of [l - 0.055, r + 0.055])
      handrail(ctx, [side, h, front + 0.03], [side, h, back + 0.055], 1.03, 4);
    handrail(ctx, [l - 0.055, h, back + 0.055], [r + 0.055, h, back + 0.055], 1.03, 3);
    const topStorey = !stairs.some((next) => next.fromLevel === s.toLevel && next.rect[0] === s.rect[0]);
    if (topStorey)
      handrail(ctx, [l - 0.055, h, front - 0.04], [s.segments[0].rect[2], h, front - 0.04], 1.03, 2);
  }
}
