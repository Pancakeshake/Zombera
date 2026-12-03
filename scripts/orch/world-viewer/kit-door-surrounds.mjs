import { basis, fits, fixedBox, quad } from './kit-feature-mesh.mjs';

// The guide webs and returns sit just outside the moving shutter's clear width.
const metal = 'KitSlot_garage_channel';
function fitGuideSet(ctx, d) {
  const f = basis(d.axis, d.nx || d.nz),
    u = f.along === 0 ? d.x : d.z,
    depth = (f.normal === 0 ? d.x : d.z) * f.sign;
  const outer = Math.min(depth + 0.073, f.outer(ctx.envelope) - 0.001),
    inside = depth - 0.07;
  if (outer - depth < 0.036) return false;
  const start = ctx.tris.length,
    base = d.y + 0.006,
    head = d.y + d.height + 0.042;
  const l = u - d.width / 2 - 0.077,
    r = u + d.width / 2 + 0.077;
  if (!fits(ctx, f.p(l, head + 0.048, outer)) || !fits(ctx, f.p(r, base, inside - 0.005))) return false;
  for (const side of [-1, 1]) {
    const lip = u + side * (d.width / 2 + 0.014),
      web = lip + side * 0.047;
    for (const plane of [inside, outer - 0.005])
      fixedBox(ctx, metal, f, (web + lip) / 2, (base + head) / 2, plane, 0.047, head - base, 0.01);
    fixedBox(ctx, metal, f, web, (base + head) / 2, (inside + outer) / 2, 0.009, head - base, outer - inside);
  }
  // The 25 mm folded drip edge returns in front of the steel head flashing.
  quad(
    ctx,
    metal,
    f.p(l, head + 0.048, depth + 0.029),
    f.p(r, head + 0.048, depth + 0.029),
    f.p(r, head + 0.03, outer),
    f.p(l, head + 0.03, outer),
    [0, 1, 0],
  );
  fixedBox(ctx, metal, f, u, head + 0.0175, outer - 0.0035, r - l, 0.025, 0.007);
  for (let i = start; i < ctx.tris.length; i++) ctx.tris[i].nearOnly = true;
  return true;
}

export function fitGarageGuides(ctx) {
  let sets = 0;
  for (const door of ctx.architecture.doors) {
    if (door.profile === 'sectional' && door.width >= 1.65 && fitGuideSet(ctx, door)) sets++;
  }
  return sets;
}
