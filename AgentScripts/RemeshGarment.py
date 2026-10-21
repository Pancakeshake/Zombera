"""Rebuild a garment SOURCE at a polygon budget with quad topology, keeping the original as a bake source.

The equipping pipeline deforms whatever source it is given, so the source's TOPOLOGY is what the shipped garment
will have: a triangulated import stays triangulated however well it is fitted. This stage rebuilds it with
QuadriFlow at a stated budget, which produces all-quad topology regardless of whether the source was already under
the budget - the point is the topology, not the count.

ORDER MATTERS AND IT IS NOT NEGOTIABLE: this runs BEFORE equipping. The equipping pipeline skins per-vertex, so
remeshing afterwards would destroy every weight; and a garment that is one object must stay one object.

UVs DO NOT SURVIVE QuadriFlow - measured, the layer count comes out 0. That is why the original is kept, renamed
`<name>_hi`: `qr_bake_textures.py` needs both, co-located, to re-bake the look onto the new layout.

  blender --background <file.blend> --python AgentScripts/RemeshGarment.py -- \
      --budget "Swat Helmet:500,Swat Armour:1000" --out <remeshed.blend>
"""

import argparse
import sys
import time

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--budget", required=True, help='comma list of Name:faces, e.g. "Swat Helmet:500"')
p.add_argument("--out", required=True)
p.add_argument("--suffix", default="_hi", help="name suffix for the kept high-poly bake source")
p.add_argument("--seed", type=int, default=0)
opts = p.parse_args(args)

entries = []
for chunk in opts.budget.split(","):
    chunk = chunk.strip()
    if not chunk:
        continue
    name, _, faces = chunk.rpartition(":")
    entries.append((name.strip(), int(faces)))

for name, faces in entries:
    obj = bpy.data.objects.get(name)
    if obj is None or obj.type != "MESH":
        print("REMESH %-14s MISSING" % name)
        continue
    before = (len(obj.data.vertices), len(obj.data.polygons),
              sum(1 for f in obj.data.polygons if len(f.vertices) == 4), len(obj.data.uv_layers))

    # Keep the ORIGINAL as the bake source. QuadriFlow replaces this object's mesh in place, and the bake needs
    # both meshes in the same file at the same place, so the copy has to be made first and must own its mesh.
    hi = obj.copy()
    hi.data = obj.data.copy()
    hi.name = name + opts.suffix
    bpy.context.scene.collection.objects.link(hi)

    for other in bpy.context.selected_objects:
        other.select_set(False)
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    t0 = time.time()
    try:
        bpy.ops.object.quadriflow_remesh(target_faces=faces, use_mesh_symmetry=False,
                                         use_preserve_sharp=False, use_preserve_boundary=True,
                                         seed=opts.seed)
    except Exception as exc:                                   # noqa: BLE001
        print("REMESH %-14s FAILED %s" % (name, exc))
        continue
    dt = time.time() - t0
    after = (len(obj.data.vertices), len(obj.data.polygons),
             sum(1 for f in obj.data.polygons if len(f.vertices) == 4), len(obj.data.uv_layers))
    verdict = "OK" if after[1] <= faces * 1.25 else "OVER BUDGET"
    print("REMESH %-14s %d/%d (%d quads) -> %d/%d (%d quads) budget %d in %.1f s, uv %d -> %d  %s"
          % (name, before[0], before[1], before[2], after[0], after[1], after[2], faces, dt,
             before[3], after[3], verdict))

bpy.ops.wm.save_as_mainfile(filepath=opts.out)
print("REMESH saved %s" % opts.out)
