"""Split hard edges and orient only closed proxy primitives outward."""
import math

import bmesh
import bpy


def _components(bm):
    seen = set()
    for f in bm.faces:
        if f.index in seen:
            continue
        stack, comp = [f], []
        while stack:
            g = stack.pop()
            if g.index in seen:
                continue
            seen.add(g.index)
            comp.append(g)
            for e in g.edges:
                for h in e.link_faces:
                    if h.index not in seen:
                        stack.append(h)
        yield comp


def split_sharp(obj, angle_deg=30.0):
    me = obj.data
    before = len(me.vertices)
    bm = bmesh.new()
    bm.from_mesh(me)
    edges = []
    for e in bm.edges:
        if len(e.link_faces) == 2:
            try:
                if e.calc_face_angle() > math.radians(angle_deg):
                    edges.append(e)
            except ValueError:
                pass
    bm.faces.ensure_lookup_table()
    closed = 0
    opened = 0
    # Detect closed shells BEFORE splitting: split_edges turns every cut into a
    # boundary, so a post-split watertight test is always false.
    for comp in _components(bm):
        is_closed = all(len(e.link_faces) == 2 for f in comp for e in f.edges)
        if is_closed:
            bmesh.ops.recalc_face_normals(bm, faces=comp)
            ctr = sum((v.co for v in {v for f in comp for v in f.verts}),
                      __import__("mathutils").Vector()) / max(
                          1, len({v for f in comp for v in f.verts}))
            score = sum(f.normal.dot(f.calc_center_median() - ctr) * f.calc_area()
                        for f in comp)
            if score < 0:
                bmesh.ops.reverse_faces(bm, faces=comp)
            closed += 1
        else:
            opened += 1
    if edges:
        bmesh.ops.split_edges(bm, edges=edges)
    bm.to_mesh(me)
    bm.free()
    for p in me.polygons:
        p.use_smooth = False
    me.update()
    return {"verts_before": before, "verts_after": len(me.vertices),
            "sharp_edges": len(edges), "angle_deg": angle_deg,
            "closed_components": closed, "open_components_left": opened}
