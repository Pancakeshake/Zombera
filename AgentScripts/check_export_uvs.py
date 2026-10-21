"""Check that each exported body file actually carries UVs, and measure the layout.

"It has a UV layer" and "the UVs are usable" are different claims. A mesh can carry a UV layer that is
all zeros, or one whose islands use 8% of the 0-1 square - both would texture badly while passing a
presence check. So this reports, per file: layer name, how many loops carry a UV, the UV bounding box,
the UV area actually used, and whether any UVs fall outside 0-1.

Run:
  blender --background --factory-startup --python AgentScripts/check_export_uvs.py -- --dir <folder>
"""

import argparse
import json
import os
import sys

import bpy


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser()
    parser.add_argument("--dir", required=True)
    parser.add_argument("--out", required=True)
    return parser.parse_args(args)


def uv_area(mesh, layer):
    """Sum of triangle areas in UV space - how much of the 0-1 square the layout actually uses."""
    total = 0.0
    for poly in mesh.polygons:
        uvs = [layer.data[i].uv for i in poly.loop_indices]
        for i in range(1, len(uvs) - 1):
            a, b, c = uvs[0], uvs[i], uvs[i + 1]
            total += abs((b[0] - a[0]) * (c[1] - a[1]) - (c[0] - a[0]) * (b[1] - a[1])) * 0.5
    return total


def inspect_current_scene(label):
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if not meshes:
        return {"file": label, "error": "no mesh in file"}
    # The file under test should hold exactly one mesh; report on the largest if not.
    body = max(meshes, key=lambda o: len(o.data.vertices))
    mesh = body.data
    result = {
        "file": label,
        "mesh_objects": len(meshes),
        "vertices": len(mesh.vertices),
        "polygons": len(mesh.polygons),
        "uv_layers": [layer.name for layer in mesh.uv_layers],
        "has_uvs": len(mesh.uv_layers) > 0,
    }
    if not mesh.uv_layers:
        return result

    layer = mesh.uv_layers.active
    us = [d.uv[0] for d in layer.data]
    vs = [d.uv[1] for d in layer.data]
    result["loops_with_uv"] = len(layer.data)
    result["uv_min"] = [round(min(us), 4), round(min(vs), 4)]
    result["uv_max"] = [round(max(us), 4), round(max(vs), 4)]
    result["uv_span"] = [round(max(us) - min(us), 4), round(max(vs) - min(vs), 4)]
    result["uv_is_all_zero"] = (max(us) - min(us)) < 1e-6 and (max(vs) - min(vs)) < 1e-6
    result["uv_outside_0_1"] = any(u < -1e-4 or u > 1 + 1e-4 or v < -1e-4 or v > 1 + 1e-4
                                   for u, v in zip(us, vs))
    area = uv_area(mesh, layer)
    result["uv_area_used"] = round(area, 4)
    result["uv_area_percent"] = round(area * 100.0, 2)
    result["uvs_per_vertex_avg"] = round(len(layer.data) / max(1, len(mesh.vertices)), 2)
    return result


def report(label):
    data = inspect_current_scene(label)
    print("[uvcheck] %s" % json.dumps(data))
    return data


def main():
    opts = parse_opts()
    results = []

    # FBX
    path = os.path.join(opts.dir, "UMA_Human_Male_Body.fbx")
    if os.path.exists(path):
        bpy.ops.wm.read_homefile(use_empty=True)
        bpy.ops.import_scene.fbx(filepath=path)
        results.append(report("UMA_Human_Male_Body.fbx"))

    # GLB
    path = os.path.join(opts.dir, "UMA_Human_Male_Body.glb")
    if os.path.exists(path):
        bpy.ops.wm.read_homefile(use_empty=True)
        bpy.ops.import_scene.gltf(filepath=path)
        results.append(report("UMA_Human_Male_Body.glb"))

    # OBJ
    path = os.path.join(opts.dir, "UMA_Human_Male_Body.obj")
    if os.path.exists(path):
        bpy.ops.wm.read_homefile(use_empty=True)
        bpy.ops.wm.obj_import(filepath=path)
        results.append(report("UMA_Human_Male_Body.obj"))

    # Ground truth: the source mesh in the Master file, so "same layout" can be asserted not assumed.
    with open(opts.out, "w", encoding="utf-8") as handle:
        json.dump(results, handle, indent=2)
    print("[uvcheck] wrote %s" % opts.out)
    for entry in results:
        if entry.get("has_uvs"):
            print("[uvcheck] %-30s UVs=%s  span=%s  area=%.2f%%  zero=%s  outside=%s"
                  % (entry["file"], entry["uv_layers"], entry.get("uv_span"),
                     entry.get("uv_area_percent", 0.0), entry.get("uv_is_all_zero"),
                     entry.get("uv_outside_0_1")))
        else:
            print("[uvcheck] %-30s NO UVs  (%s)" % (entry["file"], entry.get("error", "")))


main()
