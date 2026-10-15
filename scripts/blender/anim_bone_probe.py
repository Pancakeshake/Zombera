"""List bone names and rest positions of every armature in a file, for building a retarget map.

For retargeting, what matters is not just the names but the REST ORIENTATION of each bone: a Copy
Rotation constraint transfers local rotation, so a source bone whose local axes point differently from
the target's will produce a twisted limb. Printing head/tail world positions and the bone matrix makes
that visible before anything is wired up.

Usage: blender -b --factory-startup --python anim_bone_probe.py -- <file.blend|file.fbx> [filter]
"""
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <file> [filter]")
SRC = args[0]
FILTER = args[1].lower() if len(args) > 1 else None

ext = SRC.lower().rsplit(".", 1)[-1]
if ext == "blend":
    bpy.ops.wm.open_mainfile(filepath=SRC)
else:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    if ext == "fbx":
        bpy.ops.import_scene.fbx(filepath=SRC)
    else:
        raise SystemExit("unsupported: %s" % ext)

print("FILE %s" % SRC)
print("ARMATURES %d  ACTIONS %d" % (len([o for o in bpy.data.objects if o.type == "ARMATURE"]),
                                    len(bpy.data.actions)))

for arm in [o for o in bpy.data.objects if o.type == "ARMATURE"]:
    print("=" * 72)
    print("ARMATURE %r bones=%d scale=%s"
          % (arm.name, len(arm.data.bones), tuple(round(v, 5) for v in arm.scale)))
    mw = arm.matrix_world
    for b in arm.data.bones:
        if FILTER and FILTER not in b.name.lower():
            continue
        head = mw @ b.head_local
        tail = mw @ b.tail_local
        # Y axis of the bone matrix is the bone direction; roll decides X/Z.
        ydir = (mw.to_3x3() @ (b.tail_local - b.head_local)).normalized() if (b.tail_local - b.head_local).length else Vector((0, 0, 0))
        print("  %-24r head=(%7.3f,%7.3f,%7.3f) tail=(%7.3f,%7.3f,%7.3f) len=%.4f dir=(%5.2f,%5.2f,%5.2f) roll=%.1f"
              % (b.name, head.x, head.y, head.z, tail.x, tail.y, tail.z,
                 (tail - head).length, ydir.x, ydir.y, ydir.z, b.matrix_local.to_euler().y * 57.2958))

# Which actions exist and which bones they touch - the source of truth for "is this clip usable".
# NOTE: Blender 5.x moved F-curves behind layers/slots; Action.fcurves no longer exists (measured:
# "AttributeError: 'Action' object has no attribute 'fcurves'"). The structured walk below handles
# both shapes so this keeps working on 4.x and 5.x.
def action_curves(act):
    curves = []
    direct = getattr(act, "fcurves", None)
    if direct is not None:
        return list(direct)
    for layer in getattr(act, "layers", []):
        for strip in getattr(layer, "strips", []):
            for bag in getattr(strip, "channelbags", []):
                curves.extend(bag.fcurves)
    return curves


print("ACTION_API slots=%s layers=%s"
      % (hasattr(bpy.types.Action, "slots"), hasattr(bpy.types.Action, "layers")))
for act in list(bpy.data.actions):
    curves = action_curves(act)
    paths = set()
    for fc in curves:
        if '"' in fc.data_path:
            paths.add(fc.data_path.split('"')[1])
    print("ACTION %-46r curves=%-5d bones=%d" % (act.name, len(curves), len(paths)))

print("DONE_BONEPROBE")
