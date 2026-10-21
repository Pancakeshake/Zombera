"""For every open boundary of a garment, measure the ragged band between it and the first clean ring.

WHY THIS EXISTS. The plan is to cut a garment's ends on the SOURCE mesh, before it is ever placed on a body -
so the cut is stored once and inherited by every body. In that file there is no body, so "where anatomy says
the end belongs" can only mean the garment's own anatomy. That makes the automatable question narrow and
concrete:

    does the garment already END somewhere, with a ragged authored edge, and is there a well-formed ring a
    short way inside it that could be the real end?

If a clean ring sits 1-3 faces in from the authored rim, cutting there is a face deletion: no new vertices, no
UV re-interpolation, no weight change - the exact opposite of the bisect `--recut-cuff` had to do, which
created a ring and then had to invent its UVs and weights.

If the rim's own vertices already form a good ring, there is nothing to cut and the feature is a no-op for
that end - also worth knowing before writing it.

Reported per open boundary loop:
    edges / length        what the authored end looks like
    planarity             max distance of its own vertices from their best-fit plane (mm)
    radius spread         (max-min)/mean of the distance from the loop's centroid, after removing the axial
                          component - i.e. is it a round-ish loop or a long ragged flap
    first clean ring      the first inward face band whose vertices are BOTH near-planar and round, with the
                          number of face bands it took to get there

Read-only.

  blender --background <file.blend> --python AgentScripts/probe_boundary_bands.py -- \
      --objects "Swat Helmet,Swat Armour,Swat Pants,Swat Boots,Swat Gloves,White_Shirt"
"""

import argparse
import sys
from collections import deque

import bmesh
import bpy
import numpy as np
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="probe_boundary_bands")
p.add_argument("--objects", required=True)
p.add_argument("--bands", type=int, default=8, help="how many inward face bands to inspect")
p.add_argument("--max-planarity", dest="max_planarity", type=float, default=3.0, help="mm")
p.add_argument("--max-radius-spread", dest="max_radius_spread", type=float, default=0.25,
               help="(max-min)/mean radius; 0.25 = a loop that is round to within a quarter")
opts = p.parse_args(args)


def loop_shape(pts):
    """Planarity in mm and normalised radius spread for a closed loop of points."""
    n = len(pts)
    centre = sum(pts, Vector((0.0, 0.0, 0.0))) / n
    arr = np.array([[q.x, q.y, q.z] for q in pts]) - np.array([centre.x, centre.y, centre.z])
    # best-fit plane = eigenvector of the smallest eigenvalue
    _, vecs = np.linalg.eigh(arr.T @ arr)
    normal = Vector(vecs[:, 0])
    planarity = max(abs((q - centre).dot(normal)) for q in pts) * 1000.0
    # radii measured with the axial component removed, so a tilted loop still reads as round
    radii = []
    for q in pts:
        d = q - centre
        d = d - normal * d.dot(normal)
        radii.append(d.length)
    mean = sum(radii) / len(radii)
    spread = ((max(radii) - min(radii)) / mean) if mean > 1e-9 else 99.0
    return planarity, spread


def boundary_loops(bm):
    """Group boundary edges (edges with exactly one face) into loops; returns lists of BMVerts in order."""
    bedges = [e for e in bm.edges if len(e.link_faces) == 1]
    by_vert = {}
    for e in bedges:
        for v in e.verts:
            by_vert.setdefault(v, []).append(e)
    seen = set()
    loops = []
    for e0 in bedges:
        if e0 in seen:
            continue
        seen.add(e0)
        chain = []
        cur = e0
        v = e0.verts[0]
        while True:
            chain.append(v)
            nxt = [e for e in by_vert.get(v, []) if e not in seen]
            if not nxt:
                # close the loop by walking the other way if the start is reachable
                break
            cur = nxt[0]
            seen.add(cur)
            v = cur.other_vert(v)
            if v is e0.verts[0]:
                break
        if len(chain) >= 3:
            loops.append(chain)
    return loops


def face_distances(bm, seed_verts):
    """BFS over faces: distance in face bands from the seed vertices."""
    dist = {}
    q = deque()
    for f in bm.faces:
        if any(v in seed_verts for v in f.verts):
            dist[f.index] = 0
            q.append(f)
    while q:
        f = q.popleft()
        for e in f.edges:
            for nf in e.link_faces:
                if nf.index not in dist:
                    dist[nf.index] = dist[f.index] + 1
                    q.append(nf)
    return dist


def band_loops(bm, dist, level):
    """The boundary of the face region at `level` or nearer, as one or more closed loops of points.

    WHY LOOPS AND NOT JUST POINTS. The first version of this returned an unordered bag of edge midpoints and
    measured planarity over it. That is a trap: a level where the region's boundary breaks into several pieces
    yields a small fragment, and a small fragment is ALWAYS planar. Measured, the armour reported "planar
    0.0 mm, spread 0.21, 4 boundary edges" as a clean ring - a 4-edge fragment of a hole, not a ring at all.
    A cut has to be ONE closed loop, so the caller is told how many loops there are and their sizes.
    """
    inner = [f for f in bm.faces if dist.get(f.index, 10 ** 6) <= level]
    if not inner:
        return []
    inner_set = set(inner)
    border = set()
    for f in inner:
        for e in f.edges:
            if any(nf not in inner_set for nf in e.link_faces):
                border.add(e)
    if not border:
        return []

    # chain the border edges into cycles via shared vertices
    by_vert = {}
    for e in border:
        for v in e.verts:
            by_vert.setdefault(v, []).append(e)
    seen = set()
    loops = []
    for e0 in border:
        if e0 in seen:
            continue
        seen.add(e0)
        chain = []
        cur = e0
        v = e0.verts[0]
        while True:
            chain.append(v.co.copy())
            nxt = [e for e in by_vert.get(v, []) if e not in seen]
            if not nxt:
                break
            cur = nxt[0]
            seen.add(cur)
            v = cur.other_vert(v)
            if v is e0.verts[0]:
                break
        if len(chain) >= 4:
            loops.append(chain)
    return loops


print("PROBE %s" % bpy.data.filepath)
for name in [n.strip() for n in opts.objects.split(",") if n.strip()]:
    obj = bpy.data.objects.get(name)
    if obj is None or obj.type != "MESH":
        print("  %-14s MISSING" % name)
        continue
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.faces.ensure_lookup_table()
    bm.verts.ensure_lookup_table()

    loops = boundary_loops(bm)
    print("")
    print("  %-14s %4d v %4d f : %d open boundary loop(s)"
          % (name, len(bm.verts), len(bm.faces), len(loops)))
    loops.sort(key=lambda c: -sum((c[i].co - c[(i + 1) % len(c)].co).length for i in range(len(c))))
    for li, chain in enumerate(loops[:6]):
        pts = [v.co.copy() for v in chain]
        length = sum((pts[i] - pts[(i + 1) % len(pts)]).length for i in range(len(pts)))
        planarity, spread = loop_shape(pts)
        verdict = "ALREADY CLEAN" if (planarity <= opts.max_planarity and spread <= opts.max_radius_spread) else "ragged"
        print("    loop %d: %3d verts  len %.3f  planar %.1f mm  radius spread %.2f  -> %s"
              % (li, len(chain), length, planarity, spread, verdict))
        if verdict == "ALREADY CLEAN":
            continue
        dist = face_distances(bm, set(chain))
        for level in range(1, opts.bands + 1):
            bloops = band_loops(bm, dist, level)
            if not bloops:
                continue
            # Only a SINGLE closed loop of comparable size counts as a cuttable ring.
            big = max(bloops, key=len)
            if len(bloops) != 1 or len(big) < 0.5 * len(chain):
                print("        band %d: %d loop(s), largest %d verts - no single ring"
                      % (level, len(bloops), len(big)))
                continue
            bplan, bspread = loop_shape(big)
            ok = bplan <= opts.max_planarity and bspread <= opts.max_radius_spread
            print("        band %d: 1 loop, %3d verts  planar %.1f mm  spread %.2f  %s"
                  % (level, len(big), bplan, bspread, "<- usable ring" if ok else ""))
            if bspread <= opts.max_radius_spread:
                break
    if len(loops) > 6:
        print("    ... %d more boundary loops" % (len(loops) - 6))
    bm.free()
print("DONE_BOUNDARY_BANDS")
