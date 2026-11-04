"""RN-19 junction-fill outline comparison and fill-spread measurement.

Pure Python; captures are the flush meshshim JSONs.
"""
import json
import math
import os
import sys
from collections import defaultdict

CAP = r"A:\ZomberaTemp\flush\captures"
SEEDS = [1, 2, 3, 7, 42]


def load(arm, seed):
    with open(os.path.join(CAP, arm, "seed-%d.json" % seed)) as f:
        return json.load(f)


def junction_mesh(cap, build):
    verts = []
    tris = []
    for o in cap[build]:
        if o["folder"] != "Junctions":
            continue
        base = len(verts)
        verts.extend(o["v"])
        t = o["t"]
        tris.extend([base + i for i in t])
    return verts, tris


def components(verts, tris):
    key = {}
    ids = []
    for p in verts:
        k = (round(p[0], 4), round(p[1], 4), round(p[2], 4))
        if k not in key:
            key[k] = len(key)
        ids.append(key[k])
    n = len(key)
    wpos = {v: k for k, v in key.items()}
    par = list(range(n))

    def find(x):
        while par[x] != x:
            par[x] = par[par[x]]
            x = par[x]
        return x

    def uni(a, b):
        ra, rb = find(a), find(b)
        if ra != rb:
            par[ra] = rb

    for i in range(0, len(tris), 3):
        a, b, c = ids[tris[i]], ids[tris[i + 1]], ids[tris[i + 2]]
        uni(a, b)
        uni(b, c)
    groups = defaultdict(list)
    for i in range(0, len(tris), 3):
        groups[find(ids[tris[i]])].append(i)
    out = []
    for root, tri_idx in groups.items():
        vids = set()
        area = 0.0
        for i in tri_idx:
            a, b, c = ids[tris[i]], ids[tris[i + 1]], ids[tris[i + 2]]
            vids.add(a)
            vids.add(b)
            vids.add(c)
            pa, pb, pc = verts[tris[i]], verts[tris[i + 1]], verts[tris[i + 2]]
            area += abs((pb[0] - pa[0]) * (pc[2] - pa[2]) -
                        (pc[0] - pa[0]) * (pb[2] - pa[2])) * 0.5
        # boundary edges (count == 1)
        edges = defaultdict(int)
        for i in tri_idx:
            e = [ids[tris[i]], ids[tris[i + 1]], ids[tris[i + 2]], ids[tris[i]]]
            for j in range(3):
                a, b = e[j], e[j + 1]
                edges[(a, b) if a < b else (b, a)] += 1
        bnd = set()
        for (a, b), cnt in edges.items():
            if cnt == 1:
                bnd.add(a)
                bnd.add(b)
        pts = [wpos[vid] for vid in bnd]
        tri_pts = []
        for i in tri_idx:
            tri_pts.append(wpos[ids[tris[i]]])
            tri_pts.append(wpos[ids[tris[i + 1]]])
            tri_pts.append(wpos[ids[tris[i + 2]]])
        # centroid = area-weighted triangle centroid
        sx = sz = sa = 0.0
        for i in tri_idx:
            pa, pb, pc = verts[tris[i]], verts[tris[i + 1]], verts[tris[i + 2]]
            ar = abs((pb[0] - pa[0]) * (pc[2] - pa[2]) -
                     (pc[0] - pa[0]) * (pb[2] - pa[2])) * 0.5
            sx += ar * (pa[0] + pb[0] + pc[0]) / 3.0
            sz += ar * (pa[2] + pb[2] + pc[2]) / 3.0
            sa += ar
        cx = sx / sa if sa else 0.0
        cz = sz / sa if sa else 0.0
        out.append(dict(area=area, cx=cx, cz=cz, pts=pts,
                        nverts=len(bnd), ntri=len(tri_idx),
                        tri_idx=tri_idx, vids=vids, tri_pts=tri_pts))
    return out, key, ids, verts, tris


def max_nn(a, b):
    """symmetric max nearest-boundary-vertex distance"""
    worst = 0.0
    for p in a:
        d = min((p[0] - q[0]) ** 2 + (p[2] - q[2]) ** 2 for q in b) ** 0.5
        if d > worst:
            worst = d
    for p in b:
        d = min((p[0] - q[0]) ** 2 + (p[2] - q[2]) ** 2 for q in a) ** 0.5
        if d > worst:
            worst = d
    return worst


def match(base, other, tol_area=6.0):
    """greedy mutual-nearest match by centroid; returns list (i,j,dist)"""
    pairs = []
    for i, a in enumerate(base):
        best = None
        for j, b in enumerate(other):
            d = math.hypot(a["cx"] - b["cx"], a["cz"] - b["cz"])
            if d <= tol_area and (best is None or d < best[0]):
                best = (d, j)
        if best:
            pairs.append((i, best[1], best[0]))
    used_b = set()
    used_a = set()
    out = []
    for i, j, d in sorted(pairs, key=lambda t: t[2]):
        if i in used_a or j in used_b:
            continue
        used_a.add(i)
        used_b.add(j)
        out.append((i, j, d))
    return out, used_a, used_b


def fill_area_raster(comp, roads, cell=0.1):
    """area of comp outside union of bands of roads whose band meets comp"""
    cv = comp["pts"]
    # raster bbox of comp
    xs = [p[0] for p in cv]
    zs = [p[2] for p in cv]
    x0, x1 = min(xs) - 0.2, max(xs) + 0.2
    z0, z1 = min(zs) - 0.2, max(zs) + 0.2
    nx = max(1, int(math.ceil((x1 - x0) / cell)))
    nz = max(1, int(math.ceil((z1 - z0) / cell)))
    fill = bytearray(nx * nz)
    band = bytearray(nx * nz)

    def tri_test(px, pz, a, b, c):
        d = (b[2] - c[2]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[2] - c[2])
        if abs(d) < 1e-12:
            return False
        l1 = ((b[2] - c[2]) * (px - c[0]) + (c[0] - b[0]) * (pz - c[2])) / d
        l2 = ((c[2] - a[2]) * (px - c[0]) + (a[0] - c[0]) * (pz - c[2])) / d
        l3 = 1.0 - l1 - l2
        return l1 >= 0 and l2 >= 0 and l3 >= 0

    def raster_tri(t, target):
        a, b, c = t
        tx0 = min(a[0], b[0], c[0])
        tx1 = max(a[0], b[0], c[0])
        tz0 = min(a[2], b[2], c[2])
        tz1 = max(a[2], b[2], c[2])
        ia = max(0, int((tx0 - x0) / cell))
        ib = min(nx - 1, int((tx1 - x0) / cell))
        ja = max(0, int((tz0 - z0) / cell))
        jb = min(nz - 1, int((tz1 - z0) / cell))
        for j in range(ja, jb + 1):
            pz = z0 + (j + 0.5) * cell
            for i in range(ia, ib + 1):
                px = x0 + (i + 0.5) * cell
                if tri_test(px, pz, a, b, c):
                    target[j * nx + i] = 1

    # comp triangles
    tv = comp["tri_pts"]
    for ti in range(0, len(tv), 3):
        raster_tri((tv[ti], tv[ti + 1], tv[ti + 2]), fill)
    # roads meeting: sampled centreline inside the fill, or within w/2+0.5 of a
    # boundary vertex (a road that ends on the fill edge)
    meet = []
    for r in roads:
        w = float(r.get("w", r.get("width", 0))) or 0.0
        half = max(1.0, w) * 0.5
        hit = False
        for k in range(len(r["p"]) - 1):
            ax, az = r["p"][k]
            bx, bz = r["p"][k + 1]
            dx, dz = bx - ax, bz - az
            L = math.hypot(dx, dz)
            n = max(1, int(L / 0.5))
            for s in range(n + 1):
                px = ax + dx * s / n
                pz = az + dz * s / n
                ix = int((px - x0) / cell)
                iz = int((pz - z0) / cell)
                if 0 <= ix < nx and 0 <= iz < nz and fill[iz * nx + ix]:
                    hit = True
                    break
                if any(math.hypot(px - p[0], pz - p[2]) <= half + 0.5 for p in cv):
                    hit = True
                    break
            if hit:
                break
        if hit:
            meet.append(r)
    # band quads
    for r in meet:
        half = max(1.0, float(r.get("w", r.get("width", 0))) or 0.0) * 0.5
        P = r["p"]
        for k in range(len(P) - 1):
            ax, az = P[k]
            bx, bz = P[k + 1]
            dx, dz = bx - ax, bz - az
            L = math.hypot(dx, dz)
            if L < 1e-9:
                continue
            nxv, nzv = -dz / L * half, dx / L * half
            q = [(ax + nxv, 0, az + nzv), (bx + nxv, 0, bz + nzv),
                 (bx - nxv, 0, bz - nzv), (ax - nxv, 0, az - nzv)]
            raster_tri((q[0], q[1], q[2]), band)
            raster_tri((q[0], q[2], q[3]), band)
    nf = sum(fill)
    nb = 0
    for i in range(nx * nz):
        if fill[i] and not band[i]:
            nb += 1
    ca = cell * cell
    return dict(total=nf * ca, beyond=nb * ca,
                roads=sorted(set(int(r["id"]) for r in meet)))
