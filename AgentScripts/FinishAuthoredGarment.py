"""Finish a HAND-AUTHORED garment: bake its modifiers, skin it from the body, and report the fit.

The pipeline builds its garments by placing and projecting the master's source mesh. When the shape has been
authored by hand instead - a copy of the source moved onto the body, shrinkwrapped, and its armholes modeled -
none of that placement is wanted, but the two things that make a garment SHIPPABLE are: geometry with the
modifiers baked in, and skin weights that sum to 1 and follow the body.

So this reuses the pipeline's own weight stage (`transfer_weights` + `smooth_weights` + normalisation) and the
same acceptance measurements the pipeline reports, rather than re-implementing them. Weights are transferred by
POSITION from the body's own weight field, so a garment with no vertex groups at all comes out skinned exactly
the way the pipeline's garments are.

Two things are reported that a hand-authored mesh commonly fails:

  * weight sums - a skinned vertex is the blend of its bones, so a sum under 1 pulls it toward the ARMATURE
    ORIGIN (the feet, for a UMA avatar) and the garment renders as torn shards.
  * penetration and stand-off - a shrinkwrap pulls cloth ONTO the skin, so some vertices end up inside the body.

The output is a copy with the object RENAMED as the pipeline names it (e.g. `White_Shirt_F`), so
`GraftObject.py` can put it into a build.

  blender --background <file.blend> --python AgentScripts/FinishAuthoredGarment.py -- \
      --object White_Shirt.001 --body UMA_Human_Female --rename White_Shirt_F \
      --out <finished.blend> --report <finished.txt>
"""

import argparse
import json
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, r"A:\Zombera\scripts\blender")
import EquipClothesOnUmaBody as eq                     # noqa: E402

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--object", required=True, help="the hand-authored garment object")
p.add_argument("--body", default="UMA_Human_Female")
p.add_argument("--rename", default="", help="rename the object on output, e.g. White_Shirt_F")
p.add_argument("--out", required=True)
p.add_argument("--report", default=None)
p.add_argument("--influences", type=int, default=4)
p.add_argument("--smooth", type=int, default=8, help="topological weight smoothing passes, as cloth")
p.add_argument("--smooth-spatial", type=int, default=0)
p.add_argument("--smooth-radius", type=float, default=0.02)
p.add_argument("--penetration", type=float, default=0.002)
p.add_argument("--lift", type=float, default=0.003,
               help="metres. Any vertex more than --penetration inside the body is moved out along the surface "
                    "normal to this distance. A shrinkwrap pulls cloth ONTO the skin, so a hand-authored garment "
                    "typically has a handful of vertices buried; nothing else is touched")
opts = p.parse_args(args)

obj = bpy.data.objects.get(opts.object)
if obj is None or obj.type != "MESH":
    raise SystemExit("AUTHOR no mesh object named %r in %s" % (opts.object, bpy.data.filepath))
body = bpy.data.objects.get(opts.body)
if body is None:
    raise SystemExit("AUTHOR no body named %r" % opts.body)
rig = body.parent if (body.parent and body.parent.type == "ARMATURE") else None
if rig is None:
    raise SystemExit("AUTHOR %r has no armature parent" % opts.body)

# The EVALUATED mesh is what the author sees and what must ship: a live SHRINKWRAP is ignored by Unity, and the
# exporter reads the raw mesh, so an un-applied modifier ships the un-shrunk shape.
dg = bpy.context.evaluated_depsgraph_get()
ev = obj.evaluated_get(dg)
me = ev.to_mesh()
mw = obj.matrix_world
world = [mw @ v.co for v in me.vertices]
polys = [tuple(ply.vertices) for ply in me.polygons]
uv_layers = [layer.name for layer in me.uv_layers]
uvs = []
if me.uv_layers.active is not None:
    for ply in me.polygons:
        for li in ply.loop_indices:
            uv = me.uv_layers.active.data[li].uv
            uvs.append((uv.x, uv.y))
print("AUTHOR evaluated %r: %d verts / %d faces, uv layers %s, modifiers %s"
      % (opts.object, len(world), len(polys), uv_layers, [m.type for m in obj.modifiers]))

# --- de-penetrate BEFORE skinning, so the weights follow the shipped positions -------------------------------
bvh_data = eq.body_bvh(body)
bvh = bvh_data["bvh"]
lifted = 0
if opts.lift > 0.0:
    for i, pt in enumerate(world):
        co, nor, _idx, _dist = bvh.find_nearest(pt, 0.5)
        if co is None:
            continue
        if (pt - co).dot(nor) < -opts.penetration:
            world[i] = co + nor * opts.lift
            lifted += 1
    print("AUTHOR lifted %d vertices out of the body to a %.1f mm stand-off" % (lifted, opts.lift * 1000.0))

# --- weights, from the body's own field, by position -------------------------------------------------------
per_vertex, unmatched = eq.transfer_weights(world, bvh_data, opts.influences)
per_vertex = eq.smooth_weights(per_vertex, polys, opts.smooth, opts.influences)
if opts.smooth_spatial > 0:
    per_vertex = eq.smooth_weights_spatial(per_vertex, world, opts.smooth_spatial,
                                           opts.influences, radius=opts.smooth_radius)

name_by_index = {vg.index: vg.name for vg in body.vertex_groups}
bone_names = {b.name for b in rig.data.bones}
for vg in list(obj.vertex_groups):
    obj.vertex_groups.remove(vg)
created = {}
assigned = 0
for i, blend in enumerate(per_vertex):
    if not blend:
        continue
    total = sum(blend.values())
    if total <= 0.0:
        continue
    for gi, w in blend.items():
        gname = name_by_index.get(gi)
        if gname is None or gname not in bone_names:
            continue
        vg = created.get(gname)
        if vg is None:
            vg = obj.vertex_groups.new(name=gname)
            created[gname] = vg
        vg.add([i], w / total, "REPLACE")
    assigned += 1
unresolved = sorted(n for n in created if n not in bone_names)

# --- verification, the same questions the pipeline asks ---------------------------------------------------
sums = []
unweighted = 0
for v in obj.data.vertices:
    total = 0.0
    for g in v.groups:
        total += g.weight
    if total <= 1e-9:
        unweighted += 1
    sums.append(total)
sums.sort()
inside = 0
worst = 0.0
for pt in world:
    co, nor, _idx, _dist = bvh.find_nearest(pt, 0.5)
    if co is None:
        continue
    signed = (pt - co).dot(nor)
    if signed < -opts.penetration:
        inside += 1
        worst = min(worst, signed)
standoffs = []
for pt in world:
    co, _nor, _idx, dist = bvh.find_nearest(pt, 0.5)
    if co is not None:
        standoffs.append(dist)
standoffs.sort()

report = {
    "object": opts.object,
    "body": opts.body,
    "verts": len(world),
    "faces": len(polys),
    "uvs": len(uvs),
    "groups": len(created),
    "unresolved_groups": unresolved,
    "weight_sum_min": sums[0] if sums else 0.0,
    "weight_sum_median": sums[len(sums) // 2] if sums else 0.0,
    "weight_sum_max": sums[-1] if sums else 0.0,
    "unweighted": unweighted,
    "unmatched": unmatched,
    "inside": inside,
    "worst_inside": worst,
    "standoff_median": standoffs[len(standoffs) // 2] if standoffs else 0.0,
    "standoff_p95": standoffs[int(len(standoffs) * 0.95)] if standoffs else 0.0,
    "standoff_max": standoffs[-1] if standoffs else 0.0,
}
print("AUTHOR weights: %d/%d vertices from %d groups, unresolved %d, sums min %.4f median %.4f max %.4f"
      % (assigned, len(world), len(created), len(unresolved), report["weight_sum_min"],
         report["weight_sum_median"], report["weight_sum_max"]))
print("AUTHOR fit: %d of %d vertices > %.1f mm inside the body (worst %+.4f m), stand-off median %.4f p95 %.4f m"
      % (inside, len(world), opts.penetration * 1000.0, worst, report["standoff_median"],
         report["standoff_p95"]))

obj.modifiers.clear()
_obj_mw_inv = obj.matrix_world.inverted()
if lifted:
    for i, pt in enumerate(world):
        obj.data.vertices[i].co = _obj_mw_inv @ pt

# A DUPLICATED object carries duplicated MATERIAL names (`White_Shirt_baked.001`), and the graft matches material
# slots by NAME - so the shirt would ship with an empty slot and render untextured while every other check passed.
# Strip the numeric suffix, and free the name first if another datablock in this file is holding it.
import re                                                # noqa: E402

for slot in obj.material_slots:
    mat = slot.material
    if mat is None or not re.search(r"\.\d{3}$", mat.name):
        continue
    base = re.sub(r"\.\d{3}$", "", mat.name)
    for other in bpy.data.materials:
        if other is not mat and other.name == base:
            other.name = base + "_src"
    mat.name = base
    print("AUTHOR material %r renamed to %r so a graft finds the build's slot" % (mat.name, base))

obj.parent = rig
obj.parent_type = "OBJECT"
obj.matrix_parent_inverse = rig.matrix_world.inverted()
if opts.rename:
    obj.name = opts.rename
    obj.data.name = opts.rename + "_mesh"
obj.data.update()

if opts.report:
    with open(opts.report, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=1)
bpy.ops.wm.save_as_mainfile(filepath=opts.out)
print("AUTHOR saved %s as %r" % (opts.out, obj.name))
print("AUTHOR verdict=%s" % ("PASS" if (unweighted == 0 and not unresolved
                                        and report["weight_sum_min"] >= 0.99) else "CHECK"))
