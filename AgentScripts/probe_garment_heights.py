"""Measure where a fitted garment's hem / waist sits against the body, in metres.

WHY THIS EXISTS. "The shirt is too short" is a render opinion; `hem_lift_m` is a number in metres. This prints
the numbers the registry knob is measured in: the garment's own vertical extent, the body's own landmarks
(waist, hips, shoulder top) and the GAP between two garments' hems - which is the midriff a shirt has to cover.

    blender -b <fitted.blend> --python AgentScripts/probe_garment_heights.py -- \
        --body UMA_Human_Male --objects "Police_Shirt_M,Police_Pants_M"
"""
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


BODY = opt("--body", "UMA_Human_Male")
OBJECTS = [n.strip() for n in opt("--objects", "").split(",") if n.strip()]


def reopen():
    def walk(lc):
        lc.exclude = False
        lc.hide_viewport = False
        for kid in lc.children:
            walk(kid)
    walk(bpy.context.view_layer.layer_collection)
    bpy.context.view_layer.update()


reopen()
dg = bpy.context.evaluated_depsgraph_get()


def world_points(name):
    ob = bpy.data.objects[name]
    ev = ob.evaluated_get(dg)
    mw = ev.matrix_world
    pts = [mw @ v.co for v in ev.to_mesh().vertices]
    ev.to_mesh_clear()
    return pts


for name in OBJECTS:
    if bpy.data.objects.get(name) is None:
        print("HGHT|%s|MISSING" % name)
        continue
    pts = world_points(name)
    zs = sorted(p.z for p in pts)
    n = len(zs)
    # the hem is the LOWEST band, but a sleeve can hang below it, so report the 2nd percentile too
    print("HGHT|%s|verts=%d|zmin=%.4f|z02=%.4f|z50=%.4f|zmax=%.4f"
          % (name, n, zs[0], zs[max(0, int(n * 0.02))], zs[n // 2], zs[-1]))

body = bpy.data.objects[BODY]
pts = world_points(BODY)
print("HGHT|body|%s|zmin=%.4f|zmax=%.4f" % (BODY, min(p.z for p in pts), max(p.z for p in pts)))

# THE VISIBLE GAP IS A FRONT-MIDLINE QUESTION, not a bbox one. A shirt's lowest vertex can be at the back while
# its front hem sits centimetres higher, and the trousers' waistband does the same - so the band of bare midriff
# a render shows is `front_low(shirt) - front_high(trousers)`. Measured here in a 12 cm column either side of
# the body's centre, which is where the eye reads the waistline.
GAP = opt("--gap", "")
if GAP:
    upper, lower = [n.strip() for n in GAP.split(",")]
    cx = sum(p.x for p in pts) / len(pts)
    ymin = min(p.y for p in pts)
    ymax = max(p.y for p in pts)

    def front_column(name, front):
        q = world_points(name)
        # the body faces -Y on this rig, so the chest/abdomen is toward ymin
        band = [p for p in q if abs(p.x - cx) <= 0.12
                and (p.y <= ymin + 0.35 * (ymax - ymin) if front else p.y >= ymax - 0.35 * (ymax - ymin))]
        return band

    up = front_column(upper, True)
    lo = front_column(lower, True)
    if up and lo:
        print("HGHT|gap|front|shirt_hem=%.4f|trouser_waist=%.4f|gap=%.4f m"
              % (min(p.z for p in up), max(p.z for p in lo), min(p.z for p in up) - max(p.z for p in lo)))
    back_up = front_column(upper, False)
    back_lo = front_column(lower, False)
    if back_up and back_lo:
        print("HGHT|gap|back|shirt_hem=%.4f|trouser_waist=%.4f|gap=%.4f m"
              % (min(p.z for p in back_up), max(p.z for p in back_lo),
                 min(p.z for p in back_up) - max(p.z for p in back_lo)))
for bone_name in ("Hips", "Spine", "Spine1", "Spine2", "Neck", "Head"):
    bone = body.find_armature()
    b = bone.data.bones.get(bone_name) if bone else None
    if b is not None:
        head = bone.matrix_world @ b.head_local
        tail = bone.matrix_world @ b.tail_local
        print("HGHT|bone|%s|head_z=%.4f|tail_z=%.4f" % (bone_name, head.z, tail.z))
print("HGHT_END")
