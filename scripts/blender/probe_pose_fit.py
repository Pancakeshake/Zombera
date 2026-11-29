"""A9 pose-fit probe: skin remeshed garments with the authored garment's weights, pose the body
through a few test poses, and measure poke-through and face stretch against the shipped result.

    blender --background Master_with_UMA.blend --python scripts/blender/probe_pose_fit.py -- \
        --garment White_Shirt --candidate decimate=<retopo.blend> --out <dir> [--render]
    blender --background --factory-startup --python scripts/blender/probe_pose_fit.py -- --self-check

Read-only on the master: nothing is saved. Rows per garment:
  qr        the master's unrigged <garment> (the ORIGINAL Quad Remesher result), same treatment
  <label>   each --candidate, moved into the body frame and given the same transferred weights
  shipped   <garment>_M as authored (control: its own weights, nothing transferred)
<garment> and <garment>_M share topology but NOT a rigid frame: the fit dropped the sleeves to the
body's A-pose (measured: best similarity leaves 54 mm median residual on the shirt). So every row is
carried onto the fit the way the QR mesh was: each vertex rides the <garment> triangle it sits on to
the same triangle of <garment>_M (barycentric, normal offset kept). The qr row then IS the shipped
geometry, which makes it the parity baseline. The pose is cleared to rest first (export finding 5).
"""
import argparse
import json
import math
import os
import re
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree
from mathutils.geometry import barycentric_transform

RIG, BODY = "Hips", "UMA_Human_Male"
RIG_F, BODY_F = "Hips_Female", "UMA_Human_Female"
POSES = ("apose", "arms_up", "squat", "twist")
INSIDE_TOL = 0.002      # 2 mm: below this a vertex is touching, not through
FACE_SAMPLES = ((1 / 3, 1 / 3), (.6, .2), (.2, .6), (.2, .2), (.5, .5), (0, .5), (.5, 0))  # (u, v), w = 1-u-v
CLEARANCE = 0.004
UV_MIN_COVERAGE = 0.95  # A16: below this share of <g>_M corners on <g>'s UV layout, the UV carry is no map
# A14: the game hides body faces under a garment (catalog hideBodyZones -> _BodyHideMask), so the sheet does too.
CATALOG = r"A:\Zombera\Assets\02_Shared\Models\ModularCharacters\Garments\catalog_manifest.json"
LIMB_ZONES = (("Hands", ("LeftHand", "RightHand")), ("Forearms", ("LeftForeArm", "RightForeArm")),
              ("UpperArms", ("LeftArm", "RightArm")), ("Feet", ("LeftFoot", "RightFoot", "LeftToe", "RightToe")),
              ("Calves", ("LeftLeg", "RightLeg")), ("Thighs", ("LeftUpLeg", "RightUpLeg")))
# shortcut: only limb zones; Torso/Back/Pelvis/Scalp need the exporter's position rules (modular_rig_common), port them when a shirt or hat sheet needs it
COMPOSITE = {"FullPants": "Thighs,Calves", "Shorts": "Thighs", "LongSleeveShirt": "UpperArms,Forearms", "FullShirt": "UpperArms"}  # candidate rest clearance, the pipeline's own --shell-clearance
INSIDE_REACH = 0.10     # nearest body point further than this is another limb, not this one
COLLAPSE, STRETCH = 0.5, 1.5
FRONT, UP = Vector((0, -1, 0)), Vector((0, 0, 1))   # measured: toes at -Y, left side at +X


def log(msg):
    print("[posefit] %s" % msg, flush=True)


def parse_args(argv):
    argv = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="probe_pose_fit")
    p.add_argument("--garment")
    p.add_argument("--candidate", action="append", default=[], metavar="LABEL=BLEND[@OBJECT]")
    p.add_argument("--out")
    p.add_argument("--poses", default=",".join(POSES))
    p.add_argument("--render", action="store_true")
    p.add_argument("--fit-pass", action="store_true")
    p.add_argument("--corrective", action="append", default=[], choices=POSES, metavar="POSE",
                   help="build a candidate shape key for this pose (repeat for multiple poses)")
    p.add_argument("--fit-iters", type=int, default=4)
    p.add_argument("--fit-max-push", type=float, default=0.02, help="metres")
    p.add_argument("--joint-max-push", type=float, default=0.0,
                   help="fit pass: push cap (m) at knees/hips/shoulders, tapering to --fit-max-push over 20 cm; 0 = off")
    p.add_argument("--fit-damping", type=float, default=0.0,
                   help="damped least squares on the posed-to-rest map; >0 stops bent joints amplifying pushes")
    p.add_argument("--weight-smooth", type=int, default=0, help="vertex_group_smooth repeats on candidate rows (0 = off)")
    p.add_argument("--body-weights", type=float, default=0.0,
                   help="falloff radius (m) around knees/shoulders for body-surface weights; 0 = off")
    p.add_argument("--joint-clearance", type=float, default=0.0,
                   help="fit pass: extra clearance (m) at knees/shoulders, tapering to 0 over 12 cm")
    p.add_argument("--carry-smooth", type=int, default=0,
                   help="carry candidates by affine + k-nearest residual blend instead of per triangle; 0 = off")
    p.add_argument("--joint-bones", default="",
                   help="comma list replacing garment_weights.JOINT_BONES for every joint option (e.g. LeftFoot,RightFoot)")
    p.add_argument("--clearance-bones", default="", help="comma list limiting --joint-clearance to these bones (e.g. LeftLeg,RightLeg)")
    p.add_argument("--weight-smooth-band", type=float, default=0.0,
                   help="limit --weight-smooth to this radius (m) around the joint bones; 0 = whole garment")
    p.add_argument("--densify-joints", type=float, default=0.0,
                   help="subdivide edges within this radius (m) of the joint bones once; 0 = off")
    p.add_argument("--rigid-cuffs", type=int, default=-1,
                   help="A10 wave 7: one limb bone per whole opening loop and N loops inward (-1 = off)")
    p.add_argument("--rigid-openings", type=int, default=-1,
                   help="one-hot weights on opening loops plus N rings inward; -1 = off")
    p.add_argument("--corrective-clearance", type=float, default=0.004, help="metres the corrective keeps off the body")
    p.add_argument("--corrective-max-push", type=float, default=0.04, help="per-vertex cap on the corrective (m)")
    p.add_argument("--corrective-iters", type=int, default=6,
                   help="A14: corrective passes (8 mm steps); 6 left Hi_Vis_Pants knees 31 mm through in squat")
    p.add_argument("--smooth-corrective", action="append", default=[], choices=POSES, metavar="POSE",
                   help="A10 wave 7: corr_<POSE> = posed mesh Taubin-smoothed around the armholes")
    p.add_argument("--smooth-corrective-iters", type=int, default=15)
    p.add_argument("--smooth-corrective-radius", type=float, default=0.15, help="metres around both Arm bone heads")
    p.add_argument("--knee-back-clearance", type=float, default=0.0,
                   help="A10 wave 7: squat corrective clearance (m) behind the knees; 0 = off")
    p.add_argument("--knee-front-clearance", type=float, default=0.004, help="with --knee-back-clearance: in front of the knees")
    p.add_argument("--knee-back-shape", type=float, default=0.0,
                   help="A10 wave 8: second shapes corr_kneeback_L/R on top of corr_knee_L/R keeping this many metres "
                        "behind the knee; 0 = off")
    p.add_argument("--knee-back-max-push", type=float, default=0.0,
                   help="per-vertex cap on the second knee shape (m); 0 = --corrective-max-push")
    p.add_argument("--cuff-hug", type=int, default=-1,
                   help="A10 wave 8: corr_cuffhug_L/R pull the sleeve cuff and N rings inward back to their rest "
                        "distance from the upper arm in arms_up, driven by abduction (0 at 45 deg, 1 at 150); -1 = off")
    p.add_argument("--cuff-hug-clearance", type=float, default=0.0,
                   help="with --cuff-hug: pull to this many metres off the posed body instead of the rest distance")
    p.add_argument("--knee-split", action="store_true",
                   help="split --corrective squat into corr_knee_L/R driven by knee flexion (0 at 30 deg, 1 at 110 deg)")
    p.add_argument("--body", choices=("male", "female"), default="male", help="A11: female probes <garment>_F on UMA_Human_Female")
    p.add_argument("--qr-shipped", action="store_true", help="A11: qr row is the shipped mesh itself (QR and shipped polygon order differ)")
    p.add_argument("--side-hug", type=float, default=0.0, help="A12: corr_sidehug_L/R over this radius (m) from the armpit; 0 = off")
    p.add_argument("--side-weights", type=float, default=0.0, help="A12: hand side-panel Shoulder/Arm weight to Spine within this radius (m)")
    p.add_argument("--side-weights-share", type=float, default=1.0)
    p.add_argument("--side-lateral", type=float, default=0.02, help="A12: side panel reach (m) outboard of the arm head")
    p.add_argument("--side-flare", type=float, default=0.0, help="A12: pull the rest side panel to this clearance (m) off the body; 0 = off")
    p.add_argument("--candidate-frame", choices=("qr", "shipped"), default="qr", help="A12: shipped = candidates are already in the _M frame")
    p.add_argument("--diag-depth", action="store_true", help="A11: log where each row's deepest face-through sits")
    p.add_argument("--self-check", action="store_true")
    return p.parse_args(argv)


# ----------------------------------------------------------------------------------- pure maths
def fan(polys):
    return [(p[0], p[i], p[i + 1]) for p in polys for i in range(1, len(p) - 1)]


def carry(points, src_co, tris, dst_co):
    """Move points riding src triangles onto the same dst triangles; returns (coords, distances)."""
    tree = BVHTree.FromPolygons([Vector(c) for c in src_co], tris)
    out, dist = [], []
    for p in points:
        _loc, _n, ti, d = tree.find_nearest(Vector(p))
        a, b, c = tris[ti]
        out.append(barycentric_transform(Vector(p), *(Vector(src_co[i]) for i in (a, b, c)),
                                         *(Vector(dst_co[i]) for i in (a, b, c))))
        dist.append(d)
    return out, np.array(dist)


def carry_smooth(points, src_co, dst_co, k):
    """Affine fit of src->dst plus a Gaussian blend of the k nearest residuals: a smooth warp for geometry
    rebuilt off the source surface, where per-triangle carry kinks it (A10 w5 procedural hat bill)."""
    from mathutils.kdtree import KDTree
    src, dst = np.asarray(src_co, float), np.asarray(dst_co, float)
    affine = np.linalg.lstsq(np.column_stack([src, np.ones(len(src))]), dst, rcond=None)[0]
    resid = dst - np.column_stack([src, np.ones(len(src))]) @ affine
    tree = KDTree(len(src))
    for i, c in enumerate(src):
        tree.insert(Vector(c), i)
    tree.balance()
    out = []
    for p in points:
        found = tree.find_n(Vector(p), k)
        dist = np.array([d for _, _, d in found])
        w = np.exp(-(dist / max(dist.max() * 0.5, 1e-9)) ** 2)
        out.append(np.append(p, 1.0) @ affine + w @ resid[[i for _, i, _ in found]] / w.sum())
    return out


def poly_areas(coords, polys):
    out = np.empty(len(polys))
    for i, poly in enumerate(polys):
        p0 = coords[poly[0]]
        acc = np.zeros(3)
        for j in range(1, len(poly) - 1):
            acc += np.cross(coords[poly[j]] - p0, coords[poly[j + 1]] - p0)
        out[i] = 0.5 * np.linalg.norm(acc)
    return out


def corner_order(src_polys, dst_polys, count):
    """perm with dst vertex perm[i] == src vertex i, read off matching polygon corners; None when
    the two meshes do not list the same polygons in the same order (A9b: Camo_boots_M reorders a boot)."""
    if len(src_polys) != len(dst_polys):
        return None
    perm = np.full(count, -1)
    for ps, pd in zip(src_polys, dst_polys):
        if len(ps) != len(pd):
            return None
        for a, b in zip(ps, pd):
            if perm[a] not in (-1, b):
                return None
            perm[a] = b
    if (perm < 0).any() or len(set(perm.tolist())) != count:
        return None
    return perm


def poly_blocks(polys, count):
    """Polygon indices grouped by connected component, components sorted by (verts, polys).
    None when two components share that key, because then the pairing would be a guess."""
    parent = list(range(count))

    def root(k):
        while parent[k] != k:
            parent[k] = parent[parent[k]]
            k = parent[k]
        return k
    for p in polys:
        for v in p[1:]:
            parent[root(v)] = root(p[0])
    groups = {}
    for i, p in enumerate(polys):
        groups.setdefault(root(p[0]), []).append(i)
    keyed = {}
    for idx in groups.values():
        key = (len({v for i in idx for v in polys[i]}), len(idx))
        if key in keyed:
            return None
        keyed[key] = idx
    return [i for key in sorted(keyed) for i in keyed[key]]


def topology_map(src_polys, dst_polys, count):
    """corner_order, falling back to matching whole components (Camo_boots_M moves its pieces as blocks)."""
    if src_polys == dst_polys:
        return np.arange(count)                     # same mesh (--qr-shipped); loose verts stay mapped
    perm = corner_order(src_polys, dst_polys, count)
    if perm is not None:
        return perm
    if {frozenset(p) for p in src_polys} == {frozenset(p) for p in dst_polys}:
        return np.arange(count)  # A14: same vertex indices, polygons only listed in another order (13 of 20 nomap garments)
    so, do = poly_blocks(src_polys, count), poly_blocks(dst_polys, count)
    if so is None or do is None:
        return None
    return corner_order([src_polys[i] for i in so], [dst_polys[i] for i in do], count)


def area_stats(rest, posed):
    ratio = posed / np.maximum(rest, 1e-12)
    return {"collapsed": int((ratio < COLLAPSE).sum()), "stretched": int((ratio > STRETCH).sum()),
            "ratio_min": round(float(ratio.min()), 3), "ratio_p05": round(float(np.percentile(ratio, 5)), 3),
            "ratio_p95": round(float(np.percentile(ratio, 95)), 3), "ratio_max": round(float(ratio.max()), 3),
            "spread": round(float(np.percentile(ratio, 95) / max(np.percentile(ratio, 5), 1e-6)), 3)}


def self_check():
    square = np.array([[0, 0, 0], [1, 0, 0], [1, 1, 0], [0, 1, 0]], float)
    lifted = square * 2.0 + np.array([0.0, 0.0, 1.0])        # same quad, doubled and raised
    moved, dist = carry([(0.5, 0.5, 0.0), (0.25, 0.5, 0.0)], square, fan([(0, 1, 2, 3)]), lifted)
    assert np.allclose(moved, [(1.0, 1.0, 1.0), (0.5, 1.0, 1.0)]) and np.allclose(dist, 0.0)
    # A pure affine map is carried exactly, also off the surface.
    solid = np.vstack([square, [(0.0, 0.0, 1.0)]])
    assert np.allclose(carry_smooth([(0.5, 0.5, 0.3)], solid, solid * 2 + 1, 3), [(2.0, 2.0, 1.6)])
    assert np.allclose(poly_areas(square, [(0, 1, 2, 3)]), [1.0])
    stats = area_stats(np.array([1.0, 1.0, 1.0]), np.array([0.4, 1.0, 2.0]))
    assert stats["collapsed"] == 1 and stats["stretched"] == 1 and stats["ratio_max"] == 2.0
    tree = BVHTree.FromPolygons([(-1, -1, 0), (1, -1, 0), (1, 1, 0), (-1, 1, 0)], [(0, 1, 2, 3)])
    assert poke(tree, [Vector((0, 0, -0.05)), Vector((0, 0, 0.05))]) == (1, 0.05)
    m = [2, 0, 3, 1]
    assert corner_order([(0, 1, 2), (0, 2, 3)], [(2, 0, 3), (2, 3, 1)], 4).tolist() == m
    assert corner_order([(0, 1, 2), (0, 2, 3)], [(0, 1, 2), (0, 2, 3)], 4).tolist() == [0, 1, 2, 3]
    assert topology_map([(0, 1, 2)], [(0, 1, 2)], 5).tolist() == [0, 1, 2, 3, 4]  # loose verts 3, 4
    assert corner_order([(0, 1, 2), (0, 2, 3)], [(1, 2, 0), (0, 2, 3)], 4) is None
    assert topology_map([(0, 1, 2), (3, 4, 5, 6)], [(0, 1, 2, 3), (4, 5, 6)], 7).tolist() == [4, 5, 6, 0, 1, 2, 3]
    assert poly_blocks([(0, 1, 2), (3, 4, 5)], 6) is None  # twin pieces: refuse to guess a pairing
    pushed, n = push_out(tree, np.array([[0.0, 0.0, -0.05], [0.0, 0.0, 0.05], [0.0, 0.0, 0.001]]), 0.004)
    assert n == 2 and np.allclose(pushed[:, 2], [0.004, 0.05, 0.004])
    # a quad 5 mm over a ridge's flanks but 20 mm under its crest: no corner inside, its middle is
    ridge = BVHTree.FromPolygons([Vector(c) for c in ((-1, -1, 0), (0, -1, .05), (0, 1, .05), (-1, 1, 0),
                                                      (1, -1, 0), (1, 1, 0))], [(0, 1, 2, 3), (1, 4, 5, 2)])
    quad = np.array([[-.5, -.5, .03], [.5, -.5, .03], [.5, .5, .03], [-.5, .5, .03]])
    assert poke(ridge, [Vector(c) for c in quad])[0] == 0
    faces_in, depth = face_poke(ridge, quad, [(0, 1, 2, 3)])
    assert faces_in == 1 and 0.015 < depth < 0.021, (faces_in, depth)
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import garment_weights
    me = bpy.data.meshes.new("rigid_cuff_check")
    me.from_pydata([(0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0)], [], [(0, 1, 2, 3)])
    cuff = bpy.data.objects.new("rigid_cuff_check", me)
    arm, spine = cuff.vertex_groups.new(name="LeftArm"), cuff.vertex_groups.new(name="Spine")
    arm.add([0, 1, 2], 1.0, "REPLACE")
    spine.add([3], 1.0, "REPLACE")
    assert garment_weights.rigid_cuffs(cuff, 0) == 4 and arm.weight(3) == 1.0  # the torso vert joins its loop's bone
    assert topology_map([(0, 1, 2), (2, 3, 0)], [(3, 0, 2), (1, 2, 0)], 4).tolist() == [0, 1, 2, 3]
    assert parse_zones("Back, UpperArms, Forearms") == {"UpperArms", "Forearms"}
    assert parse_zones("FullPants") == {"Thighs", "Calves"} and parse_zones("Hands") == {"Hands"}
    assert parse_zones("None") == set() and parse_zones("Torso") == set()
    import uv_carry
    uv_carry.self_check()
    print("SELF_CHECK ok=True", flush=True)
    return 0


# ------------------------------------------------------------------------------------- blender
def world_coords(obj, evaluated=False):
    if evaluated:
        ev = obj.evaluated_get(bpy.context.evaluated_depsgraph_get())
        me = ev.to_mesh()
        out = np.array([obj.matrix_world @ v.co for v in me.vertices])
        ev.to_mesh_clear()
        return out
    return np.array([obj.matrix_world @ v.co for v in obj.data.vertices])


def poke(tree, points):
    """(count, max depth) of points inside the surface by more than INSIDE_TOL."""
    count, deepest = 0, 0.0
    for p in points:
        loc, normal, _i, dist = tree.find_nearest(p, INSIDE_REACH)
        if loc is None or (p - loc).dot(normal) >= 0 or dist <= INSIDE_TOL:
            continue
        count += 1
        deepest = max(deepest, dist)
    return count, round(deepest, 4)


def face_poke(tree, coords, polys):
    """(faces, max depth) of faces whose interior sits inside the body. A coarse face can chord through the
    body with every corner outside (A9c: QuadriFlow pants at 500 quads, 0 verts inside, 37 faces through)."""
    faces, deepest = 0, 0.0
    for poly in polys:
        pts = [Vector(coords[a] * u + coords[b] * v + coords[c] * (1 - u - v))
               for a, b, c in fan([poly]) for u, v in FACE_SAMPLES]
        count, depth = poke(tree, pts)
        faces += count > 0
        deepest = max(deepest, depth)
    return faces, deepest


def body_tree(body):
    ev = body.evaluated_get(bpy.context.evaluated_depsgraph_get())
    me = ev.to_mesh()
    mw = body.matrix_world
    tree = BVHTree.FromPolygons([mw @ v.co for v in me.vertices], [tuple(p.vertices) for p in me.polygons])
    ev.to_mesh_clear()
    return tree


def load_candidate(spec):
    label, _, rest = spec.partition("=")
    path, _, name = rest.partition("@")     # not ":" - that is the drive letter
    with bpy.data.libraries.load(path) as (src, dst):
        dst.objects = [name] if name else [n for n in src.objects]
    meshes = [o for o in dst.objects if o is not None and o.type == "MESH"]
    if not meshes:
        raise SystemExit("no mesh object in %s" % path)
    for o in meshes[1:]:
        bpy.data.objects.remove(o)
    bpy.context.scene.collection.objects.link(meshes[0])   # unlinked, matrix_world ignores location
    bpy.context.view_layer.update()
    return label, meshes[0]


def skinned_copy(obj, coords, weight_src, rig, name):
    me = obj.data.copy()
    for v, co in zip(me.vertices, coords):
        v.co = co
    new = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(new)
    for vg in weight_src.vertex_groups:
        new.vertex_groups.new(name=vg.name)
    mod = new.modifiers.new("weights", "DATA_TRANSFER")
    mod.object = weight_src
    mod.use_vert_data = True
    mod.data_types_verts = {"VGROUP_WEIGHTS"}
    mod.vert_mapping = "POLYINTERP_NEAREST"     # retopo finding 4: copy authored weights
    mod.layers_vgroup_select_src = "ALL"
    mod.layers_vgroup_select_dst = "NAME"
    with bpy.context.temp_override(object=new, active_object=new):
        bpy.ops.object.modifier_apply(modifier=mod.name)
    new.modifiers.new("Armature", "ARMATURE").object = rig
    return new


def weighted_fraction(obj):
    sums = np.zeros(len(obj.data.vertices))
    for v in obj.data.vertices:
        sums[v.index] = sum(g.weight for g in v.groups)
    return round(float((sums >= 0.99).mean()), 4)


def turn(rig, bone, axis_world, degrees):
    """Rotate a pose bone about a WORLD axis through its head (exact under any rig matrix)."""
    bpy.context.view_layer.update()
    pb = rig.pose.bones[bone]
    mw = rig.matrix_world
    pivot = mw @ pb.head
    rot = Matrix.Translation(pivot) @ Matrix.Rotation(math.radians(degrees), 4, axis_world) @ Matrix.Translation(-pivot)
    pb.matrix = mw.inverted() @ rot @ mw @ pb.matrix
    bpy.context.view_layer.update()


def rest_dir(rig, bone):
    b, mw = rig.data.bones[bone], rig.matrix_world
    return ((mw @ b.tail_local) - (mw @ b.head_local)).normalized()


def set_pose(rig, pose):
    if rig.animation_data is not None:
        rig.animation_data.action = None    # retopo finding 3: a render re-applies the saved action
    for pb in rig.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)
    bpy.context.view_layer.update()
    if pose == "arms_up":
        for side in ("Left", "Right"):
            d = rest_dir(rig, side + "Arm")
            turn(rig, side + "Arm", d.cross(UP).normalized(), 60.0 - math.degrees(math.asin(d.z)))
    elif pose == "squat":
        for side in ("Left", "Right"):
            axis = rest_dir(rig, side + "UpLeg").cross(FRONT).normalized()
            turn(rig, side + "UpLeg", axis, 100.0)
            turn(rig, side + "Leg", axis, -120.0)
            turn(rig, side + "Foot", axis, 35.0)
    elif pose == "twist":
        for bone, deg in (("LowerBack", 10.0), ("Spine", 25.0), ("Spine1", 20.0), ("Neck", 20.0), ("Head", 15.0)):
            turn(rig, bone, UP, deg)


def knee_back_shape(obj, rig, body, opts, log):
    """Second squat corrective, built with corr_knee_L/R at full value so it only adds the back-of-knee volume."""
    from pose_corrective import build_corrective, knee_region_clearance, split_knee
    knee_keys = [k for k in obj.data.shape_keys.key_blocks if k.name.startswith("corr_knee_")]
    for key in knee_keys:
        key.value = 1.0
    try:
        clearance = knee_region_clearance(obj, rig, 0.0, opts.knee_back_shape, 0.0)
        out = build_corrective(obj, rig, body, "squat", set_pose, body_tree, fan, FACE_SAMPLES, log=log,
                               clearance=clearance, max_push=opts.knee_back_max_push or opts.corrective_max_push)
    finally:
        for key in knee_keys:
            key.value = 0.0
    out.update(split_knee(obj, prefix="corr_kneeback_"))
    return out


def drive_correctives(obj, pose, rig):
    keys = obj.data.shape_keys
    if keys is None:
        return
    for key in keys.key_blocks:
        if key.name.startswith(("corr_knee_", "corr_kneeback_")):
            from pose_corrective import knee_flexion, knee_weight
            key.value = knee_weight(knee_flexion(rig, "Left" if key.name.endswith("_L") else "Right"))
        elif key.name.startswith(("corr_cuffhug_", "corr_sidehug_")):
            from pose_corrective import arm_abduction, cuff_weight
            key.value = cuff_weight(arm_abduction(rig, "Left" if key.name.endswith("_L") else "Right"))
        elif key.name.startswith("corr_"):
            key.value = float(key.name == "corr_" + pose)


def _set_row_pose(rows, rig, pose, correctives):
    set_pose(rig, pose)
    if correctives:
        for obj in rows.values():
            drive_correctives(obj, pose, rig)


DIAG_DEPTH = False


def deepest_face(tree, coords, polys, rig):
    """A11: where the deepest face-through sits: poly index, depth mm, centroid and the nearest posed bone head."""
    best = max(((face_poke(tree, coords, [p])[1], i) for i, p in enumerate(polys)))
    centre = Vector(np.mean([coords[v] for v in polys[best[1]]], axis=0))
    bone = min(rig.pose.bones, key=lambda b: ((rig.matrix_world @ b.head) - centre).length)
    return "poly=%d depth=%.1fmm at=(%.3f, %.3f, %.3f) bone=%s" % (best[1], best[0] * 1000.0, *centre, bone.name)


def deepest_verts(tree, coords, rig, top=5):
    """A12: the deepest inside vertices: index, depth mm and the nearest posed bone head."""
    hits = []
    for i, c in enumerate(coords):
        p = Vector(c)
        loc, normal, _i, dist = tree.find_nearest(p, INSIDE_REACH)
        if loc is not None and (p - loc).dot(normal) < 0 and dist > INSIDE_TOL:
            hits.append((dist, i))
    out = []
    for dist, i in sorted(hits, reverse=True)[:top]:
        bone = min(rig.pose.bones, key=lambda b: ((rig.matrix_world @ b.head) - Vector(coords[i])).length)
        out.append("v%d %.1fmm %s" % (i, dist * 1000.0, bone.name))
    return "; ".join(out)


def measure(rows, body, rig, poses, correctives=False):
    polys = {k: [tuple(p.vertices) for p in o.data.polygons] for k, o in rows.items()}
    _set_row_pose(rows, rig, "apose", correctives)  # the rest pose IS the A-pose on this rig (arms ~45 deg down)
    rest = {k: poly_areas(world_coords(o, evaluated=True), polys[k]) for k, o in rows.items()}
    out = {k: {} for k in rows}
    for pose in poses:
        _set_row_pose(rows, rig, pose, correctives)
        tree = body_tree(body)
        for key, obj in rows.items():
            coords = world_coords(obj, evaluated=True)
            areas = poly_areas(coords, polys[key])
            inside, depth = poke(tree, [Vector(c) for c in coords])
            faces_in, face_depth = face_poke(tree, coords, polys[key])
            if DIAG_DEPTH and face_depth > 0:
                log("DEEPEST %-9s %-8s %s" % (key, pose, deepest_face(tree, coords, polys[key], rig)))
            if DIAG_DEPTH and depth > 0:
                log("DEEPVERT %-9s %-8s %s" % (key, pose, deepest_verts(tree, coords, rig)))
            row = {"inside": inside, "inside_max_mm": round(depth * 1000.0, 1),
                   "faces_in": faces_in, "face_max_mm": round(face_depth * 1000.0, 1)}
            # A10 wave 3 gate: rates, so a denser mesh is not penalised for having more verts.
            row["inside_rate"] = round(inside / len(coords), 4)
            row["faces_rate"] = round(faces_in / len(polys[key]), 4)
            row.update(area_stats(rest[key], areas))
            out[key][pose] = row
            log("ROW %-9s %-8s faces_in=%d face_max=%.1fmm" % (key, pose, faces_in, row["face_max_mm"]))
            log("ROW %-9s %-8s inside=%d max=%.1fmm collapsed=%d stretched=%d ratio p05=%.2f p95=%.2f spread=%.2f"
                % (key, pose, inside, row["inside_max_mm"], row["collapsed"], row["stretched"],
                   row["ratio_p05"], row["ratio_p95"], row["spread"]))
    return out


# -------------------------------------------------------------------------------------- render
CELL = (300, 360)
VIEW = Vector((0.55, -1.0, 0.3)).normalized()     # front three-quarter, slightly above


def render_setup(scene):
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.render.resolution_x, scene.render.resolution_y = CELL
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.display.shading.light = "STUDIO"
    scene.display.shading.color_type = "OBJECT"
    scene.display.shading.show_cavity = True
    if scene.world is None:
        scene.world = bpy.data.worlds.new("posefit")
    scene.world.color = (0.92, 0.92, 0.92)
    cam = bpy.data.objects.new("posefit_cam", bpy.data.cameras.new("posefit_cam"))
    cam.data.type = "ORTHO"
    scene.collection.objects.link(cam)
    scene.camera = cam
    label = bpy.data.objects.new("posefit_label", bpy.data.curves.new("posefit_label", "FONT"))
    label.color = (0.05, 0.05, 0.05, 1.0)
    label.parent = cam
    scene.collection.objects.link(label)
    return cam, label


def render_cell(scene, cam, label, obj, text, path):
    pts = world_coords(obj, evaluated=True)
    lo, hi = pts.min(0), pts.max(0)
    size = float(max(hi - lo)) * 1.35
    cam.data.ortho_scale = size
    cam.location = Vector((lo + hi) * 0.5) + VIEW * 5.0
    cam.rotation_euler = (-VIEW).to_track_quat("-Z", "Y").to_euler()
    label.data.body = text
    label.location = (-0.48 * size * CELL[0] / CELL[1], 0.42 * size, -1.0)
    label.scale = (size * 0.06,) * 3
    obj.hide_render = False
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    obj.hide_render = True


def parse_zones(text):
    """Catalog hideBodyZones text ("Hands", "Back, UpperArms, Forearms") -> the limb zones it hides."""
    names = re.split(r"[,|]", ",".join(COMPOSITE.get(t.strip(), t.strip()) for t in re.split(r"[,|]", text or "")))
    return {n.strip() for n in names} & {z for z, _ in LIMB_ZONES}


def garment_zones(garment):
    try:
        with open(CATALOG, encoding="utf-8") as fh:
            rows = json.load(fh)["garments"]
    except (OSError, ValueError, KeyError):
        return set()
    return next((parse_zones(r.get("hideBodyZones")) for r in rows if str(r.get("id")).lower() == garment.lower()), set())


def bone_zone(bone):
    while bone:
        zone = next((z for z, pre in LIMB_ZONES if bone.name.startswith(pre)), None)
        if zone:
            return zone
        bone = bone.parent
    return None


def hide_body_zones(body, rig, zones):
    """Delete the body faces the game hides: per-face majority of the verts' heaviest-bone zone, ties to the
    higher zone id, like the exporter's mask. Verts stay, so skinning is untouched. Render only; measure already ran."""
    if not zones:
        return 0
    bones = {g.index: g.name for g in body.vertex_groups if g.name in rig.data.bones}
    zone_of = {i: bone_zone(rig.data.bones[n]) for i, n in bones.items()}
    order = [z for z, _ in LIMB_ZONES]  # earlier = higher BodyHideZone id within an arm or leg
    vert_zone = [zone_of.get(max(((g.weight, g.group) for g in v.groups if g.group in bones), default=(0, -1))[1])
                 for v in body.data.vertices]

    def face_zone(poly):
        votes = [vert_zone[i] for i in poly.vertices if vert_zone[i]]
        return max(set(votes), key=lambda z: (votes.count(z), -order.index(z))) if votes else None

    bm = bmesh.new()
    bm.from_mesh(body.data)
    bm.faces.ensure_lookup_table()
    gone = [bm.faces[p.index] for p in body.data.polygons if face_zone(p) in zones]
    bmesh.ops.delete(bm, geom=gone, context="FACES_ONLY")
    bm.to_mesh(body.data)
    bm.free()
    return len(gone)


def render_sheet(rows, body, rig, poses, path, correctives=False):
    scene = bpy.context.scene
    keep = set(rows.values()) | {body}
    for o in scene.objects:
        o.hide_render = o not in keep
    for o in rows.values():
        o.hide_render, o.color = True, (0.85, 0.32, 0.25, 1.0)
    body.color = (0.72, 0.70, 0.66, 1.0)
    cam, label = render_setup(scene)
    w, h = CELL
    sheet = np.ones((h * len(rows), w * len(poses), 4), dtype=np.float32)
    cell_dir = os.path.join(os.path.dirname(path), "cells")
    for c, pose in enumerate(poses):
        _set_row_pose(rows, rig, pose, correctives)
        for r, (key, obj) in enumerate(rows.items()):
            cell = os.path.join(cell_dir, "%s-%s-%s.png" % (os.path.basename(path)[:-4], key, pose))
            render_cell(scene, cam, label, obj, "%s  %s" % (key, pose), cell)
            img = bpy.data.images.load(cell)
            px = np.array(img.pixels[:], dtype=np.float32).reshape(h, w, 4)
            bpy.data.images.remove(img)
            top = (len(rows) - 1 - r) * h          # Blender pixel rows run bottom-up
            sheet[top:top + h, c * w:(c + 1) * w] = px
    out = bpy.data.images.new("posefit_sheet", sheet.shape[1], sheet.shape[0], alpha=True)
    out.pixels.foreach_set(sheet.ravel())
    out.filepath_raw, out.file_format = path, "PNG"
    out.save()
    log("SHEET %s" % path)
    return path


# ---------------------------------------------------------------------------------------- main
def push_out(tree, coords, clearance):
    """Move points that sit inside or within `clearance` of the body out to `clearance` along its normal."""
    out, moved = coords.copy(), 0
    for i, c in enumerate(coords):
        loc, normal, _i, _dist = tree.find_nearest(Vector(c), INSIDE_REACH)
        if loc is None or (Vector(c) - loc).dot(normal) >= clearance:
            continue
        out[i] = loc + normal * clearance
        moved += 1
    return out, moved


def uv_fitted_copy(obj, qr, ref, rig, name, tree, qr_co, ref_co):
    """A16: <g> and <g>_M share no polygon order. The qr row is <g>_M itself (what the carry gives on a
    shared topology); a candidate rides the shared UVMap onto <g>_M (uv_carry)."""
    if obj is qr:
        log("UV_MAP %s -> %s: no polygon map, qr row is the shipped mesh" % (qr.name, ref.name))
        return skinned_copy(ref, ref_co, ref, rig, name), {"candidate_frame": "shipped_M"}
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import uv_carry
    mapped = uv_carry.carry(world_coords(obj), qr, qr_co, ref, ref_co, [tuple(e.vertices) for e in obj.data.edges])
    if mapped is None:
        raise SystemExit("%s and %s share neither polygons nor a UVMap: no map" % (qr.name, ref.name))
    coords, offsets, info = mapped
    if info["uv_coverage"] < UV_MIN_COVERAGE:
        raise SystemExit("%s has its own UV layout (%.1f%% of its corners lie on %s's): no map" % (
            ref.name, 100 * info["uv_coverage"], qr.name))
    median, p95 = float(np.median(offsets)) * 1000, float(np.percentile(offsets, 95)) * 1000
    log("UV_MAP %s -> %s %s FRAME_CHECK median=%.2fmm p95=%.2fmm" % (obj.name, ref.name, info, median, p95))
    if median > 10.0:
        raise SystemExit("%s is not in the QR frame (median %.1f mm off its surface)" % (obj.name, median))
    pushed = 0
    if tree is not None:
        coords, pushed = push_out(tree, coords, CLEARANCE)
    info.update(clearance_pushed=pushed, frame_check_median_mm=round(median, 2), frame_check_p95_mm=round(p95, 2))
    return skinned_copy(obj, coords, ref, rig, name), info


def fitted_copy(obj, qr, ref, rig, name, tree=None, smooth_k=0, shipped=False):
    """Carry obj from the QR frame onto the fit (<garment>_M) and skin it with the authored weights."""
    if shipped:  # A12: candidate already built in the _M frame (glove_shell_source); no carry
        coords, info = world_coords(obj), {"candidate_frame": "shipped"}
        if tree is not None:
            coords, pushed = push_out(tree, coords, CLEARANCE)
            info["clearance_pushed"] = pushed
        return skinned_copy(obj, coords, ref, rig, name), info
    qr_co, ref_co = world_coords(qr), world_coords(ref)
    perm = None
    if len(qr_co) == len(ref_co):
        perm = topology_map([tuple(p.vertices) for p in qr.data.polygons],
                            [tuple(p.vertices) for p in ref.data.polygons], len(ref_co))
    if perm is None:
        return uv_fitted_copy(obj, qr, ref, rig, name, tree, qr_co, ref_co)
    reordered = int((perm != np.arange(len(perm))).sum())
    log("ORDER_CHECK %s -> %s reordered verts=%d" % (qr.name, ref.name, reordered))
    ref_co = ref_co[perm]  # the carry below rides QR triangles by index, so put _M in QR vertex order
    coords, dist = carry(world_coords(obj), qr_co, fan([tuple(p.vertices) for p in qr.data.polygons]), ref_co)
    if smooth_k:
        coords = carry_smooth(world_coords(obj), qr_co, ref_co, smooth_k)
    median, p95 = float(np.median(dist)) * 1000, float(np.percentile(dist, 95)) * 1000
    log("FRAME_CHECK %s off the QR surface median=%.2fmm p95=%.2fmm" % (obj.name, median, p95))
    if median > 10.0:
        raise SystemExit("%s is not in the QR frame (median %.1f mm off its surface)" % (obj.name, median))
    pushed = 0
    if tree is not None:
        coords, pushed = push_out(tree, coords, CLEARANCE)
        log("CLEARANCE %s pushed=%d of %d to %.1fmm off the rest body" % (obj.name, pushed, len(coords), CLEARANCE * 1000))
    return skinned_copy(obj, coords, ref, rig, name), {"clearance_pushed": pushed, "frame_check_median_mm": round(median, 2),
                                                       "frame_check_p95_mm": round(p95, 2)}


def main():
    opts = parse_args(sys.argv)
    if opts.self_check:
        return self_check()
    global DIAG_DEPTH
    DIAG_DEPTH = opts.diag_depth
    if not (opts.garment and opts.out):
        raise SystemExit("--garment and --out are required")
    g, poses = opts.garment, [p for p in opts.poses.split(",") if p]
    female = opts.body == "female"
    rig, body = bpy.data.objects[RIG_F if female else RIG], bpy.data.objects[BODY_F if female else BODY]
    ref = bpy.data.objects[g + ("_F" if female else "_M")]
    qr = ref if opts.qr_shipped else bpy.data.objects[g]
    if female:
        g = g + "_F"                                # sheet and json are named after the shipped item
    set_pose(rig, "apose")                          # the master is saved posed (LeftArm)
    rows, info = {}, {}
    rows["qr"], info["qr"] = fitted_copy(qr, qr, ref, rig, g + "__qr")
    info["qr"]["source"] = qr.name
    for spec in opts.candidate:
        label, obj = load_candidate(spec)
        # The shipped QR fit already went through the fit stage's clearance; the carry skips that stage.
        rows[label], info[label] = fitted_copy(obj, qr, ref, rig, "%s__%s" % (g, label), body_tree(body), opts.carry_smooth,
                                               opts.candidate_frame == "shipped")
        script_dir = os.path.dirname(os.path.abspath(__file__))
        if script_dir not in sys.path:
            sys.path.insert(0, script_dir)
        import garment_weights
        if opts.side_flare > 0:
            from pose_corrective import side_flare
            info[label]["side_flare"] = side_flare(rows[label], rig, body_tree(body), opts.side_hug or 0.15, opts.side_flare,
                                                   opts.side_lateral, log)
        if opts.joint_bones:
            garment_weights.JOINT_BONES = tuple(opts.joint_bones.split(","))
        if opts.densify_joints:
            info[label]["densified_edges"] = garment_weights.densify_near_joints(rows[label], rig, opts.densify_joints)
        if opts.body_weights:
            info[label]["body_weights"] = garment_weights.body_weights(rows[label], body, rig, opts.body_weights)
        if opts.weight_smooth:
            garment_weights.smooth_weights(rows[label], opts.weight_smooth, rig, opts.weight_smooth_band)
        if opts.rigid_openings >= 0:
            info[label]["rigid_opening_verts"] = garment_weights.rigid_openings(rows[label], opts.rigid_openings)
        if opts.rigid_cuffs >= 0:
            info[label]["rigid_cuff_verts"] = garment_weights.rigid_cuffs(rows[label], opts.rigid_cuffs)
            info[label]["weight_smooth"] = opts.weight_smooth
        if opts.side_weights > 0:
            info[label]["side_weights"] = garment_weights.side_weights(rows[label], rig, opts.side_weights, opts.side_weights_share,
                                                                       opts.side_lateral)
        if opts.fit_pass:
            import garment_fit_pass
            clearance_bones = opts.clearance_bones.split(",") if opts.clearance_bones else None
            info[label]["fit_pass"] =garment_fit_pass.fit_pass(
                rows[label], rig, body, poses, set_pose, body_tree, fan, FACE_SAMPLES,
                iters=opts.fit_iters, damping=opts.fit_damping,
                max_push=opts.fit_max_push + max(opts.joint_max_push - opts.fit_max_push, 0.0)
                * garment_weights.joint_falloff(rows[label], rig, 0.2),
                extra_clearance=opts.joint_clearance * garment_weights.joint_falloff(rows[label], rig, 0.12, clearance_bones), log=log)
        if opts.corrective:
            from pose_corrective import build_corrective, knee_region_clearance
            for pose in dict.fromkeys(opts.corrective):
                clearance = opts.corrective_clearance
                if pose == "squat" and opts.knee_back_clearance:
                    clearance = knee_region_clearance(rows[label], rig, clearance, opts.knee_back_clearance, opts.knee_front_clearance)
                info[label]["corrective_" + pose] = build_corrective(
                    rows[label], rig, body, pose, set_pose, body_tree, fan, FACE_SAMPLES, log=log,
                    clearance=clearance, max_push=opts.corrective_max_push, iters=opts.corrective_iters)
            if pose == "squat" and opts.knee_split:
                from pose_corrective import split_knee
                from pose_corrective import knee_flexion
                info[label]["corrective_knee"] = split_knee(rows[label])
                if opts.knee_back_shape:
                    info[label]["corrective_kneeback"] = knee_back_shape(rows[label], rig, body, opts, log)
                set_pose(rig, "squat")
                info[label]["corrective_knee"]["squat_flexion_deg"] = [round(knee_flexion(rig, side), 1) for side in ("Left", "Right")]
                set_pose(rig, "apose")
        for pose in dict.fromkeys(opts.smooth_corrective):
            from pose_corrective import build_smooth_corrective
            info[label]["smooth_corrective_" + pose] = build_smooth_corrective(
                rows[label], rig, pose, set_pose, opts.smooth_corrective_iters, opts.smooth_corrective_radius,
                opts.corrective_max_push, log)
        if opts.cuff_hug >= 0:
            from pose_corrective import build_cuff_hug
            info[label]["cuff_hug"] = build_cuff_hug(rows[label], rig, "arms_up", set_pose, opts.cuff_hug,
                                                     opts.corrective_max_push, log, body, body_tree,
                                                     opts.cuff_hug_clearance)
        if opts.side_hug > 0:
            from pose_corrective import build_side_hug
            info[label]["side_hug"] = build_side_hug(rows[label], rig, "arms_up", set_pose, opts.side_hug,
                                                     opts.corrective_max_push, log, opts.side_lateral)
        info[label]["source"] = spec
    rows["shipped"], info["shipped"] = ref, {"source": ref.name}
    for key, obj in rows.items():
        info[key].update(verts=len(obj.data.vertices), faces=len(obj.data.polygons), weighted=weighted_fraction(obj))
        log("ROWINFO %s %s" % (key, json.dumps(info[key])))
    record = {"garment": g, "rows": info, "poses": poses,
              "tolerances": {"inside_mm": INSIDE_TOL * 1000, "collapse": COLLAPSE, "stretch": STRETCH},
              "metrics": measure(rows, body, rig, poses, correctives=bool(opts.corrective or opts.smooth_corrective or opts.cuff_hug >= 0 or opts.side_hug > 0))}
    os.makedirs(opts.out, exist_ok=True)
    if opts.render:
        shown = {k: v for k, v in rows.items() if k != "shipped"}
        zones = garment_zones(opts.garment)
        record["hidden_body"] = {"zones": sorted(zones), "faces": hide_body_zones(body, rig, zones)}
        log("HIDE zones=%s faces=%d" % (sorted(zones), record["hidden_body"]["faces"]))
        record["sheet"] = render_sheet(shown, body, rig, poses, os.path.join(opts.out, "%s-poses.png" % g),
                                       correctives=bool(opts.corrective or opts.smooth_corrective or opts.cuff_hug >= 0 or opts.side_hug > 0))
    with open(os.path.join(opts.out, "%s.json" % g), "w", encoding="utf-8") as handle:
        json.dump(record, handle, indent=2)
    print("POSEFIT_DONE garment=%s rows=%d poses=%d" % (g, len(rows), len(poses)), flush=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
