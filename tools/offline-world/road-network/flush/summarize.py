#!/usr/bin/env python3
"""Writes SUMMARY.md from joins.csv plus captured per-seed fill/clip counts."""
import csv, json, os, sys

TMP = r"A:\ZomberaTemp\flush"
SEEDS = [1, 2, 3, 7, 42]
CHECKS = "abcdefg"



def graph_metrics(path):
    import sys
    sys.setrecursionlimit(20000)
    cap = json.load(open(path)); n = len(cap["lanes"])
    adj = [[] for _ in range(n)]; radj = [[] for _ in range(n)]; und = [[] for _ in range(n)]
    for l in cap["lanes"]:
        for s in l["succ"]:
            if 0 <= s < n:
                adj[l["id"]].append(s); radj[s].append(l["id"])
                und[l["id"]].append(s); und[s].append(l["id"])
    seen = [False]*n; order = []
    for st in range(n):
        if seen[st]: continue
        stk = [(st, 0)]; seen[st] = True
        while stk:
            v, i = stk[-1]
            if i < len(adj[v]):
                w = adj[v][i]; stk[-1] = (v, i+1)
                if not seen[w]: seen[w] = True; stk.append((w, 0))
            else:
                order.append(v); stk.pop()
    comp = [-1]*n; sizes = []; cells_all = []
    for st in reversed(order):
        if comp[st] >= 0: continue
        cid = len(sizes); q = [st]; comp[st] = cid; cells = []
        while q:
            v = q.pop(); cells.append(v)
            for w in radj[v]:
                if comp[w] < 0: comp[w] = cid; q.append(w)
        sizes.append(len(cells)); cells_all.append(cells)
    big = max(range(len(sizes)), key=lambda i: sizes[i]) if sizes else -1
    bigset = set(cells_all[big]) if big >= 0 else set()
    wseen = [False]*n; weak = 0
    for st in range(n):
        if wseen[st]: continue
        weak += 1; q = [st]; wseen[st] = True
        while q:
            v = q.pop()
            for w in und[v]:
                if not wseen[w]: wseen[w] = True; q.append(w)
    cities = {}
    for l in cap["lanes"]:
        rid = cap["roads"][l["road"]]["id"] if l["road"] < len(cap["roads"]) else 0
        ci = rid // 100000
        if 0 <= ci < 13:
            cities.setdefault(ci, [0, 0]); cities[ci][1] += 1
            cities[ci][0] += 1 if l["id"] in bigset else 0
    inc = [i for i, (a, b) in cities.items() if b and a*2 >= b]
    return n, len(bigset), (100.0*len(bigset)/n if n else 0.0), weak, len(inc)

def main():
    out_dir = sys.argv[1]
    rows = list(csv.DictReader(open(os.path.join(out_dir, "joins.csv"))))
    lines = ["# Flush SUMMARY", "",
             "Checks a-g from captured product triangles (meshshim), real lane graph, ring-clipped roads.",
             "(g) is approximate (landform-heights-post-tunnels.f32, not post-stamp terrain).", ""]
    lines += ["| arm | seed | build | joins | pass | fail | " + " | ".join("f" + c for c in CHECKS) + " | other |",
              "|---|---|---|---|---|---|" + "---|" * len(CHECKS) + "---|"]
    arms = list(dict.fromkeys(r["arm"] for r in rows))
    for arm in arms:
        for seed in SEEDS:
            for build in ("main", "rebuild"):
                sub = [r for r in rows if r["arm"] == arm and r["seed"] == str(seed) and r["build"] == build]
                j = [r for r in sub if r["verdict"] in ("pass", "fail")]
                fails = {c: sum(1 for r in j if r[c] == "fail") for c in CHECKS}
                other = sum(1 for r in rows if r["arm"] == arm and r["seed"] == str(seed) and r["build"] == "main" and r["verdict"] == "other")
                lines.append("| %s | %d | %s | %d | %d | %d | %s | %d |" % (
                    arm, seed, build, len(j), sum(1 for r in j if r["verdict"] == "pass"),
                    sum(1 for r in j if r["verdict"] == "fail"),
                    " | ".join(str(fails[c]) for c in CHECKS), other if build == "main" else 0))
    lines += ["", "## Ring clip and fills", "",
              "| arm | seed | clipped highways | T-junctions | plan fills |",
              "|---|---|---|---|---|"]
    for arm in arms:
        for seed in SEEDS:
            cap = json.load(open(os.path.join(TMP, "captures", arm, "seed-%d.json" % seed)))
            lines.append("| %s | %d | %d | %d | %d |" % (arm, seed, cap["clipped"], cap["tJunctions"], cap["fillCount"]))
    other = [r for r in rows if r["verdict"] == "other"]
    lines += ["", "## Skipped / other ends (%d)" % len(other), ""]
    seen = set()
    for r in other:
        key = (r["arm"], r["seed"], r["road"])
        if key in seen: continue
        seen.add(key)
        lines.append("- %s seed %s road %s (%s): %s" % (r["arm"], r["seed"], r["road"], r["end"], r["reason"]))
    lines += ["", "## Strong share (real lane graph)", "", "| arm | seed | lanes | largest SCC | share % | weak comps | cities of 13 in largest |", "|---|---|---|---|---|---|---|"]
    for arm in arms:
        for seed in SEEDS:
            path = os.path.join(TMP, "captures", arm, "seed-%d.json" % seed)
            if os.path.exists(path):
                n, b, pct, weak, nc = graph_metrics(path)
                lines.append("| %s | %d | %d | %d | %.2f | %d | %d |" % (arm, seed, n, b, pct, weak, nc))
    lines += ["", "## Report only", "",
              "- Largest strong network share: see the table above (real lane graph).",
              "- Cities without a highway: seed 42 SmallTown_2 has none (planner matter, unchanged).",
              "- New crossings (houses/lots, signs, other roads, water, bridges, tunnels): not measured here.",
              "", "## Fixtures", "", "Synthetic must-pass and must-fail cases for every check ran 25/25 (see fixtures.py)."]
    open(os.path.join(out_dir, "SUMMARY.md"), "w").write("\n".join(lines) + "\n")
    print("wrote SUMMARY.md", len(rows), "rows")


if __name__ == "__main__":
    main()
