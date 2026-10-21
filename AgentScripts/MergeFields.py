import json
base = json.load(open(r"A:\Zombera\clothes-fit\collar-field.json"))
extra = json.load(open(r"A:\Zombera\clothes-fit\collar-field-2.json"))
merged = {k: list(v) for k, v in base.items()}
for k, v in extra.items():
    if k in merged:
        merged[k] = [merged[k][i] + v[i] for i in range(3)]
    else:
        merged[k] = list(v)
json.dump(merged, open(r"A:\Zombera\clothes-fit\collar-field-all.json","w",encoding="utf-8"), indent=1)
print("merged %d + %d -> %d vertices" % (len(base), len(extra), len(merged)))
