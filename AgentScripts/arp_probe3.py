"""Probe 3: ARP preferences - is the AI finger model present? Is the mesh-side Smart flow ready?

Read-only.
"""
import os

import bpy
import addon_utils

addon_utils.enable("bl_ext.user_default.auto_rig_pro", default_set=True, persistent=True)

from bl_ext.user_default.auto_rig_pro.src.auto_rig_prefs import get_prefs  # noqa: E402

prefs = get_prefs()
for attr in dir(prefs):
    if "path" in attr.lower() or "ai" in attr.lower():
        try:
            print(f"PREF {attr} = {getattr(prefs, attr)!r}")
        except Exception as exc:  # noqa: BLE001
            print(f"PREF {attr} ERR {exc}")

ai_path = getattr(prefs, "ai_presets_path", None)
print("AI_PATH_SETTING", repr(ai_path))
if ai_path:
    print("AI_ROOT_EXISTS", os.path.exists(ai_path))
    inf = os.path.join(ai_path, "inference")
    print("AI_INFERENCE_EXISTS", os.path.exists(inf))
    info = os.path.join(ai_path, "info.dat")
    print("AI_INFO_EXISTS", os.path.exists(info))

scn = bpy.context.scene
print("smart_AI_is_installed", scn.arp_smart_AI_is_installed)
print("smart_fingers_engine", scn.arp_smart_fingers_engine)
print("fingers_to_detect", scn.arp_fingers_to_detect)
print("engine_type", scn.arp_engine_type)
print("bind_engine", scn.arp_bind_engine)

# Does the Smart operator exist at all, and what is the GO button?
import bl_ext.user_default.auto_rig_pro.src.auto_rig_smart as smart  # noqa: E402
print("GO_DETECT_ID", smart.ARP_OT_go_detect.bl_idname)
print("HAS_GO_DETECT_OP", hasattr(bpy.ops.id, "go_detect"))
print("DONE")
