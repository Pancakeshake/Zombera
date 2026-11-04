#!/usr/bin/env python3
"""Highway-highway band overlap baseline.

Rule: two highway bands are STACKED over a stretch when their centrelines are within the
combined half width (w1+w2)/2 AND their local tangents are parallel (|dot| >= 0.7).
Overlap length is the longest contiguous such stretch, sampled at 0.5 m, measured on
both polylines and taking the longer. Separation p50/min are centreline distances over
that stretch. A pair merely touching at an edge has p50 near the combined half width;
a stacked pair has p50 well below it.
"""
import json, math, os, statistics, sys

RN = r"A:\Zombera\.claude\worktrees\laughing-villani-0fb154\artifacts\offline-world\road-network\realnet"
TMP = r"A:\ZomberaTemp\flush"
CHAIN = r"A:\Zombera\artifacts\offline-world\chain"
SEEDS = [1, 2, 3, 7, 42]
ARMS = {
    "nojoin": lambda s: os.path.join(RN, "nojoin", "seed-%d" % s, "roads-final.json"),
    "head": lambda s: os.path.join(RN, "head", "seed-%d" % s, "roads-final.json"),
    "stack": lambda s: os.path.join(RN, "stack", "seed-%d" % s, "roads-final.json"),
    "candidate": lambda s: os.path.join(TMP, "roads-FLUSH-cf97", "seed-%d.json" % s),
    "chain": lambda s: os.path.join(CHAIN, "seed-%d" % s, "roads-final.json"),
}


def load(path):
    doc = json.load(open(path))
    out = []
    for p in doc["polylines"]:
        if p["roadClass"] != "Highway": continue
        out.append({"id": p["id"], "w": p["widthMeters"],
                    "p": [(q[0], q[1]) for q in p["pointsXZ"]]})
    return out


def closest(x, z, pts):
    best = 1e18; tang = (1.0, 0.0)
    for j in range(len(pts) - 1):
        ax, az = pts[j]; bx, bz = pts[j + 1]
        dx, dz = bx - ax, bz - az
        L2 = dx * dx + dz * dz
        t = 0.0 if L2 < 1e-12 else max(0.0, min(1.0, ((x - ax) * dx + (z - az) * dz) / L2))
        qx, qz = ax + dx * t, az + dz * t
        d = (x - qx) ** 2 + (z - qz) ** 2
        if d < best:
            best = d
            L = math.sqrt(L2) if L2 > 1e-12 else 1.0
            tang = (dx / L, dz / L)
    return math.sqrt(best), tang


def overlap(a, b):
    hw = (a["w"] + b["w"]) * 0.5
    best = None
    for first, second in ((a, b), (b, a)):
        pts = first["p"]
        run = 0.0; seps = []; runseps = []; at = None
        for i in range(len(pts) - 1):
            ax, az = pts[i]; bx, bz = pts[i + 1]
            L = math.hypot(bx - ax, bz - az)
            n = max(1, int(L / 1.0))
            tx, tz = (bx - ax) / L, (bz - az) / L
            for s in range(n):
                t = s / n; x = ax + (bx - ax) * t; z = az + (bz - az) * t
                d, (ux, uz) = closest(x, z, second["p"])
                par = abs(tx * ux + tz * uz) >= 0.7
                if d <= hw and par:
                    run += L / n; seps.append(d); runseps = list(seps)
                    if best is None or run > best[0]:
                        best = (run, seps[:], (round(x, 1), round(z, 1)))
                else:
                    run = 0.0; seps = []
    if best is None or not best[1]:
        return 0.0, None, None
    ss = sorted(best[1])
    return best[0], round(statistics.median(ss), 2), round(ss[0], 2)


def main():
    result = {}
    for arm, path in ARMS.items():
        result[arm] = {}
        for seed in SEEDS:
            roads = load(path(seed))
            pairs = []
            for i in range(len(roads)):
                for j in range(i + 1, len(roads)):
                    ai, bj = roads[i], roads[j]
                    hw = (ai["w"] + bj["w"]) * 0.5
                    axs = [q[0] for q in ai["p"]]; azs = [q[1] for q in ai["p"]]
                    bxs = [q[0] for q in bj["p"]]; bzs = [q[1] for q in bj["p"]]
                    if max(axs) + hw < min(bxs) or max(bxs) + hw < min(axs): continue
                    if max(azs) + hw < min(bzs) or max(bzs) + hw < min(azs): continue
                    L, p50, mn = overlap(ai, bj)
                    if L > 10.0:
                        pairs.append({"a": roads[i]["id"], "b": roads[j]["id"],
                                      "overlap": round(L, 1), "sep_p50": p50, "sep_min": mn,
                                      "hw": round((roads[i]["w"] + roads[j]["w"]) * 0.5, 1)})
            result[arm][seed] = sorted(pairs, key=lambda x: -x["overlap"])
    out = r"A:\Zombera\.claude\worktrees\laughing-villani-0fb154\artifacts\offline-world\road-network\flush\RN-13-overlap.json"
    open(out, "w").write(json.dumps(result, indent=1))
    for arm in ("chain", "nojoin", "head", "stack", "candidate"):
        for seed in SEEDS:
            ps = result[arm][seed]
            print(arm, seed, "pairs>10m", len(ps))
            for p in ps:
                print("   ", p)


if __name__ == "__main__":
    main()
