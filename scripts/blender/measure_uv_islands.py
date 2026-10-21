"""Measure a UV layout's ISLAND COUNT, and sweep `smart_project` angle limits to find a usable one.

THE MEASUREMENT THAT MATTERS. A UV island is a maximal set of loops that are connected through shared mesh
edges AND share the same UV at both ends of every such edge. Counting mesh-connected components instead
returns 1 for every closed character mesh, and counting "edges whose two loops differ in UV" returns every
edge once the layout has shattered - which is what happened here:

    Soldier, 1,499 tris after smart_project(angle_limit=1.15)   4,497 / 4,497 edges are UV seams

One island per triangle. That is not a UV layout, it is the absence of one, and it renders as a visible
triangle-by-triangle patchwork because nothing interpolates across a face boundary any more.

WHY IT WENT UNNOTICED. UV distortion p90/p10 fell from 2.69x to 1.37x, which looks like a clean win - and
it is real, because each triangle is genuinely undistorted. Coverage rose too. Both metrics are satisfied by
a shattered layout. Neither can see it.

Usage:
    blender -b --factory-startup --python scripts/blender/measure_uv_islands.py -- ^
        --blend <in.blend> [--object char1] [--sweep] [--out report.json]
"""
import argparse
import json
import os
import sys

import bpy


def log(m):
    print("[islands] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="measure_uv_islands")
    p.add_argument("--blend", required=True)
    p.add_argument("--object", default=None)
    p.add_argument("--sweep", action="store_true",
                   help="re-unwrap at a range of angle limits and report islands for each")
    p.add_argument("--limits", default="1.15,1.30,1.40,1.50,1.55")
    p.add_argument("--margin", type=float, default=0.004)
    p.add_argument("--out", default=None)
    return p.parse_args(args)


def island_report(obj):
    """UV islands, seam edges, and the per-island loop share.

    Walks the mesh's EDGES and asks, for each, which faces meet there. `mesh.edges` is a de-duplicated
    topology table, so an interior edge lists two adjacent faces and only a boundary or non-manifold edge
    lists one. The two loops are joined into the same island exactly when both of them carry the SAME UV at
    both ends of that edge - which is the condition under which a rasteriser interpolates across it.

    THE FIRST VERSION OF THIS FUNCTION WAS WRONG and reported one island per triangle for every layout. It
    joined loops by looking up "which loops touch this vertex" and comparing UVs between them, which joins
    loops from DIFFERENT faces wherever they happen to share a vertex - so it did not measure island
    topology at all. Measured against the raw mesh: 3,743 vertex-index reuses across the 1,499 faces, so the
    faces plainly DO share vertices and the report was an artefact of the method, not a property of the data.
    """
    me = obj.data
    uv = me.uv_layers.active
    if uv is None:
        return None

    # face index -> {vertex index: loop index}, so a shared edge can be matched endpoint by endpoint.
    loop_of = []
    for poly in me.polygons:
        loop_of.append({me.loops[li].vertex_index: li for li in poly.loop_indices})

    # edge (as a frozen vertex pair) -> the faces that use it
    faces_of_edge = {}
    for poly in me.polygons:
        vs = list(poly.vertices)
        for i in range(len(vs)):
            key = (min(vs[i], vs[(i + 1) % len(vs)]), max(vs[i], vs[(i + 1) % len(vs)]))
            faces_of_edge.setdefault(key, []).append(poly.index)

    parent = {li: li for poly in me.polygons for li in poly.loop_indices}

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    def union(a, b):
        ra, rb = find(a), find(b)
        if ra != rb:
            parent[rb] = ra

    seam_edges = 0
    shared_edges = 0
    for (v0, v1), faces in faces_of_edge.items():
        if len(faces) < 2:
            # A boundary edge has only one face, so there is nothing to interpolate across.
            continue
        a, b = faces[0], faces[1]
        la0, la1 = loop_of[a].get(v0), loop_of[a].get(v1)
        lb0, lb1 = loop_of[b].get(v0), loop_of[b].get(v1)
        if None in (la0, la1, lb0, lb1):
            continue
        ua0, ua1 = uv.data[la0].uv, uv.data[la1].uv
        ub0, ub1 = uv.data[lb0].uv, uv.data[lb1].uv
        same = (abs(ua0[0] - ub0[0]) < 1e-6 and abs(ua0[1] - ub0[1]) < 1e-6
                and abs(ua1[0] - ub1[0]) < 1e-6 and abs(ua1[1] - ub1[1]) < 1e-6)
        if same:
            union(la0, lb0)
            union(la1, lb1)
            shared_edges += 1
        else:
            seam_edges += 1

    groups = {}
    for li in parent:
        groups.setdefault(find(li), []).append(li)
    sizes = sorted((len(v) for v in groups.values()), reverse=True)
    total_loops = sum(sizes)
    biggest = sizes[0] if sizes else 0
    return {
        "islands": len(groups),
        "loops": total_loops,
        "faces": len(me.polygons),
        "largest_island_loops": biggest,
        "largest_island_pct": round(100.0 * biggest / total_loops, 1) if total_loops else 0.0,
        "median_island_loops": sizes[len(sizes) // 2] if sizes else 0,
        "seam_edges": seam_edges,
        "shared_edges": shared_edges,
        "seam_pct": round(100.0 * seam_edges / max(1, seam_edges + shared_edges), 1),
    }


def uv_distortion(obj):
    uv = obj.data.uv_layers.active
    ratios = []
    for poly in obj.data.polygons:
        loop = [uv.data[li].uv for li in poly.loop_indices]
        vs = [obj.data.vertices[i].co for i in poly.vertices]
        if len(loop) < 3:
            continue
        ua = aa = 0.0
        for i in range(1, len(loop) - 1):
            ua += abs((loop[i][0] - loop[0][0]) * (loop[i + 1][1] - loop[0][1])
                      - (loop[i + 1][0] - loop[0][0]) * (loop[i][1] - loop[0][1])) * 0.5
            aa += ((vs[i] - vs[0]).cross(vs[i + 1] - vs[0])).length * 0.5
        if aa > 1e-12 and ua > 1e-12:
            ratios.append(ua / aa)
    if not ratios:
        return None
    ratios.sort()
    n = len(ratios)
    return {"p10": ratios[int(n * 0.10)], "p50": ratios[n // 2], "p90": ratios[int(n * 0.90)],
            "p90_over_p10": ratios[int(n * 0.90)] / ratios[int(n * 0.10)] if ratios[int(n * 0.10)] else None}


def show(label, obj):
    r = island_report(obj)
    d = uv_distortion(obj)
    if r is None:
        log("  %-28s NO UV LAYER" % label)
        return None
    log("  %-28s islands=%-5d faces=%-5d largest=%4.1f%% median=%-4d seam_edges=%d/%d (%.1f%%)  "
        "distortion p90/p10=%.2fx"
        % (label, r["islands"], r["faces"], r["largest_island_pct"], r["median_island_loops"],
           r["seam_edges"], r["seam_edges"] + r["shared_edges"], r["seam_pct"],
           d["p90_over_p10"] if d else 0))
    r["distortion"] = d
    return r


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=os.path.abspath(opts.blend))
    obj = bpy.data.objects.get(opts.object) if opts.object else None
    if obj is None:
        obj = next((o for o in bpy.data.objects if o.type == "MESH"), None)
    if obj is None:
        raise SystemExit("no mesh in %s" % opts.blend)
    log("mesh '%s' verts=%d tris=%d uv=%s"
        % (obj.name, len(obj.data.vertices), sum(len(p.vertices) - 2 for p in obj.data.polygons),
           [l.name for l in obj.data.uv_layers]))

    report = {"mesh": obj.name, "current": show("current layout", obj)}
    if not opts.sweep:
        report_path(opts, report)
        return

    for mod in [m for m in obj.modifiers if m.type == "ARMATURE"]:
        obj.modifiers.remove(mod)
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj

    report["sweep"] = []
    for raw in opts.limits.split(","):
        limit = float(raw.strip())
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        try:
            bpy.ops.uv.smart_project(angle_limit=limit, island_margin=opts.margin)
        except Exception as exc:  # noqa: BLE001
            bpy.ops.object.mode_set(mode="OBJECT")
            log("  angle_limit=%.2f FAILED: %s" % (limit, exc))
            continue
        bpy.ops.object.mode_set(mode="OBJECT")
        entry = show("smart_project angle=%.2f" % limit, obj)
        if entry is not None:
            entry["angle_limit"] = limit
            report["sweep"].append(entry)

    report_path(opts, report)
    log("DONE_ISLANDS")


def report_path(opts, report):
    path = opts.out or (os.path.splitext(os.path.abspath(opts.blend))[0] + ".islands.json")
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=2)
    log("report: %s" % path)


main()
