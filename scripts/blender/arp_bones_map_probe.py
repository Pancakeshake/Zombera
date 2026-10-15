"""Dump ARP's bones_map source-bone enum and its target controller names.

ARP fills scene.bones_map itself when it recognises a skeleton; UE4 Mannequin names are not recognised
(measured: 0 entries). That leaves populating the map explicitly, which needs two things: the legal
values for `source_bone` on each entry, and the `c_*` controller names on the target rig.

Usage: blender -b --factory-startup --python arp_bones_map_probe.py -- <rigged.blend>
"""
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
bpy.ops.wm.open_mainfile(filepath=args[0])

import addon_utils
addon_utils.enable("bl_ext.user_default.auto_rig_pro", default_set=True, persistent=True)

scn = bpy.context.scene

# The enum on the collection's fixed type tells us what ARP accepts as a source bone.
for prop in scn.bl_rna.properties:
    if prop.identifier == "bones_map" and getattr(prop, "fixed_type", None):
        ft = prop.fixed_type
        print("BoneRemapSettings fields:")
        for f in ft.properties:
            if f.identifier == "source_bone" and f.type == "ENUM":
                items = [i.identifier for i in f.enum_items]
                print("SOURCE_BONE_ENUM %d values:" % len(items))
                for i in range(0, len(items), 6):
                    print("   %s" % items[i:i + 6])
            elif f.identifier == "ik_auto_pole" and f.type == "ENUM":
                print("IK_AUTO_POLE %s" % [i.identifier for i in f.enum_items])

# Target rig controller bones - the retarget writes to these.
rig = next(o for o in bpy.data.objects if o.type == "ARMATURE")
names = [b.name for b in rig.data.bones]
ctrls = [n for n in names if n.startswith("c_")]
print("TARGET %r bones=%d controllers=%d" % (rig.name, len(names), len(ctrls)))

# Group the controllers by body part so a mapping can be assembled.
import re
buckets = {}
for n in ctrls:
    key = re.sub(r"[._]\d+$", "", n)
    key = re.sub(r"[._][lr]$", "", key)
    buckets.setdefault(key, []).append(n)
for key in sorted(buckets):
    print("CTRL %-24s %s" % (key, sorted(buckets[key])[:12]))

print("DONE_MAPPROBE")
