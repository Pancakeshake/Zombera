import json
from math import sqrt
mine = json.load(open(r"A:\Zombera\clothes-fit\mine2.json"))
prev = json.load(open(r"A:\Zombera\clothes-fit\baked3.json"))
n = min(len(mine), len(prev))
d = [sqrt(sum((mine[i][k]-prev[i][k])**2 for k in range(3))) for i in range(n)]
moved = [i for i in range(n) if d[i] > 0.001]
s = sorted(d)
print("new edit: %d of %d verts moved >1mm, median %.4f p95 %.4f max %.4f"
      % (len(moved), n, s[n//2], s[int(0.95*(n-1))], s[-1]))
for i in sorted(moved, key=lambda j: -d[j])[:10]:
    dz = mine[i][2]-prev[i][2]
    print("  v%-4d |%.4f| dz %+.4f at (%+.3f, %+.3f, %+.3f)" % (i, d[i], dz, prev[i][0], prev[i][1], prev[i][2]))
print("PROBE_DONE")
