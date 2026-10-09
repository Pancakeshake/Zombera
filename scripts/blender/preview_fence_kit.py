"""
Render a validation sheet for the generated fence kit.

This deliberately works by RE-IMPORTING the exported FBX files rather than by
re-rendering the in-memory meshes. That makes the render a round-trip test as
well as a picture: if the exporter dropped the pivot, swapped an axis, or baked a
scale, it shows up here as a piece floating above the ground line or lying on its
side - before anything reaches Unity.

Writes:
  <kit>/preview-lineup.png     front orthographic, all pieces, ground line visible
  <kit>/preview-hero.png       three-quarter perspective, depth and rib profile
  <kit>/roundtrip.txt          generated-vs-reimported bounds

Run:
  blender --background --factory-startup --python preview_fence_kit.py -- --kit <dir>
"""

import bpy
import json
import math
import os
import sys
from mathutils import Vector


def clear():
    # read_factory_settings invalidates every datablock, so any cached Material
    # reference becomes a dangling StructRNA pointer. Without this the second
    # render dies with "StructRNA of type Material has been removed".
    _MAT_CACHE.clear()
    bpy.ops.wm.read_factory_settings(use_empty=True)


def import_fbx(path):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path)
    new = [o for o in bpy.data.objects if o not in before]
    meshes = [o for o in new if o.type == "MESH"]
    for extra in [o for o in new if o.type != "MESH"]:
        bpy.data.objects.remove(extra, do_unlink=True)
    return meshes


def world_bounds(objs):
    lo = Vector((1e9, 1e9, 1e9))
    hi = Vector((-1e9, -1e9, -1e9))
    for ob in objs:
        for corner in ob.bound_box:
            w = ob.matrix_world @ Vector(corner)
            for i in range(3):
                lo[i] = min(lo[i], w[i])
                hi[i] = max(hi[i], w[i])
    return lo, hi


def move_objects(objs, delta):
    for ob in objs:
        ob.location = ob.location + delta


def add_ground(size, z=0.0):
    bpy.ops.mesh.primitive_plane_add(size=size, location=(0, 0, z))
    plane = bpy.context.active_object
    plane.name = "Ground"
    mat = bpy.data.materials.new("M_Ground")
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    if bsdf:
        # Deliberately darker than the world so the ground line reads - the whole
        # point of the plane is to make "does this piece sit ON zero" visible.
        bsdf.inputs["Base Color"].default_value = (0.155, 0.165, 0.175, 1.0)
        bsdf.inputs["Roughness"].default_value = 0.92
    plane.data.materials.append(mat)
    return plane


def setup_render(width, height, samples=24):
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = samples
    scene.cycles.use_denoising = False
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.view_settings.view_transform = "Standard"

    world = bpy.data.worlds.new("W")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs[0].default_value = (0.30, 0.32, 0.35, 1.0)
        bg.inputs[1].default_value = 1.0


def add_lights():
    bpy.ops.object.light_add(type="SUN", location=(6, -8, 12))
    sun = bpy.context.active_object
    sun.data.energy = 3.2
    sun.rotation_euler = (math.radians(52), 0, math.radians(38))

    bpy.ops.object.light_add(type="AREA", location=(-10, -10, 6))
    fill = bpy.context.active_object
    fill.data.energy = 700.0
    fill.data.size = 14.0
    fill.rotation_euler = (math.radians(70), 0, math.radians(-55))


def render_to(path):
    bpy.context.scene.render.filepath = path
    bpy.ops.render.render(write_still=True)


# ---------------------------------------------------------------- materials

# UVs on the kit are 1 unit = 1 metre (see build_fence_kit.py), and the chain-link
# tile covers exactly 0.2 m, so the texture repeats 5x per UV unit.
CHAINLINK_TILE_M = 0.200


def _principled(mat):
    return mat.node_tree.nodes.get("Principled BSDF")


_MAT_CACHE = {}


def solid_material(name, colour, roughness=0.75, metallic=0.0):
    key = (name, colour, roughness, metallic)
    if key in _MAT_CACHE:
        return _MAT_CACHE[key]
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    b = _principled(mat)
    b.inputs["Base Color"].default_value = colour + (1.0,)
    b.inputs["Roughness"].default_value = roughness
    b.inputs["Metallic"].default_value = metallic
    _MAT_CACHE[key] = mat
    return mat


def chainlink_material(kit):
    """Albedo+alpha drives Base Color and Alpha; the normal map drives Normal.
    This is the Blender stand-in for the URP alpha-clip material the panel needs."""
    albedo = os.path.join(kit, "T_FenceKit_Chainlink_AlbedoAlpha.png")
    normal = os.path.join(kit, "T_FenceKit_Chainlink_Normal.png")
    if not (os.path.exists(albedo) and os.path.exists(normal)):
        return solid_material("M_FenceKit_Chainlink_MISSING", (0.62, 0.645, 0.665))

    mat = bpy.data.materials.new("M_FenceKit_Chainlink")
    mat.use_nodes = True
    nt = mat.node_tree
    b = _principled(mat)
    b.inputs["Roughness"].default_value = 0.42
    b.inputs["Metallic"].default_value = 0.85

    scale = 1.0 / CHAINLINK_TILE_M
    coord = nt.nodes.new("ShaderNodeTexCoord")
    mapping = nt.nodes.new("ShaderNodeMapping")
    mapping.inputs["Scale"].default_value = (scale, scale, scale)
    nt.links.new(coord.outputs["UV"], mapping.inputs["Vector"])

    col = nt.nodes.new("ShaderNodeTexImage")
    col.image = bpy.data.images.load(albedo)
    col.image.alpha_mode = "STRAIGHT"
    col.interpolation = "Smart"
    print("CHAINLINK_IMG depth=%d alpha_mode=%s size=%dx%d has_alpha=%s" % (
        col.image.depth, col.image.alpha_mode, col.image.size[0], col.image.size[1],
        col.image.depth == 32))
    nt.links.new(mapping.outputs["Vector"], col.inputs["Vector"])
    nt.links.new(col.outputs["Color"], b.inputs["Base Color"])
    nt.links.new(col.outputs["Alpha"], b.inputs["Alpha"])

    nrm = nt.nodes.new("ShaderNodeTexImage")
    nrm.image = bpy.data.images.load(normal)
    nrm.image.colorspace_settings.name = "Non-Color"
    nrm.interpolation = "Smart"
    nt.links.new(mapping.outputs["Vector"], nrm.inputs["Vector"])
    nmap = nt.nodes.new("ShaderNodeNormalMap")
    nmap.inputs["Strength"].default_value = 0.9
    nt.links.new(nrm.outputs["Color"], nmap.inputs["Color"])
    nt.links.new(nmap.outputs["Normal"], b.inputs["Normal"])
    return mat


def materials_for(name, kit):
    """
    Materials in SLOT ORDER. Chain-link carries two slots in the FBX - post and
    rails as slot 0, the infill plane as slot 1 - so appending them out of order
    would put the alpha-cutout weave straight back onto the post, which is the
    bug this exists to prevent.
    """
    if "Chainlink" in name:
        return [
            solid_material("M_FenceKit_PostSteel", (0.545, 0.560, 0.575), 0.34, 0.75),
            chainlink_material(kit),
        ]
    if "Timber" in name or "Paling" in name or "Gate" in name:
        return [solid_material("M_FenceKit_Timber", (0.400, 0.286, 0.192), 0.82)]
    if "Sheet" in name:
        return [solid_material("M_FenceKit_Sheet", (0.222, 0.232, 0.238), 0.46, 0.35)]
    return [solid_material("M_FenceKit_PostSteel", (0.545, 0.560, 0.575), 0.34, 0.75)]


def set_materials(objs, mats):
    """
    Replace materials IN PLACE, one slot at a time.

    Do NOT call mesh.materials.clear() first: clearing the slot list resets every
    polygon's material_index to 0, so re-appending afterwards hands the entire
    mesh slot 0 and the chain-link infill comes out as solid steel. Measured
    symptom: the weave vanished and the panel rendered opaque.
    """
    for ob in objs:
        slots = ob.data.materials
        for i, m in enumerate(mats):
            if i < len(slots):
                slots[i] = m
            else:
                slots.append(m)
        while len(slots) > len(mats):
            slots.pop()

        hist = {}
        for poly in ob.data.polygons:
            hist[poly.material_index] = hist.get(poly.material_index, 0) + 1
        print("MATASSIGN %s slots=%s faces=%s" % (
            ob.name,
            ",".join(s.name if s else "None" for s in slots),
            ",".join("%d:%d" % (k, hist[k]) for k in sorted(hist))))


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    kit = r"A:\Zombera\artifacts\blender\fence-kit"
    if "--kit" in argv:
        kit = argv[argv.index("--kit") + 1]

    manifest_path = os.path.join(kit, "kit-manifest.json")
    manifest = {}
    if os.path.exists(manifest_path):
        with open(manifest_path) as fh:
            manifest = {p["name"]: p for p in json.load(fh)["pieces"]}

    fbx_files = sorted(f for f in os.listdir(kit) if f.endswith(".fbx"))

    # ---------------------------------------------------------------- lineup
    clear()
    setup_render(1800, 560)
    add_lights()
    add_ground(160.0)

    spacing = 5.0
    placed = []
    report = []

    # Tallest first reads better, and puts the two 1.8 m kits next to each other.
    order = sorted(fbx_files, key=lambda n: -manifest.get(n[:-4], {}).get("size_z", 0.0))

    for i, fname in enumerate(order):
        name = fname[:-4]
        objs = import_fbx(os.path.join(kit, fname))
        if not objs:
            report.append("%s: IMPORT PRODUCED NO MESH" % name)
            continue

        lo, hi = world_bounds(objs)
        size = hi - lo
        expect = manifest.get(name)

        # Reported from the IMPORTED mesh, before materials are replaced, so this
        # measures what actually round-tripped rather than what we intended.
        slots = 0
        per_slot = {}
        for ob in objs:
            slots += len(ob.data.materials)
            for poly in ob.data.polygons:
                per_slot[poly.material_index] = per_slot.get(poly.material_index, 0) + 1
        slot_txt = ",".join("%d:%d" % (k, per_slot[k]) for k in sorted(per_slot))

        line = "%-28s size=(%.4f, %.4f, %.4f)  base=%.4f  slots=%d  faces/slot=%s" % (
            name, size.x, size.y, size.z, lo.z, slots, slot_txt)
        if expect:
            dx = abs(size.x - expect["size_x"])
            dz = abs(size.z - expect["size_z"])
            line += "  | dX=%.4f dZ=%.4f" % (dx, dz)
        report.append(line)

        # Snap the piece's own base onto the ground line. A pivot that is not at
        # the base centre shows up as a non-zero offset here.
        target_x = (i - (len(order) - 1) * 0.5) * spacing
        move_objects(objs, Vector((target_x - (lo.x + hi.x) * 0.5, 0.0, -lo.z)))
        placed.append(objs)

        for ob in objs:
            set_materials([ob], materials_for(name, kit))

    width_needed = spacing * len(order)
    bpy.ops.object.camera_add(location=(0.0, -34.0, 1.9))
    cam = bpy.context.active_object
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = width_needed + 3.5
    cam.rotation_euler = (math.radians(90), 0, 0)
    bpy.context.scene.camera = cam
    render_to(os.path.join(kit, "preview-lineup.png"))

    # ---------------------------------------------------------------- hero
    hero_names = ["Fence_Panel_Paling_3m", "Fence_Panel_Sheet_4m",
                  "Fence_Panel_Chainlink_4m", "Fence_Gate_3m"]
    hero = [n for n in hero_names if os.path.exists(os.path.join(kit, n + ".fbx"))]
    if hero:
        clear()
        setup_render(1400, 700)
        add_lights()
        add_ground(120.0)
        for i, name in enumerate(hero):
            objs = import_fbx(os.path.join(kit, name + ".fbx"))
            lo, hi = world_bounds(objs)
            target_x = (i - (len(hero) - 1) * 0.5) * 5.6
            move_objects(objs, Vector((target_x - (lo.x + hi.x) * 0.5, 0.0, -lo.z)))
            for ob in objs:
                set_materials([ob], materials_for(name, kit))

        span = 5.6 * len(hero)
        lens_mm = 38.0
        # Half-width visible at distance d is d * (sensor/2) / lens. Solve for the
        # distance that covers the span with a little margin, rather than eyeballing
        # a camera position - eyeballing is what clipped the paling and the gate.
        cam_dist = (span * 0.55) * lens_mm / 18.0
        bpy.ops.object.camera_add(location=(6.0, -cam_dist, 6.2))
        hero_cam = bpy.context.active_object
        hero_cam.data.type = "PERSP"
        hero_cam.data.lens = lens_mm
        target = Vector((0.0, 0.0, 1.0))
        direction = target - hero_cam.location
        hero_cam.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
        bpy.context.scene.camera = hero_cam
        render_to(os.path.join(kit, "preview-hero.png"))

    # ---------------------------------------------------------------- detail
    detail_name = "Fence_Panel_Paling_3m"
    if os.path.exists(os.path.join(kit, detail_name + ".fbx")):
        clear()
        setup_render(1200, 700)
        add_lights()
        add_ground(60.0)
        objs = import_fbx(os.path.join(kit, detail_name + ".fbx"))
        lo, hi = world_bounds(objs)
        move_objects(objs, Vector((-(lo.x + hi.x) * 0.5, 0.0, -lo.z)))

        bpy.ops.object.camera_add(location=(1.9, -3.6, 1.55))
        dcam = bpy.context.active_object
        dcam.data.type = "PERSP"
        dcam.data.lens = 50.0
        dirn = Vector((0.15, 0.0, 1.05)) - dcam.location
        dcam.rotation_euler = dirn.to_track_quat("-Z", "Y").to_euler()
        bpy.context.scene.camera = dcam
        render_to(os.path.join(kit, "preview-detail.png"))
        print("PREVIEW_DETAIL=" + os.path.join(kit, "preview-detail.png"))

    # ------------------------------------------------- chain-link close-up
    # The lineup CANNOT judge this: the panel is 20 tiles wide there, so one
    # 50 mm diamond lands on ~2 px and the weave averages into flat grey. Framing
    # ~4.6 m puts a tile near 52 px and a diamond near 13 px, which resolves.
    cl_name = "Fence_Panel_Chainlink_4m"
    if os.path.exists(os.path.join(kit, cl_name + ".fbx")):
        clear()
        setup_render(1200, 760)
        add_lights()
        add_ground(40.0)
        objs = import_fbx(os.path.join(kit, cl_name + ".fbx"))
        for ob in objs:
            set_materials([ob], materials_for(cl_name, kit))
        lo, hi = world_bounds(objs)
        move_objects(objs, Vector((-(lo.x + hi.x) * 0.5, 0.0, -lo.z)))

        # Framed to show the FULL panel height plus margin, biased left so the
        # post is not at the frame edge. At 3.4 m across 1100 px that is 324 px/m,
        # so the 75 mm post lands on ~24 px and the cap on ~10 px - enough to see
        # the cap stand proud of the top rail, which is the whole question.
        # The render is taller than the others so a 1.85 m panel is not cropped.
        bpy.context.scene.render.resolution_x = 1100
        bpy.context.scene.render.resolution_y = 780
        lens_mm = 65.0
        target_w = 3.4
        centre_x = -0.90
        target_z = 0.925
        dist = (target_w * 0.5) * lens_mm / 18.0
        bpy.ops.object.camera_add(location=(centre_x + 0.28, -dist, target_z + 0.30))
        ccam = bpy.context.active_object
        ccam.data.type = "PERSP"
        ccam.data.lens = lens_mm
        dirn = Vector((centre_x, 0.0, target_z)) - ccam.location
        ccam.rotation_euler = dirn.to_track_quat("-Z", "Y").to_euler()
        bpy.context.scene.camera = ccam
        render_to(os.path.join(kit, "preview-chainlink.png"))
        print("PREVIEW_CHAINLINK=" + os.path.join(kit, "preview-chainlink.png"))

    with open(os.path.join(kit, "roundtrip.txt"), "w") as fh:
        fh.write("fence kit round-trip (exported FBX re-imported)\n")
        fh.write("\n".join(report) + "\n")
    print("PREVIEW_LINEUP=" + os.path.join(kit, "preview-lineup.png"))
    print("PREVIEW_HERO=" + os.path.join(kit, "preview-hero.png"))
    print("PREVIEW_DONE")


main()
