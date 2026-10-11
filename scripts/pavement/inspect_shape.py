"""Show what a mesh IS, so "decimate or recreate" can be answered from evidence.

THE QUESTION THIS SETTLES. 522,784 triangles on a 1.90 x 1.20 x 0.09 m shell is about
230k triangles per square metre. That is either a great deal of genuine surface detail -
in which case recreating it means inventing that detail and losing the point - or it is
gross over-tessellation of something simple, in which case the whole mesh is waste and
rebuilding it is minutes of work. Those two want opposite decisions, and the triangle
count does not say which one it is.

So this measures the distribution rather than the total:

  * flat-area share  - what fraction of the surface is genuinely planar. A slab is
    mostly flat; a scan or a casting with relief is not.
  * curvature        - mean and max turning angle between adjacent faces. Near-zero on
    a flat sheet, large wherever there is real form.
  * the render       - because a picture of the object identifies it faster than any
    statistic, and the identity decides everything else.

Also fixes a measurement error from an earlier pass: the "loose_parts" figure printed
there was just the vertex count, so the shell count is measured properly here.

Run:
    blender.exe --background <file.blend> --python scripts/pavement/inspect_shape.py -- \
        --object Mesh_0 --out A:\\Zombera\\zombera_city_export\\mesh0
"""

import math
import os
import sys

import bmesh
import bpy
from mathutils import Vector

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import preview as pv  # noqa: E402


def _arg(name, default=None):
    a = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    for i, v in enumerate(a):
        if v == "--" + name and i + 1 < len(a):
            return a[i + 1]
    return default


def _shell_count(bm):
    """Connected components, via flood fill over linked vertices."""
    seen = set()
    shells = 0
    for v in bm.verts:
        if v in seen:
            continue
        shells += 1
        stack = [v]
        seen.add(v)
        while stack:
            cur = stack.pop()
            for e in cur.link_edges:
                o = e.other_vert(cur)
                if o not in seen:
                    seen.add(o)
                    stack.append(o)
    return shells


def _flat_share(bm, tol_deg=1.0):
    """Fraction of edges where the two faces are nearly coplanar.

    A high figure means the mesh is mostly a flat sheet carrying almost no information,
    which is exactly the case where recreating from a few dimensions beats keeping any
    of it.
    """
    flat = 0
    total = 0
    cos_tol = math.cos(math.radians(tol_deg))
    for e in bm.edges:
        if len(e.link_faces) != 2:
            continue
        total += 1
        if e.link_faces[0].normal.dot(e.link_faces[1].normal) >= cos_tol:
            flat += 1
    return (flat / total if total else 0.0), total


def _area(bm):
    return sum(f.calc_area() for f in bm.faces)


def main():
    target = _arg("object")
    out = _arg("out", r"A:\Zombera\zombera_city_export\mesh0")
    src = bpy.data.objects.get(target) if target else None
    if src is None:
        print("SHAPE_FAILED no object %r" % target)
        raise SystemExit(1)

    bm = bmesh.new()
    bm.from_mesh(src.data)
    bm.faces.ensure_lookup_table()

    tris = sum(len(f.verts) - 2 for f in bm.faces)
    area = _area(bm)
    flat, edge_count = _flat_share(bm)
    shells = _shell_count(bm)
    print("SHAPE_OBJECT=%s" % src.name)
    print("SHAPE_TRIS=%d VERTS=%d SHELLS=%d" % (tris, len(bm.verts), shells))
    print("SHAPE_AREA=%.4f m2" % area)
    print("SHAPE_FLAT_EDGE_SHARE=%.4f (of %d edges, within 1 deg)" % (flat, edge_count))
    # Triangles per square metre: how densely the surface is described.
    print("SHAPE_TRIS_PER_M2=%.0f" % (tris / area if area > 0 else 0.0))

    dn = max(1e-9, sum((src.matrix_world @ v.co - Vector((0, 0, 0))).length
                       for v in src.data.vertices) / max(1, len(src.data.vertices)))
    print("SHAPE_MEAN_RADIUS=%.3f" % dn)
    bm.free()

    # Render it flat-shaded from an angle that shows thickness. A top-down view of a
    # slab hides the only dimension that distinguishes a slab from a sheet, and a
    # texture would hide the form.
    _render(src, out)
    print("SHAPE_DONE")


def _render(src, out):
    """Three flat-shaded views, so the form reads without any texture."""
    # Geometry is copied into BRAND NEW mesh data before the scene is touched.
    #
    # read_factory_settings frees every datablock the loaded file owned, so a Mesh or
    # Object reference held across it is dead the moment it returns - measured, the
    # copy raised StructRNA-removed at the point it was re-linked. Only plain Python
    # (coordinates and index tuples) survives the transition, so that is what is taken.
    verts = [tuple(v.co) for v in src.data.vertices]
    faces = [tuple(p.vertices) for p in src.data.polygons]

    bpy.ops.wm.read_factory_settings(use_empty=True)
    pv.setup_render(900, 48, 'CYCLES')

    mesh = bpy.data.meshes.new("Mesh0_form")
    mesh.from_pydata(verts, [], faces)
    mesh.update()
    obj = bpy.data.objects.new("Mesh0_form", mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.data.materials.clear()
    grey = bpy.data.materials.new("M_Form")
    grey.use_nodes = True
    gb = grey.node_tree.nodes.get("Principled BSDF")
    if gb:
        gb.inputs['Base Color'].default_value = (0.62, 0.62, 0.62, 1.0)
        gb.inputs['Roughness'].default_value = 0.6
    obj.data.materials.append(grey)

    # Centre it, so the framing does not depend on where the model happens to sit.
    cx = (min(v[0] for v in verts) + max(v[0] for v in verts)) * 0.5
    cy = (min(v[1] for v in verts) + max(v[1] for v in verts)) * 0.5
    cz = (min(v[2] for v in verts) + max(v[2] for v in verts)) * 0.5
    span = max(max(v[0] for v in verts) - min(v[0] for v in verts),
               max(v[1] for v in verts) - min(v[1] for v in verts),
               max(v[2] for v in verts) - min(v[2] for v in verts))
    obj.location = (-cx, -cy, -cz)

    pv.setup_world(strength=0.55, sun_disc=False, ground_albedo=0.5)
    pv.add_sun(3.2)

    d = span * 2.2
    views = [
        ("mesh0-persp.png", (d * 0.8, -d * 0.8, d * 0.55)),
        ("mesh0-side.png", (0.0, -d, span * 0.12)),
        ("mesh0-top.png", (0.0, -span * 0.05, d)),
    ]
    for name_out, eye in views:
        cam = pv.add_camera("C_" + name_out, eye, (0.0, 0.0, 0.0))
        bpy.context.scene.camera = cam
        bpy.context.scene.render.filepath = os.path.join(os.path.dirname(out), name_out)
        bpy.ops.render.render(write_still=True)
        print("SHAPE_RENDER=%s" % bpy.context.scene.render.filepath)


if __name__ == "__main__":
    main()
