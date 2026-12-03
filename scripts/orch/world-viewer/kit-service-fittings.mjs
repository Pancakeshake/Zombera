import { fixedBox, tube, quad, box } from './kit-feature-mesh.mjs';
import { facePlane, fittingFrame, groundAt, mountRoom, reserve, roomFor } from './kit-fitting-supports.mjs';
import { cutWallOpening } from './kit-room-extracts.mjs';
const roomsOf = (ctx, types) => ctx.architecture.rooms.filter((r) => types.test(r.role + ' ' + r.label));

function displayRail(ctx, w) {
  if (w.width < 1) return false;
  const { f, u, d } = fittingFrame(w),
    inner = f.p(u, 0, d - 0.25);
  const room = roomFor(ctx, inner[0], inner[2]);
  if (!room || !/retail|sales|shop floor|grocery|produce|market/i.test(room.role + ' ' + room.label))
    return false;
  const width = Math.min(2.25, w.width - 0.14),
    points = [-0.42, 0.42].map((n) => f.p(u + n * width, 0, d + 0.31));
  const ground = points.map((p) => groundAt(ctx, p[0], p[2], w.y - 0.1));
  if (
    Math.abs(ground[0] - ground[1]) > 0.025 ||
    !reserve(
      ctx,
      f,
      u - width / 2 - 0.04,
      u + width / 2 + 0.04,
      ground[0] + 0.001,
      ground[0] + 0.43,
      d + 0.23,
      d + 0.39,
      w.id,
    )
  )
    return false;
  const mat = 'KitSlot_trolley_rail',
    y = ground[0];
  for (const p of points) {
    box(ctx, mat, [p[0], y + 0.012, p[2]], [0.14, 0.024, 0.14]);
    tube(ctx, mat, [p[0], y + 0.024, p[2]], [p[0], y + 0.395, p[2]], 0.021);
  }
  tube(ctx, mat, f.p(u - width / 2, y + 0.395, d + 0.31), f.p(u + width / 2, y + 0.395, d + 0.31), 0.032, 10);
  return true;
}
function bayFurniture(ctx, door, side, dock) {
  const { f, u, d } = fittingFrame(door),
    at = u + side * (door.width / 2 + (dock ? 0.205 : 0.44));
  if (dock) {
    const y = door.y - 0.01,
      wall = facePlane(ctx, f, at, y + 0.1, d, 0.24, 0.14);
    const front = Math.min(0.117, f.outer(ctx.envelope) - wall - 0.001);
    if (
      !Number.isFinite(wall) ||
      front < 0.065 ||
      !reserve(ctx, f, at - 0.145, at + 0.145, y - 0.115, y + 0.155, wall + 0.001, wall + front)
    )
      return false;
    const mat = 'KitSlot_dock_fender';
    fixedBox(ctx, mat, f, at, y + 0.02, wall + (front + 0.004) / 2, 0.258, 0.256, front - 0.012);
    for (const u2 of [at - 0.085, at + 0.085])
      fixedBox(ctx, 'KitSlot_flashing', f, u2, y + 0.02, wall + front - 0.0035, 0.027, 0.032, 0.007);
  } else {
    const out = d + 0.46,
      p = f.p(at, 0, out),
      y = groundAt(ctx, p[0], p[2], door.y + 0.025);
    if (!reserve(ctx, f, at - 0.115, at + 0.115, y + 0.001, y + 0.78, out - 0.115, out + 0.115)) return false;
    const mat = 'KitSlot_bay_bollard';
    fixedBox(ctx, mat, f, at, y + 0.012, out, 0.21, 0.024, 0.21);
    tube(ctx, mat, f.p(at, y + 0.024, out), f.p(at, y + 0.75, out), 0.063, 12);
    tube(ctx, 'KitSlot_bollard_band', f.p(at, y + 0.565, out), f.p(at, y + 0.626, out), 0.065, 12, false);
  }
  return true;
}
function bayPairs(ctx, door, dock) {
  if (dock) {
    const { f, u, d } = fittingFrame(door),
      p = f.p(u, 0, d - 0.3),
      room = roomFor(ctx, p[0], p[2]);
    if (
      !room ||
      !/receiv|dispatch|load|freight|stag|inbound|outbound|dock|pack/i.test(room.role + ' ' + room.label)
    )
      return 0;
  }
  const start = ctx.tris.length,
    used = ctx.reserved.length;
  if (bayFurniture(ctx, door, -1, dock) && bayFurniture(ctx, door, 1, dock)) return 1;
  ctx.tris.length = start;
  ctx.reserved.length = used;
  return 0;
}
function condenserFace(ctx, f, p, cx, front) {
  const mat = 'KitSlot_condenser',
    well = 'KitSlot_condenser_well',
    radius = 0.158,
    square = 0.169;
  const facing = f.p(0, 0, 1),
    plate = (l, r, b, t) =>
      quad(ctx, mat, p(l, b, front), p(r, b, front), p(r, t, front), p(l, t, front), facing);
  plate(-0.3175, cx - square, -0.217, 0.217);
  plate(cx + square, 0.3175, -0.217, 0.217);
  plate(cx - square, cx + square, -0.217, -square);
  plate(cx - square, cx + square, square, 0.217);
  const ring = Array.from({ length: 16 }, (_, i) => [Math.cos((i * Math.PI) / 8), Math.sin((i * Math.PI) / 8)]);
  const edge = (q, d) => p(cx + q[0] * radius, q[1] * radius, d);
  const outside = (q) => {
    const dist = square / Math.max(Math.abs(q[0]), Math.abs(q[1]));
    return p(cx + q[0] * dist, q[1] * dist, front);
  };
  for (let i = 0; i < ring.length; i++) {
    const a = ring[i],
      b = ring[(i + 1) % ring.length];
    quad(ctx, mat, outside(a), outside(b), edge(b, front), edge(a, front), facing);
    quad(
      ctx,
      well,
      edge(a, front),
      edge(b, front),
      edge(b, front - 0.046),
      edge(a, front - 0.046),
      f.p(-a[0], -a[1], 0),
    );
    quad(
      ctx,
      well,
      p(cx, 0, front - 0.046),
      edge(a, front - 0.046),
      edge(b, front - 0.046),
      p(cx, 0, front - 0.046),
      facing,
    );
  }
}
function impeller(ctx, f, p, cx, front) {
  const rotor = 'KitSlot_condenser_rotor',
    polar = (a, r, d) => p(cx + Math.cos(a) * r, Math.sin(a) * r, front + d);
  for (let i = 0; i < 4; i++) {
    const a = (i * Math.PI) / 2;
    quad(
      ctx,
      rotor,
      polar(a, 0.032, -0.022),
      polar(a + 0.29, 0.141, -0.02),
      polar(a + 0.76, 0.123, -0.012),
      polar(a + 0.88, 0.035, -0.019),
      f.p(0, 0, 1),
    );
  }
  tube(ctx, rotor, p(cx, 0, front - 0.031), p(cx, 0, front - 0.011), 0.044, 12);
}
function condenser(ctx, m) {
  const { f, u, y, wall } = m,
    mat = 'KitSlot_condenser',
    p = (x, h, d) => f.p(u + x, y + h, wall + d);
  for (const side of [-1, 1]) {
    const x = u + side * 0.245;
    fixedBox(ctx, mat, f, x, y - 0.14, wall + 0.015, 0.047, 0.26, 0.03);
    fixedBox(ctx, mat, f, x, y - 0.237, wall + 0.151, 0.047, 0.025, 0.303);
    tube(ctx, mat, p(side * 0.245, -0.25, 0.035), p(side * 0.245, -0.14, 0.26), 0.013, 6);
  }
  const casing = ctx.tris.length;
  fixedBox(ctx, mat, f, u, y, wall + 0.171, 0.635, 0.434, 0.238);
  for (let i = ctx.tris.length - 1; i >= casing; i--)
    if (ctx.tris[i].n[f.normal] * f.sign > 0.99) ctx.tris.splice(i, 1);
  const front = 0.29,
    cx = -0.092;
  condenserFace(ctx, f, p, cx, front);
  // The fan sits inside the real opening, behind the separately mounted wire guard.
  const grilleStart = ctx.tris.length;
  impeller(ctx, f, p, cx, front);
  for (const radius of [0.058, 0.113, 0.164]) {
    const ring = Array.from({ length: 12 }, (_, i) =>
      p(cx + radius * Math.cos((i * Math.PI) / 6), radius * Math.sin((i * Math.PI) / 6), front + 0.016),
    );
    for (let i = 0; i < ring.length; i++) tube(ctx, mat, ring[i], ring[(i + 1) % ring.length], 0.004, 4, false);
  }
  for (const a of [0, (Math.PI * 2) / 3, (Math.PI * 4) / 3])
    tube(
      ctx,
      mat,
      p(cx, 0, front + 0.02),
      p(cx + 0.17 * Math.cos(a), 0.17 * Math.sin(a), front + 0.02),
      0.006,
      5,
    );
  fixedBox(ctx, mat, f, u + 0.206, y, wall + front + 0.004, 0.109, 0.348, 0.009);
  for (let i = grilleStart; i < ctx.tris.length; i++) ctx.tris[i].nearOnly = true;
}
function cabinetFan(ctx) {
  for (const room of roomsOf(
    ctx,
    /plant|mechanical|cool.?room|cold.?room|freezer|refrigerat|communications|server/i,
  )) {
    const m = mountRoom(ctx, room, 0.68, 0.56, 0.326, [1.94, 2.59, 1.36]);
    if (!m) continue;
    condenser(ctx, m);
    return 1;
  }
  return 0;
}
function fireCoupling(ctx) {
  if (
    (ctx.architecture.upperFloors?.length ?? 0) < 2 &&
    !/hospital|fire-station|shopping-mall|cinema|department-store/.test(ctx.name)
  )
    return 0;
  const rooms = roomsOf(ctx, /entry|lobby|reception|stairwell|corridor/i);
  for (const room of rooms) {
    const m = mountRoom(ctx, room, 0.48, 0.36, 0.172, [0.95, 1.15]);
    if (!m) continue;
    const { f, u, y, wall } = m,
      mat = 'KitSlot_fire_inlet',
      p = (x, h, d) => f.p(u + x, y + h, wall + d);
    const inletStart = ctx.tris.length;
    fixedBox(ctx, mat, f, u, y, wall + 0.011, 0.438, 0.23, 0.022);
    tube(ctx, mat, p(-0.14, 0, 0.051), p(0.14, 0, 0.051), 0.053, 10);
    for (const x of [-0.115, 0.115]) {
      tube(ctx, mat, p(x, 0, 0.045), p(x, 0.025, 0.148), 0.045, 10);
      tube(ctx, 'KitSlot_flashing', p(x, 0.024, 0.124), p(x, 0.029, 0.157), 0.058, 8);
      fixedBox(ctx, mat, f, u + x, y + 0.029, wall + 0.161, 0.051, 0.014, 0.008);
    }
    for (let i = inletStart; i < ctx.tris.length; i++) ctx.tris[i].nearOnly = true;
    return 1;
  }
  return 0;
}
function intakeMount(ctx, room) {
  const used = ctx.reserved.length,
    m = mountRoom(ctx, room, 0.51, 0.43, 0.018, [2.41, 1.85, 1.15]);
  if (!m) return null;
  const back = ctx.walls.find(
    (q) =>
      q.axis === m.f.normal &&
      q.sign === -m.f.sign &&
      m.wall - (q.plane * m.f.sign) / 1000 > 0.065 &&
      m.wall - (q.plane * m.f.sign) / 1000 < 0.185 &&
      q.u0 <= (m.u - 0.22) * 1000 &&
      q.u1 >= (m.u + 0.22) * 1000 &&
      q.v0 <= (m.y - 0.17) * 1000 &&
      q.v1 >= (m.y + 0.17) * 1000,
  );
  if (!back) {
    ctx.reserved.length = used;
    return null;
  }
  return { ...m, ext: { plane: Math.round(m.wall * m.f.sign * 1000) }, inside: back };
}
function intake(ctx) {
  for (const room of roomsOf(ctx, /plant|mechanical|generator|transformer|pump room|switchgear|boiler/i)) {
    const m = intakeMount(ctx, room);
    if (!m) continue;
    const { f, u, y, wall } = m,
      mat = 'KitSlot_plant_louvre',
      inner = (m.inside.plane * f.sign) / 1000;
    cutWallOpening(ctx, m, 0.218, 0.161);
    for (const side of [-1, 1]) {
      fixedBox(
        ctx,
        mat,
        f,
        u + side * 0.234,
        y,
        (wall + inner) / 2 + 0.006,
        0.033,
        0.388,
        wall - inner + 0.012,
      );
      fixedBox(
        ctx,
        mat,
        f,
        u,
        y + side * 0.178,
        (wall + inner) / 2 + 0.006,
        0.438,
        0.035,
        wall - inner + 0.012,
      );
    }
    for (let i = 0; i < 6; i++) {
      const y0 = y - 0.141 + i * 0.052;
      quad(
        ctx,
        mat,
        f.p(u - 0.218, y0 + 0.027, wall - 0.03),
        f.p(u + 0.218, y0 + 0.027, wall - 0.03),
        f.p(u + 0.218, y0, wall + 0.013),
        f.p(u - 0.218, y0, wall + 0.013),
        f.p(0, 0.6, 1),
      );
    }
    return 1;
  }
  return 0;
}
// The source may assemble a double vehicle bay from abutting shutters. Protect only its outside piers.
export function vehicleBayFronts(doors) {
  const lines = new Map();
  for (const door of doors.filter((d) => d.profile === 'sectional')) {
    const { f, u, d } = fittingFrame(door),
      key = [door.component, door.axis, f.sign, d, door.y].join('|');
    if (!lines.has(key)) lines.set(key, []);
    lines.get(key).push({ door, l: u - door.width / 2, r: u + door.width / 2 });
  }
  const fronts = [];
  for (const line of lines.values()) {
    const groups = [];
    for (const bay of line.sort((a, b) => a.l - b.l)) {
      const previous = groups.at(-1);
      if (previous && bay.l - previous.r <= 0.72) previous.r = Math.max(previous.r, bay.r);
      else groups.push({ ...bay });
    }
    for (const { door, l, r } of groups) fronts.push({ ...door, [door.axis]: (l + r) / 2, width: r - l });
  }
  return fronts;
}
export function serviceFittings(ctx) {
  const bays = vehicleBayFronts(ctx.architecture.doors);
  const dock = /warehouse|cold-store|packing-shed|factory|grain-store|freight/.test(ctx.name);
  const protective = /fire-station|ambulance|mechanic|garage-workshop|council-depot|recycling/.test(ctx.name);
  return {
    trolleyRails: ctx.architecture.windows.filter((w) => w.kind === 'storefront' && displayRail(ctx, w)).length,
    dockFenderPairs: dock ? bays.reduce((n, d) => n + bayPairs(ctx, d, true), 0) : 0,
    bollardPairs: protective ? bays.reduce((n, d) => n + bayPairs(ctx, d, false), 0) : 0,
    condensers: cabinetFan(ctx),
    fireInlets: fireCoupling(ctx),
    plantIntakes: intake(ctx),
  };
}
