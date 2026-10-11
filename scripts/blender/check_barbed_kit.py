"""
Verify the barbed topping AT THE POSITIONS THE BUILDER PUTS BARBS.

WHY THIS REPLACES A FACE-CLUSTERING CHECK: the topping is a chain of 104 wire boxes per
strand with 17 barbs threaded onto each strand, so wire and barb geometry interleave in
3D and any attempt to recover "which faces are one barb" by clustering fragments them -
measured, 209 clusters for 34 real barbs. Worse, it fragments them in a way that looks
like a finding: the fragments have small spreads, so a check written to require large
spread on every cluster reports FAIL on geometry that is correct.

This asks the question directly instead. The builder puts a barb at a known place, so
look there and measure what the mesh actually does:

    for each designed barb station (two per station, one per strand):
        gather every slot-0 vertex within a small radius
        measure its spread in the two axes that span the fence face (X and Z here)
        and its reach off the strand axis (Y)

A barb that is a cross shows spread on BOTH face axes and reaches outside the wire on
Y. A barb that is a tick - the failure mode when the spurs are splayed along the strand
instead of across it - shows spread on one axis only.

Run:
  blender --background --factory-startup --python check_barbed_kit.py -- --kit <dir>
"""

import bpy
import os
import sys
from mathutils import Vector

# From build_fence_barbed_kit.py. Restated rather than imported so this check runs
# against the FBX on disk even if the builder is edited afterwards.
PITCH = 4.0
WIRE_R = 0.0045
BARB_REACH = 0.030
BARB_PITCH = 0.240
WIRE_Z = 2.6099
STRAND_OFFSETS_Y = (-0.020, 0.0, 0.020)


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    kit = argv[argv.index("--kit") + 1] if "--kit" in argv else r"A:\Zombera\artifacts\blender\fence-kit"

    bpy.ops.wm.read_factory_settings(use_empty=True)
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=os.path.join(kit, "Fence_Panel_ChainlinkBarbed_4m.fbx"))
    objs = [o for o in bpy.data.objects if o not in before and o.type == "MESH"]
    if not objs:
        print("CHECK_FAIL no mesh imported")
        return

    # Slot 0 only. Slot 1 is the fabric plane and must not be measured as topping.
    pts = []
    slot_counts = {}
    for ob in objs:
        mw = ob.matrix_world
        for poly in ob.data.polygons:
            slot_counts[poly.material_index] = slot_counts.get(poly.material_index, 0) + 1
            if poly.material_index != 0:
                continue
            for i in poly.vertices:
                pts.append(mw @ ob.data.vertices[i].co)

    print("SLOTS " + ",".join("%d:%d" % (k, slot_counts[k]) for k in sorted(slot_counts)))
    print("SLOT0_VERTS=%d" % len(pts))

    xs = [p.x for p in pts]
    print("SLOT0_EXTENT x=[%.4f, %.4f]" % (min(xs), max(xs)))

    # ---- the strands -------------------------------------------------------
    # Wire material at the panel edges: thin in Z at the wire height, within 0.05 of
    # an edge. If the strand were still the original 19 mm stub this finds nothing.
    edge = [p for p in pts
            if abs(p.z - WIRE_Z) < 0.05 and (p.x <= -1.95 or p.x >= 1.95)]
    print("WIRE_VERTS_AT_EDGES=%d" % len(edge))
    if edge:
        print("  span reaches x=[%.4f, %.4f]" % (min(p.x for p in edge), max(p.x for p in edge)))

    # ---- the barbs, at their designed stations -----------------------------
    half = PITCH * 0.5
    stations = int(PITCH / BARB_PITCH)
    radius = 0.06

    crosses = 0
    ticks = 0
    missing = 0
    checked = 0
    worst = None

    for i in range(stations):
        bx = -half + BARB_PITCH * (i + 0.5)
        for sy in STRAND_OFFSETS_Y:
            near = [p for p in pts
                    if abs(p.x - bx) < radius and abs(p.z - WIRE_Z) < radius
                    and abs(p.y - sy) < radius]
            if not near:
                missing += 1
                continue

            checked += 1
            dx = max(p.x for p in near) - min(p.x for p in near)
            dz = max(p.z for p in near) - min(p.z for p in near)
            reach_y = max(abs(p.y - sy) for p in near)

            # A cross spreads on BOTH face axes (X and Z). A tick spreads on one.
            is_cross = dx > 0.03 and dz > 0.03 and reach_y > WIRE_R
            if is_cross:
                crosses += 1
            else:
                ticks += 1
            if worst is None or dx + dz < worst[1] + worst[2]:
                worst = (bx, dx, dz, reach_y)

    expected = stations * len(STRAND_OFFSETS_Y)
    print("STATIONS=%d  STRANDS=%d  SAMPLED=%d  MISSING=%d" %
          (stations, len(STRAND_OFFSETS_Y), checked, missing))
    print("BARBS_WELL_FORMED=%d" % crosses)
    print("BARBS_DEGENERATE=%d" % ticks)
    if worst:
        print("NARROWEST barb x=%.3f  dx=%.4f  dz=%.4f  reach_y=%.4f" % worst)

    # Every designed station on every strand must carry a well-formed barb.
    ok = (len(edge) > 0 and missing == 0 and ticks == 0 and crosses == expected)
    print("EXPECTED_BARBS=%d" % expected)
    print("CHECK_RESULT=" + ("PASS" if ok else "FAIL"))
    print("CHECK_DONE")


main()
