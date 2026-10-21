"""Verify the mis-seeded markers against the mesh itself, and compute corrected marker positions.

FOUND. ARP's deform chain contains no `arm.l` / `forearm.l`; the arm is carried by `arm_stretch.l` and
`forearm_stretch.l`. Measured on the built rig:

    shoulder.l        head=[0.1579, 0.0628, 0.518]   tail=[0.6317, 0.0628, 0.518]
    forearm_stretch.l head=[0.7312, 0.0624, 0.1711]  tail=[0.7816, 0.0456, 0.3403]
    hand.l            head=[0.8320, 0.0288, 0.5096]

The shoulder and the hand both sit at Z ~= 0.51, which is the arm axis - this character is in T-pose. But
the FOREARM runs at Z 0.17..0.34, roughly 0.35 m below the arm, and the elbow marker was logged at
`elbow pos=(0.7318, 0.0000, 0.1864) heightFrac=0.60`. The elbow is the one marker whose position is
plainly wrong, and `derive_marker_positions` seeds it by scanning a VERTICAL band
(`abs(p[H] - (h_lo + 0.60*h)) < 0.05h`), which on a T-posed character crosses the torso and skirt rather
than the horizontal arm.

This script measures, from the mesh alone:
  * the actual arm axis (shoulder -> hand) and where mesh vertices lie along it
  * the torso/skirt width at elbow height, to show what the vertical band actually captured
  * the corrected elbow: the midpoint between shoulder and hand ON the arm axis
and reports the displacement between the bad and corrected elbow, so the size of the error is known
before a rebuild is attempted.

Usage: blender --background --factory-startup --python arp-elbow-check.py -- <blend> <mesh> [out.json]
"""
import json
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
SRC, MESH_NAME = args[0], args[1]
OUT = args[2] if len(args) > 2 else None

bpy.ops.wm.open_mainfile(filepath=SRC)
body = bpy.data.objects[MESH_NAME]
pts = [body.matrix_world @ v.co for v in body.data.vertices]

lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
h = hi.z - lo.z
print("EC mesh z %.4f .. %.4f  (height %.4f)  x %.4f .. %.4f"
      % (lo.z, hi.z, h, lo.x, hi.x))

# --- the arm axis, taken from the two markers that ARP got right (logged seed values)
SHOULDER = Vector((0.6317, 0.0583, 0.5180))
HAND = Vector((0.8320, 0.0288, 0.5096))
BAD_ELBOW = Vector((0.7318, 0.0000, 0.1864))

print("EC shoulder=%s hand=%s" % (tuple(round(v, 4) for v in SHOULDER),
                                  tuple(round(v, 4) for v in HAND)))
axis = (HAND - SHOULDER)
print("EC arm axis length=%.4f  direction=%s  |dz|=%.4f"
      % (axis.length, tuple(round(v, 3) for v in axis.normalized()), abs(axis.z)))

# --- does the mesh actually occupy the arm axis? Sample vertices near the axis line.
def dist_to_segment(p, a, b):
    ab = b - a
    t = max(0.0, min(1.0, (p - a).dot(ab) / ab.length_squared))
    return (p - (a + ab * t)).length, t


near = []
for p in pts:
    d, t = dist_to_segment(p, SHOULDER, HAND)
    if d < 0.09:
        near.append((t, p, d))
print("EC vertices within 0.09 of the arm axis: %d" % len(near))
if near:
    print("EC   along-axis t range %.2f .. %.2f  (t=0 shoulder, t=1 hand)"
          % (min(t for t, _, _ in near), max(t for t, _, _ in near)))
    mid = [p for t, p, _ in near if 0.3 < t < 0.7]
    if mid:
        c = sum(mid, Vector()) / len(mid)
        print("EC   mid-axis vertex centroid = %s  (n=%d)"
              % (tuple(round(v, 4) for v in c), len(mid)))

# --- what did the vertical band at elbow height actually contain?
elbow_h = lo.z + h * 0.60
band = [p for p in pts if abs(p.z - elbow_h) < h * 0.05]
print("EC vertical band at heightFrac 0.60 (z=%.4f): %d verts" % (elbow_h, len(band)))
if band:
    print("EC   band x %.3f .. %.3f   z %.3f .. %.3f"
          % (min(p.x for p in band), max(p.x for p in band),
             min(p.z for p in band), max(p.z for p in band)))
    near_hand_x = [p for p in band if abs(p.x - HAND.x) < h * 0.18]
    print("EC   band verts within 0.18*h of hand.x=%.3f: %d" % (HAND.x, len(near_hand_x)))
    if near_hand_x:
        c = sum(near_hand_x, Vector()) / len(near_hand_x)
        print("EC   their centroid = %s   <- this is what became the elbow marker"
              % (tuple(round(v, 4) for v in c),))

# --- the correction: elbow on the arm axis, midway between shoulder and hand
GOOD_ELBOW = SHOULDER + axis * 0.5
print("EC bad elbow  = %s" % (tuple(round(v, 4) for v in BAD_ELBOW),))
print("EC good elbow = %s" % (tuple(round(v, 4) for v in GOOD_ELBOW),))
print("EC ERROR: the elbow marker is %.4f m (%.1f%% of body height) from the arm axis"
      % ((BAD_ELBOW - GOOD_ELBOW).length, 100.0 * (BAD_ELBOW - GOOD_ELBOW).length / h))
print("EC   purely vertical offset dz = %.4f" % abs(BAD_ELBOW.z - GOOD_ELBOW.z))

# --- how far is the bad elbow from any arm geometry at all?
d_bad, _ = dist_to_segment(BAD_ELBOW, SHOULDER, HAND)
print("EC bad elbow distance from the arm axis = %.4f m" % d_bad)
n_bad = sum(1 for p in pts if (p - BAD_ELBOW).length < 0.09)
n_good = sum(1 for p in pts if (p - GOOD_ELBOW).length < 0.09)
print("EC verts within 0.09: bad elbow=%d   good elbow=%d" % (n_bad, n_good))

if OUT:
    payload = {
        "mesh": MESH_NAME, "height": round(h, 4),
        "shoulder": [round(v, 4) for v in SHOULDER],
        "hand": [round(v, 4) for v in HAND],
        "bad_elbow": [round(v, 4) for v in BAD_ELBOW],
        "good_elbow": [round(v, 4) for v in GOOD_ELBOW],
        "elbow_error_m": round((BAD_ELBOW - GOOD_ELBOW).length, 4),
        "elbow_error_pct_height": round(100.0 * (BAD_ELBOW - GOOD_ELBOW).length / h, 2),
        "verts_near_bad_elbow": n_bad, "verts_near_good_elbow": n_good,
        "verts_on_arm_axis": len(near),
    }
    with open(OUT, "w", encoding="utf-8") as fh:
        json.dump(payload, fh, indent=2)
    print("EC report: %s" % OUT)
print("DONE_EC")
