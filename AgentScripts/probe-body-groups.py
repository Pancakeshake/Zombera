"""Which vertex groups the UMA body actually uses, and WHERE each one's vertices sit.

Written because a region picked by guessed bone names matched nothing: UMA puts its dominant weights on
`*Adjust` bones, so a filter for `Head` / `Spine` finds the base bones that carry no weight. This reports
the groups that are actually heavy, each with the world-space box of the vertices that group dominates -
which is what turns a name into a body region.

Usage:
    blender --background --factory-startup --python probe-body-groups.py -- <file.blend> --body NAME [--top 40]
"""
import argparse
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="probe-body-groups")
p.add_argument("file")
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--top", type=int, default=40)
opts = p.parse_args(args)

bpy.ops.wm.open_mainfile(filepath=opts.file)
body = bpy.data.objects.get(opts.body)
if body is None:
    raise SystemExit("no object %r" % opts.body)

MB = body.matrix_world
names = {g.index: g.name for g in body.vertex_groups}
world = [MB @ v.co for v in body.data.vertices]

# Total weight per group, plus the box of the vertices each group DOMINATES (its highest-weight group).
totals = {}
dominated = {}
for i, v in enumerate(body.data.vertices):
    if not v.groups:
        continue
    top = max(v.groups, key=lambda g: g.weight)
    for g in v.groups:
        n = names.get(g.group)
        if n:
            totals[n] = totals.get(n, 0.0) + g.weight
    tn = names.get(top.group)
    if tn:
        dominated.setdefault(tn, []).append(world[i])

print("BODYGROUPS body=%r verts=%d groups=%d" % (body.name, len(body.data.vertices), len(names)))
print("BODYGROUPS groups carrying any weight: %d" % len(totals))
print("BODYGROUPS groups that dominate at least one vertex: %d" % len(dominated))

# The full name list is the thing that makes the region filter writable, so print it.
allnames = sorted(names.values())
print("BODYGROUPS ALL NAMES (%d):" % len(allnames))
for i in range(0, len(allnames), 6):
    print("BODYGROUPS   " + "  ".join("%-26s" % n for n in allnames[i:i + 6]))

ranked = sorted(dominated.items(), key=lambda kv: -len(kv[1]))
print("BODYGROUPS --- groups by DOMINATED vertex count (top %d) ---" % opts.top)
for name, pts in ranked[:opts.top]:
    lo = Vector((min(q.x for q in pts), min(q.y for q in pts), min(q.z for q in pts)))
    hi = Vector((max(q.x for q in pts), max(q.y for q in pts), max(q.z for q in pts)))
    print("BODYGROUPS   %-28s verts=%-5d  x %+.3f..%+.3f  y %+.3f..%+.3f  z %+.3f..%+.3f"
          % (name, len(pts), lo.x, hi.x, lo.y, hi.y, lo.z, hi.z))

# Coverage sanity: every vertex should be dominated by something, and the totals should sum to ~verts.
dom_total = sum(len(v) for v in dominated.values())
print("BODYGROUPS vertices dominated total=%d of %d" % (dom_total, len(body.data.vertices)))
print("DONE_BODYGROUPS")
