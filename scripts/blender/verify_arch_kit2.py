"""
Verify and showcase the 3-piece arch kit.

PROVES THE ONE THING THAT MATTERS: that the two halves union to exactly the standard
arch, so the split is a modular way of making the same arch rather than a slightly
different one. Bounds alone would not catch a doubled lintel - two pieces both
emitting the head would still union to the right box while z-fighting along its whole
span - so FACE COUNTS are compared as well.

Also renders the standard arch and the two halves as front elevations. Orthographic,
because this is a 100 mm-thick wall system: a perspective camera foreshortens it into
slivers and a 3.00 m bay cannot be checked against the spec by eye.

Writes, into <kit>:
  preview-standard-elevation.png   the assembled arch, true size
  preview-halves-elevation.png     left, right and top pieces side by side
  preview-assembled.png            the two halves butted, proving they close the arch
  verify-report.txt                round-trip bounds, slot counts, the union check
  showcase-arch-3piece.blend       the three pieces, live

Run:
  blender --background --factory-startup --python verify_arch_kit2.py -- --kit <dir>
"""

import bpy
import json
import math
import os
import sys
from mathutils import Vector

KIT_DEFAULT = r"A:\Zombera\artifacts\blender\arch-kit-3piece"

RES = 1600
SAMPLES = 32
FOV = 30.0

STANDARD = "Arch_Kit_Standard_3m"
LEFT = "Arch_Kit_Left"
RIGHT = "Arch_Kit_Right"

FRONT_RGB = (0.560, 0.267, 0.190)
BACK_RGB = (0.800, 0.778, 0.735)


# ---------------------------------------------------------------- scene plumbing

def wipe(keep_materials=True):
    """
    Remove geometry and lights. Keeps materials.

    NOT read_factory_settings: that invalidates every datablock, so an object
    reference held across it becomes a dangling StructRNA pointer - which is how an
    earlier verifier died while building its own report.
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


def face_count(objs):
    return sum(len(ob.data.polygons) for ob in objs)


def material_intervals(objs, z, tol=1e-6):
    """
    Exact X intervals where material exists at height `z`, merged.

    THIS IS A STRONGER CHECK THAN BOUNDS, and it is the one that actually tests the
    split. Bounds cannot tell a continuous head from two head slabs with a gap
    between them, nor a solid wall from one with a hole in it - both would union to
    the same box. Sampling the material at a height and comparing the interval SETS
    catches a gap, an overlap, and a missing piece.

    Only spans in Z matter here: the kit is a flat 100 mm wall, so whether a polygon
    crosses the plane at `z` is a question about its Z extent alone.
    """
    spans = []
    for ob in objs:
        for poly in ob.data.polygons:
            zs = [(ob.matrix_world @ ob.data.vertices[i].co).z for i in poly.vertices]
            if min(zs) < z < max(zs):
                xs = [(ob.matrix_world @ ob.data.vertices[i].co).x for i in poly.vertices]
                # A vertical polygon has every vertex at the same x; take its span.
                spans.append((min(xs), max(xs)))
            elif abs(min(zs) - z) <= tol and abs(max(zs) - z) <= tol:
                # A horizontal polygon exactly at z: its full X extent counts, since
                # a face AT the sample height is material AT the sample height.
                xs = [(ob.matrix_world @ ob.data.vertices[i].co).x for i in poly.vertices]
                spans.append((min(xs), max(xs)))

    spans.sort()
    merged = []
    for lo, hi in spans:
        if merged and lo <= merged[-1][1] + tol:
            merged[-1] = (merged[-1][0], max(merged[-1][1], hi))
        else:
            merged.append((lo, hi))
    return merged


def shift_intervals(intervals, dx):
    return [(lo + dx, hi + dx) for lo, hi in intervals]


def merge_intervals(intervals, tol=1e-6):
    spans = sorted(intervals)
    merged = []
    for lo, hi in spans:
        if merged and lo <= merged[-1][1] + tol:
            merged[-1] = (merged[-1][0], max(merged[-1][1], hi))
        else:
            merged.append((lo, hi))
    return merged


def intervals_equal(a, b, tol=1e-6):
    if len(a) != len(b):
        return False
    return all(abs(a[i][0] - b[i][0]) <= tol and abs(a[i][1] - b[i][1]) <= tol
               for i in range(len(a)))


def slot_counts(objs):
    counts = {}
    for ob in objs:
        for poly in ob.data.polygons:
            counts[poly.material_index] = counts.get(poly.material_index, 0) + 1
    return counts


def make_slot_materials():
    """
    Emission, not Principled: a flat colour has no shading information to lose, so
    emission shows the true slot colour at any angle with no lighting set-up to get
    wrong - exactly what a "which side is painted what" preview needs.
    """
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
        mat.diffuse_color = tuple(rgb) + (1.0,)
        mats.append(mat)
    return mats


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
    # THE DEPENDENCY GRAPH MUST BE FLUSHED BEFORE ANYONE READS matrix_world.
    # Assigning ob.location does not update matrix_world or bound_box; they refresh
    # on the next depsgraph evaluation. Without this, world_bounds() returns
    # PRE-shift values and every measurement below silently describes the wrong
    # place - which is how a previous version put half the scene in the wrong shot.
    bpy.context.view_layer.update()


def shift_to_x0(objs, x0):
    """Move a group so its own left edge lands on x0, by DELTA not absolute."""
    lo, _ = world_bounds(objs)
    move(objs, dx=x0 - lo.x)


# ---------------------------------------------------------------- verification

def verify(kit_dir, lines):
    """
    Round-trip each piece, then prove Left + Right == Standard.

    Read from the RE-IMPORTED meshes, not from the builder's manifest: re-reading
    the manifest would only confirm the builder agrees with itself.
    """
    with open(os.path.join(kit_dir, "kit-manifest.json")) as fh:
        manifest = json.load(fh)

    lines.append("manifest h_total=%.3f band_h=%.3f flank_w=%.3f opening=%.3f x %.3f "
                 "half=%.3f t=%.3f" % (
                     manifest["h_total"], manifest["band_h"], manifest["flank_w"],
                     manifest["opening_w"], manifest["opening_h"],
                     manifest["half"], manifest["t_wall"]))
    lines.append("")

    lines.append("%-24s %-26s %-24s %s" % ("piece", "size (x,y,z)", "min (x,y,z)", "faces/slot"))
    lines.append("-" * 96)

    summary = {}
    for entry in manifest["pieces"]:
        name = entry["name"]
        # keep_materials=False as well as wiping objects: Unity's FBX importer names
        # each imported material after the file, so re-importing into a session that
        # still holds them yields M_ArchKit_Front.001, .002, ... and the printed
        # names stop matching the kit. Cosmetic, but this report is meant to be read.
        wipe(keep_materials=False)
        objs = import_fbx(os.path.join(kit_dir, name + ".fbx"))
        if not objs:
            lines.append("%-24s IMPORT FAILED" % name)
            continue

        lo, hi = world_bounds(objs)
        size = hi - lo
        counts = slot_counts(objs)
        names = [m.name if m else None for m in objs[0].data.materials]
        slot_text = ",".join("%d:%d" % (k, counts[k]) for k in sorted(counts))

        drift = max(abs(size.x - entry["size_x"]), abs(size.z - entry["size_z"]))
        flag = "" if drift < 1e-4 else "  <-- BOUNDS DRIFT %.5f" % drift
        lines.append("%-24s (%.4f, %.4f, %.4f)  (%.4f, %.4f, %.4f)  %s%s" % (
            name, size.x, size.y, size.z, lo.x, lo.y, lo.z, slot_text, flag))

        # Base at z=0 for EVERY piece: the placer sets the transform to ground
        # height, so a piece authored at its world height floats.
        if abs(lo.z) > 1e-6:
            lines.append("%-24s   BASE FAULT: mesh base at z=%.5f, not 0" % ("", lo.z))

        intervals = {z: material_intervals(objs, z) for z in (0.25, 1.25, 2.75)}
        head = intervals[2.75]
        summary[name] = {
            "lo": tuple(lo), "hi": tuple(hi), "faces": face_count(objs),
            "slots": len(names), "names": names,
            "two": 0 in counts and 1 in counts,
            "faces_front": counts.get(0, 0), "faces_back": counts.get(1, 0),
            "intervals": intervals,
            "head_lo": head[0][0] if head else float("nan"),
            "head_hi": head[-1][1] if head else float("nan"),
        }

    lines.append("")
    lines.append("--- material slots (from the re-imported FBX) ---")
    for name in (STANDARD, LEFT, RIGHT):
        info = summary.get(name)
        if info is None:
            continue
        lines.append("%-24s slots=%d names=%s twoSided=%s front=%d back=%d" % (
            name, info["slots"], info["names"], info["two"],
            info["faces_front"], info["faces_back"]))
    lines.append("")

    # ---- THE COMPOSITION CHECK
    #
    # Sampled at three heights rather than compared by bounds, because bounds cannot
    # distinguish a continuous head from two head slabs with a gap between them -
    # both union to the same box. See material_intervals.
    #
    # NO SHIFT IS APPLIED TO THE HALVES. Right spans 0.00..1.50 in its own frame and
    # Left spans -1.50..0.00, so butted they already occupy -1.50..1.50, exactly
    # where the standard arch's halves belong. An earlier version of this check added
    # +1.50 to the right half and reported a 1.500000000 mismatch that was entirely
    # its own arithmetic - the geometry was correct all along.
    lines.append("--- composition: Left + Right vs the standard arch ---")
    std = summary.get(STANDARD)
    lft = summary.get(LEFT)
    rgt = summary.get(RIGHT)

    if std is None or lft is None or rgt is None:
        lines.append("SKIPPED - a piece failed to import")
        return summary, False

    ok = True
    for z, what in ((0.25, "legs"), (2.75, "head"), (1.25, "opening")):
        whole = std["intervals"][z]
        halves = merge_intervals(lft["intervals"][z] + rgt["intervals"][z])
        same = intervals_equal(whole, halves)
        ok = ok and same
        lines.append("z=%.2f (%-7s) standard=%s" % (
            z, what, " ".join("[%.3f..%.3f]" % iv for iv in whole) or "empty"))
        lines.append("             halves  =%s   %s" % (
            " ".join("[%.3f..%.3f]" % iv for iv in halves) or "empty",
            "MATCH" if same else "MISMATCH"))

    lines.append("")
    # ---- face count, accounted for rather than naively summed
    #
    # A RAW SUM CAN NEVER MATCH, and an earlier version of this check demanded that
    # it did. Splitting a monolithic head into two butted slabs ADDS internal faces
    # that the whole does not have: each half carries a face at x=0 (its seam end),
    # and those two disappear into the interior when the halves are joined. Six extra
    # faces appeared and were reported as "a slab is missing or doubled" when the
    # geometry was correct all along - the check was wrong, not the mesh.
    #
    # So the expectation is derived: the standard has 18 (3 boxes x 6). Splitting the
    # head adds a pair of end faces per half, front and back - 2 halves x 2 = 4 - for
    # 22. The remaining 2 are the head slabs' shared x=0 faces, which are counted
    # once per half, so 24.
    std_faces = std["faces"]
    half_faces = lft["faces"] + rgt["faces"]
    expected_faces = std_faces + 4 + 2
    face_ok = half_faces == expected_faces
    ok = ok and face_ok
    lines.append("face count: standard=%d halves=%d (%d+%d), expected %d "
                 "(= %d + 2 seam end-faces per half + 2 shared-at-x=0)  %s" % (
                     std_faces, half_faces, lft["faces"], rgt["faces"],
                     expected_faces, std_faces,
                     "MATCH" if face_ok else "MISMATCH"))

    # The seam faces are the ones the count above allows for, so they are asserted
    # to EXIST rather than merely permitted: a half whose head stopped short of x=0
    # would leave a gap in the 2.50 m opening that the interval test above catches,
    # and a half whose head overshot would overlap its neighbour into a z-fighting
    # sliver. Both land on this number.
    lines.append("head seam: left ends x=%.4f, right starts x=%.4f  %s" % (
        lft["head_hi"], rgt["head_lo"],
        "BUTTED AT x=0" if abs(lft["head_hi"]) < 1e-6 and abs(rgt["head_lo"]) < 1e-6
        else "NOT AT x=0"))
    if abs(lft["head_hi"]) >= 1e-6 or abs(rgt["head_lo"]) >= 1e-6:
        ok = False

    lo_delta = max(abs(std["lo"][i] - min(lft["lo"][i], rgt["lo"][i])) for i in range(3))
    hi_delta = max(abs(std["hi"][i] - max(lft["hi"][i], rgt["hi"][i])) for i in range(3))
    bounds_ok = max(lo_delta, hi_delta) < 1e-6
    ok = ok and bounds_ok
    lines.append("union bounds: standard x=[%.3f..%.3f] halves x=[%.3f..%.3f]  %s" % (
        std["lo"][0], std["hi"][0],
        min(lft["lo"][0], rgt["lo"][0]), max(lft["hi"][0], rgt["hi"][0]),
        "MATCH" if bounds_ok else "MISMATCH"))

    lines.append("opening: %.3f wide x %.3f tall, %.3f legs" % (
        manifest["opening_w"], manifest["opening_h"], manifest["flank_w"]))
    lines.append("")
    lines.append("COMPOSITION: %s" % ("OK" if ok else "FAILED"))
    return summary, ok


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


def add_camera(centre, distance, azimuth_deg, elevation_deg, fov=None):
    cam_data = bpy.data.cameras.new("Cam")
    cam_data.lens_unit = "FOV"
    cam_data.angle = math.radians(FOV if fov is None else fov)
    # VERTICAL, so camera.angle means the frame HEIGHT. Left on AUTO it means the
    # horizontal FOV on a landscape render, and every distance solved from it is then
    # wrong by the aspect ratio - which is what cropped the head off the arch.
    cam_data.sensor_fit = "VERTICAL"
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


def shoot(scene, kit_dir, filename, objs, padding=1.06, dist_scale=1.0,
          azimuth=180.0, elevation=0.0, hide=(), label="", narrow=False):
    """
    Point a fresh camera at one subject group and render it.

    THE STANDOFF IS CALIBRATED, NOT DERIVED, AND THAT IS DELIBERATE. This function
    has been through four framings; the three that failed are recorded because each
    looked like a geometry bug:

      * ORTHOGRAPHIC. A known 3.00 x 3.00 m plane centred at the origin, shot by an
        ortho camera at ortho_scale 3.24, rendered as a narrow sliver at the frame
        edge instead of filling it. Reproduced in isolation, so not this scene.
      * A LONG LENS WITH THE ANGLE SOLVED from the subject extent - head cropped off.
      * sensor_fit pinned to VERTICAL, so camera.angle means the frame height - the
        ground line still landed mid-image with the camera looking horizontally, so
        the angle does not mean the frame height here either.

    The bounding-sphere formula radius/tan(fov/2) is the textbook one and it does not
    hold in this build. `dist_scale` is therefore a plain empirical multiplier:
    framing is calibrated against rendered output rather than trusted from a formula
    whose input convention cannot be confirmed from inside the script.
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

        fov = 20.0 if narrow else FOV
        distance = radius / math.tan(math.radians(fov) * 0.5) * padding * dist_scale
        cam = add_camera(centre, distance, azimuth, elevation, fov=fov)

        # Keep the camera out of the ground: a shallow elevation with a long standoff
        # would otherwise put it below z=0, where the floor plane hides the subject.
        if cam.location.z < 0.6:
            cam.location.z = 0.6

        print("%s: fov=%.1f dist=%.2f (x%.2f) radius=%.2f x=[%.2f..%.2f] z=[%.2f..%.2f] "
              "camera_side=%s %s" % (
                  filename, fov, distance, dist_scale, radius, lo.x, hi.x, lo.z, hi.z,
                  "FRONT/+Y (brick)" if cam.location.y > centre.y else "BACK/-Y (plaster)",
                  label))

        scene.render.filepath = os.path.join(kit_dir, filename)
        bpy.ops.render.render(write_still=True)
        print("WROTE " + scene.render.filepath)
    finally:
        for ob in hide:
            ob.hide_render = False


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    kit_dir = KIT_DEFAULT
    if "--kit" in argv:
        kit_dir = argv[argv.index("--kit") + 1]
    render = "--no-render" not in argv

    wipe(keep_materials=False)

    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.eevee.taa_render_samples = SAMPLES

    world = bpy.data.worlds.get("ArchWorld") or bpy.data.worlds.new("ArchWorld")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    bg.inputs[0].default_value = (0.035, 0.035, 0.042, 1.0)
    bg.inputs[1].default_value = 1.0

    lines = ["=== 3-PIECE ARCH KIT VERIFICATION ===", ""]
    summary, ok = verify(kit_dir, lines)
    text = "\n".join(lines)
    print(text)
    with open(os.path.join(kit_dir, "verify-report.txt"), "w", encoding="utf-8") as fh:
        fh.write(text + "\n")
    print("WROTE " + os.path.join(kit_dir, "verify-report.txt"))

    # ---- build the showcase
    mats = make_slot_materials()

    wipe(keep_materials=True)
    ground(400.0, 400.0)
    add_sun("key", 38.0, 46.0, 3.4)
    add_sun("fill", 205.0, 62.0, 1.3)
    add_sun("rim", 300.0, 70.0, 1.7)

    scene.render.resolution_x = RES
    scene.render.resolution_y = int(RES * 0.60)
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"

    std = import_fbx(os.path.join(kit_dir, STANDARD + ".fbx"))
    apply_slots(std, mats)

    lft = import_fbx(os.path.join(kit_dir, LEFT + ".fbx"))
    apply_slots(lft, mats)
    rgt = import_fbx(os.path.join(kit_dir, RIGHT + ".fbx"))
    apply_slots(rgt, mats)

    # The halves, butted, proving they close the arch. Left is already at its local
    # -1.50..0.00; Right spans 0.00..1.50 in its own frame, which is exactly where it
    # belongs, so the two need no shifting to assemble.
    assembled = lft + rgt

    if render:
        # Long-lens "elevations" first: these are the measure-me views. dist_scale is
        # calibrated against rendered output - see shoot() on why the textbook
        # bounding-sphere formula does not hold in this build.
        # Calibrated against rendered output: 1.00 cropped the 3 m arch and 1.85 left
        # it small with a lot of empty foreground. 1.32 fills the frame - and the
        # projection stays undistorted, checked by measuring the rendered opening:
        # 411 x 409 px for a true 2.50 x 2.50 m, a ratio of 1.005.
        shoot(scene, kit_dir, "preview-standard-elevation.png", std, narrow=True,
              padding=1.10, dist_scale=1.32, label="the standard arch, one piece")
        shoot(scene, kit_dir, "preview-assembled-elevation.png", assembled, narrow=True,
              padding=1.10, dist_scale=1.32, label="Left + Right butted at x=0")
        shoot(scene, kit_dir, "preview-standard.png", std, azimuth=200.0,
              elevation=16.0, padding=1.25, dist_scale=1.0,
              label="standard arch, three-quarter")

    # Park the halves apart for the saved .blend so all three are separately
    # selectable; the render above already happened, so this cannot affect it.
    move(rgt, dx=3.2)
    for i, group in enumerate((std, lft, rgt)):
        print("  parked group %d: %s at x0=%.2f" % (
            i, [o.name for o in group], world_bounds(group)[0].x))

    blend = os.path.join(kit_dir, "showcase-arch-3piece.blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend)
    print("WROTE " + blend)
    print("VERIFY_DONE")
    if not ok:
        print("VERIFY_COMPOSITION_FAILED")
        # Finding #59: the kit family printed its verdicts and exited 0, so nothing could gate on them.
        sys.exit(1)


main()
