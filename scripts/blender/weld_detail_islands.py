"""Weld a garment's loose detail islands onto its structural shell, and return the shell.

PROMOTED FROM `artifacts/policeweld2/tools/weld_police.py` (`--mode points`) and
`artifacts/policeweld2/tools/split_shell.py`.  The numerics are the prototype's, in the same order:

  * `components` / `comp_faces` / `boundary_loops` / `bary` / `uv_at` / `split_face_at` are verbatim;
  * every detail island is attached at up to THREE spread, non-adjacent rim vertices.  Each attachment
    projects to the shell, inserts a vertex into the shell face (triangle fan, UV interpolated) and
    merges the rim vertex with it.  No shell face is deleted;
  * the structural island is the LARGEST vertex component (`shell_component`), which is the rule both
    prototype scripts used.

WHY THE SHELL HANDED TO THE DRAPE IS THE PRE-WELD ISLAND.  The prototype's `split_shell.py` ran on
`clothes-base.blend`, not on the welded copy, so its shell is the authored structural island exactly
(777 v / 744 f for Police_Shirt).  The drape and the detail bind reproduce the accepted geometry
only from that topology, so `main` writes the shell from the SAME pre-weld mesh.  The weld itself is
the topology proof (`islands_before -> 1`, `nonmanifold_edges == 0`) and the source of the detail
list; it never replaces the shell.

CLI
---
    blender --background --factory-startup --python scripts\\blender\\weld_detail_islands.py -- ^
        --blend <base.blend> --source Police_Shirt ^
        --out-shell <shell.blend> --report <weld.json>

`--out-shell` is a copy of `--blend` whose `<source>` object IS the structural shell (the full source
is renamed `<source>_full_source`, hidden, and never deleted).  `--report` records the island table,
the weld metrics and the detail list.

Nothing else in the blend is written; the input blend is only read.
"""
import argparse
import json
import math
import os
import sys

import bpy
import bmesh
from mathutils import Vector
from mathutils.bvhtree import BVHTree


def log(msg=""):
    print(msg, flush=True)


# ------------------------------------------------------------------------------------------- islands
def components(bm):
    seen = set()
    out = []
    for v in bm.verts:
        if v in seen:
            continue
        stack = [v]
        seen.add(v)
        comp = []
        while stack:
            x = stack.pop()
            comp.append(x)
            for e in x.link_edges:
                n = e.other_vert(x)
                if n not in seen:
                    seen.add(n)
                    stack.append(n)
        out.append(comp)
    return out


def shell_component(comps):
    """The structural island is the LARGEST vertex component (the prototype's rule).

    `max` returns the first maximal element, which is what `sorted(..., key=len,
    reverse=True)[0]` returned on the prototype's stable sort - ties therefore resolve the same way.
    """
    return max(comps, key=len)


def comp_faces(bm, comp):
    vs = set(comp)
    fs = []
    seen = set()
    for v in comp:
        for f in v.link_faces:
            if f in seen or not all(w in vs for w in f.verts):
                continue
            seen.add(f)
            fs.append(f)
    return fs


def boundary_loops(faces):
    count = {}
    for f in faces:
        for e in f.edges:
            count[e] = count.get(e, 0) + 1
    bedges = [e for e, c in count.items() if c == 1]
    adj = {}
    for e in bedges:
        for v in e.verts:
            adj.setdefault(v, []).append(e)
    used = set()
    loops = []
    for e in bedges:
        if e in used:
            continue
        start = e
        cur = e
        v = e.verts[0]
        loop = []
        while cur is not None and cur not in used:
            used.add(cur)
            loop.append(v)
            v = cur.other_vert(v)
            nxt = None
            for e2 in adj.get(v, []):
                if e2 not in used:
                    nxt = e2
                    break
            cur = nxt
            if cur is start:
                break
        if len(loop) >= 3:
            loops.append(loop)
    loops.sort(key=len, reverse=True)
    return loops, bedges


def face_area_world(f, mw):
    return f.calc_area() * (mw.to_scale().x ** 2)


def bary(p, a, b, c):
    v0 = b - a
    v1 = c - a
    v2 = p - a
    d00 = v0.dot(v0)
    d01 = v0.dot(v1)
    d11 = v1.dot(v1)
    d20 = v2.dot(v0)
    d21 = v2.dot(v1)
    den = d00 * d11 - d01 * d01
    if abs(den) < 1e-14:
        return None
    v = (d11 * d20 - d01 * d21) / den
    w = (d00 * d21 - d01 * d20) / den
    u = 1.0 - v - w
    return u, v, w


def uv_at(face, loc, uvl):
    loops = list(face.loops)
    vs = [l.vert.co for l in loops]
    uvs = [l[uvl].uv.copy() for l in loops]
    for i in range(1, len(vs) - 1):
        got = bary(loc, vs[0], vs[i], vs[i + 1])
        if got is None:
            continue
        u, v, w = got
        if u >= -1e-5 and v >= -1e-5 and w >= -1e-5:
            return uvs[0] * u + uvs[i] * v + uvs[i + 1] * w
    avg = Vector((0.0, 0.0))
    for uv in uvs:
        avg += uv
    return avg / max(1, len(uvs))


def split_face_at(bm, face, loc, uvl):
    """Replace `face` with a triangle fan around a new vertex at `loc` (verbatim)."""
    loops = list(face.loops)
    vs = [l.vert for l in loops]
    uv_by_vert = {l.vert: l[uvl].uv.copy() for l in loops}
    uv_new = uv_at(face, loc, uvl)
    mat = face.material_index
    smooth = face.smooth
    nv = bm.verts.new(loc)
    bm.faces.remove(face)
    new_faces = []
    n = len(vs)
    for i in range(n):
        a = vs[i]
        b = vs[(i + 1) % n]
        try:
            nf = bm.faces.new((nv, a, b))
        except ValueError:
            continue
        nf.material_index = mat
        nf.smooth = smooth
        for lp in nf.loops:
            if lp.vert is nv:
                lp[uvl].uv = uv_new
            else:
                lp[uvl].uv = uv_by_vert[lp.vert]
        new_faces.append(nf)
    return nv, new_faces


def build_bvh(bm, faces):
    faces = [f for f in faces if f.is_valid]
    verts = [v.co.copy() for v in bm.verts]
    idx = {v: i for i, v in enumerate(bm.verts)}
    polys = [[idx[v] for v in f.verts] for f in faces]
    return BVHTree.FromPolygons(verts, polys, all_triangles=False), faces


def count_nonmanifold(bm):
    return sum(1 for e in bm.edges if len(e.link_faces) > 2)


def signed_volume(faces):
    tot = 0.0
    for f in faces:
        vs = list(f.verts)
        a = vs[0].co
        for i in range(1, len(vs) - 1):
            b = vs[i].co
            c = vs[i + 1].co
            tot += a.dot(b.cross(c)) / 6.0
    return tot


def islands_report(bm, mw):
    comps = components(bm)
    rows = []
    for comp in comps:
        fs = comp_faces(bm, comp)
        pts = [mw @ v.co for v in comp]
        lo = [min(p[k] for p in pts) for k in range(3)]
        hi = [max(p[k] for p in pts) for k in range(3)]
        cen = [sum(p[k] for p in pts) / len(pts) for k in range(3)]
        loops, be = boundary_loops(fs)
        rows.append({"verts": len(comp), "faces": len(fs),
                     "area": round(sum(face_area_world(f, mw) for f in fs), 6),
                     "lo": [round(x, 4) for x in lo], "hi": [round(x, 4) for x in hi],
                     "centre": [round(x, 4) for x in cen],
                     "loops": [len(l) for l in loops], "boundary_edges": len(be),
                     "comp": comp, "faces_list": fs})
    rows.sort(key=lambda r: -r["area"])
    for i, r in enumerate(rows):
        r["rank"] = i
        r["role"] = "structural shell" if i == 0 else "detail"
    return rows


# ---------------------------------------------------------------------------------------------- weld
def weld_points(bm, shell, shell_faces, details, max_attach, uvl):
    """Attach every detail at up to three spread, non-adjacent rim vertices (verbatim).

    Returns (attached, skipped, max_move, flipped_shell).
    """
    cx = sum(v.co.x for v in shell) / len(shell)
    cy = sum(v.co.y for v in shell) / len(shell)
    cz = sum(v.co.z for v in shell) / len(shell)
    cen = Vector((cx, cy, cz))
    dot = 0.0
    for f in shell_faces:
        dot += f.normal.dot(f.calc_center_median() - cen)
    flipped_shell = False
    if dot < 0:
        for f in shell_faces:
            f.normal_flip()
        flipped_shell = True
    log("shell orientation: %s (sum dot %.5f)" % ("flipped" if flipped_shell else "outward", dot))

    max_move = 0.0
    attached = 0
    skipped = []
    for r in details:
        comp = r["comp"]
        fs = r["faces_list"]
        loops, be = boundary_loops(fs)
        bvh, shell_faces = build_bvh(bm, shell_faces)
        dsum = 0.0
        for f in fs:
            loc, nor, fi, d = bvh.find_nearest(f.calc_center_median())
            if nor is not None:
                dsum += f.normal.dot(nor)
        if dsum < 0:
            for f in fs:
                f.normal_flip()
        candidates = list(loops[0]) if loops else list(comp)
        if len(candidates) < 2:
            candidates = list(comp)
        v0 = min(candidates, key=lambda v: bvh.find_nearest(v.co)[3])
        far = [v for v in candidates if v is not v0
               and all(e.other_vert(v0) is not v for e in v0.link_edges)]
        if not far:
            far = [v for v in candidates if v is not v0]
        v1 = max(far, key=lambda v: (v.co - v0.co).length) if far else None
        targets = [v0]
        if v1 is not None:
            targets.append(v1)
        rest = [v for v in candidates if v not in targets
                and all(all(e.other_vert(t) is not v for e in t.link_edges) for t in targets)]
        if rest:
            v2 = max(rest, key=lambda v: min((v.co - t.co).length for t in targets))
            targets.append(v2)
        ok = 0
        r["attached"] = 0
        for v in targets:
            bvh, shell_faces = build_bvh(bm, shell_faces)
            loc, nor, fi, d = bvh.find_nearest(v.co, max_attach)
            if loc is None:
                _loc, _n, _fi, d_all = bvh.find_nearest(v.co, 100.0)
                skipped.append({"rank": r["rank"], "reason": "no shell within max-attach",
                                "nearest_m": round(d_all, 5) if d_all is not None else None})
                continue
            face = shell_faces[fi]
            nv, new_faces = split_face_at(bm, face, loc, uvl)
            shell_faces = [f for f in shell_faces if f.is_valid and f is not face]
            shell_faces.extend([f for f in new_faces if f.is_valid])
            try:
                bmesh.ops.pointmerge(bm, verts=[v, nv], merge_co=loc)
            except Exception as exc:
                skipped.append({"rank": r["rank"], "reason": "merge %s" % exc})
                continue
            shell_faces = [f for f in shell_faces if f.is_valid]
            max_move = max(max_move, d)
            attached += 1
            ok += 1
            r["attached"] += 1
        if ok == 0:
            # GUARANTEE one bridge per detail: the largest distance is recorded.
            v = v0
            bvh, shell_faces = build_bvh(bm, shell_faces)
            loc, nor, fi, d = bvh.find_nearest(v.co, 10.0)
            if loc is not None:
                face = shell_faces[fi]
                nv, new_faces = split_face_at(bm, face, loc, uvl)
                shell_faces = [f for f in shell_faces if f.is_valid and f is not face]
                shell_faces.extend([f for f in new_faces if f.is_valid])
                try:
                    bmesh.ops.pointmerge(bm, verts=[v, nv], merge_co=loc)
                    shell_faces = [f for f in shell_faces if f.is_valid]
                    max_move = max(max_move, d)
                    attached += 1
                    r["attached"] += 1
                    skipped.append({"rank": r["rank"], "reason": "fallback far attach",
                                    "nearest_m": round(d, 5)})
                except Exception as exc:
                    skipped.append({"rank": r["rank"], "reason": "fallback %s" % exc})
    return attached, skipped, max_move, flipped_shell


def shell_mesh(src_mesh):
    """The authored structural island, exactly as `split_shell.py` built it.

    A `bmesh` copy of the source, delete every vertex outside the LARGEST component, `to_mesh`.
    Surviving vertex order/coords are the source's, which is what makes the drape and bind reproduce.
    """
    bm = bmesh.new()
    bm.from_mesh(src_mesh)
    bm.verts.ensure_lookup_table()
    comps = components(bm)
    shell = shell_component(comps)
    keep = set(shell)
    dead = [v for v in bm.verts if v not in keep]
    bmesh.ops.delete(bm, geom=dead, context="VERTS")
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    nv, nf = len(bm.verts), len(bm.faces)
    new_me = bpy.data.meshes.new(src_mesh.name.replace("_source_mesh", "") + "_shell")
    bm.to_mesh(new_me)
    bm.free()
    new_me.materials.clear()
    for m in src_mesh.materials:
        new_me.materials.append(m)
    new_me.update()
    log("SHELL v %d f %d (of %d components)" % (nv, nf, len(comps)))
    return new_me, nv, nf


def args():
    p = argparse.ArgumentParser(prog="weld_detail_islands")
    p.add_argument("--blend", required=True, help="base blend holding the authored <source> object")
    p.add_argument("--source", default="Police_Shirt")
    p.add_argument("--out-shell", required=True, help="copy of --blend whose <source> is the shell")
    p.add_argument("--report", required=True)
    p.add_argument("--mode", default="points", choices=("points",))
    p.add_argument("--max-attach", type=float, default=0.040)
    p.add_argument("--stitch", type=float, default=0.020)
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    return p.parse_args(argv)


def main():
    a = args()
    bpy.ops.wm.open_mainfile(filepath=a.blend, load_ui=False)
    src = bpy.data.objects.get(a.source)
    if src is None or src.type != "MESH":
        raise SystemExit("missing mesh object %r in %s" % (a.source, a.blend))
    mw = src.matrix_world.copy()
    old = src.data.copy()
    old.name = a.source + "_source_mesh"
    bm = bmesh.new()
    bm.from_mesh(old)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    uvl = bm.loops.layers.uv.active
    log("SOURCE %s v%d f%d mw loc %s" % (a.source, len(bm.verts), len(bm.faces),
                                         tuple(round(x, 4) for x in mw.translation)))

    rows = islands_report(bm, mw)
    log("ISLANDS %d" % len(rows))
    for r in rows[:8]:
        log("  r%02d v%4d f%4d loops %-10s centre %s"
            % (r["rank"], r["verts"], r["faces"], r["loops"], r["centre"]))
    report = {"source": a.source, "source_blend": a.blend,
              "source_verts": len(bm.verts), "source_faces": len(bm.faces),
              "source_islands": len(rows),
              "islands_before": [{k: v for k, v in r.items() if k not in ("comp", "faces_list")}
                                 for r in rows]}

    shell = shell_component([r["comp"] for r in rows])
    shell_row = next(r for r in rows if r["comp"] is shell)
    shell_faces = list(shell_row["faces_list"])
    details = [r for r in rows if r["comp"] is not shell]
    log("SHELL v%d f%d, DETAIL islands %d" % (len(shell), len(shell_faces), len(details)))

    attached, skipped, max_move, flipped = weld_points(
        bm, shell, shell_faces, details, a.max_attach, uvl)

    # Only drop exact zero-area faces (the points-mode clean), then measure the result.
    before_clean = count_nonmanifold(bm)
    dead = [f for f in bm.faces if f.calc_area() < 1e-12]
    if dead:
        bmesh.ops.delete(bm, geom=dead, context="FACES")
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    comps = components(bm)
    edge_faces = {}
    for f in bm.faces:
        for e in f.edges:
            edge_faces[e] = edge_faces.get(e, 0) + 1
    nonman = sum(1 for c in edge_faces.values() if c > 2)
    bnd = sum(1 for c in edge_faces.values() if c == 1)
    log("CLEAN nonmanifold %d, deleted %d zero-area faces" % (before_clean, len(dead)))
    log("WELD islands %d verts %d faces %d nonmanifold %d boundary %d"
        % (len(comps), len(bm.verts), len(bm.faces), nonman, bnd))
    report.update({
        "mode": a.mode, "islands_after": len(comps), "verts_after": len(bm.verts),
        "faces_after": len(bm.faces), "faces_delta": len(bm.faces) - report["source_faces"],
        "nonmanifold_before_clean": before_clean, "nonmanifold_edges": nonman,
        "zero_area_faces_deleted": len(dead), "boundary_edges": bnd,
        "attached_rim_vertices": attached, "max_vertex_move_m": round(max_move, 6),
        "skipped": skipped, "shell_flipped": flipped,
        "details": [{"rank": r["rank"], "verts": r["verts"], "faces": r["faces"],
                     "centre": r["centre"], "loops": r["loops"],
                     "attached": r.get("attached", 0)} for r in details],
    })
    bm.free()

    # THE SHELL IS THE PRE-WELD ISLAND (see the header): same rule, same order as split_shell.py.
    shell_me, shell_v, shell_f = shell_mesh(old)
    report.update({"shell_verts": shell_v, "shell_faces": shell_f,
                   "shell_island_rank": 0})
    old_obj = src
    old_obj.name = a.source + "_full_source"
    old_obj.hide_render = True
    old_obj.hide_viewport = True
    new_obj = bpy.data.objects.new(a.source, shell_me)
    new_obj.matrix_world = mw
    for coll in old_obj.users_collection:
        coll.objects.link(new_obj)
    if not new_obj.users_collection:
        bpy.context.scene.collection.objects.link(new_obj)
    bpy.context.view_layer.update()

    os.makedirs(os.path.dirname(os.path.abspath(a.report)), exist_ok=True)
    with open(a.report, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=1)
    log("WROTE %s" % a.report)
    os.makedirs(os.path.dirname(os.path.abspath(a.out_shell)), exist_ok=True)
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=a.out_shell)
    log("SAVED %s (%.1f MB)" % (a.out_shell, os.path.getsize(a.out_shell) / 1024 / 1024))


main()
