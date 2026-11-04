#!/usr/bin/env python3
"""RN-14 task 4: highway ends within 0.5 m of a non-highway road, Live vs Lab.

Read-only on inputs. Prints per-end status where the two differ, plus the
components of highway ends that coincide (<=0.5 m) per side.
"""
import json
import math
import sys

LIVE = r"A:\Zombera\artifacts\grandplan-live\city-polylines-2026-11.json"
LAB = r"A:\Zombera\.claude\worktrees\laughing-villani-0fb154\artifacts\offline-world\road-network\realnet\head\seed-1\roads-final.json"
TOL = 0.5


def load(path):
    return json.load(open(path, encoding="utf-8"))["polylines"]


def seg_dist(p, a, b):
    dx, dy = b[0] - a[0], b[1] - a[1]
    l2 = dx * dx + dy * dy
    t = 0.0 if l2 <= 1e-12 else max(0.0, min(1.0, ((p[0] - a[0]) * dx + (p[1] - a[1]) * dy) / l2))
    return math.hypot(p[0] - (a[0] + t * dx), p[1] - (a[1] + t * dy))


def nearest(p, roads):
    best, rid = 1e18, None
    for r in roads:
        pts = r["pointsXZ"]
        for k in range(len(pts) - 1):
            d = seg_dist(p, pts[k], pts[k + 1])
            if d < best:
                best, rid = d, r["id"]
    return best, rid


def ends(roads):
    out = []
    for r in roads:
        if r["roadClass"] != "Highway":
            continue
        out.append((r["id"], "S", tuple(r["pointsXZ"][0])))
        out.append((r["id"], "E", tuple(r["pointsXZ"][-1])))
    return out


def end_groups(roads):
    es = ends(roads)
    parent = list(range(len(es)))

    def find(x):
        while parent[x] != x:
            parent[x] = parent[parent[x]]
            x = parent[x]
        return x

    for i in range(len(es)):
        for j in range(i):
            if (es[i][2][0] - es[j][2][0]) ** 2 + (es[i][2][1] - es[j][2][1]) ** 2 <= TOL * TOL:
                a, b = find(i), find(j)
                if a != b:
                    parent[b] = a
    groups = {}
    for i in range(len(es)):
        groups.setdefault(find(i), []).append(es[i])
    return [sorted(v, key=lambda e: (e[0], e[1])) for v in groups.values() if len(v) > 1]


def report():
    live, lab = load(LIVE), load(LAB)
    live_city = [r for r in live if r["roadClass"] != "Highway"]
    lab_city = [r for r in lab if r["roadClass"] != "Highway"]
    lab_ids = {(r["id"], e) for r in live if r["roadClass"] == "Highway" for e in ("S", "E")}
    lab_only = {(r["id"], e) for r in lab if r["roadClass"] == "Highway" for e in ("S", "E")} - lab_ids
    if lab_only:
        print("end-set mismatch:", sorted(lab_only))
    rows = {}
    for side, roads, city in (("Live", live, live_city), ("Lab", lab, lab_city)):
        for rid, end, p in ends(roads):
            d, near = nearest(p, city)
            rows.setdefault((rid, end), {})[side] = (d, near, d <= TOL)
    print("== ends where Live and Lab differ (0.5 m to non-highway) ==")
    ndiff = 0
    for (rid, end) in sorted(rows):
        a, b = rows[(rid, end)]["Live"], rows[(rid, end)]["Lab"]
        if a[2] == b[2] and a[1] == b[1] and abs(a[0] - b[0]) < 1e-9:
            continue
        if a[2] == b[2] and a[1] == b[1]:
            continue
        ndiff += 1
        print("road %d %s: Live d=%.3f near=%s joined=%s | Lab d=%.3f near=%s joined=%s"
              % (rid, end, a[0], a[1], a[2], b[0], b[1], b[2]))
    if ndiff == 0:
        print("(none)")
    print("== end-join components (highway ends <=0.5 m of each other) ==")
    lg, bg = end_groups(live), end_groups(lab)
    def sig(gs):
        return sorted(tuple(sorted({e[0] for e in g})) for g in gs)
    print("Live:", sig(lg))
    print("Lab: ", sig(bg))
    live_sets = {tuple(sorted({e[0] for e in g})) for g in lg}
    lab_sets = {tuple(sorted({e[0] for e in g})) for g in bg}
    print("same road-id sets per component:", live_sets == lab_sets)
    if live_sets != lab_sets:
        print("only Live:", sorted(live_sets - lab_sets))
        print("only Lab: ", sorted(lab_sets - live_sets))
    print("== joined ends ==")
    for side in ("Live", "Lab"):
        js = sorted((rid, end) for (rid, end), v in rows.items() if v[side][2])
        print(side, len(js), js)


if __name__ == "__main__":
    report()
