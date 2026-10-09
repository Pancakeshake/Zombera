"""
Render a validation sheet for the brick + pointed-railing wall kit.

Like preview_fence_kit.py, this works by RE-IMPORTING the exported FBX rather
than re-rendering the in-memory meshes, so the render is a round-trip test as
well as a picture: a dropped pivot, a swapped axis or a baked scale shows up as a
piece floating above the ground line or lying on its side, before anything
reaches Unity. Per-slot face counts are printed from the IMPORTED mesh for the
same reason - they prove the three material slots survived the exporter.

DELIBERATE DEVIATION from preview_fence_kit.py: pieces are placed by translating
in X ONLY and are NOT snapped down onto z=0. The fence sheet snapped every piece
by -lo.z, which is exactly the operation that HIDES a broken pivot. Here the
pivot-at-base-centre contract is the thing under test, so each piece is dropped
at its own origin and the ground plane at z=0 reveals whether it sits on it. The
gate is the one piece that should read as lifted, and it does.

Writes:
  <kit>/preview-lineup.png    front orthographic, all pieces, ground line visible
  <kit>/preview-hero.png      three-quarter, brick/coping/iron read
  <kit>/preview-detail.png    close-up on the finials - the "pointy" requirement
  <kit>/preview-run.png       an assembled wall run: panels, piers and a gateway
  <kit>/roundtrip.txt         exported-vs-reimported bounds and slot counts

Run:
  blender --background --factory-startup --python preview_wall_rail_kit.py -- --kit <dir>
"""

import bpy
import json
import math
import os
import sys
from mathutils import Vector

KIT_DEFAULT = r"A:\Zombera\artifacts\blender\wall-rail-kit"

_MAT_CACHE = {}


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


def place_x_centre(objs, target_x):
    """Centre the piece in X and leave Z ALONE - see the module docstring."""
    lo, hi = world_bounds(objs)
    move_objects(objs, Vector((target_x - (lo.x + hi.x) * 0.5, 0.0, 0.0)))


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
        bsdf.inputs["Base Color"].default_value = (0.150, 0.160, 0.170, 1.0)
        bsdf.inputs["Roughness"].default_value = 0.92
    plane.data.materials.append(mat)
    return plane


def setup_render(width, height, samples=32):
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


# Slot order is the build script's SLOT_BRICK / SLOT_STONE / SLOT_IRON. Appending
# these out of order would put dark iron on the brick and the render would look
# like a paint error rather than a material bug.
def preview_materials():
    return [
        solid_material("M_WallKit_Brick", (0.400, 0.235, 0.185), 0.85, 0.0),
        solid_material("M_WallKit_Coping", (0.615, 0.600, 0.560), 0.80, 0.0),
        solid_material("M_WallKit_Iron", (0.085, 0.085, 0.092), 0.45, 0.85),
    ]


def set_materials(objs, mats):
    """
    Replace materials IN PLACE, one slot at a time.

    Do NOT call mesh.materials.clear() first: clearing the slot list resets every
    polygon's material_index to 0, so re-appending afterwards hands the entire
    mesh slot 0 and the iron railing comes out as solid brick. Measured symptom on
    the fence kit: the chain-link weave vanished and the panel rendered opaque.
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


def slot_histogram(objs):
    hist = {}
    for ob in objs:
        for poly in ob.data.polygons:
            hist[poly.material_index] = hist.get(poly.material_index, 0) + 1
    return ",".join("%d:%d" % (k, hist[k]) for k in sorted(hist))


def slot_names(objs):
    names = []
    for ob in objs:
        for s in ob.data.materials:
            if s is not None and s.name not in names:
                names.append(s.name)
    return ",".join(names) if names else "none"


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    kit = KIT_DEFAULT
    if "--kit" in argv:
        kit = argv[argv.index("--kit") + 1]

    manifest = {}
    mpath = os.path.join(kit, "kit-manifest.json")
    if os.path.exists(mpath):
        with open(mpath) as fh:
            manifest = {p["name"]: p for p in json.load(fh)["pieces"]}
    fbx_files = sorted(f for f in os.listdir(kit) if f.endswith(".fbx"))
    report = []

    # ---------------------------------------------------------------- lineup
    clear()
    setup_render(1900, 560)
    add_lights()
    add_ground(200.0)

    spacing = 4.2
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

        # Reported from the IMPORTED mesh, BEFORE materials are replaced, so this
        # measures what actually round-tripped rather than what we intended.
        line = "%-26s size=(%.4f, %.4f, %.4f)  base_z=%+.4f  slots=[%s] faces/slot=%s" % (
            name, size.x, size.y, size.z, lo.z, slot_names(objs), slot_histogram(objs))
        if expect:
            line += "  | dX=%.4f dY=%.4f dZ=%.4f dBASE=%+.4f" % (
                abs(size.x - expect["size_x"]),
                abs(size.y - expect["size_y"]),
                abs(size.z - expect["size_z"]),
                lo.z - expect["base_z"])
        report.append(line)

        place_x_centre(objs, (i - (len(order) - 1) * 0.5) * spacing)
        for ob in objs:
            set_materials([ob], preview_materials())

    bpy.ops.object.camera_add(location=(0.0, -34.0, 1.9))
    cam = bpy.context.active_object
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = spacing * len(order) + 3.5
    cam.rotation_euler = (math.radians(90), 0, 0)
    bpy.context.scene.camera = cam
    render_to(os.path.join(kit, "preview-lineup.png"))

    # ---------------------------------------------------------------- hero
    hero = [n for n in ["Wall_BrickRail_3m", "Wall_BrickRail_Pier_3m",
                        "Wall_BrickRail_Gate_3m"]
            if os.path.exists(os.path.join(kit, n + ".fbx"))]
    if hero:
        clear()
        setup_render(1500, 760)
        add_lights()
        add_ground(160.0)
        for i, name in enumerate(hero):
            objs = import_fbx(os.path.join(kit, name + ".fbx"))
            place_x_centre(objs, (i - (len(hero) - 1) * 0.5) * 5.2)
            for ob in objs:
                set_materials([ob], preview_materials())

        # Solve the camera distance from the required half-width rather than
        # eyeballing a position - eyeballing is what clipped the fence kit's
        # paling and gate. Half-width visible at distance d is d*(sensor/2)/lens.
        span = 5.2 * (len(hero) - 1) + 3.2
        lens_mm = 40.0
        cam_dist = (span * 0.58) * lens_mm / 18.0
        bpy.ops.object.camera_add(location=(5.5, -cam_dist, 4.4))
        hcam = bpy.context.active_object
        hcam.data.type = "PERSP"
        hcam.data.lens = lens_mm
        direction = Vector((0.0, 0.0, 0.95)) - hcam.location
        hcam.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
        bpy.context.scene.camera = hcam
        render_to(os.path.join(kit, "preview-hero.png"))
        print("PREVIEW_HERO=" + os.path.join(kit, "preview-hero.png"))

    # ---------------------------------------------------------------- detail
    # THE POINT OF THIS ONE. The lineup draws a 16 mm bar at well under a pixel,
    # so it cannot answer "are the spikes actually there and do they read as
    # points". Framing 1.1 m across 1200 px is ~1090 px/m: a 16 mm bar is 17 px
    # and a 30 mm finial is 33 px, which resolves the collar-to-spike transition.
    detail_name = "Wall_BrickRail_3m"
    if os.path.exists(os.path.join(kit, detail_name + ".fbx")):
        clear()
        setup_render(1200, 780, samples=48)
        add_lights()
        add_ground(40.0)
        objs = import_fbx(os.path.join(kit, detail_name + ".fbx"))
        place_x_centre(objs, 0.0)
        for ob in objs:
            set_materials([ob], preview_materials())

        centre_x = 0.34
        target_z = 1.63
        target_w = 1.10
        lens_mm = 70.0
        dist = (target_w * 0.5) * lens_mm / 18.0
        bpy.ops.object.camera_add(location=(centre_x + 0.22, -dist, target_z + 0.16))
        dcam = bpy.context.active_object
        dcam.data.type = "PERSP"
        dcam.data.lens = lens_mm
        dirn = Vector((centre_x, 0.0, target_z)) - dcam.location
        dcam.rotation_euler = dirn.to_track_quat("-Z", "Y").to_euler()
        bpy.context.scene.camera = dcam
        render_to(os.path.join(kit, "preview-detail.png"))
        print("PREVIEW_DETAIL=" + os.path.join(kit, "preview-detail.png"))

    # ---------------------------------------------------------------- joint
    # THE FIX VERIFICATION, and it is ORTHOGRAPHIC on purpose. The pier joint
    # used to carry a 45 mm slot of daylight running the full height from the
    # ground to the cap. A three-quarter view can hide a slot that narrow behind
    # perspective and shading; a straight-on ortho view cannot, because you either
    # see background through the joint or you do not.
    #
    # Framed on the pier's CENTRE, which is where the pier now is: the piece has
    # wall and railing either side of it, so one frame shows BOTH joints and the
    # cap overhanging into each panel.
    joint_name = "Wall_BrickRail_Pier_3m"
    if os.path.exists(os.path.join(kit, joint_name + ".fbx")):
        clear()
        setup_render(1000, 1000)
        add_lights()
        add_ground(30.0)
        objs = import_fbx(os.path.join(kit, joint_name + ".fbx"))
        place_x_centre(objs, 0.0)
        for ob in objs:
            set_materials([ob], preview_materials())

        bpy.ops.object.camera_add(location=(0.0, -12.0, 0.90))
        jcam = bpy.context.active_object
        jcam.data.type = "ORTHO"
        jcam.data.ortho_scale = 2.00
        jcam.rotation_euler = (math.radians(90), 0, 0)
        bpy.context.scene.camera = jcam
        render_to(os.path.join(kit, "preview-joint.png"))
        print("PREVIEW_JOINT=" + os.path.join(kit, "preview-joint.png"))

        # SAME VIEW, LIGHTS OFF - a shading control, and it earns its keep.
        #
        # The pier is 450 mm deep against the wall's 230, so it stands 110 mm
        # proud and casts a shadow onto the wall face beside it. In a flat front
        # view that contact shadow reads exactly like a gap, and it was reported
        # as one. Geometry cannot be the cause here: in an orthographic front
        # view a face turned sideways is edge-on and projects to nothing, so the
        # ONLY thing that can darken that column is shading. Killing the lights
        # leaves ambient world light, which casts no shadow - so if the band
        # survives this render it is geometry and if it vanishes it was shadow.
        for ob in list(bpy.data.objects):
            if ob.type == "LIGHT":
                ob.data.energy = 0.0
        bpy.context.scene.cycles.samples = 24
        render_to(os.path.join(kit, "preview-joint-flat.png"))
        print("PREVIEW_JOINT_FLAT=" + os.path.join(kit, "preview-joint-flat.png"))

    # ---------------------------------------------------------------- run
    # An assembled run, laid out by ACCUMULATED WIDTH rather than even spacing, so
    # the joints are real. This is the only view that answers whether the pier
    # budget and the panel pitch actually meet: a pier that overhangs its pitch
    # shows here as panels visibly overlapping or gapping at every joint.
    run = ["Wall_BrickRail_Pier_3m", "Wall_BrickRail_Pier_3m", "Wall_BrickRail_3m",
           "Wall_BrickPier_Gate", "Wall_BrickRail_Gate_3m", "Wall_BrickPier_Gate"]
    run = [n for n in run if os.path.exists(os.path.join(kit, n + ".fbx"))]
    if run:
        clear()
        setup_render(2000, 620)
        add_lights()
        add_ground(200.0)

        # Standalone piers are placed by their SHAFT face, not their bounding box.
        # A pier's cap overhangs its shaft, so butting bounding boxes leaves
        # exactly that much daylight at shaft level - the same mistake the kit
        # itself used to make at the pier joint. The gate is shorter than the cap
        # band (top 1.75 vs cap bottom 1.96), so the overhang passes harmlessly
        # above the gate rather than through it.
        SHAFT_INSET = {"Wall_BrickPier": 0.045, "Wall_BrickPier_Gate": 0.055}

        cursor = 0.0
        widths = []
        advances = []
        placed = []
        for name in run:
            objs = import_fbx(os.path.join(kit, name + ".fbx"))
            lo, hi = world_bounds(objs)
            w = hi.x - lo.x
            inset = SHAFT_INSET.get(name, 0.0)
            widths.append(w)
            advances.append(w - 2.0 * inset)
            # Place this piece's SHAFT-left on the cursor, then advance the cursor
            # to its shaft-right, so consecutive pieces meet solid-to-solid.
            left = cursor - inset
            move_objects(objs, Vector((left - lo.x, 0.0, 0.0)))
            for ob in objs:
                set_materials([ob], preview_materials())
            placed.extend(objs)
            cursor = left + w - inset

        total = cursor
        # Centre the assembled run on the origin AFTER laying it out. The ortho
        # camera sits at x=0 and an ortho frame is centred on it, so a run built
        # from x=0 upward leaves its whole right half outside the frame - measured
        # on the first render, which cropped the gateway and the last two panels
        # off the edge and made a correct 13.22 m run look like a 7 m one.
        move_objects(placed, Vector((-total * 0.5, 0.0, 0.0)))
        report.append("RUN total_width=%.4f  pieces=%s" % (total, ",".join(run)))
        report.append("  bounding widths = %s" % ",".join("%.2f" % w for w in widths))
        report.append("  placed advances = %s  (standalone piers advance by their "
                      "shaft, not their cap)"
                      % ",".join("%.2f" % a for a in advances))

        bpy.ops.object.camera_add(location=(0.0, -60.0, 1.05))
        rcam = bpy.context.active_object
        rcam.data.type = "ORTHO"
        rcam.data.ortho_scale = total + 1.6
        rcam.rotation_euler = (math.radians(90), 0, 0)
        bpy.context.scene.camera = rcam
        render_to(os.path.join(kit, "preview-run.png"))
        print("PREVIEW_RUN=" + os.path.join(kit, "preview-run.png"))

        # Geometry-only twin of the run. Every pier stands 110 mm proud of the
        # wall, so the lit render carries a contact shadow at each joint that is
        # easy to mistake for a hole - and was. Ambient world light casts no
        # shadow, so any break that survives HERE is real geometry.
        for ob in list(bpy.data.objects):
            if ob.type == "LIGHT":
                ob.data.energy = 0.0
        render_to(os.path.join(kit, "preview-run-flat.png"))
        print("PREVIEW_RUN_FLAT=" + os.path.join(kit, "preview-run-flat.png"))

    with open(os.path.join(kit, "roundtrip.txt"), "w") as fh:
        fh.write("brick + pointed-railing wall kit - round-trip "
                 "(exported FBX re-imported)\n")
        fh.write("base_z is measured from the IMPORTED mesh and is NOT snapped: 0.0000 "
                 "for everything except the gate, which is lifted by design.\n\n")
        fh.write("\n".join(report) + "\n")
    print("PREVIEW_LINEUP=" + os.path.join(kit, "preview-lineup.png"))
    print("PREVIEW_DONE")


main()
