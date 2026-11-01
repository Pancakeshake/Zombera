"""
Build the R2 riding lance - headless Blender.

3.4 m wooden lance, steel tip, a hand guard at the grip. Origin at the grip, long axis +Y
pointing at the tip, object scale 1, about 300 triangles. Exported with the same FBX
settings as the placeholders so Unity imports it without a 0.01 object scale.

Output (default A:\\Zombera\\artifacts\\riding-horses\\blender\\Lance.fbx).

Run:
  "C:\\Program Files\\Blender Foundation\\Blender 5.1\\blender.exe" --background --factory-startup \
      --python scripts\\blender\\build_lance.py -- --out artifacts\\riding-horses\\blender
"""

import bpy
import bmesh
import math
import os
import sys
from mathutils import Vector

TAU = math.pi * 2.0
SIDES = 12
BUTT_Y = -0.90
SHAFT_END_Y = 2.15
TIP_Y = 2.50
LENGTH = TIP_Y - BUTT_Y


def ring_xy(y, radius, sides=SIDES):
    return [Vector((math.cos(TAU * i / sides) * radius, y,
                    math.sin(TAU * i / sides) * radius)) for i in range(sides)]


def add_quad(faces, a, b, c, d):
    faces.append((a, b, c, d))


class Builder:
    def __init__(self):
        self.verts = []
        self.faces = []
        self.materials = []

    def vert(self, co):
        self.verts.append((float(co.x), float(co.y), float(co.z)))
        return len(self.verts) - 1

    def loft(self, rings, material, cap_start=False, cap_end=False):
        indices = []
        for ring in rings:
            indices.append([self.vert(p) for p in ring])
        sides = len(indices[0])
        for i in range(len(indices) - 1):
            a, b = indices[i], indices[i + 1]
            for j in range(sides):
                k = (j + 1) % sides
                add_quad(self.faces, a[j], a[k], b[k], b[j])
                self.materials.append(material)
        if cap_start:
            self.cap(indices[0], material, reverse=True)
        if cap_end:
            self.cap(indices[-1], material, reverse=False)
        return indices

    def cap(self, ring, material, reverse=False):
        centre = Vector((0.0, 0.0, 0.0))
        for index in ring:
            centre += Vector(self.verts[index])
        centre /= len(ring)
        c = self.vert(centre)
        for i in range(len(ring)):
            a, b = ring[i], ring[(i + 1) % len(ring)]
            if reverse:
                a, b = b, a
            self.faces.append((c, a, b))
            self.materials.append(material)

    def cone(self, y0, y1, r0, r1, material):
        rings = [ring_xy(y0, r0), ring_xy(y1, r1)]
        self.loft(rings, material, cap_start=True, cap_end=(r1 > 1e-5))


def material(name, colour, metallic, roughness):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = colour + (1.0,)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    return mat


def build_lance():
    wood = material("M_Lance_Wood", (0.255, 0.145, 0.070), 0.0, 0.78)
    steel = material("M_Lance_Steel", (0.55, 0.57, 0.60), 0.9, 0.30)
    leather = material("M_Lance_Grip", (0.18, 0.085, 0.045), 0.0, 0.88)

    b = Builder()
    # Wooden shaft, full 3.05 m between the butt and the tip socket.
    shaft_rings = [
        ring_xy(BUTT_Y, 0.027),
        ring_xy(-0.35, 0.027),
        ring_xy(0.55, 0.026),
        ring_xy(1.45, 0.024),
        ring_xy(SHAFT_END_Y, 0.022),
    ]
    b.loft(shaft_rings, 0, cap_start=True, cap_end=False)

    # Steel tip: a socket then a long cone to the point.
    b.cone(SHAFT_END_Y, SHAFT_END_Y + 0.06, 0.030, 0.027, 1)
    b.cone(SHAFT_END_Y + 0.06, TIP_Y, 0.027, 0.0, 1)

    # Hand guard at the grip: two shallow cone rings around the shaft.
    b.cone(-0.02, 0.02, 0.095, 0.080, 1)
    b.cone(0.02, 0.06, 0.080, 0.095, 1)

    # Leather grip wrap just behind the guard.
    b.loft([ring_xy(-0.16, 0.031), ring_xy(0.24, 0.030)], 2,
           cap_start=True, cap_end=True)

    # Steel butt cap so the rear end reads as a finished weapon.
    b.cone(BUTT_Y, BUTT_Y + 0.035, 0.033, 0.033, 1)

    me = bpy.data.meshes.new("Lance")
    me.from_pydata(b.verts, [], b.faces)
    me.validate(verbose=False)
    me.update()

    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(me)
    bm.free()
    me.update()

    for mat in (wood, steel, leather):
        me.materials.append(mat)
    for poly, material_index in zip(me.polygons, b.materials):
        poly.material_index = material_index
        poly.use_smooth = False

    obj = bpy.data.objects.new("Lance", me)
    bpy.context.collection.objects.link(obj)
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    return obj


def export_fbx(path, obj):
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        object_types={"MESH"},
        apply_unit_scale=True,
        global_scale=1.0,
        apply_scale_options="FBX_SCALE_ALL",
        bake_space_transform=False,
        axis_forward="-Z",
        axis_up="Y",
        mesh_smooth_type="FACE",
        use_mesh_modifiers=True,
    )


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    default_out = r"A:\Zombera\artifacts\riding-horses\blender"
    out_dir = os.path.abspath(argv[argv.index("--out") + 1]) if "--out" in argv else default_out
    os.makedirs(out_dir, exist_ok=True)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    obj = build_lance()
    path = os.path.join(out_dir, "Lance.fbx")
    export_fbx(path, obj)

    triangles = sum(len(poly.vertices) - 2 for poly in obj.data.polygons)
    dimensions = obj.dimensions
    print("LANCE_TRIS=%d" % triangles)
    print("LANCE_LENGTH_Y=%.4f" % dimensions.y)
    print("LANCE_ORIGIN=%.4f,%.4f,%.4f" % tuple(obj.location))
    print("LANCE_SCALE=%.4f,%.4f,%.4f" % tuple(obj.scale))
    print("LANCE_FBX=" + path)
    print("LANCE_OUT=" + out_dir)
    print("LANCE_DONE")


main()
