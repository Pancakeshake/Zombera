"""Print a filtered bone list from the rig in the currently opened .blend.

Read-only. Run with an explicit --background <file>:

    blender.exe --background <file.blend> --python list_rig_bones.py -- [--rig Hips] [--match Spine]

Exists because a claim about a skeleton has to be checked against the skeleton. The UMA armature OBJECT is
named `Hips` while carrying no bone of that name at all - its roots are `LeftUpLeg`/`LowerBack`/
`RightUpLeg` - so "does the rig have a Hips bone" is a question that looks reasonable and is malformed.
"""

import bpy
import sys

argv = sys.argv
rest = argv[argv.index("--") + 1:] if "--" in argv else []
opts = {}
i = 0
while i < len(rest):
    key = rest[i].lstrip("-")
    val = rest[i + 1] if i + 1 < len(rest) and not rest[i + 1].startswith("--") else True
    opts[key] = val
    i += 2 if val is not True else 1

rig_name = opts.get("rig", None)
match = opts.get("match", None)

rigs = [o for o in bpy.data.objects if o.type == "ARMATURE"]
if rig_name:
    rigs = [o for o in rigs if o.name == rig_name]

for rig in rigs:
    names = [b.name for b in rig.data.bones]
    print("=" * 70)
    print("RIG '%s'  %d bones  %s" % (rig.name, len(names), bpy.data.filepath))
    print("=" * 70)
    print("roots      : %s" % ", ".join(n for n in names if rig.data.bones[n].parent is None))
    print("first 20   : %s" % ", ".join(names[:20]))
    print("last 12    : %s" % ", ".join(names[-12:]))
    if "Hips" in names:
        print("has bone 'Hips': YES")
    else:
        print("has bone 'Hips': NO  (the ARMATURE OBJECT is called '%s')" % rig.name)

    # Finger bones prove the hand is fully rigged, which is what a grip needs.
    fingers = [n for n in names if "Index" in n or "Thumb" in n or "Pinky" in n or "Middle" in n]
    print("finger bones: %d" % len(fingers))
    if fingers:
        print("  sample: %s" % ", ".join(fingers[:10]))

    if match:
        hits = [n for n in names if match.lower() in n.lower()]
        print("bones matching '%s' (%d): %s" % (match, len(hits), ", ".join(hits)))
    print()
