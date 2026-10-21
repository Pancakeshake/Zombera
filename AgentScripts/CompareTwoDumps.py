import json
from math import sqrt
mine = json.load(open(r"A:\Zombera\clothes-fit\mine.json"))
ref = json.load(open(r"A:\Zombera\clothes-fit\ref.json"))
n = min(len(mine), len(ref))
dx = [mine[i][0]-ref[i][0] for i in range(n)]
dy = [mine[i][1]-ref[i][1] for i in range(n)]
dz = [mine[i][2]-ref[i][2] for i in range(n)]
mags = [sqrt(dx[i]**2+dy[i]**2+dz[i]**2) for i in range(n)]
moved = [i for i in range(n) if mags[i] > 0.002]
print("verts %d, moved >2mm: %d" % (n, len(moved)))
s = sorted(mags)
print("median %.4f  p95 %.4f  max %.4f" % (s[len(s)//2], s[int(0.95*(len(s)-1))], s[-1]))
if moved:
    top = sorted(moved, key=lambda i: -mags[i])[:12]
    for i in top:
        print("  v%-4d d=(%+.3f, %+.3f, %+.3f) |%.4f| at (%+.3f, %+.3f, %+.3f)" %
              (i, dx[i], dy[i], dz[i], mags[i], ref[i][0], ref[i][1], ref[i][2]))
print("PROBE_DONE")
