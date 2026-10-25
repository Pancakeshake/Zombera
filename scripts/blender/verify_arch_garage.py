"""
Verify the garage fill panel against the arch it fills, and render a garage bay.

THE CLAIM BEING TESTED IS NOT "the panel is 2.50 x 2.50" - the builder already
asserts that against its own derived constants. The claim is that 2.50 x 2.50 is the
OPENING, so the panel actually plugs the hole. Those are different statements, and
only the second one is worth anything: a panel that is exactly 2.50 square is useless
if the opening is 2.55, and the failure is a 25 mm slot down one jamb that no
dimension check would report.

So the opening is MEASURED off the arch prefabs - by sampling where the arch's
material actually is at three heights - and the fill's bounds are compared to it.

Writes, into <kit>:
  preview-garage-fill.png     the panel alone
  preview-garage-bay.png      Left + fill + Right, assembled as a garage bay
  verify-report.txt           round-trip bounds, slots, the opening comparison
  showcase-arch-garage.blend  the bay and the loose panel, live

Run:
  blender --background --factory-startup --python verify_arch_garage.py -- --kit <dir>
"""

import bpy
import json
import math
import os
import sys
from mathutils import Vector

KIT_DEFAULT = r"A:\Zombera\artifacts\blender\arch-garage"
ARCH_KIT_DEFAULT = r"A:\Zombera\artifacts\blender\arch-kit-3m"

RES = 1600
SAMPLES = 32
FOV = 30.0

FILL = "Arch_Kit_Garage_Fill"

# The arch kit pieces that form the opening this panel fills.
ARCH_LEFT = "Arch_Kit_Left"
ARCH_RIGHT = "Arch_Kit_Right"

# The tile is NOT a literal here: the placement below reads it from kit-manifest.json
# (see verify(), which returns the manifest), because a tile copied into this file keeps
# placing pieces on a 3 m grid after the generator has moved to another one.


# ---------------------------------------------------------------- scene plumbing

def wipe(keep_materials=True):
    """
    Remove geometry and lights, keeping materials by default.

    NOT read_factory_settings: that invalidates every datablock, so a reference held
    across it becomes a dangling StructRNA pointer.
    """
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)
    for me in list(bpy.data.meshes):
        bpy.data.meshes.remove(me)
    for light in list(bpy.data.lights):
        bpy.data.lights.remove(light)
    for cam in list(bpy.data.cameras):
        bpy.data.cameras.remove(cam)
    if not keep_materials:
        for mat in list(bpy.data.materials):
            bpy.data.materials.remove(mat)


def import_fbx(path):
    """Import one FBX, dropping non-mesh extras and any stray default cube."""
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


def material_intervals(objs, z, tol=1e-6):
    """
    Exact X intervals where material exists at height `z`, merged.

    The kit is a flat wall, so whether a polygon crosses the plane at `z` is a
    question about its Z extent alone.
    """
    spans = []
    for ob in objs:
        for poly in ob.data.polygons:
            zs = [(ob.matrix_world @ ob.data.vertices[i].co).z for i in poly.vertices]
            xs = [(ob.matrix_world @ ob.data.vertices[i].co).x for i in poly.vertices]
            if min(zs) < z < max(zs):
                spans.append((min(xs), max(xs)))
            elif abs(min(zs) - z) <= tol and abs(max(zs) - z) <= tol:
                spans.append((min(xs), max(xs)))

    spans.sort()
    merged = []
    for lo, hi in spans:
        if merged and lo <= merged[-1][1] + tol:
            merged[-1] = (merged[-1][0], max(merged[-1][1], hi))
        else:
            merged.append((lo, hi))
    return merged


def opening_bounds(objs):
    """
    The arch OPENING as (x0, x1, z0, z1) in the ARCH'S OWN frame.

    Sampled rather than read from the arch's constants on purpose: this is the
    independent side of the comparison. Reading the arch's manifest would compare the
    kit's arithmetic with itself and would keep passing if the arch and the fill were
    both wrong in the same direction.

    THE TOP IS FOUND BY ASKING WHETHER THERE IS MATERIAL AT THE MIDDLE, NOT WHETHER
    THE MATERIAL SPANS THE FULL WIDTH. An earlier version tested "one merged run from
    edge to edge" and reported the opening as 2.5050 tall: at z=0.25 the two LEGS
    already span the piece edge to edge with a gap between them, and because the
    tolerance allowed a sub-millimetre merge, that band read as "full width" and the
    sweep stopped on the first sample.
    """
    lo, hi = world_bounds(objs)
    mid_x = (lo.x + hi.x) * 0.5

    def has_material_at(x, z):
        for iv_lo, iv_hi in material_intervals(objs, z):
            if iv_lo - 1e-6 <= x <= iv_hi + 1e-6:
                return True
        return False

    # The opening's sides: at a height inside the legs there are two runs and the gap
    # between them is the opening.
    ivs = material_intervals(objs, 1.25)
    if len(ivs) != 2:
        return None
    ox0, ox1 = ivs[0][1], ivs[1][0]

    # The opening's top: the lowest sampled z carrying material at the mid-line.
    #
    # The head's underside is a HORIZONTAL face lying exactly at the opening's top,
    # and material_intervals only counts a horizontal face that sits exactly on the
    # sampled z. A sample landing 5 mm below that face therefore finds nothing and the
    # answer comes out as the next sample up - which is why a 400-step sweep reported
    # 2.5050 for a head that is at 2.5000. Asking at 1 mm resolution and accepting the
    # first hit removes the artefact.
    oz1 = None
    step = 0.001
    z = lo.z
    while z <= hi.z + 1e-9:
        if has_material_at(mid_x, z):
            oz1 = z
            break
        z += step
    if oz1 is None:
        return None

    return (ox0, ox1, lo.z, oz1)


def make_slot_materials(tag, front_rgb, back_rgb):
    """
    A slot pair whose colour is modulated by FACING, so geometry shades.

    TAG MATTERS. One pair shared across both kits makes the arch and the fill the same
    grey, so the bay render shows a framed rectangle floating in a grey field and there
    is no way to see that the fill is a SEPARATE PIECE sitting in the arch's opening -
    which is the whole thing the picture is supposed to show. Each kit therefore gets
    its own pair, named for the kit, carrying that kit's authored colours.

    Plain emission was used for the arch kit and is wrong for this piece. Emission
    outputs a constant colour regardless of surface angle, and the rib profile is
    entirely made of surface angle - so a ribbed panel rendered with flat emission
    comes back as a featureless grey rectangle and the ribs are invisible. The first
    render of this piece did exactly that, and it is worth naming because it looks
    like missing geometry rather than a material choice.

    The modulation is a FACING RATIO - the Facing output of a Layer Weight node - not
    a light. It is a property of the mesh, so it is identical in every render and
    every viewport, which is what a validation sheet needs; a real light would make
    the rib contrast depend on where the sun happens to be.
    """
    specs = [(tag + "_Front", front_rgb), (tag + "_Back", back_rgb)]
    mats = []
    for name, rgb in specs:
        mat = bpy.data.materials.get(name)
        if mat is None:
            mat = bpy.data.materials.new(name)
        mat.use_nodes = True
        nodes = mat.node_tree.nodes
        nodes.clear()

        out = nodes.new("ShaderNodeOutputMaterial")
        emit = nodes.new("ShaderNodeEmission")
        layer = nodes.new("ShaderNodeLayerWeight")
        ramp = nodes.new("ShaderNodeValToRGB")

        layer.inputs["Blend"].default_value = 0.5
        ramp.color_ramp.elements[0].position = 0.30
        ramp.color_ramp.elements[0].color = (rgb[0] * 0.45, rgb[1] * 0.45, rgb[2] * 0.45, 1.0)
        ramp.color_ramp.elements[1].position = 0.85
        ramp.color_ramp.elements[1].color = (min(rgb[0] * 1.35, 1.0),
                                             min(rgb[1] * 1.35, 1.0),
                                             min(rgb[2] * 1.35, 1.0), 1.0)

        mat.node_tree.links.new(layer.outputs["Facing"], ramp.inputs["Fac"])
        mat.node_tree.links.new(ramp.outputs["Color"], emit.inputs["Color"])
        mat.node_tree.links.new(emit.outputs[0], out.inputs[0])

        # Viewport display stays the flat slot colour, so the GUI shows which slot is
        # which without the shading getting in the way.
        mat.diffuse_color = tuple(rgb) + (1.0,)
        mats.append(mat)
    return mats


# Authored colours, mirroring each generator's make_materials(). Kept as constants
# here rather than parsed from the FBX so the preview cannot silently drift if an
# importer starts renaming materials.
ARCH_FRONT_RGB = (0.560, 0.267, 0.190)
ARCH_BACK_RGB = (0.800, 0.778, 0.735)
STEEL_FRONT_RGB = (0.400, 0.420, 0.440)
STEEL_BACK_RGB = (0.300, 0.300, 0.310)


def apply_slots(objs, mats):
    """Slot 0 -> front, slot 1 -> back, BY INDEX so a reordered FBX shows up."""
    for ob in objs:
        while len(ob.data.materials) < 2:
            ob.data.materials.append(None)
        for i in range(2):
            ob.data.materials[i] = mats[i]


def move(objs, dx=0.0, dy=0.0, dz=0.0):
    for ob in objs:
        ob.location.x += dx
        ob.location.y += dy
        ob.location.z += dz
    # Assigning ob.location does not refresh matrix_world; it refreshes on the next
    # depsgraph evaluation, and without this flush world_bounds() returns PRE-shift
    # values and every later measurement describes the wrong place.
    bpy.context.view_layer.update()


def place(objs, x0=None, x1=None, y=0.0, z=0.0):
    """Move a group so its left edge (x0) or right edge (x1) lands where asked."""
    lo, hi = world_bounds(objs)
    dx = (x0 - lo.x) if x0 is not None else (x1 - hi.x)
    move(objs, dx=dx, dy=y, dz=z - lo.z)


def set_center_x(objs, cx):
    """
    Move a group so its own X centre lands on `cx`.

    Needed for the fill because the fill is CENTRED on the opening, not anchored to
    an edge: the opening spans 0.25..2.75 of a tile that itself runs 0..3, so the
    fill's centre belongs at 1.50 - the tile's centre. Anchoring the fill to the
    tile's LEFT EDGE, as an earlier version of the showcase did, puts it at -1.25..1.25
    and it misses the opening by 1.5 m, which the report then correctly flagged as a
    1.5 m gap down both jambs. The gap was in the placement, not the piece.
    """
    lo, hi = world_bounds(objs)
    move(objs, dx=cx - (lo.x + hi.x) * 0.5)


# ---------------------------------------------------------------- verification

def wall_face_slots(objs):
    """
    The material index carried by the fill's +Y and -Y wall faces.

    BOTH SLOTS BEING PRESENT IS NOT THE CONTRACT. Presence is satisfied by a single
    polygon, and this piece splits 70/14, so a build that had painted the back faces
    with slot 0 and the edges with slot 1 would still report "both slots used".
    build_arch_garage.py tags slot 0 = +Y and slot 1 = -Y at build time, so the two
    faces that are actually painted differently are the two read here. World normals,
    because the exported FBX carries its Z-up geometry under a -90 deg X node.
    """
    front = back = None
    for ob in objs:
        rot = ob.matrix_world.to_3x3()
        for poly in ob.data.polygons:
            n = (rot @ poly.normal).normalized()
            if n.y > 0.5 and front is None:
                front = poly.material_index
            elif n.y < -0.5 and back is None:
                back = poly.material_index
    return front, back


def verify(kit_dir, arch_dir, lines):
    with open(os.path.join(kit_dir, "kit-manifest.json")) as fh:
        manifest = json.load(fh)
    entry = manifest["pieces"][0]

    lines.append("=== GARAGE FILL VERIFICATION ===")
    lines.append("")
    lines.append("fill declares  %.3f x %.3f, ribbed %.0f bands, panel %.3f thick" % (
        manifest["opening_w"], manifest["opening_h"], manifest["n_ribs"],
        manifest["panel_t"]))
    lines.append("")

    ok = True

    # ---- the fill, round-tripped
    wipe(keep_materials=False)
    fill = import_fbx(os.path.join(kit_dir, entry["name"] + ".fbx"))
    if not fill:
        lines.append("FILL IMPORT FAILED")
        return None, None, False, manifest

    flo, fhi = world_bounds(fill)
    fsize = fhi - flo
    counts = {}
    for ob in fill:
        for poly in ob.data.polygons:
            counts[poly.material_index] = counts.get(poly.material_index, 0) + 1
    names = [m.name if m else None for m in fill[0].data.materials]
    front_slot, back_slot = wall_face_slots(fill)
    declared = {int(k): v for k, v in entry["faces_per_slot"].items()}

    lines.append("%-24s size=(%.4f, %.4f, %.4f) min=(%.4f, %.4f, %.4f)" % (
        entry["name"], fsize.x, fsize.y, fsize.z, flo.x, flo.y, flo.z))
    lines.append("%-24s slots=%s faces/slot=%s" % (
        "", names, ",".join("%d:%d" % (k, counts[k]) for k in sorted(counts))))

    for label, good in (
            ("width matches the declared opening", abs(fsize.x - manifest["opening_w"]) < 1e-4),
            ("height matches the declared opening", abs(fsize.z - manifest["opening_h"]) < 1e-4),
            ("mesh base at z=0", abs(flo.z) < 1e-6),
            ("centred in X", abs(flo.x + fhi.x) < 1e-6),
            ("within the wall envelope", fsize.y <= entry["t_wall"] + 1e-4),
            ("both slots used", 0 in counts and 1 in counts),
            ("per-slot face counts match the manifest", counts == declared),
            ("slot 0 on the +Y wall face, slot 1 on the -Y",
             front_slot == 0 and back_slot == 1)):
        ok = ok and good
        lines.append("  %-38s %s" % (label, "OK" if good else "FAILED"))

    # ---- the arch, and the opening MEASURED off it
    wipe(keep_materials=False)
    arch = import_fbx(os.path.join(arch_dir, ARCH_LEFT + ".fbx"))
    arch += import_fbx(os.path.join(arch_dir, ARCH_RIGHT + ".fbx"))
    if not arch:
        lines.append("ARCH IMPORT FAILED - cannot verify the fill against its opening")
        return None, None, False, manifest

    # Assemble the arch: the Left piece at 0..3 and the Right mirrored onto it. Both
    # halves span the full tile in X, so they are OVERLAID rather than chained.
    lo, hi = world_bounds(arch)
    lines.append("")
    lines.append("arch halves imported: %d object(s), bounds x=[%.3f..%.3f] z=[%.3f..%.3f]" % (
        len(arch), lo.x, hi.x, lo.z, hi.z))

    opening = opening_bounds(arch)
    if opening is None:
        lines.append("COULD NOT MEASURE THE OPENING - sampling found no 2-run/1-run split")
        return None, None, False, manifest

    ox0, ox1, oz0, oz1 = opening
    # EXPRESS THE OPENING RELATIVE TO THE ARCH'S MID-LINE. The arch's mesh runs
    # 0.00..3.00 with the opening at 0.25..2.75, while the fill is centred on its own
    # mid-line at -1.25..+1.25. Comparing those two raw frames reported a 1.5 m gap
    # down each jamb on a panel that fits perfectly - the frames differed, not the
    # geometry. Re-basing on the arch's centre puts both in the same frame, which is
    # the frame the fill actually lands in once the placer positions it.
    a_lo, a_hi = world_bounds(arch)
    a_mid = (a_lo.x + a_hi.x) * 0.5
    ox0 -= a_mid
    ox1 -= a_mid

    lines.append("")
    lines.append("arch mid-line x=%.4f; opening re-based into the fill's frame:" % a_mid)
    lines.append("MEASURED opening  x=[%.4f..%.4f] (%.4f wide)  z=[%.4f..%.4f] (%.4f tall)" % (
        ox0, ox1, ox1 - ox0, oz0, oz1, oz1 - oz0))
    lines.append("FILL bounds       x=[%.4f..%.4f] (%.4f wide)  z=[%.4f..%.4f] (%.4f tall)" % (
        flo.x, fhi.x, fsize.x, flo.z, fhi.z, fsize.z))

    # THE COMPARISON THAT MATTERS. A millimetre of tolerance, because the point is
    # that there is no slot down the jamb.
    dx0 = abs(flo.x - ox0)
    dx1 = abs(fhi.x - ox1)
    dz1 = abs(fhi.z - oz1)
    fits = max(dx0, dx1, dz1) < 1e-3
    ok = ok and fits
    lines.append("")
    lines.append("  jamb left   fill.x0 %.4f vs opening %.4f   gap %.6f" % (flo.x, ox0, dx0))
    lines.append("  jamb right  fill.x1 %.4f vs opening %.4f   gap %.6f" % (fhi.x, ox1, dx1))
    lines.append("  head        fill.z1 %.4f vs opening %.4f   gap %.6f" % (fhi.z, oz1, dz1))
    lines.append("  FILL PLUGS THE OPENING: %s" % ("YES" if fits else "NO"))
    if not fits:
        lines.append("  (a gap here is a visible slot down a jamb or under the head)")

    lines.append("")
    lines.append("VERDICT: %s" % ("OK" if ok else "FAILED"))
    return fill, arch, ok, manifest


# ---------------------------------------------------------------- rendering

def ground(width, depth):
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


def add_camera(centre, distance, azimuth_deg, elevation_deg, fov):
    cam_data = bpy.data.cameras.new("Cam")
    cam_data.lens_unit = "FOV"
    cam_data.angle = math.radians(fov)
    cam = bpy.data.objects.new("Cam", cam_data)
    bpy.context.scene.collection.objects.link(cam)
    bpy.context.scene.camera = cam

    az, el = math.radians(azimuth_deg), math.radians(elevation_deg)
    offset = Vector((math.cos(el) * math.sin(az),
                     -math.cos(el) * math.cos(az),
                     math.sin(el))) * distance
    cam.location = Vector(centre) + offset
    cam.rotation_euler = (math.radians(90.0 - elevation_deg), 0.0, az)
    return cam


def shoot(scene, kit_dir, filename, objs, fov=FOV, dist_scale=1.0, padding=1.15,
          azimuth=186.0, elevation=13.0, hide=(), label=""):
    """
    Frame by the BOUNDING SPHERE and render.

    The standoff is a calibrated multiplier, not the textbook radius/tan(fov/2):
    measured repeatedly for this project, Blender's camera.angle does not mean the
    frame height here, so a formula-derived distance crops or over-frames. dist_scale
    is set from rendered output.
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
        distance = radius / math.tan(math.radians(fov) * 0.5) * padding * dist_scale
        cam = add_camera(centre, distance, azimuth, elevation, fov)
        if cam.location.z < 0.6:
            cam.location.z = 0.6

        print("%s: fov=%.1f dist=%.2f x=[%.2f..%.2f] z=[%.2f..%.2f] camera_side=%s %s" % (
            filename, fov, distance, lo.x, hi.x, lo.z, hi.z,
            "FRONT/+Y" if cam.location.y > centre.y else "BACK/-Y", label))

        scene.render.filepath = os.path.join(kit_dir, filename)
        bpy.ops.render.render(write_still=True)
        print("WROTE " + scene.render.filepath)
    finally:
        for ob in hide:
            ob.hide_render = False


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    kit_dir = KIT_DEFAULT
    arch_dir = ARCH_KIT_DEFAULT
    if "--kit" in argv:
        kit_dir = argv[argv.index("--kit") + 1]
    if "--arch" in argv:
        arch_dir = argv[argv.index("--arch") + 1]
    render = "--no-render" not in argv

    wipe(keep_materials=False)

    lines = []
    fill, arch, ok, manifest = verify(kit_dir, arch_dir, lines)
    tile = manifest["tile"]
    text = "\n".join(lines)
    print(text)
    with open(os.path.join(kit_dir, "verify-report.txt"), "w", encoding="utf-8") as fh:
        fh.write(text + "\n")
    print("WROTE " + os.path.join(kit_dir, "verify-report.txt"))

    if fill is None:
        print("VERIFY_FAILED_EARLY")
        sys.exit(1)

    # ---- showcase: a garage bay, plus the panel on its own
    arch_mats = make_slot_materials("M_Preview_Arch", ARCH_FRONT_RGB, ARCH_BACK_RGB)
    steel_mats = make_slot_materials("M_Preview_Garage", STEEL_FRONT_RGB, STEEL_BACK_RGB)
    wipe(keep_materials=True)

    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.eevee.taa_render_samples = SAMPLES
    world = bpy.data.worlds.get("GarageWorld") or bpy.data.worlds.new("GarageWorld")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    bg.inputs[0].default_value = (0.035, 0.035, 0.042, 1.0)
    bg.inputs[1].default_value = 1.0

    ground(400.0, 400.0)
    add_sun("key", 38.0, 46.0, 3.4)
    add_sun("fill", 205.0, 62.0, 1.3)
    add_sun("rim", 300.0, 70.0, 1.7)

    scene.render.resolution_x = RES
    scene.render.resolution_y = int(RES * 0.60)
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"

    def load(path, name, mats):
        objs = import_fbx(os.path.join(path, name + ".fbx"))
        apply_slots(objs, mats)
        return objs

    # The bay: both arch halves laid on the same tile, then the fill on the OPENING's
    # mid-line. Each kit keeps its own slot pair so the fill reads as a separate piece
    # rather than blending into the arch around it.
    bay_l = load(arch_dir, ARCH_LEFT, arch_mats)
    bay_r = load(arch_dir, ARCH_RIGHT, arch_mats)
    bay_fill = load(kit_dir, FILL, steel_mats)
    for g in (bay_l, bay_r):
        place(g, x0=-tile * 0.5)
    set_center_x(bay_fill, 0.0)
    bay = bay_l + bay_r + bay_fill

    # The loose panel, off to the side, so it can be inspected on its own.
    loose = load(kit_dir, FILL, steel_mats)
    place(loose, x0=-tile * 0.5, y=-6.0)

    if render:
        # 2.2x padding, not 1.35: the fill panel is 2.50 x 2.50 inside a 3.00 x 3.00
        # tile, so it SUBTENDS almost the whole bay. Framing on the group's bounding
        # sphere alone packed the camera onto the panel and the arch around it came out
        # as a thin edge on each side - a picture of a garage door with no wall, which
        # cannot show that the panel fits the opening.
        shoot(scene, kit_dir, "preview-garage-bay.png", bay, padding=2.2,
              azimuth=190.0, elevation=12.0, hide=loose,
              label="garage bay: arch + fill panel")
        shoot(scene, kit_dir, "preview-garage-fill.png", loose, fov=20.0,
              dist_scale=1.32, padding=1.15, azimuth=186.0, elevation=10.0,
              hide=bay, label="the fill panel alone")

    blend = os.path.join(kit_dir, "showcase-arch-garage.blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend)
    print("WROTE " + blend)
    print("VERIFY_DONE")
    if not ok:
        print("VERIFY_VERDICT_FAILED")
        # Blender's --python does not fail the process on a clean return, so the verdict
        # has to become the exit status or a gate can only be read by a human.
        sys.exit(1)


main()
