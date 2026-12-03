import { fitStorefronts } from './kit-storefronts.mjs';
import { fitRainwater } from './kit-rainwater.mjs';
import { box } from './kit-feature-mesh.mjs';
import { finishFlatRoofs } from './kit-flat-roof-details.mjs';
import { finishFacades } from './kit-facade-details.mjs';
import { fitEntryLights } from './kit-entry-lights.mjs';

export function architecturalPart(line, home, start) {
  const id = line.replace(/^o p\d+_/, '');
  let match = id.match(/_SignBand_(.+)_[xz]_[^_]+_[^_]+$/);
  if (match) return { kind: 'sign', name: match[1], start };
  match = id.match(/_Deck_CanopySlab_(.+)_[^_]+_[^_]+$/);
  if (match) return { kind: 'canopy', name: match[1], start };
  if (id.includes('_Posts_CanopyPost_')) return { kind: 'canopyPost', name: id, start };
  if (/Level\d+_Walls_Exterior_(Door|StorefrontDoor|Storefront|Window|Arch)_/.test(id))
    return { kind: 'opening', name: id, start };
  match=id.match(/Roofs_(.+?)_Parapets_Parapet_(.+)_([xz])_[^_]+_[^_]+$/);
  if(match)return {kind:'parapet',name:match[1],axis:match[3],start};
  match=id.match(/Roofs_(.+?)_GableWalls_(\d+)_GableInfill_/);
  if(match)return {kind:'gable',name:match[1],endIndex:Number(match[2]),start};
  if (home) {
    match = id.match(/Roofs_(.+?)_(Panels_|Trims_Eaves_Fascia_)/);
    if (match) return { kind: match[2] === 'Panels_' ? 'roof' : 'fascia', name: match[1], start };
  }
  return null;
}
// Some source verandahs stop at the raised storey datum outside the deck. Continue the post
// in its original section to the first upward-facing slab under its centre, or to ground.
function fitCanopyPosts(ctx) {
  const surfaces = ctx.quads.filter((q) => q.axis === 1 && q.sign > 0);
  let count = 0;
  for (const post of ctx.parts.filter((p) => p.kind === 'canopyPost')) {
    // Structural faces are exported on the millimetre grid, so keep the foot inside that outline.
    const lo=post.lo.map(v=>Math.ceil(v*1000-.001)/1000);
    const hi=post.hi.map(v=>Math.floor(v*1000+.001)/1000);
    const [x, y, z] = lo.map((v, i) => (v + hi[i]) / 2);
    const top = post.lo[1],
      w = hi[0] - lo[0],
      d = hi[2] - lo[2];
    if (top < 0.035 || !(y > top && w > 0.025 && d > 0.025)) continue;
    let bearing = ctx.envelope.lo[1];
    for (const q of surfaces) {
      if (
        q.plane > top * 1000 + 0.5 ||
        x * 1000 < q.u0 ||
        x * 1000 > q.u1 ||
        z * 1000 < q.v0 ||
        z * 1000 > q.v1
      )
        continue;
      bearing = Math.max(bearing, q.plane / 1000);
    }
    if (top - bearing < 0.025) continue;
    if (box(ctx, 'KitSlot_trim', [x, (top + bearing) / 2, z], [w, top - bearing, d])) count++;
  }
  return count;
}
export function measurePart(part, vertices) {
  const lo = [Infinity, Infinity, Infinity],
    hi = [-Infinity, -Infinity, -Infinity];
  for (let i = part.start; i < part.end; i++)
    for (let axis = 0; axis < 3; axis++) {
      const x = vertices[3 * i + axis];
      lo[axis] = Math.min(lo[axis], x);
      hi[axis] = Math.max(hi[axis], x);
    }
  Object.assign(part, { lo, hi });
}
export function architecturalFeatures(ctx) {
  const status = {
    displays: 0,
    awnings: 0,
    canopyValances: 0,
    canopyBrackets: 0,
    fasciaSigns: 0,
    bladeSigns: 0,
    gutters: 0,
    downpipes: 0,
  };
  ctx.architecture.signs = [];
  status.groundedPosts = fitCanopyPosts(ctx);
  fitStorefronts(ctx, status);
  if (ctx.sashStyle) fitRainwater(ctx, status);
  Object.assign(status,finishFlatRoofs(ctx),finishFacades(ctx));
  Object.assign(status,fitEntryLights(ctx));
  return status;
}
