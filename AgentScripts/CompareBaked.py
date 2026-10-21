import json
from math import sqrt
mine = json.load(open(r"A:\Zombera\clothes-fit\mine.json"))
ours = json.load(open(r"A:\Zombera\clothes-fit\baked3.json"))
n = min(len(mine), len(ours))
d = sorted(sqrt(sum((ours[i][k]-mine[i][k])**2 for k in range(3))) for i in range(n))
print("baked build vs YOUR EDIT: median %.5f  p95 %.5f  max %.5f" % (d[n//2], d[int(0.95*(n-1))], d[-1]))
print("within 1mm %.1f%%  within 5mm %.1f%%" % (100.0*sum(1 for x in d if x<=0.001)/n, 100.0*sum(1 for x in d if x<=0.005)/n))
print("PROBE_DONE")
