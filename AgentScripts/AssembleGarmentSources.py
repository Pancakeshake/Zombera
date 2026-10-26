"""Swap retopo'd + baked garment SOURCES into a build, so the equipping pipeline runs on the new topology.

The retopo stage writes one .blend per garment (each run needs a GUI host) and the bake writes another. The
equipping pipeline reads its sources by OBJECT NAME from a single file, and the material tables and the placer map
are keyed on that name too - so the rebuilt mesh has to end up carrying the original name, in one file.

Appending is deliberate: the baked .blend carries its textures packed, and this is a scratch source file whose only
job is to feed one pipeline run.

The appended object is identified by OBJECT IDENTITY (a set difference before/after), not by name: appending an
object whose name already exists makes Blender suffix it, and guessing that suffix is how a swap silently replaces
the wrong thing.

  blender --background <build.blend> --python AgentScripts/AssembleGarmentSources.py -- \
      --replace "Swat Helmet:<dir>/Swat Helmet_baked.blend,..." --out <sources.blend>
"""

import argparse
import re
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--replace", required=True, help="comma list of Name:path/to/Name_baked.blend")
p.add_argument("--out", required=True)
p.add_argument("--keep-replaced-assets", dest="keep_replaced", action="store_true",
               help="leave the replaced object's datablocks behind instead of pruning them. Off by default, "
                    "because a leftover unpadded material ends up ONE SUFFIX away from the live padded one")
opts = p.parse_args(args)

# The collection the authored garments live in, everywhere else in this pipeline.
SOURCE_COLLECTION = "Clothes Source"


def base_name(name):
    """Blender's collision suffix is '.001': strip it so the live datablock can take the plain name back."""
    return re.sub(r"\.\d{3}$", "", name)


def prune_replaced(mats, mesh, new, keep):
    """Drop the datablocks the replaced object alone was using, then reclaim the unsuffixed names.

    WHY THIS IS NOT COSMETIC. Appending an object whose material and images already exist under the same names
    makes Blender suffix the NEW ones ('Swat Helmet_baked.001', 'Swat Helmet_basecolor_1024.png.001'). Remove
    the old object and the file is left holding the PADDED atlas under a '.001' name and the UNPADDED atlas
    under the clean name, referenced by nothing. Measured on build 24 before this pass: "preserved 20 user-less
    datablock(s)" - 14.4 MB of duplicate, unpadded textures, one character away from the live ones.

    That is the same shape of failure this pipeline already documents (finding 5: the atlas that ships is not
    the one you think is shipping). A build should not contain a second copy of a texture that means "before
    the fix", least of all under the clean name a reader would trust.

    Takes the material/mesh references rather than the object: the object has already been removed by the time
    this runs, and a Python reference to a removed Blender object raises ReferenceError on the next attribute
    access. Only genuinely orphaned datablocks are removed.
    """
    if keep:
        return []
    removed = []

    # THE MESH GOES FIRST. A mesh holds a reference to every material in its slots, so while it is alive the
    # old material still reports users > 0 and the check below skips it - measured: the first version of this
    # pass pruned only 'mesh:Swat Helmet_mesh' and left the unpadded material and its four images behind.
    if mesh is not None and mesh.users == 0:
        mesh_name = mesh.name
        bpy.data.meshes.remove(mesh)
        removed.append("mesh:%s" % mesh_name)

    for mat in mats:
        if mat.users != 0:
            continue
        images = []
        if mat.use_nodes:
            for node in mat.node_tree.nodes:
                if node.type == "TEX_IMAGE" and node.image is not None:
                    images.append(node.image)
        name = mat.name
        bpy.data.materials.remove(mat)
        removed.append("material:%s" % name)
        for img in images:
            if img.users == 0:
                img_name = img.name
                bpy.data.images.remove(img)
                removed.append("image:%s" % img_name)

    # Reclaim the plain names, now that the old holders are gone. Scoped to the NEW object's own materials and
    # images on purpose: renaming every '.001' datablock in the file would also touch unrelated ones that came
    # from the master, which is somebody else's business.
    candidates = []
    for slot in new.material_slots:
        mat = slot.material
        if mat is None:
            continue
        candidates.append((bpy.data.materials, mat))
        if mat.use_nodes:
            for node in mat.node_tree.nodes:
                if node.type == "TEX_IMAGE" and node.image is not None:
                    candidates.append((bpy.data.images, node.image))
    for coll, db in candidates:
        plain = base_name(db.name)
        if plain == db.name or coll.get(plain) is not None:
            continue
        try:
            old_name = db.name
            db.name = plain
            removed.append("renamed:%s->%s" % (old_name, plain))
        except Exception:  # noqa: BLE001
            pass
    return removed

entries = []
for chunk in opts.replace.split(","):
    chunk = chunk.strip()
    if not chunk:
        continue
    # SPLIT ON THE FIRST COLON. The path is a Windows path and contains its own colon (`A:\...`), so splitting on
    # the LAST one names the garment "Swat Helmet:A" and leaves the path drive-relative - which resolves against the
    # current drive and fails to open. Measured: "C:\Zombera\...\Swat Helmet_baked.blend failed to open".
    name, _, path = chunk.partition(":")
    entries.append((name.strip(), path.strip()))

for name, path in entries:
    before = set(bpy.data.objects)
    with bpy.data.libraries.load(path, link=False) as (src, dst):
        if name not in src.objects:
            print("ASSEMBLE %-14s NOT IN %s" % (name, path))
            continue
        dst.objects = [name]
    fresh = [o for o in bpy.data.objects if o not in before]
    if len(fresh) != 1:
        print("ASSEMBLE %-14s expected 1 appended object, got %d" % (name, len(fresh)))
        continue
    new = fresh[0]
    quads = sum(1 for f in new.data.polygons if len(f.vertices) == 4)
    old = bpy.data.objects.get(name)
    if old is not None and old is not new:
        # Capture the datablock references BEFORE the object is removed; afterwards the Python handle is dead.
        old_mats = [s.material for s in old.material_slots if s.material]
        old_mesh = old.data
        bpy.data.objects.remove(old, do_unlink=True)
        pruned = prune_replaced(old_mats, old_mesh, new, opts.keep_replaced)
        if pruned:
            print("ASSEMBLE %-14s pruned/renamed %d: %s"
                  % (name, len(pruned), ", ".join(pruned)))
    new.name = name
    new.data.name = name + "_mesh"
    # THE AUTHORED SET LIVES IN ONE COLLECTION. Appending links the new object to the scene's ROOT, so a build
    # ended up with the SWAT sources loose beside the bodies - measured on build 72: "ROOT loose objects:
    # ['Swat Helmet', 'Swat Armour', 'Swat Pants', 'Swat Boots', 'Swat Gloves']" - while the camo and general
    # sources sat in `Clothes Source`. Link it there and unlink it from wherever the append put it.
    src_col = bpy.data.collections.get(SOURCE_COLLECTION)
    if src_col is None:
        src_col = bpy.data.collections.new(SOURCE_COLLECTION)
        bpy.context.scene.collection.children.link(src_col)
    if src_col.objects.get(new.name) is None:
        src_col.objects.link(new)
    for other in list(new.users_collection):
        if other.name != SOURCE_COLLECTION:
            other.objects.unlink(new)
    # Read the material names AFTER any rename, so the log shows what the build will actually hold.
    mats = [s.material.name for s in new.material_slots if s.material]
    print("ASSEMBLE %-14s %d v %d f (%d quads) uv %d mats %s"
          % (name, len(new.data.vertices), len(new.data.polygons), quads,
             len(new.data.uv_layers), mats))

print("ASSEMBLE final: %s"
      % ", ".join("%s(%df)" % (o.name, len(o.data.polygons))
                  for o in sorted(bpy.data.objects, key=lambda x: x.name)
                  if o.type == "MESH" and o.name.startswith("Swat ")))
bpy.context.preferences.filepaths.save_version = 0
bpy.ops.wm.save_as_mainfile(filepath=opts.out)
print("ASSEMBLE saved %s" % opts.out)
