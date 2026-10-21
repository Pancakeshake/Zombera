"""Import an FBX into a clean Blender scene and report its WORLD-SPACE orientation and size.

WHY THIS EXISTS - and why `fbx-geometry-axis.py` alone is not enough.

The first version of the axis diagnostic decoded the raw `Geometry/Vertices` array and compared which
axis it was tall along against the file's declared `UpAxis`. That produced a confident MISMATCH verdict
for an ARP export that is in fact correct, because **the raw vertex array is not world space** - a Model
node may carry an `Lcl Rotation` that re-orients the geometry on the way to the scene root. Measured on
`nurse_axis0_x1000_NONE.fbx`:

    UpAxis = 1 (Y)      raw geometry tall along Z      MODEL Nurse  Lcl Rotation = -90.0000
                                                        MODEL root   Lcl Scaling  = 100.0000

The raw data says Z-up and the file declares Y-up, so the old script called it a mismatch - but the -90
on the mesh node maps Blender +Z onto +Y, so the world-space result is Y-up and correct. The rotation and
the declaration are two halves of one conversion. Reading either alone gives the wrong answer.

So this measures the only thing that actually matters: **what the geometry looks like once the file's own
transforms and unit scale have been applied.** Unity converts a file's declared UpAxis into Y-up; Blender's
importer does the same conversion into Z-up. Both read the same source convention, so orientation parity
holds between them - if it stands upright in Blender after import, it stands upright in Unity.

A blob whose head is at -Z after import is upside down; a blob 100x too small or too large has a unit
scale problem. Both were real bugs here, and both are visible in this one measurement.

Usage:
    blender --background --factory-startup --python fbx-upright-check.py -- <file.fbx> [more.fbx ...]
"""
import os
import sys

import bpy

# Armatures and meshes both, because an upside-down export can live in either.
IMPORT_TYPES = {"MESH", "ARMATURE", "EMPTY"}


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def world_bounds(objs):
    """(min, max) corners over every evaluated vertex, in world space."""
    lo = [float("inf")] * 3
    hi = [float("-inf")] * 3
    for ob in objs:
        if ob.type != "MESH":
            continue
        for v in ob.data.vertices:
            co = ob.matrix_world @ v.co
            for i in range(3):
                lo[i] = min(lo[i], co[i])
                hi[i] = max(hi[i], co[i])
    if lo[0] == float("inf"):
        return None, None
    return lo, hi


def head_direction(objs):
    """Which way 'up' the character faces, using bone names as the landmark.

    Vertex data alone cannot tell upright from upside down - a bounding box is symmetric. A named bone
    can: `head` sits above `foot`/`toes` in an upright character and below it when the file is flipped.
    Falls back to None (and the caller says so) when no such bones exist.
    """
    up_bones, dn_bones = [], []
    for ob in objs:
        if ob.type != "ARMATURE":
            continue
        for b in ob.pose.bones:
            # SUBSTRING, not startswith. This project's two rigs name bones in two different conventions -
            # Unity-style (`Head`, `LeftFoot`, `LeftToeBase`) from the Data Transfer rig, and ARP-style
            # (`head.x`, `foot.l`, `toes_01.l`). A `startswith("foot")` test matches the ARP names only and
            # silently reported "landmarks NOT FOUND" for the Unity-style rig, which is the one that
            # matters here. Matching on substring covers both.
            n = b.name.lower()
            if "head" in n or n.startswith("neck"):
                up_bones.append(b)
            elif "foot" in n or "toe" in n:
                dn_bones.append(b)
    if not up_bones or not dn_bones:
        return None
    top = sum((b.matrix.translation.z for b in up_bones)) / len(up_bones)
    bottom = sum((b.matrix.translation.z for b in dn_bones)) / len(dn_bones)
    return top, bottom


def report(path):
    print("=== %s" % os.path.basename(path))
    if not os.path.isfile(path):
        print("    MISSING")
        return
    clear_scene()
    try:
        bpy.ops.import_scene.fbx(filepath=path, automatic_bone_orientation=False)
    except Exception as exc:  # noqa: BLE001
        print("    IMPORT FAILED: %s" % exc)
        return

    objs = list(bpy.context.scene.objects)
    bpy.context.view_layer.update()

    lo, hi = world_bounds(objs)
    if lo is None:
        print("    no mesh geometry")
        return
    spans = [hi[i] - lo[i] for i in range(3)]
    tall = "XYZ"[spans.index(max(spans))]

    print("    world spans   X=%.4f  Y=%.4f  Z=%.4f     (tall along %s)" % (spans[0], spans[1], spans[2], tall))
    print("    world range   X %.4f..%.4f   Y %.4f..%.4f   Z %.4f..%.4f"
          % (lo[0], hi[0], lo[1], hi[1], lo[2], hi[2]))
    print("    objects=%d  meshes=%d  armatures=%d  verts=%d"
          % (len(objs), sum(o.type == "MESH" for o in objs), sum(o.type == "ARMATURE" for o in objs),
             sum(len(o.data.vertices) for o in objs if o.type == "MESH")))

    hd = head_direction(objs)
    if hd is None:
        print("    head/foot bones: NOT FOUND - orientation undetermined from landmarks")
    else:
        head_z, foot_z = hd
        print("    head z=%.4f   foot z=%.4f   -> head is %s the feet"
              % (head_z, foot_z, "ABOVE" if head_z > foot_z else "BELOW"))

    # --- the verdict, on world-space evidence only
    #
    # "TALL ALONG Z" IS A HUMANOID ASSERTION, NOT A UNIVERSAL ONE. A character is taller than it is wide,
    # so its longest span is its up axis and a wrong up axis shows up as "tall along X". A PROP IS NOT
    # SHAPED THAT WAY and this check produced a confident false PROBLEM on the retopo'd Sedan:
    #
    #     world spans   X=0.9512  Y=0.3663  Z=0.2871     (tall along X)
    #     -> PROBLEM: not Z-up after import (tall along X) -> arrives rotated
    #
    # while the file was exactly right - it measures X=0.9512 Y=0.3663 Z=0.2871 against the source's
    # X=0.9546 Y=0.3882 Z=0.2915 with the same axis assignment and the same Z range (-0.1419..0.1452 vs
    # -0.1453..0.1462). A car is longest along its LENGTH; "not tallest along Z" is what correct looks
    # like. The assertion is therefore gated on the humanoid band, the same gate the floor check uses, and
    # a prop gets the spans plus an explicit statement that shape alone cannot settle it.
    #
    # What still catches a rotated prop: comparing these spans against the source that produced the file.
    # That comparison is what actually verified the Sedan; no shape heuristic can replace it, because for
    # a prop there is no expected aspect ratio to test against.
    humanoid_sized = 1.0 <= spans[2] <= 3.0
    problems = []
    if humanoid_sized and tall != "Z":
        problems.append("not Z-up after import (tall along %s) -> arrives rotated" % tall)
    if hd is not None and hd[0] < hd[1]:
        problems.append("HEAD IS BELOW THE FEET -> upside down")
    # A humanoid is ~1.5-2.2 m. Anything outside that is a unit-scale error, not a big character.
    #
    # Reported as a NOTE, not a PROBLEM, because this script is pointed at props as well as characters.
    # Measured on the retopo'd Fire_Axe: 0.747 m, which is exactly right for a 75 cm axe and would
    # otherwise be flagged as a scale error on every weapon run. The number and the band are still
    # printed, so a character 100x too small remains obvious - it just no longer cries wolf on an asset
    # whose size is correct for what it is.
    height_note = None
    if not humanoid_sized:
        height_note = ("height %.3f m is outside the humanoid band 1.0-3.0 - correct for a prop, but a "
                       "100x unit-scale error on a character looks the same" % spans[2])
    # FLOOR CHECK. This is the one that would have caught the shipped bug without needing bone names.
    # The exported character must stand ON z=0, feet at 0 and head above. The broken export measured
    # z -1.7000..0.0000 - the mirror image of the reference's 0.0000..1.7000 - which is the exact
    # signature of a baked 180 about X. It passed the height check and the tall-axis check, so without
    # this test the report still said OK.
    #
    # Gated on the height band: a prop is not expected to stand on the ground plane, and a sledgehammer
    # lying along X would be "entirely below z=0" while being perfectly correct. The check is about the
    # character case, so it only fires when the asset is character-sized.
    if humanoid_sized:
        if hi[2] <= 0.01:
            problems.append("entirely BELOW z=0 (max z=%.4f) -> flipped about the origin; a correct export "
                            "stands on z=0 with the head at ~+1.7 (measured on Nurse_Zombie.fbx)" % hi[2])
        elif abs(lo[2]) > 0.25 * spans[2]:
            problems.append("feet at z=%.4f, far from the ground plane -> origin is not at the feet" % lo[2])
    if problems:
        for p in problems:
            print("    -> PROBLEM: %s" % p)
        if height_note:
            print("    -> note: %s" % height_note)
    elif humanoid_sized:
        print("    -> OK: upright, Z-up, %.2f m tall" % spans[2])
    else:
        print("    -> PROP: no shape-based orientation assertion (a prop need not be tallest along Z).")
        print("       Compare these spans against the source .blend - that is the real test.")
        if height_note:
            print("    -> note: %s" % height_note)


def main():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    if not args:
        print("usage: ... -- <file.fbx> [more.fbx ...]")
        return
    for path in args:
        report(path)


main()
