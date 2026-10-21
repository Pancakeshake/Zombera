"""Check whether the foot and hand deform bones sit where the mesh expects them.

The animation diagnosis found finger controllers driving FOOT vertices (stretch up to 122x). Before
blaming the weights, this establishes where ARP actually put the arm and leg chains relative to the
mesh, because a bind that swapped or mis-placed two limb chains cannot be repaired by re-weighting.

Reports, for each side: the world Z of the shoulder/arm/hand/finger chain and the thigh/leg/foot/toe
chain, next to the mesh's own vertical extent, so the two can be compared directly.

Usage: blender -b --factory-startup --python arp_limb_layout.py -- <blend> <mesh> <rig>
"""
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
SRC, MESH_NAME, RIG_NAME = args[0], args[1], args[2]

bpy.ops.wm.open_mainfile(filepath=SRC)
mesh = bpy.data.objects.get(MESH_NAME)
rig = bpy.data.objects.get(RIG_NAME)

pts = [mesh.matrix_world @ v.co for v in mesh.data.vertices]
lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
print("MESH %r  Z range %.3f .. %.3f   X range %.3f .. %.3f"
      % (mesh.name, lo.z, hi.z, lo.x, hi.x))

mw = rig.matrix_world
WATCH = [
    "root.x", "spine_01.x", "spine_02.x", "spine_03.x", "neck.x", "head.x",
    "shoulder.l", "arm.l", "forearm.l", "hand.l",
    "c_index1.l", "c_index3.l", "c_thumb3.l",
    "thigh.l", "leg.l", "foot.l", "toes_01.l",
    "shoulder.r", "arm.r", "forearm.r", "hand.r",
    "thigh.r", "leg.r", "foot.r", "toes_01.r",
]
print("DEFORM BONE POSITIONS (world):")
for name in WATCH:
    b = rig.data.bones.get(name)
    if b is None:
        print("   %-16s MISSING" % name)
        continue
    head = mw @ b.head_local
    tail = mw @ b.tail_local
    print("   %-16s head=(%6.3f,%6.3f,%6.3f)  tail=(%6.3f,%6.3f,%6.3f)  len=%.3f"
          % (name, head.x, head.y, head.z, tail.x, tail.y, tail.z, (tail - head).length))

# Does the hand chain live at arm height, and the foot chain at foot height? Compare with the mesh.
hand_z = []
for n in ("hand.l", "c_index3.l", "c_thumb3.l"):
    b = rig.data.bones.get(n)
    if b:
        hand_z.append((mw @ b.head_local).z)
foot_z = []
for n in ("foot.l", "toes_01.l"):
    b = rig.data.bones.get(n)
    if b:
        foot_z.append((mw @ b.head_local).z)
print("VERDICT hand-chain Z mean=%.3f   foot-chain Z mean=%.3f   mesh spans %.3f..%.3f"
      % (sum(hand_z) / max(1, len(hand_z)), sum(foot_z) / max(1, len(foot_z)), lo.z, hi.z))
if hand_z and foot_z and abs(sum(hand_z) / len(hand_z) - sum(foot_z) / len(foot_z)) < 0.25:
    print("VERDICT ** hand and foot chains are at the SAME height - detection placed them together")
else:
    print("VERDICT hand and foot chains are at different heights (layout is plausible)")

print("DONE_LIMBLAYOUT")
