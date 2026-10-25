"""Write the authored glove's maps into a NEW atlas laid out on the perfect glove's own UVs.

    blender -b clothes-fit\\gloves\\dev\\r8.blend --python AgentScripts\\glove_tex_bake.py -- \
        --source clothes-fit/gloves/dev/texsource.blend --outdir clothes-fit/gloves/tex --size 1024

WHY NOT bpy.ops.object.bake. A selected-to-active bake casts from a cage built on the target's normals and takes
whatever surface it meets first. The authored glove does not hug the rebuilt one (its fingers are 22-91 mm away
after the best rigid pose), so rays either stop short or start behind the surface: three attempts baked 80-90%
black. This does the same job with no cage and no ray direction to get wrong - for every texel of the TARGET's own
atlas it reconstructs the 3D point, finds the nearest point on the authored surface, and copies that surface's
colour through its own UVs.

WHY AN ATLAS RATHER THAN COPIED UVs. The rebuilt glove is coarser than the authored one (596 verts against 995)
and was built from the hand, so a single target face routinely covers two of the source's atlas islands. Copying
per-vertex UVs therefore either smears the texture or, when constrained per face, gives roughly 10x uneven texel
density (measured in the checker render). Sampling into a fresh atlas gives uniform density by construction,
because the density is set by the target's layout instead of by whatever source island a corner happened to land
in.
"""

import math
import os
import sys

import bpy
import numpy as np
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


def append_meshes(path, names):
    before = set(bpy.data.objects.keys())
    with bpy.data.libraries.load(os.path.abspath(path), link=False) as (source, target):
        target.objects = [name for name in source.objects if name in names]
    loaded = [bpy.data.objects[key] for key in bpy.data.objects.keys()
              if key not in before and bpy.data.objects[key].type == "MESH"]
    for obj in loaded:
        bpy.context.scene.collection.objects.link(obj)
    return loaded


def unwrap(obj, margin=0.004):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(66.0), island_margin=margin)
    bpy.ops.object.mode_set(mode="OBJECT")


def source_mesh(obj):
    matrix = obj.matrix_world
    points = [matrix @ v.co for v in obj.data.vertices]
    uv_layer = obj.data.uv_layers.active
    tris, uvs = [], []
    for poly in obj.data.polygons:
        indices = list(poly.vertices)
        corner_uv = [(uv_layer.data[loop].uv[0], uv_layer.data[loop].uv[1])
                     for loop in poly.loop_indices]
        for k in range(1, len(indices) - 1):
            tris.append((indices[0], indices[k], indices[k + 1]))
            uvs.append((corner_uv[0], corner_uv[k], corner_uv[k + 1]))
    bvh = BVHTree.FromPolygons([tuple(p) for p in points], tris, all_triangles=True, epsilon=0.0)
    return np.array([[p.x, p.y, p.z] for p in points]), tris, uvs, bvh


def image_pixels(image):
    width, height = image.size
    buffer = np.empty(width * height * 4, dtype=np.float32)
    image.pixels.foreach_get(buffer)
    return buffer.reshape(height, width, 4)


def find_image(material):
    """The material's image nodes, keyed by which channel they feed (basecolor / roughness / metallic)."""
    found = {}
    if material is None or not material.use_nodes:
        return found
    nodes, links = material.node_tree.nodes, material.node_tree.links
    principled = next((n for n in nodes if n.type == "BSDF_PRINCIPLED"), None)
    for link in links:
        if principled is None or link.to_node != principled or link.from_node.type != "TEX_IMAGE":
            continue
        socket = link.to_socket.name
        key = {"Base Color": "basecolor", "Roughness": "roughness", "Metallic": "metallic"}.get(socket)
        if key and link.from_node.image is not None:
            found[key] = link.from_node.image
    return found


def bilinear(pixels, uv_u, uv_v):
    height, width = pixels.shape[0], pixels.shape[1]
    x = np.clip(uv_u * width - 0.5, 0.0, width - 1.0)
    y = np.clip(uv_v * height - 0.5, 0.0, height - 1.0)
    x0 = np.floor(x).astype(np.int32)
    y0 = np.floor(y).astype(np.int32)
    x1 = np.minimum(x0 + 1, width - 1)
    y1 = np.minimum(y0 + 1, height - 1)
    fx = (x - x0)[:, None]
    fy = (y - y0)[:, None]
    top = pixels[y0, x0] * (1.0 - fx) + pixels[y0, x1] * fx
    bottom = pixels[y1, x0] * (1.0 - fx) + pixels[y1, x1] * fx
    return top * (1.0 - fy) + bottom * fy


def target_surface(obj):
    matrix = obj.matrix_world
    points = [matrix @ v.co for v in obj.data.vertices]
    tris = []
    for poly in obj.data.polygons:
        indices = list(poly.vertices)
        for k in range(1, len(indices) - 1):
            tris.append((indices[0], indices[k], indices[k + 1]))
    bvh = BVHTree.FromPolygons([tuple(p) for p in points], tris, all_triangles=True, epsilon=0.0)
    return garment_fit.BodySurface(points, tris, bvh)


def conform_source(source, surface, standoff, iterations, max_move):
    """Pull the authored glove onto the rebuilt one so the sampling correspondence is close to isometric.

    Without this the nearest-point correspondence runs across a 22-91 mm gap between two differently
    proportioned hands, and the texture arrives streaked along the direction of the mismatch.
    """
    matrix = source.matrix_world
    points = [matrix @ v.co for v in source.data.vertices]
    tris = []
    for poly in source.data.polygons:
        indices = list(poly.vertices)
        for k in range(1, len(indices) - 1):
            tris.append((indices[0], indices[k], indices[k + 1]))
    conformed, stats = garment_fit.conform(
        points, tris, surface, standoff=standoff, iterations=iterations, stiffness=0.95,
        smooth_passes=4, relax_passes=4, relax_strength=0.45, boundary_scale=0.6, near_limit=0.16,
        chord_passes=2, chord_gain=0.6, fold_gain=0.3, max_move=max_move)
    inverse = matrix.inverted()
    for vertex, point in zip(source.data.vertices, conformed):
        vertex.co = inverse @ point
    source.data.update()
    residuals = sorted(surface.bvh.find_nearest(point)[3] for point in conformed)
    say("CONFORMED %s projected=%d worst_move=%.3f gap p50=%.4f p95=%.4f max=%.4f m"
        % (source.name, stats["projected"], stats["worst_move"],
           residuals[len(residuals) // 2], residuals[int(len(residuals) * 0.95)], residuals[-1]))
    return stats


def bake_target(target, source_points, source_tris, source_uvs, source_bvh, channels, size, margin=8):
    """For every texel of the target's UV layout, copy the authored colour at the nearest authored surface point."""
    uv_layer = target.data.uv_layers.active
    matrix = target.matrix_world
    world = [matrix @ v.co for v in target.data.vertices]
    out = {key: np.zeros((size, size, 4), dtype=np.float32) for key in channels}
    for key in channels:
        out[key][..., 3] = 1.0
    filled = np.zeros((size, size), dtype=bool)
    texels = 0
    misses = 0
    for poly in target.data.polygons:
        indices = list(poly.vertices)
        corner_uv = [uv_layer.data[loop].uv for loop in poly.loop_indices]
        for k in range(1, len(indices) - 1):
            tri = (indices[0], indices[k], indices[k + 1])
            uvs = (corner_uv[0], corner_uv[k], corner_uv[k + 1])
            p = np.array([[world[i].x, world[i].y, world[i].z] for i in tri])
            uv = np.array([[uvs[0][0], uvs[0][1]], [uvs[1][0], uvs[1][1]], [uvs[2][0], uvs[2][1]]])
            x0 = max(0, int(math.floor(min(uv[0][0], uv[1][0], uv[2][0]) * size)) - 1)
            x1 = min(size - 1, int(math.ceil(max(uv[0][0], uv[1][0], uv[2][0]) * size)) + 1)
            y0 = max(0, int(math.floor(min(uv[0][1], uv[1][1], uv[2][1]) * size)) - 1)
            y1 = min(size - 1, int(math.ceil(max(uv[0][1], uv[1][1], uv[2][1]) * size)) + 1)
            if x1 < x0 or y1 < y0:
                continue
            xs, ys = np.meshgrid(np.arange(x0, x1 + 1), np.arange(y0, y1 + 1))
            px = (xs.ravel() + 0.5) / size
            py = (ys.ravel() + 0.5) / size
            e1 = uv[1] - uv[0]
            e2 = uv[2] - uv[0]
            determinant = e1[0] * e2[1] - e1[1] * e2[0]
            if abs(determinant) < 1e-20:
                continue
            d = np.stack([px - uv[0][0], py - uv[0][1]], axis=1)
            wb = (d[:, 0] * e2[1] - d[:, 1] * e2[0]) / determinant
            wc = (e1[0] * d[:, 1] - e1[1] * d[:, 0]) / determinant
            wa = 1.0 - wb - wc
            inside = (wa >= -1e-6) & (wb >= -1e-6) & (wc >= -1e-6)
            if not inside.any():
                continue
            texels += int(inside.sum())
            points = (wa[inside, None] * p[0] + wb[inside, None] * p[1] + wc[inside, None] * p[2])
            flat = xs.ravel()[inside] + ys.ravel()[inside] * size
            samples = {key: [] for key in channels}
            for point in points:
                hit = source_bvh.find_nearest((point[0], point[1], point[2]), 0.2)
                if hit[0] is None or hit[2] is None:
                    misses += 1
                    for key in channels:
                        samples[key].append((0.0, 0.0, 0.0, 0.0))
                    continue
                tri_indices = source_tris[hit[2]]
                tri_uvs = source_uvs[hit[2]]
                a, b, c = (source_points[i] for i in tri_indices)
                hit_point = np.array([hit[0][0], hit[0][1], hit[0][2]])
                v0, v1, v2 = b - a, c - a, hit_point - a
                d00, d01, d11 = v0 @ v0, v0 @ v1, v1 @ v1
                d20, d21 = v2 @ v0, v2 @ v1
                denom = d00 * d11 - d01 * d01
                if abs(denom) < 1e-20:
                    bw0, bw1, bw2 = 1.0, 0.0, 0.0
                else:
                    bw1 = (d11 * d20 - d01 * d21) / denom
                    bw2 = (d00 * d21 - d01 * d20) / denom
                    bw0 = 1.0 - bw1 - bw2
                bw0, bw1, bw2 = max(0.0, bw0), max(0.0, bw1), max(0.0, bw2)
                total = bw0 + bw1 + bw2
                if total < 1e-9:
                    bw0, bw1, bw2, total = 1.0, 0.0, 0.0, 1.0
                su = (tri_uvs[0][0] * bw0 + tri_uvs[1][0] * bw1 + tri_uvs[2][0] * bw2) / total
                sv = (tri_uvs[0][1] * bw0 + tri_uvs[1][1] * bw1 + tri_uvs[2][1] * bw2) / total
                for key, channel in channels.items():
                    samples[key].append((su, sv, 0.0, 0.0))
            for key in channels:
                uv_arrays = np.array(samples[key], dtype=np.float32)
                if len(uv_arrays) == 0:
                    continue
                values = bilinear(channels[key], uv_arrays[:, 0], uv_arrays[:, 1])
                flat_values = out[key].reshape(-1, 4)
                flat_values[flat] = values
                out[key] = flat_values.reshape(size, size, 4)
            flat_filled = filled.reshape(-1)
            flat_filled[flat] = True
            filled = flat_filled.reshape(size, size)
    say("BAKE texels=%d misses=%d coverage=%.1f%%" % (texels, misses, 100.0 * filled.sum() / filled.size))
    return out, filled


def dilate(colour, filled, passes):
    """Pad each island outward, so a mip level never averages in the cleared background."""
    for _ in range(passes):
        grown = filled.copy()
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            shifted = np.roll(np.roll(colour, dy, axis=0), dx, axis=1)
            shifted_mask = np.roll(np.roll(filled, dy, axis=0), dx, axis=1)
            take = (~grown) & shifted_mask
            colour[take] = shifted[take]
            grown |= take
        filled = grown
    return colour


def build_material(name, images):
    material = bpy.data.materials.new(name)
    material.use_nodes = True
    nodes, links = material.node_tree.nodes, material.node_tree.links
    principled = nodes["Principled BSDF"]
    for key, socket in (("basecolor", "Base Color"), ("roughness", "Roughness"), ("metallic", "Metallic")):
        if key not in images:
            continue
        tex = nodes.new("ShaderNodeTexImage")
        tex.name = key
        tex.image = images[key]
        links.new(tex.outputs["Color"], principled.inputs[socket])
    return material


def add_studio(scene):
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 48
    scene.cycles.use_denoising = False
    scene.render.resolution_x = 760
    scene.render.resolution_y = 1150
    scene.view_settings.view_transform = "Standard"
    world = bpy.data.worlds.new("tex_world")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.18, 0.19, 0.21, 1.0)
    scene.world = world
    for label, energy, rotation in (("key", 3.5, (56.0, 0.0, 34.0)), ("fill", 1.6, (74.0, 0.0, -116.0)),
                                    ("rim", 2.0, (110.0, 0.0, 196.0))):
        data = bpy.data.lights.new(label, type="SUN")
        data.energy = energy
        data.angle = 0.16
        light = bpy.data.objects.new(label, data)
        light.rotation_euler = tuple(math.radians(v) for v in rotation)
        scene.collection.objects.link(light)
    camera = bpy.data.cameras.new("cam")
    camera.type = "ORTHO"
    camera.ortho_scale = 0.36
    cam = bpy.data.objects.new("cam", camera)
    scene.collection.objects.link(cam)
    scene.camera = cam
    return cam


def main(argv):
    box = options(argv, {"source": "clothes-fit/gloves/dev/texsource.blend",
                         "outdir": "clothes-fit/gloves/tex", "size": "1024",
                         "suffixes": "M,F", "render": "1", "margin": "10",
                         "conform": "1", "standoff": "0.002", "iterations": "16", "maxmove": "0.12"})
    outdir = os.path.abspath(box["outdir"])
    os.makedirs(outdir, exist_ok=True)
    size = int(box["size"])
    sources = {}
    for obj in append_meshes(box["source"], {"Swat Gloves_M", "Swat Gloves_F"}):
        sources[obj.name.split(".")[0]] = obj
    say("SOURCE %s" % ", ".join(o.name for o in sources.values()))

    rendered = []
    for suffix in [s.strip() for s in box["suffixes"].split(",") if s.strip()]:
        target = bpy.data.objects.get("Swat Gloves_" + suffix)
        source = sources.get("Swat Gloves_" + suffix)
        if target is None or source is None:
            say("SKIP %s" % suffix)
            continue
        # keep the delivered layout: only unwrap when the mesh has none, or the baked atlas would no longer
        # line up with the paint template that was handed over
        if target.data.uv_layers.active is None:
            unwrap(target)
        if box["conform"] == "1":
            source.matrix_world = target.matrix_world.copy()
            conform_source(source, target_surface(target), float(box["standoff"]),
                           int(box["iterations"]), float(box["maxmove"]))
        points, tris, uvs, bvh = source_mesh(source)
        material = source.data.materials[0] if source.data.materials else None
        found = find_image(material)
        channels = {}
        for key, image in found.items():
            say("SOURCE map %s <- %s size=%s packed=%s"
                % (key, image.name, tuple(image.size), image.packed_file is not None or image.has_data))
            channels[key] = image_pixels(image)
        if not channels:
            say("SKIP %s: no source maps on %s" % (suffix, material.name if material else None))
            continue
        baked, filled = bake_target(target, points, tris, uvs, bvh, channels, size,
                                    margin=int(box["margin"]))
        images = {}
        for key, colour in baked.items():
            colour = dilate(colour, filled, int(box["margin"]))
            image = bpy.data.images.new("Swat_Gloves_%s_%s" % (key, suffix), size, size, alpha=False)
            image.colorspace_settings.name = "sRGB" if key == "basecolor" else "Non-Color"
            image.pixels.foreach_set(colour.ravel())
            path = os.path.join(outdir, "Swat_Gloves_%s_%s.png" % (key, suffix))
            image.filepath_raw = path
            image.file_format = "PNG"
            image.save()
            image.pack()
            say("MAP %s %s -> %s" % (suffix, key, path))
            images[key] = image
        target.data.materials.clear()
        target.data.materials.append(build_material("Swat Gloves_Atlas_" + suffix, images))
        for poly in target.data.polygons:
            poly.material_index = 0
        rendered.append(suffix)
        source.hide_render = True

    if box["render"] == "1" and rendered:
        from mathutils import Vector
        scene = bpy.context.scene
        cam = add_studio(scene)
        for suffix in rendered:
            centre = Vector((0.63, 0.03, 1.19)) if suffix == "M" else Vector((2.37, 0.03, 1.18))
            body = "UMA_Human_Male" if suffix == "M" else "UMA_Human_Female"
            for other in bpy.data.objects:
                if other.type == "MESH":
                    other.hide_render = other.name not in ("Swat Gloves_" + suffix, body)
            for yaw, tag in ((0.0, "front"), (85.0, "side"), (150.0, "back")):
                angle = math.radians(yaw + (180.0 if suffix == "F" else 0.0))
                direction = Vector((math.sin(angle), -math.cos(angle), 0.0))
                cam.location = centre + direction * 2.4
                cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
                tag_path = os.path.join(outdir, "atlas-%s-%s.png" % (suffix, tag))
                scene.render.filepath = tag_path
                bpy.ops.render.render(write_still=True)
                say("RENDER %s" % tag_path)

    for obj in list(bpy.data.objects):
        if obj.type == "MESH" and obj.name not in ("Swat Gloves_M", "Swat Gloves_F"):
            bpy.data.objects.remove(obj, do_unlink=True)
    out = os.path.abspath(os.path.join("clothes-fit", "gloves", "perfect-glove-atlas.blend"))
    bpy.ops.wm.save_as_mainfile(filepath=out)
    say("SAVED %s (%.1f MB)" % (out, os.path.getsize(out) / 1048576.0))


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)


