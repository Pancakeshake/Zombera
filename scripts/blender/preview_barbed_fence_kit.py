"""
Render a validation sheet for the barbed-wire chain-link fence variant.

Same principle as preview_fence_kit.py: this RE-IMPORTS the exported FBX rather
than re-rendering the in-memory meshes, so the picture doubles as a round-trip
test. If the exporter dropped the pivot, swapped an axis or baked a scale, the
piece shows up floating above the ground line or lying on its side here, before
anything reaches Unity.

It renders the BASE kit and the BARBED variant side by side on purpose. The brief
was "add barbed wire ... keeping sizing the same", and the only honest way to show
that is two pieces about the same ground line with a ruler on them - not the
barbed piece alone, which cannot demonstrate that anything stayed put.

Writes into the kit directory:
  preview-lineup.png            every piece, front orthographic, ground line visible
  preview-barbed-compare.png    plain chain-link vs barbed, shared ground line + ruler
  preview-barbed-hero.png       three-quarter perspective, arms and topping
  preview-barbed-closeup.png    tight on the barbs, at a scale where they resolve
  roundtrip-barbed.txt          generated-vs-reimported bounds for every piece

Run:
  blender --background --factory-startup --python preview_barbed_fence_kit.py -- --kit <dir>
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


def add_ruler(x, height, label_step=0.5):
    """
    Horizontal ticks up the left edge at every half metre, as thin boxes.

    A ground line alone makes "which one is taller" a judgement call, and this
    whole render exists to settle exactly that. The ticks are geometry rather than
    an overlay because Blender's stamp text needs a font and a compositor setup
    that would be one more thing to go wrong headlessly.
    """
    ticks = []
    z = label_step
    while z < height:
        bpy.ops.mesh.primitive_cube_add(size=1, location=(x, 0.0, z))
        tick = bpy.context.active_object
        tick.name = "Tick_%.1f" % z
        tick.scale = (0.06, 0.02, 0.006)
        mat = bpy.data.materials.new("M_Tick")
        mat.use_nodes = True
        bsdf = mat.node_tree.nodes.get("Principled BSDF")
        if bsdf:
            # A metre mark is brighter, so the ruler can be read at a glance.
            bright = abs(z % 1.0) < 1e-6
            v = 0.95 if bright else 0.62
            bsdf.inputs["Base Color"].default_value = (v, v, v, 1.0)
        tick.data.materials.append(mat)
        ticks.append(tick)
        z += label_step
    return ticks


# ---------------------------------------------------------------- materials

# UVs on the kit are 1 unit = 1 metre, and the chain-link tile covers exactly
# 0.2 m, so the texture repeats 5x per UV unit.
CHAINLINK_TILE_M = 0.200

# Top of the fabric block shared by both chain-link panels, from
# build_fence_barbed_kit.py's H_FABRIC. Used to CHECK the two panels agree rather
# than to build anything.
FABRIC_TOP_M = 1.80

# The barb spurs' reach off the stranded centreline, restated so the depth report can
# attribute the barbed panel's extra Y to the topping instead of to the fabric.
BARB_REACH_M = 0.030

# The three strands' Y offsets, restated for the same reason: they, not the spurs, set
# how deep the topping is.
STRAND_OFFSETS_Y = (-0.020, 0.0, 0.020)

_MAT_CACHE = {}


def _principled(mat):
    return mat.node_tree.nodes.get("Principled BSDF")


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
    would put the alpha-cutout weave straight back onto the post.

    THE BARBED PANEL USES THE SAME TWO SLOTS, and for the same reason: its post,
    rails, arms and wire are bare galvanised steel in slot 0, and only the woven
    fabric is in slot 1. Painting the wire with the weave texture is the bug the
    slot split exists to prevent - see the is_chainlink_fabric note in
    build_fence_barbed_kit.py.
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
    mesh slot 0 and the chain-link infill comes out as solid steel.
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


# ---------------------------------------------------------------- scene pieces

def place_piece(kit, name, target_x, drop_to_ground=True):
    """Import one FBX, replace its materials, and put it at target_x.

    Returns (objs, lo, hi, slots) with lo/hi measured BEFORE the move, so the
    caller can report the piece's true size independently of where it was placed,
    and slots counted BEFORE the preview's materials replace the FBX's own.
    """
    path = os.path.join(kit, name + ".fbx")
    if not os.path.exists(path):
        return None, None, None, 0

    objs = import_fbx(path)
    if not objs:
        return None, None, None, 0

    lo, hi = world_bounds(objs)
    slots = sum(len(ob.data.materials) for ob in objs)
    for ob in objs:
        set_materials([ob], materials_for(name, kit))

    dz = -lo.z if drop_to_ground else 0.0
    move_objects(objs, Vector((target_x - (lo.x + hi.x) * 0.5, 0.0, dz)))
    return objs, lo, hi, slots


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    kit = r"A:\Zombera\artifacts\blender\fence-kit"
    if "--kit" in argv:
        kit = argv[argv.index("--kit") + 1]

    base_manifest = {}
    base_path = os.path.join(kit, "kit-manifest.json")
    if os.path.exists(base_path):
        with open(base_path) as fh:
            base_manifest = {p["name"]: p for p in json.load(fh)["pieces"]}

    barbed_manifest = {}
    barbed_path = os.path.join(kit, "barbed-manifest.json")
    if os.path.exists(barbed_path):
        with open(barbed_path) as fh:
            barbed_manifest = {p["name"]: p for p in json.load(fh)["pieces"]}

    manifest = dict(base_manifest)
    manifest.update(barbed_manifest)

    fbx_files = sorted(f for f in os.listdir(kit) if f.endswith(".fbx"))
    report = []

    PLAIN = "Fence_Panel_Chainlink_4m"
    BARBED = "Fence_Panel_ChainlinkBarbed_4m"

    # ------------------------------------------------------------ lineup
    clear()
    setup_render(2000, 620)
    add_lights()
    add_ground(200.0)

    spacing = 5.0
    order = sorted(fbx_files, key=lambda n: -manifest.get(n[:-4], {}).get("size_z", 0.0))

    for i, fname in enumerate(order):
        name = fname[:-4]
        target_x = (i - (len(order) - 1) * 0.5) * spacing
        objs, lo, hi, slots = place_piece(kit, name, target_x)
        if objs is None:
            report.append("%s: IMPORT PRODUCED NO MESH" % name)
            continue

        size = hi - lo
        expect = manifest.get(name)

        # slots is counted INSIDE place_piece, before the preview's materials
        # replace the FBX's own; faces/slot uses material_index, which that
        # replacement leaves untouched. Both therefore measure what actually
        # round-tripped rather than what we intended.
        per_slot = {}
        for ob in objs:
            for poly in ob.data.polygons:
                per_slot[poly.material_index] = per_slot.get(poly.material_index, 0) + 1
        slot_txt = ",".join("%d:%d" % (k, per_slot[k]) for k in sorted(per_slot))

        line = "%-32s size=(%.4f, %.4f, %.4f)  base=%.4f  slots=%d  faces/slot=%s" % (
            name, size.x, size.y, size.z, lo.z, slots, slot_txt)
        if expect:
            dx = abs(size.x - expect["size_x"])
            dz = abs(size.z - expect["size_z"])
            line += "  | dX=%.4f dZ=%.4f" % (dx, dz)
        report.append(line)

    cam_width = spacing * len(order)
    bpy.ops.object.camera_add(location=(0.0, -40.0, 1.6))
    cam = bpy.context.active_object
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = cam_width + 3.0
    cam.rotation_euler = (math.radians(90), 0, 0)
    bpy.context.scene.camera = cam
    render_to(os.path.join(kit, "preview-lineup.png"))
    print("PREVIEW_LINEUP=" + os.path.join(kit, "preview-lineup.png"))

    # ------------------------------------------------------------ compare
    # The money shot: the two chain-link panels about a SHARED ground line, with a
    # ruler between them. If sizing had moved, it moves here first.
    compare = [n for n in (PLAIN, BARBED) if os.path.exists(os.path.join(kit, n + ".fbx"))]
    if len(compare) == 2:
        clear()
        setup_render(1200, 900)
        add_lights()
        add_ground(60.0)

        for i, name in enumerate(compare):
            place_piece(kit, name, (i - 0.5) * 5.6)

        # The rulers sit INSIDE the frame. At 5.9 they fell outside the visible
        # span and never rendered at all, which is a silent failure - the sheet
        # looked complete and simply had no ruler in it.
        add_ruler(-5.0, 3.0)
        add_ruler(5.0, 3.0)

        lens_mm = 50.0
        target_w = 10.4
        dist = (target_w * 0.5) * lens_mm / 18.0
        bpy.ops.object.camera_add(location=(0.0, -dist, 1.35))
        ccam = bpy.context.active_object
        ccam.data.type = "PERSP"
        ccam.data.lens = lens_mm
        dirn = Vector((0.0, 0.0, 1.35)) - ccam.location
        ccam.rotation_euler = dirn.to_track_quat("-Z", "Y").to_euler()
        bpy.context.scene.camera = ccam
        render_to(os.path.join(kit, "preview-barbed-compare.png"))
        print("PREVIEW_COMPARE=" + os.path.join(kit, "preview-barbed-compare.png"))

    # ------------------------------------------------------------ hero
    if os.path.exists(os.path.join(kit, BARBED + ".fbx")):
        clear()
        setup_render(1400, 900)
        add_lights()
        add_ground(80.0)
        place_piece(kit, BARBED, 0.0)

        lens_mm = 45.0
        bpy.ops.object.camera_add(location=(2.6, -7.0, 3.4))
        hcam = bpy.context.active_object
        hcam.data.type = "PERSP"
        hcam.data.lens = lens_mm
        dirn = Vector((0.0, 0.0, 1.6)) - hcam.location
        hcam.rotation_euler = dirn.to_track_quat("-Z", "Y").to_euler()
        bpy.context.scene.camera = hcam
        render_to(os.path.join(kit, "preview-barbed-hero.png"))
        print("PREVIEW_HERO=" + os.path.join(kit, "preview-barbed-hero.png"))

    # ------------------------------------------------------------ close-up
    # The lineup CANNOT judge the topping: a 34 mm barb on a 4 m panel is about a
    # pixel. This frames ~1.4 m across 1200 px, so a barb spans ~29 px and the 19 mm
    # wire ~16 px - enough to see that the spurs form a cross.
    #
    # THE ANGLE IS A THREE-QUARTER VIEW, NOT DEAD-ON, and that is for lighting rather
    # than composition. Galvanised steel at 0.75 metallic under a head-on sun mirrors
    # the 0.30 grey world straight back at the lens: measured on the first attempt,
    # the wire rendered at almost exactly the background value and read as an empty
    # frame even though the geometry was provably there. Off-axis, the cylindrical
    # shading has a gradient to show and the wire separates from the sky.
    if os.path.exists(os.path.join(kit, BARBED + ".fbx")):
        clear()
        setup_render(1200, 800)
        add_lights()
        add_ground(40.0)
        place_piece(kit, BARBED, 0.0)

        # The standing post is at the panel's -X edge, i.e. x = -pitch/2 = -2.0.
        post_x = -2.0
        lens_mm = 85.0
        target_w = 1.40
        target = Vector((post_x + 0.62, 0.0, 2.56))
        dist = (target_w * 0.5) * lens_mm / 18.0
        bpy.ops.object.camera_add(location=(target.x + 0.34, -dist, target.z - 0.34))
        ccam = bpy.context.active_object
        ccam.data.type = "PERSP"
        ccam.data.lens = lens_mm
        dirn = target - ccam.location
        ccam.rotation_euler = dirn.to_track_quat("-Z", "Y").to_euler()
        bpy.context.scene.camera = ccam
        render_to(os.path.join(kit, "preview-barbed-closeup.png"))
        print("PREVIEW_CLOSEUP=" + os.path.join(kit, "preview-barbed-closeup.png"))

    with open(os.path.join(kit, "roundtrip-barbed.txt"), "w") as fh:
        fh.write("fence kit round-trip (exported FBX re-imported)\n")
        fh.write("kit=%s\n\n" % kit)
        fh.write("\n".join(report) + "\n")

        # The sizing claim, measured as far as this preview can measure it.
        #
        # Pitch comes from the FBX GEOMETRY, not from the manifests. Only the
        # variant manifest carries a "pitch" key - the base kit's predates it - so
        # reading it from there gave the plain panel 0.000 and reported the pitch
        # as CHANGED, which is the exact opposite of the truth. Measuring both the
        # same way removes the asymmetry instead of patching one side of it.
        fh.write("\n--- sizing contract ---\n")
        measured = {}
        for label, name in (("plain chain-link", PLAIN), ("barbed chain-link", BARBED)):
            entry = manifest.get(name)
            if not entry:
                continue
            path = os.path.join(kit, name + ".fbx")
            objs = import_fbx(path)
            lo, hi = world_bounds(objs)
            for ob in objs:
                bpy.data.objects.remove(ob, do_unlink=True)
            pitch = hi.x - lo.x
            measured[name] = (pitch, entry["size_z"], entry["size_y"])
            fh.write("%-20s panelSpan=%.4f  height=%.3f  depth=%.3f\n" % (
                label, pitch, entry["size_z"], entry["size_y"]))

        plain, barb = measured.get(PLAIN), measured.get(BARBED)
        if plain and barb:
            # DEPTH IS COMPARED ON THE FABRIC, NOT ON THE PANEL'S TOTAL DEPTH. The
            # barbed panel's overall Y is 0.098 against the plain one's 0.095 - but
            # that difference is the barb spurs reaching 0.034 m either side of the
            # stranded centreline, not the fabric block having moved. Comparing totals
            # reported "depth unchanged: False" on a fence whose fence-part is
            # identical, which is exactly the kind of number that starts a wild goose
            # chase. The fabric is 4 mm in both by construction - a builder constant
            # this preview does not re-measure - so what is worth stating from the
            # imports is that the topping is the only thing wider.
            fh.write("fabric depth:        builder constant 0.004 m in both panels;\n"
                     "                     the barbed panel's extra %.4f m of total Y\n"
                     "                     is the barbed topping - %d strands spread\n"
                     "                     %.3f m plus barb spurs - not the fabric block\n"
                     "                     having moved.\n"
                     % (barb[2] - plain[2], len(STRAND_OFFSETS_Y),
                        max(STRAND_OFFSETS_Y) - min(STRAND_OFFSETS_Y)))
            fh.write("fabric/rail block:   builder constant %.2f m in both panels, held\n"
                     "                     at the same height while the post grows,\n"
                     "                     so the rails and weave do not move; not\n"
                     "                     re-measured by this preview.\n"
                     % FABRIC_TOP_M)
            # The module stride is SOCKET spacing, and the sockets are written into the
            # Unity prefabs by FenceKitImporter - they are not in the exported FBX. This
            # preview can read neither, so it must not print a stride it did not check.
            fh.write("\nRUN STRIDE: NOT CHECKED HERE. The stride is the socket spacing\n"
                     "FenceKitImporter writes into the Unity prefabs; this preview reads\n"
                     "the exported FBX and the manifests only, so it never sees a socket\n"
                     "or a prefab. Above it reports the re-imported panel span and the\n"
                     "manifest height and depth - none of which is the module stride.\n")
            fh.write("\nNOTE: panelSpan differs by %.4f m because the barbed topping\n"
                     "overhangs X by its arm projection. That is NOT the module stride.\n"
                     "Renderer bounds are only the fallback used when sockets are absent.\n"
                     % (barb[0] - plain[0]))

    print("PREVIEW_DONE")


main()
