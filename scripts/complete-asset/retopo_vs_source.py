"""IS THE RETOPO'S COLOUR WRONG, OR ITS SHADING? Two renders, two diffs, so the answer is not a guess.

    blender -b "clothes-fit/swat-retopo/padded-armour/Swat Armour_padded.blend" \
        --python scripts/complete-asset/retopo_vs_source.py -- \
        --item "Swat Armour" --source "Swat Armour_source" \
        --outdir clothes-fit/uv-check --stem armour

WHY TWO PASSES. "Dark spots on the model" has two completely different causes and they need opposite fixes:
a UV/bake fault puts the wrong COLOUR on the right surface, while a remesh fault puts the right colour on the
wrong SURFACE. Lighting a textured render cannot tell them apart, and eyeballing a shaded image is how a UV
fault was blamed on padding and a padding fault on the material in this repo already.

  ALBEDO  - both meshes emit their own base colour and nothing else. No light, no normal, no roughness. A
            difference here is texture sampling: the layout, the bake, or the padding.
  NORMAL  - both meshes emit their world normal as a colour, lit by nothing. A difference here is geometry:
            a face that leans somewhere the authored surface does not lean, which is what a remesh does to a
            collar and what reads as a crease or a dark facet under any real light.

Both diffs are taken ONLY where the two silhouettes overlap, because a garment's outline legitimately
differs between a 528-vertex original and a remeshed copy, and counting that as colour error is how a
perfect layout gets reported as broken.

Output: `<stem>-albedo-<view>.png`, `<stem>-normal-<view>.png`, `<stem>-diff-<view>.png` (red = retopo
darker, blue = retopo's normal leans elsewhere), and the numbers.
"""

import math
import os
import sys

import bpy
import numpy

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402

RESOLUTION = 800
SAMPLES = 8
VIEW_ANGLES = {"front": (0.0, 0.0), "back": (180.0, 0.0), "left": (90.0, 0.0), "right": (-90.0, 0.0),
               "top": (0.0, 89.0)}


def say(message=""):
    print(message, flush=True)


def options(argv):
    box = {"item": "Swat Armour", "source": "Swat Armour_source",
           "outdir": "clothes-fit/uv-check", "stem": "check",
           "views": "front,back,left,right", "normal_views": "front,back"}
    i = 0
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            box[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    return box


def image_of(obj, hints):
    """The base-colour image an object's materials actually sample, or None.

    Takes the image plugged into a Principled Base Color when there is one, because a garment material usually
    carries several maps and picking the biggest one grabs the normal map about as often as the albedo.
    """
    candidates = []
    for material in obj.data.materials:
        if material is None or not material.use_nodes:
            continue
        for node in material.node_tree.nodes:
            if node.type != "TEX_IMAGE" or node.image is None:
                continue
            wired_to_base = False
            for link in material.node_tree.links:
                if link.from_node is node:
                    target = link.to_node
                    if target.type == "BSDF_PRINCIPLED" and link.to_socket.name == "Base Color":
                        wired_to_base = True
            candidates.append((0 if wired_to_base else 1, -len(node.image.name), node.image))
    if not candidates:
        return None
    ordered = sorted(candidates, key=lambda item: (item[0], item[1]))
    for wanted in hints:
        for priority, _length, image in ordered:
            if wanted in image.name.lower():
                return image
    return ordered[0][2]


def emission_from_image(obj, image):
    material = bpy.data.materials.new("CHECK_emission_%s" % obj.name)
    material.use_nodes = True
    nodes, links = material.node_tree.nodes, material.node_tree.links
    for node in list(nodes):
        nodes.remove(node)
    out = nodes.new("ShaderNodeOutputMaterial")
    emit = nodes.new("ShaderNodeEmission")
    emit.inputs["Strength"].default_value = 1.0
    uv = nodes.new("ShaderNodeTexImage")
    uv.image = image
    uv.interpolation = "Closest"     # no filtering between islands: a seam reads as a seam, not as a blend
    links.new(uv.outputs["Color"], emit.inputs["Color"])
    links.new(emit.outputs["Emission"], out.inputs["Surface"])
    obj.data.materials.clear()
    obj.data.materials.append(material)
    return material


def emission_from_normal(obj):
    material = bpy.data.materials.new("CHECK_normal_%s" % obj.name)
    material.use_nodes = True
    nodes, links = material.node_tree.nodes, material.node_tree.links
    for node in list(nodes):
        nodes.remove(node)
    out = nodes.new("ShaderNodeOutputMaterial")
    emit = nodes.new("ShaderNodeEmission")
    geometry = nodes.new("ShaderNodeNewGeometry")
    links.new(geometry.outputs["Normal"], emit.inputs["Color"])
    links.new(emit.outputs["Emission"], out.inputs["Surface"])
    obj.data.materials.clear()
    obj.data.materials.append(material)
    return material


def studio():
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = SAMPLES
    scene.cycles.use_denoising = False
    scene.render.resolution_x = RESOLUTION
    scene.render.resolution_y = RESOLUTION
    scene.render.film_transparent = True
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    # Standard, not the AgX default: a filmic curve compresses exactly the mid-tone differences this script is
    # measuring, so two renders that differ by 8% would report a smaller number and read as a pass.
    scene.view_settings.view_transform = "Standard"
    scene.view_settings.look = "None"
    scene.view_settings.exposure = 0.0
    scene.view_settings.gamma = 1.0
    world = bpy.data.worlds.new("check_world")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[1].default_value = 0.0
    scene.world = world


def camera(points):
    low = numpy.min(points, axis=0)
    high = numpy.max(points, axis=0)
    centre = (low + high) * 0.5
    size = float(max(high - low)) * 1.08
    data = bpy.data.cameras.new("check_camera")
    data.type = "ORTHO"
    data.ortho_scale = size
    cam = bpy.data.objects.new("check_camera", data)
    bpy.context.scene.collection.objects.link(cam)
    bpy.context.scene.camera = cam
    return cam, centre, size


def aim(cam, centre, view, size):
    yaw, pitch = VIEW_ANGLES.get(view, (0.0, 0.0))
    yaw_r, pitch_r = math.radians(yaw), math.radians(pitch)
    direction = numpy.array([math.sin(yaw_r) * math.cos(pitch_r),
                             -math.cos(yaw_r) * math.cos(pitch_r),
                             math.sin(pitch_r)])
    cam.location = [float(centre[i]) + direction[i] * (size * 3.0 + 1.0) for i in range(3)]
    from mathutils import Vector
    cam.rotation_euler = (Vector(cam.location) - Vector(list(centre))).to_track_quat("Z", "Y").to_euler()


def render_to(path):
    scene = bpy.context.scene
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    return path


def read(path):
    image = bpy.data.images.load(path, check_existing=False)
    width, height = image.size
    buffer = numpy.empty(len(image.pixels), dtype=numpy.float32)
    image.pixels.foreach_get(buffer)
    bpy.data.images.remove(image)
    return buffer.reshape(height, width, 4)


def luminance(pixels):
    return 0.2126 * pixels[:, :, 0] + 0.7152 * pixels[:, :, 1] + 0.0722 * pixels[:, :, 2]


def compare(a_path, b_path, out_path, label, view):
    """Diff two aligned renders on the pixels both covered, and write a heat image."""
    a, b = read(a_path), read(b_path)
    if a.shape != b.shape:
        say("CHECK_MISMATCH %s %s shapes %s vs %s" % (label, view, a.shape, b.shape))
        return None
    mask = (a[:, :, 3] > 0.5) & (b[:, :, 3] > 0.5)
    covered = int(mask.sum())
    if covered == 0:
        say("CHECK_EMPTY %s %s no overlapping pixels" % (label, view))
        return None
    la, lb = luminance(a), luminance(b)
    delta = lb - la                                    # positive = the retopo is BRIGHTER
    values = delta[mask]
    absolute = numpy.abs(values)
    heat = numpy.zeros((a.shape[0], a.shape[1], 4), dtype=numpy.float32)
    heat[:, :, 3] = 1.0
    darker = mask & (delta < -0.02)
    brighter = mask & (delta > 0.02)
    heat[:, :, 0] = numpy.clip(-delta * 6.0, 0.0, 1.0)     # red where the retopo is darker
    heat[:, :, 2] = numpy.clip(delta * 6.0, 0.0, 1.0)      # blue where the retopo is brighter
    if label == "normal":
        # A normal diff is a vector difference, not a brightness one: use the RGB length so a facet that leans
        # the other way is visible even when the two normals average to a similar luminance.
        spread = numpy.sqrt(((a[:, :, :3] - b[:, :, :3]) ** 2).sum(axis=2))
        heat[:, :, 0] = numpy.clip(spread * 1.6, 0.0, 1.0)
        heat[:, :, 1] = numpy.clip(spread * 1.6, 0.0, 1.0) * 0.45
        heat[:, :, 2] = 0.0
        values = spread[mask]
        absolute = values
        darker = mask & (spread > 0.25)
        brighter = mask & (spread <= 0.25)
    say("CHECK_%-7s %-6s covered=%d mean_abs=%.4f p50=%.4f p95=%.4f p99=%.4f max=%.4f "
        "darker_2pct=%.2f%% other=%.2f%%"
        % (label.upper(), view, covered, float(absolute.mean()),
           float(numpy.percentile(absolute, 50)), float(numpy.percentile(absolute, 95)),
           float(numpy.percentile(absolute, 99)), float(absolute.max()),
           100.0 * float(darker.sum()) / covered, 100.0 * float(brighter.sum()) / covered))
    image = bpy.data.images.new("heat", a.shape[1], a.shape[0], alpha=True)
    image.pixels.foreach_set(heat.ravel())
    image.filepath_raw = out_path
    image.file_format = "PNG"
    image.save()
    bpy.data.images.remove(image)
    return {"mean": float(absolute.mean()), "p95": float(numpy.percentile(absolute, 95)),
            "worst": float(numpy.percentile(absolute, 99))}


def sheet(paths, out_path, columns=2):
    images = [read(path) for path in paths]
    height, width = images[0].shape[0], images[0].shape[1]
    while len(images) % columns:
        images.append(numpy.zeros_like(images[0]))
    rows = [numpy.concatenate(images[start:start + columns], axis=1)
            for start in range(0, len(images), columns)]
    grid = numpy.concatenate(list(reversed(rows)), axis=0)
    out = bpy.data.images.new("sheet", width * columns, height * len(rows), alpha=True)
    out.pixels.foreach_set(grid.ravel())
    out.filepath_raw = out_path
    out.file_format = "PNG"
    out.save()
    bpy.data.images.remove(out)
    return out_path


def main(argv):
    box = options(argv)
    item = bpy.data.objects.get(box["item"])
    source = bpy.data.objects.get(box["source"])
    if item is None or source is None:
        say("CHECK_FAIL need %r and %r in this file; meshes are %s"
            % (box["item"], box["source"], ", ".join(o.name for o in bpy.data.objects if o.type == "MESH")))
        return

    for obj in bpy.data.objects:
        if obj.type == "MESH" and obj not in (item, source):
            obj.hide_render = True
        elif obj.type != "MESH" and not obj.name.startswith("check_"):
            obj.hide_render = True

    item_image = image_of(item, ("basecolor", "base_color", "albedo"))
    source_image = image_of(source, ("base", "albedo", "color", "diffuse"))
    say("CHECK_TEXTURE item=%s source=%s"
        % (item_image.name if item_image else "NONE", source_image.name if source_image else "NONE"))
    if item_image is None or source_image is None:
        say("CHECK_FAIL one side has no base colour image to compare")
        return

    points = numpy.array([list(obj.matrix_world @ v.co) for obj in (item, source) for v in obj.data.vertices])
    cam, centre, size = camera(points)
    studio()
    os.makedirs(box["outdir"], exist_ok=True)
    stem = os.path.join(box["outdir"], box["stem"])

    made = {"albedo": [], "normal": [], "diff": []}
    for view in [part.strip() for part in box["views"].split(",") if part.strip()]:
        aim(cam, centre, view, size)
        emission_from_image(item, item_image)
        item.hide_render, source.hide_render = False, True
        a = render_to("%s-item-albedo-%s.png" % (stem, view))
        emission_from_image(source, source_image)
        item.hide_render, source.hide_render = True, False
        b = render_to("%s-source-albedo-%s.png" % (stem, view))
        made["albedo"].extend([a, b])
        made["diff"].append("%s-diff-%s.png" % (stem, view))
        compare(a, b, made["diff"][-1], "albedo", view)

    for view in [part.strip() for part in box["normal_views"].split(",") if part.strip()]:
        aim(cam, centre, view, size)
        emission_from_normal(item)
        item.hide_render, source.hide_render = False, True
        a = render_to("%s-item-normal-%s.png" % (stem, view))
        emission_from_normal(source)
        item.hide_render, source.hide_render = True, False
        b = render_to("%s-source-normal-%s.png" % (stem, view))
        made["normal"].extend([a, b])
        made["diff"].append("%s-diffnormal-%s.png" % (stem, view))
        compare(a, b, made["diff"][-1], "normal", view)

    if made["albedo"]:
        say("CHECK_SHEET_ALBEDO %s" % sheet(made["albedo"][:2], "%s-albedo.png" % stem, columns=2))
    if made["normal"]:
        say("CHECK_SHEET_NORMAL %s" % sheet(made["normal"][:2], "%s-normal.png" % stem, columns=2))
    say("CHECK_DONE")


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
