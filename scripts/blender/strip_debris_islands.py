"""Strip tiny disconnected debris islands from a weapon, then re-export.

WHY THIS EXISTS - measured, not guessed. The 50_Cal_Sniper_Rifle and LMG in Weapons.blend each carry a
small loose fragment island (17 and 30 vertices against a 1318/3458-vertex main body). Quad Remesher
treats a disconnected island as its own surface to tile, so at a 500-quad budget those fragments consume
a visible share of the budget and come back as loose shards floating beside the weapon - which is exactly
what the renders showed. The same debris is what made the LMG's remesh bounds shrink 24% on Z, because
the bounds of the remeshed result are dominated by how the main body was tiled while the fragment was
rebuilt differently.

Removing sub-threshold islands BEFORE the remesh is the fix; it is not a workaround for a broken source,
because a 17-vertex fragment contributes nothing visible to the weapon at any distance the game uses.

The main body is always kept, whatever its size, so a genuinely multi-part weapon is not harmed: the
threshold applies to islands below `--min-verts` AND below `--min-share` of the largest island.

Usage:
    blender --background --factory-startup --python strip_debris_islands.py -- ^
        --input <file.blend> --object NAME --output <out.blend> [--min-verts 50] [--min-share 0.02]
"""

import argparse
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="strip-debris-islands")
p.add_argument("--input", required=True)
p.add_argument("--object", required=True)
p.add_argument("--output", required=True)
p.add_argument("--min-verts", type=int, default=50)
p.add_argument("--min-share", type=float, default=0.02,
               help="Also require the island to be below this share of the largest island.")
opts = p.parse_args(args)

bpy.ops.wm.open_mainfile(filepath=opts.input)

target = bpy.data.objects.get(opts.object)
if target is None:
    raise SystemExit("object %r not found in %s" % (opts.object, opts.input))
me = target.data

parent = list(range(len(me.vertices)))


def find(a):
    while parent[a] != a:
        parent[a] = parent[parent[a]]
        a = parent[a]
    return a


for edge in me.edges:
    ra, rb = find(edge.vertices[0]), find(edge.vertices[1])
    if ra != rb:
        parent[rb] = ra

comps = {}
for v in me.vertices:
    comps.setdefault(find(v.index), []).append(v.index)
sizes = sorted((len(v) for v in comps.values()), reverse=True)
largest = sizes[0] if sizes else 0

print("STRIP object=%r verts=%d islands=%d sizes=%s" % (opts.object, len(me.vertices), len(comps), sizes))

if len(comps) <= 1:
    print("STRIP nothing to do (single island)")
else:
    doomed = []
    for root, verts in comps.items():
        if len(verts) == largest:
            continue  # never touch the main body
        if len(verts) < opts.min_verts and (len(verts) / largest) < opts.min_share:
            doomed.extend(verts)
    if not doomed:
        print("STRIP no island met the debris threshold (min_verts=%d, min_share=%.3f)"
              % (opts.min_verts, opts.min_share))
    else:
        keep = set(range(len(me.vertices))) - set(doomed)
        print("STRIP removing %d vert(s) across %d island(s)"
              % (len(doomed), sum(1 for v in comps.values()
                                  if len(v) < opts.min_verts and (len(v) / largest) < opts.min_share)))
        bpy.ops.object.select_all(action="DESELECT")
        target.select_set(True)
        bpy.context.view_layer.objects.active = target
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="DESELECT")
        bpy.ops.object.mode_set(mode="OBJECT")
        for i in doomed:
            me.vertices[i].select = True
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.delete(type="VERT")
        bpy.ops.object.mode_set(mode="OBJECT")

        # Re-measure to prove the deletion did what was claimed.
        parent2 = list(range(len(me.vertices)))

        def find2(a):
            while parent2[a] != a:
                parent2[a] = parent2[parent2[a]]
                a = parent2[a]
            return a

        for edge in me.edges:
            ra, rb = find2(edge.vertices[0]), find2(edge.vertices[1])
            if ra != rb:
                parent2[rb] = ra
        comps2 = {}
        for v in me.vertices:
            comps2.setdefault(find2(v.index), []).append(v.index)
        sizes2 = sorted((len(v) for v in comps2.values()), reverse=True)
        print("STRIP after: verts=%d polys=%d islands=%d sizes=%s dims=(%.4f, %.4f, %.4f)"
              % (len(me.vertices), len(me.polygons), len(comps2), sizes2, *target.dimensions))

os.makedirs(os.path.dirname(os.path.abspath(opts.output)), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=opts.output)
print("STRIP SAVED %s" % opts.output)
print("DONE_STRIP")
