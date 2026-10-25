"""Bake the authored glove's texture onto the rebuilt glove's own UVs.

    blender -b clothes-fit\gloves\dev\texsource.blend --python AgentScripts\glove_bake_texture.py -- \
        --target clothes-fit\gloves\perfect-glove.blend --outdir clothes-fit\gloves\baked --size 1024

WHY A BAKE AND NOT A UV COPY. The original glove's UV layout belongs to a mesh that has no correspondence with
this hand: its fingers are 22-91 mm from the rebuilt glove's, so there is no per-vertex map to copy. A bake
does not need one - it casts from every texel of the NEW glove outward along its normal, finds the authored
glove's surface, and takes that surface's colour. The result is a new atlas already mapped to the new UVs.

The source must be the authored glove POSED on the same hand (that is what `texsource.blend` is: the original
995-vertex pair, material and UVs intact, placed by the rim-frame transform), not the shipped fit - the
shipped one is rolled ~180 degrees, so its armour pads would bake onto the palm.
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


def append_objects(path, names):
    """Append by name and return the LOADED objects.

    The source blend already has objects called `Swat Gloves_M`/`_F`, so Blender renames the appended ones to
    `.001`. Looking them up by the requested names returns the ORIGINALS - which would bake the target onto
    itself and write a flat image. The new objects are the ones that were not in `bpy.data` before the load.
    """
    before = set(bpy.data.objects.keys())
    with bpy.data.libraries.load(path, link=False) as (source, target):
        target.objects = [name for name in source.objects if name in names]
    loaded = [bpy.data.objects[key] for key in bpy.data.objects.keys()
              if key not in before and bpy.data.objects[key].type == "MESH"]
    for obj in loaded:
        bpy.context.scene.collection.objects.link(obj)
    return loaded


def main(argv):
    box = options(argv, {"target": "clothes-fit/gloves/perfect-glove.blend",
                         "outdir": "clothes-fit/gloves/baked", "size": "1024",
                         "maps": "basecolor,normal,roughness",
                         "suffixes": "M,F"})
    outdir = os.path.abspath(box["outdir"])
    os.makedirs(outdir, exist_ok=True)
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 4
    scene.cycles.use_denoising = False
    scene.render.bake.margin = 16
    scene.render.bake.use_selected_to_active = True
    # the source glove sits 1-7 cm outside the rebuilt one, so the cage has to reach across that gap;
    # 3 cm / 9 cm left the far side of the fingers speckled where rays fell short
    scene.render.bake.cage_extrusion = 0.06
    scene.render.bake.max_ray_distance = 0.14

    appended = append_objects(os.path.abspath(box["target"]), {"Swat Gloves_M", "Swat Gloves_F"})
    for obj in appended:
        for suffix in ("M", "F"):
            if obj.name.startswith("Swat Gloves_" + suffix):
                obj.name = "Perfect_" + suffix
        say("TARGET %s verts=%d uv=%s" % (obj.name, len(obj.data.vertices),
                                          [layer.name for layer in obj.data.uv_layers]))

    for suffix in [s.strip() for s in box["suffixes"].split(",") if s.strip()]:
        target = bpy.data.objects.get("Perfect_" + suffix)
        source = bpy.data.objects.get("Swat Gloves_" + suffix)
        if target is None or source is None:
            say("SKIP %s: target=%s source=%s" % (suffix, target, source))
            continue
        material = bpy.data.materials.new("Glove_Baked_" + suffix)
        material.use_nodes = True
        target.data.materials.clear()
        target.data.materials.append(material)
        for poly in target.data.polygons:
            poly.material_index = 0
        node = material.node_tree.nodes.new("ShaderNodeTexImage")
        material.node_tree.nodes.active = node
        for key in [m.strip() for m in box["maps"].split(",") if m.strip()]:
            image = bpy.data.images.new("Swat_Gloves_%s_%s" % (key, suffix),
                                        int(box["size"]), int(box["size"]), alpha=False)
            if key in ("normal", "roughness"):
                image.colorspace_settings.name = "Non-Color"
            node.image = image
            material.node_tree.nodes.active = node
            for obj in bpy.context.selected_objects:
                obj.select_set(False)
            source.select_set(True)
            bpy.context.view_layer.objects.active = target
            if key == "basecolor":
                scene.render.bake.use_pass_direct = False
                scene.render.bake.use_pass_indirect = False
                scene.render.bake.use_pass_color = True
                bpy.ops.object.bake(type="DIFFUSE")
            elif key == "normal":
                bpy.ops.object.bake(type="NORMAL", normal_space="TANGENT")
            elif key == "roughness":
                bpy.ops.object.bake(type="ROUGHNESS")
            path = os.path.join(outdir, "Swat_Gloves_%s_%s.png" % (key, suffix))
            image.filepath_raw = path
            image.file_format = "PNG"
            image.save()
            say("BAKED %s %s -> %s" % (suffix, key, path))


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
