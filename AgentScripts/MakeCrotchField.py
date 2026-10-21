import json
from math import sqrt
mine = json.load(open(r"A:\Zombera\clothes-fit\mine.json"))
ref  = json.load(open(r"A:\Zombera\clothes-fit\ref.json"))
n = min(len(mine), len(ref))
field = {}
mags = []
for i in range(n):
    d = [mine[i][k]-ref[i][k] for k in range(3)]
    m = sqrt(sum(v*v for v in d))
    if m > 0.001:
        field[str(i)] = [round(d[0], 6), round(d[1], 6), round(d[2], 6)]
        mags.append(m)
mags.sort()
print("baked %d vertices, median %.4f, max %.4f" % (len(field), mags[len(mags)//2], mags[-1]))
json.dump(field, open(r"A:\Zombera\clothes-fit\crotch-field.json","w"), indent=1)
print("WROTE crotch-field.json")
