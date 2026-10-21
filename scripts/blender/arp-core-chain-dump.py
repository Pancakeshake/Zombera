"""Dump the ARP rig's core deform chain geometry, so bone mapping can be done by position.

WHY. The plan is to transfer the authored FBX weights onto the ARP skeleton and drop the helper bones.
That requires knowing, for each ARP deform bone, exactly where its head and tail sit in the mesh's
space - because the mapping from the source FBX's 24 named bones (`Hips`, `LeftArm`, `LeftForeArm`,
`LeftHand`, ...) onto ARP's names is a SPATIAL correspondence, not a name correspondence.

The decisive question this answers: ARP's deform set has NO `arm.l` / `forearm.l` / `thigh.l` / `leg.l`.
The arm chain is shoulder.l -> arm_stretch.l -> forearm_stretch.l -> hand.l. So the upper-arm and
forearm deformation must land on the *stretch* bones' vertex groups. This prints every core bone's
rest span so those targets can be identified unambiguously rather than assumed from names.

Usage: blender --background --factory-startup --python arp-core-chain-dump.py -- <blend> <rig> [out.json]
"""
import json
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
SRC, RIG_NAME = args[0], args[1]
OUT = args[2] if len(args) > 2 else None

bpy.ops.wm.open_mainfile(filepath=SRC)
rig = bpy.data.objects[RIG_NAME]
mw = rig.matrix_world


def row(b):
    h = mw @ b.head_local
    t = mw @ b.tail_local
    return {"name": b.name, "deform": b.use_deform, "parent": b.parent.name if b.parent else None,
            "head": [round(v, 4) for v in h], "tail": [round(v, 4) for v in t],
            "len": round((t - h).length, 4)}


bones = [row(b) for b in rig.data.bones]
deform = [b for b in bones if b["deform"]]

print("CC total %d bones, %d deform" % (len(bones), len(deform)))
print("CC --- deform bone hierarchy (parent <- child) ---")
for b in sorted(deform, key=lambda x: x["name"]):
    print("CC   %-22s parent=%-20s len=%.4f  head=%s tail=%s"
          % (b["name"], b["parent"], b["len"], b["head"], b["tail"]))

# A bone whose LENGTH is much greater than the distance from its head to its parent's tail is a
# "stretch" span rather than an anatomical segment - worth flagging, since it indicates the bone spans
# more than one joint.
print("CC --- suspicious spans (bone length vs parent tail distance) ---")
by_name = {b["name"]: b for b in bones}
for b in deform:
    p = by_name.get(b["parent"])
    if not p:
        continue
    d = sum((b["head"][i] - p["tail"][i]) ** 2 for i in range(3)) ** 0.5
    if d > 0.02:
        print("CC   %-22s head is %.4f from parent %s tail  (len=%.4f)"
              % (b["name"], d, b["parent"], b["len"]))

if OUT:
    with open(OUT, "w", encoding="utf-8") as fh:
        json.dump({"rig": RIG_NAME, "bones": bones}, fh, indent=2)
    print("CC report: %s" % OUT)
print("DONE_CC")
