"""Conform the AUTHORED glove onto the rebuilt glove, keep its UVs, then map that UV layout across.

    blender -b clothes-fit\gloves\dev\r8.blend --python AgentScripts\glove_uv_conform.py -- \
        --original clothes-fit/build27.blend --out clothes-fit/gloves/perfect-glove-uv.blend

WHY CONFORM THE SOURCE FIRST. Nearest-surface UV sampling stretches in proportion to the distance and shape
difference between the two meshes. The authored glove sits 1-5 cm outside the rebuilt one and has different
proportions, so the transfer smeared along the fingers. Conforming the authored glove ONTO the rebuilt
surface first leaves its UVs untouched while bringing every point within ~2 mm, so the sampling becomes close
to an isometry and the texture lands with very little distortion.
"""

import math
import os
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "scripts", "blender"))
import garment_fit  # noqa: E402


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


def world_points(obj):
    matrix = obj.matrix_world
    return [matrix @ v.co for v in obj.data.vertices]


def triangulate(polys):
    tris = []
    for poly in polys:
        indices = list(poly.vertices)
        for k in range(1, len(indices) - 1):
            tris.append((indices[0], indices[k], indices[k + 1]))
    return tris


def surface_of(obj):
    points = world_points(obj)
    tris = triangulate(obj.data.polygons)
    bvh = BVHTree.FromPolygons([tuple(p) for p in points], tris, all_triangles=True, epsilon=0.0)
    return garment_fit.BodySurface(points, tris, bvh), points, tris


def source_geometry(obj):
    points = world_points(obj)
    uv_layer = obj.data.uv_layers.active
    triangles, corner_uvs = [], []
    for poly in obj.data.polygons:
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


def percentile(values, q):
    if not values:
        return 0.0
    ordered = sorted(values)
    index = min(len(ordered) - 1, max(0, int(round(q * (len(ordered) - 1)))))
    return ordered[index]


def edge_densities(obj, min_len=0.0005):
    """UV length per 3D length for every face edge longer than min_len, plus the per-face maximum ratio.

    Area-based density explodes on sliver faces (the authored glove already measures max=157868 on its own
    faces purely from degenerate geometry), so distortion is measured on EDGE LENGTH instead: a face whose
    corners landed in two different atlas islands has one grossly over-long UV edge, while a sliver still has
    sane edge lengths. Edges shorter than 0.5 mm are skipped, because there the ratio is precision noise.
    """
    uv_layer = obj.data.uv_layers.active
    matrix = obj.matrix_world
    world = [matrix @ v.co for v in obj.data.vertices]
    per_edge, per_face = [], {}
    for poly in obj.data.polygons:
        loops = list(poly.loop_indices)
        verts = list(poly.vertices)
        for k in range(len(loops)):
            l0, l1 = loops[k], loops[(k + 1) % len(loops)]
            v0, v1 = verts[k], verts[(k + 1) % len(verts)]
            length = (world[v1] - world[v0]).length
            if length < min_len:
                continue
            u0 = uv_layer.data[l0].uv
            u1 = uv_layer.data[l1].uv
            density = math.hypot(u1[0] - u0[0], u1[1] - u0[1]) / length
            per_edge.append(density)
            per_face[poly.index] = max(per_face.get(poly.index, 0.0), density)
    median = percentile(per_edge, 0.5)
    return per_edge, per_face, median


def uv_distortion(obj):
    """Texel density spread, normalised to the median. 1.0 means uniform texel density."""
    per_edge, _per_face, median = edge_densities(obj)
    if not per_edge or median <= 0.0:
        return "empty"
    ratios = sorted(d / median for d in per_edge)
    off = sum(1 for r in ratios if r < 0.5 or r > 2.0)
    return ("p05=%.2f p95=%.2f max=%.2f off2x=%.1f%% edges=%d"
            % (percentile(ratios, 0.05), percentile(ratios, 0.95), ratios[-1],
               100.0 * off / len(ratios), len(ratios)))


def repair_island_jumps(obj, bvh, source, tolerance=2.5):
    """Re-map faces whose corners landed on different UV islands of the source.

    The body of the transfer samples the source PER VERTEX, so two corners of one target face can snap to
    different source islands; the face then spans atlas space and the texture smears. Re-sampling such a face
    from the ONE source triangle nearest its centroid, with each corner's barycentric coordinates clamped
    inside that triangle, keeps the whole face inside a single island at the cost of a slightly squashed face.
    """
    source_points, triangles, corner_uvs, _bvh = source
    uv_layer = obj.data.uv_layers.active
    matrix = obj.matrix_world
    world = [matrix @ v.co for v in obj.data.vertices]
    _per_edge, per_face, median = edge_densities(obj)
    repaired = 0
    if median <= 0.0:
        return 0
    for poly in obj.data.polygons:
        score = per_face.get(poly.index, 0.0) / median
        if score <= tolerance:
            continue
        corners = [world[i] for i in poly.vertices]
        centre = sum(corners, corners[0] * 0.0) / len(corners)
        hit = bvh.find_nearest(centre, 0.2)
        if hit[0] is None or hit[2] is None or hit[2] >= len(triangles):
            continue
        indices = triangles[hit[2]]
        uvs = corner_uvs[hit[2]]
        a, b, c = (source_points[i] for i in indices)
        for loop, corner in zip(poly.loop_indices, corners):
            wa, wb, wc = barycentric(corner, a, b, c)
            wa, wb, wc = max(0.0, wa), max(0.0, wb), max(0.0, wc)
            total = wa + wb + wc
            if total < 1e-9:
                wa, wb, wc, total = 1.0, 0.0, 0.0, 1.0
            uv = (uvs[0] * wa + uvs[1] * wb + uvs[2] * wc) / total
            uv_layer.data[loop].uv = (uv.x, uv.y)
        repaired += 1
    return repaired


def subdivide(obj, cuts):
    """Split every edge, so per-vertex UV sampling has more, smaller faces to work with.

    The rebuilt glove is coarser than the authored one (596 verts against 995) and was built from the hand, so a
    single target face can cover two of the source's atlas islands. One level of subdivision quarters that error
    without moving the surface: the new vertices sit on the existing faces.
    """
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.subdivide(number_cuts=cuts, smoothness=0.0)
    bpy.ops.object.mode_set(mode="OBJECT")
    say("SUBDIVIDED %s verts=%d faces=%d" % (obj.name, len(obj.data.vertices), len(obj.data.polygons)))


def main(argv):
    box = options(argv, {"original": "clothes-fit/build27.blend",
                         "out": "clothes-fit/gloves/perfect-glove-uv.blend",
                         "renderdir": "clothes-fit/gloves/uv", "render": "1",
                         "standoff": "0.002", "tolerance": "2.5", "subdivide": "0"})
    before = set(bpy.data.objects.keys())
    with bpy.data.libraries.load(os.path.abspath(box["original"]), link=False) as (source, target):
        target.objects = [name for name in source.objects if name in ("Swat Gloves_M", "Swat Gloves_F")]
    originals = {}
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
        if int(box["subdivide"]) > 0:
            subdivide(perfect, int(box["subdivide"]))
        original.matrix_world = perfect.matrix_world.copy()
        original.hide_render = True
        surface, _sp, _st = surface_of(perfect)
        source_points = world_points(original)
        source_tris = triangulate(original.data.polygons)
        conformed, stats = garment_fit.conform(
            source_points, source_tris, surface, standoff=float(box["standoff"]),
            iterations=10, stiffness=0.95, smooth_passes=4, relax_passes=4, relax_strength=0.45,
            boundary_scale=0.6, near_limit=0.16, chord_passes=2, chord_gain=0.6, fold_gain=0.3,
            max_move=0.02)
        inverse = original.matrix_world.inverted()
        for vertex, point in zip(original.data.vertices, conformed):
            vertex.co = inverse @ point
        original.data.update()
        say("CONFORMED %s: projected=%d worst=%.4f m" % (original.name, stats["projected"], stats["worst_move"]))

        points, triangles, corner_uvs, bvh = source_geometry(original)
        matrix = perfect.matrix_world
        uv_layer = perfect.data.uv_layers.active or perfect.data.uv_layers.new(name="UVMap")
        misses, mapped = 0, []
        for vertex in perfect.data.vertices:
            world = matrix @ vertex.co
            hit = bvh.find_nearest(world, 0.2)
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
        say("UV %s: %d misses, nearest-vertex uv_distortion=%s"
            % (perfect.name, misses, uv_distortion(perfect)))
        repaired = repair_island_jumps(perfect, bvh, (points, triangles, corner_uvs, bvh),
                                       tolerance=float(box["tolerance"]))
        say("UV %s: repaired %d island-jump faces, uv_distortion=%s"
            % (perfect.name, repaired, uv_distortion(perfect)))
        if original.data.materials:
            perfect.data.materials.clear()
            perfect.data.materials.append(original.data.materials[0])
        for poly in perfect.data.polygons:
            poly.material_index = 0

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
            keep = ("Swat Gloves_" + suffix, body)
            visible = []
            for other in bpy.data.objects:
                if other.type != "MESH":
                    continue
                # UNHIDE as well as hide: the other race's glove was hidden by the previous pass, and a loop
                # that only ever sets hide_render=True rendered the female view as empty grey.
                other.hide_render = other.name not in keep
                if not other.hide_render:
                    visible.append(other.name)
            say("RENDER-VISIBLE %s: %s" % (suffix, ", ".join(visible) or "nothing"))
            for yaw, tag in ((0.0, "front"), (85.0, "side")):
                angle = math.radians(yaw + (180.0 if suffix == "F" else 0.0))
                direction = Vector((math.sin(angle), -math.cos(angle), 0.0))
                cam.location = centre + direction * 2.4
                cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
                path = os.path.join(os.path.abspath(box["renderdir"]), "conformed-%s-%s.png" % (suffix, tag))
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

