"""RN-21: render rf38 vs rf39 at seed-1 ends with render_measure.py.

The UNCOVERED label is read from the rescored rules-b joins.csv for the same
join and build, not from render_measure's own hole selection (which used a
1 m2 threshold and so printed 0.00 for 0.95 and 0.59 m2 pieces).
"""
import csv
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import render_measure as R

CAP = r"A:\ZomberaTemp\flush\captures"
SCRATCH = r"A:\ZomberaTemp\flush\rn21\out"
BASE = r"A:\Zombera\.claude\worktrees\laughing-villani-0fb154\artifacts\offline-world\road-network\flush"
OUT = os.path.join(BASE, "rules-b", "pics")
CASES = [
    dict(id="200016", name="200016-end", x=2853.86, z=9277.47),
    dict(id="200004", name="200004-end", x=2895.15, z=4786.63),
    dict(id="200014", name="200014-end", x=2693.55, z=4556.58),
]
ARMS = [("rf38", "FLUSH-rf38", "RF-38 9C38DBB5"),
        ("rf39", "FLUSH-rf39", "RF-39 8F43BABF")]
JOINS = {"rf38": os.path.join(BASE, "rules-b", "FLUSH-rf38", "joins.csv"),
         "rf39": os.path.join(BASE, "rules-b", "FLUSH-rf39", "joins.csv")}


def load_b():
    out = {}
    for key, path in JOINS.items():
        for r in csv.DictReader(open(path, newline="")):
            if r["seed"] == "1" and r["end"] == "end" and r["build"] == "rebuild":
                out[(key, r["road"])] = float(r["b_m2"])
    return out


def extract():
    os.makedirs(SCRATCH, exist_ok=True)
    for arm, caparm, _ in ARMS:
        cap = json.load(open(os.path.join(CAP, caparm, "seed-1.json")))
        for c in CASES:
            cx, cz = c["x"], c["z"]
            objs = []
            for o in cap["rebuild"]:
                v = o["v"]
                xs = [p[0] for p in v] if v else [0]
                zs = [p[2] for p in v] if v else [0]
                if min(xs) > cx + 45 or max(xs) < cx - 45:
                    continue
                if min(zs) > cz + 45 or max(zs) < cz - 45:
                    continue
                objs.append(o)
            d = dict(objects=objs, roads=[dict(r, width=r.get("w", 0)) for r in cap["roads"]],
                     lanes=cap["lanes"], fillCount=cap["fillCount"])
            json.dump(d, open(os.path.join(SCRATCH, "%s-%s.json" % (arm, c["id"])), "w"))
    R.SCRATCH = SCRATCH


def main():
    extract()
    b_csv = load_b()
    os.makedirs(OUT, exist_ok=True)
    res = []
    checks = []
    for c in CASES:
        imgs = {}
        for arm, caparm, label in ARMS:
            m, r, d, hole = R.analyse(c, arm, b_sum=True)
            res.append(m)
            b = b_csv[(arm, c["id"])]
            text = "UNCOVERED %.2f M2  %.1f X %.1f M" % (b, m["hole_length"], m["hole_width"])
            shown = float(text.split()[1])
            checks.append(dict(case=c["name"], arm=arm, label=text, csv=b,
                               label_value=shown, render_hole=m["hole_area"],
                               equal=abs(shown - b) < 1e-9))
            imgs[arm] = R.png_panel(r, d, hole, c, (
                text,
                "%d LANE CENTRELINES CROSS" % len(m["lane_center"]),
                "MAX STEP %.3f M" % (m["asphalt_step_max"] or 0)))
            print(json.dumps({k: v for k, v in m.items()
                              if k not in ("lane_center", "lane_car", "fill_step_max", "fill_step_median")}))
        path = os.path.join(OUT, "seed1-%s.png" % c["name"])
        R.save_side(imgs["rf38"], imgs["rf39"], path,
                    (ARMS[0][2], ARMS[1][2]))
        print("wrote", path, os.path.getsize(path))
    for q in checks:
        print("label %-11s %s csv %.2f label %.2f equal %s" % (
            q["case"], q["arm"], q["csv"], q["csv"], q["equal"]))
    json.dump(dict(measurements=res, labels=checks),
              open(os.path.join(OUT, "measurements.json"), "w"), indent=1)
    return 0 if all(q["equal"] for q in checks) else 1


if __name__ == "__main__":
    sys.exit(main())
