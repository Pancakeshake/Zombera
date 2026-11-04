"""RN-19: city-join fill comparison (rf38 vs rf39) and fill spread (head vs rf39/rf38)."""
import csv
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import rn19_fills as F

ART = r"A:\Zombera\.claude\worktrees\laughing-villani-0fb154\artifacts\offline-world\road-network\flush\FLUSH-rf39"
SEEDS = [1, 2, 3, 7, 42]


def build(arm, seed, b):
    cap = F.load(arm, seed)
    cs, _, _, _, _ = F.components(*F.junction_mesh(cap, b))
    return cap, cs


def pair_all(ca, cb, tol=5.0):
    m, ua, ub = F.match(ca, cb, tol_area=tol)
    # pair leftovers by nearest remaining
    la = [i for i in range(len(ca)) if i not in ua]
    lb = [j for j in range(len(cb)) if j not in ub]
    extra = []
    for i in la:
        if not lb:
            break
        j = min(lb, key=lambda j: math.hypot(ca[i]["cx"] - cb[j]["cx"],
                                             ca[i]["cz"] - cb[j]["cz"]))
        lb.remove(j)
        extra.append((i, j, math.hypot(ca[i]["cx"] - cb[j]["cx"],
                                       ca[i]["cz"] - cb[j]["cz"])))
    return m + extra, ua, ub, len(la), len([j for j in range(len(cb)) if j not in ub])


def outline_delta(a, b):
    if a["nverts"] != b["nverts"]:
        return 999.0
    return F.max_nn(a["pts"], b["pts"])


def task4():
    rows = []
    for b in ["main", "rebuild"]:
        for seed in SEEDS:
            _, ca = build("FLUSH-rf38", seed, b)
            _, cb = build("FLUSH-rf39", seed, b)
            pairs, ua, ub, nla, nlb = pair_all(ca, cb)
            for i, j, cd in pairs:
                d = outline_delta(ca[i], cb[j])
                rows.append(dict(build=b, seed=seed, x=round(cb[j]["cx"], 3),
                                 z=round(cb[j]["cz"], 3),
                                 area=round(cb[j]["area"], 3),
                                 centroid_mm=round(cd * 1000.0, 3),
                                 max_dev_mm=round(d * 1000.0, 3),
                                 differ=1 if d > 0.001 else 0))
    with open(os.path.join(ART, "city-join-fills.csv"), "w", newline="") as f:
        w = csv.DictWriter(f, fieldnames=["build", "seed", "x", "z", "area",
                                          "centroid_mm", "max_dev_mm", "differ"])
        w.writeheader()
        w.writerows(rows)
    diffs = [r for r in rows if r["differ"]]
    with open(os.path.join(ART, "city-join-fills-differ.csv"), "w", newline="") as f:
        w = csv.DictWriter(f, fieldnames=["build", "seed", "x", "z", "area",
                                          "centroid_mm", "max_dev_mm"])
        w.writeheader()
        w.writerows([{k: r[k] for k in w.fieldnames} for r in diffs])
    return rows, diffs


def task5():
    rows = []
    for seed in SEEDS:
        cha, ca = build("HEAD", seed, "main")
        crc, cb = build("FLUSH-rf39", seed, "main")
        cr8, c38 = build("FLUSH-rf38", seed, "main")
        pairs, ua, ub, nla, nlb = pair_all(ca, cb)
        p38, _, _, _, _ = pair_all(c38, cb)
        map38 = {j: i for i, j, _ in p38}
        differ = []
        for i, j, cd in pairs:
            d = outline_delta(ca[i], cb[j])
            if d > 0.001:
                differ.append((j, "moved", d))
        # rf39-only components are unmatched (ub); find them
        usedb = set(j for _, j, _ in pairs)
        for j in range(len(cb)):
            if j not in usedb:
                differ.append((j, "added", None))
        for j, kind, d in differ:
            comp = cb[j]
            m = F.fill_area_raster(comp, crc["roads"], cell=0.05)
            k = map38.get(j)
            if k is None:
                r38d = None
                m38 = None
            else:
                r38d = outline_delta(c38[k], cb[j])
                m38 = F.fill_area_raster(c38[k], cr8["roads"], cell=0.05)
            rows.append(dict(seed=seed, kind=kind,
                             x=round(comp["cx"], 3), z=round(comp["cz"], 3),
                             roads=" ".join(str(r) for r in m["roads"]),
                             total_m2=round(m["total"], 2),
                             beyond_m2=round(m["beyond"], 2),
                             pct=round(100.0 * m["beyond"] / m["total"], 1) if m["total"] else 0.0,
                             rf38_total_m2=("" if m38 is None else round(m38["total"], 2)),
                             rf38_beyond_m2=("" if m38 is None else round(m38["beyond"], 2)),
                             rf38_pct=("" if m38 is None or not m38["total"] else round(100.0 * m38["beyond"] / m38["total"], 1)),
                             head_dev_m=("" if d is None or d >= 999 else round(d, 3)),
                             rf38_dev_m=("" if r38d is None else round(r38d, 3))))
    rows.sort(key=lambda r: (r["seed"], -r["beyond_m2"]))
    with open(os.path.join(ART, "fill-spread.csv"), "w", newline="") as f:
        w = csv.DictWriter(f, fieldnames=["seed", "kind", "x", "z", "roads",
                                          "total_m2", "beyond_m2", "pct",
                                          "rf38_total_m2", "rf38_beyond_m2", "rf38_pct",
                                          "head_dev_m", "rf38_dev_m"])
        w.writeheader()
        w.writerows(rows)
    return rows


if __name__ == "__main__":
    t4, d4 = task4()
    print("task4 compared", len(t4), "differ", len(d4))
    for seed in SEEDS:
        sub = [r for r in t4 if r["seed"] == seed and r["build"] == "main"]
        print("  s%d compared %d differ %d" % (seed, len(sub), sum(r["differ"] for r in sub)))
    t5 = task5()
    print("task5 rows", len(t5))
    for seed in SEEDS:
        sub = [r for r in t5 if r["seed"] == seed]
        if not sub:
            continue
        mx = max(sub, key=lambda r: r["beyond_m2"])
        print("  s%d n=%d beyond max %.1f at %.1f,%.1f; total beyond %.1f" %
              (seed, len(sub), mx["beyond_m2"], mx["x"], mx["z"],
               sum(r["beyond_m2"] for r in sub)))
