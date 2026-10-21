"""Diff the image/mesh/armature datablocks between two .blend files.

Saving a file can drop datablocks that have no users, and a 165 -> 143 image count is exactly what that
looks like. This says WHICH ones, so the loss is either explained or fixed - never assumed benign.

  blender --background <a.blend> --python AgentScripts\\diff_blend_datablocks.py -- --a-tag base
"""

import json
import os
import sys

import bpy

_argv = sys.argv
_sep = _argv.index("--") if "--" in _argv else len(_argv)
_rest = _argv[_sep + 1:] if _sep < len(_argv) else []
tag = _rest[1] if len(_rest) > 1 else "blend"
out = os.path.join(r"A:\Zombera\master-uma-export", "datablocks-%s.json" % tag)

payload = {
    "file": bpy.data.filepath,
    "images": sorted([{"name": i.name, "users": i.users, "fake": i.use_fake_user,
                       "packed": bool(i.packed_file), "filepath": i.filepath}
                      for i in bpy.data.images], key=lambda d: d["name"]),
    "meshes": sorted(i.name for i in bpy.data.meshes),
    "armatures": sorted(i.name for i in bpy.data.armatures),
    "materials": sorted(i.name for i in bpy.data.materials),
    "objects": sorted(i.name for i in bpy.data.objects),
    "worlds": sorted(i.name for i in bpy.data.worlds),
    "actions": sorted(i.name for i in bpy.data.actions),
}

with open(out, "w", encoding="utf-8") as handle:
    json.dump(payload, handle, indent=1)

print("[diff] %s -> %s" % (tag, out))
print("[diff] images=%d (packed=%d, fake_user=%d)  materials=%d  meshes=%d  armatures=%d  objects=%d"
      % (len(payload["images"]),
         sum(1 for i in payload["images"] if i["packed"]),
         sum(1 for i in payload["images"] if i["fake"]),
         len(payload["materials"]), len(payload["meshes"]),
         len(payload["armatures"]), len(payload["objects"])))
print("[diff] images with 0 users: %d"
      % sum(1 for i in payload["images"] if i["users"] == 0))
