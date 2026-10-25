"""WHICH HAND IS EACH SHELL IN THE PLACER BLEND? Prints the pseudo-scalar per object.

The question this answers is the one a render cannot: are the two gloves in `placer.blend` OPPOSITE hands (a real
pair) or the SAME hand twice? The measure is `((middle - cuff) x (thumb - cuff)) . palm_normal`, a pseudo-scalar -
a reflection flips its sign and a rotation cannot - so equal signs mean one hand twice and opposite signs mean a
proper pair.

    python AgentScripts\\probe_placer_handedness.py --build 156
    blender -b <blend> --python AgentScripts\\probe_placer_handedness.py -- --prefix Glove_Placer
"""
import argparse
import glob
import json
import os
import subprocess
import sys

BLENDER = r"C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

PROBE = r'''
import bpy, sys
sys.path.insert(0, r"A:\Zombera\scripts\blender")
import EquipClothesOnUmaBody as E      # imports with defaults; module-level run is guarded by __name__
prefix = sys.argv[sys.argv.index("--") + 1]
dg = bpy.context.evaluated_depsgraph_get()
for ob in sorted(bpy.data.objects, key=lambda o: o.name):
    if ob.type != "MESH" or not ob.name.startswith(prefix):
        continue
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    mw = ev.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    tris = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    shells = E._glove_shells(pts, tris)
    if not shells:
        print("HAND %-18s no shell" % ob.name)
        continue
    shell = max(shells, key=lambda s: len(s["verts"]))
    hand = E._glove_handedness(pts, tris, shell)
    if hand is None:
        print("HAND %-18s could not read a hand (loop %d, tips %d)"
              % (ob.name, len(shell["loop"]), len(E._glove_tips(pts, shell))))
        continue
    print("HAND %-18s verts %4d  tips %d  triple %+0.6f  -> %s"
          % (ob.name, len(shell["verts"]), hand["tips"], hand["sign"],
             "sign A" if hand["sign"] > 0 else "sign B"))
'''


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--build", type=int, default=0)
    parser.add_argument("--blend", default="")
    parser.add_argument("--prefix", default="Glove_Placer")
    opt = parser.parse_args(sys.argv[1:])
    blend = opt.blend
    if not blend:
        import re
        builds = [int(h.group(1)) for h in
                  (re.match(r"^build(\d+)$", os.path.basename(p))
                   for p in glob.glob(os.path.join(ROOT, "clothes-fit", "*")) if os.path.isdir(p)) if h]
        build = opt.build or max(builds)
        blend = os.path.join(ROOT, "clothes-fit", "build%d" % build, "placer-preview", "placer.blend")
    if not os.path.exists(blend):
        raise SystemExit("no %s" % blend)
    import tempfile
    with tempfile.TemporaryDirectory() as tmp:
        script = os.path.join(tmp, "probe.py")
        open(script, "w", encoding="utf-8").write(PROBE)
        subprocess.run([BLENDER, "-b", blend, "--python", script, "--", opt.prefix], check=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
