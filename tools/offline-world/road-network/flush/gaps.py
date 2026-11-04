#!/usr/bin/env python3
"""RN-20 report-only: closing and all-band gaps beside measure.py's (b).

Reads only stored captures (A:\\ZomberaTemp\\flush\\captures).  Imports Raster,
group_ends and nearest_city from measure.py; does not change any verdict.
"""
import csv, math, os, sys
from collections import deque
from concurrent.futures import ProcessPoolExecutor

import measure as M

CELL = M.CELL
N = M.N
HALF = M.HALF
INF = 1e18
CLOSE_R = 0.6
RC = int(round(CLOSE_R / CELL))
R2 = float(RC * RC)
PAD = RC + 2
NEAR = 25.0

OUT_ARM = "FLUSH-rf39"
JOINS = {
    "FLUSH-rf39": r"A:\Zombera\.claude\worktrees\laughing-villani-0fb154\artifacts\offline-world\road-network\flush\FLUSH-rf39\joins.csv",
    "HEAD": r"A:\ZomberaTemp\flush\verify\HEAD\joins.csv",
}


def edt1(f, n):
    if min(f) >= INF / 2:
        return [INF] * n
    d = [0.0] * n
    v = [0] * n
    z = [0.0] * (n + 1)
    k = 0
    v[0] = 0
    z[0] = -1e30
    z[1] = 1e30
    for q in range(1, n):
        fq = f[q]
        s = ((fq + q * q) - (f[v[k]] + v[k] * v[k])) / (2.0 * q - 2.0 * v[k])
        while s <= z[k]:
            k -= 1
            s = ((fq + q * q) - (f[v[k]] + v[k] * v[k])) / (2.0 * q - 2.0 * v[k])
        k += 1
        v[k] = q
        z[k] = s
        z[k + 1] = 1e30
    k = 0
    for q in range(n):
        while z[k + 1] < q:
            k += 1
        d[q] = (q - v[k]) ** 2 + f[v[k]]
    return d


def edt2(mask, w, h):
    out = [INF] * (w * h)
    for y in range(h):
        base = y * w
        out[base:base + w] = edt1([0.0 if mask[base + x] else INF for x in range(w)], w)
    for x in range(w):
        d = edt1([out[y * w + x] for y in range(h)], h)
        for y in range(h):
            out[y * w + x] = d[y]
    return out


def pad_mask(mask, val):
    W = N + 2 * PAD
    p = bytearray([val]) * (W * W)
    for y in range(N):
        p[(y + PAD) * W + PAD:(y + PAD) * W + PAD + N] = mask[y * N:(y + 1) * N]
    return p, W


def closing(paved):
    """Disk closing radius 0.6 m: complement of opening of the complement."""
    p, W = pad_mask(paved, 0)
    dist = edt2(p, W, W)
    dil = bytearray(1 if dist[i] <= R2 else 0 for i in range(W * W))
    dist2 = edt2(bytearray(1 - b for b in dil), W, W)
    closed = bytearray(1 if dist2[i] > R2 else 0 for i in range(W * W))
    return [closed[(y + PAD) * W + PAD + x] for y in range(N) for x in range(N)]


def comps(mask, eight=True):
    seen = bytearray(N * N)
    out = []
    nb = [(1, 0), (-1, 0), (0, 1), (0, -1)]
    if eight:
        nb += [(1, 1), (1, -1), (-1, 1), (-1, -1)]
    for i in range(N * N):
        if not mask[i] or seen[i]:
            continue
        seen[i] = 1
        q = deque([i])
        cells = []
        while q:
            j = q.popleft()
            cells.append(j)
            gx, gz = j % N, j // N
            for dx, dz in nb:
                nx, nz = gx + dx, gz + dz
                if 0 <= nx < N and 0 <= nz < N:
                    k = nz * N + nx
                    if mask[k] and not seen[k]:
                        seen[k] = 1
                        q.append(k)
        out.append(cells)
    return out


def piece_metrics(cells, dist, W):
    n = len(cells)
    area = n * CELL * CELL
    mx = sum(j % N for j in cells) / n
    mz = sum(j // N for j in cells) / n
    sxx = syy = sxy = 0.0
    for j in cells:
        x = j % N - mx
        z = j // N - mz
        sxx += x * x
        syy += z * z
        sxy += x * z
    tr = sxx + syy
    det = sxx * syy - sxy * sxy
    lam = tr / 2 + math.sqrt(max(0.0, tr * tr / 4 - det))
    if abs(sxy) > 1e-12:
        ux, uz = lam - syy, sxy
    else:
        ux, uz = (1.0, 0.0) if sxx >= syy else (0.0, 1.0)
    L = math.hypot(ux, uz)
    ux, uz = ux / L, uz / L
    proj = [(j % N - mx) * ux + (j // N - mz) * uz for j in cells]
    perp = [-(j % N - mx) * uz + (j // N - mz) * ux for j in cells]
    t0, t1 = min(proj), max(proj)
    length = (t1 - t0 + 1) * CELL
    width = 2 * math.sqrt(max(dist[(j // N + PAD) * W + (j % N + PAD)] for j in cells)) * CELL
    ew = []
    for lo, hi in ((t0, t0 + 2.0), (t1 - 2.0, t1)):
        q = [p for t, p in zip(proj, perp) if lo <= t <= hi]
        ew.append((max(q) - min(q) + 1) * CELL if q else 0.0)
    taper = (min(ew) / width) if width > 0 else 0.0
    return dict(area=area, length=length, width=width,
                elong=(length / width if width > 0 else 0.0), taper=taper,
                cx=mx, cz=mz)


def build(grp, roads, cap):
    cx = sum(e["p"][0] for e in grp) / len(grp)
    cz = sum(e["p"][1] for e in grp) / len(grp)
    r = M.Raster(cx, cz)
    band2 = bytearray(N * N)
    for road in roads:
        hw = max(1.0, road["w"]) * 0.5 - 0.15
        hw2 = max(1.0, road["w"]) * 0.5
        p = road["p"]
        for i in range(len(p) - 1):
            r.rect(p[i][0], p[i][1], p[i + 1][0], p[i + 1][1], hw, r.band)
            r.rect(p[i][0], p[i][1], p[i + 1][0], p[i + 1][1], hw2, band2)
    for oi, o in enumerate(cap["rebuild"]):
        folder = o["folder"]
        if folder not in ("Asphalt", "Junctions"):
            continue
        v = o["v"]
        t = o["t"]
        target = r.asp if folder == "Asphalt" else r.fill
        for i in range(0, len(t), 3):
            p0 = v[t[i]]
            p1 = v[t[i + 1]]
            p2 = v[t[i + 2]]
            if max(p0[0], p1[0], p2[0]) < r.x0 - 1 or min(p0[0], p1[0], p2[0]) > r.x0 + 2 * HALF + 1:
                continue
            if max(p0[2], p1[2], p2[2]) < r.z0 - 1 or min(p0[2], p1[2], p2[2]) > r.z0 + 2 * HALF + 1:
                continue
            r.tri(p0, p1, p2, target)
    paved = bytearray(1 if (r.asp[i] or r.fill[i]) else 0 for i in range(N * N))
    return r, band2, paved


def near_mask(r, x, z):
    out = bytearray(N * N)
    for i in range(N * N):
        wx = r.x0 + (i % N + 0.5) * CELL
        wz = r.z0 + (i // N + 0.5) * CELL
        if (wx - x) ** 2 + (wz - z) ** 2 <= NEAR * NEAR:
            out[i] = 1
    return out


def band_pieces(band, paved, r, x, z, eight):
    lim = near_mask(r, x, z)
    unc = bytearray(1 if band[i] and not paved[i] and lim[i] else 0 for i in range(N * N))
    return comps(unc, eight)


def b_computed(r, paved, x, z):
    """measure.py evaluate_group's (b): nearest piece >=0.05 m2, inset band."""
    unc = bytearray(1 if r.band[i] and not paved[i] else 0 for i in range(N * N))
    jgx, jgz = r.gx(x), r.gz(z)
    best = None
    bestd = 1e9
    for cells in comps(unc, False):
        if len(cells) * CELL * CELL < 0.05:
            continue
        d = min(((j % N - jgx) ** 2 + (j // N - jgz) ** 2) for j in cells) ** 0.5
        if d < bestd:
            bestd = d
            best = cells
    return (len(best) * CELL * CELL) if best else 0.0


def join_sets(arm, seed, cap, roads, segs):
    out = []
    for grp in M.group_ends(roads):
        cx = sum(e["p"][0] for e in grp) / len(grp)
        cz = sum(e["p"][1] for e in grp) / len(grp)
        dist = M.nearest_city(segs, cx, cz)[0]
        if dist <= 2.0:
            kind = "join"
        elif len(grp) == 1:
            kind = "noncarrier"
        else:
            continue
        out.append(dict(grp=grp, kind=kind,
                        road="+".join(str(e["road"]) for e in grp),
                        end="weld" if len(grp) > 1 else grp[0]["end"],
                        x=cx, z=cz, a=dist))
    return out


def city_segs(roads):
    out = []
    for rr in roads:
        if rr["cls"] == "Highway":
            continue
        p = rr["p"]
        for i in range(len(p) - 1):
            out.append((p[i][0], p[i][1], p[i + 1][0], p[i + 1][1]))
    return out


def measure_task(task):
    arm, seed, rec, only = task
    cap = M.read_cap(arm, seed)
    roads = cap["roads"]
    segs = city_segs(roads)
    rows = []
    pieces = []
    for j in join_sets(arm, seed, cap, roads, segs):
        if only and (j["road"], j["end"]) != only:
            continue
        r, band2, paved = build(j["grp"], roads, cap)
        ab_cells = band_pieces(band2, paved, r, j["x"], j["z"], True)
        ab = sum(len(c) for c in ab_cells) * CELL * CELL
        c = closing(paved)
        lim = near_mask(r, j["x"], j["z"])
        new = bytearray(1 if c[i] and not paved[i] and lim[i] else 0 for i in range(N * N))
        cs = comps(new, True)
        dist = None
        if cs:
            p, W = pad_mask(bytearray(1 - b for b in new), 1)
            dist = edt2(p, W, W)
        raw_tot = sum(len(c) for c in cs) * CELL * CELL
        sep_tot = 0.0
        corner_tot = 0.0
        largest = None
        ncorn = 0
        nsep = 0
        for cc in cs:
            m = piece_metrics(cc, dist, W) if dist else None
            if m is None:
                continue
            corner = m["elong"] < 2.0
            if corner:
                corner_tot += m["area"]
                ncorn += 1
            else:
                sep_tot += m["area"]
                nsep += 1
            if largest is None or m["area"] > largest["area"]:
                largest = m
            if m["area"] >= 0.05:
                pieces.append(dict(arm=arm, seed=seed, kind=j["kind"], road=j["road"],
                                   end=j["end"], p_area=round(m["area"], 3),
                                   p_len=round(m["length"], 2), p_w=round(m["width"], 2),
                                   p_elong=round(m["elong"], 2), p_taper=round(m["taper"], 2),
                                   px=round(r.x0 + (m["cx"] + .5) * CELL, 2),
                                   pz=round(r.z0 + (m["cz"] + .5) * CELL, 2),
                                   corner=int(corner)))
        key = (seed, j["road"], j["end"])
        b_rec, passed = rec.get(key, (None, False))
        b_comp = None
        if b_rec is None or only:
            b_comp = b_computed(r, paved, j["x"], j["z"])
        rows.append(dict(arm=arm, seed=seed, kind=j["kind"], road=j["road"], end=j["end"],
                         x=round(j["x"], 2), z=round(j["z"], 2), a_m=round(j["a"], 2),
                         passed=int(passed), b_recorded_m2=("" if b_rec is None else round(b_rec, 3)),
                         b_computed_m2=("" if b_comp is None else round(b_comp, 3)),
                         all_band_m2=round(ab, 3), all_band_pieces=len(ab_cells),
                         closing_total_m2=round(raw_tot, 3), closing_pieces=len(cs),
                         closing_largest_m2=("" if largest is None else round(largest["area"], 3)),
                         largest_len_m=("" if largest is None else round(largest["length"], 2)),
                         largest_width_m=("" if largest is None else round(largest["width"], 2)),
                         largest_elong=("" if largest is None else round(largest["elong"], 2)),
                         largest_taper=("" if largest is None else round(largest["taper"], 2)),
                         separated_total_m2=round(sep_tot, 3), separated_pieces=nsep,
                         corner_total_m2=round(corner_tot, 3), corner_pieces=ncorn))
    return arm, seed, rows, pieces


def load_rec():
    rec = {}
    for arm, path in JOINS.items():
        for r in csv.DictReader(open(path)):
            if r["build"] != "rebuild" or r["verdict"] == "other":
                continue
            b = float(r["b_m2"]) if r["b_m2"] else None
            rec[(arm, int(r["seed"]), r["road"], r["end"])] = (b, r["verdict"] == "pass")
    # STACK control: seed 1 200000 start, b=1.24, not a pass (fails other checks)
    for r in csv.DictReader(open(r"A:\ZomberaTemp\flush\raw\STACK-1\joins.csv")):
        if r["build"] == "rebuild" and r["road"] == "200000" and r["end"] == "start":
            rec[("STACK", 1, r["road"], r["end"])] = (float(r["b_m2"]), False)
    return rec


def fixture(gap):
    r = M.Raster(HALF, HALF)
    r.rect(5, 7.5, 25, 7.5, 2.5, r.asp)
    r.rect(5, 10.0 + gap + 2.5, 25, 10.0 + gap + 2.5, 2.5, r.asp)
    paved = bytearray(1 if r.asp[i] else 0 for i in range(N * N))
    c = closing(paved)
    new = bytearray(1 if c[i] and not paved[i] else 0 for i in range(N * N))
    cs = comps(new, True)
    return sum(len(x) for x in cs) * CELL * CELL, len(cs)


def main():
    out = os.path.join(os.path.dirname(os.path.dirname(os.path.dirname(
        os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))),
        "artifacts", "offline-world", "road-network", "flush", OUT_ARM, "gaps")
    rec = load_rec()
    tasks = []
    for arm in ("HEAD", "FLUSH-rf39"):
        for seed in M.SEEDS:
            tasks.append((arm, seed, {k[1:]: v for k, v in rec.items() if k[0] == arm}, None))
    tasks.append(("STACK", 1, {k[1:]: v for k, v in rec.items() if k[0] == "STACK"},
                  ("200000", "start")))
    all_rows = []
    all_pieces = []
    with ProcessPoolExecutor(max_workers=4) as ex:
        for arm, seed, rows, pieces in ex.map(measure_task, tasks):
            print(arm, seed, len(rows), flush=True)
            all_rows += rows
            all_pieces += pieces
    os.makedirs(out, exist_ok=True)
    cols = ["arm", "seed", "kind", "road", "end", "x", "z", "a_m", "passed",
            "b_recorded_m2", "b_computed_m2", "all_band_m2", "all_band_pieces",
            "closing_total_m2", "closing_pieces", "closing_largest_m2", "largest_len_m",
            "largest_width_m", "largest_elong", "largest_taper", "separated_total_m2",
            "separated_pieces", "corner_total_m2", "corner_pieces"]
    with open(os.path.join(out, "gaps.csv"), "w", newline="") as f:
        w = csv.DictWriter(f, fieldnames=cols)
        w.writeheader()
        for r in all_rows:
            w.writerow({k: r.get(k, "") for k in cols})
    pcols = ["arm", "seed", "kind", "road", "end", "p_area", "p_len", "p_w", "p_elong",
             "p_taper", "px", "pz", "corner"]
    with open(os.path.join(out, "pieces.csv"), "w", newline="") as f:
        w = csv.DictWriter(f, fieldnames=pcols)
        w.writeheader()
        for r in all_pieces:
            w.writerow({k: r.get(k, "") for k in pcols})
    print("fixture 0.4", fixture(0.4), "fixture 0.0", fixture(0.0))
    print("wrote", out, len(all_rows), "joins", len(all_pieces), "pieces")


if __name__ == "__main__":
    main()
