"""Photograph the authored glove's texture onto the rebuilt glove by nearest-surface UV sampling.

    blender -b clothes-fit\gloves\dev\r8.blend --python AgentScripts\glove_uv_transfer2.py -- \
        --original clothes-fit/build27.blend --out clothes-fit\gloves/perfect-glove-uv.blend

WHY THIS SETUP. The rebuilt glove lives in the *same* object as the authored one (both are `Swat Gloves_M`,
parented to `Hips`), so both have the same world matrix. Appending the original from build 27 into that file
and copying that matrix onto it means the two meshes are in one space without touching parenting - appending
into a second file lost the armature parent and put the mesh 100x off, which is why an earlier attempt scored
zero hits on every vertex.

WHY NEAREST-SURFACE + BARYCENTRIC, not a bake or a DataTransfer: see the header of `glove_uv_nearest.py`.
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


def source_geometry(obj):
    mesh = obj.data
    matrix = obj.matrix_world
    uv_layer = mesh.uv_layers.active
    points = [matrix @ v.co for v in mesh.vertices]
    triangles, corner_uvs = [], []
    for poly in mesh.polygons:
        indices = list(poly.vertices)
        uvs = [Vector((uv_layer.data[loop].uv[0], uv_layer.data[loop].uv[1], 0.0))
               for loop in poly.loop_indices]
        for k in range(1, len(indices) - 1):
            triangles.append((indices[0], indices[k], indices[k + 1]))
            corner_uvs.append((uvs[0], uvs[k], uvs[k + 1]))
    bvh = BVHTree.FromPolygons([tuple(p) for p in points], triangles, all_triangles=True, epsilon=0.0)
    return points, triangles, corner_uvs, bvh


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
    box = options(argv, {"original": "clothes-fit/build27.blend",
                         "out": "clothes-fit/gloves/perfect-glove-uv.blend",
                         "renderdir": "clothes-fit/gloves/uv", "render": "1"})
    originals = {}
    before = set(bpy.data.objects.keys())
    with bpy.data.libraries.load(os.path.abspath(box["original"]), link=False) as (source, target):
        target.objects = [name for name in source.objects if name in ("Swat Gloves_M", "Swat Gloves_F")]
    for key in bpy.data.objects.keys():
        if key in before or bpy.data.objects[key].type != "MESH":
            continue
        obj = bpy.data.objects[key]
        bpy.context.scene.collection.objects.link(obj)
        obj.name = "Original_" + key.split("_")[-1].split(".")[0]
        originals[obj.name] = obj
    for suffix in ("M", "F"):
        perfect = bpy.data.objects.get("Swat Gloves_" + suffix)
        original = originals.get("Original_" + suffix)
        if perfect is None or original is None:
            say("MISSING perfect=%s original=%s" % (perfect, original))
            continue
        original.matrix_world = perfect.matrix_world.copy()
        original.hide_render = True
        points, triangles, corner_uvs, bvh = source_geometry(original)
        matrix = perfect.matrix_world
        uv_layer = perfect.data.uv_layers.active or perfect.data.uv_layers.new(name="UVMap")
        misses, mapped = 0, []
        for vertex in perfect.data.vertices:
            world = matrix @ vertex.co
            hit = bvh.find_nearest(world, 0.5)
            if hit[0] is None or hit[2] is None or hit[2] >= len(corner_uvs):
                misses += 1
                mapped.append((0.0, 0.0))
                continue
            indices = triangles[hit[2]]
            uvs = corner_uvs[hit[2]]
            a, b, c = (points[i] for i in indices)
            wa, wb, wc = barycentric(hit[0], a, b, c)
            wa, wb, wc = max(0.0, wa), max(0.0, wb), max(0.0, wc)
            total = wa + wb + wc
            if total < 1e-9:
                wa, wb, wc, total = 1.0, 0.0, 0.0, 1.0
            uv = (uvs[0] * wa + uvs[1] * wb + uvs[2] * wc) / total
            mapped.append((uv.x, uv.y))
        for loop in perfect.data.loops:
            uv_layer.data[loop.index].uv = mapped[loop.vertex_index]
        if original.data.materials:
            perfect.data.materials.clear()
            perfect.data.materials.append(original.data.materials[0])
        for poly in perfect.data.polygons:
            poly.material_index = 0
        points_inside = sum(1 for uv in mapped if 0.0 <= uv[0] <= 1.0 and 0.0 <= uv[1] <= 1.0)
        say("UV %s: %d/%d inside 0-1, %d misses, source tris %d"
            % (perfect.name, points_inside, len(mapped), misses, len(triangles)))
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
                if other.type == "MESH" and other.name not in ("Swat Gloves_" + suffix, body):
                    other.hide_render = True
            for yaw, tag in ((0.0, "front"), (85.0, "side")):
                angle = math.radians(yaw + (180.0 if suffix == "F" else 0.0))
                direction = Vector((math.sin(angle), -math.cos(angle), 0.0))
                cam.location = centre + direction * 2.4
                cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
                path = os.path.join(os.path.abspath(box["renderdir"]), "mapped-%s-%s.png" % (suffix, tag))
                scene.render.filepath = path
                bpy.ops.render.render(write_still=True)
                say("RENDER %s" % path)
    for obj in list(bpy.data.objects):
        if obj.type == "MESH" and obj.name not in ("Swat Gloves_M", "Swat Gloves_F"):
            bpy.data.objects.remove(obj, do_unlink=True)
    bpy.ops.file.pack_all()
    out = os.path.abspath(box["out"])
    os.makedirs(os.path.dirname(out), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=out)
    say("SAVED %s (%.1f MB)" % (out, os.path.getsize(out) / 1048576.0))


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
