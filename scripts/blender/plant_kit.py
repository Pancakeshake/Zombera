"""Simple low-poly street plants for the street-furniture kit (imported by street_furniture_kit.py; no main).

Trunks are tapered rods, canopies are lumpy flattened icosphere blobs, palm fronds and flax leaves are bent cards.
Blender frame, +Z up from the ground pivot. The hedge segment runs along Blender Y from -1 to +1 m (glTF Z), so
segments snap end to end every 2 m. Builders match power_pole_kit: (name, coll, mats) -> (obj, attach, extras).
"""

import math
import random

import bmesh
import bpy
from mathutils import Matrix, Vector

MATS = {"bark_pale": (0.62, 0.58, 0.50), "bark": (0.22, 0.16, 0.11), "gum_leaf": (0.16, 0.22, 0.13),
        "leaf": (0.08, 0.18, 0.05), "leaf_dark": (0.04, 0.11, 0.03), "frond": (0.13, 0.22, 0.05),
        "flax": (0.20, 0.15, 0.07)}
ORDER = list(MATS)


def _tag(verts, mat):
    for f in {f for v in verts for f in v.link_faces}:
        f.material_index = ORDER.index(mat)


def rod(bm, a, b, r1, r2, mat, segs=7):
    a, b = Vector(a), Vector(b)
    m = Matrix.Translation((a + b) / 2) @ (b - a).to_track_quat("Z", "Y").to_matrix().to_4x4()
    _tag(bmesh.ops.create_cone(bm, cap_ends=True, segments=segs, radius1=r1, radius2=r2,
                               depth=(b - a).length, matrix=m)["verts"], mat)


def blob(bm, rng, centre, radius, squash, mat, lumps=0.18):
    """80-tri icosphere (bmesh subdivisions=2), flattened by squash, each vertex pushed in/out by up to lumps of the radius."""
    m = Matrix.Translation(centre) @ Matrix.Diagonal((radius, radius, radius * squash, 1.0))
    verts = bmesh.ops.create_icosphere(bm, subdivisions=2, radius=1.0, matrix=m)["verts"]
    c = Vector(centre)
    for v in verts:
        v.co = c + (v.co - c) * (1.0 + rng.uniform(-lumps, lumps))
    _tag(verts, mat)


def card(bm, base, yaw, pitch, droop, length, width, mat, segs=3, tip=0.15):
    """Leaf strip from base: starts pitch degrees above horizontal toward yaw, bends down by droop over its length."""
    side = Vector((-math.sin(yaw), math.cos(yaw), 0.0))
    p, rows = Vector(base), []
    for i in range(segs + 1):
        t = i / segs
        w = width * (1.0 - t * (1.0 - tip)) / 2
        rows.append((bm.verts.new(p - side * w), bm.verts.new(p + side * w)))
        a = math.radians(pitch - droop * t)
        p = p + Vector((math.cos(a) * math.cos(yaw), math.cos(a) * math.sin(yaw), math.sin(a))) * (length / segs)
    faces = [bm.faces.new((r0[0], r1[0], r1[1], r0[1])) for r0, r1 in zip(rows, rows[1:])]
    _tag([v for f in faces for v in f.verts], mat)


def _finish(name, bm, coll, mats):
    mesh = bpy.data.meshes.new(name)
    bm.normal_update()
    bm.to_mesh(mesh)
    bm.free()
    for key in ORDER:
        mesh.materials.append(mats[key])
    obj = bpy.data.objects.new(name, mesh)
    coll.objects.link(obj)
    return obj, [], {}


def gum(name, coll, mats):
    """Eucalyptus: pale forked trunk, open crown of separate grey-green clumps."""
    bm, rng = bmesh.new(), random.Random(11)
    rod(bm, (0, 0, 0), (0.2, 0, 6.0), 0.35, 0.24, "bark_pale")
    for tip in ((-1.8, 0.6, 10.0), (1.6, -0.9, 10.8), (0.4, 1.6, 11.5)):
        rod(bm, (0.2, 0, 5.8), tip, 0.22, 0.10, "bark_pale", segs=6)
    for c, r in (((-2.4, 0.9, 10.6), 2.2), ((2.2, -1.2, 11.4), 2.4), ((0.5, 2.1, 12.2), 2.0),
                 ((0.0, -0.2, 12.6), 1.8), ((-0.8, -1.8, 11.0), 1.6)):
        blob(bm, rng, c, r, 0.55, "gum_leaf", lumps=0.25)
    return _finish(name, bm, coll, mats)


def street(name, coll, mats):
    """Round street tree: short dark trunk, one dense rounded crown."""
    bm, rng = bmesh.new(), random.Random(23)
    rod(bm, (0, 0, 0), (0, 0, 3.2), 0.20, 0.15, "bark")
    blob(bm, rng, (0, 0, 4.7), 2.5, 0.85, "leaf")
    blob(bm, rng, (0.9, 0.6, 5.8), 1.5, 0.8, "leaf")
    blob(bm, rng, (-1.0, -0.5, 5.4), 1.4, 0.8, "leaf")
    return _finish(name, bm, coll, mats)


def palm(name, coll, mats):
    """Queen/cocos style palm: slim slightly leaning trunk, 12 drooping frond cards."""
    bm = bmesh.new()
    top = Vector((0.35, 0.0, 8.5))
    rod(bm, (0, 0, 0), (0.1, 0, 4.0), 0.24, 0.21, "bark_pale", segs=8)
    rod(bm, (0.1, 0, 4.0), top, 0.21, 0.18, "bark_pale", segs=8)
    for i in range(12):
        yaw = i * math.tau / 12 + (0.13 if i % 2 else 0.0)
        card(bm, top, yaw, 45 if i % 2 else 25, 90, 3.2, 0.7, "frond", segs=4)
    return _finish(name, bm, coll, mats)


def hedge(name, coll, mats):
    """Clipped box hedge segment, 2 m along Y, 0.7 m deep at the base, 1 m tall, top narrowed to 0.55 m."""
    bm = bmesh.new()
    m = Matrix.Translation((0, 0, 0.5)) @ Matrix.Diagonal((0.7, 2.0, 1.0, 1.0))
    verts = bmesh.ops.create_cube(bm, size=1.0, matrix=m)["verts"]
    for v in verts:
        v.co.x *= 0.55 / 0.7 if v.co.z > 0.5 else 1.0
    _tag(verts, "leaf_dark")
    obj, attach, extras = _finish(name, bm, coll, mats)
    return obj, attach, {"snap_end_a": (0.0, -1.0, 0.0), "snap_end_b": (0.0, 1.0, 0.0)}


def mound(name, coll, mats):
    bm, rng = bmesh.new(), random.Random(5)
    blob(bm, rng, (0, 0, 0.45), 0.65, 0.75, "leaf")
    blob(bm, rng, (0.35, 0.2, 0.55), 0.4, 0.9, "leaf")
    return _finish(name, bm, coll, mats)


def upright(name, coll, mats):
    bm, rng = bmesh.new(), random.Random(9)
    blob(bm, rng, (0, 0, 0.6), 0.55, 1.1, "leaf_dark")
    blob(bm, rng, (0.05, 0.05, 1.35), 0.42, 1.1, "leaf_dark")
    return _finish(name, bm, coll, mats)


def spiky(name, coll, mats):
    """Agave / NZ flax clump: 14 stiff leaf cards fanning out of the ground."""
    bm, rng = bmesh.new(), random.Random(3)
    for i in range(14):
        yaw = i * 2.4  # golden-angle spread
        card(bm, (0, 0, 0.02), yaw, rng.uniform(45, 80), rng.uniform(10, 30), rng.uniform(0.8, 1.15), 0.12, "flax",
             segs=2, tip=0.05)
    return _finish(name, bm, coll, mats)


PLANTS = (("SM_Tree_Gum", "tree", gum), ("SM_Tree_Street", "tree", street), ("SM_Tree_Palm", "palm", palm),
          ("SM_Hedge_Box_02", "hedge", hedge), ("SM_Shrub_Mound", "shrub", mound),
          ("SM_Shrub_Upright", "shrub", upright), ("SM_Shrub_Spiky", "shrub", spiky))
