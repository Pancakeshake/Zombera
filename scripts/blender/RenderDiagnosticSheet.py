"""The four material passes of ONE item, framed on that item, written as separate PNGs.

WHY THIS EXISTS. "The helmet has dark patches" is four different faults wearing one symptom, and looking at the
lit render cannot tell them apart. Each pass removes one candidate:

    lit      the shipped material, exactly as the pipeline's sheet renders it
    albedo   the basecolour map as EMISSION - no lighting, no normal map. What is here was painted in.
    flat     untextured grey. What is here is geometry or shading, not the texture.
    uv       a checker driven by the UV map. Where squares stretch or jump, the atlas is the problem.

So: patches in `albedo` are in the texture; patches in `lit` and `flat` but not `albedo` are shading/normals;
patches in `uv` are UV density or seams. The sheet is only useful if all four share ONE camera, one framing and
one set of lights - which is why this is a script and not four ad-hoc renders.

THE CAMERA AND LIGHTS ARE COPIED FROM `render_object_sheet.py` (Cycles CPU, three suns, the same world, ortho
framed on the object's own bounds). If they drift, a `lit` pass stops being comparable with the sheet the
pipeline already ships, and the diagnostic quietly answers a different question.

Read-only: nothing is saved back to the blend.

    blender -b <fitted.blend> --python scripts/blender/RenderDiagnosticSheet.py -- \
        --body UMA_Human_Male --targets "Swat Helmet_M" --out clothes-fit/build62-M/diag \
        --res 640 --samples 24
"""

import argparse
import os
import re
import sys

import bpy
from mathutils import Vector

VIEWS = {
    "front": Vector((0.0, -1.0, 0.0)),
    "back": Vector((0.0, 1.0, 0.0)),
    "side": Vector((-1.0, 0.0, 0.0)),
    "three_quarter": Vector((-0.75, -0.75, 0.18)),
}
PASSES = ("lit", "albedo", "flat", "uv")


def world_points(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    out = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return out


def slug(name):
    return re.sub(r"[^A-Za-z0-9._-]+", "_", name).strip("_")


def basecolor_image(material):
    """The albedo map on the shipped material.

    Matched on the image NAME containing 'basecolor' first (that is how every atlas in this repo is named), and
    only then on the colour-space-agnostic fallback of "an image whose file name is not normal/roughness/
    metallic" - picking the wrong map here would make the `albedo` pass a normal map and the whole diagnostic
    would read as noise.
    """
    if material is None or not material.use_nodes:
        return None
    for node in material.node_tree.nodes:
        if node.type == "TEX_IMAGE" and node.image and "basecolor" in node.image.name.lower():
            return node.image
    for node in material.node_tree.nodes:
        if node.type == "TEX_IMAGE" and node.image:
            low = node.image.name.lower()
            if not any(word in low for word in ("normal", "roughness", "metallic", "smoothness")):
                return node.image
    return None


def emission_material(image):
    mat = bpy.data.materials.new("DiagAlbedo")
    mat.use_nodes = True
    nodes, links = mat.node_tree.nodes, mat.node_tree.links
    for node in list(nodes):
        nodes.remove(node)
    out = nodes.new("ShaderNodeOutputMaterial")
    emit = nodes.new("ShaderNodeEmission")
    emit.inputs["Strength"].default_value = 1.0
    links.new(emit.outputs["Emission"], out.inputs["Surface"])
    if image is not None:
        tex = nodes.new("ShaderNodeTexImage")
        tex.image = image
        tex.interpolation = "Linear"      # the shipped material samples linearly; keep the mip behaviour honest
        tex.extension = "EXTEND"
        links.new(tex.outputs["Color"], emit.inputs["Color"])
    else:
        emit.inputs["Color"].default_value = (0.45, 0.45, 0.45, 1.0)
    return mat


def flat_material():
    mat = bpy.data.materials.new("DiagFlat")
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (0.45, 0.45, 0.45, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.55
    return mat


def checker_material(scale, uv_map):
    """UV checker. The UV map is named EXPLICITLY: an object with two UV layers would otherwise sample whichever
    happens to be the active render layer, and the pass would quietly describe a different atlas."""
    mat = bpy.data.materials.new("DiagUV")
    mat.use_nodes = True
    nodes, links = mat.node_tree.nodes, mat.node_tree.links
    bsdf = nodes["Principled BSDF"]
    bsdf.inputs["Roughness"].default_value = 0.5
    uv = nodes.new("ShaderNodeUVMap")
    if uv_map:
        uv.uv_map = uv_map
    check = nodes.new("ShaderNodeTexChecker")
    check.inputs["Scale"].default_value = float(scale)
    check.inputs["Color1"].default_value = (0.02, 0.02, 0.02, 1.0)
    check.inputs["Color2"].default_value = (0.62, 0.62, 0.62, 1.0)
    links.new(uv.outputs["UV"], check.inputs["Vector"])
    links.new(check.outputs["Color"], bsdf.inputs["Base Color"])
    return mat


def bind(obj, material):
    """One material, on every polygon - an item with several slots would otherwise render a mix of passes."""
    obj.data.materials.clear()
    obj.data.materials.append(material)
    for poly in obj.data.polygons:
        poly.material_index = 0


def scene_setup(opts):
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = opts.samples
    scene.cycles.use_denoising = True
    scene.render.resolution_x = opts.res
    scene.render.resolution_y = opts.res
    scene.render.resolution_percentage = 100
    scene.render.film_transparent = False
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGB"

    world = bpy.data.worlds.get("sheet_world") or bpy.data.worlds.new("sheet_world")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.34, 0.35, 0.37, 1.0)
    world.node_tree.nodes["Background"].inputs[1].default_value = 0.9
    scene.world = world
    for name, rot, energy in (("sheet_key", (0.85, 0.12, -0.55), 3.2),
                              ("sheet_fill", (1.30, -0.85, 2.30), 1.5),
                              ("sheet_rim", (1.35, 0.20, 3.30), 1.2)):
        if bpy.data.objects.get(name) is None:
            ld = bpy.data.lights.new(name, type="SUN")
            ld.energy = energy
            ld.angle = 0.25
            ob = bpy.data.objects.new(name, ld)
            ob.rotation_euler = rot
            scene.collection.objects.link(ob)

    cam_data = bpy.data.cameras.new("diag_cam")
    cam_data.type = "ORTHO"
    cam = bpy.data.objects.new("diag_cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    return scene, cam_data, cam


def point_camera(cam_data, cam, pts, view, pad):
    xs = [q.x for q in pts]
    ys = [q.y for q in pts]
    zs = [q.z for q in pts]
    centre = Vector(((min(xs) + max(xs)) / 2.0, (min(ys) + max(ys)) / 2.0, (min(zs) + max(zs)) / 2.0))
    d = VIEWS.get(view, VIEWS["front"]).normalized()
    right = d.cross(Vector((0.0, 0.0, 1.0)))
    if right.length < 1e-6:
        right = Vector((1.0, 0.0, 0.0))
    right.normalize()
    up = right.cross(d).normalized()
    corners = [Vector((x, y, z)) for x in (min(xs), max(xs))
               for y in (min(ys), max(ys)) for z in (min(zs), max(zs))]
    half_w = max(abs((c - centre).dot(right)) for c in corners)
    half_h = max(abs((c - centre).dot(up)) for c in corners)
    cam_data.ortho_scale = 2.0 * max(half_w, half_h) * pad
    cam.location = centre + d * 6.0
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
    return centre


def main(opts):
    # ABSOLUTE, and it is not cosmetic. `--background` resolves a relative render filepath against the DRIVE
    # ROOT ("AgentScripts/... " landed in `C:\AgentScripts\...`) while `os.makedirs` resolved the same string
    # against Blender's working directory - so the pass PNGs were written somewhere the caller never looks and
    # every print in this script still said the render had succeeded.
    opts.out = os.path.abspath(opts.out)
    scene, cam_data, cam = scene_setup(opts)
    body = bpy.data.objects.get(opts.body)
    if body is None:
        print("DIAG_FAIL no body %r" % opts.body)
        return 1
    targets = [n.strip() for n in opts.targets.split(",") if n.strip()]
    missing = [n for n in targets if bpy.data.objects.get(n) is None]
    for name in missing:
        print("DIAG_MISSING %s" % name)
    targets = [n for n in targets if bpy.data.objects.get(n) is not None]
    if not targets:
        print("DIAG_FAIL none of the targets are in this blend")
        return 1
    os.makedirs(opts.out, exist_ok=True)

    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    rendered = 0
    for name in targets:
        target = bpy.data.objects[name]
        visible = {body.name, target.name}
        for obj in meshes:
            obj.hide_render = obj.name not in visible
        pts = world_points(target)
        centre = point_camera(cam_data, cam, pts, opts.view, opts.pad)
        uv_map = target.data.uv_layers[0].name if target.data.uv_layers else None
        print("DIAG_TARGET %s  uv=%s  centre=%s" % (name, uv_map, tuple(round(v, 4) for v in centre)))

        shipped = target.data.materials[0] if target.data.materials else None
        if shipped is None:
            print("DIAG_FAIL %s has no material" % name)
            continue
        image = basecolor_image(shipped)
        print("DIAG_BASECOLOR %s" % (image.name if image else "NOT-FOUND"))
        passes = {
            "lit": shipped,
            "albedo": emission_material(image),
            "flat": flat_material(),
            "uv": checker_material(opts.checker, uv_map),
        }
        for pass_name in PASSES:
            bind(target, passes[pass_name])
            path = os.path.join(opts.out, "%s_%s_%s.png" % (slug(name), opts.view, pass_name))
            scene.render.filepath = path
            bpy.ops.render.render(write_still=True)
            rendered += 1
            print("DIAG_PASS %s %s" % (pass_name, path))
        bind(target, shipped)      # leave the object as it was found
    print("DONE_DIAG targets=%d passes=%d" % (len(targets), rendered))
    return 0


argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--targets", required=True, help="comma list of objects: one four-pass sheet each")
p.add_argument("--out", required=True, help="directory the pass PNGs are written to")
p.add_argument("--view", default="front", choices=sorted(VIEWS))
p.add_argument("--res", type=int, default=640)
p.add_argument("--samples", type=int, default=24)
p.add_argument("--pad", type=float, default=1.12)
p.add_argument("--checker", type=float, default=64.0, help="checker cells across the UV square")
opts = p.parse_args(args)
sys.exit(main(opts))
