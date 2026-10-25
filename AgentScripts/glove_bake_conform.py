"""Bake the authored glove's maps onto the rebuilt glove's own clean UV layout.

    blender -b clothes-fit\\gloves\\dev\\r8.blend --python AgentScripts\\glove_bake_conform.py -- \
        --source clothes-fit/gloves/dev/texsource.blend --outdir clothes-fit/gloves/baked2 --size 2048

WHY THE SOURCE IS CONFORMED FIRST. A selected-to-active bake casts from a cage built on the TARGET's normals and
takes the first surface it meets. The authored glove does not hug the rebuilt one: after the best rigid pose its
fingers are 22-91 mm from the rebuilt glove's, so a cage large enough to clear every gap is *outside* the source
in the tight places and the ray starts behind the surface it was meant to hit - which bakes black. Conforming the
source onto the target (2 mm standoff, UVs untouched) makes the gap uniform, so a 2 mm cage and a 20 mm ray
distance hit the authored surface everywhere.

WHY A BAKE AT ALL. Copying UV coordinates from the source smears: the target is a coarser mesh (596 verts against
995) built from the hand, so one target face routinely spans two of the source's atlas islands, and the corners
then land in unrelated parts of the texture. Measured on the copied-UV version: half the faces needed re-mapping
by hand and the checker view showed roughly 10x uneven texel density. A bake gives the target its own island
layout (no face crosses an island) and reads the source's colour through the geometry instead.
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


def append_meshes(path, names):
    before = set(bpy.data.objects.keys())
    with bpy.data.libraries.load(os.path.abspath(path), link=False) as (source, target):
        target.objects = [name for name in source.objects if name in names]
    loaded = [bpy.data.objects[key] for key in bpy.data.objects.keys()
              if key not in before and bpy.data.objects[key].type == "MESH"]
    for obj in loaded:
        bpy.context.scene.collection.objects.link(obj)
    return loaded


def triangulate(polys):
    tris = []
    for poly in polys:
        indices = list(poly.vertices)
        for k in range(1, len(indices) - 1):
            tris.append((indices[0], indices[k], indices[k + 1]))
    return tris


def surface_of(obj):
    matrix = obj.matrix_world
    points = [matrix @ v.co for v in obj.data.vertices]
    bvh = BVHTree.FromPolygons([tuple(p) for p in points], triangulate(obj.data.polygons),
                               all_triangles=True, epsilon=0.0)
    return garment_fit.BodySurface(points, triangulate(obj.data.polygons), bvh)


def hand_normals(obj, body_name):
    """World-space hand face normals, for the winding test. Returns (bvh, normals, tri_face)."""
    body = bpy.data.objects[body_name]
    matrix = body.matrix_world
    points = [matrix @ v.co for v in body.data.vertices]
    tris, tri_face = [], []
    for poly in body.data.polygons:
        indices = list(poly.vertices)
        for k in range(1, len(indices) - 1):
            tris.append((indices[0], indices[k], indices[k + 1]))
            tri_face.append(poly.index)
    bvh = BVHTree.FromPolygons([tuple(p) for p in points], tris, all_triangles=True, epsilon=0.0)
    normals = [(matrix.to_3x3() @ poly.normal).normalized() for poly in body.data.polygons]
    return bvh, normals, tri_face


def fix_winding(obj, body_name):
    """Flip the few faces whose normal opposes the hand face under them.

    The rebuilt glove is offset along the hand's normals, so a correct face points the same way as the hand.
    Measured on r8: 12 of 1168 male and 10 of 1162 female faces disagree - small, but a bake turns each one into
    a hole because its rays fire into the hand.
    """
    bvh, normals, tri_face = hand_normals(obj, body_name)
    matrix = obj.matrix_world
    flips = []
    for poly in obj.data.polygons:
        hit = bvh.find_nearest(matrix @ poly.center, 0.05)
        if hit[0] is None or hit[2] is None:
            continue
        if (matrix.to_3x3() @ poly.normal).normalized().dot(normals[tri_face[hit[2]]]) < 0.0:
            flips.append(poly.index)
    for index in flips:
        obj.data.polygons[index].flip()
    obj.data.update()
    return len(flips)


def unwrap(obj, margin=0.004):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(66.0), island_margin=margin)
    bpy.ops.object.mode_set(mode="OBJECT")


def bake_map(scene, target, source, image, kind):
    node = target.active_material.node_tree.nodes.get("BAKE_TARGET")
    node.image = image
    target.active_material.node_tree.nodes.active = node
    bpy.ops.object.select_all(action="DESELECT")
    target.select_set(True)
    source.select_set(True)
    bpy.context.view_layer.objects.active = target
    if kind == "basecolor":
        scene.render.bake.use_pass_direct = False
        scene.render.bake.use_pass_indirect = False
        scene.render.bake.use_pass_color = True
        bpy.ops.object.bake(type="DIFFUSE")
    elif kind == "normal":
        bpy.ops.object.bake(type="NORMAL", normal_space="TANGENT")
    elif kind == "roughness":
        bpy.ops.object.bake(type="ROUGHNESS")
    elif kind == "metallic":
        bpy.ops.object.bake(type="EMIT")


def emission_trick(source):
    """Route the metallic texture through an Emission shader so EMIT bakes metalness, then hand back a restore."""
    materials, restores = [], []
    for slot in source.data.materials:
        if slot is None or not slot.use_nodes:
            continue
        nodes, links = slot.node_tree.nodes, slot.node_tree.links
        output = next((n for n in nodes if n.type == "OUTPUT_MATERIAL"), None)
        principled = next((n for n in nodes if n.type == "BSDF_PRINCIPLED"), None)
        if output is None or principled is None:
            continue
        metal_link = None
        for link in links:
            if link.to_node == principled and link.to_socket.name == "Metallic":
                metal_link = link.from_socket
        emission = nodes.new("ShaderNodeEmission")
        if metal_link is not None:
            links.new(metal_link, emission.inputs["Color"])
        else:
            emission.inputs["Color"].default_value = (0.0, 0.0, 0.0, 1.0)
        links.new(emission.outputs["Emission"], output.inputs["Surface"])
        materials.append((slot, output, principled, emission))
        restores.append((slot, output, principled, emission, metal_link))
    return restores


def restore_emission(restores):
    for slot, output, principled, emission, metal_link in restores:
        nodes, links = slot.node_tree.nodes, slot.node_tree.links
        links.new(principled.outputs["BSDF"], output.inputs["Surface"])
        nodes.remove(emission)


def build_material(name, maps):
    material = bpy.data.materials.new(name)
    material.use_nodes = True
    nodes, links = material.node_tree.nodes, material.node_tree.links
    principled = nodes["Principled BSDF"]
    image_node = nodes.new("ShaderNodeTexImage")
    image_node.name = "BAKE_TARGET"
    for key, node_name, socket in (("basecolor", "BaseColorTex", "Base Color"),
                                   ("roughness", "RoughnessTex", "Roughness"),
                                   ("metallic", "MetallicTex", "Metallic")):
        image = maps[key]
        if image is None:
            continue
        tex = nodes.new("ShaderNodeTexImage")
        tex.name = node_name
        tex.image = image
        links.new(tex.outputs["Color"], principled.inputs[socket])
    if maps.get("normal") is not None:
        tex = nodes.new("ShaderNodeTexImage")
        tex.name = "NormalTex"
        tex.image = maps["normal"]
        tex.image.colorspace_settings.name = "Non-Color"
        normal_map = nodes.new("ShaderNodeNormalMap")
        links.new(tex.outputs["Color"], normal_map.inputs["Color"])
        links.new(normal_map.outputs["Normal"], principled.inputs["Normal"])
    return material


def add_studio(scene):
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 48
    scene.cycles.use_denoising = False
    scene.render.resolution_x = 760
    scene.render.resolution_y = 1150
    scene.view_settings.view_transform = "Standard"
    world = bpy.data.worlds.new("bake_world")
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


def render_glove(scene, cam, outdir, suffix, centre, yaws=((0.0, "front"), (85.0, "side"), (150.0, "back"))):
    for yaw, tag in yaws:
        angle = math.radians(yaw + (180.0 if suffix == "F" else 0.0))
        direction = Vector((math.sin(angle), -math.cos(angle), 0.0))
        cam.location = centre + direction * 2.4
        cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
        path = os.path.join(outdir, "baked-%s-%s.png" % (suffix, tag))
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        say("RENDER %s" % path)


def main(argv):
    box = options(argv, {"source": "clothes-fit/gloves/dev/texsource.blend",
                         "outdir": "clothes-fit/gloves/baked2", "size": "2048",
                         "suffixes": "M,F", "render": "1", "standoff": "0.002"})
    outdir = os.path.abspath(box["outdir"])
    os.makedirs(outdir, exist_ok=True)
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 4
    scene.cycles.use_denoising = False
    scene.render.bake.use_selected_to_active = True
    scene.render.bake.margin = 8
    scene.render.bake.use_clear = True
    scene.render.bake.cage_extrusion = 0.002
    scene.render.bake.max_ray_distance = 0.02

    # the appended pair collides with the rebuilt pair already in the file, so Blender renames them to
    # `Swat Gloves_M.001` - key by the ORIGINAL name so the target lookup can find its source.
    sources = {}
    for obj in append_meshes(box["source"], {"Swat Gloves_M", "Swat Gloves_F"}):
        sources[obj.name.split(".")[0]] = obj
    say("SOURCE objects: %s" % ", ".join(source.name for source in sources.values()))

    done = {}
    for suffix in [s.strip() for s in box["suffixes"].split(",") if s.strip()]:
        body_name = "UMA_Human_Male" if suffix == "M" else "UMA_Human_Female"
        target = bpy.data.objects.get("Swat Gloves_" + suffix)
        source = sources.get("Swat Gloves_" + suffix)
        if target is None or source is None:
            say("SKIP %s target=%s source=%s" % (suffix, target, source))
            continue
        say("TARGET %s verts=%d uv=%s" % (target.name, len(target.data.vertices),
                                          [layer.name for layer in target.data.uv_layers]))
        flipped = fix_winding(target, body_name)
        say("WINDING %s flipped=%d" % (suffix, flipped))
        unwrap(target)

        source.matrix_world = target.matrix_world.copy()
        surface = surface_of(target)
        source_points = [source.matrix_world @ v.co for v in source.data.vertices]
        source_tris = triangulate(source.data.polygons)
        conformed, stats = garment_fit.conform(
            source_points, source_tris, surface, standoff=float(box["standoff"]),
            iterations=10, stiffness=0.95, smooth_passes=4, relax_passes=4, relax_strength=0.45,
            boundary_scale=0.6, near_limit=0.16, chord_passes=2, chord_gain=0.6, fold_gain=0.3,
            max_move=0.02)
        inverse = source.matrix_world.inverted()
        for vertex, point in zip(source.data.vertices, conformed):
            vertex.co = inverse @ point
        source.data.update()
        say("CONFORMED %s projected=%d worst=%.4f" % (source.name, stats["projected"], stats["worst_move"]))

        empty = bpy.data.materials.new("bake_target_" + suffix)
        empty.use_nodes = True
        empty.node_tree.nodes.new("ShaderNodeTexImage").name = "BAKE_TARGET"
        target.data.materials.clear()
        target.data.materials.append(empty)
        for poly in target.data.polygons:
            poly.material_index = 0

        size = int(box["size"])
        maps = {}
        for kind in ("basecolor", "roughness", "normal", "metallic"):
            image = bpy.data.images.new("Swat_Gloves_%s_%s" % (kind, suffix), size, size, alpha=False)
            if kind != "basecolor":
                image.colorspace_settings.name = "Non-Color"
            if kind == "metallic":
                restores = emission_trick(source)
                bake_map(scene, target, source, image, kind)
                restore_emission(restores)
            else:
                bake_map(scene, target, source, image, kind)
            path = os.path.join(outdir, "Swat_Gloves_%s_%s.png" % (kind, suffix))
            image.filepath_raw = path
            image.file_format = "PNG"
            image.save()
            pixels = list(image.pixels)
            black = sum(1 for i in range(0, len(pixels), 4 * 97) if pixels[i] < 0.02)
            sampled = len(range(0, len(pixels), 4 * 97))
            say("BAKED %s %s -> %s  dark=%.1f%%" % (suffix, kind, path, 100.0 * black / max(1, sampled)))
            maps[kind] = image

        target.data.materials.clear()
        target.data.materials.append(build_material("Swat Gloves_Baked_" + suffix, maps))
        for poly in target.data.polygons:
            poly.material_index = 0
        done[suffix] = target.name
        source.hide_render = True

    if box["render"] == "1":
        cam = add_studio(scene)
        for suffix, centre in (("M", Vector((0.63, 0.03, 1.19))), ("F", Vector((2.37, 0.03, 1.18)))):
            body = "UMA_Human_Male" if suffix == "M" else "UMA_Human_Female"
            for other in bpy.data.objects:
                if other.type == "MESH":
                    other.hide_render = other.name not in ("Swat Gloves_" + suffix, body)
            render_glove(scene, cam, outdir, suffix, centre)

    for obj in list(bpy.data.objects):
        if obj.type == "MESH" and obj.name not in ("Swat Gloves_M", "Swat Gloves_F"):
            bpy.data.objects.remove(obj, do_unlink=True)
    for image in bpy.data.images:
        if image.packed_file is None and image.filepath and os.path.exists(bpy.path.abspath(image.filepath)):
            image.pack()
    out = os.path.abspath(os.path.join("clothes-fit", "gloves", "perfect-glove-baked.blend"))
    bpy.ops.wm.save_as_mainfile(filepath=out)
    say("SAVED %s (%.1f MB)" % (out, os.path.getsize(out) / 1048576.0))


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
