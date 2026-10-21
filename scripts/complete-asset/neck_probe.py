"""LIST the boundary loops left on one cut garment, so a close-up can be framed on the right one.

    blender -b clothes-fit/build27/steps/02-cut/cut-armour.blend \
        --python scripts/complete-asset/neck_probe.py -- --object "Swat Armour"
"""

import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402


def say(message=""):
    print(message, flush=True)


def main(argv):
    name = ""
    i = 0
    while i < len(argv):
        if argv[i] == "--object" and i + 1 < len(argv):
            name = argv[i + 1]
            i += 2
        else:
            i += 1
    if not name:
        name = next((obj.name for obj in bpy.data.objects
                     if obj.type == "MESH" and "armour" in obj.name.lower()), "")
    obj = bpy.data.objects.get(name)
    if obj is None:
        say("NECK_PROBE_FAIL no object %r; meshes: %s"
            % (name, ", ".join(o.name for o in bpy.data.objects if o.type == "MESH")))
        return
    points = cut_report.world_points(obj)
    polys = cut_report.faces(obj)
    loops = cut_report.ordered_loops(cut_report.boundary_edges(polys))
    # PIECE COUNT IS THE DETACHMENT TEST. A cut deletes faces; if it also SEPARATES a piece, the sleeve arrives at
    # the fit as its own loose tube and the fit has no reason to move it with the arm. Counting connected pieces
    # before and after the cut distinguishes "the fit dropped the sleeve" from "the cut handed it over detached".
    say("NECK_PROBE object=%s verts=%d faces=%d loops=%d pieces=%d"
        % (obj.name, len(points), len(polys), len(loops), len(cut_report.surface_components(polys))))
    rows = []
    for index, loop in enumerate(loops):
        if len(loop) < 3:
            continue
        pts = [points[vertex] for vertex in loop]
        centre = sum(pts, Vector()) / len(pts)
        low = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
        high = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
        radii = [(p - centre).length for p in pts]
        mean = sum(radii) / len(radii)
        spread = (max(radii) - min(radii)) / mean if mean else 0.0
        perimeter = sum((pts[(k + 1) % len(pts)] - pts[k]).length for k in range(len(pts)))
        rows.append({"index": index, "verts": len(loop), "centre": centre, "low": low, "high": high,
                     "radius": mean, "spread": spread, "perimeter": perimeter,
                     "area": cut_report.polygon_area(points, loop), "loop": loop})
    for row in sorted(rows, key=lambda r: -r["centre"].z):
        say("NECK_LOOP %2d verts=%3d centre=(%+.3f,%+.3f,%+.3f) r=%.4f spread=%.3f size=%.3fx%.3fx%.3f area=%.5f"
            % (row["index"], row["verts"], row["centre"].x, row["centre"].y, row["centre"].z,
               row["radius"], row["spread"], row["high"].x - row["low"].x, row["high"].y - row["low"].y,
               row["high"].z - row["low"].z, row["area"]))
    low = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
    high = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
    say("NECK_BOX location=(%+.4f,%+.4f,%+.4f) low=(%+.4f,%+.4f,%+.4f) high=(%+.4f,%+.4f,%+.4f)"
        % (obj.location.x, obj.location.y, obj.location.z, low.x, low.y, low.z, high.x, high.y, high.z))
    meshes = [o.name for o in bpy.data.objects if o.type == "MESH"]
    say("NECK_PROBE meshes=%s" % ", ".join(meshes))
    say("NECK_PROBE_DONE")


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
