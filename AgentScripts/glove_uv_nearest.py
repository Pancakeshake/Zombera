"""Give the rebuilt glove a UV layout by sampling the authored glove's surface, then use its atlas directly.

    blender -b clothes-fit\gloves\dev\texsource.blend --python AgentScripts\glove_uv_nearest.py -- \
        --target clothes-fit\gloves\perfect-glove.blend --out clothes-fit\gloves/perfect-glove-uv.blend

WHY NOT THE NORMAL-BASED BAKE OR DATA-TRANSFER UVs.

* Cycles' bake casts along the target's normals, and this mesh inherits the body's inconsistent winding
  (measured: 369-427 of ~1,160 faces inward even after an explicit outward pass), so those rays fire into the
  hand and leave black holes - which is exactly what the first bake produced.
* `DataTransfer` in `POLYINTERP_NEAREST` copies the nearest FACE's UV corners, so a target face whose nearest
  source face is across a UV seam picks up a corner from another island and the texture smears (the wood-grain
  look in `clothes-fit/gloves/uv/`).

This does the thing neither does: for every new vertex, find the nearest point on the authored glove's
SURFACE and interpolate that point's UV with barycentric weights inside its own triangle. No normals, no rays,
no cross-island corner copies - a continuous map from the new surface onto the old atlas.
"""

import math
import os
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree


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


def append_meshes(path, wanted):
    before = set(bpy.data.objects.keys())
    with bpy.data.libraries.load(path, link=False) as (source, target):
        target.objects = [name for name in source.objects if name in wanted]
    loaded = [bpy.data.objects[key] for key in bpy.data.objects.keys()
              if key not in before and bpy.data.objects[key].type == "MESH"]
    for obj in loaded:
        bpy.context.scene.collection.objects.link(obj)
    return loaded


def source_triangles(obj):
    """Triangles in world space with their three loop UVs, so a hit can be interpolated inside its own triangle."""
    mesh = obj.data
    matrix = obj.matrix_world
    uv_layer = mesh.uv_layers.active
    points = [matrix @ v.co for v in mesh.vertices]
    triangles = []
    for poly in mesh.polygons:
        loops = list(poly.loop_indices)
        indices = list(poly.vertices)
        uvs = [Vector((uv_layer.data[loop].uv[0], uv_layer.data[loop].uv[1], 0.0)) for loop in loops]
        # fan triangulation, same split the BVH will use
        for k in range(1, len(indices) - 1):
            triangles.append(((indices[0], indices[k], indices[k + 1]), (uvs[0], uvs[k], uvs[k + 1])))
    bvh = BVHTree.FromPolygons([tuple(p) for p in points],
                               [t[0] for t in triangles], all_triangles=True, epsilon=0.0)
    return points, triangles, bvh


def barycentric(point, a, b, c):
    v0, v1, v2 = b - a, c - a, point - a
    d00, d01, d11 = v0.dot(v0), v0.dot(v1), v1.dot(v1)
    d20, d21 = v2.dot(v0), v2.dot(v1)
    denom = d00 * d11 - d01 * d01
    if abs(denom) < 1e-20:
        return 1.0, 0.0, 0.0
    v = (d11 * d20 - d01 * d21) / denom
    w = (d00 * d21 - d01 * d20) / denom
    return 1.0 - v - w, v, w


def main(argv):
    box = options(argv, {"target": "clothes-fit/gloves/perfect-glove.blend",
                         "out": "clothes-fit/gloves/perfect-glove-uv.blend",
                         "renderdir": "clothes-fit/gloves/uv", "render": "1"})
    appended = append_meshes(os.path.abspath(box["target"]), {"Swat Gloves_M", "Swat Gloves_F"})
    for obj in appended:
        for suffix in ("M", "F"):
            if not obj.name.startswith("Swat Gloves_" + suffix):
                continue
            obj.name = "Perfect_" + suffix
            source = bpy.data.objects.get("Swat Gloves_" + suffix)
            points, triangles, bvh = source_triangles(source)
            matrix = obj.matrix_world
            if not obj.data.uv_layers:
                obj.data.uv_layers.new(name="UVMap")
            uv_layer = obj.data.uv_layers.active
            misses = 0
            uvs = []
            for vertex in obj.data.vertices:
                world = matrix @ vertex.co
                hit = bvh.find_nearest(world, 0.5)
                if hit[0] is None or hit[2] is None:
                    misses += 1
                    uvs.append((0.0, 0.0))
                    continue
                indices, corner_uvs = triangles[hit[2]]
                a, b, c = (points[i] for i in indices)
                wa, wb, wc = barycentric(hit[0], a, b, c)
                wa, wb, wc = max(0.0, wa), max(0.0, wb), max(0.0, wc)
                total = wa + wb + wc
                if total < 1e-9:
                    wa, wb, wc, total = 1.0, 0.0, 0.0, 1.0
                uv = (corner_uvs[0] * wa + corner_uvs[1] * wb + corner_uvs[2] * wc) / total
                uvs.append((uv.x, uv.y))
            for loop in obj.data.loops:
                uv_layer.data[loop.index].uv = uvs[loop.vertex_index]
            if source.data.materials:
                obj.data.materials.clear()
                obj.data.materials.append(source.data.materials[0])
            for poly in obj.data.polygons:
                poly.material_index = 0
            inside = sum(1 for uv in uvs if 0.0 <= uv[0] <= 1.0 and 0.0 <= uv[1] <= 1.0)
            say("UV %s: %d/%d vertices mapped inside 0-1, %d misses"
                % (obj.name, inside, len(uvs), misses))
    for suffix in ("M", "F"):
        old = bpy.data.objects.get("Swat Gloves_" + suffix)
        if old is not None:
            old.hide_render = True
    if box["render"] == "1":
        scene = bpy.context.scene
        scene.render.engine = "CYCLES"
        scene.cycles.device = "CPU"
        scene.cycles.samples = 48
        scene.cycles.use_denoising = False
        scene.render.resolution_x = 760
        scene.render.resolution_y = 1150
        scene.view_settings.view_transform = "Standard"
        world = bpy.data.worlds.new("uv_world")
        world.use_nodes = True
        world.node_tree.nodes["Background"].inputs[0].default_value = (0.18, 0.19, 0.21, 1.0)
        scene.world = world
        for name, energy, rotation in (("key", 3.5, (56.0, 0.0, 34.0)), ("fill", 1.6, (74.0, 0.0, -116.0)),
                                       ("rim", 2.0, (110.0, 0.0, 196.0))):
            data = bpy.data.lights.new(name, type="SUN")
            data.energy = energy
            data.angle = 0.16
            light = bpy.data.objects.new(name, data)
            light.rotation_euler = tuple(math.radians(v) for v in rotation)
            scene.collection.objects.link(light)
        camera = bpy.data.cameras.new("cam")
        camera.type = "ORTHO"
        camera.ortho_scale = 0.36
        cam = bpy.data.objects.new("cam", camera)
        scene.collection.objects.link(cam)
        scene.camera = cam
        os.makedirs(os.path.abspath(box["renderdir"]), exist_ok=True)
        for suffix, body, centre in (("M", "UMA_Human_Male", Vector((0.63, 0.03, 1.19))),
                                     ("F", "UMA_Human_Female", Vector((2.37, 0.03, 1.18)))):
            for other in bpy.data.objects:
                if other.type == "MESH" and other.name not in ("Perfect_" + suffix, body):
                    other.hide_render = True
            for yaw, tag in ((0.0, "front"), (85.0, "side")):
                angle = math.radians(yaw + (180.0 if suffix == "F" else 0.0))
                direction = Vector((math.sin(angle), -math.cos(angle), 0.0))
                cam.location = centre + direction * 2.4
                cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
                path = os.path.join(os.path.abspath(box["renderdir"]), "map-%s-%s.png" % (suffix, tag))
                scene.render.filepath = path
                bpy.ops.render.render(write_still=True)
                say("RENDER %s" % path)
    for obj in list(bpy.data.objects):
        if obj.type == "MESH" and obj.name not in ("Perfect_M", "Perfect_F"):
            bpy.data.objects.remove(obj, do_unlink=True)
    bpy.ops.file.pack_all()
    out = os.path.abspath(box["out"])
    os.makedirs(os.path.dirname(out), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=out)
    say("SAVED %s (%.1f MB)" % (out, os.path.getsize(out) / 1048576.0))


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
