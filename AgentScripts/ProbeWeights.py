"""Check a garment's skinning: weight sums, group coverage, and that the modifier/parent are intact.

`weighted_verts == vertex_count` cannot see a vertex whose weights do not sum to 1, and for a garment on
a UMA rig that is the failure that collapses geometry toward the armature origin. This prints the sum
distribution per vertex and the groups actually used. Read-only.

  blender --background <file.blend> --python AgentScripts/ProbeWeights.py -- --object Backpack_M
"""

import argparse
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--object", default="Backpack_M")
p.add_argument("--rig", default="")
opts = p.parse_args(args)

obj = bpy.data.objects[opts.object]
rig = obj.parent
mods = [(m.type, getattr(m, "object", None).name if getattr(m, "object", None) else None)
        for m in obj.modifiers]
print("WEIGHTS %s: %d verts, parent=%s, modifiers=%s"
      % (obj.name, len(obj.data.vertices), rig.name if rig else None, mods))

names = {g.index: g.name for g in obj.vertex_groups}
sums = []
per_group = {}
unweighted = 0
for v in obj.data.vertices:
    total = 0.0
    for g in v.groups:
        total += g.weight
        per_group[names.get(g.group, "?")] = per_group.get(names.get(g.group, "?"), 0) + 1
    if not v.groups:
        unweighted += 1
    sums.append(total)
sums.sort()
bad = sum(1 for s in sums if abs(s - 1.0) > 0.01)
print("WEIGHTS sums: min %.4f  p05 %.4f  median %.4f  max %.4f; %d of %d off 1.0 by more than 0.01"
      % (sums[0] if sums else 0, sums[int(len(sums) * 0.05)] if sums else 0,
         sums[len(sums) // 2] if sums else 0, sums[-1] if sums else 0, bad, len(sums)))
print("WEIGHTS unweighted: %d" % unweighted)
if rig is not None and rig.type == "ARMATURE":
    bones = {b.name for b in rig.data.bones}
    unresolved = sorted(n for n in per_group if n not in bones)
    print("WEIGHTS groups on the rig: %d of %d resolved%s"
          % (len(per_group) - len(unresolved), len(per_group),
             ("; MISSING " + ", ".join(unresolved[:6])) if unresolved else ""))
for name in sorted(per_group, key=lambda n: -per_group[n])[:10]:
    print("WEIGHTS   %-22s %d verts" % (name, per_group[name]))
