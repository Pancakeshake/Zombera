"""Inspect the live Blender session: collections, objects, and rig state.
"""
import bpy

scene = bpy.context.scene
print("FILEPATH", bpy.data.filepath)
print("SCENE", scene.name)


def walk(collection, depth=0):
    pad = "  " * depth
    objs = list(collection.objects)
    print(f"{pad}COLLECTION {collection.name!r} objects={len(objs)} children={len(collection.children)}")
    for child in collection.children:
        walk(child, depth + 1)
    for obj in objs:
        detail = ""
        if obj.type == "MESH":
            detail = f" verts={len(obj.data.vertices)} vgroups={len(obj.vertex_groups)}"
            detail += f" mods={[m.type for m in obj.modifiers]}"
        elif obj.type == "ARMATURE":
            detail = f" bones={len(obj.data.bones)}"
        parent = obj.parent.name if obj.parent else None
        print(f"{pad}  OBJ {obj.type:<9} {obj.name!r}{detail} parent={parent!r}")


print("--- SCENE COLLECTION TREE ---")
walk(scene.collection)

print("--- ALL COLLECTIONS IN FILE ---")
for coll in bpy.data.collections:
    print(f"  {coll.name!r} objects={len(coll.objects)} users={coll.users}")

print("--- ALL OBJECTS IN FILE ---")
for obj in bpy.data.objects:
    print(f"  {obj.type:<9} {obj.name!r}")

print("--- COLLECTIONS CONTAINING 'nurse' or 'zombie' ---")
for coll in bpy.data.collections:
    low = coll.name.lower()
    if "nurse" in low or "zombie" in low:
        print(f"  MATCH {coll.name!r}: {[o.name for o in coll.objects]}")

print("--- SELECTED / ACTIVE ---")
print("  active:", bpy.context.active_object.name if bpy.context.active_object else None)
print("  selected:", [o.name for o in bpy.context.selected_objects])
print("  mode:", bpy.context.mode if bpy.context.active_object else "n/a")

RESULT = "inspect_done"
