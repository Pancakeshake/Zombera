"""Swap the final UV'd glove mesh into the per-race pipeline source blends.

    blender -b clothes-fit\\gloves\\glove-source-M.blend --python AgentScripts\\glove_source_uv.py -- \
        --final clothes-fit/gloves/perfect-glove-unwrapped.blend --suffix M \
        --out clothes-fit/gloves/glove-source2-M.blend

The pipeline source blends were made before the UV layout existed, so their `Swat Gloves` object has no UV layer -
and a fit run from them would publish an item that cannot be textured. The geometry is identical (same rebuild),
so the mesh datablock can be swapped wholesale: the object, its transform and the rest of the build stay untouched.
"""

import os
import sys

import bpy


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
    box = options(argv, {"final": "clothes-fit/gloves/perfect-glove-unwrapped.blend",
                         "suffix": "M", "out": "", "source_name": "Swat Gloves"})
    target = bpy.data.objects.get(box["source_name"])
    if target is None:
        say("MISSING source object %r" % box["source_name"])
        return
    say("SOURCE %s verts=%d uv=%s" % (target.name, len(target.data.vertices),
                                      [layer.name for layer in target.data.uv_layers]))

    wanted = "Swat Gloves_" + box["suffix"]
    before = set(bpy.data.objects.keys())
    with bpy.data.libraries.load(os.path.abspath(box["final"]), link=False) as (source, dest):
        dest.objects = [name for name in source.objects if name == wanted]
    loaded = [bpy.data.objects[key] for key in bpy.data.objects.keys()
              if key not in before and bpy.data.objects[key].type == "MESH"]
    if not loaded:
        say("MISSING %r in %s" % (wanted, box["final"]))
        return
    final = loaded[0]
    say("FINAL  %s verts=%d faces=%d uv=%s" % (final.name, len(final.data.vertices),
                                               len(final.data.polygons),
                                               [layer.name for layer in final.data.uv_layers]))
    if len(final.data.vertices) != len(target.data.vertices):
        say("REFUSED: vertex counts differ (%d vs %d) - the rebuild changed, do not swap blindly"
            % (len(final.data.vertices), len(target.data.vertices)))
        return

    # WEIGHTS LIVE IN THE MESH, not on the object: replacing `obj.data` silently dropped every vertex group and
    # the fit gate failed with "596 unweighted" (measured, build 33). Copy them across by index first - the vertex
    # counts were just checked to match, so index 1:1 is valid.
    group_names = [group.name for group in target.vertex_groups]
    weights = [[(target.vertex_groups[element.group].name, element.weight) for element in vertex.groups]
               for vertex in target.data.vertices]
    say("WEIGHTS %s groups=%d weighted_verts=%d"
        % (target.name, len(group_names), sum(1 for row in weights if row)))

    matrix = target.matrix_world.copy()
    # THE FINAL BLEND'S GLOVE IS IN A PARENTED 0.01-SCALE SPACE (UMA imports that way), so its local vertex
    # coordinates are ~100x the pipeline source's. Copying the datablock raw put the glove at x 3.5..26.4 m and
    # the fit then measured stand-off 9.99 m and weighted 0 of 596 vertices. Bake the difference into the mesh.
    bake = matrix.inverted() @ final.matrix_world
    mesh = final.data
    for vertex in mesh.vertices:
        vertex.co = bake @ vertex.co
    mesh.update()
    say("BAKED   %s by %s" % (final.name, [round(value, 5) for row in bake for value in row]))
    final.data.materials.clear()
    for material in target.data.materials:
        if material is not None:
            final.data.materials.append(material)
    target.data = final.data
    target.matrix_world = matrix
    bpy.data.objects.remove(final, do_unlink=True)

    target.vertex_groups.clear()
    rebuilt = {name: target.vertex_groups.new(name=name) for name in group_names}
    for index, entries in enumerate(weights):
        for name, weight in entries:
            rebuilt[name].add([index], weight, "REPLACE")
    say("SWAPPED %s verts=%d uv=%s groups=%d"
        % (target.name, len(target.data.vertices),
           [layer.name for layer in target.data.uv_layers], len(target.vertex_groups)))
    restored = sum(1 for vertex in target.data.vertices if vertex.groups)
    say("WEIGHTS restored weighted_verts=%d of %d" % (restored, len(target.data.vertices)))

    out = os.path.abspath(box["out"])
    os.makedirs(os.path.dirname(out), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=out)
    say("SAVED %s (%.1f MB)" % (out, os.path.getsize(out) / 1048576.0))


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
