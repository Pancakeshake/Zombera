"""Report the world-space ORIENTATION of an armature, so "it faces the wrong way" becomes a number.

WHY BONE POSITIONS AND NOT THE OBJECT ROTATION. A rig can be rotated correctly at the object level and
still be wrong, because the bone data is what skins the mesh - and vice versa, a deliberately rotated
object can hold perfectly good bones. So everything here is measured from `matrix_world @ bone.head_local`,
the same space the skin actually evaluates in.

The three questions that pin an orientation down, none of which a bounding box answers on its own:

  UP      which world axis the skeleton's own points spread furthest along. A standing humanoid spreads
          along Z in Blender; one lying down spreads along Y.
  GROUND  the world Z of the lowest bone. A character on the floor has this near 0.
  FACING  the ankle -> toe offset, which is forward of the foot and therefore a yaw indicator that does
          not depend on the arms being in a T-pose or an A-pose.

Report several rigs in one run so a suspect can be read against a known-good one in the SAME file, which
is more trustworthy than comparing against an assumed convention.

Usage:
    blender --background --factory-startup --python probe-rig-orientation.py -- <file.blend> RigA,RigB,...
"""
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 2:
    raise SystemExit("usage: ... -- <file.blend> Rig1[,Rig2...]")

PATH = args[0]
RIGS = [n.strip() for n in args[1].split(",") if n.strip()]

bpy.ops.wm.open_mainfile(filepath=PATH)
print("ORIENT file=%s" % PATH)

AXES = ("X", "Y", "Z")

for rig_name in RIGS:
    rig = bpy.data.objects.get(rig_name)
    print("ORIENT --- %r ---" % rig_name)
    if rig is None:
        print("ORIENT   MISSING")
        continue
    if rig.type != "ARMATURE":
        print("ORIENT   not an armature (type=%s)" % rig.type)
        continue

    loc, rot, scale = rig.matrix_world.decompose()
    print("ORIENT   object loc=(%.3f, %.3f, %.3f) scale=(%.4f, %.4f, %.4f) euler_deg=(%.2f, %.2f, %.2f)"
          % (loc.x, loc.y, loc.z, scale.x, scale.y, scale.z,
             rot.to_euler().x * 57.2957795, rot.to_euler().y * 57.2957795, rot.to_euler().z * 57.2957795))
    print("ORIENT   bones=%d  roots=%s" % (len(rig.data.bones),
                                           [b.name for b in rig.data.bones if b.parent is None][:6]))

    # World-space extent of the SKELETON, which is the honest up-axis test.
    pts = [rig.matrix_world @ b.head_local for b in rig.data.bones]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    span = hi - lo
    print("ORIENT   bone span=(%.3f, %.3f, %.3f)  longest axis=%s"
          % (span.x, span.y, span.z, max(AXES, key=lambda a: getattr(span, a.lower()))))
    print("ORIENT   bone z range %.3f .. %.3f   (ground contact at %.3f)" % (lo.z, hi.z, lo.z))

    # A skinned mesh's world AABB is what the user actually sees, so report it too when there is one.
    for child in bpy.data.objects:
        if child.type == "MESH" and child.parent is rig and child.modifiers:
            cs = [child.matrix_world @ v.co for v in child.data.vertices]
            if not cs:
                continue
            clo = Vector((min(c.x for c in cs), min(c.y for c in cs), min(c.z for c in cs)))
            chi = Vector((max(c.x for c in cs), max(c.y for c in cs), max(c.z for c in cs)))
            csp = chi - clo
            print("ORIENT   mesh %-22s size=(%.3f, %.3f, %.3f) longest=%s  z %.3f..%.3f"
                  % (child.name, csp.x, csp.y, csp.z,
                     max(AXES, key=lambda a: getattr(csp, a.lower())), clo.z, chi.z))

    def world_bone(name):
        b = rig.data.bones.get(name)
        return None if b is None else rig.matrix_world @ b.head_local

    head = None
    for cand in ("Head", "Neck", "Spine1", "Spine", "LowerBack", "Chest"):
        head = world_bone(cand)
        if head is not None:
            print("ORIENT   using %r as the head reference" % cand)
            break
    feet = {n: world_bone(n) for n in ("LeftFoot", "RightFoot")}
    feet = {n: v for n, v in feet.items() if v is not None}
    if head is not None and feet:
        lowest = min(v.z for v in feet.values())
        print("ORIENT   head=(%.3f, %.3f, %.3f)  stance (head.z - foot.z) = %.3f"
              % (head.x, head.y, head.z, head.z - lowest))
        print("ORIENT   head is %s the feet" % ("ABOVE" if head.z > lowest else "NOT ABOVE"))

    for side in ("Left", "Right"):
        ankle, toe = world_bone("%sFoot" % side), world_bone("%sToeBase" % side)
        if ankle is None or toe is None:
            continue
        d = toe - ankle
        flat = max(abs(d.x), abs(d.y))
        print("ORIENT   %-5s ankle->toe=(%+.3f, %+.3f, %+.3f)  horizontal=%s -> facing %s"
              % (side, d.x, d.y, d.z, "yes" if abs(d.z) < flat else "NO",
                 max(("+X", "-X"), key=lambda s: (d.x if s == "+X" else -d.x)) if abs(d.x) > abs(d.y)
                 else max(("+Y", "-Y"), key=lambda s: (d.y if s == "+Y" else -d.y))))

    lu, ru = world_bone("LeftUpLeg"), world_bone("RightUpLeg")
    if lu is not None and ru is not None:
        lat = lu - ru
        print("ORIENT   LeftUpLeg - RightUpLeg = (%+.3f, %+.3f, %+.3f) -> left-right axis is %s"
              % (lat.x, lat.y, lat.z, max(AXES, key=lambda a: abs(getattr(lat, a.lower())))))

    moved = 0
    worst, worst_name = 0.0, ""
    for b in rig.data.bones:
        pb = rig.pose.bones.get(b.name)
        if pb is None:
            continue
        d = (pb.head - b.head_local).length
        if d > 1e-4:
            moved += 1
        if d > worst:
            worst, worst_name = d, b.name
    print("ORIENT   POSED bones (pose head != rest head): %d / %d  worst=%.5f on %r"
          % (moved, len(rig.data.bones), worst, worst_name))

print("DONE_ORIENT")
