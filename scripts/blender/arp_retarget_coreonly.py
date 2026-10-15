"""Retarget with ONLY the core deform bones mapped - no fingers, no twist/corrective helpers.

Isolates whether the gross mesh deformation comes from the extra mappings. The previous run matched 65
source bones, including 27 finger bones; ARP's finger controllers expect its own base/tip convention, so
feeding them Mixamo-style finger keys is a plausible source of the wild rotations that turned the mesh
into a ball. The hand stays rigid, which is the right trade for a zombie anyway.

Usage: blender -b --factory-startup --python arp_retarget_coreonly.py -- <rigged.blend> <out.blend> ^
           <anim.fbx> <clip>
"""
import importlib.util
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 4:
    raise SystemExit("usage: ... -- <rigged.blend> <out.blend> <anim.fbx> <clip>")
SRC, OUT, ANIM, CLIP = args[0], args[1], args[2], args[3]

# Reuse the proven retarget implementation rather than duplicating it.
here = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location("nat", os.path.join(here, "arp_retarget_native.py"))

bpy.ops.wm.open_mainfile(filepath=SRC)
import addon_utils
addon_utils.enable("bl_ext.user_default.auto_rig_pro", default_set=True, persistent=True)

CORE_MAP = {
    "pelvis": "c_root_master.x",
    "spine_02": "c_spine_01.x",
    "spine_03": "c_spine_02.x",
    "spine_04": "c_spine_03.x",
    "neck_01": "c_neck.x",
    "head": "c_head.x",
    "clavicle_l": "c_shoulder.l",
    "clavicle_r": "c_shoulder.r",
    "upperarm_l": "c_arm_fk.l",
    "upperarm_r": "c_arm_fk.r",
    "lowerarm_l": "c_forearm_fk.l",
    "lowerarm_r": "c_forearm_fk.r",
    "hand_l": "c_hand_fk.l",
    "hand_r": "c_hand_fk.r",
    "thigh_l": "c_thigh_fk.l",
    "thigh_r": "c_thigh_fk.r",
    "calf_l": "c_leg_fk.l",
    "calf_r": "c_leg_fk.r",
    "foot_l": "c_foot_fk.l",
    "foot_r": "c_foot_fk.r",
    "ball_l": "c_toes_fk.l",
    "ball_r": "c_toes_fk.r",
}


def log(m):
    print("[core-only] %s" % m, flush=True)


tgt = next(o for o in bpy.data.objects if o.type == "ARMATURE")
before = set(bpy.data.objects)
bpy.ops.import_scene.fbx(filepath=ANIM, use_anim=True)
src = next(o for o in bpy.data.objects if o not in before and o.type == "ARMATURE")
want = [a for a in bpy.data.actions if CLIP in a.name]
if not want:
    raise SystemExit("clip %r not found" % CLIP)
action = want[0]
if src.animation_data is None:
    src.animation_data_create()
src.animation_data.action = action
log("source %r bones=%d  target %r bones=%d  clip=%r"
    % (src.name, len(src.data.bones), tgt.name, len(tgt.data.bones), action.name))

scn = bpy.context.scene
scn.source_rig = src.name
scn.target_rig = tgt.name
scn.source_action = action.name
for o in bpy.context.view_layer.objects:
    o.select_set(False)
src.select_set(True)
bpy.context.view_layer.objects.active = src

bpy.ops.arp.build_bones_list()
mapping = scn.bones_map_v2
log("ARP produced %d map entries" % len(mapping))

# Map ONLY the core bones; everything else is explicitly cleared. This is the whole point: fingers and
# twist/corrective helpers stay out of the retarget.
source_present = {i.source_bone for i in mapping}
cleared = 0
applied = 0
for item in mapping:
    if item.source_bone in CORE_MAP:
        item.name = CORE_MAP[item.source_bone]
        applied += 1
    elif item.name and item.name != "None":
        item.name = "None"
        cleared += 1
missing = [k for k in CORE_MAP if k not in source_present]
log("applied %d core mappings, cleared %d others, missing sources=%s"
    % (applied, cleared, missing))

fr = action.frame_range
start, end = int(fr[0]), int(fr[1])
scn.arp_retarget_in_place = True
log("retargeting %d..%d with %d mapped bones" % (start, end, applied))
result = bpy.ops.arp.retarget(frame_start=start, frame_end=end)
log("arp.retarget -> %s" % (result,))

act = tgt.animation_data.action if tgt.animation_data else None
log("target action %r" % (act.name if act else None))
bpy.ops.wm.save_as_mainfile(filepath=OUT)
log("SAVED %s" % OUT)
log("DONE_COREONLY")
