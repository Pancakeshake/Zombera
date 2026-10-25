"""Lateral profile of the head through the ears, to find where the ear tops are.

For 4 mm height slices from 40 mm below to 100 mm above the eye line, in a front-back column around the ear (the
head centre +-60 mm along the body's forward), prints the widest point on each side. The ear is a bump in that width;
its top is where the width falls back to the skull's.

blender -b fitted.blend --python probe_ear_profile.py -- --body UMA_Human_Male --rig Hips
Reads only; never saves.
"""
import sys
import argparse
import bpy
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
p = argparse.ArgumentParser()
p.add_argument("--body", required=True)
p.add_argument("--rig", required=True)
opts = p.parse_args(argv)

rig = bpy.data.objects[opts.rig]


def bone(*names):
    for n in names:
        b = rig.pose.bones.get(n)
        if b is not None:
            return rig.matrix_world @ b.head
    raise SystemExit("no bone %s" % (names,))


eye_l, eye_r = bone("LeftEye"), bone("RightEye")
head = bone("Head")
eye_z = (eye_l.z + eye_r.z) / 2.0
right = (eye_l - eye_r)
right.z = 0.0
right.normalize()
forward = Vector((right.y, -right.x, 0.0))     # right x up
body = bpy.data.objects[opts.body]
dg = bpy.context.evaluated_depsgraph_get()
ev = body.evaluated_get(dg)
me = ev.to_mesh()
pts = [body.matrix_world @ v.co for v in me.vertices]
ev.to_mesh_clear()
skull = [q for q in pts if q.z >= head.z]
cx = (min(q.x for q in skull) + max(q.x for q in skull)) / 2.0
cy = (min(q.y for q in skull) + max(q.y for q in skull)) / 2.0
centre = Vector((cx, cy, 0.0))
print("eye_z %.4f head bone z %.4f forward (%+.3f, %+.3f)" % (eye_z, head.z, forward.x, forward.y))
z = eye_z - 0.040
while z <= eye_z + 0.100:
    band = [q for q in pts if z <= q.z < z + 0.004]
    rows = []
    for side in (1, -1):
        best = None
        for q in band:
            rel = Vector((q.x, q.y, 0.0)) - centre
            along = rel.dot(forward)
            lateral = rel.dot(right) * side
            if abs(along) <= 0.06 and lateral > 0 and (best is None or lateral > best[0]):
                best = (lateral, along)
        rows.append(best)
    print("PROFILE dz %+4.0f mm  left %s  right %s" % (
        (z - eye_z) * 1000.0,
        "%5.1f mm (at %+4.0f fwd)" % (rows[0][0] * 1000, rows[0][1] * 1000) if rows[0] else "-",
        "%5.1f mm (at %+4.0f fwd)" % (rows[1][0] * 1000, rows[1][1] * 1000) if rows[1] else "-"))
    z += 0.004
print("DONE_PROBE")
