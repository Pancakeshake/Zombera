"""A12: rebuild a tight glove source from the body's own hand so the shell clears every finger at rest.

  blender --background <build383 fitted.blend> --python scripts/blender/glove_shell_source.py -- \
      --garment Rubber_Gloves --out <run>/src/Rubber_Gloves_shell.blend [--clearance 0.0025]
  blender --background --factory-startup --python scripts/blender/glove_shell_source.py -- --self-check

Why: the shipped glove (and QR) curl their fingers into a crumple at the knuckles while the UMA rest fingers are
straight, so the body's fingers stand 40-50 mm out of the shell; pushing the authored tips out cannot grow tubes
that long. The new source takes the body faces under the glove (hand + finger weight > 0.5, or within --cover of
<garment>_M) and moves each vertex out along its normal to the shipped glove where the glove stands off the
body (cuff, back of hand; capped at --max-offset), else to --clearance, smoothed so the knuckle line has no step.
The result is in the shipped (_M) frame: probe it with --candidate-frame shipped. The opened master is never saved.
A13: --bake-source-out writes <garment>_M (posed, unparented) as the stage-2 bake source in that same frame.
"""
import argparse
import os
import re
import sys

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import probe_pose_fit as ppf  # noqa: E402


def log(msg):
    print("[glove-shell] %s" % msg, flush=True)


def parse_args(argv):
    argv = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="glove_shell_source")
    p.add_argument("--garment", default="Rubber_Gloves")
    p.add_argument("--out")
    p.add_argument("--clearance", type=float, default=0.0025, help="metres off the body where the glove is tighter")
    p.add_argument("--cover", type=float, default=0.012, help="body verts this close to <garment>_M are covered")
    p.add_argument("--max-offset", type=float, default=0.015, help="cap (m) on following the glove off the body")
    p.add_argument("--smooth", type=int, default=6, help="neighbour-average passes over the offsets")
    p.add_argument("--self-check", action="store_true")
    p.add_argument("--bake-source-out", help="A13: also save the textured fitted glove, the shell's bake source")
    return p.parse_args(argv)


def smooth_offsets(offset, edges, passes, floor):
    """Average each offset with its neighbours, never below `floor`."""
    for _ in range(passes):
        total, count = offset.copy(), np.ones(len(offset))
        np.add.at(total, edges[:, 0], offset[edges[:, 1]])
        np.add.at(total, edges[:, 1], offset[edges[:, 0]])
        np.add.at(count, edges.ravel(), 1)
        offset = np.maximum(total / count, floor)
    return offset


def hand_mask(body, glove_tree, coords, cover):
    groups = {g.index for g in body.vertex_groups if "Hand" in g.name}
    mask = np.zeros(len(coords), dtype=bool)
    for v in body.data.vertices:
        if sum(g.weight for g in v.groups if g.group in groups) > 0.5:
            mask[v.index] = True
    for i, c in enumerate(coords):
        if not mask[i] and glove_tree.find_nearest(Vector(c), cover)[0] is not None:
            mask[i] = True
    return mask


def follow_glove(glove_tree, coords, normals, opts):
    """Per-vertex offset: distance out along the normal to the shipped glove, else the clearance."""
    out = np.full(len(coords), opts.clearance)
    for i, (c, n) in enumerate(zip(coords, normals)):
        hit, _n, _f, dist = glove_tree.ray_cast(Vector(c), Vector(n), opts.max_offset)
        if hit is not None:
            out[i] = max(opts.clearance, dist)
    return out


def finger_clearance(shell_co, polys, fingers):
    """Smallest distance (m) a body finger vertex keeps inside the shell; negative = through it.
    shortcut: nearest face can be a touching neighbour finger's shell, so this under-reads in finger crevices."""
    tree = BVHTree.FromPolygons([Vector(c) for c in shell_co], polys)
    worst = 1.0
    for p in fingers:
        loc, normal, _f, _d = tree.find_nearest(Vector(p), 0.05)
        worst = min(worst, 1.0 if loc is None else -(Vector(p) - loc).dot(normal))
    return worst


def build(opts):
    rig, body = bpy.data.objects[ppf.RIG], bpy.data.objects[ppf.BODY]
    ref = bpy.data.objects[opts.garment + "_M"]
    ppf.set_pose(rig, "apose")
    ev = body.evaluated_get(bpy.context.evaluated_depsgraph_get())
    me = ev.to_mesh()
    mw = body.matrix_world
    coords = np.array([tuple(mw @ v.co) for v in me.vertices])
    normals = np.array([tuple((mw.to_3x3() @ v.normal).normalized()) for v in me.vertices])
    polys = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    glove_tree = BVHTree.FromPolygons([Vector(c) for c in ppf.world_coords(ref)],
                                      [tuple(p.vertices) for p in ref.data.polygons])
    mask = hand_mask(body, glove_tree, coords, opts.cover)
    keep = [p for p in polys if all(mask[v] for v in p)]
    used = sorted({v for p in keep for v in p})
    remap = {v: i for i, v in enumerate(used)}
    faces = [tuple(remap[v] for v in p) for p in keep]
    edges = np.array(sorted({tuple(sorted((f[k], f[(k + 1) % len(f)]))) for f in faces for k in range(len(f))}))
    offset = follow_glove(glove_tree, coords[used], normals[used], opts)
    offset = smooth_offsets(offset, edges, opts.smooth, opts.clearance)
    shell = coords[used] + normals[used] * offset[:, None]
    fingers = coords[[v.index for v in body.data.vertices
                      if any("Finger" in body.vertex_groups[g.group].name and g.weight > 0.5 for g in v.groups)]]
    worst = finger_clearance(shell, faces, fingers)
    log("SHELL verts=%d faces=%d offset median=%.1fmm max=%.1fmm finger_verts=%d worst_finger_clear=%.1fmm"
        % (len(used), len(faces), np.median(offset) * 1000, offset.max() * 1000, len(fingers), worst * 1000))
    mesh = bpy.data.meshes.new(opts.garment + "_shell")
    mesh.from_pydata(shell.tolist(), [], faces)
    mesh.update()
    return mesh, worst


def save_bake_source(garment, path):
    """Stage 2 bakes from the textured fitted glove (<garment>_M at the A-pose), which the shell was built to follow,
    so the bake pair shares one frame. No QR mesh or frame is involved."""
    ref = bpy.data.objects[garment + "_M"]
    co = np.asarray(ppf.world_coords(ref))
    mesh = ref.data.copy()
    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    obj = bpy.data.objects.new(garment, mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.shape_key_clear()  # the posed coords below already include any shape keys
    bpy.data.orphans_purge(do_recursive=True)
    for image in bpy.data.images:  # the glove's maps are an earlier bake's "<g>_<map>_2048.png": free those names for this bake
        image.name = "src_" + re.sub(r"\.\d{3}$", "", image.name)
    mesh.vertices.foreach_set("co", co.ravel())
    mesh.update()
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=path, copy=True)
    log("BAKE_SOURCE verts=%d out=%s" % (len(co), path))


def main():
    opts = parse_args(sys.argv)
    if opts.self_check:
        got = smooth_offsets(np.array([0.0, 0.0, 0.009]), np.array([[0, 1], [1, 2]]), 1, 0.002)
        assert np.allclose(got, [0.002, 0.003, 0.0045]), got
        print("SELF_CHECK ok=True", flush=True)
        return 0
    if not opts.out:
        raise SystemExit("--out is required")
    mesh, _worst = build(opts)
    if opts.bake_source_out:
        mesh.use_fake_user = True  # the shell mesh has no object yet, so the purge in save_bake_source would drop it
        save_bake_source(opts.garment, opts.bake_source_out)
        mesh.use_fake_user = False
    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    obj = bpy.data.objects.new(opts.garment, mesh)  # link before the purge or the new mesh is an orphan too
    bpy.context.scene.collection.objects.link(obj)
    bpy.data.orphans_purge(do_recursive=True)
    os.makedirs(os.path.dirname(os.path.abspath(opts.out)), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=opts.out, copy=True)
    log("GLOVE_SHELL_DONE out=%s" % opts.out)
    return 0


if __name__ == "__main__":
    sys.exit(main())
