"""Merge finished WEAPON retopos into a master .blend, each into the collection its original lives in.

WHY THIS IS NOT merge_retopo_into_master.py. That script identifies a character's retopo by looking for
the smallest mesh that is WEIGHTED and rigged to an armature - true for the zombies, and false for every
weapon, which has no skeleton at all. Pointed at a weapon it logs "no weighted, rigged, UV'd mesh" and
merges nothing. Weapons are found by NAME instead, and there is no armature step.

WHY THE ORIGINAL'S COLLECTION, NOT A SHARED 'Retopo' ONE. In Master_with_UMA.blend the melee retopos
already sit next to their originals: `Fire_Axe` and `Fire_Axe_Retopo` are both in `Melee`. Putting the
ranged retopos somewhere else would make the two weapon families inconsistent and would make an object's
collection stop predicting whether it is a retopo.

NAMING: the mesh arrives as `<Name>_Retopo`, so it is distinguishable from its original at a glance and
Blender never has to invent a `.001` suffix. An existing `<Name>_Retopo` is left alone rather than
duplicated.

SCALE: verified before merging, not assumed. The pipeline has a normalisation step that writes true-metre
FBXs - the master's Fire_Axe is 1.91 m while its exported FBX is 0.75 m - so a retopo *could* have arrived
2.5x too small. Measured: the melee retopos already in the master are at master scale (Fire_Axe_Retopo
1.9082), and every ranged retopo here measures 1.88-1.90 against its 1.91 original. No scaling is applied.

OPENING FILES INVALIDATES DATABLOCKS - the reason this script has three distinct phases. Opening a source
to inspect it destroys every pointer taken from the master, including a collection object. So: phase 1
plans against the master by NAME, phase 2 opens each source exactly once to validate it, phase 3 reopens
the master a single time and does all the adding. An earlier version interleaved these and silently
merged nothing, because the destination collection it had resolved was freed by the file open.

The source files are never modified: this opens the master, adds to it, and saves.

Usage:
    blender -b --factory-startup --python merge_weapons_into_master.py -- ^
        --master <Master.blend> --output <Master_out.blend> ^
        --weapon Name=<final.blend> [--weapon Other=<final.blend>] ... ^
        [--collection Guns] [--dry-run]
"""
import argparse
import os
import sys

import bpy


def log(m):
    print("[mwep] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="merge_weapons_into_master")
    p.add_argument("--master", required=True)
    p.add_argument("--output", required=True)
    p.add_argument("--weapon", action="append", default=[],
                   help="Name=<final.blend>; merged as Name_Retopo")
    p.add_argument("--collection", default="",
                   help="Force one destination collection. Default: the collection the original is in.")
    p.add_argument("--dry-run", action="store_true", help="Report and validate, but save nothing.")
    return p.parse_args(args)


def parse_specs(specs):
    out = []
    for spec in specs:
        name, _, path = spec.partition("=")
        if not name or not path:
            log("  bad --weapon spec %r (need Name=<final.blend>)" % spec)
            continue
        out.append((name.strip(), path.strip()))
    return out


def plan_destinations(master, wanted, forced):
    """PHASE 1 - while the master is open. Returns {name: collection_name}."""
    bpy.ops.wm.open_mainfile(filepath=master)
    log("opened master: %s" % master)
    log("collections: %s" % sorted(c.name for c in bpy.data.collections))
    log("mesh objects: %d" % len([o for o in bpy.data.objects if o.type == "MESH"]))

    plan = {}
    for name, path in wanted:
        if forced:
            plan[name] = forced
            continue
        obj = bpy.data.objects.get(name)
        if obj is None:
            log("  SKIP %s: no original of that name in the master, so its collection is unknown" % name)
            continue
        colls = [c for c in obj.users_collection if c.name != "Collection"] or list(obj.users_collection)
        if not colls:
            log("  SKIP %s: original is not in any collection" % name)
            continue
        plan[name] = colls[0].name
    return plan


def validate_sources(wanted, plan):
    """PHASE 2 - one open per source. Returns {name: info} for the ones that are usable."""
    ok = {}
    for name, path in wanted:
        if name not in plan:
            continue
        if not os.path.exists(path):
            log("  SKIP %s: no such file %s" % (name, path))
            continue
        bpy.ops.wm.open_mainfile(filepath=path)
        meshes = [o for o in bpy.data.objects if o.type == "MESH"]
        target = bpy.data.objects.get(name)
        if target is None:
            uvd = [o for o in meshes if len(o.data.uv_layers) > 0]
            # The pipeline names the mesh after its source object, so a single UV'd mesh is unambiguous.
            if len(uvd) == 1:
                target = uvd[0]
            else:
                log("  SKIP %s: no object named %r in %s and %d UV'd meshes to choose from"
                    % (name, name, os.path.basename(path), len(uvd)))
                continue
        if not target.data.uv_layers:
            log("  SKIP %s: retopo has no UV layer, so its baked textures cannot map" % name)
            continue
        info = {
            "object": target.name,
            "verts": len(target.data.vertices),
            "polys": len(target.data.polygons),
            "uv": [l.name for l in target.data.uv_layers],
            "mats": [s.material.name for s in target.material_slots if s.material],
            "dims": tuple(round(v, 4) for v in target.dimensions),
        }
        log("  validated %-24s obj=%-24s verts=%-5d polys=%-5d uv=%s dims=%s"
            % (name, info["object"], info["verts"], info["polys"], info["uv"], info["dims"]))
        ok[name] = {"info": info, "path": path}
    return ok


def merge_all(master, planned, forced, dry_run, output):
    """PHASE 3 - reopen the master ONCE and add every validated retopo."""
    bpy.ops.wm.open_mainfile(filepath=master)
    log("reopened master for merging")

    results = []
    for name, entry in planned.items():
        dest_name = forced or entry["dest"]
        dest = bpy.data.collections.get(dest_name)
        if dest is None:
            log("  SKIP %s: destination collection %r does not exist" % (name, dest_name))
            continue

        label = "%s_Retopo" % name
        if label in set(o.name for o in bpy.data.objects):
            log("  SKIP %s: %s already present in the master" % (name, label))
            results.append((name, dest_name, entry["info"]["polys"], entry["info"]["polys"], "present"))
            continue

        existing = set(o.name for o in bpy.data.objects)
        with bpy.data.libraries.load(entry["path"], link=False) as (src, dst):
            dst.objects = [entry["info"]["object"]]
        for o in dst.objects:
            if o is not None and not o.users_collection:
                bpy.context.scene.collection.objects.link(o)

        new_objs = [o for o in bpy.data.objects if o.name not in existing]
        if not new_objs:
            log("  SKIP %s: library load reported success but nothing new appeared" % name)
            continue

        mesh_obj = next((o for o in new_objs if o.type == "MESH"), None)
        if mesh_obj is None:
            log("  SKIP %s: imported objects contained no mesh" % name)
            continue

        mesh_obj.name = label
        if mesh_obj.data is not None:
            mesh_obj.data.name = label
        for c in list(mesh_obj.users_collection):
            c.objects.unlink(mesh_obj)
        dest.objects.link(mesh_obj)

        dims = tuple(round(v, 4) for v in mesh_obj.dimensions)
        log("  added %-24s verts=%-5d polys=%-5d uv=%s -> [%s] dims=%s"
            % (label, len(mesh_obj.data.vertices), len(mesh_obj.data.polygons),
               [l.name for l in mesh_obj.data.uv_layers], dest_name, dims))
        results.append((name, dest_name, entry["info"]["polys"],
                        len(mesh_obj.data.polygons), "added"))

    log("")
    log("=== SUMMARY ===")
    for name, where, srcp, dstp, how in results:
        log("  %-24s %-8s [%-12s] polys %s -> %s" % (name, how, where, srcp, dstp))
    added = sum(1 for r in results if r[4] == "added")
    log("  %d added, %d skipped" % (added, len(results) - added))

    for cname in sorted(c.name for c in bpy.data.collections):
        c = bpy.data.collections[cname]
        names = sorted(o.name for o in c.objects)
        log("  [%s] %s" % (cname, names))

    if dry_run:
        log("DRY RUN - nothing saved")
        log("DONE_MERGE")
        return

    bpy.ops.wm.save_as_mainfile(filepath=output)
    log("saved %s (%.1f MB)" % (output, os.path.getsize(output) / 1024 / 1024))
    log("DONE_MERGE")


def main():
    opts = parse_opts()
    wanted = parse_specs(opts.weapon)
    if not wanted:
        raise SystemExit("pass at least one --weapon Name=<final.blend>")

    plan = plan_destinations(opts.master, wanted, opts.collection)
    if not plan:
        raise SystemExit("nothing to merge - no destination collection resolved")

    validated = validate_sources(wanted, plan)
    if not validated:
        raise SystemExit("nothing to merge - no source validated")

    planned = {n: {"dest": plan[n], **validated[n]} for n in validated}
    merge_all(opts.master, planned, opts.collection, opts.dry_run, opts.output)


main()
