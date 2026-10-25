"""Shared geometry helpers for the helmet fit: head frame, closed-shell BVH, signed distance.

The fitted helmet is an OPEN shell (64 boundary edges at the neck opening). A nearest-normal sign on an
open shell cannot answer "is this body point inside the helmet": behind the mask, the nearest face is the
back of the mask and its outward normal points away from the face, so a nose clearly inside the helmet
reads as "outside". Closing the boundary loops in memory (never on disk) makes the helmet a solid, and
then negative signed distance is unambiguously inside. That is what every number below uses.
"""

import bmesh
import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree


def head_frame(rig):
    mw = rig.matrix_world
    bones = rig.data.bones
    head_h = mw @ bones["Head"].head_local
    head_t = mw @ bones["Head"].tail_local
    eye_l = mw @ bones["LeftEye"].head_local
    eye_r = mw @ bones["RightEye"].head_local
    up = (head_t - head_h).normalized()
    right = (eye_l - eye_r).normalized()
    right = (right - up * right.dot(up)).normalized()
    forward = right.cross(up).normalized()
    return dict(head_h=head_h, head_t=head_t, eye_l=eye_l, eye_r=eye_r,
                up=up, right=right, forward=forward,
                origin=head_h + up * 0.10,
                eye_z=(eye_l - head_h).dot(up))


def local_point(p, frame):
    d = p - frame["origin"]
    return Vector((d.dot(frame["right"]), d.dot(frame["forward"]), d.dot(frame["up"])))


def world_point(local, frame):
    return frame["origin"] + frame["right"] * local.x + frame["forward"] * local.y + frame["up"] * local.z


def mesh_points(obj):
    mw = obj.matrix_world
    return [mw @ v.co for v in obj.data.vertices], [tuple(p.vertices) for p in obj.data.polygons]


def closed_shell(obj):
    """World-space BVH of the helmet with its boundary loops filled, and the added face indices.

    Returns (points, polys, bvh, added_faces). The caller must not write these back: the fill exists only
    to make the inside/outside question well-posed.
    """
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.verts.ensure_lookup_table()
    bm.edges.ensure_lookup_table()
    boundary = [e for e in bm.edges if len(e.link_faces) == 1]
    original_faces = len(bm.faces)
    if boundary:
        bmesh.ops.holes_fill(bm, edges=boundary, sides=0)
        bm.edges.ensure_lookup_table()
        left = [e for e in bm.edges if len(e.link_faces) == 1]
        if left:
            bmesh.ops.triangle_fill(bm, use_beauty=True, use_dissolve=False, edges=left)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    bm.verts.index_update()
    bm.faces.index_update()
    volume = bm.calc_volume(signed=True)
    mw = obj.matrix_world
    points = [mw @ v.co for v in bm.verts]
    polys = [tuple(v.index for v in f.verts) for f in bm.faces]
    if volume < 0.0:
        polys = [tuple(reversed(p)) for p in polys]
    bm.free()
    bvh = BVHTree.FromPolygons([tuple(p) for p in points], polys, all_triangles=False, epsilon=0.0)
    return points, polys, bvh, len(polys) - original_faces


def signed(bvh, point):
    hit = bvh.find_nearest(point, 2.0)
    if hit[0] is None:
        return None
    loc, normal, _index, _dist = hit
    return (point - loc).dot(normal)


def distance(bvh, point):
    hit = bvh.find_nearest(point, 2.0)
    return None if hit[0] is None else hit[3]
