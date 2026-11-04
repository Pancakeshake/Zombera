#!/usr/bin/env python3
"""Render candidate joins with the same rule as check_regions."""
import json, os
import check_regions as cr

OUT = r"A:\Zombera\.claude\worktrees\laughing-villani-0fb154\artifacts\offline-world\road-network\flush\FLUSH-cf97"
os.makedirs(OUT, exist_ok=True)
cr.OUT = OUT
JOBS = [(1, 200016, "end"), (1, 200015, "end"), (1, 200002, "end"),
        (1, 200014, "end"), (3, 200006, "end")]
res = []
for seed, rid, end in JOBS:
    cr.CAP = json.load(open(r"A:\ZomberaTemp\flush\captures\FLUSH-cf97\seed-%d.json" % seed))
    cr.ROADS = cr.CAP["roads"]
    cr.CITY = []
    for rr in cr.ROADS:
        if rr["cls"] == "Highway": continue
        p = rr["p"]
        for i in range(len(p) - 1):
            cr.CITY.append((p[i][0], p[i][1], p[i + 1][0], p[i + 1][1]))
    res.append(cr.render(rid, end, "cf97-s%d-%d-%s" % (seed, rid, end)))
print(json.dumps(res, indent=1))
open(os.path.join(OUT, "check-regions.json"), "w").write(json.dumps(res, indent=1))
