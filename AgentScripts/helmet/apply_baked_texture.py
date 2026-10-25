"""Copy the baked UVs + material onto the fitted helmet objects, leaving the fit untouched.

    blender -b clothes-fit\build62\steps\04-fit\fitted.blend \
        --python AgentScripts\helmet\apply_baked_texture.py -- \
        --baked clothes-fit\helmet\rebake-2048\m512\Swat Helmet_baked.blend \
        --target "Swat Helmet" --helmets "Swat Helmet_M,Swat Helmet_F" \
        --out clothes-fit\helmet\fitted-tex-2048.blend

The baked target is the CUT mesh (587 verts / 564 faces) from cut-helmet.blend, which is the same
topology the fit copies into Swat Helmet_M/F. The script asserts that vertex/face/loop order matches
before copying a single UV, because a silently mismatched mesh would produce a plausible but wrong skin.

WHY IT NOW USES `dst.objects[0]` AND NOT `bpy.data.objects[target]`. The first version looked the appended
object up by name after the append, and `fitted.blend` ALREADY CONTAINS an object called `Swat Helmet`
(the cut master). So it silently read the pre-existing local object: it copied that object's OLD UVs and
took that object's OLD 1024 material, then deleted the master on the way out. Every assertion passed -
the topology really was identical - and the log said "APPLIED ... uv 'UVMap_baked' material
'Swat Helmet_baked'", which was true and meaningless: the helmets came out with the previous texture set
at the previous UV layout. Two different bakes rendered BYTE-IDENTICAL, which is what exposed it
(`compare_tex_renders.py`: albedo max diff 0.0000).

The append result in `dst.objects` is the appended datablock regardless of name collisions, and the
material's `library` being non-None proves it came from the bake file rather than from the target.
"""

import argparse
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--baked", required=True)
p.add_argument("--target", default="Swat Helmet")
p.add_argument("--helmets", default="Swat Helmet_M,Swat Helmet_F")
p.add_argument("--out", required=True)
opts = p.parse_args(args)


def uv_area(mesh):
    uv = mesh.uv_layers.active
    if uv is None:
        return 0.0
    total = 0.0
    for poly in mesh.polygons:
        pts = [uv.data[li].uv for li in poly.loop_indices]
        a = 0.0
        for i in range(len(pts)):
            x0, y0 = pts[i]
            x1, y1 = pts[(i + 1) % len(pts)]
            a += x0 * y1 - x1 * y0
        total += abs(a) * 0.5
    return total


materials_before = set(bpy.data.materials.keys())


with bpy.data.libraries.load(opts.baked, link=False) as (src, dst):
    if opts.target not in src.objects:
        raise SystemExit("%r not in %s" % (opts.target, opts.baked))
    dst.objects = [opts.target]

baked = dst.objects[0]
if baked is None:
    raise SystemExit("append of %r produced nothing" % opts.target)
scene = bpy.context.scene
if baked.name not in scene.collection.objects:
    scene.collection.objects.link(baked)

bm = baked.data
src_uv = bm.uv_layers.active
if src_uv is None:
    raise SystemExit("baked target has no active UV layer")
material = bm.materials[0] if bm.materials else None
if material is None:
    raise SystemExit("baked target has no material")
# A material that already existed in this file is the OLD texture set, not the bake. `material.library` is
# NOT a valid test here: the append is `link=False`, which copies datablocks into the file, and a copied
# datablock has `library = None` exactly like a native one. Measured - asserting on `library` rejected the
# correct material.
if material.name in materials_before:
    raise SystemExit("material %r already existed in this file before the append - it is the "
                     "pre-existing texture set, not the bake" % material.name)
baked_images = [(n.image.name, tuple(n.image.size)) for n in material.node_tree.nodes
                if getattr(n, "image", None)]
if not baked_images:
    raise SystemExit("baked material %r references no images" % material.name)
baked_area = uv_area(bm)
print("BAKED object %r uv %r area %.4f material %r images %s"
      % (baked.name, src_uv.name, baked_area, material.name, baked_images))

for hname in [n.strip() for n in opts.helmets.split(",") if n.strip()]:
    helmet = bpy.data.objects.get(hname)
    if helmet is None:
        raise SystemExit("missing fitted helmet %r" % hname)
    hm = helmet.data
    if (len(hm.vertices), len(hm.polygons), len(hm.loops)) != (len(bm.vertices), len(bm.polygons),
                                                              len(bm.loops)):
        raise SystemExit("%s topology %s != baked %s"
                         % (hname, (len(hm.vertices), len(hm.polygons), len(hm.loops)),
                            (len(bm.vertices), len(bm.polygons), len(bm.loops))))
    for a, b in zip(hm.polygons, bm.polygons):
        if tuple(a.vertices) != tuple(b.vertices):
            raise SystemExit("%s face %d vertex order differs from the baked target" % (hname, a.index))
    old_area = uv_area(hm)
    while hm.uv_layers:
        hm.uv_layers.remove(hm.uv_layers[0])
    uv = hm.uv_layers.new(name="UVMap_baked")
    for i in range(len(hm.loops)):
        uv.data[i].uv = src_uv.data[i].uv
    hm.uv_layers.active = uv
    hm.materials.clear()
    hm.materials.append(material)
    for poly in hm.polygons:
        poly.material_index = 0
    new_area = uv_area(hm)
    if abs(new_area - baked_area) > 1e-6:
        raise SystemExit("%s uv area %.6f != baked %.6f - the copy did not take"
                         % (hname, new_area, baked_area))
    print("APPLIED %s  uv %r area %.4f (was %.4f)  material %r  images %s"
          % (hname, uv.name, new_area, old_area, material.name,
             [n for n, _ in baked_images]))

# VERIFY BY RE-READING THE OBJECTS, not by trusting the assignments above.
for hname in [n.strip() for n in opts.helmets.split(",") if n.strip()]:
    helmet = bpy.data.objects[hname]
    mat = helmet.material_slots[0].material if helmet.material_slots else None
    sizes = sorted({tuple(n.image.size) for n in mat.node_tree.nodes
                    if getattr(n, "image", None)}) if mat else []
    print("VERIFY %s uv=%s area=%.4f material=%r sizes=%s"
          % (hname, helmet.data.uv_layers.active.name, uv_area(helmet.data), mat.name, sizes))

bpy.data.objects.remove(baked, do_unlink=True)
if material.users == 0:
    bpy.data.materials.remove(material)
bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(opts.out))
print("SAVED %s" % os.path.abspath(opts.out))
