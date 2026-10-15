"""Probe: is Auto-Rig Pro loadable and drivable headlessly in Blender 5.1?

Read-only. Enables the extension, prints the module path, and lists the
rig-generation operators ARP registers so a later script can call them.
"""
import sys
import traceback

import bpy
import addon_utils


def main():
    print("BLENDER_VERSION", bpy.app.version_string)
    print("BACKGROUND", bpy.app.background)

    # Extension add-ons are enabled by module name.
    enabled = [m.__name__ for m in addon_utils.modules() if addon_utils.check(m.__name__)[1]]
    print("ALREADY_ENABLED", sorted(enabled))

    for mod_name in ("auto_rig_pro", "bl_ext.user_default.auto_rig_pro"):
        try:
            addon_utils.enable(mod_name, default_set=True, persistent=True)
            print("ENABLE_OK", mod_name, "->", addon_utils.check(mod_name))
        except Exception as exc:  # noqa: BLE001
            print("ENABLE_FAIL", mod_name, type(exc).__name__, exc)

    arp = sys.modules.get("auto_rig_pro")
    print("MODULE_LOADED", arp is not None, getattr(arp, "__file__", None))

    # Which ARP operators exist?
    ops = sorted(n for n in dir(bpy.ops) if "arp" in n.lower() or "rig" in n.lower())
    print("OP_GROUPS", ops)

    for group in ("arp", "object"):
        if hasattr(bpy.ops, group):
            names = [n for n in dir(getattr(bpy.ops, group)) if not n.startswith("_")]
            print(f"OPS_{group.upper()}", names)

    # ARP stores its settings on the scene.
    scene_props = [p for p in dir(bpy.context.scene) if "arp" in p.lower()]
    print("SCENE_ARP_PROPS", scene_props)

    obj_props = [p for p in dir(bpy.types.Object) if "arp" in p.lower()]
    print("OBJECT_ARP_PROPS", obj_props)


if __name__ == "__main__":
    try:
        main()
    except Exception:
        traceback.print_exc()
        sys.exit(1)
