#!/usr/bin/env python3
"""RN-11 flush measure of record.

Checks a-g per highway-city join from captured product triangles (meshshim), real
TrafficLaneGraphBuilder lanes, ring-clipped real roads and landform heights.
"""
import csv, json, math, os, struct, sys
from collections import deque

CELL = 0.1
HALF = 15.0
N = int(2 * HALF / CELL)
TMP = r"A:\ZomberaTemp\flush"
ARMS = {"HEAD": "E29769D2DF2B688347D0C44FE7FD3F9D5BD30CB3C23390C782CAAF76BE21380F",
        "STACK": "5256244C01E96EE831157297EAD7C2C1B5AB2D1E2BB3F16D5A5BCAA6A11DE47C"}
SEEDS = [1, 2, 3, 7, 42]
SEAM_TOL = 0.05
SLIVER = 2.0
# RN-21: (b) sums every unpaved piece in the join, not just the nearest one.
# Pieces below B_PIECE m2 are ignored; the window half-width is 15 m, so every
# cell in it is within the 25 m join radius.
B_PIECE = 0.05
B_NEAR = 25.0
# RN-18: FLUSH_RULES=old restores the pre-RN-17 (f)/(d) rules for an A/B run.
OLD_RULES = os.environ.get("FLUSH_RULES", "").strip().lower() == "old"


def read_cap(arm, seed):
    with open(os.path.join(TMP, "captures", arm, "seed-%d.json" % seed)) as f:
        return json.load(f)


def nearest_city(city_segs, x, z):
    best = 1e18; bq = None; bt = None
    for ax, az, bx, bz in city_segs:
        dx, dz = bx - ax, bz - az
        L2 = dx * dx + dz * dz
        if L2 < 1e-12: continue
        t = max(0.0, min(1.0, ((x - ax) * dx + (z - az) * dz) / L2))
        qx, qz = ax + dx * t, az + dz * t
        d = (x - qx) ** 2 + (z - qz) ** 2
        if d < best:
            best = d; bq = (qx, qz); bt = (dx / math.sqrt(L2), dz / math.sqrt(L2))
    return math.sqrt(best), bq, bt


def point_in_tri(px, pz, a, b, c):
    d = (b[1] - c[1]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[1] - c[1])
    if abs(d) < 1e-12: return False
    w0 = ((b[1] - c[1]) * (px - c[0]) + (c[0] - b[0]) * (pz - c[1])) / d
    w1 = ((c[1] - a[1]) * (px - c[0]) + (a[0] - c[0]) * (pz - c[1])) / d
    return w0 >= -1e-6 and w1 >= -1e-6 and w0 + w1 <= 1 + 1e-6


def tri_y(a, b, c, px, pz):
    (x1, y1, z1), (x2, y2, z2), (x3, y3, z3) = a, b, c
    det = (z2 - z3) * (x1 - x3) + (x3 - x2) * (z1 - z3)
    if abs(det) < 1e-9: return (y1 + y2 + y3) / 3.0
    A = ((y1 - y3) * (z2 - z3) - (y2 - y3) * (z1 - z3)) / det
    B = ((y2 - y3) * (x1 - x3) - (y1 - y3) * (x2 - x3)) / det
    C = y1 - A * x1 - B * z1
    return A * px + B * pz + C


class Raster:
    def __init__(self, cx, cz):
        self.x0, self.z0 = cx - HALF, cz - HALF
        self.band = bytearray(N * N)
        self.asp = bytearray(N * N)
        self.fill = bytearray(N * N)
        self.y = [None] * (N * N)
        self.ya = [None] * (N * N)
        self.yf = [None] * (N * N)
        self.asp_id = [0] * (N * N)
        self.cur_obj = 0

    def gx(self, x): return int((x - self.x0) / CELL)
    def gz(self, z): return int((z - self.z0) / CELL)

    def tri(self, p0, p1, p2, target, surf=False):
        xs = [self.gx(p[0]) for p in (p0, p1, p2)]
        zs = [self.gz(p[2]) for p in (p0, p1, p2)]
        x0 = max(0, min(xs)); x1 = min(N - 1, max(xs))
        z0 = max(0, min(zs)); z1 = min(N - 1, max(zs))
        a = (p0[0], p0[2], p0[1]); b = (p1[0], p1[2], p1[1]); c = (p2[0], p2[2], p2[1])
        for gz in range(z0, z1 + 1):
            wz = self.z0 + (gz + 0.5) * CELL
            for gx in range(x0, x1 + 1):
                wx = self.x0 + (gx + 0.5) * CELL
                if point_in_tri(wx, wz, a, b, c):
                    i = gz * N + gx
                    target[i] = 1
                    if surf:
                        self.y[i] = tri_y(p0, p1, p2, wx, wz)
                        if target is self.asp:
                            self.ya[i] = self.y[i]; self.asp_id[i] = self.cur_obj
                        else:
                            self.yf[i] = self.y[i]

    def rect(self, ax, az, bx, bz, hw, target):
        dx, dz = bx - ax, bz - az
        L = math.hypot(dx, dz)
        if L < 1e-6: return
        nx, nz = -dz / L * hw, dx / L * hw
        q = [(ax + nx, 0, az + nz), (bx + nx, 0, bz + nz), (bx - nx, 0, bz - nz), (ax - nx, 0, az - nz)]
        self.tri(q[0], q[1], q[2], target)
        self.tri(q[0], q[2], q[3], target)


def lane_end(lane):
    """Arrival point of a directed lane.

    Lane points are stored in travel order for both directions: dir=0 starts at
    the downstream end and dir=1 starts at the upstream end, so the arrival
    point is always the last point.  Evidence: all 15,200 dir=1 lanes in the
    stored HEAD/STACK/FLUSH-cf97 captures have their successor's first point at
    p[-1] (distance 0.0 m) and never at p[0].
    """
    return lane["p"][-1]


def final_dir(rr, end):
    p = rr["p"]
    a, b = (p[-2], p[-1]) if end == "end" else (p[1], p[0])
    L = math.hypot(b[0] - a[0], b[1] - a[1])
    return ((b[0] - a[0]) / L, (b[1] - a[1]) / L) if L > 1e-9 else (1, 0)


def tangent_of_other(c, rid, x, z):
    """Nearest non-self road tangent, with its class and segment length."""
    best = (1e18, (1, 0), "", 0.0)
    for rr in c["roads"]:
        if rr["id"] == rid and rr["cls"] == "Highway":
            continue
        p = rr["p"]
        for i in range(len(p) - 1):
            d, q, t = nearest_city([(p[i][0], p[i][1], p[i + 1][0], p[i + 1][1])], x, z)
            seg_len = math.hypot(p[i + 1][0] - p[i][0], p[i + 1][1] - p[i][1])
            if d < best[0]:
                best = (d, t, rr["cls"], seg_len)
    return best


F_RADIUS = 30.0
F_MAX_STEPS = 3
FAR_DOT = 0.25
D_VERTEX_TOL = 1.0


def lane_dir(lane):
    p = lane["p"]
    if len(p) < 2:
        return None
    dx, dz = p[-1][0] - p[-2][0], p[-1][2] - p[-2][2]
    L = math.hypot(dx, dz)
    return (dx / L, dz / L) if L > 1e-9 else None


def lane_arrivals(c, rid, x, z):
    """Highway lanes whose arrival point (lane_end) is at the join."""
    ridx = {i for i, rr in enumerate(c["roads"]) if rr["cls"] == "Highway" and rr["id"] == rid}
    arr = []
    for l in c["lanes"]:
        if l["road"] not in ridx or not l["p"]:
            continue
        ep = lane_end(l)
        if math.hypot(ep[0] - x, ep[2] - z) <= F_RADIUS:
            arr.append(l)
    return arr


def lane_walk(c, lane):
    """Shortest successor path to another road, walking same-road lanes only.

    At most F_MAX_STEPS successor hops.  Every intermediate hop must stay on
    the arriving lane's road; the final hop must leave it.  A same-road U-turn
    is not a walk step.
    """
    road = lane["road"]
    q = deque([(lane["id"], [lane["id"]])])
    seen = {lane["id"]}
    while q:
        lid, path = q.popleft()
        if len(path) - 1 >= F_MAX_STEPS:
            continue
        cur = c["lanes"][lid]
        d0 = lane_dir(cur)
        for s in cur["succ"]:
            if not (0 <= s < len(c["lanes"])):
                continue
            sl = c["lanes"][s]
            if sl["road"] != road:
                return path + [s]
            if s in seen:
                continue
            d1 = lane_dir(sl)
            if d0 and d1 and d0[0] * d1[0] + d0[1] * d1[1] < -0.5:
                continue
            seen.add(s)
            q.append((s, path + [s]))
    return None


def lane_check(c, rid, x, z):
    """One (f) rule for every arm: arriving lanes only, 3-step same-road walk.

    Returns (status, walked, failed).  walked lists start:l1>l2>... for every
    lane that needed at least one same-road step; failed lists lane ids with no
    crossing within F_MAX_STEPS.
    """
    arr = lane_arrivals(c, rid, x, z)
    if not arr:
        return "other", [], []
    walked = []
    failed = []
    for l in arr:
        path = lane_walk(c, l)
        if path is None:
            failed.append(l["id"])
        elif len(path) > 2:
            walked.append("%d:%s" % (l["id"], ">".join(str(v) for v in path)))
    return ("fail" if failed else "pass"), walked, failed


def city_arms(roads, x, z, tol=D_VERTEX_TOL):
    """City-road directions leaving a vertex that coincides with the join."""
    arms = []
    for rr in roads:
        if rr["cls"] == "Highway":
            continue
        p = rr["p"]
        for i, q in enumerate(p):
            if math.hypot(q[0] - x, q[1] - z) > tol:
                continue
            for j in (i - 1, i + 1):
                if not (0 <= j < len(p)):
                    continue
                dx, dz = p[j][0] - q[0], p[j][1] - q[1]
                L = math.hypot(dx, dz)
                if L > 1e-9:
                    arms.append((dx / L, dz / L))
    return arms


def d_score_arms(hx, hz, arms):
    """Criteria (d): score arms on the highway's own side, skip far through arms.

    An arm with a positive dot against the highway approach points on past the
    junction, away from the highway; it is the road continuing across and is
    not scored.  Its angle is reported as the through angle.  Every remaining
    arm is scored and the worst (minimum) angle decides.
    """
    scored = []
    far = []
    for ax, az in arms:
        dot = ax * hx + az * hz
        ang = math.degrees(math.acos(min(1.0, abs(dot))))
        if dot > FAR_DOT:
            far.append(ang)
        else:
            scored.append(ang)
    return (min(scored) if scored else None,
            min(far) if far else None, len(far), len(scored))


def pass_d_arms(hx, hz, arms):
    """(d) verdict from a junction's arms: worst own-side arm must reach 30 deg."""
    dang, _, _, _ = d_score_arms(hx, hz, arms)
    return pass_d(dang)


def join_d(c, city_segs, rid, x, z, end):
    """(d) for a join: far-side arms skipped, near-side arms scored."""
    rr = next((q for q in c["roads"] if q["cls"] == "Highway" and q["id"] == rid), None)
    through = None
    nfar = 0
    if rr is not None and len(rr["p"]) >= 2:
        hx, hz = final_dir(rr, end)
        arms = city_arms(c["roads"], x, z)
        if arms:
            dang, through, nfar, _ = d_score_arms(hx, hz, arms)
            if dang is not None:
                return dang, through, nfar
    # fallback: no junction-vertex arms, use the nearest city tangent
    best = (1e18, (1, 0))
    for (ax, az, bx, bz) in city_segs:
        dd, q, t = nearest_city([(ax, az, bx, bz)], x, z)
        if dd < best[0]:
            best = (dd, t)
    if best[0] > 1e17 or rr is None:
        return None, through, nfar
    hx, hz = final_dir(rr, end)
    ang = math.degrees(math.acos(min(1.0, abs(hx * best[1][0] + hz * best[1][1]))))
    return ang, through, nfar


def pass_d_through(turn, carrier, seg_len):
    """Through-road exception: on a carrier's long segment, turn <= 30 deg."""
    return carrier == "Highway" and turn is not None and turn <= 30.0 and seg_len >= 10.0


def lane_check_old(c, road_ids, x, z):
    """Pre-RN-17 (f): lane endpoint near the join, one direct successor hop.

    The old expression picks p[0] for dir=1.  A lane whose chosen endpoint is
    within 30 m must have a successor on another road; there is no walk.
    """
    ridx = {i for i, rr in enumerate(c["roads"])
            if rr["cls"] == "Highway" and rr["id"] in road_ids}
    failed = []
    for l in c["lanes"]:
        if l["road"] not in ridx or not l["p"]:
            continue
        if min(math.hypot(l["p"][0][0] - x, l["p"][0][2] - z),
               math.hypot(l["p"][-1][0] - x, l["p"][-1][2] - z)) >= F_RADIUS:
            continue
        good = False
        for s in l["succ"]:
            sl = c["lanes"][s] if s < len(c["lanes"]) else None
            if sl is None:
                continue
            if sl["road"] != l["road"]:
                good = True
                break
        if not good:
            failed.append(l["id"])
    return ("fail" if failed else "pass"), [], failed


def join_d_old(grp, byid, cdir):
    """Pre-RN-17 (d): angle to the nearest city tangent, no far-side skip."""
    hw = byid.get(grp[0]["road"])
    if hw is None or len(hw["p"]) < 2:
        return None, None, 0
    pp = hw["p"]
    ax, az = pp[-2] if grp[0]["end"] == "end" else pp[1]
    bx, bz = pp[-1] if grp[0]["end"] == "end" else pp[0]
    L = math.hypot(bx - ax, bz - az)
    if L <= 1e-9:
        return None, None, 0
    hx, hz = (bx - ax) / L, (bz - az) / L
    dang = math.degrees(math.acos(min(1.0, abs(hx * cdir[0] + hz * cdir[1]))))
    return dang, None, 0


def group_ends(roads):
    ends = []
    for r in roads:
        if r["cls"] != "Highway" or len(r["p"]) < 2: continue
        ends.append({"road": r["id"], "end": "start", "p": tuple(r["p"][0])})
        ends.append({"road": r["id"], "end": "end", "p": tuple(r["p"][-1])})
    parent = list(range(len(ends)))

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]; i = parent[i]
        return i

    for i in range(len(ends)):
        for j in range(i + 1, len(ends)):
            if math.hypot(ends[i]["p"][0] - ends[j]["p"][0], ends[i]["p"][1] - ends[j]["p"][1]) < 0.5:
                a, b = find(i), find(j)
                if a != b: parent[b] = a
    groups = {}
    for i, e in enumerate(ends):
        groups.setdefault(find(i), []).append(e)
    return list(groups.values())


def evaluate_group(grp, roads, city_segs, cap, build, terr):
    xs = [e["p"][0] for e in grp]; zs = [e["p"][1] for e in grp]
    cx, cz = sum(xs) / len(xs), sum(zs) / len(zs)
    dist, q, city_dir = nearest_city(city_segs, cx, cz)
    r = Raster(cx, cz)
    band2 = bytearray(N * N)
    objs = cap[build]
    for road in roads:
        hw = max(1.0, road["w"]) * 0.5 - 0.15
        hw2 = max(1.0, road["w"]) * 0.5
        p = road["p"]
        for i in range(len(p) - 1):
            r.rect(p[i][0], p[i][1], p[i + 1][0], p[i + 1][1], hw, r.band)
            r.rect(p[i][0], p[i][1], p[i + 1][0], p[i + 1][1], hw2, band2)
    for oi, o in enumerate(objs):
        folder = o["folder"]
        if folder not in ("Asphalt", "Junctions"): continue
        v = o["v"]; t = o["t"]
        target = r.asp if folder == "Asphalt" else r.fill
        r.cur_obj = oi + 1
        for i in range(0, len(t), 3):
            p0 = v[t[i]]; p1 = v[t[i + 1]]; p2 = v[t[i + 2]]
            if max(p0[0], p1[0], p2[0]) < r.x0 - 1 or min(p0[0], p1[0], p2[0]) > r.x0 + 2 * HALF + 1: continue
            if max(p0[2], p1[2], p2[2]) < r.z0 - 1 or min(p0[2], p1[2], p2[2]) > r.z0 + 2 * HALF + 1: continue
            r.tri(p0, p1, p2, target, surf=True)
    paved = bytearray(N * N)
    for i in range(N * N):
        if r.asp[i] or r.fill[i]: paved[i] = 1
    unc = bytearray(N * N)
    for i in range(N * N):
        if r.band[i] and not paved[i]: unc[i] = 1
    seen = bytearray(N * N); comps = []
    jgx, jgz = r.gx(cx), r.gz(cz)
    for i in range(N * N):
        if not unc[i] or seen[i]: continue
        qq = deque([i]); seen[i] = 1; cells = []
        while qq:
            j = qq.popleft(); cells.append(j)
            gx, gz = j % N, j // N
            for nx, nz in ((gx - 1, gz), (gx + 1, gz), (gx, gz - 1), (gx, gz + 1)):
                if 0 <= nx < N and 0 <= nz < N:
                    k = nz * N + nx
                    if unc[k] and not seen[k]: seen[k] = 1; qq.append(k)
        area = len(cells) * CELL * CELL
        if area < B_PIECE: continue
        dd = min(((j % N - jgx) ** 2 + (j // N - jgz) ** 2) for j in cells) ** 0.5
        comps.append((dd, area, cells))
    # Old (b): the nearest piece only.  New (b): every piece in the join.
    nearest = None; bestd = 1e9
    for dd, area, cells in comps:
        if dd < bestd:
            bestd = dd; nearest = (area, cells)
    sel = [(a, cells) for _, a, cells in comps] if not OLD_RULES else \
          ([(nearest[0], nearest[1])] if nearest else [])
    area = float(sum(a for a, _ in sel))
    nearest_area = nearest[0] if nearest else 0.0
    hole = bytearray(N * N)
    for _, cells in sel:
        for j in cells: hole[j] = 1
    # b_unset: the same area on the un-inset band (gaps.py's all_band_m2).
    unset_area = sum(1 for i in range(N * N) if band2[i] and not paved[i]) * CELL * CELL
    lane_center = []; lane_car = []
    for lane in cap["lanes"]:
        P = lane["p"]
        if not P: continue
        lxs = [q[0] for q in P]; lzs = [q[2] for q in P]
        if max(lxs) < r.x0 - 2 or min(lxs) > r.x0 + 2 * HALF + 2 or max(lzs) < r.z0 - 2 or min(lzs) > r.z0 + 2 * HALF + 2:
            continue
        clen = 0.0; carlen = 0.0
        for i in range(len(P) - 1):
            ax, az = P[i][0], P[i][2]; bx, bz = P[i + 1][0], P[i + 1][2]
            L = math.hypot(bx - ax, bz - az)
            if L < 1e-6: continue
            n = max(1, int(L / 0.5))
            for s in range(n):
                t = s / n; x = ax + (bx - ax) * t; z = az + (bz - az) * t
                gx, gz = int((x - r.x0) / CELL), int((z - r.z0) / CELL)
                inside = 0 <= gx < N and 0 <= gz < N and hole[gz * N + gx]
                if inside: clen += L / n
                hit = inside
                if not hit:
                    nx, nz = -(bz - az) / L, (bx - ax) / L
                    for off in (-1.0, -0.5, 0.5, 1.0):
                        hx = int((x + nx * off - r.x0) / CELL); hz = int((z + nz * off - r.z0) / CELL)
                        if 0 <= hx < N and 0 <= hz < N and hole[hz * N + hx]: hit = True; break
                if hit: carlen += L / n
        if clen > 0.2: lane_center.append(lane["id"])
        if carlen > 0.2: lane_car.append(lane["id"])
    aa = []; af = []
    # asphalt-to-fill: captured asphalt surface vs captured fill surface at the same cell
    for i in range(N * N):
        if r.ya[i] is not None and r.yf[i] is not None:
            d = abs(r.ya[i] - r.yf[i])
            if d > 1e-9: af.append(d)
    # asphalt-to-asphalt: adjacent cells owned by different captured asphalt objects
    for gz in range(1, N - 1):
        for gx in range(1, N - 1):
            i = gz * N + gx
            if r.ya[i] is None: continue
            for j in (i + 1, i + N):
                if r.ya[j] is None: continue
                if r.asp_id[j] == r.asp_id[i]: continue
                d = abs(r.ya[i] - r.ya[j])
                if d > 1e-9: aa.append(d)

    def med(v): return sorted(v)[len(v) // 2] if v else None

    city = None; cd = 1e9
    for rr in roads:
        if rr["cls"] == "Highway": continue
        segs = [(rr["p"][i][0], rr["p"][i][1], rr["p"][i + 1][0], rr["p"][i + 1][1]) for i in range(len(rr["p"]) - 1)]
        d = nearest_city(segs, cx, cz)[0]
        if d < cd: cd = d; city = rr
    e_len = 0.0
    if city:
        near_hw = []
        for road in roads:
            if road["cls"] != "Highway": continue
            pp = road["p"]
            segs = [(pp[m][0], pp[m][1], pp[m + 1][0], pp[m + 1][1]) for m in range(len(pp) - 1)]
            if nearest_city(segs, cx, cz)[0] < 40.0:
                near_hw.append((road["w"] * 0.5, segs))
        p = city["p"]
        for i in range(len(p) - 1):
            ax, az = p[i]; bx, bz = p[i + 1]
            L = math.hypot(bx - ax, bz - az); n = max(1, int(L / 0.5))
            for s in range(n):
                t = s / n; x = ax + (bx - ax) * t; z = az + (bz - az) * t
                gx, gz = int((x - r.x0) / CELL), int((z - r.z0) / CELL)
                if not (0 <= gx < N and 0 <= gz < N): continue
                k = gz * N + gx
                if not r.asp[k] or r.fill[k]: continue
                for hw, segs in near_hw:
                    if nearest_city(segs, x, z)[0] <= hw:
                        e_len += L / n; break
    hw_road = next((rr for rr in roads if rr["cls"] == "Highway" and rr["id"] == grp[0]["road"]), None)
    g_delta = None; g_grade = None; steps = 0
    if hw_road:
        p = hw_road["p"]
        seq = list(reversed(p)) if grp[0]["end"] == "start" else p
        pts = []
        for i in range(len(seq) - 1):
            ax, az = seq[i]; bx, bz = seq[i + 1]
            L = math.hypot(bx - ax, bz - az); n = max(1, int(L))
            for s in range(n):
                t = s / n; pts.append((ax + (bx - ax) * t, az + (bz - az) * t))
        pts.append(tuple(seq[-1])); pts = pts[-60:]
        ys = []
        for (x, z) in pts:
            gx, gz = int((x - r.x0) / CELL), int((z - r.z0) / CELL)
            y = r.y[gz * N + gx] if 0 <= gx < N and 0 <= gz < N else None
            if y is None:
                bestv = None; bd = 1e9
                for o in objs:
                    if o["folder"] != "Asphalt": continue
                    for v in o["v"]:
                        d = (v[0] - x) ** 2 + (v[2] - z) ** 2
                        if d < bd: bd = d; bestv = v[1]
                y = bestv
            ys.append(y)
        deltas = [(y - terr(x, z)) for (x, z), y in zip(pts, ys) if y is not None]
        if deltas: g_delta = max(abs(d) for d in deltas)
        grades = []
        for i in range(1, len(ys)):
            if ys[i] is None or ys[i - 1] is None: continue
            dz = math.hypot(pts[i][0] - pts[i - 1][0], pts[i][1] - pts[i - 1][1])
            if dz < 1e-6: continue
            dy = ys[i] - ys[i - 1]
            if abs(dy) > 5.0: steps += 1
            else: grades.append(abs(dy / dz))
        if grades: g_grade = max(grades)
    return {"x": cx, "z": cz, "dist": dist, "area": area, "nearest": nearest_area,
            "unset": unset_area, "pieces": len(sel),
            "lane_center": lane_center,
            "lane_car": lane_car, "aa_max": max(aa) if aa else None, "aa_med": med(aa),
            "af_max": max(af) if af else None, "af_med": med(af), "e_len": e_len,
            "g_delta": g_delta, "g_grade": g_grade, "g_steps": steps}


def make_terrain(seed):
    path = r"A:\Zombera\artifacts\offline-world\chain\seed-%d\landform-heights-post-tunnels.f32" % seed
    data = open(path, "rb").read()
    n = len(data) // 4
    side = int(math.sqrt(n))
    h = struct.unpack("<%df" % n, data)

    def s(x, z):
        fx = x / 15.0 - 0.5; fz = z / 15.0 - 0.5
        x0 = math.floor(fx); z0 = math.floor(fz)
        tx = fx - x0; tz = fz - z0

        def at(gx, gz):
            gx = min(max(gx, 0), side - 1); gz = min(max(gz, 0), side - 1)
            return h[gz * side + gx]
        return (at(x0, z0) * (1 - tx) + at(x0 + 1, z0) * tx) * (1 - tz) + \
               (at(x0, z0 + 1) * (1 - tx) + at(x0 + 1, z0 + 1) * tx) * tz
    return s


def pass_a(d): return d <= 0.5
def sum_pieces(areas): return sum(a for a in areas if a >= B_PIECE)
def pass_b(area, lc, lcar):
    if OLD_RULES:
        return area < 1.0 or (area < SLIVER and not lc)
    return area < 1.0 or (area < SLIVER and not lc and not lcar)
def pass_c(mx): return mx is None or mx <= 0.02
def pass_d(a): return a is not None and a >= 30.0
def pass_e(v): return v < 2.0
def pass_f(ok): return ok
def pass_g(delta, grade, head_delta, head_grade):
    if grade is None: return True
    if delta is not None and head_delta is not None and delta > head_delta + 0.15: return False
    limit = 0.125 if (head_grade is None or head_grade < 0.125) else head_grade
    return grade <= limit + 1e-9


def main():
    out_dir = sys.argv[1]
    only_arm = sys.argv[2].upper() if len(sys.argv) > 2 else ""
    only_seed = int(sys.argv[3]) if len(sys.argv) > 3 else 0
    os.makedirs(out_dir, exist_ok=True)
    rows = []
    noncarrier = []
    head_g = {}
    hgpath = os.environ.get("FLUSH_HEADG")
    if hgpath and os.path.exists(hgpath):
        for r in csv.DictReader(open(hgpath)):
            if r["arm"] == "HEAD" and r["build"] == "main":
                gd = float(r["g_delta"]) if r["g_delta"] else None
                gg = float(r["g_grade"]) if r["g_grade"] else None
                head_g[(int(r["seed"]), r["road"], r["end"])] = (gd, gg)
    arms = [only_arm] if only_arm else ["HEAD", "STACK"]
    for arm in arms:
        pass
        for seed in SEEDS:
            if only_seed and seed != only_seed: continue
            cap = read_cap(arm, seed)
            roads = cap["roads"]
            terr = make_terrain(seed)
            city_segs = []
            for rr in roads:
                if rr["cls"] == "Highway": continue
                p = rr["p"]
                for i in range(len(p) - 1):
                    city_segs.append((p[i][0], p[i][1], p[i + 1][0], p[i + 1][1]))
            byid = {rr["id"]: rr for rr in roads if rr["cls"] == "Highway"}
            for grp in group_ends(roads):
                labels = "+".join(str(e["road"]) for e in grp)
                endlabel = "weld" if len(grp) > 1 else grp[0]["end"]
                gx = sum(e["p"][0] for e in grp) / len(grp)
                gz = sum(e["p"][1] for e in grp) / len(grp)
                dist, q, cdir = nearest_city(city_segs, gx, gz)
                limit = 2.0
                if dist > limit:
                    rows.append({"arm": arm, "seed": seed, "road": labels, "end": endlabel,
                                 "build": "main", "x": round(gx, 2), "z": round(gz, 2),
                                 "a_m": round(dist, 2), "a": "other", "b_m2": "", "b": "other",
                                 "c_aa_max": "", "c_af_max": "", "c": "other", "d_deg": "", "d": "other",
                                 "d_through_deg": "", "d_far_skipped": 0,
                                 "e_m": "", "e": "other", "f": "other", "f_walked": "", "f_failed": "", "g": "other",
                                 "verdict": "other", "reason": "highway-highway weld/end, not a city join (nearest city %.1f m)" % dist})
                    if os.environ.get("FLUSH_ALLENDS") and len(grp) == 1:
                        noncarrier.append((arm, seed, grp[0]["road"], grp[0]["end"], gx, gz,
                                           dist, cap, roads, city_segs, terr))
                    continue
                if OLD_RULES:
                    dang, d_through, d_far = join_d_old(grp, byid, cdir)
                    road_ids = [e["road"] for e in grp]
                else:
                    dang, d_through, d_far = join_d(cap, city_segs, grp[0]["road"],
                                                    gx, gz, grp[0]["end"])
                for build in ("main", "rebuild"):
                    m = evaluate_group(grp, roads, city_segs, cap, build, terr)
                    if OLD_RULES:
                        fval, f_walked, f_failed = lane_check_old(
                            cap, road_ids, round(m["x"], 2), round(m["z"], 2))
                    else:
                        fval, f_walked, f_failed = lane_check(
                            cap, grp[0]["road"], round(m["x"], 2), round(m["z"], 2))
                    key = (seed, labels, endlabel)
                    hd = head_g.get(key, (None, None)) if arm == "STACK" else (None, None)
                    gpass = pass_g(m["g_delta"], m["g_grade"], hd[0], hd[1])
                    if arm == "HEAD" and build == "main":
                        head_g[key] = (m["g_delta"], m["g_grade"])
                    bpass = pass_b(m["area"], m["lane_center"], m["lane_car"])
                    cpass = pass_c(m["aa_max"]) and pass_c(m["af_max"])
                    verdict = "pass" if (pass_a(m["dist"]) and bpass and cpass and pass_d(dang)
                                         and pass_e(m["e_len"]) and pass_f(fval == "pass") and gpass) else "fail"
                    rows.append({
                        "arm": arm, "seed": seed, "road": labels, "end": endlabel,
                        "build": build, "x": round(m["x"], 2), "z": round(m["z"], 2),
                        "a_m": round(m["dist"], 2), "a": "pass" if pass_a(m["dist"]) else "fail",
                        "b_m2": round(m["area"], 2), "b": "pass" if bpass else "fail",
                        "b_nearest_m2": round(m["nearest"], 2),
                        "b_unset_m2": round(m["unset"], 2), "b_pieces": m["pieces"],
                        "b_kind": "mesh", "b_lanes": len(m["lane_center"]), "b_car": len(m["lane_car"]),
                        "c_aa_max": "" if m["aa_max"] is None else round(m["aa_max"], 3),
                        "c_af_max": "" if m["af_max"] is None else round(m["af_max"], 3),
                        "c_med": "" if m["aa_med"] is None else round(m["aa_med"], 3),
                        "c": "pass" if cpass else "fail",
                        "d_deg": "" if dang is None else round(dang, 2),
                        "d": "pass" if pass_d(dang) else "fail",
                        "d_through_deg": "" if d_through is None else round(d_through, 2),
                        "d_far_skipped": d_far,
                        "e_m": round(m["e_len"], 2), "e": "pass" if pass_e(m["e_len"]) else "fail",
                        "f": fval,
                        "f_walked": ";".join(f_walked),
                        "f_failed": ";".join(str(v) for v in f_failed),
                        "g_delta": "" if m["g_delta"] is None else round(m["g_delta"], 3),
                        "g_grade": "" if m["g_grade"] is None else round(m["g_grade"], 4),
                        "g_steps": m["g_steps"],
                        "g": "pass" if gpass else "fail",
                        "verdict": verdict, "reason": "",
                    })
    # Criteria (d): non-carrier ends are judged against the nearest other
    # highway/city polyline (the carrier's final piece), not the city centreline.
    # They are added after the city joins, as their own rows, when FLUSH_ALLENDS
    # is set.  The "other" row above is retained so no skipped end is hidden.
    for arm, seed, rid, end, gx, gz, dist, cap, roads, city_segs, terr in noncarrier:
        rr = next((q for q in cap["roads"] if q["cls"] == "Highway" and q["id"] == rid), None)
        if rr is None:
            continue
        x, z = (rr["p"][0] if end == "start" else rr["p"][-1])
        if OLD_RULES:
            fval, f_walked, f_failed = lane_check_old(cap, [rid], round(x, 2), round(z, 2))
        else:
            fval, f_walked, f_failed = lane_check(cap, rid, x, z)
        hx, hz = final_dir(rr, end)
        cd, ct, ccls, clen = tangent_of_other(cap, rid, x, z)
        dang = math.degrees(math.acos(min(1.0, abs(hx * ct[0] + hz * ct[1]))))
        through = pass_d_through(dang, ccls, clen) if not OLD_RULES else False
        d_ok = pass_d(dang) or through
        d_through = dang if through else None
        for build in ("main", "rebuild"):
            mm = evaluate_group([{"road": rid, "end": end, "p": (x, z)}],
                                cap["roads"], city_segs, cap, build, terr)
            bpass = pass_b(mm["area"], mm["lane_center"], mm["lane_car"])
            cpass = pass_c(mm["aa_max"]) and pass_c(mm["af_max"])
            row = {"arm": arm, "seed": seed, "road": str(rid), "end": end, "build": build,
                   "x": round(x, 2), "z": round(z, 2),
                   "a_m": round(dist, 2), "a": "n/a",
                   "b_m2": round(mm["area"], 2), "b": "pass" if bpass else "fail",
                   "b_nearest_m2": round(mm["nearest"], 2),
                   "b_unset_m2": round(mm["unset"], 2), "b_pieces": mm["pieces"],
                   "b_kind": "mesh", "b_lanes": len(mm["lane_center"]), "b_car": len(mm["lane_car"]),
                   "c_aa_max": "" if mm["aa_max"] is None else round(mm["aa_max"], 3),
                   "c_af_max": "" if mm["af_max"] is None else round(mm["af_max"], 3),
                   "c_med": "", "c": "pass" if cpass else "fail",
                   "d_deg": round(dang, 2), "d": "pass" if d_ok else "fail",
                   "d_through_deg": "" if d_through is None else round(d_through, 2),
                   "d_far_skipped": 0,
                   "e_m": round(mm["e_len"], 2), "e": "pass" if pass_e(mm["e_len"]) else "fail",
                   "f": fval, "f_walked": ";".join(f_walked),
                   "f_failed": ";".join(str(v) for v in f_failed),
                   "g_delta": "" if mm["g_delta"] is None else round(mm["g_delta"], 3),
                   "g_grade": "" if mm["g_grade"] is None else round(mm["g_grade"], 4),
                   "g_steps": mm["g_steps"],
                   "g": "pass" if pass_g(mm["g_delta"], mm["g_grade"], None, None) else "fail",
                   "verdict": "", "reason": "non-carrier end on the carrier bend (no junction record or fill)"}
            row["verdict"] = "pass" if all(row[c] == "pass" for c in "bcdefg") else "fail"
            rows.append(row)
    cols = ["arm", "seed", "road", "end", "build", "x", "z", "a_m", "a", "b_m2",
            "b_nearest_m2", "b_unset_m2", "b_pieces", "b", "b_kind",
            "b_lanes", "b_car", "c_aa_max", "c_af_max", "c_med", "c", "d_deg", "d",
            "d_through_deg", "d_far_skipped", "e_m", "e",
            "f", "f_walked", "f_failed", "g_delta", "g_grade", "g_steps", "g", "verdict", "reason"]
    with open(os.path.join(out_dir, "joins.csv"), "w", newline="") as f:
        w = csv.DictWriter(f, fieldnames=cols)
        w.writeheader()
        for r in rows:
            w.writerow({k: r.get(k, "") for k in cols})
    print("rows", len(rows))
    for arm in ("HEAD", "STACK"):
        if only_arm and arm != only_arm: continue
        for seed in SEEDS:
            if only_seed and seed != only_seed: continue
            for build in ("main", "rebuild"):
                sub = [r for r in rows if r["arm"] == arm and r["seed"] == seed and r["build"] == build]
                j = [r for r in sub if r["verdict"] != "other"]
                print(arm, seed, build, "joins", len(j),
                      "pass", sum(1 for r in j if r["verdict"] == "pass"),
                      "fail", sum(1 for r in j if r["verdict"] == "fail"),
                      "other", sum(1 for r in sub if r["verdict"] == "other"))


if __name__ == "__main__":
    main()
