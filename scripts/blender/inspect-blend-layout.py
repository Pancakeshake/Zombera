r"""Report the collection and object layout of a .blend, so an append can be made to match it.

Written before touching `C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Weapons\Weapons.blend`, which is 172 MB of hand-organised content. Appending
into a file you have not read is how a working master file acquires a stray `Collection 2` and objects with
colliding names, so this answers the three questions an append has to respect:

  * **What are the top-level collections called?** The new set has to sit beside them, not inside one.
  * **What are the existing object names?** A retopo of `Katana` that is also called `Mesh_0` would collide
    with the original in the same file, and Blender resolves that silently by appending `.001`.
  * **How big is it, and is anything already in a 'Retopo' collection?** So re-running does not stack up
    duplicate sets.

Usage:
    blender --background --factory-startup --python inspect-blend-layout.py -- <file.blend> [name-filter]
"""
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <file.blend> [name-filter]")

PATH = args[0]
FILTER = args[1].lower() if len(args) > 1 else None

bpy.ops.wm.open_mainfile(filepath=PATH)

print("LAYOUT file=%s" % PATH)
print("LAYOUT objects=%d  meshes=%d  materials=%d  images=%d  collections=%d"
      % (len(bpy.data.objects), len(bpy.data.meshes), len(bpy.data.materials),
         len(bpy.data.images), len(bpy.data.collections)))

print("LAYOUT --- top-level collections ---")
for c in bpy.data.collections:
    if c.name in [x.name for x in bpy.context.scene.collection.children]:
        print("LAYOUT   %-40s objects=%d children=%d"
              % (c.name, len(c.objects), len(c.children)))

print("LAYOUT --- scene root objects ---")
for o in bpy.context.scene.collection.objects:
    print("LAYOUT   %-40s type=%s" % (o.name, o.type))

print("LAYOUT --- collections mentioning 'retopo' ---")
hits = [c.name for c in bpy.data.collections if "retopo" in c.name.lower()]
print("LAYOUT   %s" % (hits if hits else "none"))

print("LAYOUT --- mesh objects (name / verts / polys / collections) ---")
rows = []
for o in bpy.data.objects:
    if o.type != "MESH":
        continue
    if FILTER and FILTER not in o.name.lower():
        continue
    cols = [c.name for c in o.users_collection]
    rows.append((len(o.data.polygons), o.name, len(o.data.vertices), cols))
rows.sort(reverse=True)
print("LAYOUT   %d matching mesh objects" % len(rows))
for polys, name, verts, cols in rows[:60]:
    print("LAYOUT   %-38s verts=%-6d polys=%-6d  in %s" % (name, verts, polys, cols))

print("LAYOUT --- name collisions to avoid ---")
for stem in ("fire_axe", "fryingpan", "katana", "pool_cue", "sledgehammer"):
    found = sorted(o.name for o in bpy.data.objects if stem in o.name.lower())
    print("LAYOUT   %-14s -> %s" % (stem, found if found else "none"))

print("DONE_LAYOUT")
