"""Render a rebuilt mesh beside the original, so "same shape" is checked by eye too.

The measured error is the argument that the rebuild is faithful - it is flat across a 90x
range of triangle counts, which means the discarded triangles were noise. But a number
cannot show a MISSING feature, and a missing feature is the one failure mode that
matters: a clipped corner or a lip could be gone and the error would barely move, because
those are small parts of a large surface.

So this renders both from the same camera and puts them side by side.

Run:
    blender.exe --background --factory-startup --python scripts/pavement/render_compare_shape.py -- \
        --original A:\\...\\aprons.blend --rebuilt A:\\...\\mesh0_low.blend --out A:\\...\\shape-cmp
"""

import os
import sys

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


def _load_geometry(path, obj_name):
    """Plain coordinates and index tuples, which is all that survives a file swap."""
    bpy.ops.wm.open_mainfile(filepath=path)
    obj = bpy.data.objects.get(obj_name)
    if obj is None:
        meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH']
        meshes.sort(key=lambda o: -len(o.data.polygons))
        obj = meshes[0] if meshes else None
    if obj is None:
        return None
    return ([tuple(v.co) for v in obj.data.vertices],
            [tuple(p.vertices) for p in obj.data.polygons],
            obj.name)


def _place(verts, faces, offset_x, name):
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(verts, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    grey = bpy.data.materials.new("M_" + name)
    grey.use_nodes = True
    gb = grey.node_tree.nodes.get("Principled BSDF")
    if gb:
        gb.inputs['Base Color'].default_value = (0.62, 0.62, 0.62, 1.0)
        gb.inputs['Roughness'].default_value = 0.6
    obj.data.materials.append(grey)
    # Centre each on its own origin, then separate them along X so one camera sees both
    # at the same scale. Framing them separately would hide a size difference.
    cx = (min(v[0] for v in verts) + max(v[0] for v in verts)) * 0.5
    cy = (min(v[1] for v in verts) + max(v[1] for v in verts)) * 0.5
    cz = (min(v[2] for v in verts) + max(v[2] for v in verts)) * 0.5
    obj.location = (-cx + offset_x, -cy, -cz)
    return obj


def main():
    original = _arg("original")
    rebuilt = _arg("rebuilt")
    out = _arg("out", r"A:\Zombera\zombera_city_export\shape-cmp")
    orig_name = _arg("original_object", "Mesh_0")
    rebuilt_name = _arg("rebuilt_object", "Mesh_0_low")

    a = _load_geometry(original, orig_name)
    b = _load_geometry(rebuilt, rebuilt_name)
    if a is None or b is None:
        print("CMP_FAILED could not load both meshes")
        raise SystemExit(1)
    print("CMP_ORIGINAL=%s tris=%d" % (a[2], len(a[1])))
    print("CMP_REBUILT=%s tris=%d" % (b[2], len(b[1])))

    bpy.ops.wm.read_factory_settings(use_empty=True)
    pv.setup_render(1100, 48, 'CYCLES')
    pv.setup_world(strength=0.55, sun_disc=False, ground_albedo=0.5)
    pv.add_sun(3.2)

    span = max(max(v[0] for v in a[0]) - min(v[0] for v in a[0]),
               max(v[1] for v in a[0]) - min(v[1] for v in a[0]))
    gap = span * 0.75
    _place(a[0], a[1], -gap * 0.5, "original")
    _place(b[0], b[1], gap * 0.5, "rebuilt")

    d = span * 2.6
    for name, eye in [("shape-cmp-persp.png", (d * 0.5, -d * 0.8, d * 0.5)),
                      ("shape-cmp-top.png", (0.0, -span * 0.05, d))]:
        cam = pv.add_camera("C_" + name, eye, (0.0, 0.0, 0.0))
        bpy.context.scene.camera = cam
        bpy.context.scene.render.filepath = os.path.join(os.path.dirname(out), name)
        bpy.ops.render.render(write_still=True)
        print("CMP_RENDER=%s" % bpy.context.scene.render.filepath)
    print("CMP_DONE")


if __name__ == "__main__":
    main()
