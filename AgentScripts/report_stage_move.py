"""Read back a hand-placed stage and turn it into a NUMBER - the correction the placer should have used.

`make_stage_blend.py` puts one stage into an openable blend and leaves the garment selected. A human drags it to
where it belongs and saves. This compares that saved geometry against the stage dump it started from and reports
the best-fit similarity transform (translation, rotation about what axis, uniform scale), which is exactly the
shape of the correction `place_shirt` applies.

WHY A BEST FIT AND NOT A BOUNDS COMPARISON. Bounds cannot tell a rotation from a scale - a garment turned 30 deg
about its own vertical has the same extents as the original but is upside down in the wrong place, which is the
exact class of mistake this project has already shipped once (a 180 deg yaw without the translation that goes with
it fitted at the front and buried the back panel). A correspondence-based fit uses all 1564 vertex pairs and its
residual says how good the match is.

    blender -b clothes-fit/placer-check.blend --python AgentScripts\\report_stage_move.py -- \
        --object "PLACER - move me" --stage clothes-fit/build101/stages/01-Swat Armour_M-placer.json
"""

import json
import math
import sys

import bpy
import numpy as np

argv = sys.argv
tail = argv[argv.index("--") + 1:] if "--" in argv else []

object_name, stage_path = "", ""
i = 0
while i < len(tail):
    if tail[i] == "--object" and i + 1 < len(tail):
        object_name = tail[i + 1]
        i += 2
    elif tail[i] == "--stage" and i + 1 < len(tail):
        stage_path = tail[i + 1]
        i += 2
    else:
        i += 1

if not object_name or not stage_path:
    raise SystemExit("--object <name> --stage <json> are required")

obj = bpy.data.objects.get(object_name)
if obj is None or obj.type != "MESH":
    raise SystemExit("no mesh %r in this file" % object_name)

bpy.context.view_layer.update()
matrix = obj.matrix_world
now = np.array([list(matrix @ v.co) for v in obj.data.vertices], dtype=float)
with open(stage_path, "r", encoding="utf-8") as handle:
    stage = json.load(handle)
was = np.array(stage["points"], dtype=float)
if was.shape != now.shape:
    raise SystemExit("vertex count changed (%d vs %d): this file is not the stage it was made from"
                     % (now.shape[0], was.shape[0]))

c_now, c_was = now.mean(axis=0), was.mean(axis=0)
a, b = was - c_was, now - c_now
cov = b.T @ a
u, s, vt = np.linalg.svd(cov)
rot = u @ vt
if np.linalg.det(rot) < 0.0:                     # a reflection is never the answer - see AGENTS.md on diag(1,-1,1)
    u[:, -1] *= -1.0
    rot = u @ vt
scale = float(np.sqrt(((b ** 2).sum()) / max(((a ** 2).sum()), 1e-12)))
predicted = (a @ rot.T) * scale
residual = float(np.sqrt(((b - predicted) ** 2).sum(axis=1).mean()))
angle = math.degrees(math.acos(max(-1.0, min(1.0, (np.trace(rot) - 1.0) / 2.0))))
axis = np.array([rot[2, 1] - rot[1, 2], rot[0, 2] - rot[2, 0], rot[1, 0] - rot[0, 1]])
norm = np.linalg.norm(axis)
axis = axis / norm if norm > 1e-9 else np.array([0.0, 0.0, 1.0])

print("STAGE_MOVE object=%r" % obj.name)
print("  translation  dX %+.4f  dY %+.4f  dZ %+.4f  m   (length %.4f)"
      % (c_now[0] - c_was[0], c_now[1] - c_was[1], c_now[2] - c_was[2],
         float(np.linalg.norm(c_now - c_was))))
print("  rotation     %.2f deg about (%.3f, %.3f, %.3f)" % (angle, axis[0], axis[1], axis[2]))
print("  scale        x%.4f" % scale)
print("  fit residual %.4f m mean per vertex" % residual)
print("  object loc (%.4f, %.4f, %.4f) rot_euler (%.2f, %.2f, %.2f) scale (%.4f, %.4f, %.4f)"
      % (obj.location.x, obj.location.y, obj.location.z,
         math.degrees(obj.rotation_euler.x), math.degrees(obj.rotation_euler.y),
         math.degrees(obj.rotation_euler.z), obj.scale.x, obj.scale.y, obj.scale.z))
print("STAGE_MOVE_DONE", flush=True)
