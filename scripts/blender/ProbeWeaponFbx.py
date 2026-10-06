"""Measure every weapon FBX in the project, in Blender, with no importer opinion in the way.

Answers the question the Unity-side numbers could not: is the FBX itself authored at 1.91 m, or is
Unity's globalScale=100 making it that size? Reads each model, reports world-space size, which axis is
longest, and where the mesh sits relative to its own origin (the grip question).

Writes JSON to artifacts/uma-export/weapon-probe.json and prints it, so the result survives the fact
that the Blender bridge drops its response on long runs.
"""

import json
import os
import sys

import bpy
from mathutils import Vector

MODELS_ROOT = r"A:\Zombera\Assets\01_Game\05_Combat\Weapons"
REPORT = r"A:\Zombera\artifacts\uma-export\weapon-probe.json"


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    # read_factory_settings resets context; that is fine here because the whole script re-enters
    # object mode deliberately and never relies on a 3D-view override.


def bounds_of_mesh_objects():
    lo = Vector((1e18, 1e18, 1e18))
    hi = Vector((-1e18, -1e18, -1e18))
    verts = 0
    tris = 0
    meshes = 0
    roots = []
    for obj in bpy.context.scene.objects:
        if obj.type != "MESH":
            continue
        meshes += 1
        verts += len(obj.data.vertices)
        obj.data.calc_loop_triangles()
        tris += len(obj.data.loop_triangles)
        for corner in obj.bound_box:
            w = obj.matrix_world @ Vector(corner)
            lo.x = min(lo.x, w.x); lo.y = min(lo.y, w.y); lo.z = min(lo.z, w.z)
            hi.x = max(hi.x, w.x); hi.y = max(hi.y, w.y); hi.z = max(hi.z, w.z)
    for obj in bpy.context.scene.objects:
        if obj.parent is None:
            roots.append(obj.name)
    return lo, hi, verts, tris, meshes, roots


def main():
    results = []
    files = []
    for dirpath, _dirnames, filenames in os.walk(MODELS_ROOT):
        for name in filenames:
            if not name.lower().endswith(".fbx"):
                continue
            files.append(os.path.join(dirpath, name))
    files.sort()

    for path in files:
        rel = os.path.relpath(path, r"A:\Zombera").replace("\\", "/")
        entry = {"file": rel, "name": os.path.splitext(os.path.basename(path))[0]}
        try:
            clear_scene()
            bpy.ops.import_scene.fbx(filepath=path)
            lo, hi, verts, tris, meshes, roots = bounds_of_mesh_objects()
            size = hi - lo
            longest_axis = max(range(3), key=lambda i: size[i])
            entry.update({
                "ok": True,
                "size": [round(size.x, 5), round(size.y, 5), round(size.z, 5)],
                "size_longest": round(max(size), 5),
                "longest_axis": "XYZ"[longest_axis],
                "min": [round(lo.x, 5), round(lo.y, 5), round(lo.z, 5)],
                "max": [round(hi.x, 5), round(hi.y, 5), round(hi.z, 5)],
                "verts": verts,
                "tris": tris,
                "mesh_objects": meshes,
                "roots": roots,
                # where the mesh sits relative to its own origin: a grip-held weapon wants the origin
                # AT the grip, so min along the barrel axis should be ~0.
                "origin_to_min": [round(lo.x, 5), round(lo.y, 5), round(lo.z, 5)],
            })
        except Exception as exc:  # noqa: BLE001 - a report entry, not a crash
            entry.update({"ok": False, "error": "%s: %s" % (type(exc).__name__, exc)})
        results.append(entry)
        print(json.dumps(entry))

    os.makedirs(os.path.dirname(REPORT), exist_ok=True)
    with open(REPORT, "w", encoding="utf-8") as handle:
        json.dump(results, handle, indent=2)

    print("PROBE_DONE files=%d -> %s" % (len(results), REPORT))


main()
