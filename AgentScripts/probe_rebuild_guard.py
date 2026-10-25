"""Check the sleeve-cap guard against the REBUILT armour shell - the asset it exists for.

Runs the same rule `cut_transfer.decide_source` uses (`find_closing_patches` + roundness + the
inboard test) on `Swat Armour_Rebuild` and says, per patch, whether the cut would take it or keep it.
Expected: the two shoulder domes are KEPT (high, inboard) and any cuff opening is still cut.
"""
import os
import sys

import bpy

REPO = r"A:\Zombera"
sys.path.insert(0, os.path.join(REPO, "scripts", "complete-asset"))

import cut_report  # noqa: E402

BLEND = r"A:\Zombera\clothes-fit\rebuild\armour-shell2.blend"
OUT = r"A:\Zombera\clothes-fit\keep-probe\rebuild-guard.txt"

# the two constants under test, copied from cut_transfer (import is impossible: it runs its own main)
SLEEVE_CAP_TOP = 0.60
SLEEVE_CAP_INBOARD = 0.55

lines = []


def say(msg=""):
    lines.append(msg)
    print(msg, flush=True)


bpy.ops.wm.open_mainfile(filepath=BLEND)
obj = bpy.data.objects.get("Swat Armour_Rebuild")
if obj is None:
    raise SystemExit("no Swat Armour_Rebuild in %s" % BLEND)

matrix = obj.matrix_world
points = [matrix @ v.co for v in obj.data.vertices]
polys = [list(p.vertices) for p in obj.data.polygons]
xs = [p.x for p in points]
zs = [p.z for p in points]
half = 0.5 * (max(xs) - min(xs))
centre_x = 0.5 * (max(xs) + min(xs))
low, high = min(zs), max(zs)

say("=" * 96)
say("REBUILD GUARD  -  %s  %d verts %d faces" % (obj.name, len(points), len(polys)))
say("bbox x %.3f..%.3f  z %.3f..%.3f   half-width %.3f  centre_x %.3f" % (min(xs), max(xs), low, high, half, centre_x))
say("")
patches = cut_report.find_closing_patches(points, polys)
cut_count = kept = 0
for patch in patches:
    verdict = patch["verdict"] == "cut" and patch["roundness"] >= cut_report.CUT_MIN_ROUNDNESS
    if not verdict:
        continue
    where = (patch["centre"].z - low) / max(high - low, 1e-9)
    outboard = abs(patch["centre"].x - centre_x) / max(half, 1e-9)
    inboard = where >= SLEEVE_CAP_TOP and outboard <= SLEEVE_CAP_INBOARD
    kept += 1 if inboard else 0
    cut_count += 0 if inboard else 1
    say("%-4s faces=%2d ring=%2d centre (%.3f, %.3f, %.3f) r %.3f round %.2f  where %.2f outboard %.2f -> %s"
        % (patch["id"], patch["face_count"], len(patch["ring"]), patch["centre"].x, patch["centre"].y,
           patch["centre"].z, sum((points[i] - patch["centre"]).length for i in patch["ring"]) / len(patch["ring"]),
           patch["roundness"], where, outboard, "KEEP (sleeve shoulder end)" if inboard else "CUT"))
say("")
say("would cut %d, keep %d" % (cut_count, kept))

os.makedirs(os.path.dirname(OUT), exist_ok=True)
with open(OUT, "w", encoding="utf-8") as handle:
    handle.write("\n".join(lines) + "\n")
print("WROTE", OUT, flush=True)
