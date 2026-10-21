"""Read-only inventory of Master.blend: what lives in each collection, which
meshes still exist, and whether the retopo materials depend on images that only
the dense objects reference.

Run:
  blender --background D:\\Downloads\\Master.blend --python <this> -- [--csv out.csv]
"""

import sys
import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
out_csv = None
if "--csv" in args:
    out_csv = args[args.index("--csv") + 1]

print("=" * 78)
print("COLLECTIONS")
print("=" * 78)
for coll in bpy.data.collections:
    meshes = [o for o in coll.objects if o.type == "MESH"]
    arms = [o for o in coll.objects if o.type == "ARMATURE"]
    tris = 0
    for o in meshes:
        tris += sum(max(0, len(p.vertices) - 2) for p in o.data.polygons)
    print(f"  {coll.name:28s} objects={len(coll.objects):3d} "
          f"mesh={len(meshes):3d} arm={len(arms):3d} tris={tris:7d}")

print()
print("=" * 78)
print("TOP-LEVEL SCENE OBJECTS (not in Retopo)")
print("=" * 78)
retopo = bpy.data.collections.get("Retopo")
retopo_objs = set(retopo.objects) if retopo else set()
rows = []
for o in bpy.data.objects:
    if o in retopo_objs:
        continue
    if o.type == "MESH":
        tris = sum(max(0, len(p.vertices) - 2) for p in o.data.polygons)
        parent = o.parent.name if o.parent else "-"
        mats = len(o.data.materials)
        # how many other objects share this mesh datablock
        users = o.data.users
        rows.append(("MESH", o.name, len(o.data.vertices), tris, parent, mats, users))
    elif o.type == "ARMATURE":
        rows.append(("ARMATURE", o.name, len(o.data.bones), 0,
                     o.parent.name if o.parent else "-", 0, o.data.users))

rows.sort(key=lambda r: -r[3])
for kind, name, verts, tris, parent, mats, users in rows:
    print(f"  {kind:9s} {name:34s} verts={verts:6d} tris={tris:7d} "
          f"parent={parent:20s} mats={mats:2d} users={users}")

print()
print("=" * 78)
print("IMAGES: packed originals + who references them")
print("=" * 78)
# Map image -> set of material users
img_users = {}
for m in bpy.data.materials:
    if not m.use_nodes:
        continue
    for n in m.node_tree.nodes:
        if n.type == "TEX_IMAGE" and n.image:
            img_users.setdefault(n.image.name, set()).add(m.name)

for img in bpy.data.images:
    if img.name in ("Render Result", "Viewer Node"):
        continue
    packed = "packed" if img.packed_file else "      "
    size = 0
    if img.packed_file:
        size = img.packed_file.size
    fn = img.filepath or img.filepath_raw or ""
    users = sorted(img_users.get(img.name, []))
    print(f"  {img.name:34s} {packed} {img.size[0]:5d}x{img.size[1]:<5d} "
          f"{size/1e6:7.2f}MB users={len(users):2d}  {fn[:52]}")

print()
print("=" * 78)
print("MATERIALS: which object(s) use each")
print("=" * 78)
mat_objs = {}
for o in bpy.data.objects:
    if o.type != "MESH":
        continue
    for slot in o.material_slots:
        if slot.material:
            mat_objs.setdefault(slot.material.name, set()).add(o.name)

for m in sorted(bpy.data.materials, key=lambda x: x.name):
    if not m.use_nodes:
        continue
    objs = sorted(mat_objs.get(m.name, []))
    in_retopo = [o for o in objs if o in {x.name for x in retopo_objs}]
    tag = "RETOPO" if in_retopo else "dense "
    imgs = [n.image.name for n in m.node_tree.nodes
            if n.type == "TEX_IMAGE" and n.image]
    print(f"  [{tag}] {m.name:34s} objs={len(objs):2d} imgs={imgs}")

if out_csv:
    with open(out_csv, "w") as fh:
        fh.write("kind,name,verts,tris,parent,mats,users\n")
        for r in rows:
            fh.write(",".join(str(x) for x in r) + "\n")
    print(f"\nwrote {out_csv}")
