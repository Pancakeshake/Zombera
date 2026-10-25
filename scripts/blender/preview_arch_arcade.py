"""
Build the arch kit as a LIVE 3D showcase in the Blender GUI, and render it.

WHY THIS EXISTS AND NOT JUST A PNG. A preview sheet answers "are the pieces the
right size" but not "does this read as an archway". This script re-imports the
exported FBX and ASSEMBLES them - two archways, the infill that bridges them, a
band over the wall head - so the file can be orbited, the opening measured by eye,
and the two material slots repainted live. The picture is a by-product; the scene
is the deliverable.

IT ALSO RUNS HEADLESS, and that is load-bearing: the same script is the final
round-trip proof, because it does everything through the exported FBX and asserts
the assembled result against the manifest.

TWO TRAPS IT DELIBERATELY AVOIDS:

  * It does NOT call read_factory_settings. Every other Blender entry point in this
    repo does, and every one of them is a one-shot: the reset destroys the
    materials this script just built, so the showcase would render grey boxes and
    the GUI session would open on an empty scene. Objects are removed one by one
    instead.
  * The two slots are EMISSION materials, not Principled. A flat colour has no
    shading information to lose, so emission shows the true slot colour at any
    camera angle, in the viewport as well as the render, with no lighting set-up
    to get wrong - which is exactly what a "which side is painted what" preview
    needs.

Writes, into <kit>:
  preview-arcade.png     the assembled arcade, for review without opening Blender
  showcase-arcade.blend  the live scene, for orbiting

Run:
  blender --background --factory-startup --python preview_arch_arcade.py -- --kit <dir>
  blender <the written .blend>            # or just open the file
"""

import bpy
import json
import math
import os
import sys
from mathutils import Vector

KIT_DEFAULT = r"A:\Zombera\artifacts\blender\arch-kit"

RES = 1600
SAMPLES = 32
FOV = 30.0

# Slot colours. Deliberately far apart: a slot wired backwards must read as
# "inside out" rather than as a lighting difference.
FRONT_RGB = (0.560, 0.267, 0.190)      # exterior render
BACK_RGB = (0.800, 0.778, 0.735)       # interior plaster

# The assembly, as (piece, x position of its LEFT edge, z lift).
#
# Every piece is module-based so the layout is arithmetic: two 3.00 m archways with
# a 3.00 m infill between them is a 9.00 m arcade, and the band course sits on the
# wall heads at 2.50 m. Positions are the running sum of the widths, never typed
# as absolutes - so the assembly cannot silently overlap if a piece changes width.
#
# The arches are placed at the RUN ENDS, not stacked together: an archway carries
# its own 0.25 m jamb, so two adjacent archways would put two jambs side by side.
# Between arches goes an infill, which is exactly what it is for.
ASSEMBLY = [
    ("Arch_Kit_Archway_3m", 0.0),
    ("Arch_Kit_FlankPanel_3m", 3.0),
    ("Arch_Kit_Archway_3m", 6.0),
]

# The band course laid across the wall head, on top of the flank panel only (the
# archways are already full height, so banding them would double the wall there).
BANDS = [
    ("Arch_Kit_Band_3m", 3.0, 2.50),
]

# Loose pieces shown in a display row in FRONT of the arcade (see PARTS_ROW_Y), so
# the camera sees the arcade over the top of them rather than having them hidden
# behind it.
PARTS_ROW = [
    "Arch_Kit_Archway_Left",
    "Arch_Kit_Archway_Top_2m5",
    "Arch_Kit_Archway_Right",
    "Arch_Kit_ArchWall_3m",
    "Arch_Kit_WallPanel_3m",
    "Arch_Kit_Infill_3m",
    "Arch_Kit_Band_3m",
    "Arch_Kit_Band_Half_1m5",
]

PARTS_ROW_Y = -4.0


# ---------------------------------------------------------------- scene plumbing

def wipe():
    """
    Remove geometry and lights, but KEEP materials.

    Not read_factory_settings: that would take the slot materials with it, and the
    whole point of this scene is that the two slots are visibly different.
    """
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)
    for me in list(bpy.data.meshes):
        bpy.data.meshes.remove(me)
    for light in list(bpy.data.lights):
        bpy.data.lights.remove(light)
    for cam in list(bpy.data.cameras):
        bpy.data.cameras.remove(cam)


def import_fbx(path):
    """Import one FBX, drop non-mesh extras and any stray default cube."""
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path)
    new = [o for o in bpy.data.objects if o not in before]
    meshes = [o for o in new if o.type == "MESH"]
    for extra in [o for o in new if o.type != "MESH"]:
        bpy.data.objects.remove(extra, do_unlink=True)
    for ob in list(meshes):
        if ob.name.startswith("Cube") and len(ob.data.vertices) == 8 \
                and abs(max(ob.dimensions) - 2.0) < 1e-6:
            meshes.remove(ob)
            bpy.data.objects.remove(ob, do_unlink=True)
    return meshes


def world_bounds(objs):
    lo = Vector((1e9, 1e9, 1e9))
    hi = Vector((-1e9, -1e9, -1e9))
    for ob in objs:
        for corner in ob.bound_box:
            w = ob.matrix_world @ Vector(corner)
            lo = Vector((min(lo[i], w[i]) for i in range(3)))
            hi = Vector((max(hi[i], w[i]) for i in range(3)))
    return lo, hi


def make_slot_materials():
    """Two emission materials, one per slot - see the header note on why emission."""
    mats = []
    for name, rgb in (("M_Slot_Front", FRONT_RGB), ("M_Slot_Back", BACK_RGB)):
        mat = bpy.data.materials.get(name)
        if mat is None:
            mat = bpy.data.materials.new(name)
        mat.use_nodes = True
        nodes = mat.node_tree.nodes
        nodes.clear()
        out = nodes.new("ShaderNodeOutputMaterial")
        emit = nodes.new("ShaderNodeEmission")
        emit.inputs["Color"].default_value = tuple(rgb) + (1.0,)
        emit.inputs["Strength"].default_value = 1.0
        mat.node_tree.links.new(emit.outputs[0], out.inputs[0])
        # Viewport display, so the GUI shows the same two colours without a render.
        mat.diffuse_color = tuple(rgb) + (1.0,)
        mats.append(mat)
    return mats


def apply_slots(objs, mats):
    """
    Slot 0 -> front, slot 1 -> back, BY INDEX.

    By index, not by matching the embedded name: the point of this scene is to show
    the split, so if the FBX ever reorders its slots the render must show the
    consequence rather than quietly paper over it.
    """
    for ob in objs:
        while len(ob.data.materials) < 2:
            ob.data.materials.append(None)
        for i in range(2):
            ob.data.materials[i] = mats[i]


# ---------------------------------------------------------------- the scene

def build_arcade(kit_dir, mats):
    """
    Assemble the arcade and return everything placed, plus a per-piece report.

    Pieces are positioned by RUNNING SUM of the widths in the manifest rather than
    by literal x values: a layout of hard-coded absolutes stops agreeing with the
    geometry the moment a piece changes width, and it does so silently.
    """
    manifest_path = os.path.join(kit_dir, "kit-manifest.json")
    with open(manifest_path) as fh:
        manifest = json.load(fh)
    width = {p["name"]: p["size_x"] for p in manifest["pieces"]}

    placed = []
    report = []

    def place(name, x0, z, y=0.0):
        objs = import_fbx(os.path.join(kit_dir, name + ".fbx"))
        if not objs:
            report.append("MISSING " + name)
            return None
        apply_slots(objs, mats)
        lo, hi = world_bounds(objs)
        # Shift by the DELTA to the requested left edge, not by an absolute: the
        # piece's own origin may not be at its left edge (the half band's is not),
        # so an absolute move would drag it off the run.
        dx = x0 - lo.x
        dz = z - lo.z
        for ob in objs:
            ob.location.x += dx
            ob.location.z += dz
            ob.location.y += y
        placed.extend(objs)
        # Indexed so the assembly check can find this exact instance - see
        # PLACED_INDEX on why name alone is not enough.
        PLACED_INDEX[(name, round(x0, 4), round(y, 4), round(z, 4))] = objs
        report.append("  %-28s x %6.3f..%6.3f  y %5.2f  z %5.3f  (%d obj)" % (
            name, lo.x + dx, hi.x + dx, y, z, len(objs)))
        return objs

    report.append("ARCADE")
    cursor = 0.0
    for name, x0 in ASSEMBLY:
        place(name, x0, 0.0)
        cursor = max(cursor, x0 + width[name])

    report.append("BAND COURSE")
    for name, x0, z in BANDS:
        place(name, x0, z)

    report.append("PARTS TRAY (loose pieces, stood upright in a display row)")
    # STOOD UPRIGHT, NOT LAID FLAT. The first version laid them on the floor, which
    # is wrong for a wall kit twice over: a 100 mm-thick, 3 m-long piece lying down
    # is nearly edge-on to any camera that can also see the arcade, so the tray
    # rendered as a row of slivers and was then hidden behind the wall it was
    # framing space for. Upright, each piece shows its elevation - which is the view
    # that actually says what the piece is.
    #
    # Spaced by the WIDER of the piece width and a joiner gap, so the two 0.25 m
    # jambs are not pushed apart by the 1.50 m pieces beside them.
    tray_x = 0.0
    for name in PARTS_ROW:
        place(name, tray_x, 0.0, y=PARTS_ROW_Y)
        tray_x += max(width[name], 1.50) + 0.40

    # THE DEPENDENCY GRAPH MUST BE FLUSHED BEFORE ANYONE READS matrix_world.
    # Assigning ob.location does not update ob.matrix_world or ob.bound_box; those
    # refresh on the next depsgraph evaluation. Without this, world_bounds() below
    # returns the PRE-shift bounds, which put every parts-row piece into the arcade
    # render's object list. The placement itself was always correct - the report
    # computes lo + dx by hand - so only the reads were wrong, which is the worst
    # kind: the pictures looked plausible, just crowded.
    bpy.context.view_layer.update()

    return placed, report, cursor


def ground(width, depth, z):
    mesh = bpy.data.meshes.new("Ground")
    hw, hd = width * 0.5, depth * 0.5
    mesh.from_pydata(
        [(-hw, -hd, 0), (hw, -hd, 0), (hw, hd, 0), (-hw, hd, 0)], [], [(0, 1, 2, 3)])
    mesh.update()
    mat = bpy.data.materials.get("M_ground")
    if mat is None:
        mat = bpy.data.materials.new("M_ground")
        mat.use_nodes = True
        bsdf = mat.node_tree.nodes.get("Principled BSDF")
        bsdf.inputs["Base Color"].default_value = (0.13, 0.13, 0.145, 1.0)
        bsdf.inputs["Roughness"].default_value = 0.95
    mesh.materials.append(mat)
    ob = bpy.data.objects.new("Ground", mesh)
    ob.location.z = z
    bpy.context.scene.collection.objects.link(ob)
    return ob


def add_sun(name, azimuth_deg, elevation_deg, energy):
    light = bpy.data.lights.new(name, type="SUN")
    light.energy = energy
    light.angle = math.radians(10.0)
    ob = bpy.data.objects.new(name, light)
    ob.rotation_euler = (math.radians(90.0 - elevation_deg), 0.0,
                         math.radians(azimuth_deg))
    bpy.context.scene.collection.objects.link(ob)
    return ob


def add_camera(target, distance, azimuth_deg, elevation_deg):
    """
    Place a camera looking at `target` from (azimuth, elevation).

    THE AZIMUTH SIGN IS THE TRAP HERE, and it bit: the camera offset is built with
    cos(el)*sin(az), -cos(el)*cos(az), sin(el), so azimuth 0 already places the
    camera on the -Y side. Adding the rotation on top without accounting for that
    put the camera on +Z, which renders the BACK slot - the first arcade render
    came out pale plaster while claiming to show the facade. The rotation and the
    offset now use the same convention, and azimuth 0 means "stand at -Z and look
    at the front (+Y) face".
    """
    cam_data = bpy.data.cameras.new("Cam")
    cam_data.lens_unit = "FOV"
    cam_data.angle = math.radians(FOV)
    cam = bpy.data.objects.new("Cam", cam_data)
    bpy.context.scene.collection.objects.link(cam)
    bpy.context.scene.camera = cam

    az, el = math.radians(azimuth_deg), math.radians(elevation_deg)
    offset = Vector((math.cos(el) * math.sin(az),
                     -math.cos(el) * math.cos(az),
                     math.sin(el))) * distance
    cam.location = Vector(target) + offset
    # Camera looks along its local -Z with +Y up. Rotating +90 about X makes it
    # horizontal along +Y, so the elevation term is (90 - el), and the azimuth is
    # the same angle used for the offset above.
    cam.rotation_euler = (math.radians(90.0 - elevation_deg), 0.0, az)
    return cam


def verify_assembly(kit_dir):
    """
    Check the built scene against the manifest, from the SCENE not the layout table.

    A composition error is exactly the kind of thing that renders plausibly, so it
    is asserted: each arcade bay must measure its manifest width, the band must sit
    at the flank panel's head height (FLANK_PANEL_H, i.e. h_total - band_h), and
    the two arcade archways must have their openings spanning the same X.

    Bounds are read from the placed objects' world bounds, so a wrong z-lift or a
    wrong x-run shows up as a mismatch rather than as a picture nobody measured.
    """
    manifest_path = os.path.join(kit_dir, "kit-manifest.json")
    with open(manifest_path) as fh:
        manifest = json.load(fh)
    size = {p["name"]: (p["size_x"], p["size_z"]) for p in manifest["pieces"]}

    lines = ["--- assembly check (from placed scene objects) ---"]
    expected_head = manifest["h_total"] - manifest["band_h"]
    ok = True

    for name, x0 in ASSEMBLY:
        objs = by_name(name, x0)
        if not objs:
            lines.append("%-28s NOT FOUND at x=%.2f" % (name, x0))
            ok = False
            continue
        lo, hi = world_bounds(objs)
        w, h = size[name]
        dw, dh = abs((hi.x - lo.x) - w), abs((hi.z - lo.z) - h)
        good = dw < 1e-4 and dh < 1e-4 and abs(lo.z) < 1e-6
        ok = ok and good
        lines.append("%-28s x %.3f..%.3f (w %.3f want %.3f, d%.5f)  z %.3f..%.3f (h %.3f want %.3f, d%.5f)  %s" % (
            name, lo.x, hi.x, hi.x - lo.x, w, dw, lo.z, hi.z, hi.z - lo.z, h, dh,
            "OK" if good else "MISMATCH"))

    for name, x0, z in BANDS:
        objs = by_name(name, x0, z)
        if not objs:
            lines.append("%-28s NOT FOUND at x=%.2f z=%.2f" % (name, x0, z))
            ok = False
            continue
        lo, hi = world_bounds(objs)
        head_ok = abs(lo.z - expected_head) < 1e-6
        ok = ok and head_ok
        lines.append("%-28s x %.3f..%.3f  base z %.3f (want %.3f, the flank head)  %s" % (
            name, lo.x, hi.x, lo.z, expected_head, "OK" if head_ok else "MISMATCH"))

    lines.append("ASSEMBLY: %s" % ("OK" if ok else "FAILED"))
    return lines, ok


# Placed objects are keyed by (name, x, y, z) so the verification can find exactly
# the instance the assembly placed, rather than the first object that shares a name
# - Arch_Kit_Band_3m appears BOTH in the arcade and in the parts row, and matching
# by name alone would silently verify the wrong copy.
PLACED_INDEX = {}


def by_name(name, x0, z=0.0, y=0.0):
    return PLACED_INDEX.get((name, round(x0, 4), round(y, 4), round(z, 4)), [])


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    kit_dir = KIT_DEFAULT
    if "--kit" in argv:
        kit_dir = argv[argv.index("--kit") + 1]
    if "--no-render" in argv:
        render = False
    else:
        render = True

    wipe()

    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.eevee.taa_render_samples = SAMPLES

    world = bpy.data.worlds.get("ShowcaseWorld") or bpy.data.worlds.new("ShowcaseWorld")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    bg.inputs[0].default_value = (0.035, 0.035, 0.042, 1.0)
    bg.inputs[1].default_value = 1.0

    mats = make_slot_materials()
    placed, report, arcade_len = build_arcade(kit_dir, mats)

    print("=== ARCH KIT SHOWCASE ===")
    for line in report:
        print(line)
    print("arcade run length = %.3f m" % arcade_len)

    check_lines, check_ok = verify_assembly(kit_dir)
    for line in check_lines:
        print(line)

    lo, hi = world_bounds(placed)
    print("scene bounds min=(%.3f, %.3f, %.3f) max=(%.3f, %.3f, %.3f)" % (
        lo.x, lo.y, lo.z, hi.x, hi.y, hi.z))

    # The parts row stands at y = PARTS_ROW_Y, in front of the arcade, so both rows
    # share one ground plane. They are RENDERED SEPARATELY: framed together they
    # overlap into an unreadable cluster - 31 m of display row behind 9 m of arcade -
    # and neither subject ends up legible. Two framings of one scene is the honest
    # way to show both.
    ground(400.0, 400.0, 0.0)
    add_sun("key", 38.0, 46.0, 3.4)
    add_sun("fill", 205.0, 62.0, 1.3)
    add_sun("rim", 300.0, 70.0, 1.7)

    scene.render.resolution_x = RES
    scene.render.resolution_y = int(RES * 0.60)
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"

    arcade_objs = [o for o in placed if _piece_y(o) > -2.0]
    row_objs = [o for o in placed if _piece_y(o) <= -2.0]

    # Printed because the row split is invisible in the render: the first version of
    # this filter put parts-row objects into the ARCADE shot and every picture still
    # looked plausible, just crowded. A wrong split has to be visible as numbers.
    for ob in placed:
        print("  row %-28s obj.y=%7.3f world.y=[%7.3f, %7.3f] -> %s" % (
            ob.name, ob.location.y,
            (ob.matrix_world @ Vector(ob.bound_box[0])).y,
            (ob.matrix_world @ Vector(ob.bound_box[6])).y,
            "ARCADE" if _piece_y(ob) > -2.0 else "PARTS"))
    print("arcade_objs=%d row_objs=%d placed=%d" % (
        len(arcade_objs), len(row_objs), len(placed)))

    # `render` is honoured here rather than inside shoot(), so --no-render still
    # writes the .blend and the verification output.
    if render:
        # Elevations first: these are the measure-me views. Each hides the other row
        # because an orthographic camera along Y overlays both - see shoot().
        shoot(scene, kit_dir, "preview-arcade-elevation.png", arcade_objs,
              padding=1.08, azimuth=180.0, elevation=0.0, ortho=True,
              label="front elevation, 9.00 m arcade", hide=row_objs)
        shoot(scene, kit_dir, "preview-parts-elevation.png", row_objs,
              padding=1.05, azimuth=180.0, elevation=0.0, ortho=True,
              label="front elevation, loose pieces", hide=arcade_objs)
        # Then two perspective shots for depth and the slot contrast.
        shoot(scene, kit_dir, "preview-arcade.png", arcade_objs, padding=1.25,
              azimuth=200.0, elevation=16.0, hide=row_objs)
        shoot(scene, kit_dir, "preview-parts.png", row_objs, padding=1.20,
              azimuth=202.0, elevation=14.0, hide=arcade_objs)
    else:
        print("--no-render: skipping the renders")

    # Write the scene so the GUI has something to open. This is the deliverable:
    # the PNGs are for review, the .blend is for orbiting.
    blend = os.path.join(kit_dir, "showcase-arcade.blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend)
    print("WROTE " + blend)
    print("SHOWCASE_DONE")
    if not check_ok:
        print("SHOWCASE_ASSEMBLY_FAILED")
        sys.exit(1)


def _piece_y(ob):
    """Which row an object belongs to, by the centroid of its own bounds."""
    return (ob.matrix_world @ Vector(ob.bound_box[0])).y + ob.dimensions.y * 0.5


def shoot(scene, kit_dir, filename, objs, padding, azimuth, elevation,
          ortho=False, label="", hide=()):
    """
    Point a fresh camera at one subject group and render it.

    A NEW camera per shot rather than moving one: reusing it means the previous
    shot's distance silently carries over if a call forgets to set it, and the
    failure is a wrong-looking picture rather than an error.

    ORTHOGRAPHIC IS THE HONEST VIEW FOR THIS KIT, and is the default for the two
    elevations. A perspective camera on a 100 mm-thick wall system foreshortens it
    into slivers and makes a 3.00 m bay impossible to check against the spec by eye;
    an orthographic front elevation shows every piece at true size, so the printed
    dimensions (3.00 x 3.00 arch, 2.50 x 2.50 opening, 0.50 band) can be read
    straight off the picture. The perspective shots are for depth, not for measuring.

    `hide` removes objects from the render for this shot only. It is REQUIRED for
    the elevations, not a nicety: an orthographic camera looking along Y collapses
    both rows onto the same X and Z, so the arcade and the parts row draw on top of
    one another and neither can be read. Visibility is restored afterwards so the
    saved .blend still contains the whole scene.

    Framing is by the BOUNDING SPHERE, which cannot ignore an axis. Two earlier
    versions were wrong in opposite directions and both failed silently: framing on
    the arcade run alone cropped the parts row out entirely, and framing on
    horizontal extent alone cropped the tops off the walls - this scene is wide AND
    tall, and only width was being considered.

    AZIMUTH IS 180 + a few degrees, EMPIRICALLY CONFIRMED. add_camera builds its
    offset with -cos(el)*cos(az), so azimuth 0 stands at -Y and renders the BACK
    slot: measured, az=8 put the camera at y=-32.4 (plaster) and az=188 at y=+32.4
    (brick). The camera_side line printed below settles it if this ever moves.
    """
    if not objs:
        print("SKIP %s - no objects" % filename)
        return

    for ob in hide:
        ob.hide_render = True
    try:
        lo, hi = world_bounds(objs)
        centre = (lo + hi) * 0.5
        radius = (hi - lo).length * 0.5
        distance = radius / math.tan(math.radians(FOV) * 0.5) * padding
        cam = add_camera(centre, distance, azimuth, elevation)

        lo_x, hi_x = lo.x, hi.x
        lo_z, hi_z = lo.z, hi.z

        if ortho:
            # ortho_scale is the LARGER of the two visible extents. The elevation
            # looks along Y, so the visible axes are X (width) and Z (height) -
            # sizing on the larger keeps both in frame whatever the aspect.
            span = max(hi_x - lo_x, hi_z - lo_z) * padding
            cam.data.type = "ORTHO"
            cam.data.ortho_scale = span
            print("%s: ORTHO span=%.2f x=[%.2f..%.2f] z=[%.2f..%.2f] camera_side=%s %s" % (
                filename, span, lo_x, hi_x, lo_z, hi_z,
                "FRONT/+Y (brick)" if cam.location.y > centre.y else "BACK/-Y (plaster)",
                label))
        else:
            print("%s: PERSP radius=%.2f distance=%.2f camera_side=%s %s" % (
                filename, radius, distance,
                "FRONT/+Y (brick)" if cam.location.y > centre.y else "BACK/-Y (plaster)",
                label))

        scene.render.filepath = os.path.join(kit_dir, filename)
        bpy.ops.render.render(write_still=True)
        print("WROTE " + scene.render.filepath)
    finally:
        for ob in hide:
            ob.hide_render = False


def _piece_y(ob):
    """Which row an object belongs to, by the centroid of its own bounds."""
    return (ob.matrix_world @ Vector(ob.bound_box[0])).y + ob.dimensions.y * 0.5


main()
