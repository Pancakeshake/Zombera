"""Unwrap the perfect glove properly and export it for hand retexturing.

    blender -b clothes-fit\\gloves\\dev\\r8.blend --python AgentScripts\\glove_export_unwrap.py -- \
        --outdir clothes-fit/gloves/unwrap --size 2048

WHAT THIS IS FOR. The rebuilt glove has no UVs of its own, and the original glove's layout cannot be reused:
its islands belong to a 995-vertex mesh whose fingers are 22-91 mm from this one, so a transfer smears. Giving the
new mesh its own layout turns texturing into ordinary work - open the FBX in Substance/Photoshop and paint.

Three properties matter for that and each is set explicitly rather than left to defaults:
  * no overlapping islands, with a margin so a brush stroke cannot bleed into a neighbour;
  * uniform texel density, so detail painted on the palm is the same size as detail on a fingertip;
  * a layout guide PNG showing where every island sits, at the same resolution as the painted maps.
"""

import math
import os
import sys

import bpy
import numpy as np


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


def unwrap(obj, margin, angle):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    while obj.data.uv_layers:
        obj.data.uv_layers.remove(obj.data.uv_layers[0])
    obj.data.uv_layers.new(name="UVMap")
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(angle), island_margin=margin, correct_aspect=True)
    # do NOT follow this with `uv.unwrap`: smart_project splits islands by ANGLE, not by MARKED SEAMS, so unwrap
    # sees one continuous unbroken surface and collapses it into a star (measured: islands=2, every island a fan
    # of triangles, unusable for painting). Marking seams from the projected islands first would allow it.
    # equal texel size across islands, so detail painted on the palm matches detail on a fingertip
    bpy.ops.uv.select_all(action="SELECT")
    bpy.ops.uv.average_islands_scale()
    bpy.ops.uv.pack_islands(rotate=True, margin=margin)
    bpy.ops.object.mode_set(mode="OBJECT")
    return islands(obj)


def islands(obj):
    """Count UV islands (loop regions that share UVs) and report how much of the atlas they cover."""
    uv_layer = obj.data.uv_layers.active
    loops = obj.data.loops
    parent = list(range(len(loops)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    def union(a, b):
        ra, rb = find(a), find(b)
        if ra != rb:
            parent[rb] = ra

    for poly in obj.data.polygons:
        indices = list(poly.loop_indices)
        for index in indices[1:]:
            union(indices[0], index)
    # loops that share a vertex AND the same UV are the same island across a face boundary; a vertex carrying
    # two different UVs is a seam and must NOT be joined
    by_key = {}
    for index, loop in enumerate(loops):
        uv = uv_layer.data[index].uv
        key = (loop.vertex_index, round(uv[0], 6), round(uv[1], 6))
        by_key.setdefault(key, []).append(index)
    for group in by_key.values():
        for index in group[1:]:
            union(group[0], index)
    roots = {find(index) for index in range(len(loops))}
    covered = 0.0
    for poly in obj.data.polygons:
        uvs = [uv_layer.data[loop].uv for loop in poly.loop_indices]
        for k in range(1, len(uvs) - 1):
            covered += abs((uvs[k].x - uvs[0].x) * (uvs[k + 1].y - uvs[0].y)
                           - (uvs[k + 1].x - uvs[0].x) * (uvs[k].y - uvs[0].y)) * 0.5
    return len(roots), covered


def layout_guide(obj, size, path):
    """Draw the UV wireframe into a PNG, so a painter can see where the islands are."""
    uv_layer = obj.data.uv_layers.active
    canvas = np.zeros((size, size, 4), dtype=np.float32)
    canvas[..., :3] = 0.06
    canvas[..., 3] = 1.0
    drawn = 0
    for poly in obj.data.polygons:
        loops = list(poly.loop_indices)
        uv = [(uv_layer.data[loop].uv[0], uv_layer.data[loop].uv[1]) for loop in loops]
        for k in range(len(uv)):
            x0, y0 = uv[k]
            x1, y1 = uv[(k + 1) % len(uv)]
            steps = int(max(abs(x1 - x0), abs(y1 - y0)) * size) + 2
            xs = np.clip((np.linspace(x0, x1, steps) * size).astype(np.int32), 0, size - 1)
            ys = np.clip((np.linspace(y0, y1, steps) * size).astype(np.int32), 0, size - 1)
            canvas[ys, xs] = (0.95, 0.95, 0.95, 1.0)
            drawn += 1
    image = bpy.data.images.new("UV_Layout_Guide", size, size, alpha=False)
    image.colorspace_settings.name = "sRGB"
    image.pixels.foreach_set(canvas.ravel())
    image.filepath_raw = path
    image.file_format = "PNG"
    image.save()
    return drawn


def main(argv):
    box = options(argv, {"outdir": "clothes-fit/gloves/unwrap", "size": "2048",
                         "margin": "0.006", "angle": "66", "export": "1"})
    outdir = os.path.abspath(box["outdir"])
    os.makedirs(outdir, exist_ok=True)
    size = int(box["size"])
    material = bpy.data.materials.get("Swat Gloves_Untextured")
    if material is None:
        material = bpy.data.materials.new("Swat Gloves_Untextured")
        material.use_nodes = True
        principled = material.node_tree.nodes["Principled BSDF"]
        principled.inputs["Base Color"].default_value = (0.05, 0.05, 0.05, 1.0)
        principled.inputs["Roughness"].default_value = 0.55

    for suffix in ("M", "F"):
        obj = bpy.data.objects.get("Swat Gloves_" + suffix)
        if obj is None:
            say("SKIP %s" % suffix)
            continue
        count, covered = unwrap(obj, float(box["margin"]), float(box["angle"]))
        obj.data.materials.clear()
        obj.data.materials.append(material)
        for poly in obj.data.polygons:
            poly.material_index = 0
        guide = os.path.join(outdir, "uv-layout-%s.png" % suffix)
        edges = layout_guide(obj, size, guide)
        say("UNWRAP %s verts=%d faces=%d islands=%d coverage=%.1f%% edges=%d guide=%s"
            % (obj.name, len(obj.data.vertices), len(obj.data.polygons), count, 100.0 * covered, edges, guide))

    if box["export"] == "1":
        blend = os.path.abspath(os.path.join("clothes-fit", "gloves", "perfect-glove-unwrapped.blend"))
        bpy.ops.wm.save_as_mainfile(filepath=blend)
        say("SAVED %s (%.1f MB)" % (blend, os.path.getsize(blend) / 1048576.0))
        bpy.ops.object.select_all(action="DESELECT")
        for suffix in ("M", "F"):
            obj = bpy.data.objects.get("Swat Gloves_" + suffix)
            if obj is not None:
                obj.select_set(True)
                bpy.context.view_layer.objects.active = obj
        fbx = os.path.abspath(os.path.join("clothes-fit", "gloves", "perfect-glove-unwrapped.fbx"))
        bpy.ops.export_scene.fbx(filepath=fbx, use_selection=True, object_types={"MESH"},
                                 mesh_smooth_type="FACE", use_mesh_modifiers=True)
        say("EXPORTED %s (%.2f MB)" % (fbx, os.path.getsize(fbx) / 1048576.0))


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)

