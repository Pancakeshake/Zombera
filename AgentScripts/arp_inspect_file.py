"""Inspect Weapons.blend: every collection, object, rig state, and the nurse specifically.

Foreground only - one shot, prints, never saves.
"""
import bpy

PATH = r"D:\Downloads\Weapons.blend"
bpy.ops.wm.open_mainfile(filepath=PATH)


def describe(obj, indent=4):
    pad = " " * indent
    extra = ""
    if obj.type == "MESH":
        extra = (f" verts={len(obj.data.vertices)} polys={len(obj.data.polygons)}"
                 f" vgroups={len(obj.vertex_groups)}"
                 f" mods={[(m.type, getattr(m, 'object', None).name if getattr(m, 'object', None) else None) for m in obj.modifiers]}")
        if obj.data.shape_keys:
            extra += f" shapekeys={len(obj.data.shape_keys.key_blocks)}"
        extra += f" mats={[m.name if m else None for m in obj.data.materials]}"
    elif obj.type == "ARMATURE":
        extra = f" bones={len(obj.data.bones)}"
    print(f"{pad}{obj.type:<9} {obj.name!r}{extra}")
    print(f"{pad}          parent={obj.parent.name if obj.parent else None!r} "
          f"in_colls={[c.name for c in obj.users_collection]} "
          f"scale={tuple(round(v,4) for v in obj.scale)} "
          f"loc={tuple(round(v,4) for v in obj.location)}")


print("=" * 78)
print("ALL COLLECTIONS + CONTENTS")
for coll in bpy.data.collections:
    print(f"\nCOLLECTION {coll.name!r}  objs={len(coll.objects)}  kids={[c.name for c in coll.children]}")
    for obj in coll.objects:
        describe(obj)

print("\n" + "=" * 78)
print("OBJECTS NOT IN ANY COLLECTION")
for obj in bpy.data.objects:
    if not obj.users_collection:
        describe(obj)

print("\n" + "=" * 78)
print("NURSE CANDIDATES (name contains nurse)")
for obj in bpy.data.objects:
    if "nurse" in obj.name.lower():
        describe(obj)

print("\n" + "=" * 78)
print("ARMATURES IN FILE")
for obj in bpy.data.objects:
    if obj.type == "ARMATURE":
        print(f"  {obj.name!r} bones={len(obj.data.bones)}")
        for bone in list(obj.data.bones)[:10]:
            print(f"      bone {bone.name!r}")
        print(f"      ... ({len(obj.data.bones)} total)")

print("\nDONE_INSPECT")
