r"""Append the retopo'd melee weapons into the master weapons blend as a `Retopo_Melee` collection.

WHY APPEND RATHER THAN REBUILD. `C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Weapons\Weapons.blend` is the hand-organised master: six top-level
collections, Title_Case object names (`Fire_Axe`, `Frying_Pan`, `Sledge_Hammer`), 18 objects. The retopo set
is a sibling of its `Melee` collection, not a replacement for it, so the originals stay untouched and the two
can be compared by toggling collection visibility. The retopo objects land at the SAME transform as their
originals - measured, every master object sits at the origin with scale 1.0 - so they coincide exactly.

NAMING. The retopo objects arrive named after the source object (`Fire_Axe`), which collides with the
existing one; Blender resolves a collision silently by appending `.001`. They are therefore renamed to
`<name>_Retopo` on the way in, which is both collision-free and self-describing.

IDEMPOTENT. Re-running removes any existing `Retopo_Melee` collection and its objects first, so the set is
replaced rather than stacked. Without that, a second run leaves `Fire_Axe_Retopo` and `Fire_Axe_Retopo.001`
side by side and the file slowly fills with duplicates.

Usage:
    blender --background --factory-startup --python assemble-retopo-melee.py -- \\
        --master C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Weapons\Weapons.blend --finals A:\\Zombera\\artifacts\\pipeline \\
        --out C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Weapons\Weapons.blend [--collection Retopo_Melee] [--backup]
"""
import argparse
import os
import shutil
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="assemble-retopo-melee")
p.add_argument("--master", required=True)
p.add_argument("--finals", required=True, help="directory holding <Weapon>_final.blend")
p.add_argument("--out", required=True)
p.add_argument("--collection", default="Retopo_Melee")
p.add_argument("--weapons", default="Fire_Axe,Frying_Pan,Katana,Pool_Cue,Sledge_Hammer,"
                                    "Hunting_Knife,Kitchen_Knife")
p.add_argument("--backup", action="store_true")
opts = p.parse_args(args)

WEAPONS = [w.strip() for w in opts.weapons.split(",") if w.strip()]

# ---- back up before touching the master, because everything below rewrites it in place.
if opts.backup:
    stamp = os.path.splitext(opts.master)[0] + ".backup-pre-retopo-melee.blend"
    if os.path.exists(stamp):
        print("ASSEMBLE backup already exists, leaving it: %s" % stamp)
    else:
        shutil.copy2(opts.master, stamp)
        print("ASSEMBLE backup -> %s (%.1f MB)" % (stamp, os.path.getsize(stamp) / 1024 / 1024))

bpy.ops.wm.open_mainfile(filepath=opts.master)
print("ASSEMBLE master=%s objects=%d collections=%d"
      % (opts.master, len(bpy.data.objects), len(bpy.data.collections)))

# ---- idempotence: drop a previous run's set before building the new one.
existing = bpy.data.collections.get(opts.collection)
if existing is not None:
    # ONLY objects INSIDE OUR OWN COLLECTION.
    #
    # This used to be `[o for o in bpy.data.objects if o.name.endswith("_Retopo")]`, which is fine in
    # `Weapons.blend` - where the only `_Retopo` objects are the ones this script made - and catastrophic
    # in `Master_with_UMA.blend`, whose `Retopo` collection holds eleven characters named
    # `Nurse_Retopo`, `Soldier_Retopo`, `Patient_Retopo` and so on. Re-running there would have deleted
    # every one of them, along with their meshes, and reported success. Scope the removal to the collection
    # this script owns.
    doomed = list(existing.objects)

    # Snapshot what those objects depend on, so the purge below can only remove datablocks that OUR
    # removal orphaned. A blanket "remove everything with zero users" would also delete any unrelated
    # orphan already sitting in a hand-organised 389 MB file, which is not this script's business.
    doomed_images = set()
    doomed_materials = set()
    doomed_meshes = set()
    for o in doomed:
        if o.type != "MESH":
            continue
        if o.data is not None:
            doomed_meshes.add(o.data.name)
        for mat in o.data.materials:
            if mat is None:
                continue
            doomed_materials.add(mat.name)
            if mat.use_nodes:
                for node in mat.node_tree.nodes:
                    if node.type == "TEX_IMAGE" and node.image is not None:
                        doomed_images.add(node.image.name)

    for o in doomed:
        print("ASSEMBLE removing previous %r" % o.name)
        bpy.data.objects.remove(o, do_unlink=True)
    bpy.data.collections.remove(existing)
    print("ASSEMBLE removed %d object(s) and the old %r collection" % (len(doomed), opts.collection))

    # Collected by NAME first: `bpy.data.images.remove()` invalidates the datablocks still in the list, and
    # iterating it afterwards raises `ReferenceError: StructRNA of type Image has been removed` - the same
    # trap that aborted the first append mid-way.
    purged_images = 0
    for name in sorted(doomed_images):
        img = bpy.data.images.get(name)
        if img is not None and img.users == 0:
            bpy.data.images.remove(img)
            purged_images += 1
    purged_materials = 0
    for name in sorted(doomed_materials):
        mat = bpy.data.materials.get(name)
        if mat is not None and mat.users == 0:
            bpy.data.materials.remove(mat)
            purged_materials += 1
    purged_meshes = 0
    for name in sorted(doomed_meshes):
        me = bpy.data.meshes.get(name)
        if me is not None and me.users == 0:
            bpy.data.meshes.remove(me)
            purged_meshes += 1
    print("ASSEMBLE purged %d image(s), %d material(s), %d mesh(es) that our removal orphaned"
          % (purged_images, purged_materials, purged_meshes))

target_coll = bpy.data.collections.new(opts.collection)
bpy.context.scene.collection.children.link(target_coll)

results = []
for weapon in WEAPONS:
    blend = os.path.join(opts.finals, "%s_final.blend" % weapon)
    if not os.path.isfile(blend):
        print("ASSEMBLE MISSING %s - skipping %s" % (blend, weapon))
        results.append((weapon, "MISSING", 0, 0, ""))
        continue

    before_objects = {o.name for o in bpy.data.objects}
    before_images = {i.name for i in bpy.data.images}

    # link=False appends (copies) rather than linking, so the master does not depend on the pipeline
    # artifacts staying on disk. Materials and images are named explicitly because an object append brings
    # its mesh but not always the whole node tree's texture dependencies.
    with bpy.data.libraries.load(blend, link=False) as (src, dst):
        dst.objects = [n for n in src.objects if n in (weapon, "%s_source" % weapon)]
        dst.materials = list(src.materials)
        dst.images = list(src.images)

    new_objects = [o for o in bpy.data.objects if o.name not in before_objects]
    # The `_source` copy is the pre-remesh original. It is only in the final blend as a bake input and must
    # not be appended - it would double the polycount of the set and look like a duplicate.
    keep = [o for o in new_objects if o.name == weapon or not o.name.startswith("%s_source" % weapon)]
    drop = [o for o in new_objects if o not in keep]
    for o in drop:
        print("ASSEMBLE   dropping bake input %r" % o.name)
        bpy.data.objects.remove(o, do_unlink=True)

    if not keep:
        print("ASSEMBLE FAILED to append %r from %s" % (weapon, blend))
        results.append((weapon, "APPEND FAILED", 0, 0, ""))
        continue

    obj = keep[0]
    # Unlink from wherever the append put it, then link once into the new collection. An object linked to
    # two collections at once is not selectable in Blender, which is a trap this pipeline has already hit.
    for coll in list(obj.users_collection):
        coll.objects.unlink(obj)
    target_coll.objects.link(obj)

    obj.name = "%s_Retopo" % weapon
    obj.data.name = "%s_Retopo" % weapon

    new_images = [i for i in bpy.data.images if i.name not in before_images]

    # DROP THE SOURCE TEXTURES THE APPEND DRAGGED IN. `dst.images = list(src.images)` brings every image in
    # the final blend, which includes the DENSE source's four 2048 textures alongside the four 1024 bakes.
    # Only the bakes are sampled by the retopo material, so the rest are orphans - measured, they added
    # 38 MB to the master (164.9 MB -> 203.1 MB) and 20 unreferenced 2048 atlases to a hand-organised file.
    # What a material samples is the definition of what it needs, the same rule the pad and export stages use.
    # Names are captured BEFORE anything is removed, and the list is rebuilt afterwards by looking names up
    # again. Holding the Image datablocks across `bpy.data.images.remove()` raises
    # `ReferenceError: StructRNA of type Image has been removed` on the first removed entry - the same
    # failure shape as the `NodeLink` trap in `qr_bake_textures.py`, and it aborted the append after the
    # first weapon. Blender invalidates an RNA pointer the moment its datablock goes away.
    keep_names = set()
    for mat in obj.data.materials:
        if mat is None or not mat.use_nodes:
            continue
        for node in mat.node_tree.nodes:
            if node.type == "TEX_IMAGE" and node.image is not None:
                keep_names.add(node.image.name)

    orphan_names = [i.name for i in new_images if i.name not in keep_names]
    for name in orphan_names:
        img = bpy.data.images.get(name)
        if img is not None:
            bpy.data.images.remove(img)

    # Rebuilt from scratch, so every entry is re-resolved and none can be stale.
    new_images = [i for i in bpy.data.images
                  if i.name not in before_images and i.name in keep_names]

    packed = sum(1 for i in new_images if i.packed_file)
    results.append((weapon, "OK", len(obj.data.vertices), len(obj.data.polygons),
                    "%d img (%d packed), %d orphan dropped" % (len(new_images), packed, len(orphan_names))))
    print("ASSEMBLE %-14s -> %-22s verts=%-5d polys=%-5d %d image(s), %d packed, %d orphan dropped"
          % (weapon, obj.name, len(obj.data.vertices), len(obj.data.polygons),
             len(new_images), packed, len(orphan_names)))

# ---- save
if os.path.abspath(opts.out) != os.path.abspath(opts.master):
    for _ in range(0):
        pass
bpy.ops.wm.save_as_mainfile(filepath=opts.out)
print("ASSEMBLE SAVED %s (%.1f MB)" % (opts.out, os.path.getsize(opts.out) / 1024 / 1024))

print("ASSEMBLE --- final state ---")
print("ASSEMBLE collections: %s" % [(c.name, len(c.objects)) for c in bpy.data.collections])
print("ASSEMBLE %r objects: %s" % (opts.collection, sorted(o.name for o in target_coll.objects)))
for weapon, status, verts, polys, extra in results:
    print("ASSEMBLE RESULT %-14s %-14s verts=%-5d polys=%-5d %s"
          % (weapon, status, verts, polys, extra))
print("DONE_ASSEMBLE")
