"""List the object/armature names in a .blend WITHOUT loading its data-blocks.

    blender -b --factory-startup --python AgentScripts/helmet/list_blend.py -- <file.blend> [substring]

`bpy.data.libraries.load` reads the library index only, so this is cheap even on a 300 MB master.
Read-only.
"""

import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
path = args[0]
needle = args[1].lower() if len(args) > 1 else ""

with bpy.data.libraries.load(path, link=False) as (src, _dst):
    names = list(src.objects)
    armatures = list(src.armatures)
    meshes = list(src.meshes)
    collections = list(src.collections)

print("BLEND %s" % path)
print("objects %d  armatures %d  meshes %d  collections %d"
      % (len(names), len(armatures), len(meshes), len(collections)))
for name in names:
    if not needle or needle in name.lower():
        print("OBJ  %s" % name)
for name in armatures:
    if not needle or needle in name.lower():
        print("ARM  %s" % name)
for name in collections:
    if not needle or needle in name.lower():
        print("COL  %s" % name)
