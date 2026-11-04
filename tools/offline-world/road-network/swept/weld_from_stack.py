"""Reconstruct the RN-06 STACK+WELD highway terminal move.

RN-06's WELD rule: a weld group is the set of highway terminals that coincide
before joining; all of them are set to the one nearest city point, and one city
vertex is inserted. RN-06 lists the 20 city vertices that received a group (its
text says 22; the table lists 20). They are used here to pick exactly those
groups, so the synthetic WELD dump matches the recorded WELD vertex list.

Input is the recorded STACK dump; output is the WELD road dump used for
measurement. No product file is written.
"""
import json
import math
from pathlib import Path

WT = Path(r"A:\Zombera\.claude\worktrees\laughing-villani-0fb154")
TMP = Path(r"A:\ZomberaTemp\rn10")
SEEDS = [1, 2, 3, 7, 42]

# RN-06 "Every city road vertex added", rounded to the 2 dp printed there.
WELD_VERTICES = {
    1: [(100111, 1283.18, 2215.90), (500102, 1195.37, 3582.75), (900103, 2895.15, 4756.63)],
    2: [(400102, 5536.73, 3932.02), (600107, 7743.75, 2348.87), (600110, 7294.35, 2348.87),
        (900109, 9797.82, 9017.19), (1200101, 3620.21, 7581.40)],
    3: [(133, 6272.39, 5638.90), (100119, 8125.50, 8317.16), (400103, 8935.61, 7252.63),
        (1200108, 3316.82, 9527.74)],
    7: [(100119, 5204.77, 8528.78), (500102, 6812.31, 9928.35), (700102, 2877.12, 7041.42),
        (1100101, 10134.96, 5530.61)],
    42: [(300103, 4686.26, 6484.84), (500107, 2501.27, 5146.10), (600103, 6280.19, 5245.42),
         (900102, 3605.34, 6449.25)],
}


def dist(a, b):
    return math.hypot(a[0] - b[0], a[1] - b[1])


def nearest_on_polyline(p, pts):
    best = (1e30, None)
    for i in range(len(pts) - 1):
        a, b = pts[i], pts[i + 1]
        ab = (b[0] - a[0], b[1] - a[1])
        l2 = ab[0] * ab[0] + ab[1] * ab[1]
        if l2 < 1e-12:
            q = a
        else:
            t = max(0.0, min(1.0, ((p[0] - a[0]) * ab[0] + (p[1] - a[1]) * ab[1]) / l2))
            q = (a[0] + ab[0] * t, a[1] + ab[1] * t)
        d = dist(p, q)
        if d < best[0]:
            best = (d, q)
    return best


def load(path):
    obj = json.loads(Path(path).read_text())
    roads = []
    for p in obj["polylines"]:
        roads.append({"id": int(p["id"]), "class": p["roadClass"],
                      "pts": [(float(q[0]), float(q[1])) for q in p["pointsXZ"]],
                      "raw": dict(p)})
    return roads


def main():
    for seed in SEEDS:
        nojoin = load(WT / r"artifacts\offline-world\road-network\realnet\nojoin" / ("seed-%d" % seed) / "roads-final.json")
        stack = load(WT / r"artifacts\offline-world\road-network\realnet\stack" / ("seed-%d" % seed) / "roads-final.json")
        city = [r for r in nojoin if r["class"] != "Highway"]
        terms = []
        for r in nojoin:
            if r["class"] != "Highway":
                continue
            for end in (0, 1):
                p = r["pts"][0 if end == 0 else -1]
                best = (1e30, None)
                for c in city:
                    d, q = nearest_on_polyline(p, c["pts"])
                    if d < best[0]:
                        best = (d, q)
                terms.append({"road": r["id"], "end": end, "p": p, "d": best[0], "q": best[1]})
        # weld groups: terminals coincident within 0.5 m before joining
        groups = []
        for t in terms:
            g = next((g for g in groups if any(dist(t["p"], u["p"]) <= 0.5 for u in g)), None)
            if g is None:
                groups.append([t])
            else:
                g.append(t)
        verts = WELD_VERTICES[seed]
        matched = []
        for g in groups:
            if len(g) < 2:
                continue
            lead = min(g, key=lambda t: t["d"])
            q = lead["q"]
            v = next((x for x in verts if dist((x[1], x[2]), q) <= 0.2), None)
            if v is None:
                continue
            matched.append({"city": v[0], "q": q, "ends": [(t["road"], t["end"]) for t in g]})
        # apply to STACK
        byid = {r["id"]: r for r in stack}
        for g in matched:
            for rid, end in g["ends"]:
                pts = byid[rid]["pts"]
                if end == 0:
                    pts[0] = g["q"]
                else:
                    pts[-1] = g["q"]
        res = {"polylines": []}
        for r in stack:
            p = dict(r["raw"])
            p["pointsXZ"] = [[float(q[0]), float(q[1])] for q in r["pts"]]
            res["polylines"].append(p)
        dst = TMP / "dumps" / ("stackweld-seed-%d.json" % seed)
        dst.write_text(json.dumps(res))
        print(seed, "groups", len(matched), "ends", sum(len(g["ends"]) for g in matched),
              "vertices", [g["city"] for g in matched])
        for g in matched:
            print("   ", g["city"], g["ends"], "q=%.3f,%.3f" % g["q"])


if __name__ == "__main__":
    main()
