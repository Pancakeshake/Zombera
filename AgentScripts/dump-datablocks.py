"""List the material and image datablocks in a .blend, with user counts, so two saves can be diffed.

Written to answer "what did saving actually drop?". Blender writes only datablocks that have users, so a
file that has accumulated unused materials or images quietly loses them the next time anything saves it.
Whether that matters depends entirely on WHICH ones went and whether they had users - hence this listing
rather than a count.
"""
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <file.blend>")

bpy.ops.wm.open_mainfile(filepath=args[0])
print("DUMP file=%s" % args[0])
print("DUMP objects=%d materials=%d images=%d meshes=%d"
      % (len(bpy.data.objects), len(bpy.data.materials), len(bpy.data.images), len(bpy.data.meshes)))

for kind, coll in (("MAT", bpy.data.materials), ("IMG", bpy.data.images)):
    for d in sorted(coll, key=lambda x: x.name):
        if d.name in ("Render Result", "Viewer Node"):
            continue
        users = d.users
        size = ""
        if kind == "IMG":
            size = "%dx%d" % (d.size[0], d.size[1])
        print("DUMP %s %-40s users=%-3d fake=%-5s %s" % (kind, d.name, users, d.use_fake_user, size))
print("DONE_DUMP")
