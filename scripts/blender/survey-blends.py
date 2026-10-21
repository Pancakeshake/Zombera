r"""Survey a folder of .blend files: what objects, meshes and materials each one actually contains.

WHY THIS IS NEEDED BEFORE RENAMING ANYTHING. A folder of generated assets carries names like
`Meshy_AI_Ragged_Wanderer_1015114102_texture.blend` and `Meshy_AI_Bloodstained_Nurse_1016004508_texture(2).blend`.
The first has a readable name bolted to an opaque id, the second is one of four files whose names differ only
by a `(n)` suffix, and neither says what OBJECT is inside or whether two of them are the same asset. Renaming
by filename alone therefore guesses, and a guessed name on an asset library is worse than an ugly one because
it is confidently wrong.

So each file is opened and reported from its CONTENTS: object names, mesh counts, the size of the largest
mesh. Those are what identify an asset, and they are also what shows that `(1)`, `(2)` and the unsuffixed file
are three copies of one character rather than three variants.

Files are opened in ONE Blender process, because a launch per file costs ~15 s of startup and these are
scores of small files.

Usage:
    blender -b --factory-startup --python survey-blends.py -- --dir C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets [--filter *.blend]
        [--max-mb 60] [--limit 100]
"""
import argparse
import fnmatch
import hashlib
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="survey-blends")
p.add_argument("--dir", required=True)
p.add_argument("--filter", default="*.blend")
p.add_argument("--max-mb", dest="max_mb", type=float, default=60.0,
               help="skip files larger than this; masters take a long time to open")
p.add_argument("--limit", type=int, default=200)
opts = p.parse_args(args)

files = sorted(
    os.path.join(opts.dir, n) for n in os.listdir(opts.dir)
    if fnmatch.fnmatch(n, opts.filter) and os.path.isfile(os.path.join(opts.dir, n)))
files = [f for f in files if os.path.getsize(f) / 1024 / 1024 <= opts.max_mb][:opts.limit]

print("SURVEY dir=%s  files=%d  (skipping >%.0f MB)" % (opts.dir, len(files), opts.max_mb))

for path in files:
    name = os.path.basename(path)
    mb = os.path.getsize(path) / 1024 / 1024
    # A cheap content digest, so two files reported identically can be confirmed as copies rather than
    # assumed to be.
    with open(path, "rb") as fh:
        digest = hashlib.sha1(fh.read(4 * 1024 * 1024)).hexdigest()[:10]
    try:
        bpy.ops.wm.open_mainfile(filepath=path)
    except Exception as exc:  # noqa: BLE001
        print("SURVEY %-58s %6.1fMB  OPEN FAILED: %s" % (name, mb, exc))
        continue

    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    objs = sorted(o.name for o in bpy.data.objects if o.type in ("MESH", "ARMATURE"))
    biggest = max(meshes, key=lambda o: len(o.data.polygons), default=None)
    dims = ""
    tris = 0
    if biggest is not None:
        # `dimensions` is the object's own size, which is what identifies the asset's scale.
        dims = "(%.3f, %.3f, %.3f)" % tuple(biggest.dimensions)
        tris = sum(len(pp.vertices) - 2 for o in meshes for pp in o.data.polygons)
    print("SURVEY %-58s %6.1fMB  sha=%s  meshes=%-3d arms=%-2d tris=%-7d biggest=%-22s %s"
          % (name, mb, digest, len(meshes), len(arms), tris,
             (biggest.name if biggest else "-")[:22], dims))
    print("SURVEY     objects: %s" % (", ".join(objs[:14]) + (" ..." if len(objs) > 14 else "")))
    print("SURVEY     collections: %s" % sorted(c.name for c in bpy.data.collections))

print("DONE_SURVEY")
