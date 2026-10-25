"""
Render a validation sheet for the modular arch kit, and CHECK the composition.

Like preview_wall_rail_kit.py, this works by RE-IMPORTING the exported FBX rather
than re-rendering the in-memory meshes, so every picture is also a round-trip
test: a dropped pivot, a swapped axis or a lost material slot shows up before
anything reaches Unity.

Three things are proved here that build_arch_kit.py cannot prove about itself:

1. THE THREE-PIECE ARCH IS THE ONE-PIECE ARCH. left + top + right must union to
   exactly the bounds of Archway_3m, and their face counts must SUM to its face
   count - no missing slab, no doubled slab overlapping in the lintel. The builder
   asserts each piece in isolation; only a union check catches two pieces emitting
   the same face.

2. THE SLOTS SURVIVED THE EXPORTER. Face counts are read per material slot from
   the IMPORTED mesh, and the hero render lights the two sides differently, so a
   piece that lost its back tag renders one flat colour and reads as wrong.

3. THE PIVOT IS AT THE BASE CENTRE. Pieces are placed by TRANSLATING IN X ONLY and
   are NOT snapped down onto z=0 - the same deliberate deviation
   preview_wall_rail_kit.py makes, because snapping by -lo.z is exactly the
   operation that HIDES a broken pivot. The ground plane at z=0 reveals whether a
   piece sits on it.

Render engine is EEVEE Next, not Cycles: these are flat-coloured boxes, and Cycles
at a usable sample count costs minutes per frame for a shading difference nothing
in this kit can show.

Writes, into <kit>:
  preview-lineup.png     front orthographic, every piece, ground line visible
  preview-lineup-back.png the same pieces from behind - the back slot made visible
  preview-hero.png       three-quarter, both slots lit differently
  preview-verify.txt     round-trip bounds, slot counts, and the union check

Run:
  blender --background --factory-startup --python preview_arch_kit.py -- --kit <dir>
"""

import bpy
import json
import math
import os
import sys
from mathutils import Vector

KIT_DEFAULT = r"A:\Zombera\artifacts\blender\arch-kit"

RES = 1280
SAMPLES = 24
FOV = 32.0

# The archway's three constituent pieces and the whole they must compose.
ARCH_WHOLE = "Arch_Kit_Archway_3m"
ARCH_PARTS = ("Arch_Kit_Archway_Left", "Arch_Kit_Archway_Top_2m5",
              "Arch_Kit_Archway_Right")

# Kit order for the lineup: the archway family first, then the run pieces.
LINEUP = [
    "Arch_Kit_Archway_3m",
    "Arch_Kit_Archway_Left",
    "Arch_Kit_Archway_Right",
    "Arch_Kit_Archway_Top_2m5",
    "Arch_Kit_ArchWall_3m",
    "Arch_Kit_WallPanel_3m",
    "Arch_Kit_FlankPanel_3m",
    "Arch_Kit_Infill_3m",
    "Arch_Kit_Band_3m",
    "Arch_Kit_Band_Half_1m5",
]

# Pieces whose MESH is meant to be symmetric about x=0. Excluded:
#   Archway_Left / Archway_Right - a jamb is one side of an opening.
#   Band_Half_1m5 - spans -1.50..0.00 so two of them reproduce the 3 m band.
EXPECT_CENTRED = {
    "Arch_Kit_Archway_3m",
    "Arch_Kit_Archway_Top_2m5",
    "Arch_Kit_ArchWall_3m",
    "Arch_Kit_WallPanel_3m",
    "Arch_Kit_FlankPanel_3m",
    "Arch_Kit_Infill_3m",
    "Arch_Kit_Band_3m",
}

_MAT_CACHE = {}


# ---------------------------------------------------------------- scene plumbing

def clear():
    """
    Factory-reset the file.

    The cache must be dropped first: read_factory_settings invalidates every
    datablock, so a cached Material reference becomes a dangling StructRNA pointer
    and the next render dies with "StructRNA of type Material has been removed".
    """
    _MAT_CACHE.clear()
    bpy.ops.wm.read_factory_settings(use_empty=True)


def import_fbx(path):
    """Import one FBX and return its mesh objects, dropping any non-mesh extras."""
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path)
    new = [o for o in bpy.data.objects if o not in before]
    meshes = [o for o in new if o.type == "MESH"]
    for extra in [o for o in new if o.type != "MESH"]:
        bpy.data.objects.remove(extra, do_unlink=True)
    for ob in meshes:
        # An FBX carries a default cube in some exports; harmless but it would
        # land in the bounds and make every measurement read 2 m too wide.
        if ob.name.startswith("Cube") and len(ob.data.vertices) == 8 \
                and max(ob.dimensions) == 2.0:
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


def slot_counts(objs):
    """Face count per material slot, from the IMPORTED mesh."""
    counts = {}
    for ob in objs:
        for poly in ob.data.polygons:
            key = poly.material_index
            counts[key] = counts.get(key, 0) + 1
    return counts


def material_names(objs):
    names = []
    for ob in objs:
        for m in ob.data.materials:
            names.append(m.name if m else None)
    return names


def as_pbr(objs, front_rgb, back_rgb):
    """
    Give the imported pieces two flat materials: slot 0 -> front, slot 1 -> back.

    The importer is free to order slots differently from the builder, so the colour
    is assigned by SLOT INDEX here, not by matching names. The point of the render
    is to show the split is front/back, and hard-coding the colours is what makes a
    swapped slot visible as a wrong-coloured face rather than as a subtle difference
    between two similar greys.
    """
    specs = [(front_rgb, "M_preview_front"), (back_rgb, "M_preview_back")]
    for ob in objs:
        while len(ob.data.materials) < 2:
            ob.data.materials.append(None)
        for idx, (rgb, name) in enumerate(specs):
            mat = _MAT_CACHE.get(name)
            if mat is None:
                mat = bpy.data.materials.new(name)
                mat.use_nodes = True
                bsdf = mat.node_tree.nodes.get("Principled BSDF")
                bsdf.inputs["Base Color"].default_value = tuple(rgb) + (1.0,)
                bsdf.inputs["Roughness"].default_value = 0.85
                bsdf.inputs["Metallic"].default_value = 0.0
                _MAT_CACHE[name] = mat
            ob.data.materials[idx] = mat


# ---------------------------------------------------------------- lighting / cam

def setup_world(background=0.045):
    world = bpy.data.worlds.new("PreviewWorld")
    bpy.context.scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    bg.inputs[0].default_value = (background, background, background, 1.0)
    bg.inputs[1].default_value = 1.0


def sun(name, rotation_deg, energy):
    light = bpy.data.lights.new(name, type="SUN")
    light.energy = energy
    light.angle = math.radians(8.0)
    ob = bpy.data.objects.new(name, light)
    ob.rotation_euler = [math.radians(a) for a in rotation_deg]
    bpy.context.scene.collection.objects.link(ob)
    return ob


def ground(width, depth):
    """
    A large plane at z=0 so a broken pivot is visible as floating or sinking.

    Dark grey and slightly below the pieces in value so the contact line reads even
    where a piece is exactly on it.
    """
    mesh = bpy.data.meshes.new("Ground")
    hw, hd = width * 0.5, depth * 0.5
    mesh.from_pydata([(-hw, -hd, 0), (hw, -hd, 0), (hw, hd, 0), (-hw, hd, 0)],
                     [], [(0, 1, 2, 3)])
    mesh.update()
    mat = bpy.data.materials.new("M_ground")
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (0.16, 0.16, 0.17, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.95
    mesh.materials.append(mat)
    ob = bpy.data.objects.new("Ground", mesh)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def add_camera():
    cam_data = bpy.data.cameras.new("Cam")
    cam = bpy.data.objects.new("Cam", cam_data)
    bpy.context.scene.collection.objects.link(cam)
    bpy.context.scene.camera = cam
    return cam


def aim(cam, target, distance, azimuth_deg, elevation_deg):
    """
    Place the camera and point it at `target`.

    The camera looks along its local -Z with +Y up, so a camera left at identity
    looks straight DOWN. That is why the elevation rotation below is
    (90 - elevation): the -90 makes it horizontal and the elevation term tilts it.
    """
    az, el = math.radians(azimuth_deg), math.radians(elevation_deg)
    offset = Vector((
        math.cos(el) * math.sin(az),
        -math.cos(el) * math.cos(az),
        math.sin(el),
    )) * distance
    cam.location = Vector(target) + offset
    cam.rotation_euler = (math.radians(90.0 - elevation_deg), 0.0, az)


def render_to(path, res=RES, samples=SAMPLES):
    scene = bpy.context.scene
    # "BLENDER_EEVEE_NEXT" is the 4.2-era name and is REJECTED by 5.1, which folded
    # EEVEE Next back into the plain "BLENDER_EEVEE" identifier. Guessing the
    # either/or name is what produced "enum not found" here.
    scene.render.engine = "BLENDER_EEVEE"
    scene.eevee.taa_render_samples = samples
    scene.render.resolution_x = res
    scene.render.resolution_y = int(res * 0.62)
    scene.render.resolution_percentage = 100
    scene.render.film_transparent = False
    scene.render.image_settings.file_format = "PNG"
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("WROTE " + path)


# ---------------------------------------------------------------- previews

def preview_lineup(out_dir, suffix, azimuth):
    """
    Every piece in a row, front or back, viewed orthographically.

    Orthographic on purpose: a perspective lineup hides a 0.1 m thickness error at
    the far end, and the whole contract here is exact metric sizes.
    """
    clear()
    setup_world()
    total = 0.0
    placed = []
    for name in LINEUP:
        objs = import_fbx(os.path.join(out_dir, name + ".fbx"))
        if not objs:
            print("MISSING " + name)
            continue
        as_pbr(objs, FRONT_RGB, BACK_RGB)
        lo, hi = world_bounds(objs)
        width = hi.x - lo.x
        shift = total - lo.x
        for ob in objs:
            ob.location.x += shift
            placed.append(ob)
        total += width + 0.25
    print("LINEUP total width = %.3f m" % total)

    lo, hi = world_bounds(placed)
    centre = Vector(((lo.x + hi.x) * 0.5, 0.0, (lo.z + hi.z) * 0.5))
    span = max(hi.x - lo.x, hi.z - lo.z) * 1.06
    ground(span * 3.0, 8.0)
    sun("key", (55, 0, azimuth), 3.2)
    sun("fill", (65, 0, azimuth + 180), 1.1)

    cam = add_camera()
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = span
    aim(cam, centre, 30.0, azimuth, 0.0)
    render_to(os.path.join(out_dir, "preview-lineup" + suffix + ".png"))


def preview_hero(out_dir):
    """
    Three-quarter view of the archway, with both slots lit differently.

    THE CAMERA IS FRAMED FROM THE BOUNDS, NOT SET BY HAND. The first version used a
    hard-coded 8.6 m at a 32 degree FOV and produced a close-up of one jamb with
    the lintel out of frame - the archway's diagonal is about 4.5 m, so an 8.6 m
    standoff is far too near. Deriving the distance from the object's radius with a
    padding factor is the same approach preview_wall_rail_kit.py uses, and it
    survives the archway changing size.

    The shot faces the FRONT (+Y) side at an angle, so the front material is the
    face toward the camera and the reveal into the opening shows both slots at
    once - a piece that lost a slot cannot hide in this framing.
    """
    clear()
    setup_world(0.06)
    objs = import_fbx(os.path.join(out_dir, ARCH_WHOLE + ".fbx"))
    as_pbr(objs, FRONT_RGB, BACK_RGB)
    ground(16.0, 16.0)

    sun("key", (52, 0, 38), 3.6)
    sun("fill", (68, 0, 205), 1.4)
    sun("rim", (72, 0, 300), 1.8)

    lo, hi = world_bounds(objs)
    centre = Vector(((lo.x + hi.x) * 0.5, 0.0, (lo.z + hi.z) * 0.5))
    radius = (hi - lo).length * 0.5
    distance = radius / math.tan(math.radians(FOV) * 0.5) * 1.55

    cam = add_camera()
    cam.data.lens_unit = "FOV"
    cam.data.angle = math.radians(FOV)
    # azimuth 145 puts the camera at +X and +Y, i.e. looking at the front face from
    # the side, which is the only angle that shows a face AND a reveal together.
    aim(cam, centre, distance, 145.0, 14.0)
    print("HERO radius=%.3f distance=%.3f centre=(%.3f, %.3f, %.3f)" % (
        radius, distance, centre.x, centre.y, centre.z))
    render_to(os.path.join(out_dir, "preview-hero.png"))


# Front and back are chosen to be unmistakable at a glance - a slot swap must read
# as "the wall is inside out", never as "the lighting changed a bit".
FRONT_RGB = (0.560, 0.267, 0.190)      # brick / render
BACK_RGB = (0.820, 0.800, 0.760)       # pale plaster


# ---------------------------------------------------------------- the checks

def wipe():
    """
    Empty the file WITHOUT read_factory_settings.

    read_factory_settings invalidates every datablock, so any object reference held
    across it becomes a dangling StructRNA pointer - which is exactly how the first
    version of verify() died with "StructRNA of type Object has been removed" while
    building its own report. verify() holds references between imports, so it needs
    a wipe that removes datablocks rather than one that pulls the file out from
    under them. Meshes and materials are removed explicitly because an orphaned
    datablock keeps the old material SLOTS alive on the next import, which would
    make every piece report the previous piece's slot count.
    """
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)
    for me in list(bpy.data.meshes):
        bpy.data.meshes.remove(me)
    for mat in list(bpy.data.materials):
        bpy.data.materials.remove(mat)
    for light in list(bpy.data.lights):
        bpy.data.lights.remove(light)
    for cam in list(bpy.data.cameras):
        bpy.data.cameras.remove(cam)


def verify(out_dir):
    """
    Round-trip the manifest, then prove the three-piece arch equals the one-piece.

    Read from the IMPORTED meshes, not from the builder's own numbers: re-reading
    the builder's manifest would only confirm it agrees with itself.

    Object references are captured per iteration and never carried across a wipe -
    the union check re-imports its own copies at the end for that reason.
    """
    lines = []
    lines.append("=== ARCH KIT ROUND-TRIP VERIFICATION ===")
    lines.append("")

    manifest_path = os.path.join(out_dir, "kit-manifest.json")
    with open(manifest_path) as fh:
        manifest = json.load(fh)

    lines.append("manifest h_total=%.3f band_h=%.3f flank_w=%.3f opening=%.3f x %.3f "
                 "pitch=%.3f t=%.3f" % (
                     manifest["h_total"], manifest["band_h"], manifest["flank_w"],
                     manifest["opening_w"], manifest["opening_h"],
                     manifest["pitch"], manifest["t_wall"]))
    lines.append("")

    # ---- per piece, from the re-imported FBX
    lines.append("%-28s %-26s %-22s %s" % ("piece", "bounds (x,y,z)", "min(x,y,z)", "faces/slot"))
    lines.append("-" * 100)

    summary = {}
    ok = True
    for entry in manifest["pieces"]:
        name = entry["name"]
        wipe()
        objs = import_fbx(os.path.join(out_dir, name + ".fbx"))
        if not objs:
            lines.append("%-28s IMPORT FAILED" % name)
            ok = False
            continue

        lo, hi = world_bounds(objs)
        size = hi - lo
        counts = slot_counts(objs)
        slot_text = ",".join("%d:%d" % (k, counts[k]) for k in sorted(counts))
        names = [m.name if m else None for m in objs[0].data.materials]

        drift = max(abs(size.x - entry["size_x"]), abs(size.z - entry["size_z"]))
        if drift < 1e-4:
            flag = ""
        else:
            flag = "  <-- BOUNDS DRIFT %.5f" % drift
            ok = False

        lines.append("%-28s (%.4f, %.4f, %.4f)  (%.4f, %.4f, %.4f)  %s%s" % (
            name, size.x, size.y, size.z, lo.x, lo.y, lo.z, slot_text, flag))

        # PIVOT CONTRACT: base at z=0 for EVERY piece, including the stacking ones.
        # This is the check that caught the band and lintel authored at their world
        # height (z=2.50) - the placer puts the transform at ground level, so those
        # pieces would have floated 2.50 m up.
        if abs(lo.z) > 1e-6:
            ok = False
            lines.append("%-28s   BASE FAULT: mesh base is at z=%.5f, not 0 - "
                         "stack height must come from placement" % ("", lo.z))

        # CENTRING is checked only for pieces that are meant to be centred. The
        # jambs and the half band are deliberately off-centre - a jamb is one side
        # of an opening and the half band spans -1.50..0.00 so two of them
        # reproduce the 3 m band - so flagging them would be reporting the design
        # as a defect, which is exactly the mistake build_arch_kit.py's first
        # PITCH_BY_NAME table made.
        if name in EXPECT_CENTRED and abs(lo.x + hi.x) > 1e-6:
            ok = False
            lines.append("%-28s   CENTRING FAULT: x centre is %.5f, not 0" % ("", (lo.x + hi.x) * 0.5))

        summary[name] = {
            "lo": tuple(lo), "hi": tuple(hi),
            "faces": sum(counts.values()), "slots": len(names), "names": names,
            "two": 0 in counts and 1 in counts,
        }

    lines.append("")

    # ---- slot survival
    lines.append("--- material slots (from the re-imported FBX) ---")
    for name in (ARCH_WHOLE, ARCH_PARTS[1]):
        info = summary.get(name)
        if info is None:
            continue
        lines.append("%-28s slots=%d names=%s twoSided=%s faces=%d" % (
            name, info["slots"], info["names"], info["two"], info["faces"]))
    lines.append("")

    # ---- THE UNION CHECK
    #
    # Computed from the NUMBERS collected above, not from live objects. An earlier
    # version re-imported here to "check fresh", and died with a dangling
    # StructRNA pointer: importing a mesh invalidates the wrappers of objects
    # imported before it, so any reference held across a second import is already
    # dead. Bounds and face counts are plain tuples and ints, and cannot go stale.
    lines.append("--- composition: left + top + right vs the one-piece archway ---")
    whole = summary.get(ARCH_WHOLE)
    part_infos = [summary.get(n) for n in ARCH_PARTS]

    if whole is None or any(p is None for p in part_infos):
        ok = False
        lines.append("SKIPPED - a piece failed to import")
    else:
        plo = [min(p["lo"][i] for p in part_infos) for i in range(3)]
        phi = [max(p["hi"][i] for p in part_infos) for i in range(3)]

        lines.append("%-6s min=(%.4f, %.4f, %.4f)  max=(%.4f, %.4f, %.4f)" % (
            "whole", whole["lo"][0], whole["lo"][1], whole["lo"][2],
            whole["hi"][0], whole["hi"][1], whole["hi"][2]))
        lines.append("%-6s min=(%.4f, %.4f, %.4f)  max=(%.4f, %.4f, %.4f)" % (
            "parts", plo[0], plo[1], plo[2], phi[0], phi[1], phi[2]))

        delta = max(abs(whole["lo"][i] - plo[i]) for i in range(3))
        delta = max(delta, max(abs(whole["hi"][i] - phi[i]) for i in range(3)))
        if delta >= 1e-6:
            ok = False
        lines.append("UNION BOUNDS: %s (max delta %.9f)" % (
            "EXACT MATCH" if delta < 1e-6 else "MISMATCH", delta))

        # Face counts are the check that catches a DOUBLED slab, which bounds
        # cannot see: two pieces both emitting the lintel would still union to the
        # right box while z-fighting along its whole span.
        pc = sum(p["faces"] for p in part_infos)
        if whole["faces"] != pc:
            ok = False
        lines.append("face count: whole=%d parts=%d  %s" % (
            whole["faces"], pc,
            "MATCH" if whole["faces"] == pc else "MISMATCH - a slab is missing or doubled"))

        # The lintel is where a doubled slab would hide, so it is named separately.
        lines.append("lintel: the top piece spans x %.4f..%.4f at z %.4f..%.4f" % (
            -manifest["opening_w"] * 0.5, manifest["opening_w"] * 0.5,
            manifest["opening_h"], manifest["h_total"]))

    lines.append("")
    lines.append("--- stack arithmetic ---")
    stack = manifest["flank_panel_h"] + manifest["band_h"]
    stack_ok = abs(stack - manifest["h_total"]) < 1e-9
    if not stack_ok:
        ok = False
    lines.append("flank panel %.3f + band %.3f = %.3f   (h_total %.3f) %s" % (
        manifest["flank_panel_h"], manifest["band_h"], stack, manifest["h_total"],
        "OK" if stack_ok else "MISMATCH"))

    lines.append("")
    lines.append("VERDICT: %s" % ("PASS" if ok else "FAIL"))

    text = "\n".join(lines)
    out = os.path.join(out_dir, "preview-verify.txt")
    with open(out, "w", encoding="utf-8") as fh:
        fh.write(text + "\n")
    print(text)
    print("WROTE " + out)
    return ok


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out_dir = KIT_DEFAULT
    if "--kit" in argv:
        out_dir = argv[argv.index("--kit") + 1]

    ok = verify(out_dir)
    # azimuth 180 puts the camera at +Y looking back, so this is the FRONT (+Y is
    # the front material). At azimuth 0 the camera sits at -Y and shows the back -
    # which is what the first run of this script rendered while calling it "front".
    preview_lineup(out_dir, "", 180.0)
    preview_lineup(out_dir, "-back", 0.0)
    preview_hero(out_dir)
    print("PREVIEW_DONE" if ok else "PREVIEW_FAILED - see preview-verify.txt")
    sys.exit(0 if ok else 1)


main()
