"""Scale / merge displacement fields so a male-measured hand edit can seed the other body."""
import json, sys

def load(p):
    return json.load(open(p, encoding="utf-8"))

def scale(field, k):
    return {key: [v[0] * k, v[1] * k, v[2] * k] for key, v in field.items()}

def merge(a, b):
    out = {key: list(v) for key, v in a.items()}
    shared = 0
    for key, v in b.items():
        if key in out:
            out[key] = [out[key][i] + v[i] for i in range(3)]
            shared += 1
        else:
            out[key] = list(v)
    return out, shared

mode = sys.argv[1]
if mode == "boot":
    field = load(sys.argv[2])
    k = float(sys.argv[3])
    out = sys.argv[4]
    result = scale(field, k)
    json.dump(result, open(out, "w", encoding="utf-8"), indent=1)
    print("SCALE %s x%.4f -> %s (%d vertices, max %.4f m)"
          % (sys.argv[2].rsplit("\\", 1)[-1], k, out.rsplit("\\", 1)[-1], len(result),
             max((sum(c * c for c in v) ** 0.5 for v in result.values()), default=0.0)))
elif mode == "pants":
    base = load(sys.argv[2])
    extra = load(sys.argv[3])
    k = float(sys.argv[4])
    out = sys.argv[5]
    result, shared = merge(base, scale(extra, k))
    json.dump(result, open(out, "w", encoding="utf-8"), indent=1)
    print("MERGE %s + %s x%.4f -> %s (%d + %d -> %d entries, %d shared)"
          % (sys.argv[2].rsplit("\\", 1)[-1], sys.argv[3].rsplit("\\", 1)[-1], k,
             out.rsplit("\\", 1)[-1], len(base), len(extra), len(result), shared))
