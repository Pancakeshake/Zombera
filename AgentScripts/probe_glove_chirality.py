"""WHICH HAND IS EACH GLOVE SHELL, FROM SHAPE ALONE - no winding, no render, no body.

Why this exists: "the left glove is a right glove" has now been decided three times off images and been wrong twice.
The pseudo-scalar in `_glove_handedness` cannot answer it (§5.3: reflecting a mesh and reversing its winding leaves it
unchanged), and a mirror test is only as good as the plane it uses. What CAN answer it is the THUMB SIDE: for each
shell, take the finger axis (cuff -> middle tip) and the component of (thumb tip - cuff) perpendicular to that axis.
Two shells of one glove point the same way; a genuine left/right pair points OPPOSITE ways. That is a comparison
between two measurements of the same kind, so no convention, sign or winding has to be got right.

    python AgentScripts\\probe_glove_chirality.py --stage clothes-fit/build159/placer-preview/roll-sweep/r000/01-Fire_Mans_Gloves_M-source.json
    python AgentScripts\\probe_glove_chirality.py --build 159          # the placed pair, newest placer dump

Prints `PAIR` (dot <= -0.3: a genuine left/right pair), `DUPLICATE` (dot >= +0.3: one glove twice) or `UNSURE`,
per stage. Works on the SOURCE as well as the placement, which is what separates "the asset is one glove twice"
from "the placer put it on the wrong hand".
"""
import argparse
import collections
import glob
import heapq
import json
import math
import os
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MIN_SHELL = 40          # a glove half is ~260 verts; anything smaller is debris
MERGE_M = 0.02          # two tips closer than this are one digit (scaled to the shell below)


def shells_of(points, tris):
    """Connected shells, each with its boundary loop and adjacency - the same construction the fit uses."""
    n = len(points)
    adj = collections.defaultdict(set)
    use = collections.Counter()
    for face in tris:
        for k in range(len(face)):
            a, b = face[k], face[(k + 1) % len(face)]
            if a >= n or b >= n:
                continue
            use[(a, b) if a < b else (b, a)] += 1
            adj[a].add(b)
            adj[b].add(a)
    seen, comps = set(), []
    for start in range(n):
        if start in seen or start not in adj:
            continue
        stack, comp = [start], []
        seen.add(start)
        while stack:
            v = stack.pop()
            comp.append(v)
            for u in adj[v]:
                if u not in seen:
                    seen.add(u)
                    stack.append(u)
        comps.append(comp)
    comps.sort(key=len, reverse=True)
    out = []
    for comp in comps:
        loop = [v for v in comp if any(use[(min(v, u), max(v, u))] == 1 for u in adj[v])]
        out.append({"verts": comp, "loop": loop, "adj": adj,
                    "faces": [fi for fi, face in enumerate(tris) if all(i in comp for i in face)]})
    return out


def dist(a, b):
    return math.dist(a, b)


def tips_of(points, shell, merge):
    """Digit tips: local maxima of geodesic distance from the cuff, deduplicated (the fit's own rule)."""
    loop, verts, adj = shell["loop"], shell["verts"], shell["adj"]
    if len(loop) < 8:
        return []
    best = {v: 0.0 for v in loop}
    heap = [(0.0, v) for v in loop]
    heapq.heapify(heap)
    while heap:
        d, v = heapq.heappop(heap)
        if d > best.get(v, 1e30) + 1e-12:
            continue
        for u in adj[v]:
            nd = d + dist(points[v], points[u])
            if nd < best.get(u, 1e30):
                best[u] = nd
                heapq.heappush(heap, (nd, u))
    if not best:
        return []
    top = max(best.values())
    raw = [v for v in verts
           if best.get(v, 0.0) >= 0.60 * top
           and all(best.get(u, 0.0) <= best.get(v, 0.0) + 1e-9 for u in adj[v])]
    raw.sort(key=lambda v: -best.get(v, 0.0))
    out = []
    for v in raw:
        if all(dist(points[v], points[r]) > merge for r in out):
            out.append(v)
    return out


def read_shell(points, shell):
    cuff = [sum(points[v][k] for v in shell["loop"]) / len(shell["loop"]) for k in range(3)]
    # MERGE BY THE SHELL'S OWN SIZE, not the pair's: a placed pair spans the body (~1.8 m), and a 0.10 x that
    # merge distance swallows every digit into one "tip", which is how this first returned None on a placed shell.
    span = max(dist(points[v], cuff) for v in shell["verts"])
    tips = tips_of(points, shell, merge=max(0.015, 0.12 * span))
    if len(tips) < 3:
        return None
    dirs = []
    for t in tips:
        v = [points[t][k] - cuff[k] for k in range(3)]
        length = math.sqrt(sum(c * c for c in v)) or 1.0
        dirs.append([c / length for c in v])
    mean = [sum(d[k] for d in dirs) / len(dirs) for k in range(3)]
    thumb = tips[max(range(len(tips)), key=lambda i: sum((dirs[i][k] - mean[k]) ** 2
                                                       for k in range(3)))]
    middle = max(tips, key=lambda t: dist(points[t], cuff))
    axis = [points[middle][k] - cuff[k] for k in range(3)]
    length = math.sqrt(sum(c * c for c in axis)) or 1.0
    axis = [c / length for c in axis]
    side = [points[thumb][k] - cuff[k] for k in range(3)]
    along = sum(side[k] * axis[k] for k in range(3))
    side = [side[k] - axis[k] * along for k in range(3)]
    length = math.sqrt(sum(c * c for c in side)) or 1.0
    side = [c / length for c in side]
    return {"cuff": cuff, "tips": len(tips), "axis": axis, "side": side,
            "thumb_tip": points[thumb], "middle_tip": points[middle],
            "extent": dist(points[middle], cuff)}


def report(path, points, tris):
    shells = [s for s in shells_of(points, tris) if len(s["verts"]) >= MIN_SHELL][:2]
    print("STAGE %s  (%d verts, %d tris, %d shells kept)" % (os.path.basename(path), len(points), len(tris),
                                                              len(shells)))
    if len(shells) < 2:
        print("  fewer than two shells - nothing to compare")
        return
    got = [read_shell(points, s) for s in shells]
    if any(g is None for g in got):
        print("  could not read digits from both shells")
        return
    for g, s in zip(got, shells):
        print("  shell %5d v  tips %d  extent %.3f m  cuff (%.3f, %.3f, %.3f)  thumb tip (%.3f, %.3f, %.3f)"
              % (len(s["verts"]), g["tips"], g["extent"], g["cuff"][0], g["cuff"][1], g["cuff"][2],
                 g["thumb_tip"][0], g["thumb_tip"][1], g["thumb_tip"][2]))
        print("            finger axis (%+.2f, %+.2f, %+.2f)   THUMB SIDE (%+.2f, %+.2f, %+.2f)"
              % tuple(g["axis"] + g["side"]))
    dot = sum(got[0]["side"][k] * got[1]["side"][k] for k in range(3))
    verdict = "PAIR (mirror images: a genuine left/right pair)" if dot <= -0.3 else \
              "DUPLICATE (one glove twice)" if dot >= 0.3 else "UNSURE"
    print("  thumb-side dot %+.3f  ->  %s" % (dot, verdict))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--stage", default="", help="a dump with points+tris (source or placer)")
    parser.add_argument("--build", type=int, default=0)
    opt = parser.parse_args(sys.argv[1:])
    if opt.stage:
        paths = [opt.stage if os.path.isabs(opt.stage) else os.path.join(ROOT, opt.stage)]
    else:
        build = opt.build
        if not build:
            builds = [int(os.path.basename(p)[5:]) for p in glob.glob(os.path.join(ROOT, "clothes-fit", "build*"))
                      if os.path.basename(p)[5:].isdigit()]
            build = max(builds) if builds else 0
        folder = os.path.join(ROOT, "clothes-fit", "build%d" % build, "placer-preview", "stages")
        paths = sorted(glob.glob(os.path.join(folder, "*.json")))
        if not paths:
            raise SystemExit("no dumps in %s - run AgentScripts/preview_glove_placer.py first" % folder)
    for path in paths:
        data = json.load(open(path, encoding="utf-8"))
        report(path, [tuple(p) for p in data["points"]], data["tris"])


if __name__ == "__main__":
    main()
