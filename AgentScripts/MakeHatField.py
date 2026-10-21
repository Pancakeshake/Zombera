import json
from math import sqrt
mine = json.load(open(r"A:\Zombera\clothes-fit\hat-mine2.json"))
ours = json.load(open(r"A:\Zombera\clothes-fit\hat-ours2.json"))
n = min(len(mine), len(ours))
field = {}
mags = []
for i in range(n):
    d = [mine[i][k]-ours[i][k] for k in range(3)]
    m = sqrt(sum(v*v for v in d))
    if m > 0.0002:
        field[str(i)] = [round(d[0], 6), round(d[1], 6), round(d[2], 6)]
        mags.append(m)
mags.sort()
print("hat residual field: %d vertices, median %.5f, max %.5f" % (len(field), mags[len(mags)//2], mags[-1]))
json.dump(field, open(r"A:\Zombera\clothes-fit\hat-field.json","w"), indent=1)
print("WROTE hat-field.json")
