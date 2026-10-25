"""READ THE PLACEMENT ERROR BACK OUT OF AN EDITED BLEND.

`make_placer_blend.py` writes a small file with one object per hand where the placer left it, at identity. Move
them in Blender, save, and this turns those object transforms into the numbers the fit actually consumes:

    rotation about that hand's own centroid + a translation in mm   ->  `glove_place` in items.py
    uniform scale                                                   ->  `glove_scale`

The centroid form matters: the placer applies a correction about EACH hand's own centroid, because one centroid for
the pair would swing each hand about a point between them. So a rotation about the world origin has to be re-expressed
about the hand, which is what this does - and it reports the shift that goes with it, not just the angle.

    python AgentScripts\\solve_place_from_edit.py --build 156
    blender -b <edited blend> --python AgentScripts\\solve_place_from_edit.py -- --object-prefix Glove_Placer
"""
import argparse
import glob
import json
import math
import os
import subprocess
import sys

BLENDER = r"C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

READ = r'''
import bpy, json, math, sys
from mathutils import Vector
argv = sys.argv[sys.argv.index("--") + 1:]
prefix, out = argv[0], argv[1]
payload = []
for ob in sorted(bpy.data.objects, key=lambda o: o.name):
    if not ob.name.startswith(prefix) or ob.type != "MESH":
        continue
    mw = ob.matrix_world.copy()
    loc, rot, scale = mw.decompose()
    centre = sum((v.co for v in ob.data.vertices), Vector()) / max(1, len(ob.data.vertices))
    payload.append({"name": ob.name,
                    "det": mw.to_3x3().determinant(),
                    "scale": round(scale.x, 6),
                    "angle_deg": round(math.degrees(rot.angle), 4),
                    "axis": [round(c, 6) for c in rot.axis],
                    "loc": [round(c, 6) for c in loc],
                    "baseline": [round(c, 6) for c in ob.get("place_baseline", (0.0, 0.0, 0.0))],
                    "centre": [round(c, 6) for c in centre],
                    "verts": len(ob.data.vertices)})
json.dump(payload, open(out, "w"))
print("READ_EDIT %d object(s)" % len(payload))
'''


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--build", type=int, default=0)
    parser.add_argument("--blend", default="")
    opt = parser.parse_args(sys.argv[1:])
    blend = opt.blend
    if not blend:
        import re
        builds = [int(hit.group(1)) for hit in
                  (re.match(r"^build(\d+)$", os.path.basename(p))
                   for p in glob.glob(os.path.join(ROOT, "clothes-fit", "*")) if os.path.isdir(p)) if hit]
        if not builds:
            raise SystemExit("no clothes-fit/build<N> folders")
        build = opt.build or max(builds)
        blend = os.path.join(ROOT, "clothes-fit", "build%d" % build, "placer-preview", "placer.blend")
    if not os.path.exists(blend):
        raise SystemExit("no %s - run AgentScripts/make_placer_blend.py first" % blend)
    import tempfile
    with tempfile.TemporaryDirectory() as tmp:
        script = os.path.join(tmp, "read.py")
        out = os.path.join(tmp, "edit.json")
        open(script, "w", encoding="utf-8").write(READ)
        subprocess.run([BLENDER, "-b", blend, "--python", script, "--", "Glove_Placer", out], check=True)
        rows = json.load(open(out, encoding="utf-8"))

    if not rows:
        raise SystemExit("no Glove_Placer_* objects in %s" % blend)
    print("%-16s %7s %9s  %-26s %s" % ("object", "scale", "rot deg", "axis", "shift from the placer (mm)"))
    lines = []
    row_lines = []
    for row in rows:
        # EACH GLOVE'S ORIGIN IS ITS OWN GEOMETRY, so a rotation about the object is already a rotation about that
        # hand's centre - which is the form the placer applies per hand. `place_baseline` records where the placer
        # left the object, so the shift is measured against that and not against the world origin.
        shift = [row["loc"][k] - row["baseline"][k] for k in range(3)]
        axis = row["axis"]
        print("%-16s %7.4f %9.2f  (%+.3f, %+.3f, %+.3f)  (%+.1f, %+.1f, %+.1f)"
              % (row["name"], row["scale"], row["angle_deg"], axis[0], axis[1], axis[2],
                 shift[0] * 1000, shift[1] * 1000, shift[2] * 1000))
        lines.append("%s: axis %+.4f,%+.4f,%+.4f  %.3f deg  shift %.5f,%.5f,%.5f  scale %.5f"
                     % (row["name"], axis[0], axis[1], axis[2], row["angle_deg"],
                        shift[0], shift[1], shift[2], row["scale"]))
        # THE PER-HAND KEY: `Glove_Placer_L` is the BODY'S left, and the placer accepts `glove_place_l` so that one
        # hand can be corrected while the other keeps exactly the placement it already has.
        hand = row["name"].rsplit("_", 1)[-1].lower()
        key = "glove_place_%s" % hand if hand in ("l", "r") else "glove_place"
        row_lines.append((key, "%.6f,%.6f,%.6f,%.4f,%.6f,%.6f,%.6f"
                          % (axis[0], axis[1], axis[2], row["angle_deg"], shift[0], shift[1], shift[2])))
        if abs(row["det"] + 1.0) < 1e-4:
            print("    WARNING: this object's transform has NEGATIVE determinant - it is MIRRORED, which the "
                  "placer's correction form (rotation + shift) cannot express")
    print("\nglove_place form (axis, deg, shift x,y,z), per hand:")
    for line in lines:
        print("  " + line)
    print("\nrow lines - axis, deg, shift metres. One hand per key, so a fix on L cannot move R:")
    for key, value in row_lines:
        print('  %s="%s",' % (key, value))
    return 0


if __name__ == "__main__":
    sys.exit(main())
