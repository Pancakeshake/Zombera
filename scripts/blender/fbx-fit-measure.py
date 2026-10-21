"""Determine the true transform between the source FBX's skeleton and the retopo mesh.

WHY. arp_rig_from_skeleton.py fitted the skeleton into the retopo space with a height-only bounds fit and
produced scale 1.117864 - but stage 3 (`rig_transfer_weights.py`) fitted the same two assets at 0.894563,
and 1.1179 ~= 1/0.8946. The bone Z coordinates map correctly (hand 1.2901 -> 0.4884, foot 0.1202 ->
-0.8195, knee 0.4810 -> -0.4161: all consistent with z' = 1.1179*z - 0.954), so the SCALE is right and it
is the ANCHORING that is wrong: the fitted markers sit ~0.15 m high.

That matters because ARP seeds `root` and `thigh` from those anchors, and a 0.15 m error at the pelvis
rebuilds the hip/thigh chain in the wrong place - the same failure mode as the elbow, one joint over.

This script reports, from a clean import:
  * the armature's world bounds and its object scale
  * the mesh's world bounds and its object scale
  * the world position of every bone head, so the two are compared in one space
  * the implied scale from BONE-to-BONE distances (the width of the character between feet), which is
    independent of any bounding box and therefore immune to the outlier problem that broke the fit
  * the anchor offset that maps a source joint onto its known-good retopo counterpart

Usage: blender --background --factory-startup --python fbx-fit-measure.py -- <fbx> [retopo.blend]
"""
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
FBX = args[0]
RETOPO = args[1] if len(args) > 1 else None

bpy.ops.import_scene.fbx(filepath=FBX, use_anim=False)

arm = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
mesh = next((o for o in bpy.data.objects if o.type == "MESH"), None)
print("FM imported: armature=%r mesh=%r" % (arm.name if arm else None, mesh.name if mesh else None))


def bounds(points):
    lo = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
    hi = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
    return lo, hi


if arm:
    print("FM armature scale=%s" % (tuple(round(v, 5) for v in arm.scale),))
    heads = [arm.matrix_world @ b.head_local for b in arm.data.bones]
    tails = [arm.matrix_world @ b.tail_local for b in arm.data.bones]
    lo, hi = bounds(heads + tails)
    print("FM skeleton bounds  z %.4f .. %.4f  (span %.4f)   x %.4f .. %.4f  (span %.4f)"
          % (lo.z, hi.z, hi.z - lo.z, lo.x, hi.x, hi.x - lo.x))
    # bone-reported lengths vs world distance between the same two points - exposes an unscaled
    # armature whose bone data is still in the pre-scale units.
    b0 = arm.data.bones.get("LeftUpLeg")
    if b0:
        world_len = ((arm.matrix_world @ b0.tail_local) - (arm.matrix_world @ b0.head_local)).length
        print("FM LeftUpLeg: bone.length=%.4f  world length=%.4f  ratio=%.4f"
              % (b0.length, world_len, world_len / b0.length if b0.length else 0))

if mesh:
    pts = [mesh.matrix_world @ v.co for v in mesh.data.vertices]
    lo, hi = bounds(pts)
    print("FM mesh %r scale=%s verts=%d" % (mesh.name, tuple(round(v, 4) for v in mesh.scale),
                                            len(pts)))
    print("FM mesh bounds      z %.4f .. %.4f  (span %.4f)   x %.4f .. %.4f  (span %.4f)"
          % (lo.z, hi.z, hi.z - lo.z, lo.x, hi.x, hi.x - lo.x))

# --- scale from an INTER-BONE distance, independent of any bounding box
if arm:
    def head(n):
        b = arm.data.bones.get(n)
        return (arm.matrix_world @ b.head_local) if b else None

    fl, fr = head("LeftFoot"), head("RightFoot")
    if fl and fr:
        print("FM foot-to-foot width (source) = %.4f" % (fl - fr).length)
        # ARP's own correct detection placed foot.l head at x 0.2049 and foot.r at -0.2049
        print("FM foot-to-foot width (retopo, from ARP's correct seed) = %.4f" % (0.2049 * 2))
        print("FM implied scale from foot width = %.4f" % ((0.2049 * 2) / (fl - fr).length))

    for name, retopo_z in (("LeftFoot", -0.8778), ("LeftLeg", -0.4996), ("LeftHand", 0.5096)):
        b = arm.data.bones.get(name)
        if b:
            p = arm.matrix_world @ b.head_local
            print("FM %-12s source head z=%.4f -> retopo z=%.4f  (implied scale at offset -0.954: %.4f)"
                  % (name, p.z, retopo_z, (retopo_z + 0.954) / p.z if p.z else 0))

if RETOPO:
    bpy.ops.wm.open_mainfile(filepath=RETOPO)
    body = next((o for o in bpy.data.objects if o.type == "MESH" and o.data.uv_layers), None)
    if body:
        pts = [body.matrix_world @ v.co for v in body.data.vertices]
        lo, hi = bounds(pts)
        print("FM retopo %r verts=%d  z %.4f .. %.4f (span %.4f)  scale=%s"
              % (body.name, len(pts), lo.z, hi.z, hi.z - lo.z,
                 tuple(round(v, 4) for v in body.scale)))

print("DONE_FM")
