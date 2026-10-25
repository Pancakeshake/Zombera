"""Did the refit REPRODUCE build 95's trousers, or make a different pair?

Compares the fitted trouser object in two blends by nearest-neighbour distance, because the refit adds a
subdivided band for the seat and so the vertex counts legitimately differ (1122 -> 1452). What matters is
that the SURFACE moved by about nothing: if the twenty builds in between changed the placer, the two
meshes separate by centimetres and this reports it.

    blender --background --python AgentScripts/compare_pants.py -- --a <blend> --b <blend>
"""
import sys

import bpy
from mathutils import Vector
from mathutils.kdtree import KDTree


def argv():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out = {"a": "", "b": "", "object": "Swat Pants_M"}
    key = None
    for token in args:
        if token.startswith("--"):
            key = token[2:]
            continue
        if key:
            out[key] = token
        key = None
    return out


def points(path, name):
    bpy.ops.wm.open_mainfile(filepath=path)
    obj = bpy.data.objects.get(name)
    if obj is None:
        raise SystemExit("%s has no %r" % (path, name))
    matrix = obj.matrix_world
    return [matrix @ v.co for v in obj.data.vertices]


def main():
    opt = argv()
    a = points(opt["a"], opt["object"])
    b = points(opt["b"], opt["object"])
    tree = KDTree(len(b))
    for index, point in enumerate(b):
        tree.insert(point, index)
    tree.balance()

    distances = []
    for point in a:
        _co, _index, distance = tree.find(point)
        distances.append(distance)
    distances.sort()

    def at(p):
        return distances[min(len(distances) - 1, int(len(distances) * p))] * 1000.0

    print("A=%s verts=%d" % (opt["a"], len(a)))
    print("B=%s verts=%d" % (opt["b"], len(b)))
    print("nearest-surface distance A->B   median=%.2f mm  p90=%.2f  p99=%.2f  max=%.2f"
          % (at(0.5), at(0.9), at(0.99), at(1.0) * 1.0))
    for band in (2.0, 5.0, 10.0, 25.0):
        count = sum(1 for d in distances if d * 1000.0 > band)
        print("  vertices further than %5.1f mm: %d of %d (%.1f%%)"
              % (band, count, len(distances), 100.0 * count / len(distances)))


main()
