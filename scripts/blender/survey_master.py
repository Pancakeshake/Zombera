r"""Report what a .blend holds, in enough detail to decide how to merge it elsewhere.

Read-only: opens nothing, saves nothing. Run with an explicit --background <file>:

    blender.exe --background "C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master.blend" --python survey_master.py -- --label master

Prints:
  * collection tree with object counts
  * every armature (bone count, deform count, root bones, first bones)
  * every mesh (verts, parents, vertex groups, skinned?, materials) - top N by vertex count
  * datablock totals (actions, materials, images)
"""

import bpy
import os
import sys

argv = sys.argv
label = "unknown"
top = 25
if "--" in argv:
    rest = argv[argv.index("--") + 1:]
    if rest:
        label = rest[0]
    if len(rest) > 1:
        top = int(rest[1])

print("=" * 78)
print("SURVEY '%s'  %s" % (label, bpy.data.filepath))
print("=" * 78)

# ---- collections ------------------------------------------------------------------------------------
def walk(coll, depth):
    objs = [o for o in coll.objects]
    print("%s%s  (objects=%d, children=%d)" % ("  " * depth, coll.name, len(objs), len(coll.children)))
    names = sorted(o.name for o in objs)
    if names:
        shown = ", ".join(names[:12])
        print("%s   %s%s" % ("  " * depth, shown, " ..." if len(names) > 12 else ""))
    for child in coll.children:
        walk(child, depth + 1)


print()
print("--- COLLECTION TREE ---")
walk(bpy.context.scene.collection, 0)

# ---- armatures --------------------------------------------------------------------------------------
arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
print()
print("--- ARMATURES (%d) ---" % len(arms))
for a in arms:
    bones = [b.name for b in a.data.bones]
    deform = [b for b in a.data.bones if b.use_deform]
    roots = [b.name for b in a.data.bones if b.parent is None]
    print("  '%s'  bones=%d deform=%d  scale=%s" % (
        a.name, len(bones), len(deform),
        tuple(round(v, 4) for v in a.matrix_world.to_scale())))
    print("      roots: %s" % ", ".join(roots[:10]))
    print("      first: %s" % ", ".join(bones[:12]))
    print("      last : %s" % ", ".join(bones[-6:]))
    print("      has_uma_names=%s  has_ue4_names=%s" % (
        any(n in bones for n in ("Hips", "Spine", "RightHand", "LeftHand")),
        any(n in bones for n in ("pelvis", "spine_01", "hand_r", "hand_l"))))

# ---- meshes -----------------------------------------------------------------------------------------
meshes = [o for o in bpy.data.objects if o.type == "MESH"]
print()
print("--- MESHES (%d, showing top %d by vertex count) ---" % (len(meshes), min(top, len(meshes))))
rows = sorted(meshes, key=lambda m: -len(m.data.vertices))
for m in rows[:top]:
    skinned = any(mod.type == "ARMATURE" for mod in m.modifiers)
    mats = [mm.name for mm in m.data.materials if mm]
    print("  '%s' verts=%d parent=%s vgroups=%d skinned=%s mats=%s" % (
        m.name, len(m.data.vertices),
        m.parent.name if m.parent else None,
        len(m.vertex_groups), skinned, ",".join(mats)[:70]))
if len(meshes) > top:
    print("  ... and %d more meshes" % (len(meshes) - top))

# ---- totals -----------------------------------------------------------------------------------------
print()
print("--- TOTALS ---")
print("  objects=%d  mesh=%d  armature=%d  empty=%d  other=%d"
      % (len(bpy.data.objects), len(meshes), len(arms),
         len([o for o in bpy.data.objects if o.type == "EMPTY"]),
         len([o for o in bpy.data.objects
              if o.type not in ("MESH", "ARMATURE", "EMPTY")])))
print("  actions=%d  materials=%d  images=%d  collections=%d"
      % (len(bpy.data.actions), len(bpy.data.materials),
         len(bpy.data.images), len(bpy.data.collections)))
print("  scene unit_scale=%s  unit_system=%s" % (
    bpy.context.scene.unit_settings.scale_length,
    bpy.context.scene.unit_settings.system))
print("SURVEY DONE")
