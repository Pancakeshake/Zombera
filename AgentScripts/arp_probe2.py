"""Probe 2: find ARP's rig-generation + binding entry points, and list candidate meshes.

Read-only.
"""
import sys

import bpy
import addon_utils

addon_utils.enable("bl_ext.user_default.auto_rig_pro", default_set=True, persistent=True)

# The full ARP operator namespace (first probe truncated the list).
names = sorted(n for n in dir(bpy.ops.arp) if not n.startswith("_"))
print("ARP_OP_COUNT", len(names))
print("ARP_OPS_ALL", names)

# Document the two most likely entry points.
for op in ("smart", "auto_rig", "add_armature", "rig", "bind_to_rig", "guess_markers", "auto_scale"):
    if hasattr(bpy.ops.arp, op):
        rna = getattr(bpy.ops.arp, op).get_rna_type()
        props = [p.identifier for p in rna.properties if p.identifier != "rna_type"]
        print(f"ARP_OP_DOC {op}: {rna.description!r} props={props}")
    else:
        print(f"ARP_OP_MISSING {op}")

# Scene settings that steer automatic rigging.
scene = bpy.context.scene
for prop in ("arp_engine_type", "arp_bind_engine", "arp_rig_type", "arp_smart_type",
             "arp_fingers_enable", "arp_global_scale", "arp_smart_AI_is_installed"):
    if hasattr(scene, prop):
        val = getattr(scene, prop)
        print(f"SCENE_SETTING {prop} = {val!r}")

obj = bpy.data.objects.get("Cube")
if obj:
    for prop in ("arp_rig_type", "arp_secondary_type", "arp_init_scale"):
        if hasattr(obj, prop):
            print(f"OBJ_SETTING {prop} = {getattr(obj, prop)!r}")

print("DONE")
