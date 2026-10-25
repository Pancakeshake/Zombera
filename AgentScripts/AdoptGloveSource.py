"""Adopt an AUTHORED glove pair as the pipeline's source for `Swat Gloves`.

WHY THIS EXISTS. The pipeline names its source blends after the ITEM, not after whatever a person happened to
call the object in the file: `clothes-fit/swat-retopo/padded-gloves/Swat Gloves_padded.blend`, holding an object
called `Swat Gloves`. A new authored pair arrives as `Swat_Gloves_H_Poly` in somebody's working blend, which the
`cut` and `fit` steps will never look for. This writes the pair into that contract so the ordinary steps run:

    Swat Gloves          the mesh `cut` cuts and `assemble` appends
    Swat Gloves_source   the authored mesh the cut DECIDES on - `cut_transfer.py` measures there and projects
                         the decision onto the retopo, so an authored source that is not remeshed gets both

Both are copies of the one object. That is honest for an authored mesh: the decision and the cut then act on the
same surface, and the transfer residual is 0 by construction rather than by luck.

    blender --background <their blend> --python AgentScripts\\AdoptGloveSource.py -- \
        --object Swat_Gloves_H_Poly \
        --out "A:\Zombera\clothes-fit\swat-retopo\padded-gloves\Swat Gloves_padded.blend"

It reports the mesh's island count, its bounding box and where it sits relative to nothing but the origin, so a
pair that arrives in its own authoring space is obvious before a fit spends minutes finding out.
"""
import argparse
import sys

import bpy
from mathutils import Vector


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    parser = argparse.ArgumentParser()
    parser.add_argument("--object", required=True)
    parser.add_argument("--out", required=True)
    parser.add_argument("--keep-others", action="store_true",
                        help="leave the rest of the file alone (default: save the two glove objects only)")
    opt = parser.parse_args(argv)

    src = None
    for ob in bpy.data.objects:
        if ob.name == opt.object or ob.name.lower() == opt.object.lower():
            src = ob
            break
    if src is None or src.type != "MESH":
        raise SystemExit("no mesh object %r in this file (objects: %s)"
                         % (opt.object, ", ".join(sorted(o.name for o in bpy.data.objects if o.type == "MESH"))[:400]))

    def report(tag, ob):
        matrix = ob.matrix_world
        pts = [matrix @ v.co for v in ob.data.vertices]
        lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
        hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
        print("%s %-22s %4d verts %4d polys  bbox x %.4f..%.4f y %.4f..%.4f z %.4f..%.4f  uv=%s"
              % (tag, ob.name, len(ob.data.vertices), len(ob.data.polygons),
                 lo.x, hi.x, lo.y, hi.y, lo.z, hi.z,
                 [l.name for l in ob.data.uv_layers] or "NONE"))
    report("SOURCE", src)

    # The two objects the pipeline looks for, as independent copies at the SAME world position.
    copies = []
    for name in ("Swat Gloves", "Swat Gloves_source"):
        ob = src.copy()
        ob.data = src.data.copy()
        ob.name = name
        ob.data.name = name
        ob.parent = None
        ob.matrix_world = src.matrix_world.copy()
        bpy.context.scene.collection.objects.link(ob)
        copies.append(ob)
        report("  wrote", ob)

    if not opt.keep_others:
        keep = set(copies)
        for ob in list(bpy.data.objects):
            if ob not in keep and ob.type in ("MESH", "ARMATURE", "EMPTY"):
                bpy.data.objects.remove(ob, do_unlink=True)
        for coll in list(bpy.data.collections):
            if not coll.objects:
                bpy.data.collections.remove(coll)

    for ob in bpy.data.objects:
        # An authored garment is fitted from its own position, so neither the object nor its mesh may carry a
        # transform the fit would then bake in twice.
        ob.select_set(False)
    bpy.context.view_layer.objects.active = copies[0]
    copies[0].select_set(True)
    bpy.ops.wm.save_as_mainfile(filepath=opt.out)
    print("SAVED %s" % opt.out)


main()
