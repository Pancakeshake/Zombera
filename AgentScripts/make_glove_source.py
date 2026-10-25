"""Assemble the rebuilt gloves into ONE `Swat Gloves` source object for the pipeline.

    blender -b clothes-fit\gloves\dev\r8.blend --python AgentScripts\make_glove_source.py -- \
        --out clothes-fit\gloves\glove-source.blend

The fit reads a source object named `Swat Gloves` in world space and builds `Swat Gloves_M/_F` from it. The
rebuilt gloves live as those two fitted objects, so this script merges them back into one source object, keeps
the rest of build 27 (bodies, other garments) and saves a blend the pipeline can use as `--base`.
"""

import os
import sys

import bpy
from mathutils import Vector


def say(message=""):
    print(message, flush=True)


def options(argv, defaults):
    box = dict(defaults)
    i = 0
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            box[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    return box


def main(argv):
    box = options(argv, {"out": "clothes-fit/gloves/glove-source.blend",
                         "source": "Swat Gloves", "parts": "Swat Gloves_M,Swat Gloves_F"})
    wanted = [n.strip() for n in box.get("parts", "Swat Gloves_M,Swat Gloves_F").split(",") if n.strip()]
    parts = [name for name in wanted if bpy.data.objects.get(name)]
    if not parts:
        raise SystemExit("none of %s exist in this file" % wanted)
    points, polys = [], []
    for name in parts:
        obj = bpy.data.objects[name]
        base = len(points)
        points.extend(obj.matrix_world @ v.co for v in obj.data.vertices)
        polys.extend(tuple(i + base for i in poly.vertices) for poly in obj.data.polygons)
    source = bpy.data.objects.get(box["source"])
    if source is None:
        mesh = bpy.data.meshes.new(box["source"])
        source = bpy.data.objects.new(box["source"], mesh)
        bpy.context.scene.collection.objects.link(source)
    old = source.data
    mesh = bpy.data.meshes.new(box["source"] + "_rebuilt")
    mesh.from_pydata([tuple(p) for p in points], [], polys)
    mesh.update()
    source.data = mesh
    source.matrix_world.identity()
    source.hide_render = False
    source.hide_viewport = False
    if old.users == 0:
        bpy.data.meshes.remove(old)
    say("SOURCE %s: %d verts / %d faces (merged from %s)" % (source.name, len(points), len(polys), ", ".join(parts)))
    out = os.path.abspath(box["out"])
    os.makedirs(os.path.dirname(out), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=out)
    say("SAVED %s" % out)


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
