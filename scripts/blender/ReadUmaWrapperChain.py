"""Read the WRAPPER bone chain from a generated UMA avatar, so an export can match it exactly.

A garment exported from the 2014 source rig fails UMA's slot builder because the source rig has no
"Root" bone; a GENERATED avatar does. Matching it means reproducing the same wrapper set in the same
order, and this reads that order from a freshly generated avatar rather than inferring it.

Run headless:
    blender --background --factory-startup --python scripts/blender/ReadUmaWrapperChain.py
"""

import os

import bpy

GENERATED = r"A:\Zombera\artifacts\uma-export\HumanMale.fbx"
SOURCE = r"A:\Zombera\artifacts\uma-export\source\Male_Unified_binary.fbx"
OUT = r"A:\Zombera\artifacts\uma-export\wrapper-chain.txt"

IMPORT_OPTIONS = {"automatic_bone_orientation": True}

lines = []


def say(text):
    lines.append(text)
    print(text)


def describe(label, path):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    if not os.path.exists(path):
        say("%s: MISSING %s" % (label, path))
        return
    bpy.ops.import_scene.fbx(filepath=path, **IMPORT_OPTIONS)

    armatures = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    if not armatures:
        say("%s: no armature" % label)
        return

    arm = armatures[0]
    bones = {b.name: b for b in arm.data.bones}
    say("=== %s ===" % label)
    say("  armature=%s bones=%d" % (arm.name, len(bones)))

    # The wrapper chain is whatever sits ABOVE the pelvis. "Hips" when it exists as a bone, otherwise the
    # topmost bone, is the anchor to walk up from.
    anchor = bones.get("Hips")
    if anchor is None:
        tops = [b for b in arm.data.bones if b.parent is None]
        say("  no 'Hips' bone; top-level bones = %s" % ", ".join(b.name for b in tops))
        anchor = tops[0] if tops else None

    if anchor is not None:
        chain = []
        walker = anchor
        while walker is not None:
            chain.append(walker.name)
            walker = walker.parent
        say("  chain from '%s' UP to the root: %s" % (anchor.name, " <- ".join(chain)))

    # Report every bone that carries no weight-bearing descendants near the top, i.e. the thin wrapper run.
    say("  top-of-hierarchy bones (parent=root, depth<=5):")
    for bone in arm.data.bones:
        depth = 0
        walker = bone
        while walker.parent is not None:
            walker = walker.parent
            depth += 1
        if depth <= 4 and (bone.parent is None or bone.parent.parent is None
                           or bone.parent.parent.parent is None
                           or bone.parent.parent.parent.parent is None):
            kids = ", ".join(c.name for c in bone.children)
            say("    %-16s parent=%-16s children=[%s]"
                % (bone.name, bone.parent.name if bone.parent else "(none)", kids))
    say("")


describe("GENERATED avatar (what to match)", GENERATED)
describe("SOURCE rig (what we export from)", SOURCE)

with open(OUT, "w", encoding="utf-8") as fh:
    fh.write("\n".join(lines))
print("WROTE %s" % OUT)
