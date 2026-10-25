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

    for each designed barb station, on each strand:
        gather the slot-0 vertices within a small radius that are NOT wire
        measure how far the barb reaches on the two axes perpendicular to the strand

WHY THE WIRE IS REMOVED FIRST. The strand is a chain of boxes 0.039 m long and, at the
wire height, it is the only geometry that spans X: any window wide enough to hold a
30 mm barb also holds two or three segment boundaries, so the spread ALONG the strand
is at least one segment length whatever the barb does. An earlier revision measured that
spread and called it a cross test - `dx > 0.03` could not fail - and let a barb floating
22 mm off the wire satisfy `reach_y`. The wire's own footprint is now excluded before
anything is measured.

The strand runs along X, so the cross the builder makes lies in YZ: spurs at +-Y and
+-Z, each running from the strand axis out to BARB_REACH. A cross reaches out on BOTH of
those axes and covers all four quadrants round the strand. A tick - the failure mode
when the spurs are splayed along the run instead of across it - reaches on Z only,
because its other two spurs point along X where they merge with the strand. A barb
detached from the wire reaches on one axis without crossing the other.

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
BARB_ROD_R = 0.0035
BARB_PITCH = 0.240
WIRE_Z = 2.6099
STRAND_OFFSETS_Y = (-0.020, 0.0, 0.020)


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    kit = argv[argv.index("--kit") + 1] if "--kit" in argv else r"A:\Zombera\artifacts\blender\fence-kit-barbed"

    # THAT DEFAULT IS THE BARBED BUILDER'S OWN `--out`, NOT THE BASE KIT. The piece is
    # only ever in `fence-kit` when someone has hand-copied a `--publish` into it, and
    # measuring that copy silently checks a file that is not the one just built. Pass
    # --kit <dir> to read the published folder instead. Absent piece fails here, in the
    # same CHECK_RESULT vocabulary as a failed measurement, rather than in the importer.
    fbx = os.path.join(kit, "Fence_Panel_ChainlinkBarbed_4m.fbx")
    if not os.path.exists(fbx):
        print("CHECK_FAIL no barbed panel at %s" % fbx)
        print("CHECK_RESULT=FAIL")
        print("CHECK_DONE")
        return

    bpy.ops.wm.read_factory_settings(use_empty=True)
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=fbx)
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
    # FBX round-trip and this file's 4-decimal restatement of WIRE_Z both move a
    # coordinate by a few 1e-6. 0.5 mm is far above that and far below a 7 mm barb rod.
    eps = 0.0005
    reach_min = BARB_REACH * 0.8  # 24 mm of the 30 mm spur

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
            # Drop the wire BEFORE measuring. A wire box sits within WIRE_R of ONE of
            # the strand axes and at WIRE_R in Z, so the distance is taken to the
            # NEAREST axis - testing only this loop's own strand would readmit the far
            # strand's wire as if it were a 40 mm barb arm.
            barb = [p for p in near
                    if abs(p.z - WIRE_Z) > WIRE_R + eps
                    or min(abs(p.y - s) for s in STRAND_OFFSETS_Y) > WIRE_R + eps]
            # The +-Z spurs are the only barb geometry within a rod radius of the
            # strand's OWN axis - the neighbouring strands are 20 mm away, so none of
            # their vertices reaches in. That is what pins a barb to EACH strand: the
            # rest of the measurement is partly satisfied by the station's other two
            # strands, and this is not.
            spine = [p for p in barb if abs(p.y - sy) <= BARB_ROD_R + eps]
            spine_z = max((abs(p.z - WIRE_Z) for p in spine), default=0.0)
            if not barb or spine_z < reach_min:
                missing += 1
                continue

            checked += 1
            # A spur that points out in Y is the only geometry whose Z offset is within
            # a rod thickness while its Y offset is large: a +-Z spur is 30 mm out in Z,
            # and the strand's own wire has already been removed.
            horizontal = [p for p in barb if abs(p.z - WIRE_Z) <= BARB_ROD_R + eps]
            arm_hi = max((p.y - sy for p in horizontal), default=0.0)
            arm_lo = min((p.y - sy for p in horizontal), default=0.0)
            reach_z = max(abs(p.z - WIRE_Z) for p in barb)
            quadrants = {(p.y > sy, p.z > WIRE_Z) for p in barb}

            # A cross reaches out on BOTH axes perpendicular to the strand and covers
            # all four quadrants round it. A tick - spurs splayed along the run instead
            # of across it - has no Y spur at all, and a barb detached from the wire has
            # no spur crossing its axis.
            is_cross = (arm_hi >= reach_min and -arm_lo >= reach_min
                        and reach_z >= reach_min and len(quadrants) == 4)
            if is_cross:
                crosses += 1
            else:
                ticks += 1
            if worst is None or (min(arm_hi, -arm_lo, reach_z)
                                 < min(worst[1], -worst[2], worst[3])):
                worst = (bx, arm_hi, arm_lo, reach_z, len(quadrants))

    expected = stations * len(STRAND_OFFSETS_Y)
    print("STATIONS=%d  STRANDS=%d  SAMPLED=%d  MISSING=%d" %
          (stations, len(STRAND_OFFSETS_Y), checked, missing))
    print("BARBS_WELL_FORMED=%d" % crosses)
    print("BARBS_DEGENERATE=%d" % ticks)
    if worst:
        print("NARROWEST barb x=%.3f  arm_hi=%.4f  arm_lo=%.4f  reach_z=%.4f  quadrants=%d"
              % worst)

    # Every designed station on every strand must carry a well-formed barb.
    ok = (len(edge) > 0 and missing == 0 and ticks == 0 and crosses == expected)
    print("EXPECTED_BARBS=%d" % expected)
    print("CHECK_RESULT=" + ("PASS" if ok else "FAIL"))
    print("CHECK_DONE")


main()
