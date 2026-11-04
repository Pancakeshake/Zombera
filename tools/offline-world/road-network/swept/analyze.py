"""RN-10: measure what a moved highway end sweeps over.

Read-only on the product. Inputs are the recorded road dumps, chain terrain and
city-layout artifacts; outputs go to the rn10 artifact folder.
"""
import array
import json
import math
import os
from pathlib import Path

WT = Path(r"A:\Zombera\.claude\worktrees\laughing-villani-0fb154")
ROOT = Path(r"A:\Zombera")
TMP = Path(r"A:\ZomberaTemp\rn10")
OUT = WT / r"artifacts\offline-world\road-network\rn10"
SEEDS = [1, 2, 3, 7, 42]
STEP = 2.0
OVERLAP_STEP = 1.0
JUNCTION_PAD = 5.0
CROSS_MATCH_METERS = 12.0


def log(*a):
    print(*a, flush=True)


def dist(a, b):
    return math.hypot(a[0] - b[0], a[1] - b[1])


def sub(a, b):
    return (a[0] - b[0], a[1] - b[1])


def dot(a, b):
    return a[0] * b[0] + a[1] * b[1]


def cross(a, b):
    return a[0] * b[1] - a[1] * b[0]


def norm(v):
    n = math.hypot(v[0], v[1])
    return (v[0] / n, v[1] / n) if n else (0.0, 0.0)


def point_seg_dist(p, a, b):
    ab = sub(b, a)
    l2 = dot(ab, ab)
    if l2 <= 1e-12:
        return dist(p, a)
    t = max(0.0, min(1.0, dot(sub(p, a), ab) / l2))
    return dist(p, (a[0] + ab[0] * t, a[1] + ab[1] * t))


def poly_dist(p, pts):
    if len(pts) == 1:
        return dist(p, pts[0])
    return min(point_seg_dist(p, pts[i], pts[i + 1]) for i in range(len(pts) - 1))


def seg_intersect(a, b, c, d):
    """Return intersection point or None (touching counts)."""
    r = sub(b, a)
    s = sub(d, c)
    den = cross(r, s)
    if abs(den) < 1e-12:
        return None
    qp = sub(c, a)
    t = cross(qp, s) / den
    u = cross(qp, r) / den
    if -1e-9 <= t <= 1 + 1e-9 and -1e-9 <= u <= 1 + 1e-9:
        return (a[0] + r[0] * t, a[1] + r[1] * t)
    return None


def seg_seg_dist(a, b, c, d):
    if seg_intersect(a, b, c, d) is not None:
        return 0.0
    return min(point_seg_dist(a, c, d), point_seg_dist(b, c, d),
               point_seg_dist(c, a, b), point_seg_dist(d, a, b))


def rect_edges(r):
    x, y, w, h = r
    p = [(x, y), (x + w, y), (x + w, y + h), (x, y + h)]
    return [(p[i], p[(i + 1) % 4]) for i in range(4)]


def rect_contains(r, p):
    x, y, w, h = r
    return x <= p[0] <= x + w and y <= p[1] <= y + h


def seg_rect_dist(a, b, r):
    if rect_contains(r, a) or rect_contains(r, b):
        return 0.0
    x, y, w, h = r
    if min(a[0], b[0]) > x + w or max(a[0], b[0]) < x or min(a[1], b[1]) > y + h or max(a[1], b[1]) < y:
        # not a rejection: still need corner distance
        pass
    best = 1e30
    for c, d in rect_edges(r):
        best = min(best, seg_seg_dist(a, b, c, d))
    return best


def stations(p0, p1, step):
    L = dist(p0, p1)
    n = max(1, int(math.ceil(L / step)))
    return [(p0[0] + (p1[0] - p0[0]) * i / n,
             p0[1] + (p1[1] - p0[1]) * i / n) for i in range(n + 1)], L


def load_roads(path):
    obj = json.loads(Path(path).read_text())
    roads = []
    for p in obj["polylines"]:
        roads.append({
            "id": int(p["id"]),
            "class": p["roadClass"],
            "width": float(p["widthMeters"]),
            "pts": [(float(q[0]), float(q[1])) for q in p["pointsXZ"]],
        })
    return roads


def load_rle(obj):
    out = []
    for i in range(0, len(obj), 2):
        out.extend([int(obj[i])] * int(obj[i + 1]))
    return out


class Terrain:
    def __init__(self, seed):
        folder = ROOT / "artifacts" / "offline-world" / "chain" / ("seed-%d" % seed)
        man = json.loads((folder / "manifest.json").read_text())
        self.w = int(man["grid"]["width"])
        self.hgt = int(man["grid"]["height"])
        self.cell = float(man["grid"]["cellSizeMeters"])
        self.ox, self.oz = map(float, man["grid"]["originXZ"])
        raw = array.array("f")
        with open(folder / "landform-heights-post-pads.f32", "rb") as f:
            raw.fromfile(f, self.w * self.hgt)
        self.hf = raw
        pads = json.loads((folder / "pads.json").read_text())
        self.pads = []
        for lot in pads["lots"]:
            self.pads.append(tuple(float(v) for v in lot["PlateauBoundsXZ"]))
        hyd = json.loads((folder / "hydrology.json").read_text())
        self.water = load_rle(hyd["WaterClassRle"])
        self.tunnels = json.loads((folder / "tunnels.json").read_text()).get("tunnels", [])
        self.crossings = json.loads((folder / "crossings.json").read_text()).get("crossings", [])

    def h(self, p):
        ix = int(math.floor((p[0] - self.ox) / self.cell + 0.5))
        iz = int(math.floor((p[1] - self.oz) / self.cell + 0.5))
        ix = max(0, min(self.w - 1, ix))
        iz = max(0, min(self.hgt - 1, iz))
        return self.hf[iz * self.w + ix]

    def water_at(self, p):
        ix = int(math.floor((p[0] - self.ox) / self.cell + 0.5))
        iz = int(math.floor((p[1] - self.oz) / self.cell + 0.5))
        ix = max(0, min(self.w - 1, ix))
        iz = max(0, min(self.hgt - 1, iz))
        return self.water[iz * self.w + ix]

    def on_pad(self, p):
        for r in self.pads:
            if r[0] <= p[0] <= r[0] + r[2] and r[1] <= p[1] <= r[1] + r[3]:
                return True
        return False


def pct(vals, q):
    if not vals:
        return 0.0
    s = sorted(vals)
    k = min(len(s) - 1, max(0, int(round((len(s) - 1) * q))))
    return s[k]


def moved_ends(old, new):
    byid = {r["id"]: r for r in new}
    out = []
    for a in old:
        if a["class"] != "Highway":
            continue
        b = byid.get(a["id"])
        if b is None or len(a["pts"]) < 2 or len(b["pts"]) < 2:
            continue
        for end in (0, 1):
            pa = a["pts"][0 if end == 0 else -1]
            pb = b["pts"][0 if end == 0 else -1]
            if dist(pa, pb) <= 0.01:
                continue
            if end == 0:
                ia, ib = a["pts"][1], b["pts"][1]
            else:
                ia, ib = a["pts"][-2], b["pts"][-2]
            old_len = dist(ia, pa)
            new_len = dist(ib, pb)
            va = norm(sub(pa, ia))
            vb = norm(sub(pb, ib))
            ang = math.degrees(math.acos(max(-1.0, min(1.0, dot(va, vb)))))
            out.append({
                "road": a["id"], "end": "start" if end == 0 else "end",
                "width": a["width"], "old": a, "new": b,
                "old_interior": ia, "new_interior": ib,
                "old_terminal": pa, "new_terminal": pb,
                "old_len": old_len, "new_len": new_len,
                "rotation": ang, "move": dist(pa, pb),
                "old_dir": va, "new_dir": vb,
            })
    return out


def measure_end(m, terrain, all_new_roads, all_old_roads, buildings, lots):
    p0 = m["new_interior"]
    p1 = m["new_terminal"]
    st, new_len = stations(p0, p1, STEP)
    old_st, old_len = stations(m["old_interior"], m["old_terminal"], STEP)
    old_dir = m["old_dir"]
    # lateral sweep: perpendicular offset from the old last-segment line
    sweep = 0.0
    for p in st:
        rel = sub(p, m["old_interior"])
        perp = abs(cross(rel, old_dir))
        sweep = max(sweep, perp)

    dh = []
    signed_worst = 0.0
    for i, p in enumerate(st):
        j = min(i, len(old_st) - 1)
        d = terrain.h(p) - terrain.h(old_st[j])
        dh.append(d)
        if abs(d) > abs(signed_worst):
            signed_worst = d
    max_dh = max(abs(v) for v in dh) if dh else 0.0
    p50_dh = pct([abs(v) for v in dh], 0.5)

    def grade(hs, pts):
        g = []
        for i in range(1, len(hs)):
            ds = dist(pts[i - 1], pts[i])
            if ds > 1e-6:
                g.append(abs((hs[i] - hs[i - 1]) / ds * 100.0))
        return max(g) if g else 0.0

    new_h = [terrain.h(p) for p in st]
    old_h = [terrain.h(old_st[min(i, len(old_st) - 1)]) for i in range(len(st))]
    old_h_own = [terrain.h(p) for p in old_st]
    new_grade = grade(new_h, st)
    old_grade = grade(old_h_own, old_st)

    outside = sum(1 for p in st if not terrain.on_pad(p))
    pad_out_share = outside / len(st) if st else 0.0

    # joined city road: nearest non-highway polyline to the new terminal
    city = None
    city_d = 1e30
    for r in all_new_roads:
        if r["class"] == "Highway" or len(r["pts"]) < 2:
            continue
        d = poly_dist(p1, r["pts"])
        if d < city_d:
            city_d = d
            city = r
    overlap = 0.0
    overlap_road = None
    overlap_end_dist = 0.0
    if city is not None:
        halfsum = (m["width"] + city["width"]) / 2.0
        jclear = max(30.0, 2.0 * halfsum)
        step = OVERLAP_STEP
        L = dist(p0, p1)
        n = max(1, int(math.ceil(L / step)))
        run = 0.0
        for i in range(n + 1):
            d = L * i / n
            if d <= jclear:
                continue
            p = (p0[0] + (p1[0] - p0[0]) * i / n, p0[1] + (p1[1] - p0[1]) * i / n)
            if poly_dist(p, city["pts"]) < halfsum:
                run += L / n
            else:
                if run > 0:
                    overlap = max(overlap, run)
                run = 0.0
        overlap = max(overlap, run)
        overlap_road = city["id"]
        overlap_end_dist = jclear

    # new road crossings vs old
    old_segs = list(zip(m["old"] and old_st[:-1], old_st[1:]))
    new_only = []
    for r in all_new_roads:
        if r["id"] == m["road"] or len(r["pts"]) < 2:
            continue
        old_r = next((x for x in all_old_roads if x["id"] == r["id"]), None)
        for i in range(len(st) - 1):
            a, b = st[i], st[i + 1]
            for j in range(len(r["pts"]) - 1):
                c, d = r["pts"][j], r["pts"][j + 1]
                hit = seg_intersect(a, b, c, d)
                if hit is None:
                    continue
                if dist(hit, p1) <= (m["width"] + r["width"]) / 2.0 + JUNCTION_PAD:
                    continue
                is_old = False
                if old_r is not None:
                    for k in range(len(old_st) - 1):
                        for jj in range(len(old_r["pts"]) - 1):
                            ho = seg_intersect(old_st[k], old_st[k + 1], old_r["pts"][jj], old_r["pts"][jj + 1])
                            if ho is not None and dist(ho, hit) <= CROSS_MATCH_METERS:
                                is_old = True
                                break
                        if is_old:
                            break
                if is_old:
                    continue
                ang = math.degrees(math.acos(min(1.0, abs(dot(norm(sub(b, a)), norm(sub(d, c)))))))
                new_only.append({"road": r["id"], "class": r["class"], "at": hit, "angle": ang})
    # de-dup by road + 2 m
    ded = []
    for x in new_only:
        if not any(y["road"] == x["road"] and dist(y["at"], x["at"]) < 2.0 for y in ded):
            ded.append(x)
    new_only = ded

    # water newly entered
    water_len = 0.0
    water_runs = 0
    prev = False
    for i, p in enumerate(st):
        j = min(i, len(old_st) - 1)
        wnew = terrain.water_at(p) > 0
        wold = terrain.water_at(old_st[j]) > 0
        now = wnew and not wold
        if now:
            water_len += dist(st[max(0, i - 1)], p) if i else 0.0
            if not prev:
                water_runs += 1
        prev = now

    # new tunnels / bridges: new segment crosses a span chord the old one did not
    new_struct = []
    for t in terrain.tunnels:
        try:
            a = tuple(float(v) for v in t["entryXZ"].split())
            b = tuple(float(v) for v in t["exitXZ"].split())
        except Exception:
            continue
        did = False
        for i in range(len(st) - 1):
            if seg_intersect(st[i], st[i + 1], a, b) is not None:
                did = True
                break
        if did:
            old_did = any(seg_intersect(old_st[i], old_st[i + 1], a, b) is not None for i in range(len(old_st) - 1))
            if not old_did:
                new_struct.append({"type": "tunnel", "road": t.get("roadId")})
    for c in terrain.crossings:
        try:
            a = tuple(float(v) for v in c["entryXZ"].split())
            b = tuple(float(v) for v in c["exitXZ"].split())
        except Exception:
            continue
        did = False
        for i in range(len(st) - 1):
            if seg_intersect(st[i], st[i + 1], a, b) is not None:
                did = True
                break
        if did:
            old_did = any(seg_intersect(old_st[i], old_st[i + 1], a, b) is not None for i in range(len(old_st) - 1))
            if not old_did:
                new_struct.append({"type": c.get("type", "crossing"), "road": c.get("roadId")})

    # buildings and lots the new band hits and the old band did not
    halfw = m["width"] / 2.0
    hit_b, hit_l = [], []
    for idx, b in enumerate(buildings):
        r = b.get("placedBounds")
        if not r:
            continue
        rect = (float(r["x"]), float(r["y"]), float(r["width"]), float(r["height"]))
        bn = seg_rect_dist(p0, p1, rect) <= halfw
        if not bn:
            continue
        bo = seg_rect_dist(m["old_interior"], m["old_terminal"], rect) <= halfw
        if not bo:
            hit_b.append({"i": idx, "site": b.get("siteIndex"), "entry": b.get("entryId"),
                          "lot": b.get("lotIndex")})
    for idx, l in enumerate(lots):
        r = l.get("lotRect")
        if not r:
            continue
        rect = (float(r["x"]), float(r["y"]), float(r["width"]), float(r["height"]))
        ln = seg_rect_dist(p0, p1, rect) <= halfw
        if not ln:
            continue
        lo = seg_rect_dist(m["old_interior"], m["old_terminal"], rect) <= halfw
        if not lo:
            hit_l.append({"i": idx, "area": l.get("areaId"), "site": l.get("siteIndex")})

    return {
        "sweep": sweep,
        "old_len": m["old_len"], "new_len": m["new_len"], "rotation": m["rotation"],
        "move": m["move"],
        "max_dh": max_dh, "p50_dh": p50_dh, "signed_dh": signed_worst,
        "new_grade": new_grade, "old_grade": old_grade,
        "pad_out": pad_out_share,
        "overlap": overlap, "overlap_road": overlap_road, "junction_clear": overlap_end_dist,
        "crossings": new_only, "water_runs": water_runs, "water_len": water_len,
        "structures": new_struct, "buildings": hit_b, "lots": hit_l,
    }


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    all_rows = []
    for seed in SEEDS:
        arm_paths = {
            "nojoin": WT / r"artifacts\offline-world\road-network\realnet\nojoin" / ("seed-%d" % seed) / "roads-final.json",
            "head": WT / r"artifacts\offline-world\road-network\realnet\head" / ("seed-%d" % seed) / "roads-final.json",
            "stack": WT / r"artifacts\offline-world\road-network\realnet\stack" / ("seed-%d" % seed) / "roads-final.json",
            "weld": TMP / "dumps" / ("stackweld-seed-%d.json" % seed),
        }
        roads = {k: load_roads(v) for k, v in arm_paths.items()}
        terrain = Terrain(seed)
        cdir = ROOT / "artifacts" / "offline-world" / "city-layout" / ("seed-%d" % seed)
        buildings = json.loads((cdir / "buildings.json").read_text())["buildings"]
        lots = json.loads((cdir / "lots.json").read_text())["lots"]
        log("seed", seed, "roads", {k: len(v) for k, v in roads.items()})
        for trans, (a, b) in {
            "nojoin->HEAD": ("nojoin", "head"),
            "HEAD->STACK": ("head", "stack"),
            "STACK->WELD": ("stack", "weld"),
        }.items():
            for m in moved_ends(roads[a], roads[b]):
                r = measure_end(m, terrain, roads[b], roads[a], buildings, lots)
                r.update({"seed": seed, "transition": trans, "road": m["road"], "end": m["end"],
                          "width": m["width"]})
                all_rows.append(r)
                log(" ", trans, m["road"], m["end"], "rot %.2f sweep %.2f oldlen %.1f newlen %.1f dh %.2f ov %.1f bld %d lots %d cross %d" %
                    (r["rotation"], r["sweep"], r["old_len"], r["new_len"], r["max_dh"], r["overlap"],
                     len(r["buildings"]), len(r["lots"]), len(r["crossings"])))
    (TMP / "rows.json").write_text(json.dumps(all_rows, indent=1))
    log("rows", len(all_rows))


if __name__ == "__main__":
    main()

