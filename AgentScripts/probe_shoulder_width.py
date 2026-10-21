"""Is the garment wide enough at the SHOULDER, not just at the chest?

The female shirt's remaining folds sit at the sleeve-to-torso junction (measured: t 0.11-0.15 along the arm,
z 48-78%, symmetric), which is a shoulder measurement. I had been calling it a bust problem without ever
measuring the shoulder band — the chest band was checked and matched, but that is a different span.

For each fitted garment this prints the width of the garment and of the body in the same z band, at the
shoulder (the band around the arm joints) and at the chest (lower), so an outboard sleeve junction shows up as
a garment wider than the shoulder it has to sit on.

Read-only.

Run:
  blender --background <blend> --python AgentScripts/probe_shoulder_width.py -- White_Shirt_M White_Shirt_F
"""

import sys

import bpy

argv = sys.argv
names = argv[argv.index("--") + 1:] if "--" in argv else ["White_Shirt_M", "White_Shirt_F"]


def evaluated(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return pts


for name in names:
    obj = bpy.data.objects.get(name)
    if obj is None:
        print("%s MISSING" % name)
        continue
    rig = next((m.object for m in obj.modifiers if m.type == "ARMATURE" and m.object), None)
    body = next(o for o in bpy.data.objects
                if o.type == "MESH" and o.parent is rig and o.name.startswith("UMA_Human"))
    mw = rig.matrix_world
    bones = rig.data.bones
    l_arm = mw @ bones["LeftArm"].head_local
    r_arm = mw @ bones["RightArm"].head_local
    shoulder_z = (l_arm.z + r_arm.z) / 2.0
    body_shoulder = abs(l_arm.x - r_arm.x)
    spine1 = mw @ bones["Spine1"].head_local

    g = evaluated(obj)
    b = evaluated(body)

    def band(pts, lo, hi):
        sel = [p for p in pts if lo <= p.z <= hi]
        return (min(p.x for p in sel), max(p.x for p in sel), len(sel)) if sel else (0.0, 0.0, 0)

    print("=" * 96)
    print("%s   shoulder joints %.4f m apart at z=%.4f" % (name, body_shoulder, shoulder_z))
    print("=" * 96)
    for label, lo, hi in (("shoulder band", shoulder_z - 0.05, shoulder_z + 0.05),
                          ("chest band", spine1.z - 0.06, spine1.z + 0.06)):
        glo, ghi, gn = band(g, lo, hi)
        blo, bhi, bn = band(b, lo, hi)
        gw, bw = ghi - glo, bhi - blo
        ratio = gw / bw if bw > 1e-6 else 0.0
        print("  %-14s z %.3f..%.3f  garment %.4f (%3d pts)   body %.4f (%3d pts)   ratio %.3f"
              % (label, lo, hi, gw, gn, bw, bn, ratio))
    print()
print("PROBE_DONE")
