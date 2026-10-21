"""Report per-vertex skin-weight sums for garment meshes in a master .blend.

WHY WEIGHT SUMS AND NOT WEIGHT COUNTS. Every check this project had until now asked whether a vertex is
weighted AT ALL (`weighted_verts == vertex_count`) and how many influences it carries. Both can pass while
the mesh renders as torn shards, because a skinned vertex is placed by the BLEND of its bones:
`sum(weight_i * boneMatrix_i)`. If the weights sum to 0.2 the vertex is pulled 80% of the way toward the
bone origin - and UMA's `Global`/`Root` wrapper bones sit at the ARMATURE ORIGIN, which for a UMA avatar is
the FEET at y=0. That is exactly what a torn garment looks like: coherent triangles dragged toward the
ankles.

PASS CONDITION: sum in [0.99, 1.01] for every vertex. Blender normalises on export ONLY if the exporter
asks for it, and `bpy.ops.export_scene.fbx` has no such flag for armature skinning - it writes the groups
as authored, so a garment whose weights were painted or transferred badly ships as authored.

Read-only. The .blend is opened and never written.

USAGE
  blender --background --factory-startup --python scripts/blender/ProbeGarmentWeights.py -- \
      <blend> <out.txt> <object> [<object> ...]
"""

import json
import os
import sys

import bpy


def log(message):
    print("[weights] %s" % message, flush=True)


def weight_sums(mesh_obj):
    sums = []
    zero_group = 0
    deform_groups = {group.index for group in mesh_obj.vertex_groups}

    for vertex in mesh_obj.data.vertices:
        total = 0.0
        influences = 0
        for element in vertex.groups:
            if element.group not in deform_groups:
                continue
            if element.weight <= 0.0:
                continue
            total += element.weight
            influences += 1
        if influences == 0:
            zero_group += 1
        sums.append(total)

    return sums, zero_group


def summarise(sums):
    if not sums:
        return None
    ordered = sorted(sums)
    at = lambda p: round(ordered[max(0, min(len(ordered) - 1, int(len(ordered) * p)))], 4)
    under = sum(1 for value in ordered if value < 0.99)
    over = sum(1 for value in ordered if value > 1.01)
    return {
        "samples": len(ordered),
        "min": round(ordered[0], 4),
        "p05": at(0.05),
        "median": at(0.5),
        "p95": at(0.95),
        "max": round(ordered[-1], 4),
        "under_0_99": under,
        "over_1_01": over,
        "fraction_off": round((under + over) / len(ordered), 4),
    }


def normalise(mesh_obj):
    """Scale each vertex's weights to sum 1.0, writing back through the vertex groups.

    The same operation Blender's own `vertex_group_normalize_all` performs, done explicitly so the result
    can be reported rather than trusted.
    """
    groups = {group.index: group for group in mesh_obj.vertex_groups}
    changed = 0

    for vertex in mesh_obj.data.vertices:
        total = sum(element.weight for element in vertex.groups if element.weight > 0.0)
        if total <= 1e-9:
            continue
        if abs(total - 1.0) <= 1e-4:
            continue

        # READ EVERY WEIGHT BEFORE WRITING ANY. `vertex_group.add` re-sorts the vertex's group list, so
        # scaling in the same pass as reading makes each subsequent weight apply to a moved target.
        pending = [(element.group, element.weight / total) for element in vertex.groups
                   if element.weight > 0.0]

        for group_index, weight in pending:
            groups[group_index].add([vertex.index], weight, "REPLACE")
        changed += 1

    mesh_obj.data.update()
    return changed


def main():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    if len(args) < 2:
        raise SystemExit("usage: -- <blend> <out.txt> [<object> ...]")

    blend, out_path = args[0], args[1]
    names = args[2:]

    bpy.ops.wm.open_mainfile(filepath=blend)
    log("opened %s" % blend)

    if not names:
        names = sorted(obj.name for obj in bpy.data.objects if obj.type == "MESH")

    payload = {}
    for name in names:
        obj = bpy.data.objects.get(name)
        if obj is None or obj.type != "MESH":
            payload[name] = {"error": "not found"}
            log("%-22s NOT FOUND" % name)
            continue

        sums, zero_group = weight_sums(obj)
        summary = summarise(sums)
        summary["zero_group_verts"] = zero_group
        summary["gradient_groups"] = len(obj.vertex_groups)
        payload[name] = summary
        log("%-22s verts=%-5d groups=%-4d sum min=%.3f median=%.3f max=%.3f  off-target=%d (%.1f%%)  unweighted=%d"
            % (name, summary["samples"], summary["gradient_groups"], summary["min"], summary["median"],
               summary["max"], summary["under_0_99"] + summary["over_1_01"],
               100.0 * summary["fraction_off"], zero_group))

    with open(out_path, "w", encoding="utf-8") as handle:
        json.dump(payload, handle, indent=2)
    log("wrote %s" % os.path.abspath(out_path))


main()
