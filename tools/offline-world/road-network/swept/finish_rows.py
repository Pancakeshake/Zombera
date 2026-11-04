"""Finish the RN-10 rows: add STACK->WELD records from run.log and terrain p50/pad.

The full analyze run reached the 20 minute cap after 35 of the 40 WELD ends.
Their compact metrics are already in run.log; only terrain p50 and pad share
are recomputed here. The five ends missing from the log are measured normally.
"""
import json
import re
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
import analyze as A

TMP = A.TMP
log = (TMP / "run.log").read_text(encoding="utf-16").splitlines()
rows = [r for r in json.loads((TMP / "rows.json").read_text()) if r["transition"] != "STACK->WELD"]
seed = None
logged = []
for line in log:
    m = re.match(r"seed (\d+) roads", line)
    if m:
        seed = int(m.group(1))
        continue
    m = re.match(r"\s+STACK->WELD (\d+) (start|end) rot ([\d.]+) sweep ([\d.]+) oldlen ([\d.]+) "
                 r"newlen ([\d.]+) dh ([\d.]+) ov ([\d.]+) bld (\d+) lots (\d+) cross (\d+)", line)
    if m:
        logged.append({"seed": seed, "transition": "STACK->WELD", "road": int(m.group(1)),
                       "end": m.group(2), "rotation": float(m.group(3)), "sweep": float(m.group(4)),
                       "old_len": float(m.group(5)), "new_len": float(m.group(6)),
                       "max_dh": float(m.group(7)), "overlap": float(m.group(8)),
                       "buildings_n": int(m.group(9)), "lots_n": int(m.group(10)),
                       "crossings_n": int(m.group(11))})
print("logged WELD", len(logged))


def terrain_stats(seed, m, terrain):
    st, _ = A.stations(m["new_interior"], m["new_terminal"], A.STEP)
    ost, _ = A.stations(m["old_interior"], m["old_terminal"], A.STEP)
    dh = []
    signed = 0.0
    for i, p in enumerate(st):
        d = terrain.h(p) - terrain.h(ost[min(i, len(ost) - 1)])
        dh.append(d)
        if abs(d) > abs(signed):
            signed = d
    outside = sum(1 for p in st if not terrain.on_pad(p))
    nh = [terrain.h(p) for p in st]
    oh = [terrain.h(p) for p in ost]

    def grade(hs, pts):
        g = []
        for i in range(1, len(hs)):
            ds = A.dist(pts[i - 1], pts[i])
            if ds > 1e-6:
                g.append(abs((hs[i] - hs[i - 1]) / ds * 100.0))
        return max(g) if g else 0.0

    return {"p50_dh": A.pct([abs(v) for v in dh], 0.5), "signed_dh": signed,
            "pad_out": outside / len(st), "new_grade": grade(nh, st), "old_grade": grade(oh, ost)}


for seed in A.SEEDS:
    if not any(x["seed"] == seed for x in logged):
        continue
    roads = {
        "stack": A.load_roads(A.WT / r"artifacts\offline-world\road-network\realnet\stack" / ("seed-%d" % seed) / "roads-final.json"),
        "weld": A.load_roads(TMP / "dumps" / ("stackweld-seed-%d.json" % seed)),
    }
    terrain = A.Terrain(seed)
    moves = {(m["road"], m["end"]): m for m in A.moved_ends(roads["stack"], roads["weld"])}
    cdir = A.ROOT / "artifacts" / "offline-world" / "city-layout" / ("seed-%d" % seed)
    buildings = json.loads((cdir / "buildings.json").read_text())["buildings"]
    lots = json.loads((cdir / "lots.json").read_text())["lots"]
    have = {(x["road"], x["end"]) for x in logged if x["seed"] == seed}
    for key, m in moves.items():
        if key in have:
            rec = next(x for x in logged if x["seed"] == seed and x["road"] == key[0] and x["end"] == key[1])
            rec.update(terrain_stats(seed, m, terrain))
            rec["width"] = m["width"]
            rec["crossings"] = [None] * rec.pop("crossings_n")
            rec["buildings"] = [None] * rec.pop("buildings_n")
            rec["lots"] = [None] * rec.pop("lots_n")
            rows.append(rec)
        else:
            r = A.measure_end(m, terrain, roads["weld"], roads["stack"], buildings, lots)
            r.update({"seed": seed, "transition": "STACK->WELD", "road": m["road"], "end": m["end"],
                      "width": m["width"]})
            rows.append(r)
            print("measured missing", seed, m["road"], m["end"])

(TMP / "rows.json").write_text(json.dumps(rows, indent=1))
from collections import Counter
print(Counter((x["seed"], x["transition"]) for x in rows))
