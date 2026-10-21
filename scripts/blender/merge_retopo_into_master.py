"""Merge finished retopo characters into Master.blend so they can be seen and compared in one file.

WHY A SEPARATE COLLECTION. Master.blend already holds the ORIGINAL high-poly characters. Importing a
retopo over the top would either replace them or leave two identically-named objects, and Blender renames
collisions to `Nurse.001` - which is how a retopo quietly becomes impossible to tell from its source. So
each retopo arrives as `<Name>_Retopo` inside a `Retopo` collection, leaving the originals untouched and
the pair side by side.

The source .blend files are never modified: this opens the master, adds to it, and saves.

Usage:
    blender -b --factory-startup --python scripts/blender/merge_retopo_into_master.py -- ^
        --master <Master.blend> --output <Master_with_retopo.blend> ^
        --character Name=<final.blend> [--character Other=<final.blend>] [--rename-in-source char1=Name]
"""
import argparse
import os
import sys

import bpy


def log(m):
    print("[merge] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="merge_retopo_into_master")
    p.add_argument("--master", required=True)
    p.add_argument("--output", required=True)
    p.add_argument("--collection", default="Retopo")
    p.add_argument("--character", action="append", default=[],
                   help="Name=<final.blend>; the retopo is imported as Name_Retopo")
    p.add_argument("--rename-in-source", action="append", default=[],
                   help="oldname=newname, applied to the imported mesh and armature")
    return p.parse_args(args)


def main():
    opts = parse_opts()
    if not opts.character:
        raise SystemExit("pass at least one --character Name=<blend>")

    bpy.ops.wm.open_mainfile(filepath=opts.master)
    log("opened master: %s" % opts.master)

    before = set(o.name for o in bpy.data.objects)
    log("master already holds %d objects: %s"
        % (len(before), sorted(before)))

    # ---- PHASE 1: find each retopo's (mesh, armature) pair by DATA, without touching the master.
    #
    # Appending every object from a finished pipeline file drags the whole scene in with it: these files
    # are built FROM Master.blend, so `Swat_final.blend` carries all 20 characters and their armatures. A
    # first attempt that appended everything took Master.blend from 162 MB to 332 MB and - because it then
    # guessed "the first mesh" - labelled a rifle as the retopo character.
    #
    # This runs before the master is loaded because opening a file invalidates every datablock pointer
    # taken from the previous one, including a collection created up front.
    sources = []
    for spec in opts.character:
        name, _, path = spec.partition("=")
        if not name or not path or not os.path.exists(path):
            raise SystemExit("bad --character %r (need Name=<existing.blend>)" % spec)

        bpy.ops.wm.open_mainfile(filepath=path)
        candidate = None
        for m in [o for o in bpy.data.objects if o.type == "MESH"]:
            weighted = sum(1 for v in m.data.vertices if any(g.weight > 0 for g in v.groups))
            if weighted > 0 and m.find_armature() is not None and len(m.data.uv_layers) > 0:
                if candidate is None or len(m.data.vertices) < len(candidate.data.vertices):
                    candidate = m
        if candidate is None:
            log("  ERROR: no weighted, rigged, UV'd mesh in %s" % path)
            continue
        arm = candidate.find_armature()
        sources.append((name, path, candidate.name, arm.name if arm else None,
                        len(candidate.data.vertices)))
        log("  source '%s': retopo is mesh '%s' (%d verts, rigged to '%s')"
            % (os.path.basename(path), candidate.name, len(candidate.data.vertices),
               arm.name if arm else "<none>"))

    if not sources:
        raise SystemExit("nothing to merge")

    # ---- PHASE 2: load the master ONCE and add every pair to it.
    bpy.ops.wm.open_mainfile(filepath=opts.master)
    before = set(o.name for o in bpy.data.objects)

    coll = bpy.data.collections.get(opts.collection)
    if coll is None:
        coll = bpy.data.collections.new(opts.collection)
        bpy.context.scene.collection.children.link(coll)
        log("created collection '%s'" % opts.collection)
    else:
        log("using existing collection '%s'" % opts.collection)

    added = []
    for name, path, mesh_name, arm_name, src_verts in sources:
        existing = set(o.name for o in bpy.data.objects)
        wanted = [n for n in (mesh_name, arm_name) if n]
        with bpy.data.libraries.load(path, link=False) as (src, dst):
            dst.objects = [n for n in src.objects if n in wanted]
        for lib_obj in dst.objects:
            if lib_obj is None:
                continue
            if not lib_obj.users_collection:
                bpy.context.scene.collection.objects.link(lib_obj)

        new_objs = [o for o in bpy.data.objects if o.name not in existing]
        if not new_objs:
            log("  WARNING: nothing new appeared from %s" % path)
            continue

        label = "%s_Retopo" % name
        mesh_obj = next((o for o in new_objs if o.type == "MESH"), None)
        arm_obj = next((o for o in new_objs if o.type == "ARMATURE"), None)

        # Rename so the retopo is distinguishable from the original at a glance.
        if arm_obj is not None:
            arm_obj.name = "%s_RetopoRig" % name
        if mesh_obj is not None:
            mesh_obj.name = label
            if mesh_obj.data is not None:
                mesh_obj.data.name = label

        for o in new_objs:
            # Move into the Retopo collection, out of whatever the import created.
            keep = [c for c in o.users_collection]
            for c in keep:
                c.objects.unlink(o)
            coll.objects.link(o)
            added.append(o.name)

        weighted = 0
        if mesh_obj is not None:
            weighted = sum(1 for v in mesh_obj.data.vertices
                           if any(g.weight > 0 for g in v.groups))
        log("  added '%s'  verts=%s polys=%s weighted=%s/%s  armature=%s bones=%s uv=%s"
            % (label,
               len(mesh_obj.data.vertices) if mesh_obj else "-",
               len(mesh_obj.data.polygons) if mesh_obj else "-",
               weighted,
               len(mesh_obj.data.vertices) if mesh_obj else "-",
               arm_obj.name if arm_obj else "-",
               len(arm_obj.data.bones) if arm_obj else "-",
               [l.name for l in mesh_obj.data.uv_layers] if mesh_obj else "-"))

        weighted = 0
        if mesh_obj is not None:
            weighted = sum(1 for v in mesh_obj.data.vertices
                           if any(g.weight > 0 for g in v.groups))
        log("  added '%s'  mesh=%s verts=%s weighted=%s/%s  armature=%s bones=%s"
            % (label,
               mesh_obj.name if mesh_obj else "-",
               len(mesh_obj.data.vertices) if mesh_obj else "-",
               weighted,
               len(mesh_obj.data.vertices) if mesh_obj else "-",
               arm_obj.name if arm_obj else "-",
               len(arm_obj.data.bones) if arm_obj else "-"))

    log("")
    log("collections now: %s" % sorted(c.name for c in bpy.data.collections))
    log("objects in '%s': %s" % (opts.collection,
                                 sorted(o.name for o in coll.objects)))
    log("originals untouched: %s" % sorted(before))

    bpy.ops.wm.save_as_mainfile(filepath=opts.output)
    log("saved %s" % opts.output)
    log("DONE_MERGE")


main()
