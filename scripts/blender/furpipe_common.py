"""FURPIPE common: object lookup, pose, evaluated meshes, connectivity and weight helpers.

Used by the `template` fit method (Fur_Rimmed_Jacket only).  Every function is pure geometry /
bookkeeping; the stage modules own the recipes.
"""
import math
from collections import defaultdict

import bpy
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

RACES = {
    "M": ("UMA_Human_Male", "Hips", "Fur_Rimmed_Jacket_M", "Brown_Leather_Jacket_M"),
    "F": ("UMA_Human_Female", "Hips_Female", "Fur_Rimmed_Jacket_F", "Brown_Leather_Jacket_F"),
}
BODY_OF = {"M": "UMA_Human_Male", "F": "UMA_Human_Female"}
RIG_OF = {"M": "Hips", "F": "Hips_Female"}


def log(tag, *args):
    print("[FURPIPE %s]" % tag, *args, flush=True)


def deselect_all():
    """Background-safe replacement for bpy.ops.object.select_all (whose poll needs a 3D context)."""
    for obj in bpy.context.view_layer.objects:
        obj.select_set(False)


def set_pose(rig, deg):
    for pb in rig.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)
    if deg:
        mw = rig.matrix_world
        mwi = mw.inverted()
        for side in ("Left", "Right"):
            pb = rig.pose.bones.get(side + "Arm")
            if pb is None:
                continue
            ang = math.radians(deg) * (-1.0 if side == "Left" else 1.0)
            head = mw @ pb.bone.head_local
            rot = Matrix.Rotation(ang, 4, Vector((0, 1, 0)))
            mat = Matrix.Translation(head) @ rot @ Matrix.Translation(-head)
            pb.matrix = (mwi @ mat @ mw) @ pb.bone.matrix_local
    bpy.context.view_layer.update()


def ev_mesh(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = ev.matrix_world.copy()
    pts = [mw @ v.co for v in me.vertices]
    polys = [tuple(p.vertices) for p in me.polygons]
    nm = mw.to_3x3().inverted().transposed()
    nrm = [(nm @ v.normal).normalized() for v in me.vertices]
    ev.to_mesh_clear()
    return pts, polys, nrm


def bvh_of(pts, polys):
    return BVHTree.FromPolygons([tuple(p) for p in pts], polys)


def body_reference(body):
    """The body's vertex centroid - the same point `surface faces outward` measures about.

    A garment that encloses it must read a POSITIVE signed volume per island; an open fur rim
    built from a boundary loop is wound by that loop's direction, which is not consistent between
    openings, so the rims need this reference to decide their own winding.
    """
    pts, _polys, _normals = ev_mesh(body)
    return sum(pts, Vector()) / max(1, len(pts))


def signed_volume_world(verts_world, faces, ref):
    """Fan-triangulated signed volume of a face set about `ref`, in world units (m3).

    The arithmetic is the verify check's `mesh_island_volumes`: a fan from each face's first
    vertex about `ref`, summed as a.dot(b.cross(c)) / 6. Positive = front faces point away from
    the reference. Works for an open strip too - the same measurement the check applies.
    """
    acc = 0.0
    for f in faces:
        a = verts_world[f[0]] - ref
        for k in range(1, len(f) - 1):
            b = verts_world[f[k]] - ref
            c = verts_world[f[k + 1]] - ref
            acc += a.dot(b.cross(c)) / 6.0
    return acc


def orient_faces_outward(verts_world, faces, ref):
    """Reverse a face list whose signed volume about `ref` is negative; return (faces, volume).

    Only the loop cycle of each face is reversed. Vertex indices/order, positions, weights and
    per-vertex UVs are untouched, so the delivered mesh differs from the unfixed one ONLY in the
    winding (and therefore normal) of the affected faces.
    """
    vol = signed_volume_world(verts_world, faces, ref)
    if vol < 0.0:
        faces = [tuple(reversed(f)) for f in faces]
    return faces, vol


def orient_mesh_islands_outward(obj, reference_world, min_faces=8):
    """Final-operation winding fix: reverse every surface island that is inside-out.

    This runs LAST, after every position/weight/UV-looking stage, because the winding cannot be
    changed without also changing the face normals - and the earlier recipe stages (the FurUV
    shrink-wrap/Data-Transfer, the clearance push) consult geometry. Measured when the same
    reversal was done at the rim-building step (build 1014 vs 1012): 138 vertices moved by up to
    0.325 um and 16 UV corners by <= 6e-8, i.e. the fix changed the delivered floats. Done here,
    the mesh saved differs from the unfixed one ONLY in the loop cycle of the negative islands.

    The measurement is the verify check's own: fan-triangulated signed volume about the body
    vertex centroid, per connected component, islands under `min_faces` skipped. The returned
    report is written into the method JSON.

    `bmesh.ops.reverse_faces` reverses each face's loop cycle; vertices, weights and loop custom
    data (UVs) move with their corners, so no vertex coordinate or UV value is rewritten.
    """
    import bmesh

    me = obj.data
    mw = obj.matrix_world
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.faces.ensure_lookup_table()
    bm.verts.ensure_lookup_table()
    bm.verts.index_update()
    world = [mw @ v.co for v in bm.verts]

    seen = set()
    islands = []
    for first in bm.faces:
        if first in seen:
            continue
        seen.add(first)
        stack = [first]
        group = []
        while stack:
            face = stack.pop()
            group.append(face)
            for edge in face.edges:
                for nxt in edge.link_faces:
                    if nxt not in seen:
                        seen.add(nxt)
                        stack.append(nxt)
        islands.append(group)

    report = []
    for group in islands:
        if len(group) < min_faces:
            continue
        faces = [tuple(v.index for v in f.verts) for f in group]
        vol = signed_volume_world(world, faces, reference_world)
        vids = sorted({i for f in faces for i in f})
        xyz = [world[i] for i in vids]
        lo = [round(min(p[j] for p in xyz), 4) for j in range(3)]
        hi = [round(max(p[j] for p in xyz), 4) for j in range(3)]
        if vol < 0.0:
            bmesh.ops.reverse_faces(bm, faces=group)
        report.append({"faces": len(group), "verts": len(vids),
                       "signed_volume_before_m3": round(vol, 6), "reversed": bool(vol < 0.0),
                       "bbox": [lo, hi]})
    bm.to_mesh(me)
    bm.free()
    me.update()
    if hasattr(obj, "data") and obj.data is not None:
        obj.data.update()
    return report


def components(me):
    parent = list(range(len(me.vertices)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for e in me.edges:
        a, b = find(e.vertices[0]), find(e.vertices[1])
        if a != b:
            parent[a] = b
    grp = defaultdict(list)
    for i in range(len(me.vertices)):
        grp[find(i)].append(i)
    return sorted(grp.values(), key=len, reverse=True)


def boundary_loops(me):
    cnt = {}
    for p in me.polygons:
        vs = list(p.vertices)
        for i in range(len(vs)):
            a, b = vs[i], vs[(i + 1) % len(vs)]
            k = (a, b) if a < b else (b, a)
            cnt[k] = cnt.get(k, 0) + 1
    bnd = [e for e, c in cnt.items() if c == 1]
    adj = defaultdict(list)
    for a, b in bnd:
        adj[a].append(b)
        adj[b].append(a)
    used, loops = set(), []
    for e in sorted(bnd):
        if e in used:
            continue
        a, b = e
        used.add(e)
        path = [a, b]
        prev, cur = a, b
        while True:
            nx = [n for n in adj[cur] if n != prev]
            if not nx:
                break
            nxt = nx[0]
            if nxt == a:
                break
            if len(nx) > 1:
                nx2 = [n for n in nx if n not in path]
                if not nx2:
                    break
                nxt = nx2[0]
            path.append(nxt)
            used.add((min(cur, nxt), max(cur, nxt)))
            prev, cur = cur, nxt
        used.add((min(cur, a), max(cur, a)))
        loops.append(path)
    return loops


def weights_of(ob, vi):
    return {ob.vertex_groups[g.group].name: g.weight for g in ob.data.vertices[vi].groups}


def set_weights(ob, vi, wd, limit=4):
    for vg in ob.vertex_groups:
        try:
            vg.remove([vi])
        except Exception:
            pass
    items = sorted(wd.items(), key=lambda kv: -kv[1])[:limit]
    tot = sum(w for _, w in items)
    if tot <= 0:
        return
    for name, w in items:
        vg = ob.vertex_groups.get(name) or ob.vertex_groups.new(name=name)
        vg.add([vi], w / tot, "REPLACE")


def weight_stats(me):
    sums = []
    infl = []
    zero = 0
    for v in me.vertices:
        s = sum(g.weight for g in v.groups)
        sums.append(s)
        infl.append(len(v.groups))
        if not v.groups:
            zero += 1
    return {"verts": len(sums), "sum_min": min(sums), "sum_max": max(sums),
            "bad": sum(1 for s in sums if abs(s - 1.0) > 1e-4), "zero": zero,
            "max_influences": max(infl) if infl else 0}


def clear_rig(rig):
    if rig.animation_data:
        rig.animation_data_clear()
    set_pose(rig, 0)
