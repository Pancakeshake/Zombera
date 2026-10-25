"""Why does the v2 (split / rotate / transform) glove placer refuse this mesh?

`place_gloves` tries `glove_place_v2.place()` first and falls back to the legacy placer on any refusal, with
only a log line. This runs the same internal steps the placer runs, one at a time, so the refusal names its
own cause: islands -> cuff loops -> per-shell frame (which needs digit tips).

    blender --background <assembled.blend> --python AgentScripts/probe_glove_placer.py -- [object]
"""
import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, r"A:\Zombera\scripts\blender")
import glove_place_v2 as v2


def main():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    name = args[0] if args else "Swat_Gloves"
    obj = bpy.data.objects.get(name)
    if obj is None:
        raise SystemExit("no object %r" % name)

    matrix = obj.matrix_world
    points = [matrix @ v.co for v in obj.data.vertices]
    tris = [tuple(p.vertices) for p in obj.data.polygons]
    print("MESH %s verts=%d tris=%d" % (name, len(points), len(tris)))

    shells, adj = v2._islands(tris, len(points))
    print("ISLANDS %d sizes=%s" % (len(shells), [len(s) for s in shells[:4]]))

    loops = v2._cuff_loop(tris)
    print("LOOPS %d lengths=%s" % (len(loops), [len(l) for l in loops[:6]]))

    if not loops:
        # Nothing to seed the tip search: that is the "no digit tips" branch even though no tip was ever looked for.
        boundary = 0
        directed = set()
        for face in tris:
            for k in range(len(face)):
                directed.add((face[k], face[(k + 1) % len(face)]))
        boundary = sum(1 for (a, b) in directed if (b, a) not in directed)
        print("VERDICT no cuff loop  (directed edges without an opposite: %d)" % boundary)
        return

    for index, verts in enumerate(shells[:2]):
        cset = set(verts)
        loop = next((lp for lp in loops if all(v in cset for v in lp)), [])
        print("SHELL %d verts=%d loop_in_shell=%d" % (index, len(verts), len(loop)))
        if len(loop) < 6:
            continue
        frame = v2._shell_frame(points, adj, verts, loop)
        if frame is None:
            tips = v2._tips(points, adj, loop, verts)
            print("SHELL %d frame=None  tips=%d" % (index, len(tips)))
        else:
            print("SHELL %d frame OK tips=%d length=%.4f" % (index, frame.get("tips", -1), frame.get("length", -1.0)))


main()
