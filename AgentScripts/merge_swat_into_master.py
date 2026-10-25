"""Copy the fitted Swat pieces from a fit build into the master blend, under their own collections.

Run 1 (collect): open the fitted blend, record every object under `Weighted_Optimised_Clothes_*` whose name
contains "Swat": its mesh, world matrix, armature target and collection path.  Run 2 (place): open the master,
append those meshes, create the objects, link them under the same collection path, add the armature modifier
pointing at the master's own rig, and save - after writing a timestamped backup of the master.

    blender -b <fitted.blend> --python AgentScripts/merge_swat_into_master.py -- \
        --fitted <fitted.blend> --master <Master_with_UMA.blend> [--dry-run]

The master is never edited in place without a backup beside it.
"""
import json
import os
import shutil
import sys
import time

import bpy
from mathutils import Matrix

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
opts = {"fitted": "", "master": "", "dry": False, "backup": True, "replace": False, "only": ""}
i = 0
while i < len(argv):
    key, i = argv[i], i + 1
    if key == "--fitted" and i < len(argv):
        opts["fitted"], i = argv[i], i + 1
    elif key == "--master" and i < len(argv):
        opts["master"], i = argv[i], i + 1
    elif key == "--dry-run":
        opts["dry"] = True
    elif key == "--replace":
        opts["replace"] = True
    elif key == "--only" and i < len(argv):
        opts["only"], i = argv[i], i + 1
    elif key == "--no-backup":
        opts["backup"] = False
if not opts["fitted"] or not opts["master"]:
    raise SystemExit("--fitted <blend> --master <blend> are required")
fitted = os.path.abspath(opts["fitted"])
master = os.path.abspath(opts["master"])
if not os.path.isfile(fitted):
    raise SystemExit("no fitted blend at %s" % fitted)
if not os.path.isfile(master):
    raise SystemExit("no master blend at %s" % master)


PATH = {}


def build_paths(col, prefix):
    for child in col.children:
        path = prefix + "/" + child.name if prefix else child.name
        PATH[child] = path
        build_paths(child, path)


build_paths(bpy.context.scene.collection, "")


def collection_path(obj):
    """'Weighted_Optimised_Clothes_Male/Swat_M' for the deepest collection that holds the object."""
    best = None
    for col in obj.users_collection:
        path = PATH.get(col, col.name)
        if best is None or len(path) > len(best):
            best = path
    return best or ""


# -- pass 1: collect from the fitted build ----------------------------------------------------------------------------
if os.path.normcase(os.path.abspath(bpy.data.filepath)) != os.path.normcase(fitted):
    bpy.ops.wm.open_mainfile(filepath=fitted)
records = []
for obj in bpy.data.objects:
    if obj.type != "MESH" or "Swat" not in obj.name:
        continue
    if opts["only"] and opts["only"] not in obj.name:
        continue
    path = collection_path(obj)
    if not path.startswith("Weighted_Optimised_Clothes"):
        continue
    target = None
    for mod in obj.modifiers:
        if mod.type == "ARMATURE" and mod.object is not None:
            target = mod.object.name
    records.append({
        "object": obj.name,
        "mesh": obj.data.name,
        "collection": path,
        "armature": target,
        "matrix": [round(v, 6) for row in obj.matrix_world for v in row],
        "verts": len(obj.data.vertices),
        "uv": [layer.name for layer in obj.data.uv_layers],
        "materials": [m.name for m in obj.data.materials if m],
        "images": sorted({n.image.name for m in obj.data.materials if m and m.use_nodes
                          for n in m.node_tree.nodes if getattr(n, "image", None)}),
    })
if not records:
    raise SystemExit("no Swat meshes under Weighted_Optimised_Clothes_* in %s - did the fit run?" % fitted)
records.sort(key=lambda r: (r["collection"], r["object"]))
print("MERGE fitted %s" % fitted)
for rec in records:
    print("MERGE   %-22s %4d v  %-40s armature %s" % (rec["object"], rec["verts"], rec["collection"],
                                                       rec["armature"]))
if opts["dry"]:
    print("MERGE DRY RUN - nothing written")
    raise SystemExit(0)

# -- pass 2: place into the master -------------------------------------------------------------------------------------
if opts["backup"]:
    stamp = time.strftime("%Y%m%d-%H%M%S")
    backup = "%s.backup-%s.blend" % (os.path.splitext(master)[0], stamp)
    shutil.copy2(master, backup)
    print("MERGE backup %s" % backup)

bpy.ops.wm.open_mainfile(filepath=master)
scene = bpy.context.scene


def ensure_collection(path):
    node = scene.collection
    for part in [p for p in path.split("/") if p]:
        child = node.children.get(part)
        if child is None:
            child = bpy.data.collections.new(part)
            node.children.link(child)
        node = child
    return node


wanted = [rec["mesh"] for rec in records if rec["mesh"]]
before = set(bpy.data.meshes.keys())
with bpy.data.libraries.load(fitted, link=False) as (data_from, data_to):
    data_to.meshes = wanted
new_meshes = [bpy.data.meshes[name] for name in bpy.data.meshes.keys() if name not in before]


def find_mesh(name):
    for mesh in new_meshes:
        if mesh.name == name or mesh.name.startswith(name + "."):
            return mesh
    return None


imported = {rec["mesh"]: find_mesh(rec["mesh"]) for rec in records}
print("MERGE appended %d/%d meshes" % (sum(1 for m in imported.values() if m), len(records)))

added = []
for rec in records:
    mesh = imported.get(rec["mesh"])
    if mesh is None:
        print("MERGE SKIP %s - mesh %r not in the fitted file" % (rec["object"], rec["mesh"]))
        continue
    existing = bpy.data.objects.get(rec["object"])
    if existing is not None:
        if not opts["replace"]:
            print("MERGE SKIP %s - an object of that name already exists in the master" % rec["object"])
            continue
        bpy.data.objects.remove(existing, do_unlink=True)
        print("MERGE replaced %s (old copy removed)" % rec["object"])
    obj = bpy.data.objects.new(rec["object"], mesh)
    # explicit Matrix: assigning a bare list of rows is transposed by the property setter
    mat = Matrix((rec["matrix"][0:4], rec["matrix"][4:8], rec["matrix"][8:12], rec["matrix"][12:16]))
    if rec["armature"] and all(abs(mat[i][j] - (1.0 if i == j else 0.0)) < 1e-6
                               for i in range(4) for j in range(4)):
        # the fit leaves the male glove object at identity while its mesh is already in RIG space (the female one
        # carries the rig matrix). Identity here puts the glove 100x too large and invisible; use the rig's.
        rig = bpy.data.objects.get(rec["armature"])
        if rig is not None:
            mat = rig.matrix_world.copy()
            print("MERGE %s: identity object matrix -> rig matrix (mesh is in rig space)" % rec["object"])
    obj.matrix_world = mat
    if rec["armature"]:
        rig = bpy.data.objects.get(rec["armature"])
        if rig is not None:
            mod = obj.modifiers.new("Armature", "ARMATURE")
            mod.object = rig
        else:
            print("MERGE WARN %s: master has no rig %r" % (rec["object"], rec["armature"]))
    ensure_collection(rec["collection"]).objects.link(obj)
    added.append(rec["object"])
    print("MERGE added %-22s -> %s" % (rec["object"], rec["collection"]))

bpy.ops.wm.save_as_mainfile(filepath=master)
print("MERGE saved master %s  (%d added)" % (master, len(added)))
with open(os.path.join(os.path.dirname(master), "swat-merge.json"), "w", encoding="utf-8") as handle:
    json.dump({"created": time.strftime("%Y-%m-%d %H:%M:%S"), "fitted": fitted, "master": master,
               "added": added, "records": records}, handle, indent=2)
print("MERGE DONE")
