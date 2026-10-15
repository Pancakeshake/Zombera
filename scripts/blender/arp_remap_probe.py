"""Inspect Auto-Rig Pro's remap scene properties and the bones_map list shape.

ARP's retarget reads scene.source_rig / target_rig / source_action and a bones_map collection that
build_bones_list() populates. Knowing the exact property names and the item structure is what lets a
script drive it without the modal dialog.

Usage: blender -b --factory-startup --python arp_remap_probe.py -- <rigged.blend>
"""
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
bpy.ops.wm.open_mainfile(filepath=args[0])

import addon_utils
addon_utils.enable("bl_ext.user_default.auto_rig_pro", default_set=True, persistent=True)

scn = bpy.context.scene
print("REMAP SCENE PROPERTIES:")
for name in dir(scn):
    if any(t in name.lower() for t in ("source_rig", "target_rig", "source_action",
                                       "bones_map", "batch_retarget", "remap",
                                       "retarget", "freeze_warn")):
        try:
            val = getattr(scn, name)
        except Exception as exc:  # noqa: BLE001
            val = "<%s>" % type(exc).__name__
        if hasattr(val, "__len__") and not isinstance(val, str):
            try:
                val = "%s(len %d)" % (type(val).__name__, len(val))
            except Exception:
                pass
        print("   %-34s = %r" % (name, val))

# The bones_map collection's item type and its fields - the source->target mapping lives here.
for coll_name in ("bones_map", "bones_map_v2"):
    coll = getattr(scn, coll_name, None)
    if coll is None:
        continue
    print("COLLECTION %r len=%d" % (coll_name, len(coll)))
    rna = coll.bl_rna.functions if False else None
    try:
        item_type = coll[0].bl_rna if len(coll) else None
    except Exception:
        item_type = None
    # Property names come from the registered collection's fixed type.
    prop = scn.bl_rna.properties.get(coll_name)
    if prop:
        print("   item type: %s" % getattr(prop, "fixed_type", None))
    for p in scn.bl_rna.properties:
        if p.identifier == coll_name and hasattr(p, "fixed_type") and p.fixed_type:
            print("   FIELDS of %s:" % p.fixed_type.identifier)
            for f in p.fixed_type.properties:
                if f.identifier != "rna_type":
                    print("      %-20s %s" % (f.identifier, f.type))

print("TARGET RIG BONES (sample):")
rig = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
if rig:
    names = [b.name for b in rig.data.bones]
    print("   total %d" % len(names))
    print("   c_ prefixed: %d" % len([n for n in names if n.startswith("c_")]))
    print("   sample c_: %s" % [n for n in names if n.startswith("c_")][:20])

print("DONE_REMAPPROBE")
