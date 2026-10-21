"""List everything inside each exported FBX, to answer "is the body in there?" with the file's own contents.

The export is SUPPOSED to contain a skeleton and one garment and nothing else. That is easy to believe and
easy to get wrong - a leftover body mesh, a wrapper Empty, or a stray ancestor would all travel silently,
and none of them shows up in a vertex count.

Re-imports each file into an empty scene and prints every object it finds, plus the total mesh vertex count
so a hidden second mesh cannot hide behind a familiar name.
"""

import os

import bpy

INBOX = r"A:\Zombera\Assets\00_Inbox\Models"
ITEMS = ["Shirt_White", "Camo_Pants", "Backpack", "Boots", "Camo_Hat"]

print("%-14s %-34s %-10s %8s %8s" % ("item", "object", "type", "verts", "bones"))
print("-" * 80)

for item in ITEMS:
    path = os.path.join(INBOX, item, item + ".fbx")
    if not os.path.isfile(path):
        print("%-14s MISSING %s" % (item, path))
        continue

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path, automatic_bone_orientation=True)

    objects = sorted(bpy.data.objects, key=lambda o: o.name)
    meshes = [o for o in objects if o.type == "MESH"]
    others = [o for o in objects if o.type != "MESH"]

    for obj in meshes + others:
        verts = len(obj.data.vertices) if obj.type == "MESH" else ""
        bones = len(obj.data.bones) if obj.type == "ARMATURE" else ""
        print("%-14s %-34s %-10s %8s %8s" % (item, obj.name, obj.type, verts, bones))

    total = sum(len(o.data.vertices) for o in meshes)
    print("%-14s %-34s %-10s %8d" % (item, "TOTAL MESHES=%d" % len(meshes), "", total))
    print("")

print("LIST_DONE")
