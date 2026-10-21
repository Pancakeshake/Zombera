import json
from math import sqrt
mine = json.load(open(r"A:\Zombera\clothes-fit\hat-mine2.json"))
ours = json.load(open(r"A:\Zombera\clothes-fit\hat-ours2.json"))
n = min(len(mine), len(ours))
d = [sqrt(sum((mine[i][k]-ours[i][k])**2 for k in range(3))) for i in range(n)]
s = sorted(d)
moved = [i for i in range(n) if d[i] > 0.001]
print("new edit vs my build: %d of %d moved >1mm, median %.4f p95 %.4f max %.4f"
      % (len(moved), n, s[n//2], s[int(0.95*(n-1))], s[-1]))
for i in sorted(moved, key=lambda j: -d[j])[:8]:
    print("  v%-4d |%.4f|" % (i, d[i]))
# is it a rigid transform? fit translation
if moved:
    tx = sum(mine[i][0]-ours[i][0] for i in range(n))/n
    ty = sum(mine[i][1]-ours[i][1] for i in range(n))/n
    tz = sum(mine[i][2]-ours[i][2] for i in range(n))/n
    print("mean translation (%.5f, %.5f, %.5f)" % (tx, ty, tz))
print("PROBE_DONE")
