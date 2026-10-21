"""Report what is actually inside a mesh file, before committing it to the retopo pipeline.

Written for the question "can this be retopologised and re-baked?" - which needs four things the file
itself has to answer:

  * **How dense is it?** A retopo target needs enough source geometry to carry detail. The Nurse source
    was ~7.5k verts; a 400-tri asset has nothing to bake from.
  * **What are the objects actually called?** Stage 1 takes `--object <name>` and stage 2 takes a target
    and a source by name. Guessing these costs a pipeline run each time.
  * **Is there a UV layer already?** Stage 2 bakes by matching UVs between the source and the retopo. A
    source with no UVs cannot be baked from at all, and `smart_project` on the *source* would change what
    the texture means.
  * **What textures back the materials?** Those are the images stage 2 re-bakes and stage 2b pads, and
    their names drive which channels exist.

Handles .blend, .fbx and .obj, so it can be pointed at either a master .blend or the FBX in the inbox.

Usage:
    blender --background --factory-startup --python inspect-mesh.py -- <file> [object]
"""
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <file.blend|file.fbx|file.obj> [object-name-substring]")

PATH = args[0]
FILTER = args[1].lower() if len(args) > 1 else None


def load(path):
    ext = os.path.splitext(path)[1].lower()
    if ext == ".blend":
        bpy.ops.wm.open_mainfile(filepath=path)
        return
    bpy.ops.wm.read_factory_settings(use_empty=True)
    if ext == ".fbx":
        bpy.ops.import_scene.fbx(filepath=path, automatic_bone_orientation=False)
    elif ext == ".obj":
        bpy.ops.wm.obj_import(filepath=path)
    else:
        raise SystemExit("unsupported: %s" % ext)


def describe_image(img):
    if img is None:
        return "<none>"
    size = "%dx%d" % (img.size[0], img.size[1]) if img.size[0] else "unloaded"
    src = "packed" if img.packed_file else (img.filepath or "<generated>")
    return "%s (%s, %s)" % (img.name, size, os.path.basename(src) if src else "?")


load(PATH)
print("INSPECT file=%s" % PATH)
print("INSPECT objects=%d" % len(bpy.data.objects))

meshes = [o for o in bpy.data.objects if o.type == "MESH"]
if FILTER:
    meshes = [o for o in meshes if FILTER in o.name.lower()]

if not meshes:
    print("INSPECT no mesh matched filter=%r" % FILTER)
    for o in bpy.data.objects:
        print("INSPECT     %-34s type=%s" % (o.name, o.type))
    raise SystemExit(0)

for obj in sorted(meshes, key=lambda o: -len(o.data.polygons)):
    me = obj.data
    tris = sum(len(p.vertices) - 2 for p in me.polygons)
    quads = sum(1 for p in me.polygons if len(p.vertices) == 4)
    print("INSPECT ---")
    print("INSPECT object   %r" % obj.name)
    print("INSPECT   verts=%d  polys=%d  tris=%d  quads=%d (%.0f%% quads)"
          % (len(me.vertices), len(me.polygons), tris, quads,
             100.0 * quads / max(1, len(me.polygons))))
    dims = obj.dimensions
    print("INSPECT   world dims=(%.4f, %.4f, %.4f)  scale=%s"
          % (dims.x, dims.y, dims.z, tuple(round(v, 4) for v in obj.scale)))
    print("INSPECT   uv_layers=%s  color_attrs=%s"
          % ([uv.name for uv in me.uv_layers], [c.name for c in me.color_attributes]))
    print("INSPECT   parent=%s  modifiers=%s"
          % (obj.parent.name if obj.parent else None,
             [(m.type, m.name) for m in obj.modifiers]))

    # Where the geometry actually sits, which decides the bake camera and the padding bounds.
    xs = [v.co.x for v in me.vertices]
    ys = [v.co.y for v in me.vertices]
    zs = [v.co.z for v in me.vertices]
    if xs:
        print("INSPECT   local ranges  X %.4f..%.4f  Y %.4f..%.4f  Z %.4f..%.4f"
              % (min(xs), max(xs), min(ys), max(ys), min(zs), max(zs)))

    for slot in obj.material_slots:
        mat = slot.material
        print("INSPECT   material %r  use_nodes=%s"
              % (mat.name if mat else None, mat.use_nodes if mat else None))
        if mat is None or not mat.use_nodes:
            continue
        for node in mat.node_tree.nodes:
            if node.type == "TEX_IMAGE":
                print("INSPECT       tex %-14s -> %s" % (node.name, describe_image(node.image)))

print("INSPECT --- all images in file ---")
for img in bpy.data.images:
    if img.name in ("Render Result", "Viewer Node"):
        continue
    print("INSPECT   %-34s users=%d %s" % (img.name, img.users, describe_image(img)))
print("DONE_INSPECT")
