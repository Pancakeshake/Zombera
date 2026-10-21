"""Are the stacked UV faces MIRROR PAIRS of each other, or unrelated parts of the body?

The layering map showed big abstract islands with texels covered up to five faces deep. Two readings:

  * MIRROR PAIRS - a face and its left/right counterpart share texels. Intentional for a symmetric
    body; costs asymmetry (no one-sided scars or tattoos) but textures correctly.
  * UNRELATED PARTS - the chest and the thigh land on the same texels. Then every texture bleeds
    between body parts, and Meshy's own docs name overlapping UVs as a cause of seams and distortion.

They are told apart by putting each triangle's UV centroid and its 3D centroid side by side: a mirror
pair differs ONLY in X (x1 ~ -x2, same y, same z), while unrelated parts sit far apart in 3D.

Run:
  blender --background --factory-startup --python AgentScripts/probe_uv_stack_pairs.py -- --file <fbx> --out <json>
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
    parser.add_argument("--file", required=True)
    parser.add_argument("--out", required=True)
    parser.add_argument("--bucket", type=int, default=256, help="UV grid used to group triangles")
    parser.add_argument("--mirror-tol", type=float, default=0.01, help="metres, for x1 ~ -x2 and y/z match")
    return parser.parse_args(args)


def gather(mesh, layer, bucket):
    """Per triangle: UV centroid cell, 3D centroid, and its UV bounding box."""
    entries = []
    for poly in mesh.polygons:
        loops = list(poly.loop_indices)
        uvs = [tuple(layer.data[i].uv) for i in loops]
        u = sum(p[0] for p in uvs) / len(uvs)
        v = sum(p[1] for p in uvs) / len(uvs)
        co = [mesh.vertices[mesh.loops[i].vertex_index].co for i in loops]
        cx = sum(c[0] for c in co) / len(co)
        cy = sum(c[1] for c in co) / len(co)
        cz = sum(c[2] for c in co) / len(co)
        entries.append({
            "cell": (min(int(u * bucket), bucket - 1), min(int(v * bucket), bucket - 1)),
            "uv": (u, v),
            "xyz": (cx, cy, cz),
            "normal_z": poly.normal.z,
        })
    return entries


def main():
    opts = parse_opts()
    bpy.ops.wm.read_homefile(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=opts.file)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    body = max(meshes, key=lambda o: len(o.data.vertices))
    entries = gather(body.data, body.data.uv_layers.active, opts.bucket)
    print("[stack] %d triangles bucketed into a %d^2 UV grid" % (len(entries), opts.bucket))

    buckets = {}
    for index, entry in enumerate(entries):
        buckets.setdefault(entry["cell"], []).append(index)

    shared = {cell: idx for cell, idx in buckets.items() if len(idx) > 1}
    total_shared = sum(len(idx) for idx in shared.values())
    print("[stack] %d UV cells hold more than one triangle, covering %d of %d triangles (%.1f%%)"
          % (len(shared), total_shared, len(entries), 100.0 * total_shared / len(entries)))

    tol = opts.mirror_tol
    mirror_pairs = 0
    unrelated_pairs = 0
    same_side_pairs = 0
    worst = []

    for cell, idx in shared.items():
        for i in range(len(idx)):
            for j in range(i + 1, len(idx)):
                a = entries[idx[i]]["xyz"]
                b = entries[idx[j]]["xyz"]
                dx, dy, dz = a[0] - b[0], a[1] - b[1], a[2] - b[2]
                dist = (dx * dx + dy * dy + dz * dz) ** 0.5
                mirrored = abs(a[0] + b[0]) < tol and abs(dy) < tol and abs(dz) < tol
                if mirrored:
                    mirror_pairs += 1
                elif dist < 0.05:
                    same_side_pairs += 1        # coincident/duplicated geometry, same side
                else:
                    unrelated_pairs += 1
                    if len(worst) < 12:
                        worst.append({"uv": [round(entries[idx[i]]["uv"][0], 3),
                                             round(entries[idx[i]]["uv"][1], 3)],
                                      "a": [round(c, 3) for c in a],
                                      "b": [round(c, 3) for c in b],
                                      "distance_m": round(dist, 3)})

    pairs = mirror_pairs + unrelated_pairs + same_side_pairs
    report = {
        "file": opts.file,
        "triangles": len(entries),
        "shared_uv_cells": len(shared),
        "triangles_in_shared_cells": total_shared,
        "triangle_pairs_compared": pairs,
        "mirror_pairs": mirror_pairs,
        "coincident_same_side_pairs": same_side_pairs,
        "unrelated_pairs": unrelated_pairs,
        "mirror_fraction": round(mirror_pairs / pairs, 4) if pairs else None,
        "unrelated_fraction": round(unrelated_pairs / pairs, 4) if pairs else None,
        "examples_of_unrelated_overlap": worst,
    }

    os.makedirs(os.path.dirname(opts.out), exist_ok=True)
    with open(opts.out, "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2)

    print("[stack] pairs compared            %d" % pairs)
    print("[stack] mirror pairs (x1~-x2)     %d  (%.1f%% of pairs)"
          % (mirror_pairs, 100.0 * report["mirror_fraction"] if pairs else 0.0))
    print("[stack] coincident, same side     %d  (%.1f%%)"
          % (same_side_pairs, 100.0 * same_side_pairs / pairs if pairs else 0.0))
    print("[stack] UNRELATED parts           %d  (%.1f%%)"
          % (unrelated_pairs, 100.0 * report["unrelated_fraction"] if pairs else 0.0))
    for example in worst[:5]:
        print("[stack]   uv=%s  %s vs %s  -> %.3f m apart"
              % (example["uv"], example["a"], example["b"], example["distance_m"]))
    print("[stack] wrote %s" % opts.out)


main()
