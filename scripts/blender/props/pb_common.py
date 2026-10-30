"""Small shared helpers for the prop bake tool."""
import json
import math
import os
import sys


def log(msg):
    print(str(msg), flush=True)


def tri_count(ob):
    return sum(len(p.vertices) - 2 for p in ob.data.polygons)


def mesh_objects():
    return [ob for ob in bpy.data.objects if ob.type == 'MESH']


def principled(mat):
    if mat is None or not mat.use_nodes or mat.node_tree is None:
        return None
    return next((n for n in mat.node_tree.nodes if n.type == 'BSDF_PRINCIPLED'), None)


def base_color(mat):
    p = principled(mat)
    if p is None:
        return (1.0, 1.0, 1.0, 1.0)
    c = p.inputs["Base Color"].default_value
    return (float(c[0]), float(c[1]), float(c[2]), float(c[3]))


def rounded(values, nd=6):
    return [round(float(v), nd) for v in values]


def _json_default(value):
    if hasattr(value, "tolist"):
        return value.tolist()
    if hasattr(value, "item"):
        return value.item()
    raise TypeError("not JSON serializable: %r" % (type(value),))


def write_json(path, data):
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(data, f, indent=2, default=_json_default)
    os.replace(tmp, path)


def read_json(path, default=None):
    try:
        with open(path, "r", encoding="utf-8") as f:
            return json.load(f)
    except (OSError, ValueError):
        return default


def status_of(gates):
    return "PASS" if all(g.get("pass") for g in gates.values()) else "FAIL"


def gate(pass_, **numbers):
    out = {"pass": bool(pass_)}
    out.update(numbers)
    return out


# Imported lazily so this module stays importable outside Blender for tests.
try:
    import bpy  # noqa: F401
except ImportError:
    bpy = None


def ensure_bpy():
    if bpy is None:
        raise RuntimeError("pb_common imported outside Blender without bpy")


def finite_floats(values):
    return all(math.isfinite(float(v)) for v in values)
