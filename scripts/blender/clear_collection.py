"""Empty a collection so a re-merge replaces its contents instead of duplicating them.

WHY. `merge_retopo_into_master.py` ADDS objects, and Blender resolves a name collision by renaming to
`Nurse_Retopo.001`. Running it twice therefore leaves two of everything rather than updating in place -
and measured on this file, the second run silently kept the STALE asset: the collection still held a
6,486-poly `Swat_Retopo` while a 1,499-poly one was expected, because the older merge had already run.

Clearing first makes the merge idempotent. Only the named collection's objects are removed; the source
characters elsewhere in the file are untouched, which is the whole point of keeping retopos separate.

Usage:
    blender -b --factory-startup --python scripts/blender/clear_collection.py -- ^
        --blend <in.blend> --output <out.blend> --collection Retopo
"""
import argparse
import sys

import bpy


def log(m):
    print("[clear] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="clear_collection")
    p.add_argument("--blend", required=True)
    p.add_argument("--output", required=True)
    p.add_argument("--collection", required=True)
    p.add_argument("--keep-empty", action="store_true",
                   help="keep the empty collection itself (the merge reuses it)")
    return p.parse_args(args)


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    total_before = len(bpy.data.objects)
    coll = bpy.data.collections.get(opts.collection)
    if coll is None:
        log("no collection '%s'; nothing to clear" % opts.collection)
    else:
        victims = [o for o in list(coll.objects)]
        log("collection '%s' holds %d objects: %s"
            % (coll.name, len(victims), [o.name for o in victims]))
        for o in victims:
            log("  removing '%s' (%s)" % (o.name, o.type))
            bpy.data.objects.remove(o, do_unlink=True)

        if not opts.keep_empty:
            bpy.data.collections.remove(coll)
            log("removed the collection itself")

    # Purge datablocks that nothing references any more, or the old meshes and their images stay in the
    # file and inflate it even though nothing uses them.
    purged = 0
    for _ in range(3):
        removed = bpy.ops.outliner.orphans_purge(do_local_ids=True, do_linked_ids=True,
                                                 do_recursive=True)
        if "FINISHED" not in removed:
            break
        purged += 1

    log("objects %d -> %d   purge passes=%d" % (total_before, len(bpy.data.objects), purged))
    log("collections now: %s" % sorted(c.name for c in bpy.data.collections))

    bpy.ops.wm.save_as_mainfile(filepath=opts.output)
    log("saved %s" % opts.output)
    log("DONE_CLEARCOLL")


main()
