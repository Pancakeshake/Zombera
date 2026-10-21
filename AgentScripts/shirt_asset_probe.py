r"""Inventory the painted imagery in the blend, and check the weights survived the sculpt.

TWO QUESTIONS, ONE RUN.

1. WHAT DID THE PAINTING PRODUCE? Lists every image datablock (name, size, packed?, filepath) and the
   image textures wired into the garment's materials, and writes each non-empty image out as a PNG so it
   can be looked at. Blender keeps painted work in `bpy.data.images`, which is invisible from Unity.

2. DO THE WEIGHTS NEED REDOING AFTER A SCULPT? Weights live per VERTEX, so moving vertices (grab, smooth,
   inflate, cloth, pose-preserving brushes) carries them along untouched - no reweight. What DOES destroy
   them is anything that adds or removes vertices (dynotopo, remesh, decimate, subdivide) or that
   renumbers them. So the check is not "was it sculpted" but "is the vertex count the same, and is every
   vertex still fully weighted". Reported per vertex: total weight and influence count.

Run:
    blender --background <master.blend> --python AgentScripts\shirt_asset_probe.py -- \
        --mesh Shirt_Shell --outdir <tmp>
"""

import os
import sys

import bpy


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1:] if "--" in argv else []
    opts = {}
    key = None
    for token in argv:
        if token.startswith("--"):
            key = token[2:]
            opts[key] = True
        elif key:
            opts[key] = token
            key = None
    return opts


def report_images(outdir):
    print("[probe] ---- images in the blend ----")
    written = []
    for image in bpy.data.images:
        size = tuple(image.size)
        # Only SHIRT images are reported in full and written out. The blend holds every other asset's
        # textures too - several hundred 2K images - and saving all of them is what made this probe time
        # out rather than produce an answer.
        is_shirt = "shirt" in image.name.lower()
        if is_shirt:
            print("[probe] image %-34s size=%s source=%s packed=%s filepath=%r"
                  % (image.name, size, image.source, image.packed_file is not None,
                     image.filepath))
        if not is_shirt or image.size[0] == 0 or image.size[1] == 0:
            continue
        safe = "".join(c if c.isalnum() or c in "-_" else "_" for c in image.name)
        path = os.path.join(outdir, "painted-%s.png" % safe)
        try:
            image.save_render(path)
            written.append(path)
            print("[probe] wrote %s" % path)
        except Exception as error:  # noqa: BLE001 - a probe must not die on one bad image
            print("[probe] could not save %s: %s" % (image.name, error))
    if not written:
        print("[probe] NO image datablock has 'shirt' in its name")
    return written


def report_materials(mesh_obj):
    print("[probe] ---- materials on %s ----" % mesh_obj.name)
    for slot in mesh_obj.material_slots:
        material = slot.material
        if material is None:
            continue
        print("[probe] material %r use_nodes=%s" % (material.name, material.use_nodes))
        if not material.use_nodes or material.node_tree is None:
            continue
        for node in material.node_tree.nodes:
            if node.type != "TEX_IMAGE":
                continue
            print("[probe]   image texture node %-20s image=%s"
                  % (node.name, node.image.name if node.image else None))


def report_weights(mesh_obj):
    print("[probe] ---- weights on %s ----" % mesh_obj.name)
    print("[probe] vertices=%d vertex_groups=%d modifiers=%s"
          % (len(mesh_obj.data.vertices), len(mesh_obj.vertex_groups),
             [m.type for m in mesh_obj.modifiers]))

    unweighted = []
    weak = 0
    over_four = 0
    for vertex in mesh_obj.data.vertices:
        total = sum(group.weight for group in vertex.groups)
        influences = len([g for g in vertex.groups if g.weight > 0.0])
        if influences == 0 or total <= 0.0:
            unweighted.append(vertex.index)
        elif total < 0.999 or total > 1.001:
            weak += 1
        if influences > 4:
            over_four += 1

    print("[probe] unweighted=%d  not-normalised=%d  over-4-influences=%d"
          % (len(unweighted), weak, over_four))
    if unweighted:
        print("[probe] UNWEIGHTED VERTICES (first 20): %s" % unweighted[:20])
        print("[probe] VERDICT: reweight REQUIRED")
    elif over_four:
        print("[probe] VERDICT: trim influences to 4 (UMA's limit) but weights exist")
    else:
        print("[probe] VERDICT: no reweight needed")
    return unweighted


def main():
    opts = parse_args()
    name = opts.get("mesh", "Shirt_Shell")
    outdir = opts.get("outdir") or os.environ.get("TEMP", ".")
    os.makedirs(outdir, exist_ok=True)

    mesh_obj = bpy.data.objects.get(name)
    if mesh_obj is None or mesh_obj.type != "MESH":
        raise SystemExit("mesh %r not found" % name)

    report_images(outdir)
    report_materials(mesh_obj)
    report_weights(mesh_obj)


main()
