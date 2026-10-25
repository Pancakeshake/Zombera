"""Read-only openings probe: measure a blend's garment boundary loops and report them as gate-readable text.

    blender --background <cut.blend> --python scripts/complete-asset/openings_probe.py -- \
        --object Long_shirt --kind shirt [--table]

Prints one `LOOP|` line per boundary loop (with `--table`) and one line the gate parses:

    CUT_OPENINGS|<object>|kind=<kind>|found=<label,...>|missing=<label,...>|extra=<n>

`found` lists the recognised real openings, `missing` is what the kind requires and the mesh does not have,
and `extra` counts rims classified `other` (pockets, flaps: reported, never a failure). The classifier lives
in `scripts/blender/garment_openings.py`; this script only opens the file and formats its answer.
"""

import argparse
import os
import sys

import bmesh
import bpy

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "blender"))

import garment_openings  # noqa: E402


def _args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    parser = argparse.ArgumentParser(description="Report a garment's boundary loops as openings.")
    parser.add_argument("--object", required=True)
    parser.add_argument("--kind", default="none",
                        choices=sorted(garment_openings.EXPECTED))
    parser.add_argument("--table", action="store_true", help="print a LOOP| line per boundary loop")
    return parser.parse_args(argv)


def main():
    opts = _args()
    obj = bpy.data.objects.get(opts.object)
    if obj is None or obj.type != "MESH":
        raise SystemExit("object %r is not a mesh in %s" % (opts.object, bpy.data.filepath))
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.verts.index_update()
    rows = garment_openings.measures_from_bmesh(bm)
    bm.free()
    measures = [measure for _loop, measure in rows]
    labels = garment_openings.classify(measures, opts.kind)
    if opts.table:
        for index, (measure, label) in enumerate(zip(measures, labels)):
            print("LOOP|%s|i=%d|verts=%d|r_mm=%.2f|z=%.3f|lat=%.3f|class=%s"
                  % (obj.name, index, measure["verts"], measure["radius_m"] * 1000.0,
                     measure["z_frac"], measure["lateral_frac"], label))
    missing, extra, found = garment_openings.compare_openings(opts.kind, labels)
    print("CUT_OPENINGS|%s|kind=%s|found=%s|missing=%s|extra=%d"
          % (obj.name, opts.kind, ",".join(found) or "-", ",".join(missing) or "-", extra))


if __name__ == "__main__":
    main()
