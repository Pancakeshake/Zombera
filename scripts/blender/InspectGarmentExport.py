"""Compare a KNOWN-GOOD garment FBX against our shirt, so the export can match it.

T-Shirt1.fbx is the shipped garment that AddGarmentToBody.py imports with no alignment
transform, and whose 153 bone names matched our rig exactly. Its structure is therefore the
template: armature object name, bone count, object transforms, parenting, modifiers.

Run headless (no GUI, no MCP):
    blender --background --factory-startup --python scripts/blender/InspectGarmentExport.py
"""

import os

import bpy
from mathutils import Vector

REFERENCE = r"A:\Zombera\Assets\01_Game\03_Characters\Clothing\Chest\T-Shirt1\Model\T-Shirt1.fbx"
WORK = r"A:\Zombera\artifacts\uma-export\uma_work.blend"
OUT = r"A:\Zombera\artifacts\uma-export\garment-template.txt"

IMPORT_OPTIONS = {"automatic_bone_orientation": True}

lines = []


def say(text):
    lines.append(text)
    print(text)


def describe(label):
    say("=== %s ===" % label)
    for obj in sorted(bpy.data.objects, key=lambda o: o.name):
        loc, rot, scale = obj.matrix_world.decompose()
        say("  %-22s %-9s parent=%-14s scale=(%.4f, %.4f, %.4f) loc=(%.4f, %.4f, %.4f)"
            % (obj.name, obj.type, obj.parent.name if obj.parent else "-",
               scale.x, scale.y, scale.z, loc.x, loc.y, loc.z))
        if obj.type == "ARMATURE":
            say("      bones=%d" % len(obj.data.bones))
        if obj.type == "MESH":
            mods = ",".join("%s->%s" % (m.type, getattr(m, "object", None).name
                                        if getattr(m, "object", None) else "-")
                            for m in obj.modifiers)
            groups = len(obj.vertex_groups)
            uvs = ",".join(l.name for l in obj.data.uv_layers)
            say("      verts=%d polys=%d groups=%d uv=%s armatureMod=%s"
                % (len(obj.data.vertices), len(obj.data.polygons), groups, uvs, mods))
            world = [obj.matrix_world @ v.co for v in obj.data.vertices]
            say("      world bbox: x %.3f..%.3f  y %.3f..%.3f  z %.3f..%.3f"
                % (min(c.x for c in world), max(c.x for c in world),
                   min(c.y for c in world), max(c.y for c in world),
                   min(c.z for c in world), max(c.z for c in world)))

    armatures = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    if armatures:
        bones = [b.name for b in armatures[0].data.bones]
        say("  bone names (%d): first8=%s" % (len(bones), bones[:8]))
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if meshes:
        groups = sorted(g.name for g in meshes[0].vertex_groups)
        weighted = []
        mesh = meshes[0].data
        used = set()
        for vert in mesh.vertices:
            for g in vert.groups:
                if g.weight > 0.0:
                    used.add(g.group)
        by_index = {vg.index: vg.name for vg in meshes[0].vertex_groups}
        weighted = sorted(by_index[i] for i in used)
        say("  vertex groups: declared=%d weighted=%d" % (len(groups), len(weighted)))
        say("    weighted: %s" % ", ".join(weighted))
    say("")


bpy.ops.wm.read_factory_settings(use_empty=True)
if os.path.exists(REFERENCE):
    bpy.ops.import_scene.fbx(filepath=REFERENCE, **IMPORT_OPTIONS)
    describe("REFERENCE  T-Shirt1.fbx")
else:
    say("REFERENCE MISSING: %s" % REFERENCE)

bpy.ops.wm.open_mainfile(filepath=WORK)
describe("OURS  uma_work.blend")

with open(OUT, "w", encoding="utf-8") as fh:
    fh.write("\n".join(lines))
print("WROTE %s" % OUT)
