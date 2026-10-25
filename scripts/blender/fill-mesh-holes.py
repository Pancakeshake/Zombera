"""Close the holes in a mesh, and report where they were.

WHY THIS HAD TO BE MEASURED BEFORE IT COULD BE FIXED. The Sedan's problems were reported as "holes in the
dash and wheels", which reads like a remesher artifact and invites the obvious wrong fix - raise the poly
budget. Measured, the **source** mesh is not watertight either:

    source   boundary_edges=315  over 21 loops
    retopo   boundary_edges=326  over 24 loops

Every hole in the retopo is a hole the source already had. Quad Remesher reproduces an open boundary
faithfully; it does not close one, and no budget will make it. The 8 loops of 20 edges sitting at the four
wheel positions are the tyres being open-ended tubes - which is also the likely reason the wheels came back
as shards under `--exact`, since an open boundary is exactly where a uniform-quad remesher has the least
information about the intended surface.

So the fix belongs on the SOURCE, before remeshing. It is applied to the finished retopo as well, because
open boundaries survive into the shipped asset even when the remesh looks clean.

FILLING IS DELIBERATELY CONSERVATIVE. `holes_fill` is tried first because it can close a large loop with an
n-gon in one move - right for a wheel's open rim, which is flat and will be re-triangulated by the next
stage anyway. Whatever it cannot close is retried with `triangle_fill`, which handles non-planar boundaries.
Anything still open is left alone and REPORTED rather than forced: a boundary that resists both is usually
where two shells genuinely do not meet, and papering over it hides a modelling problem.

Normals are NOT recalculated by default. The source bakes correctly today, and `recalc_face_normals` on a
mesh that is only mostly closed uses a heuristic that can invert whole shells - which would silently break
the albedo bake this pipeline depends on. It is opt-in via `--recalc-normals`.

Usage:
    blender -b --factory-startup --python fill-mesh-holes.py -- ^
        --blend <in.blend> --object Sedan --out <out.blend> [--min-sides 3] [--recalc-normals]
"""
import argparse
import json
import os
import sys

import bmesh
import bpy
from mathutils import Vector

STATE = {"report": {}}


def log(m):
    print("[fill] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="fill-mesh-holes")
    p.add_argument("--blend", required=True)
    p.add_argument("--object", required=True)
    p.add_argument("--out", required=True)
    p.add_argument("--min-sides", dest="min_sides", type=int, default=3,
                   help="do not try to fill loops shorter than this (3 = everything)")
    p.add_argument("--recalc-normals", dest="recalc_normals", action="store_true")
    p.add_argument("--max-hole-diag", dest="max_hole_diag", type=float, default=0.15,
                   help="only fill loops whose bounding-box diagonal is at most this fraction of the "
                        "model's largest dimension. Anything larger is treated as an INTENTIONAL opening "
                        "(a tray, a window, an open cab) - see the note in run()")
    p.add_argument("--report", default=None)
    return p.parse_args(args)


def boundary_loops(bm, mw):
    """Connected components of the boundary-edge graph, largest first, with world-space centres."""
    remaining = {e for e in bm.edges if len(e.link_faces) == 1}
    groups = []
    while remaining:
        seed = remaining.pop()
        group = [seed]
        stack = [seed]
        while stack:
            e = stack.pop()
            for v in e.verts:
                for other in v.link_edges:
                    if other in remaining and len(other.link_faces) == 1:
                        remaining.discard(other)
                        group.append(other)
                        stack.append(other)
        pts = [mw @ v.co for e in group for v in e.verts]
        c = Vector((sum(p.x for p in pts) / len(pts), sum(p.y for p in pts) / len(pts),
                    sum(p.z for p in pts) / len(pts)))
        lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
        hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
        groups.append((len(group), c, (hi - lo), group))
    groups.sort(key=lambda g: g[0], reverse=True)
    return groups


def run(opts):
    rep = STATE["report"]
    bpy.ops.wm.open_mainfile(filepath=opts.blend)
    obj = bpy.data.objects.get(opts.object)
    if obj is None or obj.type != "MESH":
        raise SystemExit("mesh object %r not found in %s" % (opts.object, opts.blend))

    mw = obj.matrix_world.copy()
    bm = bmesh.new()
    bm.from_mesh(obj.data)

    before = boundary_loops(bm, mw)
    rep["loops_before"] = len(before)
    rep["boundary_before"] = sum(g[0] for g in before)
    log("before: %d boundary edge(s) over %d loop(s); verts=%d faces=%d"
        % (rep["boundary_before"], len(before), len(bm.verts), len(bm.faces)))
    biggest_dim = 1.0
    try:
        allpts = [mw @ v.co for v in bm.verts]
        ext = [max(p[i] for p in allpts) - min(p[i] for p in allpts) for i in range(3)]
        biggest_dim = max(max(ext), 1e-9)
    except Exception:  # noqa: BLE001
        pass
    for n, c, size, _ in before[:10]:
        diag = size.length
        log("  loop edges=%-4d centre=(%7.4f, %7.4f, %7.4f) extent=(%6.4f,%6.4f,%6.4f) "
            "diag=%.4f (%.1f%% of the model)"
            % (n, c.x, c.y, c.z, size.x, size.y, size.z, diag, 100.0 * diag / biggest_dim))

    if not before:
        log("already watertight - nothing to do")
        rep["ok"] = True
        rep["filled"] = 0
    else:
        # ---------------------------------------------------------------------------------------------
        # SIZE GATE: A BOUNDARY IS NOT NECESSARILY A HOLE.
        #
        # A ute's tray is an OPEN BOX. Filling its rim is not a repair, it is putting a lid on the vehicle -
        # and that is exactly what happened: `triangle_fill` added 1606 elements to the White_Ute and the
        # render came back with dark flat panels covering the tray and the cab. Every later stage faithfully
        # carried the damage, so the "wrecked" ute existed from stage 1 onward.
        #
        # Measured on the White_Ute, the separation is not subtle:
        #
        #     intentional openings   diag 18%, 23%, 30%, 30%, 33%, 47%, 55%, 62% of the model
        #     real defect holes      diag  1.2% and 3.6%
        #
        # and on the Sedan, whose every boundary IS a defect, the wheel holes measure 11.5-12.1%. So a
        # threshold of 15% fixes the ute without touching the car. Loops above it are reported, not filled -
        # an unfilled defect is a visible hole that can be fixed by hand, while a filled opening is a panel
        # that should not exist and is much harder to notice.
        # ---------------------------------------------------------------------------------------------
        limit = biggest_dim * opts.max_hole_diag
        small = [(n, c, size, g) for (n, c, size, g) in before if size.length <= limit]
        big = len(before) - len(small)
        if big:
            log("%d loop(s) exceed the %.0f%% size limit (max diag %.4f) - treated as intentional "
                "openings, NOT filled" % (big, opts.max_hole_diag * 100.0, limit))
            for n, c, size, _ in [x for x in before if x[2].length > limit][:6]:
                log("  keeping open: edges=%-4d diag=%.4f (%.1f%%) centre=(%7.4f,%7.4f,%7.4f)"
                    % (n, size.length, 100.0 * size.length / biggest_dim, c.x, c.y, c.z))
        rep["skipped_loops"] = big

        faces_before = len(bm.faces)
        edges = [e for (_, _, _, g) in small for e in g if len(g) >= opts.min_sides]
        try:
            result = bmesh.ops.holes_fill(bm, edges=edges, sides=0)
            log("holes_fill closed %d face(s)" % len(result.get("faces", [])))
        except Exception as exc:  # noqa: BLE001
            log("holes_fill failed: %s: %s" % (type(exc).__name__, exc))

        # Whatever is still open gets the non-planar treatment - AND THE SAME GATES: the size gate, because a
        # failed holes_fill can leave a large loop that triangle_fill would then lid, and --min-sides, so the
        # retry cannot hand triangle_fill a loop the first pass was told to keep open.
        mid = boundary_loops(bm, mw)
        mid = [(n, c, size, g) for (n, c, size, g) in mid if size.length <= limit]
        rest = [e for (_, _, _, g) in mid for e in g if len(g) >= opts.min_sides]
        if rest:
            log("%d boundary edge(s) remain under the size limit; retrying with triangle_fill" % len(rest))
            try:
                result = bmesh.ops.triangle_fill(bm, use_beauty=True, use_dissolve=False, edges=rest)
                log("triangle_fill returned %d element(s)" % len(result.get("geom", [])))
            except Exception as exc:  # noqa: BLE001
                log("triangle_fill failed: %s: %s" % (type(exc).__name__, exc))

        # Count faces from the mesh delta, not the operators' returns: triangle_fill's "geom" holds verts,
        # edges AND faces, so summing it with holes_fill's faces overstated "faces added" by roughly 3x.
        added = len(bm.faces) - faces_before

        # A THIRD STRATEGY WAS TRIED HERE AND REFUTED - DO NOT ADD IT BACK.
        #
        # The reasoning was sound: `holes_fill` and `triangle_fill` both need a CLOSED cycle of boundary
        # edges, and the 3 loops that survived them (one of 12 edges, two of 2) sit at NON-MANIFOLD vertices
        # where two shells meet, so the edges never form a cycle either filler accepts. `contextual_create`
        # is what Blender's own F key does and has no such requirement. Measured on the Sedan:
        #
        #     before contextual_create   16 boundary edges over 3 loops
        #     after                      22 boundary edges over 2 loops   <- WORSE
        #
        # It created a face from all 16 edges and 19 verts at once and left a single 21-edge boundary loop
        # where there had been a 12, a 2 and a 2. The two 2-edge loops are not holes at all - they are two
        # edges sharing both endpoints, i.e. a doubled edge, which no face can close and which this counts
        # as boundary. Treating them as fillable geometry is what turned a small defect into a larger one.
        #
        # 16 edges out of 15,424 (0.1%), all confined to the nose, the tail and one side panel, is the
        # honest end state. The remaining loops are reported, not forced.

        bm.to_mesh(obj.data)
        bm.free()
        obj.data.update()

        bm = bmesh.new()
        bm.from_mesh(obj.data)
        after = boundary_loops(bm, mw)
        rep["loops_after"] = len(after)
        rep["boundary_after"] = sum(g[0] for g in after)
        rep["filled"] = len(before) - len(after)
        log("after:  %d boundary edge(s) over %d loop(s)  (faces added: %d)"
            % (rep["boundary_after"], len(after), added))
        for n, c, size, _ in after[:8]:
            log("  STILL OPEN edges=%-4d diag=%.4f centre=(%7.4f, %7.4f, %7.4f)"
                % (n, size.length, c.x, c.y, c.z))

        if opts.recalc_normals:
            bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
            bm.to_mesh(obj.data)
            obj.data.update()
            log("recalculated face normals (opt-in)")
            rep["recalc_normals"] = True

        bm.free()
        rep["ok"] = True

    rep["verts"] = len(obj.data.vertices)
    rep["polys"] = len(obj.data.polygons)
    ngons = [p for p in obj.data.polygons if len(p.vertices) > 4]
    rep["ngons"] = len(ngons)
    log("final: verts=%d polys=%d" % (rep["verts"], rep["polys"]))
    if ngons:
        log("%d n-gon(s) in the final mesh (largest %d sides) - this stage does not triangulate, so an "
            "untriangulated FBX cannot compute tangents for them"
            % (len(ngons), max(len(p.vertices) for p in ngons)))

    os.makedirs(os.path.dirname(os.path.abspath(opts.out)), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=opts.out)
    log("SAVED %s (%.1f MB)" % (opts.out, os.path.getsize(opts.out) / 1024 / 1024))
    log("DONE_FILL")


def main():
    opts = parse_opts()
    run(opts)
    path = opts.report or (os.path.splitext(opts.out)[0] + ".fill.json")
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(STATE["report"], fh, indent=2)
    print("[fill] report: %s" % path)


main()
