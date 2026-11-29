"""A10 wave 6: median of N Codex critic runs per candidate row, parsed with regexes from each critique.json summary.

python -I critic_median.py OUT.json critic-r1/critique.json critic-r2/critique.json critic-r3/critique.json
The rubric asks for `<Garment>/<row>: 1) issue -N, 2) issue -N, 3) issue -N` entries joined by ` | `;
a row scores 100 minus its listed costs. The gate is median >= 70 with 0 criticals in every run.
"""
import json
import re
import statistics
import sys

ENTRY = re.compile(r"([A-Za-z_]+)/([\w.-]+):\s*(.*?)(?=\s*\|\s*[A-Za-z_]+/[\w.-]+:|\s*\n|\s*$)", re.S)  # A11: an entry also ends at a line break
# Wave 5 rubric form: `<Garment>: 1) issue -N, ...` for the best row only, named in `best <x> row: <row>`.
GARMENT = re.compile(r"(?:^|\|)\s*([A-Z][A-Za-z]*_[A-Za-z_]+):\s*(1\).*?)(?=\s*\|\s*(?:[A-Z][A-Za-z]*_[A-Za-z_]+:|best )|\s*$)", re.S)
ITEM = re.compile(r",\s*(?=\d\)\s)")
COST = re.compile(r"-\s*(\d+)\s*\.?\s*(?:\(\d+/100\))?\.?\s*$")  # A11: tolerate a trailing "(74/100)"
GATE = 70


def row_scores(summary):
    scores = {}
    for garment, row, text in ENTRY.findall(summary):
        costs = [int(m[1]) for item in ITEM.split(text) if (m := COST.search(item.strip()))]
        scores[garment + "/" + row] = 100 - sum(costs)
    if not scores:
        for garment, text in GARMENT.findall(summary):
            costs = [int(m[1]) for item in ITEM.split(text) if (m := COST.search(item.strip()))]
            scores[garment + "/best"] = 100 - sum(costs)
    return scores


def critical_key(defect):
    """<Garment>-<row>.png names its row; a whole-garment <Garment>-poses.png sheet names it in the title (A11)."""
    key = defect.get("image", "").rsplit(".", 1)[0].replace("-", "/", 1)
    if not key.endswith("/poses"):
        return key
    return key[:-5] + ("qr" if defect.get("title", "").strip().lower().startswith("qr") else "best")


def aggregate(critiques):
    runs = [row_scores(c.get("summary", "")) for c in critiques]
    # One row per image named <Garment>-<row>.png, so a critical counts against that row only.
    criticals = [[critical_key(d)
                  for d in c.get("defects", []) if d.get("severity") == "critical"] for c in critiques]
    rows = {}
    for key in sorted(set().union(*runs)):
        scores = [r[key] for r in runs if key in r]
        median = statistics.median(scores)
        crit = sum(run.count(key) for run in criticals)
        rows[key] = {"scores": scores, "median": median, "criticals": crit,
                     "pass": len(scores) == len(runs) and median >= GATE and crit == 0}
    return {"runs": len(critiques), "overallScores": [c.get("overallScore") for c in critiques],
            "criticals": [len(run) for run in criticals], "rows": rows}


def self_check():
    s = "White_Shirt/or3f: 1) armhole slit -12, 2) cuff fold back -8, 3) step -5 | Camo_Pants/kk20: 1) knee -20, 2) crease -10"
    assert row_scores(s) == {"White_Shirt/or3f": 75, "Camo_Pants/kk20": 70}
    crit = {"summary": s.replace("-20", "-2"), "defects": [{"image": "Camo_Pants-kk20.png", "severity": "critical"}]}
    agg = aggregate([{"summary": s}, {"summary": s.replace("-12", "-30")}, crit])
    assert agg["rows"]["White_Shirt/or3f"] == {"scores": [75, 57, 75], "median": 75, "criticals": 0, "pass": True}
    assert agg["rows"]["Camo_Pants/kk20"]["criticals"] == 1 and not agg["rows"]["Camo_Pants/kk20"]["pass"]
    old = "White_Shirt: 1) slit -17, 2) cuff -13, 3) cap -7 | Camo_Hat: 1) bill -10 | best shirt row: sf15, best hat row: hb1"
    assert row_scores(old) == {"White_Shirt/best": 63, "Camo_Hat/best": 90}
    para = "A/qr: 1) x -6 (74/100)\n\nB/qr: 1) y -10 | B/best: 1) z -3"
    assert row_scores(para) == {"A/qr": 94, "B/qr": 90, "B/best": 97}
    assert critical_key({"image": "A_B_F-poses.png", "title": "QR fins"}) == "A_B_F/qr"
    assert critical_key({"image": "A_B_F-poses.png", "title": "cs10 fins"}) == "A_B_F/best"
    print("SELF_CHECK ok=True")


def main():
    if sys.argv[1:] == ["--self-check"]:
        return self_check()
    critiques = [json.load(open(p, encoding="utf-8")) for p in sys.argv[2:]]
    result = aggregate(critiques)
    with open(sys.argv[1], "w", encoding="utf-8") as handle:
        json.dump(result, handle, indent=1)
    for key, row in result["rows"].items():
        print("%-24s %s median=%s crit=%d %s" % (key, row["scores"], row["median"], row["criticals"], "PASS" if row["pass"] else "fail"))


if __name__ == "__main__":
    main()
