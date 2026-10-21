import json
from math import sqrt
mine = json.load(open(r"A:\Zombera\clothes-fit\mine2.json"))
prev = json.load(open(r"A:\Zombera\clothes-fit\baked3.json"))
base = json.load(open(r"A:\Zombera\clothes-fit\crotch-field.json"))
n = min(len(mine), len(prev))
merged = {k: list(v) for k, v in base.items()}
added = 0
for i in range(n):
    d = [mine[i][k]-prev[i][k] for k in range(3)]
    if sqrt(sum(v*v for v in d)) <= 0.001:
        continue
    k = str(i)
    if k in merged:
        merged[k] = [merged[k][j] + d[j] for j in range(3)]
    else:
        merged[k] = list(d)
        added += 1
json.dump(merged, open(r"A:\Zombera\clothes-fit\crotch-field-all.json","w"), indent=1)
mags = sorted(sqrt(sum(v*v for v in val)) for val in merged.values())
print("cumulative field: %d vertices (%d new), median %.4f, max %.4f" % (len(merged), added, mags[len(mags)//2], mags[-1]))
print("PROBE_DONE")
