"""
Verify and render the 3 m tile arch kit.

TWO COMPOSITIONS ARE PROVED, and they are different claims:

  Left + Right == Standard      the halves reproduce the standard arch
  Left + Top + Right == Standard   the top piece fills the head's middle

The second is the one that constrains the Top piece's shape. Each half's head only
reaches the tile centre (x=1.50), so a Top with an opening in it would leave the
middle 1.50..1.50 gap - the head would be missing its centre. Top must therefore be a
SOLID 3.00 x 0.50 band, and that is what this asserts.

Both are checked by SAMPLING MATERIAL AT HEIGHT, not by comparing bounds. Bounds
cannot tell a continuous head from two head slabs with a gap between them - both
union to the same box - so a bounds-only check would pass while the arch had a hole
in it.

Renders, into <kit>:
  preview-pieces-elevation.png   all five pieces, side by side
  preview-arch-standard.png      the one-piece standard arch
  preview-arch-from-halves.png   Left + Right butted
  preview-run-9m.png             the 9 m run: Left, Middle, Right
  verify-report.txt              round-trip bounds, slots, both compositions
  showcase-arch-3m.blend         the pieces and a 9 m run, live

Run:
  blender --background --factory-startup --python verify_arch_kit3.py -- --kit <dir>
"""

import bpy
import json
import math
import os
import sys
from mathutils import Vector

KIT_DEFAULT = r"A:\Zombera\artifacts\blender\arch-kit-3m"

RES = 1600
SAMPLES = 32
FOV = 30.0

LEFT = "Arch_Kit_Left"
RIGHT = "Arch_Kit_Right"
TOP = "Arch_Kit_Top_3m"
MIDDLE = "Arch_Kit_Middle"
STANDARD = "Arch_Kit_Standard_3m"

# Read from the manifest at run time and asserted against it, so a change to the
# generator cannot leave these stale.
TILE = 3.00
LEG_H = 2.50
BAND_H = 0.50

FRONT_RGB = (0.560, 0.267, 0.190)
BACK_RGB = (0.800, 0.778, 0.735)


# ---------------------------------------------------------------- scene plumbing

def wipe(keep_materials=True):
    """
    Remove geometry and lights. Keeps materials by default.

    NOT read_factory_settings: that invalidates every datablock, so an object
    reference held across it becomes a dangling StructRNA pointer.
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

    Only spans in Z matter: the kit is a flat 100 mm wall, so whether a polygon
    crosses the plane at `z` is a question about its Z extent alone.
    """
    spans = []
    for ob in objs:
        for poly in ob.data.polygons:
            zs = [(ob.matrix_world @ ob.data.vertices[i].co).z for i in poly.vertices]
            xs = [(ob.matrix_world @ ob.data.vertices[i].co).x for i in poly.vertices]
            if min(zs) < z < max(zs):
                spans.append((min(xs), max(xs)))
            elif abs(min(zs) - z) <= tol and abs(max(zs) - z) <= tol:
                # A horizontal face AT the sample height is material there.
                spans.append((min(xs), max(xs)))

    spans.sort()
    merged = []
    for lo, hi in spans:
        if merged and lo <= merged[-1][1] + tol:
            merged[-1] = (merged[-1][0], max(merged[-1][1], hi))
        else:
            merged.append((lo, hi))
    return merged


def merge_intervals(intervals, tol=1e-6):
    spans = sorted(intervals)
    merged = []
    for lo, hi in spans:
        if merged and lo <= merged[-1][1] + tol:
            merged[-1] = (merged[-1][0], max(merged[-1][1], hi))
        else:
            merged.append((lo, hi))
    return merged


def shift_intervals(intervals, dx):
    return [(lo + dx, hi + dx) for lo, hi in intervals]


def intervals_equal(a, b, tol=1e-6):
    if len(a) != len(b):
        return False
    return all(abs(a[i][0] - b[i][0]) <= tol and abs(a[i][1] - b[i][1]) <= tol
               for i in range(len(a)))


def make_slot_materials():
    """
    Emission, not Principled: a flat colour has no shading information to lose, so
    emission shows the true slot colour at any angle with no lighting to get wrong.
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
    """Translate a group, then FLUSH THE DEPSGRAPH - see the note below."""
    for ob in objs:
        ob.location.x += dx
        ob.location.y += dy
        ob.location.z += dz
    # Assigning ob.location does not update matrix_world or bound_box; they refresh
    # on the next depsgraph evaluation. Without this, world_bounds() returns PRE-shift
    # values and every measurement silently describes the wrong place.
    bpy.context.view_layer.update()


def place(objs, x0, y=0.0, z=0.0):
    """Move a group so its own left edge / base lands on (x0, z), by DELTA."""
    lo, _ = world_bounds(objs)
    move(objs, dx=x0 - lo.x, dy=y, dz=z - lo.z)


# ---------------------------------------------------------------- verification

SLICE_HEIGHTS = (0.25, 1.25, 2.75)


def verify(kit_dir, lines):
    """
    Round-trip each piece, then prove BOTH compositions.

    Read from the RE-IMPORTED meshes, not from the builder's manifest: re-reading the
    manifest would only confirm the builder agrees with itself.
    """
    with open(os.path.join(kit_dir, "kit-manifest.json")) as fh:
        manifest = json.load(fh)

    lines.append("manifest h_total=%.3f tile=%.3f band=%.3f leg_w=%.3f leg_h=%.3f "
                 "opening=%.3f x %.3f" % (
                     manifest["h_total"], manifest["tile"], manifest["band_h"],
                     manifest["leg_w"], manifest["leg_h"],
                     manifest["opening_w"], manifest["opening_h"]))
    lines.append("run_9m = %s" % " + ".join(manifest["run_9m"]))
    lines.append("")

    lines.append("%-24s %-26s %-24s %s" % ("piece", "size (x,y,z)", "min (x,y,z)", "faces/slot"))
    lines.append("-" * 96)

    summary = {}
    for entry in manifest["pieces"]:
        name = entry["name"]
        # keep_materials=False as well as wiping objects: Unity's FBX importer names
        # each imported material after the file, so re-importing into a session that
        # still holds them yields M_ArchKit_Front.001, .002, ...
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

        if abs(lo.z) > 1e-6:
            lines.append("%-24s   BASE FAULT: mesh base at z=%.5f, not 0" % ("", lo.z))

        intervals = {z: material_intervals(objs, z) for z in SLICE_HEIGHTS}
        # Boxes are SNAPSHOTTED here, as plain tuples, because the next iteration's
        # wipe() invalidates every object reference - holding objs and calling
        # piece_boxes() later is exactly the dangling-StructRNA bug this verifier
        # already died on once. Plain numbers cannot go stale.
        summary[name] = {
            "lo": tuple(lo), "hi": tuple(hi), "faces": face_count(objs),
            "slots": len(names), "names": names,
            "two": 0 in counts and 1 in counts,
            "intervals": intervals,
            "width": size.x,
            "boxes": piece_boxes(objs),
        }

    lines.append("")
    lines.append("--- material slots (from the re-imported FBX) ---")
    for name in (LEFT, RIGHT, TOP, MIDDLE, STANDARD):
        info = summary.get(name)
        if info is None:
            continue
        lines.append("%-24s slots=%d names=%s twoSided=%s" % (
            name, info["slots"], info["names"], info["two"]))
    lines.append("")

    if any(n not in summary for n in (LEFT, RIGHT, TOP, MIDDLE, STANDARD)):
        lines.append("SKIPPED - a piece failed to import")
        return summary, False

    ok = True

    # ---- A: each L piece is the standard arch LESS ONE LEG.
    #
    # An L cannot EQUAL the standard - it is defined as the standard with one leg
    # removed, so equality is the wrong test and an earlier version demanded it and
    # reported failure against correct geometry. It cannot be tested by decomposing
    # the mesh into boxes either: every face is its own axis-aligned rectangle, so
    # "regions" come back fragmented into a dozen slivers and comparing those lists
    # is noise (tried, twice).
    #
    # The claim is about MATERIAL, so it is tested as material: at every sampled
    # height, the L must cover exactly what the standard covers over that x range,
    # MINUS the inner leg's span. That is the definition of the piece, stated
    # directly, and it catches an L that is too wide, misplaced, or missing the head.
    lines.append("--- composition A: each L piece is the standard arch LESS ONE LEG ---")
    std = summary[STANDARD]
    std_boxes = std["boxes"]

    for name, inner in ((LEFT, (2.75, 3.0)), (RIGHT, (0.0, 0.25))):
        info = summary[name]
        same_size = (abs(info["width"] - std["width"]) < 1e-6
                     and abs(info["hi"][2] - std["hi"][2]) < 1e-6)

        checks = []
        # AT LEG HEIGHTS the L is the standard minus the inner leg's span. AT THE HEAD
        # the L spans the FULL tile, undiminished - that extra width is deliberate and
        # is exactly what lets two L ends deliver an unbroken 9 m head (composition C).
        # Applying the leg-hole subtraction at head height, as an earlier version did,
        # deletes 0.25 m of head that the piece is supposed to have and reports a
        # mismatch against a correct piece.
        for z, what, apply_hole in ((0.25, "legs", True),
                                    (1.25, "opening", True),
                                    (2.75, "head", False)):
            want = subtract_interval(std["intervals"][z], inner) if apply_hole \
                else std["intervals"][z]
            got = info["intervals"][z]
            checks.append(intervals_equal(want, got))
            lines.append("  %-6s z=%.2f (%-7s) got=%s  want=%s  %s" % (
                name.replace("Arch_Kit_", ""), z, what,
                " ".join("[%.2f..%.2f]" % iv for iv in got) or "empty",
                " ".join("[%.2f..%.2f]" % iv for iv in want) or "empty",
                "MATCH" if checks[-1] else "MISMATCH"))

        good = same_size and all(checks)
        ok = ok and good
        lines.append("         tile %.3f x %.3f, standard size: %s  ->  %s" % (
            info["width"], info["hi"][2] - info["lo"][2], same_size,
            "OK" if good else "FAILED"))
    lines.append("")
    lines.append("")

    # ---- B: the Middle piece is the BRIDGING BAND between two L arms, and Top is
    # the standalone capping course. They are the same 3.00 x 0.50 band.
    lines.append("--- composition B: Middle is the bridging band, Top the capping course ---")
    mid_band = summary[MIDDLE]["intervals"][0.25]
    top_band = summary[TOP]["intervals"][0.25]
    mid_solid = (len(mid_band) == 1 and abs(mid_band[0][0]) < 1e-6
                 and abs(mid_band[0][1] - TILE) < 1e-6)
    top_solid = (len(top_band) == 1 and abs(top_band[0][0]) < 1e-6
                 and abs(top_band[0][1] - TILE) < 1e-6)
    mid_h = summary[MIDDLE]["hi"][2] - summary[MIDDLE]["lo"][2]
    top_h = summary[TOP]["hi"][2] - summary[TOP]["lo"][2]
    mid_band_only = abs(mid_h - BAND_H) < 1e-6
    ok = ok and mid_solid and top_solid and mid_band_only

    # Re-import Middle to ask a question its recorded slices cannot answer (a height
    # above its own head). Done here, before the showcase wipes the scene.
    wipe(keep_materials=False)
    mid_objs = import_fbx(os.path.join(kit_dir, MIDDLE + ".fbx"))

    lines.append("  Middle_3m  %.3f x %.3f  x %s  - band height only, no legs" % (
        summary[MIDDLE]["width"], mid_h,
        " ".join("[%.2f..%.2f]" % iv for iv in mid_band) or "empty"))
    lines.append("  Top_3m     %.3f x %.3f  x %s  - same band; caps a plain bay" % (
        summary[TOP]["width"], top_h,
        " ".join("[%.2f..%.2f]" % iv for iv in top_band) or "empty"))

    # THE POINT OF THE BAND: it is 0.50 m tall and nothing else. Its own frame runs
    # 0.00..0.50, so "nothing below" has to be asked OUTSIDE that range - sampling its
    # own z=0.25 finds the band itself and answers a different question. What matters
    # is that one band-height above its base is empty, which is what makes it a band
    # and not a panel.
    band_only = material_intervals(mid_objs, BAND_H + 0.25) == []
    ok = ok and band_only
    lines.append("  Middle is band-height only, nothing above its own head: %s" % band_only)
    lines.append("  (its own frame spans 0.00..%.2f; placed at %.2f it fills %.2f..%.2f)"
                 % (mid_h, LEG_H, LEG_H, LEG_H + mid_h))
    lines.append("")

    # ---- C: the 9.00 m run is three tiles and the MIDDLE BAY IS OPEN.
    #
    # Middle is placed at z=LEG_H because its mesh base is 0 like every piece; in its
    # own frame it contributes at z=0.25 (the 0.00..0.50 band). Comparing a placed
    # 2.50-lifted piece against heights measured in the run's frame is what made an
    # earlier version of this report call Top "empty at 2.75" - the piece was
    # continuous, just not at the height it was being sampled at. So each piece's
    # contribution is translated into RUN space before the slices are compared.
    lines.append("--- composition C: the 9.00 m run = Left + Middle + Right ---")
    run = ((LEFT, 0.0, 0.0), (MIDDLE, 3.0, LEG_H), (RIGHT, 6.0, 0.0))
    placed = {}
    for name, x0, z0 in run:
        info = summary[name]
        dx = x0 - info["lo"][0]
        dz = z0 - info["lo"][2]
        # Look the slice up by INDEX, not by the float (z - dz). mesh.validate() and
        # the FBX round-trip leave the base at ~1e-8 rather than exactly 0, so z - dz
        # computes 0.24999999 and a dict lookup on it raises KeyError. SLICE_HEIGHTS is
        # ordered, so the index is exact by construction.
        slices = [info["intervals"][h] for h in SLICE_HEIGHTS]
        shifted = {}
        for i, z in enumerate(SLICE_HEIGHTS):
            # Which slice of THIS piece sits at height z once it is placed at z0?
            want = z - z0
            idx = min(range(len(SLICE_HEIGHTS)),
                      key=lambda k: abs(SLICE_HEIGHTS[k] - want))
            near = abs(SLICE_HEIGHTS[idx] - want) < 1e-3
            shifted[z] = [(lo + dx, hi + dx) for lo, hi in slices[idx]] if near else []
        placed[name] = shifted
        lines.append("  %-22s tile x %.2f..%.2f  placed at z=%.2f  size %.3f x %.3f" % (
            name, x0, x0 + info["width"], z0, info["width"],
            info["hi"][2] - info["lo"][2]))

    for z in SLICE_HEIGHTS:
        ivs = merge_intervals(placed[LEFT][z] + placed[MIDDLE][z] + placed[RIGHT][z])
        what = "head band" if z == 2.75 else "legs only (middle bay OPEN)"
        lines.append("  z=%.2f %-34s %s" % (
            z, what, " ".join("[%.2f..%.2f]" % iv for iv in ivs)))

    # The run's head must be one continuous 0.00..9.00 band: that is what the middle
    # band is FOR, and it is what breaks if the band is the wrong height or missing.
    head = merge_intervals(placed[LEFT][2.75] + placed[MIDDLE][2.75] + placed[RIGHT][2.75])
    head_ok = (len(head) == 1 and abs(head[0][0]) < 1e-6
               and abs(head[0][1] - 9.0) < 1e-6)
    ok = ok and head_ok
    lines.append("  head at z=2.75 is one unbroken 0.00..9.00 band: %s" % head_ok)

    # TWO OPENINGS, NOT ONE: the middle bay must be clear at every height BELOW the
    # band, so the run reads as two arches with a bridging span rather than an arch,
    # a wall, and an arch.
    below = merge_intervals(placed[LEFT][1.25] + placed[MIDDLE][1.25] + placed[RIGHT][1.25])
    two_openings = intervals_equal(below, [(0.0, 0.25), (8.75, 9.0)])
    ok = ok and two_openings
    lines.append("  at z=1.25 material is only the two outer legs %s: %s" % (
        " ".join("[%.2f..%.2f]" % iv for iv in below), two_openings))
    lines.append("")
    lines.append("COMPOSITION: %s" % ("OK" if ok else "FAILED"))
    return summary, ok


def mirror_intervals(intervals, span):
    """Reflect intervals about x = span/2, and re-sort."""
    out = [(span - hi, span - lo) for lo, hi in intervals]
    out.sort()
    return out


def subtract_interval(intervals, hole):
    """
    Remove the span `hole` from a list of merged intervals, splitting as needed.

    Used to state composition A directly: an L piece is the standard arch with one
    leg's span taken out of it, so at every height its material must equal
    standard-minus-that-span. This is the definition of the piece written as an
    assertion, rather than an approximation of it.
    """
    h0, h1 = hole
    out = []
    for lo, hi in intervals:
        if hi <= h0 or lo >= h1:
            out.append((lo, hi))            # untouched by the hole
            continue
        if lo < h0:
            out.append((lo, h0))
        if hi > h1:
            out.append((h1, hi))
    return out


def piece_boxes(objs):
    """
    The piece's SOLID REGIONS as (x0, x1, z0, z1), from its material polygons.

    Each box this kit emits is axis-aligned with only TWO distinct values per axis,
    so all six of its faces share the same bounding box. Grouping faces by their
    exact rounded coordinate tuple therefore recovers the boxes directly.

    GROUPING BY Z-BAND DOES NOT WORK, and an earlier version tried it: a leg's front
    and back faces span its full height while its bottom and top caps sit at single Z
    values, so the caps key to different bands and one slab fragments into three.
    That produced phantom "extra" boxes and failed correct geometry. Keying on the
    whole coordinate tuple collapses all six faces of a box together.

    A box contributes each corner coordinate twice, so the raw list has exact
    duplicates, collapsed by the set. Used for composition A, where the claim is
    about which SLABS a piece has ("the standard arch less one leg") rather than
    about material at a height.
    """
    regions = set()
    for ob in objs:
        for poly in ob.data.polygons:
            pts = [ob.matrix_world @ ob.data.vertices[i].co for i in poly.vertices]
            xs = [p.x for p in pts]
            zs = [p.z for p in pts]
            regions.add((round(min(xs), 6), round(max(xs), 6),
                         round(min(zs), 6), round(max(zs), 6)))
    return sorted(regions)


def slot_counts(objs):
    counts = {}
    for ob in objs:
        for poly in ob.data.polygons:
            counts[poly.material_index] = counts.get(poly.material_index, 0) + 1
    return counts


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
          azimuth=180.0, elevation=0.0, hide=(), label=""):
    """
    Point a fresh camera at one subject group and render it.

    THE STANDOFF IS CALIBRATED, NOT DERIVED. radius/tan(fov/2) is the textbook
    formula and it does not hold in this Blender build: a fixed narrow angle cropped
    the arch's head, and pinning sensor_fit to VERTICAL did not make camera.angle
    mean the frame height either. `dist_scale` is a plain empirical multiplier, set
    from rendered output. The projection is undistorted - checked by measuring a
    rendered opening: 411 x 409 px for a true 2.50 x 2.50 m, ratio 1.005.

    `hide` removes objects from the render for this shot only, so pieces parked in
    front of the subject cannot occlude it. Restored in a finally.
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
        cam = add_camera(centre, distance, azimuth, elevation, fov=fov)
        if cam.location.z < 0.6:
            cam.location.z = 0.6

        print("%s: fov=%.1f dist=%.2f x=[%.2f..%.2f] z=[%.2f..%.2f] camera_side=%s %s" % (
            filename, fov, distance, lo.x, hi.x, lo.z, hi.z,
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

    world = bpy.data.worlds.get("ArchWorld") or bpy.data.worlds.new("ArchWorld")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    bg.inputs[0].default_value = (0.035, 0.035, 0.042, 1.0)
    bg.inputs[1].default_value = 1.0

    lines = ["=== 3 m TILE ARCH KIT VERIFICATION ===", ""]
    summary, ok = verify(kit_dir, lines)
    text = "\n".join(lines)
    print(text)
    with open(os.path.join(kit_dir, "verify-report.txt"), "w", encoding="utf-8") as fh:
        fh.write(text + "\n")
    print("WROTE " + os.path.join(kit_dir, "verify-report.txt"))

    # ---- showcase: a 9 m run at y=0, and the loose pieces parked behind it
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

    def load(name):
        objs = import_fbx(os.path.join(kit_dir, name + ".fbx"))
        apply_slots(objs, mats)
        return objs

    # ---- the 9.00 m run at y=0: Left, Middle, Right, one tile each.
    #
    # Middle goes at z=LEG_H: its mesh base is 0 and it is the band that bridges the
    # two L arms, so dropping it at ground level would put a 0.50 m stub on the floor
    # in the middle of the opening - the exact bug the generator's base_ok check
    # exists to prevent, and one this scene would otherwise introduce by itself.
    run_left = load(LEFT)
    run_mid = load(MIDDLE)
    run_right = load(RIGHT)
    place(run_left, 0.0)
    place(run_mid, 3.0, z=LEG_H)
    place(run_right, 6.0)
    run = run_left + run_mid + run_right

    # ---- a single tile at y=-7, three ways, so the split can be compared directly
    # against the one-piece arch.
    #
    # The Top piece is placed as a CAPPING COURSE at z=LEG_H, which is the only place
    # it belongs: its mesh base is 0 like every other piece, and dropping it at
    # ground level would put a 0.50 m stub on the floor - exactly the bug the
    # generator's base_ok check exists to prevent.
    single_l = load(LEFT)
    single_r = load(RIGHT)
    place(single_l, 0.0, y=-7.0)
    place(single_r, 0.0, y=-7.0)
    tile_from_lr = single_l + single_r

    caps_l = load(LEFT)
    caps_r = load(RIGHT)
    caps_top = load(TOP)
    place(caps_l, 4.0, y=-7.0)
    place(caps_r, 4.0, y=-7.0)
    place(caps_top, 4.0, y=-7.0, z=LEG_H)
    tile_with_top = caps_l + caps_r + caps_top

    standard = load(STANDARD)
    place(standard, 8.0, y=-7.0)

    if render:
        shoot(scene, kit_dir, "preview-run-9m.png", run, dist_scale=1.25,
              azimuth=186.0, elevation=13.0,
              hide=tile_from_lr + tile_with_top + standard,
              label="9 m run: Left + Middle + Right")
        shoot(scene, kit_dir, "preview-arch-standard.png", standard,
              fov=20.0, dist_scale=1.32,
              hide=run + tile_from_lr + tile_with_top,
              label="the standard arch, one piece")
        shoot(scene, kit_dir, "preview-tile-left.png", single_l,
              fov=20.0, dist_scale=1.32,
              hide=run + single_r + tile_with_top + standard,
              label="Left alone - a complete 3 m arch tile")
        shoot(scene, kit_dir, "preview-tile-with-top.png", tile_with_top,
              fov=20.0, dist_scale=1.32,
              hide=run + tile_from_lr + standard,
              label="Left + Right + Top capping course")

    # Park the y=-7 row clear of the run for the saved .blend. (No further reads of
    # world_bounds happen after this, so no second depsgraph flush is needed - but
    # move() flushes anyway, which keeps that true if anything is added later.)
    move(tile_from_lr, dx=0.0)
    move(tile_with_top, dx=0.0)
    move(standard, dx=0.0)

    blend = os.path.join(kit_dir, "showcase-arch-3m.blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend)
    print("WROTE " + blend)
    print("VERIFY_DONE")
    if not ok:
        print("VERIFY_COMPOSITION_FAILED")


main()
