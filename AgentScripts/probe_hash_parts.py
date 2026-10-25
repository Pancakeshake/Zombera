"""Which PART of a neighbour changed - the transform, the stored vertices, or the face indices?

`hash_fit.py` folds `matrix_world`, every `v.co` and every polygon index into ONE digest, which is the right thing
for a gate that only has to answer "did this run write something different" and the wrong thing for finding out
what. This prints the three separately, plus the object's parent, so the answer is one diff instead of a hunt.

`matrix_world` alone is not usable across two files when the object is PARENTED: an appended copy loses its parent
and its derived world matrix is nonsense while every stored number is identical. So the stored `matrix_basis` and
`matrix_parent_inverse` are hashed too - those are what the file actually holds.

    blender -b <file.blend> --python AgentScripts\\probe_hash_parts.py -- --objects A,B > parts.txt
"""

import hashlib
import sys

import bpy

argv = sys.argv
tail = argv[argv.index("--") + 1:] if "--" in argv else []

names = []
i = 0
while i < len(tail):
    if tail[i] == "--objects" and i + 1 < len(tail):
        names = [n.strip() for n in tail[i + 1].split(",") if n.strip()]
        i += 2
    else:
        i += 1

if not names:
    # every mesh the rigs deform, plus the bodies - the incremental gate's own discovery
    names = sorted(o.name for o in bpy.data.objects
                   if o.type == "MESH" and any(m.type == "ARMATURE" for m in o.modifiers))


def sha(text):
    return hashlib.sha256(text.encode("utf-8")).hexdigest()[:16]


def mat(m):
    return ",".join("%.6f" % m[r][c] for r in range(4) for c in range(4))


print("PARTS file=%s objects=%d" % (bpy.data.filepath, len(names)), flush=True)
for name in names:
    obj = bpy.data.objects.get(name)
    if obj is None or obj.type != "MESH":
        print("PARTS_MISSING %s" % name, flush=True)
        continue
    mesh = obj.data
    world = sha(mat(obj.matrix_world))
    basis = sha(mat(obj.matrix_basis))
    parent_inv = sha(mat(obj.matrix_parent_inverse))
    vco = sha("|".join("%.6f,%.6f,%.6f" % tuple(v.co) for v in mesh.vertices))
    polys = sha("|".join(",".join(str(k) for k in p.vertices) for p in mesh.polygons))
    print("PARTS %-22s v=%-6d p=%-6d world=%s basis=%s pinv=%s vco=%s polys=%s parent=%s mesh=%s"
          % (name, len(mesh.vertices), len(mesh.polygons), world, basis, parent_inv, vco, polys,
             obj.parent.name if obj.parent else "-", mesh.name), flush=True)
print("PARTS_DONE", flush=True)
