import json
from math import sqrt
mine = json.load(open(r"A:\Zombera\clothes-fit\mine.json"))
ours = json.load(open(r"A:\Zombera\clothes-fit\raised.json"))
ref  = json.load(open(r"A:\Zombera\clothes-fit\ref.json"))
n = min(len(mine), len(ours))
def dist(a, b):
    return sqrt((a[0]-b[0])**2 + (a[1]-b[1])**2 + (a[2]-b[2])**2)
to_mine = sorted(dist(ours[i], mine[i]) for i in range(n))
to_ref  = sorted(dist(ours[i], ref[i]) for i in range(n))
print("pipeline-raised vs YOUR EDIT : median %.4f  p95 %.4f  max %.4f" % (to_mine[n//2], to_mine[int(0.95*(n-1))], to_mine[-1]))
print("pipeline-raised vs UNEDITED  : median %.4f  p95 %.4f  max %.4f" % (to_ref[n//2], to_ref[int(0.95*(n-1))], to_ref[-1]))
print("PROBE_DONE")
