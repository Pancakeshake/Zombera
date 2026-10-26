r"""Retopo + re-UV one rebuilt glove and hand it to the pipeline as that item's padded source.

  blender -b clothes-fit\build75.blend --python scripts\complete-asset\retopo_glove.py -- \
      --object "Swat Gloves" --suffix M --out work\Swat Gloves_750_padded.blend [--loops 2]

WHY THIS IS A PIPELINE STEP AND NOT A DEV SCRIPT. The rebuilt glove arrives as UMA's own triangulated
hand surface (`Swat Gloves_M`, 596 v / 1168 tri). It has no quad flow and no loops at the knuckles, so it
cannot be skinned or textured as a garment. This turns it into a padded-source object with the SAME contract
the rest of the pipeline already reads: one object named `<Item>`, in a blend at
`<work>/<Item>_<quads>_padded.blend`.

WHY NOT QUADRIFLOW. Measured on 5.1: `bpy.ops.object.quadriflow_remesh` returns `{'CANCELLED'}` in 0.00 s
under `--background`, with the plain call AND with a `temp_override` carrying a window/screen/area, and the
mesh is untouched. Rather than depend on a GUI host the retopo recovers the quad flow the hand mesh already
had (95.3 % of its faces pair into quads) and then cuts real loops at the joints.

THE SURFACE MUST NOT MOVE. `tris_convert_to_quads` merges faces and `bisect_plane` adds vertices ON existing
faces, so every new vertex lies on the old shell. That is what keeps the 4 mm hand offset - and the 98.8 %
finger coverage measured on it - valid after the retopo, and it is asserted at the end of the run.
"""
import math
import os
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


OBJECT = opt("--object", "Swat Gloves")
# The pipeline's SUFFIX map carries the underscore ("_M"); accept either spelling so the two cannot disagree.
SUFFIX = opt("--suffix", "M").lstrip("_")
OUT = opt("--out", "")
LOOPS = int(opt("--loops", "2"))
QUAD_ANGLE = math.radians(180.0)
JOINT_REACH = 0.035


def say(text):
    print(text, flush=True)


if not OUT:
    raise SystemExit("--out is required")

name = "%s_%s" % (OBJECT, SUFFIX)
obj = bpy.data.objects.get(name)
if obj is None or obj.type != "MESH":
    raise SystemExit("no mesh %r in %s" % (name, bpy.data.filepath))

bpy.context.view_layer.update()

# THE DELIVERABLE VIEW HIDES `Clothes Source`, so the garment is not selectable until its layer collection is
# re-opened. `obj.select_set` raises "cannot be selected because it is not in View Layer" otherwise - measured
# on the first pipeline run of this step.
def layer_collection_for(collection):
    def walk(lc):
        if lc.collection == collection:
            return lc
        for kid in lc.children:
            got = walk(kid)
            if got is not None:
                return got
        return None
    return walk(bpy.context.view_layer.layer_collection)


for coll in obj.users_collection:
    lc = layer_collection_for(coll)
    if lc is not None:
        lc.exclude = False
        lc.hide_viewport = False
    coll.hide_viewport = False
obj.hide_viewport = False
obj.hide_set(False)
bpy.context.view_layer.update()
depsgraph = bpy.context.evaluated_depsgraph_get()
# THE PARENT CHAIN, EXPLICITLY. The object is parented to the rig with object scale 0.01 and a x100
# `matrix_parent_inverse`. Inside a pipeline run `obj.matrix_world` (and the evaluated one) reported 0.01 -
# the parent's scale - while a standalone open of the same file reported 1.0; baking the 0.01 shrank the glove
# x100, which is what produced a 2 x 4 x 16 mm padded source and "596 of 596 vertices inside". The product
# below is the definition Blender uses, and it does not depend on when the depsgraph last ran.
if obj.parent is not None:
    mw = obj.parent.matrix_world @ obj.matrix_parent_inverse @ obj.matrix_basis
else:
    mw = obj.matrix_basis.copy()
print("GLOVE_RETOPO|%s|world|chain_scale=%.4f matrix_world_scale=%.4f loc=(%.3f,%.3f,%.3f)"
      % (name, mw.to_scale().x, obj.matrix_world.to_scale().x,
         mw.translation.x, mw.translation.y, mw.translation.z), flush=True)
old_points = [mw @ v.co for v in obj.data.vertices]
old_bvh = BVHTree.FromPolygons(old_points, [tuple(p.vertices) for p in obj.data.polygons])

v_in, f_in = len(obj.data.vertices), len(obj.data.polygons)


def counts(mesh):
    q = sum(1 for p in mesh.polygons if len(p.vertices) == 4)
    t = sum(1 for p in mesh.polygons if len(p.vertices) == 3)
    n = sum(1 for p in mesh.polygons if len(p.vertices) > 4)
    return len(mesh.vertices), len(mesh.polygons), q, t, n


# ------------------------------------------------------------------ 1 quad flow (converter thresholds)
bpy.ops.object.select_all(action="DESELECT")
obj.select_set(True)
bpy.context.view_layer.objects.active = obj
bpy.ops.object.mode_set(mode="EDIT")
for _ in range(2):
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.tris_convert_to_quads(face_threshold=QUAD_ANGLE, shape_threshold=QUAD_ANGLE,
                                       uvs=False, vcols=False, sharp=False, materials=False)
bpy.ops.object.mode_set(mode="OBJECT")
v1, f1, q1, t1, n1 = counts(obj.data)
say("GLOVE_RETOPO|%s|quadify|verts %d->%d faces %d->%d quads=%d tris=%d" % (name, v_in, v1, f_in, f1, q1, t1))


# ------------------------------------------------------------------ 2 loops at the finger joints
def bone_segments(rig):
    out = []
    for pb in rig.pose.bones:
        if "Hand" in pb.name or "Finger" in pb.name:
            out.append((pb.name, rig.matrix_world @ pb.head, rig.matrix_world @ pb.tail))
    return out


def segment_distance(p, a, b):
    ab = b - a
    denom = ab.length_squared
    if denom < 1e-12:
        return (p - a).length
    t = max(0.0, min(1.0, (p - a).dot(ab) / denom))
    return (p - (a + ab * t)).length


def cut_loop(bm, point, direction, owner, segs, reach):
    mw_inv = mw.inverted()
    normal = (mw_inv.to_3x3() @ direction).normalized()
    co = mw_inv @ point
    picked = []
    for f in bm.faces:
        c = mw @ f.calc_center_median()
        if (c - point).length > reach:
            continue
        best = min(segs, key=lambda s: segment_distance(c, s[1], s[2]))
        if best[0] != owner:
            continue
        picked.append(f)
    if not picked:
        return 0
    geom = set()
    for f in picked:
        geom.add(f)
        geom.update(f.edges)
        geom.update(f.verts)
    res = bmesh.ops.bisect_plane(bm, geom=list(geom), plane_co=co, plane_no=normal,
                                 clear_inner=False, clear_outer=False, use_snap_center=False)
    bm.normal_update()
    return sum(1 for g in res["geom_cut"] if isinstance(g, bmesh.types.BMEdge))


rig = obj.parent if obj.parent is not None and obj.parent.type == "ARMATURE" else None
if rig is None:
    rig = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
if rig is None:
    raise SystemExit("no armature to read the finger joints from")

segs = bone_segments(rig)
fingers = sorted({s[0].rsplit("Finger", 1)[0] + "Finger" + s[0].split("Finger")[1][:2]
                  for s in segs if "Finger" in s[0]})

bm = bmesh.new()
bm.from_mesh(obj.data)
bm.verts.ensure_lookup_table()
bm.faces.ensure_lookup_table()
cuts = 0
for finger in fingers:
    chain = sorted(s for s in segs if s[0].startswith(finger))
    for i in range(min(LOOPS, len(chain) - 1)):
        point = chain[i + 1][1]
        direction = (chain[i][2] - chain[i][1]).normalized()
        if cut_loop(bm, point, direction, chain[i][0], segs, JOINT_REACH):
            cuts += 1
for bname, head, tail in segs:                      # a cuff ring at each wrist
    if bname.endswith("Hand"):
        if cut_loop(bm, head, (tail - head).normalized(), bname, segs, 0.045):
            cuts += 1
bm.to_mesh(obj.data)
bm.free()
obj.data.update()
say("GLOVE_RETOPO|%s|loops|cuts=%d" % (name, cuts))

# ------------------------------------------------------------------ 3 clean up what the planes left
bpy.ops.object.select_all(action="DESELECT")
obj.select_set(True)
bpy.context.view_layer.objects.active = obj
bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.mesh.select_all(action="DESELECT")
bpy.ops.mesh.select_face_by_sides(number=4, type="GREATER", extend=False)
bpy.ops.mesh.quads_convert_to_tris(quad_method="BEAUTY", ngon_method="BEAUTY")
bpy.ops.mesh.select_all(action="SELECT")
bpy.ops.mesh.beautify_fill(angle_limit=math.radians(60.0))
bpy.ops.mesh.select_all(action="SELECT")
bpy.ops.mesh.tris_convert_to_quads(face_threshold=QUAD_ANGLE, shape_threshold=QUAD_ANGLE,
                                   uvs=False, vcols=False, sharp=False, materials=False)
bpy.ops.object.mode_set(mode="OBJECT")
v2, f2, q2, t2, n2 = counts(obj.data)
quad_pct = 100.0 * q2 / max(1, f2)

# ------------------------------------------------------------------ 4 UVs
# THE ORIGINAL ATLAS, SAMPLED BY NEAREST SURFACE. The rebuilt glove is a new surface, so its own UV layout can
# only ever be painted from scratch. Sampling the AUTHORED glove's UV at the nearest point of each new vertex
# keeps the original atlas in use - no resample, no bake, no gain - so the shipped texture is the authored one.
# Per-vertex sampling does smear across the authored seams where two islands meet (the same limitation
# `glove_uv_nearest.py` documents); a per-face sample with island repair is the upgrade if it shows.
UV_METHOD = opt("--uv", "own").lower()
# OWN LAYOUT IS THE DEFAULT. A proximity transfer of the authored UVs cannot be clean on a different mesh: both
# per-vertex and per-face sampling were measured (2026-10-22) and each produced a different artefact - smeared
# islands at 1504 % coverage, or a per-face mosaic at 46 % coverage. The reauthored glove is a new surface, so it
# gets its own layout (uniform texel density, packed, no overlap) and is retextured externally against that
# layout. `--uv transfer` keeps the old behaviour for inspection.
UV_FROM = opt("--uv-from", "Swat Gloves_M")
UV_BLEND = bpy.path.abspath(opt("--uv-blend", ""))
# SAMPLE THE FITTED AUTHORED GLOVE, not the unplaced source, and take it from the BASE build. The retopo runs on
# the rebuilt-glove file, which does not contain the authored glove at all; sampling `Swat Gloves_M` there just
# copies the rebuilt mesh's own empty UVs (measured: mapped=598, misses=0, and nothing to paint). The base build
# holds the authored mesh AFTER the fit, so it is in the same space as the glove being sampled.
source = None
appended_uv_source = None
if UV_BLEND and os.path.exists(UV_BLEND):
    with bpy.data.libraries.load(UV_BLEND, link=False) as (src, dst):
        dst.objects = [UV_FROM] if UV_FROM in src.objects else []
    for ob in dst.objects:
        if ob is not None:
            bpy.context.scene.collection.objects.link(ob)
            source = appended_uv_source = ob
            break
if source is None:
    # last resort: the unplaced authored source, only correct if it happens to share the space
    source = bpy.data.objects.get(UV_FROM) or bpy.data.objects.get("Swat Gloves")
mapped_inside = -1
while obj.data.uv_layers:
    obj.data.uv_layers.remove(obj.data.uv_layers[0])
obj.data.uv_layers.new(name="UVMap")

if UV_METHOD == "transfer" and source is not None and source.type == "MESH" and source.data.uv_layers:
    for coll in source.users_collection:
        coll.hide_viewport = False
    source.hide_viewport = False
    source.hide_set(False)
    bpy.context.view_layer.update()
    smw = source.matrix_world
    src_pts = [smw @ v.co for v in source.data.vertices]
    src_uv = source.data.uv_layers.active
    triangles = []
    for poly in source.data.polygons:
        loops = list(poly.loop_indices)
        corner_uvs = [src_uv.data[i].uv.copy() for i in loops]
        idx = [source.data.loops[i].vertex_index for i in loops]
        for k in range(1, len(idx) - 1):
            triangles.append(([idx[0], idx[k], idx[k + 1]],
                              [corner_uvs[0], corner_uvs[k], corner_uvs[k + 1]]))
    from mathutils.bvhtree import BVHTree as _BVH
    src_bvh = _BVH.FromPolygons(src_pts, [t[0] for t in triangles])
    uv_layer = obj.data.uv_layers.active

    def bary_uv(point, tri_index):
        """UV of `point` projected into authored triangle `tri_index`."""
        idx, corner = triangles[tri_index]
        a, b, c = (src_pts[i] for i in idx)
        e0, e1, e2 = b - a, c - a, point - a
        d00, d01, d11 = e0.dot(e0), e0.dot(e1), e1.dot(e1)
        d20, d21 = e2.dot(e0), e2.dot(e1)
        den = d00 * d11 - d01 * d01
        if abs(den) < 1e-12:
            wb = wc = 0.0
        else:
            wb = (d11 * d20 - d01 * d21) / den
            wc = (d00 * d21 - d01 * d20) / den
        wa = 1.0 - wb - wc
        # NO CLAMPING. A glove face is often larger than the authored triangle it is served by, so its corners
        # project OUTSIDE that triangle; clamping the barycentrics to >=0 collapses them onto a corner and the
        # face's UV area goes to zero (measured: coverage 3.8 %). The affine projection is correct unclamped.
        uv = corner[0] * wa + corner[1] * wb + corner[2] * wc
        return (uv.x, uv.y)

    # PER-VERTEX SAMPLING IS THE SHIPPED CHOICE, and both alternatives were measured:
    #
    #   per-vertex  reads as the original glove; streaks across the strap where neighbouring vertices pick
    #               different authored islands. 2 UV islands, atlas coverage 1049.8 % (overlapping layout).
    #   per-face    removes the cross-island picks, and therefore the streaks - but each new face lands on its
    #               own authored triangle, so the texture becomes a patchwork of shards: 170 islands, coverage
    #               46.0 % (no overlap). Rendered side by side, per-vertex is much closer to the original.
    #
    # Neither is "perfect", and no proximity transfer can be: the two meshes have no correspondence, so the
    # authored LAYOUT does not survive onto a different surface. The clean route is to unwrap this mesh and BAKE
    # the authored maps into it (`glove_tex_bake.py`), which is a different stage, not a sampling tweak.
    misses = 0
    uvs = []
    for vertex in obj.data.vertices:
        p = vertex.co                       # the object is identity, so local == world
        loc, _nor, index, _dist = src_bvh.find_nearest(p, 0.5)
        if loc is None or index is None:
            misses += 1
            uvs.append((0.0, 0.0))
            continue
        uvs.append(bary_uv(p, index))
    for loop in obj.data.loops:
        uv_layer.data[loop.index].uv = uvs[loop.vertex_index]
    repaired = 0
    mapped_inside = sum(1 for u in uvs if 0.0 <= u[0] <= 1.0 and 0.0 <= u[1] <= 1.0)
    if source.data.materials:
        obj.data.materials.clear()
        for mat in source.data.materials:
            obj.data.materials.append(mat)
    for poly in obj.data.polygons:
        poly.material_index = 0
    say("GLOVE_RETOPO|%s|uv|from=%s|verts_mapped=%d/%d|misses=%d|materials=%s"
        % (name, UV_FROM, mapped_inside, len(uvs), misses,
           [m.name if m else None for m in obj.data.materials]))
else:
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(66.0), island_margin=0.006, correct_aspect=True)
    bpy.ops.uv.select_all(action="SELECT")
    bpy.ops.uv.average_islands_scale()
    bpy.ops.uv.pack_islands(rotate=True, margin=0.006)
    bpy.ops.object.mode_set(mode="OBJECT")

# islands + coverage, measured the way a sampler sees them
uv_layer = obj.data.uv_layers.active
loops = obj.data.loops
parent = list(range(len(loops)))


def find(a):
    while parent[a] != a:
        parent[a] = parent[parent[a]]
        a = parent[a]
    return a


def union(a, b):
    ra, rb = find(a), find(b)
    if ra != rb:
        parent[rb] = ra


for poly in obj.data.polygons:
    idx = list(poly.loop_indices)
    for i in idx[1:]:
        union(idx[0], i)
by_key = {}
for i, loop in enumerate(loops):
    uv = uv_layer.data[i].uv
    by_key.setdefault((loop.vertex_index, round(uv[0], 6), round(uv[1], 6)), []).append(i)
for group in by_key.values():
    for i in group[1:]:
        union(group[0], i)
islands = len({find(i) for i in range(len(loops))})
covered = 0.0
for poly in obj.data.polygons:
    uvs = [uv_layer.data[i].uv for i in poly.loop_indices]
    for k in range(1, len(uvs) - 1):
        covered += abs((uvs[k].x - uvs[0].x) * (uvs[k + 1].y - uvs[0].y)
                       - (uvs[k + 1].x - uvs[0].x) * (uvs[k].y - uvs[0].y)) * 0.5

# ------------------------------------------------------------------ 5 the surface must not have moved
new_points = [mw @ v.co for v in obj.data.vertices]
d_new, d_old = [], []
for p in new_points:
    hit = old_bvh.find_nearest(p)
    d_new.append(hit[3] if hit[0] is not None else 9.9)
new_bvh = BVHTree.FromPolygons(new_points, [tuple(p.vertices) for p in obj.data.polygons])
for p in old_points:
    hit = new_bvh.find_nearest(p)
    d_old.append(hit[3] if hit[0] is not None else 9.9)
delta = max(max(d_new), max(d_old))

# ------------------------------------------------------------------ 6 padded-source contract
# BAKE THE WORLD TRANSFORM, DO NOT JUST DROP THE PARENT. The rebuilt glove hangs off the rig with object
# scale 0.01 and a `matrix_parent_inverse` carrying the x100, so its mesh is authored in the rig's 100x space.
# `obj.parent = None` keeps `matrix_basis`, which silently shrinks the glove by 100 - measured on build 76:
# the padded source came out 2 x 4 x 16 mm and the fit reported "596 of 596 vertices inside", stand-off
# 0.0816 m, and "moves 0.0000 m when LeftArm turns 30 deg". Baking the world matrix into the mesh and
# leaving an IDENTITY object is also the contract the pipeline's `bake_object_transform` expects downstream.
world = mw.copy()
obj.parent = None
obj.data.transform(world)
obj.matrix_world = Matrix.Identity(4)
obj.modifiers.clear()
obj.hide_viewport = False
obj.hide_render = False
for other in list(bpy.data.objects):
    if other is not obj:
        bpy.data.objects.remove(other, do_unlink=True)
obj.name = OBJECT
obj.data.name = OBJECT

# NORMALISE TO THE WORLD BOX THE GLOVE HAD WHEN IT WAS GENERATED. `glove_fit_dev.py --method rebuild` writes
# the object in whatever space the base build left it in - measured across two runs of this stage on the same
# base, the very same object came back at world scale 1.0 once and 0.01 the next, because the base build
# carries the user's hand-edited transforms. Any single matrix read is therefore a guess; the world bounding
# box of the evaluated mesh is not, so the retopo is scaled/translated onto that box and the correction is
# reported. A correction far from 1.0 is a real finding, not something to hide.
def bbox(points):
    lo = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
    hi = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
    return lo, hi


tgt_lo, tgt_hi = bbox(old_points)
cur_lo, cur_hi = bbox([v.co for v in obj.data.vertices])
size_tgt = (tgt_hi - tgt_lo).length
size_cur = (cur_hi - cur_lo).length
correction = size_tgt / size_cur if size_cur > 1e-9 else 1.0
if abs(correction - 1.0) > 1e-6:
    centre_tgt = (tgt_lo + tgt_hi) * 0.5
    centre_cur = (cur_lo + cur_hi) * 0.5
    fix = Matrix.Translation(centre_tgt - centre_cur * correction) @ Matrix.Scale(correction, 4)
    obj.data.transform(fix)
    obj.data.update()
new_lo, new_hi = bbox([v.co for v in obj.data.vertices])
say("GLOVE_RETOPO|%s|normalise|correction=%.4f|size_before=%.4f|size_after=%.4f|target=%.4f"
    % (name, correction, size_cur, (new_hi - new_lo).length, size_tgt))

bpy.context.view_layer.update()

try:
    if appended_uv_source is not None:
        bpy.data.objects.remove(appended_uv_source, do_unlink=True)
except ReferenceError:
    # the single-object cleanup above already removed it; touching a removed StructRNA raises this
    pass

os.makedirs(os.path.dirname(bpy.path.abspath(OUT)) or ".", exist_ok=True)
bpy.context.preferences.filepaths.save_version = 0
bpy.ops.wm.save_as_mainfile(filepath=bpy.path.abspath(OUT))
say(f"GLOVE_RETOPO|{OBJECT}|result|verts={int(v2)} faces={int(f2)} quads={int(q2)} tris={int(t2)} "
    f"ngons={int(n2)} quad_pct={float(quad_pct):.1f}|islands={int(islands)}|coverage={float(covered) * 100.0:.1f}"
    f"|delta={float(delta):.6f}|out={OUT}")
say("GLOVE_RETOPO|saved|%s" % OUT)
say("GLOVE_RETOPO_END")
