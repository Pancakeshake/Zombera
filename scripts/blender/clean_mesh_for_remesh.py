"""Clean a mesh before remeshing: join coincident vertices, drop loose geometry, recalc normals.

Measured motivation: Quad Remesher returned 6,486 polys against a target of 1,000 on the SWAT, while the
same settings gave the Nurse 1,108 from a comparable mesh. Duplicate vertices at the seams of a model
assembled from many pieces (armour panels, straps, pouches) leave the remesher seeing many disconnected
surfaces, and a budget fitted to surface area then lands nowhere near the requested count.

This reports what it changed, so "cleaned" is a measurement rather than a hope.

Usage:
    blender -b --factory-startup --python scripts/blender/clean_mesh_for_remesh.py -- ^
        --blend <in.blend> --output <out.blend> [--object char1] [--merge-dist 1e-4]
"""
import argparse
import sys

import bmesh
import bpy


def log(m):
    print("[clean] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="clean_mesh_for_remesh")
    p.add_argument("--blend", required=True)
    p.add_argument("--output", required=True)
    p.add_argument("--object", default=None)
    p.add_argument("--merge-dist", type=float, default=1e-4)
    return p.parse_args(args)


def stats(obj):
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    loose_v = sum(1 for v in bm.verts if not v.link_edges)
    loose_e = sum(1 for e in bm.edges if not e.link_faces)
    nonman = sum(1 for e in bm.edges if not e.is_manifold)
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
                o = e.other_vert(cur)
                if o.index not in seen:
                    stack.append(o)
    out = {"verts": len(bm.verts), "faces": len(bm.faces), "shells": shells,
           "loose_verts": loose_v, "loose_edges": loose_e, "non_manifold": nonman}
    bm.free()
    return out


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    obj = bpy.data.objects.get(opts.object) if opts.object else None
    if obj is None:
        obj = next((o for o in bpy.data.objects if o.type == "MESH"), None)
    if obj is None:
        raise SystemExit("no mesh")

    before = stats(obj)
    log("before: %s" % before)

    bm = bmesh.new()
    bm.from_mesh(obj.data)

    # bmesh.ops.remove_doubles returns None in this Blender version, so the effect is measured by
    # comparing vertex counts either side rather than by reading a result dict.
    verts_before_merge = len(bm.verts)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=opts.merge_dist)
    log("remove_doubles(dist=%g) merged %d vertices"
        % (opts.merge_dist, verts_before_merge - len(bm.verts)))

    loose_v = [v for v in bm.verts if not v.link_edges]
    if loose_v:
        bmesh.ops.delete(bm, geom=loose_v, context="VERTS")
        log("deleted %d loose vertices" % len(loose_v))

    loose_e = [e for e in bm.edges if not e.link_faces]
    if loose_e:
        bmesh.ops.delete(bm, geom=loose_e, context="EDGES")
        log("deleted %d loose edges" % len(loose_e))

    # A remesher reads normals; inconsistent ones make it treat a smooth surface as creased.
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)

    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()

    after = stats(obj)
    log("after : %s" % after)
    log("delta : verts %+d  faces %+d  shells %+d"
        % (after["verts"] - before["verts"], after["faces"] - before["faces"],
           after["shells"] - before["shells"]))

    bpy.ops.wm.save_as_mainfile(filepath=opts.output)
    log("saved %s" % opts.output)
    log("DONE_CLEAN")


main()
