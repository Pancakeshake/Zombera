"""Census of a skinned mesh's vertex weights.

Reports how many vertices carry any weight at all and how the weight mass is
distributed across groups, so "the rig is bound correctly" can be checked
against a number instead of an assumption.

Usage:
  blender --background <file.blend> --python AgentScripts\weight_census.py \
      -- --mesh UMA_Human_Male [--json out.json] [--top 40]
"""

import json
import os
import sys

import bpy

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []


def arg(name, default=None):
    if name in argv:
        i = argv.index(name)
        if i + 1 < len(argv):
            return argv[i + 1]
    return default


MESH_NAME = arg("--mesh", "UMA_Human_Male")
JSON_OUT = arg("--json")
TOP = int(arg("--top", "40"))

obj = bpy.data.objects[MESH_NAME]
mesh = obj.data
names = [g.name for g in obj.vertex_groups]
by_index = {g.index: g.name for g in obj.vertex_groups}

count = {n: 0 for n in names}
mass = {n: 0.0 for n in names}
unweighted = 0
weighted = 0
max_influences = 0
influence_hist = {}

for v in mesh.vertices:
    live = [g for g in v.groups if g.weight > 0.0]
    if not live:
        unweighted += 1
        continue
    weighted += 1
    max_influences = max(max_influences, len(live))
    influence_hist[len(live)] = influence_hist.get(len(live), 0) + 1
    for g in live:
        n = by_index.get(g.group)
        if n is None:
            continue
        count[n] += 1
        mass[n] += g.weight

total_mass = sum(mass.values())
ranked = sorted(mass.items(), key=lambda kv: -kv[1])

report = {
    "mesh": MESH_NAME,
    "vertices": len(mesh.vertices),
    "vertex_groups": len(names),
    "unweighted_vertices": unweighted,
    "weighted_vertices": weighted,
    "weighted_fraction": round(weighted / max(1, len(mesh.vertices)), 4),
    "total_weight_mass": round(total_mass, 4),
    "max_influences_per_vertex": max_influences,
    "influence_histogram": dict(sorted(influence_hist.items())),
    "groups_with_any_weight": sum(1 for _, m in ranked if m > 0.0),
    "all_groups_ranked": [
        {"group": n, "verts": count[n], "mass": round(m, 4),
         "share": round(m / total_mass, 5) if total_mass else 0.0}
        for n, m in ranked
    ],
    "top_groups": [
        {"group": n, "verts": count[n], "mass": round(m, 4),
         "share": round(m / total_mass, 5) if total_mass else 0.0}
        for n, m in ranked[:TOP]
    ],
}

text = json.dumps(report, indent=2)
print("WEIGHT_CENSUS_BEGIN")
print(json.dumps(report["top_groups"], indent=1))
print(json.dumps({k: v for k, v in report.items() if k != "top_groups"
                  and k != "all_groups_ranked"}, indent=1))
print("WEIGHT_CENSUS_END")

if JSON_OUT:
    os.makedirs(os.path.dirname(os.path.abspath(JSON_OUT)), exist_ok=True)
    with open(JSON_OUT, "w", encoding="utf-8") as fh:
        fh.write(text)
