import json, math, os, sys, statistics
from collections import defaultdict

ROOT = r"A:\ZomberaTemp\rn06"
WT = r"A:\Zombera\.claude\worktrees\laughing-villani-0fb154"
sys.path.insert(0, os.path.join(WT, "tools", "offline-world", "road-network"))
import measure

SEEDS = [1, 2, 3, 7, 42]
WORLD = (0, 0, 12000, 12000)

def load(arm, seed):
    p = os.path.join(ROOT, "out", f"{arm}-s{seed}.json")
    return json.load(open(p, encoding="utf-8"))["polylines"]

def polys(roads):
    return [measure.Poly(r["id"], r["roadClass"], [tuple(map(float, q)) for q in r["pointsXZ"]], "lab")
            for r in roads]

def nearest_city(pt, city):
    best = (1e18, None, None)
    for r in city:
        p = r["pointsXZ"]
        for k in range(len(p) - 1):
            ax, ay = p[k]; bx, by = p[k + 1]
            dx, dy = bx - ax, by - ay
            l2 = dx * dx + dy * dy
            t = 0.0 if l2 <= 1e-12 else max(0.0, min(1.0, ((pt[0] - ax) * dx + (pt[1] - ay) * dy) / l2))
            q = (ax + t * dx, ay + t * dy)
            d = math.hypot(pt[0] - q[0], pt[1] - q[1])
            if d < best[0]:
                best = (d, r["id"], q)
    return best

def tangent(points, at_start):
    if at_start:
        a, b = points[1], points[0]
    else:
        a, b = points[-2], points[-1]
    v = (b[0] - a[0], b[1] - a[1])
    n = math.hypot(*v)
    return (v[0] / n, v[1] / n) if n else (0.0, 0.0)

def angle(a, b):
    d = max(-1.0, min(1.0, a[0] * b[0] + a[1] * b[1]))
    return math.degrees(math.acos(d))

def city_tangent(city_pts, q):
    best, bt = 1e18, (0.0, 0.0)
    for k in range(len(city_pts) - 1):
        a, b = city_pts[k], city_pts[k + 1]
        dx, dy = b[0] - a[0], b[1] - a[1]
        l2 = dx * dx + dy * dy
        t = 0.0 if l2 <= 1e-12 else max(0.0, min(1.0, ((q[0] - a[0]) * dx + (q[1] - a[1]) * dy) / l2))
        xx, yy = a[0] + t * dx, a[1] + t * dy
        d = math.hypot(q[0] - xx, q[1] - yy)
        if d < best:
            best = d
            n = math.sqrt(l2)
            bt = (dx / n, dy / n) if n else (0.0, 0.0)
    return bt

def groups(roads):
    ends = []
    for r in roads:
        if r["roadClass"] != "Highway":
            continue
        ends.append((r["id"], True, tuple(r["pointsXZ"][0]), r))
        ends.append((r["id"], False, tuple(r["pointsXZ"][-1]), r))
    parent = list(range(len(ends)))
    def find(x):
        while parent[x] != x:
            parent[x] = parent[parent[x]]
            x = parent[x]
        return x
    def union(a, b):
        a, b = find(a), find(b)
        if a != b:
            parent[b] = a
    for i in range(len(ends)):
        for j in range(i):
            if (ends[i][2][0] - ends[j][2][0]) ** 2 + (ends[i][2][1] - ends[j][2][1]) ** 2 <= 0.25:
                union(i, j)
    out = defaultdict(list)
    for i in range(len(ends)):
        out[find(i)].append(ends[i])
    return [v for v in out.values() if len(v) > 1]

def f32(path, w=801, h=801):
    import struct
    data = open(path, "rb").read()
    return struct.unpack("<%df" % (w * h), data)

def sample_height(field, x, y, cell=15.0, w=801, h=801):
    gx, gy = x / cell, y / cell
    x0, y0 = int(math.floor(gx)), int(math.floor(gy))
    if x0 < 0 or y0 < 0 or x0 >= w - 1 or y0 >= h - 1:
        return None
    tx, ty = gx - x0, gy - y0
    i = y0 * w + x0
    a = field[i]; b = field[i + 1]; c = field[i + w]; d = field[i + w + 1]
    return (a * (1 - tx) + b * tx) * (1 - ty) + (c * (1 - tx) + d * tx) * ty

def point_in_poly(pt, poly):
    x, y = pt; inside = False
    for i in range(0, len(poly) - 2, 2):
        x1, y1 = poly[i], poly[i + 1]
        x2, y2 = poly[i + 2], poly[i + 3]
        if ((y1 > y) != (y2 > y)) and (x < (x2 - x1) * (y - y1) / (y2 - y1) + x1):
            inside = not inside
    return inside

def seg_point_dist(a, b, p):
    dx, dy = b[0] - a[0], b[1] - a[1]
    l2 = dx * dx + dy * dy
    t = 0 if l2 == 0 else max(0, min(1, ((p[0] - a[0]) * dx + (p[1] - a[1]) * dy) / l2))
    return math.hypot(p[0] - (a[0] + t * dx), p[1] - (a[1] + t * dy))

def analyze(seed):
    stack = load("stack", seed)
    weld = load("weld", seed)
    scity = [r for r in stack if r["roadClass"] != "Highway"]
    wcity = [r for r in weld if r["roadClass"] != "Highway"]
    sby = {r["id"]: r for r in stack}
    wby = {r["id"]: r for r in weld}
    added = []
    for r in wcity:
        s = sby[r["id"]]
        sr = {tuple(round(v, 5) for v in q) for q in s["pointsXZ"]}
        for q in r["pointsXZ"]:
            k = tuple(round(v, 5) for v in q)
            if k not in sr:
                added.append([r["id"], q[0], q[1]])
    interior_changed = 0
    for rid, s in sby.items():
        if s["roadClass"] != "Highway":
            continue
        w = wby[rid]
        if len(s["pointsXZ"]) != len(w["pointsXZ"]):
            interior_changed += 1
            continue
        if any(abs(a[0] - b[0]) > 1e-6 or abs(a[1] - b[1]) > 1e-6
               for a, b in zip(s["pointsXZ"][1:-1], w["pointsXZ"][1:-1])):
            interior_changed += 1
    moved_groups = []
    left = 0
    for g in groups(stack):
        old = g[0][2]
        new = tuple(wby[g[0][0]]["pointsXZ"][0 if g[0][1] else -1])
        d = math.hypot(new[0] - old[0], new[1] - old[1])
        if d < 1e-4:
            dc, _, _ = nearest_city(old, wcity)
            if dc > 0.5:
                left += 1
            continue
        dc, cityid, q = nearest_city(old, wcity)
        ht = tangent(wby[g[0][0]]["pointsXZ"], g[0][1])
        ct = city_tangent(next(r for r in wcity if r["id"] == cityid)["pointsXZ"], q)
        t_angle = min(angle(ht, ct), 180 - angle(ht, ct))
        cont = None
        if len(g) == 2 and g[0][1] != g[1][1]:
            st = g[0] if g[0][1] else g[1]
            en = g[1] if g[0][1] else g[0]
            incoming = tangent(wby[en[0]]["pointsXZ"], False)
            outgoing = tangent(wby[st[0]]["pointsXZ"], True)
            cont = angle(incoming, outgoing)
        moved_groups.append(dict(old=old, new=new, move=d, city=cityid, ids=[[x[0], "S" if x[1] else "E"] for x in g],
                                 t_angle=t_angle, continuation=cont))
    water = json.load(open(os.path.join(r"A:\Zombera\artifacts\offline-world\chain", f"seed-{seed}", "hydrology.json")))
    rivers = water["Rivers"]; lakes = water["Lakes"]
    tunnels = json.load(open(os.path.join(r"A:\Zombera\artifacts\offline-world\chain", f"seed-{seed}", "tunnels.json")))["tunnels"]
    bridges = [c for c in json.load(open(os.path.join(r"A:\Zombera\artifacts\offline-world\chain", f"seed-{seed}", "crossings.json")))["crossings"] if c["type"] == "Bridge"]
    pads = json.load(open(os.path.join(r"A:\Zombera\artifacts\offline-world\chain", f"seed-{seed}", "pads.json")))["lots"]
    hf = f32(os.path.join(r"A:\Zombera\artifacts\offline-world\chain", f"seed-{seed}", "landform-heights-post-pads.f32"))
    water_hits = []
    bridge_hits = []
    tunnel_hits = []
    pad_hits = []
    steps = []
    for mg in moved_groups:
        a, b = mg["old"], mg["new"]
        samples = []
        n = max(1, int(math.hypot(b[0] - a[0], b[1] - a[1]) / 0.5))
        for i in range(n + 1):
            t = i / n
            samples.append((a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t))
        for p in samples:
            for riv in rivers:
                pts = riv["PointsXZ"]
                widths = riv["WidthMeters"]
                for k in range(0, len(pts) - 2, 2):
                    d = seg_point_dist((pts[k], pts[k + 1]), (pts[k + 2], pts[k + 3]), p)
                    if d <= widths[min(len(widths) - 1, k // 2)] * 0.5:
                        water_hits.append([mg["ids"], "river", round(d, 2)])
                        break
            for lake in lakes:
                if point_in_poly(p, lake["OutlineXZ"]):
                    water_hits.append([mg["ids"], "lake", lake["StableId"]])
                    break
            for br in bridges:
                if seg_point_dist(br["entryXZ"], br["exitXZ"], p) <= 10:
                    bridge_hits.append([mg["ids"], br["roadId"]])
                    break
            for tu in tunnels:
                if math.hypot(p[0] - tu["entryXZ"][0], p[1] - tu["entryXZ"][1]) <= 10 or \
                   math.hypot(p[0] - tu["exitXZ"][0], p[1] - tu["exitXZ"][1]) <= 10:
                    tunnel_hits.append([mg["ids"], tu["roadId"]])
                    break
        mid = ((a[0] + b[0]) * 0.5, (a[1] + b[1]) * 0.5)
        for pad in pads:
            x, y, w, h = pad["PlateauBoundsXZ"]
            if x - 1 <= mid[0] <= x + w + 1 and y - 1 <= mid[1] <= y + h + 1:
                pad_hits.append([mg["ids"], pad["SiteIndex"]])
        hs = [sample_height(hf, p[0], p[1]) for p in samples]
        hs = [v for v in hs if v is not None]
        if len(hs) > 1:
            diffs = [abs(hs[i + 1] - hs[i]) for i in range(len(hs) - 1)]
            steps.append((max(diffs), sorted(diffs)[int(0.95 * (len(diffs) - 1))]))
    ps = polys(weld)
    comps, _, _ = measure.components(ps)
    summ = measure.summarize(ps, comps, WORLD)
    metrics = json.load(open(os.path.join(ROOT, "out", f"weld-s{seed}-metrics.json")))
    return dict(seed=seed, polylines=len(weld), components=summ["components"],
                largest_share=round(100 * summ["largest_share_len"], 2),
                graph_weak=metrics["WeakComponents"], graph_strong=metrics["StrongComponents"],
                lane_share=metrics["LargestWeakShare"], strong_share=metrics["LargestStrongShare"],
                cities=f'{metrics["CitiesInLargestStrong"]}/{metrics["Cities"]}',
                moved_groups=len(moved_groups), move_max=round(max([m["move"] for m in moved_groups] or [0]), 3),
                interior=interior_changed, left=left, added=added,
                groups=moved_groups, water=water_hits, bridges=bridge_hits, tunnels=tunnel_hits,
                pads=pad_hits, maxstep=round(max([x[0] for x in steps] or [0]), 3),
                p95step=round(max([x[1] for x in steps] or [0]), 3))

out = [analyze(s) for s in SEEDS]
json.dump(out, open(os.path.join(ROOT, "out", "analysis.json"), "w"), indent=1)
for a in out:
    print(a["seed"], "poly", a["polylines"], "meas", a["components"], a["largest_share"], "graph", a["graph_weak"], a["graph_strong"],
          a["lane_share"], a["strong_share"], a["cities"], "moved", a["moved_groups"], "max", a["move_max"],
          "interior", a["interior"], "left", a["left"], "added", len(a["added"]), "water", len(a["water"]),
          "bridge", len(a["bridges"]), "tunnel", len(a["tunnels"]), "pad", len(a["pads"]), "step", a["maxstep"], a["p95step"])
    for g in a["groups"]:
        print("  ", g["ids"], "move", round(g["move"], 2), "T", round(g["t_angle"], 1), "cont", None if g["continuation"] is None else round(g["continuation"], 1))

