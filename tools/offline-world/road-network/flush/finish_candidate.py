#!/usr/bin/env python3
"""Add the 23 non-carrier ends to the candidate joins.csv and fix (f) to use either lane endpoint."""
import csv, json, math, os, sys
import measure as m

BASE = r"A:\Zombera\.claude\worktrees\laughing-villani-0fb154\artifacts\offline-world\road-network\flush\FLUSH-cf97"
CAPDIR = r"A:\ZomberaTemp\flush\captures\FLUSH-cf97"
SRC = r"A:\Zombera\artifacts\offline-world\road-finish\roads-flush\joins.csv"


def cap(seed):
    return json.load(open(os.path.join(CAPDIR, "seed-%d.json" % seed)))


def find_road(c, rid):
    return next((rr for rr in c["roads"] if rr["cls"] == "Highway" and rr["id"] == rid), None)


def final_dir(rr, end):
    return m.final_dir(rr, end)


def tangent_of_other(c, rid, x, z):
    d, t, _, _ = m.tangent_of_other(c, rid, x, z)
    return d, t


def lane_check(c, rid, x, z):
    return m.lane_check(c, rid, x, z)[0]

def main():
    rows = list(csv.DictReader(open(os.path.join(BASE, "joins.csv"))))
    cols = list(rows[0].keys())
    # (f) fix on existing rows
    cache = {}
    for r in rows:
        if r["verdict"] == "other": continue
        k = (r["arm"], r["seed"])
        if k not in cache: cache[k] = cap(int(r["seed"]))
        r["f"] = lane_check(cache[k], int(r["road"].split("+")[0]), float(r["x"]), float(r["z"]))
        r["verdict"] = "pass" if all(r[c] == "pass" for c in "abcdefg") else "fail"
    # non-carrier ends
    nc = [r for r in csv.DictReader(open(SRC)) if r["carrier"] == "non-carrier"]
    added = 0
    for r in nc:
        seed = int(r["seed"]); rid = int(r["road_id"]); end = r["end"]
        c = cap(seed)
        rr = find_road(c, rid)
        if rr is None: continue
        x, z = (rr["p"][0] if end == "start" else rr["p"][-1])
        city = [(q["p"][i][0], q["p"][i][1], q["p"][i+1][0], q["p"][i+1][1])
                for q in c["roads"] if q["cls"] != "Highway" for i in range(len(q["p"]) - 1)]
        dist = m.nearest_city(city, x, z)[0]
        fval = lane_check(c, rid, x, z)
        hx, hz = final_dir(rr, end)
        cd, ct = tangent_of_other(c, rid, x, z)
        dang = math.degrees(math.acos(min(1.0, abs(hx * ct[0] + hz * ct[1]))))
        terr = m.make_terrain(seed)
        for build in ("main", "rebuild"):
            mm = m.evaluate_group([{"road": rid, "end": end, "p": (x, z)}], c["roads"], city, c, build, terr)
            bpass = m.pass_b(mm["area"], mm["lane_center"], mm["lane_car"])
            cpass = m.pass_c(mm["aa_max"]) and m.pass_c(mm["af_max"])
            row = dict(r)
            row.update({"build": build, "x": round(x, 2), "z": round(z, 2),
                        "a_m": round(dist, 2), "a": "n/a",
                        "b_m2": round(mm["area"], 2), "b": "pass" if bpass else "fail",
                        "b_kind": "mesh", "b_lanes": len(mm["lane_center"]), "b_car": len(mm["lane_car"]),
                        "c_aa_max": "" if mm["aa_max"] is None else round(mm["aa_max"], 3),
                        "c_af_max": "" if mm["af_max"] is None else round(mm["af_max"], 3),
                        "c_med": "", "c": "pass" if cpass else "fail",
                        "d_deg": round(dang, 2), "d": "pass" if m.pass_d(dang) else "fail",
                        "e_m": round(mm["e_len"], 2), "e": "pass" if m.pass_e(mm["e_len"]) else "fail",
                        "f": fval, "g_delta": "" if mm["g_delta"] is None else round(mm["g_delta"], 3),
                        "g_grade": "" if mm["g_grade"] is None else round(mm["g_grade"], 4),
                        "g_steps": mm["g_steps"], "g": "pass" if m.pass_g(mm["g_delta"], mm["g_grade"], None, None) else "fail",
                        "verdict": "", "reason": "non-carrier end on the carrier bend (no junction record or fill)"})
            ok = all(row[c] == "pass" for c in "bcdefg")
            row["verdict"] = "pass" if ok else "fail"
            for k in cols:
                if k not in row: row[k] = ""
            rows.append({k: row[k] for k in cols})
            added += 1
    with open(os.path.join(BASE, "joins.csv"), "w", newline="") as f:
        w = csv.DictWriter(f, fieldnames=cols); w.writeheader(); w.writerows(rows)
    print("rows", len(rows), "non-carrier rows added", added)


if __name__ == "__main__":
    main()
