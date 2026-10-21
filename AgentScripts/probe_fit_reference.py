"""Measure a REFERENCE object and a TARGET object and report the transform that maps one onto the other.

WHY THIS EXISTS. Fitting a garment to a body region inferred from bone weights is an approximation; when a
correctly-fitted garment of the same kind already exists in the file, it is ground truth and every
inference is unnecessary. This reads both objects' world-space bounding boxes and prints the per-axis
scale and offset that would make the target occupy the reference's box exactly - so "make it like this
one" becomes a measured transform instead of a judgement call.

It also reports each object's LOCAL mesh box and its world matrix separately, because a garment whose
object transform is not identity can have a world box that says nothing about its mesh data - and the
skinned bind depends on the data, not the box.

Usage:
    blender --background --factory-startup --python probe_fit_reference.py -- <file.blend>
        --reference Shirt_Fix --target Shirt_Retopo
"""
import argparse
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="probe_fit_reference")
p.add_argument("file")
p.add_argument("--reference", required=True)
p.add_argument("--target", required=True)
opts = p.parse_args(args)

bpy.ops.wm.open_mainfile(filepath=opts.file)


def report(role, name):
    obj = bpy.data.objects.get(name)
    print("REF --- %s %r ---" % (role, name))
    if obj is None or obj.type != "MESH":
        print("REF   MISSING or not a mesh")
        return None

    loc, rot, scale = obj.matrix_world.decompose()
    print("REF   parent=%s  modifiers=%s  materials=%s  uv=%s"
          % (obj.parent.name if obj.parent else None,
             [(m.type, m.object.name if getattr(m, "object", None) else None) for m in obj.modifiers],
             [s.material.name if s.material else None for s in obj.material_slots],
             [u.name for u in obj.data.uv_layers]))

    lpts = [v.co for v in obj.data.vertices]
    llo = Vector((min(q.x for q in lpts), min(q.y for q in lpts), min(q.z for q in lpts)))
    lhi = Vector((max(q.x for q in lpts), max(q.y for q in lpts), max(q.z for q in lpts)))
    print("REF   LOCAL mesh box size=(%.4f, %.4f, %.4f)  lo=(%.4f, %.4f, %.4f)"
          % (lhi.x - llo.x, lhi.y - llo.y, lhi.z - llo.z, llo.x, llo.y, llo.z))
    print("REF   object world loc=(%.4f, %.4f, %.4f) scale=(%.5f, %.5f, %.5f)"
          % (loc.x, loc.y, loc.z, scale.x, scale.y, scale.z))

    wpts = [obj.matrix_world @ v.co for v in obj.data.vertices]
    wlo = Vector((min(q.x for q in wpts), min(q.y for q in wpts), min(q.z for q in wpts)))
    whi = Vector((max(q.x for q in wpts), max(q.y for q in wpts), max(q.z for q in wpts)))
    print("REF   WORLD box size=(%.4f, %.4f, %.4f)  lo=(%.4f, %.4f, %.4f)  hi=(%.4f, %.4f, %.4f)"
          % (whi.x - wlo.x, whi.y - wlo.y, whi.z - wlo.z, wlo.x, wlo.y, wlo.z, whi.x, whi.y, whi.z))
    print("REF   WORLD centre=(%.4f, %.4f, %.4f)"
          % ((wlo.x + whi.x) / 2, (wlo.y + whi.y) / 2, (wlo.z + whi.z) / 2))
    print("REF   verts=%d polys=%d groups=%d"
          % (len(obj.data.vertices), len(obj.data.polygons), len(obj.vertex_groups)))

    # Cross-sections by height, which is what distinguishes a fitted tee from a loose one and shows where
    # the sleeves sit relative to the torso.
    zlo, zhi = wlo.z, whi.z
    span = max(zhi - zlo, 1e-9)
    for frac in (0.1, 0.3, 0.5, 0.7, 0.9):
        band = [q for q in wpts if zlo + frac * span <= q.z <= zlo + (frac + 0.12) * span]
        if len(band) < 5:
            continue
        bx = max(q.x for q in band) - min(q.x for q in band)
        by = max(q.y for q in band) - min(q.y for q in band)
        print("REF   z=%4.0f%%  verts=%-5d  width=%.4f  depth=%.4f" % (100 * frac, len(band), bx, by))
    return (wlo, whi)


ref = report("REFERENCE", opts.reference)
tgt = report("TARGET   ", opts.target)

if ref and tgt:
    rlo, rhi = ref
    tlo, thi = tgt
    rsize, tsize = rhi - rlo, thi - tlo
    print("REF --- transform that maps the TARGET onto the REFERENCE ---")
    for i, ax in enumerate("XYZ"):
        r, t = rsize[i], tsize[i]
        print("REF   %s  reference=%.4f  target=%.4f  scale=%.5f" % (ax, r, t, (r / t) if t else 0.0))
    print("REF   uniform scale if the target kept its proportions: %.5f"
          % (rsize.z / tsize.z if tsize.z else 0.0))
    print("REF   per-axis scales: (%.5f, %.5f, %.5f)"
          % tuple((rsize[i] / tsize[i]) if tsize[i] else 0.0 for i in range(3)))
    print("REF   target centre must move from (%.4f, %.4f, %.4f) to (%.4f, %.4f, %.4f)"
          % ((tlo.x + thi.x) / 2, (tlo.y + thi.y) / 2, (tlo.z + thi.z) / 2,
             (rlo.x + rhi.x) / 2, (rlo.y + rhi.y) / 2, (rlo.z + rhi.z) / 2))
print("DONE_REF")
