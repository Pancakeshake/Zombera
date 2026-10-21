import json, sys
base_path, extra_path, out_path = sys.argv[1], sys.argv[2], sys.argv[3]
base = json.load(open(base_path, encoding="utf-8"))
extra = json.load(open(extra_path, encoding="utf-8"))
merged = {k: list(v) for k, v in base.items()}
shared = 0
for k, v in extra.items():
    if k in merged:
        merged[k] = [merged[k][i] + v[i] for i in range(3)]
        shared += 1
    else:
        merged[k] = list(v)
json.dump(merged, open(out_path, "w", encoding="utf-8"), indent=1)
print("MERGED %s + %s -> %s: %d + %d -> %d entries (%d indices in both)"
      % (base_path.rsplit("\\",1)[-1], extra_path.rsplit("\\",1)[-1], out_path.rsplit("\\",1)[-1],
         len(base), len(extra), len(merged), shared))
