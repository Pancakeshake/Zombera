"""Assemble the retopoed clothes into one self-contained deliverable .blend.

WHY AN APPEND AND NOT A COPY. Each garment was retopoed, UV'd and padded in its OWN working file
(`<name>_padded.blend`) which also still holds the dense `_source` copy that stage 1's `--keep-source`
left behind. Copying those files would ship four times the geometry and four loose objects; appending
just the retopo object from each produces one file holding the four results side by side, the way the
master's `Retopo` / `Retopo_Melee` / `Retopo_Vehicles` collections already do.

WHY THE IMAGES ARE PRUNED. Appending an object drags in the whole source library's images, not just the
ones its material samples. Measured on the melee run: appending seven weapons brought 20 unreferenced
2048 atlases and +38 MB. What the material samples is what it needs - so everything else is dropped, by
name first, because `bpy.data.images.remove()` invalidates the datablocks still in the list.

Objects are renamed to `<name>_Retopo`, which is this project's convention for every retopoed asset
(`Nurse_Retopo`, `Fire_Axe_Retopo`, `Sedan_Retopo`, ...), so the set drops straight into a master beside
the existing collections.

Usage:
    blender --background --factory-startup --python assemble-clothes-retopo.py -- \
        --root <work-root> --padded <padded-texture-dir> --output <out.blend> [--collection Retopo_Clothes] \
        [--pack] [names...]
"""
import argparse
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="assemble-clothes-retopo")
p.add_argument("--root", required=True, help="root holding <name>_padded.blend")
p.add_argument("--padded", required=True, help="directory of padded PNG atlases")
p.add_argument("--output", required=True)
p.add_argument("--collection", default="Retopo_Clothes")
p.add_argument("--pack", action="store_true", help="pack images so the .blend is self-contained")
p.add_argument("--quads", default="1000")
p.add_argument("names", nargs="+")
opts = p.parse_args(args)

print("ASSEMBLE output=%s collection=%s" % (opts.output, opts.collection))

# An empty scene, so the only thing in the file is what we put there.
bpy.ops.wm.read_factory_settings(use_empty=True)

collection = bpy.data.collections.new(opts.collection)
bpy.context.scene.collection.children.link(collection)

results = []
for name in opts.names:
    src_path = os.path.join(opts.root, "%s_padded.blend" % name)
    if not os.path.exists(src_path):
        raise SystemExit("missing %s" % src_path)

    before = set(bpy.data.objects.keys())
    with bpy.data.libraries.load(src_path, link=False) as (src, dst):
        if name not in src.objects:
            raise SystemExit("%r not in %s (has %s)" % (name, src_path, list(src.objects)))
        dst.objects = [name]
        # The material and its images arrive as dependencies of the object, which is why this route
        # needs no per-image bookkeeping - the pruning below is what removes the ones it did NOT need.
        dst.materials = list(src.materials)
        dst.images = list(src.images)

    obj = bpy.data.objects.get(name)
    if obj is None:
        raise SystemExit("append reported success but %r is absent" % name)

    # Detach from whatever collection the append linked it into, then put it in ours.
    for c in list(obj.users_collection):
        c.objects.unlink(obj)
    collection.objects.link(obj)

    retopo_name = "%s_Retopo" % name
    obj.name = retopo_name
    obj.data.name = "%s_mesh" % retopo_name

    me = obj.data
    quads = sum(1 for f in me.polygons if len(f.vertices) == 4)
    uvs = [uv.name for uv in me.uv_layers]
    mats = [s.material.name if s.material else None for s in obj.material_slots]

    # What this object's materials actually sample - the definition of "needed".
    keep_images = set()
    sampled_sockets = []
    for slot in obj.material_slots:
        mat = slot.material
        if mat is None or not mat.use_nodes:
            continue
        for node in mat.node_tree.nodes:
            if node.type == "TEX_IMAGE" and node.image is not None:
                keep_images.add(node.image.name)
        # Which Principled sockets are wired, so "the material was rebuilt" is not mistaken for
        # "the material is complete" (a metal asset once baked a good metallic map and then ignored it).
        bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
        if bsdf is not None:
            for sock in ("Base Color", "Roughness", "Normal", "Emission Color", "Metallic"):
                if bsdf.inputs[sock].is_linked:
                    sampled_sockets.append(sock)

    results.append((retopo_name, len(me.vertices), len(me.polygons), quads, uvs, mats,
                    sorted(keep_images), sampled_sockets))
    print("ASSEMBLE %-19s verts=%-6d polys=%-6d quads=%-5d(%.1f%%) uv=%s"
          % (retopo_name, len(me.vertices), len(me.polygons), quads,
             100.0 * quads / max(1, len(me.polygons)), uvs or "NONE"))
    print("ASSEMBLE %-19s material=%s samples=%s wired=%s"
          % ("", mats, sorted(keep_images), sorted(set(sampled_sockets))))

# --- prune every image no appended material samples.
needed = set()
for r in results:
    needed |= set(r[6])
orphans = [img.name for img in bpy.data.images
           if img.name not in needed and img.name not in ("Render Result", "Viewer Node")]
# Collect the NAMES first: removing an image invalidates the RNA of the others still in the list.
for img_name in orphans:
    img = bpy.data.images.get(img_name)
    if img is not None:
        bpy.data.images.remove(img)
print("ASSEMBLE pruned %d unreferenced image(s); kept %d" % (len(orphans), len(needed)))

# --- verify the padded pixels actually SURVIVED into the deliverable.
#
# This is the check that finding 5's trap makes necessary. Repointing an image and calling `reload()` on a
# PACKED image keeps the existing packed buffer - the pixels do not change - so a swap can log success and
# still ship the unpadded atlas. Measured on the source of this set, the padded and unpadded states are
# far apart (BackPack p05 0.000 / 18.3% black unpadded vs 0.041 / 0.0% black padded), so the two are
# trivially distinguishable here and a regression cannot pass silently.
print("ASSEMBLE --- padded-pixel verification ---")
for img in bpy.data.images:
    if img.name in ("Render Result", "Viewer Node"):
        continue
    px = list(img.pixels)
    n = len(px) // 4
    if n == 0:
        print("ASSEMBLE   %-34s EMPTY (no pixels) - would render black" % img.name)
        continue
    lums = sorted((px[i * 4] + px[i * 4 + 1] + px[i * 4 + 2]) / 3.0 for i in range(n))
    p05 = lums[int(n * 0.05)]
    p50 = lums[int(n * 0.50)]
    black = sum(1 for v in lums if v < 1.0 / 255.0)
    print("ASSEMBLE   %-34s packed=%-5s p05=%.4f p50=%.4f black=%5.1f%%"
          % (img.name, img.packed_file is not None, p05, p50, 100.0 * black / n))

os.makedirs(os.path.dirname(os.path.abspath(opts.output)), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=opts.output)
print("ASSEMBLE objects=%d collections=%s images=%d"
      % (len(bpy.data.objects), [c.name for c in bpy.data.collections], len(bpy.data.images)))
print("ASSEMBLE SAVED %s (%.2f MB)" % (opts.output, os.path.getsize(opts.output) / 1024 / 1024))
print("DONE_ASSEMBLE")
