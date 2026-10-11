"""Measure the sidewalk band AT EACH DRIVEWAY, then write it to a small file.

WHY THIS RUNS BEFORE THE SCENE IS DELETED. Every attempt to place an apron so far has
had to GUESS which end of the driveway crossing is the carriageway, and the guess has
been wrong twice - once putting the apron in the grass, once laying it across the
driveway. The scene can answer that question outright: at each crossing, walk the
band's own vertices along the ramp axis and see which end is at carriageway height and
which end is up at pavement height. The road end is the low one.

The answer is tiny - 81 rows of numbers - so it is saved as band_measure.tsv and
survives the scene being thrown away. After that the aprons can be generated from
measurements alone, with nothing left to guess.

Run:
    blender.exe --background <CityBlocks.blend> --python scripts/pavement/measure_band.py
"""

import csv
import os
import sys

import bpy

OUT = r"A:\Zombera\zombera_city_export"
CROSSINGS = os.path.join(OUT, "crossings.tsv")
BAND_TSV = os.path.join(OUT, "band_measure.tsv")

# How close a vertex must be to the crossing's centre line, along the street, to
# count as part of this driveway rather than the general run of pavement.
WINDOW_M = 1.5


def _read_crossings():
    rows = []
    with open(CROSSINGS, "r", encoding="utf-8") as fh:
        for r in csv.DictReader(fh, delimiter="\t"):
            try:
                rows.append({
                    "x0": float(r["xMin"]), "x1": float(r["xMax"]),
                    "z0": float(r["zMin"]), "z1": float(r["zMax"]),
                })
            except (KeyError, ValueError):
                continue
    return rows


def _band_object():
    """The sidewalk mesh, found by its material rather than by name."""
    for o in bpy.context.scene.objects:
        if o.type != 'MESH':
            continue
        for m in o.data.materials:
            if m is not None and "sidewalk" in m.name.lower():
                return o
    return None


def load_points(obj):
    """World-space vertices. Read once - 87k of them is too many to re-read per row."""
    mw = obj.matrix_world
    return [(mw @ v.co) for v in obj.data.vertices]


def measure(points, c):
    """Band geometry at one crossing, in Blender axes (x = Unity x, y = Unity z, z = height).

    The ramp axis is whichever axis of the crossing rect is LONGER - a driveway opening
    is about 3 m and the capture reach is 8 m plus the driveway, so the long side can
    only be the ramp. That is measured here rather than read from the crossing's
    rampAlongX flag, which has been misread twice.
    """
    x_span = abs(c["x1"] - c["x0"])
    z_span = abs(c["z1"] - c["z0"])
    ramp_along_x = x_span >= z_span

    if ramp_along_x:
        along_lo, along_hi = sorted((c["z0"], c["z1"]))
        ramp_lo, ramp_hi = sorted((c["x0"], c["x1"]))
    else:
        along_lo, along_hi = sorted((c["x0"], c["x1"]))
        ramp_lo, ramp_hi = sorted((c["z0"], c["z1"]))

    # Widen the along-street window slightly: a driveway's opening is the rect's
    # short side, and the band edge runs a little past it.
    a_lo = along_lo - WINDOW_M
    a_hi = along_hi + WINDOW_M

    near = []
    for p in points:
        along = p.x if ramp_along_x else p.y
        ramp = p.y if ramp_along_x else p.x
        if a_lo <= along <= a_hi and ramp_lo - 1.0 <= ramp <= ramp_hi + 1.0:
            near.append((ramp, p.z))

    if not near:
        return None

    tops = [z for (_r, z) in near]
    top = max(tops)
    # The carriageway end is the LOW end of the ramp axis: the band drops to the road.
    lo = min(near, key=lambda t: t[0])
    hi = max(near, key=lambda t: t[0])
    return {
        "ramp_along_x": ramp_along_x,
        "road_end": lo[0], "road_z": lo[1],
        "lot_end": hi[0], "lot_z": hi[1],
        "top_z": top,
        "verts": len(near),
    }


def main():
    obj = _band_object()
    if obj is None:
        print("BAND_MEASURE_FAILED no sidewalk mesh in this file")
        raise SystemExit(1)
    points = load_points(obj)
    print("BAND_VERTS=%d" % len(points))

    rows = _read_crossings()
    out = []
    for i, c in enumerate(rows):
        m = measure(points, c)
        if m is None:
            continue
        m["index"] = i
        out.append(m)

    if not out:
        print("BAND_MEASURE_FAILED no crossing had band vertices near it")
        raise SystemExit(1)

    with open(BAND_TSV, "w", encoding="utf-8", newline="") as fh:
        w = csv.DictWriter(fh, delimiter="\t",
                           fieldnames=["index", "ramp_along_x", "road_end", "road_z",
                                       "lot_end", "lot_z", "top_z", "verts"])
        w.writeheader()
        for m in out:
            w.writerow(m)

    lows = [m["road_z"] for m in out]
    tops = [m["top_z"] for m in out]
    print("BAND_MEASURED=%d" % len(out))
    print("BAND_ROAD_Z min=%.3f max=%.3f" % (min(lows), max(lows)))
    print("BAND_TOP_Z  min=%.3f max=%.3f" % (min(tops), max(tops)))
    print("BAND_TSV=%s" % BAND_TSV)
    print("BAND_DONE")


if __name__ == "__main__":
    main()
