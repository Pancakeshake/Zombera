"""Deliver ONE body's glove pair: mesh + UVs + a paint template, and a render proving they line up.

    blender -b clothes-fit\\gloves\\perfect-glove-unwrapped.blend --python AgentScripts\\glove_deliver.py -- \
        --outdir clothes-fit/gloves/deliver --size 2048

The per-race cut matters: the unwrapped blend holds BOTH pairs (male and female), and the female hands sit 1.8 m
away in X, so an FBX exported from it contains four gloves on two bodies. Each file here holds one pair.

The template is rasterised from the UVs the same way a painter's texture will be sampled, and the render at the
end uses the template AS the base colour - so an alignment error between template and UVs shows up as islands
painted in the wrong place instead of hiding until the first texture is applied.
"""

import math
import os
import sys

import bpy
import numpy as np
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


def rasterize_template(obj, size, path):
    """Fill every UV island so the canvas is paintable: islands light, background dark, edges outlined.

    Filling rather than leaving the canvas blank matters because a blank (black) pixel inside the island range
    is what makes a freshly imported garment render black in the places nobody painted yet.
    """
    uv_layer = obj.data.uv_layers.active
    canvas = np.full((size, size, 4), 0.16, dtype=np.float32)
    canvas[..., 3] = 1.0
    inside_total = 0
    edges = []
    for poly in obj.data.polygons:
        loops = list(poly.loop_indices)
        uv = [(uv_layer.data[loop].uv[0], uv_layer.data[loop].uv[1]) for loop in loops]
        for k in range(1, len(uv) - 1):
            tri = (uv[0], uv[k], uv[k + 1])
            xs = [point[0] for point in tri]
            ys = [point[1] for point in tri]
            x0 = max(0, int(math.floor(min(xs) * size)) - 1)
            x1 = min(size - 1, int(math.ceil(max(xs) * size)) + 1)
            y0 = max(0, int(math.floor(min(ys) * size)) - 1)
            y1 = min(size - 1, int(math.ceil(max(ys) * size)) + 1)
            if x1 < x0 or y1 < y0:
                continue
            grid_x, grid_y = np.meshgrid(np.arange(x0, x1 + 1), np.arange(y0, y1 + 1))
            px = (grid_x.ravel() + 0.5) / size
            py = (grid_y.ravel() + 0.5) / size
            a = np.array(tri[0])
            e1 = np.array(tri[1]) - a
            e2 = np.array(tri[2]) - a
            determinant = e1[0] * e2[1] - e1[1] * e2[0]
            if abs(determinant) < 1e-20:
                continue
            d = np.stack([px - a[0], py - a[1]], axis=1)
            wb = (d[:, 0] * e2[1] - d[:, 1] * e2[0]) / determinant
            wc = (e1[0] * d[:, 1] - e1[1] * d[:, 0]) / determinant
            wa = 1.0 - wb - wc
            inside = (wa >= -1e-6) & (wb >= -1e-6) & (wc >= -1e-6)
            if not inside.any():
                continue
            inside_total += int(inside.sum())
            canvas[grid_y.ravel()[inside], grid_x.ravel()[inside], :3] = (0.72, 0.72, 0.72)
        for k in range(len(uv)):
            edges.append((uv[k], uv[(k + 1) % len(uv)]))
    for start, end in edges:
        steps = int(max(abs(end[0] - start[0]), abs(end[1] - start[1])) * size) + 2
        xs = np.clip((np.linspace(start[0], end[0], steps) * size).astype(np.int32), 0, size - 1)
        ys = np.clip((np.linspace(start[1], end[1], steps) * size).astype(np.int32), 0, size - 1)
        canvas[ys, xs, :3] = 0.05
    image = bpy.data.images.new("Swat_Gloves_template_%d" % size, size, size, alpha=False)
    image.colorspace_settings.name = "sRGB"
    image.pixels.foreach_set(canvas.ravel())
    image.filepath_raw = path
    image.file_format = "PNG"
    image.save()
    image.pack()
    return image, 100.0 * inside_total / (size * size)


def add_studio(scene):
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 40
    scene.cycles.use_denoising = False
    scene.render.resolution_x = 760
    scene.render.resolution_y = 1150
    scene.view_settings.view_transform = "Standard"
    world = bpy.data.worlds.new("deliver_world")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.18, 0.19, 0.21, 1.0)
    scene.world = world
    for label, energy, rotation in (("key", 3.2, (56.0, 0.0, 34.0)), ("fill", 1.5, (74.0, 0.0, -116.0)),
                                    ("rim", 1.8, (110.0, 0.0, 196.0))):
        data = bpy.data.lights.new(label, type="SUN")
        data.energy = energy
        data.angle = 0.16
        light = bpy.data.objects.new(label, data)
        light.rotation_euler = tuple(math.radians(v) for v in rotation)
        scene.collection.objects.link(light)
    camera = bpy.data.cameras.new("cam")
    camera.type = "ORTHO"
    camera.ortho_scale = 0.34
    cam = bpy.data.objects.new("cam", camera)
    scene.collection.objects.link(cam)
    scene.camera = cam
    return cam


def main(argv):
    box = options(argv, {"outdir": "clothes-fit/gloves/deliver", "size": "2048", "suffixes": "M,F"})
    outdir = os.path.abspath(box["outdir"])
    os.makedirs(outdir, exist_ok=True)
    size = int(box["size"])
    original = bpy.data.filepath

    for index, suffix in enumerate([s.strip() for s in box["suffixes"].split(",") if s.strip()]):
        # the deliverable strip removes every other object, so each body starts from a freshly loaded file
        if index > 0:
            bpy.ops.wm.open_mainfile(filepath=original)
        scene = bpy.context.scene
        cam = add_studio(scene)
        glove = bpy.data.objects.get("Swat Gloves_" + suffix)
        body = bpy.data.objects.get("UMA_Human_Male" if suffix == "M" else "UMA_Human_Female")
        if glove is None:
            say("SKIP %s" % suffix)
            continue
        template_path = os.path.join(outdir, "Swat_Gloves_%s_template_%d.png" % (suffix, size))
        image, fill = rasterize_template(glove, size, template_path)
        say("TEMPLATE %s fill=%.1f%% -> %s" % (suffix, fill, template_path))
        material = bpy.data.materials.new("Swat Gloves_" + suffix)
        material.use_nodes = True
        nodes, links = material.node_tree.nodes, material.node_tree.links
        tex = nodes.new("ShaderNodeTexImage")
        tex.image = image
        links.new(tex.outputs["Color"], nodes["Principled BSDF"].inputs["Base Color"])
        nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.55
        glove.data.materials.clear()
        glove.data.materials.append(material)
        for poly in glove.data.polygons:
            poly.material_index = 0

        if body is not None:
            for other in bpy.data.objects:
                if other.type == "MESH":
                    other.hide_render = other.name not in (glove.name, body.name)
            centre = Vector((0.63, 0.03, 1.19)) if suffix == "M" else Vector((2.37, 0.03, 1.18))
            for yaw, tag in ((85.0, "side"), (150.0, "back")):
                angle = math.radians(yaw + (180.0 if suffix == "F" else 0.0))
                direction = Vector((math.sin(angle), -math.cos(angle), 0.0))
                cam.location = centre + direction * 2.4
                cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
                path = os.path.join(outdir, "template-on-body-%s-%s.png" % (suffix, tag))
                scene.render.filepath = path
                bpy.ops.render.render(write_still=True)
                say("RENDER %s" % path)

        # one file per body: strip everything but this pair, then purge the orphans (the blend is 300 MB mostly
        # because of other garments' packed UMA textures, none of which belong in a glove deliverable)
        for obj in list(bpy.data.objects):
            if obj is not glove:
                bpy.data.objects.remove(obj, do_unlink=True)
        for _ in range(4):
            bpy.ops.outliner.orphans_purge(do_local_ids=True, do_linked_ids=True, do_recursive=True)
        # the leftover UMA atlas images still report users=1 after a purge (they are held by node trees, not by
        # objects), so drop everything that is not this deliverable's template by name
        keep = {"Swat_Gloves_template_%d" % size, "Render Result", "Viewer Node"}
        for image in list(bpy.data.images):
            if image.name not in keep:
                bpy.data.images.remove(image)

        bpy.ops.object.select_all(action="DESELECT")
        glove.select_set(True)
        bpy.context.view_layer.objects.active = glove
        fbx = os.path.join(outdir, "Swat Gloves_%s.fbx" % suffix)
        bpy.ops.export_scene.fbx(filepath=fbx, use_selection=True, object_types={"MESH"},
                                 mesh_smooth_type="FACE", use_mesh_modifiers=True)
        say("EXPORTED %s (%.2f MB, %d verts, %d faces)"
            % (fbx, os.path.getsize(fbx) / 1048576.0, len(glove.data.vertices), len(glove.data.polygons)))
        blend = os.path.join(outdir, "Swat Gloves_%s.blend" % suffix)
        bpy.ops.wm.save_as_mainfile(filepath=blend, copy=True)
        say("SAVED %s (%.2f MB, objects=%d, images=%d)"
            % (blend, os.path.getsize(blend) / 1048576.0, len(bpy.data.objects), len(bpy.data.images)))


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)

