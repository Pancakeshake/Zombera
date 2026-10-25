"""Section table for the glove pair: islands, radius and flat caps along its own long axis. READ-ONLY.

    blender -b clothes-fit\build27.blend --python AgentScripts\glove_sections.py
"""

import os
import sys

import bpy
import numpy
from mathutils import Vector


def adjacency(nverts, polygons):
    rows = [set() for _ in range(nverts)]
    for poly in polygons:
        for i, a in enumerate(poly):
            b = poly[(i + 1) % len(poly)]
            rows[a].add(b)
            rows[b].add(a)
    return [sorted(row) for row in rows]


def local_adjacency(indices, adj):
    where = {g: l for l, g in enumerate(indices)}
    return [[where[j] for j in adj[g] if j in where] for g in indices]


def components(indices, adj):
    wanted, seen, out = set(indices), set(), []
    for start in indices:
        if start in seen:
            continue
        stack, group = [start], []
        seen.add(start)
        while stack:
            i = stack.pop()
            group.append(i)
            for j in adj[i]:
                if j in wanted and j not in seen:
                    seen.add(j)
                    stack.append(j)
        out.append(group)
    return out


def pca_axis(points):
    arr = numpy.asarray([[p.x, p.y, p.z] for p in points])
    centre = arr.mean(axis=0)
    values, vectors = numpy.linalg.eigh(numpy.cov(arr - centre, rowvar=False))
    return Vector(vectors[:, int(numpy.argmax(values))]).normalized(), Vector(centre)


def main():
    src = bpy.data.objects["Swat Gloves"]
    raw = [src.matrix_world @ v.co for v in src.data.vertices]
    polys = [tuple(p.vertices) for p in src.data.polygons]
    adj = adjacency(len(raw), polys)

    edges = {}
    for poly in polys:
        for i in range(len(poly)):
            a, b = poly[i], poly[(i + 1) % len(poly)]
            edges[tuple(sorted((a, b)))] = edges.get(tuple(sorted((a, b))), 0) + 1
    print("TOPOLOGY verts=%d polys=%d edges=%d boundary_edges=%d nonmanifold=%d"
          % (len(raw), len(polys), len(edges), sum(1 for v in edges.values() if v == 1),
             sum(1 for v in edges.values() if v > 2)), flush=True)

    order = sorted(range(len(raw)), key=lambda i: raw[i].x)
    xs = [raw[i].x for i in order]
    gap, cut = 0.0, len(xs) // 2
    for i in range(1, len(xs)):
        if xs[i] - xs[i - 1] > gap:
            gap, cut = xs[i] - xs[i - 1], i
    clusters = [order[:cut], order[cut:]]
    clusters.sort(key=lambda idx: sum(raw[i].x for i in idx) / len(idx))
    print("SPLIT gap=%.4f sizes=%d/%d" % (gap, len(clusters[0]), len(clusters[1])), flush=True)

    for c, idx in enumerate(clusters):
        pts = [raw[i] for i in idx]
        local = local_adjacency(idx, adj)
        axis, centre = pca_axis(pts)
        lo, hi = min(p.dot(axis) for p in pts), max(p.dot(axis) for p in pts)
        print("CLUSTER %d n=%d axis=(%+.3f,%+.3f,%+.3f) span=%.2f..%.2f" % (c, len(pts), *axis, lo, hi), flush=True)
        for k in range(25):
            at = lo + (hi - lo) * k / 24.0
            band = (hi - lo) / 70.0
            sel = [i for i, p in enumerate(pts) if abs(p.dot(axis) - at) <= band]
            if not sel:
                continue
            radial = []
            for i in sel:
                rel = pts[i] - centre
                rel = rel - axis * rel.dot(axis)
                radial.append(rel.length)
            print("SEC %2d t=%.3f at=%+.3f islands=%d r_mean=%.4f r_max=%.4f n=%d"
                  % (k, k / 24.0, at, len(components(sel, local)),
                     sum(radial) / len(radial), max(radial), len(sel)), flush=True)
        flat = []
        for poly in polys:
            if not all(g in idx for g in poly):
                continue
            a, b, c0 = pts[idx.index(poly[0])], pts[idx.index(poly[1])], pts[idx.index(poly[2])]
            normal = (b - a).cross(c0 - a)
            if normal.length < 1e-12:
                continue
            normal.normalize()
            if abs(normal.dot(axis)) > 0.985:
                mid = sum((pts[idx.index(g)] for g in poly), Vector()) / len(poly)
                flat.append((mid.dot(axis), len(poly), mid))
        flat.sort()
        print("CAP_TABLE %d polygons nearly perpendicular to the axis (t from %.3f)" % (len(flat), lo), flush=True)
        for merged in merge_rows(flat):
            print("CAP_AT t=%+.3f faces=%d centre=(%+.3f,%+.3f,%+.3f)"
                  % (merged[0], merged[1], merged[2].x, merged[2].y, merged[2].z), flush=True)


def merge_rows(rows, tol=0.004):
    out = []
    for t, count, mid in rows:
        if out and abs(out[-1][0] - t) <= tol:
            last = out[-1]
            out[-1] = ((last[0] * last[1] + t * count) / (last[1] + count), last[1] + count,
                       (last[2] * last[1] + mid * count) / (last[1] + count))
        else:
            out.append([t, count, mid])
    return out


main()
