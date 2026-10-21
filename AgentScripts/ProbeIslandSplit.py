"""Move selected islands of a garment away from the rest, save a copy, so a render can say WHICH piece is which.

Guessing a strap from its bounding box is how the wrong webbing gets cut. Separating the candidates
spatially makes the render unambiguous. Read-only on the input; writes a new file.

  blender --background <file.blend> --python AgentScripts/ProbeIslandSplit.py -- \
      --object Backpack_M --islands 1,2,3 --offset 0.45,0,0 --out <temp.blend>
"""

import argparse
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--object", default="Backpack_M")
p.add_argument("--islands", default="")
p.add_argument("--offset", default="0.45,0,0")
p.add_argument("--out", required=True)
opts = p.parse_args(args)


def islands(me):
    adj = [[] for _ in me.vertices]
    for e in me.edges:
        a, b = e.vertices
        adj[a].append(b)
        adj[b].append(a)
    seen = [False] * len(me.vertices)
    comps = []
    for s in range(len(me.vertices)):
        if seen[s]:
            continue
        stack = [s]
        seen[s] = True
        comp = []
        while stack:
            v = stack.pop()
            comp.append(v)
            for n in adj[v]:
                if not seen[n]:
                    seen[n] = True
                    stack.append(n)
        comps.append(comp)
    return sorted(comps, key=len, reverse=True)


obj = bpy.data.objects[opts.object]
comps = islands(obj.data)
wanted = {int(v) for v in opts.islands.split(",") if v.strip()}
# the offset is given in WORLD metres. A garment mesh is authored in centimetres under a 0.01 object
# scale, so adding a world offset straight to `co` moves it by a hundredth of what was asked - which
# looked like "the islands did not move" the first time.
off = obj.matrix_world.inverted().to_3x3() @ Vector([float(v) for v in opts.offset.split(",")])
print("SPLIT %s: %d islands, moving %s by %s (local %s)"
      % (obj.name, len(comps), sorted(wanted), opts.offset, tuple(round(v, 3) for v in off)))
for gi in sorted(wanted):
    if gi >= len(comps):
        print("SPLIT island %d out of range" % gi)
        continue
    for i in comps[gi]:
        obj.data.vertices[i].co = obj.data.vertices[i].co + off
    print("SPLIT island %d: %d verts moved" % (gi, len(comps[gi])))
obj.data.update()
bpy.context.view_layer.update()
bpy.ops.wm.save_as_mainfile(filepath=opts.out, compress=True)
print("SPLIT saved %s" % opts.out)
