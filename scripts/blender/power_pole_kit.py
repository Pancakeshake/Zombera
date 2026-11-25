"""Procedural power poles for the street-furniture kit (imported by street_furniture_kit.py; no main).

Blender frame: pole axis +Z from the ground pivot, crossarm along X, wire line along Y.
Each builder returns (mesh object, attach points [(id, (x, y, z))], extras dict) in Blender coordinates;
the kit converts them to glTF (x, z, -y) for the manifest.
"""

import bmesh
import bpy
from mathutils import Matrix, Vector

MATS = {"timber": (0.36, 0.28, 0.20), "concrete": (0.62, 0.61, 0.58), "steel": (0.35, 0.36, 0.38),
        "insulator": (0.55, 0.60, 0.62), "tank": (0.55, 0.58, 0.56)}
ORDER = list(MATS)
SEGS = 10
PIN_X = (-1.1, -0.4, 0.4, 1.1)  # 4-wire crossarm, AU distribution style


def _tag(bm, verts, mat):
    for f in {f for v in verts for f in v.link_faces}:
        f.material_index = ORDER.index(mat)


def rod(bm, a, b, r1, mat, r2=None, segs=SEGS):
    a, b = Vector(a), Vector(b)
    d = b - a
    m = Matrix.Translation((a + b) / 2) @ d.to_track_quat("Z", "Y").to_matrix().to_4x4()
    res = bmesh.ops.create_cone(bm, cap_ends=True, segments=segs, radius1=r1,
                                radius2=r1 if r2 is None else r2, depth=d.length, matrix=m)
    _tag(bm, res["verts"], mat)


def box(bm, centre, size, mat):
    m = Matrix.Translation(centre) @ Matrix.Diagonal((*size, 1.0))
    _tag(bm, bmesh.ops.create_cube(bm, size=1.0, matrix=m)["verts"], mat)


def crossarm(bm, z, y, length, mat="timber", pins=PIN_X, pin_h=0.15):
    """Arm along X on the pole face at y, braces to the pole, pin insulators; returns pin tops."""
    box(bm, (0, y, z), (length, 0.10, 0.10), mat)
    for sx in (-1, 1):
        rod(bm, (sx * 0.6, y, z - 0.05), (0, y, z - 0.6), 0.02, "steel", segs=6)
    tops = []
    for x in pins:
        rod(bm, (x, y, z + 0.05), (x, y, z + 0.05 + pin_h), 0.05, "insulator", r2=0.035, segs=8)
        tops.append((x, y, z + 0.06 + pin_h))
    return tops


def _finish(name, bm, coll, mats):
    mesh = bpy.data.meshes.new(name)
    bm.normal_update()
    bm.to_mesh(mesh)
    bm.free()
    for key in ORDER:
        mesh.materials.append(mats[key])
    obj = bpy.data.objects.new(name, mesh)
    coll.objects.link(obj)
    return obj


def timber(name, coll, mats, transformer=False):
    bm = bmesh.new()
    rod(bm, (0, 0, 0), (0, 0, 11.0), 0.15, "timber", r2=0.11)
    tops = crossarm(bm, 10.5, 0.16, 2.4)
    extras = {}
    if transformer:  # tank hangs on the pole face along +Y, fed by droppers from the outer pins
        rod(bm, (0, 0.5, 7.0), (0, 0.5, 8.1), 0.36, "tank", segs=12)
        box(bm, (0, 0.2, 7.9), (0.3, 0.3, 0.12), "steel")
        for x in (-0.15, 0.0, 0.15):
            rod(bm, (x, 0.5, 8.1), (x, 0.5, 8.35), 0.03, "insulator", segs=6)
        for x, top in ((-0.15, tops[0]), (0.15, tops[3])):
            rod(bm, (x, 0.5, 8.35), top, 0.008, "steel", segs=4)
        extras["transformer_centre"] = (0.0, 0.5, 7.55)
    attach = [("pin%d" % i, p) for i, p in enumerate(tops)]
    return _finish(name, bm, coll, mats), attach, extras


def strain(name, coll, mats):
    """Termination / corner pole: double crossarm, horizontal strain insulators both ways, stay wire to -Y."""
    bm = bmesh.new()
    rod(bm, (0, 0, 0), (0, 0, 11.0), 0.17, "timber", r2=0.12)
    attach = []
    for side, y in (("out", 0.16), ("in", -0.16)):
        crossarm(bm, 10.5, y, 2.4, pins=())
        sy = 1 if y > 0 else -1
        for i, x in enumerate(PIN_X):
            rod(bm, (x, y + sy * 0.05, 10.5), (x, y + sy * 0.5, 10.5), 0.045, "insulator", segs=8)
            attach.append(("%s%d" % (side, i), (x, y + sy * 0.55, 10.5)))
    for x in PIN_X:  # jumpers over the arms
        rod(bm, (x, 0.66, 10.5), (x, 0.0, 10.8), 0.008, "steel", segs=4)
        rod(bm, (x, 0.0, 10.8), (x, -0.66, 10.5), 0.008, "steel", segs=4)
    anchor = (0.0, -6.0, 0.0)
    rod(bm, (0, -0.15, 9.9), anchor, 0.012, "steel", segs=4)
    rod(bm, (0, -1.4, 7.9), (0, -1.75, 7.35), 0.04, "insulator", segs=6)  # stay insulator on the wire
    box(bm, (anchor[0], anchor[1], 0.05), (0.3, 0.3, 0.1), "concrete")
    return _finish(name, bm, coll, mats), attach, {"stay_anchor": anchor}


def concrete(name, coll, mats):
    bm = bmesh.new()
    rod(bm, (0, 0, 0), (0, 0, 10.0), 0.16, "concrete", r2=0.10, segs=8)
    tops = crossarm(bm, 9.6, 0.13, 2.0, mat="steel", pins=(-0.8, -0.3, 0.3, 0.8), pin_h=0.10)
    return _finish(name, bm, coll, mats), [("pin%d" % i, p) for i, p in enumerate(tops)], {}


POLES = (("SM_PowerPole_Timber_11", lambda n, c, m: timber(n, c, m)),
         ("SM_PowerPole_Strain_11", strain),
         ("SM_PowerPole_Transformer_11", lambda n, c, m: timber(n, c, m, transformer=True)),
         ("SM_PowerPole_Concrete_10", concrete))
