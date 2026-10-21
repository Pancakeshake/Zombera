"""Compare two vertex dumps produced by DumpObjectWorld.py: how many vertices moved, and by how much.

This is the check that decides whether a pipeline change actually touched a garment. `DumpObjectWorld.py`
writes {index: [x, y, z]} in world metres, so a comparison is exact and does not depend on Blender.

Reports the count of vertices differing by more than `--tolerance` (default 1e-6 m), the worst displacement,
and the index and both positions of that worst vertex - because "0 of 481" and "1 of 481 by 200 mm" mean
entirely different things and the worst case says which one it is.

  blender --background --python AgentScripts/CompareDumps.py -- \
      --a before.json --b after.json --label "her shirt, cut vs build16"
"""

import argparse
import json
import sys

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--a", required=True)
p.add_argument("--b", required=True)
p.add_argument("--label", default="")
p.add_argument("--tolerance", type=float, default=1e-6)
p.add_argument("--top", type=int, default=5)
opts = p.parse_args(args)

with open(opts.a, "r", encoding="utf-8") as fh:
    A = json.load(fh)
with open(opts.b, "r", encoding="utf-8") as fh:
    B = json.load(fh)

if len(A) != len(B):
    print("DIFF %s: VERTEX COUNTS DIFFER %d vs %d - a topology change, so no per-index comparison is valid"
          % (opts.label, len(A), len(B)))
    sys.exit(0)

rows = []
for key in A:
    a, b = A[key], B[key]
    d = ((a[0] - b[0]) ** 2 + (a[1] - b[1]) ** 2 + (a[2] - b[2]) ** 2) ** 0.5
    if d > opts.tolerance:
        rows.append((d, key, a, b))
rows.sort(reverse=True)
print("DIFF %s: %d of %d differ over %.0e m, worst %.4f mm"
      % (opts.label, len(rows), len(A), opts.tolerance, (rows[0][0] * 1000.0) if rows else 0.0))
for d, key, a, b in rows[:opts.top]:
    print("DIFF   v%s  %.4f mm   (%+.4f, %+.4f, %+.4f) -> (%+.4f, %+.4f, %+.4f)"
          % (key, d * 1000.0, a[0], a[1], a[2], b[0], b[1], b[2]))
