"""Assemble the finished backpack: keep the pack body, drop the broken straps, join the new ones.

Island census of BackPack_Retopo (1737 verts, 28 islands):

    767 verts   0.275 x 0.287 x 0.369   <- the pack body
    223 verts   0.089 x 0.105 x 0.329   <- ribbon strap
    223 verts   0.085 x 0.115 x 0.329   <- ribbon strap
    ...25 more, all <= 0.019 m          <- buckles / clips / hardware

The ribbons are identified by SHAPE, not by index or vertex count: they are the only islands
that are both long (>= 0.25 m on some axis) and thin (< 0.12 m on their smallest axis). Picking
"the 2nd and 3rd largest" would break the moment the source changes; picking on shape is the
property that actually distinguishes a strap from a bag or a buckle.

The pack is then centred on the SPINE BONE rather than on the body's bounding box, because the
bbox includes the arms and is not where a backpack hangs.

Usage:
  blender --background --factory-startup --python AgentScripts\build_backpack.py \
      -- <file.blend> [--pack BackPack_Retopo] [--straps Strap_Shell] [--centre]
"""

import argparse
import json
import math
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="build_backpack")
p.add_argument("file")
p.add_argument("--pack", default="BackPack_Retopo")
p.add_argument("--straps", default="Strap_Shell")
p.add_argument("--rig", default="Hips")
p.add_argument("--spine-bone", default="Spine1")
p.add_argument("--centre", action="store_true", help="centre the pack on the spine bone")
p.add_argument("--flip", action="store_true",
               help="rotate the PACK BODY 180 degrees about world Z, about its own centre, so its "
                    "pocket/front panel faces away from the wearer. Applied before the straps are "
                    "joined, so the straps keep their correct orientation -- flipping the joined "
                    "object would send them the wrong way round the shoulders.")
p.add_argument("--save", action="store_true")
p.add_argument("--json", default=None)
opts = p.parse_args(raw)

bpy.ops.wm.open_mainfile(filepath=opts.file)

pack = bpy.data.objects.get(opts.pack)
straps = bpy.data.objects.get(opts.straps)
rig = bpy.data.objects.get(opts.rig)
if pack is None:
    raise SystemExit("no pack %r" % opts.pack)
report = {"pack": pack.name, "pack_verts_before": len(pack.data.vertices)}


def world_bbox(obj, mesh=None):
    me = mesh if mesh is not None else obj.data
    pts = [obj.matrix_world @ v.co for v in me.vertices]
    return ([min(q[i] for q in pts) for i in range(3)],
            [max(q[i] for q in pts) for i in range(3)])


# ---------------------------------------------------------- drop the ribbon straps
bm = bmesh.new()
bm.from_mesh(pack.data)

# Classify EVERY island before deleting any: bmesh.ops.delete invalidates the lookup table,
# so `bm.verts[i]` raises "outdated internal index table" on the next iteration.
bm.verts.ensure_lookup_table()
seen = set()
islands = []
for seed in range(len(bm.verts)):
    if seed in seen:
        continue
    stack = [bm.verts[seed]]
    seen.add(seed)
    comp = []
    while stack:
        v = stack.pop()
        comp.append(v)
        for e in v.link_edges:
            o = e.other_vert(v)
            if o.index not in seen:
                seen.add(o.index)
                stack.append(o)
    islands.append(comp)

deleted = []
to_delete = []
for comp in islands:
    pts = [pack.matrix_world @ v.co for v in comp]
    size = [max(q[i] for q in pts) - min(q[i] for q in pts) for i in range(3)]
    if max(size) >= 0.25 and min(size) < 0.12:
        deleted.append({"verts": len(comp), "size": [round(s, 4) for s in size]})
        to_delete.append(comp)

for comp in to_delete:
    bmesh.ops.delete(bm, geom=comp, context="VERTS")

report["ribbon_islands_deleted"] = deleted
report["pack_verts_after_strip"] = len(bm.verts)
if not deleted:
    report["warning"] = "no ribbon islands matched; straps may still be present"

# ------------------------------------------------------------- centre on the spine
if opts.centre and rig is not None:
    bone = rig.data.bones.get(opts.spine_bone)
    if bone is None:
        raise SystemExit("no spine bone %r" % opts.spine_bone)
    target_x = (rig.matrix_world @ bone.head_local).x
    pts = [pack.matrix_world @ v.co for v in bm.verts]
    current_x = (min(q.x for q in pts) + max(q.x for q in pts)) / 2.0
    delta_world = Vector((target_x - current_x, 0.0, 0.0))
    delta_local = pack.matrix_world.inverted().to_3x3() @ delta_world
    for v in bm.verts:
        v.co += delta_local
    report["centre"] = {
        "spine_bone": opts.spine_bone,
        "spine_x": round(target_x, 5),
        "pack_x_before": round(current_x, 5),
        "shift_world_x": round(delta_world.x, 5),
    }

# ------------------------------------------------------ flip the pack body
# Done on the pack ALONE, before the join: the straps are correctly oriented and rotating the
# combined object would send them over the shoulders backwards.
if opts.flip:
    pts = [pack.matrix_world @ v.co for v in bm.verts]
    n = len(pts)
    pivot = Vector((sum(q.x for q in pts) / n, sum(q.y for q in pts) / n,
                    sum(q.z for q in pts) / n))
    rot = Matrix.Rotation(math.radians(180.0), 4, Vector((0.0, 0.0, 1.0)))
    mwi = pack.matrix_world.inverted()
    for v in bm.verts:
        world = pack.matrix_world @ v.co
        v.co = mwi @ (rot @ (world - pivot) + pivot)
    report["flip"] = {"axis": "world Z", "degrees": 180.0,
                      "pivot": [round(c, 5) for c in pivot]}

bm.to_mesh(pack.data)
bm.free()
pack.data.update()
# ------------------------------------------------------------- join the new straps
if straps is not None:
    mat = pack.data.materials[0] if pack.data.materials else None
    if mat is not None and not straps.data.materials:
        straps.data.materials.append(mat)
    report["straps"] = {"name": straps.name, "verts": len(straps.data.vertices),
                        "groups": len(straps.vertex_groups),
                        "materials": [m.name if m else None for m in straps.data.materials]}
    before = len(pack.data.vertices)
    with bpy.context.temp_override(active_object=pack, selected_editable_objects=[pack, straps],
                                   selected_objects=[pack, straps], object=pack):
        bpy.ops.object.join()
    report["joined"] = {"verts_before": before,
                        "verts_after": len(pack.data.vertices),
                        "expected_after": before + report["straps"]["verts"]}

# ------------------------------------------------------------------- verify + save
weighted = sum(1 for v in pack.data.vertices if any(g.weight > 0 for g in v.groups))
mass = 0.0
for v in pack.data.vertices:
    mass += sum(g.weight for g in v.groups if g.weight > 0)
report["final"] = {
    "verts": len(pack.data.vertices),
    "polys": len(pack.data.polygons),
    "weighted_vertices": weighted,
    "mean_weight_sum": round(mass / max(1, weighted), 4),
    "vertex_groups": len(pack.vertex_groups),
    "materials": [m.name if m else None for m in pack.data.materials],
    "modifiers": [(m.type, m.object.name if getattr(m, "object", None) else None)
                  for m in pack.modifiers],
    "parent": pack.parent.name if pack.parent else None,
}
lo, hi = world_bbox(pack)
report["final"]["world_bbox"] = [[round(c, 4) for c in lo], [round(c, 4) for c in hi]]
report["final"]["world_size"] = [round(hi[i] - lo[i], 4) for i in range(3)]

failures = []
if straps is not None and report.get("joined"):
    if report["joined"]["verts_after"] != report["joined"]["expected_after"]:
        failures.append("join produced %d verts, expected %d"
                        % (report["joined"]["verts_after"], report["joined"]["expected_after"]))
if weighted < len(pack.data.vertices):
    failures.append("%d vertices unweighted" % (len(pack.data.vertices) - weighted))
report["failures"] = failures

print("PACK_JSON_BEGIN")
print(json.dumps(report, indent=1))
print("PACK_JSON_END")

if opts.json:
    import os
    os.makedirs(os.path.dirname(os.path.abspath(opts.json)), exist_ok=True)
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=1)

if failures:
    raise SystemExit("PACK FAILED: %s" % "; ".join(failures))

if opts.save:
    bpy.ops.wm.save_as_mainfile(filepath=opts.file, compress=True)
    print("PACK saved %s" % opts.file)

