"""A10 wave 6: count fold-backs (adjacent faces whose normals oppose) per boundary loop.

blender --background --factory-startup --python fold_probe.py -- --mesh LABEL=FILE.blend@OBJECT ... --out fold.json
"""
import json
import math
import sys
from collections import deque

import bmesh
import bpy


def boundary_loops(bm):
    edges = {e for e in bm.edges if e.is_boundary}
    loops = []
    while edges:
        seed = edges.pop()
        loop, todo = {seed}, [seed]
        while todo:
            for v in todo.pop().verts:
                for e in v.link_edges:
                    if e in edges:
                        edges.discard(e)
                        loop.add(e)
                        todo.append(e)
        loops.append(loop)
    return loops


def rings(bm, loops):
    """Hop distance and owning loop for every vert, by BFS from the boundary loops."""
    owner, hops, todo = {}, {}, deque()
    for i, loop in enumerate(loops):
        for e in loop:
            for v in e.verts:
                if v not in owner:
                    owner[v], hops[v] = i, 0
                    todo.append(v)
    while todo:
        v = todo.popleft()
        for e in v.link_edges:
            w = e.other_vert(v)
            if w not in owner:
                owner[w], hops[w] = owner[v], hops[v] + 1
                todo.append(w)
    return owner, hops


def probe(path, name, max_ring, min_cos):
    bpy.ops.wm.open_mainfile(filepath=path)
    obj = bpy.data.objects[name]
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.normal_update()
    loops = boundary_loops(bm)
    owner, hops = rings(bm, loops)
    stats = [{"loop": i, "edges": len(l), "z": 0.0, "x": 0.0, "folds": [0] * (max_ring + 2)} for i, l in enumerate(loops)]
    for s, l in zip(stats, loops):
        vs = {v for e in l for v in e.verts}
        s["x"] = round(sum(v.co.x for v in vs) / len(vs), 3)
        s["z"] = round(sum(v.co.z for v in vs) / len(vs), 3)
    total = 0
    for e in bm.edges:
        if len(e.link_faces) != 2 or e.link_faces[0].normal.dot(e.link_faces[1].normal) >= min_cos:
            continue
        total += 1
        v = e.verts[0]
        if v in owner:
            stats[owner[v]]["folds"][min(hops[v], max_ring + 1)] += 1
    out = {"verts": len(bm.verts), "faces": len(bm.faces), "fold_edges": total, "loops": stats}
    bm.free()
    return out


def main():
    argv = sys.argv[sys.argv.index("--") + 1:]
    meshes, out, max_ring, min_cos = [], None, 4, 0.0
    for i, a in enumerate(argv):
        if a == "--mesh":
            meshes.append(argv[i + 1])
        elif a == "--min-angle":
            min_cos = math.cos(math.radians(float(argv[i + 1])))
        elif a == "--out":
            out = argv[i + 1]
    record = {}
    for spec in meshes:
        label, rest = spec.split("=", 1)
        path, name = rest.rsplit("@", 1)
        record[label] = probe(path, name, max_ring, min_cos)
        print("FOLD %s fold_edges=%d verts=%d" % (label, record[label]["fold_edges"], record[label]["verts"]), flush=True)
    with open(out, "w", encoding="utf-8") as handle:
        json.dump(record, handle, indent=1)


if __name__ == "__main__":
    main()
