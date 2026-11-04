"""Recount new road crossings as roads the old line did not cross at all.

The first pass matched crossing points within 12 m; a 20 m lateral sweep moves
each grid-street crossing further than that, so a long city-grid segment scored
146 'new' crossings that the old line also made. A road is now 'new' only when
the old last segment did not cross it anywhere.
"""
import json
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
import analyze as A

TMP = A.TMP
WT = A.WT
rows = json.loads((TMP / "rows.json").read_text())
CELL = 100.0


def build_grid(roads):
    grid = {}
    for r in roads:
        for i in range(len(r["pts"]) - 1):
            a, b = r["pts"][i], r["pts"][i + 1]
            x0, x1 = sorted((a[0], b[0]))
            z0, z1 = sorted((a[1], b[1]))
            for cx in range(int(x0 // CELL), int(x1 // CELL) + 1):
                for cz in range(int(z0 // CELL), int(z1 // CELL) + 1):
                    grid.setdefault((cx, cz), []).append((r, i))
    return grid


def crossings_of(grid, a, b):
    seen = {}
    x0, x1 = sorted((a[0], b[0]))
    z0, z1 = sorted((a[1], b[1]))
    for cx in range(int(x0 // CELL), int(x1 // CELL) + 1):
        for cz in range(int(z0 // CELL), int(z1 // CELL) + 1):
            for r, i in grid.get((cx, cz), []):
                c, d = r["pts"][i], r["pts"][i + 1]
                hit = A.seg_intersect(a, b, c, d)
                if hit is None:
                    continue
                ang = math.degrees(math.acos(min(1.0, abs(A.dot(A.norm(A.sub(b, a)), A.norm(A.sub(d, c)))))))
                cur = seen.get(r["id"])
                if cur is None or ang > cur[0]:
                    seen[r["id"]] = (ang, hit, r["class"])
    return seen


arms = {}
for seed in A.SEEDS:
    arms[seed] = {
        "stack": A.load_roads(WT / r"artifacts\offline-world\road-network\realnet\stack" / ("seed-%d" % seed) / "roads-final.json"),
        "weld": A.load_roads(TMP / "dumps" / ("stackweld-seed-%d.json" % seed)),
        "head": A.load_roads(WT / r"artifacts\offline-world\road-network\realnet\head" / ("seed-%d" % seed) / "roads-final.json"),
        "nojoin": A.load_roads(WT / r"artifacts\offline-world\road-network\realnet\nojoin" / ("seed-%d" % seed) / "roads-final.json"),
    }
grids = {seed: build_grid(arms[seed]["weld"]) for seed in A.SEEDS}

for r in rows:
    seed = r["seed"]
    trans = r["transition"]
    if trans == "STACK->WELD":
        oldr, newr = arms[seed]["stack"], arms[seed]["weld"]
    elif trans == "HEAD->STACK":
        oldr, newr = arms[seed]["head"], arms[seed]["stack"]
    else:
        oldr, newr = arms[seed]["nojoin"], arms[seed]["head"]
    ms = [m for m in A.moved_ends(oldr, newr) if m["road"] == r["road"] and m["end"] == r["end"]]
    if not ms:
        continue
    m = ms[0]
    st, _ = A.stations(m["new_interior"], m["new_terminal"], A.STEP)
    ost, _ = A.stations(m["old_interior"], m["old_terminal"], A.STEP)
    old_cross = {}
    for i in range(len(ost) - 1):
        old_cross.update(crossings_of(grids[seed], ost[i], ost[i + 1]))
    new = {}
    for i in range(len(st) - 1):
        for rid, v in crossings_of(grids[seed], st[i], st[i + 1]).items():
            if rid == m["road"] or rid in old_cross:
                continue
            if A.dist(v[1], m["new_terminal"]) <= (m["width"] + 20) / 2.0 + 5.0:
                continue
            if rid not in new or v[0] > new[rid][0]:
                new[rid] = v
    r["crossings"] = [{"road": rid, "class": v[2], "at": list(v[1]), "angle": v[0]}
                      for rid, v in new.items()]

(TMP / "rows.json").write_text(json.dumps(rows, indent=1))
print("recounted", len(rows), "rows")
for r in rows:
    if r["transition"] == "STACK->WELD":
        print(r["seed"], r["road"], r["end"], len(r["crossings"]),
              [(x["road"], x["class"], round(x["angle"], 1)) for x in r["crossings"]][:5])
