"""Is the master's glove the SAME local mesh as the one the pipeline now produces, and if so what
transform separates their placements?

If the local vertex data matches, the placement difference is purely the object matrix, and the
transform that maps one onto the other is exactly the placement the master used. That is the "exact
same logic" question - it can be measured instead of guessed.

    blender --background --python AgentScripts/compare_glove_placement.py -- \
        <a.blend> <b.blend> [object]
"""
import sys

import bpy


def argv():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    if len(args) < 2:
        raise SystemExit("pass two blends after --")
    return args[0], args[1], (args[2] if len(args) > 2 else "Swat_Gloves_M")


def measure(path, name):
    bpy.ops.wm.open_mainfile(filepath=path)
    obj = bpy.data.objects.get(name)
    if obj is None:
        raise SystemExit("%s has no %r" % (path, name))
    local = [tuple(round(c, 5) for c in v.co) for v in obj.data.vertices]
    zs = [v.co.z for v in obj.data.vertices]
    xs = [v.co.x for v in obj.data.vertices]
    matrix = obj.matrix_world
    print("SIDE %s" % path)
    print("SIDE   verts=%d polys=%d local_x %.4f..%.4f local_z %.4f..%.4f"
          % (len(obj.data.vertices), len(obj.data.polygons), min(xs), max(xs), min(zs), max(zs)))
    print("SIDE   matrix=%s" % [round(c, 5) for row in matrix for c in row])
    print("SIDE   first=%s" % (local[:3],))
    return {"path": path, "local": local, "matrix": matrix.copy()}


def main():
    a_path, b_path, name = argv()
    a = measure(a_path, name)
    b = measure(b_path, name)

    same_count = len(a["local"]) == len(b["local"])
    identical = same_count and a["local"] == b["local"]
    print("COMPARE verts %d vs %d  same_count=%s  identical_local_mesh=%s"
          % (len(a["local"]), len(b["local"]), same_count, identical))

    if identical:
        # world_a = M_a * local, world_b = M_b * local  =>  world_a = M_a * M_b^-1 * world_b
        delta = a["matrix"] @ b["matrix"].inverted()
        loc, rot, scale = delta.decompose()
        print("DELTA translation=(%.4f, %.4f, %.4f) m  scale=%.5f  rotation_euler_deg=(%.2f, %.2f, %.2f)"
              % (loc.x, loc.y, loc.z, scale.x,
                 *[v * 57.2957795 for v in rot.to_euler()]))


main()
