import json
from math import sqrt
a = json.load(open(r"A:\Zombera\clothes-fit\hat-ours3.json"))
b = json.load(open(r"A:\Zombera\clothes-fit\hat-mine2.json"))
n = min(len(a), len(b))
d = sorted(sqrt(sum((a[i][k]-b[i][k])**2 for k in range(3))) for i in range(n))
print("baked hat vs YOUR FILE: median %.5f p95 %.5f max %.5f" % (d[n//2], d[int(0.95*(n-1))], d[-1]))
print("within 1mm %.1f%%  within 2mm %.1f%%" % (100.0*sum(1 for x in d if x<=0.001)/n, 100.0*sum(1 for x in d if x<=0.002)/n))
print("PROBE_DONE")
