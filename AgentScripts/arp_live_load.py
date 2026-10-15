"""Load Weapons.blend and locate the zombies collection + nurse mesh.

Read-only with respect to the .blend on disk: wm.open_mainfile replaces in-memory data only.
"""
import bpy

PATH = r"D:\Downloads\Weapons.blend"

bpy.ops.wm.open_mainfile(filepath=PATH)
print("LOADED", bpy.data.filepath)

scene = bpy.context.scene
print("SCENE", scene.name)
print("TOTAL_OBJECTS", len(bpy.data.objects))
print("TOTAL_COLLECTIONS", len(bpy.data.collections))


def walk(collection, depth=0):
    pad = "  " * depth
    print(f"{pad}COLL {collection.name!r} objs={len(collection.objects)} kids={len(collection.children)}")
    for child in collection.children:
        walk(child, depth + 1)
    for obj in collection.objects:
        detail = ""
        if obj.type == "MESH":
            ngons = len(obj.data.polygons)
            detail = (f" verts={len(obj.data.vertices)} polys={ngons} "
                      f"vgroups={len(obj.vertex_groups)} mods={[m.type for m in obj.modifiers]}")
        elif obj.type == "ARMATURE":
            detail = f" bones={len(obj.data.bones)}"
        print(f"{pad}  {obj.type:<9} {obj.name!r}{detail} parent={obj.parent.name if obj.parent else None!r}")


print("--- COLLECTION TREE (top 2 levels) ---")
for coll in scene.collection.children:
    walk(coll, 1)

print("--- NURSE MATCHES ---")
for obj in bpy.data.objects:
    if "nurse" in obj.name.lower():
        print(f"  {obj.type:<9} {obj.name!r} parent={obj.parent.name if obj.parent else None!r} "
              f"users_collection={[c.name for c in obj.users_collection]}")
for coll in bpy.data.collections:
    if "nurse" in coll.name.lower():
        print(f"  COLL {coll.name!r} objs={[o.name for o in coll.objects]}")

print("--- ZOMBIE COLLECTIONS ---")
for coll in bpy.data.collections:
    if "zombie" in coll.name.lower():
        print(f"  COLL {coll.name!r} objs={len(coll.objects)}")
        for obj in coll.objects:
            extra = ""
            if obj.type == "MESH":
                extra = f" verts={len(obj.data.vertices)} vgroups={len(obj.vertex_groups)}"
            elif obj.type == "ARMATURE":
                extra = f" bones={len(obj.data.bones)}"
            print(f"      {obj.type:<9} {obj.name!r}{extra}")

RESULT = "loaded"
