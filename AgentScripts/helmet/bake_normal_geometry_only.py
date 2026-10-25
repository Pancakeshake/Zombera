"""Bake the source helmet's GEOMETRY normals onto the prepared 64-island atlas (no normal texture).

    blender -b clothes-fit\helmet\rebake-2048\helmet-bake-target.blend \
        --python AgentScripts\helmet\bake_normal_geometry_only.py -- ^
        --target "Swat Helmet" --source "Swat Helmet_decision" ^
        --out "clothes-fit\helmet\authored" --res 2048 --margin 512

WHY. The shipping normal map was baked with the source material's normal-map texture connected, so it
inherited that texture's per-fragment surface tilts - measured, that is the larger half of the helmet's
blotchy shading (TEXTURE.md: disconnecting the normal map removed most of it, while the untextured pass was
perfectly smooth).

The source's normal *texture* is another collage, so re-baking through it reproduces the same problem.
Unlinking the Normal input before the bake leaves Cycles baking the source's own surface orientation, which
is consistent across the whole shell. That is the form the low-poly retopo shell is missing; the fine
micro-detail is added separately by `combine_normal_maps.py` from the authored height field.

The one documented trap this reproduces rather than re-learns: hold the upstream SOCKET, not the `NodeLink`,
when restoring a removed link - a removed link's RNA is invalidated and touching it raises
`ReferenceError: StructRNA of type NodeLink has been removed`.
"""

import argparse
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--target", default="Swat Helmet")
p.add_argument("--source", default="Swat Helmet_decision")
p.add_argument("--out", required=True)
p.add_argument("--res", type=int, default=2048)
p.add_argument("--margin", type=int, default=512)
opts = p.parse_args(args)


def log(m):
    print("[geom-normal] %s" % m, flush=True)


target = bpy.data.objects.get(opts.target)
source = bpy.data.objects.get(opts.source)
if target is None or source is None:
    raise SystemExit("missing %r or %r" % (opts.target, opts.source))
uv = target.data.uv_layers.active
if uv is None:
    raise SystemExit("target has no UV layer - run prepare_helmet_smart.py first")
log("target %r uv %r loops %d" % (target.name, uv.name, len(uv.data)))

# ---- unlink the source's normal texture so only geometry is baked
src_mat = next((m for m in source.data.materials if m and m.use_nodes), None)
if src_mat is None:
    raise SystemExit("source has no node material")
bsdf = next((n for n in src_mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
saved_normal_socket = None
if bsdf is not None and bsdf.inputs["Normal"].is_linked:
    saved_normal_socket = bsdf.inputs["Normal"].links[0].from_socket
    src_mat.node_tree.links.remove(bsdf.inputs["Normal"].links[0])
    log("unlinked the source normal texture (%r) - baking geometry only" % src_mat.name)
else:
    log("source normal input was not linked - already geometry only")

# ---- make the source's own normals trustworthy before baking them
#
# MEASURED FAILURE: the geometry-only bake came back with 16.7% of the COVERED texels tilted more than 75
# degrees (p95 = 146 deg) - a normal map that renders as black/inside-out patches. Two causes were ruled out
# or fixed in turn:
#   * the source carried CUSTOM SPLIT NORMALS from the scan (`has_custom_normals=True`); clearing them and
#     calling `normals_make_consistent(inside=False)` dropped the median tilt 19.7 -> 7.3 deg but left the
#     bad fraction at 16.8%. The operator's "outside" heuristic is ambiguous on a mesh made of several open
#     patches (brim, ear pads, mask), so it cannot be trusted to orient them.
#   * what does work is a geometric test per face: shoot a ray along the face normal from just outside the
#     face. If it immediately hits the same mesh, that face is pointing INTO the shell and gets flipped.
import bmesh  # noqa: E402
from mathutils.bvhtree import BVHTree  # noqa: E402

bm = bmesh.new()
bm.from_mesh(source.data)
bm.faces.ensure_lookup_table()
bm.normal_update()
verts = [v.co.copy() for v in bm.verts]
polys = [[v.index for v in f.verts] for f in bm.faces]
bvh = BVHTree.FromPolygons(verts, polys, all_triangles=False, epsilon=0.0)
flipped = 0
for f in bm.faces:
    n = f.normal.copy()
    if n.length < 1e-9:
        continue
    origin = f.calc_center_median() + n * 1e-4
    hit = bvh.ray_cast(origin, n, 0.02)
    if hit[0] is not None and hit[3] is not None:
        f.normal_flip()
        flipped += 1
bm.to_mesh(source.data)
bm.free()
source.data.update()
log("flipped %d/%d inward-facing source faces (self-intersection test)"
    % (flipped, len(source.data.polygons)))

# ---- bake target image on the target's own material
if not target.data.materials:
    raise SystemExit("target has no material to hold the bake image")
mat = target.data.materials[0]
img = bpy.data.images.new("%s_geom_normal" % opts.target, width=opts.res, height=opts.res, alpha=False)
node = mat.node_tree.nodes.new("ShaderNodeTexImage")
node.image = img
for other in mat.node_tree.nodes:
    other.select = False
node.select = True
mat.node_tree.nodes.active = node

deps = bpy.context.evaluated_depsgraph_get()
size = target.dimensions.copy()
log("target dimensions %s -> cage extrusion %.5f m"
    % (tuple(round(v, 4) for v in size), max(size) * 0.02))

bpy.ops.object.select_all(action="DESELECT")
target.select_set(True)
source.select_set(True)
bpy.context.view_layer.objects.active = target

scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = 4
scene.cycles.use_denoising = False
scene.render.bake.margin = opts.margin
scene.render.bake.use_clear = True
scene.render.bake.normal_space = "TANGENT"
source.hide_render = False

bpy.ops.object.bake(type="NORMAL", use_selected_to_active=True,
                    cage_extrusion=max(size) * 0.02, use_clear=True, margin=opts.margin)

if saved_normal_socket is not None:
    src_mat.node_tree.links.new(saved_normal_socket, bsdf.inputs["Normal"])
    log("restored the source normal texture")

os.makedirs(opts.out, exist_ok=True)
path = os.path.join(os.path.abspath(opts.out), "Swat Helmet_normal_geometry_%d.png" % opts.res)
img.filepath_raw = path
img.file_format = "PNG"
img.save()
log("SAVED %s" % path)

# Report how much tilt the geometry bake carries: a flat map would mean the shell lost its form.
import numpy as np  # noqa: E402
px = np.empty(opts.res * opts.res * 4, dtype=np.float32)
img.pixels.foreach_get(px)
n = px.reshape(-1, 4)[:, :3] * 2.0 - 1.0
ln = np.linalg.norm(n, axis=1)
ok = ln > 0.2
tilt = np.degrees(np.arccos(np.clip(n[ok, 2] / np.maximum(ln[ok], 1e-9), -1, 1)))
log("geometry normal: %d painted texels, tilt p50=%.1f p95=%.1f max=%.1f deg"
    % (int(ok.sum()), np.percentile(tilt, 50), np.percentile(tilt, 95), tilt.max()))
log("DONE_GEOM_NORMAL")
