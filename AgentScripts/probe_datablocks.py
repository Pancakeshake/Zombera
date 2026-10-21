"""Report the material/image datablocks in a blend with their user counts.

Built for one question: a build that was assembled by appending objects can end up carrying BOTH the padded
and the unpadded copy of an atlas, with the unpadded one under the clean name and no users. A render cannot
show that (nothing samples the orphan), and the fit report only says how many it preserved. This prints the
names and user counts so "there is exactly one atlas per garment, and it is the padded one" is checkable.

  blender --background <file.blend> --python AgentScripts/probe_datablocks.py -- [--prefix Swat,Material_0]
"""

import argparse
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="probe_datablocks")
p.add_argument("--prefix", default="Swat ,Swat_,Material_0,Image_0,Image_1",
               help="comma list of name prefixes to report (default: this pipeline's bake artefacts)")
opts = p.parse_args(args)
prefixes = tuple(x for x in opts.prefix.split(",") if x)

print("PROBE %s" % bpy.data.filepath)


def show(label, coll):
    rows = sorted((db for db in coll if db.name.startswith(prefixes)), key=lambda d: d.name)
    orphans = [d for d in rows if d.users == 0]
    print("  %-10s %3d datablock(s), %d with 0 users" % (label, len(rows), len(orphans)))
    for db in rows:
        flag = "ORPHAN" if db.users == 0 else "      "
        extra = ""
        if label == "image":
            packed = "packed" if db.packed_file else "on disk"
            extra = "%dx%d %s %s" % (db.size[0], db.size[1], packed, db.filepath.rsplit("\\", 1)[-1])
        print("    %s %-44s users=%-3d %s" % (flag, db.name, db.users, extra))
    return len(orphans)


om = show("material", bpy.data.materials)
oi = show("image", bpy.data.images)
print("  ORPHAN_TOTAL materials=%d images=%d" % (om, oi))
print("DONE_PROBE_DATABLOCKS")
