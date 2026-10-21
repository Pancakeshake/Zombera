"""Dump the bone landmarks that garment placement is anchored to, for every UMA rig.

Read-only. World-space head/tail of the structural bones, so a placement spec can be expressed as
"between Neck and Spine1" rather than as a hard-coded metre value that only works on one body.

Run:
  blender --background <master.blend> --python AgentScripts/probe_rig_landmarks.py
"""

import bpy
from mathutils import Vector

WANT = [
    "Head", "Neck", "Spine1", "Spine", "LowerBack",
    "LeftShoulder", "RightShoulder", "LeftArm", "RightArm",
    "LeftForeArm", "RightForeArm", "LeftHand", "RightHand",
    "LeftUpLeg", "RightUpLeg", "LeftLeg", "RightLeg",
    "LeftFoot", "RightFoot", "LeftToeBase", "RightToeBase",
    "Hips", "Root", "Global", "Position",
]

for rig_name in ("Hips", "Hips_Female"):
    rig = bpy.data.objects.get(rig_name)
    print()
    print("=" * 96)
    if rig is None:
        print("RIG %s MISSING" % rig_name)
        continue
    print("RIG %s   bones=%d   matrix_world scale=%s loc=%s"
          % (rig_name, len(rig.data.bones),
             tuple(round(v, 4) for v in rig.matrix_world.to_scale()),
             tuple(round(v, 4) for v in rig.matrix_world.to_translation())))
    print("=" * 96)
    mw = rig.matrix_world
    existing = {b.name for b in rig.data.bones}
    for name in WANT:
        bone = rig.data.bones.get(name)
        if bone is None:
            print("  %-16s (no such bone)" % name)
            continue
        head = mw @ bone.head_local
        tail = mw @ bone.tail_local
        print("  %-16s head=(%+.4f, %+.4f, %+.4f)  tail=(%+.4f, %+.4f, %+.4f)  len=%.4f"
              % (name, head.x, head.y, head.z, tail.x, tail.y, tail.z, (tail - head).length))

    # every bone whose name mentions a structural keyword, for discovery
    print()
    print("  --- spine/leg/arm chain, in file order ---")
    for bone in rig.data.bones:
        key = bone.name.lower()
        if any(k in key for k in ("spine", "neck", "head", "upleg", "leg", "foot", "toe",
                                  "shoulder", "arm", "hand", "pelvis", "lowerback")):
            if any(ch.isdigit() for ch in bone.name) and "spine" not in key and "finger" not in key:
                pass
            head = mw @ bone.head_local
            print("    %-20s head=(%+.4f, %+.4f, %+.4f) parent=%s"
                  % (bone.name, head.x, head.y, head.z,
                     bone.parent.name if bone.parent else "-"))

print()
print("PROBE_DONE")
