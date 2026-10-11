"""Prototype the driveway apron against the REAL 81 crossings, before any C#.

WHY PROTOTYPE HERE FIRST. An apron is the sloped paved wing a vehicle crosses
between the carriageway and a dropped kerb. Every dimension it needs - where the
driveways are, how wide they open, which way the street runs - is already measured
and sitting in crossings.tsv, so the geometry can be built and LOOKED AT in the real
scene for the cost of one script. Building it in C# first would mean a mesher edit,
a re-export and a full content rebuild to answer a question a render answers now.

WHAT IT PLACES, from measurements rather than invention:

    opening            3.00 m   all 81 crossings measured identical
    reach across walk  8.00 m   SidewalkDrivewayCrossing.OutwardReachMeters
    driveway level     0.02 m   proceduralSidewalkDrivewayTopOffsetMeters
    carriageway level  0.00 m   flat terrain in this scene
    pavement top       0.12 m   measured off the band mesh

FRAME. Blender (x, y, z) = Unity (x, z, y), verified against the exported meshes:
the crossing at Unity x [-138.20, -135.20] z [-200.60, -188.38] lands at Blender
x [-138.20, -135.20] y [-200.60, -188.38], and the band spans z [-0.12, 0.12] with
the ground at 0. So HEIGHT IS BLENDER Z, and the apron is built in XY at a z.

Run:
    blender.exe --background --factory-startup --python scripts/pavement/build_aprons.py
"""

import csv
import os
import sys

import bpy
from mathutils import Vector

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import preview as pv  # noqa: E402

OUT_DIR = r"A:\Zombera\zombera_city_export"
BLEND = os.path.join(OUT_DIR, "CityBlocks.blend")
CROSSINGS = os.path.join(OUT_DIR, "crossings.tsv")

# Measured constants. See the module docstring for where each comes from.
CARRIAGEWAY_Z = 0.00
DRIVEWAY_Z = 0.02
PAVEMENT_Z = 0.12

# How far the apron reaches from the ROAD EDGE inward to the lot, in metres.
#
# This is the pavement band's width, not the crossing's 8 m capture reach. The band
# is kerb 0.4 + walk 2.0 + extra 0.1 = 2.5 m, and the apron is the surface a vehicle
# crosses BETWEEN the carriageway and the dropped kerb - so it spans the pavement
# and stops. Reaching the full capture distance ran the apron 13.7 m back into the
# lot on top of the driveway paint, which is what the first placement did.
APRON_REACH_M = 2.5

# The road edge sits this far outside the driveway end of the crossing rect.
#
# MEASURED, NOT DERIVED. The rect is captured with OutwardReachMeters = 8 past the
# lot edge, so its two ends are the lot edge and the road edge - but which end is
# which has to be observed, because getting it backwards is exactly the error this
# constant exists to pin down. In the Blender view the band and the carriageway lie
# on the HIGH side of the crossing's ramp coordinate and the lot on the low side, so
# the road edge is max(ramp) and the ramp runs from there back toward the lot.
ROAD_EDGE_AT_MAX_RAMP = True


# A small lift off the terrain plane, in metres.
#
# The carriageway end of the apron sits at grade, which is exactly where the ground
# mesh is, and two coplanar surfaces z-fight - visible in the render as flat grey
# patches flickering against the grass. Ground surfaces in this project are lifted
# for the same reason (RoadStackSampleLiftMeters). 5 mm is far below anything a
# player could see in silhouette and far above float precision at these coordinates.
LIFT_M = 0.005


def _read_crossings():
    rows = []
    if not os.path.isfile(CROSSINGS):
        return rows
    with open(CROSSINGS, "r", encoding="utf-8") as fh:
        for r in csv.DictReader(fh, delimiter="\t"):
            try:
                rows.append({
                    "x0": float(r["xMin"]), "x1": float(r["xMax"]),
                    "z0": float(r["zMin"]), "z1": float(r["zMax"]),
                    "rampX": r["rampAlongX"] == "1",
                })
            except (KeyError, ValueError):
                continue
    return rows


def _apron_verts(c):
    """One apron's opening and reach from a crossing rect.

    Returns (along0, along1, kerb, road): the driveway's opening measured along the
    street, and the two ends of the ramp - `road` at the carriageway, `kerb` at the
    dropped kerb across APRON_REACH_M of pavement.

    THE LONG AXIS OF THE RECT IS THE RAMP. Decided by MEASURING the rect, not by
    reading rampAlongX, because that field has now been interpreted both ways and one
    of the two readings produced aprons laid across the driveway.

    It is also self-evident in the numbers once the sizes are compared: a crossing is
    a driveway opening about 3 m wide crossed with a capture reach of
    OutwardReachMeters (8) plus the driveway, so the ramp side is ~12 m and the
    opening side ~3 m. The long side cannot be the opening.

    Returns (a0, a1, kerb, road): the opening measured along the street, and the two
    ends of the ramp - `road` at the carriageway, `kerb` at the dropped kerb one
    pavement width inward.
    """
    x_span = abs(c["x1"] - c["x0"])
    z_span = abs(c["z1"] - c["z0"])

    if x_span >= z_span:
        # Ramp runs along X; the opening is the Z span.
        ramp0, ramp1 = c["x0"], c["x1"]
        along0, along1 = c["z0"], c["z1"]
    else:
        # Ramp runs along Z; the opening is the X span.
        ramp0, ramp1 = c["z0"], c["z1"]
        along0, along1 = c["x0"], c["x1"]

    lo, hi = min(ramp0, ramp1), max(ramp0, ramp1)
    if ROAD_EDGE_AT_MAX_RAMP:
        road, inward = hi, -1.0
    else:
        road, inward = lo, 1.0
    kerb = road + inward * APRON_REACH_M

    # The opening is the driveway. The capture rect is widened outward along the
    # RAMP axis only, so the along-street span is already the true opening and is
    # used as-is rather than narrowed to some nominal width.
    a0, a1 = min(along0, along1), max(along0, along1)

    return a0, a1, kerb, road


def _build_apron(name, col, mat, c):
    a0, a1, kerb, road = _apron_verts(c)

    # The slab: width of the driveway by width of the pavement, with the two long
    # edges at the kerb and the carriageway. Built in the RAMP's own frame - the first
    # coordinate runs across the pavement, the second along the street - and only then
    # mapped onto X/Y, so the axis question is answered once in _apron_verts and
    # cannot leak in here.
    verts_ramp_frame = [
        (kerb, a0, DRIVEWAY_Z),
        (kerb, a1, DRIVEWAY_Z),
        (road, a1, CARRIAGEWAY_Z),
        (road, a0, CARRIAGEWAY_Z),
    ]

    # The SAME rule _apron_verts used, re-derived from the rect rather than re-read
    # from c["rampX"]. Two places deciding the axis is how they came to disagree.
    if abs(c["x1"] - c["x0"]) >= abs(c["z1"] - c["z0"]):
        verts = [(u, v, h + LIFT_M) for (u, v, h) in verts_ramp_frame]
    else:
        verts = [(v, u, h + LIFT_M) for (u, v, h) in verts_ramp_frame]
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], [(0, 1, 2, 3)])
    me.update()
    # UVs in world metres over the tile, so the apron carries the pavement's own
    # texel density rather than an arbitrary 0-1 stretch.
    uv = me.uv_layers.new(name="UVMap")
    for loop in me.loops:
        co = me.vertices[loop.vertex_index].co
        uv.data[loop.index].uv = (co.x / 4.0, co.y / 4.0)
    obj = bpy.data.objects.new(name, me)
    col.objects.link(obj)
    obj.data.materials.append(mat)
    return obj


def build_aprons():
    col = bpy.data.collections.get("Aprons")
    if col is not None:
        for o in list(col.objects):
            bpy.data.objects.remove(o, do_unlink=True)
        bpy.data.collections.remove(col)
    col = bpy.data.collections.new("Aprons")
    bpy.context.scene.collection.children.link(col)

    mat = pv.build_material("M_Apron", r"A:\Zombera\artifacts\pavement\textures\sidewalk",
                            "T_Pavement_Slab", 2.0)

    rows = _read_crossings()
    built = 0
    for i, c in enumerate(rows):
        a0, a1, kerb, road = _apron_verts(c)
        # A real driveway opening and a ramp that actually reaches.
        if abs(a1 - a0) < 0.1 or abs(road - kerb) < 0.1:
            continue
        _build_apron("Apron_%03d" % i, col, mat, c)
        built += 1
    return col, built, len(rows)


def main():
    bpy.ops.wm.open_mainfile(filepath=BLEND)
    col, built, total = build_aprons()
    print("APRON_CROSSINGS=%d" % total)
    print("APRON_BUILT=%d" % built)
    bpy.ops.wm.save_as_mainfile(filepath=BLEND)
    print("APRON_SAVED=%s" % BLEND)
    print("APRON_DONE")


if __name__ == "__main__":
    main()
