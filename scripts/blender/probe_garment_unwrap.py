"""Measure how many UV corners `smart_project` produces at different angle limits, for one garment FBX.

The number that matters is the ratio of distinct (position, UV) corners to distinct positions: 1.0 means every vertex
can be SHARED (the mesh is a surface), while 1.4 means Unity will split it back into a soup no matter what Blender
exports. A fresh unwrap at the default 66 degrees measured 22,302 corners for 15,717 positions - i.e. WORSE than the
original 22,296 - so the limit is the lever, not the unwrap itself.

Usage:
    blender -b --factory-startup --python scripts/blender/probe_garment_unwrap.py -- ^
        --fbx "<path>" [--angles 66,75,82,88,89]
"""

import argparse
import math
import sys

import bpy


def say(message):
    print(message, flush=True)


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="probe_garment_unwrap")
    p.add_argument("--fbx", required=True)
    p.add_argument("--angles", default="66,75,82,88,89")
    p.add_argument("--margin", type=float, default=0.002)
    p.add_argument("--weld", type=float, default=0.0002)
    return p.parse_args(argv)


def largest_mesh():
    best, best_tris = None, -1
    for obj in bpy.data.objects:
        if obj.type != "MESH":
            continue
        if len(obj.data.polygons) > best_tris:
            best, best_tris = obj, len(obj.data.polygons)
    return best


def stats(mesh):
    positions = set()
    corners = set()
    uv_layer = mesh.uv_layers.active
    for poly in mesh.polygons:
        for loop_index in poly.loop_indices:
            co = mesh.vertices[mesh.loops[loop_index].vertex_index].co
            key = (round(co.x, 4), round(co.y, 4), round(co.z, 4))
            positions.add(key)
            if uv_layer is not None:
                uv = uv_layer.data[loop_index].uv
                corners.add((key, round(uv.x, 5), round(uv.y, 5)))
    return len(positions), len(corners)


def main():
    opts = parse_args()
    angles = [float(a) for a in opts.angles.split(",") if a.strip()]

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=opts.fbx)
    source = largest_mesh()
    if source is None:
        raise SystemExit("PROBE_FAILED: no mesh in the fbx")

    p0, c0 = stats(source.data)
    say("SOURCE %r: %d vert(s), %d tri(s), %d position(s), %d (pos,uv) corner(s) -> ratio %.3f"
        % (source.name, len(source.data.vertices), len(source.data.polygons), p0, c0, c0 / max(1, p0)))

    for obj in bpy.data.objects:
        obj.select_set(obj is source)
    bpy.context.view_layer.objects.active = source

    for angle in angles:
        # In background mode `duplicate()` does NOT reliably leave the copy as the active object (measured: it returned
        # None and the probe died with AttributeError), so the copy is identified by set difference instead.
        before = set(bpy.data.objects)
        bpy.ops.object.duplicate()
        created = [o for o in bpy.data.objects if o not in before]
        if not created:
            raise SystemExit("PROBE_FAILED: duplicate() created no object at angle %.1f" % angle)

        target = created[0]
        bpy.context.view_layer.objects.active = target
        for obj in bpy.data.objects:
            obj.select_set(obj is target)

        for layer in list(target.data.uv_layers):
            target.data.uv_layers.remove(layer)

        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.uv.smart_project(angle_limit=math.radians(angle),
                                 island_margin=opts.margin,
                                 correct_aspect=True,
                                 scale_to_bounds=False)
        bpy.ops.object.mode_set(mode="OBJECT")

        p1, c1 = stats(target.data)
        say("angle %5.1f deg -> %d position(s), %d corner(s), ratio %.3f %s"
            % (angle, p1, c1, c1 / max(1, p1), "SHAREABLE" if c1 <= p1 * 1.02 else ""))

        bpy.data.objects.remove(target, do_unlink=True)

    say("PROBE_DONE")


main()
