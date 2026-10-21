"""Find why Quad Remesher overshoots on this mesh, by testing one variable at a time.

Measured: the SWAT remesh returns 6,486 polys against a target of 1,000, while the Nurse at identical
settings returns 1,108. A 6x overshoot means the engine is not honouring the budget, and the candidates
are all testable in one run:

  * a stale/duplicate scene datablock from a previous remesh in the same file
  * mesh hygiene - degenerate faces, loose geometry, non-manifold edges, disconnected shells
  * the budget actually being read from a different property than the one being set

Each case remeshes a fresh load of the source, so no run can influence the next.

Usage:
    blender -b --factory-startup --python scripts/blender/diagnose_remesh_budget.py -- ^
        --input <source.blend> --object char1 [--out-dir <dir>]
"""
import argparse
import os
import shutil
import sys
import tempfile

import bpy


def log(m):
    print("[diag] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="diagnose_remesh_budget")
    p.add_argument("--input", required=True)
    p.add_argument("--object", default=None)
    p.add_argument("--targets", default="1000")
    p.add_argument("--out-dir", default=None)
    return p.parse_args(args)


def load(input_path, obj_name):
    bpy.ops.wm.open_mainfile(filepath=input_path)
    obj = bpy.data.objects.get(obj_name) if obj_name else None
    if obj is None:
        obj = next((o for o in bpy.data.objects if o.type == "MESH"), None)
    if obj is None:
        raise SystemExit("no mesh in %s" % input_path)
    return obj


def hygiene(obj):
    """Report the mesh problems that make a remesher ignore its budget."""
    import bmesh
    me = obj.data
    bm = bmesh.new()
    bm.from_mesh(me)

    loose_verts = sum(1 for v in bm.verts if not v.link_edges)
    loose_edges = sum(1 for e in bm.edges if not e.link_faces)
    non_manifold = sum(1 for e in bm.edges if not e.is_manifold)
    degenerate = sum(1 for f in bm.faces if f.calc_area() < 1e-9)
    tris = sum(1 for f in bm.faces if len(f.verts) == 3)
    quads = sum(1 for f in bm.faces if len(f.verts) == 4)
    ngons = sum(1 for f in bm.faces if len(f.verts) > 4)

    # Count disconnected shells by flood filling through shared vertices.
    seen = set()
    shells = 0
    for v in bm.verts:
        if v.index in seen:
            continue
        shells += 1
        stack = [v]
        while stack:
            cur = stack.pop()
            if cur.index in seen:
                continue
            seen.add(cur.index)
            for e in cur.link_edges:
                other = e.other_vert(cur)
                if other.index not in seen:
                    stack.append(other)

    # Scale of the mesh matters: a remesher budget is fitted to surface area.
    dims = tuple(round(v, 4) for v in obj.dimensions)
    bm.free()
    log("    hygiene: verts=%d faces=%d (tri=%d quad=%d ngon=%d)"
        % (len(me.vertices), len(me.polygons), tris, quads, ngons))
    log("             loose_verts=%d loose_edges=%d non_manifold_edges=%d degenerate_faces=%d shells=%d"
        % (loose_verts, loose_edges, non_manifold, degenerate, shells))
    log("             object dims=%s scale=%s" % (dims, tuple(round(v, 5) for v in obj.scale)))
    return {"shells": shells, "non_manifold": non_manifold, "degenerate": degenerate,
            "loose_verts": loose_verts, "loose_edges": loose_edges}


def cleanup(obj):
    """Join coincident vertices and drop loose geometry - the standard pre-remesh tidy."""
    import bmesh
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    loose = [v for v in bm.verts if not v.link_edges]
    if loose:
        bmesh.ops.delete(bm, geom=loose, context="VERTS")
    loose_e = [e for e in bm.edges if not e.link_faces]
    if loose_e:
        bmesh.ops.delete(bm, geom=loose_e, context="EDGES")
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()


def run_remesh(obj, target, out_blend, label):
    """Drive qremesher and wait for the engine, then report the polys it produced."""
    scene = bpy.context.scene
    q = scene.qremesher
    q.target_count = target
    q.adaptive_size = 50.0
    q.adapt_quad_count = False
    q.use_materials = True
    q.use_normals = True
    q.autodetect_hard_edges = True
    q.symmetry_x = True
    q.symmetry_y = False
    q.symmetry_z = False
    q.hide_input = False

    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj

    temp_root = os.path.join(os.environ.get("TEMP", "/tmp"), "Exoside", "QuadRemesher", "Blender")
    progress = os.path.join(temp_root, "progress.txt")
    retopo = os.path.join(temp_root, "retopo.fbx")
    for stale in (progress, retopo):
        try:
            os.remove(stale)
        except OSError:
            pass

    log("  [%s] budget=%d ..." % (label, target))
    bpy.ops.qremesher.remesh()

    # The addon polls this file on a timer; a background script has to do the waiting itself.
    import time
    deadline = time.time() + 600
    value = None
    while time.time() < deadline:
        bpy.context.view_layer.update()
        try:
            with open(progress, "r", encoding="utf-8", errors="replace") as fh:
                first = fh.readline().strip()
            value = float(first) if first else None
        except OSError:
            value = None
        if value is not None and (value >= 2.0 or value < 0):
            break
        time.sleep(0.25)

    log("  [%s] progress=%s" % (label, value))
    if not os.path.exists(retopo):
        log("  [%s] FAILED: no retopo.fbx produced" % label)
        return None

    before = set(o.name for o in bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=retopo)
    new = [o for o in bpy.data.objects if o.name not in before and o.type == "MESH"]
    if not new:
        log("  [%s] FAILED: retopo.fbx imported nothing new" % label)
        return None
    res = new[-1]
    log("  [%s] -> '%s' verts=%d polys=%d   (target %d, %+.0f%%)"
        % (label, res.name, len(res.data.vertices), len(res.data.polygons), target,
           100.0 * (len(res.data.polygons) - target) / target))
    if out_blend:
        bpy.ops.wm.save_as_mainfile(filepath=out_blend)
        log("  [%s] saved %s" % (label, out_blend))
    return res


def main():
    opts = parse_opts()
    targets = [int(t) for t in opts.targets.split(",") if t.strip()]

    # --- A: straight remesh, nothing touched
    obj = load(opts.input, opts.object)
    log("A: unmodified source")
    hygiene(obj)
    run_remesh(obj, targets[0], None, "A-unmodified")

    # --- B: after a hygiene pass
    obj = load(opts.input, opts.object)
    log("B: after remove_doubles + loose geometry cleanup")
    cleanup(obj)
    hygiene(obj)
    run_remesh(obj, targets[0], None, "B-cleaned")

    # --- C: is the budget read from the scene property at all? Set two different values back to back.
    for extra in targets[1:] or [2000]:
        obj = load(opts.input, opts.object)
        cleanup(obj)
        log("C: cleaned, different budget")
        run_remesh(obj, extra, None, "C-%d" % extra)

    log("DONE_DIAG")


main()
