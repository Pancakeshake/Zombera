"""Build a SMALL working blend with only the two UMA bodies, their rigs and the two fitted SWAT
helmets, extracted from a published build. This exists so helmet probes and renders do not need to
open the 300 MB master scene (which also holds 60+ unrelated props).

    blender -b --factory-startup --python AgentScripts/helmet/extract_case.py -- \
        clothes-fit/build27.blend clothes-fit/helmet/case.blend

Read-only with respect to the source; writes only the destination.
"""

import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
keep_materials = "--keep-materials" in args
args = [a for a in args if a != "--keep-materials"]
src_path, dst_path = args[0], args[1]

WANTED = [
    "UMA_Human_Male", "Swat Helmet_M", "Hips",
    "UMA_Human_Female", "Swat Helmet_F", "Hips_Female",
]
RIG_FOR = {
    "UMA_Human_Male": "Hips", "Swat Helmet_M": "Hips",
    "UMA_Human_Female": "Hips_Female", "Swat Helmet_F": "Hips_Female",
}

bpy.ops.wm.read_factory_settings(use_empty=True)

with bpy.data.libraries.load(src_path, link=False) as (src, dst):
    present = set(src.objects)
    missing = [n for n in WANTED if n not in present]
    if missing:
        raise SystemExit("missing objects in %s: %s" % (src_path, missing))
    dst.objects = list(WANTED)

scene = bpy.context.scene
for obj in dst.objects:
    if obj.name not in scene.collection.objects:
        scene.collection.objects.link(obj)

world_before = {obj.name: obj.matrix_world.copy() for obj in dst.objects}

for obj in dst.objects:
    rig_name = RIG_FOR.get(obj.name)
    rig = bpy.data.objects.get(rig_name) if rig_name else None
    if rig is not None:
        obj.parent = rig
        obj.matrix_world = world_before[obj.name]
        for mod in obj.modifiers:
            if mod.type == "ARMATURE":
                mod.object = rig

# Strip what a geometry probe does not need. The source blend carries the whole texture set and UMA
# DNA shape keys; neither is used here and both make the case slower to load and save. With
# --keep-materials the helmet's material and packed images are kept for texture renders; the body is
# still stripped, because its UMA skin material is not what is being inspected.
for obj in dst.objects:
    if obj.type == "MESH":
        if obj.name.startswith("UMA_Human") or not keep_materials:
            obj.data.materials.clear()
        if obj.data.shape_keys is not None:
            obj.shape_key_clear()
        if obj.name.startswith("UMA_Human"):
            obj.vertex_groups.clear()

if not keep_materials:
    for block in list(bpy.data.images):
        bpy.data.images.remove(block)
    for block in list(bpy.data.materials):
        bpy.data.materials.remove(block)

for obj in dst.objects:
    if obj.type == "MESH":
        mesh = obj.data
        print("CASE %-18s verts %5d polys %5d groups %2d parent %s"
              % (obj.name, len(mesh.vertices), len(mesh.polygons),
                 len(obj.vertex_groups), obj.parent.name if obj.parent else "-"))
    else:
        print("CASE %-18s type %s bones %d" % (obj.name, obj.type, len(obj.data.bones)))

bpy.ops.wm.save_as_mainfile(filepath=dst_path)
print("SAVED %s  %.1f MB" % (dst_path, os.path.getsize(dst_path) / 1e6))
