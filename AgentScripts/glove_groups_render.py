"""Render the glove's five segmented finger tubes in five colours, in the GLOVE's own frame.

    blender -b clothes-fit\build27.blend --python AgentScripts\glove_groups_render.py -- \
        --out clothes-fit\gloves\groups

If the colours do not land one-per-finger, the tube segmentation is wrong and every per-finger transform built
on it is meaningless - which is a much cheaper thing to find out from a picture than from another fit.
"""

import os
import sys

import bpy
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, "..", "scripts", "complete-asset"))

import glove_fit_dev as dev  # noqa: E402

COLOURS = [(0.85, 0.15, 0.15, 1.0), (0.15, 0.65, 0.20, 1.0), (0.15, 0.35, 0.85, 1.0),
           (0.85, 0.75, 0.10, 1.0), (0.70, 0.20, 0.75, 1.0), (0.10, 0.75, 0.75, 1.0)]


def say(message=""):
    print(message, flush=True)


def main(argv):
    out = "clothes-fit/gloves/groups"
    for i, value in enumerate(argv):
        if value == "--out" and i + 1 < len(argv):
            out = argv[i + 1]
    src = bpy.data.objects["Swat Gloves"]
    raw = [src.matrix_world @ v.co for v in src.data.vertices]
    polys = [tuple(p.vertices) for p in src.data.polygons]
    adj = dev.adjacency(len(raw), polys)
    order = sorted(range(len(raw)), key=lambda i: raw[i].x)
    xs = [raw[i].x for i in order]
    gap, cut = 0.0, len(xs) // 2
    for i in range(1, len(xs)):
        if xs[i] - xs[i - 1] > gap:
            gap, cut = xs[i] - xs[i - 1], i
    clusters = [order[:cut], order[cut:]]
    clusters.sort(key=lambda idx: sum(raw[i].x for i in idx) / len(idx))

    for c, idx in enumerate(clusters):
        pts = [raw[i] for i in idx]
        local = dev.local_adjacency(idx, adj)
        axis, centre = dev.pca_axis(pts)
        rim_plane = min(p.dot(axis) for p in pts)
        # use the same rim frame the fit uses: the boundary loop nearest the low end
        loops = dev.boundary_loops(polys, len(raw))
        say("cluster %d: %d boundary loops" % (c, len(loops)))
        wrist, normal, reach = None, axis, 0.0
        best = None
        for loop in loops:
            members_local = [k for k, g in enumerate(idx) if g in set(loop)]
            if len(members_local) < 8:
                continue
            centre_l, normal_l, radius_l = dev.plane_through(pts, [k for k in range(len(pts)) if idx[k] in set(loop)])
            if best is None or radius_l < best[0]:
                best = (radius_l, centre_l, normal_l)
        if best is None:
            say("cluster %d: no rim" % c)
            continue
        wrist = best[1]
        normal = best[2]
        bulk = sum(pts, Vector()) / len(pts)
        if (bulk - wrist).dot(normal) < 0:
            normal = -normal
        reach = max((p - wrist).dot(normal) for p in pts)
        say("cluster %d rim=(%+.3f,%+.3f,%+.3f) reach %.3f" % (c, wrist.x, wrist.y, wrist.z, reach))

        fingers = dev.segment_tubes(pts, local, wrist, normal, reach * 0.62, minimum=8)
        thumb = dev.segment_tubes(pts, local, wrist, normal, reach * 0.42, minimum=10)
        thumb_seed = min(thumb, key=len) if len(thumb) >= 2 else None
        fingers = [f for f in fingers if thumb_seed is None or not (set(f) & set(thumb_seed))]
        groups = dev.grow_tubes(pts, fingers, local, wrist, normal, reach * 0.52)
        if thumb_seed:
            groups = groups + [list(thumb_seed)]
        say("cluster %d groups %s" % (c, [len(g) for g in groups]))

        # duplicate the glove cluster into one object per group so the split is visible as colour
        for k, group in enumerate(groups):
            mesh = src.data.copy()
            mesh.materials.clear()
            mesh.materials.append(None)
            obj = bpy.data.objects.new("~tube_%d_%d" % (c, k), mesh)
            bpy.context.scene.collection.objects.link(obj)
            obj.matrix_world = src.matrix_world.copy()
            material = bpy.data.materials.new("tube_%d_%d" % (c, k))
            material.use_nodes = True
            material.node_tree.nodes["Principled BSDF"].inputs[0].default_value = COLOURS[k % len(COLOURS)]
            mesh.materials[0] = material
            wanted = set(idx[i] for i in group)
            for poly in mesh.polygons:
                poly.material_index = 0
                poly.use_smooth = False
            # delete everything outside this group's vertices
            import bmesh
            bm = bmesh.new()
            bm.from_mesh(mesh)
            doomed = [v for v in bm.verts if v.index not in wanted]
            bmesh.ops.delete(bm, geom=doomed, context="VERTS")
            bm.to_mesh(mesh)
            bm.free()
        src.hide_render = True

    os.makedirs(out, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(os.path.join(out, "groups.blend")))
    say("SAVED %s" % os.path.join(out, "groups.blend"))


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
