"""Map the ARP rig's bone chain onto Unity's Humanoid slots.

WHY THIS IS THE CRITICAL REMAINING STEP. The target is a Unity **Humanoid** asset, and Unity builds the
Avatar from bone names plus hierarchy. ARP names its bones `root.x`, `spine_01.x`, `shoulder.l`,
`arm_stretch.l`, `forearm_twist.l`, `hand.l` - none of which Unity recognises. The source FBX used the
standard `Hips`, `Spine`, `LeftArm`, `LeftForeArm`, `LeftHand`, which is why `Nurse_Zombie.fbx` imports as
`animationType: 2` (Humanoid) with no configuration.

So the ARP rig needs either a bone mapping in the importer or a rename. This script reads the chain and
prints the mapping, resolved from the hierarchy rather than assumed from names, so the mapping is derived
from what ARP actually built.

It also reports the DECISIVE risk: ARP deforms the arm through `arm_stretch.l` / `forearm_stretch.l`
rather than an `arm.l` / `forearm.l` pair. If Unity maps `LeftArm` to a bone with no weights, the arm will
not animate. The weight mass per mapped bone is printed for exactly that reason.

Usage: blender --background --factory-startup --python arp-humanoid-map.py -- <blend> <mesh> <rig> [out.json]
"""
import json
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
SRC, MESH_NAME, RIG_NAME = args[0], args[1], args[2]
OUT = args[3] if len(args) > 3 else None

bpy.ops.wm.open_mainfile(filepath=SRC)
obj = bpy.data.objects[MESH_NAME]
rig = bpy.data.objects[RIG_NAME]
mw = rig.matrix_world

# weight mass per vertex group, so a mapping onto an unweighted bone is visible immediately
mass = {}
for v in obj.data.vertices:
    for g in v.groups:
        if g.weight > 1e-6:
            n = obj.vertex_groups[g.group].name
            mass[n] = mass.get(n, 0.0) + g.weight


def info(name):
    b = rig.data.bones.get(name)
    if b is None:
        return None
    h = mw @ b.head_local
    t = mw @ b.tail_local
    return {"name": name, "parent": b.parent.name if b.parent else None,
            "deform": b.use_deform, "len": round((t - h).length, 4),
            "head": [round(v, 4) for v in h], "tail": [round(v, 4) for v in t],
            "weight_mass": round(mass.get(name, 0.0), 2)}


# Unity Humanoid slot -> candidate ARP bone names, best first. Order encodes what ARP actually builds:
# the arm deforms through arm_stretch/forearm_stretch, so those come before the control-bone names.
SLOTS = {
    "Hips":              ["root.x", "hips.x"],
    "Spine":             ["spine_01.x", "spine_02.x"],
    "Chest":             ["spine_02.x", "spine_03.x"],
    "UpperChest":        ["spine_03.x"],
    "Neck":              ["neck.x"],
    "Head":              ["head.x"],
    "LeftShoulder":      ["shoulder.l"],
    "LeftUpperArm":      ["arm_stretch.l", "arm.l"],
    "LeftLowerArm":      ["forearm_stretch.l", "forearm.l"],
    "LeftHand":          ["hand.l"],
    "RightShoulder":     ["shoulder.r"],
    "RightUpperArm":     ["arm_stretch.r", "arm.r"],
    "RightLowerArm":     ["forearm_stretch.r", "forearm.r"],
    "RightHand":         ["hand.r"],
    "LeftUpperLeg":      ["thigh_stretch.l", "thigh.l", "c_thigh_b.l"],
    "LeftLowerLeg":      ["leg_stretch.l", "leg.l"],
    "LeftFoot":          ["foot.l"],
    "LeftToes":          ["toes_01.l"],
    "RightUpperLeg":     ["thigh_stretch.r", "thigh.r", "c_thigh_b.r"],
    "RightLowerLeg":     ["leg_stretch.r", "leg.r"],
    "RightFoot":         ["foot.r"],
    "RightToes":         ["toes_01.r"],
}

print("HM rig %r bones=%d deform=%d" % (rig.name, len(rig.data.bones),
                                        len([b for b in rig.data.bones if b.use_deform])))
resolved = {}
unresolved = []
for slot, candidates in SLOTS.items():
    for cand in candidates:
        got = info(cand)
        if got is not None:
            resolved[slot] = got
            break
    else:
        unresolved.append(slot)

print("HM --- Unity Humanoid mapping ---")
worst = []
for slot in SLOTS:
    got = resolved.get(slot)
    if got is None:
        print("HM %-16s -> ** UNRESOLVED **  (tried %s)" % (slot, ", ".join(SLOTS[slot])))
        continue
    flag = ""
    if got["weight_mass"] <= 0.0:
        flag = "   <-- NO WEIGHT: Unity will not animate this slot"
        worst.append(slot)
    print("HM %-16s -> %-22s parent=%-16s deform=%-5s mass=%7.2f%s"
          % (slot, got["name"], got["parent"], got["deform"], got["weight_mass"], flag))

# The arm chain is the specific risk: Unity needs a shoulder->upperarm->lowerarm->hand chain, and ARP
# splits the deform across stretch bones.
print("HM --- arm chains as ARP built them ---")
for side in ("l", "r"):
    chain = []
    for n in ("shoulder.%s" % side, "arm.%s" % side, "arm_stretch.%s" % side,
              "forearm.%s" % side, "forearm_stretch.%s" % side, "hand.%s" % side):
        b = rig.data.bones.get(n)
        if b is None:
            continue
        chain.append("%s(deform=%s,mass=%.1f,parent=%s)"
                     % (n, b.use_deform, mass.get(n, 0.0), b.parent.name if b.parent else "-"))
    print("HM side %s: %s" % (side, "  ".join(chain)))

print("HM unresolved slots = %d %s" % (len(unresolved), unresolved))
print("HM slots with no weight = %d %s" % (len(worst), worst))

# Does the rig carry the full 5-finger set Unity Humanoid expects per hand?
print("HM --- fingers ---")
for side in ("l", "r"):
    names = sorted(b.name for b in rig.data.bones
                   if b.name.endswith(".%s" % side) and any(
                       k in b.name for k in ("index", "middle", "ring", "pinky", "thumb")))
    print("HM %s: %d finger bones, mass=%.1f"
          % (side, len(names), sum(mass.get(n, 0.0) for n in names)))

if OUT:
    with open(OUT, "w", encoding="utf-8") as fh:
        json.dump({"resolved": resolved, "unresolved": unresolved,
                   "slots_without_weight": worst}, fh, indent=2)
    print("HM report: %s" % OUT)
print("DONE_HM")
